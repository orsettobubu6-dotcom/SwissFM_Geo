namespace SwissFm.Analisi;

/// <summary>The three words of «coerenza v1».</summary>
public enum EsitoCoerenza { Coerenti, DaControllare, NonCalcolabile }

/// <summary>
/// The comparison of one period. «PotenzaMilli»: the energy from the power in thousandths of kWh (null when the coverage of the power is below 50 %: then «PotenzaTrovataMilli»
/// is what was found, partial). «ContatoreMilli»: the certain consumption of the counter (null when it is not computable). «DifferenzaMilli» = power − counter.
/// </summary>
public sealed record CoerenzaPeriodo(string Periodo, DateTime DaUtc, DateTime AUtc, EsitoCoerenza Esito, string? Motivo,
    long? PotenzaMilli, long PotenzaTrovataMilli, long TempoIntegratoSecondi, long TempoPeriodoSecondi, decimal? CoperturaPotenzaPct, int Tratti, int Buchi,
    long? ContatoreMilli, decimal? CoperturaContatorePct, long? DifferenzaMilli, decimal? DifferenzaPct, decimal? TolleranzaPct, long? TolleranzaMilli);

public sealed record RisultatoCoerenza(string Metodo, long LettureValidePotenza, int IntervalloPotenzaSecondi, int IntervalloContatoreSecondi, IReadOnlyList<CoerenzaPeriodo> Periodi);

/// <summary>
/// v0.4.41 · «coerenza v1» (design 23.3): a power sensor (kW or W) against the energy counter (kWh) of the same circuit, per calendar day (or month). PURE.
/// Energy from the power: the VALID readings in time order; between two consecutive readings at most 2·T apart the power is the one of the FIRST for the whole stretch
/// (the value read holds until the next one: no value in between is invented), cut exactly on the borders of the period; two readings further apart are a hole and are NOT
/// bridged. Whole numbers (thousandths of kW × seconds), divided once at the end. Coverage of the power: integrated time over the time of the period up to now (the time
/// before the first reading of the power counts as not covered: the counter measured meanwhile). Counter: the certain total of «totali v1» of the same period.
/// Verdict: «coerenti» when |difference| ≤ absolute floor + tolerance × counter; «da controllare» beyond; «non calcolabile» when the coverage of the power is below 50 %
/// or the counter is not computable. A finding of the family «raffronto»: it never changes the quality of a reading.
/// </summary>
public static class Coerenza
{
    public const string Metodo = "coerenza v1";
    /// <summary>The instruments: 1 % of the counter plus 1 % of the power measurement.</summary>
    public const int StrumentiPct = 2;
    /// <summary>The largest step of the load assumed, as a multiple of the mean power of the day (for the sampling error of the power and the border error of the counter).</summary>
    public const int FattoreForma = 4;
    /// <summary>The absolute floor: 0.2 kWh (two readings of a counter that shows tenths).</summary>
    public const long SogliaAssolutaMilli = 200;
    public const int SecondiDelGiorno = 86400;

    /// <summary>
    /// The tolerance in percent of the counter, rounded UP to one decimal: instruments + FattoreForma·T_power/86'400 (a change of the load is seen up to T late) +
    /// FattoreForma·T_counter/seconds of the period (the reading that closes the period is up to T before its border) + the share of time the power did not cover.
    /// </summary>
    public static decimal TolleranzaPct(int intervalloPotenzaSecondi, int intervalloContatoreSecondi, long secondiPeriodo, decimal coperturaPotenzaPct)
    {
        decimal pct = StrumentiPct + 100m * FattoreForma * intervalloPotenzaSecondi / SecondiDelGiorno
            + (secondiPeriodo > 0 ? 100m * FattoreForma * intervalloContatoreSecondi / secondiPeriodo : 0m) + Math.Max(0m, 100m - coperturaPotenzaPct);
        return Math.Ceiling(pct * 10m) / 10m;
    }

    /// <summary>The tolerance in thousandths of kWh for a consumption of the counter: floor + percent of the counter (truncated).</summary>
    public static long TolleranzaMilli(long contatoreMilli, decimal tolleranzaPct) => SogliaAssolutaMilli + (long)Math.Truncate(Math.Max(0, contatoreMilli) * tolleranzaPct / 100m);

    public static string Parola(EsitoCoerenza e) => e switch { EsitoCoerenza.Coerenti => "coerenti", EsitoCoerenza.DaControllare => "da controllare", _ => "non calcolabile" };
    public static string Codice(EsitoCoerenza e) => e switch { EsitoCoerenza.Coerenti => "COERENTI", EsitoCoerenza.DaControllare => "DA_CONTROLLARE", _ => "NON_CALCOLABILE" };

