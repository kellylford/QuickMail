using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Regression guard for a whole class of accessibility bug: WPF reads a data-bound
/// ComboBox/ListBox/ListView item's UIA Name from <c>item.ToString()</c> — NOT from
/// <c>DisplayMemberPath</c>, which only drives the visual. So an item type bound into
/// a Selector must override <c>ToString()</c> to its display text, or a screen reader
/// reads the fully-qualified type name (plain class) or record punctuation
/// (<c>"ThemeOption { Id = ..., Name = ... }"</c>). The theme ComboBox shipped with
/// exactly that record bug; these tests lock the fix and cover every item type the app
/// binds into a Selector so a new one can't silently reintroduce it.
/// </summary>
// Part of the WpfTests collection so it never runs concurrently with another WPF/STA test.
// This class creates and Show()s a real Window on its own STA thread; running it in parallel
// with the other STA tests means two STA threads can own live WPF windows at once, which is
// the concurrency that produces the intermittent HwndSubclass teardown crash and focus-
// navigation flakes (issue #211).
[Collection("WpfTests")]
public class SelectorItemAccessibilityTests
{
    /// <summary>
    /// MainWindow's item container styles use <c>BasedOn="{StaticResource {x:Type ListViewItem}}"</c>,
    /// which resolves against the implicit styles in ThemedControls — merged at runtime by
    /// ThemeService before the first window is created. Without them the XAML fails to parse with
    /// "Cannot find resource named 'System.Windows.Controls.ListViewItem'".
    /// </summary>
    /// <summary>The shared host owns the Application (issue #211); this suite additionally needs
    /// ThemedControls, or the XAML fails to parse with "Cannot find resource named
    /// 'System.Windows.Controls.ListViewItem'".</summary>
    private static void EnsureThemedApplication() =>
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");

