using System.IO;
using System.Windows;
using TheIdeaPlace.Editor;

namespace EditorTest;

/// <summary>
/// Editor Test. Arguments: <c>/debug</c> writes a log (editortest.log) in the folder given by
/// <c>--profileDir &lt;folder&gt;</c>, or beside the exe; <c>--stock</c> opens the stock control
/// window at start.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string folder = AppContext.BaseDirectory;
        bool debug = false, stock = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "/debug") debug = true;
            else if (args[i] == "--stock") stock = true;
            else if (args[i] == "--profileDir" && i + 1 < args.Length) folder = args[++i];
        }

        if (debug)
        {
            Directory.CreateDirectory(folder);
            string log = Path.Combine(folder, "editortest.log");
            object gate = new();
            void Write(string line)
            {
                lock (gate) File.AppendAllText(log, $"{line}  [{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}]{Environment.NewLine}");
            }
            EditorLog.Sink = Write;
            EditorLog.ErrorSink = (message, ex) => Write($"[ERROR] {message}: {ex.GetType().Name}: {ex.Message}");
            EditorLog.DebugSink = line => Write("[DEBUG] " + line);
            EditorLog.DebugEnabledProbe = () => true;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            EditorLog.ErrorSink?.Invoke("Unhandled error", e.Exception);
            MessageBox.Show($"{e.Exception.GetType().Name}: {e.Exception.Message}", "Editor Test", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
        var window = new MainWindow();
        if (stock) window.Loaded += (_, _) => window.OpenStockWindow();
        int code = app.Run(window);
        if (WinUiRuntime.IsStarted) WinUiRuntime.Shutdown();
        return code;
    }
}
