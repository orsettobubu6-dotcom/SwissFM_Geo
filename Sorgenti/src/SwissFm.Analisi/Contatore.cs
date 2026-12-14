namespace SwissFm.Analisi;

/// <summary>v0.4.39 (design 21.1) · The class of one increment of a counter. Exactly one for each pair of consecutive readings of the series.</summary>
public enum ClasseAumento { Certo, Calo, DopoCalo, FuoriLimite }

/// <summary>
/// The difference of two consecutive readings of the series («Da» the first, «A» the second), in thousandths of the unit. «SuBuco»: the two readings are further apart
/// than 2·T (only meaningful for a certain increment: it counts in a period only if it lies entirely inside it).
/// </summary>
public sealed record Aumento(DateTime DaUtc, DateTime AUtc, long DaMilli, long AMilli, ClasseAumento Classe, bool SuBuco)
{
    public long Milli => AMilli - DaMilli;
    public long Secondi => Regole.Secondi(DaUtc, AUtc);
}

/// <summary>v0.4.39 (design 21.2) · The plausible consumption in ONE hour, in thousandths of the unit of the sensor; null = no limit on that side.</summary>
public readonly record struct LimitiOrari(long? MinMilli, long? MaxMilli)
{
    /// <summary>
    /// True when the hourly rate of an increment («milli» in «secondi» seconds) is below the minimum or above the maximum; equal to a limit is inside.
    /// Whole numbers only: increment × 3600 against limit × seconds (Int128: no overflow, no rounding).
    /// </summary>
    public bool Fuori(long milli, long secondi)
    {
        if (secondi <= 0) return false;
        Int128 rate = (Int128)milli * 3600;
        if (MaxMilli is long max && rate > (Int128)max * secondi) return true;
        if (MinMilli is long min && rate < (Int128)min * secondi) return true;
        return false;
    }
}

/// <summary>
/// v0.4.39 · «contatore v1» (design 21.1): the increments of a cumulative counter, reset-safe. Pure: same input, same result; the readings are never changed.
/// The series is the VALID readings («soloValide») or all of them (for the side-by-side comparison). For each pair of consecutive readings, in this order:
/// a decrease adds nothing and is reported (reset or replacement); with valid readings only, a pair that has a SUSPECT reading lower than its first one between
/// them is «after a decrease» (the counter went down in between: the difference is not the consumption); a rate outside the hourly limits is «outside the limit»;
/// anything else is a certain increment, marked «on a hole» when the two readings are more than 2·T apart.
/// </summary>
public static class Contatore
{
    public static IReadOnlyList<Aumento> Aumenti(IReadOnlyList<Lettura> tutte, bool soloValide, int intervalloSecondi, LimitiOrari limiti = default)
    {
        Regole.ControllaIntervallo(intervalloSecondi);
        var sorted = Utilita.Prepara(tutte);
        long window = (long)intervalloSecondi * Regole.FattoreTolleranza;
        var list = new List<Aumento>();
        bool have = false, drop = false; Lettura prev = default;
        foreach (var r in sorted)
        {
            if (soloValide && r.Qualita != QualitaLettura.Valida)
            {
                // an excluded reading never enters the difference; a SUSPECT one lower than the last valid one tells that the counter went down in between
                if (have && r.Qualita == QualitaLettura.DaVerificare && r.Milli < prev.Milli) drop = true;
                continue;
            }
            if (have)
            {
                long seconds = Regole.Secondi(prev.Utc, r.Utc), diff = r.Milli - prev.Milli;
                var cls = diff < 0 ? ClasseAumento.Calo : drop ? ClasseAumento.DopoCalo : limiti.Fuori(diff, seconds) ? ClasseAumento.FuoriLimite : ClasseAumento.Certo;
                list.Add(new Aumento(Regole.Utc(prev.Utc), Regole.Utc(r.Utc), prev.Milli, r.Milli, cls, seconds > window));
            }
            prev = r; have = true; drop = false;
        }
        return list;
    }

