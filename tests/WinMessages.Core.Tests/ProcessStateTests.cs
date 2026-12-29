using System.Buffers.Binary;
using System.Diagnostics;
using WinMessages.App;
using WinMessages.Core;

namespace WinMessages.Core.Tests;

public class ProcessStateTests
{
    private const string Browser = @"\Device\HarddiskVolume3\Example\navegador.exe";
    private static readonly long Noon = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();

    private static EndedProcess Ended(int id, string path = Browser, int code = 0, int minutes = 0) => new(id, path, Noon + minutes * TimeSpan.TicksPerMinute, code);

    private static ProcessStateSnapshot Take(IReadOnlyList<EndedProcess> ended, IReadOnlyList<ProcessHolder>? holders = null, int hidden = 0, params StuckProcess[] stuck) =>
        new(new(2026, 12, 28, 13, 0, 0), 300, ended, hidden, holders, stuck);

    [Fact]
    public void Ended_AreGroupedByProgram()
    {
        var report = ProcessStateReport.Create(Take([Ended(4, minutes: 5), Ended(8, Browser.ToUpperInvariant()), Ended(12, @"\Device\HarddiskVolume3\Example\copias.exe", 3)], []));

        Assert.Equal([("navegador.exe", 2, "0"), ("copias.exe", 1, "3")], report.Ended.Select(row => (row.Program, row.Count, row.ExitCode)));
        var local = DateTime.FromFileTimeUtc(Noon).ToLocalTime();
        Assert.Equal(($"{local:yyyy-MM-dd HH:mm}", $"{local.AddMinutes(5):yyyy-MM-dd HH:mm}"), (report.Ended[0].Since, report.Ended[0].Last));
        Assert.StartsWith(@"\Example\navegador.exe" + "\n", report.Ended[0].Detail);
        Assert.False(report.IsWarning);
        Assert.Contains("3 procesos ya terminados", report.Summary);
    }

    [Fact]
    public void Holder_IsNamedOnce_AndUnknownIsSaid()
    {
        var report = ProcessStateReport.Create(Take(
            [Ended(4), Ended(8), Ended(12, @"\Device\HarddiskVolume3\Example\copias.exe")],
            [new(100, "editor", 4), new(100, "editor", 8), new(100, "editor", 4)]));

        Assert.Equal(["editor", "no se puede saber"], report.Ended.Select(row => row.Holder));
        Assert.Contains("editor (PID 100, 2 de ellos)", report.Ended[0].Detail);
        Assert.Contains("ninguno de los programas que se pueden mirar", report.Ended[1].Detail);
        Assert.Contains("no se mira", ProcessStateReport.Create(Take([Ended(4)])).Ended[0].Detail);
    }

    [Fact]
    public void Many_IsAWarning()
    {
        var report = ProcessStateReport.Create(Take([.. Enumerable.Range(1, ProcessStateReport.Many).Select(index => Ended(index * 4, code: index % 2))], []));

        Assert.True(report.IsWarning);
        Assert.Equal((true, "varios"), (report.Ended[0].IsMany, report.Ended[0].ExitCode));
        Assert.Contains("navegador.exe", report.Summary);
        Assert.DoesNotContain("cantidad normal", report.Summary);
    }

    [Fact]
    public void Hidden_HaveTheirOwnRow()
    {
        var report = ProcessStateReport.Create(Take([Ended(4)], [], hidden: 17));

        Assert.Equal((17, ""), (report.Ended[^1].Count, report.Ended[^1].Path));
        Assert.Contains("18 procesos", report.Summary);
    }

    [Fact]
    public void Nothing_IsSaid()
    {
        var report = ProcessStateReport.Create(Take([], []));

        Assert.Equal("Ningún proceso terminado sigue ahí. Ningún programa parece atascado.", report.Summary);
        Assert.Empty(report.Ended);
    }

    [Fact]
    public void Suspended_IsNormalOnlyInStoreApps()
    {
        var report = ProcessStateReport.Create(Take([], [], 0,
            new(8, "tienda", @"\Device\HarddiskVolume3\Program Files\WindowsApps\Ejemplo\tienda.exe", StuckKind.Suspended),
            new(12, "editor", @"\Device\HarddiskVolume3\Example\editor.exe", StuckKind.Suspended),
            new(16, "juego", "", StuckKind.NotResponding)));

        Assert.Equal([("juego", true), ("editor", true), ("tienda", false)], report.Stuck.Select(row => (row.Program, row.IsWarning)));
        Assert.True(report.IsWarning);
        Assert.Contains("2 programas parecen atascados", report.Summary);
    }

