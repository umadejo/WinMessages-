using System.Buffers.Binary;

namespace WinMessages.Core;

/// <summary>Un proceso que ya ha terminado y que Windows conserva porque otro programa mantiene una referencia a él.</summary>
/// <param name="Path">Como la da Windows, con el volumen delante: \Device\HarddiskVolume1\…</param>
/// <param name="End">Cuándo terminó, en UTC y en el formato de fecha de los archivos de Windows.</param>
public sealed record EndedProcess(int Id, string Path, long End, int ExitCode);

/// <summary>Un programa en marcha que retiene un proceso terminado.</summary>
public sealed record ProcessHolder(int Id, string Name, int EndedId);

public enum StuckKind
{
    /// <summary>Su ventana lleva varios segundos sin contestar a Windows.</summary>
    NotResponding,

    /// <summary>Todos sus hilos están parados a propósito.</summary>
    Suspended,

    /// <summary>Ha terminado, pero sigue en la lista de procesos.</summary>
    Closing,
}

public sealed record StuckProcess(int Id, string Name, string Path, StuckKind Kind);

/// <param name="Running">Procesos en marcha.</param>
/// <param name="Hidden">Procesos terminados de los que Windows no deja ver nada sin permisos.</param>
/// <param name="Holders"><c>null</c> si no se ha podido o no se debe mirar.</param>
public sealed record ProcessStateSnapshot(
    DateTime Time, int Running, IReadOnlyList<EndedProcess> Ended, int Hidden, IReadOnlyList<ProcessHolder>? Holders, IReadOnlyList<StuckProcess> Stuck);

public enum ReferenceKind
{
    Process,
    Thread,
}

/// <summary>Una referencia que un programa mantiene abierta. Los permisos significan cosas distintas en un proceso y en un hilo: hay que distinguirlos.</summary>
public readonly record struct OpenReference(int Owner, long Handle, ReferenceKind Kind);

/// <summary>
/// Interpreta la lista de referencias abiertas de Windows, que Microsoft apenas documenta:
/// ante cualquier cosa rara, <see cref="InvalidDataException"/>.
/// </summary>
public static class ReferenceList
{
    /// <param name="ownId">El programa que pregunta.</param>
    /// <param name="process">Referencia suya a un proceso y, en <paramref name="thread"/>, a un hilo. Dicen qué número tiene cada tipo, que cambia con la versión de Windows.</param>
    /// <returns>Todas las que apuntan a un proceso o a un hilo.</returns>
    public static IReadOnlyList<OpenReference> Find(ReadOnlySpan<byte> data, int ownId, long process, long thread, int pointerSize)
    {
        var size = pointerSize == 8 ? 40 : 28;
        var start = 2 * pointerSize;
        var count = data.Length < start ? -1 : ReadPointer(data, pointerSize);
        if (count < 0 || count > (data.Length - start) / size)
        {
            throw new InvalidDataException(Tr("La lista de referencias está cortada."));
        }

        var (processType, threadType) = (-1, -1);
        for (var index = 0; index < count && (processType < 0 || threadType < 0); index++)
        {
            var item = Read(data[(start + index * size)..], pointerSize);
            if (item.Owner == ownId)
            {
                processType = item.Handle == process ? item.Type : processType;
                threadType = item.Handle == thread ? item.Type : threadType;
            }
        }

        // Si no aparecen las propias, la lista no tiene la forma esperada.
        if (processType < 0 || threadType < 0 || processType == threadType)
        {
            throw new InvalidDataException(Tr("La lista de referencias no tiene la forma esperada."));
        }

        var found = new List<OpenReference>();
        for (var index = 0; index < count; index++)
        {
            var item = Read(data[(start + index * size)..], pointerSize);
            if (item.Type == processType || item.Type == threadType)
            {
                found.Add(new(item.Owner, item.Handle, item.Type == processType ? ReferenceKind.Process : ReferenceKind.Thread));
            }
        }

        return found;
    }

    private static (int Owner, long Handle, int Type) Read(ReadOnlySpan<byte> item, int pointerSize) => (
        (int)ReadPointer(item[pointerSize..], pointerSize),
        ReadPointer(item[(2 * pointerSize)..], pointerSize),
        BinaryPrimitives.ReadUInt16LittleEndian(item[(3 * pointerSize + 6)..]));

    private static long ReadPointer(ReadOnlySpan<byte> data, int pointerSize) =>
        pointerSize == 8 ? BinaryPrimitives.ReadInt64LittleEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);
}
