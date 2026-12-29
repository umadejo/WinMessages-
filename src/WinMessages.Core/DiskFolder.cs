namespace WinMessages.Core;

public sealed record DiskFile(string Name, long Size);

/// <summary>Carpeta analizada, con lo que ocupa todo lo que tiene dentro.</summary>
public sealed class DiskFolder(string name, DiskFolder? parent)
{
    private readonly List<DiskFolder> folders = [];

    /// <summary>El de la carpeta o, en la primera, su ruta completa.</summary>
    public string Name { get; } = name;

    public DiskFolder? Parent { get; private set; } = parent;

    public IReadOnlyList<DiskFolder> Folders => folders;

    /// <summary>Los archivos grandes. Los demás se cuentan juntos, para no guardar cientos de miles de nombres.</summary>
    public IReadOnlyList<DiskFile> Files { get; set; } = [];

    /// <summary>Lo que ocupan los archivos pequeños de esta carpeta.</summary>
    public long OtherSize { get; set; }

    public int OtherCount { get; set; }

    /// <summary>Con las carpetas de dentro, como <see cref="FileCount"/> y <see cref="DeniedCount"/>.</summary>
    public long Size { get; private set; }

    public int FileCount { get; private set; }

    /// <summary>Carpetas que Windows no ha dejado leer: lo suyo no está en la suma.</summary>
    public int DeniedCount { get; private set; }

    /// <summary>Windows no ha dejado leer esta carpeta.</summary>
    public bool IsDenied { get; set; }

    // Sin recursión, como Sum.
    public string Path
    {
        get
        {
            var names = new Stack<string>();
            for (var folder = this; folder is not null; folder = folder.Parent)
            {
                names.Push(folder.Name);
            }

            return System.IO.Path.Combine([.. names]);
        }
    }

    public DiskFolder Add(string child)
    {
        var folder = new DiskFolder(child, this);
        folders.Add(folder);
        return folder;
    }

    /// <summary>Suma las carpetas de dentro. Sin recursión: una ruta puede tener miles de niveles.</summary>
    public void Sum()
    {
        var order = new List<DiskFolder> { this };
        for (var index = 0; index < order.Count; index++)
        {
            order.AddRange(order[index].folders);
        }

        for (var index = order.Count - 1; index >= 0; index--)
        {
            order[index].SumOwn();
        }
    }

    /// <summary>Quita una carpeta borrada, o la cambia por su análisis nuevo, y corrige las sumas de las que la contenían.</summary>
    /// <param name="next"><c>null</c> si ya no existe.</param>
    public void Replace(DiskFolder child, DiskFolder? next)
    {
        var index = folders.IndexOf(child);
        if (index < 0)
        {
            return;
        }

        if (next is null)
        {
            folders.RemoveAt(index);
        }
        else
        {
            var copy = new DiskFolder(child.Name, this) { Files = next.Files, OtherSize = next.OtherSize, OtherCount = next.OtherCount, IsDenied = next.IsDenied };
            foreach (var folder in next.folders)
            {
                folder.Parent = copy;
                copy.folders.Add(folder);
            }

            copy.SumOwn();
            folders[index] = copy;
        }

        for (var folder = this; folder is not null; folder = folder.Parent)
        {
            folder.SumOwn();
        }
    }

    private void SumOwn()
    {
        Size = OtherSize + Files.Sum(file => file.Size) + folders.Sum(folder => folder.Size);
        FileCount = OtherCount + Files.Count + folders.Sum(folder => folder.FileCount);
        DeniedCount = (IsDenied ? 1 : 0) + folders.Sum(folder => folder.DeniedCount);
    }
}
