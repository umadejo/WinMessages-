namespace WinMessages.Core;

/// <summary>Un proceso que se puede limitar.</summary>
/// <param name="Start">Cuándo empezó: con el número lo identifica, porque Windows reutiliza los números.</param>
/// <param name="Cpu">Tiempo de procesador acumulado, en unidades de 100 ns.</param>
/// <param name="Memory">Bytes de RAM que solo usa él.</param>
/// <param name="Commit">Bytes que ha pedido a Windows, estén o no en la RAM. Es lo que cuenta el tope de memoria.</param>
public sealed record QuotaProcess(int Id, long Start, string Path, long Cpu, long Memory, long Commit)
{
    public (int, long) Key => (Id, Start);
}

/// <param name="Clock">Hora en UTC, en el formato de fecha de los archivos de Windows, como el inicio de los procesos.</param>
public sealed record QuotaReading(long Clock, IReadOnlyList<QuotaProcess> Processes);

/// <summary>Topes y aviso de un programa. Sin valor, no hay.</summary>
/// <param name="Cpu">Porcentaje de todo el procesador del equipo.</param>
/// <param name="Memory">Bytes pedidos a Windows entre todos sus procesos.</param>
/// <param name="Upload">Bytes por segundo que puede enviar. Windows solo frena las conexiones que abra después de ponerlo.</param>
/// <param name="Minutes">Minutos al día con su ventana delante a partir de los que se avisa. No lo frena.</param>
public sealed record Quota(int? Cpu, long? Memory, long? Upload = null, int? Minutes = null)
{
    /// <summary>Hay algún tope. Sin ninguno, solo con aviso, al programa no se le toca.</summary>
    public bool HasLimits => (Cpu, Memory, Upload) is not (null, null, null);
}

/// <summary>Los grupos de Windows que ponen un tope a los procesos que tienen dentro.</summary>
public interface IQuotaJobs
{
    nint Create();

    /// <returns><c>false</c> si Windows no lo deja entrar, o ya no es el mismo proceso.</returns>
    bool Add(nint job, QuotaProcess process);

    /// <param name="cpu">Centésimas de porcentaje de todo el procesador. <c>null</c> quita el tope.</param>
    /// <param name="upload">Bytes por segundo.</param>
    void Limit(nint job, int? cpu, long? memory, long? upload);

    /// <remarks>El tope seguiría puesto: antes hay que quitarlo.</remarks>
    void Close(nint job);
}

