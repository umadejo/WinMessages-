using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using WinMessages.App;

namespace WinMessages.Core.Tests;

public sealed class IntegrityTests : IDisposable
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string Public = PublicOf(Key);

    private readonly string folder = Directory.CreateTempSubdirectory("WinMessages-prueba-").FullName;

    public IntegrityTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "idiomas"));
        Write("WinMessages.App.exe", "ventana");
        Write("winmessages.exe", "consola");
        Write("idiomas/en.json", "{}");
        Write(ReleaseList.FileName, Sign("WinMessages 3.35.0 64bits", "WinMessages.App.exe", "winmessages.exe", "idiomas/en.json"));
    }

    public void Dispose() => Directory.Delete(folder, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GoodCopy_IsGood(bool zipped)
    {
        var result = Check(zipped ? Zip() : folder);
        Assert.Equal(IntegrityVerdict.Good, result.Verdict);
        Assert.Equal(new Version(3, 35, 0), result.List!.Version);
        Assert.Equal("64bits", result.List.Edition);
        Assert.Equal(3, result.Files.Count);
        Assert.All(result.Files, file => Assert.Equal(FileState.Good, file.State));
        Assert.Empty(result.Extras);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedFile_IsFound(bool zipped)
    {
        Write("winmessages.exe", "consolb");
        var result = Check(zipped ? Zip() : folder);
        Assert.Equal(IntegrityVerdict.Changed, result.Verdict);
        Assert.Equal("winmessages.exe", Assert.Single(result.Files, file => file.State == FileState.Changed).Name);
        Assert.Contains("CAMBIADO", IntegrityReport.Text(result, null, false));
    }

    [Fact]
    public void ListOfAnotherAuthor_IsRejected()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(IntegrityVerdict.NotSigned, IntegrityChecker.Check(folder, default, PublicOf(other)).Verdict);
        Assert.Equal(IntegrityVerdict.NotSigned, IntegrityChecker.Check(folder).Verdict);
    }

    [Theory]
    [InlineData("3.35.0", "3.36.0")]
    [InlineData("64bits", "32bits")]
    [InlineData("winmessages.exe", "winmessagez.exe")]
    [InlineData("Signature: ", "Signature: AAAA")]
    [InlineData("Signature: ", "signature: ")]
    public void ChangedList_IsRejected(string old, string changed)
    {
        Write(ReleaseList.FileName, File.ReadAllText(Path.Combine(folder, ReleaseList.FileName)).Replace(old, changed));
        Assert.Equal(IntegrityVerdict.NotSigned, Check(folder).Verdict);
    }

    [Fact]
    public void TextAfterTheSignature_IsRejected()
    {
        File.AppendAllText(Path.Combine(folder, ReleaseList.FileName), new string('0', 64) + " *otro.exe\n");
        Assert.Equal(IntegrityVerdict.NotSigned, Check(folder).Verdict);
    }

    [Fact]
    public void WindowsLineEndings_AreAccepted()
    {
        Write(ReleaseList.FileName, File.ReadAllText(Path.Combine(folder, ReleaseList.FileName)).Replace("\n", "\r\n"));
        Assert.Equal(IntegrityVerdict.Good, Check(folder).Verdict);
    }

    [Theory]
    [InlineData("WinMessages 3.35.0 64bits", "../otro.exe")]
    [InlineData("WinMessages 3.35.0 64bits", "C:/otro.exe")]
    [InlineData("OtroPrograma 3.35.0 64bits", "winmessages.exe")]
    public void SignedListWithAnotherShape_IsRejected(string title, string name) =>
        Assert.Null(ReleaseList.Parse(Encoding.ASCII.GetBytes(SignText($"{title}\n{new string('0', 64)} *{name}\n")), Public));

    [Fact]
    public void MissingFilesAndList_AreTold()
    {
        File.Delete(Path.Combine(folder, "winmessages.exe"));
        Assert.Equal(IntegrityVerdict.Incomplete, Check(folder).Verdict);
        File.Delete(Path.Combine(folder, ReleaseList.FileName));
        Assert.Equal(IntegrityVerdict.NoList, Check(folder).Verdict);
        Assert.Equal(IntegrityVerdict.Unreadable, Check(Path.Combine(folder, "no-existe")).Verdict);
    }

    [Theory]
    [InlineData("bcrypt.dll", IntegrityVerdict.HasExtraCode)]
    [InlineData("BCRYPT.DLL", IntegrityVerdict.HasExtraCode)]
    [InlineData("informe.csv", IntegrityVerdict.Good)]
    [InlineData("idiomas/fr.json", IntegrityVerdict.Good)]
    public void FilesOfOthers_OnlyMatterIfTheyAreCode(string name, IntegrityVerdict expected)
    {
        Write(name, "x");
        foreach (var place in new[] { folder, Zip() })
        {
            var result = Check(place);
            Assert.Equal(expected, result.Verdict);
            Assert.Equal(name, Assert.Single(result.Extras).Name);
        }
    }

    [Fact]
    public void ZipWithBackslashes_IsUnderstoodAndRepeatedNamesAreNot()
    {
        // Compress-Archive de Windows PowerShell escribe las carpetas con \.
        Assert.Equal(IntegrityVerdict.Good, Check(Zip(name => name.Replace('/', '\\'))).Verdict);

        var path = Zip();
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(zip.CreateEntry("WINMESSAGES.exe").Open());
            writer.Write("otro");
        }

        Assert.Equal(IntegrityVerdict.Changed, Check(path).Verdict);
    }

    [Fact]
    public void DamagedZips_NeverCrashNorPass()
    {
        var path = Zip();
        var good = File.ReadAllBytes(path);
        var random = new Random(7);
        for (var round = 0; round < 400; round++)
        {
            var bytes = good.ToArray();
            for (var count = 0; count < 4; count++)
            {
                bytes[random.Next(bytes.Length)] ^= (byte)random.Next(1, 256);
            }

            File.WriteAllBytes(path, round % 4 == 0 ? bytes[..random.Next(bytes.Length)] : bytes);
            var result = Check(path);

            // Un cambio en la fecha o en los permisos de una entrada no toca el contenido.
            Assert.True(!result.IsGood || result.Files.All(file => file.State == FileState.Good));
            Assert.NotEmpty(IntegrityReport.Text(result, null, false));
        }

        File.WriteAllText(path, "esto no es un ZIP");
        Assert.Equal(IntegrityVerdict.Unreadable, Check(path).Verdict);
    }

    [Fact]
    public void Report_NeverUsesAnAddedLanguage()
    {
        // La traducción está en la carpeta que se comprueba.
        var added = new Language("fr", "Français", new(() => Languages.English.Texts.Value.ToDictionary(item => item.Key, item => "@@" + item.Value)), false);
        Write("bcrypt.dll", "x");
        Write("informe.csv", "x");
        var result = Check(folder);
        foreach (var verdict in Enum.GetValues<IntegrityVerdict>())
        {
            foreach (var isOwn in new[] { true, false })
            {
                var changed = result with { Verdict = verdict, Files = [.. Enum.GetValues<FileState>().Select(state => new CheckedFile("a.exe", state))] };
                var text = Languages.With(added, () => IntegrityReport.Title(changed) + IntegrityReport.Text(changed, new(9, 0, 0, 0), isOwn));
                Assert.DoesNotContain("@@", text);
            }
        }
    }

    [Fact]
    public void Report_TellsTheVersionIsOlderAndCleansNames()
    {
        var result = Check(folder) with { Extras = [new("ma\u001b[31mlo\u202e.dll", true)] };
        var text = IntegrityReport.Text(result, new(3, 36, 0, 0), false);
        Assert.Contains("más antigua", text);
        Assert.DoesNotContain('\u001b', text);
        Assert.DoesNotContain('\u202e', text);
        Assert.DoesNotContain("más antigua", IntegrityReport.Text(result, new(3, 35, 0, 0), false));
    }

    [Fact]
    public Task Panel_ShowsTheResultAndCanBeCancelled() => OneThread.RunAsync(async () =>
    {
        var panel = new IntegrityPanel((path, cancellation) => IntegrityChecker.Check(path, cancellation, Public));
        await panel.CheckAsync(folder);
        Assert.False(panel.IsWarning);
        Assert.Equal("Auténtico y sin cambios.", panel.Title);

        Write("winmessages.exe", "otro");
        await panel.CheckAsync(folder);
        Assert.True(panel.IsWarning);

        panel = new((_, cancellation) =>
        {
            cancellation.WaitHandle.WaitOne();
            cancellation.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        });
        var checking = panel.CheckAsync(folder);
        Assert.True(panel.IsBusy);
        panel.Cancel();
        await checking;
        Assert.Equal("Comprobación cancelada.", panel.Title);
        Assert.False(panel.IsBusy);
    });

    [Fact]
    public void Checker_CanBeCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => IntegrityChecker.Check(folder, cancellation.Token, Public));
    }

    private static string PublicOf(ECDsa key)
    {
        var point = key.ExportParameters(false).Q;
        return Convert.ToBase64String([.. point.X!, .. point.Y!]);
    }

    private static string SignText(string text) => $"{text}Signature: {Convert.ToBase64String(Key.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256))}\n";

    private static IntegrityResult Check(string path) => IntegrityChecker.Check(path, default, Public);

    private string Sign(string title, params string[] names) =>
        SignText(title + "\n" + string.Concat(names.Select(name => $"{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, name))))} *{name}\n")));

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(folder, name), text);

    // Dentro de una subcarpeta, que la comprobación de la carpeta no mira.
    private string Zip(Func<string, string>? rename = null)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "zip")).FullName, $"{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var name in Directory.GetFiles(folder).Select(file => Path.GetFileName(file)!).Concat(Directory.GetFiles(Path.Combine(folder, "idiomas")).Select(file => "idiomas/" + Path.GetFileName(file))))
        {
            zip.CreateEntryFromFile(Path.Combine(folder, name), rename?.Invoke(name) ?? name);
        }

        return path;
    }
}
