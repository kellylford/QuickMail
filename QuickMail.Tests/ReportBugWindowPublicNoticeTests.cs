using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Report a Bug files public GitHub issues (#1108). The window has to say so where a keyboard user
/// meets it: first in the window's reading order, as the help text of Summary (focused when the
/// window opens) and of the preview (passed on the way to Send). Read from the real automation
/// peers, the real Tab traversal and the real access-key routing, never from the XAML text.
/// </summary>
[Collection("WpfTests")]
public class ReportBugWindowPublicNoticeTests
{
    private const string PreviewLabelText = "Preview — exactly what will be sent:";

    private static readonly string[] ForwardOrder =
    [
        "What happened", "What you expected", "Steps to reproduce",
        "PreviewBox", "SendButton", "CopyAndOpenButton", "CancelButton",
    ];

    private static ReportBugWindow ShowWindow()
    {
        WpfTestHost.EnsureApplication();
        var window = new ReportBugWindow(new StubBugReportService())
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Show();
        window.UpdateLayout();
        TabOrderWalker.Drain();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : class
    {
        var element = window.FindName(name) as T;
        Assert.True(element is not null, $"{name} is missing from ReportBugWindow.");
        return element!;
    }

    private static AutomationPeer Peer(UIElement element)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(element);
        Assert.NotNull(peer);
        return peer;
    }

    /// <summary>The name after ElementName bindings settle (they resolve asynchronously; see Pop3DialogTests).</summary>
    private static string SettledName(UIElement element)
    {
        var name = string.Empty;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            name = Peer(element).GetName();
            if (!string.IsNullOrEmpty(name)) return name;
            TabOrderWalker.Drain();
        }
        return name;
    }

    /// <summary>The window's automation tree flattened in document order, as a screen reader reads it.</summary>
    private static List<string> ReadingOrder(Window window)
    {
        var order = new List<string>();
        void Visit(AutomationPeer peer)
        {
            var children = peer.GetChildren();
            if (children is null) return;
            foreach (var child in children)
            {
                order.Add(child.GetAutomationId() is { Length: > 0 } id ? id : child.GetName());
                Visit(child);
            }
        }
        Visit(Peer(window));
        return order;
    }

    [StaFact]
    public void Notice_IsVisible_AndFirstInTheReadingOrder()
    {
        var window = ShowWindow();
        try
        {
            var notice = Named<TextBlock>(window, "PublicNoticeText");
            Assert.True(notice.IsVisible, "The public notice is not visible.");
            Assert.Equal(ReportBugViewModel.PublicNotice, Peer(notice).GetName());

            var order = ReadingOrder(window);
            var noticeAt = order.IndexOf("PublicNoticeText");
            var summaryAt = order.IndexOf("SummaryBox");
            var described = string.Join(" | ", order);
            Assert.True(noticeAt >= 0, $"The notice is not in the automation tree: {described}");
            Assert.True(summaryAt > noticeAt, $"The notice does not come before Summary: {described}");
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Notice_IsTheHelpTextOfTheControlFocusedOnOpen()
    {
        var window = ShowWindow();
        try
        {
            var summary = Named<TextBox>(window, "SummaryBox");
            Assert.Same(summary, FocusManager.GetFocusedElement(window));

            var peer = Peer(summary);
            Assert.Equal("Summary", peer.GetName());
            Assert.Equal(ReportBugViewModel.PublicNotice, peer.GetHelpText());
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Preview_IsLabelledByItsLabel_AndCarriesTheNoticeAsHelpText()
    {
        var window = ShowWindow();
        try
        {
            var preview = Named<TextBox>(window, "PreviewBox");
            var label = Named<Label>(window, "PreviewLabel");

            Assert.Same(label, AutomationProperties.GetLabeledBy(preview));
            Assert.Equal(PreviewLabelText, SettledName(label));
            Assert.Equal(PreviewLabelText, SettledName(preview));
            Assert.Equal(ReportBugViewModel.PublicNotice, Peer(preview).GetHelpText());
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void AltP_IsOnlyThePreviewLabel_AndMovesFocusToThePreview()
    {
        var window = ShowWindow();
        try
        {
            var owners = AccessKeyOwners(window, 'P');
            Assert.Equal(["PreviewLabel"], owners);

            // The same routing WPF uses for Alt+P: the label answers AccessKeyPressed with its
            // Target, and the access key is then delivered to that target, which takes focus.
            var label = Named<Label>(window, "PreviewLabel");
            var pressed = new AccessKeyPressedEventArgs("P");
            label.RaiseEvent(pressed);
            var preview = Named<TextBox>(window, "PreviewBox");
            Assert.Same(preview, pressed.Target);

            TabOrderWalker.StartAt(window, Named<TextBox>(window, "SummaryBox"), "SummaryBox");
            DeliverAccessKey((UIElement)pressed.Target!, "P");
            TabOrderWalker.Drain();
            Assert.Same(preview, FocusManager.GetFocusedElement(window));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TabOrder_PassesThePreviewBetweenTheFieldsAndSend()
    {
        var window = ShowWindow();
        try
        {
            TabOrderWalker.StartAt(window, Named<TextBox>(window, "SummaryBox"), "SummaryBox");
            var stops = TabOrderWalker.Walk(window);
            Assert.True(stops.Count >= ForwardOrder.Length, $"Tab order too short: {string.Join(" → ", stops)}");
            Assert.Equal(ForwardOrder, stops.Take(ForwardOrder.Length));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ShiftTab_IsTheExactReverse()
    {
        var window = ShowWindow();
        try
        {
            TabOrderWalker.StartAt(window, Named<Button>(window, "CancelButton"), "CancelButton");
            var stops = TabOrderWalker.WalkBackward(window);
            var expected = Enumerable.Reverse(ForwardOrder).Skip(1).Append("SummaryBox").ToArray();
            Assert.True(stops.Count >= expected.Length, $"Shift+Tab order too short: {string.Join(" → ", stops)}");
            Assert.Equal(expected, stops.Take(expected.Length));
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Controls_KeepShortLabelNames()
    {
        var window = ShowWindow();
        try
        {
            Assert.Equal("Summary", Peer(Named<TextBox>(window, "SummaryBox")).GetName());
            Assert.Equal("Send", Peer(Named<Button>(window, "SendButton")).GetName());
            Assert.Equal("Copy report and open GitHub", Peer(Named<Button>(window, "CopyAndOpenButton")).GetName());
            Assert.Equal("Report a Bug - QuickMail", Peer(window).GetName());
        }
        finally { window.Close(); }
    }

    /// <summary>Names of the buttons and labels in the window whose access key is <paramref name="letter"/>.</summary>
    private static List<string> AccessKeyOwners(Window window, char letter)
    {
        var owners = new List<string>();
        var queue = new Queue<DependencyObject>([window]);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            if (d is ContentControl { Content: string text } cc and (Button or Label))
            {
                var i = text.IndexOf('_', StringComparison.Ordinal);
                if (i >= 0 && i < text.Length - 1 && char.ToUpperInvariant(text[i + 1]) == letter)
                    owners.Add(cc.Name);
            }
            for (var c = 0; c < VisualTreeHelper.GetChildrenCount(d); c++)
                queue.Enqueue(VisualTreeHelper.GetChild(d, c));
        }
        return owners;
    }

    /// <summary>Calls the protected <c>UIElement.OnAccessKey</c>, as AccessKeyManager does for the routed target.</summary>
    private static void DeliverAccessKey(UIElement target, string key)
    {
        var onAccessKey = typeof(UIElement).GetMethod("OnAccessKey", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("UIElement.OnAccessKey not found");
        var ctor = typeof(AccessKeyEventArgs).GetConstructor(
                BindingFlags.NonPublic | BindingFlags.Instance, binder: null,
                types: [typeof(string), typeof(bool), typeof(bool)], modifiers: null)
            ?? throw new InvalidOperationException("AccessKeyEventArgs ctor not found");
        onAccessKey.Invoke(target, [ctor.Invoke([key, false, true])]);
    }
}
