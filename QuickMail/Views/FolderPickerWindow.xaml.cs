using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// Modal folder picker with two presentations, chosen by the <c>useTreeView</c> constructor flag.
///
/// <para>A folder tree mirroring the shape of the main window's folder tree, wherever the user is
/// choosing a destination folder they already know from that tree: moving or copying messages
/// (issue #250), and moving or copying a folder (issue #431).</para>
///
/// <para>Or a virtualized flat list with a search box — now only what "Go to Folder" needs, being the
/// only caller that also offers the virtual folders (All Inboxes, All Mail, …), which have no place
/// in a hierarchy. The rule editors moved to the tree via <see cref="ForRuleTarget"/>; every picker
/// that chooses a destination folder is now a tree.</para>
/// </summary>
public partial class FolderPickerWindow : Window
{
    private readonly ObservableCollection<FolderPickerItem> _items = [];
    private readonly TypeAheadPrefixTracker _typeAhead = new();
    private readonly ICollectionView? _view;
    private readonly MailFolderModel? _initialFolder;
    private readonly bool _useTreeView;

    // When non-null, a "New Folder" button is shown and this callback creates the folder,
    // refreshes the owning account, and returns that account's refreshed folder list so the
    // picker can rebuild in place and select the new folder (issue #250, move/copy-message flow).
    private readonly Func<Guid, string?, string, Task<IReadOnlyList<MailFolderModel>?>>? _folderCreator;

    // Retained for the tree view so it can be rebuilt after a folder is created or renamed.
    private List<AccountModel>? _treeAccounts;
    private Dictionary<Guid, List<MailFolderModel>>? _treeFolders;

    // The same for the flat list, which is rebuilt into _items after a rename (#1083).
    private List<AccountModel> _listAccounts = [];
    private Dictionary<Guid, List<MailFolderModel>> _listFolders = new();
    private List<MailFolderModel> _listVirtualFolders = [];
    private IReadOnlyDictionary<Guid, MailFolderModel>? _listAccountMailFolders;

    // When non-null, F2 and the items' context menu rename a folder in place (#1083).
    private readonly FolderRenameSupport? _folderRenamer;

    // The folder whose name is in the rename box, while it is open.
    private MailFolderModel? _renaming;
    private bool _renameBusy;

    /// <summary>Virtual aggregates offered as tree roots above the accounts (#516). Empty for the
    /// pickers where an aggregate is not a legal destination — move/copy and rule targets.</summary>
    private List<MailFolderModel> _treeVirtualFolders = [];

    // Tree view only: a folder (and everything under it) to leave out of the destination tree.
    // Set when the thing being moved or copied is itself a folder — see ForFolderMoveCopy.
    private readonly MailFolderModel? _excludeFolder;

    // Tree view only: where the excluded folder sat, remembered before it was removed, so the
    // picker can open on the folder the user came out of rather than on nothing.
    private FolderTreeNode? _openingNode;

    // Tree view only: the account root is itself a destination — "the top level of this account"
    // (#954). Only the folder move/copy picker sets it: a folder can live at the top level, beside
    // Inbox, but a message cannot live in an account, so every other picker keeps Open off the root.
    private readonly bool _accountRootIsDestination;

    /// <summary>Read by the tree's item style to give the account root its "Top level of the
    /// account" help text where it is a destination. Fixed at construction, so it never notifies.</summary>
    public bool AccountRootIsDestination => _accountRootIsDestination;

    // Tree view only: the excluded folder sat directly under its account root, so choosing the root
    // would put it back where it already is.
    private bool _sourceIsTopLevel;

    public MailFolderModel? SelectedFolder { get; private set; }
    public AccountModel? SelectedAccount { get; private set; }

    /// <summary>
    /// True when the user chose an account root — the top level of <see cref="SelectedAccount"/> —
    /// rather than a folder. <see cref="SelectedFolder"/> is null then. Only a picker built with
    /// <c>accountRootIsDestination</c> (<see cref="ForFolderMoveCopy"/>) can return it.
    /// </summary>
    public bool SelectedAccountRoot { get; private set; }

    /// <summary>
    /// Whether the tree holds a folder the user could actually pick. False means showing the picker
    /// would put up an empty dialog — which happens when scoping and exclusion between them leave
    /// nothing, e.g. moving the only folder an account has. Always true for the flat list, which is
    /// never filtered this way.
    /// </summary>
    private bool HasSelectableFolders =>
        !_useTreeView ||
        (FolderTreeView.ItemsSource is IEnumerable<FolderTreeNode> roots &&
         (AnySelectable(roots) || OffersAccountRoot(roots)));

    // An account root counts as somewhere to go only where it is a destination, and not for a folder
    // already at the top level: there it would be the same empty dialog with one pointless choice.
    private bool OffersAccountRoot(IEnumerable<FolderTreeNode> roots) =>
        _accountRootIsDestination && !_sourceIsTopLevel && roots.Any(n => n.IsHeader);

    /// <summary>
    /// Whether Open can act on <paramref name="node"/>: a real folder, or — in the folder move/copy
    /// picker only — an account root, meaning the top level of that account (#954). Headers
    /// elsewhere, and the IMAP path segments that are not mailboxes, carry nothing to open.
    /// </summary>
    private bool IsOpenable(FolderTreeNode? node) =>
        node is { IsHeader: false, Folder: not null } ||
        (_accountRootIsDestination && node is { IsHeader: true, AccountId: not null });

    // Deliberately not TreeViewFocusHelper.GetVisibleTreeNodes: that walks only expanded nodes, and
    // whether a folder exists to pick must not depend on what happens to be expanded.
    private static bool AnySelectable(IEnumerable<FolderTreeNode> nodes) =>
        nodes.Any(n => n is { IsHeader: false, Folder: not null } || AnySelectable(n.Children));

    public FolderPickerWindow(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        IEnumerable<MailFolderModel>? virtualFolders = null,
        // Null is Go to Folder's own title, which has to come from Strings at run time.
        string? title = null,
        // The folder to open on: normally the one the user came from. Honoured by both
        // presentations. When it is not in the tree, SelectOpeningNode stands something in for it —
        // the picker never opens with nothing selected.
        MailFolderModel? initialFolder = null,
        IReadOnlyDictionary<Guid, MailFolderModel>? accountMailFolders = null,
        bool useTreeView = false,
        Func<Guid, string?, string, Task<IReadOnlyList<MailFolderModel>?>>? folderCreator = null,
        MailFolderModel? excludeFolder = null,
        bool accountRootIsDestination = false,
        FolderRenameSupport? folderRenamer = null)
    {
        _initialFolder = initialFolder;
        _useTreeView = useTreeView;
        _folderCreator = folderCreator;
        _excludeFolder = excludeFolder;
        _accountRootIsDestination = accountRootIsDestination;
        _folderRenamer = folderRenamer;

        InitializeComponent();
        Title = title ?? Strings.FolderPicker_Title;

        // Rename Folder (#1083) only where the caller can rename: without it there is no context
        // menu to offer, so the items' DynamicResource finds nothing and they get none.
        if (folderRenamer == null)
            Resources.Remove("PickerItemContextMenu");
        // The rename box's label: Target gives it the Alt key, LabeledBy makes it the box's accessible
        // name (Target alone does not; #1233). Set here rather than bound by ElementName, which
        // resolves only once the window has loaded.
        RenameLabel.Target = RenameBox;
        System.Windows.Automation.AutomationProperties.SetLabeledBy(RenameBox, RenameLabel);

        // Alt+N → New Folder (see FolderPicker_PreviewKeyDown). Window-level so it fires from the
        // tree, the buttons, or anywhere else in the picker.
        PreviewKeyDown += FolderPicker_PreviewKeyDown;

        // The New Folder button is only meaningful when the caller supplied a way to create one.
        // Scoped to the tree view (the move/copy-message picker); the flat list has no in-place
        // repopulation path wired, so it never offers creation.
        NewFolderButton.Visibility = folderCreator != null && useTreeView
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_useTreeView)
        {
            // Virtual folders reach tree mode too (#516). Until the startup picker needed them, the
            // only tree-mode callers were move/copy and rule targets, for which an aggregate is not
            // a legal destination — so virtualFolders was read only by the flat-list path below and
            // silently dropped here. A startup folder may be an aggregate: All Inboxes is the most
            // asked-for value of the whole setting.
            BuildTreeView(accounts, cachedFolders, virtualFolders);
            return;
        }

