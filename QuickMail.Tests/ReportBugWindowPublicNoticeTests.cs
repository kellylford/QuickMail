using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Report a Bug files a public GitHub issue (#1108). The window has to say so where a keyboard
/// user meets it before Send: on screen, in the preview's label (its accessible name), and in the
/// preview's help text, with the preview in the Tab order between the fields and Send. Read from
/// the real automation peers and the real Tab traversal, never from the XAML text.
/// </summary>
[Collection("WpfTests")]
public class ReportBugWindowPublicNoticeTests
{
    private const string PreviewLabelText = "Preview — exactly what will be sent, publicly:";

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

    [Fact]
    public void Notice_SaysPublicGitHubIssue_AndWarnsAgainstPersonalDetails()
    {
        var notice = ReportBugViewModel.PublicNotice;
        Assert.Contains("public issue on GitHub", notice, StringComparison.Ordinal);
        Assert.Contains("anyone can read", notice, StringComparison.Ordinal);
        Assert.Contains("email addresses", notice, StringComparison.Ordinal);
        Assert.Contains("names", notice, StringComparison.Ordinal);
        Assert.Contains("message content", notice, StringComparison.Ordinal);
    }

    [StaFact]
    public void Notice_IsVisibleText_AbovePreview()
    {
        var window = ShowWindow();
        try
        {
            var notice = Named<TextBlock>(window, "PublicNoticeText");
            Assert.Equal(ReportBugViewModel.PublicNotice, notice.Text);
            Assert.True(notice.IsVisible, "The public notice is not visible.");
            // Plain text: a screen reader reads it as text in the window, not as a control.
            Assert.Equal(ReportBugViewModel.PublicNotice, Peer(notice).GetName());
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void Preview_IsLabelledByThePublicLabel_AndCarriesTheNoticeAsHelpText()
    {
        var window = ShowWindow();
        try
        {
            var preview = Named<TextBox>(window, "PreviewBox");
            var label = Named<Label>(window, "PreviewLabel");

            Assert.Same(preview, label.Target);
            Assert.Same(label, AutomationProperties.GetLabeledBy(preview));
            Assert.Equal(PreviewLabelText, SettledName(label));
            Assert.Equal(PreviewLabelText, SettledName(preview));

            // The name stays the visible label; the notice is the description, not stuffed into the name.
            Assert.Equal(string.Empty, AutomationProperties.GetName(preview));
            Assert.Equal(ReportBugViewModel.PublicNotice, Peer(preview).GetHelpText());
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void TabOrder_ReachesPreviewAfterTheFields_AndBeforeSend()
    {
        var window = ShowWindow();
        try
        {
            TabOrderWalker.StartAt(window, Named<TextBox>(window, "SummaryBox"), "SummaryBox");
            var stops = TabOrderWalker.Walk(window);

            var steps = stops.IndexOf("Steps to reproduce");
            var preview = stops.IndexOf("PreviewBox");
            var send = stops.IndexOf("SendButton");
            var order = string.Join(" → ", stops);

            Assert.True(steps >= 0, $"Steps to reproduce is not in the Tab order: {order}");
            Assert.True(preview == steps + 1, $"Preview does not follow the last field: {order}");
            Assert.True(send == preview + 1, $"Send does not follow the preview: {order}");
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
            // The window's own name is its title, not the notice.
            Assert.Equal("Report a Bug - QuickMail", AutomationProperties.GetName(window));
        }
        finally { window.Close(); }
    }
}
