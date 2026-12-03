namespace ImageMerger.Services.PhoneReceive;

/// <summary>
/// Manages temporary phone-received files in unique GUID subfolders under <see cref="RootFolder"/>
/// to preserve original filenames without collisions. Only deletes files owned by this store.
/// </summary>
public sealed class ReceivedFileStore
{
    public ReceivedFileStore(string rootFolder)
    {
        RootFolder = Path.GetFullPath(rootFolder);
    }

    public string RootFolder { get; }

    public string CreatePath(string safeFileName)
    {
        string folder = Path.Combine(RootFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, safeFileName);
    }

    public bool Contains(string path)
    {
        string? fileFolder = Path.GetDirectoryName(Path.GetFullPath(path));
        string? parent = fileFolder is null ? null : Path.GetDirectoryName(fileFolder);
        return string.Equals(parent, RootFolder, StringComparison.OrdinalIgnoreCase);
    }

    public void TryDelete(string path)
    {
        if (!Contains(path)) return;
        TryDeleteFolder(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public void Clear()
    {
        if (!Directory.Exists(RootFolder)) return;

        foreach (string folder in Directory.EnumerateDirectories(RootFolder))
        {
            TryDeleteFolder(folder);
        }
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore locked files; next startup/exit cleanup will remove them.
        }
    }
}
