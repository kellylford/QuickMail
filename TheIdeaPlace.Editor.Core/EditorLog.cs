using System;

namespace TheIdeaPlace.Editor;

/// <summary>
/// Where the editor writes its log lines. The editor is a self-contained component (#1124): it
/// does not know the app's log, so the app hands it one here, once, at startup. Until it does,
/// every call is a no-op, which is what a test process or an app with no log wants.
///
/// <para>Static because the editor's key handling is: keys are taken in the thread's message
/// filter, before any one editor instance is known.</para>
/// </summary>
public static class EditorLog
{
    /// <summary>A line worth keeping in a normal log.</summary>
    public static Action<string>? Sink { get; set; }

    /// <summary>A failure, with the exception that caused it.</summary>
    public static Action<string, Exception>? ErrorSink { get; set; }

    /// <summary>Detail wanted only while diagnosing (QuickMail's /debug).</summary>
    public static Action<string>? DebugSink { get; set; }

    /// <summary>
    /// Whether debug detail is being kept. Asked before building a debug line that costs
    /// something to build, such as one per key press.
    /// </summary>
    public static Func<bool>? DebugEnabledProbe { get; set; }

    internal static bool DebugEnabled => DebugEnabledProbe?.Invoke() ?? false;

    internal static void Write(string message) => Sink?.Invoke(message);

    internal static void Write(string message, Exception ex)
    {
        if (ErrorSink is { } sink) sink(message, ex);
        else Sink?.Invoke($"{message}: {ex.GetType().Name}: {ex.Message}");
    }

    internal static void Debug(string message) => DebugSink?.Invoke(message);
}
