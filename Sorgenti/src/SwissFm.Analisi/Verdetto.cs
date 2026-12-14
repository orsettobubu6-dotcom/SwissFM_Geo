using System.Globalization;

namespace SwissFm.Analisi;

/// <summary>v0.4.42 (design 24.4) · The three words of the verdict: within the limits, outside them, or not computable (with the reason named).</summary>
public enum EsitoVerdetto { Coerente, DaRivedere, NonCalcolabile }

/// <summary>v0.4.43.1 (design 26.3) · The named version of the verdict: V1 = «verdetto v1» (v0.4.42, numbers unchanged), V2 = «verdetto v2».</summary>
public enum VersioneVerdetto { V1, V2 }

/// <summary>
/// v0.4.42 (design 24.2) · One Swiss local day or calendar month of «verdetto v1». «Parti» = hours of the day (23, 24 or 25) or days of the month; «PartiUsate» = hours with a certain
/// measured energy, or days that count. The three energies are set only when the period counts (summed on the SAME hours), rounded to three decimals.
/// </summary>
public sealed record PeriodoVerdetto(string Nome, DateTime DaUtc, DateTime AUtc, int Parti, int PartiUsate, bool Contato, string? Motivo, decimal? MisuratoKwh, decimal? ModelloKwh, decimal? DifferenzaKwh);

/// <summary>v0.4.42 (design 24.3) · The two metrics on n pairs (measured, model). Null when n = 0 or the mean of the measured is not above zero.</summary>
public sealed record MetricheVerdetto(int N, decimal SommaMisurato, decimal SommaModello, decimal? MediaMisurato, decimal? NmbePct, decimal? CvRmsePct,
    decimal? NmbeEsattaPct = null, decimal? CvRmseEsattaPct = null, string DivisoreCvRmse = "n", string? Motivo = null,
    decimal? RmseKwh = null, decimal? MaeKwh = null, decimal? BiasKwh = null, int GradiLiberta = 0, int ParametriStimati = 0);

/// <summary>v0.4.42 (design 24.4) · The verdict of one resolution («mese» or «giorno»): counted periods, the minimum sample, the metrics against the limits, the word and its sentence.</summary>
public sealed record RisoluzioneVerdetto(string Risoluzione, int Contati, int Minimo, bool Calcolabile, string? Motivo, MetricheVerdetto? Metriche,
    decimal LimiteNmbePct, decimal LimiteCvRmsePct, bool Provvisorio, EsitoVerdetto Esito, string Parola, string Frase);

/// <summary>v0.4.42 (design 24.5) · A hint («indizio»): never changes the verdict. Codes: UNITA, SPOSTAMENTO, STAGIONI.</summary>
public sealed record IndizioVerdetto(string Codice, string Frase);

/// <summary>
/// v0.4.43.1 (phase D.1, design 26.3) · The coverage figures of a period, written next to every verdict of «verdetto v1» and «verdetto v2». «OreTeoriche» = whole hours of the period that the
/// comparison reads; «OreComparabili» = hours with a certain measured energy; the overall hourly coverage is their ratio (percent, one decimal, display only: the threshold is tested on integers).
/// Gaps = maximal runs of consecutive hours without a certain measured energy (an hour is a hole when it has no certain energy, whatever the reason).
/// </summary>
public sealed record CoperturaVerdetto(int OreTeoriche, int OreComparabili, decimal CoperturaOrariaPct, int GiorniTotali, int GiorniContati, decimal? CoperturaGiornalieraPct,
    int MesiTotali, int MesiContati, decimal? CoperturaMensilePct, int BuchiNumero, int BuchoPiuLungoOre, decimal? QuotaBucoMaggiorePct, int OsservazioniUtili, decimal SogliaComplessivaPct, bool SopraSoglia);

public sealed record RisultatoVerdetto(string Metodo, DateTime DaUtc, DateTime AUtc, int OreDelPeriodo, int OreUsate, IReadOnlyList<PeriodoVerdetto> Giorni, IReadOnlyList<PeriodoVerdetto> Mesi,
    RisoluzioneVerdetto Mensile, RisoluzioneVerdetto Giornaliera, string Base, EsitoVerdetto Esito, string Parola, string Frase, IReadOnlyList<IndizioVerdetto> Indizi, IReadOnlyList<string> Limiti,
    CoperturaVerdetto? Copertura = null, QualificazioneCopertura? Qualificazione = null);

