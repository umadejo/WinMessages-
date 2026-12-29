using System.Globalization;

namespace WinMessages.App;

public enum RecorderState
{
    Off,
    On,

    /// <summary>La tarea abre un programa que ya no está, que no es este o de una versión anterior.</summary>
    Elsewhere,
}

/// <summary>Tarea programada que toma las muestras.</summary>
public interface IRecorderTask
{
    RecorderState Read();

    void TurnOn();

    void TurnOff();
}

/// <summary>
/// Único archivo que usa el Programador de tareas, aprobado por el usuario. Crea y quita solo las suyas, la del registro y la de las cuotas,
/// que se ejecutan con los permisos normales del usuario y solo mientras tiene la sesión abierta.
/// </summary>
public sealed class RecorderTask : IRecorderTask
{
    private const int TimeTrigger = 1;
    private const int RunProgram = 0;
    private const int InteractiveUser = 3;
    private const int NormalPermissions = 0;
    private const int CreateOrUpdate = 6;
    private const int IgnoreNew = 2;
    private const int NotFound = unchecked((int)0x80070002);

    private readonly string name;
    private readonly string argument;
    private readonly BackgroundCopy copy;
    private readonly Func<string> describe;

    private RecorderTask(string what, string argument, BackgroundCopy copy, Func<string> describe)
    {
        // Con el usuario, porque el Programador es de todo el equipo.
        name = $"WinMessages - {what} ({Environment.UserName})";
        (this.argument, this.copy, this.describe) = (argument, copy, describe);
    }

    public static RecorderTask ForJournal() => new("Recursos", JournalRecorder.Switch, JournalRecorder.Copy,
        () => Tr("WinMessages anota el uso del procesador, la memoria, el disco y la red, los programas y las temperaturas. Se quita en su pestaña Registros."));

    public static RecorderTask ForQuotas() => new("Cuotas", QuotaKeeper.Switch, QuotaKeeper.Copy,
        () => Tr("WinMessages pone un tope de procesador o de memoria a los programas que has elegido. Se quita en su pestaña Cuotas."));

    public RecorderState Read()
    {
        dynamic task;
        try
        {
            task = OpenFolder(out _).GetTask(name);
        }
        catch (Exception error) when (error.HResult == NotFound)
        {
            return RecorderState.Off;
        }

        if (!(bool)task.Enabled)
        {
            return RecorderState.Off;
        }

        foreach (var action in task.Definition.Actions)
        {
            return string.Equals((string)action.Path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && (string?)action.Arguments == argument ? RecorderState.On : RecorderState.Elsewhere;
        }

        return RecorderState.Elsewhere;
    }

    public void TurnOn()
    {
        ThrowIfElevated();

        // Puede quedar en marcha la de otra versión, y solo cabe una.
        copy.Stop();
        Register(CreateOrUpdate);
    }

    private void Register(int mode)
    {
        var folder = OpenFolder(out var service);
        var definition = service.NewTask(0);
        definition.RegistrationInfo.Description = Core.Languages.Official(describe);
        definition.Principal.LogonType = InteractiveUser;
        definition.Principal.RunLevel = NormalPermissions;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.MultipleInstances = IgnoreNew;

        // Sin límite: sigue en marcha mientras la sesión esté abierta. Con más prioridad que la normal de una tarea, que se queda sin turno justo cuando el equipo va cargado.
        definition.Settings.ExecutionTimeLimit = "PT0S";
        definition.Settings.Priority = 6;

        var trigger = definition.Triggers.Create(TimeTrigger);
        // Empieza un momento después de crearla. Se repite por si se cierra o se vuelve a entrar en Windows: con una en marcha, la siguiente no se abre.
        trigger.StartBoundary = DateTime.Now.AddSeconds(5).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        trigger.Repetition.Interval = "PT1M";

        var action = definition.Actions.Create(RunProgram);
        action.Path = Environment.ProcessPath!;
        action.Arguments = argument;
        folder.RegisterTaskDefinition(name, definition, mode, null, null, InteractiveUser);
    }

    public void TurnOff()
    {
        ThrowIfElevated();
        try
        {
            OpenFolder(out _).DeleteTask(name, 0);
        }
        catch (Exception error) when (error.HResult == NotFound)
        {
            // Ya no estaba.
        }

        // Quitar la tarea no cierra lo que ya ha abierto.
        copy.Stop();
    }

    private static dynamic OpenFolder(out dynamic service)
    {
        service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        service.Connect();
        return service.GetFolder(@"\");
    }

    // La tarea quedaría a nombre de quien haya dado el permiso, que puede ser otro usuario.
    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Esto se activa y se quita con el programa abierto de la forma normal."));
        }
    }
}
