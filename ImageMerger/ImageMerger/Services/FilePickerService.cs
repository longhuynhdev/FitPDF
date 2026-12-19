using ImageMerger.Helpers;
using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;

namespace ImageMerger.Services;

public sealed class FilePickerService(WindowId windowId) : IFilePickerService
{
    public async Task<IReadOnlyList<string>> PickImagesAsync()
    {
        var picker = new FileOpenPicker(windowId)
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            ViewMode = PickerViewMode.Thumbnail,
        };
        foreach (string extension in SupportedFormats.InputExtensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        var results = await picker.PickMultipleFilesAsync();
        return results.Select(r => r.Path).ToList();
    }

    public async Task<string?> PickFolderAsync(string? suggestedFolder)
    {
        var picker = new FolderPicker(windowId)
        {
            SuggestedStartLocation = PickerLocationId.Downloads,
            // Override Windows' Vietnamese default ("Chọn Cặp"), which is confusing to users.
            Title = Localizer.Get("Export_FolderPickerTitle"),
            CommitButtonText = Localizer.Get("Export_FolderPickerCommit"),
        };
        if (suggestedFolder is not null) picker.SuggestedFolder = suggestedFolder;

        PickFolderResult? result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }
}