/// <summary>
/// v0.4.42 (design, section 24) · «verdetto v1», family «RAFFRONTO»: do the measured energy and the hourly simulation model agree? Computed on read, never stored; it changes no reading and
/// no other result. Input: the hourly pairs «solo valide» of «confronto v1» (<see cref="RisultatoConfronto.OreSoloValide"/>): the hour rules are not repeated here.
/// Days are Swiss local days (23/24/25 hours); a day counts when at least half of ITS hours have a certain measured energy; a month counts when at least half of its calendar days
/// count; measured and model are summed on the same hours (a month: the used hours of its counted days).
/// NMBE = Σ(m − s) / (n · mean(m)) · 100, CV(RMSE) = √(Σ(m − s)² / n) / mean(m) · 100, m measured, s model, n counted periods (p = 0). Rounded to one decimal (away from zero);
/// the limits are compared with the rounded numbers, the limit itself is inside. Limits of ASHRAE Guideline 14: months ±5 % / 15 % (at least 3 counted months); days ±10 % / 30 %,
/// PROVISIONAL (the Guideline gives them for hours), at least 14 counted days. Overall: the months when computable, otherwise the days (said), otherwise «non calcolabile».
/// </summary>
public static class Verdetto
{
    public const string Metodo = "verdetto v1";
    /// <summary>
    /// v0.4.43.1 (phase D, design 26.3) · «verdetto v2»: same hour, day and month rules as v1, plus (1) thresholds tested on the UNROUNDED numbers (rounding only for display), (2) CV(RMSE) with the
    /// divisor n − 1 (NMBE keeps n, which cancels: Σ(m − s) / Σm), (3) an overall hourly coverage threshold that closes the hole «a day with half of its hours, a month with half of its days».
    /// «verdetto v1» is unchanged and stays computable (<see cref="VersioneVerdetto.V1"/>).
    /// </summary>
    public const string MetodoV2 = "verdetto v2";
    /// <summary>
    /// DA CONFERMARE DAL PROPRIETARIO (design 26.3.3): the overall hourly coverage (hours with a certain measured energy / hours of the period) below which «verdetto v2» is «non calcolabile».
    /// 50 % is not a new number: it is the share the program already uses for a day (half of its hours) and for a month (half of its days); the owner may choose another. Tested on integers.
    /// </summary>
    public const decimal SogliaCoperturaComplessivaPct = 50m;
    public const string ParolaCoerente = "coerente", ParolaDaRivedere = "da rivedere", ParolaNonCalcolabile = "non calcolabile";
    public const decimal LimiteNmbeMese = 5.0m, LimiteCvMese = 15.0m, LimiteNmbeGiorno = 10.0m, LimiteCvGiorno = 30.0m;
    public const int MinimoMesi = 3, MinimoGiorni = 14;
    /// <summary>Hints: unit factors are recognised within ±10 % of the factor; the median ratio needs at least this many counted days with a model above zero.</summary>
    public const decimal TolleranzaFattore = 0.10m;
    /// <summary>v0.4.42 (SP-3) · Two correlations closer than this are a tie in the hint of the shift (rounding noise of the sums must not decide): the smaller |k| wins, then the positive k.</summary>
    public const double PariCorrelazione = 1e-9;
    public const int MinimoGiorniUnita = 3;
    /// <summary>Hints: time shifts from −12 to +12 hours, at least 168 paired hours (a week), an improvement of the correlation of at least 0.05.</summary>
    public const int SpostamentoMassimoOre = 12, MinimoOreSpostamento = 168;
    public const double MiglioramentoMinimo = 0.05;
    /// <summary>Hints: each season needs at least this many counted days.</summary>
    public const int MinimoGiorniStagione = 7;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The declared limits, written next to every verdict (screen, API, CSV).</summary>
    public static readonly IReadOnlyList<string> Limiti = new[]
    {
        "Limiti di ASHRAE Guideline 14 per un modello calibrato: sui totali mensili NMBE fra −5 % e +5 % e CV(RMSE) al più 15 %, con almeno 3 mesi contati. Sui totali giornalieri si applicano, in via PROVVISORIA, i limiti che la Guideline dà per i dati orari (NMBE fra −10 % e +10 %, CV(RMSE) al più 30 %), con almeno 14 giorni contati.",
        "NMBE = Σ(misurato − modello) / (n · media del misurato) · 100: positivo quando le misure stanno sopra il modello. CV(RMSE) = √(Σ(misurato − modello)² / n) / media del misurato · 100. n = mesi o giorni contati, senza sottrarre parametri (p = 0). Un decimale; il limite è dentro.",
        "Contano solo le ore con un'energia misurata certa (solo letture valide, regole di «confronto v1»). Un giorno (ora svizzera, 23, 24 o 25 ore) conta con almeno la metà delle sue ore; un mese con almeno la metà dei suoi giorni. Misurato e modello sono sommati sulle stesse ore.",
        "Il modello è un anno tipo con il suo clima, non il clima reale di quei giorni: il giudizio sui mesi vale più di quello sui giorni.",
        "Il modello non conosce guasti, ferie e occupazione reale. Un verdetto «da rivedere» è una differenza da spiegare, non un errore del sensore né del modello.",
        "Gli indizi non cambiano il verdetto: sono domande da controllare.",
        "Non provato con file prodotti davvero da CityEnergyAnalyst o da EnergyPlus/OpenStudio: solo con file costruiti nei formati documentati."
    };

    /// <summary>The two metrics on the pairs (measured, model). NMBE and CV(RMSE) are null when there is no pair or the mean of the measured is zero or negative.</summary>
    public static MetricheVerdetto Metriche(IReadOnlyList<(decimal Misurato, decimal Modello)> coppie) => Metriche(coppie, VersioneVerdetto.V1);

