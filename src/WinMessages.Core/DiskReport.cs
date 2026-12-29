using System.Globalization;

namespace WinMessages.Core;

/// <summary>Carpeta o archivo de la lista y del mapa.</summary>
/// <param name="Folder"><c>null</c> si es un archivo, o varios pequeños juntos.</param>
/// <param name="Path">Vacía en los archivos pequeños, que no son un solo elemento.</param>
/// <param name="Share">De 0 a 1, sobre la carpeta abierta.</param>
public sealed record DiskRow(string Name, string Path, long Size, double Share, int? FileCount, DiskFolder? Folder)
{
    public string Kind => Folder is not null ? Tr("Carpeta") : Path.Length > 0 ? Tr("Archivo") : Tr("Archivos");

    public string SizeText => ResourceReport.Size(Size);

    public string ShareText => ResourceReport.Percent(Share * 100);
}

/// <summary>Listas y textos de la pestaña Disco.</summary>
public static class DiskReport
{
    public const int MaxRows = 200;

    /// <summary>Una carpeta en la que casi todo es de otra de dentro no aporta nada: se muestra la de dentro.</summary>
    private const double MostlyOne = 0.8;

    /// <summary>Lo que hay directamente en la carpeta, de más a menos.</summary>
    public static IReadOnlyList<DiskRow> GetContents(DiskFolder folder)
    {
        var path = folder.Path;
        var rows = folder.Folders.Select(child => FromFolder(child, child.Name, Path.Combine(path, child.Name), folder.Size))
            .Concat(folder.Files.Select(file => new DiskRow(LineFormatter.ToSingleLine(file.Name), Path.Combine(path, file.Name), file.Size, GetShare(file.Size, folder.Size), null, null)));
        if (folder.OtherCount > 0)
        {
            rows = rows.Append(new(Tr("(archivos de menos de 1 MB)"), "", folder.OtherSize, GetShare(folder.OtherSize, folder.Size), folder.OtherCount, null));
        }

        return [.. rows.OrderByDescending(row => row.Size).ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Las carpetas que más ocupan, a cualquier profundidad.</summary>
    public static IReadOnlyList<DiskRow> GetBiggestFolders(DiskFolder folder) =>
    [
        .. GetAll(folder).Skip(1)
            .Where(item => item.Size > 0 && item.Folders.All(child => child.Size < item.Size * MostlyOne))
            .OrderByDescending(item => item.Size).Take(MaxRows)
            .Select(item => (Item: item, item.Path))
            .Select(item => FromFolder(item.Item, Path.GetRelativePath(folder.Path, item.Path), item.Path, folder.Size)),
    ];

    /// <summary>Los archivos que más ocupan, a cualquier profundidad.</summary>
    public static IReadOnlyList<DiskRow> GetBiggestFiles(DiskFolder folder) =>
    [
        .. GetAll(folder).SelectMany(item => item.Files, (item, file) => (Folder: item, File: file))
            .OrderByDescending(item => item.File.Size).Take(MaxRows)
            .Select(item => Path.Combine(item.Folder.Path, item.File.Name) is var path
                ? new DiskRow(LineFormatter.ToSingleLine(Path.GetRelativePath(folder.Path, path)), path, item.File.Size, GetShare(item.File.Size, folder.Size), null, null)
                : null!),
    ];

    public static string Count(int files) => files == 1 ? Tr("1 archivo") : Tr($"{files.ToString("N0", Languages.Current.Culture)} archivos");

    public static string Describe(DiskFolder folder) => $"{ResourceReport.Size(folder.Size)} · {Count(folder.FileCount)}";

    public static string ToText(string title, IEnumerable<DiskRow> rows) =>
        string.Join(Environment.NewLine, [title, .. rows.Select(row => string.Join('\t', row.SizeText, row.ShareText, row.Kind, row.Name))]);

    private static DiskRow FromFolder(DiskFolder folder, string name, string path, long total) =>
        new(LineFormatter.ToSingleLine(name), path, folder.Size, GetShare(folder.Size, total), folder.FileCount, folder);

    private static double GetShare(long size, long total) => total > 0 ? (double)size / total : 0;

    private static IEnumerable<DiskFolder> GetAll(DiskFolder folder)
    {
        var pending = new Stack<DiskFolder>([folder]);
        while (pending.TryPop(out var next))
        {
            yield return next;
            foreach (var child in next.Folders)
            {
                pending.Push(child);
            }
        }
    }
}
