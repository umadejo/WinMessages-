namespace WinMessages.Core;

/// <summary>Dato de un programa en la lista de un registro.</summary>
/// <param name="Value">Para ordenar.</param>
/// <param name="Share">De 0 a 1, para la barra: la más larga es la del que más.</param>
public sealed record JournalCell(string Text, double Value, double Share)
{
    public static readonly JournalCell Empty = new("", 0, 0);
}

/// <param name="Time">En UTC: cuándo hizo más, o <c>null</c> si se ve un solo momento.</param>
public sealed record JournalRow(string Name, JournalCell First, JournalCell Second, JournalCell Third, JournalCell Fourth, DateTime? Time)
{
    public string Label => JournalRows.LabelOf(Name);

    public string TimeText => Time is { } time ? time.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "";
}

/// <summary>Títulos de las columnas. Los dos primeros llevan barra; uno vacío quita su columna.</summary>
public sealed record JournalColumns(string First, string Second, string Third, string Fourth, string Time)
{
    public IReadOnlyList<string> All => [First, Second, Third, Fourth, Time];
}

/// <summary>Quién ha hecho qué y cuándo, según el elemento que se mire.</summary>
public static class JournalRows
{
    /// <summary>De qué trata la lista. Lo que un registro no anotó, o Windows no reparte por programas, se cuenta con el procesador.</summary>
    public static JournalChartKind KindOf(JournalDay day, JournalChartKind? kind) => kind switch
    {
        JournalChartKind.Memory => JournalChartKind.Memory,
        JournalChartKind.Paging or JournalChartKind.Disk when day.HasDetails => kind.Value,
        JournalChartKind.Network when day.HasNetwork => JournalChartKind.Network,
        _ => JournalChartKind.Cpu,
    };

    /// <param name="kind">El que da <see cref="KindOf"/>.</param>
    /// <param name="isMoment">Una sola muestra: no hay máximos ni totales, solo la velocidad.</param>
    public static JournalColumns GetColumns(JournalChartKind kind, bool isMoment)
    {
        var columns = kind switch
        {
            JournalChartKind.Memory => new JournalColumns(Tr("Memoria RAM media"), Tr("RAM máxima"), Tr("Ha cambiado"), Tr("CPU media"), Tr("Su máximo, a las")),
            JournalChartKind.Paging => new(Tr("Lecturas del disco"), Tr("Memoria RAM media"), Tr("Máximo por segundo"), "", Tr("Su máximo, a las")),
            JournalChartKind.Disk => new(Tr("Ha pedido escribir"), Tr("Ha pedido leer"), Tr("Máximo al escribir"), Tr("Máximo al leer"), Tr("Su máximo, a las")),
            JournalChartKind.Network => new(Tr("Ha descargado"), Tr("Ha subido"), Tr("Máximo al descargar"), Tr("Máximo al subir"), Tr("Su máximo, a las")),
            _ => new(Tr("CPU media"), Tr("Memoria RAM media"), Tr("CPU máxima"), Tr("RAM máxima"), Tr("Su máximo, a las")),
        };
        return !isMoment ? columns : (kind switch
        {
            JournalChartKind.Memory => new(Tr("Memoria RAM"), Tr("CPU"), "", "", ""),
            JournalChartKind.Paging => new(Tr("Lecturas por segundo"), Tr("Memoria RAM"), "", "", ""),
            JournalChartKind.Disk => new(Tr("Pide escribir"), Tr("Pide leer"), "", "", ""),
            JournalChartKind.Network => new(Tr("Descarga"), Tr("Subida"), "", "", ""),
            _ => new(Tr("CPU"), Tr("Memoria RAM"), "", "", ""),
        });
    }

