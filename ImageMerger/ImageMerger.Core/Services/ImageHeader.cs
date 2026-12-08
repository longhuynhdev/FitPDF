using ImageMagick;

namespace ImageMerger.Services;

public static class ImageHeader
{
    /// <summary>Reads EXIF-oriented image dimensions from the file header without decoding pixels.</summary>
    public static (int Width, int Height) ReadOrientedSize(string path)
    {
        MagickSetup.Initialize();
        var info = new MagickImageInfo(path);
        bool isRotated = info.Orientation is Orientation.LeftTop or Orientation.RightTop
                                          or Orientation.RightBottom or Orientation.LeftBottom;
        return isRotated
            ? ((int)info.Height, (int)info.Width)
            : ((int)info.Width, (int)info.Height);
    }
}
