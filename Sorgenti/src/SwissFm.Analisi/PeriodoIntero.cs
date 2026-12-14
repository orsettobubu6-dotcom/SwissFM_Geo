using System.Globalization;

namespace SwissFm.Analisi;

/// <summary>
/// v0.4.41 (design 23.10, point 1) · The rule «the same whole period» of «bilancio v1» and «coerenza v1». PURE. «totali v1» measures the coverage of a counter on its USEFUL period
/// (from its first reading or its «in servizio dal»), so a counter that begins in the middle of a day is «calcolabile» with 100 % coverage: fine for its own total, wrong to subtract
/// from, or to compare with, the whole day of another sensor. Here a counter whose useful period begins later than the start of the calendar period by more than 2·T (the declared
/// tolerance of its expected interval: its first reading may come that late after the border) is NOT fit for a balance or a comparison of that period. The end needs no rule: the useful
/// period always ends at the border or at now, the same for every sensor, and an end that is not covered is already a hole of «copertura v1». «totali v1» itself does not change.
/// </summary>
public static class PeriodoIntero
{
    /// <summary>True when the counter covers the start of the period: its useful period begins at most 2·T after it. A total that is not computable is not judged here.</summary>
    public static bool CopreLInizio(TotalePeriodo p, int intervalloSecondi)
        => !p.Calcolabile || p.UtileDaUtc <= p.DaUtc.AddSeconds((long)intervalloSecondi * Regole.FattoreTolleranza);

    /// <summary>«12:00 del 02.12.2026» in the zone (UTC when none is given; the sentence then says it).</summary>
    public static string Istante(DateTime utc, TimeZoneInfo? fuso)
    {
        var t = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var local = fuso is null ? t : TimeZoneInfo.ConvertTimeFromUtc(t, fuso);
        return local.ToString("HH:mm", CultureInfo.InvariantCulture) + (fuso is null ? " UTC" : "") + " del " + local.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>The sentence of a counter that begins late: «il contatore «X» ha letture solo dalle 12:00 del 02.12.2026: non copre tutto il periodo».</summary>
    public static string Frase(string codice, TotalePeriodo p, TimeZoneInfo? fuso) => FraseDi("il contatore «" + codice + "»", p, fuso);
    /// <summary>The same sentence for any subject («il contatore dello stesso circuito»).</summary>
    public static string FraseDi(string chi, TotalePeriodo p, TimeZoneInfo? fuso) => chi + " ha letture solo dalle " + Istante(p.UtileDaUtc, fuso) + ": non copre tutto il periodo";
}
