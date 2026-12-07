namespace ImageMerger.Models;

/// <summary>How image pages are sized in the exported PDF. Pages copied from source PDFs keep their own size.</summary>
public enum PageMode
{
    /// <summary>Page fits the image exactly; every image page is as wide as A4, so pages look balanced.</summary>
    UniformWidth,

    /// <summary>A4 page, portrait or landscape to match the image, with the image fitted and centered.</summary>
    A4,

    /// <summary>Page size follows the pixel count (96 DPI), so large and small images differ greatly in size.</summary>
    Original,
}
