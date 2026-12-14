using System.Globalization;

namespace SwissFm.Analisi;

/// <summary>v0.4.43.2 (phase H.1, design 27.2) · The four classes of the coverage qualification. A PRODUCT DESIGN PROPOSAL, not a norm: DA CONFERMARE DAL PROPRIETARIO.</summary>
public enum ClasseQualificazione { Alta, Buona, Parziale, Insufficiente }

/// <summary>
/// v0.4.43.3 (phase H, design 28) · The RULE that limits a good total to «parziale» because of a badly measured month. «V1» = the rule of 0.4.43.2 (kept, selectable, for reproduction): a counted month below 50 % OR a month with
/// no measured hour and at least 24 hours in the period. «V2» (default) = the same idea without the step at 24 hours: see <see cref="Qualificazione.Calcola"/>. A proposal: DA CONFERMARE DAL PROPRIETARIO.
/// </summary>
public enum RegolaQualificazione { V1, V2 }

/// <summary>One calendar month (Swiss local time) of the period: the hours of the period that fall in it, the hours with a certain measured energy, the share and its class; «Contato» = the month counts in the verdict.</summary>
public sealed record CoperturaMese(string Nome, int OreTeoriche, int OreComparabili, decimal CoperturaPct, ClasseQualificazione Classe, bool Contato);

/// <summary>One band of the distribution of the gaps (runs of consecutive hours without a certain measured energy): how many gaps and how many hours they hold.</summary>
public sealed record FasciaBuchi(string Fascia, int Numero, int Ore);

/// <summary>
/// v0.4.43.2 (phase H.1, design 27.2) · The qualification of the coverage written next to every verdict (v1 and v2): it changes NO number and NO word of the verdict.
/// «ClasseComplessiva» = class of the overall hourly coverage; «ClasseFinale» = the same, limited to «Parziale» when a counted month is itself «Insufficiente» (a good total must not hide a badly represented month)
/// OR when a month of the period has NO measured hour at all («MesiSenzaMisure»: v0.4.43.2 correction cycle 1, G-16; such a month is never «counted» in the verdict, so the first rule did not see it: twelve months with one empty
/// gave 91.6 % «buona» with no mention). The second rule is ADDITIVE: it changes no number and no word of the verdict, and nothing of the qualification when the period has no empty month. A proposal: DA CONFERMARE DAL PROPRIETARIO.
/// </summary>
public sealed record QualificazioneCopertura(string Metodo, ClasseQualificazione ClasseComplessiva, ClasseQualificazione ClasseFinale, bool Declassata, IReadOnlyList<string> MesiContatiInsufficienti,
    IReadOnlyList<CoperturaMese> Mesi, IReadOnlyList<decimal?> PercentualePerOraDelGiorno, IReadOnlyDictionary<ClasseQualificazione, int> GiorniPerClasse, IReadOnlyList<FasciaBuchi> Buchi, string Frase,
    IReadOnlyList<string>? MesiSenzaMisure = null, string Regola = "qualificazione v1", IReadOnlyList<string>? MesiMarginali = null, IReadOnlyList<string>? MesiNonContatiInsufficienti = null);

