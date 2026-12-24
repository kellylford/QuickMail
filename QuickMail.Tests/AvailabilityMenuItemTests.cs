using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using QuickMail.Controls;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// A menu item that is unavailable as a native one is (#1478): reported so, reached by the arrow keys, and
/// doing nothing when chosen. The keys themselves are pressed in <see cref="MouseClickInputTests"/>.
/// </summary>
[Collection("WpfTests")]
public class AvailabilityMenuItemTests
{
    [StaFact]
    public void AnUnavailableItemIsReportedAsNotEnabledAndCanStillTakeFocus()
    {
        var item = new AvailabilityMenuItem { Header = "_Reply", IsUnavailable = true };
        var plain = new MenuItem { Header = "_Reply" };

        var peer = UIElementAutomationPeer.CreatePeerForElement(item);
        var native = UIElementAutomationPeer.CreatePeerForElement(plain);

        Assert.False(peer.IsEnabled());
        Assert.True(item.IsEnabled);          // what the arrow keys go by
        Assert.True(peer.IsKeyboardFocusable());
        // Everything else is what WPF's own item reports; the name is the label alone.
        Assert.Equal("Reply", peer.GetName());
        Assert.Equal(native.GetAutomationControlType(), peer.GetAutomationControlType());
        Assert.Equal(native.GetClassName(), peer.GetClassName());
        Assert.Equal(native.GetHelpText(), peer.GetHelpText());
        Assert.Equal(native.GetItemStatus(), peer.GetItemStatus());

        item.IsUnavailable = false;
        Assert.True(peer.IsEnabled());
    }

    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChoosingItDoesNothingOnlyWhileItIsUnavailable(bool unavailable)
    {
        var ran = new RanCommand();
        var clicks = 0;
        var item = new Clickable { Header = "_Watch", IsCheckable = true, Command = ran, IsUnavailable = unavailable };
        item.Click += (_, _) => clicks++;
        var closes = 0;   // PreviewClick is what a menu closes on
        item.AddHandler(PreviewClickEvent(), new RoutedEventHandler((_, _) => closes++));

        item.Choose();
        Drain();

        var expected = unavailable ? 0 : 1;
        Assert.Equal(expected, clicks);
        Assert.Equal(expected, ran.Count);
        Assert.Equal(expected, closes);
        Assert.Equal(!unavailable, item.IsChecked);
    }

    [StaFact]
    public void AutomationCannotChooseAnUnavailableItem()
    {
        var item = new AvailabilityMenuItem { Header = "_Reply", IsUnavailable = true };
        var toggle = new AvailabilityMenuItem { Header = "_Watch", IsCheckable = true, IsUnavailable = true };

        Assert.Throws<ElementNotEnabledException>(() =>
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(item).GetPattern(PatternInterface.Invoke)).Invoke());
        Assert.Throws<ElementNotEnabledException>(() =>
            ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(toggle).GetPattern(PatternInterface.Toggle)).Toggle());
        Assert.False(toggle.IsChecked);
    }

    [StaFact]
    public void ACommandThatCannotRunDoesNotTakeTheItemOutOfTheArrowKeysReach()
    {
        var command = new RanCommand { Can = false };
        Assert.False(new MenuItem { Command = command }.IsEnabled);   // the behavior being replaced
        Assert.True(new AvailabilityMenuItem { Command = command }.IsEnabled);
    }

    /// <summary>With the themed styles, and with only the ones left under a contrast theme.</summary>
    [StaTheory]
    [InlineData("AccessibleStyles")]
    [InlineData("AccessibleStyles", "ThemedControls")]
    public void AnUnavailableItemIsDimmedByTheSharedStyle(params string[] dictionaries)
    {
        var disabled = new SolidColorBrush(Color.FromRgb(0x12, 0x34, 0x56));
        var host = new Menu();
        foreach (var name in dictionaries)
            host.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"pack://application:,,,/QuickMail;component/Styles/{name}.xaml", UriKind.Absolute) });
        host.Resources["Theme.TextDisabled"] = disabled;
        var item = new AvailabilityMenuItem { Header = "_Reply" };
        var plain = new MenuItem { Header = "_Reply" };
        host.Items.Add(item);
        host.Items.Add(plain);

        Assert.Same(plain.Style, item.Style);   // the same look as every other item
        item.IsUnavailable = true;
        Assert.Same(disabled, item.Foreground);
        item.IsUnavailable = false;
        Assert.NotSame(disabled, item.Foreground);
    }

    /// <summary>A new Message menu item needs a condition of its own, or it says nothing when it can't act.</summary>
    [Fact]
    public void EveryMessageMenuItemHasItsOwnState()
    {
        var menu = XDocument.Load(Path.Combine(RepoRoot(), "QuickMail", "Views", "MainWindow.xaml")).Descendants()
            .Single(e => e.Name.LocalName == "MenuItem" && (string?)e.Attribute("Header") == "_Message");
        var items = menu.Elements().Where(e => e.Name.LocalName != "Separator").ToList();

        Assert.Equal(21, items.Count);
        var used = new HashSet<string>(StringComparer.Ordinal);
        Assert.All(items, item =>
        {
            Assert.Equal("AvailabilityMenuItem", item.Name.LocalName);
            var bound = Regex.Match((string?)item.Attribute("IsUnavailable") ?? "", @"^\{Binding MessageMenu\.(\w+)\}$");
            Assert.True(bound.Success, $"{(string?)item.Attribute("Header")} is not bound to a state");
            used.Add(bound.Groups[1].Value);
        });
        Assert.Equal(typeof(MessageMenuState).GetProperties().Where(p => p.PropertyType == typeof(bool)).Select(p => p.Name).Order(), used.Order());
    }

    private static RoutedEvent PreviewClickEvent() =>
        EventManager.GetRoutedEventsForOwner(typeof(MenuItem)).Single(e => e.Name == "PreviewClick");

    private static void Drain() =>
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "QuickMail", "Views", "MainWindow.xaml"))) return dir.FullName;
        throw new InvalidOperationException("The repository was not found from " + AppContext.BaseDirectory);
    }

    private sealed class Clickable : AvailabilityMenuItem
    {
        public void Choose() => OnClick();
    }

    private sealed class RanCommand : ICommand
    {
        public int Count { get; private set; }
        public bool Can { get; init; } = true;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => Can;
        public void Execute(object? parameter) => Count++;
    }
}
