using System.ComponentModel;
using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

public sealed record PowerSide(string Label, bool OnBattery);

/// <param name="Files">Perfiles escritos por el usuario.</param>
/// <param name="Problems">Por qué no se ha podido usar alguno.</param>
public sealed record PowerReading(PowerSnapshot Plans, PowerMemory Memory, IReadOnlyList<PowerProfile> Files, IReadOnlyList<string> Problems);

/// <summary>Planes de energía del equipo y perfiles. Aplicar uno crea un plan propio de WinMessages: los del usuario no se cambian.</summary>
public sealed class PowerPanel : SnapshotPanel<PowerReading>
{
    // Lo que contesta Windows si una directiva no deja cambiar los planes.
    private const int AccessDenied = 5;
    private const int BlockedByPolicy = 1260;

    private readonly IPowerStore store;
    private readonly IBrowser browser;
    private readonly string folder;
    private readonly bool isAllowed;
    private PowerReport? report;
    private PowerReport? plugged;
    private PowerSide side;
    private PowerProfile profile;
    private string wantedProfile;
    private PowerRow? selectedRow;
    private ProfileRow? selectedChange;
    private string message = "";
    private bool isBusy;
    private int tab;

    /// <param name="folder">Carpeta de los perfiles del usuario.</param>
    public PowerPanel(IPowerReader reader, IPowerStore store, IBrowser browser, string folder, bool isAllowed)
        : base(() => Read(reader, store, folder, isAllowed), reading => reading.Plans.Time, Tr("los planes de energía"))
    {
        this.store = store;
        this.browser = browser;
        this.folder = folder;
        this.isAllowed = isAllowed;
        Sides = [new(Tr("Enchufado"), false), new(Tr("Con batería"), true)];
        side = Sides[0];
        Profiles = PowerProfile.All;
        profile = Profiles[0];
        wantedProfile = profile.Key;
        ApplyCommand = new Command(() => _ = ApplyAsync(), () => CanChange && plugged is { Base: not null } && Problem.Length == 0 && Changes.Any(row => row.Changes));
        ReturnCommand = new Command(() => _ = ReturnAsync(), () => CanChange && plugged is { IsOwnActive: true, Base: not null });
        RemoveCommand = new Command(() => _ = RemoveAsync(), () => CanChange && plugged is { Own.Count: > 0, Base: not null });
        FolderCommand = new Command(OpenFolder, () => isAllowed);
    }

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public Command ApplyCommand { get; }

    public Command ReturnCommand { get; }

    public Command RemoveCommand { get; }

    /// <summary>Abre la carpeta de los perfiles del usuario.</summary>
    public Command FolderCommand { get; }

    /// <summary>Se está cambiando de plan.</summary>
    public bool IsBusy => isBusy;

    /// <summary>Pestaña abierta dentro de Perfiles: 0, los planes; 1, los perfiles; 2, las tarjetas de red.</summary>
    public int Tab
    {
        get => tab;
        set => Set(ref tab, value);
    }

    public IReadOnlyList<PowerSide> Sides { get; }

    /// <summary>Qué valores se enseñan en un portátil.</summary>
    public PowerSide Side
    {
        get => side;
        set
        {
            Set(ref side, value);
            if (Snapshot is { } snapshot)
            {
                Create(snapshot);
                Notify("");
            }
        }
    }

    public bool HasBattery => Snapshot?.Plans.HasBattery == true;

    public IReadOnlyList<PowerPlan> Plans => report?.Plans ?? [];

    public IReadOnlyList<PowerRow> Rows => report?.Rows ?? [];

    public string ActiveText => report switch
    {
        null => "",
        { Active: { } active } => Tr($"Plan activo: {active.Name}"),
        _ => Tr("Windows no dice qué plan está activo."),
    };