    /// <summary>Un programa por fila, primero el que más. Los que no han hecho nada de eso no salen.</summary>
    public static IReadOnlyList<JournalRow> Create(IReadOnlyList<JournalProgram> programs, JournalChartKind kind, bool isMoment)
    {
        if (isMoment)
        {
            return kind switch
            {
                JournalChartKind.Memory => Build(Open(), Memory(item => item.Memory), Cpu(item => item.Cpu)),
                JournalChartKind.Paging => Build(programs, Count(item => item.MaxPageReads), Memory(item => item.Memory)),
                JournalChartKind.Disk => Build(programs, Disk(item => item.MaxWritten), Disk(item => item.MaxRead)),
                JournalChartKind.Network => Build(programs, Network(item => item.MaxReceived), Network(item => item.MaxSent)),
                _ => Build(Open(), Cpu(item => item.Cpu), Memory(item => item.Memory)),
            };
        }

        return kind switch
        {
            JournalChartKind.Memory => Build(Open(), Memory(item => item.Memory), Memory(item => item.MaxMemory), (item => item.MemoryChange, Change), Cpu(item => item.Cpu), item => item.MemoryTime),
            JournalChartKind.Paging => Build(
                programs.Where(item => item.PageReads > 0), Count(item => item.PageReads), Memory(item => item.Memory), Count(item => item.MaxPageReads), null, item => item.PageTime),
            JournalChartKind.Disk => Build(
                programs, Amount(item => item.Written), Amount(item => item.Read), Disk(item => item.MaxWritten), Disk(item => item.MaxRead), item => item.DiskTime),
            JournalChartKind.Network => Build(
                programs, Amount(item => item.Received), Amount(item => item.Sent), Network(item => item.MaxReceived), Network(item => item.MaxSent), item => item.NetworkTime),
            _ => Build(Open(), Cpu(item => item.Cpu), Memory(item => item.Memory), Cpu(item => item.MaxCpu), Memory(item => item.MaxMemory), item => item.CpuTime),
        };

        IEnumerable<JournalProgram> Open() => programs.Where(item => item.IsOpen);
    }

    /// <summary>El que más de cada cosa y cuándo, en una frase.</summary>
    public static string DescribeLeaders(IReadOnlyList<JournalProgram> programs)
    {
        List<string> parts = [];
        void Add(string what, Func<JournalProgram, double> get, Func<double, string> format, Func<JournalProgram, DateTime?> when)
        {
            if (programs.Where(item => item.Name != JournalFormat.Rest).MaxBy(get) is { } most && get(most) > 0)
            {
                parts.Add(Tr($"{what}, {LabelOf(most.Name)} ({format(get(most))}; su máximo, a las {when(most)?.ToLocalTime():HH:mm:ss})"));
            }
        }

        Add(Tr("procesador"), item => item.Cpu, ResourceReport.Percent, item => item.CpuTime);
        Add(Tr("memoria RAM"), item => item.Memory, ResourceReport.Size, item => item.MemoryTime);
        Add(Tr("pide escribir"), item => item.Written, TrafficReport.Size, item => item.WriteTime);
        Add(Tr("pide leer"), item => item.Read, TrafficReport.Size, item => item.ReadTime);
        Add(Tr("red"), item => item.Received + item.Sent, TrafficReport.Size, item => item.NetworkTime);
        return parts.Count == 0 ? "" : Tr($"El que más: {string.Join(" · ", parts)}.");
    }

    /// <summary>Lo que hay que saber para no leer de más en cada pestaña.</summary>
    /// <param name="kind">La pestaña, o <c>null</c> en el resumen.</param>
    public static string Describe(JournalDay day, JournalChartKind? kind) => kind switch
    {
        JournalChartKind.Cores => Tr("Windows no dice qué programa usa cada núcleo: la lista es de todo el procesador."),
        JournalChartKind.Temperatures => Tr("Windows no dice qué programa calienta cada pieza: la lista enseña quién usaba el procesador en ese rato."),
        JournalChartKind.Paging or JournalChartKind.Disk when !day.HasDetails =>
            Tr("Este registro no dice qué programa leía o escribía: se anota desde la versión 3.46.0. La lista enseña quién usaba el procesador."),
        JournalChartKind.Network when !day.HasNetwork =>
            Tr("Este registro no dice qué programa usaba la red. Se anota desde la versión 3.46.0, y Windows tarda uno o dos minutos en darlo. La lista enseña quién usaba el procesador."),
        JournalChartKind.Paging =>
            Tr("Leído: lo que un programa necesitaba y no estaba en la RAM; la lista dice cuál. Abrir un programa también cuenta. Escrito: lo que Windows saca de la RAM para dejar sitio. Lo hace él, y no dice de qué programa era."),
        JournalChartKind.Disk => Tr("Las gráficas son lo que mueve el disco. La lista es lo que pide cada programa, y puede sumar más: Windows retiene una parte en la memoria."),
        JournalChartKind.Network => Tr("Windows da la red de cada programa por minutos: la lista cuenta los minutos enteros que toca lo que se ve."),
        _ => "",
    };

