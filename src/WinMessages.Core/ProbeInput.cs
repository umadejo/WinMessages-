namespace WinMessages.Core;

public enum ProbeField
{
    Host,
    Count,
    Ports,
    OnePort,
    Speed,
}

/// <summary>Qué se puede escribir en los campos de las pruebas de red. Vale para textos a medias: solo rechaza lo que ya no tiene arreglo.</summary>
public static class ProbeInput
{
    public const int MaxHost = 253;

    // 20 puertos de 5 cifras con sus separadores.
    public const int MaxPortsText = 120;
    private const int MaxPort = 65535;

    /// <summary>Motivo para no admitir el texto, o <c>null</c> si se admite.</summary>
    public static string? Reject(ProbeField field, string text) => field switch
    {
        ProbeField.Host => !text.All(IsHostLetter) ? Tr("Equipo: solo letras, números, puntos y guiones, por ejemplo example.com o 192.168.1.1, sin https:// ni espacios.")
            : text.Length > MaxHost ? Tr($"Equipo: como máximo {MaxHost} caracteres.")
            : null,
        ProbeField.Count => IsNumber(text, ProbeRunner.MaxPackets) ? null : Tr($"Paquetes: escribe un número del 1 al {ProbeRunner.MaxPackets}."),
        ProbeField.OnePort => IsNumber(text, MaxPort) ? null : Tr($"Puerto: escribe un solo número del 1 al {MaxPort}."),
        ProbeField.Speed => text.Length == 0 || (text.Length <= 6 && text[0] != '0' && text.All(char.IsAsciiDigit) && int.Parse(text) <= TrafficReport.MaxSpeed) ? null
            : Tr($"Velocidad: escribe un número del 1 al {TrafficReport.MaxSpeed}, en megabits por segundo."),
        _ => RejectPorts(text),
    };

    private static string? RejectPorts(string text)
    {
        if (!text.All(letter => char.IsAsciiDigit(letter) || letter is ',' or '-' or ' '))
        {
            return Tr("Puertos: solo números, comas y guiones, por ejemplo 80,443 o 8000-8005.");
        }

        if (text.Length > MaxPortsText)
        {
            return Tr($"Puertos: como máximo {MaxPortsText} caracteres.");
        }

        var ports = new HashSet<int>();
        foreach (var part in text.Split(','))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (!ends.All(end => IsNumber(end, MaxPort)))
            {
                return Tr($"Puertos: cada uno debe ser un número del 1 al {MaxPort}.");
            }

            // Un rango a medio escribir, como "8000-80", todavía no cuenta.
            var numbers = ends.Where(end => end.Length > 0).Select(int.Parse).ToList();
            if (numbers.Count == 0 || numbers[^1] < numbers[0])
            {
                continue;
            }

            if (numbers[^1] - numbers[0] < ProbeRunner.MaxPorts)
            {
                ports.UnionWith(Enumerable.Range(numbers[0], numbers[^1] - numbers[0] + 1));
            }

            if (numbers[^1] - numbers[0] >= ProbeRunner.MaxPorts || ports.Count > ProbeRunner.MaxPorts)
            {
                return Tr($"Puertos: como máximo {ProbeRunner.MaxPorts} a la vez.");
            }
        }

        return null;
    }

    // Vacío vale: es un campo sin rellenar. El cero, no: ningún número válido empieza por él.
    private static bool IsNumber(string text, int max) =>
        text.Length == 0 || (text.Length <= 5 && text[0] != '0' && text.All(char.IsAsciiDigit) && int.Parse(text) <= max);

    // Con tildes y eñes, pero sin otros alfabetos: algunas letras son idénticas a las latinas y llevarían a otro equipo.
    private static bool IsHostLetter(char letter) =>
        char.IsAsciiLetterOrDigit(letter) || letter is '.' or '-' or '_' or ':' or '%' || (letter is >= '\u00C0' and <= '\u024F' && char.IsLetter(letter));
}
