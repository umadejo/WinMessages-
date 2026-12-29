using System.Collections.Concurrent;
using System.IO.Enumeration;

namespace WinMessages.Core;

public readonly record struct ScanProgress(int Files, long Size);

/// <summary>Suma lo que ocupa cada carpeta. Solo mira nombres y tamaños: no abre ningún archivo ni sigue los enlaces.</summary>
public static class DiskScanner
{
    /// <summary>Más, y el disco no da para más.</summary>
    private const int Threads = 8;

    // Está en internet (OneDrive y similares): en el disco no ocupa.
    private const FileAttributes InTheCloud = FileAttributes.Offline | (FileAttributes)0x00400000 | (FileAttributes)0x00040000;

    /// <summary>Desde aquí, un archivo se guarda con su nombre.</summary>
    public const long MinFile = 1 << 20;

    /// <exception cref="IOException">No se puede leer la propia carpeta.</exception>
    public static DiskFolder Scan(string path, Action<ScanProgress>? report = null, CancellationToken cancellation = default)
    {
        var root = new DiskFolder(path, null);
        var pending = new ConcurrentStack<(DiskFolder Folder, string Path)>();
        pending.Push((root, path));
        var (left, files, size) = (1, 0, 0L);

        void Work()
        {
            var wait = new SpinWait();
            while (Volatile.Read(ref left) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!pending.TryPop(out var item))
                {
                    wait.SpinOnce();
                    continue;
                }

                wait.Reset();
                try
                {
                    ReadFolder(item.Folder, item.Path);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException && item.Folder != root)
                {
                    // Sin permiso, o borrada mientras se analizaba.
                    item.Folder.IsDenied = true;
                }

                var folder = item.Folder;
                Interlocked.Add(ref files, folder.OtherCount + folder.Files.Count);
                Interlocked.Add(ref size, folder.OtherSize + folder.Files.Sum(file => file.Size));
                if (folder.Folders.Count > 0)
                {
                    Interlocked.Add(ref left, folder.Folders.Count);
                    foreach (var child in folder.Folders)
                    {
                        pending.Push((child, Path.Combine(item.Path, child.Name)));
                    }
                }

                Interlocked.Decrement(ref left);
            }
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var workers = Enumerable.Range(0, Math.Min(Threads, Environment.ProcessorCount)).Select(_ => Task.Factory.StartNew(
            () =>
            {
                try
                {
                    Work();
                }
                catch
                {
                    // Que los demás no esperen a un trabajo que ya nadie hará.
                    Volatile.Write(ref left, int.MinValue / 2);
                    throw;
                }
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        while (!Task.WhenAll(workers).ContinueWith(_ => { }, TaskScheduler.Default).Wait(200))
        {
            report?.Invoke(new(Volatile.Read(ref files), Volatile.Read(ref size)));
        }

        // Da el error original, y no el de grupo.
        foreach (var worker in workers)
        {
            worker.GetAwaiter().GetResult();
        }

        root.Sum();
        return root;
    }

    private static void ReadFolder(DiskFolder folder, string path)
    {
        var files = new List<DiskFile>();
        var entries = new FileSystemEnumerable<(string? Name, long Size, FileAttributes Attributes, bool IsFolder)>(
            path,
            (ref entry) =>
            {
                var size = entry.IsDirectory || (entry.Attributes & InTheCloud) != 0 ? 0 : entry.Length;
                return (entry.IsDirectory || size >= MinFile ? entry.FileName.ToString() : null, size, entry.Attributes, entry.IsDirectory);
            },
            new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false });
        try
        {
            foreach (var (name, size, attributes, isFolder) in entries)
            {
                if (isFolder)
                {
                    // Un enlace no ocupa y lo suyo ya se cuenta en su sitio. Las carpetas de OneDrive llevan la misma marca y no lo son.
                    if ((attributes & FileAttributes.ReparsePoint) == 0 || !IsLink(Path.Combine(path, name!)))
                    {
                        folder.Add(name!);
                    }
                }
                else if (name is not null)
                {
                    files.Add(new(name, size));
                }
                else
                {
                    folder.OtherSize += size;
                    folder.OtherCount++;
                }
            }
        }
        finally
        {
            folder.Files = files;
        }
    }

    private static bool IsLink(string path)
    {
        try
        {
            return Directory.ResolveLinkTarget(path, returnFinalTarget: false) is not null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
