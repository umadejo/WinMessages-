using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static WinMessages.Core.Texts;

namespace WinMessages.Core.Tests;

public sealed partial class LanguageTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("WinMessages-idiomas-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void EveryText_IsInEnglish()
    {
        var keys = FindKeys();
        Assert.True(keys.Count > 800, "Se han encontrado muy pocos textos: revisa TextScanner.");
        Assert.Empty(keys.Except(Languages.English.Texts.Value.Keys));
    }

    [Fact]
    public void English_HasNoLeftovers() => Assert.Empty(Languages.English.Texts.Value.Keys.Except(FindKeys()));

    [Fact]
    public void English_KeepsEverySlot()
    {
        using var stream = typeof(Languages).Assembly.GetManifestResourceStream("WinMessages.Core.en.json")!;
        using var document = JsonDocument.Parse(stream);
        var texts = document.RootElement.GetProperty("texts").EnumerateObject().ToList();
        Assert.Empty(texts.Where(item => !LanguageFiles.Fits(item.Name, item.Value.GetString()!)).Select(item => item.Name));

        // Los espacios de los lados separan un trozo del siguiente.
        Assert.Empty(texts.Where(item => Sides(item.Name) != Sides(item.Value.GetString()!)).Select(item => item.Name));
    }

    // Un texto con tildes fuera de Tr se quedaría en español.
    [Fact]
    public void Code_HasNoSpanishOutsideTr()
    {
        string[] fixedTexts = ["\"Español\"", "Esa regla no es de WinMessages."];
        var offenders = SourceFiles("WinMessages.Core", "WinMessages.Cli", "WinMessages.App")
            .Where(path => Path.GetFileName(path) != "PipeEncoding.cs")
            .SelectMany(path => Literal().Matches(NoComments().Replace(TextScanner.Remove(File.ReadAllText(path)), "")).Select(match => $"{Path.GetFileName(path)}: {match.Value}"))
            .Where(text => !fixedTexts.Any(text.Contains));
        Assert.Empty(offenders);
    }

    [Fact]
    public void Window_HasNoFixedTexts()
    {
        // Siglas, nombres y valores que no se traducen.
        string[] fixedTexts = ["CRIT", "ERROR", "WARN", "DEBUG", "_Security", "C_BS", "DIS_M", "_Wifi", "_ID", "ID", "XML", "PID", "IP", "MAC", "Router", "Esc", "F5", "Idioma / Language"];
        var code = NoXamlComments().Replace(File.ReadAllText(WindowFile), "");
        Assert.Empty(WindowText().Matches(code).Select(match => match.Groups[1].Value).Where(text => text.Any(char.IsLetter) && !text.StartsWith("&#", StringComparison.Ordinal)).Except(fixedTexts));
        Assert.Empty(Literal().Matches(TextScanner.Extension().Replace(code, "")).Select(match => match.Value));
        Assert.DoesNotMatch(">[^<>]*[A-Za-z][^<>]*<", code);
    }

    [Theory]
    [InlineData("Tr(\"Uno\\n\" + \"dos\")", "Uno\ndos")]
    [InlineData("Tr($\"{a} de {(b ? \"x}\" : $\"{c}\")}\")", "{0} de {1}")]
    [InlineData("Tr($\"Llaves {{no}} y {a:0.0}\")", "Llaves {no} y {0}")]
    public void Scanner_FindsTheKey(string code, string key) => Assert.Equal(key, Assert.Single(TextScanner.Read(code)));

    [Theory]
    [InlineData("Tr(name)")]
    [InlineData("Tr(\"uno\" + $\"{dos}\")")]
    public void Scanner_RejectsUnknownKeys(string code) => Assert.Throws<FormatException>(() => TextScanner.Read(code).ToList());

    [Fact]
    public void Tr_MatchesTheScannedKey()
    {
        var count = 3;
        Assert.Equal("3 archivos", Languages.With(Languages.Spanish, () => Tr($"{count} archivos")));
        Assert.Equal("3 files", Languages.With(Languages.English, () => Tr($"{count} archivos")));
        Assert.Equal("Sin traducir", Languages.With(Languages.English, () => Tr("Sin traducir")));
    }

    [Fact]
    public void Data_IsNotTranslatedNorFilledAgain()
    {
        var text = "{1} {0}";
        Assert.Equal("Code {1} {0}", Languages.With(Languages.English, () => Tr($"Código {text}")));
    }

    [Fact]
    public void Numbers_FollowTheLanguage()
    {
        Assert.Equal("2,5 GB", Languages.With(Languages.Spanish, () => ResourceReport.Size(2.5 * (1L << 30))));
        Assert.Equal("2.5 GB", Languages.With(Languages.English, () => ResourceReport.Size(2.5 * (1L << 30))));
        Assert.Equal("12,345 files", Languages.With(Languages.English, () => DiskReport.Count(12345)));
    }

    [Fact]
    public void Tables_ChangeWithTheLanguage()
    {
        var entry = new EventEntry(new DateTime(2026, 12, 27, 10, 15, 2, DateTimeKind.Local), "System", 1, "EQUIPO", "Microsoft-Windows-Kernel-Power", 41, 1, null);
        string Title() => EventExplanations.Find(entry)!.Meaning;

        Assert.StartsWith("El equipo", Languages.With(Languages.Spanish, Title), StringComparison.Ordinal);
        Assert.StartsWith("The computer", Languages.With(Languages.English, Title), StringComparison.Ordinal);
        Assert.StartsWith("El equipo", Languages.With(Languages.Spanish, Title), StringComparison.Ordinal);
        Assert.StartsWith("Dec 27 10:15:02", Languages.With(Languages.English, () => LineFormatter.Format(entry)), StringComparison.Ordinal);
        Assert.StartsWith("Date;Computer;Channel", Languages.With(Languages.English, () => CsvFormatter.Header(';')), StringComparison.Ordinal);
    }

    [Fact]
    public void AccessDenied_IsRecognizedInAnyLanguage() => Assert.True(Languages.With(
        Languages.English, () => ChannelFailure.From("Security", new UnauthorizedAccessException()).IsAccessDenied));

    [Fact]
    public void AddedLanguage_FallsBackToEnglish()
    {
        Write("fr", """{ "language": "Français", "texts": { "Código {0}": "Le code {0}", "Sin error": "Pas {0} d'erreur" } }""");
        var french = Assert.Single(LanguageFiles.Read(folder).Languages);

        Assert.Equal("Français", french.Name);
        Assert.False(french.IsOfficial);
        Assert.Equal("Le code 5", Languages.With(french, () => Tr($"Código {5}")));

        // Uno estropeado y otro que falta.
        Assert.Equal("No error", Languages.With(french, () => Tr("Sin error")));
        Assert.Equal("Disk", Languages.With(french, () => Tr("Disco")));
    }

    [Fact]
    public void AddedLanguage_IsNotUsedToConfirm()
    {
        Write("fr", """{ "language": "Français", "texts": { "Disco": "Disque" } }""");
        var french = Assert.Single(LanguageFiles.Read(folder).Languages);
        Assert.Equal("Disque", Languages.With(french, () => Tr("Disco")));
        Assert.Equal("Disk", Languages.With(french, () => Languages.Official(() => Tr("Disco"))));
        Assert.Equal("Disco", Languages.With(Languages.Spanish, () => Languages.Official(() => Tr("Disco"))));
    }

    [Theory]
    [InlineData("fr", "{ \"texts\": ")]
    [InlineData("fr", "[]")]
    [InlineData("fr", "{ \"texts\": 3 }")]
    [InlineData("..fr", "{ \"texts\": {} }")]
    [InlineData("frances", "{ \"texts\": {} }")]
    [InlineData("xx-QQ", "{ \"texts\": {} }")]
    [InlineData("ar", "{ \"texts\": {} }")]
    public void BadFile_IsIgnoredWithNotice(string name, string content)
    {
        Write(name, content);
        Write("pt-BR", """{ "language": "Português", "texts": {} }""");
        var (languages, problems) = LanguageFiles.Read(folder);
        Assert.Equal("pt-BR", Assert.Single(languages).Code);
        Assert.Contains(name + ".json", Assert.Single(problems)(), StringComparison.Ordinal);
    }

    [Fact]
    public void HugeFile_IsIgnored()
    {
        Write("fr", new string(' ', 2_000_001) + "{ \"texts\": {} }");
        var (languages, problems) = LanguageFiles.Read(folder);
        Assert.Empty(languages);
        Assert.Single(problems);
    }

    [Fact]
    public void Template_AndMissingFolder_AreNotAProblem()
    {
        Write("en", "{ \"language\": \"Otro\", \"texts\": {} }");
        foreach (var path in new[] { folder, Path.Combine(folder, "no-existe") })
        {
            var (languages, problems) = LanguageFiles.Read(path);
            Assert.Empty(languages);
            Assert.Empty(problems);
        }
    }

    [Theory]
    [InlineData("Uno {0}", "One {0}", true)]
    [InlineData("Uno {0} {1}", "{1} one {0}", true)]
    [InlineData("Uno {0}", "One", false)]
    [InlineData("Uno {0}", "One {0} {0}", false)]
    [InlineData("Uno", "", false)]
    [InlineData("Uno {0}", "One {0} }", false)]
    [InlineData("Uno", "One {x}", false)]
    [InlineData("Uno", "One\nTwo", false)]
    [InlineData("Uno", "One\u001b[31m", false)]
    [InlineData("Uno", "One\u202e", false)]
    [InlineData("Uno\tdos", "One two", false)]
    public void Fits_OnlyAcceptsTheSameShape(string spanish, string text, bool expected) => Assert.Equal(expected, LanguageFiles.Fits(spanish, text));

    [Theory]
    [InlineData("es-ES", "es")]
    [InlineData("es-MX", "es")]
    [InlineData("en-GB", "en")]
    [InlineData("ja-JP", "en")]
    public void Choose_FollowsWindows(string windows, string expected)
    {
        Languages.Load(Path.Combine(folder, "no-existe"), isAdministrator: false);
        Assert.Equal(expected, Languages.Choose(CultureInfo.GetCultureInfo(windows)).Code);
    }

    [Fact]
    public void Search_IsAskedInTheLanguage()
    {
        var entry = new EventEntry(DateTime.Now, "System", 1, "EQUIPO", "Proveedor", 7, 4, null);
        var address = Languages.With(Languages.English, () => WebSearch.For(entry))!.AbsoluteUri;
        Assert.Contains("hl=en&", address, StringComparison.Ordinal);
        Assert.Contains("event%207", address, StringComparison.Ordinal);
    }

    // Al cambiar un documento hay que cambiar el otro: mismos apartados, filas e imágenes, y que las imágenes existan.
    [Theory]
    [InlineData("README.md", "README.en.md", @"^#+ |^\|", @"\((docs/[^)]+\.png)\)")]
    [InlineData("docs/MANTENIMIENTO.md", "docs/MAINTENANCE.md", @"^#+ |^\||^\d\. |^- |^\*\*", "(?!)")]
    [InlineData("docs/CAMBIOS.md", "docs/CHANGELOG.md", @"^#+ (?:\d[.\d]+)?|^- ", "(?!)")]
    [InlineData("docs/guia.html", "docs/guide.html", "<(?:h[1-3]|tr|li|figure)[ >]", "<img src=\"([^\"]+)\"")]
    public void Documents_MatchInBothLanguages(string spanish, string english, string parts, string images)
    {
        var root = Path.GetDirectoryName(ReadOnlyTests.FindSourceFolder())!;
        var (one, two) = (File.ReadAllText(Path.Combine(root, spanish)), File.ReadAllText(Path.Combine(root, english)));
        List<string> Parts(string text) => [.. Regex.Matches(text, parts, RegexOptions.Multiline).Select(match => match.Value)];
        List<string> Images(string text) => [.. Regex.Matches(text, images).Select(match => match.Groups[1].Value)];

        Assert.Equal(Parts(one), Parts(two));
        Assert.Equal(Images(one).Select(Path.GetFileName), Images(two).Select(Path.GetFileName));
        Assert.All(Images(one).Select(path => Path.Combine(root, Path.GetDirectoryName(spanish)!, path)), path => Assert.True(File.Exists(path), path));
        Assert.All(Images(two).Select(path => Path.Combine(root, Path.GetDirectoryName(english)!, path)), path => Assert.True(File.Exists(path), path));
        Assert.All(Images(two), path => Assert.Contains("en/", path, StringComparison.Ordinal));
    }

    // Con dos letras iguales a la vista, Alt solo salta de un control al otro. En español ya había alguna, como Tema y DISM.
    [Fact]
    public void EnglishWindow_HasNoRepeatedAccessKeys() => Assert.Empty(Languages.With(
        Languages.English, () => RepeatedKeys(XDocument.Load(WindowFile).Root!, "").ToList()));

    [Fact]
    public async Task Questions_NeverUseAnAddedLanguage()
    {
        // Un idioma con todos los textos cambiados: en la pregunta no puede salir ninguno.
        var added = new Language("fr", "Français", new(() => Languages.English.Texts.Value.ToDictionary(item => item.Key, item => "@@" + item.Value)), false);
        List<string> questions = [];
        bool Refuse(string title, string text)
        {
            questions.AddRange([title, text]);
            return false;
        }

        await Languages.With(added, async () =>
        {
            Assert.StartsWith("@@", Tr("Disco"), StringComparison.Ordinal);
            await FirewallTests.AskEverythingAsync(Refuse);
            await DiskTests.AskEverythingAsync(Refuse);
            await ResourceTests.AskEverythingAsync(Refuse);
            await DefenderTests.AskEverythingAsync(Refuse);
            await AdapterTests.AskEverythingAsync(Refuse);
        });
        Assert.Equal(22, questions.Count);
        Assert.All(questions, text => Assert.DoesNotContain("@@", text, StringComparison.Ordinal));
    }

    private static (int Start, int End) Sides(string text) => (text.Length - text.TrimStart(' ').Length, text.Length - text.TrimEnd(' ').Length);

    private static string WindowFile => Path.Combine(ReadOnlyTests.FindSourceFolder(), "WinMessages.App", "MainWindow.xaml");

    private static string NoticeFile => Path.Combine(ReadOnlyTests.FindSourceFolder(), "WinMessages.App", "NoticeWindow.xaml");

    private static HashSet<string> FindKeys() =>
        [.. SourceFiles("WinMessages.Core", "WinMessages.Cli", "WinMessages.App").SelectMany(path => TextScanner.Read(File.ReadAllText(path))),
            .. TextScanner.ReadXaml(File.ReadAllText(WindowFile)), .. TextScanner.ReadXaml(File.ReadAllText(NoticeFile))];

    private static IEnumerable<string> SourceFiles(params string[] projects) => projects
        .SelectMany(project => Directory.EnumerateFiles(Path.Combine(ReadOnlyTests.FindSourceFolder(), project), "*.cs"))
        .Where(path => Path.GetFileName(path) != "Texts.cs");

    // Lo de dentro de una pestaña solo se ve con ella abierta, junto con lo de fuera.
    private static IEnumerable<string> RepeatedKeys(XElement container, string outside)
    {
        List<XElement> tabs = [];
        var keys = outside;
        void Add(XElement element)
        {
            foreach (var attribute in element.Attributes())
            {
                // Solo aquí es una tecla: en un aviso o en el título de una columna el guion bajo se ve tal cual.
                if (attribute.Name.LocalName is not ("Content" or "Header") || element.Name.LocalName.EndsWith("Column", StringComparison.Ordinal))
                {
                    continue;
                }

                var text = TextScanner.Extension().Match(attribute.Value) is { Success: true } match
                    ? Languages.Translate(TextScanner.ReadXaml(match.Value).Single()) : attribute.Value;
                if (text.IndexOf('_') is >= 0 and var at && at < text.Length - 1 && !attribute.Value.StartsWith("{Binding", StringComparison.Ordinal))
                {
                    keys += char.ToUpperInvariant(text[at + 1]);
                }
            }
        }

        void Walk(XElement element)
        {
            // Los menús tienen sus propias teclas, y Puerto y Puertos no se ven a la vez.
            foreach (var child in element.Elements().Where(child => child.Name.LocalName != "ContextMenu" && child.Attribute("Content")?.Value != "{app:Tr 'P_uerto'}"))
            {
                Add(child);
                if (child.Name.LocalName == "TabItem")
                {
                    tabs.Add(child);
                }
                else
                {
                    Walk(child);
                }
            }
        }

        Walk(container);
        var name = TextScanner.Extension().Match(container.Attribute("Header")?.Value ?? "").Value;
        return keys.GroupBy(key => key).Where(group => group.Count() > 1 && outside.Count(key => key == group.Key) < group.Count())
            .Select(group => $"{name}: {group.Key}").Concat(tabs.SelectMany(tab => RepeatedKeys(tab, keys)));
    }

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(folder, name + ".json"), content);

    [GeneratedRegex("""^\s*//.*$""", RegexOptions.Multiline)]
    private static partial Regex NoComments();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex NoXamlComments();

    [GeneratedRegex("""(?:\b(?:Text|Content|Header|Headings|ToolTip|Title)|\.Name)="([^"{][^"]*)["]""")]
    private static partial Regex WindowText();

    [GeneratedRegex("""\$?"[^"\n]*[áéíóúñ¿¡][^"\n]*"?""")]
    private static partial Regex Literal();
}