        // Kept so the list can be rebuilt after a rename (#1083), from a private copy rather than the
        // caller's snapshot.
        _listAccounts         = accounts.ToList();
        _listFolders          = cachedFolders.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        _listVirtualFolders   = virtualFolders?.ToList() ?? [];
        _listAccountMailFolders = accountMailFolders;
        PopulateFlatList();

        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = FilterItem;
        FolderListBox.ItemsSource = _view;

        Loaded += (_, _) =>
        {
            if (!TrySelectInitialFolder())
                SelectFirstVisibleItem();

            Dispatcher.InvokeAsync(FocusSelectedFolder, DispatcherPriority.Input);
        };
    }

    private void BuildTreeView(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        IEnumerable<MailFolderModel>? virtualFolders = null)
    {
        SearchBox.Visibility = Visibility.Collapsed;
        FolderListBox.Visibility = Visibility.Collapsed;
        FolderTreeView.Visibility = Visibility.Visible;

        _treeVirtualFolders = virtualFolders?.ToList() ?? [];

        // Retain a private, mutable copy so RebuildTreeView can regenerate the tree after a folder
        // is created without depending on the caller's snapshot (which may be a filtered copy).
        _treeAccounts = accounts.ToList();
        _treeFolders  = _treeAccounts
            .Where(a => cachedFolders.ContainsKey(a.Id))
            .ToDictionary(a => a.Id, a => cachedFolders[a.Id].ToList());

        // Open follows the selection: a header (outside the folder move/copy picker) or an IMAP path
        // segment carries no folder, so there is nothing to open. Reporting that through the control
        // itself reaches the user whatever their announcement settings are, unlike the "Choose a
        // folder." announcement in Commit, which AnnounceResults can switch off.
        OpenButton.IsEnabled = false;
        FolderTreeView.SelectedItemChanged += (_, _) =>
            OpenButton.IsEnabled = IsOpenable(FolderTreeView.SelectedItem as FolderTreeNode);

        RebuildTreeView();

        // Item containers are generated on a later dispatcher pass, so the opening selection has to
        // wait for one; until then there is nothing to select or focus.
        Loaded += (_, _) => Dispatcher.InvokeAsync(SelectOpeningNode, DispatcherPriority.Input);
    }

    /// <summary>
    /// Puts the selection — and keyboard focus — on the folder the user came from, so the picker
    /// opens somewhere meaningful instead of on an empty tree. When that folder is not in the tree
    /// (moving a folder excludes it, and an aggregate view is not a folder at all) the nearest
    /// standing-in node is used: the parent it was moved out of, else the first real folder, else —
    /// in the folder move/copy picker, when it is the only destination — the account root. Landing
    /// on nothing is never the answer — a tree with no selection announces the tree and no item, and
    /// leaves the user to guess that Down is what starts things.
    /// </summary>
    private void SelectOpeningNode()
    {
        if (FolderTreeView.ItemsSource is not IEnumerable<FolderTreeNode> roots)
        {
            FolderTreeView.Focus();
            return;
        }

        var target = (_initialFolder != null
                         ? TreeViewFocusHelper.FindFolderTreeNode(roots, _initialFolder)
                         : null)
                     ?? _openingNode;

        // The stand-in can itself be unopenable: a parent that only exists as a path segment keeps
        // its node as long as another child survives the exclusion, and landing on a row with Open
        // disabled is the same failure as landing on nothing, one step in. Prefer the nearest real
        // folder beneath it, so the user still starts near where they were.
        //
        // Never the account root while there is a real folder to open on, even in the folder move
        // picker where the root is a destination (#954): Enter on the opening row should not move a
        // folder somewhere as sweeping as the top level. The root is the last resort only when it is
        // the one destination left — the folder being moved was the account's only real folder, under
        // a path segment — because opening on nothing is worse.
        if (target is not { IsHeader: false, Folder: not null })
            target = (target != null ? FirstSelectable(target.Children) : null)
                     ?? FirstSelectable(roots)
                     ?? (OffersAccountRoot(roots) ? roots.First(n => n.IsHeader) : null);

        if (target == null || !TreeViewFocusHelper.SelectTreeViewNode(FolderTreeView, target))
            FolderTreeView.Focus();
    }

    private static FolderTreeNode? FirstSelectable(IEnumerable<FolderTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is { IsHeader: false, Folder: not null }) return node;
            if (FirstSelectable(node.Children) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// Whether each account appears as a header node above its folders. Always with several
    /// accounts, so the user can tell them apart. With one account, only when the picker offers New
    /// Folder (issue #950): the header is the only way to say "create this at the top level", beside
    /// Inbox and Sent, as selecting the account does in the main folder tree. Without it a
    /// single-account picker could only create a folder inside whichever folder was selected, since
    /// <see cref="SelectOpeningNode"/> always selects a real folder and so the "nothing selected"
    /// fallback in <see cref="TryResolveTreeCreateTarget"/> is never reached. Open stays disabled on
    /// the header, and the picker does not open on it, so the extra level costs a picker that cannot
    /// create folders nothing: those keep the flat single-account tree they had.
    ///
    /// <para>Also in the folder move/copy picker (issue #954), where the header is a destination in
    /// its own right — the top level of the account — and Open is enabled on it. There the picker
    /// opens on the header only as a last resort, when it is the one destination left (see
    /// <see cref="SelectOpeningNode"/>).</para>
    /// </summary>
    private bool ShowsAccountHeaders =>
        _treeAccounts is { Count: > 1 } || _folderCreator != null || _accountRootIsDestination;

    private void RebuildTreeView()
    {
        if (_treeAccounts == null || _treeFolders == null) return;

        var roots = new List<FolderTreeNode>();

        // Aggregates first, matching the main folder tree's order, so a user arriving from there
        // finds All Inboxes where they expect it. Leaf nodes: an aggregate has no children.
        foreach (var vf in _treeVirtualFolders)
            roots.Add(new FolderTreeNode { Folder = vf, Label = vf.DisplayName });

        foreach (var account in _treeAccounts)
        {
            if (!_treeFolders.TryGetValue(account.Id, out var folders) || folders.Count == 0)
                continue;

            var nodes = FolderTreeBuilder.Build(folders, ShowsAccountHeaders ? account : null);
            ExpandAll(nodes);
            roots.AddRange(nodes);
        }

        if (_excludeFolder != null)
        {
            // Where the excluded folder sat, captured before it is removed: for a move or copy that
            // is the folder the user came from, and the closest thing to it that survives into the
            // destination tree. For a top-level folder that is its account root, which
            // SelectOpeningNode steps past to a real folder beneath it — the picker never opens on a
            // header.
            _openingNode = FindParentOfFolder(roots, _excludeFolder);
            _sourceIsTopLevel = _openingNode is { IsHeader: true };

            RemoveFolderSubtree(roots, _excludeFolder);
            PruneEmptySyntheticNodes(roots);

            // The parent may itself have been a path segment that the exclusion just emptied.
            if (_openingNode != null && !Contains(roots, _openingNode))
                _openingNode = null;
        }

        FolderTreeView.ItemsSource = roots;
    }

    private static FolderTreeNode? FindParentOfFolder(IEnumerable<FolderTreeNode> nodes, MailFolderModel folder)
    {
        foreach (var node in nodes)
        {
            if (node.Children.Any(c => c.Folder is { } f &&
                                       f.AccountId == folder.AccountId &&
                                       string.Equals(f.FullName, folder.FullName, StringComparison.Ordinal)))
                return node;

            if (FindParentOfFolder(node.Children, folder) is { } found) return found;
        }
        return null;
    }

    private static bool Contains(IEnumerable<FolderTreeNode> nodes, FolderTreeNode target) =>
        nodes.Any(n => ReferenceEquals(n, target) || Contains(n.Children, target));

    /// <summary>
    /// Drops the node for <paramref name="folder"/>, and with it every subfolder underneath it,
    /// from the destination tree. A folder cannot be moved or copied into itself or into one of
    /// its own descendants, so offering those destinations only gives the user a way to reach a
    /// server error — and in a tree the source folder sits inline among the valid destinations,
    /// one mis-arrow away.
    /// </summary>
    private static void RemoveFolderSubtree(IList<FolderTreeNode> nodes, MailFolderModel folder)
    {
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            // Ordinal, not TreeViewFocusHelper.FoldersMatch: that compares FullName
            // case-insensitively, which would drop a sibling "archive" alongside "Archive" from the
            // destinations — and a Graph FullName is an opaque, case-sensitive id.
            if (nodes[i].Folder is { } f &&
                f.AccountId == folder.AccountId &&
                string.Equals(f.FullName, folder.FullName, StringComparison.Ordinal))
                nodes.RemoveAt(i);
            else
                RemoveFolderSubtree(nodes[i].Children, folder);
        }
    }

    /// <summary>
    /// Removes intermediate nodes left childless by <see cref="RemoveFolderSubtree"/>. An IMAP
    /// hierarchy synthesizes a node for each path segment that is not itself a mailbox; once the
    /// only folder beneath such a segment is gone, the node is a row that can be arrowed onto and
    /// never opened.
    /// </summary>
    private static void PruneEmptySyntheticNodes(IList<FolderTreeNode> nodes)
    {
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            PruneEmptySyntheticNodes(nodes[i].Children);
            if (nodes[i] is { Folder: null, IsHeader: false, Children.Count: 0 })
                nodes.RemoveAt(i);
        }
    }

    private static void ExpandAll(IEnumerable<FolderTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            node.IsExpanded = true;
            ExpandAll(node.Children);
        }
    }

    // Backwards-compatible single-virtual-folder convenience constructor.
    public FolderPickerWindow(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        MailFolderModel? allMailFolder,
        string? title = null)
        : this(accounts, cachedFolders,
               allMailFolder != null ? new[] { allMailFolder } : null,
               title,
               initialFolder: null)
    {
    }

    /// <summary>
    /// Picker for the folder tree's "Move Folder To" / "Copy Folder To" commands. The destination
    /// is a real folder in a hierarchy the user already knows from the folder tree, so it is shown
    /// as a tree rather than the flat list this dialog used to open with (issue #431). No search
    /// box: arrow keys and type-ahead are how the folder tree is navigated everywhere else.
    ///
    /// <para>Scoped to <paramref name="source"/>'s own account, for the same reason
    /// <c>MainWindow.BuildMessageFolderPicker</c> is: the backends move and copy by name over the
    /// <em>source</em> account's connection and never look at the destination's account, so a
    /// destination on another account either errors or — when both accounts have a folder of that
    /// name, "Archive" being the obvious case — silently acts on the wrong one. The flat list spelled
    /// the account into every row ("Work - Archive"); a tree carries it only on a header several rows
    /// up, so scoping is what keeps the two apart.</para>
    ///
    /// <para><paramref name="source"/> and its subfolders are left out of the tree — a folder cannot
    /// be moved or copied inside itself.</para>
    ///
    /// <para>The account is shown as the tree's root, and that root is a destination: Open on it
    /// means "the top level of this account", beside Inbox (issue #954). The caller reads
    /// <see cref="SelectedAccountRoot"/> and moves the folder with a null parent. The picker still
    /// never opens on the root while a real folder is there to open on, and a folder that is
    /// already at the top level is reported as such by the caller rather than moved.</para>
    ///
    /// <para>Returns <see langword="null"/> when scoping and exclusion leave nowhere to go —
    /// moving the only folder an account has, say. The caller must say why instead of putting up an
    /// empty dialog. Returning null rather than an unusable window is deliberate: a WPF
    /// <see cref="Window"/> joins <c>Application.Current.Windows</c> at construction and only leaves
    /// it on <see cref="Window.Close"/>, so a picker the caller decided not to show and then dropped
    /// keeps the app's <c>OnLastWindowClose</c> shutdown from ever firing — the zombie process that
    /// holds the single-instance mutex (issue #252). Closing it here makes that unforgettable.</para>
    ///
    /// <para>A named factory rather than a call-site flag so the presentation is testable without
    /// standing up a MainWindow — see <c>FolderPickerTreeTests</c>.</para>
    /// </summary>
    public static FolderPickerWindow? ForFolderMoveCopy(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        MailFolderModel source,
        string title,
        FolderRenameSupport? folderRenamer = null)
    {
        var picker = new FolderPickerWindow(
            accounts.Where(a => a.Id == source.AccountId),
            cachedFolders.Where(kv => kv.Key == source.AccountId)
                         .ToDictionary(kv => kv.Key, kv => kv.Value),
            title: title,
            useTreeView: true,
            excludeFolder: source,
            accountRootIsDestination: true,
            folderRenamer: folderRenamer);

        if (picker.HasSelectableFolders)
            return picker;

        picker.Close();
        return null;
    }

    /// <summary>
    /// The destination picker for a mail rule's target folder — the Rules Manager's "Choose Target
    /// Folder" and the server-rule editor's move/copy folder. A tree, for the same reason move/copy
    /// is one: the user is choosing a folder they already know from the main window's folder tree,
    /// and a flat alphabetical list of every folder on the account makes them find it again by name.
    ///
    /// <para>Scoped to <paramref name="accountId"/> — the rule's own account. A rule files mail
    /// within one mailbox, so another account's folder is either a name that does not exist there or,
    /// worse, one that does: "Archive" resolves on both and the rule quietly files into the wrong
    /// mailbox. The flat list this replaces offered every account's folders, spelling the account
    /// into each row ("Work - Archive"); a tree carries the account on a header several rows up, so
    /// scoping is what keeps them apart. Falls back to every account when the rule has no account, or
    /// when that account has no cached folders — an unscoped picker beats an empty one.</para>
    ///
    /// <para><paramref name="currentFolderKey"/> is the rule's existing target — <c>FullName</c> for
    /// IMAP, the opaque folder id for Graph, which is what <c>FullName</c> holds there too — so the
    /// picker opens on the folder the rule already files into. A rule that has no target yet passes
    /// null, and <see cref="SelectOpeningNode"/> stands in the first real folder: this picker, like
    /// every other, must not open with nothing selected.</para>
    ///
    /// <para><paramref name="folderCreator"/> turns on the "New Folder…" button (issue #645). Writing
    /// a rule is where a user decides a folder should exist — "file this newsletter under News" — so
    /// having to abandon the rule, create the folder in the main window, and start again is the
    /// wrong order of work. Same creator contract as the move/copy-message picker: create it,
    /// refresh the owning account, hand back that account's folders so the tree can rebuild in
    /// place. Null (the default) leaves the button hidden, and so does the unscoped fallback at the
    /// call to the constructor below.</para>
    /// </summary>
    public static FolderPickerWindow ForRuleTarget(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        Guid? accountId,
        string? currentFolderKey,
        string title,
        Func<Guid, string?, string, Task<IReadOnlyList<MailFolderModel>?>>? folderCreator = null,
        FolderRenameSupport? folderRenamer = null)
    {
        // Materialized once: read twice below, for the scoping and again for the fallback.
        var allAccounts    = accounts.ToList();
        var scopedAccounts = accountId is Guid id ? allAccounts.Where(a => a.Id == id).ToList() : [];
        var scopedFolders  = accountId is Guid fid && cachedFolders.TryGetValue(fid, out var owned) && owned.Count > 0
            ? new Dictionary<Guid, List<MailFolderModel>> { [fid] = owned }
            : null;

        // Scope only when it leaves something to pick; otherwise show every account rather than an
        // empty tree the user cannot get a folder out of.
        var useScoped = scopedAccounts.Count > 0 && scopedFolders != null;

        var pickerAccounts = useScoped ? scopedAccounts : allAccounts;
        var folders = useScoped ? scopedFolders! : cachedFolders;
        var initial = string.IsNullOrEmpty(currentFolderKey)
            ? null
            : folders.Values.SelectMany(f => f)
                     .FirstOrDefault(f => string.Equals(f.FullName, currentFolderKey, StringComparison.Ordinal));

        return new FolderPickerWindow(
            pickerAccounts,
            folders,
            title: title,
            initialFolder: initial,
            useTreeView: true,
            // No creator, no New Folder button — and only on the tree scoped to the rule's own
            // account. The button creates under whichever node is selected, so on the unscoped
            // fallback above it would make the folder in one mailbox while the rule files into
            // another: worse than the wrong-folder pick that fallback already allows, because the
            // user watches the folder appear and reasonably concludes the target is real.
            folderCreator: useScoped ? folderCreator : null,
            // Rename (#1083) is offered either way: it renames the folder where it is, in its own
            // account, so the unscoped fallback cannot misdirect it.
            folderRenamer: folderRenamer);
    }

    /// <summary>
    /// The picker for Settings → Startup (#516). A tree, like the other destination pickers, because
    /// the user is choosing a folder they already know from the main window's folder tree.
    ///
    /// <para>Deliberately <b>unscoped</b>, unlike <see cref="ForFolderMoveCopy"/> and
    /// <see cref="ForRuleTarget"/>. Those two scope to one account because their backends act by
    /// folder <i>name</i> over that account's connection, so offering another account's "Archive"
    /// silently operates on the wrong mailbox. A startup folder does the opposite: it is one global
    /// choice across every account, stored with its owning account id, and resolved by that pair. So
    /// the account-collision hazard does not apply, and scoping would make most of the tree
    /// unreachable.</para>
    ///
    /// <para><paramref name="virtualFolders"/> carries the aggregates — All Inboxes, All Mail and the
    /// rest — because "open me in All Inboxes" is the most-requested form of this setting, and they
    /// are legitimate startup destinations even though no other destination picker offers them.</para>
    ///
    /// <para>Opens on the current choice: <paramref name="currentAccountId"/> plus
    /// <paramref name="currentKey"/> for a real folder, or the matching aggregate for a virtual one.
    /// A picker must not open with nothing selected — <see cref="SelectOpeningNode"/> stands in the
    /// first real folder when there is no current choice to land on.</para>
    /// </summary>
    public static FolderPickerWindow ForStartupFolder(
        IEnumerable<AccountModel> accounts,
        IReadOnlyDictionary<Guid, List<MailFolderModel>> cachedFolders,
        IEnumerable<MailFolderModel> virtualFolders,
        string? currentKey,
        Guid? currentAccountId)
    {
        var virtualList = virtualFolders?.ToList() ?? [];

        MailFolderModel? initial = null;
        if (!string.IsNullOrEmpty(currentKey))
        {
            initial = currentAccountId is Guid acct && acct != Guid.Empty
                ? (cachedFolders.TryGetValue(acct, out var owned)
                    ? owned.FirstOrDefault(f => string.Equals(f.FullName, currentKey, StringComparison.Ordinal))
                    : null)
                // A virtual key is stored without the NUL sentinel prefix; the aggregates carry it.
                : virtualList.FirstOrDefault(f =>
                    string.Equals(f.FullName, "\x00" + currentKey, StringComparison.Ordinal));
        }

        return new FolderPickerWindow(
            accounts,
            cachedFolders,
            virtualFolders: virtualList,
            title: Strings.FolderPicker_StartupTitle,
            initialFolder: initial,
            useTreeView: true);
    }

    private static bool IsInbox(MailFolderModel folder) =>
        folder.Kind == SpecialFolderKind.Inbox ||
        folder.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Human-readable folder path for display. IMAP keeps its separator-delimited FullName; Graph
    /// (whose FullName is an opaque id) is reconstructed from DisplayNames up the ParentId chain,
    /// e.g. "Inbox/Projects/2026", so the picker never shows a raw folder id.
    /// </summary>
    internal static string BuildFolderPath(
        MailFolderModel folder, IReadOnlyDictionary<string, MailFolderModel> byId)
        => Helpers.FolderPaths.Build(folder, byId);

    private bool FilterItem(object item)
    {
        if (item is not FolderPickerItem folder)
            return false;

        var query = SearchBox?.Text?.Trim();
        if (string.IsNullOrEmpty(query))
            return true;

        return folder.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _view?.Refresh();
        SelectFirstVisibleItem();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                Commit();
                break;
            case Key.Down:
                e.Handled = true;
                FocusSelectedFolder();
                break;
            case Key.Escape:
                e.Handled = true;
                if (!string.IsNullOrEmpty(SearchBox.Text))
                {
                    SearchBox.Clear();
                    FocusSelectedFolder();
                }
                else
                {
                    DialogResult = false;
                }
                break;
        }
    }

    private void FolderListBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Commit();
            return;
        }

        // Space inside a name being typed. The list box takes the key to select the focused item, so it
        // never arrives as text; one that doesn't follow typed letters is left to the list box.
        if (e.Key == Key.Space && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift &&
            _typeAhead.IsTyping(FolderListBox))
        {
            _typeAhead.TrySelect(" ", FolderListBox, SelectInList);
            e.Handled = true;
            return;
        }

        if (TreeViewFocusHelper.TryTypeAheadBackspace(e, _typeAhead, FolderListBox)) return;

        if (IsSearchGesture(e))
        {
            // "/" goes to the search box, unless it carries on a folder path being typed, such as
            // "Clients/2024".
            e.Handled = true;
            if (_typeAhead.IsTyping(FolderListBox) &&
                _typeAhead.TrySelect("/", FolderListBox, SelectInList, recordUnmatched: false))
                return;

            BeginSearch();
        }
    }

    private void FolderListBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (TreeViewFocusHelper.ModifiersAllowTypeAhead &&
            _typeAhead.TrySelect(e.Text, FolderListBox, SelectInList))
            e.Handled = true;
    }

    /// <summary>Selects and focuses the folder the typed text means; false when none matches.</summary>
    private bool SelectInList(string typed)
    {
        var items = FolderListBox.Items.Cast<FolderPickerItem>().ToList();
        var index = FindByTypedName(items, FolderListBox.SelectedIndex, typed);
        if (index < 0) return false;

        FolderListBox.SelectedIndex = index;
        // The list is virtualized: the item has no container to focus until it is scrolled to.
        FolderListBox.ScrollIntoView(items[index]);
        FolderListBox.UpdateLayout();
        (FolderListBox.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem)?.Focus();
        return true;
    }

    /// <summary>
    /// The folder for the typed text (#1429): by its path first, so typing a folder's own name works
    /// whichever account it is in, then by the name it is shown by, "Club - INBOX", then by its own last
    /// shown name, so "Old Mail" finds "Clients/Old Mail" (a special folder by the name it is shown by,
    /// never the server's, #1313). A name typed whole comes before one that only
    /// starts that way, and among whole names the same order holds.
    /// </summary>
    internal static int FindByTypedName(IReadOnlyList<FolderPickerItem> items, int selected, string typed) =>
        TypeAheadMatcher.FindNextName(items, selected, typed, i => i.FolderPath, i => i.DisplayName, i => i.Folder.ShownName);

    private static bool IsSearchGesture(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        return (key == Key.Oem2 || key == Key.Divide) && Keyboard.Modifiers == ModifierKeys.None;
    }

    private void BeginSearch()
    {
        SearchBox.Clear();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
    }

    private void FolderListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Commit();

    private void FolderTreeView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Commit();
            return;
        }

        TreeViewFocusHelper.TryTypeAheadBackspace(e, _typeAhead, FolderTreeView);
    }

    // Type-ahead over the visible tree, same behavior as the main window's folder tree
    // (accumulating prefix, wrap-around). See the XAML note on FolderTreeView for why this is
    // hand-rolled rather than WPF TextSearch.
    private void FolderTreeView_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!TreeViewFocusHelper.ModifiersAllowTypeAhead)
            return;

        if (FolderTreeView.ItemsSource is IEnumerable<FolderTreeNode> roots &&
            _typeAhead.TrySelect(e.Text, FolderTreeView,
                prefix => TreeViewFocusHelper.TrySelectNextMatch(FolderTreeView, roots, prefix)))
            e.Handled = true;
    }

    /// <summary>
    /// Reads the modifier state for a key event. Shipped behaviour asks the event's own keyboard
    /// device — which is <c>Keyboard.PrimaryDevice</c>, so it reports whatever is <em>physically
    /// held right now</em>. That is correct in the app and untestable: a synthesized
    /// <see cref="KeyEventArgs"/> carries no modifier state of its own, so a test that raises one
    /// is at the mercy of whatever the machine's keyboard happens to be doing. Tests assign this
    /// instead; nothing in the app does. Same device, same reason, as
    /// <see cref="Helpers.TabStripNavigation.ModifiersOf"/>.
    /// </summary>
    internal static Func<KeyEventArgs, ModifierKeys> ModifiersOf { get; set; } =
        e => e.KeyboardDevice.Modifiers;

    /// <summary>
    /// Tab and Shift+Tab across the boundary between the folder tree and the buttons.
    ///
    /// <para>WPF cannot enter a <see cref="TreeView"/> by reverse traversal: <c>TreeViewItem</c>
    /// leaves <c>IsTabStop</c> false, so Shift+Tab out of the New Folder button found no tab stop
    /// inside the tree, skipped the tree altogether and wrapped round to Cancel. The folders the
    /// user had just tabbed away from were the one thing Shift+Tab could not get back to. Forward
    /// traversal works by a different route — Tab into a <c>TabNavigation="Once"</c> container goes
    /// to the container's focused descendant, not to a tab stop — which is why only one direction
    /// was broken.</para>
    ///
    /// <para>Making the items tab stops was measured first and is worse: reverse entry then lands
    /// on the first folder rather than the selected one, and Shift+Tab from there does not leave
    /// the tree at all. So the whole boundary is wired here instead, in one place with one set of
    /// rules, rather than half of it here and half in the framework.</para>
    ///
    /// <para>Tree presentation only. The flat list traverses correctly in both directions —
    /// <c>ListBoxItem</c> is a tab stop — and is left to WPF.</para>
    /// </summary>
    private bool HandleTreeTab(KeyEventArgs e)
    {
        if (!_useTreeView || FolderTreeView.Visibility != Visibility.Visible) return false;

        // Anything else held is not ours: Ctrl+Tab and friends belong to whatever owns them.
        var modifiers = ModifiersOf(e);
        if (modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        var shift = modifiers == ModifierKeys.Shift;

        // In tree mode the search box and the flat list are collapsed, so the ring is exactly:
        // tree → New Folder (when shown) → Open (when enabled) → Cancel → tree.
        var first = FirstFocusableButton;

        if (IsInFolderTree(e.OriginalSource))
        {
            e.Handled = true;
            (shift ? CancelButton : first).Focus();
            return true;
        }

        var neighbour = shift ? first : CancelButton;
        if (!ReferenceEquals(e.OriginalSource, neighbour)) return false;

        e.Handled = true;
        FocusTreeSelection();
        return true;
    }

    /// <summary>
    /// The first button Tab can actually land on, which is not always the first one declared.
    /// New Folder is only shown where a folder can be created, and Open greys out whenever the
    /// selection carries no folder — an account header, or an IMAP path segment that is not itself
    /// a mailbox. Focusing a disabled button does nothing and reports nothing, so handing Tab to
    /// one while marking the key handled strands the user in the tree with no way forward. Cancel
    /// is always shown and always enabled, so this never comes back empty.
    /// </summary>
    private Button FirstFocusableButton
    {
        get
        {
            if (NewFolderButton is { Visibility: Visibility.Visible, IsEnabled: true }) return NewFolderButton;
            if (OpenButton is { Visibility: Visibility.Visible, IsEnabled: true }) return OpenButton;
            return CancelButton;
        }
    }

    /// <summary>Whether a key event came from inside the folder tree, nested items included.</summary>
    private bool IsInFolderTree(object? source)
    {
        // Walking the containers rather than the visual tree: a nested TreeViewItem's
        // ItemsControlFromItemContainer is its parent item, not the TreeView.
        var item = source as TreeViewItem;
        while (item != null)
        {
            var owner = ItemsControl.ItemsControlFromItemContainer(item);
            if (ReferenceEquals(owner, FolderTreeView)) return true;
            item = owner as TreeViewItem;
        }

        // Fallback for a real keypress whose source is something other than the item container.
        return FolderTreeView.IsKeyboardFocusWithin;
    }

    /// <summary>
    /// Puts focus back on the selected folder, so Shift+Tab returns the user to where they were in
    /// the tree rather than to its first row. Falls back to the opening selection when nothing is
    /// selected — the picker must never leave the user in a tree with no current item.
    /// </summary>
    private void FocusTreeSelection()
    {
        if (FolderTreeView.SelectedItem is FolderTreeNode selected &&
            TreeViewFocusHelper.SelectTreeViewNode(FolderTreeView, selected))
            return;

        // Focus the tree without touching the selection. A guard, not a path with a known way in:
        // SelectTreeViewNode walks only expanded subtrees, but collapsing an ancestor is not a way
        // to reach it — WPF moves the selection up to the collapsed ancestor itself, whose
        // container is still there. It is written this way because the alternative, re-selecting
        // the folder the picker opened on, would silently change the destination and file the mail
        // somewhere the user never chose. An empty tree is the one case that lands here.
        FolderTreeView.Focus();
    }

    // Alt+N (New Folder), Alt+O (Open), Alt+C (Cancel) are wired explicitly rather than as
    // button mnemonics, because a bare mnemonic letter fires without Alt when focus isn't in a
    // text field and steals type-ahead (see the XAML notes on the buttons). Handled window-wide
    // so they work whatever picker control has focus.
    private void FolderPicker_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // While the rename box is open (#1083) its own Enter and Escape are what count, and the
        // picker's shortcuts stand aside: Alt+O would open a folder the user is halfway through
        // renaming.
        if (_renaming != null) return;

        // F2 renames the folder in focus (#1083), in the tree or the list, as F2 does in the main
        // window's folder tree. In-control, like the arrow keys: the picker has no command registry.
        if (e.Key == Key.F2 && _folderRenamer != null && ModifiersOf(e) == ModifierKeys.None &&
            (FolderTreeView.IsKeyboardFocusWithin || FolderListBox.IsKeyboardFocusWithin))
        {
            e.Handled = true;
            BeginRename(_useTreeView ? FolderTreeView.SelectedItem : FolderListBox.SelectedItem);
            return;
        }

        if (e.Key == Key.Tab && HandleTreeTab(e)) return;

        // With Alt held, the character arrives as a System key; the real key is in SystemKey.
        // Exactly Alt, not "Alt among others": AltGr reports as Ctrl+Alt, and on layouts where
        // AltGr+O/C/N produce letters those keystrokes must reach type-ahead, not the buttons.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers != ModifierKeys.Alt)
            return;

        // The letters are Strings beside the button labels, so a translation that renames a button
        // can give it a matching letter.
        if (key == Helpers.AltLetters.KeyFor(Strings.FolderPicker_NewFolderLetter) && NewFolderButton.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            NewFolderButton_Click(NewFolderButton, new RoutedEventArgs());
        }
        else if (key == Helpers.AltLetters.KeyFor(Strings.FolderPicker_OpenLetter))
        {
            e.Handled = true;
            Commit();
        }
        else if (key == Helpers.AltLetters.KeyFor(Strings.FolderPicker_CancelLetter))
        {
            e.Handled = true;
            DialogResult = false;
        }
    }

    private void FolderTreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // A double-click on the account root also expands or collapses it. Where the root is a
        // destination (#954) committing would move the folder to the top level on what was meant as
        // a collapse, so the root takes Open or Enter, never a double-click.
        if (_accountRootIsDestination && FolderTreeView.SelectedItem is FolderTreeNode { IsHeader: true }) return;
        Commit();
    }

    private void OpenButton_Click(object sender, RoutedEventArgs e) => Commit();

    // Create a folder from within the picker (move/copy-message flow, tree view only). The parent
    // is the currently selected folder, or the account root when a header / nothing is selected.
    // After creation the tree is rebuilt from the refreshed folder list and the new folder selected
    // so the user can immediately Open it as the move/copy destination.
    private async void NewFolderButton_Click(object sender, RoutedEventArgs e) =>
        await CreateFolderAtSelectionAsync(PromptForFolderName);

    /// <summary>Asks for the new folder's name; null when the user cancels.</summary>
    private string? PromptForFolderName(string parentLabel)
    {
        var dlg = new NewFolderDialog { Owner = this, ParentFolderName = parentLabel };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    /// <summary>
    /// The body of New Folder, with the name prompt passed in so tests can drive the whole path —
    /// where the folder goes, what the creator is handed, and what is selected afterwards — without
    /// a modal <see cref="NewFolderDialog"/> they cannot answer. <paramref name="promptForName"/> is
    /// given the label of the parent the folder will be created in.
    /// </summary>
    internal async Task CreateFolderAtSelectionAsync(Func<string, string?> promptForName)
    {
        if (_folderCreator == null || !_useTreeView || _treeFolders == null) return;
        if (!TryResolveTreeCreateTarget(out var accountId, out var parentFullName, out var parentLabel))
        {
            // Nothing selected that says which account and which parent — a path-only node, which
            // is not a folder to create inside, say. An enabled button that does nothing at all is a dead end, and
            // silence is how it reads to a screen reader, so name the missing input. "Where" rather
            // than "which folder": an account header is a legal parent too.
            AccessibilityHelper.Announce(
                this, Strings.FolderPicker_ChooseWhereToCreate,
                category: AnnouncementCategory.Result);
            return;
        }

        if (promptForName(parentLabel) is not { } name) return;

        IReadOnlyList<MailFolderModel>? updated;
        string? reason = null;
        try
        {
            updated = await _folderCreator(accountId, parentFullName, name);
        }
        catch (Exception ex)
        {
            // The creator's exception carries the reason — a duplicate name, a slash in it — which
            // is the user's to correct, and the only other place it is written is the main window's
            // status text, behind this modal picker (#794).
            updated = null;
            reason  = ex.Message;
        }
        if (updated == null)
        {
            // Nothing else changes on failure, so without this the user is left believing the
            // folder was made.
            AccessibilityHelper.Announce(
                this,
                reason is null
                    ? StringsHelper.Format(Strings.FolderPicker_CouldNotCreate, name)
                    : StringsHelper.Format(Strings.FolderPicker_CouldNotCreateBecause, name, reason),
                category: AnnouncementCategory.Result);
            return;
        }

        _treeFolders[accountId] = updated.ToList();
        RebuildTreeView();

        // Container generation for the freshly-assigned ItemsSource completes on a later dispatcher
        // pass; select the new node once it exists so focus lands on it for the screen reader.
        // Fire-and-forget: the selection is a UI side effect with nothing to await on.
        _ = Dispatcher.InvokeAsync(
            () => SelectCreatedTreeNode(accountId, parentFullName, name),
            DispatcherPriority.Input);
    }

    private bool TryResolveTreeCreateTarget(out Guid accountId, out string? parentFullName, out string parentLabel)
    {
        accountId = Guid.Empty;
        parentFullName = null;
        parentLabel = string.Empty;

        var node = FolderTreeView.SelectedItem as FolderTreeNode;

        // A real folder is selected → create a subfolder beneath it.
        if (node is { IsHeader: false, Folder: { } folder })
        {
            accountId = folder.AccountId;
            parentFullName = folder.FullName;
            parentLabel = folder.ShownName;
            return true;
        }

        // A header (account) node is selected → create at that account's root. Matched on the id the
        // tree builder stamps on the header (FolderTreeBuilder, #31) rather than on its text:
        // AccountLabel is AccountName ?? Username, nothing makes it unique, and two accounts both
        // called "Work" would silently put the folder in the first one's mailbox.
        if (node is { IsHeader: true, AccountId: Guid headerAccountId } && _treeAccounts != null)
        {
            var acct = _treeAccounts.FirstOrDefault(a => a.Id == headerAccountId);
            if (acct != null)
            {
                accountId = acct.Id;
                parentLabel = acct.AccountLabel;
                return true;
            }
        }

        // Nothing selected → fall back to the sole account's root. Unambiguous with one account;
        // with several we can't guess a destination. Rarely reached: a picker that offers New Folder
        // shows the account header (ShowsAccountHeaders, #950) and opens on a real folder.
        //
        // Deliberately not for an IMAP path segment (a node with no folder that is not a header):
        // the user chose "Lists", and quietly creating the folder at the top level instead is the
        // wrong place. Now that the header is there to choose for the top level, the segment gets
        // the "Choose where" announcement below, as it always did in a multi-account tree.
        if (node == null && _treeFolders != null && _treeFolders.Count == 1 && _treeAccounts != null)
        {
            var acct = _treeAccounts.FirstOrDefault(a => _treeFolders.ContainsKey(a.Id));
            if (acct != null)
            {
                accountId = acct.Id;
                parentLabel = acct.AccountLabel;
                return true;
            }
        }

        return false;
    }

    private void SelectCreatedTreeNode(Guid accountId, string? parentFullName, string name)
    {
        if (FolderTreeView.ItemsSource is not IEnumerable<FolderTreeNode> roots) return;

        // Siblings of the new folder: the parent's children, the account header's children, or the
        // top level (a tree with no account headers).
        IEnumerable<FolderTreeNode> siblings;
        if (parentFullName != null)
        {
            var parent = FindNodeByFolder(roots, accountId, parentFullName);
            siblings = parent?.Children ?? roots;
        }
        else
        {
            // Matched on the id the tree builder stamps on the header (#31), as in
            // TryResolveTreeCreateTarget, not on its children: an IMAP account whose top level is
            // all path segments has no child carrying a folder to match.
            var header = roots.FirstOrDefault(n => n is { IsHeader: true, AccountId: Guid id } && id == accountId);
            siblings = header?.Children ?? roots;
        }

        var created = siblings.FirstOrDefault(n =>
            !n.IsHeader && n.Folder?.AccountId == accountId &&
            string.Equals(n.Folder?.DisplayName, name, StringComparison.OrdinalIgnoreCase));

        var container = created != null ? ContainerFromNode(FolderTreeView, created) : null;
        if (container != null)
        {
            container.IsSelected = true;
            container.BringIntoView();
            container.Focus();
        }
        else
        {
            FolderTreeView.Focus();
        }
    }

    // ── Rename Folder (#1083) ────────────────────────────────────────────────
    // In place, in a box at the top of the picker, rather than in a window of its own: the picker is
    // already modal over the main window's WebView2, and a further window opened from inside that
    // loop is the nesting CLAUDE.md's Modal Dialog Rules warn about. A text box inside the picker is
    // no different from its search box.

    /// <summary>Whether the rename box is open. For tests.</summary>
    internal bool IsRenaming => _renaming != null;

    private void ContextMenu_RenameFolder_Click(object sender, RoutedEventArgs e)
    {
        var target = ((sender as MenuItem)?.Parent as ContextMenu)?.PlacementTarget as FrameworkElement;
        // The menu opens on the item under it, which need not be the selected one (a right-click):
        // select it, so what is renamed and what the picker shows as chosen agree.
        switch (target)
        {
            case TreeViewItem item: item.IsSelected = true; break;
            case ListBoxItem item:  item.IsSelected = true; break;
        }
        BeginRename(target?.DataContext);
    }

    /// <summary>
    /// Opens the rename box on <paramref name="selection"/> — a tree node or a list item — or says why
    /// it cannot be renamed. Returns whether the box opened.
    /// </summary>
    internal bool BeginRename(object? selection)
    {
        if (_folderRenamer == null || _renaming != null) return false;

        MailFolderModel folder;
        string label;
        switch (selection)
        {
            case FolderTreeNode { IsHeader: true } header:
                Say(StringsHelper.Format(Strings.MainVmParts_RenameRefusedAccount, header.Label));
                return false;
            case FolderTreeNode { Folder: null } segment:
                Say(StringsHelper.Format(Strings.MainVmParts_RenameRefusedPathPart, segment.Label));
                return false;
            case FolderTreeNode { Folder: { } nodeFolder } node:
                folder = nodeFolder;
                label  = node.Label;
                break;
            case FolderPickerItem item:
                folder = item.Folder;
                label  = item.Folder.ShownName;
                break;
            default:
                Say(Strings.FolderPicker_ChooseFolderToRename);
                return false;
        }

        if (_folderRenamer.RefusalFor(folder) is { } refusal)
        {
            Say(refusal);
            return false;
        }

        _renaming = folder;
        // A Label reads a single underscore as an access key, which would swallow it from "to_do".
        RenameLabel.Content = StringsHelper.Format(Strings.RenameFolderVm_Prompt, label.Replace("_", "__", StringComparison.Ordinal));
        RenameBox.Text = folder.DisplayName;
        SearchBox.Visibility = Visibility.Collapsed;
        RenamePanel.Visibility = Visibility.Visible;
        SetFoldersEnabled(false);

        RenameBox.Focus();
        Keyboard.Focus(RenameBox);
        RenameBox.SelectAll();
        return true;
    }

    private void RenameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            // Handled here, before the picker's own Open (IsDefault) and Cancel (IsCancel) see them:
            // Enter renames rather than choosing the folder, and Escape closes the box, not the picker.
            case Key.Enter:
                e.Handled = true;
                _ = CommitRenameAsync();
                break;
            case Key.Escape:
                e.Handled = true;
                if (!_renameBusy && _renaming is { } folder)
                    EndRename(folder.AccountId, folder.FullName, announcement: null);
                break;
        }
    }

    /// <summary>
    /// Renames the folder in the box to what is typed there. On success the picker's folders are
    /// rebuilt from the account's new list and focus lands on the renamed folder, whose new name is
    /// read as it does; anything else the rename changed is said after. A refusal keeps the box open,
    /// says why and selects the name for retyping.
    /// </summary>
    internal async Task CommitRenameAsync()
    {
        if (_folderRenamer == null || _renaming is not { } folder || _renameBusy) return;

        // While the server works the picker cannot be closed (Cancel is unavailable, and OnClosing
        // refuses Alt+F4): its caller catches the main window up as soon as the picker closes, and a
        // rename that finished after that would have nobody left to catch it up.
        _renameBusy = true;
        RenameBox.IsReadOnly = true;
        CancelButton.IsEnabled = false;
        FolderRenameResult result;
        try
        {
            result = await _folderRenamer.RenameAsync(folder, RenameBox.Text);
        }
        catch (Exception ex)
        {
            // The renamer reports its own failures; this is for one it did not foresee, which must
            // still be heard rather than leave the box looking stuck.
            LogService.Log("FolderPicker: rename", ex);
            var reason = StringsHelper.Format(Strings.MainVmParts_RenameFailed, folder.ShownName, ex.Message);
            result = new FolderRenameResult(false, reason, reason);
        }
        finally
        {
            _renameBusy = false;
            RenameBox.IsReadOnly = false;
            CancelButton.IsEnabled = true;
        }

        if (!result.Succeeded)
        {
            Say(result.Message);
            RenameBox.Focus();
            RenameBox.SelectAll();
            return;
        }

        var accountId   = folder.AccountId;
        var newFullName = result.Rename?.NewFullName ?? folder.FullName;
        if (result.AccountFolders is { } fresh)
        {
            if (_useTreeView && _treeFolders != null && _treeFolders.ContainsKey(accountId))
            {
                _treeFolders[accountId] = fresh.ToList();
                RebuildTreeView();
            }
            else if (!_useTreeView && _listFolders.ContainsKey(accountId))
            {
                _listFolders[accountId] = fresh.ToList();
                PopulateFlatList();
                _view?.Refresh();
            }
        }

        EndRename(accountId, newFullName, result.Announcement);
    }

    /// <summary>
    /// Closes the rename box and puts focus on the folder named by <paramref name="accountId"/> and
    /// <paramref name="fullName"/>: the renamed folder, or on Escape the one the box was opened on.
    /// </summary>
    private void EndRename(Guid accountId, string fullName, string? announcement)
    {
        _renaming = null;
        RenamePanel.Visibility = Visibility.Collapsed;
        if (!_useTreeView) SearchBox.Visibility = Visibility.Visible;
        SetFoldersEnabled(true);

        // Item containers for a rebuilt tree or list exist only after a later layout pass.
        _ = Dispatcher.InvokeAsync(() =>
        {
            FocusFolder(accountId, fullName);
            // After focus, so it is not cut off by the folder's name being read as focus arrives.
            if (!string.IsNullOrEmpty(announcement))
                _ = Dispatcher.InvokeAsync(() => Say(announcement!), DispatcherPriority.ContextIdle);
        }, DispatcherPriority.Input);
    }

    private void SetFoldersEnabled(bool enabled)
    {
        FolderTreeView.IsEnabled = enabled;
        FolderListBox.IsEnabled  = enabled;
        NewFolderButton.IsEnabled = enabled;
        OpenButton.IsEnabled = enabled &&
            (!_useTreeView || IsOpenable(FolderTreeView.SelectedItem as FolderTreeNode));
    }

    private void FocusFolder(Guid accountId, string fullName)
    {
        if (_useTreeView)
        {
            if (FolderTreeView.ItemsSource is IEnumerable<FolderTreeNode> roots &&
                FindNodeByFolder(roots, accountId, fullName) is { } node &&
                TreeViewFocusHelper.SelectTreeViewNode(FolderTreeView, node))
                return;
            FocusTreeSelection();
            return;
        }

        var item = _items.FirstOrDefault(i => i.Folder.AccountId == accountId &&
                                              string.Equals(i.Folder.FullName, fullName, StringComparison.Ordinal));
        if (item != null && (_view == null || _view.Cast<FolderPickerItem>().Contains(item)))
            FolderListBox.SelectedItem = item;
        FocusSelectedFolder();
    }

    private void Say(string text) =>
        AccessibilityHelper.Announce(this, text, category: AnnouncementCategory.Result);

    protected override void OnClosing(CancelEventArgs e)
    {
        // See CommitRenameAsync: not while a rename is on its way to the server.
        if (_renameBusy)
        {
            e.Cancel = true;
            Say(Strings.RenameFolder_WaitForRename);
        }
        base.OnClosing(e);
    }

    /// <summary>
    /// Fills the flat list from the accounts and folders it was given: the virtual folders first,
    /// then each account's own All Mail and its folders, Inbox first and the rest by path.
    /// </summary>
    private void PopulateFlatList()
    {
        _items.Clear();

        foreach (var vf in _listVirtualFolders)
            _items.Add(new FolderPickerItem(vf, null, vf.DisplayName, vf.DisplayName));

        foreach (var account in _listAccounts)
        {
            if (!_listFolders.TryGetValue(account.Id, out var folders) || folders.Count == 0)
                continue;

            if (_listAccountMailFolders != null &&
                _listAccountMailFolders.TryGetValue(account.Id, out var accountMailFolder))
            {
                _items.Add(new FolderPickerItem(
                    accountMailFolder,
                    account,
                    accountMailFolder.DisplayName,
                    StringsHelper.Format(Strings.FolderPicker_ItemName, account.AccountLabel, accountMailFolder.DisplayName)));
            }

            // Graph references parents by id, so a folder's FullName is an opaque id — build a
            // readable path from DisplayNames. IMAP carries a separator path in FullName already, and
            // looks up only the folder at the top of a path, so its name is shown as the tree shows
            // it ("Archief/2024" in Dutch only when Archive is the account's own).
            var byId = new Dictionary<string, MailFolderModel>(StringComparer.Ordinal);
            foreach (var f in folders) byId.TryAdd(f.FullName, f);

            foreach (var (folder, folderPath) in folders
                         .Where(f => !f.IsHeader)
                         .Select(f => (Folder: f, Path: BuildFolderPath(f, byId)))
                         .OrderBy(x => IsInbox(x.Folder) ? 0 : 1)
                         .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
            {
                _items.Add(new FolderPickerItem(
                    folder,
                    account,
                    folderPath,
                    StringsHelper.Format(Strings.FolderPicker_ItemName, account.AccountLabel, folderPath)));
            }
        }
    }

    private static FolderTreeNode? FindNodeByFolder(
        IEnumerable<FolderTreeNode> nodes, Guid accountId, string fullName)
    {
        foreach (var node in nodes)
        {
            if (!node.IsHeader && node.Folder?.AccountId == accountId &&
                string.Equals(node.Folder?.FullName, fullName, StringComparison.Ordinal))
                return node;

            var found = FindNodeByFolder(node.Children, accountId, fullName);
            if (found != null) return found;
        }
        return null;
    }

    private static TreeViewItem? ContainerFromNode(ItemsControl parent, FolderTreeNode target)
    {
        for (int i = 0; i < parent.Items.Count; i++)
        {
            if (parent.ItemContainerGenerator.ContainerFromIndex(i) is not TreeViewItem tvi)
                continue;
            if (ReferenceEquals(parent.Items[i], target))
                return tvi;
            var found = ContainerFromNode(tvi, target);
            if (found != null) return found;
        }
        return null;
    }

    private void SelectFirstVisibleItem()
    {
        var first = _view?.Cast<FolderPickerItem>().FirstOrDefault();
        FolderListBox.SelectedItem = first;
        if (first != null)
            FolderListBox.ScrollIntoView(first);
    }

    private void FocusSelectedFolder()
    {
        if (FolderListBox.SelectedIndex < 0)
            SelectFirstVisibleItem();

        if (FolderListBox.SelectedItem is { } item)
            FolderListBox.ScrollIntoView(item);

        FolderListBox.Focus();
    }

    private bool TrySelectInitialFolder()
    {
        if (_initialFolder == null)
            return false;

        var match = _items.FirstOrDefault(i => FoldersMatch(i.Folder, _initialFolder));
        if (match == null)
            return false;

        FolderListBox.SelectedItem = match;
        FolderListBox.ScrollIntoView(match);
        return true;
    }

    private static bool FoldersMatch(MailFolderModel a, MailFolderModel b) =>
        a.FullName.Equals(b.FullName, StringComparison.OrdinalIgnoreCase) &&
        (a.AccountId == b.AccountId || a.AccountId == Guid.Empty || b.AccountId == Guid.Empty);

    private void Commit()
    {
        if (_useTreeView)
        {
            if (TakeTreeSelection())
                DialogResult = true;
            return;
        }

        if (FolderListBox.SelectedItem is not FolderPickerItem item)
            return;

        SelectedFolder = item.Folder;
        SelectedAccount = item.Account;
        DialogResult = true;
    }

    /// <summary>
    /// Records the tree's selection as the result — a folder, or in the folder move/copy picker an
    /// account root — and returns true; or says there is nothing to open and returns false. Split
    /// from <see cref="Commit"/> so tests can check what a choice produces: setting
    /// <c>DialogResult</c> throws on a window that was not shown as a dialog.
    /// </summary>
    internal bool TakeTreeSelection()
    {
        var node = FolderTreeView.SelectedItem as FolderTreeNode;
        if (!IsOpenable(node))
        {
            // Account headers (outside the folder move/copy picker), and the path-only nodes an IMAP
            // hierarchy produces for a parent that is not itself a mailbox, carry no folder — there
            // is nothing to open. Say so rather than swallowing Enter and leaving the dialog looking
            // stuck.
            AccessibilityHelper.Announce(this, Strings.FolderPicker_ChooseAFolder, category: AnnouncementCategory.Result);
            return false;
        }

        if (node!.IsHeader)
        {
            // The folder move/copy picker's account root: the top level of that account (#954).
            SelectedAccountRoot = true;
            SelectedFolder = null;
            SelectedAccount = _treeAccounts?.FirstOrDefault(a => a.Id == node.AccountId);
            return true;
        }

        SelectedAccountRoot = false;
        SelectedFolder = node.Folder;
        return true;
    }

    // Internal (not private) so tests can check what typing in the flat list lands on.
    internal sealed class FolderPickerItem
    {
        public FolderPickerItem(
            MailFolderModel folder,
            AccountModel? account,
            string folderPath,
            string displayName)
        {
            Folder = folder;
            Account = account;
            FolderPath = folderPath;
            DisplayName = displayName;
            AccountName = account?.AccountLabel ?? string.Empty;
            SearchText = $"{DisplayName} {Folder.DisplayName} {Folder.ShownName} {Folder.FullName} {AccountName}";
        }

        public MailFolderModel Folder { get; }
        public AccountModel? Account { get; }
        public string FolderPath { get; }
        public string DisplayName { get; }
        public string AccountName { get; }
        public string SearchText { get; }
    }
}
