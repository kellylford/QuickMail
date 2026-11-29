namespace TheIdeaPlace.Editor;

/// <summary>
/// Sizes the editor draws with. They live here, in the editor, and QuickMail's converter for the
/// previous editors reads them from here, so the two editors show a heading or a picture at the
/// same size while both exist.
/// </summary>
public static class EditorMetrics
{
    /// <summary>
    /// Smallest a picture is drawn. Never too small to see: a picture sized 1 by 1 would
    /// otherwise go out with the document without anyone having noticed it (#729).
    /// </summary>
    public const double MinImageSize = 16;

    /// <summary>Widest a picture is drawn in the editor; the document keeps its real size.</summary>
    public const double MaxImageWidth = 480;

    /// <summary>The font size, in WPF units, a heading of the given level is drawn at.</summary>
    public static double HeadingFontSize(int level) => level switch
    {
        1 => 24,
        2 => 19,
        3 => 16,
        4 => 14,
        5 => 13,
        _ => 12,
    };
}
