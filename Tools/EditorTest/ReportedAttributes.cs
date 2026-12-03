using System.Globalization;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace EditorTest;

/// <summary>
/// Reads, as a UI Automation client, what the editor reports for the text at the caret: the
/// attributes that carry structure (style id, style name, bullet style) and a few others for
/// comparison. This is the request an assistive technology makes, answered by whatever
/// provider the control hands a client. It shows what is reported and nothing about what any
/// one screen reader does with it.
///
/// <para>It has to be asked from outside the control. Asked in process, WinUI's own automation
/// peer has no text pattern to give: the text provider is the rich edit control's, and WinUI
/// hands that to clients itself. And it must not be asked on the UI thread, which is the
/// thread that answers.</para>
/// </summary>
internal static class ReportedAttributes
{
    private const int TextPatternId = 10014;
    private const int AutomationIdPropertyId = 30011;

    private static readonly (string Name, int Id)[] Attributes =
    [
        ("StyleId", 40034), ("StyleName", 40033), ("BulletStyle", 40002),
        ("FontName", 40005), ("FontSize", 40006), ("FontWeight", 40007),
        ("IndentationLeading", 40011), ("IndentationTrailing", 40012),
    ];

    /// <summary>Asks on a thread of its own, and gives the answer or what went wrong as text.</summary>
    public static Task<string> ReadAsync(IntPtr window, string editorAutomationId) =>
        Task.Run(() =>
        {
            try
            {
                return Read(window, editorAutomationId);
            }
#pragma warning disable CA1031 // a test read: whatever goes wrong is shown as the answer
            catch (Exception ex)
#pragma warning restore CA1031
            {
                return $"could not be read: {ex.GetType().Name}: {ex.Message}";
            }
        });

    private static string Read(IntPtr window, string editorAutomationId)
    {
        var automation = new CUIAutomation8();
        var root = automation.ElementFromHandle(window);
        var editor = root.FindFirst(TreeScope.TreeScope_Descendants,
            automation.CreatePropertyCondition(AutomationIdPropertyId, editorAutomationId));
        if (editor == null) return $"no element with the id {editorAutomationId}";
        if (editor.GetCurrentPattern(TextPatternId) is not IUIAutomationTextPattern text)
            return "the editor gives a client no text pattern";
        var selection = text.GetSelection();
        if (selection == null || selection.Length == 0) return "the editor gives no selection or caret range";
        var range = selection.GetElement(0).Clone();
        // A caret is an empty range. The character it is on is what a reader of attributes asks about.
        if (range.CompareEndpoints(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, range,
                TextPatternRangeEndpoint.TextPatternRangeEndpoint_End) == 0)
            range.ExpandToEnclosingUnit(TextUnit.TextUnit_Character);

        var parts = new List<string>();
        foreach (var (name, id) in Attributes)
        {
            object value = range.GetAttributeValue(id);
            string shown;
            if (value == null) shown = "(null)";
            else if (SameComObject(value, automation.ReservedNotSupportedValue)) shown = "not supported";
            else if (SameComObject(value, automation.ReservedMixedAttributeValue)) shown = "mixed";
            else if (value is string s) shown = $"\"{s}\"";
            else if (value is IFormattable f) shown = f.ToString(null, CultureInfo.InvariantCulture);
            // Not the "not supported" answer, which is recognized above: a COM object this
            // reader has no name for. It is shown as that, so that a record of "not supported"
            // cannot hide the control starting to report something.
            else shown = value.GetType().Name is "__ComObject" ? "unrecognized COM object" : value.GetType().Name;
            parts.Add($"{name}={shown}");
        }
        return string.Join(", ", parts);
    }

    /// <summary>
    /// True when two values are the same COM object. UI Automation's "not supported" and
    /// "mixed" answers are each one object, known by which object it is; the two wrappers .NET
    /// holds for it are compared by the object behind them, not by being the same wrapper.
    /// </summary>
    private static bool SameComObject(object value, object reserved)
    {
        if (ReferenceEquals(value, reserved)) return true;
        if (!Marshal.IsComObject(value) || !Marshal.IsComObject(reserved)) return false;
        IntPtr first = Marshal.GetIUnknownForObject(value), second = Marshal.GetIUnknownForObject(reserved);
        try { return first == second; }
        finally
        {
            Marshal.Release(first);
            Marshal.Release(second);
        }
    }
}
