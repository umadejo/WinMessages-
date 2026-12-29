using System.Text;

namespace WinMessages.Core;

/// <summary>Plan de energía de Windows. Un ajuste que falta es que Windows no lo da.</summary>
/// <param name="Plugged">Valores con el equipo enchufado.</param>
/// <param name="Battery">Valores con la batería.</param>
public sealed record PowerPlan(Guid Id, string Name, bool IsActive, IReadOnlyDictionary<string, uint> Plugged, IReadOnlyDictionary<string, uint> Battery);

public sealed record PowerSnapshot(DateTime Time, bool HasBattery, IReadOnlyList<PowerPlan> Plans);

/// <param name="Differs">El valor no es el del plan activo.</param>
public sealed record PowerCell(string Text, bool Differs);

/// <summary>Un ajuste, con su valor en cada plan.</summary>
public sealed record PowerRow(string Key, string Name, string Meaning, IReadOnlyList<PowerCell> Values);

/// <summary>Un ajuste, ahora y con un perfil.</summary>
public sealed record ProfileRow(string Key, string Name, string Now, string Then, string Effect, bool Changes);

/// <summary>Compara los planes de energía del equipo entre sí y con los perfiles.</summary>
/// <param name="Plans">El activo, primero.</param>
/// <param name="Own">Los que ha creado WinMessages.</param>
/// <param name="Base">Plan del usuario del que parte un perfil, y al que se vuelve.</param>
/// <param name="Rows">Con los valores en el mismo orden que los planes.</param>
public sealed record PowerReport(IReadOnlyList<PowerPlan> Plans, IReadOnlyList<PowerRow> Rows, IReadOnlyList<PowerPlan> Own, PowerPlan? Base)
{
    // El identificador de «Equilibrado» es el mismo en todos los Windows.
    private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    public bool IsOwnActive => Own.Any(plan => plan.IsActive);

    public PowerPlan? Active => Plans.FirstOrDefault(plan => plan.IsActive);

    public static PowerReport Create(PowerSnapshot snapshot, bool onBattery, PowerMemory? memory = null)
    {
        PowerPlan[] plans = [.. snapshot.Plans.Select(plan => plan with { Name = CleanName(plan) })
            .OrderByDescending(plan => plan.IsActive).ThenBy(plan => plan.Name, StringComparer.CurrentCulture)];
        var active = plans.FirstOrDefault(plan => plan.IsActive);

        // Con el nombre tal cual: el que se enseña puede estar recortado.
        var own = snapshot.Plans.Where((memory ?? PowerMemory.Empty).Owns).Select(plan => plan.Id).ToHashSet();
        var users = plans.Where(plan => !own.Contains(plan.Id)).ToList();
        var source = users.Find(plan => plan.IsActive) ?? (active is null ? null : users.Find(plan => plan.Id == memory?.Previous) ?? users.Find(plan => plan.Id == Balanced) ?? users.FirstOrDefault());
        return new PowerReport(plans, [.. PowerSettings.All.Select(setting =>
        {
            var reference = active is null ? null : Find(active, setting, onBattery);
            return new PowerRow(setting.Key, setting.Name, setting.Meaning, [.. plans.Select(plan =>
            {
                var value = Find(plan, setting, onBattery);
                return new PowerCell(setting.Format(value), active is not null && value != reference);
            })]);
        })], [.. plans.Where(plan => own.Contains(plan.Id))], source);
    }

    /// <summary>Qué cambiaría un perfil, con el equipo enchufado. Lo que el perfil no dice queda como en el plan del usuario.</summary>
    public IReadOnlyList<ProfileRow> Compare(PowerProfile profile) => [.. PowerSettings.All.Select(setting =>
    {
        var now = Active is { } active ? Find(active, setting, onBattery: false) : null;
        uint? then = profile.Values.TryGetValue(setting.Key, out var value) ? value : Base is null ? null : Find(Base, setting, onBattery: false);
        return now is null || then is null ? new ProfileRow(setting.Key, setting.Name, setting.Format(now), Tr("No lo toca"), now is null ? Tr("Windows no da este ajuste en tu equipo.") : "", false)
            : !profile.Values.ContainsKey(setting.Key) && now == then ? new ProfileRow(setting.Key, setting.Name, setting.Format(now), Tr("No lo toca"), "", false)
            : new ProfileRow(setting.Key, setting.Name, setting.Format(now), setting.Format(then), now == then ? Tr("Ya está así.") : setting.DescribeChange(now.Value, then.Value), now != then);
    })];

