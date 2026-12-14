namespace SwissFm.Analisi;

/// <summary>One counter of a balance in one period: its total by «totali v1» (null when not computable), its coverage, its sentence, and what it reported apart.</summary>
/// <summary>v0.4.42 (correction cycle 1, SP-1): «InizioTardivo» is the sentence of a counter that begins later than 2·T after the start of the period (design 23.10 point 1): such a voice is
/// NOT calculable for this period (no total, no coverage, «Motivo» = the sentence), exactly as the balance of the period says; its «totali v1» result itself is unchanged.</summary>
public sealed record VoceBilancio(string Codice, bool Calcolabile, bool Parziale, long? TotaleMilli, long TrovatoMilli, decimal? CoperturaPct, string? Motivo, int ACavallo, int Esclusi, string? InizioTardivo = null);

/// <summary>
/// The balance of one period. «RestoMilli» is null when the balance is not computable: then «Cause» names every counter that is not computable (never empty in that case).
/// «SuperanoIlPrincipale»: the rest is below −tolerance (never clamped: the rest stays negative). «EntroTolleranza»: negative, but inside the tolerance (a note, not a finding).
/// «RestoAlto»: the share is above the limit of the main counter. «CoperturaMinimaPct» / «CoperturaMinimaDi»: the lowest coverage among the counters and whose it is.
/// </summary>
public sealed record BilancioPeriodo(string Periodo, DateTime DaUtc, DateTime AUtc, bool Calcolabile, string? Motivo, IReadOnlyList<string> Cause,
    VoceBilancio Principale, IReadOnlyList<VoceBilancio> Figli, long? SommaFigliMilli, long? RestoMilli, decimal? QuotaPct, long? TolleranzaMilli,
    bool SuperanoIlPrincipale, bool EntroTolleranza, bool RestoAlto, decimal? CoperturaMinimaPct, string? CoperturaMinimaDi, bool CoperturaIncompleta);

public sealed record RisultatoBilancio(string Metodo, bool SoloValide, string Principale, IReadOnlyList<string> Figli, decimal? RestoMassimoPct, IReadOnlyList<BilancioPeriodo> Periodi);

/// <summary>
/// v0.4.41 · «bilancio v1» (design 23.2): for a main counter and its DIRECT sub-counters, per calendar period: main − sum of the sub-counters = «resto» (not attributed),
/// with its share of the main counter. PURE: the inputs are the results of «totali v1» of each counter for the SAME periods (each under its own rule and interval).
/// If the main counter or ANY sub-counter is not computable in a period, the balance of that period is not computable and names the cause: the rest is never computed
/// from partial data and a missing total is never a zero. A negative rest beyond the tolerance is a finding and stays negative. The idea of a master-minus-submeters
/// balance comes from the study of open programs; none of their code is used.
/// </summary>
public static class Bilancio
{
    public const string Metodo = "bilancio v1";
    /// <summary>The absolute part of the tolerance of a negative rest: half a unit (thousandths). Counters that show tenths give up to a tenth each on a difference of two readings.</summary>
    public const long TolleranzaAssolutaMilli = 500;
    /// <summary>The relative part: this many percent of the consumption of the main counter (1 % of a class B meter on each side of the difference).</summary>
    public const int TolleranzaPercento = 2;
    public const string FraseSuperano = "I sottocontatori superano il principale: è un'incoerenza di misura da controllare (un contatore, un legame o una costante sbagliati). Il resto resta scritto com'è.";
    public const string FraseEntroTolleranza = "Resto negativo entro la tolleranza di misura.";
    public const string FraseRestoAlto = "Resto alto: la quota non attribuita supera il limite indicato per questo contatore.";
    public const string FraseCopertura = "il resto può comprendere consumo non misurato";

    /// <summary>The tolerance of a negative rest for a consumption of the main counter (thousandths, truncated).</summary>
    public static long Tolleranza(long principaleMilli) => TolleranzaAssolutaMilli + Math.Max(0, principaleMilli) * TolleranzaPercento / 100;

    /// <summary>The share of the rest: rest / main in percent, one decimal, rounded half away from zero; null when the main counter consumed nothing.</summary>
    public static decimal? Quota(long restoMilli, long principaleMilli)
        => principaleMilli == 0 ? null : Math.Round(restoMilli * 100m / principaleMilli, 1, MidpointRounding.AwayFromZero);

    /// <summary>v0.4.41 (23.10, point 2) · «resto alto»: the SAME rounded share that is shown is compared with the limit (5.0 % with a limit of 5 is not high); equal is inside.</summary>
    public static bool Alto(long restoMilli, long principaleMilli, decimal? limitePct)
        => limitePct is decimal limit && principaleMilli > 0 && Quota(restoMilli, principaleMilli) is decimal share && share > limit;

    private static VoceBilancio Voce(string code, TotalePeriodo p)
        => new(code, p.Calcolabile, p.Parziale, p.TotaleMilli, p.TrovatoMilli, p.CoperturaPct, p.Motivo, p.ACavallo, p.Cali + p.FuoriLimite + p.DopoCalo);

