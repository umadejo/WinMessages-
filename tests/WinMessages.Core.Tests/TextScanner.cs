using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WinMessages.Core.Tests;

/// <summary>Busca en el código los textos escritos con <c>Tr</c> y calcula la clave con la que se traducen.</summary>
internal static partial class TextScanner
{
    /// <summary>Claves de un archivo. Lanza <see cref="FormatException"/> si hay una que no se puede saber leyendo el código.</summary>
    public static IEnumerable<string> Read(string code) => Find(code).Select(item => item.Key);

    /// <summary>Claves de un archivo de la ventana: <c>{app:Tr 'texto'}</c>.</summary>
    public static IEnumerable<string> ReadXaml(string code) =>
        Extension().Matches(code).Select(match => System.Net.WebUtility.HtmlDecode(match.Groups[1].Value).Replace("\\", "", StringComparison.Ordinal));

    /// <summary>El código sin las llamadas a <c>Tr</c>, para ver qué textos han quedado fuera.</summary>
    public static string Remove(string code)
    {
        foreach (var (_, start, end) in Find(code).Reverse())
        {
            code = code.Remove(start, end - start).Insert(start, new string(' ', end - start));
        }

        return code;
    }

    private static IEnumerable<(string Key, int Start, int End)> Find(string code)
    {
        foreach (Match call in Call().Matches(code))
        {
            var start = code.LastIndexOf('\n', call.Index) + 1;
            if (!code[start..call.Index].TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                var (key, end) = ReadKey(code, call.Index + call.Length);
                yield return (key, call.Index, end);
            }
        }
    }

    private static (string Key, int End) ReadKey(string code, int index)
    {
        var start = index;
        var key = new StringBuilder();
        var holes = 0;
        var kinds = new HashSet<bool>();
        while (true)
        {
            index = SkipSpaces(code, index);
            var isInterpolated = code[index] == '$';
            index += isInterpolated ? 1 : 0;
            if (code[index] != '"' || code[index + 1] == '"')
            {
                throw new FormatException($"Tr solo admite textos escritos ahí mismo: {code.AsSpan(start, Math.Min(60, code.Length - start))}");
            }

            kinds.Add(isInterpolated);
            index = ReadLiteral(code, index + 1, isInterpolated, key, ref holes);
            index = SkipSpaces(code, index);
            if (code[index] == ')')
            {
                // Mezclados, C# los une antes y la clave llevaría dentro los datos.
                return kinds.Count == 1 ? (key.ToString(), index) : throw new FormatException($"Pon $ en todos los trozos o en ninguno: {key}");
            }

            if (code[index++] != '+')
            {
                throw new FormatException($"Tr solo admite textos escritos ahí mismo: {key}");
            }
        }
    }

    private static int ReadLiteral(string code, int index, bool isInterpolated, StringBuilder key, ref int holes)
    {
        while (code[index] != '"')
        {
            if (code[index] == '\\')
            {
                index = ReadEscape(code, index + 1, key);
            }
            else if (isInterpolated && code[index] is '{' or '}' && code[index + 1] != code[index])
            {
                key.Append('{').Append(holes++).Append('}');
                index = SkipHole(code, index + 1);
            }
            else
            {
                key.Append(code[index]);
                index += isInterpolated && code[index] is '{' or '}' ? 2 : 1;
            }
        }

        return index + 1;
    }

    private static int ReadEscape(string code, int index, StringBuilder key)
    {
        if (code[index] == 'u')
        {
            key.Append((char)int.Parse(code.AsSpan(index + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return index + 5;
        }

        key.Append(code[index] switch
        {
            'n' => '\n',
            't' => '\t',
            '"' or '\\' => code[index],
            _ => throw new FormatException($"Signo especial sin prever: \\{code[index]}"),
        });
        return index + 1;
    }

    // Dentro de un hueco puede haber otros textos, también con huecos.
    private static int SkipHole(string code, int index)
    {
        for (var depth = 1; depth > 0; index++)
        {
            switch (code[index])
            {
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    break;
                case '\'':
                    index += code[index + 1] == '\\' ? 3 : 2;
                    break;
                case '"':
                    var ignored = 0;
                    index = ReadLiteral(code, index + 1, code[index - 1] == '$', new StringBuilder(), ref ignored) - 1;
                    break;
            }
        }

        return index;
    }

    private static int SkipSpaces(string code, int index)
    {
        while (char.IsWhiteSpace(code[index]))
        {
            index++;
        }

        return index;
    }

    [GeneratedRegex(@"\{app:Tr '([^']*)'\}")]
    public static partial Regex Extension();

    [GeneratedRegex(@"(?<![\w.])Tr\((?!string|ref)")]
    private static partial Regex Call();
}
