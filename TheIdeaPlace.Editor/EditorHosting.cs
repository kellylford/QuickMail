namespace TheIdeaPlace.Editor;

/// <summary>Where an inner editor stands with Windows, which makes its window at the first layout and not before.</summary>
internal enum EditorHosting
{
    /// <summary>Windows has not been asked yet: the editor is not in a window that has been laid out.</summary>
    Pending,

    /// <summary>Windows made the editor's window.</summary>
    Ready,

    /// <summary>Windows refused, or the window was lost. The editor is empty and takes no keys.</summary>
    Failed,
}
