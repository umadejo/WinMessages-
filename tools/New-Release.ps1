<#
.SYNOPSIS
Firma los .exe ya publicados y prepara los dos ZIP.

.DESCRIPTION
Copia los documentos junto a los .exe de publish\ (64 bits) y publish\32bits\ (32 bits), escribe en cada carpeta FIRMA.txt, con la huella
SHA-256 de cada archivo y la firma, y crea los ZIP. La clave privada está en el almacén de claves del usuario de Windows y no se puede sacar de él.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\New-Release.ps1 -Version 3.35.0

.EXAMPLE
powershell -ExecutionPolicy Bypass -File tools\New-Release.ps1 -CreateKey
Crea la clave, si no existe, y escribe la parte pública, que va en ReleaseList.PublicKey.
#>
param([string]$Version, [switch]$CreateKey)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Core, System.IO.Compression, System.IO.Compression.FileSystem
$keyName = 'WinMessages-Firma'
$root = Split-Path $PSScriptRoot
$exists = [Security.Cryptography.CngKey]::Exists($keyName)

if ($CreateKey -and -not $exists) {
    $options = New-Object Security.Cryptography.CngKeyCreationParameters
    $options.ExportPolicy = [Security.Cryptography.CngExportPolicies]::None
    $options.KeyUsage = [Security.Cryptography.CngKeyUsages]::Signing
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, $keyName, $options)
} elseif ($exists) {
    $key = [Security.Cryptography.CngKey]::Open($keyName)
} else {
    throw "No existe la clave de firma en este usuario de Windows. Usa -CreateKey: las copias antiguas no reconoceran las versiones nuevas."
}

# Sin la cabecera de 8 bytes quedan los dos numeros de la clave publica.
$blob = $key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
$public = [Convert]::ToBase64String($blob, 8, 64)
if ($CreateKey) { $public; return }

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Falta -Version, como 3.35.0.' }
$source = [IO.File]::ReadAllText("$root\src\WinMessages.Core\ReleaseList.cs")
if (-not $source.Contains("`"$public`"")) { throw 'La clave publica del programa no es la de este equipo: nadie reconoceria la firma.' }

$programs = 'WinMessages.App.exe', 'winmessages.exe'
$documents = 'LEEME.txt', 'README.txt', 'LICENCIAS.txt', 'Guia-WinMessages.pdf', 'Guide-WinMessages.pdf'
$names = $programs + $documents + 'idiomas/en.json', 'idiomas/TRANSLATE.txt', 'perfiles/PERFILES.txt'
$signer = New-Object Security.Cryptography.ECDsaCng $key
$signer.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256

foreach ($bits in '64bits', '32bits') {
    $folder = if ($bits -eq '64bits') { "$root\publish" } else { "$root\publish\32bits" }
    foreach ($program in $programs) {
        $found = (Get-Item "$folder\$program").VersionInfo.ProductVersion
        if ($found -ne $Version) { throw "$bits\$program es la version $found." }
    }

    $zip = "$root\publish\WinMessages-$Version-$bits.zip"
    if (Test-Path $zip) { throw "Ya existe $zip." }

    New-Item -ItemType Directory -Force "$folder\idiomas", "$folder\perfiles" | Out-Null
    foreach ($document in $documents) { Copy-Item "$root\docs\$document" $folder -Force }
    Copy-Item "$root\src\WinMessages.Core\en.json", "$root\docs\TRANSLATE.txt" "$folder\idiomas" -Force
    Copy-Item "$root\docs\PERFILES.txt" "$folder\perfiles" -Force

    # Con el formato de sha256sum y saltos de linea de Unix: se firma exactamente este texto.
    $text = "WinMessages $Version $bits`n"
    foreach ($name in $names) { $text += (Get-FileHash "$folder\$name" -Algorithm SHA256).Hash.ToLowerInvariant() + " *$name`n" }
    $signature = [Convert]::ToBase64String($signer.SignData([Text.Encoding]::ASCII.GetBytes($text)))
    [IO.File]::WriteAllText("$folder\FIRMA.txt", $text + "Signature: $signature`n", [Text.Encoding]::ASCII)

    # Solo lo firmado: sin los idiomas ni los perfiles que haya escrito el usuario en su copia.
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $names + 'FIRMA.txt') { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, "$folder\$name", $name) }
    } finally { $archive.Dispose() }
    "$zip"
}
