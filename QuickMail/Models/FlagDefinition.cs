using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace QuickMail.Models;

public partial class FlagDefinition : ObservableObject
{
    /// <summary>Well-known ID for the built-in "Flagged" flag. Never changes across installs.</summary>
    public static readonly Guid BuiltInFlagId = new("00000000-0000-0000-0000-000000000001");

    [ObservableProperty]
    private Guid _id = Guid.NewGuid();

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _colorHex = "#C05621";

    [ObservableProperty]
    private int _sortOrder;

    /// <summary>True for the built-in "Flagged" flag, which cannot be deleted.</summary>
    [ObservableProperty]
    private bool _isBuiltIn;

    /// <summary>
    /// What flags.json holds as the built-in flag's name. Never shown and never read back: the flag
    /// is known by <see cref="BuiltInFlagId"/>, and loading puts the name in the UI language back.
    /// </summary>
    public const string BuiltInStoredName = "Flagged";

    /// <summary>
    /// The built-in flag, named in the UI language (#1313). The name is display only and is worded
    /// when the flags load, never stored: <c>FlagService</c> writes <see cref="BuiltInStoredName"/>.
    /// </summary>
    public static FlagDefinition CreateBuiltIn() => new()
    {
        Id        = BuiltInFlagId,
        Name      = Resources.Strings.FlagManager_BuiltInFlagName,
        ColorHex  = "#C05621",
        SortOrder = 0,
        IsBuiltIn = true,
    };
}
