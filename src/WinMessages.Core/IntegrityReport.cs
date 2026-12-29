using System.Text;

namespace WinMessages.Core;

public enum FileState
{
    Good,
    Changed,
    Missing,
    Unreadable,
}

public enum IntegrityVerdict
{
    /// <summary>Todos los archivos están como al publicarlos.</summary>
    Good,

    /// <summary>Lo que hay está bien, pero falta algo.</summary>
    Incomplete,

    /// <summary>Todo está bien, pero hay al lado otro programa o biblioteca, que podría cargarse.</summary>
    HasExtraCode,
    Changed,

    /// <summary>La lista no lleva la firma del autor.</summary>
    NotSigned,

    /// <summary>No trae lista: es anterior a la 3.35.0 o se la han quitado.</summary>
    NoList,
    Unreadable,
}

public sealed record CheckedFile(string Name, FileState State);

/// <summary>Archivo que no está en la lista. Su nombre es texto no fiable.</summary>
public sealed record ExtraFile(string Name, bool IsCode);

/// <param name="Place">La carpeta o el ZIP comprobado.</param>
/// <param name="List"><c>null</c> sin una lista firmada.</param>
/// <param name="Problem">Por qué no se ha podido leer nada.</param>
public sealed record IntegrityResult(
    string Place, ReleaseList? List, IReadOnlyList<CheckedFile> Files, IReadOnlyList<ExtraFile> Extras, IntegrityVerdict Verdict, Func<string>? Problem = null)
{
    public bool IsGood => Verdict == IntegrityVerdict.Good;
}

/// <summary>
/// Textos de la comprobación. Nunca usan una traducción añadida: está en la carpeta que se comprueba y podría decir que todo está bien.
/// </summary>
public static class IntegrityReport
{
    private const int MaxExtras = 10;

    /// <summary>El resultado en una frase.</summary>
    public static string Title(IntegrityResult result) => Languages.Official(() => result.Verdict switch
    {
        IntegrityVerdict.Good => Tr("Auténtico y sin cambios."),
        IntegrityVerdict.Incomplete => Tr("Lo que hay es auténtico, pero faltan archivos."),
        IntegrityVerdict.HasExtraCode => Tr("El programa es auténtico, pero a su lado hay otros programas que no son suyos."),
        IntegrityVerdict.Changed => Tr("No uses esta copia: hay archivos cambiados o dañados."),
        IntegrityVerdict.NotSigned => Tr("No uses esta copia: su lista de archivos no lleva la firma de WinMessages."),
        IntegrityVerdict.NoList => Tr("No se puede comprobar: falta la lista firmada, FIRMA.txt."),
        _ => Tr("No se ha podido comprobar."),
    });

    /// <param name="own">Versión del programa que comprueba.</param>
    /// <param name="isOwn">Se comprueba a sí mismo.</param>
    public static string Text(IntegrityResult result, Version? own, bool isOwn) => Languages.Official(() =>
    {
        var text = new StringBuilder();
        text.AppendLine(Tr($"Comprobado: {LineFormatter.ToSingleLine(result.Place)}"));
        if (result.List is { } list)
        {
            text.AppendLine(Tr($"Versión: {list.Version}, {list.Edition}"));
            if (!isOwn && own is not null && list.Version < new Version(own.Major, own.Minor, Math.Max(own.Build, 0)))
            {
                text.AppendLine(Tr("Es más antigua que la que estás usando."));
            }
        }

        if (result.Problem is { } problem)
        {
            text.AppendLine(problem());
        }

        if (result.Files.Count > 0)
        {
            text.AppendLine();
            foreach (var file in result.Files)
            {
                text.AppendLine($"{Describe(file.State),-10}{file.Name}");
            }
        }

        AddExtras(text, result.Extras);
        text.AppendLine().Append(Advice(result, isOwn));
        return text.ToString();
    });

    private static void AddExtras(StringBuilder text, IReadOnlyList<ExtraFile> extras)
    {
        var code = extras.Where(file => file.IsCode).ToList();
        if (code.Count > 0)
        {
            text.AppendLine().AppendLine(Tr("Programas que no son de WinMessages:"));
            foreach (var file in code.Take(MaxExtras))
            {
                text.AppendLine($"  {LineFormatter.ToSingleLine(file.Name)}");
            }

            if (code.Count > MaxExtras)
            {
                text.AppendLine(Tr($"  y {code.Count - MaxExtras} más"));
            }
        }

        if (extras.Count > code.Count)
        {
            text.AppendLine().AppendLine(Tr($"Otros archivos que no son del programa: {extras.Count - code.Count}. No le afectan."));
        }
    }

    private static string Describe(FileState state) => state switch
    {
        FileState.Good => Tr("Bien"),
        FileState.Changed => Tr("CAMBIADO"),
        FileState.Missing => Tr("Falta"),
        _ => Tr("Sin leer"),
    };

    private static string Advice(IntegrityResult result, bool isOwn) => result.Verdict switch
    {
        IntegrityVerdict.Changed or IntegrityVerdict.NotSigned => Tr("Puede haberse dañado al copiarla o haberla cambiado alguien. Bórrala y consigue otra de una fuente de la que te fíes."),
        IntegrityVerdict.NoList => Tr("Las versiones anteriores a la 3.35.0 no la llevan. Si esta es más nueva, no te fíes de ella."),
        IntegrityVerdict.HasExtraCode => Tr("Un programa ajeno en esa carpeta podría colarse al abrir WinMessages. Pon el programa en una carpeta nueva, solo con lo que trae su ZIP."),
        IntegrityVerdict.Unreadable => Tr("Comprueba que el archivo o la carpeta se puede abrir y vuelve a intentarlo."),
        _ when isOwn => Tr("Esto descubre archivos dañados o cambiados. Pero si alguien hubiera cambiado el propio programa, podría mentir aquí: para estar seguro, comprueba esta carpeta o su ZIP con otra copia de WinMessages de la que ya te fíes."),
        _ => Tr("Lleva la firma del autor de WinMessages, y sus archivos están igual que cuando los publicó. Vale lo mismo que la copia con la que lo has comprobado: esa tiene que ser de fiar."),
    };
}
