namespace WinMessages.Core;

/// <summary>Líneas de una toma, iguales en la consola y en los archivos exportados.</summary>
public static class EventLines
{
    /// <param name="events">Eventos de más antiguo a más reciente.</param>
    /// <param name="explained">Añade al final las explicaciones. No sirve con CSV, porque rompería la tabla.</param>
    public static IEnumerable<string> Create(
        IReadOnlyList<EventEntry> events, bool grouped, bool csv, char separator, bool explained = false)
    {
        var lines = (grouped, csv) switch
        {
            (true, _) => FormatGroups(EventGroup.From(events), csv, separator),
            (false, true) => events.Select(entry => CsvFormatter.Format(entry, separator)).Prepend(CsvFormatter.Header(separator)),
            (false, false) => events.Select(LineFormatter.Format),
        };

        return Explain(lines, events, csv, explained);
    }

    /// <inheritdoc cref="Create(IReadOnlyList{EventEntry}, bool, bool, char, bool)"/>
    public static IEnumerable<string> Create(GroupedTimeline timeline, bool csv, char separator, bool explained = false) =>
        Explain(FormatGroups(timeline.Groups, csv, separator), timeline.Kinds, csv, explained);

    private static IEnumerable<string> FormatGroups(IReadOnlyList<EventGroup> groups, bool csv, char separator) => csv
        ? groups.Select(group => CsvFormatter.Format(group, separator)).Prepend(CsvFormatter.GroupHeader(separator))
        : groups.Select(LineFormatter.Format);

    private static IEnumerable<string> Explain(
        IEnumerable<string> lines, IReadOnlyList<EventEntry> events, bool csv, bool explained)
    {
        if (explained && csv)
        {
            throw new ArgumentException(Tr("Las explicaciones no caben en un CSV."), nameof(explained));
        }

        return explained && events.Count > 0 ? lines.Concat(EventExplanations.CreateLines(events)) : lines;
    }
}
