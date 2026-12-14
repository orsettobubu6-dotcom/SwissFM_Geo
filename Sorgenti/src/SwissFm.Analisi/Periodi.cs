namespace SwissFm.Analisi;

/// <summary>v0.4.39 (design 21.3) · Whole calendar days or months of the local zone.</summary>
public enum PassoPeriodo { Giorno, Mese }

/// <summary>One calendar day («aaaa-mm-gg») or month («aaaa-mm») of the local zone, with its two ends in UTC. A day of the change of the clock is 23 or 25 hours long.</summary>
public sealed record PeriodoCalendario(string Nome, DateTime DaUtc, DateTime AUtc)
{
    public long Secondi => Regole.Secondi(DaUtc, AUtc);
}

/// <summary>
/// v0.4.39 (design 21.3) · The calendar periods of a time zone that touch [da, a). Pure: the zone is passed in (the library never asks the system for it).
/// The periods are whole, in time order and contiguous (the end of one is the start of the next).
/// </summary>
public static class Periodi
{
    /// <summary>At most this many periods in one list (a guard: 366 days of a request, plus the months around them).</summary>
    public const int Massimo = 800;

    /// <summary>The UTC instant of the local midnight that starts «giorno» (only its date is used).</summary>
    public static DateTime MezzanotteUtc(DateTime giorno, TimeZoneInfo fuso)
    {
        var local = new DateTime(giorno.Year, giorno.Month, giorno.Day, 0, 0, 0, DateTimeKind.Unspecified);
        if (fuso.IsInvalidTime(local)) local = local.AddHours(1);   // a zone that changes the clock at midnight (not the Swiss one): the day starts at the first instant that exists
        return Regole.Utc(TimeZoneInfo.ConvertTimeToUtc(local, fuso));
    }

    public static IReadOnlyList<PeriodoCalendario> Elenco(DateTime da, DateTime a, PassoPeriodo passo, TimeZoneInfo fuso)
    {
        var list = new List<PeriodoCalendario>();
        da = Regole.Utc(da); a = Regole.Utc(a);
        if (a <= da) return list;
        var first = Utilita.DaLocale(da, fuso).Date;
        var last = Utilita.DaLocale(a.AddTicks(-1), fuso).Date;
        if (passo == PassoPeriodo.Mese)
        {
            for (var d = new DateTime(first.Year, first.Month, 1); d <= last && list.Count < Massimo; d = d.AddMonths(1))
                list.Add(new PeriodoCalendario(d.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), MezzanotteUtc(d, fuso), MezzanotteUtc(d.AddMonths(1), fuso)));
        }
        else
        {
            for (var d = first; d <= last && list.Count < Massimo; d = d.AddDays(1))
                list.Add(new PeriodoCalendario(Utilita.NomeGiorno(d), MezzanotteUtc(d, fuso), MezzanotteUtc(d.AddDays(1), fuso)));
        }
        return list;
    }
}
