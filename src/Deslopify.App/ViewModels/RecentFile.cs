namespace Deslopify.App.ViewModels;

/// <summary>
/// One entry in the recent-files menu (SPEC §11).
///
/// Carries the full path for opening and a short label for showing. The label is the file
/// name plus its containing folder rather than the whole path: a writer with
/// <c>book-two/chapter-01.md</c> and <c>book-three/chapter-01.md</c> open on alternate days
/// needs to tell them apart, and a menu of full paths is unreadable.
/// </summary>
public sealed record RecentFile(string Path)
{
    public string FileName { get; } = System.IO.Path.GetFileName(Path);

    public string Folder { get; } =
        System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path) ?? string.Empty);

    public string Label => Folder.Length == 0 ? FileName : $"{FileName}  —  {Folder}";

    /// <summary>The full path, for a tooltip. Ambiguity in the label is resolved by hovering.</summary>
    public string Hint => Path;
}
