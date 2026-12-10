using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Hosting;
using TheIdeaPlace.Editor;
using RichEditBox = Microsoft.UI.Xaml.Controls.RichEditBox;

namespace EditorTest;

/// <summary>
/// A window holding the Windows editor control (WinUI's RichEditBox) as it comes: none of the
/// editor's key handling, focus handling, document model or announcements. It is the native
/// control the editor is compared with. What a screen reader does here is what the platform
/// gives; a difference between this window and the editor is the editor's doing.
///
/// <para>Spell check is left on, which is the control's default. Sample content is put in with
/// the control's own features: a real table from RTF, a heading and a list through its paragraph
/// formatting.</para>
/// </summary>
internal sealed class StockWindow : Window
{
    private readonly StockHost _host = new();

    public StockWindow()
    {
        Title = "Stock Control - Editor Test";
        Width = 760;
        Height = 520;

        // A menu bar is reached with Alt or F10, never with Tab.
        var menu = new Menu { IsTabStop = false };
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(menu, System.Windows.Input.KeyboardNavigationMode.None);
        var sample = new MenuItem { Header = "_Sample" };
        sample.Items.Add(Item("_Table, heading and list", LoadSample));
        sample.Items.Add(Item("_Misspelled words", () => SetText("This sentense has two mispeled words in it.\rA second line with nothing wrong.\r")));
        sample.Items.Add(Item("_Empty", () => SetText(string.Empty)));
        menu.Items.Add(sample);
        var window = new MenuItem { Header = "_Window" };
        window.Items.Add(Item("_Close", Close));
        menu.Items.Add(window);

        var dock = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        dock.Children.Add(menu);
        dock.Children.Add(_host);
        Content = dock;
        Loaded += (_, _) => _host.Focus();
    }

    private static MenuItem Item(string header, Action run)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => run();
        return item;
    }

    private void SetText(string text)
    {
        _host.Editor.Document.SetText(TextSetOptions.None, text);
        _host.Focus();
    }

    /// <summary>
    /// A heading, a paragraph, a bulleted and a numbered list, and a two-by-two table, all made
    /// by the control itself.
    /// </summary>
    private void LoadSample()
    {
        const string rtf =
            @"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs22 " +
            @"Heading two\par " +
            @"Normal paragraph before the table.\par " +
            @"bullet one\par bullet two\par " +
            @"numbered one\par " +
            @"\trowd\cellx2400\cellx4800\intbl Name\cell Size\cell\row" +
            @"\trowd\cellx2400\cellx4800\intbl One\cell 12\cell\row" +
            @"\pard After the table.\par}";
        var document = _host.Editor.Document;
        document.SetText(TextSetOptions.FormatRtf, rtf);

        document.GetText(TextGetOptions.None, out string text);
        void Format(string paragraphText, Action<ITextParagraphFormat> apply)
        {
            int at = text.IndexOf(paragraphText, StringComparison.Ordinal);
            if (at < 0) return;
            apply(document.GetRange(at, at + paragraphText.Length).ParagraphFormat);
        }
        Format("Heading two", f => f.Style = ParagraphStyle.Heading2);
        Format("bullet one", f => f.ListType = MarkerType.Bullet);
        Format("bullet two", f => f.ListType = MarkerType.Bullet);
        Format("numbered one", f => f.ListType = MarkerType.Arabic);
        _host.Focus();
    }
}

/// <summary>The stock RichEditBox in a XAML island, with nothing added.</summary>
internal sealed class StockHost : HwndHost
{
    private DesktopWindowXamlSource? _source;
    private IntPtr _container;

    public RichEditBox Editor { get; }

    public StockHost()
    {
        // The one thing borrowed from the editor: starting the Windows App SDK in an unpackaged app.
        WinUiRuntime.EnsureStarted();
        Editor = new RichEditBox();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Editor, "Stock editor");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(Editor, "StockEditor");
        Focusable = true;
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _container = CreateWindowEx(0, "Static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
            0, 0, 100, 100, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_container == IntPtr.Zero) throw new InvalidOperationException("The stock editor's window could not be created.");
        _source = new DesktopWindowXamlSource();
        _source.Initialize(new WindowId((ulong)_container));
        _source.Content = Editor;
        Resize();
        return new HandleRef(this, _container);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _source?.Dispose();
        _source = null;
        DestroyWindow(hwnd.Handle);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Resize();
    }

    protected override void OnGotKeyboardFocus(System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Editor.Focus(Microsoft.UI.Xaml.FocusState.Keyboard);
    }

    private void Resize()
    {
        if (_source?.SiteBridge == null) return;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        _source.SiteBridge.MoveAndResize(new Windows.Graphics.RectInt32(0, 0,
            Math.Max(1, (int)(ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)(ActualHeight * dpi.DpiScaleY))));
    }

    private const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32")]
    private static extern bool DestroyWindow(IntPtr hwnd);
}
