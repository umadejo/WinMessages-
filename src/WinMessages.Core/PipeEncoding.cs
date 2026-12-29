using System.Text;

namespace WinMessages.Core;

/// <summary>
/// Codificación para una salida redirigida. PowerShell la lee con la de su consola, que no suele ser UTF-8:
/// si se escribe con otra, las tildes salen rotas.
/// </summary>
public static class PipeEncoding
{
    // Signos frecuentes que las codificaciones antiguas no tienen.
    private static readonly (string From, string To)[] Replacements =
    [
        ("→", "->"), ("…", "..."), ("“", "\""), ("”", "\""), ("‘", "'"), ("’", "'"), ("–", "-"), ("—", "-"), ("•", "-"),
    ];

    public static Encoding From(Encoding console)
    {
        if (IsUnicode(console))
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }

        // Sin conversión aproximada: la de Windows puede cambiar un signo por un carácter de control.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(console.CodePage, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
    }

    /// <summary>Adapta una línea a la codificación, para perder lo menos posible.</summary>
    public static string Adapt(string line, Encoding target) =>
        IsUnicode(target)
            ? line
            : Replacements.Aggregate(line, (text, item) => text.Replace(item.From, item.To, StringComparison.Ordinal));

    private static bool IsUnicode(Encoding encoding) => encoding is UTF8Encoding or UnicodeEncoding or UTF32Encoding;
}
