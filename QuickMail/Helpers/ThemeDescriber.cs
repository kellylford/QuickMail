using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Theming;

namespace QuickMail.Helpers;

/// <summary>
/// Produces a plain-text, screen-reader-friendly description of a resolved theme:
/// what each color is (a spoken descriptor plus the nearest documented CSS/X11
/// color name and the hex), and where it is used in the app, plus the fonts. It
/// is the text behind the Theme Manager's read-only "Theme description" box, so
/// someone who cannot see the swatches can still understand what a theme does.
///
/// Input must be a fully resolved theme (every token present) — call
/// <c>IThemeService.ResolveForPreview</c> first. This helper is deliberately
/// string-only on its public surface so a ViewModel can consume it without
/// touching the UI layer.
/// </summary>
public static class ThemeDescriber
{
    /// <summary>
    /// Token → (spoken label, where it is used). Grouped into the sections below. Built on each
    /// read, not once, so the words follow the UI language.
    /// </summary>
    private static (string Header, (string Key, string Label, string Usage)[] Tokens)[] Sections => new[]
    {
        (Strings.ThemeDescriber_SectionBackgrounds, new[]
        {
            ("windowBackground", Strings.ThemeDescriber_WindowBackground, Strings.ThemeDescriber_WindowBackgroundUsage),
            ("surfaceBackground", Strings.ThemeDescriber_SurfaceBackground, Strings.ThemeDescriber_SurfaceBackgroundUsage),
            ("chromeBackground", Strings.ThemeDescriber_ChromeBackground, Strings.ThemeDescriber_ChromeBackgroundUsage),
            ("inputBackground", Strings.ThemeDescriber_InputBackground, Strings.ThemeDescriber_InputBackgroundUsage),
            ("border", Strings.ThemeDescriber_Border, Strings.ThemeDescriber_BorderUsage),
            ("borderSubtle", Strings.ThemeDescriber_BorderSubtle, Strings.ThemeDescriber_BorderSubtleUsage),
            ("inputBorder", Strings.ThemeDescriber_InputBorder, Strings.ThemeDescriber_InputBorderUsage),
        }),
        (Strings.ThemeDescriber_SectionText, new[]
        {
            ("textPrimary", Strings.ThemeDescriber_TextPrimary, Strings.ThemeDescriber_TextPrimaryUsage),
            ("textSecondary", Strings.ThemeDescriber_TextSecondary, Strings.ThemeDescriber_TextSecondaryUsage),
            ("textDisabled", Strings.ThemeDescriber_TextDisabled, Strings.ThemeDescriber_TextDisabledUsage),
            ("textOnAccent", Strings.ThemeDescriber_TextOnAccent, Strings.ThemeDescriber_TextOnAccentUsage),
        }),
        (Strings.ThemeDescriber_SectionAccent, new[]
        {
            ("accent", Strings.ThemeDescriber_Accent, Strings.ThemeDescriber_AccentUsage),
            ("accentSubtle", Strings.ThemeDescriber_AccentSubtle, Strings.ThemeDescriber_AccentSubtleUsage),
            ("hyperlink", Strings.ThemeDescriber_Hyperlink, Strings.ThemeDescriber_HyperlinkUsage),
            ("selectionBackground", Strings.ThemeDescriber_SelectionBackground, Strings.ThemeDescriber_SelectionBackgroundUsage),
            ("selectionText", Strings.ThemeDescriber_SelectionText, Strings.ThemeDescriber_SelectionTextUsage),
            ("selectionInactive", Strings.ThemeDescriber_SelectionInactive, Strings.ThemeDescriber_SelectionInactiveUsage),
            ("focusIndicator", Strings.ThemeDescriber_FocusIndicator, Strings.ThemeDescriber_FocusIndicatorUsage),
        }),
        (Strings.ThemeDescriber_SectionStatus, new[]
        {
            ("error", Strings.ThemeDescriber_Error, Strings.ThemeDescriber_ErrorUsage),
            ("errorBackground", Strings.ThemeDescriber_ErrorBackground, Strings.ThemeDescriber_ErrorBackgroundUsage),
            ("warning", Strings.ThemeDescriber_Warning, Strings.ThemeDescriber_WarningUsage),
            ("warningBackground", Strings.ThemeDescriber_WarningBackground, Strings.ThemeDescriber_WarningBackgroundUsage),
            ("success", Strings.ThemeDescriber_Success, Strings.ThemeDescriber_SuccessUsage),
            ("successBackground", Strings.ThemeDescriber_SuccessBackground, Strings.ThemeDescriber_SuccessBackgroundUsage),
            ("info", Strings.ThemeDescriber_Info, Strings.ThemeDescriber_InfoUsage),
            ("infoBackground", Strings.ThemeDescriber_InfoBackground, Strings.ThemeDescriber_InfoBackgroundUsage),
        }),
    };