/// <summary>Qué programas no se limitan nunca.</summary>
public static class QuotaGuard
{
    /// <returns>Si se puede limitar. Ante la duda, no.</returns>
    public static bool Allows(string path, string windowsFolder, string ownPath)
    {
        if (!Path.IsPathFullyQualified(path) || windowsFolder.Length == 0 || Inside(path, windowsFolder) || path.Equals(ownPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Otra copia de WinMessages, como la que lleva el registro, o el antivirus de Windows, que está fuera de su carpeta.
        return !Path.GetFileName(path).StartsWith("WinMessages.", StringComparison.OrdinalIgnoreCase)
            && !path.Contains(@"\Windows Defender", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Inside(string path, string folder) => path.StartsWith(folder.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reparte un tope entre varios grupos, para los programas cuyos procesos no caben en uno solo.</summary>
public static class QuotaShare
{
    /// <summary>Una cuarta parte se reparte por igual, para que nadie se quede parado; el resto, según lo que usa cada uno.</summary>
    /// <param name="total">Centésimas de porcentaje.</param>
    public static IReadOnlyList<int> SplitCpu(int total, IReadOnlyList<double> uses)
    {
        if (uses.Count <= 1)
        {
            return uses.Count == 0 ? [] : [total];
        }

        var sum = uses.Sum();
        var even = (sum > 0 ? total / 4.0 : total) / uses.Count;
        return [.. uses.Select(use => Math.Max(1, (int)(even + (sum > 0 ? total * 0.75 * use / sum : 0))))];
    }

    /// <summary>Cada uno conserva lo suyo y puede crecer hasta lo que queda libre. Entre una revisión y otra pueden pasarse un poco.</summary>
    public static IReadOnlyList<long> SplitMemory(long total, IReadOnlyList<long> uses)
    {
        if (uses.Count <= 1)
        {
            return uses.Count == 0 ? [] : [total];
        }

        var free = Math.Max(0, total - uses.Sum());
        return [.. uses.Select(use => Math.Max(1 << 20, use + free))];
    }
}

/// <summary>Compara cada lectura con la anterior para saber cuánto procesador usa cada proceso.</summary>
public sealed class QuotaMeter(int cores)
{
    private Dictionary<(int, long), long> previous = [];
    private long previousClock;
    private Dictionary<(int, long), double> uses = [];

    /// <summary>Ya hay dos lecturas que comparar.</summary>
    public bool HasUse { get; private set; }

    public void Add(QuotaReading reading)
    {
        var gap = reading.Clock - previousClock;
        var (old, oldClock) = (previous, previousClock);
        previous = [];
        foreach (var process in reading.Processes)
        {
            previous[process.Key] = process.Cpu;
        }

        previousClock = reading.Clock;
        HasUse = oldClock > 0 && gap > 0;
        uses = !HasUse ? [] : reading.Processes.DistinctBy(process => process.Key).ToDictionary(process => process.Key, process =>
        {
            var spent = old.TryGetValue(process.Key, out var before) ? process.Cpu - before : process.Start >= oldClock ? process.Cpu : 0;
            return Math.Clamp(100.0 * spent / gap / cores, 0, 100);
        });
    }

    /// <summary>Porcentaje de todo el procesador.</summary>
    public double GetUse(QuotaProcess process) => uses.GetValueOrDefault(process.Key);
}

/// <summary>Una cuota puesta. Vigila los procesos del programa y reparte el tope si no caben en un grupo.</summary>
public sealed class ActiveQuota(string path, IQuotaJobs jobs)
{
    private sealed record Group(nint Job, HashSet<(int, long)> Members)
    {
        public (int? Cpu, long? Memory, long? Upload)? Limits { get; set; }
    }

    private readonly List<Group> groups = [];
    private long? memorySet;

    public string Path => path;

    public Quota Quota { get; private set; } = new(null, null);

    /// <summary>Procesos del programa que Windows no ha dejado limitar.</summary>
    public int Missing { get; private set; }

    /// <summary>Ya ha pedido más memoria que el tope: ponérselo lo haría fallar. Se le pone cuando baje, o la próxima vez que se abra.</summary>
    public bool MemoryWaits { get; private set; }

    /// <summary>Procesos con el tope puesto.</summary>
    public IEnumerable<(int Id, long Start)> Limited => groups.SelectMany(group => group.Members);

    public void Set(Quota quota) => Quota = quota;

    /// <param name="processes">Los de este programa ahora mismo.</param>
    /// <param name="getUse">Porcentaje de todo el procesador que usa cada uno.</param>
    public void Update(IReadOnlyList<QuotaProcess> processes, Func<QuotaProcess, double> getUse)
    {
        // Sin topes, tampoco se mete en ningún grupo; y si estaba en uno, sale sin ellos.
        var running = (Quota.HasLimits ? processes : []).DistinctBy(process => process.Key).ToDictionary(process => process.Key);
        foreach (var group in groups.ToList())
        {
            group.Members.RemoveWhere(key => !running.ContainsKey(key));
            if (group.Members.Count == 0)
            {
                groups.Remove(group);
                Release(group);
            }
        }

        Missing = 0;
        var inside = groups.SelectMany(group => group.Members).ToHashSet();
        foreach (var process in running.Values.Where(process => !inside.Contains(process.Key)))
        {
            if (!Join(process))
            {
                Missing++;
            }
        }

        var cpu = Quota.Cpu is { } percent ? QuotaShare.SplitCpu(percent * 100, [.. groups.Select(group => group.Members.Sum(key => getUse(running[key])))]) : null;
        MemoryWaits = groups.Count > 0 && Quota.Memory is { } wanted && memorySet != wanted && running.Values.Sum(process => process.Commit) >= wanted;
        var memoryNow = MemoryWaits || groups.Count == 0 ? null : Quota.Memory;
        memorySet = null;
        var memory = memoryNow is { } bytes ? QuotaShare.SplitMemory(bytes, [.. groups.Select(group => group.Members.Sum(key => running[key].Commit))]) : null;
        for (var index = 0; index < groups.Count; index++)
        {
            // El de subida va entero a cada grupo: casi siempre envía un solo proceso, y no se puede saber cuál.
            (int?, long?, long?) limits = (cpu?[index], memory?[index], Quota.Upload);
            if (groups[index].Limits != limits)
            {
                jobs.Limit(groups[index].Job, limits.Item1, limits.Item2, limits.Item3);
                groups[index].Limits = limits;
            }
        }

        // Solo si no ha fallado nada: si no, la próxima vez hay que mirar otra vez si ya ha pedido más.
        memorySet = memoryNow;
    }

    /// <summary>Quita todos los topes. Si alguno falla, sigue con los demás y lo dice al final.</summary>
    public void Lift()
    {
        Exception? problem = null;
        foreach (var group in groups)
        {
            try
            {
                Release(group);
            }
            catch (Exception error)
            {
                problem = error;
            }
        }

        groups.RemoveAll(_ => true);
        if (problem is not null)
        {
            throw problem;
        }
    }

    // Los navegadores ya tienen algunos procesos en grupos propios, que no se pueden mezclar: esos van en uno aparte.
    private bool Join(QuotaProcess process)
    {
        if (groups.Count > 0 && jobs.Add(groups[0].Job, process))
        {
            groups[0].Members.Add(process.Key);
            return true;
        }

        var job = jobs.Create();
        if (!jobs.Add(job, process))
        {
            jobs.Close(job);
            return false;
        }

        groups.Add(new(job, [process.Key]));
        return true;
    }

    private void Release(Group group)
    {
        try
        {
            jobs.Limit(group.Job, null, null, null);
        }
        finally
        {
            jobs.Close(group.Job);
        }
    }
}
