using System.Diagnostics;
using System.Runtime.InteropServices;
using WinMessages.Core;

namespace WinMessages.App;

/// <summary>
/// Pide a Windows la lista de procesos con sus contadores, aprobado por el usuario. No abre ni cambia ningún proceso.
/// Es la única vía para saber quién lee del disco lo que no está en la RAM sin ser administrador.
/// </summary>
public sealed class PagingReader
{
    private const int ProcessList = 5;
    private const int TooSmall = unchecked((int)0xC0000004);
    private const int MaxSize = 64 << 20;

    private static readonly long OwnStart = GetOwnStart();

    // Fijo en la memoria, porque los nombres vienen como direcciones, y siempre el mismo, para no pedir otro cada 2 segundos.
    private byte[] buffer = [];

    /// <returns><c>null</c> si Windows no la da o no tiene la forma esperada.</returns>
    public IReadOnlyList<PagingCounter>? Read()
    {
        try
        {
            int status;
            while ((status = NtQuerySystemInformation(ProcessList, Address, buffer.Length, out var needed)) == TooSmall && needed < MaxSize)
            {
                // Con margen, por si se abre algún proceso entre medias.
                buffer = GC.AllocateUninitializedArray<byte>(needed + (256 << 10), pinned: true);
            }

            var counters = status == 0 ? PagingParser.Parse(buffer, (long)(nuint)Address, nint.Size) : [];
            return PagingParser.IsPlausible(counters, Environment.ProcessId, OwnStart) ? counters : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private nint Address => buffer.Length == 0 ? 0 : Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0);

    private static long GetOwnStart()
    {
        using var own = Process.GetCurrentProcess();
        return own.StartTime.ToFileTimeUtc();
    }

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQuerySystemInformation(int kind, nint data, int size, out int needed);
}