    /// <summary>The reason code of an increment that is not counted (the register of <see cref="MotiviEsclusione"/>); null for a certain one.</summary>
    public static string? Motivo(ClasseAumento c) => c switch
    {
        ClasseAumento.Calo => MotiviEsclusione.IndiceInCalo,
        ClasseAumento.DopoCalo => MotiviEsclusione.IncrementoDopoCalo,
        ClasseAumento.FuoriLimite => MotiviEsclusione.IncrementoFuoriLimite,
        _ => null
    };
}

/// <summary>An increment that was not counted in a total, with its reason code (a decrease, outside the limit, after a decrease, or across a hole and the border of a period).</summary>
public sealed record AumentoNonContato(string Motivo, DateTime DaUtc, DateTime AUtc, long DaMilli, long AMilli)
{
    public long Milli => AMilli - DaMilli;
}

/// <summary>
/// The total of one calendar period. «TotaleMilli» is null when the result is not computable (coverage below 50 %, or no useful period): then «TrovatoMilli» is what
/// was found («parziale»), never shown as a total. Counts and sums of what was NOT counted, by reason, are next to it.
/// </summary>
public sealed record TotalePeriodo(
    string Periodo, DateTime DaUtc, DateTime AUtc, bool Calcolabile, bool Parziale, string? Motivo,
    DateTime UtileDaUtc, DateTime UtileAUtc, long PeriodoUtileSecondi, long TempoCopertoSecondi, decimal? CoperturaPct,
    long? TotaleMilli, long TrovatoMilli, int AumentiContati,
    int Cali, int FuoriLimite, long FuoriLimiteMilli, int DopoCalo, long DopoCaloMilli, int ACavallo, long ACavalloMilli);

public sealed record RisultatoTotali(string Metodo, bool SoloValide, long LettureUsate, IReadOnlyList<TotalePeriodo> Periodi,
    IReadOnlyList<AumentoNonContato> NonContati, int NonContatiTotale, int IntervalloSecondi = Regole.IntervalloPredefinitoSecondi);   // v0.4.41 (23.10): the interval the totals were made with (told, it changes no number)

