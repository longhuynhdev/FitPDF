namespace ImageMerger.Services;

public interface IFilePickerService
{
    Task<IReadOnlyList<string>> PickImagesAsync();

    Task<string?> PickFolderAsync(string? suggestedFolder);
}
