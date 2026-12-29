using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using WinMessages.Core;

namespace WinMessages.App;

public interface IProcessStateReader
{
    ProcessStateSnapshot Read();
}

/// <summary>
/// Busca los procesos terminados que Windows conserva, quién los retiene y los que están parados, aprobado por el usuario.
/// Abre los procesos solo para leer su nombre, sus fechas y su código de salida. No cierra, para ni cambia ninguno.
/// </summary>
public sealed class ProcessStateReader : IProcessStateReader
{
    // Preguntar datos básicos. No deja leer la memoria ni cambiar nada.
    private const uint Look = 0x1000;
    private const uint LookThread = 0x0800;

    // Copiar una referencia de un programa del usuario, para ver a qué proceso apunta.
    private const uint Copy = 0x0040;

    private const int ReferenceQuestion = 64;
    private const int TooSmall = unchecked((int)0xC0000004);
    private const int MaxSize = 256 << 20;
    private const int AccessDenied = 5;

    // Los números de proceso son múltiplos de 4 y se reutilizan. Con esto se llega a unos 500.000 procesos.
    private const int MaxId = 2_000_000;

    public ProcessStateSnapshot Read()
    {
        // Ya no salen en la lista de procesos: se prueba número a número y quedan los que existen sin estar en ella.
        var before = ReadList();
        var (finished, denied) = FindFinished(before);
        var after = ReadList();

        var ended = finished.Where(process => !after.ContainsKey(process.Id)).ToList();
        var stuck = after.Values.Where(item => item.IsSuspended).Select(item => (item.Id, Kind: StuckKind.Suspended))

            // A los pocos segundos, Windows tapa la ventana bloqueada con una copia suya, que tampoco responde y es de dwm.
            .Concat(FindHung().Where(id => after.TryGetValue(id, out var item) && item.Name != "dwm").Select(id => (Id: id, Kind: StuckKind.NotResponding)))
            .Concat(finished.Where(process => after.TryGetValue(process.Id, out var item) && item.Threads == 0).Select(process => (process.Id, Kind: StuckKind.Closing)))
            .Where(item => after.ContainsKey(item.Id) && item.Id != Environment.ProcessId)
            .DistinctBy(item => item.Id)
            .Select(item => new StuckProcess(item.Id, after[item.Id].Name, FindPath(item.Id), item.Kind))
            .ToList();
        return new(DateTime.Now, after.Count, ended, denied.Count(id => !after.ContainsKey(id)), FindHolders([.. ended.Select(process => process.Id)], after), stuck);
    }

    private sealed record Item(int Id, string Name, int Threads, bool IsSuspended);

