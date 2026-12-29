using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

public interface IQuotaStore
{
    /// <summary>Las cuotas guardadas. Vacío si nunca se ha guardado ninguna.</summary>
    Dictionary<string, Quota> Load();

    void Save(IReadOnlyDictionary<string, Quota> quotas);

    QuotaState LoadState();

    void SaveState(QuotaState state);
}

/// <summary>Guarda las cuotas en dos archivos propios de la carpeta del usuario, aprobado por él. Nunca como administrador.</summary>
public sealed class QuotaStore(string? folder = null) : IQuotaStore
{
    private const long MaxSize = 1_000_000;

    private readonly string folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Cuotas");

    private string QuotasPath => Path.Combine(folder, "cuotas.txt");

    private string StatePath => Path.Combine(folder, "estado.txt");

    public Dictionary<string, Quota> Load() => Read(QuotasPath) is { } lines ? SavedQuotas.Parse(lines) : new(StringComparer.OrdinalIgnoreCase);

    public void Save(IReadOnlyDictionary<string, Quota> quotas) => Write(QuotasPath, SavedQuotas.Format(quotas));

    public QuotaState LoadState() => Read(StatePath) is { } lines ? QuotaState.Parse(lines) : QuotaState.Empty;

    public void SaveState(QuotaState state) => Write(StatePath, state.Format());

    private static IEnumerable<string>? Read(string path) => !File.Exists(path) ? null
        : new FileInfo(path).Length <= MaxSize ? File.ReadLines(path) : throw new InvalidDataException(Tr("El archivo de cuotas es demasiado grande."));

    private void Write(string path, IEnumerable<string> lines)
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se ponen cuotas."));
        }

        Directory.CreateDirectory(folder);
        ExportFile.WriteLines(path, lines);
    }
}
