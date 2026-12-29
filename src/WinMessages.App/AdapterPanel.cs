using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Tarjeta en la fila de opciones.</summary>
public sealed record CardOption(string Label, NetworkCard Card);

public sealed record AdapterReading(AdapterSnapshot Snapshot, AdapterMemory Memory, string Problem);

/// <summary>Ahorros de energía de las tarjetas de red. Cada cambio lo hace una copia elevada que termina enseguida.</summary>
public sealed class AdapterPanel : SnapshotPanel<AdapterReading>
{
    private readonly IAdapterNotes notes;
    private readonly IAdminTask admin;
    private readonly bool isAllowed;
    private CardOption? card;
    private AdapterRow? selectedRow;
    private string message = "";
    private bool isBusy;

    public AdapterPanel(IAdapterReader reader, IAdapterNotes notes, IAdminTask admin, bool isAllowed)
        : base(() => Read(reader, notes), reading => reading.Snapshot.Time, Tr("las tarjetas de red"))
    {
        this.notes = notes;
        this.admin = admin;
        this.isAllowed = isAllowed;
        ToggleCommand = new Command(() => _ = ToggleAsync(), () => isAllowed && !isBusy && selectedRow is { Turns.Length: > 0 });
        UndoCommand = new Command(() => _ = UndoAsync(), () => isAllowed && !isBusy && selectedRow is { Previous.Length: > 0 });
    }

    /// <summary>Pregunta al usuario: título y texto. Sin una ventana que pregunte, la respuesta es no.</summary>
    public Func<string, string, bool> Confirm { get; set; } = (_, _) => false;

    public Command ToggleCommand { get; }

    public Command UndoCommand { get; }

    /// <summary>Se está cambiando una tarjeta.</summary>
    public bool IsBusy => isBusy;

    public IReadOnlyList<CardOption> Cards { get; private set; } = [];

    public CardOption? Card
    {
        get => card;
        set
        {
            // Al cambiar la lista, la ventana deja un momento la elección vacía.
            if (value is null || value == card)
            {
                return;
            }

            card = value;
            message = "";
            Build(Snapshot);
            Notify("");
            RefreshButtons();
        }
    }

    public string CardText => card is null ? "" : AdapterReport.Describe(card.Card);

    public IReadOnlyList<AdapterRow> Rows { get; private set; } = [];

    /// <summary>Qué decir en lugar de la lista.</summary>
    public string Empty => !HasReport || Rows.Count > 0 ? ""
        : Cards.Count == 0 ? Tr("Windows no da ninguna tarjeta de red.")
        : Tr("El controlador de esta tarjeta no ofrece ajustes de ahorro que WinMessages conozca.");

