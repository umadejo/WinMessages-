using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Text;
using WinMessages.Core;

NativeLibraries.OnlyFromWindows();

// Al pasar la salida a otro comando se respeta la codificación de la consola, que es con la que la lee PowerShell.
var encoding = PipeEncoding.From(Console.OutputEncoding);
if (!Console.IsOutputRedirected)
{
    // En pantalla, UTF-16: Windows muestra cualquier signo sin cambiar la configuración de la consola.
    encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
    var errors = Console.IsErrorRedirected ? PipeEncoding.From(Console.OutputEncoding) : encoding;
    Console.OutputEncoding = encoding;
    Console.SetError(new StreamWriter(Console.OpenStandardError(), errors) { AutoFlush = true });
}

// Antes que nada: los textos de las opciones se escriben al crearlas.
var problems = Languages.Load();
Languages.Use(FindLanguage(args) ?? Languages.Choose(CultureInfo.CurrentUICulture));

// Solo afecta a los textos de --help. El idioma de los eventos depende de CurrentCulture, que no se toca.
CultureInfo.CurrentUICulture = Languages.Current.Culture;
foreach (var problem in problems)
{
    Console.Error.WriteLine(problem());
}

const string defaultRange = "24h";
var now = DateTime.Now;

var since = Single<DateTime?>("--since", Tr("Desde cuándo: 30m, 24h, 7d o una fecha. Por defecto, 24h."), Tr("tiempo"), text => FilterParser.ParseTime(text, now));
var until = Single<DateTime?>("--until", Tr("Hasta cuándo, igual que --since. Una fecha sin hora son las 00:00."), Tr("tiempo"), text => FilterParser.ParseTime(text, now));
var level = Many("--level", Tr("Severidades: crit, error, warn, info, debug."), Tr("severidad,..."), FilterParser.ParseLevels);
var channel = Many("--channel", Tr("Canales. Por defecto, System y Application. CBS y DISM leen esos archivos de Windows."), Tr("canal,..."), FilterParser.ParseNames);
var provider = Many("--provider", Tr("Nombres exactos de proveedor."), Tr("nombre,..."), FilterParser.ParseProviders);
var id = Many("--id", Tr("Números de evento."), Tr("id,..."), FilterParser.ParseIds);
var hide = Many("--hide", Tr("Oculta proveedores, números de evento o ambos, como en la lista: Proveedor[ID]."), Tr("evento,..."), FilterParser.ParseHidden);
var search = Single("--search", Tr("Texto que debe contener el mensaje, sin distinguir mayúsculas."), Tr("texto"),
    text => text.Length > 0 ? text : throw new FormatException(Tr("Falta el texto.")));

var group = new Option<bool>("--group") { Description = Tr("Junta los eventos repetidos, con cuántas veces aparecen y la primera y última vez.") };
var follow = new Option<bool>("--follow") { Description = Tr("Sigue mostrando los eventos nuevos hasta pulsar Ctrl+C.") };
var explain = new Option<bool>("--explain") { Description = Tr("Añade al final qué significan los eventos conocidos y qué comprobar.") };
var output = Single("--output", Tr("Guarda el resultado en un archivo en lugar de mostrarlo."), Tr("archivo"),
    text => string.IsNullOrWhiteSpace(text) ? throw new FormatException(Tr("Falta el nombre del archivo.")) : text);
var format = Single("--format", Tr("Formato: text o csv. Por defecto, csv si el archivo acaba en .csv y text en el resto."), Tr("formato"),
    text => text.ToLowerInvariant() is "csv" or "text"
        ? text.ToLowerInvariant()
        : throw new FormatException(Tr($"\"{text}\" no es un formato. Usa text o csv.")));
var separator = Single<char?>("--separator", Tr("Separador del CSV: un signo o tab. Por defecto, el regional de Windows."), Tr("signo"),
    text => FilterParser.ParseSeparator(text));
var force = new Option<bool>("--force") { Description = Tr("Permite que --output reemplace un archivo que ya existe.") };
var verify = new Option<string?>("--verify")
{
    Description = Tr("Comprueba con su firma que nadie ha cambiado el programa o, si se indica, otra copia: su carpeta o su ZIP."),
    HelpName = Tr("carpeta o ZIP"),
    Arity = ArgumentArity.ZeroOrOne,
};
var codes = string.Join(", ", Languages.Available.Select(item => item.Code));
var lang = Single("--lang", Tr($"Idioma de los textos: {codes}. Por defecto, el de Windows."), Tr("idioma"),
    text => Languages.Find(text) ?? throw new FormatException(Tr($"\"{text}\" no es un idioma disponible. Usa {codes}.")));

var root = new RootCommand(Tr("Muestra los registros de eventos de Windows en una sola línea de tiempo."))
{
    since, until, level, channel, provider, id, hide, search, group, explain, follow, output, format, separator, force, verify, lang,
};
root.SetAction(Run);