    /// <summary>
    /// v0.4.43.1 (design 26.3) · V1: CV(RMSE) with the divisor n (p = 0), as in v0.4.42, bit for bit. V2: the divisor n − 1 (p = 1; needs n ≥ 2, otherwise CV(RMSE) is null); the unrounded
    /// values are kept in «NmbeEsattaPct» and «CvRmseEsattaPct» (the display ones are rounded to one decimal, away from zero).
    /// </summary>
    public static MetricheVerdetto Metriche(IReadOnlyList<(decimal Misurato, decimal Modello)> coppie, VersioneVerdetto versione)
        => ConIndicatori(MetricheBase(coppie, versione), coppie, versione);

    /// <summary>
    /// v0.4.43.2 (phase H.2, design 27.3) · REPORTING ONLY: RMSE, MAE and bias (all in kWh of the period, on the n counted periods), the degrees of freedom and the number of estimated parameters of the method.
    /// They never enter a decision. RMSE = √(Σd²/df); MAE = Σ|d|/n; bias = Σd/n (d = measured − model, positive when the measures are above the model); df = n (v1, p = 0) or n − 1 (v2, p = 1).
    /// The residuals are the «differenza_kwh» of the counted periods. Null when n = 0 or when the arithmetic overflows (never a made-up number).
    /// </summary>
    private static MetricheVerdetto ConIndicatori(MetricheVerdetto m, IReadOnlyList<(decimal Misurato, decimal Modello)> coppie, VersioneVerdetto versione)
    {
        int p = versione == VersioneVerdetto.V2 ? 1 : 0, n = coppie.Count, df = n - p;
        if (n == 0) return m with { GradiLiberta = Math.Max(df, 0), ParametriStimati = p };
        try
        {
            decimal sd = 0, sa = 0, sd2 = 0;
            foreach (var (a, b) in coppie) { decimal d = a - b; sd += d; sa += Math.Abs(d); sd2 += d * d; }
            decimal? rmse = df > 0 ? K3((decimal)Math.Sqrt((double)(sd2 / df))) : null;
            return m with { RmseKwh = rmse, MaeKwh = K3(sa / n), BiasKwh = K3(sd / n), GradiLiberta = Math.Max(df, 0), ParametriStimati = p };
        }
        catch (OverflowException) { return m with { GradiLiberta = Math.Max(df, 0), ParametriStimati = p }; }
    }

    private static MetricheVerdetto MetricheBase(IReadOnlyList<(decimal Misurato, decimal Modello)> coppie, VersioneVerdetto versione)
    {
        try { return MetricheSenzaOverflow(coppie, versione); }
        catch (OverflowException)
        {
            // v0.4.43.1 (MAT-012) · numbers too large for the arithmetic (a sum of squares beyond 7.9e28): never a crash and never a made-up number, the metrics are «non calcolabili» and the reason is said
            return new MetricheVerdetto(coppie.Count, 0, 0, null, null, null, null, null, versione == VersioneVerdetto.V2 ? "n−1" : "n",
                "i valori sono troppo grandi per il calcolo (la somma dei quadrati supera il limite dell'aritmetica decimale): NMBE e CV(RMSE) non si possono calcolare.");
        }
    }

    private static MetricheVerdetto MetricheSenzaOverflow(IReadOnlyList<(decimal Misurato, decimal Modello)> coppie, VersioneVerdetto versione)
    {
        int n = coppie.Count;
        decimal sm = 0, ss = 0, sd = 0, sd2 = 0;
        foreach (var (m, s) in coppie) { sm += m; ss += s; decimal d = m - s; sd += d; sd2 += d * d; }
        string divisor = versione == VersioneVerdetto.V2 ? "n−1" : "n";
        if (n == 0) return new MetricheVerdetto(0, 0, 0, null, null, null, null, null, divisor);
        decimal mean = sm / n;
        if (mean <= 0) return new MetricheVerdetto(n, sm, ss, Math.Round(mean, 3, MidpointRounding.AwayFromZero), null, null, null, null, divisor);
        decimal nmbeExact = 100m * sd / sm;                                                      // Σ(m−s)/(n·mean) = Σ(m−s)/Σm
        decimal nmbe = Math.Round(nmbeExact, 1, MidpointRounding.AwayFromZero);
        int df = versione == VersioneVerdetto.V2 ? n - 1 : n;
        if (df <= 0) return new MetricheVerdetto(n, sm, ss, Math.Round(mean, 3, MidpointRounding.AwayFromZero), nmbe, null, nmbeExact, null, divisor);
        double rmse = Math.Sqrt((double)(sd2 / df));
        decimal cvExact = (decimal)(rmse / (double)mean * 100.0);
        decimal cv = Math.Round(cvExact, 1, MidpointRounding.AwayFromZero);
        return new MetricheVerdetto(n, sm, ss, Math.Round(mean, 3, MidpointRounding.AwayFromZero), nmbe, cv, nmbeExact, cvExact, divisor);
    }

