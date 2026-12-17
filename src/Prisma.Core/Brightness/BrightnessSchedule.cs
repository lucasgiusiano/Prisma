using Prisma.Core.Localization;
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

    /// <summary>Activo, con hora válida (o ubicación, si va con el sol) y con algo para aplicar.</summary>
    public static bool IsUsable(BrightnessScheduleEntry e, GeoPoint? where = null) =>
        e.Enabled &&
        (e.Anchor == ScheduleAnchor.Clock ? TryParseTime(e.Time, out _) : where is { IsValid: true }) &&
        (e.Target == ScheduleTarget.Preset ? !string.IsNullOrWhiteSpace(e.Preset) : e.HasValues());

    /// <summary>
    /// Momento en que el horario corre el día <paramref name="date"/>, o null si ese día no corre (día no
    /// marcado, o el sol no sale ni se pone). Los atados al sol se corren <see cref="BrightnessScheduleEntry.OffsetMinutes"/>.
    /// </summary>
    public static DateTime? OccurrenceOn(BrightnessScheduleEntry e, DateOnly date, GeoPoint? where = null, TimeZoneInfo? zone = null)
    {
        if (!e.RunsOn(date.DayOfWeek)) return null;
        if (e.Anchor == ScheduleAnchor.Clock)
            return TryParseTime(e.Time, out var t) ? date.ToDateTime(t) : null;
        if (where is not { IsValid: true } p || SunTimes.For(date, p, zone ?? TimeZoneInfo.Local) is not { } sun) return null;
        var at = (e.Anchor == ScheduleAnchor.Sunrise ? sun.Sunrise : sun.Sunset).AddMinutes(e.OffsetMinutes);
        // Sin segundos: la clave de la ejecución es por minuto.
        return new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0);
    }

    /// <summary>Horario vigente: la última ejecución que ya pasó (mirando hasta una semana atrás).</summary>
    public static ScheduleOccurrence? ActiveAt(IEnumerable<BrightnessScheduleEntry> entries, DateTime now, GeoPoint? where = null)
    {
        ScheduleOccurrence? best = null;
        var today = DateOnly.FromDateTime(now);
        foreach (var e in entries.Where(e => IsUsable(e, where)))
        {
            for (var d = 0; d <= 7; d++)
            {
                if (OccurrenceOn(e, today.AddDays(-d), where) is not { } at || at > now) continue;
                if (best is null || at > best.At) best = new(e, at);
                break;
            }
        }
        return best;
    }

    /// <summary>Próxima ejecución después de <paramref name="now"/>.</summary>
    public static ScheduleOccurrence? NextAfter(IEnumerable<BrightnessScheduleEntry> entries, DateTime now, GeoPoint? where = null)
    {
        ScheduleOccurrence? best = null;
        var today = DateOnly.FromDateTime(now);
        foreach (var e in entries.Where(e => IsUsable(e, where)))
        {
            for (var d = 0; d <= 7; d++)
            {
                if (OccurrenceOn(e, today.AddDays(d), where) is not { } at || at <= now) continue;
                if (best is null || at < best.At) best = new(e, at);
                break;
            }
        }
        return best;
    }

    /// <summary>Cuándo corre, para mostrar: "08:00", "Amanecer", "Atardecer −30 min".</summary>
    public static string TimeLabel(BrightnessScheduleEntry e)
    {
        if (e.Anchor == ScheduleAnchor.Clock) return e.Time;
        var name = e.Anchor == ScheduleAnchor.Sunrise ? L.T("Amanecer") : L.T("Atardecer");
        return e.OffsetMinutes == 0 ? name : $"{name} {(e.OffsetMinutes > 0 ? "+" : "−")}{Math.Abs(e.OffsetMinutes)} min";
    }

    /// <summary>Para ordenar la lista: la hora de hoy (los atados al sol, la de hoy si hay ubicación).</summary>
    public static TimeOnly SortKey(BrightnessScheduleEntry e, GeoPoint? where)
    {
        if (e.Anchor == ScheduleAnchor.Clock) return TryParseTime(e.Time, out var t) ? t : TimeOnly.MaxValue;
        var probe = new BrightnessScheduleEntry { Anchor = e.Anchor, OffsetMinutes = e.OffsetMinutes };
        return OccurrenceOn(probe, DateOnly.FromDateTime(DateTime.Now), where) is { } at
            ? TimeOnly.FromDateTime(at)
            : e.Anchor == ScheduleAnchor.Sunrise ? new TimeOnly(6, 0) : new TimeOnly(19, 0);
    }

    /// <summary>
    /// Nivel que coincide con el brillo actual (Id de monitor → 0-100), o null si se ajustó a mano.
    /// Tolera 1 punto por el redondeo del hardware. Si varios coinciden igual de bien, gana el primero
    /// de <paramref name="preferred"/>.
    /// </summary>
    public static BrightnessPreset? MatchPreset(IEnumerable<BrightnessPreset> presets, IReadOnlyDictionary<string, int> current, params string?[] preferred)
    {
        BrightnessPreset? best = null;
        var bestScore = (Diff: int.MaxValue, Rank: int.MaxValue);
        foreach (var p in presets)
        {
            var diffs = current.Where(m => p.ValueFor(m.Key) is not null).Select(m => Math.Abs(p.ValueFor(m.Key)!.Value - m.Value)).ToList();
            if (diffs.Count == 0 || diffs.Max() > 1) continue;
            var rank = Array.FindIndex(preferred, n => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            var score = (Diff: diffs.Sum(), Rank: rank < 0 ? int.MaxValue : rank);
            if (best is null || score.CompareTo(bestScore) < 0) (best, bestScore) = (p, score);
        }
        return best;
    }

    /// <summary>Aclaración del día respecto de hoy: "", " de ayer", " de mañana" o " del lunes".</summary>
    public static string DayHint(DateTime at, DateTime now) => (at.Date - now.Date).Days switch
    {
        0 => "",
        -1 => " " + L.T("de ayer"),
        1 => " " + L.T("de mañana"),
        _ => " " + L.F("del {0}", at.ToString("dddd", L.Culture)),
    };

    private static readonly string[] Short = ["Dom", "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb"];

    public static string DescribeDays(IReadOnlyCollection<DayOfWeek> days)
    {
        var set = days.ToHashSet();
        if (set.Count is 0 or 7) return L.T("Todos los días");
        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        if (set.Count == 5 && weekdays.All(set.Contains)) return L.T("Lunes a viernes");
        if (set.Count == 2 && set.Contains(DayOfWeek.Saturday) && set.Contains(DayOfWeek.Sunday)) return L.T("Fines de semana");
        // Orden de lunes a domingo.
        return string.Join(", ", set.OrderBy(d => ((int)d + 6) % 7).Select(d => L.Current == L.Base ? Short[(int)d] : L.Culture.DateTimeFormat.AbbreviatedDayNames[(int)d]));
    }
}