// Sin archivos de respuesta: un valor como "@texto" es texto, no un archivo que leer.
var arguments = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
if (arguments.Errors.Count > 0)
{
    foreach (var error in arguments.Errors)
    {
        Console.Error.WriteLine(error.Message);
    }

    Console.Error.WriteLine(Tr("Usa --help para ver las opciones."));
    return 1;
}

try
{
    return arguments.Invoke(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
}
catch (Exception error)
{
    // La lectura en paralelo envuelve el error original.
    var cause = error.GetBaseException();
    Console.Error.WriteLine(Tr($"Error inesperado ({cause.GetType().Name}): {cause.Message}"));
    return 1;
}

int Run(ParseResult options)
{
    if (options.GetResult(verify) is not null)
    {
        return Verify(options);
    }

    var filter = new EventFilter(options.GetValue(since) ?? FilterParser.ParseTime(defaultRange, now))
    {
        Until = options.GetValue(until),
        Levels = options.GetValue(level) ?? [],
        Providers = options.GetValue(provider) ?? [],
        Ids = options.GetValue(id) ?? [],
        Hidden = options.GetValue(hide) ?? [],
        Search = options.GetValue(search),
    };

    if (filter.Until < filter.Since)
    {
        Console.Error.WriteLine(Tr("El final del rango (--until) es anterior al principio (--since, por defecto 24h)."));
        return 1;
    }

    var path = options.GetValue(output);
    var csv = options.GetValue(format) is { } chosen
        ? chosen == "csv"
        : path?.TrimEnd().EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ?? false;
    var replace = options.GetValue(force);

    if (replace && path is null)
    {
        Console.Error.WriteLine(Tr("--force solo sirve junto con --output."));
        return 1;
    }

    if (options.GetValue(separator) is not null && !csv)
    {
        Console.Error.WriteLine(Tr("--separator solo sirve con el formato csv."));
        return 1;
    }

    var live = options.GetValue(follow);
    if (live && (filter.Until is not null || options.GetValue(group) || path is not null))
    {
        Console.Error.WriteLine(Tr("--follow no se puede combinar con --until, --group ni --output."));
        return 1;
    }

    var explained = options.GetValue(explain);
    if (explained && live)
    {
        Console.Error.WriteLine(Tr("--explain no se puede combinar con --follow."));
        return 1;
    }

    if (explained && csv)
    {
        Console.Error.WriteLine(Tr("--explain no sirve con el formato csv. Guarda en un archivo de texto, como informe.txt."));
        return 1;
    }

    // Antes de leer, para no hacer esperar si el destino no vale.
    if (path is not null && !TrySave(() => path = ExportFile.CheckTarget(path, replace)))
    {
        return 1;
    }

    var channels = options.GetValue(channel) ?? ["System", "Application"];
    if (live && channels.Any(TextLogSource.IsTextLog))
    {
        Console.Error.WriteLine(Tr("--follow no funciona con CBS ni DISM, que son archivos de texto."));
        return 1;
    }

    if (filter.Hidden.Count > 0)
    {
        Console.Error.WriteLine(Tr($"Se ocultan: {LineFormatter.ToSingleLine(string.Join(", ", filter.Hidden))}."));
    }

    var columnSeparator = options.GetValue(separator) ?? CsvFormatter.RegionalSeparator;
    if (live)
    {
        return Follow(channels, filter, csv, columnSeparator);
    }

    var grouped = options.GetValue(group);
    var (lines, events, count, failures) = grouped
        ? LoadGroups(channels, filter, csv, columnSeparator, explained)
        : LoadEvents(channels, filter, csv, columnSeparator, explained);
    ShowFailures(failures);

    if (failures.Count == channels.Count)
    {
        // Sin ninguna lectura válida no se crea ni se reemplaza el archivo.
        return 1;
    }

    if (path is null)
    {
        // Con búfer: puede haber miles de líneas.
        using var console = new StreamWriter(Console.OpenStandardOutput(), encoding);
        WriteLines(console, lines);
    }
    else
    {
        // Excel necesita la marca BOM para reconocer las tildes.
        var fileEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: csv);
        if (!TrySave(() => ExportFile.Write(
            path, replace, fileEncoding, file => WriteLines(file, lines))))
        {
            return 1;
        }

        var notes = (grouped ? Tr(", agrupados") : "") + (explained && count > 0 ? Tr(", con explicaciones") : "");
        Console.Error.WriteLine(Tr($"Eventos guardados en \"{path}\"{notes}: {count}."));
        if (SecurityLog.IsIncluded(events))
        {
            Console.Error.WriteLine(SecurityLog.ExportWarning);
        }
    }

    if (count == 0)
    {
        Console.Error.WriteLine(Tr("Ningún evento coincide con el rango y los filtros."));
    }

    return 0;
}