/// <summary>
/// v0.4.43.2 (phase H.1, design 27.2) · The classes: ≥ 95 % «alta»; ≥ 80 % and &lt; 95 % «buona»; ≥ 50 % and &lt; 80 % «parziale, con riserva»; &lt; 50 % «insufficiente». Intervals do not overlap; the test is on
/// INTEGERS (100 · comparable ≥ limit · theoretical), never on a rounded percentage. Nothing here is a norm: the owner decides (design 27.2.4).
/// </summary>
public static class Qualificazione
{
    public const string Metodo = "classi di copertura v1";
    public const int LimiteAltaPct = 95, LimiteBuonaPct = 80, LimiteParzialePct = 50;
    /// <summary>A month with no measured hour counts as «senza misure» only when the period holds at least this many hours of it (one full day): the sliver of a month at an edge of the period (an hour, a few hours) is not a month without measures.</summary>
    public const int OreMinimeMeseSenzaMisure = 24;
    public const string NomeRegolaV1 = "qualificazione v1", NomeRegolaV2 = "qualificazione v2";
    public static string NomeRegola(RegolaQualificazione r) => r == RegolaQualificazione.V1 ? NomeRegolaV1 : NomeRegolaV2;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static ClasseQualificazione Classe(int comparabili, int teoriche)
    {
        if (teoriche <= 0 || comparabili < 0) return ClasseQualificazione.Insufficiente;
        long c = (long)comparabili * 100, t = teoriche;
        if (c >= t * LimiteAltaPct) return ClasseQualificazione.Alta;
        if (c >= t * LimiteBuonaPct) return ClasseQualificazione.Buona;
        if (c >= t * LimiteParzialePct) return ClasseQualificazione.Parziale;
        return ClasseQualificazione.Insufficiente;
    }

    public static string Nome(ClasseQualificazione c) => c switch { ClasseQualificazione.Alta => "alta", ClasseQualificazione.Buona => "buona", ClasseQualificazione.Parziale => "parziale, con riserva", _ => "insufficiente" };
    public static string Codice(ClasseQualificazione c) => c switch { ClasseQualificazione.Alta => "ALTA", ClasseQualificazione.Buona => "BUONA", ClasseQualificazione.Parziale => "PARZIALE", _ => "INSUFFICIENTE" };
    public static string Intervallo(ClasseQualificazione c) => c switch
    {
        ClasseQualificazione.Alta => "95 % o più",
        ClasseQualificazione.Buona => "da 80 % (compreso) a meno di 95 %",
        ClasseQualificazione.Parziale => "da 50 % (compreso) a meno di 80 %",
        _ => "meno di 50 %"
    };

    /// <summary>The bands of the gap distribution, in hours (lower and upper end included).</summary>
    public static readonly IReadOnlyList<(string Nome, int Da, int A)> Fasce = new[] { ("1 ora", 1, 1), ("2-6 ore", 2, 6), ("7-24 ore", 7, 24), ("25-168 ore (fino a una settimana)", 25, 168), ("oltre 168 ore", 169, int.MaxValue) };

    /// <summary>The real length in hours of a Swiss local calendar month «yyyy-MM» (from local midnight of the first day to local midnight of the next month): 672 / 696 / 720 / 744, and 743 and 745 with the changes of the clock. Null when the name is not a month.</summary>
    public static long? OreDelMese(string nome, TimeZoneInfo fuso)
    {
        if (!DateTime.TryParseExact(nome + "-01", "yyyy-MM-dd", Inv, DateTimeStyles.None, out var first)) return null;
        var from = DateTime.SpecifyKind(first, DateTimeKind.Unspecified); var to = DateTime.SpecifyKind(first.AddMonths(1), DateTimeKind.Unspecified);
        return (long)Math.Round((TimeZoneInfo.ConvertTimeToUtc(to, fuso) - TimeZoneInfo.ConvertTimeToUtc(from, fuso)).TotalHours);
    }

