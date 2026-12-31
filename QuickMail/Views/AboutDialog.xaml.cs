using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using QuickMail.Resources;

namespace QuickMail.Views;

/// <summary>
/// Displays the application name, version number, a link to the license, and the contributors.
/// </summary>
public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
        VersionText.Text = StringsHelper.Format(Strings.About_Version, Helpers.AppVersion.Full);
        // Plain TextBlocks rather than an ItemsControl: a TextBlock generated inside a template
        // is left out of the UI Automation control view, and a screen reader then skips it.
        foreach (var contributor in Helpers.AppContributors.All)
            ContributorsPanel.Children.Add(new TextBlock { Text = contributor.DisplayText, TextWrapping = TextWrapping.Wrap });
        Loaded += (_, _) => LicenseLink.Focus();
    }

    private void LicenseLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        // All ShellExecute launches go through the allow-list. See ExternalUriPolicy.
        Helpers.ExternalUriPolicy.TryOpenExternal(e.Uri.AbsoluteUri);
        e.Handled = true;
    }
}
