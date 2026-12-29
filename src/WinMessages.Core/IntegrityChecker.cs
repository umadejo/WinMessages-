using System.IO.Compression;
using System.Security.Cryptography;

namespace WinMessages.Core;

/// <summary>
/// Compara una copia del programa, en una carpeta o en su ZIP, con su lista firmada. Solo lee: no extrae, no ejecuta y no repara.
/// Lo que mira puede haberlo preparado cualquiera, así que nada de ello es fiable hasta comprobar la firma.
/// </summary>
public static class IntegrityChecker
{
    private const int MaxEntries = 1000;
    private const int FilesAtOnce = 4;
    private const long MaxFile = 1L << 30;

    // Windows o .NET pueden cargarlos solo por estar junto al programa.
    private static readonly string[] CodeExtensions = [".exe", ".dll", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".lnk", ".config", ".manifest", ".local"];

    /// <param name="path">Carpeta o archivo ZIP.</param>
    /// <exception cref="OperationCanceledException"/>
    public static IntegrityResult Check(string path, CancellationToken cancellation = default, string publicKey = ReleaseList.PublicKey)
    {
        try
        {
            return Directory.Exists(path) ? CheckFolder(path, cancellation, publicKey)
                : File.Exists(path) ? Read(path, stream => CheckZip(path, stream, cancellation, publicKey))
                : Fail(() => Tr("No existe esa carpeta o ese archivo."));
        }
        catch (InvalidDataException)
        {
            return Fail(() => Tr("No es un ZIP o está dañado."));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail(() => ExportFile.Describe(error));
        }

        IntegrityResult Fail(Func<string> problem) => new(path, null, [], [], IntegrityVerdict.Unreadable, problem);
    }

    private static IntegrityResult CheckFolder(string folder, CancellationToken cancellation, string publicKey)
    {
        var names = Directory.EnumerateFiles(folder).Select(path => Path.GetFileName(path)).ToList();
        var languages = Path.Combine(folder, LanguageFiles.Folder);
        if (Directory.Exists(languages))
        {
            names.AddRange(Directory.EnumerateFiles(languages).Select(path => $"{LanguageFiles.Folder}/{Path.GetFileName(path)}"));
        }

        return Compare(folder, names, publicKey, FilesAtOnce, name =>
        {
            var path = Path.Combine(folder, name);
            return File.Exists(path) ? use => Read(path, use) : null;
        }, cancellation);
    }

    private static IntegrityResult CheckZip(string path, Stream stream, CancellationToken cancellation, string publicKey)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException();
        }

        // Windows PowerShell separa las carpetas con \.
        var entries = zip.Entries.Where(entry => entry.Name.Length > 0).ToLookup(entry => entry.FullName.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        // De uno en uno: todos salen del mismo archivo abierto.
        return Compare(path, entries.Select(group => group.Key), publicKey, 1, name => entries[name].ToList() switch
        {
            [] => null,
            [var entry] => use =>
            {
                using var content = entry.Open();
                return use(content);
            },
            // Repetido: no se sabe cuál quedaría al extraerlo.
            _ => use => use(Stream.Null),
        }, cancellation);
    }

    private static IntegrityResult Compare(
        string place, IEnumerable<string> names, string publicKey, int atOnce, Func<string, Func<Func<Stream, byte[]>, byte[]>?> find, CancellationToken cancellation)
    {
        if (find(ReleaseList.FileName) is not { } signature)
        {
            return new(place, null, [], [], IntegrityVerdict.NoList);
        }

        if (ReleaseList.Parse(signature(stream => ReadStart(stream, ReleaseList.MaxSize + 1)), publicKey) is not { } list)
        {
            return new(place, null, [], [], IntegrityVerdict.NotSigned);
        }

        var files = list.Files.AsParallel().AsOrdered().WithDegreeOfParallelism(atOnce).WithCancellation(cancellation)
            .Select(file => new CheckedFile(file.Name, CheckFile(file))).ToList();

        var extras = names.Where(name => !name.Equals(ReleaseList.FileName, StringComparison.OrdinalIgnoreCase)
            && !list.Files.Any(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).Select(name => new ExtraFile(name, IsCode(name))).ToList();
        var verdict = files.Exists(file => file.State == FileState.Changed) ? IntegrityVerdict.Changed
            : files.Exists(file => file.State == FileState.Unreadable) ? IntegrityVerdict.Unreadable
            : extras.Exists(file => file.IsCode) ? IntegrityVerdict.HasExtraCode
            : files.Exists(file => file.State == FileState.Missing) ? IntegrityVerdict.Incomplete
            : IntegrityVerdict.Good;
        return new(place, list, files, extras, verdict);

        FileState CheckFile(ReleaseFile file)
        {
            try
            {
                return find(file.Name) is not { } content ? FileState.Missing
                    : Convert.ToHexStringLower(content(stream => Hash(stream, cancellation))) == file.Hash ? FileState.Good
                    : FileState.Changed;
            }
            catch (InvalidDataException)
            {
                // Un ZIP dañado o con más contenido del que cabe.
                return FileState.Changed;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return FileState.Unreadable;
            }
        }
    }

    // Un nombre de carpeta puede acabar en punto o espacio y Windows lo quita.
    private static bool IsCode(string name) => CodeExtensions.Contains(Path.GetExtension(name.TrimEnd('.', ' ')), StringComparer.OrdinalIgnoreCase);

    private static byte[] Hash(Stream stream, CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        long total = 0;
        while (stream.Read(buffer) is > 0 and var count)
        {
            cancellation.ThrowIfCancellationRequested();
            total += count;
            if (total > MaxFile)
            {
                throw new InvalidDataException();
            }

            hash.AppendData(buffer, 0, count);
        }

        return hash.GetHashAndReset();
    }

    private static byte[] ReadStart(Stream stream, int size)
    {
        var buffer = new byte[size];
        return buffer[..stream.ReadAtLeast(buffer, size, throwOnEndOfStream: false)];
    }

    private static T Read<T>(string path, Func<Stream, T> use)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return use(stream);
    }
}
