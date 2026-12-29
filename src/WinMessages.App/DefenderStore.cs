using System.IO;
using System.IO.Pipes;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Lee si Microsoft Defender vigila el equipo.</summary>
public interface IDefenderReader
{
    DefenderStatus Read();
}

/// <summary>
/// Único archivo que habla con Microsoft Defender, aprobado por el usuario. La ventana solo lee su estado. La lista de excepciones, añadir una
/// o quitar una lo hace la copia elevada, que termina enseguida. No apaga ninguna protección ni toca ningún otro ajuste.
/// </summary>
public sealed class DefenderStore : IDefenderReader
{
    private const string Scope = @"root\Microsoft\Windows\Defender";
    private const string AddMethod = "Add";
    private const string RemoveMethod = "Remove";
    private const int ConnectTimeout = 10_000;

    // Lo que pone Windows en lugar de la lista a quien no puede verla.
    private const string HiddenMark = "N/A:";

    // Sí y No, con aviso, No por defecto y delante de las demás ventanas.
    private const uint QuestionStyle = 0x4 | 0x30 | 0x100 | 0x10000 | 0x40000;
    private const int Yes = 6;

    public DefenderStatus Read()
    {
        try
        {
            return WmiReader.Query(
                Scope,
                "SELECT AMRunningMode, AntivirusEnabled, RealTimeProtectionEnabled FROM MSFT_MpComputerStatus",
                item => new DefenderStatus(DateTime.Now, true, item("AMRunningMode") as string ?? "", item("AntivirusEnabled") is true, item("RealTimeProtectionEnabled") is true)).Single();
        }
        catch (Exception)
        {
            // Con otro antivirus, su servicio suele estar parado.
            return new(DateTime.Now, false, "", false, false);
        }
    }

    /// <summary>Hace un solo cambio, o ninguno, pasa la lista a la ventana y devuelve un código de <see cref="DefenderResult"/>. Solo en la copia elevada.</summary>
    public static int Run(IReadOnlyList<string> arguments)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return DefenderResult.NotElevated;
        }

        if (DefenderCommand.Parse(arguments) is not { } command)
        {
            return DefenderResult.BadArguments;
        }

        try
        {
            // Como administrador solo se cargan los idiomas de dentro del programa.
            Languages.Load();
            Languages.Use(Languages.Find(command.Language)!);

            // Identification: quien esté al otro lado no puede usar los permisos de esta copia.
            using var pipe = new NamedPipeClientStream(".", command.PipeName, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(ConnectTimeout);
            if (ReadExclusions() is not { } before)
            {
                return DefenderResult.Hidden;
            }

            var code = command.Action switch
            {
                DefenderAction.Add => Add(command.Item!, before),
                DefenderAction.Remove => Remove(command.Item!, before),
                _ => DefenderResult.Done,
            };

            if (ReadExclusions() is not { } after)
            {
                return DefenderResult.Hidden;
            }

            using var writer = new StreamWriter(pipe);
            foreach (var item in after)
            {
                writer.WriteLine(item);
            }

            writer.WriteLine(DefenderCommand.End);
            return code;
        }
        catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return DefenderResult.NoWindow;
        }
        catch (Exception error)
        {
            return error.HResult;
        }
    }

    /// <summary>Pregunta desde esta copia: un programa sin permisos no puede contestar por el usuario ni cambiar la ruta que se ve.</summary>
    public static bool Ask(string path) =>
        MessageBoxW(0, DefenderReport.AskAdd(path, Directory.Exists(path)), Tr("WinMessages: añadir una excepción"), QuestionStyle) == Yes;

    private static int Add(Exclusion item, IReadOnlyList<Exclusion> before)
    {
        if (ExclusionGuard.Check(item.Value) is not null)
        {
            return DefenderResult.NotAllowed;
        }

        if (Contains(before, item))
        {
            return DefenderResult.AlreadyThere;
        }

        if (!Ask(item.Value))
        {
            return DefenderResult.Declined;
        }

        // Otra vez: la carpeta puede haber cambiado mientras se preguntaba.
        if (ExclusionGuard.Check(item.Value) is not null)
        {
            return DefenderResult.NotAllowed;
        }

        Change(AddMethod, item);
        return ReadExclusions() is { } after && Contains(after, item) ? DefenderResult.Done : DefenderResult.NotApplied;
    }

    private static int Remove(Exclusion item, IReadOnlyList<Exclusion> before)
    {
        // Solo lo que está en la lista, tal cual.
        if (!before.Contains(item))
        {
            return DefenderResult.NotFound;
        }

        Change(RemoveMethod, item);
        return ReadExclusions() is { } after && !Contains(after, item) ? DefenderResult.Done : DefenderResult.NotApplied;
    }

    private static bool Contains(IReadOnlyList<Exclusion> items, Exclusion wanted) =>
        items.Any(item => item.Kind == wanted.Kind && item.Value.Equals(wanted.Value, StringComparison.OrdinalIgnoreCase));

    private static void Change(string method, Exclusion item)
    {
        using var preferences = new ManagementClass(Scope, "MSFT_MpPreference", null);
        using var input = preferences.GetMethodParameters(method);
        input[ColumnOf(item.Kind)] = new[] { item.Value };
        input["Force"] = true;
        using var output = preferences.InvokeMethod(method, input, null);
    }

    /// <returns><c>null</c> si Windows no deja verlas.</returns>
    private static List<Exclusion>? ReadExclusions()
    {
        var items = WmiReader.Query(Scope, "SELECT * FROM MSFT_MpPreference", get => Enum.GetValues<ExclusionKind>().SelectMany(kind => ReadColumn(get, kind)).ToList()).Single();
        return items.Exists(item => item.Value.StartsWith(HiddenMark, StringComparison.Ordinal)) ? null : items;
    }

    private static IEnumerable<Exclusion> ReadColumn(Func<string, object?> get, ExclusionKind kind)
    {
        try
        {
            return (get(ColumnOf(kind)) as string[] ?? []).Where(value => value.Length > 0).Select(value => new Exclusion(kind, value));
        }
        catch (ManagementException) when (kind == ExclusionKind.Address)
        {
            // Las versiones antiguas de Windows no tienen las de red.
            return [];
        }
    }

    private static string ColumnOf(ExclusionKind kind) => kind switch
    {
        ExclusionKind.Path => "ExclusionPath",
        ExclusionKind.Extension => "ExclusionExtension",
        ExclusionKind.Process => "ExclusionProcess",
        _ => "ExclusionIpAddress",
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string title, uint style);
}
