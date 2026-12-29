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

    /// <summary>Los minutos de los programas con aviso. <c>null</c> si no hay.</summary>
    UsageDay? LoadUsage();

    void SaveUsage(UsageDay day);
}

/// <summary>Guarda las cuotas en tres archivos propios de la carpeta del usuario, aprobado por él. Nunca como administrador.</summary>
public sealed class QuotaStore(string? folder = null) : IQuotaStore
{
    private const long MaxSize = 1_000_000;

    private readonly string folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Cuotas");

    private string QuotasPath => Path.Combine(folder, "cuotas.txt");

    private string StatePath => Path.Combine(folder, "estado.txt");

    private string UsagePath => Path.Combine(folder, "tiempo.txt");

    public Dictionary<string, Quota> Load() => Read(QuotasPath) is { } lines ? SavedQuotas.Parse(lines) : new(StringComparer.OrdinalIgnoreCase);

    public void Save(IReadOnlyDictionary<string, Quota> quotas) => Write(QuotasPath, SavedQuotas.Format(quotas));

    public QuotaState LoadState() => Read(StatePath) is { } lines ? QuotaState.Parse(lines) : QuotaState.Empty;

    public void SaveState(QuotaState state) => Write(StatePath, state.Format());

    public UsageDay? LoadUsage() => Read(UsagePath) is { } lines ? UsageDay.Parse(lines) : null;

    public void SaveUsage(UsageDay day) => Write(UsagePath, day.Format());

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
