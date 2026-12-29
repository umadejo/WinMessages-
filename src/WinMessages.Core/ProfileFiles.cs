using System.Globalization;
using System.Text;

namespace WinMessages.Core;

/// <summary>
/// Lee los perfiles de energía que escribe el usuario: un archivo por perfil, en la carpeta <c>perfiles</c> de al lado del programa.
/// Es el único que los abre, aprobado por el usuario, y solo para leer. No son fiables: ante cualquier duda, el archivo se rechaza entero.
/// </summary>
public static class ProfileFiles
{
    public const string Folder = "perfiles";

    private const int MaxSize = 16_000;
    private const int MaxFiles = 20;
    private const int MaxName = 40;
    private const int MaxPurpose = 200;
    private const uint Minute = 60;
    private const uint Day = 86_400;

    private static readonly Entry[] Entries =
    [
        new("procesador", "processor", "minimo", "minimum", PowerSettings.MinSpeed, 0, 100),
        new("procesador", "processor", "maximo", "maximum", PowerSettings.MaxSpeed, 50, 100),
        new("procesador", "processor", "preferencia", "preference", PowerSettings.Preference, 0, 100),
        new("disco", "disk", "apagar", "turn-off", PowerSettings.Disk, Minute, Day),
        new("pci", "pci", "ahorro", "saving", PowerSettings.PciExpress, 0, 2),
        new("usb", "usb", "ahorro", "saving", PowerSettings.Usb, 0, 1),
        new("wifi", "wifi", "ahorro", "saving", PowerSettings.Wifi, 0, 3),
        new("pantalla", "screen", "apagar", "turn-off", PowerSettings.Display, Minute, Day),
        new("equipo", "computer", "suspender", "sleep", PowerSettings.Sleep, 5 * Minute, Day),
    ];

    // Sin tildes: se quitan al leer.
    private static readonly Dictionary<string, string[][]> Words = new()
    {
        [PowerSettings.PciExpress] = [["ninguno", "none"], ["moderado", "moderate"], ["maximo", "maximum"]],
        [PowerSettings.Usb] = [["no"], ["si", "yes"]],
        [PowerSettings.Wifi] = [["ninguno", "none"], ["bajo", "low"], ["medio", "medium"], ["maximo", "maximum"]],
    };

