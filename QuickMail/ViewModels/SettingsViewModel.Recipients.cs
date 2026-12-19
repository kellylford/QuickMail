using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.ViewModels;

// Settings → Composing → "Remember people I send to" (#1037).
public partial class SettingsViewModel
{
    /// <summary>
    /// Remember the people messages are sent to and suggest them while typing an address. Off by
    /// default. Saved with the rest of the settings; the store itself is <see cref="RecipientHistory"/>.
    /// </summary>
    [ObservableProperty]
    private bool _rememberRecipients;

    /// <summary>The master switch for address suggestions; the two sources below have no effect while it is off.</summary>
    [ObservableProperty]
    private bool _suggestAddresses;

    [ObservableProperty]
    private bool _suggestFromAddressBook;

    [ObservableProperty]
    private bool _suggestPeopleEmailed;

    /// <summary>Where remembered people are kept. Null where there is none (tests), which hides Forget.</summary>
    public IRecipientHistory? RecipientHistory
    {
        get => _recipientHistory;
        set
        {
            if (SetProperty(ref _recipientHistory, value))
                OnPropertyChanged(nameof(HasRecipientHistory));
        }
    }
    private IRecipientHistory? _recipientHistory;

    public bool HasRecipientHistory => _recipientHistory is not null;

    /// <summary>The outcome of Forget, which no control reports; the View announces it as a Result.</summary>
    public event Action<string>? RecipientResultAnnounced;

    /// <summary>
    /// Forgets everyone remembered, after asking. Takes effect at once rather than on Save: it is an
    /// action, like deleting a sound scheme, not a setting. The address book is not touched.
    /// </summary>
    [RelayCommand]
    private async Task ForgetRecipientsAsync()
    {
        if (_recipientHistory is null) return;
        var count = await _recipientHistory.CountAsync();
        if (count == 0)
        {
            RecipientResultAnnounced?.Invoke(Strings.SettingsVm_NoOneRemembered);
            return;
        }
        if (ConfirmRequested?.Invoke(ForgetRecipientsQuestion(count), Strings.SettingsVm_ForgetPeopleTitle) != true)
            return;
        try
        {
            await _recipientHistory.ClearAsync();
            RecipientResultAnnounced?.Invoke(ForgotRecipientsText(count));
        }
        catch (Exception ex)
        {
            LogService.Log("Settings: could not forget remembered recipients", ex);
            RecipientResultAnnounced?.Invoke(StringsHelper.Format(Strings.SettingsVm_ForgetPeopleFailed, ex.Message));
        }
    }

    /// <summary>The question Forget asks, for <paramref name="count"/> people remembered (one or more).</summary>
    internal static string ForgetRecipientsQuestion(int count) =>
        StringsHelper.Count(count, Strings.SettingsVm_ForgetPeopleQuestion_One, Strings.SettingsVm_ForgetPeopleQuestion_Other);

    /// <summary>What Forget says once it has forgotten <paramref name="count"/> people.</summary>
    internal static string ForgotRecipientsText(int count) =>
        StringsHelper.Count(count, Strings.SettingsVm_ForgotPeople_One, Strings.SettingsVm_ForgotPeople_Other);
}