    /// <summary>v0.4.42 (SP-1) · The voice of a counter that does not cover the whole period: not calculable, with the sentence as its cause; never a number and never a coverage of 100 %.</summary>
    private static VoceBilancio Tardiva(VoceBilancio v, string frase)
        => v with { Calcolabile = false, Parziale = false, TotaleMilli = null, CoperturaPct = null, Motivo = frase, InizioTardivo = frase };

    /// <param name="fuso">The zone in which the instant of a late start is written in the sentence (null: UTC).</param>
    public static RisultatoBilancio Calcola(string codicePrincipale, RisultatoTotali principale, IReadOnlyList<(string Codice, RisultatoTotali Totali)> figli, decimal? restoMassimoPct = null,
        TimeZoneInfo? fuso = null)
    {
        if (figli.Count == 0) throw new ArgumentException("A balance needs at least one sub-counter.", nameof(figli));
        int n = principale.Periodi.Count;
        foreach (var (code, t) in figli)
            if (t.Periodi.Count != n || t.SoloValide != principale.SoloValide) throw new ArgumentException("The totals of «" + code + "» are not for the same periods and readings as the main counter.", nameof(figli));
        var list = new List<BilancioPeriodo>(n);
        for (int k = 0; k < n; k++)
        {
            var p = principale.Periodi[k];
            var main = Voce(codicePrincipale, p);   // «main» may be replaced below by its «not calculable» twin (late start)
            var kids = new List<VoceBilancio>(figli.Count);
            foreach (var (code, t) in figli)
            {
                if (t.Periodi[k].Periodo != p.Periodo) throw new ArgumentException("The periods of «" + code + "» are not those of the main counter.", nameof(figli));
                kids.Add(Voce(code, t.Periodi[k]));
            }
            var all = new List<VoceBilancio> { main }; all.AddRange(kids);
            var causes = all.Where(v => !v.Calcolabile || v.TotaleMilli is null).Select(v => v.Codice).ToList();
            var notComputable = causes.ToList();
            // v0.4.41 (23.10, point 1): every counter must cover the same WHOLE period: one that begins later than 2·T after its start is a cause too, with its own sentence
            var late = new List<(string Codice, string Frase)>();
            if (!PeriodoIntero.CopreLInizio(p, principale.IntervalloSecondi)) late.Add((codicePrincipale, PeriodoIntero.Frase(codicePrincipale, p, fuso)));
            foreach (var (code, t) in figli) { if (!PeriodoIntero.CopreLInizio(t.Periodi[k], t.IntervalloSecondi)) late.Add((code, PeriodoIntero.Frase(code, t.Periodi[k], fuso))); }
            foreach (var lt in late) if (!causes.Contains(lt.Codice)) causes.Add(lt.Codice);
            // v0.4.42 (SP-1): what is SHOWN for a counter that begins late is «non calcolabile» with the sentence, not its total on its own useful period (the causes above are already decided)
            if (late.Count > 0)
            {
                string? FraseDi(string code) { foreach (var lt in late) if (lt.Codice == code) return lt.Frase; return null; }
                if (FraseDi(codicePrincipale) is { } fm) main = Tardiva(main, fm);
                for (int j = 0; j < kids.Count; j++) if (FraseDi(kids[j].Codice) is { } fk) kids[j] = Tardiva(kids[j], fk);
                all = new List<VoceBilancio> { main }; all.AddRange(kids);
            }
            // the lowest coverage among the counters that have one (told in every row: different coverages are compared as they are, and the row says so)
            decimal? low = null; string? lowOf = null;
            foreach (var v in all) if (v.CoperturaPct is decimal c && (low is null || c < low)) { low = c; lowOf = v.Codice; }
            if (causes.Count > 0)
            {
                string why = notComputable.Count == 0 ? "" : (notComputable.Count == 1 ? "il contatore «" + notComputable[0] + "» non è calcolabile" : "i contatori " + string.Join(", ", notComputable.Select(c => "«" + c + "»")) + " non sono calcolabili") + " in questo periodo";
                var lateOnly = late.Where(l => !notComputable.Contains(l.Codice)).Select(l => l.Frase).ToList();
                if (lateOnly.Count > 0) why += (why.Length > 0 ? "; " : "") + string.Join("; ", lateOnly);
                list.Add(new BilancioPeriodo(p.Periodo, p.DaUtc, p.AUtc, false,
                    "Non calcolabile: " + why + ". Il resto non si calcola da dati parziali.",
                    causes, main, kids, null, null, null, null, false, false, false, low, lowOf, false));
                continue;
            }
            long m = main.TotaleMilli!.Value, sum = 0;
            foreach (var v in kids) sum += v.TotaleMilli!.Value;
            long rest = m - sum, tolerance = Tolleranza(m);
            decimal? share = Quota(rest, m);
            bool over = rest < -tolerance;
            bool high = Alto(rest, m, restoMassimoPct);
            list.Add(new BilancioPeriodo(p.Periodo, p.DaUtc, p.AUtc, true, null, Array.Empty<string>(), main, kids, sum, rest, share, tolerance,
                over, rest < 0 && !over, high, low, lowOf, low is decimal l && l < Regole.CoperturaBuonaPct));
        }
        return new RisultatoBilancio(Metodo, principale.SoloValide, codicePrincipale, figli.Select(f => f.Codice).ToList(), restoMassimoPct, list);
    }
}
