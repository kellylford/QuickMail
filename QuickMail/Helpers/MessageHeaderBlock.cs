using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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
    /// Reads the header block from the start of <paramref name="source"/>, stopping at the blank line
    /// that ends it (or at <see cref="MaxBytes"/>, or the end of the stream). The blank line itself is
    /// not included. Text is UTF-8 where it is valid UTF-8 (RFC 6532 headers), otherwise Latin-1, which
    /// keeps every byte of an 8-bit header visible rather than turning it into replacement characters.
    /// </summary>
    public static async Task<string> ReadAsync(Stream source, CancellationToken ct = default)
    {
        using var block = new MemoryStream();
        var buffer = new byte[8192];
        var lineStart = true;   // the next byte begins a line
        var sawCr = false;      // the line so far is just a CR

        while (block.Length < MaxBytes)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaxBytes - block.Length)), ct);
            if (read == 0) break;

            for (var i = 0; i < read; i++)
            {
                var b = buffer[i];
                if (lineStart && b == (byte)'\n' || sawCr && b == (byte)'\n')
                    return Decode(block, trimTrailingCr: sawCr);
                if (lineStart && b == (byte)'\r') { sawCr = true; lineStart = false; block.WriteByte(b); continue; }
                sawCr = false;
                lineStart = b == (byte)'\n';
                block.WriteByte(b);
            }
        }
        return Decode(block, trimTrailingCr: sawCr);
    }

    /// <summary>Reads the header block out of a whole message already in memory.</summary>
    public static Task<string> ReadAsync(byte[] message, CancellationToken ct = default)
    {
        using var stream = new MemoryStream(message, writable: false);
        return ReadAsync(stream, ct);
    }

    private static string Decode(MemoryStream block, bool trimTrailingCr)
    {
        var length = (int)block.Length - (trimTrailingCr ? 1 : 0);
        var bytes = block.GetBuffer().AsSpan(0, length);
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
        return text.TrimEnd('\r', '\n');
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
