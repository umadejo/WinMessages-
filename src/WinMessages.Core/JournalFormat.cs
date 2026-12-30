using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace WinMessages.Core;

/// <summary>Datos que no cambian mientras se anota.</summary>
public sealed record JournalHeader(string Computer, int Cores, long TotalMemory, long PageTotal, TimeSpan Interval)
{
    public static readonly JournalHeader Empty = new("", 0, 0, 0, TimeSpan.FromSeconds(1));
}

/// <summary>
/// Formato de los registros detallados: un fichero por día, en texto con tabuladores y comprimido con gzip. Se compone de trozos
/// independientes: si uno se daña, los demás se leen. Se puede abrir también con 7-Zip.
/// </summary>
public static class JournalFormat
{
    public const string Extension = ".tsv.gz";

    /// <summary>El trozo que se está escribiendo, sin comprimir.</summary>
    public const string OpenExtension = ".tsv";

    /// <summary>Días que se guardan.</summary>
    public const int Days = 30;

    /// <summary>Un día ocupa decenas de MB: uno mucho mayor no es nuestro o está dañado.</summary>
    public const long MaxSize = 400L << 20;

    /// <summary>
    /// Desde la 2 se anota también qué pide al disco y a la red cada programa. Las versiones anteriores del programa se saltan esas líneas,
    /// y en un registro anterior esos datos no son cero: no se saben.
    /// </summary>
    internal const int Details = 2;

    /// <summary>Nombre con el que se guarda lo que Windows no asigna a ningún programa. No depende del idioma.</summary>
    public const string Rest = "*";

    internal static ReadOnlySpan<byte> MarkBytes => "WinMessages registro 1"u8;

    private const string Prefix = "registro-";

    // Un trozo de verdad ocupa unos pocos MB. Uno que crece sin fin es una trampa.
    private const int MaxChunk = 64 << 20;

    // Con la fecha del archivo a cero, como la deja .NET: es lo que separa un trozo del siguiente.
    private static ReadOnlySpan<byte> ChunkStart => [0x1F, 0x8B, 0x08, 0, 0, 0, 0, 0];

    /// <param name="day">Día en hora local.</param>
    public static string FileName(DateTime day) => Prefix + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + Extension;

    public static string OpenFileName(DateTime day) => Prefix + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + OpenExtension;

