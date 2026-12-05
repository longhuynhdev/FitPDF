namespace ImageMerger.Services.Export;

internal static class ExportFile
{
    // Write to a temp file and atomically replace outputPath so failure/cancellation never leaves corrupt output.
    public static void WriteAtomically(string outputPath, Action<string> writeToPath)
    {
        string tempPath = outputPath + ".tmp";
        try
        {
            writeToPath(tempPath);
            File.Move(tempPath, outputPath, overwrite: true);
        }
        catch
        {
            File.Delete(tempPath);
            throw;
        }
    }
}