    private static Dictionary<int, Item> ReadList()
    {
        var items = new Dictionary<int, Item>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                // El estado de los hilos viene en la misma lista: no se abre ninguno.
                var threads = process.Threads.Cast<ProcessThread>().ToList();
                items[process.Id] = new(process.Id, process.ProcessName, threads.Count,
                    process.Id > 4 && threads.Count > 0 && threads.TrueForAll(thread => thread.ThreadState == System.Diagnostics.ThreadState.Wait && thread.WaitReason == ThreadWaitReason.Suspended));
            }
        }

        return items;
    }

    private static (List<EndedProcess> Finished, List<int> Denied) FindFinished(Dictionary<int, Item> running)
    {
        var finished = new List<EndedProcess>();
        var denied = new List<int>();
        for (var id = 4; id < MaxId; id += 4)
        {
            var process = OpenProcess(Look, false, id);
            if (process == 0)
            {
                // Si no existiera, el error sería otro.
                if (Marshal.GetLastPInvokeError() == AccessDenied && !running.ContainsKey(id))
                {
                    denied.Add(id);
                }

                continue;
            }

            try
            {
                if (GetProcessTimes(process, out _, out var end, out _, out _) && end != 0 && GetExitCodeProcess(process, out var code))
                {
                    finished.Add(new(id, GetPath(process), end, code));
                }
            }
            finally
            {
                CloseHandle(process);
            }
        }

        return (finished, denied);
    }

    /// <returns><c>null</c> si Windows no da la lista. Como administrador no se mira: solo se aprobó para los programas del usuario.</returns>
    private static List<ProcessHolder>? FindHolders(HashSet<int> ended, Dictionary<int, Item> running)
    {
        if (Environment.IsPrivilegedProcess)
        {
            return null;
        }

        // Sin terminados no hay nada que buscar, y son miles de referencias.
        if (ended.Count == 0)
        {
            return [];
        }

        var owners = new Dictionary<int, nint>();
        try
        {
            var holders = new HashSet<ProcessHolder>();
            foreach (var reference in ReadReferences())
            {
                if (!owners.TryGetValue(reference.Owner, out var owner))
                {
                    // Los de Windows, los de otro usuario y los que tienen más permisos no se dejan.
                    owners[reference.Owner] = owner = running.ContainsKey(reference.Owner) ? OpenProcess(Copy, false, reference.Owner) : 0;
                }

                if (owner != 0 && GetTarget(owner, reference) is var target && ended.Contains(target))
                {
                    holders.Add(new(reference.Owner, running[reference.Owner].Name, target));
                }
            }

            return [.. holders];
        }
        catch (Exception error) when (error is InvalidDataException or Win32Exception)
        {
            return null;
        }
        finally
        {
            foreach (var owner in owners.Values.Where(owner => owner != 0))
            {
                CloseHandle(owner);
            }
        }
    }

    /// <summary>Las que apuntan a un proceso o a uno de sus hilos: cualquiera de las dos lo retiene.</summary>
    private static IReadOnlyList<OpenReference> ReadReferences()
    {
        // Las propias dicen qué número tiene cada tipo en esta versión de Windows.
        var process = OpenProcess(Look, false, Environment.ProcessId);
        var thread = OpenThread(LookThread, false, GetCurrentThreadId());
        try
        {
            if (process == 0 || thread == 0)
            {
                throw new Win32Exception();
            }

            var buffer = GC.AllocateUninitializedArray<byte>(8 << 20, pinned: true);
            int status;
            while ((status = NtQuerySystemInformation(ReferenceQuestion, Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), buffer.Length, out var needed)) == TooSmall && needed < MaxSize)
            {
                // Con margen, porque cambian todo el tiempo.
                buffer = GC.AllocateUninitializedArray<byte>(Math.Max(needed, buffer.Length) + (1 << 20), pinned: true);
            }

            return status == 0 ? ReferenceList.Find(buffer, Environment.ProcessId, process, thread, nint.Size)
                : throw new InvalidDataException(Tr("Windows no da la lista de referencias."));
        }
        finally
        {
            CloseHandle(process);
            CloseHandle(thread);
        }
    }

    /// <returns>El proceso al que apunta, o 0.</returns>
    private static int GetTarget(nint owner, OpenReference reference)
    {
        // Se copia aquí con el permiso de mirar y se suelta enseguida. La del otro programa no se toca: el último 0 es no cerrarla.
        var isProcess = reference.Kind == ReferenceKind.Process;
        if (!DuplicateHandle(owner, (nint)reference.Handle, GetCurrentProcess(), out var copy, isProcess ? Look : LookThread, false, 0))
        {
            return 0;
        }

        var id = isProcess ? GetProcessId(copy) : GetProcessIdOfThread(copy);
        CloseHandle(copy);
        return id;
    }

    private static HashSet<int> FindHung()
    {
        var found = new HashSet<int>();
        EnumWindows(
            (window, _) =>
            {
                if (IsWindowVisible(window) && IsHungAppWindow(window) && GetWindowThreadProcessId(window, out var id) != 0)
                {
                    found.Add(id);
                }

                return true;
            },
            0);
        return found;
    }

    private static string FindPath(int id)
    {
        var process = OpenProcess(Look, false, id);
        if (process == 0)
        {
            return "";
        }

        try
        {
            return GetPath(process);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    // La función habitual falla en un proceso terminado. Esta no.
    private static string GetPath(nint process)
    {
        var text = new StringBuilder(2048);
        return K32GetProcessImageFileNameW(process, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherits, int id);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenThread(uint access, bool inherits, int id);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentThreadId();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetProcessTimes(nint process, out long start, out long end, out long system, out long user);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetExitCodeProcess(nint process, out int code);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int K32GetProcessImageFileNameW(nint process, StringBuilder path, int length);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetProcessId(nint process);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetProcessIdOfThread(nint thread);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool DuplicateHandle(nint owner, nint reference, nint target, out nint copy, uint access, bool inherits, uint options);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQuerySystemInformation(int kind, nint data, int size, out int needed);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnumWindows(WindowCallback callback, nint data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsHungAppWindow(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowThreadProcessId(nint window, out int id);
}