    /// <summary>Día de un fichero, o <c>null</c> si su nombre no es exactamente de los nuestros.</summary>
    public static DateTime? ReadDay(string name, string extension = Extension) =>
        name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(extension, StringComparison.Ordinal) && name.Length == Prefix.Length + 10 + extension.Length
        && DateTime.TryParseExact(name.AsSpan(Prefix.Length, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>Comprime un trozo entero.</summary>
    public static byte[] Compress(ReadOnlySpan<byte> text)
    {
        using var output = new MemoryStream();
        using (var zip = new GZipStream(output, CompressionLevel.SmallestSize))
        {
            zip.Write(text);
        }

        return output.ToArray();
    }

    public static bool IsCompressed(ReadOnlySpan<byte> data) => data.StartsWith(ChunkStart);

    /// <summary>Un fichero escrito por WinMessages empieza por su marca. Antes de borrar uno, se comprueba.</summary>
    /// <param name="start">El principio del fichero.</param>
    public static bool IsOurs(ReadOnlySpan<byte> start)
    {
        if (!IsCompressed(start))
        {
            return false;
        }

        var mark = new byte[MarkBytes.Length];
        return Expand(start, mark) == mark.Length && mark.AsSpan().SequenceEqual(MarkBytes);
    }

    /// <summary>Lee un fichero, comprimido o no. Lo dañado se salta.</summary>
    /// <exception cref="InvalidDataException">No es un registro de WinMessages.</exception>
    public static JournalDay Read(IReadOnlyList<byte[]> files, CancellationToken cancellation = default)
    {
        var builder = new JournalDay.Builder();
        foreach (var data in files)
        {
            if (!IsCompressed(data))
            {
                ReadChunk(data, builder, cancellation);
                continue;
            }

            var buffer = new byte[1 << 20];
            for (var start = 0; start < data.Length;)
            {
                cancellation.ThrowIfCancellationRequested();
                var next = data.AsSpan(start + 1).IndexOf(ChunkStart);
                var end = next < 0 ? data.Length : start + 1 + next;
                var length = Expand(data.AsSpan(start, end - start), ref buffer);
                ReadChunk(buffer.AsSpan(0, length), builder, cancellation);
                start = end;
            }
        }

        return builder.Build();
    }

    // Lo que se ha podido descomprimir antes de un daño también sirve: cada línea se comprueba.
    private static int Expand(ReadOnlySpan<byte> data, ref byte[] buffer)
    {
        int length;
        while ((length = Expand(data, buffer)) == buffer.Length && buffer.Length < MaxChunk)
        {
            buffer = new byte[buffer.Length * 2];
        }

        return length;
    }

    private static int Expand(ReadOnlySpan<byte> data, byte[] buffer)
    {
        var length = 0;
        try
        {
            using var input = new MemoryStream(data.ToArray());
            using var zip = new GZipStream(input, CompressionMode.Decompress);
            int read;
            while (length < buffer.Length && (read = zip.Read(buffer, length, buffer.Length - length)) > 0)
            {
                length += read;
            }
        }
        catch (InvalidDataException)
        {
        }

        return length;
    }

    private static void ReadChunk(ReadOnlySpan<byte> data, JournalDay.Builder builder, CancellationToken cancellation)
    {
        builder.StartChunk();
        var count = 0;
        while (!data.IsEmpty)
        {
            var end = data.IndexOf((byte)'\n');

            // Una línea sin final se quedó a medias.
            if (end < 0)
            {
                return;
            }

            if (++count % 4096 == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            var line = data[..end];
            builder.Add(line is [.. var rest, (byte)'\r'] ? rest : line);
            data = data[(end + 1)..];
        }
    }
}

/// <summary>Escribe un trozo: las líneas de cada muestra, con solo lo que ha cambiado de cada programa.</summary>
public sealed class JournalWriter(JournalHeader header)
{
    internal const long Megabyte = 1L << 20;
    internal const double Kilobyte = 1024;

    // Lo que falta para el siguiente KB de cada programa: si no, quien escribe poco y a menudo no saldría nunca.
    private readonly Dictionary<string, (long Read, long Written)> remains = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Id, int Cpu, int Memory)> programs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> sensors = [];
    private DateTime? last;

    /// <returns>Texto que se añade al trozo. Cada línea acaba en salto.</returns>
    public string Write(JournalSample sample)
    {
        var text = new StringBuilder();
        if (last is not { } before)
        {
            text.Append(Encoding.UTF8.GetString(JournalFormat.MarkBytes)).Append('\n');
            Append(text, "H", sample.Time.Ticks, header.Cores, header.TotalMemory / Megabyte, header.PageTotal / Megabyte, (long)header.Interval.TotalSeconds);
            text.Length--;
            text.Append('\t').Append(LineFormatter.ToSingleLine(header.Computer)).Append('\n');
            Append(text, "V", JournalFormat.Details);
            before = sample.Time;
        }

        // Solo se avanza lo que se escribe: así lo que se pierde al redondear no se acumula.
        var step = (long)(sample.Time - before).TotalMilliseconds;
        last = before.AddMilliseconds(step);

        var lines = new StringBuilder("P");
        foreach (var program in sample.Programs)
        {
            var (cpu, memory) = ((int)Math.Round(program.Cpu * 10), (int)Math.Min(int.MaxValue, Round(program.Memory, Megabyte)));
            var old = Find(text, program.Name);
            if (old.Cpu != cpu || old.Memory != memory)
            {
                lines.Append(CultureInfo.InvariantCulture, $"\t{old.Id} {cpu} {memory}");
                programs[program.Name] = (old.Id, cpu, memory);
            }
        }

        // Los que se han cerrado.
        if (programs.Count > sample.Programs.Count)
        {
            var open = sample.Programs.Select(program => program.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, old) in programs.Where(item => item.Value.Memory >= 0 && !open.Contains(item.Key)).ToList())
            {
                lines.Append(CultureInfo.InvariantCulture, $"\t{old.Id} 0 -1");
                programs[name] = (old.Id, 0, -1);
            }
        }

        Append(
            text, "S", step, (long)Math.Round(sample.User * 10), (long)Math.Round(sample.System * 10), Round(sample.MemoryUsed, Megabyte), Round(sample.MemoryCache, Megabyte),
            Round(sample.PageUsed, Megabyte), Round(sample.DiskRead, Kilobyte), Round(sample.DiskWritten, Kilobyte), Round(sample.Received, Kilobyte), Round(sample.Sent, Kilobyte),
            (long)Math.Round(sample.PageReads));
        text.Length--;
        text.Append('\t').AppendJoin(' ', sample.Cores.Select(core => ((int)Math.Round(core)).ToString(CultureInfo.InvariantCulture))).Append('\n');
        if (lines.Length > 1)
        {
            text.Append(lines).Append('\n');
        }

        WriteTemperatures(text, sample.Temperatures ?? []);
        WriteDisk(text, sample);
        WriteNetwork(text, sample.Network, sample.Time);
        return text.ToString();
    }

    private (int Id, int Cpu, int Memory) Find(StringBuilder text, string name)
    {
        if (!programs.TryGetValue(name, out var old))
        {
            programs[name] = old = (programs.Count, 0, -1);
            text.Append(CultureInfo.InvariantCulture, $"N\t{old.Id}\t{LineFormatter.ToSingleLine(name)}\n");
        }

        return old;
    }

    // Lo que ha movido Windows entre la RAM y el disco, y lo que ha pedido cada programa. Lo que no sale es cero.
    private void WriteDisk(StringBuilder text, JournalSample sample)
    {
        var (pagedIn, pagedOut) = (Round(sample.PagedIn, Kilobyte), Round(sample.PagedOut, Kilobyte));
        if (pagedIn > 0 || pagedOut > 0)
        {
            Append(text, "X", pagedIn, pagedOut);
        }

        var line = new StringBuilder("W");
        foreach (var use in sample.Disk)
        {
            var rest = remains.GetValueOrDefault(use.Name);
            var (read, written) = (use.Read + rest.Read, use.Written + rest.Written);
            remains[use.Name] = (read % 1024, written % 1024);
            if (read >= 1024 || written >= 1024 || use.PageReads > 0)
            {
                line.Append(CultureInfo.InvariantCulture, $"\t{Find(text, use.Name).Id} {read / 1024} {written / 1024} {use.PageReads}");
            }
        }

        if (line.Length > 1)
        {
            text.Append(line).Append('\n');
        }
    }

    private void WriteNetwork(StringBuilder text, TrafficSlice? slice, DateTime time)
    {
        if (slice is null || slice.Programs.Count == 0)
        {
            return;
        }

        var line = new StringBuilder("U").Append(CultureInfo.InvariantCulture, $"\t{(long)Math.Max(1, (time - slice.Start).TotalMilliseconds)}");
        foreach (var use in slice.Programs)
        {
            var (received, sent) = (Round(use.Received, Kilobyte), Round(use.Sent, Kilobyte));
            if (received > 0 || sent > 0)
            {
                line.Append(CultureInfo.InvariantCulture, $"\t{Find(text, TrafficReport.ToStoredName(use.Name)).Id} {received} {sent}");
            }
        }

        text.Append(line).Append('\n');
    }

    private void WriteTemperatures(StringBuilder text, IReadOnlyList<Temperature> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var line = new StringBuilder("T");
        foreach (var item in items)
        {
            if (!sensors.TryGetValue(item.Name, out var id))
            {
                sensors[item.Name] = id = sensors.Count;
                text.Append(CultureInfo.InvariantCulture, $"D\t{id}\t{LineFormatter.ToSingleLine(item.Name)}\n");
            }

            line.Append(CultureInfo.InvariantCulture, $"\t{id} {(int)Math.Round(item.Value * 10)}");
        }

        text.Append(line).Append('\n');
    }

    private static long Round(double value, double unit) => (long)Math.Round(value / unit);

    private static void Append(StringBuilder text, string kind, params long[] values)
    {
        text.Append(kind);
        foreach (var value in values)
        {
            text.Append('\t').Append(value.ToString(CultureInfo.InvariantCulture));
        }

        text.Append('\n');
    }
}
