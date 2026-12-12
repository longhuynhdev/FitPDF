using Windows.Storage;

namespace ImageMerger.ViewModels;

/// <summary>One entry in the "Save to" folder list: folder name plus the full path.</summary>
public sealed class SaveFolderOption(string path)
{
    public string Path { get; } = path;

    // A drive root such as "D:\" has no folder name.
    public string Name { get; } = System.IO.Path.GetFileName(Normalize(path)) is { Length: > 0 } name ? name : path;

    public static string DownloadsPath => UserDataPaths.GetDefault().Downloads;

    public bool Matches(string path) =>
        string.Equals(Normalize(Path), Normalize(path), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) =>
        System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
}