    /// <param name="potenza">The readings of the power sensor, any quality (only the valid ones are used), with the last one before the first period and the one at the end of the last.</param>
    /// <param name="inWatt">True when the unit of the power sensor is W (false: kW).</param>
    /// <param name="contatore">The totals of the counter («totali v1», valid readings) for the SAME periods.</param>
    public static RisultatoCoerenza Calcola(IReadOnlyList<Lettura> potenza, bool inWatt, int intervalloPotenzaSecondi, RisultatoTotali contatore, int intervalloContatoreSecondi,
        IReadOnlyList<PeriodoCalendario> periodi, DateTime adesso, TimeZoneInfo? fuso = null)
    {
        Regole.ControllaIntervallo(intervalloPotenzaSecondi); Regole.ControllaIntervallo(intervalloContatoreSecondi);
        if (contatore.Periodi.Count != periodi.Count) throw new ArgumentException("The totals of the counter are not for the same periods.", nameof(contatore));
        var valid = Utilita.SoloValide(Utilita.Prepara(potenza));
        long window = (long)intervalloPotenzaSecondi * Regole.FattoreTolleranza;
        adesso = Regole.Utc(adesso);
        var list = new List<CoerenzaPeriodo>(periodi.Count);
        int from = 0;   // the periods are in time order: the first stretch that may touch the period
        for (int k = 0; k < periodi.Count; k++)
        {
            var p = periodi[k]; var c = contatore.Periodi[k];
            if (c.Periodo != p.Nome) throw new ArgumentException("The periods of the counter are not those asked.", nameof(contatore));
            var end = p.AUtc < adesso ? p.AUtc : adesso;
            if (end <= p.DaUtc)
            {
                list.Add(new CoerenzaPeriodo(p.Nome, p.DaUtc, p.AUtc, EsitoCoerenza.NonCalcolabile, "Il periodo non è ancora cominciato.", null, 0, 0, 0, null, 0, 0, null, null, null, null, null, null));
                continue;
            }
            long total = Regole.Secondi(p.DaUtc, end), covered = 0; Int128 sum = 0; int stretches = 0, holes = 0; bool open = false;
            while (from < valid.Length - 1 && valid[from + 1].Utc <= p.DaUtc) from++;
            for (int i = from; i < valid.Length - 1 && valid[i].Utc < end; i++)
            {
                var a = valid[i]; var b = valid[i + 1];
                if (Regole.Secondi(a.Utc, b.Utc) > window) { if (b.Utc > p.DaUtc && a.Utc < end) holes++; open = false; continue; }
                var s = a.Utc > p.DaUtc ? a.Utc : p.DaUtc; var e = b.Utc < end ? b.Utc : end;
                long seconds = Regole.Secondi(s, e);
                if (seconds <= 0) continue;
                sum += (Int128)a.Milli * seconds; covered += seconds;
                if (!open) { stretches++; open = true; }
            }
            // thousandths of kW × seconds → thousandths of kWh (W: a thousand times smaller), rounded half away from zero
            long divisor = inWatt ? 3600000 : 3600;
            long found = (long)((sum >= 0 ? sum + divisor / 2 : sum - divisor / 2) / divisor);
            decimal coverage = total > 0 ? (covered * 1000 / total) / 10m : 0m;   // truncated, as «copertura v1»
            bool powerOk = coverage >= Regole.CoperturaMinimaPct, counterOk = c.Calcolabile && c.TotaleMilli is not null;
            // v0.4.41 (23.10, point 1 and 10): the counter must cover the same WHOLE period (it does not begin later than 2·T after the start) and cover it well (95 % or more)
            bool lateStart = counterOk && !PeriodoIntero.CopreLInizio(c, intervalloContatoreSecondi);
            bool lowCoverage = counterOk && !lateStart && c.CoperturaPct is decimal cc && cc < Regole.CoperturaBuonaPct;
            if (lateStart || lowCoverage) counterOk = false;
            if (!powerOk || !counterOk)
            {
                string why = !powerOk && !counterOk ? "Né la potenza né il contatore sono calcolabili in questo periodo."
                    : !powerOk ? "Le letture valide della potenza coprono meno del " + Regole.CoperturaMinimaPct.ToString(System.Globalization.CultureInfo.InvariantCulture) + " % di questo periodo: l'energia dalla potenza non si può calcolare."
                    : lateStart ? "Il confronto non si fa: " + PeriodoIntero.FraseDi("il contatore dello stesso circuito", c, fuso) + "."
                    : lowCoverage ? "Il confronto non si fa: il contatore copre solo il " + c.CoperturaPct!.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " % di questo periodo (sotto il " + Regole.CoperturaBuonaPct.ToString(System.Globalization.CultureInfo.InvariantCulture) + " %): l'energia che non ha visto sta in buchi dove la potenza dice un'altra cosa."
                    : "Il contatore non è calcolabile in questo periodo" + (c.Motivo is null ? "." : ": " + c.Motivo);
                list.Add(new CoerenzaPeriodo(p.Nome, p.DaUtc, p.AUtc, EsitoCoerenza.NonCalcolabile, why, powerOk ? found : null, found, covered, total, coverage, stretches, holes,
                    counterOk ? c.TotaleMilli : null, c.CoperturaPct, null, null, null, null));
                continue;
            }
            long meter = c.TotaleMilli!.Value, diff = found - meter;
            decimal tolPct = TolleranzaPct(intervalloPotenzaSecondi, intervalloContatoreSecondi, total, coverage);   // 23.10, point 8: the seconds actually compared (period in progress: up to now)
            long tol = TolleranzaMilli(meter, tolPct);
            decimal? diffPct = meter == 0 ? null : Math.Round(diff * 100m / meter, 1, MidpointRounding.AwayFromZero);
            list.Add(new CoerenzaPeriodo(p.Nome, p.DaUtc, p.AUtc, Math.Abs(diff) <= tol ? EsitoCoerenza.Coerenti : EsitoCoerenza.DaControllare, null,
                found, found, covered, total, coverage, stretches, holes, meter, c.CoperturaPct, diff, diffPct, tolPct, tol));
        }
        return new RisultatoCoerenza(Metodo, valid.LongLength, intervalloPotenzaSecondi, intervalloContatoreSecondi, list);
    }
}
