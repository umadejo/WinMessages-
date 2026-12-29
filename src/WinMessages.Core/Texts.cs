using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace WinMessages.Core;

/// <summary>
/// Textos para el usuario. En el código van en español, que es también la clave con la que se busca la traducción:
/// <c>Tr("Leyendo…")</c> o <c>Tr($"Faltan {count} archivos")</c>, cuya clave es <c>Faltan {0} archivos</c>.
/// </summary>
public static class Texts
{
    public static string Tr(string spanish) => Languages.Translate(spanish);

    public static string Tr(ref TextHandler text) => text.Write();
}

/// <summary>Separa el texto de los datos que lleva dentro, para poder traducirlo y cambiar su orden.</summary>
[InterpolatedStringHandler]
public ref struct TextHandler(int literalLength, int formattedCount)
{
    private readonly StringBuilder key = new(literalLength + (3 * formattedCount));
    private readonly string[] values = new string[formattedCount];
    private int count;

    public readonly void AppendLiteral(string text) => key.Append(text);

    public void AppendFormatted<T>(T value) => AppendFormatted(value, null);

    public void AppendFormatted<T>(T value, string? format)
    {
        key.Append('{').Append(count).Append('}');
        values[count++] = value is IFormattable item ? item.ToString(format, value is DateTime ? CultureInfo.InvariantCulture : Languages.Current.Culture) : value?.ToString() ?? "";
    }

    internal readonly string Write() => Fill(Languages.Translate(key.ToString()), values);

    /// <summary>Pone cada dato en su hueco. Los datos no se vuelven a mirar: pueden llevar llaves.</summary>
    private static string Fill(string text, string[] values)
    {
        var result = new StringBuilder(text.Length + values.Sum(value => value.Length));
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '{' && index + 2 < text.Length && char.IsAsciiDigit(text[index + 1]))
            {
                var end = text.IndexOf('}', index);
                if (end > 0 && int.TryParse(text.AsSpan(index + 1, end - index - 1), out var number) && number < values.Length)
                {
                    result.Append(values[number]);
                    index = end;
                    continue;
                }
            }

            result.Append(text[index]);
        }

        return result.ToString();
    }
}
