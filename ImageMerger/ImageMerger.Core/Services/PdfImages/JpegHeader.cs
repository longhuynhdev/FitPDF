namespace ImageMerger.Services.PdfImages;

internal static class JpegHeader
{
    /// <summary>Reads the component count from the first SOF segment; null if the data is not a readable JPEG.</summary>
    public static int? ReadComponentCount(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return null;

        int i = 2;
        while (i + 3 < jpeg.Length)
        {
            if (jpeg[i] != 0xFF) return null;

            byte marker = jpeg[i + 1];
            if (marker == 0xFF)
            {
                i++; // fill byte
                continue;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                i += 2; // markers without a length field
                continue;
            }

            // SOF0..SOF15, except DHT (C4), JPG (C8) and DAC (CC) which share the range.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                // Segment layout: FF Cx, length (2), precision (1), height (2), width (2), components (1).
                return i + 9 < jpeg.Length ? jpeg[i + 9] : null;
            }

            if (marker == 0xDA) return null; // scan data started without a frame header

            int length = (jpeg[i + 2] << 8) | jpeg[i + 3];
            i += 2 + length;
        }

        return null;
    }
}
