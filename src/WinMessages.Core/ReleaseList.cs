using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WinMessages.Core;

/// <summary>Archivo de una versión, con la huella que tenía al publicarla.</summary>
/// <param name="Name">Relativo a la carpeta del programa y con barras <c>/</c>.</param>
/// <param name="Hash">SHA-256, en minúsculas.</param>
public sealed record ReleaseFile(string Name, string Hash);

/// <summary>
/// Lista firmada de los archivos de una versión (<c>FIRMA.txt</c>). La escribe <c>tools/New-Release.ps1</c> con la clave privada, que está solo
/// en el Windows del autor. El programa lleva la pública: puede comprobar firmas, pero no hacerlas.
/// </summary>
/// <param name="Edition">Como <c>64bits</c>.</param>
public sealed partial record ReleaseList(Version Version, string Edition, IReadOnlyList<ReleaseFile> Files)
{
    public const string FileName = "FIRMA.txt";
    public const int MaxSize = 20_000;

    /// <summary>Los dos números de la clave P-256, seguidos.</summary>
    public const string PublicKey = "CB4GGtZ09y3bQ7sZXpw6zWGR3sOF8Sjn4bLTjeT1Fdwf4RB3seFShurQnEziI3BBNflL9MU0cvGIR1OLNo9LYQ==";

    private const string SignatureMark = "Signature: ";

    /// <returns><c>null</c> si no lleva la firma del autor o no tiene exactamente la forma esperada.</returns>
    public static ReleaseList? Parse(byte[] content, string publicKey = PublicKey)
    {
        // Un editor o un servidor pueden cambiar los saltos de línea: lo firmado los lleva siempre como \n.
        var text = Encoding.Latin1.GetString(content).Replace("\r\n", "\n", StringComparison.Ordinal);
        var end = text.LastIndexOf(SignatureMark, StringComparison.Ordinal);
        if (content.Length > MaxSize || end < 0 || !IsSigned(text[..end], text[(end + SignatureMark.Length)..].TrimEnd('\n'), publicKey))
        {
            return null;
        }

        var lines = text[..end].TrimEnd('\n').Split('\n');
        var title = Title().Match(lines[0]);
        var files = lines.Skip(1).Select(line => Line().Match(line)).ToList();
        return title.Success && files.Count > 0 && files.TrueForAll(file => file.Success) && Version.TryParse(title.Groups[1].Value, out var version)
            ? new(version, title.Groups[2].Value, [.. files.Select(file => new ReleaseFile(file.Groups[2].Value, file.Groups[1].Value))])
            : null;
    }

    private static bool IsSigned(string text, string signature, string publicKey)
    {
        var point = Convert.FromBase64String(publicKey);
        var bytes = new byte[64];
        if (!Convert.TryFromBase64String(signature, bytes, out var length) || length != bytes.Length)
        {
            return false;
        }

        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = point[..32], Y = point[32..] } });
        return key.VerifyData(Encoding.Latin1.GetBytes(text), bytes, HashAlgorithmName.SHA256);
    }

    [GeneratedRegex(@"^WinMessages (\d{1,5}\.\d{1,5}\.\d{1,5}) (64bits|32bits)$")]
    private static partial Regex Title();

    // Sin «..», rutas completas ni nombres raros, aunque la firma ya diga que es del autor.
    [GeneratedRegex(@"^([0-9a-f]{64}) \*((?:[A-Za-z0-9_-]+/)?[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)+)$")]
    private static partial Regex Line();
}