    private static decimal Pc(int x, int y) => y == 0 ? 0m : Math.Round(100m * x / y, 1, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The qualification on the hours of the period: hour i is «da» + i hours, measured when it has a certain measured energy (the same hours as <see cref="Verdetto.CalcolaCopertura(IReadOnlyList{ValueTuple{DateTime,bool}},DateTime?,int,IReadOnlyList{PeriodoVerdetto},IReadOnlyList{PeriodoVerdetto})"/>).
    /// Months, days and the hour of the local day are those of the Swiss zone; a month is «counted» as in the verdict.
    /// </summary>
    public static QualificazioneCopertura Calcola(IReadOnlyList<(DateTime OraUtc, bool Misurata)> ore, DateTime? da, int oreTeoriche, IReadOnlyList<PeriodoVerdetto> mesiDelVerdetto, TimeZoneInfo fuso,
        RegolaQualificazione regola = RegolaQualificazione.V2)
    {
        var have = new Dictionary<long, bool>();
        foreach (var (t, ok) in ore) have[t.Ticks] = ok;
        var months = new SortedDictionary<string, (int T, int C)>(StringComparer.Ordinal);
        var days = new SortedDictionary<string, (int T, int C)>(StringComparer.Ordinal);
        var perHour = new (int T, int C)[24];
        var gaps = new List<int>();
        int run = 0, comparable = 0;
        for (int i = 0; i < oreTeoriche && da is DateTime d0; i++)
        {
            var t = d0.AddHours(i);
            bool measured = have.TryGetValue(t.Ticks, out var ok) && ok;
            var local = Utilita.DaLocale(t, fuso);
            string mk = local.ToString("yyyy-MM", Inv), dk = local.ToString("yyyy-MM-dd", Inv);
            months[mk] = months.TryGetValue(mk, out var m) ? (m.T + 1, m.C + (measured ? 1 : 0)) : (1, measured ? 1 : 0);
            days[dk] = days.TryGetValue(dk, out var d) ? (d.T + 1, d.C + (measured ? 1 : 0)) : (1, measured ? 1 : 0);
            perHour[local.Hour] = (perHour[local.Hour].T + 1, perHour[local.Hour].C + (measured ? 1 : 0));
            if (measured) { comparable++; if (run > 0) gaps.Add(run); run = 0; } else run++;
        }
        if (run > 0) gaps.Add(run);
        var counted = new HashSet<string>(mesiDelVerdetto.Where(x => x.Contato).Select(x => x.Nome), StringComparer.Ordinal);
        var monthList = months.Select(kv => new CoperturaMese(kv.Key, kv.Value.T, kv.Value.C, Pc(kv.Value.C, kv.Value.T), Classe(kv.Value.C, kv.Value.T), counted.Contains(kv.Key))).ToList();
        var dayClasses = new Dictionary<ClasseQualificazione, int>();
        foreach (ClasseQualificazione c in Enum.GetValues<ClasseQualificazione>()) dayClasses[c] = 0;
        foreach (var kv in days) dayClasses[Classe(kv.Value.C, kv.Value.T)]++;
        var bands = Fasce.Select(f => new FasciaBuchi(f.Nome, gaps.Count(g => g >= f.Da && g <= f.A), gaps.Where(g => g >= f.Da && g <= f.A).Sum())).ToList();
        var overall = Classe(comparable, oreTeoriche);
        var bad = monthList.Where(x => x.Contato && x.Classe == ClasseQualificazione.Insufficiente).Select(x => x.Nome).ToList();
        List<string> empty, partial = new(), marginal = new();
        if (regola == RegolaQualificazione.V1)
            empty = monthList.Where(x => x.OreComparabili == 0 && x.OreTeoriche >= OreMinimeMeseSenzaMisure && !bad.Contains(x.Nome)).Select(x => x.Nome).ToList();   // v0.4.43.2 G-16 (additive)
        else
        {
            // v0.4.43.3 (design 28): the months JUDGED are the counted ones and the months OF THE PERIOD (at least half of their hours inside the period: the same half as «a month counts with half of its days»);
            // a judged month whose own class is «insufficiente» limits a good total, whatever its measured hours (none, or a few): no step at 24 hours, no step between 0 and 1 measured hour.
            // A month with less than half of its hours inside the period (the sliver at an edge) is not judged: it is only NAMED.
            bool Judged(CoperturaMese x) => x.Contato || (OreDelMese(x.Nome, fuso) is long h && h > 0 && 2L * x.OreTeoriche >= h);
            empty = monthList.Where(x => !x.Contato && Judged(x) && x.OreComparabili == 0 && x.Classe == ClasseQualificazione.Insufficiente).Select(x => x.Nome).ToList();
            partial = monthList.Where(x => !x.Contato && Judged(x) && x.OreComparabili > 0 && x.Classe == ClasseQualificazione.Insufficiente).Select(x => x.Nome).ToList();
            marginal = monthList.Where(x => !Judged(x) && x.Classe == ClasseQualificazione.Insufficiente).Select(x => x.Nome).ToList();
        }
        var final = overall;
        bool lowered = false;
        if ((bad.Count > 0 || empty.Count > 0 || partial.Count > 0) && (overall == ClasseQualificazione.Alta || overall == ClasseQualificazione.Buona)) { final = ClasseQualificazione.Parziale; lowered = true; }
        var hourPct = perHour.Select(x => x.T == 0 ? (decimal?)null : Pc(x.C, x.T)).ToList();
        string Pm(IEnumerable<string> names) => string.Join(", ", monthList.Where(x => names.Contains(x.Nome)).Select(x => x.Nome + " (" + x.CoperturaPct.ToString("0.0", Inv) + " %)"));
        string sentence = "Qualificazione della copertura (proposta di progetto, non una norma; DA CONFERMARE DAL PROPRIETARIO): " + Nome(final) + ". Copertura oraria complessiva "
            + Pc(comparable, oreTeoriche).ToString("0.0", Inv) + " %: classe «" + Nome(overall) + "» (" + Intervallo(overall) + ")."
            + (lowered && bad.Count > 0 ? " Declassata a «parziale, con riserva» perché " + (bad.Count == 1 ? "un mese contato ha" : bad.Count.ToString(Inv) + " mesi contati hanno") + " una copertura oraria propria sotto il 50 %: "
                + Pm(bad) + "." : "")
            + (bad.Count > 0 && !lowered ? " Mesi contati con copertura propria sotto il 50 %: " + string.Join(", ", bad) + "." : "")
            // the second rule (G-16) speaks only when the period has a month with no measure at all: the sentences of every other period are the ones of 0.4.43.2
            + (empty.Count > 0 ? (lowered ? " Declassata a «parziale, con riserva»" + (bad.Count > 0 ? " anche" : "") + " perché " : " ") + (empty.Count == 1 ? (lowered ? "un mese del periodo non ha nessuna misura: " : "Un mese del periodo non ha nessuna misura: ") : empty.Count.ToString(Inv) + " mesi del periodo non hanno nessuna misura: ")
                + string.Join(", ", empty) + " (0.0 %)." : "")
            // v0.4.43.3 (rule v2 only): a month of the period with a few measured hours but its own coverage below 50 %; and the edge slivers with no measure, named and not judged
            + (partial.Count > 0 ? (lowered ? " Declassata a «parziale, con riserva»" + (bad.Count > 0 || empty.Count > 0 ? " anche" : "") + " perché " : " ")
                + (partial.Count == 1 ? (lowered ? "un mese del periodo, non contato, ha" : "Un mese del periodo, non contato, ha") : partial.Count.ToString(Inv) + " mesi del periodo, non contati, hanno") + " una copertura oraria propria sotto il 50 %: " + Pm(partial) + "." : "")
            + (marginal.Count > 0 && monthList.Any(x => marginal.Contains(x.Nome) && x.OreComparabili == 0 && x.OreTeoriche >= OreMinimeMeseSenzaMisure)
                ? " Ai margini del periodo, con meno della metà delle loro ore dentro il periodo e senza misure (non giudicati, non declassano): "
                    + string.Join(", ", monthList.Where(x => marginal.Contains(x.Nome) && x.OreComparabili == 0 && x.OreTeoriche >= OreMinimeMeseSenzaMisure).Select(x => x.Nome + " (" + x.OreTeoriche.ToString(Inv) + " ore)")) + "." : "");
        return new QualificazioneCopertura(Metodo, overall, final, lowered, bad, monthList, hourPct, dayClasses, bands, sentence, empty, NomeRegola(regola), regola == RegolaQualificazione.V1 ? new List<string>() : marginal, regola == RegolaQualificazione.V1 ? new List<string>() : empty.Concat(partial).ToList());
    }
}
