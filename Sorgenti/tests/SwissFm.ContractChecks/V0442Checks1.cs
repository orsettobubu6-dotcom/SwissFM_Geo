using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.42 · Section 24 of docs/designs/analisi-telemetria.md: «Misure contro modello», the pure definition «verdetto v1» (family raffronto). Every expected number is worked out BY HAND in
/// the comment next to it (and in 24.8 of the design), never taken from the code. Fixed instants only (never the clock). The real program is tried by tools/test_verdetto_v0442.py,
/// the page by tools/browser_verdetto_v0442.mjs.
/// </summary>
static class V0442Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);
    private static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    private static string Js(object? o) => JsonSerializer.Serialize(o);
    /// <summary>One pair for every whole UTC hour in [from, to): the function gives (model, measured or null).</summary>
    private static List<CoppiaOraria> Ore(DateTime from, DateTime to, Func<DateTime, (decimal S, decimal? M)> f)
    {
        var list = new List<CoppiaOraria>();
        for (var t = from; t < to; t = t.AddHours(1)) { var (s, m) = f(t); list.Add(new CoppiaOraria(t, s, m)); }
        return list;
    }
    private static Assembly? collector;
    private static Assembly Collector(string root)
    {
        if (collector is not null) return collector;
        foreach (string cfg in new[] { "Release", "Debug" })
        {
            string p = Path.Combine(root, "src", "SwissFm.Collector", "bin", cfg, "net10.0", "SwissFm.Raccoglitore.dll");
            if (File.Exists(p)) return collector = Assembly.LoadFrom(p);
        }
        throw new Exception("The collector is not built: build the solution first.");
    }
    private static Type T(string root, string name) => Collector(root).GetType(name) ?? throw new Exception(name + " not found");
    private static object? Call(Type t, string method, params object?[] args)
        => (t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(m => m.Name == method && m.GetParameters().Length == args.Length).FirstOrDefault() ?? throw new Exception(t.Name + "." + method + " not found")).Invoke(null, args);
    private static string Src(string root, params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "src", "SwissFm.Collector" }.Concat(parts).ToArray()));
    private static string Page(string root, string name) => Src(root, "Presentazione", "Pagina", name);

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.42 (24.3) NMBE e CV(RMSE) calcolati a mano: segno misurato − modello, n e non n − 1 (p = 0), un decimale, il limite è dentro", () =>
        {
            // A · four months (m, s): (100, 90) (110, 100) (90, 100) (120, 110). d = 10, 10, −10, 10; Σd = 20; Σm = 420; mean 105.
            // NMBE = 20 / (4 · 105) · 100 = 4.7619… → 4.8 %. Σd² = 400; √(400 / 4) = 10; CV = 10 / 105 · 100 = 9.5238… → 9.5 %.
            var a = Verdetto.Metriche(new List<(decimal, decimal)> { (100m, 90m), (110m, 100m), (90m, 100m), (120m, 110m) });
            Must(a.N == 4 && a.SommaMisurato == 420m && a.SommaModello == 400m && a.MediaMisurato == 105m && a.NmbePct == 4.8m && a.CvRmsePct == 9.5m, "example A: " + Js(a));
            // With n − 1 the numbers would be 20 / (3 · 105) = 6.3 % and √(400 / 3) / 105 = 11.0 %: the program gives 4.8 and 9.5, i.e. it divides by n (a case where n and n − 1 give different
            // rounded numbers also for the second measure is in V0442Checks2: 3.3 / 7.1 against 5.0 / 8.7). The old line «not 6.3 and not 11.0» was true by construction after the equality above.
            Must(Math.Round(20m / (3 * 105m) * 100m, 1) == 6.3m && Math.Round((decimal)Math.Sqrt(400.0 / 3) / 105m * 100m, 1) == 11.0m, "the n − 1 numbers worked out by hand are 6.3 and 11.0, different from the program's");
            var ra = Verdetto.Risoluzione("mese", new List<(decimal, decimal)> { (100m, 90m), (110m, 100m), (90m, 100m), (120m, 110m) }, 3, 5.0m, 15.0m, false);
            Must(ra.Calcolabile && ra.Esito == EsitoVerdetto.Coerente && ra.Parola == "coerente" && ra.Frase.Contains("NMBE +4.8 %") && ra.Frase.Contains("CV(RMSE) 9.5 %") && ra.Frase.Contains("entro i limiti"), "A is «coerente»: " + ra.Frase);
            // B · the fourth month (120, 100): d = 10, 10, −10, 20; Σd = 30 → 30 / 420 = 7.142… → 7.1 % (> 5); Σd² = 700; √175 = 13.228…; / 105 = 12.598… → 12.6 % (≤ 15)
            var rb = Verdetto.Risoluzione("mese", new List<(decimal, decimal)> { (100m, 90m), (110m, 100m), (90m, 100m), (120m, 100m) }, 3, 5.0m, 15.0m, false);
            Must(rb.Metriche!.NmbePct == 7.1m && rb.Metriche.CvRmsePct == 12.6m && rb.Esito == EsitoVerdetto.DaRivedere && rb.Parola == "da rivedere"
                && rb.Frase.EndsWith("lo scarto medio.") && rb.Frase.Contains("oltre i limiti"), "B is «da rivedere» for the bias only: " + Js(rb.Metriche) + " " + rb.Frase);
            // C · the edge, told apart from an EXACT comparison: four months m = 100, s = 94.96: every d = 5.04; Σd = 20.16, Σm = 400 → NMBE 5.04 → shows 5.0, and the limit 5 is inside → «coerente»
            // (an exact comparison, 5.04 > 5, would give «da rivedere»); CV = √(4 × 5.04² / 4) / 100 · 100 = 5.04 → 5.0. With s = 94.95: d = 5.05 → NMBE 5.05 → 5.1 (half away from zero) > 5 → «da rivedere».
            var rc = Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 94.96m), 4).ToList(), 3, 5.0m, 15.0m, false);
            Must(rc.Metriche!.NmbePct == 5.0m && rc.Metriche.CvRmsePct == 5.0m && rc.Esito == EsitoVerdetto.Coerente, "5.04 shows 5.0 and is inside: " + Js(rc.Metriche));
            var rc2 = Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 94.95m), 4).ToList(), 3, 5.0m, 15.0m, false);
            Must(rc2.Metriche!.NmbePct == 5.1m && rc2.Esito == EsitoVerdetto.DaRivedere, "5.05 shows 5.1 and is outside: " + Js(rc2.Metriche));
            // D · the measured below the model gives a NEGATIVE NMBE: (90, 100) × 3: Σd = −30, Σm = 270 → −11.1 %; CV = 10 / 90 = 11.1 %
            var rd = Verdetto.Risoluzione("mese", Enumerable.Repeat((90m, 100m), 3).ToList(), 3, 5.0m, 15.0m, false);
            Must(rd.Metriche!.NmbePct == -11.1m && rd.Metriche.CvRmsePct == 11.1m && rd.Esito == EsitoVerdetto.DaRivedere && rd.Frase.Contains("NMBE −11.1 %") && rd.Frase.EndsWith("lo scarto medio."), "sign: " + rd.Frase);
        });

        check("CONTRACT v0.4.42 (24.4) campione minimo e media non positiva: «non calcolabile» con il motivo; le tre parole", () =>
        {
            var two = Verdetto.Risoluzione("mese", new List<(decimal, decimal)> { (100m, 90m), (100m, 90m) }, Verdetto.MinimoMesi, 5m, 15m, false);
            Must(!two.Calcolabile && two.Metriche is null && two.Esito == EsitoVerdetto.NonCalcolabile && two.Parola == "non calcolabile" && two.Motivo == "servono almeno 3 mesi contati: ne contano 2.", "2 months: " + two.Motivo);
            var thirteen = Verdetto.Risoluzione("giorno", Enumerable.Repeat((26.4m, 24m), 13).ToList(), Verdetto.MinimoGiorni, 10m, 30m, true);
            Must(!thirteen.Calcolabile && thirteen.Motivo == "servono almeno 14 giorni contati: ne contano 13.", "13 days: " + thirteen.Motivo);
            var one = Verdetto.Risoluzione("giorno", new List<(decimal, decimal)> { (1m, 1m) }, 14, 10m, 30m, true);
            Must(one.Motivo == "servono almeno 14 giorni contati: ne conta 1.", one.Motivo!);
            // mean(m) = 0: (0, 1) (0, 2) (0, 3) → not computable, never a number
            var zero = Verdetto.Risoluzione("mese", new List<(decimal, decimal)> { (0m, 1m), (0m, 2m), (0m, 3m) }, 3, 5m, 15m, false);
            Must(!zero.Calcolabile && zero.Metriche!.NmbePct is null && zero.Metriche.CvRmsePct is null && zero.Motivo!.Contains("zero o negativa"), "mean 0: " + Js(zero));
            var neg = Verdetto.Metriche(new List<(decimal, decimal)> { (-2m, 1m), (1m, 1m) });
            Must(neg.NmbePct is null && neg.CvRmsePct is null && neg.MediaMisurato == -0.5m, "mean −0.5: " + Js(neg));
            Must(Verdetto.Metriche(new List<(decimal, decimal)>()).N == 0, "no pair");
            Must(Verdetto.Parola(EsitoVerdetto.Coerente) == "coerente" && Verdetto.Parola(EsitoVerdetto.DaRivedere) == "da rivedere" && Verdetto.Parola(EsitoVerdetto.NonCalcolabile) == "non calcolabile", "the three words");
            Must(Verdetto.Metodo == "verdetto v1" && Verdetto.LimiteNmbeMese == 5m && Verdetto.LimiteCvMese == 15m && Verdetto.LimiteNmbeGiorno == 10m && Verdetto.LimiteCvGiorno == 30m && Verdetto.MinimoMesi == 3 && Verdetto.MinimoGiorni == 14, "the declared constants");
        });

        check("CONTRACT v0.4.42 (24.2) giorni di 23 e 25 ore (29.03.2026, 25.10.2026): un giorno conta con almeno la metà delle SUE ore; un mese con almeno la metà dei suoi giorni", () =>
        {
            // 29.03.2026 in Switzerland: from 23:00 UTC of 28.03 to 22:00 UTC of 29.03 = 23 hours. 12 measured hours: 24 ≥ 23 → counts; 11: 22 < 23 → does not.
            DateTime d0 = U(2026, 3, 28, 23), d1 = U(2026, 3, 29, 22);
            var p12 = Ore(d0, d1, t => (1m, (t - d0).TotalHours < 12 ? 2m : null));
            var v12 = Verdetto.Calcola(p12, d0, d1, U(2026, 12, 1), Zurigo);
            Must(v12.Giorni.Count == 1 && v12.Giorni[0].Nome == "2026-03-29" && v12.Giorni[0].Parti == 23 && v12.Giorni[0].PartiUsate == 12 && v12.Giorni[0].Contato
                && v12.Giorni[0].MisuratoKwh == 24m && v12.Giorni[0].ModelloKwh == 12m && v12.Giorni[0].DifferenzaKwh == 12m, "23-hour day, 12 hours: counts, sums on the SAME 12 hours: " + Js(v12.Giorni[0]));
            var v11 = Verdetto.Calcola(Ore(d0, d1, t => (1m, (t - d0).TotalHours < 11 ? 2m : null)), d0, d1, U(2026, 12, 1), Zurigo);
            Must(!v11.Giorni[0].Contato && v11.Giorni[0].MisuratoKwh is null && v11.Giorni[0].Motivo == "ore con un'energia misurata certa: 11 su 23, meno della metà", "23-hour day, 11 hours: " + Js(v11.Giorni[0]));
            // 25.10.2026: from 22:00 UTC of 24.10 to 23:00 UTC of 25.10 = 25 hours. 13: 26 ≥ 25 → counts; 12: 24 < 25 → does not.
            DateTime e0 = U(2026, 10, 24, 22), e1 = U(2026, 10, 25, 23);
            var v13 = Verdetto.Calcola(Ore(e0, e1, t => (1m, (t - e0).TotalHours < 13 ? 1m : null)), e0, e1, U(2026, 12, 1), Zurigo);
            Must(v13.Giorni.Count == 1 && v13.Giorni[0].Parti == 25 && v13.Giorni[0].PartiUsate == 13 && v13.Giorni[0].Contato, "25-hour day, 13 hours: " + Js(v13.Giorni[0]));
            var v12b = Verdetto.Calcola(Ore(e0, e1, t => (1m, (t - e0).TotalHours < 12 ? 1m : null)), e0, e1, U(2026, 12, 1), Zurigo);
            Must(!v12b.Giorni[0].Contato && v12b.Giorni[0].Motivo == "ore con un'energia misurata certa: 12 su 25, meno della metà", "25-hour day, 12 hours: " + Js(v12b.Giorni[0]));
            // a day cut by the period counts its WHOLE calendar hours: the period starts at 12:00 Swiss (11:00 UTC) of 02.12.2026, 12 hours all measured: 12 of 24 → counts (exactly half);
            // starting at 13:00 Swiss: 11 of 24 → does not, and the reason says the day is cut
            var cut12 = Verdetto.Calcola(Ore(U(2026, 12, 2, 11), U(2026, 12, 2, 23), _ => (1m, 1m)), U(2026, 12, 2, 11), U(2026, 12, 2, 23), U(2026, 12, 10), Zurigo);
            Must(cut12.Giorni[0].Parti == 24 && cut12.Giorni[0].PartiUsate == 12 && cut12.Giorni[0].Contato, Js(cut12.Giorni[0]));
            var cut11 = Verdetto.Calcola(Ore(U(2026, 12, 2, 12), U(2026, 12, 2, 23), _ => (1m, 1m)), U(2026, 12, 2, 12), U(2026, 12, 2, 23), U(2026, 12, 10), Zurigo);
            Must(!cut11.Giorni[0].Contato && cut11.Giorni[0].Motivo!.EndsWith("(una parte del giorno è fuori dal periodo o non è ancora passata)"), Js(cut11.Giorni[0]));
            // February 2026 (28 days): 14 counted days → the month counts (28 ≥ 28), its sums are those of the 14 days; 13 → it does not
            DateTime f0 = U(2026, 1, 31, 23), f14 = U(2026, 2, 14, 23), f13 = U(2026, 2, 13, 23), fEnd = U(2026, 2, 28, 23);
            var m14 = Verdetto.Calcola(Ore(f0, fEnd, t => (1m, t < f14 ? 1.5m : null)), f0, fEnd, U(2026, 12, 1), Zurigo);
            Must(m14.Mesi.Count == 1 && m14.Mesi[0].Nome == "2026-02" && m14.Mesi[0].Parti == 28 && m14.Mesi[0].PartiUsate == 14 && m14.Mesi[0].Contato
                && m14.Mesi[0].MisuratoKwh == 504m && m14.Mesi[0].ModelloKwh == 336m && m14.Mesi[0].DifferenzaKwh == 168m, "14 days × 24 h: 504 measured, 336 model: " + Js(m14.Mesi[0]));
            var m13 = Verdetto.Calcola(Ore(f0, fEnd, t => (1m, t < f13 ? 1.5m : null)), f0, fEnd, U(2026, 12, 1), Zurigo);
            Must(!m13.Mesi[0].Contato && m13.Mesi[0].Motivo == "giorni contati: 13 su 28, meno della metà", Js(m13.Mesi[0]));
            Must(m14.OreDelPeriodo == 672 && m14.OreUsate == 336, "hours of the period and used: " + m14.OreDelPeriodo + " " + m14.OreUsate);
        });

        check("CONTRACT v0.4.42 (24.4, esempi E e F) verdetto complessivo: mesi se calcolabili, altrimenti giorni provvisori, altrimenti non calcolabile", () =>
        {
            // E · January–March 2026, every hour measured 1.0 kWh; model 0.9 (January), 1.0 (February), 1.1 (March). March has 743 hours (29.03 has 23).
            // Months: m 744, 672, 743; s 669.6, 672, 817.3; d 74.4, 0, −74.3. Σd = 0.1, Σm = 2'159 → NMBE 0.0046 % → 0.0 %. Σd² = 5'535.36 + 0 + 5'520.49 = 11'055.85;
            // √(11'055.85 / 3) = 60.7066; mean 719.667 → CV 8.4354 → 8.4 %: «coerente» on the months (base «mese»).
            // Days: 31 × (24, 21.6), 28 × (24, 24), 30 × (24, 26.4), 1 × (23, 25.3): Σd² = 178.56 + 172.8 + 5.29 = 356.65; √(356.65 / 90) = 1.99067; mean 23.98889 → CV 8.2983 → 8.3 %.
            DateTime a0 = U(2025, 12, 31, 23), a1 = U(2026, 3, 31, 22);
            var pairs = Ore(a0, a1, t => (TimeZoneInfo.ConvertTimeFromUtc(t, Zurigo).Month switch { 1 => 0.9m, 2 => 1.0m, _ => 1.1m }, 1.0m));
            var v = Verdetto.Calcola(pairs, a0, a1, U(2026, 12, 1), Zurigo);
            Must(v.Mesi.Count == 3 && v.Mesi.All(x => x.Contato) && v.Mesi[2].MisuratoKwh == 743m && v.Mesi[2].ModelloKwh == 817.3m && v.Mesi[0].ModelloKwh == 669.6m, "three months: " + Js(v.Mesi));
            Must(v.Mensile.Calcolabile && v.Mensile.Metriche!.NmbePct == 0.0m && v.Mensile.Metriche.CvRmsePct == 8.4m && v.Mensile.Esito == EsitoVerdetto.Coerente, "months: " + Js(v.Mensile.Metriche));
            Must(v.Giornaliera.Calcolabile && v.Giornaliera.Contati == 90 && v.Giornaliera.Metriche!.CvRmsePct == 8.3m && v.Giornaliera.Metriche.NmbePct == 0.0m && v.Giornaliera.Provvisorio, "days: " + Js(v.Giornaliera.Metriche));
            Must(v.Base == "mese" && v.Esito == EsitoVerdetto.Coerente && v.Parola == "coerente" && v.Frase == v.Mensile.Frase && v.Giorni.Count == 90 && v.Giorni.Single(x => x.Nome == "2026-03-29").Parti == 23, "overall: months; " + v.Frase);
            // F · 14 days of January 2026, every hour m 1.1, s 1.0: each day (26.4, 24.0), d = 2.4 → NMBE 2.4 / 26.4 = 9.0909 → 9.1 %, CV 9.1 % (≤ 10 and ≤ 30).
            // January: 14 counted days of 31 → the month does not count → months: 0 → base «giorno», provisional.
            DateTime b0 = U(2025, 12, 31, 23), b1 = U(2026, 1, 14, 23);
            var f = Verdetto.Calcola(Ore(b0, b1, _ => (1.0m, 1.1m)), b0, b1, U(2026, 12, 1), Zurigo);
            Must(!f.Mensile.Calcolabile && f.Mensile.Motivo == "servono almeno 3 mesi contati: ne contano 0." && f.Mesi[0].Motivo == "giorni contati: 14 su 31, meno della metà", "F months: " + Js(f.Mensile));
            Must(f.Giornaliera.Calcolabile && f.Giornaliera.Metriche!.NmbePct == 9.1m && f.Giornaliera.Metriche.CvRmsePct == 9.1m && f.Giornaliera.Esito == EsitoVerdetto.Coerente, "F days: " + Js(f.Giornaliera.Metriche));
            Must(f.Base == "giorno" && f.Esito == EsitoVerdetto.Coerente && f.Frase.StartsWith("I mesi non bastano (servono almeno 3 mesi contati: ne contano 0.): il giudizio è sui giorni ed è provvisorio. ")
                && f.Frase.Contains("Limiti provvisori: ASHRAE Guideline 14 li dà per i dati orari, qui si applicano ai giorni."), "F overall: " + f.Frase);
            // 13 days: neither resolution → «non calcolabile», both reasons named
            var g = Verdetto.Calcola(Ore(b0, U(2026, 1, 13, 23), _ => (1.0m, 1.1m)), b0, U(2026, 1, 13, 23), U(2026, 12, 1), Zurigo);
            Must(g.Base == "nessuna" && g.Esito == EsitoVerdetto.NonCalcolabile && g.Parola == "non calcolabile"
                && g.Frase == "Non calcolabile. Mesi: servono almeno 3 mesi contati: ne contano 0. Giorni: servono almeno 14 giorni contati: ne contano 13.", g.Frase);
            // the period after «adesso» does not exist: with adesso = 07.01.2026 00:00 UTC only six days (01.01 … 06.01) and one hour of 07.01 exist
            var early = Verdetto.Calcola(Ore(b0, U(2026, 1, 7), _ => (1.0m, 1.1m)), b0, b1, U(2026, 1, 7), Zurigo);
            Must(early.AUtc == U(2026, 1, 7) && early.Giorni.Count == 7 && early.Giorni.Count(x => x.Contato) == 6 && !early.Giorni[6].Contato, "cut at now: " + Js(early.Giorni.Select(x => x.Nome + ":" + x.PartiUsate)));
            Must(v.Limiti.SequenceEqual(Verdetto.Limiti) && v.Limiti.Any(x => x.Contains("PROVVISORIA")) && v.Limiti.Any(x => x.Contains("p = 0")), "the limits travel with the result");
        });

        check("CONTRACT v0.4.42 (24.5) indizi con serie costruite: fattore d'unità, spostamento d'ora, segno per stagione; non cambiano il verdetto", () =>
        {
            // unit: three days with measured/model ≈ 995.85 (24'000 / 24.1) → within 10 % of 1000 → «×1000»
            var u = Verdetto.IndizioUnita(Enumerable.Repeat((24000m, 24.1m), 3).ToList());
            Must(u is not null && u.Codice == "UNITA" && u.Frase.Contains("×1000: misure in Wh invece di kWh?") && u.Frase.Contains("sui 3 giorni contati è 995.85"), "×1000: " + u?.Frase);
            // ratio 3.5 → within 10 % of 3.6 (3.5 / 3.6 = 0.972); ratio 3.2 → 0.889: outside 10 % of 3.6 and of every other factor → no hint
            Must(Verdetto.IndizioUnita(Enumerable.Repeat((35m, 10m), 3).ToList())?.Frase.Contains("×3,6") == true, "3.6");
            Must(Verdetto.IndizioUnita(Enumerable.Repeat((32m, 10m), 3).ToList()) is null, "3.2: no factor");
            Must(Verdetto.IndizioUnita(Enumerable.Repeat((11m, 10m), 5).ToList()) is null, "1.1: no hint");
            Must(Verdetto.IndizioUnita(Enumerable.Repeat((24000m, 24m), 2).ToList()) is null, "two days are not enough");
            // the median by nearest rank: ratios 1, 1000, 1000 → rank 2 → 1000; ratios 1, 1, 1000 → 1 → no hint
            Must(Verdetto.IndizioUnita(new List<(decimal, decimal)> { (1m, 1m), (1000m, 1m), (1000m, 1m) }) is not null && Verdetto.IndizioUnita(new List<(decimal, decimal)> { (1m, 1m), (1m, 1m), (1000m, 1m) }) is null, "median");
            Must(Verdetto.IndizioUnita(new List<(decimal, decimal)> { (24m, 0m), (24m, 0m), (24m, 0m) }) is null, "a model at zero is left out");

            // shift: model profile P[hour], measured at hour t = P[hour + 1]: m(t) = s(t + 1) → best k = +1, r = 1.00; 240 hours (10 days)
            decimal[] P = { 1, 1, 1, 1, 1, 2, 4, 7, 9, 10, 10, 9, 6, 9, 10, 9, 8, 6, 4, 3, 2, 1, 1, 1 };
            DateTime s0 = U(2026, 1, 5), s1 = U(2026, 1, 15);
            var shifted = Ore(s0, s1, t => (P[t.Hour], P[(t.Hour + 1) % 24]));
            var sh = Verdetto.IndizioSpostamento(shifted);
            Must(sh is not null && sh.Codice == "SPOSTAMENTO" && sh.Frase.StartsWith("Possibile spostamento di 1 ora (ora legale/fuso/fine intervallo?)") && sh.Frase.Contains("modello di 1 ora dopo") && sh.Frase.Contains(" a 1.00 su 239 ore"), "shift +1: " + sh?.Frase);
            var back = Verdetto.IndizioSpostamento(Ore(s0, s1, t => (P[t.Hour], P[(t.Hour + 21) % 24])));   // m(t) = s(t − 3)
            Must(back is not null && back.Frase.Contains("Possibile spostamento di 3 ore") && back.Frase.Contains("modello di 3 ore prima"), "shift −3: " + back?.Frase);
            Must(Verdetto.IndizioSpostamento(Ore(s0, s1, t => (P[t.Hour], 1.1m * P[t.Hour]))) is null, "no shift: no hint");
            Must(Verdetto.IndizioSpostamento(Ore(s0, s0.AddHours(167), t => (P[t.Hour], P[(t.Hour + 1) % 24]))) is null, "fewer than 168 paired hours: no hint");
            // the verdict is the same with and without the hint: the shifted series over 10 days has 10 counted days → not computable in both cases (min 14)
            var withHint = Verdetto.Calcola(shifted, s0, s1, U(2026, 12, 1), Zurigo);
            Must(withHint.Indizi.Any(x => x.Codice == "SPOSTAMENTO") && withHint.Esito == EsitoVerdetto.NonCalcolabile, "the hint does not decide");
            var e0 = U(2025, 12, 31, 23); var e1 = U(2026, 1, 14, 23);
            var shiftedOk = Verdetto.Calcola(Ore(e0, e1, t => (P[t.Hour], 1.05m * P[(t.Hour + 1) % 24])), e0, e1, U(2026, 12, 1), Zurigo);
            var plainOk = Verdetto.Calcola(Ore(e0, e1, t => (P[t.Hour], 1.05m * P[t.Hour])), e0, e1, U(2026, 12, 1), Zurigo);
            Must(shiftedOk.Indizi.Any(x => x.Codice == "SPOSTAMENTO") && !plainOk.Indizi.Any() && shiftedOk.Esito == plainOk.Esito && shiftedOk.Giornaliera.Metriche!.NmbePct == plainOk.Giornaliera.Metriche!.NmbePct,
                "same daily sums, same verdict, one with the hint: " + Js(shiftedOk.Giornaliera.Metriche) + " " + Js(plainOk.Giornaliera.Metriche));

            // seasons: 7 winter days (30, 25): Σd = 35, Σm = 210 → +16.7 %; 7 summer days (20, 25): Σd = −35, Σm = 140 → −25.0 % → opposite signs
            var days = Enumerable.Range(1, 7).Select(i => ("2026-01-0" + i.ToString(Inv), 30m, 25m)).Concat(Enumerable.Range(1, 7).Select(i => ("2026-07-0" + i.ToString(Inv), 20m, 25m))).ToList();
            var se = Verdetto.IndizioStagioni(days);
            Must(se is not null && se.Codice == "STAGIONI" && se.Frase == "Scarto per stagione: inverno (dicembre–febbraio, 7 giorni) +16.7 %, estate (giugno–agosto, 7 giorni) −25.0 %; segno opposto: il modello può sbagliare il riscaldamento o il raffrescamento più del carico di base.", se?.Frase ?? "null");
            Must(Verdetto.IndizioStagioni(days.Take(13).ToList()) is null, "six summer days: no hint");
            var same = Enumerable.Range(1, 7).Select(i => ("2026-02-0" + i.ToString(Inv), 30m, 25m)).Concat(Enumerable.Range(1, 7).Select(i => ("2026-08-0" + i.ToString(Inv), 26m, 25m))).ToList();
            var se2 = Verdetto.IndizioStagioni(same);   // winter +16.7 %, summer Σd = 7, Σm = 182 → +3.8 %
            Must(se2 is not null && se2.Frase.EndsWith("estate (giugno–agosto, 7 giorni) +3.8 %.") && !se2.Frase.Contains("opposto"), se2?.Frase ?? "null");
            Must(Verdetto.Correlazione(new double[] { 1, 2, 3 }, new double[] { 2, 4, 6 }) is double r1 && Math.Abs(r1 - 1) < 1e-12 && Verdetto.Correlazione(new double[] { 1, 1, 1 }, new double[] { 1, 2, 3 }) is null, "Pearson");
        });

        check("CONTRACT v0.4.42 (24.2, 24.9) «confronto v1» non cambia: l'esempio della 0.4.33 dà gli stessi numeri e le sue ore sono quelle che legge il verdetto", () =>
        {
            // the example of V0433Checks1 («il modello conta solo le ore usate»), with the same hand numbers: model = local solar hour (key % 24)
            var rows = new List<(string, string)>();
            for (var t = new DateTime(2023, 1, 1); t.Year == 2023; t = t.AddHours(1)) rows.Add((t.ToString("yyyy-MM-dd HH:mm:ss", Inv), (ModelloOrario.Chiave(t.Month, t.Day, t.Hour) % 24).ToString(Inv)));
            var model = ModelloOrario.Costruisci(rows, false).Modello!;
            Lettura V(DateTime t, long m) => new(t, m, QualitaLettura.Valida);
            var l = new List<Lettura> { V(U(2026, 11, 20, 10), 100000), V(U(2026, 11, 20, 11), 110000), V(U(2026, 11, 20, 12), 125000), V(U(2026, 11, 20, 13), 145000), V(U(2026, 11, 20, 16), 200000),
                new(U(2026, 11, 20, 14), 150000, QualitaLettura.DaVerificare, "INDICE_FUORI_ORDINE"), new(U(2026, 11, 20, 15), 170000, QualitaLettura.Rifiutata, "INDICE_FUORI_ORDINE") };
            var r = ConfrontoModello.Calcola(model, new List<DatiMisura> { new(true, false, 300, l) }, U(2026, 11, 20, 10), U(2026, 11, 20, 16), U(2026, 12, 1), Zurigo);
            Must(r.Base.OreDelPeriodo == 6 && r.Base.OreUsate == 3 && r.SoloValide.Totale!.MisuratoKwh == 45m && r.SoloValide.Totale.ModelloKwh == 36m && r.SoloValide.Totale.ScartoPct == 25.0m
                && r.Tutte.Totale!.MisuratoKwh == 100m && r.Tutte.Totale.ModelloKwh == 81m && r.Tutte.Totale.ScartoPct == 23.5m && r.Effetto.ScartoKwh == 10m && r.Effetto.ScartoPctPunti == -1.5m
                && r.SoloValide.Scarto.OreUsate == new StatisticheScarto(3, 3m, 3m, -1m, 7m, 2, 1, 0), "the numbers of 0.4.33 are unchanged");
            // the hours read by the verdict: 10:00 (11, 10), 11:00 (12, 15), 12:00 (13, 20), 13:00 (14, —: both ends find the 13:00 reading), 14:00 and 15:00 (no valid reading at their end)
            var h = r.OreSoloValide;
            Must(h.Count == 6 && h[0] == new CoppiaOraria(U(2026, 11, 20, 10), 11m, 10m) && h[1] == new CoppiaOraria(U(2026, 11, 20, 11), 12m, 15m) && h[2] == new CoppiaOraria(U(2026, 11, 20, 12), 13m, 20m)
                && h.Skip(3).All(x => x.MisuratoKwh is null) && h[5].ModelloKwh == 16m, "pairs: " + Js(h));
            Must(h.Where(x => x.MisuratoKwh is not null).Sum(x => x.MisuratoKwh!.Value) == r.SoloValide.Totale!.MisuratoKwh && h.Where(x => x.MisuratoKwh is not null).Sum(x => x.ModelloKwh) == r.SoloValide.Totale!.ModelloKwh, "the same hours as the total");
            var v = Verdetto.Calcola(h, U(2026, 11, 20, 10), U(2026, 11, 20, 16), U(2026, 12, 1), Zurigo);
            Must(v.OreDelPeriodo == 6 && v.OreUsate == 3 && v.Giorni.Count == 1 && !v.Giorni[0].Contato && v.Giorni[0].Motivo!.StartsWith("ore con un'energia misurata certa: 3 su 24"), "3 hours of a 24-hour day: " + Js(v.Giorni));
            // the answer of /analisi/confronto is the same as before: compared over HTTP, whole, with a stored expected value (tools/test_verdetto_v0442.py)
        });

        check("CONTRACT v0.4.42 (24.6) ancora dieci rotte di scrittura (conteggio vero nel codice); il CSV comincia con il titolo (con le righe dei dati inventati solo per il modello finto); le rotte, /api/letture e il rapporto sono provati sul programma vero (tools/test_verdetto_v0442.py)", () =>
        {
            // the routes, the key, the heavy-work limit, /api/letture and the report are tried over HTTP on the real program (test_verdetto_v0442.py); no source text is searched for them here
            int writes = 0;
            foreach (var f in Directory.GetFiles(Path.Combine(root, "src", "SwissFm.Collector"), "*.cs", SearchOption.AllDirectories).Where(p => !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
                writes += System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"app\.Map(Post|Put|Delete|Patch)\(").Count;
            Must(writes == 10, "still ten write routes: " + writes);
            // the CSV, built by the real function on a real result; it starts with the invented-data lines only when asked (the JSON answer, its family and method: over HTTP)
            DateTime b0 = U(2025, 12, 31, 23), b1 = U(2026, 1, 14, 23);
            var v = Verdetto.Calcola(Ore(b0, b1, _ => (1.0m, 1.1m)), b0, b1, U(2026, 12, 1), Zurigo);
            var m = Activator.CreateInstance(T(root, "SwissFm.Collector.Modello"), "M-A", "Modello A", "a.csv", "a.csv", "col", false, new List<string> { "S" }, true)!;
            var csvType = T(root, "SwissFm.Collector.Presentazione.RispostaVerdetto");
            string plain = (string)Call(csvType, "Csv", m, v, U(2026, 12, 6), false)!, invented = (string)Call(csvType, "Csv", m, v, U(2026, 12, 6), true)!;
            Must(plain.StartsWith("# Misure contro modello «M-A» (Modello A)") && !plain.Contains("DATI INVENTATI") && invented.StartsWith("# DATI INVENTATI: sensori di prova, letture generate dal programma. Non sono misure.\n# Sensori finti:"), "the CSV: title first; the invented-data lines first for the invented model");
        });

        check("CONTRACT v0.4.42 (24.6) la vista «Misure contro modello»: pulsante, sezione, script dopo analisi.js, nulla in linea né da fuori; forma e parola, tratti corti per il modello; schede sul telefono", () =>
        {
            string html = Page(root, "index.html"), js = Page(root, "verdetto.js"), css = Page(root, "verdetto.css"), ana = Page(root, "analisi.js");
            Must(html.Contains("<button type=\"button\" class=\"vista\" id=\"b-verdetto\" aria-pressed=\"false\">Misure contro modello</button>") && html.Contains("<div id=\"vista-verdetto\" hidden>")
                && html.Contains("<script src=\"/assets/analisi.js\"></script>\n<script src=\"/assets/verdetto.js\"></script>") && html.Contains("<link rel=\"stylesheet\" href=\"/assets/verdetto.css\">"), "the view in the page");
            Must(!html.Contains("<script>") && !html.Contains("style=") && !html.Contains("http") && !js.Contains("/api/") && !js.Contains("innerHTML") && !js.Contains("toLocaleString"), "nothing inline, nothing from outside, no interface path");
            foreach (string p in new[] { "Ultimi 30 giorni", "Ultimi 12 mesi", "Anno civile scorso", "Personalizzato" }) Must(html.Contains(">" + p + "<"), "preset " + p);
            Must(js.Contains("'/pagina/verdetto?'") && js.Contains("'&formato=csv'") && js.Contains("'stroke-dasharray'] = dash") && js.Contains("scala('modello_kwh', 'modello', '3 4')") && js.Contains("C.shape(") && js.Contains("classList.add('schede')")
                && js.Contains("Famiglia: raffronto") && js.Contains("Indizi (non cambiano il verdetto)"), "verdict with shape, model with short dashes, cards on a phone, the labels");
            Must(ana.Contains("verdetto: 'Misure contro modello'") && ana.Contains("'confronto', 'verdetto', 'impostazioni'") && ana.Contains("C.verdetto.apri()"), "the navigation knows the view");
            Must(!System.Text.RegularExpressions.Regex.IsMatch(css, "(transition|animation):(?!none)") && css.Contains("prefers-reduced-motion") && !css.Contains("url(") && css.Contains("focus-visible"), "no motion, nothing from outside, visible focus");
        });

        check("CONTRACT v0.4.42 versione 0.4.42 per il Raccoglitore e la biblioteca; SwissFM Geo resta 0.4.34; LEGGIMI con le novità della 0.4.42 sopra quelle della 0.4.41, ASCII con CRLF; i tre file .cmd; disegno, sezione 24", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24" && Collector(root).GetName().Version!.ToString(3) == "0.4.44", "Collector version");
            Must(typeof(Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version");
            Must(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>"), "SwissFM Geo DEV version");
            string dir = Path.Combine(root, "packaging", "raccoglitore");
            byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "LEGGIMI.txt"));
            string readme = Encoding.ASCII.GetString(bytes);
            Must(bytes.All(b => b < 128) && !readme.Replace("\r\n", "").Contains('\n') && !readme.Replace("\r\n", "").Contains('\r'), "LEGGIMI: ASCII, CRLF only");
            int n42 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.42", StringComparison.Ordinal), n41 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.41", StringComparison.Ordinal);
            Must(readme.StartsWith("RACCOGLITORE DEI SENSORI - versione 0.4.44.24") && n42 > 0 && n42 < n41, "title, news above those of 0.4.41");
            Must(readme.Contains("Misure contro modello") && readme.Contains("NMBE") && readme.Contains("CV(RMSE)") && readme.Contains("non calcolabile") && readme.Contains("CESAR-P"), "the news name the view, the metrics, the honest rule and CESAR-P");
            foreach (string f in new[] { "Avvia_Raccoglitore.cmd", "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" })
            {
                byte[] b = File.ReadAllBytes(Path.Combine(dir, f)); string text = Encoding.ASCII.GetString(b);
                Must(b.All(x => x < 128) && !text.Replace("\r\n", "").Contains('\n') && text.Contains("v0.4.44.24"), f + ": ASCII, CRLF, version 0.4.43");
            }
            string design = File.ReadAllText(Path.Combine(root, "docs", "designs", "analisi-telemetria.md"));
            int s24 = design.IndexOf("# Aggiunta del 05.12.2026 (v0.4.42) · Misure contro modello", StringComparison.Ordinal);
            Must(s24 > design.IndexOf("## 23.10", StringComparison.Ordinal) && design.Contains("## 24.8 · Esempi con i numeri") && design.Contains("## 24.10 · Scelte fatte da chi ha realizzato") && design.IndexOf("DA CONFERMARE DAL PROPRIETARIO", s24, StringComparison.Ordinal) > s24
                && design.Contains("`verdetto v1`") && design.Contains("CESAR-P"), "the design has section 24, after section 23");
            Must(File.ReadAllText(Path.Combine(root, "docs", "RACCOGLITORE_V0431.md")).Contains("## v0.4.43 ·") && File.ReadAllText(Path.Combine(root, "README.md")).StartsWith("# Raccoglitore dei sensori v0.4.44.24 "), "the note and the README");
        });
    }
}
