using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Linq;
using QuickMail.Resources;

namespace QuickMail.Models;

public enum SoundRefKind
{
    None,
    BuiltIn,
    Custom,
}

/// <summary>
/// A chosen sound as stored in config.ini and rules.json: <c>none</c>, <c>builtin:&lt;name&gt;</c>,
/// <c>builtin:&lt;pack&gt;/&lt;name&gt;</c> or <c>custom:&lt;file&gt;</c>. A built-in sound with no pack plays in the
/// current scheme's pack (Glass for a scheme of the person's own); one with a pack always plays in that
/// pack (#932). A custom sound is only ever a bare file name inside the profile's sounds
/// folder, because these values arrive in settings files from elsewhere: a stored path must not be able
/// to point anywhere else on disk.
/// </summary>
/// <param name="Kind">What sort of sound.</param>
/// <param name="Name">The built-in sound's name, or the custom file's name.</param>
/// <param name="Pack">For a built-in sound, the pack it always plays in; null for the scheme's own.</param>
public readonly record struct SoundRef(SoundRefKind Kind, string Name, string? Pack = null)
{
    private const string BuiltInPrefix = "builtin:";
    private const string CustomPrefix = "custom:";
    private const string NoneValue = "none";

    public static SoundRef None => new(SoundRefKind.None, string.Empty);

    public static SoundRef BuiltIn(string name, string? pack = null) => new(SoundRefKind.BuiltIn, name, pack);

    public static SoundRef Custom(string fileName) => new(SoundRefKind.Custom, fileName);

    /// <summary>What to call the sound on screen and in speech.</summary>
    public string DisplayName => Kind switch
    {
        SoundRefKind.BuiltIn when Pack is not null => StringsHelper.Format(Strings.SoundCatalog_SoundInPack, SoundCatalog.BuiltInLabel(Name), SoundCatalog.PackLabel(Pack)),
        SoundRefKind.BuiltIn => SoundCatalog.BuiltInLabel(Name),
        SoundRefKind.Custom => Name,
        _ => Strings.SettingsVm_SoundNone,
    };

    /// <summary>The form stored in config.ini and rules.json.</summary>
    public string ToStored() => Kind switch
    {
        SoundRefKind.BuiltIn when Pack is not null => BuiltInPrefix + Pack + "/" + Name,
        SoundRefKind.BuiltIn => BuiltInPrefix + Name,
        SoundRefKind.Custom => CustomPrefix + Name,
        _ => NoneValue,
    };

    public static bool TryParse(string? value, out SoundRef sound) =>
        TryParse(value, out sound, SoundCatalog.BuiltInSounds, allowMp3: true);

    /// <summary>
    /// Parses a stored sound against another app's built-in sounds, and with or without MP3 files, so
    /// app-kit's shared test files can be read as that app reads them (SharedSoundTestDataTests).
    /// </summary>
    internal static bool TryParse(string? value, out SoundRef sound, IReadOnlyList<string> builtInSounds, bool allowMp3)
    {
        sound = None;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();

        if (text.Equals(NoneValue, StringComparison.OrdinalIgnoreCase)) return true;

        if (text.StartsWith(BuiltInPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // The pack and name match whatever their case and are kept in lowercase, as every app
            // reads them (app-kit sounds/SCHEMES.md): BUILTIN:SoftBell/Tap is builtin:softbell/tap.
            var name = text[BuiltInPrefix.Length..].ToLowerInvariant();
            string? pack = null;
            var slash = name.IndexOf('/');
            if (slash >= 0)
            {
                pack = name[..slash];
                name = name[(slash + 1)..];
                // An unknown pack is refused like an unknown name: it may be from a newer QuickMail.
                if (!SoundCatalog.Packs.Any(p => p.Id == pack)) return false;
            }
            if (!builtInSounds.Contains(name, StringComparer.Ordinal)) return false;
            sound = BuiltIn(name, pack);
            return true;
        }

        if (text.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var file = text[CustomPrefix.Length..];
            if (!IsSafeCustomFileName(file)) return false;
            if (!allowMp3 && !file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return false;
            sound = Custom(file);
            return true;
        }

        return false;
    }

    // Leaves room for the profile path, so a long name can't fail mid-import and roll the whole thing back.
    private const int MaxFileNameLength = 100;

    // On older Windows, COM1.wav still means the serial port, whatever folder it is in, and so does
    // COM1.anything.wav: Windows reads the device from the name up to its first dot.
    private static bool IsReservedDeviceName(string file)
    {
        var dot = file.IndexOf('.');
        var name = (dot < 0 ? file : file[..dot]).TrimEnd(' ').ToUpperInvariant();
        if (name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return true;
        return name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
            && (char.IsAsciiDigit(name[3]) || name[3] is '¹' or '²' or '³');
    }

    /// <summary>
    /// No control or formatting character and no unpaired surrogate, judged a whole character at a
    /// time: an emoji (a surrogate pair) is fine, as it is in every app's reading of the spec.
    /// </summary>
    private static bool HasOnlyPlainCharacters(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            UnicodeCategory category;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                category = Rune.GetUnicodeCategory(new Rune(text[i], text[i + 1]));
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                return false;
            }
            else
            {
                category = char.GetUnicodeCategory(text[i]);
            }
            if (category is UnicodeCategory.Control or UnicodeCategory.Format) return false;
        }
        return true;
    }

    /// <summary>
    /// A bare WAV or MP3 file name, with nothing that could lead out of the sounds folder or reach a
    /// device, and nothing that could make it read as another name: no control or formatting
    /// character (such as a right-to-left override, which can make x.wav look like something else)
    /// and no surrogate. The rules are app-kit's sounds/SCHEMES.md "A safe file name".
    /// </summary>
    public static bool IsSafeCustomFileName(string? file)
    {
        if (string.IsNullOrWhiteSpace(file)) return false;
        if (file != file.Trim() || file.EndsWith('.')) return false;   // Windows drops these, changing which file is meant.
        if (file.IndexOfAny(['/', '\\', ':']) >= 0) return false;
        if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (!HasOnlyPlainCharacters(file)) return false;
        if (file.Length > MaxFileNameLength) return false;
        if (IsReservedDeviceName(file)) return false;
        var extension = Path.GetExtension(file);
        return extension.Equals(".wav", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase);
    }
}
