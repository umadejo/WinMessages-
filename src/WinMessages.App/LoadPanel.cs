using WinMessages.Core;

namespace WinMessages.App;

/// <summary>Barras del procesador y la memoria en directo. Solo se lee mientras el usuario las ve.</summary>
public sealed class LoadPanel : Observable
{
    private readonly ILoadReader reader;
    private readonly TimeSpan interval;
    private readonly LoadTracker tracker = new();
    private readonly PagingTracker pagingTracker = new();
    private IReadOnlyList<PagingRate> rates = [];
    private bool? hasPaging;
    private IReadOnlyList<CoreLoad> loads = [];
    private MemoryLoad? memory;
    private CancellationTokenSource? watching;
    private bool isSampling;
    private string status = Tr("Midiendo…");

    public LoadPanel(ILoadReader reader, TimeSpan interval)
    {
        this.reader = reader;
        this.interval = interval;
        ForgetPeaksCommand = new Command(ForgetPeaks, () => loads.Count > 0);
    }

    /// <summary>Pone los máximos a cero.</summary>
    public Command ForgetPeaksCommand { get; }

    /// <summary>Una barra por núcleo.</summary>
    public IReadOnlyList<LoadBar> Cores { get; private set; } = [];

    /// <summary>La media de todos los núcleos.</summary>
    public IReadOnlyList<LoadBar> Average { get; private set; } = [];

    /// <summary>En uso, caché, libre y paginación.</summary>
    public IReadOnlyList<LoadBar> Memory { get; private set; } = [];

    /// <summary>Los programas que más leen del disco lo que no está en la RAM.</summary>
    public IReadOnlyList<LoadBar> Paging { get; private set; } = [];

    public string PagingScale => rates.Count == 0 ? "" : Tr($" · Barra: hasta {PagingReport.Format(PagingReport.GetScale(rates))} por segundo");

    /// <summary>Lo que se dice cuando no hay barras.</summary>
    public string PagingEmpty => rates.Count > 0 ? "" : hasPaging switch
    {
        true => PagingReport.DescribeQuiet(memory?.PageUsed ?? 0),
        false => Tr("No disponible: esta versión de Windows no da el dato como se esperaba."),
        _ => Tr("Midiendo…"),
    };

    public string PagingSummary => Tr($"Programas que leen ahora del disco lo que no está en la RAM: {(rates.Count == 0 ? PagingEmpty : string.Join(", ", Paging.Select(bar => $"{bar.Label}, {bar.Text}")))}");

    public string MemoryTitle => memory is null ? "" : LoadReport.DescribeMemory(memory);

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Las barras en palabras, para los lectores de pantalla.</summary>
    public string CoresSummary => loads.Count == 0 ? Tr("Uso de cada núcleo") : Tr($"Uso de cada núcleo. {string.Join(", ", loads.SkipLast(1).Select(load => $"{load.Label}: {load.Total:0} %"))}");

    public string AverageSummary => Tr($"Media del procesador: {string.Join("", Average.Select(bar => bar.Text))}");

    public string MemorySummary => Tr($"Memoria RAM: {MemoryTitle}. {string.Join(". ", Memory.Select(bar => $"{bar.Label}: {bar.Text}"))}");

    /// <summary>Para copiar.</summary>
    public string Text => loads.Count == 0 || memory is null ? "" : string.Join(
        Environment.NewLine,
        [LoadReport.ToText(loads, memory, tracker.MemoryPeak), "", Tr("Leen ahora del disco lo que no está en la RAM"), .. rates.Count == 0 ? [PagingEmpty] : Paging.Select(bar => $"{bar.Label}\t{bar.Text}")]);

    /// <summary>Lecturas del disco de un programa desde que se abrió la pestaña.</summary>
    public PagingTotal GetPagingTotal(string name) => pagingTracker.GetTotal(name);

    /// <summary>Empieza o deja de leer.</summary>
    public void Watch(bool isVisible)
    {
        if (isVisible == watching is not null)
        {
            return;
        }

        if (watching is { } current)
        {
            watching = null;
            current.Cancel();
            current.Dispose();
            return;
        }

        watching = new CancellationTokenSource();
        _ = WatchAsync(watching.Token);
    }

    public async Task SampleAsync()
    {
        if (isSampling)
        {
            return;
        }

        isSampling = true;
        try
        {
            var next = await Task.Run(reader.Read);
            AddPaging(next);
            if (tracker.Add(next) is { Count: > 0 } measured)
            {
                loads = measured;
                memory = next.Memory;
                Show();
                Status = Tr($"En directo · {DateTime.Now:HH:mm:ss}");
            }
        }
        catch (Exception error)
        {
            // Se reintenta en la siguiente.
            Status = Tr($"No se puede leer el uso en directo ({error.GetType().Name}): {error.Message}");
        }
        finally
        {
            isSampling = false;
        }
    }

    private void AddPaging(LoadReading next)
    {
        if (next.Paging is null)
        {
            (rates, hasPaging) = ([], false);
        }
        else if (pagingTracker.Add(next.Time, next.Paging) is { } measured)
        {
            (rates, hasPaging) = (measured, true);
        }
    }

    private async Task WatchAsync(CancellationToken cancellation)
    {
        try
        {
            // Hacen falta dos lecturas para medir: la primera barra sale enseguida.
            await SampleAsync();
            await Task.Delay(interval / 4, cancellation);
            while (true)
            {
                await SampleAsync();
                await Task.Delay(interval, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            // Las barras ya no están a la vista.
        }
    }

    private void ForgetPeaks()
    {
        tracker.ForgetPeaks();
        loads = [.. loads.Select(load => load with { Peak = load.Total })];
        Show();
    }

    private void Show()
    {
        Cores = [.. loads.SkipLast(1).Select(LoadReport.ToBar)];
        Average = [LoadReport.ToAverageBar(loads[^1])];
        Memory = memory is null ? [] : LoadReport.ToMemoryBars(memory, tracker.MemoryPeak);
        Paging = PagingReport.ToBars(rates);
        Notify("");
        ForgetPeaksCommand.Refresh();
    }
}