    private static decimal K3(decimal v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);
    /// <summary>v0.4.42 (ST-2, standards rule 13) · A whole number in a sentence, with the Swiss separator of thousands from four digits («7’353 ore»).</summary>
    private static string I(int n) => n.ToString("#,0", Inv).Replace(",", "’");
    /// <summary>A percentage in a sentence: sign (+ or −, U+2212), one decimal, point.</summary>
    public static string Pct(decimal v) => (v > 0 ? "+" : v < 0 ? "−" : "") + Math.Abs(v).ToString("0.0", Inv) + " %";
    private static string Pct2(decimal v) => (v > 0 ? "+" : v < 0 ? "−" : "") + Math.Abs(v).ToString("0.00", Inv) + " %";
    private static string PctPos(decimal v) => v.ToString("0.0", Inv) + " %";
    private static string Lim(decimal v) => v.ToString("0", Inv);

    /// <summary>The coverage in a sentence, shown with as many decimals as it takes not to contradict the comparison with the threshold (correction 1, F-6). The share is computed exactly (100 · x / y) and
    /// rounded half away from zero to one decimal; when that rounded number equals the threshold although the coverage is below it («50.0 %, sotto la soglia di 50 %»), a second, third, fourth decimal is
    /// added until the shown number differs from the threshold (1079 of 2160 hours: «49.95 %»); if it still does, the number is truncated, never rounded up to the threshold.</summary>
    public static string PctCopertura(int comparabili, int teoriche, decimal soglia)
    {
        if (teoriche <= 0) return PctPos(0m);
        decimal exact = 100m * comparabili / teoriche;
        bool sotto = (long)comparabili * 100 < (long)teoriche * (long)soglia;
        for (int dec = 1; dec <= 4; dec++)
        {
            decimal r = Math.Round(exact, dec, MidpointRounding.AwayFromZero);
            if (!sotto || r != soglia) return r.ToString("0." + new string('0', dec), Inv) + " %";
        }
        decimal factor = 10000m;
        return (Math.Floor(exact * factor) / factor).ToString("0.0000", Inv) + " %";
    }

    /// <summary>«Mesi: … Giorni: …» with only the reasons that exist: a resolution that IS computable has no reason and leaves no empty «Mesi:  Giorni: » fragment.</summary>
    private static string MotiviTesto(RisoluzioneVerdetto mesi, RisoluzioneVerdetto giorni)
    {
        var parti = new List<string>();
        if (!string.IsNullOrWhiteSpace(mesi.Motivo)) parti.Add("Mesi: " + mesi.Motivo!.Trim());
        if (!string.IsNullOrWhiteSpace(giorni.Motivo)) parti.Add("Giorni: " + giorni.Motivo!.Trim());
        return string.Join(" ", parti);
    }

    public static RisultatoVerdetto Calcola(IReadOnlyList<CoppiaOraria> ore, DateTime da, DateTime a, DateTime adesso, TimeZoneInfo fuso)
        => Calcola(ore, da, a, adesso, fuso, VersioneVerdetto.V1);