    public static string ToText(string title, JournalColumns columns, IEnumerable<JournalRow> rows) => string.Join(
        Environment.NewLine,
        [
            title,
            string.Join('\t', [Tr("Programa"), .. columns.All.Where(name => name.Length > 0)]),
            .. rows.Select(row => string.Join('\t', [row.Label, .. columns.All.Zip([row.First.Text, row.Second.Text, row.Third.Text, row.Fourth.Text, row.TimeText]).Where(item => item.First.Length > 0).Select(item => item.Second)])),
        ]);

    /// <summary>Los que más hacían en una muestra, uno por línea. En la red, en su minuto.</summary>
    public static string DescribeTop(JournalDay day, JournalChartKind kind, int index, int count)
    {
        var (get, format) = KindOf(day, kind) switch
        {
            JournalChartKind.Memory => Memory(item => item.Memory),
            JournalChartKind.Paging => (item => item.MaxPageReads, value => Tr($"{value:N0} lecturas")),
            JournalChartKind.Disk => (item => item.MaxWritten + item.MaxRead, JournalReport.DiskRate),
            JournalChartKind.Network => Network(item => item.MaxReceived + item.MaxSent),
            _ => Cpu(item => item.Cpu),
        };
        return string.Join('\n', day.GetPrograms(index, index + 1).Where(item => item.Name != JournalFormat.Rest && get(item) > 0).OrderByDescending(get).Take(count)
            .Select(item => $"{Shorten(LabelOf(item.Name))} {format(get(item))}"));
    }

    internal static string LabelOf(string name) => name == JournalFormat.Rest ? TrafficReport.Unattributed : ResourceReport.LabelOf(name);

    private static string Shorten(string name) => name.Length > 40 ? name[..40] + "…" : name;

    private static string Change(double bytes) => bytes == 0 ? "0" : (bytes > 0 ? "+" : "−") + ResourceReport.Size(Math.Abs(bytes));

    private static (Func<JournalProgram, double> Get, Func<double, string> Format) Cpu(Func<JournalProgram, double> get) => (get, ResourceReport.Percent);

    private static (Func<JournalProgram, double> Get, Func<double, string> Format) Memory(Func<JournalProgram, double> get) => (get, ResourceReport.Size);

    private static (Func<JournalProgram, double> Get, Func<double, string> Format) Amount(Func<JournalProgram, double> get) => (get, TrafficReport.Size);

    private static (Func<JournalProgram, double> Get, Func<double, string> Format) Disk(Func<JournalProgram, double> get) => (get, DiskActivityReport.Rate);

    private static (Func<JournalProgram, double> Get, Func<double, string> Format) Network(Func<JournalProgram, double> get) => (get, TrafficReport.Rate);

    private static (Func<JournalProgram, double> Get, Func<double, string> Format) Count(Func<JournalProgram, double> get) => (get, PagingReport.Format);

    private static IReadOnlyList<JournalRow> Build(
        IEnumerable<JournalProgram> programs, (Func<JournalProgram, double> Get, Func<double, string> Format) first, (Func<JournalProgram, double> Get, Func<double, string> Format) second,
        (Func<JournalProgram, double> Get, Func<double, string> Format)? third = null, (Func<JournalProgram, double> Get, Func<double, string> Format)? fourth = null,
        Func<JournalProgram, DateTime?>? time = null)
    {
        var list = programs.Where(item => first.Get(item) > 0 || second.Get(item) > 0)
            .OrderByDescending(first.Get).ThenByDescending(second.Get).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var (firstMax, secondMax) = (list.Select(first.Get).DefaultIfEmpty().Max(), list.Select(second.Get).DefaultIfEmpty().Max());
        return
        [
            .. list.Select(item => new JournalRow(item.Name, ToCell(first, item, firstMax), ToCell(second, item, secondMax), ToCell(third, item, 0), ToCell(fourth, item, 0), time?.Invoke(item))),
        ];
    }

    private static JournalCell ToCell((Func<JournalProgram, double> Get, Func<double, string> Format)? column, JournalProgram item, double max) =>
        column is not var (get, format) ? JournalCell.Empty : new(format(get(item)), get(item), max > 0 ? get(item) / max : 0);
}