int Verify(ParseResult options)
{
    if (root.Options.Any(option => option != verify && option != lang && options.GetResult(option) is { Implicit: false }))
    {
        Console.Error.WriteLine(Tr("--verify solo se puede combinar con --lang."));
        return 1;
    }

    var place = options.GetValue(verify);
    var result = IntegrityChecker.Check(place ?? AppContext.BaseDirectory);
    using var console = new StreamWriter(Console.OpenStandardOutput(), encoding);
    WriteLines(console, [IntegrityReport.Title(result), "", IntegrityReport.Text(result, typeof(Reading).Assembly.GetName().Version, place is null)]);
    return result.IsGood ? 0 : 1;
}

static Language? FindLanguage(string[] args)
{
    var index = Array.FindIndex(args, text => text == "--lang" || text.StartsWith("--lang=", StringComparison.Ordinal) || text.StartsWith("--lang:", StringComparison.Ordinal));
    return index < 0 ? null
        : args[index].Length > "--lang".Length ? Languages.Find(args[index]["--lang=".Length..])
        : index + 1 < args.Length ? Languages.Find(args[index + 1])
        : null;
}

static Reading LoadEvents(IReadOnlyList<string> channels, EventFilter filter, bool csv, char separator, bool explained)
{
    var timeline = Timeline.Load(new LocalSource(), channels, filter);
    var lines = EventLines.Create(timeline.Events, grouped: false, csv, separator, explained);
    return new(lines, timeline.Events, timeline.Events.Count, timeline.Failures);
}

// Aparte, porque no necesita generar todos los mensajes.
static Reading LoadGroups(IReadOnlyList<string> channels, EventFilter filter, bool csv, char separator, bool explained)
{
    var timeline = GroupedTimeline.Load(new LocalSource(), channels, filter);
    return new(EventLines.Create(timeline, csv, separator, explained), timeline.Kinds, timeline.EventCount, timeline.Failures);
}

int Follow(IReadOnlyList<string> channels, EventFilter filter, bool csv, char separator)
{
    using var stop = new CancellationTokenSource();
    using var console = new StreamWriter(Console.OpenStandardOutput(), encoding);

    void Stop(object? sender, ConsoleCancelEventArgs args)
    {
        args.Cancel = true;
        stop.Cancel();
    }

    try
    {
        var cancelled = LiveTimeline.Run(
            new LocalSource(),
            channels,
            filter,
            timeline =>
            {
                WriteLines(console, EventLines.Create(timeline.Events, grouped: false, csv, separator));
                console.Flush();
                ShowFailures(timeline.Failures);

                // Hasta aquí, Ctrl+C cierra el programa sin esperar a que acabe la carga.
                Console.CancelKeyPress += Stop;
                if (timeline.Failures.Count < channels.Count)
                {
                    Console.Error.WriteLine(Tr("Esperando eventos nuevos. Pulsa Ctrl+C para salir."));
                }
            },
            entry =>
            {
                WriteLines(console, [csv ? CsvFormatter.Format(entry, separator) : LineFormatter.Format(entry)]);
                console.Flush();
            },
            failure => ShowFailures([failure]),
            stop.Token);

        return cancelled ? 0 : 1;
    }
    finally
    {
        Console.CancelKeyPress -= Stop;
    }
}

static void ShowFailures(IEnumerable<ChannelFailure> failures)
{
    foreach (var failure in failures)
    {
        Console.Error.WriteLine($"{failure.Channel}: {failure.Reason}");
        if (SecurityLog.IsDenied(failure) && !Environment.IsPrivilegedProcess)
        {
            Console.Error.WriteLine(Tr("Para leer Security, abre PowerShell como administrador y repite el comando."));
        }
    }
}

static void WriteLines(TextWriter writer, IEnumerable<string> lines)
{
    foreach (var line in lines)
    {
        writer.WriteLine(PipeEncoding.Adapt(line, writer.Encoding));
    }
}

static bool TrySave(Action action)
{
    try
    {
        action();
        return true;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(Tr($"No se puede guardar el archivo: {ExportFile.Describe(error)}"));
        return false;
    }
}

static Option<T> Single<T>(string name, string description, string helpName, Func<string, T> parse) =>
    Create(name, description, helpName, ArgumentArity.ExactlyOne, parse);

// Admite "--id 1,2" y también "--id 1 --id 2".
static Option<T> Many<T>(string name, string description, string helpName, Func<string, T> parse) =>
    Create(name, description, helpName, ArgumentArity.OneOrMore, parse);

static Option<T> Create<T>(
    string name, string description, string helpName, ArgumentArity arity, Func<string, T> parse) => new(name)
{
    Description = description,
    HelpName = helpName,
    Arity = arity,
    CustomParser = result =>
    {
        try
        {
            return parse(string.Join(',', result.Tokens.Select(token => token.Value)));
        }
        catch (FormatException error)
        {
            result.AddError($"{name}: {error.Message}");
            return default;
        }
    },
};

/// <summary>Resultado de una lectura, agrupada o no.</summary>
/// <param name="Events">Todos los eventos o, si están agrupados, al menos uno de cada tipo.</param>
internal sealed record Reading(
    IEnumerable<string> Lines, IReadOnlyList<EventEntry> Events, int Count, IReadOnlyList<ChannelFailure> Failures);