    public static RisultatoVerdetto Calcola(IReadOnlyList<CoppiaOraria> ore, DateTime da, DateTime a, DateTime adesso, TimeZoneInfo fuso, VersioneVerdetto versione, RegolaQualificazione regola = RegolaQualificazione.V2)
    {
        da = Regole.Utc(da);
        var cut = Regole.Utc(a < adesso ? a : adesso);
        var pairs = ore.OrderBy(p => p.OraUtc).ToList();
        var days = new List<PeriodoVerdetto>();
        var months = new List<PeriodoVerdetto>();
        var exact = new Dictionary<string, (decimal M, decimal S)>(StringComparer.Ordinal);        // exact (unrounded) sums of the counted days
        var exactMonth = new Dictionary<string, (decimal M, decimal S)>(StringComparer.Ordinal);   // and of the counted months: rounding only at the end
        if (cut > da)
        {
            int j = 0;
            foreach (var d in Periodi.Elenco(da, cut, PassoPeriodo.Giorno, fuso))
            {
                int hours = (int)((d.AUtc - d.DaUtc).Ticks / TimeSpan.TicksPerHour);
                int used = 0; decimal m = 0, s = 0;
                while (j < pairs.Count && pairs[j].OraUtc < d.DaUtc) j++;
                for (int k = j; k < pairs.Count && pairs[k].OraUtc < d.AUtc; k++)
                    if (pairs[k].MisuratoKwh is decimal x) { used++; m += x; s += pairs[k].ModelloKwh; }
                bool counted = used > 0 && used * 2 >= hours;
                string? why = null;
                if (!counted)
                {
                    bool cutDay = d.DaUtc < da || d.AUtc > cut;
                    why = (used == 0 ? "nessuna ora con un'energia misurata certa" : "ore con un'energia misurata certa: " + I(used) + " su " + I(hours) + ", meno della metà")
                        + (cutDay ? " (una parte del giorno è fuori dal periodo o non è ancora passata)" : "");
                }
                days.Add(new PeriodoVerdetto(d.Nome, d.DaUtc, d.AUtc, hours, used, counted, why, counted ? K3(m) : null, counted ? K3(s) : null, counted ? K3(m - s) : null));
                if (counted) exact[d.Nome] = (m, s);
            }
            foreach (var mo in Periodi.Elenco(da, cut, PassoPeriodo.Mese, fuso))
            {
                var first = DateTime.ParseExact(mo.Nome + "-01", "yyyy-MM-dd", Inv);
                int dim = DateTime.DaysInMonth(first.Year, first.Month);
                var inMonth = days.Where(x => x.Contato && x.Nome.StartsWith(mo.Nome + "-", StringComparison.Ordinal)).ToList();
                bool counted = inMonth.Count > 0 && inMonth.Count * 2 >= dim;
                decimal m = 0, s = 0;
                foreach (var x in inMonth) { m += exact[x.Nome].M; s += exact[x.Nome].S; }
                string? why = counted ? null : "giorni contati: " + I(inMonth.Count) + " su " + I(dim) + ", meno della metà";
                months.Add(new PeriodoVerdetto(mo.Nome, mo.DaUtc, mo.AUtc, dim, inMonth.Count, counted, why, counted ? K3(m) : null, counted ? K3(s) : null, counted ? K3(m - s) : null));
                if (counted) exactMonth[mo.Nome] = (m, s);
            }
        }
        var monthly = Risoluzione("mese", months.Where(x => x.Contato).Select(x => exactMonth[x.Nome]).ToList(), MinimoMesi, LimiteNmbeMese, LimiteCvMese, false, versione);
        var daily = Risoluzione("giorno", days.Where(x => x.Contato).Select(x => exact[x.Nome]).ToList(), MinimoGiorni, LimiteNmbeGiorno, LimiteCvGiorno, true, versione);
        var hourly = pairs.Select(p => (p.OraUtc, p.MisuratoKwh is not null)).ToList();
        int theoreticalHours = cut > da ? (int)Math.Floor((cut - da).TotalHours) : 0;
        var coverage = CalcolaCopertura(hourly, da, theoreticalHours, days, months);   // the hours of the period come from the interval (MAT-017)
        var qualification = Qualificazione.Calcola(hourly, da, theoreticalHours, months, fuso, regola);   // v0.4.43.2: reported next to the verdict, changes no number and no word of it (v0.4.43.3: the rule is chosen, default v2)
        string basis; EsitoVerdetto outcome; string sentence;
        if (versione == VersioneVerdetto.V2 && !coverage.SopraSoglia)
        {
            basis = "nessuna"; outcome = EsitoVerdetto.NonCalcolabile;
            sentence = "Non calcolabile: la copertura oraria complessiva è " + PctCopertura(coverage.OreComparabili, coverage.OreTeoriche, coverage.SogliaComplessivaPct) + " (" + I(coverage.OreComparabili) + " ore con un'energia misurata certa su " + I(coverage.OreTeoriche)
                + "), sotto la soglia di " + Lim(coverage.SogliaComplessivaPct) + " % (soglia DA CONFERMARE DAL PROPRIETARIO)." + (MotiviTesto(monthly, daily) is { Length: > 0 } mg ? " " + mg : "");
        }
        else if (monthly.Calcolabile) { basis = "mese"; outcome = monthly.Esito; sentence = monthly.Frase; }
        else if (daily.Calcolabile)
        {
            basis = "giorno"; outcome = daily.Esito;
            sentence = "I mesi non bastano (" + monthly.Motivo + "): il giudizio è sui giorni ed è provvisorio. " + daily.Frase;
        }
        else
        {
            basis = "nessuna"; outcome = EsitoVerdetto.NonCalcolabile;
            sentence = "Non calcolabile." + (MotiviTesto(monthly, daily) is { Length: > 0 } mg2 ? " " + mg2 : "");
        }
        var hints = new List<IndizioVerdetto>();
        if (IndizioUnita(days.Where(x => x.Contato).Select(x => exact[x.Nome]).ToList()) is { } u) hints.Add(u);
        if (IndizioSpostamento(pairs) is { } sh) hints.Add(sh);
        if (IndizioStagioni(days.Where(x => x.Contato).Select(x => (x.Nome, exact[x.Nome].M, exact[x.Nome].S)).ToList()) is { } se) hints.Add(se);
        return new RisultatoVerdetto(versione == VersioneVerdetto.V2 ? MetodoV2 : Metodo, da, cut > da ? cut : da, pairs.Count, pairs.Count(p => p.MisuratoKwh is not null), days, months, monthly, daily, basis, outcome, Parola(outcome), sentence, hints,
            versione == VersioneVerdetto.V2 ? LimitiV2 : Limiti, coverage, qualification);
    }

    /// <summary>The v2 limits: the v1 list with the three rules that changed (design 26.3).</summary>
    public static readonly IReadOnlyList<string> LimitiV2 = new[]
    {
        Limiti[0],
        "NMBE = Σ(misurato − modello) / (n · media del misurato) · 100: positivo quando le misure stanno sopra il modello. CV(RMSE) = √(Σ(misurato − modello)² / (n − 1)) / media del misurato · 100 (divisore n − 1, un parametro stimato: la media; DA CONFERMARE DAL PROPRIETARIO). n = mesi o giorni contati.",
        "I limiti si confrontano con i numeri NON arrotondati; l'arrotondamento a un decimale (a metà lontano da zero) serve solo alla visualizzazione. Il limite è dentro.",
        Limiti[2],
        "Copertura oraria complessiva: le ore con un'energia misurata certa devono essere almeno il " + Lim(SogliaCoperturaComplessivaPct) + " % delle ore del periodo, altrimenti il verdetto è «non calcolabile» (soglia DA CONFERMARE DAL PROPRIETARIO). Chiude il caso di un giorno con metà delle ore dentro un mese con metà dei giorni (circa un quarto delle ore).",
        Limiti[3], Limiti[4], Limiti[5], Limiti[6]
    };