/// <summary>
/// v0.4.39 · «totali v1» (design 21.3): the consumption of a counter for each calendar period, computed when read, never stored. Pure.
/// Useful period of a calendar period: as in «copertura v1». An increment between two readings at most 2·T apart belongs to the period in which its SECOND reading
/// falls (start excluded, end included: a reading exactly at midnight closes the day that ends). An increment on a hole (more than 2·T) counts in a period only if
/// BOTH its readings are inside the useful period; if it crosses its border it is «a cavallo» for that period: reported apart, never spread, never dropped.
/// Coverage of a counter: the time between the two readings of every counted increment, cut on the useful period, over the useful period; in percent with one
/// decimal, truncated. Below 50 %: not computable, what was found is partial.
/// </summary>
public static class Totali
{
    public static RisultatoTotali Calcola(IReadOnlyList<Lettura> tutte, bool soloValide, IReadOnlyList<PeriodoCalendario> periodi, DateTime adesso,
        int intervalloSecondi = Regole.IntervalloPredefinitoSecondi, LimitiOrari limiti = default, DateTime? inServizioDal = null, DateTime? primaLetturaUtc = null)
    {
        var steps = Contatore.Aumenti(tutte, soloValide, intervalloSecondi, limiti);
        var prepared = Utilita.Prepara(tutte);
        DateTime? first = primaLetturaUtc ?? (prepared.Length > 0 ? prepared[0].Utc : null);
        long used = soloValide ? prepared.LongCount(r => r.Qualita == QualitaLettura.Valida) : prepared.LongLength;
        int n = periodi.Count;
        var useful = new (long S, long E)?[n];
        var reason = new string?[n];
        for (int k = 0; k < n; k++)
        {
            var p = periodi[k];
            var u = first is null ? null : Copertura.PeriodoUtile(p.DaUtc, p.AUtc, adesso, inServizioDal, first);
            if (u is { } x) useful[k] = (x.DaUtc.Ticks, x.AUtc.Ticks);
            // the sentence of an empty useful period is the one of «copertura v1» (one vocabulary): asked to it, not written again
            else reason[k] = Copertura.Calcola(Array.Empty<(DateTime, long)>(), default, p.DaUtc, p.AUtc, adesso, intervalloSecondi, inServizioDal, first).Motivo;
        }
        var total = new long[n]; var covered = new long[n]; var counted = new int[n];
        var drops = new int[n]; var outN = new int[n]; var outSum = new long[n]; var afterN = new int[n]; var afterSum = new long[n]; var crossN = new int[n]; var crossSum = new long[n];
        var apart = new List<AumentoNonContato>(); int apartTotal = 0;
        void Apart(string why, Aumento a) { apartTotal++; if (apart.Count < Regole.MaxRigheElenco) apart.Add(new AumentoNonContato(why, a.DaUtc, a.AUtc, a.DaMilli, a.AMilli)); }

        // the period whose window (start excluded, end included) holds the instant; -1 if none. The periods are in time order.
        int Closing(long t)
        {
            int lo = 0, hi = n - 1, found = -1;
            while (lo <= hi) { int mid = (lo + hi) >> 1; if (periodi[mid].AUtc.Ticks >= t) { found = mid; hi = mid - 1; } else lo = mid + 1; }
            return found >= 0 && periodi[found].DaUtc.Ticks < t ? found : -1;
        }
        bool InUseful(int k, long t) => k >= 0 && useful[k] is { } u && t > u.S && t <= u.E;

        foreach (var a in steps)
        {
            long pt = a.DaUtc.Ticks, ct = a.AUtc.Ticks;
            if (a.Classe != ClasseAumento.Certo)
            {
                int k = Closing(ct);
                bool inside = InUseful(k, ct);
                if (inside)
                {
                    if (a.Classe == ClasseAumento.Calo) drops[k]++;
                    else if (a.Classe == ClasseAumento.FuoriLimite) { outN[k]++; outSum[k] += a.Milli; }
                    else { afterN[k]++; afterSum[k] += a.Milli; }
                    Apart(Contatore.Motivo(a.Classe)!, a);
                }
                continue;
            }
            if (!a.SuBuco)
            {
                int k = Closing(ct);
                if (!InUseful(k, ct)) continue;
                var u = useful[k]!.Value;
                total[k] += a.Milli; counted[k]++;
                covered[k] += (ct - Math.Max(pt, u.S)) / TimeSpan.TicksPerSecond;
                continue;
            }
            // on a hole: inside a period, it counts; across its border, reported apart for that period
            bool crossed = false;
            for (int k = 0; k < n; k++)
            {
                if (periodi[k].AUtc.Ticks <= pt) continue;
                if (periodi[k].DaUtc.Ticks >= ct) break;
                if (useful[k] is not { } u) continue;
                if (pt >= u.S && ct <= u.E) { total[k] += a.Milli; counted[k]++; covered[k] += (ct - pt) / TimeSpan.TicksPerSecond; }
                else if (pt < u.E && ct > u.S) { crossN[k]++; crossSum[k] += a.Milli; crossed = true; }
            }
            if (crossed) Apart(MotiviEsclusione.IncrementoACavallo, a);
        }

        var result = new List<TotalePeriodo>(n);
        for (int k = 0; k < n; k++)
        {
            var p = periodi[k];
            if (useful[k] is not { } u)
            {
                result.Add(new TotalePeriodo(p.Nome, p.DaUtc, p.AUtc, false, false, reason[k], p.DaUtc, p.DaUtc, 0, 0, null, null, 0, 0, 0, 0, 0, 0, 0, 0, 0));
                continue;
            }
            long seconds = (u.E - u.S) / TimeSpan.TicksPerSecond;
            long cov = Math.Min(covered[k], seconds);
            decimal pct = seconds > 0 ? (cov * 1000 / seconds) / 10m : 0m;   // truncated, never rounded up (as «copertura v1»)
            bool ok = pct >= Regole.CoperturaMinimaPct;
            result.Add(new TotalePeriodo(p.Nome, p.DaUtc, p.AUtc, ok, !ok && counted[k] > 0,   // «partial» only when something was found: nothing found is never shown as «0»
                ok ? null : "Gli aumenti certi coprono meno del " + Regole.CoperturaMinimaPct.ToString(System.Globalization.CultureInfo.InvariantCulture) + " % di questo periodo: il totale non si può calcolare.",
                Regole.Utc(new DateTime(u.S)), Regole.Utc(new DateTime(u.E)), seconds, cov, pct, ok ? total[k] : null, total[k], counted[k],
                drops[k], outN[k], outSum[k], afterN[k], afterSum[k], crossN[k], crossSum[k]));
        }
        return new RisultatoTotali(Regole.MetodoTotali, soloValide, used, result, apart, apartTotal, intervalloSecondi);
    }
}

