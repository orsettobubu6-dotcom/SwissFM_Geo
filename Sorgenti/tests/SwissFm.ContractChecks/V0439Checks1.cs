using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.39 · The six additions of docs/designs/analisi-telemetria.md, section 21: counters that are reset-safe («contatore v1»), the physical limit of a counter, totals per day and
/// per month («totali v1», «min-media-max v1»), the freshness of a sensor («freschezza v1»), events and silences («superamenti v2», «silenzio v1»), the reduction of a chart
/// («riduzione v1»), the new optional fields of the configuration and the texts of the page. The worked examples are those of section 21.8: every expected number is worked out
/// BY HAND in the comment next to it, never taken from the code. Fixed instants only (never the clock); the Swiss zone is handed in. The real program is tried by
/// tools/test_analisi_v0439.py, the page in a browser by tools/browser_analisi_v0439.mjs.
/// </summary>
static class V0439Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);
    private static TimeZoneInfo? zone;
    private static TimeZoneInfo Fuso()
    {
        if (zone is not null) return zone;
        foreach (string id in new[] { "Europe/Zurich", "W. Europe Standard Time" })
        {
            try { return zone = TimeZoneInfo.FindSystemTimeZoneById(id); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { /* next */ }
        }
        throw new Exception("The Swiss time zone is not available on this computer.");
    }
    private static Lettura V(DateTime t, long milli) => new(t, milli, QualitaLettura.Valida, null);
    private static Lettura S(DateTime t, long milli, string? why = MotiviEsclusione.IndiceInCalo) => new(t, milli, QualitaLettura.DaVerificare, why);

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
        => (t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(m => m.Name == method).OrderBy(m => m.GetParameters().Length == args.Length ? 0 : 1).FirstOrDefault()
            ?? throw new Exception(t.Name + "." + method + " not found")).Invoke(null, args);
    private static object? Prop(object o, string name) => (o.GetType().GetProperty(name) ?? throw new Exception(o.GetType().Name + "." + name + " not found")).GetValue(o);
    private static object? Item(object tuple, int n) => tuple.GetType().GetField("Item" + n)!.GetValue(tuple);
    private static string Page(string root, string name) => File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", name));
    private static string Src(string root, params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "src", "SwissFm.Collector" }.Concat(parts).ToArray()));
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static (object? Config, List<string> Errors) Parse(string root, string text)
    {
        var r = Call(T(root, "SwissFm.Collector.LettoreConfigurazione"), "Analizza", text, null, null)!;
        return (Item(r, 1), (List<string>)Item(r, 2)!);
    }
    /// <summary>A configuration with ONE sensor: «sensor» is the inside of its JSON object after the fixed fields.</summary>
    private static string Config(string kind, string unit, string extra, int expected = 300)
        => "{\"sensori\":[{\"codice\":\"S1\",\"nome\":\"Sensore uno\",\"indirizzo\":\"edificio/s1\",\"unita\":\"" + unit + "\",\"tipo\":\"" + kind + "\",\"intervallo_atteso_secondi\":" + expected.ToString(Inv)
            + (extra.Length > 0 ? "," + extra : "") + "}]}";

    /// <summary>Example A of the design (21.8): kWh, T = 3600 s, hourly maximum 20. Instants in UTC; the Swiss day 02.12.2026 is (01.12 23:00, 02.12 23:00].</summary>
    private static List<Lettura> EsempioA(bool arrivo)
    {
        var l = new List<Lettura>
        {
            V(U(2026, 12, 1, 23), 1000000), V(U(2026, 12, 2, 0), 1002000), V(U(2026, 12, 2, 1), 1004500), V(U(2026, 12, 2, 2), 1006000),
            V(U(2026, 12, 2, 5), 1012000), V(U(2026, 12, 2, 6), 1013000), V(U(2026, 12, 2, 7), 1113000), V(U(2026, 12, 2, 8), 1114000),
        };
        // 09:00 → 5.0, then +2.0 every hour up to 23:00 → 33.0: at arrival these are «da verificare» (lower than the last valid one, 1114.0)
        for (int h = 9; h <= 23; h++)
        {
            var t = U(2026, 12, 2, h); long v = 5000 + 2000L * (h - 9);
            l.Add(arrivo ? S(t, v) : V(t, v));
        }
        return l;
    }

    public static void Run(Action<string, Action> check, string root)
    {
        var limit20 = new LimitiOrari(null, 20000);

        check("CONTRACT v0.4.39 (21.1) contatore v1, esempio A: ogni coppia di letture ha UNA classe (certo, calo, fuori limite); un calo non è mai un consumo negativo; le letture date non cambiano", () =>
        {
            var all = EsempioA(false);
            var copy = all.ToList();
            var steps = Contatore.Aumenti(all, false, 3600, limit20);
            Must(all.SequenceEqual(copy), "the readings handed in are not changed");
            // 23 readings → 22 pairs. By hand: 2.0, 2.5, 1.5 certain; 6.0 certain on a hole (3 h > 2 h); 1.0 certain; 100.0 in one hour (100 > 20) outside the limit; 1.0 certain;
            // 5.0 − 1114.0 a decrease; then 14 increments of 2.0, certain.
            Must(steps.Count == 22, "22 pairs: " + steps.Count);
            Must(steps.Count(x => x.Classe == ClasseAumento.Certo) == 20 && steps.Count(x => x.Classe == ClasseAumento.Calo) == 1 && steps.Count(x => x.Classe == ClasseAumento.FuoriLimite) == 1 && steps.All(x => x.Classe != ClasseAumento.DopoCalo), "20 certain, 1 decrease, 1 outside the limit");
            Must(steps[3].Milli == 6000 && steps[3].SuBuco && steps[3].Classe == ClasseAumento.Certo && steps.Count(x => x.SuBuco) == 1, "the 6.0 kWh over three hours are certain and marked «on a hole»; no other pair is");
            Must(steps[5].Milli == 100000 && steps[5].Classe == ClasseAumento.FuoriLimite && steps[5].AUtc == U(2026, 12, 2, 7), "the jump of 100.0 kWh at 07:00");
            Must(steps[7].Classe == ClasseAumento.Calo && steps[7].DaMilli == 1114000 && steps[7].AMilli == 5000 && steps[7].Milli == -1109000, "the reset at 09:00, from 1114.0 to 5.0");
            Must(Contatore.Motivo(ClasseAumento.Calo) == "INDICE_IN_CALO" && Contatore.Motivo(ClasseAumento.FuoriLimite) == "INCREMENTO_FUORI_LIMITE" && Contatore.Motivo(ClasseAumento.DopoCalo) == "INCREMENTO_DOPO_CALO" && Contatore.Motivo(ClasseAumento.Certo) is null, "the reason codes");
            // valid readings only, as the arrival writes them: the readings from 09:00 on are «da verificare» and never enter a difference
            var valid = Contatore.Aumenti(EsempioA(true), true, 3600, limit20);
            Must(valid.Count == 7 && valid.All(x => x.AUtc <= U(2026, 12, 2, 8)) && valid.Count(x => x.Classe == ClasseAumento.Certo) == 6 && valid[5].Classe == ClasseAumento.FuoriLimite, "valid only: 7 pairs up to 08:00, no reset among them");
            // the counter is valid again on 05.12 at 10:00 with 1115.0: between 1114.0 and 1115.0 the counter went down → «dopo calo», 1.0 kWh that does not count
            var later = EsempioA(true); later.Add(V(U(2026, 12, 5, 10), 1115000));
            var after = Contatore.Aumenti(later, true, 3600, limit20);
            Must(after.Count == 8 && after[7].Classe == ClasseAumento.DopoCalo && after[7].Milli == 1000 && after[7].DaUtc == U(2026, 12, 2, 8), "the first valid increment after the counter came back is «dopo calo»");
            // without the readings in between nobody can know: the same two valid readings alone are a certain increment on a hole (declared: the library sees only what it is given)
            var alone = Contatore.Aumenti(new[] { V(U(2026, 12, 2, 8), 1114000), V(U(2026, 12, 5, 10), 1115000) }, true, 3600, limit20);
            Must(alone.Count == 1 && alone[0].Classe == ClasseAumento.Certo && alone[0].SuBuco, "two valid readings alone: certain, on a hole");
            // a rejected reading in between is not a sign of a reset (only a «da verificare» one lower than the first is)
            var rej = Contatore.Aumenti(new[] { V(U(2026, 12, 2, 8), 1114000), new Lettura(U(2026, 12, 2, 9), -5000, QualitaLettura.Rifiutata, "INDICE_NEGATIVO"), V(U(2026, 12, 2, 10), 1116000) }, true, 3600, limit20);
            Must(rej.Count == 1 && rej[0].Classe == ClasseAumento.Certo && !rej[0].SuBuco && rej[0].Milli == 2000, "a rejected reading between two valid ones changes nothing");
        });

        check("CONTRACT v0.4.39 (21.2) limite orario: fuori se il ritmo è sotto il minimo o sopra il massimo, uguale al limite è dentro; solo numeri interi (aumento × 3600 contro limite × secondi)", () =>
        {
            // maximum 20 per hour: 20.000 in 3600 s is inside (equal), 20.001 is outside; 10.000 in 1800 s is 20 per hour (inside), 10.001 is outside
            Must(!limit20.Fuori(20000, 3600) && limit20.Fuori(20001, 3600) && !limit20.Fuori(10000, 1800) && limit20.Fuori(10001, 1800), "the maximum");
            // 6.0 in 3 hours is 2 per hour: inside
            Must(!limit20.Fuori(6000, 10800), "a slow increment over a long time is inside");
            var min = new LimitiOrari(500, null);   // at least 0.5 per hour
            Must(min.Fuori(499, 3600) && !min.Fuori(500, 3600) && min.Fuori(0, 3600) && !min.Fuori(1000, 7200) && min.Fuori(999, 7200), "the minimum: 0.499 in an hour is outside, 0.5 inside, nothing at all outside, 1.0 in two hours inside");
            Must(!new LimitiOrari(0, null).Fuori(0, 3600) && !default(LimitiOrari).Fuori(long.MaxValue / 2, 1), "a minimum of zero accepts no consumption; no limit accepts everything");
            // no overflow with the largest values the archive holds (9e15 thousandths) over a week
            Must(new LimitiOrari(null, 9000000000000).Fuori(9000000000000000, 604800) == (9000000000000000m * 3600 > 9000000000000m * 604800), "Int128: no overflow");
        });

        check("CONTRACT v0.4.39 (21.3) totali v1, esempio A: con tutte le letture 42.0 kWh e copertura 91.6 %; con le sole valide «non calcolabile» (33.3 %), parziale 14.0 kWh, mai uno zero al posto del totale", () =>
        {
            var day = Periodi.Elenco(U(2026, 12, 1, 23), U(2026, 12, 2, 23), PassoPeriodo.Giorno, Fuso());
            Must(day.Count == 1 && day[0].Nome == "2026-12-02" && day[0].DaUtc == U(2026, 12, 1, 23) && day[0].AUtc == U(2026, 12, 2, 23) && day[0].Secondi == 86400, "the Swiss day 02.12.2026 in UTC");
            var now = U(2026, 12, 3, 12);
            // ALL the readings. Counted: 2.0 + 2.5 + 1.5 (3 h) + 6.0 (the hole, 3 h, inside the day) + 1.0 (1 h) + 1.0 (1 h) + 14 × 2.0 (14 h) = 42.0 kWh in 22 hours.
            // 22 h of 24 h = 79200 / 86400 = 0.91666… → 91.6 % (truncated). 20 increments counted. Apart: 1 outside the limit (100.0), 1 decrease.
            var t = Totali.Calcola(EsempioA(false), false, day, now, 3600, limit20).Periodi[0];
            Must(t.Calcolabile && !t.Parziale && t.TotaleMilli == 42000 && t.TrovatoMilli == 42000 && t.AumentiContati == 20, "42.0 kWh: " + t.TotaleMilli);
            Must(t.PeriodoUtileSecondi == 86400 && t.TempoCopertoSecondi == 79200 && t.CoperturaPct == 91.6m, "coverage 91.6 %: " + t.CoperturaPct);
            Must(t.FuoriLimite == 1 && t.FuoriLimiteMilli == 100000 && t.Cali == 1 && t.DopoCalo == 0 && t.ACavallo == 0, "apart: one jump of 100.0 kWh, one decrease");
            var whole = Totali.Calcola(EsempioA(false), false, day, now, 3600, limit20);
            Must(whole.Metodo == "totali v1" && whole.NonContatiTotale == 2 && whole.NonContati.Select(x => x.Motivo).SequenceEqual(new[] { "INCREMENTO_FUORI_LIMITE", "INDICE_IN_CALO" }) && whole.NonContati[1].DaMilli == 1114000 && whole.NonContati[1].AMilli == 5000 && whole.LettureUsate == 23, "what is not counted is listed with its reason");
            // VALID readings only (the readings from 09:00 are «da verificare»). Found: 2.0 + 2.5 + 1.5 + 6.0 + 1.0 + 1.0 = 14.0 kWh in 3 + 3 + 1 + 1 = 8 hours.
            // 8 h of 24 h = 28800 / 86400 = 0.3333… → 33.3 %: below 50 %, not computable; what was found is partial.
            var v = Totali.Calcola(EsempioA(true), true, day, now, 3600, limit20).Periodi[0];
            Must(!v.Calcolabile && v.Parziale && v.TotaleMilli is null && v.TrovatoMilli == 14000 && v.AumentiContati == 6 && v.TempoCopertoSecondi == 28800 && v.CoperturaPct == 33.3m && v.Motivo!.Contains("50 %"), "valid only: not computable, partial 14.0 kWh, 33.3 %: " + v.CoperturaPct);
            Must(v.FuoriLimite == 1 && v.FuoriLimiteMilli == 100000 && v.Cali == 0, "valid only: the jump is still outside the limit; no reset among the valid readings");
            Must(Raffronto.EffettoMilli(v.TotaleMilli, t.TotaleMilli) is null && Raffronto.EffettoMilli(40000, 42000) == 2000, "the effect of the excluded readings is not computable when one side is not");
            // without the limit the jump counts: 42.0 + 100.0 = 142.0 kWh in 23 hours (95.8 %: 82800 / 86400 = 0.9583…)
            var free = Totali.Calcola(EsempioA(false), false, day, now, 3600).Periodi[0];
            Must(free.TotaleMilli == 142000 && free.CoperturaPct == 95.8m && free.FuoriLimite == 0, "without a limit: 142.0 kWh, 95.8 %");
            // 05.12: the first valid reading after the counter came back (1115.0) is «dopo calo»: 1.0 kWh that does not count; nothing certain that day
            var later = EsempioA(true); later.Add(V(U(2026, 12, 5, 10), 1115000));
            var d5 = Totali.Calcola(later, true, Periodi.Elenco(U(2026, 12, 4, 23), U(2026, 12, 5, 23), PassoPeriodo.Giorno, Fuso()), U(2026, 12, 6, 12), 3600, limit20).Periodi[0];
            Must(d5.Periodo == "2026-12-05" && !d5.Calcolabile && !d5.Parziale && d5.TotaleMilli is null && d5.TrovatoMilli == 0 && d5.DopoCalo == 1 && d5.DopoCaloMilli == 1000 && d5.CoperturaPct == 0m, "05.12: one increment after a decrease (1.0 kWh), no total");
        });

        check("CONTRACT v0.4.39 (21.3) totali v1, esempio B: un aumento su un buco a cavallo della mezzanotte non conta in nessuno dei due giorni, è riferito a parte per entrambi e conta nel mese", () =>
        {
            // 01.12 19:00 → 993.0, 20:00 → 995.0, then 02.12 00:00 → 1002.0 (4 h > 2·T), 01:00 → 1004.5. The Swiss midnight is at 23:00 UTC.
            var r = new[] { V(U(2026, 12, 1, 19), 993000), V(U(2026, 12, 1, 20), 995000), V(U(2026, 12, 2, 0), 1002000), V(U(2026, 12, 2, 1), 1004500) };
            var now = U(2026, 12, 2, 2);
            var days = Periodi.Elenco(U(2026, 11, 30, 23), U(2026, 12, 2, 23), PassoPeriodo.Giorno, Fuso());
            var res = Totali.Calcola(r, true, days, now, 3600);
            Must(days.Count == 2 && res.Periodi[0].Periodo == "2026-12-01" && res.Periodi[1].Periodo == "2026-12-02", "two days");
            // 01.12: useful period from the first reading (19:00) to 23:00 = 4 h; counted 2.0 kWh in 1 h → 25.0 %: not computable. Apart: 7.0 kWh across the border.
            var d1 = res.Periodi[0];
            Must(d1.TrovatoMilli == 2000 && d1.ACavallo == 1 && d1.ACavalloMilli == 7000 && d1.PeriodoUtileSecondi == 14400 && d1.CoperturaPct == 25.0m && !d1.Calcolabile, "01.12: 2.0 kWh found, 7.0 kWh apart");
            // 02.12: useful period from 23:00 to now (02:00) = 3 h; counted 2.5 kWh in 1 h → 33.3 %: not computable. The same 7.0 kWh apart.
            var d2 = res.Periodi[1];
            Must(d2.TrovatoMilli == 2500 && d2.ACavallo == 1 && d2.ACavalloMilli == 7000 && d2.PeriodoUtileSecondi == 10800 && d2.CoperturaPct == 33.3m && !d2.Calcolabile, "02.12: 2.5 kWh found, 7.0 kWh apart");
            Must(res.NonContatiTotale == 1 && res.NonContati[0].Motivo == "INCREMENTO_A_CAVALLO" && res.NonContati[0].Milli == 7000 && res.NonContati[0].DaUtc == U(2026, 12, 1, 20) && res.NonContati[0].AUtc == U(2026, 12, 2, 0), "listed once, with its two instants");
            // December: the hole is inside the month. 2.0 + 7.0 + 2.5 = 11.5 kWh in 1 + 4 + 1 = 6 hours of the 7 from 19:00 to 02:00: 21600 / 25200 = 0.857… → 85.7 %
            var month = Totali.Calcola(r, true, Periodi.Elenco(U(2026, 11, 30, 23), U(2026, 12, 2, 23), PassoPeriodo.Mese, Fuso()), now, 3600).Periodi;
            Must(month.Count == 1 && month[0].Periodo == "2026-12" && month[0].Calcolabile && month[0].TotaleMilli == 11500 && month[0].ACavallo == 0 && month[0].CoperturaPct == 85.7m, "December: 11.5 kWh, 85.7 %: " + month[0].TotaleMilli + " " + month[0].CoperturaPct);
            // a reading exactly at the Swiss midnight closes the day that ends: 22:00 → 100.0, 23:00 → 101.0 (the midnight of 02.12), 00:00 → 103.0
            var edge = Totali.Calcola(new[] { V(U(2026, 12, 1, 22), 100000), V(U(2026, 12, 1, 23), 101000), V(U(2026, 12, 2, 0), 103000) }, true, days, U(2026, 12, 3), 3600).Periodi;
            Must(edge[0].TrovatoMilli == 1000 && edge[1].TrovatoMilli == 2000, "the increment that ends at midnight belongs to the day that ends");
        });

        check("CONTRACT v0.4.39 (21.3) totali v1, esempio C: il 29.03.2026 dura 23 ore (23.0 kWh), il 25.10.2026 ne dura 25 (25.0 kWh); marzo 743 ore, ottobre 745; 11 ore su 23 «non calcolabile», 12 su 23 calcolabile", () =>
        {
            // one reading at every exact hour (UTC) from 28.02.2026 22:00 to 01.11.2026 00:00, +1.0 kWh each hour
            var start = U(2026, 2, 28, 22);
            var all = new List<Lettura>();
            for (var t = start; t <= U(2026, 11, 1); t = t.AddHours(1)) all.Add(V(t, 1000L * (long)(t - start).TotalHours));
            var now = U(2026, 12, 1);
            // 29.03.2026: the clock goes from 02:00 to 03:00. The day is from 28.03 23:00 UTC (00:00 CET) to 29.03 22:00 UTC (00:00 CEST): 23 hours → 23 increments of 1.0.
            var spring = Periodi.Elenco(U(2026, 3, 29, 10), U(2026, 3, 29, 11), PassoPeriodo.Giorno, Fuso());
            Must(spring.Count == 1 && spring[0].Nome == "2026-03-29" && spring[0].DaUtc == U(2026, 3, 28, 23) && spring[0].AUtc == U(2026, 3, 29, 22) && spring[0].Secondi == 23 * 3600, "29.03.2026 is 23 hours long, whole even if the period asked touches one hour of it");
            var s = Totali.Calcola(all, true, spring, now, 3600).Periodi[0];
            Must(s.Calcolabile && s.TotaleMilli == 23000 && s.AumentiContati == 23 && s.CoperturaPct == 100.0m && s.PeriodoUtileSecondi == 82800, "29.03.2026: 23.0 kWh, 100.0 %");
            // 25.10.2026: the clock goes back from 03:00 to 02:00. From 24.10 22:00 UTC (00:00 CEST) to 25.10 23:00 UTC (00:00 CET): 25 hours → 25.0 kWh.
            var autumn = Periodi.Elenco(U(2026, 10, 25, 0), U(2026, 10, 25, 1), PassoPeriodo.Giorno, Fuso());
            Must(autumn[0].Nome == "2026-10-25" && autumn[0].DaUtc == U(2026, 10, 24, 22) && autumn[0].AUtc == U(2026, 10, 25, 23) && autumn[0].Secondi == 25 * 3600, "25.10.2026 is 25 hours long");
            var a = Totali.Calcola(all, true, autumn, now, 3600).Periodi[0];
            Must(a.Calcolabile && a.TotaleMilli == 25000 && a.AumentiContati == 25 && a.CoperturaPct == 100.0m, "25.10.2026: 25.0 kWh, 100.0 %");
            // the day before and the day after are ordinary: 24.0 kWh each
            var three = Totali.Calcola(all, true, Periodi.Elenco(U(2026, 10, 23, 22), U(2026, 10, 26, 23), PassoPeriodo.Giorno, Fuso()), now, 3600).Periodi;
            Must(three.Select(x => x.Periodo).SequenceEqual(new[] { "2026-10-24", "2026-10-25", "2026-10-26" }) && three.Select(x => x.TotaleMilli).SequenceEqual(new long?[] { 24000, 25000, 24000 }), "24, 25 and 24 kWh");
            // March 2026: 31 days less one hour = 31 × 24 − 1 = 743 hours; October 2026: 31 × 24 + 1 = 745 hours
            var months = Totali.Calcola(all, true, Periodi.Elenco(U(2026, 3, 10), U(2026, 10, 10), PassoPeriodo.Mese, Fuso()), now, 3600).Periodi;
            Must(months.Count == 8 && months[0].Periodo == "2026-03" && months[0].DaUtc == U(2026, 2, 28, 23) && months[0].AUtc == U(2026, 3, 31, 22) && months[0].TotaleMilli == 743000 && months[0].CoperturaPct == 100.0m, "March: 743.0 kWh");
            Must(months[7].Periodo == "2026-10" && months[7].DaUtc == U(2026, 9, 30, 22) && months[7].AUtc == U(2026, 10, 31, 23) && months[7].TotaleMilli == 745000, "October: 745.0 kWh");
            // April has 30 × 24 = 720 hours: an ordinary month between the two
            Must(months[1].Periodo == "2026-04" && months[1].TotaleMilli == 720000, "April: 720.0 kWh");
            // 29.03 with readings only from 28.03 23:00 to 29.03 10:00 (12 readings, 11 increments): 11 h of 23 h = 39600 / 82800 = 0.478… → 47.8 %: not computable
            var eleven = all.Where(x => x.Utc >= U(2026, 3, 28, 23) && x.Utc <= U(2026, 3, 29, 10)).ToList();
            var p11 = Totali.Calcola(eleven, true, spring, now, 3600).Periodi[0];
            Must(!p11.Calcolabile && p11.Parziale && p11.TotaleMilli is null && p11.TrovatoMilli == 11000 && p11.CoperturaPct == 47.8m, "11 hours of 23: 47.8 %, not computable, partial 11.0: " + p11.CoperturaPct);
            // one more reading (11:00): 12 h of 23 h = 43200 / 82800 = 0.5217… → 52.1 %: computable, 12.0 kWh
            var twelve = all.Where(x => x.Utc >= U(2026, 3, 28, 23) && x.Utc <= U(2026, 3, 29, 11)).ToList();
            var p12 = Totali.Calcola(twelve, true, spring, now, 3600).Periodi[0];
            Must(p12.Calcolabile && p12.TotaleMilli == 12000 && p12.CoperturaPct == 52.1m, "12 hours of 23: 52.1 %, 12.0 kWh: " + p12.CoperturaPct);
            // a counter read once a day at 08:00 UTC: a day is not computable. On 10.06 (summer time: the Swiss midnight is at 22:00 UTC) the increment 08:00 → 08:00 covers
            // 10 of the 24 hours of the day (from 22:00 UTC to 08:00 UTC): 10 / 24 = 0.4166… → 41.6 %. The month is computable.
            var daily = new List<Lettura>();
            for (int d = 0; d < 40; d++) daily.Add(V(U(2026, 5, 25, 8).AddDays(d), 10000L * d));
            var one = Totali.Calcola(daily, true, Periodi.Elenco(U(2026, 6, 10), U(2026, 6, 10, 1), PassoPeriodo.Giorno, Fuso()), now, 86400).Periodi[0];
            Must(!one.Calcolabile && one.TrovatoMilli == 10000 && one.CoperturaPct == 41.6m, "a counter read once a day: the calendar day is not computable (41.6 %): " + one.CoperturaPct);
            // June: 30 days from 31.05 22:00 UTC to 30.06 22:00 UTC. Increments ending in it: 01.06 08:00 … 30.06 08:00 = 30 × 10.0 = 300.0 kWh;
            // covered from 31.05 22:00 to 30.06 08:00 = 30 days less 14 hours = 706 h of 720 h = 0.9805… → 98.0 %
            var june = Totali.Calcola(daily, true, Periodi.Elenco(U(2026, 6, 10), U(2026, 6, 10, 1), PassoPeriodo.Mese, Fuso()), now, 86400).Periodi[0];
            Must(june.Calcolabile && june.TotaleMilli == 300000 && june.CoperturaPct == 98.0m, "the month of the same counter is computable: 300.0 kWh, 98.0 %: " + june.TotaleMilli + " " + june.CoperturaPct);
            // a period that has not begun, and a sensor with no reading: a sentence, never a number
            var future = Totali.Calcola(all, true, Periodi.Elenco(U(2027, 1, 10), U(2027, 1, 11), PassoPeriodo.Giorno, Fuso()), now, 3600).Periodi[0];
            var none = Totali.Calcola(Array.Empty<Lettura>(), true, spring, now, 3600).Periodi[0];
            Must(!future.Calcolabile && !future.Parziale && future.TotaleMilli is null && future.Motivo == "Il periodo scelto non è ancora cominciato." && !none.Calcolabile && none.Motivo == "Il sensore non ha ancora nessuna lettura.", "the sentences of «copertura v1» for an empty useful period");
        });

        check("CONTRACT v0.4.39 (21.3) min-media-max v1, esempio D: minimo 400, massimo 1200, media 483.333 (aritmetica, arrotondata); sotto il 50 % di copertura «non calcolabile» con minimo e massimo trovati «parziali»", () =>
        {
            var day = Periodi.Elenco(U(2026, 12, 1, 23), U(2026, 12, 2, 23), PassoPeriodo.Giorno, Fuso());
            var now = U(2026, 12, 3, 12);
            // 24 readings at the exact hours of the Swiss day: 20 of 400, 3 of 800, 1 of 1200 → (20 × 400 + 3 × 800 + 1200) / 24 = 11600 / 24 = 483.3333… → 483.333
            var r = new List<Lettura>();
            for (int h = 0; h < 24; h++) r.Add(V(U(2026, 12, 1, 23).AddHours(h), h < 20 ? 400000 : h < 23 ? 800000 : 1200000));
            var res = MinMediaMax.Calcola(r, true, day, now, 3600);
            var p = res.Periodi[0];
            Must(res.Metodo == "min-media-max v1" && p.Calcolabile && p.Letture == 24 && p.MinimoMilli == 400000 && p.MassimoMilli == 1200000 && p.MediaMilli == 483333 && p.CoperturaPct == 100.0m, "min 400, max 1200, mean 483.333: " + p.MediaMilli);
            // only the first five readings (23:00 … 03:00): covered until 03:00 + 2 h = 05:00 → 6 h of 24 h = 25.0 %: not computable; 400 found as minimum and maximum, no mean
            var few = MinMediaMax.Calcola(r.Take(5).ToList(), true, day, now, 3600).Periodi[0];
            Must(!few.Calcolabile && few.Parziale && few.CoperturaPct == 25.0m && few.MinimoMilli is null && few.MediaMilli is null && few.MassimoMilli is null && few.MinimoTrovatoMilli == 400000 && few.MassimoTrovatoMilli == 400000 && few.Letture == 5, "below 50 %: not computable, what was found is partial");
            // an excluded reading of 5000 changes the result only with «all the readings»: (11600 + 5000) / 25 = 664.0
            var with = r.ToList(); with.Add(S(U(2026, 12, 2, 10, 30), 5000000, "ORA_INCERTA"));
            Must(MinMediaMax.Calcola(with, true, day, now, 3600).Periodi[0].MediaMilli == 483333 && MinMediaMax.Calcola(with, false, day, now, 3600).Periodi[0].MediaMilli == 664000 && MinMediaMax.Calcola(with, false, day, now, 3600).Periodi[0].MassimoMilli == 5000000, "valid only 483.333; all the readings 664.0");
            // rounding half away from zero, in thousandths: (0.001 + 0.002) / 2 = 0.0015 → 0.002; (−0.001 − 0.002) / 2 → −0.002; (0.001 + 0.001 + 0.002) / 3 = 0.00133… → 0.001
            long? Mean(params long[] v) => MinMediaMax.Calcola(v.Select((x, i) => V(U(2026, 12, 1, 23).AddHours(i), x)).ToList(), true, day, U(2026, 12, 2, 0).AddHours(v.Length - 1), 3600).Periodi[0].MediaMilli;
            Must(Mean(1, 2) == 2 && Mean(-1, -2) == -2 && Mean(1, 1, 2) == 1, "rounding of the mean");
        });

        check("CONTRACT v0.4.39 (21.4) freschezza v1, esempio E: aggiornato entro 2·T, in ritardo entro 6·T, molto in ritardo entro 12·T, poi fermo; ora nel futuro oltre 60 secondi; accordo con «trasmette / muto / mai»", () =>
        {
            var now = U(2026, 12, 4, 10);
            StatoFreschezza F(int secondsAgo, int t = 300) => Freschezza.Calcola(now.AddSeconds(-secondsAgo), now.AddSeconds(-secondsAgo), t, now).Stato;
            // T = 300 s: up to 600 s «aggiornato», up to 1800 s «in ritardo», up to 3600 s «molto in ritardo», beyond «fermo»
            Must(F(240) == StatoFreschezza.Aggiornato && F(600) == StatoFreschezza.Aggiornato && F(601) == StatoFreschezza.InRitardo, "4 minutes and exactly 10 minutes: aggiornato; one second more: in ritardo");
            Must(F(1500) == StatoFreschezza.InRitardo && F(1800) == StatoFreschezza.InRitardo && F(1801) == StatoFreschezza.MoltoInRitardo, "25 and 30 minutes: in ritardo; then molto in ritardo");
            Must(F(2700) == StatoFreschezza.MoltoInRitardo && F(3600) == StatoFreschezza.MoltoInRitardo && F(3601) == StatoFreschezza.Fermo && F(3660) == StatoFreschezza.Fermo, "45 and 60 minutes: molto in ritardo; 61 minutes: fermo");
            Must(F(-180) == StatoFreschezza.OraNelFuturo && F(-30) == StatoFreschezza.Aggiornato && F(-60) == StatoFreschezza.Aggiornato && F(-61) == StatoFreschezza.OraNelFuturo, "3 minutes ahead: ora nel futuro; 30 and 60 seconds ahead: aggiornato");
            Must(Freschezza.Calcola(null, null, 300, now).Stato == StatoFreschezza.Mai && Freschezza.Calcola(now, null, 300, now).Stato == StatoFreschezza.SenzaUtilizzabili, "never, and only rejected readings");
            Must(Freschezza.Calcola(now.AddSeconds(-1500), now.AddSeconds(-1500), 300, now).RitardoSecondi == 1500 && Freschezza.Calcola(now.AddSeconds(180), now.AddSeconds(180), 300, now).RitardoSecondi == -180, "the delay in seconds");
            Must(Freschezza.Parola(StatoFreschezza.Aggiornato) == "aggiornato" && Freschezza.Parola(StatoFreschezza.InRitardo) == "in ritardo" && Freschezza.Parola(StatoFreschezza.MoltoInRitardo) == "molto in ritardo" && Freschezza.Parola(StatoFreschezza.Fermo) == "fermo" && Freschezza.Parola(StatoFreschezza.OraNelFuturo) == "ora nel futuro", "the words");
            Must(Freschezza.Codice(StatoFreschezza.MoltoInRitardo) == "MOLTO_IN_RITARDO" && Regole.MetodoFreschezza == "freschezza v1", "the code and the method");
            // ONE source of truth: the state of the summary line is derived from the freshness, for every delay and interval (the rule of v0.4.35: «trasmette» while the last usable reading + 2·T is not before now)
            var rs = T(root, "SwissFm.Collector.Presentazione.RiepilogoSensori");
            foreach (int t in new[] { 10, 300, 3600, 86400 })
                foreach (long ago in new long[] { -4000, -61, -60, 0, 1, t, 2L * t - 1, 2L * t, 2L * t + 1, 6L * t, 6L * t + 1, 12L * t, 12L * t + 1, 100L * t })
                {
                    DateTime last = now.AddSeconds(-ago);
                    var c = Call(rs, "Classifica", (DateTime?)last, (DateTime?)last, t, now)!;
                    var f = Freschezza.Calcola(last, last, t, now);
                    string state = (string)Item(c, 1)!;
                    Must(state == (last.AddSeconds(2.0 * t) >= now ? "trasmette" : "muto"), "the rule of v0.4.35 is unchanged (T " + t + ", " + ago + " s ago): " + state);
                    Must((state == "trasmette") == Freschezza.Trasmette(f.Stato), "summary and freshness agree (T " + t + ", " + ago + " s ago)");
                    Must((DateTime?)Item(c, 2) == (state == "muto" ? last.AddSeconds(2.0 * t) : null), "«muto da» is the end of the last 2·T covered");
                }
            Must((string)Item(Call(rs, "Classifica", null, null, 300, now)!, 1)! == "mai" && (string)Item(Call(rs, "Classifica", (DateTime?)now, null, 300, now)!, 1)! == "muto", "never, and only rejected readings (muto, as before)");
            // the sentence of the program: the words of «da N minuti» the page already uses
            object Fresh(int ago) => Call(rs, "Fresco", (DateTime?)now.AddSeconds(-ago), (DateTime?)now.AddSeconds(-ago), 300, now)!;
            Must((string)Item(Fresh(1500), 2)! == "IN_RITARDO" && (string)Item(Fresh(1500), 3)! == "in ritardo" && (long?)Item(Fresh(1500), 4) == 1500 && (string)Item(Fresh(1500), 5)! == "Ultima lettura 25 minuti fa.", "25 minutes ago: " + Item(Fresh(1500), 5));
            Must((string)Item(Fresh(20), 5)! == "Ultima lettura meno di un minuto fa." && (string)Item(Fresh(7200), 5)! == "Ultima lettura 2 ore fa." && ((string)Item(Fresh(-180), 5)!).StartsWith("L'ultima lettura ha un'ora più avanti di adesso di 3 minuti"), "the sentences");
            var never = Call(rs, "Fresco", null, null, 300, now)!;
            Must((string)Item(never, 2)! == "MAI" && (string)Item(never, 5)! == (string)rs.GetField("FraseMai")!.GetValue(null)!, "never transmitted: the sentence of before");
        });

        check("CONTRACT v0.4.39 (21.5) superamenti v2, esempio F: tre episodi, due eventi con pausa 30 minuti; il tempo oltre soglia resta 47 minuti; pausa 0 = ogni episodio è un evento; superamenti v1 non cambia", () =>
        {
            // CO2 over 1000, T = 300 s, minimum duration 10 minutes. Readings every 5 minutes from 07:00 to 11:55 at 900, except:
            // 1100 at 08:00, 08:05, 08:10, 08:15 (episode 08:00–08:20: 20 min); 1300 at 08:35, 08:40, 08:45 (08:35–08:50: 15 min); 1100 at 10:00, 10:05, 10:10 and 900 at 10:12 (10:00–10:12: 12 min)
            var over = new Dictionary<DateTime, long>();
            foreach (int m in new[] { 0, 5, 10, 15 }) over[U(2026, 12, 2, 8, m)] = 1100000;
            foreach (int m in new[] { 35, 40, 45 }) over[U(2026, 12, 2, 8, m)] = 1300000;
            foreach (int m in new[] { 0, 5, 10 }) over[U(2026, 12, 2, 10, m)] = 1100000;
            var readings = new List<(DateTime Utc, long Milli)>();
            for (var t = U(2026, 12, 2, 7); t < U(2026, 12, 2, 12); t = t.AddMinutes(5)) readings.Add((t, over.TryGetValue(t, out long v) ? v : 900000));
            readings.Add((U(2026, 12, 2, 10, 12), 900000));
            readings.Sort((a, b) => a.Utc.CompareTo(b.Utc));
            var v1 = Superamenti.Calcola(readings, default, Confronto.Sopra, 1000000, 10, U(2026, 12, 2, 7), U(2026, 12, 2, 12), U(2026, 12, 3), 300);
            // 20 + 15 + 12 = 47 minutes = 2820 s
            Must(v1.Metodo == "superamenti v1" && v1.Calcolabile && v1.TotaleEpisodi == 3 && v1.TempoOltreSogliaSecondi == 2820, "v1: three episodes, 47 minutes: " + v1.TotaleEpisodi + " " + v1.TempoOltreSogliaSecondi);
            var e30 = Eventi.Calcola(v1, 30);
            // the second episode starts at 08:35, 15 minutes after the end of the first (08:20): less than 30 → the same event. The third starts at 10:00, 70 minutes after 08:50 → a new one.
            Must(e30.Metodo == "superamenti v2" && e30.Calcolabile && e30.TotaleEventi == 2 && e30.Eventi.Count == 2 && e30.TempoOltreSogliaSecondi == 2820, "two events, the time over the threshold is still 47 minutes");
            var a = e30.Eventi[0]; var b = e30.Eventi[1];
            // first event: 08:00–08:50 = 50 min = 3000 s; over the threshold 20 + 15 = 35 min = 2100 s; 2 episodes; highest value 1300
            Must(a.InizioUtc == U(2026, 12, 2, 8) && a.FineUtc == U(2026, 12, 2, 8, 50) && a.DurataSecondi == 3000 && a.TempoOltreSogliaSecondi == 2100 && a.Episodi == 2 && a.EstremoMilli == 1300000, "the first event: 50 minutes, 35 over the threshold, 2 episodes");
            Must(b.InizioUtc == U(2026, 12, 2, 10) && b.FineUtc == U(2026, 12, 2, 10, 12) && b.DurataSecondi == 720 && b.TempoOltreSogliaSecondi == 720 && b.Episodi == 1 && b.EstremoMilli == 1100000, "the second event: 12 minutes");
            var e0 = Eventi.Calcola(v1, 0);
            Must(e0.TotaleEventi == 3 && e0.Eventi.Select(x => (x.InizioUtc, x.FineUtc, x.DurataSecondi)).SequenceEqual(v1.Episodi.Select(x => (x.InizioUtc, x.FineUtc, x.DurataSecondi))) && e0.Eventi.All(x => x.Episodi == 1), "pause 0: every episode is an event");
            // exactly 15 minutes after the end is not «less than 15»: three events with a pause of 15, two with 16
            Must(Eventi.Calcola(v1, 15).TotaleEventi == 3 && Eventi.Calcola(v1, 16).TotaleEventi == 2 && Eventi.Calcola(v1, 1440).TotaleEventi == 1, "the pause is measured from the end of an episode to the start of the next");
            Throws<ArgumentOutOfRangeException>(() => Eventi.Calcola(v1, -1)); Throws<ArgumentOutOfRangeException>(() => Eventi.Calcola(v1, 1441));
            // v1 again after v2: the same result (v2 only reads it)
            var again = Superamenti.Calcola(readings, default, Confronto.Sopra, 1000000, 10, U(2026, 12, 2, 7), U(2026, 12, 2, 12), U(2026, 12, 3), 300);
            Must(again.Episodi.SequenceEqual(v1.Episodi) && again.TempoOltreSogliaSecondi == 2820, "superamenti v1 is unchanged");
            // coverage below 50 %: the number of events is not computable, those found are partial (as the episodes)
            var low = Superamenti.Calcola(readings.Where(x => x.Utc < U(2026, 12, 2, 9)).ToList(), default, Confronto.Sopra, 1000000, 10, U(2026, 12, 2, 7), U(2026, 12, 2, 12), U(2026, 12, 3), 300);
            var le = Eventi.Calcola(low, 30);
            Must(!low.Calcolabile && !le.Calcolabile && le.Parziale && le.TotaleEventi is null && le.TempoOltreSogliaSecondi is null && le.Eventi.Count == 1 && le.Motivo == low.Motivo, "below 50 %: not computable, one partial event found");
        });

        check("CONTRACT v0.4.39 (21.5) silenzio v1, esempio F: nessuna lettura valida da più di N; N = silenzio_minuti oppure 12·T; comincia N dopo l'ultima lettura valida; «in corso» alla fine del periodo utile", () =>
        {
            (DateTime, long) R(int h, int m) => (U(2026, 12, 2, h, m), 500000);
            var da = U(2026, 12, 2, 8); var a = U(2026, 12, 2, 12); var now = U(2026, 12, 2, 13);
            Must(Silenzi.SogliaSecondi(300, null) == 3600 && Silenzi.SogliaSecondi(300, 30) == 1800 && Regole.MetodoSilenzio == "silenzio v1", "N = 12 × 300 s = 60 minutes when it is not set");
            // 08:55, 09:00, then 11:30, 11:35. From 09:00 to 11:30 are 150 minutes > 60: a silence from 10:00 (09:00 + 60 min) to 11:30 = 90 min = 5400 s. The tail (11:35 → 12:00) is 25 min: none.
            var s = Silenzi.Calcola(new[] { R(8, 55), R(9, 0), R(11, 30), R(11, 35) }, da, a, now, 300);
            Must(s.Calcolabile && s.Numero == 1 && s.DurataTotaleSecondi == 5400 && s.Elenco[0].InizioUtc == U(2026, 12, 2, 10) && s.Elenco[0].FineUtc == U(2026, 12, 2, 11, 30) && !s.Elenco[0].InCorso && s.SogliaPredefinita && s.SogliaSecondi == 3600, "one silence of 90 minutes");
            Must(s.DaUtc == U(2026, 12, 2, 8, 55) && s.AUtc == a, "the useful period starts at the first reading");
            // a reading at 09:40: 09:00 → 09:40 is 40 minutes (a hole for the coverage, since 2·T = 10 minutes, but not a silence); 09:40 → 11:30 is 110 minutes: silence from 10:40 to 11:30 = 50 min = 3000 s
            var s2 = Silenzi.Calcola(new[] { R(8, 55), R(9, 0), R(9, 40), R(11, 30), R(11, 35) }, da, a, now, 300);
            Must(s2.Numero == 1 && s2.DurataTotaleSecondi == 3000 && s2.Elenco[0].InizioUtc == U(2026, 12, 2, 10, 40), "a hole of 40 minutes is not a silence");
            var cov = Copertura.Calcola(new[] { R(8, 55), R(9, 0), R(9, 40), R(11, 30), R(11, 35) }, default, da, a, now, 300);
            Must(cov.NumeroBuchi == 3, "the coverage sees three holes (09:10–09:40, 09:50–11:30 and the tail from 11:45) where there is one silence: " + cov.NumeroBuchi);
            // «silenzio_minuti» = 30: from 09:00 to 11:30 → silence from 09:30 to 11:30 = 120 min = 7200 s
            var s3 = Silenzi.Calcola(new[] { R(8, 55), R(9, 0), R(11, 30), R(11, 35) }, da, a, now, 300, 30);
            Must(s3.Numero == 1 && s3.DurataTotaleSecondi == 7200 && !s3.SogliaPredefinita && s3.SogliaSecondi == 1800 && s3.Elenco[0].InizioUtc == U(2026, 12, 2, 9, 30), "with 30 minutes: two hours of silence");
            // now is 11:50 and nothing arrived after 09:00: the useful period ends now; silence from 10:00 to 11:50 = 110 min = 6600 s, in progress
            var s4 = Silenzi.Calcola(new[] { R(8, 55), R(9, 0) }, da, a, U(2026, 12, 2, 11, 50), 300);
            Must(s4.Numero == 1 && s4.DurataTotaleSecondi == 6600 && s4.Elenco[0].InCorso && s4.Elenco[0].FineUtc == U(2026, 12, 2, 11, 50), "in progress at the end of the useful period");
            // the last valid reading BEFORE the period counts: 07:30, then 09:30 → silence from 08:30 to 09:30; cut on the period that starts at 08:00 (first reading ever at 07:00)
            var s5 = Silenzi.Calcola(new[] { (U(2026, 12, 2, 7, 30), 1L), R(9, 30), R(9, 35) }, da, U(2026, 12, 2, 9, 40), now, 300, null, null, U(2026, 12, 2, 7));
            Must(s5.Numero == 1 && s5.Elenco[0].InizioUtc == U(2026, 12, 2, 8, 30) && s5.Elenco[0].FineUtc == U(2026, 12, 2, 9, 30) && s5.DurataTotaleSecondi == 3600, "the reading before the period is the start of the count");
            // no silence at all is a certain result; a period that has not begun is not computable
            Must(Silenzi.Calcola(Enumerable.Range(0, 48).Select(i => (da.AddMinutes(5 * i), 1L)).ToList(), da, a, now, 300).Numero == 0, "regular readings: no silence");
            var early = Silenzi.Calcola(new[] { R(8, 55) }, U(2026, 12, 5), U(2026, 12, 6), now, 300);
            Must(!early.Calcolabile && early.Motivo == "Il periodo scelto non è ancora cominciato." && early.Numero == 0, "a period that has not begun");
            Throws<ArgumentOutOfRangeException>(() => Silenzi.Calcola(new[] { R(8, 55) }, da, a, now, 300, 0)); Throws<ArgumentOutOfRangeException>(() => Silenzi.Calcola(new[] { R(8, 55) }, da, a, now, 300, 10081));
        });

        check("CONTRACT v0.4.39 (21.6) riduzione v1 (Largest-Triangle-Three-Buckets): al più N punti, primo e ultimo tenuti, un picco isolato resta, una serie più corta di N torna com'è, i buchi non sono scavalcati", () =>
        {
            // 1000 points, one every minute, a small saw-tooth (0 … 100) and ONE spike of 100000 at position 617
            var p = new List<(long X, long Y)>();
            for (int i = 0; i < 1000; i++) p.Add((60L * i, i == 617 ? 100000 : (i * 37) % 101));
            var copy = p.ToList();
            int[] k = Riduzione.Lttb(p, 500);
            Must(p.SequenceEqual(copy), "the series handed in is not changed");
            Must(k.Length == 500 && k[0] == 0 && k[^1] == 999 && k.Zip(k.Skip(1), (x, y) => y > x).All(x => x), "500 points, the first and the last, in order, none twice");
            Must(k.Contains(617), "the spike survives");
            Must(Riduzione.Lttb(p, 3).SequenceEqual(new[] { 0, 617, 999 }), "with three points: first, the spike, last");
            Must(Riduzione.Lttb(p, 2).SequenceEqual(new[] { 0, 999 }) && Riduzione.Lttb(p, 1000).SequenceEqual(Enumerable.Range(0, 1000)) && Riduzione.Lttb(p, 5000).Length == 1000, "two points: the ends; a series not longer than N is returned whole");
            var small = p.Take(400).ToList();
            Must(Riduzione.Lttb(small, 500).SequenceEqual(Enumerable.Range(0, 400)), "400 points with N = 500: unchanged");
            Must(Riduzione.Lttb(new List<(long, long)>(), 500).Length == 0 && Riduzione.Lttb(new List<(long, long)> { (1, 1) }, 2).SequenceEqual(new[] { 0 }), "empty and one point");
            Throws<ArgumentOutOfRangeException>(() => Riduzione.Lttb(p, 1));
            // the same input gives the same output
            Must(Riduzione.Lttb(p, 137).SequenceEqual(Riduzione.Lttb(p, 137)) && Riduzione.Lttb(p, 137).Length == 137, "deterministic");
            // a flat series with one low spike: the lowest point stays too
            var flat = Enumerable.Range(0, 2000).Select(i => (60L * i, i == 1234 ? -50L : 20L)).ToList();
            Must(Riduzione.Lttb(flat, 50).Contains(1234), "a low spike survives");

            // stretches: 700 points one minute apart, a hole of one hour, 300 points. Longest distance allowed 120 s. N = 500:
            // two points for each stretch (4), the other 496 in proportion to the points left (698 and 298 of 996): 496 × 698 / 996 = 347.6 → 347; 496 × 298 / 996 = 148.4 → 148.
            // So 2 + 347 = 349 and 2 + 148 = 150: 499 points in all, never more than 500.
            var g = new List<(long X, long Y)>();
            for (int i = 0; i < 700; i++) g.Add((60L * i, (i * 13) % 50));
            for (int i = 0; i < 300; i++) g.Add((60L * 699 + 3600 + 60L * i, (i * 7) % 50));
            var r = Riduzione.PerTratti(g, 500, 120);
            Must(r.Metodo == "riduzione v1" && r.Ridotto && r.PuntiTotali == 1000 && r.Tratti == 2 && r.Indici.Count == 499, "499 points of 1000 in two stretches: " + r.Indici.Count);
            Must(r.Indici.Count(i => i < 700) == 349 && r.Indici.Count(i => i >= 700) == 150, "349 and 150");
            Must(r.InizioTratto.SequenceEqual(new[] { 0, 700 }) && r.Indici.Contains(0) && r.Indici.Contains(699) && r.Indici.Contains(700) && r.Indici.Contains(999), "each stretch keeps its first and its last point: the hole stays a hole, with its real ends");
            // a short series is returned whole, but the hole is still marked
            var shortG = g.Skip(650).Take(100).ToList();
            var rs = Riduzione.PerTratti(shortG, 500, 120);
            Must(!rs.Ridotto && rs.Indici.SequenceEqual(Enumerable.Range(0, 100)) && rs.Tratti == 2 && rs.InizioTratto.SequenceEqual(new[] { 0, 50 }), "100 points: unchanged, two stretches");
            // one stretch: the same as Lttb
            Must(Riduzione.PerTratti(p, 500, 120).Indici.SequenceEqual(k) && Riduzione.PerTratti(p, 500, 120).Tratti == 1, "one stretch: the plain reduction");
            // more stretches than N/2: 300 stretches of 3 points (900 points), N = 500 → the first and the last of each: 600 points, MORE than N, and the result says how many
            var many = new List<(long X, long Y)>();
            for (int s = 0; s < 300; s++) for (int j = 0; j < 3; j++) many.Add((10000L * s + 60L * j, j));
            var rm = Riduzione.PerTratti(many, 500, 120);
            Must(rm.Tratti == 300 && rm.Indici.Count == 600 && rm.Ridotto && rm.InizioTratto.Count == 300 && rm.Indici.All(i => i % 3 != 1), "more stretches than N/2: the ends of each, the real number is declared");
        });

        check("CONTRACT v0.4.39 (21.7) campi nuovi di sensori.json, tutti facoltativi: limite_orario_min/max solo per un contatore, silenzio_minuti almeno 2·T, pausa_minuti da 0 a 1440; un file di prima resta valido", () =>
        {
            var lc = T(root, "SwissFm.Collector.LettoreConfigurazione");
            // the example of the program (written for 0.4.34) is still valid and nothing new is set
            var (old, oldErrors) = Parse(root, (string)lc.GetField("Esempio")!.GetValue(null)!);
            Must(old is not null && oldErrors.Count == 0, "the example file is valid: " + string.Join(" | ", oldErrors));
            var s0 = ((System.Collections.IEnumerable)Prop(old!, "Sensori")!).Cast<object>().First();
            Must(Prop(s0, "LimiteOrarioMinMilli") is null && Prop(s0, "LimiteOrarioMaxMilli") is null && Prop(s0, "SilenzioMinuti") is null && !(bool)Prop(s0, "Contatore")!, "an old sensor: no limit, no silence limit");
            Must((int)Prop(((System.Collections.IEnumerable)Prop(s0, "ElencoSoglie")!).Cast<object>().First(), "PausaMinuti")! == 0, "an old threshold: pause 0");
            // a counter with everything set
            var (c, e) = Parse(root, Config("CUMULATIVE", "kWh", "\"limite_orario_min\":0,\"limite_orario_max\":20.5,\"silenzio_minuti\":30,\"soglie\":[{\"codice\":\"A\",\"confronto\":\"sopra\",\"valore\":5,\"pausa_minuti\":30}]"));
            Must(c is not null && e.Count == 0, "valid: " + string.Join(" | ", e));
            var s1 = ((System.Collections.IEnumerable)Prop(c!, "Sensori")!).Cast<object>().First();
            Must((long?)Prop(s1, "LimiteOrarioMinMilli") == 0 && (long?)Prop(s1, "LimiteOrarioMaxMilli") == 20500 && (int?)Prop(s1, "SilenzioMinuti") == 30 && (bool)Prop(s1, "Contatore")!, "the values, in thousandths");
            var t1 = ((System.Collections.IEnumerable)Prop(s1, "ElencoSoglie")!).Cast<object>().First();
            Must((int)Prop(t1, "PausaMinuti")! == 30 && (int)Prop(t1, "DurataMinimaMinuti")! == 10, "the pause, and the minimum duration of before (10 when missing)");
            var lim = (LimitiOrari)Prop(s1, "LimitiOrari")!;
            Must(lim.MinMilli == 0 && lim.MaxMilli == 20500, "the limits as the library takes them");
            // refusals, each with a sentence that names the field
            void Bad(string kind, string unit, string extra, string field, string part, int expected = 300)
            {
                var (cfg, errors) = Parse(root, Config(kind, unit, extra, expected));
                Must(cfg is null && errors.Any(x => x.Contains("«sensori[1]." + field + "»") && x.Contains(part)), field + " (" + extra + "): " + string.Join(" | ", errors));
            }
            Bad("INSTANT", "ppm", "\"limite_orario_max\":20", "limite_orario_max", "solo per un contatore");
            Bad("STATE", "bool", "\"limite_orario_min\":1", "limite_orario_min", "solo per un contatore");
            Bad("CUMULATIVE", "kWh", "\"limite_orario_min\":30,\"limite_orario_max\":20", "limite_orario_min", "non può essere più grande del massimo");
            Bad("CUMULATIVE", "kWh", "\"limite_orario_max\":-1", "limite_orario_max", "non può essere negativo");
            Bad("CUMULATIVE", "kWh", "\"limite_orario_max\":1.2345", "limite_orario_max", "al massimo tre decimali");
            Bad("CUMULATIVE", "kWh", "\"limite_orario_max\":\"20\"", "limite_orario_max", "deve essere un numero");
            Bad("CUMULATIVE", "kWh", "\"limite_orario_max\":9000000001", "limite_orario_max", "deve essere un numero");
            Bad("INSTANT", "ppm", "\"silenzio_minuti\":0", "silenzio_minuti", "da 1 a 10080");
            Bad("INSTANT", "ppm", "\"silenzio_minuti\":10081", "silenzio_minuti", "da 1 a 10080");
            Bad("INSTANT", "ppm", "\"silenzio_minuti\":1.5", "silenzio_minuti", "numero intero");
            // T = 300 s: 2·T = 600 s = 10 minutes. 9 minutes is refused, 10 accepted. T = 3600 s: at least 120 minutes.
            Bad("INSTANT", "ppm", "\"silenzio_minuti\":9", "silenzio_minuti", "almeno 10 minuti");
            Bad("INSTANT", "ppm", "\"silenzio_minuti\":119", "silenzio_minuti", "almeno 120 minuti", 3600);
            Must(Parse(root, Config("INSTANT", "ppm", "\"silenzio_minuti\":10")).Config is not null && Parse(root, Config("INSTANT", "ppm", "\"silenzio_minuti\":10080")).Config is not null, "10 and 10080 minutes are accepted");
            // T = 100 s: 2·T = 200 s → at least 4 minutes (3 minutes = 180 s are not enough)
            Bad("INSTANT", "ppm", "\"silenzio_minuti\":3", "silenzio_minuti", "almeno 4 minuti", 100);
            foreach (string bad in new[] { "-1", "1441", "2.5", "\"30\"" })
            {
                var (cfg, errors) = Parse(root, Config("INSTANT", "ppm", "\"soglie\":[{\"codice\":\"A\",\"confronto\":\"sopra\",\"valore\":5,\"pausa_minuti\":" + bad + "}]"));
                Must(cfg is null && errors.Any(x => x.Contains("«sensori[1].soglie[1].pausa_minuti»") && x.Contains("da 0 a 1440")), "pausa_minuti " + bad + ": " + string.Join(" | ", errors));
            }
            Must(Parse(root, Config("INSTANT", "ppm", "\"soglie\":[{\"codice\":\"A\",\"confronto\":\"sopra\",\"valore\":5,\"pausa_minuti\":1440,\"durata_minima_minuti\":0}]")).Config is not null, "pause 1440 and minimum duration 0 are accepted");
            Must(!Parse(root, Config("INSTANT", "ppm", "\"durata_minuti\":5")).Errors.All(x => !x.Contains("non esiste")), "«durata_minuti» is not a field: the duration is «durata_minima_minuti» of a threshold, as before");
        });

        check("CONTRACT v0.4.39 (21.7) il modulo della pagina: la vista porta i campi nuovi; un campo mandato è scritto, vuoto è tolto, non mandato resta com'è; la validazione è quella del file", () =>
        {
            var mod = T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione");
            string text = Config("CUMULATIVE", "kWh", "\"limite_orario_max\":20.5,\"silenzio_minuti\":30,\"soglie\":[{\"codice\":\"A\",\"nome\":\"A\",\"confronto\":\"sopra\",\"valore\":5,\"pausa_minuti\":30}]");
            var (cfg, _) = Parse(root, text);
            string view = JsonSerializer.Serialize(Call(mod, "Vista", cfg)!, Relaxed);
            Must(view.Contains("\"limite_orario_min\":\"\"") && view.Contains("\"limite_orario_max\":\"20.5\"") && view.Contains("\"silenzio_minuti\":\"30\"") && view.Contains("\"pausa_minuti\":30"), "the view for the form: " + view);
            JsonObject Change(string request)
            {
                var tree = (JsonObject)Call(mod, "Albero", text)!;
                var args = new object?[] { tree, JsonNode.Parse(request)!.AsObject(), false, null };
                Call(mod, "ImpostaSensore", args);
                return (JsonObject)tree["sensori"]!.AsArray()[0]!;
            }
            string fixedPart = "\"codice\":\"S1\",\"nome\":\"Sensore uno\",\"indirizzo\":\"edificio/s1\",\"tipo_di_misura\":\"energia\",\"intervallo_atteso_secondi\":\"300\"";
            // a request of the page of 0.4.39: every field is sent
            var a = Change("{" + fixedPart + ",\"limite_orario_min\":\"0.5\",\"limite_orario_max\":\"12\",\"silenzio_minuti\":\"45\",\"soglie\":[{\"codice\":\"A\",\"nome\":\"A\",\"confronto\":\"sopra\",\"valore\":\"5\",\"durata_minima_minuti\":\"10\",\"pausa_minuti\":\"20\"}]}");
            Must(a["limite_orario_min"]!.GetValue<decimal>() == 0.5m && a["limite_orario_max"]!.GetValue<decimal>() == 12m && a["silenzio_minuti"]!.GetValue<int>() == 45 && a["soglie"]![0]!["pausa_minuti"]!.GetValue<int>() == 20, "set: " + a.ToJsonString());
            // empty fields: taken away (not written as null); pause 0: not written
            var b = Change("{" + fixedPart + ",\"limite_orario_min\":\"\",\"limite_orario_max\":\" \",\"silenzio_minuti\":\"\",\"soglie\":[{\"codice\":\"A\",\"nome\":\"A\",\"confronto\":\"sopra\",\"valore\":\"5\",\"durata_minima_minuti\":\"10\",\"pausa_minuti\":\"0\"}]}");
            Must(!b.ContainsKey("limite_orario_min") && !b.ContainsKey("limite_orario_max") && !b.ContainsKey("silenzio_minuti") && !b["soglie"]![0]!.AsObject().ContainsKey("pausa_minuti"), "taken away: " + b.ToJsonString());
            // a request of an OLDER page (the fields are not there at all): what the file has is kept
            var k = Change("{" + fixedPart + ",\"soglie\":[{\"codice\":\"A\",\"nome\":\"A\",\"confronto\":\"sopra\",\"valore\":\"6\",\"durata_minima_minuti\":\"10\"}]}");
            Must(k["limite_orario_max"]!.GetValue<decimal>() == 20.5m && k["silenzio_minuti"]!.GetValue<int>() == 30 && k["soglie"]![0]!["pausa_minuti"]!.GetValue<int>() == 30 && k["soglie"]![0]!["valore"]!.GetValue<decimal>() == 6m, "kept: " + k.ToJsonString());
            // what is typed wrong is refused by the validation of the file, with the field of the form
            var wrong = (JsonObject)Call(mod, "Albero", text)!;
            Call(mod, "ImpostaSensore", new object?[] { wrong, JsonNode.Parse("{" + fixedPart.Replace("energia", "co2") + ",\"limite_orario_max\":\"12\"}")!.AsObject(), false, null });
            var (bad, errors) = Parse(root, wrong.ToJsonString());
            Must(bad is null && errors.Count > 0, "a limit on a sensor that is not a counter is refused");
            var assoc = Call(mod, "Associa", errors.First(x => x.Contains("limite_orario_max")), (int?)1)!;
            Must((string?)Item(assoc, 1) == "limite_orario_max" && ((string)Item(assoc, 2)!).StartsWith("Il limite orario vale solo per un contatore"), "the sentence goes next to the field: " + Item(assoc, 1) + " · " + Item(assoc, 2));
            var th = (JsonObject)Call(mod, "Albero", text)!;
            var ex = Throws<TargetInvocationException>(() => Call(mod, "ImpostaSensore", new object?[] { th, JsonNode.Parse("{" + fixedPart + ",\"silenzio_minuti\":\"dieci\"}")!.AsObject(), false, null }));
            Must((string?)Prop(ex.InnerException!, "Campo") == "silenzio_minuti", "a text that is not a number: the field is named");
            string imp = Page(root, "impostazioni.js");
            Must(imp.Contains("campo(prefix, 'silenzio_minuti', 'Dopo quanti minuti senza letture segnalare un silenzio'") && imp.Contains("campo(prefix, 'limite_orario_min', 'Consumo minimo plausibile in un\\'ora'") && imp.Contains("campo(prefix, 'limite_orario_max', 'Consumo massimo plausibile in un\\'ora'")
                && imp.Contains("'Pausa fra due eventi, in minuti'") && imp.Contains("[sil, lmin, lmax].forEach(function (x) { det.appendChild(x.wrap); });"), "the fields are in «Altre impostazioni» and in each threshold, each with a label");
            Must(imp.Contains("function mostraLimiti() { var c = eContatore(); lmin.wrap.hidden = !c; lmax.wrap.hidden = !c; }") && imp.Contains("b.limite_orario_min = contatore ? v(prefix, 'limite_orario_min') : '';"), "the hourly limits are shown and sent only for a counter");
        });

        check("CONTRACT v0.4.39 (21.1, 21.2) un solo registro dei motivi: i codici degli aumenti sono in MotiviEsclusione ma non nell'elenco fisso dei motivi delle letture; le parole stanno in un solo posto della pagina", () =>
        {
            Must(MotiviEsclusione.IncrementoFuoriLimite == "INCREMENTO_FUORI_LIMITE" && MotiviEsclusione.IncrementoDopoCalo == "INCREMENTO_DOPO_CALO" && MotiviEsclusione.IncrementoACavallo == "INCREMENTO_A_CAVALLO", "the codes");
            Must(MotiviEsclusione.Tutti.SequenceEqual(new[] { "VALORE_IMPOSSIBILE", "INDICE_NEGATIVO", "INDICE_IN_CALO", "INDICE_FUORI_ORDINE", "MOTIVO_NON_REGISTRATO" }), "the fixed list of the reasons of a READING is the one of 0.4.33");
            Must(MotiviEsclusione.DegliAumenti.SequenceEqual(new[] { "INCREMENTO_FUORI_LIMITE", "INCREMENTO_DOPO_CALO", "INDICE_IN_CALO", "INCREMENTO_A_CAVALLO" }), "the reasons of an increment");
            Must(Regole.MetodoCopertura == "copertura v1" && Regole.MetodoSuperamenti == "superamenti v1" && Regole.MetodoEscluse == "escluse v1" && Regole.MetodoRaffronto == "raffronto v1" && Regole.MetodoConfronto == "confronto v1", "the methods of before keep their names");
            Must(Regole.MetodoContatore == "contatore v1" && Regole.MetodoTotali == "totali v1" && Regole.MetodoMinMediaMax == "min-media-max v1" && Regole.MetodoEventi == "superamenti v2" && Regole.MetodoRiduzione == "riduzione v1", "the new methods");
            string js = Page(root, "pagina.js"), an = Page(root, "analisi.js");
            foreach (string code in MotiviEsclusione.DegliAumenti) Must(js.Contains(code + ": '"), "the words of " + code + " are in pagina.js");
            Must(js.Contains("var MOTIVI_AUMENTI = {") && js.Contains("motiviAumenti: MOTIVI_AUMENTI") && an.Contains("var MOTIVI_AUMENTI = C.motiviAumenti || {};") && !an.Contains("INCREMENTO_FUORI_LIMITE: '"), "one vocabulary: analisi.js reads it from pagina.js");
            Must(js.Contains("var MOTIVI = { VALORE_IMPOSSIBILE: 'valore impossibile', INDICE_NEGATIVO: 'contatore negativo', INDICE_IN_CALO: 'contatore che torna indietro',") && !js.Split("var MOTIVI_AUMENTI")[0].Contains("INCREMENTO_"), "the table of the reasons of the readings has no row for an increment");
        });

        check("CONTRACT v0.4.39 (21.3–21.6) presentazione: rotte di sola lettura nuove sotto /api e /pagina, GET /api/letture intatta, quattro file del rapporto con la loro famiglia, la pagina dice freschezza, totali, eventi, silenzi e «grafico ridotto»", () =>
        {
            string routes = Src(root, "Presentazione", "RotteAnalisi.cs"), web = Src(root, "Presentazione", "Web.cs"), rep = Src(root, "Presentazione", "Rapporto.cs");
            foreach (string r in new[] { "app.MapGet(\"/api/analisi/totali\",Totali);", "app.MapGet(\"/pagina/analisi/totali\",Totali);", "app.MapGet(\"/api/analisi/silenzio\",Silenzio);", "app.MapGet(\"/pagina/analisi/silenzio\",Silenzio);" })
                Must(routes.Contains(r), r);
            Must(!routes.Contains("MapPost") && !web.Contains("MapPost"), "no new write route: the analysis routes are GET only");
            // THE CONTRACT with SwissFM Geo: the query and the shape of GET /api/letture are those of 0.4.34, character for character
            Must(web.Contains("\"SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id>@p0 AND (@p1 IS NULL OR osservata_utc>=@p1) ORDER BY id ASC LIMIT @p2\"")
                && web.Contains("rows.Add(new{id=lastId,indirizzo=r.GetString(1),valore_chiave=r.GetString(2),osservata_utc=r.GetString(3),valore=Archivio.Decimale(r.GetInt64(4)),qualita=r.GetString(5),motivo=r.GetString(6),ora_fonte=r.GetString(7)});")
                && web.Contains("await Write(ctx,200,new{letture=rows,ultimo_id=lastId,altre=more,archivio_id=archive.Identificativo});"), "GET /api/letture is unchanged");
            Must(web.Contains("ORDER BY osservata_utc DESC LIMIT 2000\"") && web.Contains("if(ctx.Request.Query.ContainsKey(\"punti\"))"), "GET /api/serie without «punti» answers as before; the reduction only when it is asked");
            Must(web.Contains("freschezza=new{stato=fresh.Codice,parola=fresh.Parola,ritardo_secondi=fresh.RitardoSecondi,frase=fresh.Frase,metodo=SwissFm.Analisi.Regole.MetodoFreschezza,gruppo=SwissFm.Analisi.Freschezza.Gruppo(fresh.Stato)") /* v0.4.41: one field added («gruppo», design 23.4), none removed */ && web.Contains("stato=state,muto_da_utc="), "the state carries the freshness next to the fields of before");
            foreach (string f in new[] { "(\"totali.csv\"", "(\"totali_esclusi.csv\"", "(\"totali_raffronto.csv\"", "(\"eventi.csv\"" }) Must(rep.Contains(f), f);
            Must(rep.Contains("adesso,\"dati certi\",RegolaDatiCerti));\n        tot.Add(\"# \"+RegolaTotali);") && rep.Contains("adesso,\"letture escluse\",RegolaAumentiEsclusi));") && rep.Contains("primo,ultimo,da,a,adesso,\"raffronto\",RegolaRaffronto));\n        eve.AddRange"), "each new file declares ITS family");
            string js = Page(root, "pagina.js"), an = Page(root, "analisi.js"), html = Page(root, "index.html");
            Must(js.Contains("var FORME_FRESCHEZZA = { AGGIORNATO: 'ok', IN_RITARDO: 'muto', MOLTO_IN_RITARDO: 'muto', ORA_NEL_FUTURO: 'muto', SENZA_UTILIZZABILI: 'muto', FERMO: 'mai', MAI: 'mai' };") && js.Contains("e.appendChild(statoForma(forma)); e.appendChild(el('span', { 'class': 'freschezza-parola' }, maiuscola(fr.parola)));"), "freshness: a shape AND the word of the program, never colour alone");
            Must(js.Contains("get('/pagina/serie?ore=24&punti=' + PUNTI_GRAFICO + '&codice='") && js.Contains("var PUNTI_GRAFICO = 500;") && js.Contains("if (rid && rid.frase) box.appendChild(el('p', { 'class': 'piccolo', id: 'grafico-ridotto' }, rid.frase));") && js.Contains("function inizio(k) { return k === 0 || pts[k].inizio_tratto === true; }"), "the chart asks for 500 points, says when it is reduced (the sentence of the program) and does not draw across a hole");
            Must(web.Contains("\"Grafico ridotto a \"+Svizzero(points.Count)+\" punti su \"+Svizzero(reduced.PuntiTotali)"), "«Grafico ridotto a N punti su M», with the Swiss separator");
            Must(an.Contains("sensor.contatore ? 'Totali per giorno e per mese' : 'Minimo, media e massimo per giorno e per mese'") && an.Contains("'/pagina/analisi/totali?codice='") && an.Contains("'/pagina/analisi/silenzio?codice='") && an.Contains("'Silenzi (nessuna lettura valida per più di '") && an.Contains("ev.appendChild(document.createTextNode('Eventi: '));"), "totals, silences and events in «Qualità dei dati»");
            Must(an.Contains("return p.parziale ? 'non calcolabile (parziale: ' + C.value(p.totale_parziale, unit) + ')' : 'non calcolabile';"), "a total that is not computable is said in words, never a zero");
            Must(System.Text.RegularExpressions.Regex.Matches(html, "<button type=\"button\" class=\"vista\"").Count == 7 && html.Contains("id=\"b-grafici\"") && html.Contains("id=\"b-verdetto\""), "the five views of 0.4.39 and, since 0.4.40, «Grafici»: six; since 0.4.42 «Misure contro modello»: seven");
            Must(!js.Contains("toLocaleString") && !an.Contains("toLocaleString") && !js.Contains("Intl.NumberFormat") && !an.Contains("Intl.NumberFormat"), "numbers on screen only through the function of the page (CODING_STANDARDS 13)");
            Must(!an.Contains("/api/") && !js.Contains("fetch('/api"), "never a path of the interface in the page");
            Must(web.Contains("private const string Csp=\"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'\";"), "the content policy is unchanged");
        });

        check("CONTRACT v0.4.39 versione del Raccoglitore e della biblioteca (0.4.43 dal 06.12.2026); SwissFM Geo resta 0.4.34; LEGGIMI con le novità della 0.4.39 sopra quelle della 0.4.38, ASCII con CRLF; i tre file .cmd dicono 0.4.42", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24" && Collector(root).GetName().Version!.ToString(3) == "0.4.44", "Collector version");
            Must(typeof(Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version");
            Must(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>"), "SwissFM Geo DEV version");
            string dir = Path.Combine(root, "packaging", "raccoglitore");
            byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "LEGGIMI.txt"));
            string readme = Encoding.ASCII.GetString(bytes);
            Must(bytes.All(b => b < 128) && !readme.Replace("\r\n", "").Contains('\n') && !readme.Replace("\r\n", "").Contains('\r'), "LEGGIMI: ASCII, CRLF only");
            int n39 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.39", StringComparison.Ordinal), n38 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.38", StringComparison.Ordinal);
            Must(readme.StartsWith("RACCOGLITORE DEI SENSORI - versione 0.4.44.24") && n39 > 0 && n39 < n38, "the title and the news of 0.4.39 above those of 0.4.38");
            Must(readme.Contains("limite_orario_max") && readme.Contains("pausa_minuti") && readme.Contains("silenzio_minuti") && readme.Contains("Grafico ridotto a N punti su M") && readme.Contains("totali.csv") && readme.Contains("NON manda"), "the news name the new fields, the files and that nothing is sent");
            foreach (string f in new[] { "Avvia_Raccoglitore.cmd", "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" })
            {
                byte[] b = File.ReadAllBytes(Path.Combine(dir, f)); string text = Encoding.ASCII.GetString(b);
                Must(b.All(x => x < 128) && !text.Replace("\r\n", "").Contains('\n') && text.Contains("v0.4.44.24"), f + ": ASCII, CRLF, version 0.4.43");
            }
            string design = File.ReadAllText(Path.Combine(root, "docs", "designs", "analisi-telemetria.md"));
            Must(design.Contains("# Aggiunta del 04.12.2026 (v0.4.39) · Contatori, totali, freschezza, soglie con durata, grafici") && design.Contains("## 21 · I sei punti") && design.Contains("Il proprietario ha approvato l'elenco dei sei punti il 04.12.2026") && design.Contains("## 21.9 · Scelte fatte da chi ha realizzato"), "the design has section 21, the approval and the list of the choices");
        });
    }
}
