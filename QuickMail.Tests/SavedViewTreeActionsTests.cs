using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Issue #1102: a saved view's entry in the folder tree was treated as a folder. Delete Folder on it
/// handed the mail backend the view's sentinel and an empty account id, and the user was told
/// "Account 00000000-… is not connected." Delete on a view now deletes the view, and nothing that is
/// not a real folder reaches the backend's DeleteFolderAsync.
/// </summary>
public sealed class SavedViewTreeActionsTests
{
    private static readonly Guid AccountA = Guid.NewGuid();

    /// <summary>A view service whose Load returns what was last saved, like the real one.</summary>
    private sealed class RoundTripViewService(IEnumerable<SavedView> initial) : IViewService
    {
        private List<SavedView> _views = [.. initial];
        public int Saves { get; private set; }
        public List<SavedView> Load() => [.. _views];
        public void Save(List<SavedView> views) { _views = [.. views]; Saves++; }
    }

    /// <summary>Records every folder delete that reaches the backend.</summary>
    private sealed class RecordingMail : StubImapMailServiceBase
    {
        public List<(Guid AccountId, string FolderName)> Deletes { get; } = [];
        public override Task DeleteFolderAsync(Guid accountId, string folderName, CancellationToken ct = default)
        {
            Deletes.Add((accountId, folderName));
            return Task.CompletedTask;
        }
    }

    private static MainViewModel MakeVm(IViewService views, IMailService mail, ICommandRegistry? registry = null) =>
        new(mail, new StubAccountService(), new StubCredentialService(), new StubLocalStoreService(),
            new StubOAuthService(), new StubSyncService(), new StubConfigService(), registry ?? new StubCommandRegistry(),
            views, new StubRuleService(), new StubSmtpService());

    [Fact]
    public async Task DeleteSavedView_ItsKeyNoLongerReachesIt_WithTheRealRegistry()
    {
        var view = OneFolderView();
        view.Hotkey = "Ctrl+Alt+W";
        var registry = new CommandRegistry();
        var vm = MakeVm(new RoundTripViewService([view]), new RecordingMail(), registry);
        var commandId = $"view.saved.{view.Id}";
        Assert.Equal(commandId, registry.FindByGesture(System.Windows.Input.Key.W,
            System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt)?.Id);
        vm.ConfirmationRequested = (_, _) => true;

        Assert.True(await vm.DeleteSavedViewAsync(view));

        Assert.Null(registry.FindByGesture(System.Windows.Input.Key.W,
            System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt));
        Assert.Null(registry.FindById(commandId));
    }

