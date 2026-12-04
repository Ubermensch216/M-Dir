using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace MDir.Features;

internal enum ArchiveFormat
{
    Zip,
    TarGz,
}

internal sealed record ArchiveProgress(int CompletedEntries, int TotalEntries, string CurrentEntry);

internal sealed record ArchiveResult(bool Success, bool Cancelled, string OutputPath, int EntryCount, string? Error = null);

/// <summary>
/// Compresses files and folders into ZIP or TAR.GZ archives and extracts supported archives (.zip, .tar.gz, .tgz, .tar)
/// using .NET's built-in compression libraries.
/// </summary>
internal static class FileArchive
{
    public static string Extension(ArchiveFormat format) => format switch
    {
        ArchiveFormat.TarGz => ".tar.gz",
        _ => ".zip",
    };

    public static string FormatDisplayName(ArchiveFormat format) => format switch
    {
        ArchiveFormat.TarGz => "TAR.GZ (*.tar.gz)",
        _ => "ZIP (*.zip)",
    };

    public static bool IsArchivePath(string path) =>
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase);

    /// <summary>Strips known archive extensions (.tar.gz, .tgz, .zip, .tar) from a file name.</summary>
    public static string StripArchiveExtension(string fileName)
    {
        foreach (string suffix in new[] { ".tar.gz", ".tgz", ".zip", ".tar" })
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && fileName.Length > suffix.Length)
                return fileName[..^suffix.Length];
        }

        return Path.GetFileNameWithoutExtension(fileName);
    }

    /// <summary>Replaces the archive extension on <paramref name="path"/> to match <paramref name="format"/>.</summary>
    public static string ReplaceExtension(string path, ArchiveFormat format)
    {
        string trimmed = path.Trim();
        if (trimmed.Length == 0)
            return trimmed;

        string? directory = Path.GetDirectoryName(trimmed);
        string name = Path.GetFileName(trimmed);
        string stem = StripArchiveExtension(name);
        if (stem.Length == 0)
            stem = name;

        string updated = stem + Extension(format);
        return string.IsNullOrEmpty(directory) ? updated : Path.Combine(directory, updated);
    }

    /// <summary>
    /// Suggests a non-colliding output archive path inside <paramref name="destinationFolder"/> based on
    /// <paramref name="sources"/>: the item's own name when one item is selected, or the folder name when several are.
    /// </summary>
    public static string SuggestArchivePath(IReadOnlyList<string> sources, string destinationFolder, ArchiveFormat format = ArchiveFormat.Zip)
    {
        string stem = string.Empty;
        if (sources.Count == 1)
        {
            string trimmed = Path.TrimEndingDirectorySeparator(sources[0]);
            stem = Directory.Exists(trimmed)
                ? Path.GetFileName(trimmed)
                : Path.GetFileNameWithoutExtension(trimmed);
            if (string.IsNullOrWhiteSpace(stem))
                stem = Path.GetFileName(trimmed);
        }

        if (string.IsNullOrWhiteSpace(stem))
            stem = Path.GetFileName(Path.TrimEndingDirectorySeparator(destinationFolder));
        if (string.IsNullOrWhiteSpace(stem))
            stem = "압축파일";

        string ext = Extension(format);
        string candidate = Path.Combine(destinationFolder, stem + ext);
        for (int n = 2; File.Exists(candidate) || Directory.Exists(candidate); n++)
            candidate = Path.Combine(destinationFolder, $"{stem} ({n}){ext}");

        return candidate;
    }

    /// <summary>Suggests a folder inside <paramref name="destinationFolder"/> to extract <paramref name="archivePath"/> into.</summary>
    public static string SuggestExtractFolder(string archivePath, string destinationFolder)
    {
        string stem = StripArchiveExtension(Path.GetFileName(archivePath));
        if (string.IsNullOrWhiteSpace(stem))
            stem = "압축해제";

        return Path.Combine(destinationFolder, stem);
    }

    /// <summary>Compresses <paramref name="sources"/> into <paramref name="archivePath"/> on a background thread.</summary>
    public static Task<ArchiveResult> CompressAsync(
        IReadOnlyList<string> sources,
        string archivePath,
        ArchiveFormat format = ArchiveFormat.Zip,
        CompressionLevel level = CompressionLevel.Optimal,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken cancellation = default) =>
        Task.Run(() => CompressCore(sources, archivePath, format, level, progress, cancellation), cancellation);

    /// <summary>Extracts <paramref name="archivePath"/> into <paramref name="destinationFolder"/> on a background thread.</summary>
    public static Task<ArchiveResult> ExtractAsync(
        string archivePath,
        string destinationFolder,
        bool overwrite = true,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken cancellation = default) =>
        Task.Run(() => ExtractCore(archivePath, destinationFolder, overwrite, progress, cancellation), cancellation);

    private static ArchiveResult CompressCore(
        IReadOnlyList<string> sources,
        string archivePath,
        ArchiveFormat format,
        CompressionLevel level,
        IProgress<ArchiveProgress>? progress,
        CancellationToken cancellation)
    {
        if (sources.Count == 0)
            return new ArchiveResult(false, false, archivePath, 0, "압축할 항목이 없습니다.");

        string fullOutput = Path.GetFullPath(archivePath);
        string? outputDir = Path.GetDirectoryName(fullOutput);
        if (string.IsNullOrEmpty(outputDir))
            return new ArchiveResult(false, false, archivePath, 0, "저장할 경로가 올바르지 않습니다.");

        Directory.CreateDirectory(outputDir);
        string tempPath = Path.Combine(outputDir, $".{Path.GetFileName(fullOutput)}.{Guid.NewGuid():N}.tmp");

        try
        {
            List<ArchiveSourceEntry> entries = CollectEntries(sources, fullOutput, tempPath, cancellation);
            if (entries.Count == 0)
                return new ArchiveResult(false, false, fullOutput, 0, "압축할 항목을 찾을 수 없습니다.");

            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (format == ArchiveFormat.TarGz)
                    WriteTarGz(output, entries, level, progress, cancellation);
                else
                    WriteZip(output, entries, level, progress, cancellation);
            }

            File.Move(tempPath, fullOutput, overwrite: true);
            return new ArchiveResult(true, false, fullOutput, entries.Count);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            return new ArchiveResult(false, true, fullOutput, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            TryDelete(tempPath);
            return new ArchiveResult(false, false, fullOutput, 0, ex.Message);
        }
    }

    private static List<ArchiveSourceEntry> CollectEntries(
        IReadOnlyList<string> sources,
        string excludedOutput,
        string excludedTemp,
        CancellationToken cancellation)
    {
        var entries = new List<ArchiveSourceEntry>();
        var usedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawSource in sources)
        {
            cancellation.ThrowIfCancellationRequested();
            string fullSource = Path.GetFullPath(Path.TrimEndingDirectorySeparator(rawSource));
            if (string.Equals(fullSource, excludedOutput, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullSource, excludedTemp, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string baseName = Path.GetFileName(fullSource);
            if (string.IsNullOrEmpty(baseName))
                continue;

            string rootName = UniqueRootName(baseName, usedRoots);
            if (File.Exists(fullSource))
            {
                entries.Add(new ArchiveSourceEntry(fullSource, rootName, IsDirectory: false));
            }
            else if (Directory.Exists(fullSource))
            {
                WalkDirectory(fullSource, rootName, excludedOutput, excludedTemp, entries, cancellation);
            }
        }

        return entries;
    }

    private static void WalkDirectory(
        string directory,
        string relativePrefix,
        string excludedOutput,
        string excludedTemp,
        List<ArchiveSourceEntry> entries,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        bool hasChild = false;

        foreach (string file in Directory.EnumerateFiles(directory))
        {
            cancellation.ThrowIfCancellationRequested();
            string fullFile = Path.GetFullPath(file);
            if (string.Equals(fullFile, excludedOutput, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullFile, excludedTemp, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            hasChild = true;
            entries.Add(new ArchiveSourceEntry(fullFile, $"{relativePrefix}/{Path.GetFileName(fullFile)}", IsDirectory: false));
        }

        foreach (string subDir in Directory.EnumerateDirectories(directory))
        {
            cancellation.ThrowIfCancellationRequested();
            hasChild = true;
            WalkDirectory(subDir, $"{relativePrefix}/{Path.GetFileName(subDir)}", excludedOutput, excludedTemp, entries, cancellation);
        }

        if (!hasChild)
            entries.Add(new ArchiveSourceEntry(directory, relativePrefix + "/", IsDirectory: true));
    }

    private static string UniqueRootName(string name, HashSet<string> used)
    {
        if (used.Add(name))
            return name;

        string stem = Path.GetFileNameWithoutExtension(name);
        string ext = Path.GetExtension(name);
        for (int n = 2; ; n++)
        {
            string candidate = $"{stem} ({n}){ext}";
            if (used.Add(candidate))
                return candidate;
        }
    }

    private static void WriteZip(
        Stream output,
        List<ArchiveSourceEntry> entries,
        CompressionLevel level,
        IProgress<ArchiveProgress>? progress,
        CancellationToken cancellation)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8);
        byte[] buffer = new byte[64 * 1024];

        for (int i = 0; i < entries.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            ArchiveSourceEntry item = entries[i];
            progress?.Report(new ArchiveProgress(i, entries.Count, item.EntryName));

            if (item.IsDirectory)
            {
                ZipArchiveEntry dirEntry = zip.CreateEntry(item.EntryName);
                dirEntry.LastWriteTime = SafeLastWriteTime(item.FullPath, isDirectory: true);
            }
            else
            {
                ZipArchiveEntry entry = zip.CreateEntry(item.EntryName, level);
                entry.LastWriteTime = SafeLastWriteTime(item.FullPath, isDirectory: false);
                using FileStream source = new(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using Stream target = entry.Open();
                CopyWithCancellation(source, target, buffer, cancellation);
            }
        }

        progress?.Report(new ArchiveProgress(entries.Count, entries.Count, string.Empty));
    }

    private static void WriteTarGz(
        Stream output,
        List<ArchiveSourceEntry> entries,
        CompressionLevel level,
        IProgress<ArchiveProgress>? progress,
        CancellationToken cancellation)
    {
        using var gzip = new GZipStream(output, level, leaveOpen: true);
        using var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true);

        for (int i = 0; i < entries.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            ArchiveSourceEntry item = entries[i];
            progress?.Report(new ArchiveProgress(i, entries.Count, item.EntryName));

            if (item.IsDirectory)
            {
                var dirEntry = new PaxTarEntry(TarEntryType.Directory, item.EntryName)
                {
                    ModificationTime = SafeLastWriteTime(item.FullPath, isDirectory: true),
                };
                writer.WriteEntry(dirEntry);
            }
            else
            {
                writer.WriteEntry(item.FullPath, item.EntryName);
            }
        }

        progress?.Report(new ArchiveProgress(entries.Count, entries.Count, string.Empty));
    }

    private static ArchiveResult ExtractCore(
        string archivePath,
        string destinationFolder,
        bool overwrite,
        IProgress<ArchiveProgress>? progress,
        CancellationToken cancellation)
    {
        if (!File.Exists(archivePath))
            return new ArchiveResult(false, false, destinationFolder, 0, "압축 파일을 찾을 수 없습니다.");

        string fullDest = Path.GetFullPath(destinationFolder);
        string destRoot = fullDest.EndsWith(Path.DirectorySeparatorChar) ? fullDest : fullDest + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(fullDest);

        try
        {
            int count = archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? ExtractZip(archivePath, fullDest, destRoot, overwrite, progress, cancellation)
                : ExtractTar(archivePath, fullDest, destRoot, overwrite, progress, cancellation);
            return new ArchiveResult(true, false, fullDest, count);
        }
        catch (OperationCanceledException)
        {
            return new ArchiveResult(false, true, fullDest, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return new ArchiveResult(false, false, fullDest, 0, ex.Message);
        }
    }

    private static int ExtractZip(
        string archivePath,
        string fullDest,
        string destRoot,
        bool overwrite,
        IProgress<ArchiveProgress>? progress,
        CancellationToken cancellation)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        int total = zip.Entries.Count;
        byte[] buffer = new byte[64 * 1024];
        int extracted = 0;

        for (int i = 0; i < total; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            ZipArchiveEntry entry = zip.Entries[i];
            progress?.Report(new ArchiveProgress(i, total, entry.FullName));

            string targetPath = SafeDestinationPath(fullDest, destRoot, entry.FullName);
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(targetPath);
                extracted++;
                continue;
            }

            if (Path.GetDirectoryName(targetPath) is { Length: > 0 } parent)
                Directory.CreateDirectory(parent);

            if (!overwrite && File.Exists(targetPath))
                continue;

            using (Stream source = entry.Open())
            using (var target = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                CopyWithCancellation(source, target, buffer, cancellation);
            }

            try
            {
                File.SetLastWriteTime(targetPath, entry.LastWriteTime.LocalDateTime);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
            }

            extracted++;
        }

        progress?.Report(new ArchiveProgress(total, total, string.Empty));
        return extracted;
    }

    private static int ExtractTar(
        string archivePath,
        string fullDest,
        string destRoot,
        bool overwrite,
        IProgress<ArchiveProgress>? progress,
        CancellationToken cancellation)
    {
        bool isGzip = archivePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);

        using var fileStream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using Stream stream = isGzip ? new GZipStream(fileStream, CompressionMode.Decompress) : fileStream;
        using var reader = new TarReader(stream);

        int extracted = 0;
        byte[] buffer = new byte[64 * 1024];
        while (reader.GetNextEntry() is { } entry)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report(new ArchiveProgress(extracted, 0, entry.Name));

            string targetPath = SafeDestinationPath(fullDest, destRoot, entry.Name);
            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(targetPath);
                extracted++;
                continue;
            }

            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                continue;

            if (Path.GetDirectoryName(targetPath) is { Length: > 0 } parent)
                Directory.CreateDirectory(parent);

            if (!overwrite && File.Exists(targetPath))
                continue;

            if (entry.DataStream is { } data)
            {
                using var target = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
                CopyWithCancellation(data, target, buffer, cancellation);
            }
            else
            {
                File.WriteAllBytes(targetPath, []);
            }

            try
            {
                File.SetLastWriteTime(targetPath, entry.ModificationTime.LocalDateTime);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
            }

            extracted++;
        }

        progress?.Report(new ArchiveProgress(extracted, extracted, string.Empty));
        return extracted;
    }

    private static string SafeDestinationPath(string fullDest, string destRoot, string entryName)
    {
        string normalized = entryName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        string combined = Path.GetFullPath(Path.Combine(fullDest, normalized));
        if (!combined.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(combined, fullDest, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("압축 파일에 안전하지 않은 경로가 포함되어 있습니다.");
        }

        return combined;
    }

    private static DateTimeOffset SafeLastWriteTime(string path, bool isDirectory)
    {
        try
        {
            DateTime time = isDirectory ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path);
            return time.Year < 1980 ? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero) : new DateTimeOffset(time);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return DateTimeOffset.Now;
        }
    }

    private static void CopyWithCancellation(Stream source, Stream target, byte[] buffer, CancellationToken cancellation)
    {
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            target.Write(buffer, 0, read);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record ArchiveSourceEntry(string FullPath, string EntryName, bool IsDirectory);
}