    /// <summary>
    /// v0.4.43.1 (design 26.3.1) · Coverage figures on the hourly pairs of the period and the days and months already built. Gaps are runs of consecutive hours without a certain measured energy; an hour
    /// that does not follow the previous one by exactly one hour ends the run (the pairs are the hours of the period, so this does not happen in practice). The threshold is tested on integers.
    /// </summary>
    public static CoperturaVerdetto CalcolaCopertura(IReadOnlyList<CoppiaOraria> pairsOrdinate, IReadOnlyList<PeriodoVerdetto> days, IReadOnlyList<PeriodoVerdetto> months)
    {
        // the hours of the period are the ones of the pairs (the comparison writes a pair for every whole hour of the period, with the measured energy empty where it has none)
        return CalcolaCopertura(pairsOrdinate.Select(p => (p.OraUtc, p.MisuratoKwh is not null)).ToList(), pairsOrdinate.Count > 0 ? pairsOrdinate[0].OraUtc : (DateTime?)null, pairsOrdinate.Count, days, months);
    }

    /// <summary>
    /// v0.4.43.1 (design 26.3.1, MAT-017) · The same figures when the hours of the period are known from the INTERVAL and not from the pairs: «da» is the first hour, «oreTeoriche» the number of whole hours
    /// of the period; an hour for which there is no pair counts as an hour without a certain measured energy (a hole), never as a hour that is not part of the period.
    /// </summary>
    public static CoperturaVerdetto CalcolaCopertura(IReadOnlyList<(DateTime OraUtc, bool Misurata)> ore, DateTime? da, int oreTeoriche, IReadOnlyList<PeriodoVerdetto> days, IReadOnlyList<PeriodoVerdetto> months)
    {
        var have = new Dictionary<long, bool>();
        foreach (var (t, ok) in ore) have[t.Ticks] = ok;
        int comparable = 0, gaps = 0, longest = 0, run = 0, missing = 0;
        for (int i = 0; i < oreTeoriche && da is DateTime d0; i++)
        {
            bool measured = have.TryGetValue(d0.AddHours(i).Ticks, out var ok) && ok;
            if (measured) { comparable++; if (run > 0) longest = Math.Max(longest, run); run = 0; }
            else { missing++; if (run == 0) gaps++; run++; }
        }
        longest = Math.Max(longest, run);
        int theoretical = oreTeoriche;
        decimal Pc(int x, int y) => y == 0 ? 0m : Math.Round(100m * x / y, 1, MidpointRounding.AwayFromZero);
        decimal? PcN(int x, int y) => y == 0 ? null : Pc(x, y);
        int dayCounted = days.Count(d => d.Contato), monthCounted = months.Count(m => m.Contato);
        bool above = theoretical > 0 && (long)comparable * 100 >= (long)theoretical * (long)SogliaCoperturaComplessivaPct;   // 100 · comparable ≥ threshold · theoretical, integers
        return new CoperturaVerdetto(theoretical, comparable, Pc(comparable, theoretical), days.Count, dayCounted, PcN(dayCounted, days.Count), months.Count, monthCounted, PcN(monthCounted, months.Count),
            gaps, longest, missing == 0 ? null : Pc(longest, missing), comparable, SogliaCoperturaComplessivaPct, above);
    }

    public static string Parola(EsitoVerdetto e) => e switch { EsitoVerdetto.Coerente => ParolaCoerente, EsitoVerdetto.DaRivedere => ParolaDaRivedere, _ => ParolaNonCalcolabile };

    /// <summary>The verdict of one resolution on the exact sums (measured, model) of its counted periods.</summary>
    public static RisoluzioneVerdetto Risoluzione(string risoluzione, IReadOnlyList<(decimal M, decimal S)> contati, int minimo, decimal limiteNmbe, decimal limiteCv, bool provvisorio)
        => Risoluzione(risoluzione, contati, minimo, limiteNmbe, limiteCv, provvisorio, VersioneVerdetto.V1);

