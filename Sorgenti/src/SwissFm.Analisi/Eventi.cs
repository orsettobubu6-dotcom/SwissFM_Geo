namespace SwissFm.Analisi;

/// <summary>
/// v0.4.39 (design 21.5) · One event of a threshold: one or more episodes of «superamenti v1» closer to each other than the pause. «DurataSecondi» is end minus start;
/// «TempoOltreSogliaSecondi» is the sum of its episodes (the time really over the threshold: a fact that the grouping does not change).
/// </summary>
public sealed record Evento(DateTime InizioUtc, DateTime FineUtc, long DurataSecondi, long TempoOltreSogliaSecondi, int Episodi, long? EstremoMilli, bool ChiusoDaBuco, bool InCorso);

public sealed record RisultatoEventi(string Metodo, int PausaMinuti, bool Calcolabile, bool Parziale, string? Motivo, IReadOnlyList<Evento> Eventi, int? TotaleEventi, long? TempoOltreSogliaSecondi);

/// <summary>
/// v0.4.39 · «superamenti v2» (design 21.5): the episodes of «superamenti v1» (which stays as it is) grouped in EVENTS. An episode that starts less than
/// «pausa» minutes after the end of the previous episode belongs to the same event (it is not announced again); with a pause of 0 every episode is an event.
/// Nothing is recalculated: the episodes, their minimum duration, the 50 % rule and the time over the threshold are those of v1. Pure.
/// </summary>
public static class Eventi
{
    public static RisultatoEventi Calcola(RisultatoSuperamenti v1, int pausaMinuti)
    {
        if (pausaMinuti < 0 || pausaMinuti > Regole.PausaMassimaMinuti)
            throw new ArgumentOutOfRangeException(nameof(pausaMinuti), "The pause must be from 0 to " + Regole.PausaMassimaMinuti + " minutes.");
        long pause = (long)pausaMinuti * 60;
        var list = new List<Evento>();
        foreach (var e in v1.Episodi.OrderBy(x => x.InizioUtc))
        {
            if (list.Count > 0 && Regole.Secondi(list[^1].FineUtc, e.InizioUtc) < pause)
            {
                var last = list[^1];
                long? extreme = last.EstremoMilli is null ? e.EstremoMilli : e.EstremoMilli is null ? last.EstremoMilli
                    : v1.Confronto == Confronto.Sopra ? Math.Max(last.EstremoMilli.Value, e.EstremoMilli.Value) : Math.Min(last.EstremoMilli.Value, e.EstremoMilli.Value);
                list[^1] = new Evento(last.InizioUtc, e.FineUtc, Regole.Secondi(last.InizioUtc, e.FineUtc), last.TempoOltreSogliaSecondi + e.DurataSecondi, last.Episodi + 1, extreme, e.ChiusoDaBuco, e.InCorso);
            }
            else list.Add(new Evento(e.InizioUtc, e.FineUtc, e.DurataSecondi, e.DurataSecondi, 1, e.EstremoMilli, e.ChiusoDaBuco, e.InCorso));
        }
        return new RisultatoEventi(Regole.MetodoEventi, pausaMinuti, v1.Calcolabile, v1.Parziale, v1.Motivo, list, v1.Calcolabile ? list.Count : null, v1.TempoOltreSogliaSecondi);
    }
}

/// <summary>One silence: no valid reading for longer than the limit. It starts when the limit has passed since the last valid reading.</summary>
public sealed record Silenzio(DateTime InizioUtc, DateTime FineUtc, long DurataSecondi, bool InCorso);

public sealed record RisultatoSilenzio(string Metodo, bool Calcolabile, string? Motivo, long SogliaSecondi, bool SogliaPredefinita, DateTime DaUtc, DateTime AUtc,
    int Numero, long DurataTotaleSecondi, IReadOnlyList<Silenzio> Elenco);

/// <summary>
/// v0.4.39 · «silenzio v1» (design 21.5): «no valid reading for N minutes» as an event of its own. N is «silenzio_minuti» of the sensor, or 12·T when it is not set
/// (the limit of «fermo» of «freschezza v1»). In the useful period of «copertura v1»: a silence starts N after a valid reading that is followed by nothing for
/// longer than N (the last valid reading before the period counts; without one, the start of the useful period), and ends at the next valid reading, or is
/// «in corso» at the end of the useful period. Always computable when the useful period is not empty. Pure. The list holds the first 200 in time order.
/// </summary>
public static class Silenzi
{
    public static long SogliaSecondi(int intervalloSecondi, int? silenzioMinuti)
        => silenzioMinuti is int m ? (long)m * 60 : (long)intervalloSecondi * Freschezza.FattoreMoltoInRitardo;

    public static RisultatoSilenzio Calcola(IReadOnlyList<(DateTime Utc, long Milli)> valide, DateTime da, DateTime a, DateTime adesso,
        int intervalloSecondi = Regole.IntervalloPredefinitoSecondi, int? silenzioMinuti = null, DateTime? inServizioDal = null, DateTime? primaLetturaUtc = null)
    {
        Regole.ControllaIntervallo(intervalloSecondi);
        if (silenzioMinuti is int sm && (sm < 1 || sm > Regole.SilenzioMassimoMinuti))
            throw new ArgumentOutOfRangeException(nameof(silenzioMinuti), "The silence limit must be from 1 to " + Regole.SilenzioMassimoMinuti + " minutes.");
        long limitSeconds = SogliaSecondi(intervalloSecondi, silenzioMinuti);
        var sorted = Copertura.Ordinate(valide);
        DateTime? first = primaLetturaUtc ?? (sorted.Length > 0 ? sorted[0].Utc : null);
        var useful = first is null ? null : Copertura.PeriodoUtile(da, a, adesso, inServizioDal, first);
        if (useful is not { } u)
        {
            var cov = Copertura.Calcola(Array.Empty<(DateTime, long)>(), default, da, a, adesso, intervalloSecondi, inServizioDal, first);
            return new RisultatoSilenzio(Regole.MetodoSilenzio, false, cov.Motivo, limitSeconds, silenzioMinuti is null, cov.Base.DaUtc, cov.Base.AUtc, 0, 0, Array.Empty<Silenzio>());
        }
        long S = u.DaUtc.Ticks, E = u.AUtc.Ticks, limit = limitSeconds * TimeSpan.TicksPerSecond;
        long anchor = S;
        var list = new List<Silenzio>(); int count = 0; long total = 0;
        void Add(long from, long to, bool ongoing)
        {
            long s = Math.Max(from, S), e = Math.Min(to, E);
            if (e <= s) return;
            long seconds = (e - s) / TimeSpan.TicksPerSecond;
            count++; total += seconds;
            if (list.Count < Regole.MaxRigheElenco) list.Add(new Silenzio(Regole.Utc(new DateTime(s)), Regole.Utc(new DateTime(e)), seconds, ongoing));
        }
        foreach (var r in sorted)
        {
            long rt = r.Utc.Ticks;
            if (rt >= E) break;
            if (rt <= S) { anchor = rt; continue; }
            if (rt - anchor > limit) Add(anchor + limit, rt, false);
            anchor = rt;
        }
        if (E - anchor > limit) Add(anchor + limit, E, u.AUtc >= Regole.Utc(adesso));
        return new RisultatoSilenzio(Regole.MetodoSilenzio, true, null, limitSeconds, silenzioMinuti is null, u.DaUtc, u.AUtc, count, total, list);
    }
}
