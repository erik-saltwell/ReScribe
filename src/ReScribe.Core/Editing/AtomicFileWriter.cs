using System.Text;

namespace ReScribe.Core.Editing;

/// <summary>
/// Provides static helpers that detect a text file's encoding from its byte order mark and write text to a file atomically by writing to a temporary sibling file and then moving it over the target.
/// </summary>
public static class AtomicFileWriter
{
    /// <summary>
    /// Detects the text encoding of the file at <paramref name="filePath"/> from its leading byte order mark (BOM). Returns UTF-8 without a BOM when the file does not exist or no recognized BOM is present. Throws <see cref="ArgumentNullException"/> or <see cref="ArgumentException"/> if <paramref name="filePath"/> is <see langword="null"/>, empty, or whitespace-only.
    /// </summary>
    /// <param name="filePath">
    /// The path of the file to inspect. Must not be <see langword="null"/>, empty, or whitespace-only.
    /// </param>
    /// <returns>
    /// An <see cref="System.Text.Encoding"/> matching the recognized BOM (UTF-32, UTF-8 with BOM, or UTF-16 in either byte order), or UTF-8 without BOM when no BOM is recognized or the file does not exist.
    /// </returns>
    public static Encoding DetectEncoding(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!File.Exists(filePath))
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }

        Span<byte> bom = stackalloc byte[4];
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var read = fs.Read(bom);

        if (read >= 4 && bom[0] == 0xFF && bom[1] == 0xFE && bom[2] == 0x00 && bom[3] == 0x00)
        {
            return new UTF32Encoding(bigEndian: false, byteOrderMark: true);
        }

        if (read >= 4 && bom[0] == 0x00 && bom[1] == 0x00 && bom[2] == 0xFE && bom[3] == 0xFF)
        {
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        }

        if (read >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        }

        if (read >= 2 && bom[0] == 0xFF && bom[1] == 0xFE)
        {
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        }

        if (read >= 2 && bom[0] == 0xFE && bom[1] == 0xFF)
        {
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="targetPath"/> by first writing a temporary sibling file and then moving it over the target, replacing any existing file. Throws <see cref="ArgumentNullException"/> if <paramref name="content"/> is <see langword="null"/>, or <see cref="ArgumentException"/> if <paramref name="targetPath"/> is <see langword="null"/>, empty, or whitespace-only. Throws <see cref="InvalidOperationException"/> if the directory of the resolved target path cannot be determined.
    /// </summary>
    /// <param name="targetPath">
    /// The path of the file to write. Relative paths are resolved to full paths, and missing parent directories are created.
    /// </param>
    /// <param name="content">The text to write to the file.</param>
    /// <param name="encoding">
    /// The encoding used to write the text. When <see langword="null"/>, the encoding is detected from the existing file's byte order mark, defaulting to UTF-8 without a BOM when no file exists or no BOM is recognized.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests during the write and flush operations.
    /// </param>
    public static async Task WriteAtomicAsync(
        string targetPath,
        string content,
        Encoding? encoding = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(content);

        var fullTarget = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(fullTarget)
            ?? throw new InvalidOperationException($"Cannot determine directory for '{fullTarget}'.");

        Directory.CreateDirectory(directory);
        var effectiveEncoding = encoding ?? DetectEncoding(fullTarget);
        var tempPath = Path.Combine(directory, $".rescribe-tmp-{Guid.NewGuid():N}");

        try
        {
            await using (var fs = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 4096,
                             useAsync: true))
            await using (var writer = new StreamWriter(fs, effectiveEncoding))
            {
                await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, fullTarget, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp sibling file.
                }
            }
        }
    }
}
