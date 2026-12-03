using ImageMagick;

namespace ImageMerger.Services;

public static class MagickSetup
{
    public static void Initialize()
    {
        // Cap ImageMagick pixel memory so large jobs spill to disk instead of exhausting RAM.
        ResourceLimits.LimitMemory(new Percentage(25));
    }
}
