using System.Globalization;
using Prisma.Core.Settings;

namespace Prisma.Core.Brightness;

/// <summary>Una ejecución concreta de un horario (la entrada y el momento en que le tocó o le toca).</summary>
public sealed record ScheduleOccurrence(BrightnessScheduleEntry Entry, DateTime At)
{
    /// <summary>Clave única de esta ejecución: sirve para no volver a aplicar la misma.</summary>
    public string Key => $"{Entry.Id}|{At:yyyy-MM-ddTHH:mm}";
}

public static class BrightnessSchedule
{
    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Activo, con hora válida y con algo para aplicar.</summary>
    public static bool IsUsable(BrightnessScheduleEntry e) =>
        e.Enabled && TryParseTime(e.Time, out _) &&
        (e.Target == ScheduleTarget.Preset ? !string.IsNullOrWhiteSpace(e.Preset) : e.HasValues());

    /// <summary>Horario vigente: la última ejecución que ya pasó (mirando hasta una semana atrás).</summary>
    public static ScheduleOccurrence? ActiveAt(IEnumerable<BrightnessScheduleEntry> entries, DateTime now)
    {
        ScheduleOccurrence? best = null;
        foreach (var e in entries.Where(IsUsable))
        {
            TryParseTime(e.Time, out var t);
            for (var d = 0; d <= 7; d++)
            {
                var at = now.Date.AddDays(-d) + t.ToTimeSpan();
                if (at > now || !e.RunsOn(at.DayOfWeek)) continue;
                if (best is null || at > best.At) best = new(e, at);
                break;
            }
        }
        return best;
    }

    /// <summary>Próxima ejecución después de <paramref name="now"/>.</summary>
    public static ScheduleOccurrence? NextAfter(IEnumerable<BrightnessScheduleEntry> entries, DateTime now)
    {
        ScheduleOccurrence? best = null;
        foreach (var e in entries.Where(IsUsable))
        {
            TryParseTime(e.Time, out var t);
            for (var d = 0; d <= 7; d++)
            {
                var at = now.Date.AddDays(d) + t.ToTimeSpan();
                if (at <= now || !e.RunsOn(at.DayOfWeek)) continue;
                if (best is null || at < best.At) best = new(e, at);
                break;
            }
        }
        return best;
    }

    private static readonly string[] Short = ["Dom", "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb"];

    public static string DescribeDays(IReadOnlyCollection<DayOfWeek> days)
    {
        var set = days.ToHashSet();
        if (set.Count is 0 or 7) return "Todos los días";
        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        if (set.Count == 5 && weekdays.All(set.Contains)) return "Lunes a viernes";
        if (set.Count == 2 && set.Contains(DayOfWeek.Saturday) && set.Contains(DayOfWeek.Sunday)) return "Fines de semana";
        // Orden de lunes a domingo.
        return string.Join(", ", set.OrderBy(d => ((int)d + 6) % 7).Select(d => Short[(int)d]));
    }
}
