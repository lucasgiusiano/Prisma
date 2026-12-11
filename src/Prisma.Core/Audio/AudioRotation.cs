namespace Prisma.Core.Audio;

/// <summary>Dirección del audio. Los valores coinciden con EDataFlow de Core Audio.</summary>
public enum AudioFlow
{
    Playback = 0,
    Recording = 1,
}

/// <summary>Cálculo puro del "siguiente dispositivo" de la rotación (sin COM, testeable).</summary>
public static class AudioRotation
{
    /// <summary>Id virtual del paso "Silencio": va siempre al final de la rotación.</summary>
    public const string MuteStepId = "prisma:mute";

    /// <summary>
    /// Devuelve el próximo id de la rotación partiendo de <paramref name="current"/>, o null si no hay candidatos.
    /// Si el actual no está en la rotación se va al primero (o al último, hacia atrás). Si el actual está en la
    /// rotación pero no disponible, se avanza desde su posición. Con un solo candidato devuelve ese mismo.
    /// </summary>
    public static string? Next(IReadOnlyList<string> rotation, string? current, int direction,
                               Func<string, bool> isAvailable, bool includeMuteStep)
    {
        var full = rotation.Where(id => id != MuteStepId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (includeMuteStep) full.Add(MuteStepId);
        bool Available(string id) => id == MuteStepId || isAvailable(id);

        if (!full.Any(Available)) return null;
        var step = direction < 0 ? -1 : 1;

        var start = current is null ? -1 : full.FindIndex(id => string.Equals(id, current, StringComparison.OrdinalIgnoreCase));
        if (start < 0)
            return step > 0 ? full.First(Available) : full.Last(Available);

        for (var i = 1; i <= full.Count; i++)
        {
            var candidate = full[((start + step * i) % full.Count + full.Count) % full.Count];
            if (Available(candidate)) return candidate;
        }
        return null;
    }
}
