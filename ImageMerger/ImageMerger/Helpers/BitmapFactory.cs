using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace ImageMerger.Helpers;

public static class BitmapFactory
{
    /// <summary>Creates a <see cref="BitmapImage"/> from encoded PNG/JPEG bytes. Must be called on the UI thread.</summary>
    public static async Task<BitmapImage> CreateAsync(byte[] encodedImage)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(encodedImage);
            await writer.StoreAsync();
            writer.DetachStream(); // keep stream open after writer disposal
        }
        stream.Seek(0);

        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }
}
