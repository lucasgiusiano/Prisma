using System.Globalization;
using Prisma.Core.Settings;

namespace Prisma.Core.Brightness;

public static class BrightnessSchedule
{
    /// <summary>Entrada vigente a la hora dada (la última cuyo horario ya pasó; si ninguna, la última del día anterior).</summary>
    public static BrightnessScheduleEntry? ActiveAt(IEnumerable<BrightnessScheduleEntry> entries, TimeOnly now)
    {
        var parsed = entries
            .Select(e => (Entry: e, Ok: TimeOnly.TryParseExact(e.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t), Time: t))
            .Where(x => x.Ok && !string.IsNullOrWhiteSpace(x.Entry.Preset))
            .OrderBy(x => x.Time)
            .ToList();

        if (parsed.Count == 0) return null;
        var past = parsed.LastOrDefault(x => x.Time <= now);
        return (past.Entry ?? parsed[^1].Entry);
    }
}
