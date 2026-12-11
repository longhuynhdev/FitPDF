using ImageMerger.Helpers;
using ImageMerger.Services.PhoneReceive;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ImageMerger.Services;

/// <summary>
/// Turns clipboard content into file paths: copied files as they are, a copied image (e.g. "Copy image"
/// in a browser) as a PNG temp file in the <see cref="ReceivedFileStore"/>, which also handles its cleanup.
/// </summary>
public sealed class ClipboardImageService
{
    private readonly ReceivedFileStore _store;
    private int _pastedImageCount;

    public ClipboardImageService(ReceivedFileStore store)
    {
        _store = store;
    }

    /// <summary>Returns an empty list when the clipboard holds neither files nor an image. Call on the UI thread.</summary>
    public async Task<IReadOnlyList<string>> GetPathsAsync()
    {
        DataPackageView content = Clipboard.GetContent();

        // Prefer files: a file copied in Explorer keeps its original quality and name.
        if (content.Contains(StandardDataFormats.StorageItems))
        {
            var items = await content.GetStorageItemsAsync();
            // Virtual files (e.g. mail attachments) have no path on disk.
            return items.Select(item => item.Path).Where(path => !string.IsNullOrEmpty(path)).ToList();
        }

        if (!content.Contains(StandardDataFormats.Bitmap)) return [];

        RandomAccessStreamReference reference = await content.GetBitmapAsync();
        using IRandomAccessStreamWithContentType source = await reference.OpenReadAsync();

        string path = _store.CreatePath(Localizer.Format("Clipboard_PastedFileName", ++_pastedImageCount) + ".png");
        try
        {
            await SaveAsPngAsync(source, path);
        }
        catch
        {
            _store.TryDelete(path);
            throw;
        }
        return (string[])[path];
    }

    // Decoded with WIC rather than Magick.NET: clipboard bitmaps arrive as DIBs, which WIC reads natively.
    private static async Task SaveAsPngAsync(IRandomAccessStream source, string path)
    {
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(source);
        // Alpha is dropped because 32-bit DIBs from some apps carry an all-zero alpha channel, which would
        // turn the whole image transparent. Trade-off: a copied transparent logo gets a dark background.
        using SoftwareBitmap bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);

        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output.AsRandomAccessStream());
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
    }
}