    [Fact]
    public void Names_AreUntrustedText()
    {
        var report = ProcessStateReport.Create(Take([Ended(4, "\\Device\\HarddiskVolume3\\malo\u001b[31m\n.exe"), Ended(8, "")], [new(9, "x\r\ny", 4)], 0, new StuckProcess(12, "a\nb", "", StuckKind.Closing)));

        Assert.All(report.Ended.SelectMany(row => new[] { row.Program, row.Holder }).Append(report.Stuck[0].Program), text => Assert.DoesNotMatch(@"[\u0000-\u001f]", text));
        Assert.Contains(report.Ended, row => row.Program == "(sin nombre)");
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(259, "259")]
    [InlineData(-1, "0xFFFFFFFF")]
    [InlineData(unchecked((int)0xC0000005), "0xC0000005")]
    public void ExitCode_IsWrittenAsItIsSearched(int code, string expected) => Assert.Equal(expected, ProcessStateReport.ExitText(code));

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void References_FindsProcessesAndThreads(int pointerSize)
    {
        var data = References(pointerSize, (50, 0x10, 7), (50, 0x14, 8), (60, 0x20, 7), (60, 0x24, 31), (64, 0x28, 8));

        Assert.Equal(
            [new(50, 0x10, ReferenceKind.Process), new(50, 0x14, ReferenceKind.Thread), new(60, 0x20, ReferenceKind.Process), new(64, 0x28, ReferenceKind.Thread)],
            ReferenceList.Find(data, 50, 0x10, 0x14, pointerSize));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void References_RejectsWhatDoesNotFit(int pointerSize)
    {
        var data = References(pointerSize, (50, 0x10, 7), (50, 0x14, 8), (60, 0x20, 7));

        // Cortada, sin las propias, con los dos tipos iguales, con una cuenta imposible y vacía.
        Assert.Throws<InvalidDataException>(() => ReferenceList.Find(data.AsSpan(0, data.Length - 1), 50, 0x10, 0x14, pointerSize));
        Assert.Throws<InvalidDataException>(() => ReferenceList.Find(data, 51, 0x10, 0x14, pointerSize));
        Assert.Throws<InvalidDataException>(() => ReferenceList.Find(References(pointerSize, (50, 0x10, 7), (50, 0x14, 7)), 50, 0x10, 0x14, pointerSize));
        data.AsSpan(0, pointerSize).Fill(0xFF);
        Assert.Throws<InvalidDataException>(() => ReferenceList.Find(data, 50, 0x10, 0x14, pointerSize));
        Assert.Throws<InvalidDataException>(() => ReferenceList.Find([], 50, 0x10, 0x14, pointerSize));
    }

    [Fact]
    public async Task Panel_KeepsTheChosenRow()
    {
        var reader = new FakeReader(Take([Ended(4), Ended(8, @"\Device\HarddiskVolume3\Example\copias.exe")], [], 0, new StuckProcess(12, "editor", "", StuckKind.NotResponding)));
        var panel = new ProcessPanel(reader);
        await panel.OpenAsync();
        Assert.Equal((2, 1), (panel.Ended.Count, panel.Stuck.Count));

        panel.SelectedEnded = panel.Ended.First(row => row.Program == "navegador.exe");
        Assert.Contains("navegador.exe", panel.Detail);
        reader.Next = Take([Ended(4), Ended(16)], [], 0, new StuckProcess(12, "editor", "", StuckKind.NotResponding));
        await panel.RefreshAsync();
        Assert.Equal(2, panel.SelectedEnded!.Count);

        panel.SelectedStuck = panel.Stuck[0];
        Assert.Null(panel.SelectedEnded);
        Assert.Contains("PID 12", panel.Detail);
        Assert.Contains("editor\t12\tNo responde", panel.Text);

        reader.Next = Take([], []);
        await panel.RefreshAsync();
        Assert.Null(panel.SelectedStuck);
        Assert.NotEmpty(panel.EmptyEnded);
        Assert.NotEmpty(panel.EmptyStuck);
    }

    /// <summary>Un proceso propio que termina mientras esta prueba lo retiene.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_FindsAProcessThatThisOneHolds()
    {
        using var child = Process.Start(new ProcessStartInfo("whoami.exe", "/?") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        child.StandardOutput.ReadToEnd();
        child.WaitForExit();

        var take = new ProcessStateReader().Read();

        var found = Assert.Single(take.Ended, process => process.Id == child.Id);
        Assert.EndsWith(@"\whoami.exe", found.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((child.ExitCode, child.ExitTime.ToFileTimeUtc()), (found.ExitCode, found.End));
        Assert.True(take.Running > 10);
        if (!Environment.IsPrivilegedProcess)
        {
            Assert.Contains(take.Holders!, holder => holder.Id == Environment.ProcessId && holder.EndedId == child.Id);
        }
    }

    private static byte[] References(int pointerSize, params (int Owner, long Handle, ushort Type)[] items)
    {
        var size = pointerSize == 8 ? 40 : 28;
        var data = new byte[2 * pointerSize + items.Length * size];
        void Write(int at, long value)
        {
            if (pointerSize == 8)
            {
                BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(at), value);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), (uint)value);
            }
        }

        Write(0, items.Length);
        for (var index = 0; index < items.Length; index++)
        {
            var at = 2 * pointerSize + index * size;
            Write(at + pointerSize, items[index].Owner);
            Write(at + 2 * pointerSize, items[index].Handle);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at + 3 * pointerSize + 6), items[index].Type);
        }

        return data;
    }

    private sealed class FakeReader(ProcessStateSnapshot first) : IProcessStateReader
    {
        public ProcessStateSnapshot Next { get; set; } = first;

        public ProcessStateSnapshot Read() => Next;
    }
}