/// <summary>Minimum, mean and maximum of one calendar period. Null values when not computable; «…Trovato» is what was found (partial).</summary>
public sealed record StatPeriodo(string Periodo, DateTime DaUtc, DateTime AUtc, bool Calcolabile, bool Parziale, string? Motivo, decimal? CoperturaPct, long Letture,
    long? MinimoMilli, long? MediaMilli, long? MassimoMilli, long? MinimoTrovatoMilli, long? MassimoTrovatoMilli);

public sealed record RisultatoMinMediaMax(string Metodo, bool SoloValide, long LettureUsate, IReadOnlyList<StatPeriodo> Periodi);

/// <summary>
/// v0.4.39 · «min-media-max v1» (design 21.3): for a sensor that is not a counter, minimum, maximum and arithmetic mean (not weighted on time; thousandths, rounded
/// half away from zero) of the readings of each calendar period [start, end), with the coverage of «copertura v1» on that period. Below 50 %: not computable,
/// minimum and maximum found are partial. Pure; nothing is interpolated.
/// </summary>
public static class MinMediaMax
{
    public static RisultatoMinMediaMax Calcola(IReadOnlyList<Lettura> tutte, bool soloValide, IReadOnlyList<PeriodoCalendario> periodi, DateTime adesso,
        int intervalloSecondi = Regole.IntervalloPredefinitoSecondi, DateTime? inServizioDal = null, DateTime? primaLetturaUtc = null)
    {
        Regole.ControllaIntervallo(intervalloSecondi);
        var prepared = Utilita.Prepara(tutte);
        DateTime? first = primaLetturaUtc ?? (prepared.Length > 0 ? prepared[0].Utc : null);
        var series = soloValide ? Utilita.SoloValide(prepared) : Utilita.Tutte(prepared);
        var result = new List<StatPeriodo>(periodi.Count);
        int from = 0;   // first reading at or after the start of the period (the periods are in time order)
        foreach (var p in periodi)
        {
            while (from < series.Length && series[from].Utc < p.DaUtc) from++;
            var slice = new List<(DateTime Utc, long Milli)>();
            if (from > 0) slice.Add(series[from - 1]);   // the last one before the period covers its start
            long count = 0; long min = 0, max = 0; decimal sum = 0;
            for (int i = from; i < series.Length && series[i].Utc < p.AUtc; i++)
            {
                slice.Add(series[i]);
                if (series[i].Utc >= adesso) continue;   // a reading with a time after now is not part of a period that ends now
                long v = series[i].Milli;
                if (count == 0) { min = max = v; } else { if (v < min) min = v; if (v > max) max = v; }
                sum += v; count++;
            }
            var cov = Copertura.Calcola(slice, default, p.DaUtc, p.AUtc, adesso, intervalloSecondi, inServizioDal, first);
            if (!cov.Calcolabile) { result.Add(new StatPeriodo(p.Nome, p.DaUtc, p.AUtc, false, false, cov.Motivo, null, 0, null, null, null, null, null)); continue; }
            bool ok = cov.CoperturaPct >= Regole.CoperturaMinimaPct && count > 0;
            long? mean = count > 0 ? decimal.ToInt64(Math.Round(sum / count, 0, MidpointRounding.AwayFromZero)) : null;
            string? why = ok ? null : count == 0 ? "Nessuna lettura in questo periodo."
                : "La copertura dei dati in questo periodo è sotto il " + Regole.CoperturaMinimaPct.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %: minimo, media e massimo non si possono calcolare.";
            result.Add(new StatPeriodo(p.Nome, p.DaUtc, p.AUtc, ok, !ok && count > 0, why, cov.CoperturaPct, count,
                ok ? min : null, ok ? mean : null, ok ? max : null, count > 0 ? min : null, count > 0 ? max : null));
        }
        return new RisultatoMinMediaMax(Regole.MetodoMinMediaMax, soloValide, series.LongLength, result);
    }
}
