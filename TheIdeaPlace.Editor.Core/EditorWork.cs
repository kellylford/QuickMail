namespace TheIdeaPlace.Editor;

/// <summary>
/// A count of the work the converters do, for tests: one step for each thing looked at (a tag,
/// a node, a block, a line) and one for each character scanned past or copied. It is how a test
/// tells work in line with the size of its input from work that grows with the square of it,
/// exactly and on any machine, where timing it cannot.
///
/// <para>The count is per thread and never read by the converters themselves. Adding to it is
/// one addition to a thread's own number, in bulk wherever a loop is tight (a scan adds its
/// distance once, not one per character), so it costs nothing worth measuring when nobody
/// reads it.</para>
/// </summary>
internal static class EditorWork
{
    [ThreadStatic]
    private static long _steps;

    /// <summary>The steps counted on this thread since <see cref="Reset"/>.</summary>
    public static long Steps => _steps;

    public static void Reset() => _steps = 0;

    public static void Add(long steps) => _steps += steps;
}