    public static (IReadOnlyList<PowerProfile> Profiles, IReadOnlyList<string> Problems) Read(string folder)
    {
        var profiles = new List<PowerProfile>();
        var problems = new List<string>();
        try
        {
            if (Directory.Exists(folder))
            {
                var paths = Directory.EnumerateFiles(folder, "*.conf").Order(StringComparer.OrdinalIgnoreCase).ToList();
                if (paths.Count > MaxFiles)
                {
                    problems.Add(Tr($"{Folder}: caben {MaxFiles} perfiles. Solo se leen los primeros por orden de nombre."));
                }

                foreach (var path in paths.Take(MaxFiles))
                {
                    var name = LineFormatter.ToSingleLine(Path.GetFileName(path));
                    try
                    {
                        profiles.Add(Parse(name, ReadText(path)));
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
                    {
                        problems.Add($"{Folder}\\{name}: {(error is FormatException ? error.Message : ExportFile.Describe(error))}");
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{Folder}: {ExportFile.Describe(error)}");
        }

        return (profiles, problems);
    }

    /// <param name="file">Nombre del archivo, que identifica al perfil.</param>
    /// <exception cref="FormatException">Con el motivo, escrito para el usuario.</exception>
    public static PowerProfile Parse(string file, string text)
    {
        var values = new Dictionary<string, uint>();
        var name = "";
        var purpose = "";
        var section = "";
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                section = Simplify(line[1..^1]);
                if (section is not ("perfil" or "profile") && !Array.Exists(Entries, entry => entry.Section == section || entry.SectionEnglish == section))
                {
                    throw Fail(Tr($"no existe el apartado {Show(line)}."));
                }

                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                throw Fail(Tr("no se entiende. Cada línea es «ajuste = valor»."));
            }

            var key = Simplify(line[..equals]);
            var value = line[(equals + 1)..];
            var comment = value.IndexOf(" #", StringComparison.Ordinal);
            value = LineFormatter.ToSingleLine(comment < 0 ? value : value[..comment]).Trim();
            if (section is "perfil" or "profile" && key is "nombre" or "name")
            {
                name = name.Length > 0 ? throw Fail(Tr("está repetido.")) : value.Length is > 0 and <= MaxName ? value : throw Fail(Tr($"el nombre debe tener entre 1 y {MaxName} letras."));
            }
            else if (section is "perfil" or "profile" && key is "descripcion" or "description")
            {
                purpose = value.Length <= MaxPurpose ? value : throw Fail(Tr($"la descripción no puede pasar de {MaxPurpose} letras."));
            }
            else if (Array.Find(Entries, entry => (entry.Section == section || entry.SectionEnglish == section) && (entry.Key == key || entry.KeyEnglish == key)) is { } entry)
            {
                if (!values.TryAdd(entry.Setting, ReadValue(entry, value) is { } known ? known : throw Fail(Tr($"el valor no vale. Se admite: {Describe(entry)}."))))
                {
                    throw Fail(Tr("está repetido."));
                }
            }
            else
            {
                throw Fail(Tr($"no existe el ajuste «{Show(line[..equals])}» en ese apartado."));
            }
        }

        if (name.Length == 0)
        {
            throw new FormatException(Tr("falta el nombre, en el apartado [perfil]."));
        }

        if (values.Count == 0)
        {
            throw new FormatException(Tr("no cambia ningún ajuste."));
        }

        if (values.TryGetValue(PowerSettings.MinSpeed, out var min) && values.TryGetValue(PowerSettings.MaxSpeed, out var max) && min > max)
        {
            throw new FormatException(Tr("el mínimo del procesador es mayor que su máximo."));
        }

        return new PowerProfile($"archivo:{file}", name, purpose.Length > 0 ? purpose : Tr($"Perfil del archivo {file}."), values);

        FormatException Fail(string reason) => new(Tr($"línea {number}: {reason}"));
    }

    private static uint? ReadValue(Entry entry, string text)
    {
        var value = Simplify(text);
        if (Words.TryGetValue(entry.Setting, out var words))
        {
            var index = Array.FindIndex(words, names => names.Contains(value));
            return index < 0 ? null : (uint)index;
        }

        var isTime = entry.Max == Day;
        if (isTime && value is "nunca" or "never")
        {
            return 0;
        }

        var digits = value.TakeWhile(char.IsAsciiDigit).Count();
        var unit = value[digits..].Trim() switch
        {
            "" or "%" when !isTime => 1u,
            "s" when isTime => 1u,
            "min" when isTime => 60u,
            "h" when isTime => 3600u,
            _ => 0u,
        };

        // Como mucho 5 cifras: no puede pasarse de la cuenta al multiplicar.
        return unit > 0 && digits is > 0 and <= 5 && uint.Parse(value[..digits], CultureInfo.InvariantCulture) * unit is var total && total >= entry.Min && total <= entry.Max ? total : null;
    }

    private static string Describe(Entry entry)
    {
        if (Words.TryGetValue(entry.Setting, out var words))
        {
            return string.Join(", ", words.Select(names => Languages.Current.Code == "es" ? names[0] : names[^1]));
        }

        var setting = PowerSettings.All.First(setting => setting.Key == entry.Setting);
        return entry.Max == Day
            ? Tr($"nunca, o un tiempo entre {setting.Format(entry.Min)} y {setting.Format(entry.Max)}, con su unidad (s, min o h)")
            : Tr($"un número entre {entry.Min} y {entry.Max}");
    }

    private static string Show(string text) => LineFormatter.ToSingleLine(text.Length > MaxName ? text[..MaxName] + "…" : text).Trim();

    // Sin tildes ni mayúsculas: «Máximo» y «maximo» son lo mismo.
    private static string Simplify(string text) => string.Concat(text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(letter => char.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark));

    private static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxSize)
        {
            throw new FormatException(Tr("es demasiado grande."));
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = reader.ReadToEnd();
        return text.Contains('\uFFFD', StringComparison.Ordinal) ? throw new FormatException(Tr("no está guardado en UTF-8. En el Bloc de notas se elige al guardar, en Codificación.")) : text;
    }

    /// <param name="Min">Valor más bajo que se admite. En los tiempos, además, «nunca».</param>
    private sealed record Entry(string Section, string SectionEnglish, string Key, string KeyEnglish, string Setting, uint Min, uint Max);
}