    public static RisoluzioneVerdetto Risoluzione(string risoluzione, IReadOnlyList<(decimal M, decimal S)> contati, int minimo, decimal limiteNmbe, decimal limiteCv, bool provvisorio, VersioneVerdetto versione)
    {
        bool month = risoluzione == "mese";
        string one = month ? "mese" : "giorno", many = month ? "mesi" : "giorni";
        int n = contati.Count;
        if (n < minimo)
            return new RisoluzioneVerdetto(risoluzione, n, minimo, false, "servono almeno " + I(minimo) + " " + many + " contati: " + (n == 1 ? "ne conta 1." : "ne contano " + I(n) + "."),
                null, limiteNmbe, limiteCv, provvisorio, EsitoVerdetto.NonCalcolabile, ParolaNonCalcolabile, "Non calcolabile sui " + many + ": servono almeno " + I(minimo) + " " + many + " contati, " + (n == 1 ? "ne conta 1." : "ne contano " + I(n) + "."));
        var met = Metriche(contati.Select(x => (x.M, x.S)).ToList(), versione);
        if (met.NmbePct is not decimal nmbe || met.CvRmsePct is not decimal cv)
        {
            string why = met.Motivo ?? "la media del misurato sui " + many + " contati è zero o negativa: NMBE e CV(RMSE) non si possono calcolare.";
            return new RisoluzioneVerdetto(risoluzione, n, minimo, false, why, met, limiteNmbe, limiteCv, provvisorio, EsitoVerdetto.NonCalcolabile, ParolaNonCalcolabile, "Non calcolabile sui " + many + ": " + why);
        }
        // v1 compares the numbers rounded to one decimal (v0.4.42); v2 compares the unrounded ones (rounding is for display only)
        decimal useNmbe = versione == VersioneVerdetto.V2 ? met.NmbeEsattaPct ?? nmbe : nmbe, useCv = versione == VersioneVerdetto.V2 ? met.CvRmseEsattaPct ?? cv : cv;
        bool okBias = Math.Abs(useNmbe) <= limiteNmbe, okCv = useCv <= limiteCv;
        var outcome = okBias && okCv ? EsitoVerdetto.Coerente : EsitoVerdetto.DaRivedere;
        string limits = "NMBE fra −" + Lim(limiteNmbe) + " % e +" + Lim(limiteNmbe) + " %, CV(RMSE) al più " + Lim(limiteCv) + " %";
        string numbers = "NMBE " + Pct(nmbe) + ", CV(RMSE) " + Math.Abs(cv).ToString("0.0", Inv) + " %";
        string totals = month ? "totali mensili" : "totali giornalieri";
        string sentence = outcome == EsitoVerdetto.Coerente
            ? "Sui " + totals + " di " + I(n) + " " + (n == 1 ? one : many) + " contati misure e modello concordano: " + numbers + ", entro i limiti (" + limits + ")."
            : "Sui " + totals + " di " + I(n) + " " + (n == 1 ? one : many) + " contati misure e modello non concordano: " + numbers + ", oltre i limiti (" + limits + "): "
              + (!okBias && !okCv ? "sia lo scarto medio sia la dispersione." : !okBias ? "lo scarto medio." : "la dispersione.");
        if (versione == VersioneVerdetto.V2 && ((Math.Abs(nmbe) <= limiteNmbe) != okBias || (cv <= limiteCv) != okCv))
            sentence += " Attenzione: il confronto col limite è fatto sul numero non arrotondato (NMBE " + Pct2(useNmbe) + ", CV(RMSE) " + Math.Abs(useCv).ToString("0.00", Inv) + " %); arrotondato a un decimale sembrerebbe dentro il limite.";
        if (provvisorio) sentence += " Limiti provvisori: ASHRAE Guideline 14 li dà per i dati orari, qui si applicano ai giorni.";
        return new RisoluzioneVerdetto(risoluzione, n, minimo, true, null, met, limiteNmbe, limiteCv, provvisorio, outcome, Parola(outcome), sentence);
    }

    /// <summary>The unit factors recognised by the first hint: the ratio measured / model and what it may mean.</summary>
    public static readonly IReadOnlyList<(decimal Fattore, string Testo)> Fattori = new[]
    {
        (1000m, "×1000: misure in Wh invece di kWh?"),
        (0.001m, "×0,001: misure in MWh invece di kWh, oppure modello in Wh?"),
        (3.6m, "×3,6: misure in MJ invece di kWh?"),
        (1m / 3.6m, "÷3,6: modello in MJ invece di kWh?"),
        (3600m, "×3600: misure in kJ invece di kWh?"),
        (1m / 3600m, "÷3600: modello in kJ invece di kWh?"),
        (3.6m / 1000m, "×0,0036: misure in MJ e modello in Wh?"),
        (1000m / 3.6m, "×277,8: misure in Wh e modello in MJ?")
    };

    /// <summary>
    /// Hint 1 · the median of measured / model over the counted days with a model above zero (nearest rank, no interpolation): within ±10 % of a unit factor → «possibile unità sbagliata».
    /// The nearest factor (relative distance) wins. Needs at least <see cref="MinimoGiorniUnita"/> such days.
    /// </summary>
    public static IndizioVerdetto? IndizioUnita(IReadOnlyList<(decimal M, decimal S)> giorniContati)
    {
        var ratios = giorniContati.Where(x => x.S > 0).Select(x => x.M / x.S).OrderBy(x => x).ToArray();
        if (ratios.Length < MinimoGiorniUnita) return null;
        decimal median = Utilita.PercentileRangoPiuVicino(ratios, 50);
        (decimal F, string T)? best = null; decimal bestDist = decimal.MaxValue;
        foreach (var (f, t) in Fattori)
        {
            decimal dist = Math.Abs(median / f - 1m);
            if (dist <= TolleranzaFattore && dist < bestDist) { best = (f, t); bestDist = dist; }
        }
        if (best is null) return null;
        return new IndizioVerdetto("UNITA", "Possibile unità sbagliata (" + best.Value.T + "): il rapporto mediano misurato/modello sui " + I(ratios.Length) + " giorni contati è " + Rapporto(median) + ".");
    }

