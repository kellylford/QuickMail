using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Interop.UIAutomationClient;

namespace UiaInspect;

/// <summary>
/// Prints what a text control exposes through UI Automation. Read-only.
///
///   UiaInspect --window "title text" [--id AutomationId | --name "Name"] [--out file.txt]
///
/// Finds the first top-level window whose title contains the text, then the element with the
/// given AutomationId or Name inside it (or, with neither, the first element that has the Text
/// pattern), and reports the element, its subtree, and each paragraph of its text.
/// </summary>
internal static class Program
{
    private static readonly StringBuilder Out = new();
    private static IUIAutomation _uia = null!;

    [STAThread]
    private static int Main(string[] args)
    {
        string? window = null, id = null, name = null, outFile = null;
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--window": window = Next(); break;
                case "--id": id = Next(); break;
                case "--name": name = Next(); break;
                case "--out": outFile = Next(); break;
                default: Console.Error.WriteLine($"Unknown option {args[i]}."); return 2;
            }
        }
        if (window == null)
        {
            Console.Error.WriteLine("Usage: UiaInspect --window \"title text\" [--id AutomationId | --name \"Name\"] [--out file.txt]");
            return 2;
        }

        try
        {
            _uia = new CUIAutomation8();
            Run(window, id, name);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            Line($"Stopped: {ex.GetType().Name}: {ex.Message}");
        }

        Console.Write(Out.ToString());
        if (outFile != null) File.WriteAllText(outFile, Out.ToString(), new UTF8Encoding(false));
        return 0;
    }

    private static void Line(string text = "") => Out.AppendLine(text);

    private static void Run(string window, string? id, string? name)
    {
        var root = _uia.GetRootElement();
        var top = root.FindAll(TreeScope.TreeScope_Children, _uia.CreateTrueCondition());
        IUIAutomationElement? target = null;
        for (int i = 0; i < top.Length; i++)
        {
            var w = top.GetElement(i);
            if ((w.CurrentName ?? "").Contains(window, StringComparison.OrdinalIgnoreCase)) { target = w; break; }
        }
        if (target == null) { Line($"No window with \"{window}\" in its title."); return; }
        Line($"Window: \"{target.CurrentName}\" (class {target.CurrentClassName}, framework {target.CurrentFrameworkId})");

        IUIAutomationElement? element;
        if (id != null)
            element = target.FindFirst(TreeScope.TreeScope_Descendants, _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_AutomationIdPropertyId, id));
        else if (name != null)
            element = target.FindFirst(TreeScope.TreeScope_Descendants, _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_NamePropertyId, name));
        else
            element = target.FindFirst(TreeScope.TreeScope_Descendants, _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_IsTextPatternAvailablePropertyId, true));
        if (element == null) { Line("No matching element with text was found in that window."); return; }

        Line();
        Line("THE ELEMENT");
        Describe(element, "  ");
        Line("  Patterns: " + string.Join(", ", Patterns(element)));

        Line();
        Line("ITS SUBTREE (control types under it, three levels)");
        Subtree(element, 1, 3);

        var text = element.GetCurrentPattern(UIA_PatternIds.UIA_TextPatternId) as IUIAutomationTextPattern;
        if (text == null) { Line(); Line("The element has no Text pattern."); return; }

        Line();
        Line("ITS TEXT, PARAGRAPH BY PARAGRAPH");
        var doc = text.DocumentRange;
        var range = doc.Clone();
        range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, range, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
        string? previous = null;
        for (int n = 1; n <= 200; n++)
        {
            range.ExpandToEnclosingUnit(TextUnit.TextUnit_Paragraph);
            string content = (range.GetText(400) ?? "").TrimEnd('\r', '\n');
            string key = content + "|" + Bounds(range);
            if (n > 1 && key == previous) break;
            previous = key;
            Line($"Paragraph {n}: \"{Show(content)}\"");
            Attributes(range);
            Children(range);
            Runs(range);
            int moved = range.Move(TextUnit.TextUnit_Paragraph, 1);
            if (moved == 0) break;
        }
    }

    /// <summary>
    /// The paragraph's text as the control divides it by formatting: each stretch with one set of
    /// attributes. A mark on one word (bold, a link, a spelling error) shows here; on the whole
    /// paragraph it is only "mixed".
    /// </summary>
    private static void Runs(IUIAutomationTextRange paragraph)
    {
        var run = paragraph.Clone();
        run.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, run, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
        var shown = new List<string>();
        for (int i = 0; i < 40; i++)
        {
            run.ExpandToEnclosingUnit(TextUnit.TextUnit_Format);
            // Stop when the run has left the paragraph.
            if (run.CompareEndpoints(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, paragraph, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End) >= 0) break;
            string text = (run.GetText(120) ?? "").TrimEnd('\r', '\n');
            var marks = new List<string>();
            void Mark(int id, string label, Func<object?, string?> describe)
            {
                try
                {
                    var value = run.GetAttributeValue(id);
                    if (value == null || ReferenceEquals(value, _uia.ReservedNotSupportedValue)) return;
                    var d = describe(value);
                    if (d != null) marks.Add($"{label} {d}");
                }
                catch (COMException) { }
            }
            Mark(UIA_TextAttributeIds.UIA_FontWeightAttributeId, "weight", v => v is int w && w != 400 ? w.ToString(CultureInfo.InvariantCulture) : null);
            Mark(UIA_TextAttributeIds.UIA_IsItalicAttributeId, "italic", v => v is bool b && b ? "yes" : null);
            Mark(UIA_TextAttributeIds.UIA_FontNameAttributeId, "font", v => v as string);
            Mark(UIA_TextAttributeIds.UIA_AnnotationTypesAttributeId, "annotations", v => v is int[] a && a.Length > 0 ? string.Join(",", a.Select(Annotation)) : v is int n && n != 0 ? Annotation(n) : null);
            Mark(UIA_TextAttributeIds.UIA_LinkAttributeId, "link", v => "yes");
            shown.Add($"\"{Show(text)}\"" + (marks.Count > 0 ? " [" + string.Join("; ", marks) + "]" : ""));
            if (run.Move(TextUnit.TextUnit_Format, 1) == 0) break;
        }
        if (shown.Count > 1 || shown.Any(s => s.Contains('['))) Line("    Runs: " + string.Join("  |  ", shown));
    }

    private static string Bounds(IUIAutomationTextRange range)
    {
        try
        {
            var rects = range.GetBoundingRectangles();
            return rects is double[] d && d.Length >= 2 ? $"{d[0]:0},{d[1]:0}" : "";
        }
        catch (COMException) { return ""; }
    }

    private static string Show(string text) =>
        text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\v", "\\v").Replace("\t", "\\t").Replace(((char)0xFFFC).ToString(), "[object]");

    private static void Describe(IUIAutomationElement e, string indent)
    {
        Line($"{indent}Control type: {ControlType(e.CurrentControlType)} (localized: \"{e.CurrentLocalizedControlType}\")");
        Line($"{indent}Name: \"{e.CurrentName}\"");
        Line($"{indent}AutomationId: \"{e.CurrentAutomationId}\"   Class: {e.CurrentClassName}   Framework: {e.CurrentFrameworkId}");
        Line($"{indent}Help text: \"{e.CurrentHelpText}\"   Accelerator key: \"{e.CurrentAcceleratorKey}\"   Item status: \"{e.CurrentItemStatus}\"");
        var value = e.GetCurrentPattern(UIA_PatternIds.UIA_ValuePatternId) as IUIAutomationValuePattern;
        if (value != null)
        {
            string v = value.CurrentValue ?? "";
            Line($"{indent}Value: \"{Show(v.Length > 120 ? v[..120] + "…" : v)}\" (read-only: {value.CurrentIsReadOnly != 0})");
        }
    }

    private static IEnumerable<string> Patterns(IUIAutomationElement e)
    {
        (int Id, string Name)[] all =
        {
            (UIA_PatternIds.UIA_TextPatternId, "Text"), (UIA_PatternIds.UIA_TextPattern2Id, "Text2"),
            (UIA_PatternIds.UIA_TextEditPatternId, "TextEdit"), (UIA_PatternIds.UIA_ValuePatternId, "Value"),
            (UIA_PatternIds.UIA_TablePatternId, "Table"), (UIA_PatternIds.UIA_GridPatternId, "Grid"),
            (UIA_PatternIds.UIA_TableItemPatternId, "TableItem"), (UIA_PatternIds.UIA_GridItemPatternId, "GridItem"),
            (UIA_PatternIds.UIA_ScrollPatternId, "Scroll"), (UIA_PatternIds.UIA_LegacyIAccessiblePatternId, "LegacyIAccessible"),
            (UIA_PatternIds.UIA_AnnotationPatternId, "Annotation"), (UIA_PatternIds.UIA_StylesPatternId, "Styles"),
        };
        foreach (var (pid, pname) in all)
        {
            object? p = null;
            try { p = e.GetCurrentPattern(pid); } catch (COMException) { }
            if (p != null) yield return pname;
        }
    }

    private static void Subtree(IUIAutomationElement e, int depth, int max)
    {
        if (depth > max) return;
        IUIAutomationElementArray kids;
        try { kids = e.FindAll(TreeScope.TreeScope_Children, _uia.CreateTrueCondition()); }
        catch (COMException) { return; }
        if (depth == 1 && kids.Length == 0) Line("  (no child elements)");
        for (int i = 0; i < kids.Length && i < 40; i++)
        {
            var k = kids.GetElement(i);
            string patterns = string.Join(", ", Patterns(k).Where(p => p is "Table" or "Grid" or "TableItem" or "GridItem" or "Text"));
            Line($"{new string(' ', depth * 2)}{ControlType(k.CurrentControlType)} \"{Show(k.CurrentName ?? "")}\"" +
                 (patterns.Length > 0 ? $" [{patterns}]" : ""));
            Subtree(k, depth + 1, max);
        }
    }

    private static void Attributes(IUIAutomationTextRange range)
    {
        (int Id, string Name)[] wanted =
        {
            (UIA_TextAttributeIds.UIA_StyleIdAttributeId, "StyleId"),
            (UIA_TextAttributeIds.UIA_StyleNameAttributeId, "StyleName"),
            (UIA_TextAttributeIds.UIA_BulletStyleAttributeId, "BulletStyle"),
            (UIA_TextAttributeIds.UIA_FontWeightAttributeId, "FontWeight"),
            (UIA_TextAttributeIds.UIA_FontSizeAttributeId, "FontSize"),
            (UIA_TextAttributeIds.UIA_FontNameAttributeId, "FontName"),
            (UIA_TextAttributeIds.UIA_IsItalicAttributeId, "IsItalic"),
            (UIA_TextAttributeIds.UIA_UnderlineStyleAttributeId, "UnderlineStyle"),
            (UIA_TextAttributeIds.UIA_IndentationLeadingAttributeId, "IndentationLeading"),
            (UIA_TextAttributeIds.UIA_IndentationTrailingAttributeId, "IndentationTrailing"),
            (UIA_TextAttributeIds.UIA_IndentationFirstLineAttributeId, "IndentationFirstLine"),
            (UIA_TextAttributeIds.UIA_AnnotationTypesAttributeId, "AnnotationTypes"),
            (UIA_TextAttributeIds.UIA_IsReadOnlyAttributeId, "IsReadOnly"),
        };
        foreach (var (aid, aname) in wanted)
        {
            string shown;
            try { shown = Format(aname, range.GetAttributeValue(aid)); }
            catch (COMException ex) { shown = $"(error 0x{ex.HResult:X8})"; }
            Line($"    {aname}: {shown}");
        }
    }

    private static string Format(string name, object? value)
    {
        if (value == null) return "(none)";
        if (ReferenceEquals(value, _uia.ReservedNotSupportedValue)) return "(not supported)";
        if (ReferenceEquals(value, _uia.ReservedMixedAttributeValue)) return "(mixed within the paragraph)";
        if (value is int[] ints) return ints.Length == 0 ? "(empty)" : string.Join(", ", ints.Select(i => name == "AnnotationTypes" ? Annotation(i) : i.ToString(CultureInfo.InvariantCulture)));
        if (value is int n)
        {
            return name switch
            {
                "StyleId" => StyleId(n),
                "AnnotationTypes" => Annotation(n),
                _ => n.ToString(CultureInfo.InvariantCulture),
            };
        }
        if (value is double d) return d.ToString("0.##", CultureInfo.InvariantCulture);
        return $"\"{value}\"";
    }

    private static string StyleId(int id) => id switch
    {
        0 => "0 (none)",
        70001 => "70001 Heading1", 70002 => "70002 Heading2", 70003 => "70003 Heading3", 70004 => "70004 Heading4",
        70005 => "70005 Heading5", 70006 => "70006 Heading6", 70007 => "70007 Heading7", 70008 => "70008 Heading8",
        70009 => "70009 Heading9", 70010 => "70010 Title", 70011 => "70011 Subtitle", 70012 => "70012 Normal",
        70013 => "70013 Emphasis", 70014 => "70014 Quote", 70015 => "70015 BulletedList", 70016 => "70016 NumberedList",
        70017 => "70017 Custom",
        _ => id.ToString(CultureInfo.InvariantCulture),
    };

    private static string Annotation(int id) => id switch
    {
        60001 => "60001 SpellingError", 60002 => "60002 GrammarError", 60003 => "60003 Comment",
        _ => id.ToString(CultureInfo.InvariantCulture),
    };

    private static void Children(IUIAutomationTextRange range)
    {
        IUIAutomationElementArray kids;
        try { kids = range.GetChildren(); }
        catch (COMException) { return; }
        for (int i = 0; i < kids.Length && i < 20; i++)
        {
            var k = kids.GetElement(i);
            Line($"    Embedded object: {ControlType(k.CurrentControlType)}, name \"{Show(k.CurrentName ?? "")}\", patterns: {string.Join(", ", Patterns(k))}");
        }
    }

    private static string ControlType(int id) => id switch
    {
        50000 => "Button", 50004 => "Edit", 50006 => "Image", 50007 => "ListItem", 50008 => "List", 50020 => "Text",
        50025 => "Custom", 50026 => "Group", 50028 => "DataGrid", 50029 => "DataItem", 50030 => "Document",
        50032 => "Window", 50033 => "Pane", 50034 => "Header", 50035 => "HeaderItem", 50036 => "Table",
        50005 => "Hyperlink", 50014 => "ScrollBar", 50038 => "Separator",
        _ => id.ToString(CultureInfo.InvariantCulture),
    };
}