    public AdapterRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            Set(ref selectedRow, value);
            Notify(nameof(Detail));
            Notify(nameof(ToggleLabel));
            RefreshButtons();
        }
    }

    public string Detail => selectedRow?.Meaning ?? Tr("Elige un ajuste para saber qué hace.");

    public string ToggleLabel => selectedRow?.Turns == "1" ? Tr("Activar a_horro…") : Tr("Desactivar a_horro…");

    /// <summary>Resultado del último cambio o, si no hay, lo que conviene saber.</summary>
    public string Message => message.Length > 0 ? message
        : !isAllowed ? Tr("Como administrador no se cambian las tarjetas de red desde la ventana. Abre el programa de la forma normal.")
        : Snapshot?.Problem ?? "";

    public override string Text => Snapshot is { } reading ? AdapterReport.ToText(reading.Snapshot.Cards, reading.Memory) : "";

    public Task ToggleAsync() => selectedRow is { Turns.Length: > 0 } row ? ChangeAsync(row, row.Turns) : Task.CompletedTask;

    public Task UndoAsync() => selectedRow is { Previous.Length: > 0 } row ? ChangeAsync(row, row.Previous) : Task.CompletedTask;

    protected override string Show(AdapterReading next, AdapterReading? previous)
    {
        message = "";
        var chosen = card?.Card.Id;
        Cards = [.. next.Snapshot.Cards.Select(item => new CardOption(AdapterReport.NameOf(item), item))];
        Notify(nameof(Cards));
        card = Cards.FirstOrDefault(item => item.Card.Id == chosen) ?? Cards.FirstOrDefault();
        Build(next);
        return Cards.Count == 1 ? Tr(" · 1 tarjeta de red") : Tr($" · {Cards.Count} tarjetas de red");
    }

    protected override void RefreshButtons()
    {
        ToggleCommand.Refresh();
        UndoCommand.Refresh();
    }

    // Que falle lo anotado no debe impedir ver las tarjetas.
    private static AdapterReading Read(IAdapterReader reader, IAdapterNotes notes)
    {
        var snapshot = reader.Read();
        try
        {
            return new(snapshot, notes.Load(), "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(snapshot, AdapterMemory.Empty, Tr($"No se pueden leer los valores anteriores: {ExportFile.Describe(error)}"));
        }
    }

    private void Build(AdapterReading? reading)
    {
        Rows = card is null || reading is null ? [] : AdapterReport.CreateRows(card.Card, reading.Memory);
        selectedRow = Rows.FirstOrDefault(row => row.Keyword == selectedRow?.Keyword);
    }

    private async Task ChangeAsync(AdapterRow row, string value)
    {
        if (card is not { Card: var target } || !isAllowed || isBusy)
        {
            return;
        }

        // Si dice que no, que no quede el resultado de un cambio anterior.
        Report("");
        var (title, text) = Languages.Official(() => AdapterReport.Ask(target, row.Keyword, value));
        if (!Confirm(title, text))
        {
            return;
        }

        SetBusy(true);
        Report(Tr("Esperando a Windows… La conexión puede cortarse unos segundos."));
        var result = "";
        try
        {
            // Antes de cambiar nada: si no se puede anotar, no habría forma de volver.
            var before = target.Settings.First(setting => setting.Keyword == row.Keyword).Value;
            var memory = notes.Load().Remember(target.Id, row.Keyword, before);
            notes.Save(memory);

            var code = await admin.RunAsync(new AdapterCommand(target.Id, row.Keyword, value).ToArguments());

            // Una lectura empezada antes del cambio no lo enseñaría.
            if (IsReading)
            {
                await RefreshAsync();
            }

            var last = Snapshot;
            await RefreshAsync();
            var now = Snapshot == last ? null : Snapshot!.Snapshot.Cards.FirstOrDefault(item => item.Id == target.Id)?.Settings.FirstOrDefault(setting => setting.Keyword == row.Keyword)?.Value;

            // Lo que ha vuelto a su valor ya no hay que recordarlo.
            if (now is not null && now == memory.Find(target.Id, row.Keyword))
            {
                await ForgetAsync(memory.Forget(target.Id, row.Keyword));
            }

            result = code != AdapterResult.Done ? AdapterReport.DescribeResult(code)
                : now is null ? Tr("El cambio está hecho, pero la tarjeta aún no contesta. Espera un poco y pulsa Actualizar.")
                : now != value ? Tr("La tarjeta no ha aceptado el cambio.")
                : value == "1" ? Tr("Ahorro activado.")
                : Tr("Ahorro desactivado.");
        }
        catch (Exception error)
        {
            result = Tr($"No se ha podido hacer el cambio ({error.GetType().Name}): {error.Message}");
        }

        SetBusy(false);
        Report(result);
    }

    private async Task ForgetAsync(AdapterMemory memory)
    {
        try
        {
            notes.Save(memory);
            await RefreshAsync();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // El cambio está hecho, y lo anotado es el valor que ya tiene.
        }
    }

    private void Report(string text)
    {
        message = text;
        Notify(nameof(Message));
    }

    private void SetBusy(bool value)
    {
        isBusy = value;
        RefreshButtons();
    }
}