    private static SavedView OneFolderView(string name = "Work inbox") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Folders = [new ViewFolder { AccountId = AccountA, FolderFullName = "INBOX", AccountDisplayName = "Work", FolderDisplayName = "Inbox" }],
    };

    private static SavedView TwoFolderView(string name = "Projects") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Folders =
        [
            new ViewFolder { AccountId = AccountA, FolderFullName = "INBOX", AccountDisplayName = "Work", FolderDisplayName = "Inbox" },
            new ViewFolder { AccountId = AccountA, FolderFullName = "Lists", AccountDisplayName = "Work", FolderDisplayName = "Lists" },
        ],
    };

    private static (MainViewModel Vm, RoundTripViewService Views, RecordingMail Mail) Build(params SavedView[] views)
    {
        var service = new RoundTripViewService(views);
        var mail = new RecordingMail();
        var vm = MakeVm(service, mail);
        vm.Folders = new ObservableCollection<MailFolderModel>
        {
            new() { AccountId = AccountA, FullName = "INBOX", DisplayName = "Inbox" },
            new() { AccountId = AccountA, FullName = "Lists", DisplayName = "Lists" },
        };
        vm.UpdateSavedViews();   // builds the folder tree with the Views section
        return (vm, service, mail);
    }

    private static FolderTreeNode ViewsSection(MainViewModel vm) =>
        vm.FolderTree.Single(n => n.SectionKey == FolderTreeOrder.Views);

    private static FolderTreeNode ViewNode(MainViewModel vm, string label) =>
        ViewsSection(vm).Children.Single(n => n.Label == label);

    // ── Recognizing a view in the tree ──────────────────────────────────────────

    [Fact]
    public void TheViewsEntryAndItsAllEntryAreTheView_TheFoldersUnderItAreNot()
    {
        var view = TwoFolderView();
        var (vm, _, _) = Build(view);
        var node = ViewNode(vm, "Projects");

        Assert.Equal(view.Id, vm.SavedViewForNode(node)!.Id);

        var all = node.Children.Single(n => n.Label.EndsWith("All", StringComparison.Ordinal));
        Assert.Equal(view.Id, vm.SavedViewForNode(all)!.Id);

        // A real folder listed inside the view is that folder, not the view.
        var inbox = node.Children.Single(n => n.Label == "Inbox");
        Assert.Null(vm.SavedViewForNode(inbox));
        Assert.Null(vm.SavedViewForNode(ViewsSection(vm)));
        Assert.Null(vm.SavedViewForNode(null));
    }

    [Fact]
    public void TheViewNodeHasNoAccount_WhichIsWhatReachedTheBackend()
    {
        // The shape the bug came from: an all-zero account id on the view's tree entry.
        var (vm, _, _) = Build(OneFolderView());
        var folder = ViewNode(vm, "Work inbox").Folder!;
        Assert.Equal(Guid.Empty, folder.AccountId);
        Assert.StartsWith(MainViewModel.ViewPrefix, folder.FullName, StringComparison.Ordinal);
    }

    // ── Deleting from the tree ──────────────────────────────────────────────────

    [Fact]
    public async Task DeleteFolder_OnAView_NeverReachesTheBackend_AndSaysWhy()
    {
        var (vm, _, mail) = Build(OneFolderView());
        var asked = false;
        vm.ConfirmationRequested = (_, _) => { asked = true; return true; };
        vm.DestructiveConfirmationRequested = (_, _) => { asked = true; return true; };
        var shown = new List<(string Message, string Title)>();
        vm.InformationRequested = (message, title) => shown.Add((message, title));
        var announced = StatusAnnouncementRecorder.Watch(vm);

        var deleted = await vm.DeleteFolderAsync(ViewNode(vm, "Work inbox"));

        Assert.False(deleted);
        Assert.False(asked);                    // no confirmation for something that cannot happen
        Assert.Empty(mail.Deletes);             // and no "Account 00000000-… is not connected"
        // Said in Delete Folder's OK box, like its other refusals, and not also spoken.
        const string refusal = "'Work inbox' is a saved view, not a folder. To delete a view, use Manage Views on the View menu.";
        Assert.Equal([(refusal, "Delete Folder")], shown);
        Assert.Equal(refusal, vm.StatusText);
        Assert.DoesNotContain(announced.Announced, a => a.Text == refusal && a.Category != AnnouncementCategory.Silent);
    }

    [Fact]
    public async Task DeleteSavedView_AsksThenRemovesOnlyTheView()
    {
        var keep = OneFolderView("Keep me");
        var drop = TwoFolderView("Projects");
        var (vm, views, mail) = Build(keep, drop);
        string? question = null, title = null;
        vm.ConfirmationRequested = (q, t) => { question = q; title = t; return true; };

        var deleted = await vm.DeleteSavedViewAsync(vm.SavedViewForNode(ViewNode(vm, "Projects"))!);

        Assert.True(deleted);
        Assert.Equal("Delete View", title);
        Assert.Contains("'Projects'", question, StringComparison.Ordinal);
        Assert.Contains("not deleted", question, StringComparison.Ordinal);   // the folders stay
        Assert.Equal(new[] { keep.Id }, views.Load().Select(v => v.Id));
        Assert.Equal(new[] { keep.Id }, vm.SavedViews.Select(v => v.Id));
        Assert.DoesNotContain(ViewsSection(vm).Children, n => n.Label == "Projects");
        Assert.Empty(mail.Deletes);             // a view's folders are never deleted with it
    }

    [Fact]
    public async Task DeleteSavedView_TheLastOne_TakesTheViewsSectionAway()
    {
        var (vm, _, _) = Build(OneFolderView());
        vm.ConfirmationRequested = (_, _) => true;

        Assert.True(await vm.DeleteSavedViewAsync(vm.SavedViews.Single()));

        Assert.DoesNotContain(vm.FolderTree, n => n.SectionKey == FolderTreeOrder.Views);
    }

    [Fact]
    public async Task DeleteSavedView_Declined_ChangesNothing()
    {
        var view = OneFolderView();
        var (vm, views, _) = Build(view);
        vm.ConfirmationRequested = (_, _) => false;

        Assert.False(await vm.DeleteSavedViewAsync(view));

        Assert.Equal(0, views.Saves);
        Assert.Single(vm.SavedViews);
        Assert.Single(ViewsSection(vm).Children);
    }

    [Fact]
    public async Task DeleteSavedView_WhileShowingIt_LeavesTheView()
    {
        var view = TwoFolderView();
        var (vm, _, _) = Build(view);
        await ((IAsyncRelayCommand)vm.SelectViewCommand).ExecuteAsync(view.Id.ToString());
        Assert.Equal(view.Id, vm.ActiveView?.Id);
        vm.ConfirmationRequested = (_, _) => true;

        Assert.True(await vm.DeleteSavedViewAsync(view));

        Assert.Null(vm.ActiveView);
        // A multi-folder view's sentinel would point at a view that no longer exists.
        Assert.False(vm.SelectedFolder?.FullName.StartsWith(MainViewModel.ViewPrefix, StringComparison.Ordinal) ?? false);
    }

    [Fact]
    public async Task DeleteSavedView_WhileShowingAOneFolderView_LeavesTheViewButNotTheFolder()
    {
        var view = OneFolderView();
        var (vm, _, _) = Build(view);
        await ((IAsyncRelayCommand)vm.SelectViewCommand).ExecuteAsync(view.Id.ToString());
        Assert.Equal(view.Id, vm.ActiveView?.Id);
        Assert.Equal("INBOX", vm.SelectedFolder?.FullName);   // a one-folder view opens its folder
        vm.ConfirmationRequested = (_, _) => true;

        Assert.True(await vm.DeleteSavedViewAsync(view));

        Assert.Null(vm.ActiveView);
        Assert.Equal("INBOX", vm.SelectedFolder?.FullName);
    }

    [Fact]
    public async Task ManageViewsDeletingTheAppliedView_LeavesIt_WhenTheViewsAreReloaded()
    {
        // Manage Views deletes from views.json while it is open; the main window takes the change up
        // through ReloadSavedViewsAsync once it has closed, the same method the tree's delete uses.
        var applied = OneFolderView();
        var other = TwoFolderView();
        var (vm, views, _) = Build(applied, other);
        await ((IAsyncRelayCommand)vm.SelectViewCommand).ExecuteAsync(applied.Id.ToString());
        Assert.Equal(applied.Id, vm.ActiveView?.Id);

        views.Save([other]);                       // what the View Manager's Delete wrote
        await vm.ReloadSavedViewsAsync();

        Assert.Null(vm.ActiveView);                // no longer applied: title and Refresh forget it
        Assert.Equal(new[] { other.Id }, vm.SavedViews.Select(v => v.Id));
    }

    [Fact]
    public async Task ReloadingTheViews_KeepsAnAppliedViewThatStillExists()
    {
        var applied = OneFolderView();
        var (vm, views, _) = Build(applied, TwoFolderView());
        await ((IAsyncRelayCommand)vm.SelectViewCommand).ExecuteAsync(applied.Id.ToString());

        views.Save(views.Load());                  // Manage Views saved, nothing deleted
        await vm.ReloadSavedViewsAsync();

        Assert.Equal(applied.Id, vm.ActiveView?.Id);
    }

    [Fact]
    public async Task DeleteFolder_OnARealFolder_StillDeletesIt()
    {
        var (vm, _, mail) = Build(TwoFolderView());
        vm.DestructiveConfirmationRequested = (_, _) => true;
        // The real Lists folder as it appears inside the view: it is the folder, so Delete Folder
        // deletes the folder, as it does under its account.
        var lists = ViewNode(vm, "Projects").Children.Single(n => n.Label == "Lists");

        Assert.True(await vm.DeleteFolderAsync(lists));

        Assert.Equal(new[] { (AccountA, "Lists") }, mail.Deletes);
    }

    // ── What Delete Folder says about everything else in the tree ───────────────

    [Fact]
    public void DeleteFolderRefusal_NamesWhatTheItemIs()
    {
        var (vm, _, _) = Build(OneFolderView());

        Assert.Contains("saved view", vm.DeleteFolderRefusal(ViewNode(vm, "Work inbox")), StringComparison.Ordinal);
        Assert.Contains("heading", vm.DeleteFolderRefusal(ViewsSection(vm)), StringComparison.Ordinal);
        Assert.Contains("account", vm.DeleteFolderRefusal(
            new FolderTreeNode { IsHeader = true, AccountId = AccountA, Label = "Work" }), StringComparison.Ordinal);
        Assert.Contains("view, not a folder", vm.DeleteFolderRefusal(new FolderTreeNode
        {
            Folder = new MailFolderModel { FullName = "\u0000" + "AllInboxes", DisplayName = "All Inboxes" },
            Label = "All Inboxes",
        }), StringComparison.Ordinal);
        Assert.Contains("path", vm.DeleteFolderRefusal(new FolderTreeNode { Label = "Archive" }), StringComparison.Ordinal);
        Assert.NotNull(vm.DeleteFolderRefusal(null));

        Assert.Null(vm.DeleteFolderRefusal(new FolderTreeNode
        {
            Folder = new MailFolderModel { AccountId = AccountA, FullName = "Lists", DisplayName = "Lists" },
            Label = "Lists",
        }));
    }
}
