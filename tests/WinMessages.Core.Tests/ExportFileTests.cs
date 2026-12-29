using System.Text;

namespace WinMessages.Core.Tests;

/// <summary>Cada prueba usa una carpeta temporal propia, que se borra al terminar.</summary>
public sealed class ExportFileTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("winmessages-tests-").FullName;

    private string Target => Path.Combine(folder, "eventos.csv");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Write_CreatesFileWithBomAndNoLeftovers()
    {
        ExportFile.Write(Target, force: false, new UTF8Encoding(true), writer => writer.Write("ñ"));

        Assert.Equal([0xEF, 0xBB, 0xBF, 0xC3, 0xB1], File.ReadAllBytes(Target));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void Write_KeepsExistingFileWithoutForce()
    {
        File.WriteAllText(Target, "anterior");

        Assert.Throws<IOException>(() => ExportFile.Write(Target, force: false, Encoding.UTF8, _ => { }));

        Assert.Equal("anterior", File.ReadAllText(Target));
    }

    [Fact]
    public void Write_KeepsFileCreatedWhileWriting()
    {
        Assert.Throws<IOException>(() =>
            ExportFile.Write(Target, force: false, Encoding.UTF8, _ => File.WriteAllText(Target, "de otro")));

        Assert.Equal("de otro", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void Write_ReplacesFileWithForce()
    {
        File.WriteAllText(Target, "anterior");

        ExportFile.Write(Target, force: true, new UTF8Encoding(false), writer => writer.Write("nuevo"));

        Assert.Equal("nuevo", File.ReadAllText(Target));
    }

    [Fact]
    public void Write_KeepsPreviousFileWhenWritingFails()
    {
        File.WriteAllText(Target, "anterior");

        Assert.Throws<InvalidOperationException>(() => ExportFile.Write(Target, force: true, Encoding.UTF8, writer =>
        {
            writer.Write("a medias");
            throw new InvalidOperationException();
        }));

        Assert.Equal("anterior", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(folder));
    }

    // Solo CheckTarget, que nunca escribe: así un fallo de la prueba no toca el sistema.
    [Theory]
    [InlineData(@"%WINDIR%\eventos.csv")]
    [InlineData(@"%WINDIR%\System32\winevt\Logs\System.evtx")]
    [InlineData(@"%WINDIR%\Temp\..\eventos.csv")]
    [InlineData(@"\\?\%WINDIR%\eventos.csv")]
    [InlineData(@"copia.EVTX")]
    [InlineData(@"copia.evtx.")]
    [InlineData(@"eventos.csv:oculto")]
    [InlineData(@"con?raro.csv")]
    [InlineData(@"NoExisteEstaCarpeta\eventos.csv")]
    public void CheckTarget_RejectsUnsafePathsEvenWithForce(string path)
    {
        Assert.Throws<IOException>(() =>
            ExportFile.CheckTarget(Environment.ExpandEnvironmentVariables(path), force: true));
    }

    [Theory]
    [InlineData(@"C:\Windows", false, false)]
    [InlineData(@"c:\WINDOWS\System32\winevt", false, false)]
    [InlineData(@"C:\Windows2", true, true)]
    [InlineData(@"C:\", true, true)]
    [InlineData(@"\\localhost\c$\Windows", true, false)]
    [InlineData(@"\\servidor\datos", true, false)]
    public void CheckFolder_ProtectsWindows(string folder, bool allowedAsUser, bool allowedAsAdministrator)
    {
        foreach (var (isAdministrator, allowed) in new[] { (false, allowedAsUser), (true, allowedAsAdministrator) })
        {
            var error = Record.Exception(() => ExportFile.CheckFolder(folder, @"C:\Windows", isAdministrator));
            Assert.Equal(allowed, error is null);
        }
    }

    [Fact]
    public void CheckTarget_RejectsFolder()
    {
        Assert.Throws<IOException>(() => ExportFile.CheckTarget(folder, force: true));
    }

    [Fact]
    public void Write_ExplainsFileOpenInAnotherProgram()
    {
        File.WriteAllText(Target, "anterior");
        using (File.Open(Target, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Assert.ThrowsAny<Exception>(() => ExportFile.Write(Target, force: true, Encoding.UTF8, _ => { }));

            Assert.Contains("abierto en otro programa", ExportFile.Describe(error));
        }

        Assert.Equal("anterior", File.ReadAllText(Target));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void Describe_ExplainsFullDisk()
    {
        Assert.Contains("espacio", ExportFile.Describe(new IOException("x", unchecked((int)0x80070070))));
        Assert.Equal("propio", ExportFile.Describe(new IOException("propio")));
    }
}
