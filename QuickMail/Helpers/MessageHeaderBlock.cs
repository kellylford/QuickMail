using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using QuickMail.Models;

namespace QuickMail.Helpers;

/// <summary>
/// A message's header block — every line before the first blank one — for the Full headers section of
/// Message Properties. Read from the start of the original message and no further: the body, and every
/// attachment in it, is never downloaded or held just to show the headers.
/// </summary>
public static partial class MessageHeaderBlock
{
    /// <summary>
    /// The most read. Real header blocks run to tens of kilobytes at worst (long Received and ARC
    /// chains); a block bigger than this is a hostile or broken message, and what is shown stops here.
    /// </summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>
    /// The most read from the source: <see cref="MaxBytes"/> of headers and the blank line (CR LF at
    /// most) that ends them, so a block of exactly <see cref="MaxBytes"/> is seen to be whole rather
    /// than marked truncated. A server asked for part of the header section need send no more.
    /// </summary>
    public const int MaxReadBytes = MaxBytes + 2;

    /// <summary>
    /// Reads the header block from the start of <paramref name="source"/>, stopping at the blank line
    /// that ends it, or at the end of the stream. The blank line itself is not included.
    /// <para>A block longer than <see cref="MaxBytes"/> is cut at the end of its last complete line
    /// within the limit and marked <see cref="MessageHeaders.Truncated"/>. Cutting at a line end keeps a
    /// UTF-8 sequence from being split, which would otherwise make that line fail UTF-8 decoding. No more
    /// than <see cref="MaxReadBytes"/> is read from <paramref name="source"/>.</para>
    /// <para>Each line is UTF-8 where it is valid UTF-8 (RFC 6532 headers), otherwise Latin-1, which
    /// keeps every byte of an 8-bit header visible rather than turning it into replacement characters.
    /// Line by line, so one stray 8-bit byte does not garble every UTF-8 header in the block.</para>
    /// </summary>
    public static async Task<MessageHeaders> ReadAsync(Stream source, CancellationToken ct = default)
    {
        using var block = new MemoryStream();
        var buffer = new byte[8192];
        var lineStart = true;   // the next byte begins a line
        var sawCr = false;      // the line so far is just a CR

        // Up to MaxReadBytes, not MaxBytes: a block of exactly MaxBytes is whole only if the blank line
        // after it is seen. Anything else past MaxBytes means the block is longer than the limit.
        while (block.Length < MaxReadBytes)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaxReadBytes - block.Length)), ct);
            if (read == 0) return Complete(block, block.Length);   // no blank line: a message with no body

            for (var i = 0; i < read; i++)
            {
                var b = buffer[i];
                if (lineStart && b == (byte)'\n' || sawCr && b == (byte)'\n')
                    return Complete(block, block.Length - (sawCr ? 1 : 0));
                if (lineStart && b == (byte)'\r') { sawCr = true; lineStart = false; block.WriteByte(b); continue; }
                sawCr = false;
                lineStart = b == (byte)'\n';
                block.WriteByte(b);
            }
        }

        // At the limit with no end in sight: say so, and keep only whole lines.
        return Truncate(block);
    }

    /// <summary>The block of <paramref name="length"/> bytes, which ended there: whole if it is within
    /// the limit, otherwise cut like any other block that is too long.</summary>
    private static MessageHeaders Complete(MemoryStream block, long length) =>
        length <= MaxBytes ? new MessageHeaders(Decode(block, length)) : Truncate(block);

    private static MessageHeaders Truncate(MemoryStream block) =>
        new(Decode(block, LastLineEnd(block)), Truncated: true);

    /// <summary>Reads the header block out of a whole message already in memory.</summary>
    public static async Task<MessageHeaders> ReadAsync(byte[] message, CancellationToken ct = default)
    {
        using var stream = new MemoryStream(message, writable: false);
        return await ReadAsync(stream, ct);
    }

    /// <summary>
    /// The length of the first <see cref="MaxBytes"/> of <paramref name="block"/> up to and including
    /// its last LF. A block with no line end in that much (one header of more than
    /// <see cref="MaxBytes"/>) is cut instead before any UTF-8 sequence the limit split, so its start
    /// still decodes.
    /// </summary>
    private static long LastLineEnd(MemoryStream block)
    {
        var bytes = block.GetBuffer().AsSpan(0, (int)Math.Min(block.Length, MaxBytes));
        var lf = bytes.LastIndexOf((byte)'\n');
        if (lf >= 0) return lf + 1;

        // Find the lead byte of the last character: skip back over at most three continuation bytes
        // (10xxxxxx). If that character needs more bytes than the block has left, it was split: drop it.
        var lead = bytes.Length - 1;
        var continuations = 0;
        while (lead >= 0 && continuations < 3 && (bytes[lead] & 0xC0) == 0x80) { lead--; continuations++; }
        if (lead >= 0 && bytes[lead] >= 0xC0)
        {
            var needed = bytes[lead] >= 0xF0 ? 4 : bytes[lead] >= 0xE0 ? 3 : 2;
            if (continuations + 1 < needed) return lead;
        }
        return bytes.Length;
    }

    /// <summary>
    /// The first <paramref name="length"/> bytes of <paramref name="block"/> as text, a line at a time:
    /// each line UTF-8 if it is valid UTF-8, Latin-1 if not.
    /// </summary>
    private static string Decode(MemoryStream block, long length)
    {
        ReadOnlySpan<byte> bytes = block.GetBuffer().AsSpan(0, (int)length);
        var text = new StringBuilder(bytes.Length);
        while (!bytes.IsEmpty)
        {
            var lf = bytes.IndexOf((byte)'\n');
            var line = lf < 0 ? bytes : bytes[..(lf + 1)];
            text.Append(Utf8.IsValid(line) ? Encoding.UTF8.GetString(line) : Encoding.Latin1.GetString(line));
            bytes = bytes[line.Length..];
        }
        return text.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>
    /// One row per header, in the order the message carries them, for reading in the properties list:
    /// folded lines joined into one, and encoded words (RFC 2047, <c>=?utf-8?…?=</c>) decoded. The raw
    /// text, folding and all, is what Copy raw headers puts on the clipboard.
    /// </summary>
    public static IReadOnlyList<PropertyItem> ToItems(string rawHeaders)
    {
        var items = new List<PropertyItem>();
        if (string.IsNullOrWhiteSpace(rawHeaders)) return items;

        HeaderList headers;
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(rawHeaders + "\r\n\r\n"), writable: false))
        {
            try { headers = HeaderList.Load(stream); }
            catch (FormatException) { return items; }
        }

        foreach (var header in headers)
        {
            var value = Whitespace().Replace(header.Value ?? string.Empty, " ").Trim();
            items.Add(new PropertyItem(header.Field, value.Length == 0 ? "(empty)" : value));
        }
        return items;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