    /// <summary>
    /// Builds the full description for a resolved theme. When <paramref name="isSystem"/>
    /// is true the theme is the virtual System entry and the text says so, then
    /// describes the base it currently resolves to.
    /// </summary>
    public static string Describe(ThemeDefinition theme, bool isSystem = false)
    {
        var sb = new StringBuilder();

        if (isSystem)
        {
            sb.AppendLine(Strings.ThemeDescriber_SystemTheme);
            sb.AppendLine(StringsHelper.Format(Strings.ThemeDescriber_SystemShows, theme.Name));
        }
        else
        {
            var isDark = string.Equals(theme.Base, "dark", StringComparison.OrdinalIgnoreCase);
            sb.AppendLine(StringsHelper.Format(isDark ? Strings.ThemeDescriber_DarkTheme : Strings.ThemeDescriber_LightTheme, theme.Name));
        }
        sb.AppendLine();

        if (theme.IsComplete)
        {
            var bg = DescribeColorShort(theme.ColorOf("windowBackground"));
            var txt = DescribeColorShort(theme.ColorOf("textPrimary"));
            var accent = DescribeColorShort(theme.ColorOf("accent"));
            sb.AppendLine(Strings.ThemeDescriber_Overall);
            sb.AppendLine(StringsHelper.Format(Strings.ThemeDescriber_OverallLine,
                Article(bg, capital: true), txt, Article(accent, capital: false)));
            sb.AppendLine();
        }

        sb.AppendLine(Strings.ThemeDescriber_Fonts);
        sb.AppendLine(StringsHelper.Format(Strings.ThemeDescriber_InterfaceFont, theme.Typography.FontFamily, Number(theme.Typography.BaseFontSize)));
        sb.AppendLine(StringsHelper.Format(Strings.ThemeDescriber_CodeFont, theme.Typography.MonoFontFamily));
        sb.AppendLine();

        foreach (var (header, tokens) in Sections)
        {
            sb.AppendLine(header);
            foreach (var (key, label, usage) in tokens)
            {
                if (!theme.Colors.TryGetValue(key, out var hex))
                    continue;
                sb.AppendLine(StringsHelper.Format(Strings.ThemeDescriber_TokenLine, label, DescribeColor(hex), usage));
            }
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    // ── Color naming ────────────────────────────────────────────────────────────

    /// <summary>e.g. "dark blue (#3D5A80, like Steel Blue)".</summary>
    public static string DescribeColor(string hex)
    {
        var (_, r, g, b) = ThemeDefinition.HexToArgb(hex);
        return StringsHelper.Format(Strings.ThemeDescriber_Color, Descriptor(r, g, b), ThemeDefinition.NormalizeHex(hex), NearestName(r, g, b));
    }

    /// <summary>The spoken descriptor only, e.g. "warm off-white" — for the one-line overall summary.</summary>
    public static string DescribeColorShort(string hex)
    {
        var (_, r, g, b) = ThemeDefinition.HexToArgb(hex);
        return Descriptor(r, g, b);
    }

    /// <summary>Lightness + saturation + hue in words, or a neutral descriptor for near-grays.</summary>
    private static string Descriptor(byte r, byte g, byte b)
    {
        var (h, _, l) = ToHsl(r, g, b);
        // Absolute chroma, not HSL saturation: near-white and near-black colors get
        // wildly inflated HSL saturation from a 2-3 unit RGB spread, which would call
        // an off-white background "pale orange". Chroma stays honest at the extremes.
        double chroma = (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;

        // Near-neutral: describe as black/white/off-white/gray with a warm/cool tinge.
        if (chroma < 0.10)
        {
            bool warm = r - b >= 6, cool = b - r >= 6;
            var warmCool = warm ? Strings.ThemeDescriber_Warm : (cool ? Strings.ThemeDescriber_Cool : "");
            if (l >= 0.985 && warmCool.Length == 0) return Strings.ThemeDescriber_White;
            // A tinted off-white is one phrase, not two joined words: Dutch joins color words
            // ("warmgrijs"), which doesn't work with "gebroken wit".
            if (l >= 0.90)
                return warm ? Strings.ThemeDescriber_WarmOffWhite
                     : cool ? Strings.ThemeDescriber_CoolOffWhite
                     : Strings.ThemeDescriber_OffWhite;
            if (l <= 0.06) return Strings.ThemeDescriber_Black;
            var grayLight = l <= 0.20 ? Strings.ThemeDescriber_VeryDark : l <= 0.38 ? Strings.ThemeDescriber_Dark
                          : l >= 0.72 ? Strings.ThemeDescriber_Light : "";
            return Words(grayLight, warmCool, Strings.ThemeDescriber_Gray);
        }

        var lightWord = l switch
        {
            < 0.18 => Strings.ThemeDescriber_VeryDark,
            < 0.38 => Strings.ThemeDescriber_Dark,
            < 0.60 => Strings.ThemeDescriber_Medium,
            < 0.78 => Strings.ThemeDescriber_Light,
            _      => Strings.ThemeDescriber_Pale,
        };
        var satWord = chroma < 0.30 ? Strings.ThemeDescriber_Muted : chroma > 0.55 ? Strings.ThemeDescriber_Vivid : "";
        return Words(lightWord, satWord, HueName(h));
    }

    /// <summary>
    /// A color's words in the order the language puts them (lightness, then tinge or strength, then
    /// the color), leaving out the empty ones. The order is a resource, so a translation can change it.
    /// </summary>
    private static string Words(params string[] words)
    {
        var present = words.Where(w => w.Length > 0).ToArray();
        return present.Length switch
        {
            1 => present[0],
            2 => StringsHelper.Format(Strings.ThemeDescriber_TwoWords, present[0], present[1]),
            _ => StringsHelper.Format(Strings.ThemeDescriber_ThreeWords, present[0], present[1], present[2]),
        };
    }

    private static string HueName(double h)
    {
        h = ((h % 360) + 360) % 360;
        return h switch
        {
            < 15  => Strings.ThemeDescriber_Red,
            < 45  => Strings.ThemeDescriber_Orange,
            < 70  => Strings.ThemeDescriber_Yellow,
            < 95  => Strings.ThemeDescriber_YellowGreen,
            < 150 => Strings.ThemeDescriber_Green,
            < 175 => Strings.ThemeDescriber_Teal,
            < 200 => Strings.ThemeDescriber_Cyan,
            < 240 => Strings.ThemeDescriber_Blue,
            < 270 => Strings.ThemeDescriber_Indigo,
            < 300 => Strings.ThemeDescriber_Purple,
            < 330 => Strings.ThemeDescriber_Magenta,
            < 345 => Strings.ThemeDescriber_Pink,
            _     => Strings.ThemeDescriber_Red,
        };
    }

    private static (double H, double S, double L) ToHsl(byte r, byte g, byte b)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double l = (max + min) / 2.0;
        double h = 0, s = 0;
        double d = max - min;
        if (d > 1e-6)
        {
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == rd)      h = (gd - bd) / d + (gd < bd ? 6 : 0);
            else if (max == gd) h = (bd - rd) / d + 2;
            else                h = (rd - gd) / d + 4;
            h *= 60;
        }
        return (h, s, l);
    }

    // ── Nearest documented name (the CSS / X11 set WPF exposes) ──────────────────

    private static readonly Lazy<List<(string Name, byte R, byte G, byte B)>> NamedColors =
        new(BuildNamedColors);

    private static List<(string, byte, byte, byte)> BuildNamedColors()
    {
        var list = new List<(string, byte, byte, byte)>();
        foreach (var p in typeof(System.Windows.Media.Colors)
                     .GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            if (p.PropertyType != typeof(System.Windows.Media.Color))
                continue;
            var c = (System.Windows.Media.Color)p.GetValue(null)!;
            if (c.A == 0) continue; // skip Transparent
            list.Add((Spaced(p.Name), c.R, c.G, c.B));
        }
        return list;
    }

    private static string NearestName(byte r, byte g, byte b)
    {
        var best = "gray";
        double bestDist = double.MaxValue;
        foreach (var (name, cr, cg, cb) in NamedColors.Value)
        {
            // Redmean: a cheap perceptual RGB distance, better than plain Euclidean.
            double rmean = (r + (double)cr) / 2.0;
            double dr = r - cr, dg = g - cg, db = b - cb;
            double dist = (512 + rmean) * dr * dr / 256.0 + 4 * dg * dg + (767 - rmean) * db * db / 256.0;
            if (dist < bestDist)
            {
                bestDist = dist;
                best = name;
            }
        }
        return best;
    }

    /// <summary>"SteelBlue" → "Steel Blue".</summary>
    private static string Spaced(string pascal) =>
        Regex.Replace(pascal, "(?<=[a-z])(?=[A-Z])", " ");

    private static string Number(double value) =>
        value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="word"/> with "a" or "an" before it (capitalized on request). The choice by first
    /// letter is English's; a language without it gives the A and An strings the same text.
    /// </summary>
    private static string Article(string word, bool capital)
    {
        var vowel = word.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(word[0]));
        var template = (vowel, capital) switch
        {
            (true, true)   => Strings.ThemeDescriber_AnCapital,
            (true, false)  => Strings.ThemeDescriber_An,
            (false, true)  => Strings.ThemeDescriber_ACapital,
            (false, false) => Strings.ThemeDescriber_A,
        };
        return StringsHelper.Format(template, word);
    }
}