    /// <summary>Por qué no se puede aplicar un perfil a este equipo, o vacío.</summary>
    public string FindProblem(PowerProfile profile)
    {
        uint? Get(string key) => profile.Values.TryGetValue(key, out var value) ? value : Base?.Plugged.TryGetValue(key, out value) == true ? value : null;
        return Get(PowerSettings.MinSpeed) > Get(PowerSettings.MaxSpeed)
            ? Tr("No se puede aplicar: con tu plan actual, el mínimo del procesador sería mayor que su máximo. Añade los dos al perfil.")
            : "";
    }

    /// <summary>Pregunta antes de aplicar un perfil, con todo lo que cambia.</summary>
    public (string Title, string Text) AskApply(PowerProfile profile)
    {
        var known = PowerProfile.All.FirstOrDefault(item => item.Key == profile.Key) ?? profile;
        var changes = string.Join('\n', Compare(profile).Where(row => row.Changes).Select(row => $"- {row.Name}: {row.Now} → {row.Then}"));
        return (Tr("Aplicar perfil"),
            Tr($"Se crea un plan de energía nuevo, «{PowerMemory.Prefix}{known.Label}», copia de tu plan {Base?.Name}, y se pone en marcha. Con el equipo enchufado cambia esto:\n\n{changes}\n\n")
                + (Own.Count > 0 ? Tr("Sustituye al plan de WinMessages que ya hay. ") : "")
                + Tr($"Tu plan {Base?.Name} no se modifica: puedes volver a él cuando quieras.\n\n¿Aplico el perfil?"));
    }

    public (string Title, string Text) AskReturn() => (Tr("Volver al plan anterior"),
        Tr($"Se pone en marcha tu plan {Base?.Name}. El de WinMessages se queda guardado, sin usarse.\n\n¿Vuelvo a tu plan?"));

    public (string Title, string Text) AskRemove() => (Tr("Quitar el plan de WinMessages"),
        (IsOwnActive ? Tr($"Se pone en marcha tu plan {Base?.Name} y se borra el de WinMessages.") : Tr("Se borra el plan de WinMessages, que ahora no se usa."))
            + Tr("\n\nTus planes no se tocan.\n\n¿Lo quito?"));

    /// <summary>Cuántos ajustes cambiaría.</summary>
    public string Summarize(IReadOnlyList<ProfileRow> rows)
    {
        if (Active is null)
        {
            return Tr("Windows no dice qué plan está activo: no se puede comparar.");
        }

        return rows.Count(row => row.Changes) switch
        {
            0 => Tr($"No cambiaría nada: tu plan activo, {Active.Name}, ya está así."),
            1 => Tr($"Cambiaría 1 ajuste de tu plan activo, {Active.Name}."),
            var count => Tr($"Cambiaría {count} ajustes de tu plan activo, {Active.Name}."),
        };
    }

    public string ToText()
    {
        var text = new StringBuilder();
        foreach (var row in Rows)
        {
            text.AppendLine(row.Name).AppendLine($"  {row.Meaning}");
            for (var index = 0; index < Plans.Count; index++)
            {
                text.AppendLine($"  {Title(Plans[index])}: {row.Values[index].Text}");
            }

            text.AppendLine();
        }

        return text.AppendLine(Tr($"Fuente: {PowerSettings.Source}")).ToString();
    }

    /// <summary>Nombre de un plan, con la marca del activo.</summary>
    public static string Title(PowerPlan plan) => plan.IsActive ? Tr($"{plan.Name} (activo)") : plan.Name;

    // El nombre lo pone quien crea el plan: es texto no fiable.
    private static string CleanName(PowerPlan plan)
    {
        var name = LineFormatter.ToSingleLine(plan.Name);
        return name.Length switch { 0 => Tr("Plan sin nombre"), > 60 => name[..60] + "…", _ => name };
    }

    private static uint? Find(PowerPlan plan, PowerSetting setting, bool onBattery) =>
        (onBattery ? plan.Battery : plan.Plugged).TryGetValue(setting.Key, out var value) ? value : null;
}
