using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinMessages.Core;

/// <summary>Ruta verdadera de una carpeta, sin enlaces, unidades virtuales ni nombres cortos.</summary>
internal static class FinalPath
{
    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000; // necesario para abrir carpetas

    /// <exception cref="IOException">No se puede averiguar.</exception>
    public static string OfFolder(string folder)
    {
        // Acceso 0: solo se consulta, no se lee ni se escribe.
        using var handle = CreateFileW(folder, 0, ShareAll, 0, OpenExisting, BackupSemantics, 0);
        if (handle.IsInvalid)
        {
            throw Failure(folder);
        }

        var buffer = new char[32768];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        return length == 0 || length >= buffer.Length
            ? throw Failure(folder)
            : Simplify(new string(buffer, 0, (int)length));
    }

    private static string Simplify(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
        : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
        : path;

    private static IOException Failure(string folder) =>
        new(Tr($"No se puede comprobar la carpeta \"{folder}\": {new Win32Exception(Marshal.GetLastPInvokeError()).Message}"));

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
