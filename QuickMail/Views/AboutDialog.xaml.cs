using System.Windows;
using System.Windows.Navigation;
using QuickMail.Resources;

namespace QuickMail.Views;

/// <summary>
/// Displays the application name, version number, the translator credit, and a link to the license.
/// </summary>
public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
        VersionText.Text = StringsHelper.Format(Strings.About_Version, Helpers.AppVersion.Full);
        Loaded += (_, _) => LicenseLink.Focus();
    }

    private void LicenseLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        // All ShellExecute launches go through the allow-list. See ExternalUriPolicy.
        Helpers.ExternalUriPolicy.TryOpenExternal(e.Uri.AbsoluteUri);
        e.Handled = true;
    }
}
