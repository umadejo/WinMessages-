using System.IO;
using WinMessages.Core;

namespace WinMessages.App;

public interface IPowerStore
{
    PowerMemory Load();

    /// <summary>Crea un plan de WinMessages copiando uno del usuario, le pone los valores y lo activa. Sustituye al que hubiera.</summary>
    /// <param name="source">Plan del usuario que se copia y al que se vuelve después.</param>
    void Apply(Guid source, string name, IReadOnlyDictionary<string, uint> values);

    /// <summary>Activa un plan del usuario. El de WinMessages se conserva.</summary>
    void Return(Guid plan);

    /// <summary>Borra los planes de WinMessages. Si uno está activo, antes activa el del usuario.</summary>
    void Remove(Guid plan);
}

/// <summary>
/// Aplica y deshace los perfiles, aprobado por el usuario. Solo crea, cambia y borra planes de WinMessages, que anota en un archivo propio.
/// Los del usuario solo se copian o se activan. Nunca lo hace como administrador.
/// </summary>
public sealed class PowerStore(IPowerReader reader, IPowerWriter writer, string? folder = null) : IPowerStore
{
    private const long MaxSize = 10_000;

    private readonly string folder = folder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinMessages", "Perfiles");

    private string MemoryPath => Path.Combine(folder, "plan-anterior.txt");

    public PowerMemory Load() => File.Exists(MemoryPath) && new FileInfo(MemoryPath).Length <= MaxSize ? PowerMemory.Parse(File.ReadLines(MemoryPath)) : PowerMemory.Empty;

    public void Apply(Guid source, string name, IReadOnlyDictionary<string, uint> values)
    {
        ThrowIfElevated();
        var memory = Load();
        var plans = reader.Read().Plans;
        ThrowIfNotUsers(source, plans, memory);
        var old = FindOwn(plans, memory);

        var created = writer.Duplicate(source);
        try
        {
            // Lo primero: si algo se corta a medias, así se sabe que el plan es nuestro.
            Save(new PowerMemory(source, [.. old, created]));
            writer.Rename(created, PowerMemory.Prefix + name);
            foreach (var setting in PowerSettings.All.Where(setting => values.ContainsKey(setting.Key)))
            {
                writer.Write(created, setting, values[setting.Key]);
            }

            // Un plan que no se reconoce como propio no se podría quitar después.
            if (reader.Read().Plans.FirstOrDefault(plan => plan.Id == created) is not { } copy || !new PowerMemory(source, [created]).Owns(copy))
            {
                throw new InvalidOperationException(Tr("Windows no ha guardado el plan nuevo."));
            }

            writer.Activate(created);
        }
        catch
        {
            // Todo queda como estaba. Si algo de esto falla, interesa el primer error.
            Undo(created, source, memory);
            throw;
        }

        DeleteOwn(old, source, keep: created);
    }

    public void Return(Guid plan)
    {
        ThrowIfElevated();
        ThrowIfNotUsers(plan, reader.Read().Plans, Load());
        writer.Activate(plan);
    }

    public void Remove(Guid plan)
    {
        ThrowIfElevated();
        var memory = Load();
        var plans = reader.Read().Plans;
        var own = FindOwn(plans, memory);
        if (plans.Any(item => item.IsActive && own.Contains(item.Id)))
        {
            ThrowIfNotUsers(plan, plans, memory);
            writer.Activate(plan);
        }

        DeleteOwn(own, memory.Previous, keep: null);
    }

    // Si el plan nuevo no se puede borrar, sigue anotado para poder quitarlo después.
    private void Undo(Guid created, Guid source, PowerMemory memory)
    {
        var left = memory;
        try
        {
            writer.Delete(created);
        }
        catch (Exception)
        {
            left = new PowerMemory(source, [.. memory.Own, created]);
        }

        try
        {
            Save(left);
        }
        catch (Exception)
        {
            // Queda lo anotado al crearlo. Un plan que ya no existe no molesta.
        }
    }

    // Se borra de uno en uno y se anota lo que queda, por si alguno falla.
    private void DeleteOwn(IReadOnlyList<Guid> own, Guid? previous, Guid? keep)
    {
        var left = own.ToList();
        try
        {
            foreach (var plan in own)
            {
                writer.Delete(plan);
                left.Remove(plan);
            }
        }
        finally
        {
            Save(new PowerMemory(previous, keep is { } kept ? [.. left, kept] : left));
        }
    }

    private static IReadOnlyList<Guid> FindOwn(IReadOnlyList<PowerPlan> plans, PowerMemory memory) => [.. plans.Where(memory.Owns).Select(plan => plan.Id)];

    private static void ThrowIfNotUsers(Guid plan, IReadOnlyList<PowerPlan> plans, PowerMemory memory)
    {
        if (plans.FirstOrDefault(item => item.Id == plan) is not { } found || memory.Owns(found))
        {
            throw new InvalidOperationException(Tr("Ese plan ya no existe. Pulsa Actualizar."));
        }
    }

    private void Save(PowerMemory memory)
    {
        Directory.CreateDirectory(folder);
        ExportFile.WriteLines(MemoryPath, memory.Format());
    }

    private static void ThrowIfElevated()
    {
        if (Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException(Tr("Como administrador no se cambian los planes de energía."));
        }
    }
}
