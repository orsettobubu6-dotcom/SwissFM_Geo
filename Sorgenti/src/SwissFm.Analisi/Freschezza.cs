namespace SwissFm.Analisi;

/// <summary>v0.4.39 (design 21.4) · How fresh the latest reading of a sensor is, relative to its expected interval T.</summary>
public enum StatoFreschezza { Mai, SenzaUtilizzabili, OraNelFuturo, Aggiornato, InRitardo, MoltoInRitardo, Fermo }

/// <summary>«RitardoSecondi»: now minus the latest reading that is not rejected (negative when its time is in the future); null when there is none.</summary>
public readonly record struct RisultatoFreschezza(StatoFreschezza Stato, long? RitardoSecondi);

/// <summary>
/// v0.4.39 · «freschezza v1» (design 21.4). Pure: the clock is passed in. The delay d is now minus the latest reading that is NOT rejected:
/// d ≤ 2·T «aggiornato» (the tolerance of «copertura v1»: the same instant after which the sensor is «muto»), d ≤ 6·T «in ritardo», d ≤ 12·T «molto in ritardo»,
/// beyond «fermo». A reading more than 60 seconds ahead of now: «ora nel futuro». No reading at all: «mai»; only rejected readings: «senza utilizzabili».
/// </summary>
public static class Freschezza
{
    public const int FattoreAggiornato = Regole.FattoreTolleranza;
    public const int FattoreInRitardo = 6;
    public const int FattoreMoltoInRitardo = 12;
    /// <summary>A reading up to this many seconds ahead of now is not «in the future» (clocks are never exactly equal).</summary>
    public const int TolleranzaFuturoSecondi = 60;

    public static RisultatoFreschezza Calcola(DateTime? ultimaQualsiasi, DateTime? ultimaUtilizzabile, int intervalloSecondi, DateTime adesso)
    {
        if (ultimaQualsiasi is null && ultimaUtilizzabile is null) return new(StatoFreschezza.Mai, null);
        if (ultimaUtilizzabile is not DateTime v) return new(StatoFreschezza.SenzaUtilizzabili, null);
        long ticks = adesso.Ticks - v.Ticks, t = (long)intervalloSecondi * TimeSpan.TicksPerSecond;
        long seconds = ticks >= 0 ? ticks / TimeSpan.TicksPerSecond : -((-ticks) / TimeSpan.TicksPerSecond);
        if (ticks < -(long)TolleranzaFuturoSecondi * TimeSpan.TicksPerSecond) return new(StatoFreschezza.OraNelFuturo, seconds);
        var state = ticks <= FattoreAggiornato * t ? StatoFreschezza.Aggiornato : ticks <= FattoreInRitardo * t ? StatoFreschezza.InRitardo
            : ticks <= FattoreMoltoInRitardo * t ? StatoFreschezza.MoltoInRitardo : StatoFreschezza.Fermo;
        return new(state, seconds);
    }

    /// <summary>Stable names for the HTTP interface.</summary>
    public static string Codice(StatoFreschezza s) => s switch
    {
        StatoFreschezza.Mai => "MAI", StatoFreschezza.SenzaUtilizzabili => "SENZA_UTILIZZABILI", StatoFreschezza.OraNelFuturo => "ORA_NEL_FUTURO",
        StatoFreschezza.Aggiornato => "AGGIORNATO", StatoFreschezza.InRitardo => "IN_RITARDO", StatoFreschezza.MoltoInRitardo => "MOLTO_IN_RITARDO", _ => "FERMO"
    };

    /// <summary>The word shown next to the shape (one vocabulary, here).</summary>
    public static string Parola(StatoFreschezza s) => s switch
    {
        StatoFreschezza.Mai => "mai trasmesso", StatoFreschezza.SenzaUtilizzabili => "senza letture utilizzabili", StatoFreschezza.OraNelFuturo => "ora nel futuro",
        StatoFreschezza.Aggiornato => "aggiornato", StatoFreschezza.InRitardo => "in ritardo", StatoFreschezza.MoltoInRitardo => "molto in ritardo", _ => "fermo"
    };

    /// <summary>True when the sensor counts as transmitting in the summary line (the rule of v0.4.35: covered now by its latest usable reading).</summary>
    public static bool Trasmette(StatoFreschezza s) => s is StatoFreschezza.Aggiornato or StatoFreschezza.OraNelFuturo;
    /// <summary>
    /// v0.4.41 (design 23.4) · The three groups of the one-line summary of a zone: «aggiornato» (updated, or with the time in the future), «fermo» (stopped, or never
    /// transmitted), «in_ritardo» (everything else: late, very late, no usable reading). Decided here, once: the page only counts.
    /// </summary>
    public static string Gruppo(StatoFreschezza s) => s switch
    {
        StatoFreschezza.Aggiornato or StatoFreschezza.OraNelFuturo => "aggiornato",
        StatoFreschezza.Fermo or StatoFreschezza.Mai => "fermo",
        _ => "in_ritardo"
    };
}
