using System.Text;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public class DumpTests
{
    private const ulong ProgramStart = 0x7FF600000000;
    private const ulong LibraryStart = 0x7FFB00000000;
    private const ulong StackStart = 0x10000000;

    [Fact]
    public void Program_ReadsErrorModulesAndStack()
    {
        var info = Parse(ProgramDump());

        Assert.Equal((DumpKind.Program, 0xC0000005u, 4321, 8, "x64", "10.0.26100"), (info.Kind, info.Code, info.ProcessId, info.Processors, info.Architecture, info.Windows));
        Assert.Equal([@"C:\Ejemplo\programa.exe", @"C:\Windows\System32\ntdll.dll", @"C:\Ejemplo\extra.dll"], info.Modules.Select(module => module.Path));
        Assert.Equal("1.2.3.4", info.Modules[0].Version);
        Assert.Equal([0ul, 0x10ul], info.Parameters);

        // Primero el del fallo; lo que hay por encima de la cima de la pila ya no cuenta.
        Assert.Equal(["ntdll.dll", "programa.exe"], info.Stack.Select(module => module.Name));
    }

    [Fact]
    public void Program_ReadsTheStackOfFullDumps() =>
        Assert.Equal(["ntdll.dll", "programa.exe"], Parse(ProgramDump(isFull: true)).Stack.Select(module => module.Name));

    [Fact]
    public void Program_WithoutErrorIsNotAFailure()
    {
        var row = DumpReport.Describe(File(Parse(ProgramDump(code: 0))));
        Assert.Equal("Sin error", row.Error);
        Assert.Contains("no guarda ningún error", row.Detail);
    }

    [Fact]
    public void System_ReadsCodeDriversAndStack()
    {
        var info = Parse(SystemDump(0xD1));

        Assert.Equal((DumpKind.System, 0xD1u, 16, "x64"), (info.Kind, info.Code, info.Processors, info.Architecture));
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0), info.Time);
        Assert.Equal(TimeSpan.FromHours(30), info.Uptime);
        Assert.Equal(["ntoskrnl.exe", "ejemplo.sys"], info.Modules.Select(module => module.Name));
        Assert.Equal(["ntoskrnl.exe", "ejemplo.sys"], info.Stack.Select(module => module.Name));

        var row = DumpReport.Describe(File(info));
        Assert.Equal(("Pantallazo azul", "0xD1 (DRIVER_IRQL_NOT_LESS_OR_EQUAL)", "ejemplo.sys"), (row.Kind, row.Error, row.Module));
        Assert.Contains("No reconocidos como parte de Windows: ejemplo.sys", row.Detail);
        Assert.Contains("no demuestra que sean la causa", row.Detail);
        Assert.Contains("Llevaba encendido: 1 d 6 h", row.Detail);
    }

    [Fact]
    public void Report_ExplainsProgramErrors()
    {
        var row = DumpReport.Describe(File(Parse(ProgramDump())));
        Assert.Equal(("Programa", "programa.exe", "ntdll.dll"), (row.Kind, row.What, row.Module));
        Assert.Contains("Intentaba leer la dirección 0x10, casi cero", row.Detail);
        Assert.Contains("no quien lo causa", row.Detail);
        Assert.Contains(@"C:\Ejemplo\extra.dll", row.Modules);
    }

    [Fact]
    public void Report_DoesNotInventUnknownCodes()
    {
        Assert.Contains("no tiene explicación", DumpReport.Describe(File(Parse(ProgramDump(code: 0xC000041D)))).Detail);
        var row = DumpReport.Describe(File(Parse(SystemDump(0x141))));
        Assert.Equal(("0x141", ""), (row.Error, row.Module));
        Assert.Equal("Aviso del sistema", DumpReport.Describe(File(Parse(SystemDump(0x117)))).Kind);
    }

    [Fact]
    public void Codes_AreCompleteAndOnlySuggestLooking() => Assert.All(DumpCodes.All, item =>
    {
        Assert.EndsWith(".", item.Value.Meaning);
        Assert.EndsWith(".", item.Value.Check);
        Assert.True(WebSearch.IsSafe(new Uri(item.Value.Source)));
        Assert.InRange(item.Value.AddressParameter, 0, 4);
        Assert.DoesNotMatch("(?i)regedit|HKLM|desinstala|desactiva|chkdsk|sfc /|borra ", item.Value.Meaning + item.Value.Check);
    });

    [Theory]
    [InlineData("")]
    [InlineData("MDMP")]
    [InlineData("MDMP....")]
    [InlineData("PAGEDU64")]
    [InlineData("PAGEDUMP")]
    [InlineData("esto no es un volcado")]
    public void Parser_RejectsOtherFiles(string text) =>
        Assert.Throws<InvalidDataException>(() => Parse(Encoding.ASCII.GetBytes(text)));

    [Fact]
    public void Parser_SurvivesDamagedFiles()
    {
        // Un volcado puede venir de otro equipo: ningún valor debe colgar el programa ni sacarlo del fichero.
        var random = new Random(11);
        byte[][] originals = [ProgramDump(), ProgramDump(isFull: true), SystemDump(0xD1)];
        byte[][] extremes = [[0xFF, 0xFF, 0xFF, 0xFF], [0, 0, 0, 0x80], [0xFF, 0xFF, 0xFF, 0x7F], [0, 0, 0, 0]];
        for (var round = 0; round < 6000; round++)
        {
            var data = originals[round % originals.Length].ToArray();
            for (var change = random.Next(1, 6); change > 0; change--)
            {
                extremes[random.Next(extremes.Length)].CopyTo(data, random.Next(data.Length / 4) * 4);
            }

            if (round % 5 == 0)
            {
                data = data[..random.Next(data.Length)];
            }

            try
            {
                var row = DumpReport.Describe(File(Parse(data)));
                Assert.NotEmpty(row.Detail);
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    [Fact]
    public void Report_CleansUntrustedText()
    {
        Assert.DoesNotContain('\u001b', DumpReport.Describe(File(Parse(ProgramDump(name: "C:\\a\u001b[31m\nb.exe")))).Detail);
        Assert.DoesNotContain('\u001b', DumpReport.Describe(new(@"C:\x.dmp", DateTime.Now, 1, null, "a\u001bb")).Detail);
    }

    [Fact]
    public void Reader_FindsDumpsAndSaysWhichCannotBeUnderstood()
    {
        var folder = Directory.CreateTempSubdirectory("WinMessagesTests-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "sub"));
            System.IO.File.WriteAllBytes(Path.Combine(folder, "bueno.dmp"), ProgramDump());
            System.IO.File.WriteAllBytes(Path.Combine(folder, "sub", "azul.DMP"), SystemDump(0x50));
            System.IO.File.WriteAllText(Path.Combine(folder, "malo.mdmp"), "nada");
            System.IO.File.WriteAllText(Path.Combine(folder, "otro.txt"), "nada");
            System.IO.File.WriteAllBytes(Path.Combine(folder, "suelto.dmp"), SystemDump(0x50));

            var all = new DumpReader([folder, folder, Path.Combine(folder, "no existe")]).Read();
            Assert.Equal(["azul.DMP", "bueno.dmp", "malo.mdmp", "suelto.dmp"], all.Files.Select(file => Path.GetFileName(file.Path)).Order(StringComparer.Ordinal));
            Assert.Empty(all.Blocked);
            Assert.Equal("malo.mdmp", Path.GetFileName(Assert.Single(all.Files, file => file.Info is null).Path));

            var one = new DumpReader([Path.Combine(folder, "suelto.dmp"), Path.Combine(folder, "falta.dmp")]).Read();
            Assert.Equal(0x50u, Assert.Single(one.Files).Info?.Code);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Panel_KeepsSelectionAndOffersPermissionOnlyWhenItHelps()
    {
        var reader = new FakeReader();
        var panel = new DumpPanel(reader, isElevated: false);
        await panel.OpenAsync();
        Assert.Equal(2, panel.Rows.Count);
        Assert.True(panel.CanElevate);
        Assert.Contains("Un volcado no se puede leer", panel.Notice);
        Assert.False(new DumpPanel(reader, isElevated: true).CanElevate);

        panel.SelectedRow = panel.Rows.Single(row => row.FileName == "a.dmp");
        await panel.RefreshAsync();
        Assert.Equal("a.dmp", panel.SelectedRow?.FileName);

        // Uno abierto a mano sigue en la lista al actualizar, y no se repite.
        await panel.OpenFileAsync(@"D:\otra\c.dmp");
        await panel.OpenFileAsync(@"D:\otra\c.dmp");
        await panel.RefreshAsync();
        Assert.Equal(3, panel.Rows.Count);
        Assert.Equal("c.dmp", panel.SelectedRow?.FileName);
        Assert.Contains("programa.exe", panel.Detail);

        reader.Fails = true;
        await panel.OpenFileAsync(@"D:\otra\d.dmp");
        Assert.Contains("d.dmp", panel.Notice);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Reader_ReadsThisComputer()
    {
        var snapshot = new DumpReader().Read();
        Assert.All(snapshot.Files, file => Assert.True(file.Info is not null || file.Problem.Length > 0));
        Assert.All(DumpReport.Create(snapshot), row => Assert.NotEmpty(row.Detail));
    }

    private static DumpInfo Parse(byte[] data) => DumpParser.Parse(new MemoryStream(data));

    private static DumpFile File(DumpInfo info) => new(@"C:\Ejemplo\a.dmp", new DateTime(2026, 12, 1), 1000, info);

    private static byte[] ProgramDump(uint code = 0xC0000005, bool isFull = false, string name = @"C:\Ejemplo\programa.exe")
    {
        const int Modules = 0x200, Error = 0x500, System = 0x600, Misc = 0x640, Threads = 0x680, Context = 0x700, Stack = 0xC00, Memory = 0xD00, Names = 0xE00;
        var dump = new Builder(0x1200);
        dump.Text(0, "MDMP").U32(8, 6).U32(12, 0x20).U32(20, 1_796_000_000);
        dump.Directory(0, 4, 400, Modules).Directory(1, 6, 168, Error).Directory(2, 7, 56, System).Directory(3, 15, 24, Misc).Directory(4, 3, 52, Threads).Directory(5, 9, 32, Memory);

        dump.U32(Modules, 3);
        var next = Names;
        foreach (var (path, start, index) in new[] { (name, ProgramStart, 0), (@"C:\Windows\System32\ntdll.dll", LibraryStart, 1), (@"C:\Ejemplo\extra.dll", LibraryStart + 0x1000000, 2) })
        {
            var row = Modules + 4 + (index * 108);
            dump.U64(row, start).U32(row + 8, 0x10000).U32(row + 20, (uint)next).U32(row + 24, 0xFEEF04BD).U32(row + 32, 0x10002).U32(row + 36, 0x30004);
            dump.U32(next, (uint)path.Length * 2).Bytes(next + 4, Encoding.Unicode.GetBytes(path));
            next += 0x100;
        }

        dump.U32(Error, 77).U32(Error + 8, code).U64(Error + 24, LibraryStart + 0x500).U32(Error + 32, 2).U64(Error + 40, 0).U64(Error + 48, 0x10).U32(Error + 160, 1232).U32(Error + 164, Context);
        dump.U32(System, 9 | (6 << 16)).U32(System + 4, 0).U32(System + 8, 10).U32(System + 12, 0).U32(System + 16, 26100);
        dump.Bytes(System + 6, [8, 1]);
        dump.U32(Misc, 24).U32(Misc + 4, 1).U32(Misc + 8, 4321);
        dump.U32(Threads, 1).U32(Threads + 4, 77).U64(Threads + 28, StackStart).U32(Threads + 36, 0x40).U32(Threads + 40, isFull ? 0u : Stack);
        dump.U64(Context + 0x98, StackStart + 0x10);

        // La primera dirección queda por encima de la cima de la pila.
        dump.U64(Stack, LibraryStart + 0x1000000 + 5).U64(Stack + 0x10, 1234).U64(Stack + 0x18, ProgramStart + 0x99).U64(Stack + 0x20, LibraryStart + 0x700);
        dump.U64(Memory, 1).U64(Memory + 8, Stack).U64(Memory + 16, StackStart).U64(Memory + 24, 0x40);
        return dump.Data;
    }

    private static byte[] SystemDump(uint code)
    {
        const ulong Kernel = 0xFFFFF80000000000, Driver = 0xFFFFF80010000000;
        const int Stack = 0x2100, Drivers = 0x2200, Names = 0x2400;
        var dump = new Builder(0x2600);
        dump.Text(0, "PAGEDU64").U32(0xC, 26100).U32(0x30, 0x8664).U32(0x34, 16).U32(0x38, code).U64(0x40, 1).U64(0x48, 2).U64(0x50, 0).U64(0x58, Driver + 0x123);
        dump.U32(0xF98, 4).U64(0xFA8, (ulong)new DateTime(2026, 12, 1, 10, 0, 0).ToFileTime()).U64(0x1030, (ulong)TimeSpan.FromHours(30).Ticks);
        dump.U32(0x2028, Stack).U32(0x202C, 0x20).U32(0x2030, Drivers).U32(0x2034, 2);
        dump.U64(Stack, Kernel + 0x10).U64(Stack + 8, 5).U64(Stack + 0x10, Driver + 0x20);
        foreach (var (name, start, index) in new[] { ("ntoskrnl.exe", Kernel, 0), ("ejemplo.sys", Driver, 1) })
        {
            var row = Drivers + (index * 0x90);
            var text = Names + (index * 0x40);
            dump.U32(row, (uint)text).U64(row + 0x38, start).U32(row + 0x48, 0x100000).U32(text, (uint)name.Length).Bytes(text + 4, Encoding.Unicode.GetBytes(name));
        }

        return dump.Data;
    }

    private sealed class Builder(int size)
    {
        public byte[] Data { get; } = new byte[size];

        public Builder Bytes(int offset, byte[] value)
        {
            value.CopyTo(Data, offset);
            return this;
        }

        public Builder Text(int offset, string value) => Bytes(offset, Encoding.ASCII.GetBytes(value));

        public Builder U32(int offset, uint value) => Bytes(offset, BitConverter.GetBytes(value));

        public Builder U64(int offset, ulong value) => Bytes(offset, BitConverter.GetBytes(value));

        public Builder Directory(int index, uint type, uint length, uint offset) => U32(0x20 + (index * 12), type).U32(0x24 + (index * 12), length).U32(0x28 + (index * 12), offset);
    }

    private sealed class FakeReader : IDumpReader
    {
        public bool Fails { get; set; }

        public DumpSnapshot Read() => new(DateTime.Now, [File(Parse(ProgramDump())), new(@"C:\Ejemplo\b.dmp", DateTime.Now, 5, null, "Sin permiso para leerlo.", IsDenied: true)], []);

        public DumpFile Open(string path) => Fails ? throw new FileNotFoundException("no está") : new(path, DateTime.Now, 5, Parse(ProgramDump()));
    }
}
