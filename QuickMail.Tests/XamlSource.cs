using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using QuickMail.Resources;

namespace QuickMail.Tests;

/// <summary>
/// Reads source files for tests that check XAML text, with each <c>{x:Static res:Strings.Key}</c>
/// put back as the English it stands for (#1313).
///
/// <para>Tests check menu access keys, screen reader names and headers by reading the XAML. Once a
/// window's text moves to Strings.resx, the XAML holds only references: a test looking for
/// <c>Header="Fol_der"</c> would fail, and a test checking that access keys are unique would find
/// none and pass without checking anything. Reading through here keeps those tests checking the
/// text a user actually gets in English. Any file that is not .xaml is read unchanged.</para>
///
/// <para>LocalizationTests reads XAML directly instead: its scan has to see the references.</para>
/// </summary>
internal static partial class XamlSource
{
    [GeneratedRegex(@"\{x:Static res:Strings\.(\w+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex StringsReference();

    public static string ReadAllText(string path) => Resolve(path, File.ReadAllText(path));

    public static XDocument Load(string path) => XDocument.Parse(ReadAllText(path));

    public static XDocument Load(string path, LoadOptions options) => XDocument.Parse(ReadAllText(path), options);

    /// <summary>The XAML text with every Strings reference replaced by its English, escaped for an
    /// attribute value.</summary>
    public static string ResolveXaml(string xaml) =>
        StringsReference().Replace(xaml, m =>
        {
            var english = Strings.ResourceManager.GetString(m.Groups[1].Value, CultureInfo.InvariantCulture)
                ?? throw new InvalidDataException($"Strings.resx has no {m.Groups[1].Value}.");
            // Only what a double-quoted attribute needs, so the text reads as it was typed in the XAML.
            return english.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;");
        });

    private static string Resolve(string path, string text) =>
        path.EndsWith(".xaml", System.StringComparison.OrdinalIgnoreCase) ? ResolveXaml(text) : text;
}
