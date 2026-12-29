using System.Runtime.InteropServices;

namespace WinMessages.App;

/// <summary>Pregunta cuánto espacio queda en una carpeta. .NET solo lo dice de las unidades con letra, no de las de red.</summary>
public static class FolderSpace
{
    /// <returns>Bytes que puede usar este usuario, o <c>null</c> si no se sabe.</returns>
    public static long? Read(string folder) =>
        GetDiskFreeSpaceExW(folder.TrimEnd('\\') + "\\", out var free, out _, out _) ? (long)Math.Min(free, long.MaxValue) : null;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetDiskFreeSpaceExW(string folder, out ulong free, out ulong total, out ulong allFree);
}
