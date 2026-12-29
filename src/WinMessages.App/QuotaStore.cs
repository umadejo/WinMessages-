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
    private const int MaxTries = 5;

    private readonly string folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Cuotas");

    private string QuotasPath => Path.Combine(folder, "cuotas.txt");

    private string StatePath => Path.Combine(folder, "estado.txt");

    private string UsagePath => Path.Combine(folder, "tiempo.txt");

    /// <remarks>Si no es una lista de cuotas falla, en vez de darla por vacía: es lo que ha elegido el usuario.</remarks>
    public Dictionary<string, Quota> Load() => Read(QuotasPath, _ => throw new InvalidDataException(Tr("El archivo de cuotas es demasiado grande."))) is { } lines ? SavedQuotas.Parse(lines) : new(StringComparer.OrdinalIgnoreCase);

    public void Save(IReadOnlyDictionary<string, Quota> quotas) => Write(QuotasPath, SavedQuotas.Format(quotas));

    public QuotaState LoadState() => Read(StatePath, Ignore) is { } lines ? QuotaState.Parse(lines) : QuotaState.Empty;

    public void SaveState(QuotaState state) => Write(StatePath, state.Format());

    public UsageDay? LoadUsage() => Read(UsagePath, Ignore) is { } lines ? UsageDay.Parse(lines) : null;

    public void SaveUsage(UsageDay day) => Write(UsagePath, day.Format());

    // WinMessages nunca los hace tan grandes: no es suyo, y se sustituirá al guardar.
    private static IEnumerable<string>? Ignore(string path) => null;

    private static IEnumerable<string>? Read(string path, Func<string, IEnumerable<string>?> readTooBig) => !File.Exists(path) ? null
        : new FileInfo(path).Length <= MaxSize ? File.ReadLines(path) : readTooBig(path);

    private void Write(string path, IEnumerable<string> lines)
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se ponen cuotas."));
        }

        Directory.CreateDirectory(folder);
        var content = lines.ToList();
        for (var tries = 1; ; tries++)
        {
            try
            {
                ExportFile.WriteLines(path, content);
                return;
            }
            catch (Exception error) when (tries < MaxTries && error is IOException or UnauthorizedAccessException)
            {
                // La ventana y la copia en segundo plano leen y escriben los mismos archivos, y Windows no deja sustituir uno que se está leyendo.
                Thread.Sleep(20 * tries);
            }
        }
    }
}