    private static string Rapporto(decimal r)
    {
        if (r >= 1000m) return Math.Round(r, 0, MidpointRounding.AwayFromZero).ToString("#,0", Inv).Replace(",", "’");
        if (r >= 1m) return Math.Round(r, 2, MidpointRounding.AwayFromZero).ToString("0.00", Inv);
        return ((double)r).ToString("G3", Inv);
    }

    /// <summary>Pearson correlation of two equally long series; null when fewer than 3 values or one series is constant.</summary>
    public static double? Correlazione(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        int n = x.Count; if (n < 3 || y.Count != n) return null;
        double mx = 0, my = 0; for (int i = 0; i < n; i++) { mx += x[i]; my += y[i]; }
        mx /= n; my /= n;
        double sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < n; i++) { double a = x[i] - mx, b = y[i] - my; sxy += a * b; sxx += a * a; syy += b * b; }
        return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : null;
    }

    /// <summary>
    /// Hint 2 · the correlation of the hourly measured m(t) with the model s(t + k) for k = −12 … +12 hours, only on hours with a certain measured energy whose shifted hour is in the
    /// period. If the best k is not 0, it raises the correlation by at least 0.05 and both k and 0 have at least 168 paired hours: «possibile spostamento di N ore». Ties (correlations within
    /// <see cref="PariCorrelazione"/>) go to the smaller |k| (0 first), then to the positive k (v0.4.42, SP-3: written in design 24.5).
    /// </summary>
    public static IndizioVerdetto? IndizioSpostamento(IReadOnlyList<CoppiaOraria> ore)
    {
        var model = new Dictionary<long, decimal>();
        foreach (var p in ore) model[p.OraUtc.Ticks] = p.ModelloKwh;
        (double R, int N)? At(int k)
        {
            var xs = new List<double>(); var ys = new List<double>();
            foreach (var p in ore)
                if (p.MisuratoKwh is decimal m && model.TryGetValue(p.OraUtc.Ticks + k * TimeSpan.TicksPerHour, out var s)) { xs.Add((double)m); ys.Add((double)s); }
            var r = Correlazione(xs, ys);
            return r is double v ? (v, xs.Count) : null;
        }
        var zero = At(0);
        if (zero is null || zero.Value.N < MinimoOreSpostamento) return null;
        int bestK = 0; double bestR = zero.Value.R; int bestN = zero.Value.N;
        for (int step = 1; step <= SpostamentoMassimoOre; step++)
            foreach (int k in new[] { step, -step })
            {
                var r = At(k);
                if (r is { } v && v.N >= MinimoOreSpostamento && v.R > bestR + PariCorrelazione) { bestK = k; bestR = v.R; bestN = v.N; }   // v0.4.42 (SP-3): a tie (within PariCorrelazione) keeps the earlier k: smaller |k| first, then +k before −k
            }
        if (bestK == 0 || bestR - zero.Value.R < MiglioramentoMinimo - 1e-12) return null;
        int h = Math.Abs(bestK);
        return new IndizioVerdetto("SPOSTAMENTO", "Possibile spostamento di " + I(h) + (h == 1 ? " ora" : " ore") + " (ora legale/fuso/fine intervallo?): le misure di ogni ora somigliano di più al modello di "
            + I(h) + (h == 1 ? " ora " : " ore ") + (bestK > 0 ? "dopo" : "prima") + " (somiglianza da " + zero.Value.R.ToString("0.00", Inv) + " a " + bestR.ToString("0.00", Inv) + " su " + I(bestN) + " ore).");
    }

    /// <summary>
    /// Hint 3 · the sign of the bias by season, on the counted days: winter = December, January, February; summer = June, July, August (local months). Each season needs at least
    /// <see cref="MinimoGiorniStagione"/> counted days and a measured sum above zero. Bias = Σ(m − s) / Σm · 100, one decimal.
    /// </summary>
    public static IndizioVerdetto? IndizioStagioni(IReadOnlyList<(string Giorno, decimal M, decimal S)> giorniContati)
    {
        (int N, decimal? B) Season(int[] months)
        {
            var sel = giorniContati.Where(x => months.Contains(int.Parse(x.Giorno.Substring(5, 2), Inv))).ToList();
            decimal sm = sel.Sum(x => x.M), sd = sel.Sum(x => x.M - x.S);
            return (sel.Count, sm > 0 ? Math.Round(100m * sd / sm, 1, MidpointRounding.AwayFromZero) : null);
        }
        var w = Season(new[] { 12, 1, 2 }); var su = Season(new[] { 6, 7, 8 });
        if (w.N < MinimoGiorniStagione || su.N < MinimoGiorniStagione || w.B is not decimal bw || su.B is not decimal bs) return null;
        bool opposite = Math.Sign(bw) * Math.Sign(bs) < 0;
        return new IndizioVerdetto("STAGIONI", "Scarto per stagione: inverno (dicembre–febbraio, " + I(w.N) + " giorni) " + Pct(bw) + ", estate (giugno–agosto, " + I(su.N) + " giorni) " + Pct(bs)
            + (opposite ? "; segno opposto: il modello può sbagliare il riscaldamento o il raffrescamento più del carico di base." : "."));
    }
}
