using ImageMagick;

namespace ImageMerger.Services;

/// <summary>
/// One-time ImageMagick setup. The app warms it up in the background after the window shows,
/// and every ImageMagick entry point calls <see cref="Initialize"/> first, so a file dropped
/// in the first moments still waits for the memory cap instead of racing it.
/// </summary>
public static class MagickSetup
{
    private static readonly object Gate = new();
    private static bool _initialized;

    public static void Initialize()
    {
        if (Volatile.Read(ref _initialized)) return;

        lock (Gate)
        {
            if (_initialized) return;

            // Cap ImageMagick pixel memory so large jobs spill to disk instead of exhausting RAM.
            // First touch also loads Magick.Native (~24 MB), which is why this stays off the UI thread.
            ResourceLimits.LimitMemory(new Percentage(25));
            Volatile.Write(ref _initialized, true);
        }
    }
}
