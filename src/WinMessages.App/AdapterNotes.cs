using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

public interface IAdapterNotes
{
    AdapterMemory Load();

    void Save(AdapterMemory memory);
}

/// <summary>Guarda los valores anteriores de las tarjetas de red en un archivo propio, aprobado por el usuario. Nunca como administrador.</summary>
public sealed class AdapterNotes(string? folder = null) : IAdapterNotes
{
    private const long MaxSize = 100_000;

    private readonly string folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Perfiles");

    private string NotesPath => Path.Combine(folder, "tarjetas-de-red.txt");

    public AdapterMemory Load() => File.Exists(NotesPath) && new FileInfo(NotesPath).Length <= MaxSize ? AdapterMemory.Parse(File.ReadLines(NotesPath)) : AdapterMemory.Empty;

    public void Save(AdapterMemory memory)
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se cambian las tarjetas de red desde la ventana."));
        }

        Directory.CreateDirectory(folder);
        ExportFile.WriteLines(NotesPath, memory.Format());
    }
}