    // End-to-end: the actual reported control. Reads the real UIA item peer names a
    // screen reader would speak — this is what the reviews never checked.
    [StaFact]
    public void ThemeComboBox_ItemPeerNames_AreCleanDisplayNames()
    {
        var combo = new ComboBox
        {
            DisplayMemberPath = "Name",
            ItemsSource = new List<SettingsViewModel.ThemeOption>
            {
                new("system", "System"),
                new("parchment", "Parchment"),
                new("dark", "Parchment Dark"),
            },
        };
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Width = 200, Height = 100, Content = combo,
        };
        window.Show();
        try
        {
            combo.IsDropDownOpen = true;
            combo.UpdateLayout();
            DrainDispatcher(); // let item containers / peers realize before reading names

            // GetChildren() also surfaces the ComboBox's editable/selection chrome peers (e.g. a
            // TextBoxAutomationPeer with no name), and whether those are realized is load-dependent —
            // in isolation only the item peers appear, but under CPU pressure from the parallel suite
            // an empty-named TextBox peer is realized at index 0 too. Filter to the item peers (the
            // elements a screen reader announces when navigating the list) so the assertion is stable
            // and still catches a leaked type-name / record-dump ToString on any item.
            var names = (UIElementAutomationPeer.CreatePeerForElement(combo).GetChildren() ?? new List<AutomationPeer>())
                .OfType<ListBoxItemAutomationPeer>()
                .Select(p => p.GetName())
                .ToList();
            Assert.Equal(new[] { "System", "Parchment", "Parchment Dark" }, names);
        }
        finally { window.Close(); }
    }

    // Forward's attachment dialog: the list is named, and its item is the file rather than the type name.
    [StaFact]
    public void ForwardAttachmentDialog_ListAndItemPeerNames_AreTheAttachments()
    {
        EnsureThemedApplication();
        var attachment = new AttachmentModel { FileName = "report.pdf", FileSize = 4096 };
        var vm = new ForwardAttachmentDialogViewModel([attachment]);
        var window = new ForwardAttachmentDialogWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            DrainDispatcher();
            var list = window.FindName("AttachmentList") as ItemsControl;
            Assert.NotNull(list);
            var peer = UIElementAutomationPeer.CreatePeerForElement(list);
            Assert.NotNull(peer);

            Assert.Equal("Attachments", peer.GetName());
            var names = (peer.GetChildren() ?? new List<AutomationPeer>())
                .OfType<ItemAutomationPeer>().Select(p => p.GetName()).ToList();
            Assert.Equal(new[] { $"report.pdf, {attachment.FileSizeDisplay}" }, names);
        }
        finally { window.Close(); }
    }

    // The Sounds tab's three lists, read the way a screen reader reads them (#912).
    [StaFact]
    public void SoundsTab_ItemPeerNames_AreCleanDisplayNames()
    {
        EnsureThemedApplication();
        var vm = new SettingsViewModel(new StubConfigService(), new StubCommandRegistry());
        var window = new SettingsDialog(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var list = window.FindName("SoundEventList") as ListBox;
            Assert.NotNull(list);
            DependencyObject? parent = list;
            while (parent is not null and not TabItem) parent = LogicalTreeHelper.GetParent(parent);
            var tab = parent as TabItem;
            Assert.NotNull(tab);
            tab.IsSelected = true;
            window.UpdateLayout();
            DrainDispatcher();

            List<string> Names(ItemsControl control) =>
                (UIElementAutomationPeer.CreatePeerForElement(control).GetChildren() ?? new List<AutomationPeer>())
                    .OfType<ListBoxItemAutomationPeer>().Select(p => p.GetName()).ToList();

            Assert.Contains("Message sent: Sent", Names(list));

            foreach (var (name, expected) in new[] { ("SoundVolumeCombo", "40%"), ("SoundSchemeCombo", "Soft bell"), ("SoundChoiceCombo", "Arrived") })
            {
                var combo = window.FindName(name) as ComboBox;
                Assert.NotNull(combo);
                combo.IsDropDownOpen = true;
                combo.UpdateLayout();
                DrainDispatcher();
                Assert.Contains(expected, Names(combo));
                combo.IsDropDownOpen = false;
            }
        }
        finally { window.Close(); }
    }

    // Pumps the STA dispatcher until all queued work down to SystemIdle priority (layout,
    // container generation, peer realization) has run.
    private static void DrainDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    // Cheap, fast guard on the item types themselves: their ToString() must be display
    // text — never the default type name or record "{ ... }" punctuation. If a new
    // Selector-bound type is added without a ToString override, add it here.
    [Fact]
    public void BoundItemTypes_ToString_IsDisplayText()
    {
        Assert.Equal("Quill", new SettingsViewModel.ThemeOption("quill", "Quill").ToString());
        Assert.Equal("My View", new SavedView { Name = "My View" }.ToString());
        Assert.Equal("Greeting", new MessageTemplate { Title = "Greeting" }.ToString());
        Assert.Equal("Spam rule", new MailRule { Name = "Spam rule" }.ToString());
        Assert.Equal("Work", new AccountModel { AccountName = "Work" }.ToString());
        // Message list rows: what's read before RowSpeech's binding has produced a name (#928).
        Assert.Equal("unread. Priya Shah. Budget review",
            new MailMessageSummary { From = "Priya Shah", Subject = "Budget review", IsRead = false }.ToString());
        Assert.Equal("Priya Shah. Budget review",
            new MailMessageSummary { From = "Priya Shah", Subject = "Budget review", IsRead = true }.ToString());
        Assert.Equal("Message", new MailMessageSummary { IsRead = true }.ToString());
        Assert.Equal("Priya Shah", new MailMessageSummary { From = "Priya Shah", Subject = " ", IsRead = true }.ToString());
        Assert.Equal("Budget review", new MailMessageSummary { Subject = "Budget review", IsRead = true }.ToString());
        var rowMessage = new MailMessageSummary { From = "Priya Shah", Subject = "Budget review" };
        Assert.Equal("Budget review", new ConversationGroup { NormalizedSubject = "budget review", Messages = [rowMessage] }.ToString());
        Assert.Equal("budget review", new ConversationGroup { NormalizedSubject = "budget review" }.ToString());
        Assert.Equal("Conversation", new ConversationGroup().ToString());
        Assert.Equal("Priya Shah", new SenderGroup { SenderKey = "Priya Shah", Messages = [rowMessage] }.ToString());
        Assert.Equal("Group", new SenderGroup().ToString());
        // Sounds tab in Settings (#912).
        Assert.Equal("Arrived", new SoundChoice("builtin:arrived", "Arrived").ToString());
        Assert.Equal("40%", new SoundVolumeOption(40).ToString());
        Assert.Equal("Soft bell", new SoundPack("softbell", "Soft bell").ToString());
        // Sound scheme gallery list (#937).
        var galleryEntry = new QuickMail.Services.SoundGalleryEntry("rain", "Rain", "Pat", "", "CC0-1.0", "rain.qmsounds", 1, new string('0', 64), 3);
        Assert.Equal($"Rain, by Pat. 3 of {SoundCatalog.Events.Count} events have a sound.", galleryEntry.ToString());
        // The list's rows are SoundGalleryRow: the entry, and whether it's added.
        Assert.Equal($"Rain, by Pat. 3 of {SoundCatalog.Events.Count} events have a sound. Added.",
            new SoundGalleryRow(galleryEntry, SoundGalleryState.Added).ToString());
        Assert.Equal($"Rain, by Pat. 3 of {SoundCatalog.Events.Count} events have a sound. Update available.",
            new SoundGalleryRow(galleryEntry, SoundGalleryState.UpdateAvailable).ToString());
        // Sound Tutorial list.
        Assert.Equal("New mail", new SoundTutorialRow(SoundCatalog.Info(SoundEvent.NewMail)).ToString());
        // Sound scheme combo (#932).
        Assert.Equal("My calm scheme", new SoundScheme("user-1", "My calm scheme", isBuiltIn: false).ToString());
        Assert.Equal("Wood", SoundCatalog.BuiltInScheme("wood").ToString());
        Assert.Equal("New mail: None", new SoundEventRow(SoundCatalog.Info(SoundEvent.NewMail), new SoundChoice("none", "None")).ToString());
        // Save format combo in Settings (#728).
        Assert.Equal("Web page (.html)", new MessageSaveFormatOption(MessageSaveFormat.Html, "Web page (.html)").ToString());
        Assert.Equal("Nederlands", new LanguageOption("nl", "Nederlands").ToString());

        // Unified rules manager: the account picker (AccountCombo) and the merged rules list
        // (RulesListBox) — neither has a DisplayMemberPath/ItemTemplate, so ToString() drives the name.
        Assert.Equal("Work", new AccountOption { DisplayName = "Work" }.ToString());
        // The Connection Diagnostics event filter.
        Assert.Equal("All accounts", new EventFilterOption(null, "All accounts").ToString());
        var unifiedRow = UnifiedRuleRow.ForClient(new MailRule { Name = "Newsletter", AccountId = System.Guid.NewGuid() });
        Assert.Equal(unifiedRow.RowText, unifiedRow.ToString());
        Assert.Contains("Newsletter", unifiedRow.ToString());

        // Provider combo in the Add Account dialog.
        Assert.Equal("Gmail", new ProviderCatalog().ById(ProviderCatalog.GmailId)!.ToString());

        // Month grid day cells (MonthGrid ListBox): spoken name = full day context.
        var cell = new MonthCell(new System.DateTime(2026, 7, 21), displayedMonth: 7, dayEvents:
            [new CalendarEvent { Summary = "A" }, new CalendarEvent { Summary = "B" }]);
        Assert.Equal(cell.AccessibleName, cell.ToString());
        Assert.Contains(cell.Date.ToString("dddd ") + QuickMail.Helpers.RegionalDates.MonthDay(cell.Date), cell.ToString());
        Assert.Contains("2 events", cell.ToString());

        var group = new GroupModel { Name = "Team" };
        Assert.Equal(group.Display, group.ToString());

        // Address suggestions under To/Cc/Bcc and the editor's Invite (#869). The container
        // carries Display too; ToString matches it for any list that does not.
        var suggestion = new QuickMail.Views.AddressSuggestion(
            new ContactModel { DisplayName = "Ann Lee", EmailAddress = "ann@example.com" });
        Assert.Equal("Ann Lee ann@example.com", suggestion.ToString());
        Assert.Equal(suggestion.Display, suggestion.ToString());

        // Contacts (issue #644). The address book stamps a richer AccessibleName onto the row
        // container, but every other contact list falls back to ToString() — which read
        // "QuickMail.Models.ContactModel" until this override existed.
        Assert.Equal("Alice Adams <alice@example.com>",
            new ContactModel { DisplayName = "Alice Adams", EmailAddress = "alice@example.com" }.ToString());
        Assert.Equal("zeta@example.com",
            new ContactModel { DisplayName = "", EmailAddress = "zeta@example.com" }.ToString());

        // The address book's People I've Sent To rows (#1039): the container carries AccessibleName;
        // ToString matches it for anything that reads the item instead.
        var remembered = new RememberedPerson("Jane Smith", "jane@uni.edu", 0);
        Assert.Equal("Jane Smith, jane@uni.edu", remembered.ToString());
        Assert.Equal(remembered.AccessibleName, remembered.ToString());

        // Message List Fields chooser: the row-type ComboBox and the field ListBox. The field
        // rows render a CheckBox, which drives only the visual — the item's name is ToString().
        // Watched Conversations manager: the row must speak its label, count, and when it was
        // started — the template renders those, but a screen reader reads ToString().
        var watchRow = new WatchRow(new WatchedConversation
        {
            NormalizedSubject = "Budget Review",
            Label             = "Budget Review",
            CreatedUtc        = new DateTimeOffset(2026, 8, 3, 12, 0, 0, TimeSpan.Zero),
        }) { MessageCount = 3 };
        Assert.StartsWith("Budget Review, 3 messages, watched ", watchRow.ToString(), StringComparison.Ordinal);

        Assert.Equal("Messages", new RowKindOption(RowKind.Message, "Messages").ToString());
        Assert.Equal("Comma", new SeparatorOption(RowFieldSeparator.Comma, "Comma").ToString());
        var fieldRow = new RowFieldRow(
            RowFieldCatalog.Find(RowKind.Message, "subject")!,
            new RowFieldSetting { Id = "subject", Enabled = true },
            onChanged: () => { });
        Assert.Equal("Subject", fieldRow.ToString());

        // Connection Diagnostics lists. The account row must speak the disagreement, not just the
        // label — "shown as disconnected but the server answered" is the entire point of that list.
        var row = new ConnectionAccountRow
        {
            Id = Guid.NewGuid(), Label = "Kelly", Host = "mail.example.com",
            StatusText = "disconnected", VerdictText = "Server answered normally.",
        };
        Assert.Equal("Kelly, disconnected. Server answered normally.", row.ToString());

        // Journal rows are read one line at a time, so the line itself is the accessible name.
        var evt = new ConnectionEvent(
            new System.DateTime(2026, 7, 28, 14, 3, 9), ConnectionEventKind.Connect,
            "Kelly", "mail.example.com", "connect-failed", "SocketError=TimedOut");
        Assert.Contains("connect-failed", evt.ToString());
        Assert.Contains("account=Kelly", evt.ToString());
        Assert.Contains("SocketError=TimedOut", evt.ToString());

        // Advanced Search (#717): the Read state and Flag drop-downs, and the account check boxes.
        var search = new AdvancedSearchViewModel([], null);
        Assert.Equal("Unread", search.ReadOptions[1].ToString());
        Assert.Equal("Flagged", search.FlagOptions[1].ToString());
        Assert.Equal("Work", new AdvancedSearchAccount(Guid.NewGuid(), "Work", isChosen: true).ToString());

        // Settings export and import (#507): the export categories, the import preview's account rows,
        // and the accounts to sign in after an import.
        Assert.Equal("Address book", new ExportSettingsViewModel.CategoryOption(
            SettingsCategoryInfo.All.First(c => c.Category == SettingsCategory.AddressBook)).ToString());
        var importRow = new ImportAccountRow
        {
            Source = new SettingsBundleAccount { Username = "kelly@example.com", DisplayName = "Kelly" },
            Outcome = ImportAccountOutcome.Added,
        };
        Assert.Equal("Kelly, will be added", importRow.ToString());
        Assert.Equal(importRow.ToString(), importRow.AccessibleName);
        var signInRow = new SettingsImportedViewModel.SignInRow(new AccountModel { AccountName = "Work" });
        Assert.Equal("Work, needs sign-in", signInRow.ToString());
    }

    // End-to-end against the REAL UnifiedRulesWindow, the only rules window since #550. Asserts that
    // the row CONTAINER carries the name, not merely what the item peer reports: UnifiedRuleRow's
    // ToString() returns the same RowText, so a peer-name assertion would still pass with the
    // ItemContainerStyle setter deleted. CLAUDE.md: a row's AutomationProperties.Name goes on the row
    // container, and a test that asserts only the spoken text stops catching the regression.
    [StaFact]
    public void UnifiedRulesWindow_RuleRow_NameIsOnTheContainer()
    {
        var acctId = Guid.NewGuid();
        var accounts = new[] { new AccountModel { Id = acctId, AccountName = "Home", BackendKind = BackendKind.ImapSmtp } };
        var stub = new StubRuleService { LoadedRules = [new MailRule { Name = "Newsletters", AccountId = acctId, SubjectContains = "news" }] };
        // No server-rule service and an IMAP account: the load is the synchronous client-only path, so
        // the rows exist once the window's Loaded handler has run.
        var vm = new UnifiedRulesViewModel(stub, serverRules: null, accounts, preferredAccountId: acctId);

        var window = new UnifiedRulesWindow(vm, accounts, new Dictionary<Guid, List<MailFolderModel>>())
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            DrainDispatcher();

            var list = window.FindName("RulesListBox") as ListBox;
            Assert.NotNull(list);
            var row = Assert.Single(vm.Rules);
            var container = list.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem;
            Assert.NotNull(container);

            // The container's own property, which only the ItemContainerStyle setter writes. Neither the
            // DataTemplate nor a ToString() fallback can put a value here.
            Assert.Equal(row.RowText, System.Windows.Automation.AutomationProperties.GetName(container));
            Assert.StartsWith("Newsletters, on client", row.RowText);
        }
        finally { window.Close(); }
    }

    // Space on a rule toggles it. Raised as PreviewKeyDown on the row, as the keyboard would, so it
    // travels the tunnelling route through the ListBox, where the handler now sits — ahead of the
    // ListBox's own key handling, which can take Space to select the item.
    [StaFact]
    public void UnifiedRulesWindow_SpaceOnARule_TurnsItOff()
    {
        var acctId = Guid.NewGuid();
        var accounts = new[] { new AccountModel { Id = acctId, AccountName = "Home", BackendKind = BackendKind.ImapSmtp } };
        var stub = new StubRuleService { LoadedRules = [new MailRule { Name = "Newsletters", AccountId = acctId, SubjectContains = "news" }] };
        var vm = new UnifiedRulesViewModel(stub, serverRules: null, accounts, preferredAccountId: acctId);
        var window = new UnifiedRulesWindow(vm, accounts, new Dictionary<Guid, List<MailFolderModel>>())
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            DrainDispatcher();
            var list = window.FindName("RulesListBox") as ListBox;
            Assert.NotNull(list);
            var container = list.ItemContainerGenerator.ContainerFromItem(Assert.Single(vm.Rules)) as ListBoxItem;
            Assert.NotNull(container);
            Assert.True(stub.LoadedRules[0].IsEnabled);

            var space = new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(container), 0,
                System.Windows.Input.Key.Space)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            container.RaiseEvent(space);
            DrainDispatcher();

            Assert.True(space.Handled);
            Assert.False(stub.LoadedRules.Single().IsEnabled);
        }
        finally { window.Close(); }
    }

    // The composed spoken string must land on the row CONTAINER — the element a screen reader lands
    // on when arrowing the list. RowSpeech.Kind installs that binding from a Style setter; if it
    // were ever moved to a DataTemplate the name would attach to the wrong element and every row
    // would go silent, which looks completely fine on screen. Reads the live item peer name.
    //
    // Deliberately a bare ListView carrying the same setter rather than the real MainWindow:
    // showing MainWindow brings up WebView2, the tray icon and timers on the test's STA thread,
    // which is the HwndSubclass teardown crash this class's header warns about (#211). What
    // MainWindow contributes — that the setter is present on all six row styles — is covered
    // without a window by MessageRowStyles_AllCarryTheRowSpeechSetter below.
    [StaFact]
    public void RowSpeech_PutsTheComposedStringOnTheRowContainer()
    {
        var msg = new MailMessageSummary
        {
            From = "Chris Lee", Subject = "Budget review", To = "Sales Team",
            Date = DateTimeOffset.Now, IsRead = false, Preview = "Lunch tomorrow?",
            HasAttachments = true, FolderDisplayName = "Work — Archive",
        };

        var style = new Style(typeof(ListViewItem));
        style.Setters.Add(new Setter(RowSpeech.KindProperty, RowKind.Message));

        var list = new ListView { ItemsSource = new[] { msg }, ItemContainerStyle = style };

        // A window so the row is realized and laid out, as MainWindow's are.
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Width = 600, Height = 200, Content = list,
        };
        window.Show();
        try
        {
            list.UpdateLayout();
            DrainDispatcher();

            // ListView's item peer type varies with GridView, so read every child peer's name
            // rather than filtering on a concrete peer type.
            var name = (UIElementAutomationPeer.CreatePeerForElement(list).GetChildren() ?? [])
                .Select(p => p.GetName())
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

            Assert.False(string.IsNullOrWhiteSpace(name),
                "The message row has no accessible name — RowSpeech did not bind the container.");

            // The shipped default order, including #423's source folder last. The date comes from
            // the message itself — recomputing "now" here races the clock across a minute boundary.
            Assert.Equal(
                "unread. attachments. Chris Lee. Budget review. Lunch tomorrow?. " +
                $"{msg.DateDisplay}. Work — Archive.",
                name);

            // The row must NOT be announced as its type name — the failure mode this class exists for.
            Assert.DoesNotContain("QuickMail.", name!, StringComparison.Ordinal);
        }
        finally { window.Close(); }
    }


    // Every message-list row style in MainWindow must carry the RowSpeech.Kind setter, with the
    // right kind. Constructing MainWindow (never showing it) is the same safe pattern XamlParseTests
    // uses; this is what catches a row style that was added, or edited, without its spoken name.
    [StaFact]
    public void MessageRowStyles_AllCarryTheRowSpeechSetter()
    {
        EnsureThemedApplication();

        var imap     = new StubImapMailService();
        var accounts = new StubAccountService();
        var creds    = new StubCredentialService();
        var store    = new StubLocalStoreService();
        var config   = new StubConfigService();
        var registry = new StubCommandRegistry();

        var vm = new MainViewModel(imap, accounts, creds, store, new StubOAuthService(),
            new StubSyncService(), config, registry, new StubViewService(), new StubRuleService(),
            new StubSmtpService(), rowLayoutService: new StubRowLayoutService());

        var window = new MainWindow(vm, new StubSmtpService(), accounts, creds, imap,
            new StubOAuthService(), registry, new StubContactService(), config, store,
            new StubViewService(), new StubRuleService(), new StubTemplateService(),
            new StubFeatureGate());
        try
        {
            // Flat message list.
            var flat = (window.FindName("MessageList") as ListView)?.ItemContainerStyle;
            Assert.NotNull(flat);
            Assert.Equal(RowKind.Message, KindOf(flat!));

            // Each tree contributes two styles: its own ItemContainerStyle names the group header
            // rows, and a keyed style in its Resources names the level-2 message rows. The To tree
            // reuses the SenderGroup layout, since its rows are SenderGroup objects.
            foreach (var (treeName, styleKey, groupKind) in new[]
            {
                ("ConversationTree",  "MessageTreeItemStyle",       RowKind.Conversation),
                ("SenderGroupTree",   "SenderMessageTreeItemStyle", RowKind.SenderGroup),
                ("ToGroupTree",       "ToMessageTreeItemStyle",     RowKind.SenderGroup),
            })
            {
                var tree = window.FindName(treeName) as TreeView;
                Assert.NotNull(tree);

                Assert.NotNull(tree!.ItemContainerStyle);
                Assert.Equal(groupKind, KindOf(tree.ItemContainerStyle));

                // Declared inside <TreeView.Resources>, so it is not reachable from the window.
                var messageStyle = tree.Resources[styleKey] as Style;
                Assert.NotNull(messageStyle);
                Assert.Equal(RowKind.Message, KindOf(messageStyle!));
            }
        }
        finally { window.Close(); }

        static RowKind? KindOf(Style style) => style.Setters
            .OfType<Setter>()
            .Where(s => s.Property == RowSpeech.KindProperty)
            .Select(s => s.Value as RowKind?)
            .FirstOrDefault();
    }

    // What the bug was (#928): a screen reader asks for a row that has no container yet, such as mail
    // that has just arrived. No window is shown, or needed: such a row isn't in one anyway. The
    // separator proves the name came from the user's layout on the first ask, which also rules out both
    // the type name and the ToString backstop.
    [StaFact]
    public void RowWithNoContainer_IsNamedFromTheUsersLayout_OnTheFirstAsk()
    {
        var source = RowSpeechSource.Current;
        var saved = source.Settings;
        source.Settings = new RowSpeechSettings(RowFieldCatalog.DefaultLayouts(), false, RowFieldSeparator.Comma);
        try
        {
            var msg = new MailMessageSummary { From = "Chris Lee", Subject = "Budget review", IsRead = false };
            var style = new Style(typeof(ListViewItem));
            style.Setters.Add(new Setter(RowSpeech.KindProperty, RowKind.Message));
            var next = new MailMessageSummary { From = "Ava Chen", Subject = "Lunch", IsRead = false };
            var list = new ListView { ItemsSource = new[] { msg, next }, ItemContainerStyle = style };

            Assert.Null(list.ItemContainerGenerator.ContainerFromItem(msg));

            var listPeer = (ItemsControlAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(list);
            var find = typeof(ItemsControlAutomationPeer).GetMethod("FindOrCreateItemAutomationPeer",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.NotNull(find);
            var rowPeer = (AutomationPeer?)find.Invoke(listPeer, [msg]);
            Assert.NotNull(rowPeer);

            var name = rowPeer.GetName();

            Assert.DoesNotContain("QuickMail.", name, StringComparison.Ordinal);
            Assert.Contains("unread, Chris Lee, Budget review", name, StringComparison.Ordinal);

            // A screen reader walking unrealized rows goes through one reused stand-in, so the next
            // row has to get its own name from it, with no dispatcher turn in between.
            var nextPeer = (AutomationPeer?)find.Invoke(listPeer, [next]);
            Assert.NotNull(nextPeer);
            Assert.Contains("unread, Ava Chen, Lunch", nextPeer.GetName(), StringComparison.Ordinal);
        }
        finally
        {
            source.Settings = saved;
        }
    }

    // The same, for a root row of the conversation tree, whose rows name themselves the same way.
    [StaFact]
    public void TreeRowWithNoContainer_IsNamedFromTheUsersLayout_OnTheFirstAsk()
    {
        var source = RowSpeechSource.Current;
        var saved = source.Settings;
        source.Settings = new RowSpeechSettings(RowFieldCatalog.DefaultLayouts(), false, RowFieldSeparator.Comma);
        try
        {
            var group = new ConversationGroup
            {
                NormalizedSubject = "budget review",
                Messages = [new MailMessageSummary { From = "Chris Lee", Subject = "Budget review" }],
            };
            var style = new Style(typeof(TreeViewItem));
            style.Setters.Add(new Setter(RowSpeech.KindProperty, RowKind.Conversation));
            var tree = new TreeView { ItemsSource = new[] { group }, ItemContainerStyle = style };

            var treePeer = (ItemsControlAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(tree);
            var find = typeof(ItemsControlAutomationPeer).GetMethod("FindOrCreateItemAutomationPeer",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.NotNull(find);
            var rowPeer = (AutomationPeer?)find.Invoke(treePeer, [group]);
            Assert.NotNull(rowPeer);

            var name = rowPeer.GetName();

            Assert.DoesNotContain("QuickMail.", name, StringComparison.Ordinal);
            // Comma-separated proves it came from the user's layout: the backstop is the subject alone.
            Assert.Contains("Budget review, ", name, StringComparison.Ordinal);
        }
        finally
        {
            source.Settings = saved;
        }
    }

    // Changing Message List Fields has to re-speak rows already on screen, with no list reload.
    [StaFact]
    public void RealizedRow_ReSpeaks_WhenTheSettingsChange()
    {
        var source = RowSpeechSource.Current;
        var saved = source.Settings;
        try
        {
            var msg = new MailMessageSummary { From = "Chris Lee", Subject = "Budget review", IsRead = false };
            var style = new Style(typeof(ListViewItem));
            style.Setters.Add(new Setter(RowSpeech.KindProperty, RowKind.Message));
            var list = new ListView { ItemsSource = new[] { msg }, ItemContainerStyle = style };
            var window = new Window
            {
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                Width = 600, Height = 200, Content = list,
            };
            window.Show();
            try
            {
                list.UpdateLayout();
                DrainDispatcher();
                var container = list.ItemContainerGenerator.ContainerFromItem(msg) as ListViewItem;
                Assert.NotNull(container);
                Assert.Contains("unread. Chris Lee. Budget review",
                    System.Windows.Automation.AutomationProperties.GetName(container), StringComparison.Ordinal);

                source.Settings = new RowSpeechSettings(RowFieldCatalog.DefaultLayouts(), false, RowFieldSeparator.Comma);
                DrainDispatcher();

                Assert.Contains("unread, Chris Lee, Budget review",
                    System.Windows.Automation.AutomationProperties.GetName(container), StringComparison.Ordinal);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            source.Settings = saved;
        }
    }

    // WPF's own type-ahead matches on ToString() unless it's turned off, and MailMessageSummary has a real
    // one now (#928). Left on, a key the app's type-ahead didn't take would jump the selection.
    [Fact]
    public void MessageList_LeavesTypeAheadToTheApp()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "QuickMail", "Views", "MainWindow.xaml")))
            dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var xaml = XamlSource.Load(System.IO.Path.Combine(dir, "QuickMail", "Views", "MainWindow.xaml"));
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var list = xaml.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "MessageList");
        Assert.Equal("False", (string?)list.Attribute("IsTextSearchEnabled"));
    }

    [Fact]
    public void BoundItemTypes_ToString_NeverLooksLikeTypeNameOrRecordDump()
    {
        var strings = new[]
        {
            new MailMessageSummary { From = "Alpha" }.ToString(),
            new ConversationGroup { NormalizedSubject = "Alpha" }.ToString(),
            new SenderGroup { SenderKey = "Alpha" }.ToString(),
            new SettingsViewModel.ThemeOption("a", "Alpha").ToString(),
            new SavedView { Name = "Alpha" }.ToString(),
            new MessageTemplate { Title = "Alpha" }.ToString(),
            new MailRule { Name = "Alpha" }.ToString(),
            new GroupModel { Name = "Alpha" }.ToString(),
            new ContactModel { DisplayName = "Alpha", EmailAddress = "alpha@example.com" }.ToString(),
            new ProviderCatalog().Other.ToString(),
            new AdvancedSearchViewModel([], null).ReadOptions[0].ToString(),
            // Bound to both Importance ComboBoxes in the rule editor (#682).
            ServerRuleEditorViewModel.ImportanceOptions[0].ToString(),
            new AdvancedSearchAccount(Guid.NewGuid(), "Alpha", isChosen: true).ToString(),
            new ImportAccountRow { Source = new SettingsBundleAccount { Username = "a@example.com" }, Outcome = ImportAccountOutcome.Matched }.ToString(),
            new SettingsImportedViewModel.SignInRow(new AccountModel { AccountName = "Alpha" }).ToString(),
            new ConnectionAccountRow
            {
                Id = Guid.NewGuid(), Label = "Alpha", Host = "h",
                StatusText = "connected", VerdictText = "Confirmed reachable.",
            }.ToString(),
        };
        foreach (var s in strings)
        {
            Assert.DoesNotContain("{", s);                 // record dump
            Assert.DoesNotContain("QuickMail.", s);        // fully-qualified type name
        }
    }
}
