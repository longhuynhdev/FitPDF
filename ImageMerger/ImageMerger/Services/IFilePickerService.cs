namespace ImageMerger.Services;

public interface IFilePickerService
{
    Task<IReadOnlyList<string>> PickImagesAsync();

    Task<string?> PickSaveFileAsync(string suggestedFileName, string fileTypeLabel, string extension);
}