    public PowerRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            Set(ref selectedRow, value);
            Notify(nameof(Detail));
        }
    }

    public string Detail => selectedRow?.Meaning ?? Tr("Elige un ajuste para saber qué hace.");

    /// <summary>Los del programa y, detrás, los del usuario.</summary>
    public IReadOnlyList<PowerProfile> Profiles { get; private set; }

    public PowerProfile? Profile
    {
        get => profile;
        set
        {
            // Al cambiar la lista, la ventana deja un momento la elección vacía.
            if (value is null || value == profile)
            {
                return;
            }

            wantedProfile = value.Key;
            message = "";
            Choose(value);
            Notify("");
            RefreshButtons();
        }
    }

    /// <summary>El perfil elegido, para otra ventana. Los del usuario no están hasta la primera lectura.</summary>
    public string ProfileKey
    {
        get => wantedProfile;
        set
        {
            wantedProfile = value;
            Choose(Profiles.FirstOrDefault(item => item.Key == value) ?? profile);
            Notify("");
        }
    }

    /// <summary>Lo que cambiaría el perfil elegido.</summary>
    public IReadOnlyList<ProfileRow> Changes { get; private set; } = [];

    public string ChangesText => plugged is null ? "" : Problem.Length > 0 ? Problem : plugged.Summarize(Changes);

    public ProfileRow? SelectedChange
    {
        get => selectedChange;
        set
        {
            Set(ref selectedChange, value);
            Notify(nameof(ChangeDetail));
        }
    }

    public string ChangeDetail => selectedChange is null
        ? Tr("Elige un ajuste para saber qué hace.")
        : $"{PowerSettings.All.First(setting => setting.Key == selectedChange.Key).Meaning} {selectedChange.Effect}".TrimEnd();

    /// <summary>Resultado del último cambio o, si no hay, lo que conviene saber.</summary>
    public string Message => message.Length > 0 ? message
        : !isAllowed ? Tr("Como administrador no se aplican perfiles. Abre el programa de la forma normal.")
        : string.Join(Environment.NewLine, Snapshot?.Problems ?? []);

    public override string Text => report?.ToText() ?? "";

    private string Problem => plugged?.FindProblem(profile) ?? "";

    private bool CanChange => isAllowed && !isBusy;

    public Task ApplyAsync()
    {
        if (plugged is not { Base: { } source } current)
        {
            return Task.CompletedTask;
        }

        // Los que este equipo no tiene no se escriben.
        var chosen = profile;
        var values = chosen.Values.Where(pair => source.Plugged.ContainsKey(pair.Key)).ToDictionary();
        return ChangeAsync(
            () => current.AskApply(chosen),
            () => store.Apply(source.Id, chosen.Label, values),
            () => plugged is { IsOwnActive: true, Active: { } active } && !plugged.Compare(chosen).Any(row => row.Changes)
                ? Tr($"Perfil aplicado. El plan activo es ahora {active.Name}.")
                : Tr("Windows no ha aplicado el perfil entero. La tabla enseña cómo ha quedado."));
    }

    public Task ReturnAsync() => plugged is not { Base: { } previous } current ? Task.CompletedTask : ChangeAsync(
        current.AskReturn,
        () => store.Return(previous.Id),
        () => plugged?.Active?.Id == previous.Id ? Tr($"El plan activo vuelve a ser {previous.Name}.") : Tr("Windows no ha cambiado de plan."));

    public Task RemoveAsync() => plugged is not { Base: { } previous } current ? Task.CompletedTask : ChangeAsync(
        current.AskRemove,
        () => store.Remove(previous.Id),
        () => plugged is { Own.Count: 0 } ? Tr("El plan de WinMessages ya no está.") : Tr("Windows no ha quitado el plan de WinMessages."));

    protected override string Show(PowerReading next, PowerReading? previous)
    {
        message = "";
        if (!next.Plans.HasBattery)
        {
            side = Sides[0];
        }

        var files = next.Files.ToList();
        if (!files.Select(Describe).SequenceEqual(Profiles.Skip(PowerProfile.All.Count).Select(Describe)))
        {
            Profiles = [.. PowerProfile.All, .. files];
            Notify(nameof(Profiles));
        }

        profile = Profiles.FirstOrDefault(item => item.Key == wantedProfile) ?? Profiles[0];
        Create(next);
        return next.Plans.Plans.Count == 1 ? Tr(" · 1 plan de energía") : Tr($" · {next.Plans.Plans.Count} planes de energía");

        static string Describe(PowerProfile item) => $"{item.Key}|{item.Label}|{item.Purpose}|{string.Join(' ', item.Values)}";
    }

    protected override void RefreshButtons()
    {
        ApplyCommand.Refresh();
        ReturnCommand.Refresh();
        RemoveCommand.Refresh();
    }

    // Que falle lo propio no debe impedir ver los planes.
    private static PowerReading Read(IPowerReader reader, IPowerStore store, string folder, bool isAllowed)
    {
        var plans = reader.Read();

        // Como administrador no se leen archivos que puede haber dejado otro programa.
        var (files, problems) = isAllowed ? ProfileFiles.Read(folder) : ([], []);
        try
        {
            return new(plans, store.Load(), files, problems);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(plans, PowerMemory.Empty, files, [.. problems, Tr($"No se puede leer cuál era tu plan anterior: {ExportFile.Describe(error)}")]);
        }
    }

    // Los perfiles se comparan siempre con los valores de enchufado, los únicos que tocan.
    private void Create(PowerReading reading)
    {
        plugged = PowerReport.Create(reading.Plans, onBattery: false, reading.Memory);
        report = side.OnBattery ? PowerReport.Create(reading.Plans, onBattery: true, reading.Memory) : plugged;
        selectedRow = Rows.FirstOrDefault(row => row.Key == selectedRow?.Key);
        Choose(profile);
    }

    private void Choose(PowerProfile value)
    {
        profile = value;
        Changes = plugged?.Compare(profile) ?? [];
        selectedChange = Changes.FirstOrDefault(row => row.Key == selectedChange?.Key);
    }

    private async Task ChangeAsync(Func<(string Title, string Text)> question, Action change, Func<string> describe)
    {
        var (title, text) = Languages.Official(question);
        if (!CanChange || !Confirm(title, text))
        {
            return;
        }

        SetBusy(true);
        var problem = "";
        try
        {
            await Task.Run(change);
        }
        catch (Exception error)
        {
            problem = error is Win32Exception { NativeErrorCode: AccessDenied or BlockedByPolicy }
                ? Tr("Windows no permite cambiar los planes de energía a este usuario. En un equipo de empresa suele decidirlo quien lo administra.")
                : Tr($"No se ha podido hacer el cambio ({error.GetType().Name}): {error.Message}");
        }

        // Una lectura empezada antes del cambio no lo enseñaría.
        if (IsReading)
        {
            await RefreshAsync();
        }

        var last = Snapshot;
        await RefreshAsync();
        message = problem.Length > 0 ? problem
            : Snapshot == last ? Tr("El cambio está hecho, pero no se ha podido leer cómo ha quedado. Pulsa Actualizar.")
            : describe();
        SetBusy(false);
        Notify(nameof(Message));
    }

    private void OpenFolder()
    {
        try
        {
            browser.OpenFolder(folder);
            message = "";
        }
        catch (Exception error)
        {
            message = Tr($"No se puede abrir la carpeta de perfiles: {error.Message}");
        }

        Notify(nameof(Message));
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        RefreshButtons();
    }
}
