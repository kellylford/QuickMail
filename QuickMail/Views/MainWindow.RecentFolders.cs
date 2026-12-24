using System.Windows;
using System.Windows.Controls;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.Views;

// Recent folders on the Move to Folder and Copy to Folder submenus. Each menu that has those items
// fills them as it opens, from what that menu acts on, so the folders offered are the ones the
// messages at hand can be filed into. The submenus themselves are built by RecentFolderMenu.
public partial class MainWindow
{
    /// <summary>The Message menu and the message context menu: what Move to Folder acts on.</summary>
    private void FillMessageRecentFolderMenus(ItemsControl menu) =>
        RecentFolderMenu.Fill(menu, _vm.RecentDestinationsFor(CurrentMessageTarget().Messages),
            MoveMessageToFolderAsync, CopyMessageToFolderAsync);

    private void MessageContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        FillMessageRecentFolderMenus((ItemsControl)sender);
        _vm.RefreshMessageTarget();
        RefreshPrintTarget();
    }

    private void ConversationGroupContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        var messages = ConversationTree.SelectedItem is ConversationGroup group ? group.Messages : [];
        RecentFolderMenu.Fill((ItemsControl)sender, _vm.RecentDestinationsFor(messages),
            MoveConversationAsync, CopyConversationAsync);
    }

    private void SenderGroupContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        var messages = SenderGroupTree.SelectedItem is SenderGroup group ? group.Messages : [];
        RecentFolderMenu.Fill((ItemsControl)sender, _vm.RecentDestinationsFor(messages),
            MoveSenderGroupAsync, CopySenderGroupAsync);
    }

    private void ToGroupContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        var messages = ToGroupTree.SelectedItem is SenderGroup group ? group.Messages : [];
        RecentFolderMenu.Fill((ItemsControl)sender, _vm.RecentDestinationsFor(messages),
            MoveToGroupAsync, CopyToGroupAsync);
    }
}
