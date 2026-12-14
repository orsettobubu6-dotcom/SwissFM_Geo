using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.42 · Correction cycle 1 after the independent review of the verdict («verdetto v1»), design 24.13. Every expected number is worked out BY HAND in the comment next to it.
/// Fixed instants only (never the clock). The checks of the routes and of the whole program are in tools/test_verdetto_v0442.py (over HTTP) and tools/browser_verdetto_v0442.mjs.
///   ST-1 the «# …» lines of the CSV are one safe cell each; SP-1 a counter that does not cover the whole day is «non calcolabile» in the voice of the balance (JSON as the tree reads it);
///   SP-3 the tie rule of the hint of the shift; ST-2 Swiss separator in the sentences; the examples that tell the rounded from the exact comparison and n from n − 1;
///   point 9 «sensori finti v4»: the origin, the past of 21 days, the prefix sums give the same numbers as adding hour by hour, a daily verdict that is computable at once.
/// </summary>
static class V0442Checks2
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);
    private static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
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
    private static List<CoppiaOraria> Ore(DateTime from, DateTime to, Func<DateTime, (decimal S, decimal? M)> f)
    {
        var list = new List<CoppiaOraria>();
        for (var t = from; t < to; t = t.AddHours(1)) { var (s, m) = f(t); list.Add(new CoppiaOraria(t, s, m)); }
        return list;
    }
    /// <summary>A mini CSV reader for ONE line: delimiter «;», double quotes (a doubled quote is a quote), as a spreadsheet reads it.</summary>
    private static List<string> Cells(string line)
    {
        var cells = new List<string>(); var sb = new StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
            else if (c == '"') q = true;
            else if (c == ';') { cells.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cells.Add(sb.ToString());
        return cells;
    }
    private static bool Formula(string cell) => cell.Length > 0 && (cell[0] is '=' or '+' or '-' or '@' or '\t' or '\r');

    // the day of the balance examples: 02.12.2026 in Switzerland = from 23:00 UTC of 01.12 to 23:00 UTC of 02.12 (24 hours); T = 3'600 s
    private static readonly DateTime Da = U(2026, 12, 1, 23), A = U(2026, 12, 2, 23), Adesso = U(2026, 12, 10);
    private static readonly PeriodoCalendario[] Giorno = { new("2026-12-02", Da, A) };
    private static List<Lettura> Serie(DateTime first, DateTime last, int stepSeconds, long start, long stepMilli)
    {
        var list = new List<Lettura>(); long v = start;
        for (var t = first; t <= last; t = t.AddSeconds(stepSeconds), v += stepMilli) list.Add(new Lettura(t, v, QualitaLettura.Valida));
        return list;
    }
    private static RisultatoTotali Tot(List<Lettura> r) => Totali.Calcola(r, true, Giorno, Adesso, 3600);

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.42 (ST-1) le righe «# …» del CSV del verdetto sono UNA cella sicura ciascuna: un nome di modello con «;=», «+», «-», «@», tabulazione o a capo non apre nessuna cella che cominci come una formula", () =>
        {
            DateTime b0 = U(2025, 12, 31, 23), b1 = U(2026, 1, 14, 23);
            var v = Verdetto.Calcola(Ore(b0, b1, _ => (1.0m, 1.1m)), b0, b1, U(2026, 12, 1), Zurigo);
            var modello = T(root, "SwissFm.Collector.Modello");
            var csvType = T(root, "SwissFm.Collector.Presentazione.RispostaVerdetto");
            string Csv(string name, bool finti)
            {
                var m = Activator.CreateInstance(modello, "M-INJ", name, "modelli/x.csv", "modelli/x.csv", "col", false, new List<string> { "S" }, true)!;
                return (string)Call(csvType, "Csv", m, v, U(2026, 12, 6), finti)!;
            }
            string plain = Csv("Modello normale", false);
            int expectedLines = plain.TrimEnd('\n').Split('\n').Length;
            foreach (string hostile in new[] { "X;=HYPERLINK(\"http://example.invalid\";\"x\")", "+1+1", "-2+3", "@SUM(A1:A9)", "a\t=1+1", "=cmd|' /C calc'!A0", "riga\n=1+1\r=2+2", ";=1+1" })
            foreach (bool finti in new[] { false, true })
            {
                string csv = Csv(hostile, finti);
                var lines = csv.TrimEnd('\n').Split('\n');
                Must(lines.Length == expectedLines + (finti ? 2 : 0), "no line more or less than with a plain name (a line break in a name must not open a row): " + lines.Length + " for " + hostile);
                int header = Array.FindIndex(lines, l => l.StartsWith("risoluzione;"));
                Must(header > 0, "the header of the table is there");
                for (int i = 0; i < header; i++)
                {
                    var cells = Cells(lines[i]);
                    Must(cells.Count == 1 && cells[0].StartsWith("# ") && !Formula(cells[0]), "line " + i + " is ONE cell that does not start like a formula, for «" + hostile + "»: " + lines[i]);
                }
                for (int i = header; i < lines.Length; i++) Must(Cells(lines[i]).Count == 11 && Cells(lines[i]).All(c => !Formula(c) || decimal.TryParse(c, NumberStyles.Float, Inv, out _)), "row " + i + " has 11 cells: " + lines[i]);
                var title = Cells(lines.First(l => l.Contains("Misure contro modello")))[0];
                Must(title.Contains(hostile.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')), "the name is written whole, with the control characters as spaces: " + title);
            }
            // the same for the unavailable model (SP-4): one safe cell per line, the verdict and the reason, the header of the table and no row
            var m2 = Activator.CreateInstance(modello, "M-INJ", "X;=1+1", "m.csv", "m.csv", "col", false, new List<string> { "S" }, true)!;
            string nd = (string)Call(csvType, "CsvNonDisponibile", m2, U(2026, 1, 1), U(2026, 2, 1), U(2026, 12, 6), "Il file «m.csv» non si può leggere; riprovare", false)!;
            var ndLines = nd.TrimEnd('\n').Split('\n');
            Must(ndLines.Last().StartsWith("risoluzione;periodo;") && ndLines.Take(ndLines.Length - 1).All(l => Cells(l).Count == 1 && !Formula(Cells(l)[0]) && Cells(l)[0].StartsWith("# ")), "unavailable: only «#» lines and the header");
            Must(ndLines.Any(l => Cells(l)[0].StartsWith("# Verdetto: non calcolabile (base: nessuna). Non calcolabile: Il file «m.csv» non si può leggere; riprovare")), "unavailable: the verdict and the reason, whole (the «;» of the reason does not split it)");
            // the function itself, by hand: «# » + text; a text with «;» is put between quotes, with a quote doubled; a tab and a line break become spaces; nothing else changes
            var report = T(root, "SwissFm.Collector.Presentazione.Rapporto");
            Must((string)Call(report, "RigaNota", "Periodo: da A a B")! == "# Periodo: da A a B", "plain text: unchanged");
            Must((string)Call(report, "RigaNota", "a;b")! == "\"# a;b\"", "«;» → quotes");
            Must((string)Call(report, "RigaNota", "dice \"x\";=1")! == "\"# dice \"\"x\"\";=1\"", "quotes doubled");
            Must((string)Call(report, "RigaNota", "a\tb\nc")! == "# a b c", "tab and line break → spaces");
            Must((string)Call(report, "CellaSicura", "=1+1")! == "'=1+1" && (string)Call(report, "CellaSicura", "-12.5")! == "-12.5", "the cell function: a formula gets an apostrophe, a number stays a number");
        });

        check("CONTRACT v0.4.42 (SP-1, 23.10 punto 1) l'albero e il bilancio: un contatore che comincia più di 2·T dopo l'inizio del giorno è «non calcolabile» CON la frase, mai un numero con copertura 100 % (stesso esito nel JSON che legge la pagina)", () =>
        {
            // 02.12.2026, T = 3'600 s. Main +10.0 an hour from 23:00 UTC = 240.0 over the day.
            var main = Tot(Serie(Da, A, 3600, 1000000, 10000));
            // the child begins at 11:00 UTC (12:00 Swiss): 12 increments of +4.0 = 48.0. «totali v1» alone says 48.000, 100 % (unchanged); the VOICE in the balance does not.
            var late = Tot(Serie(U(2026, 12, 2, 11), A, 3600, 0, 4000));
            Must(late.Periodi[0].Calcolabile && late.Periodi[0].TotaleMilli == 48000 && late.Periodi[0].CoperturaPct == 100.0m, "premise: «totali v1» unchanged, 48.000 kWh, 100 %");
            var b = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", late) }, null, Zurigo).Periodi[0];
            string sentence = "il contatore «S» ha letture solo dalle 12:00 del 02.12.2026: non copre tutto il periodo";
            Must(!b.Calcolabile && b.RestoMilli is null, "the balance is not computable");
            var s = b.Figli[0];
            Must(!s.Calcolabile && !s.Parziale && s.TotaleMilli is null && s.CoperturaPct is null && s.Motivo == sentence && s.InizioTardivo == sentence, "the voice of S: not calculable, no total, no coverage, the cause: " + s);
            Must(b.Principale.Calcolabile && b.Principale.TotaleMilli == 240000 && b.Principale.CoperturaPct == 100.0m && b.Principale.InizioTardivo is null, "the main counter covers the whole day: 240.000 kWh, 100 %, as before");
            // the JSON of the tree and of the tile: the same, read as the page reads it
            var json = JsonSerializer.SerializeToElement(Call(T(root, "SwissFm.Collector.Presentazione.Collegare"), "Periodo", b, (Func<string, string>)(c => c == "G" ? "Principale" : "Figlio")),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
            var js = json.GetProperty("sottocontatori")[0];
            Must(json.GetProperty("calcolabile").GetBoolean() == false && js.GetProperty("calcolabile").GetBoolean() == false && js.GetProperty("totale").ValueKind == JsonValueKind.Null
                && js.GetProperty("copertura_pct").ValueKind == JsonValueKind.Null && js.GetProperty("motivo").GetString() == sentence && js.GetProperty("quota_pct").ValueKind == JsonValueKind.Null, "the JSON voice of S: " + js);
            Must(json.GetProperty("principale").GetProperty("calcolabile").GetBoolean() && json.GetProperty("principale").GetProperty("totale").GetString() == "240", "the main counter in the JSON: 240");
            // the PARENT begins at 11:00 UTC (120.0) with a child of 144.0 over the whole day: the parent's voice is not calculable, the child's is
            var parentLate = Tot(Serie(U(2026, 12, 2, 11), A, 3600, 1000000, 10000));
            var allDay = Tot(Serie(Da, A, 3600, 0, 6000));
            var pb = Bilancio.Calcola("G", parentLate, new List<(string, RisultatoTotali)> { ("S", allDay) }, null, Zurigo).Periodi[0];
            Must(!pb.Calcolabile && !pb.Principale.Calcolabile && pb.Principale.TotaleMilli is null && pb.Principale.CoperturaPct is null && pb.Principale.Motivo!.Contains("il contatore «G» ha letture solo dalle 12:00 del 02.12.2026")
                && pb.Figli[0].Calcolabile && pb.Figli[0].TotaleMilli == 144000 && pb.Figli[0].CoperturaPct == 100.0m, "parent late: " + pb.Principale + " / " + pb.Figli[0]);
            // the edge is unchanged: the first reading exactly 2·T after the start (01:00:00 UTC) is still the whole day, with its number: 22 increments of +4.0 = 88.0, rest 152.0
            var edge = Tot(Serie(U(2026, 12, 2, 1), A, 3600, 0, 4000));
            var ok = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", edge) }, null, Zurigo).Periodi[0];
            Must(ok.Calcolabile && ok.Figli[0].Calcolabile && ok.Figli[0].TotaleMilli == 88000 && ok.Figli[0].InizioTardivo is null && ok.RestoMilli == 152000, "2·T after the start: a number, as before");
            // a counter that is not calculable for another reason keeps its own cause (no sentence of late start is added over it)
            var none = Tot(new List<Lettura>());
            var nc = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", none) }, null, Zurigo).Periodi[0];
            Must(!nc.Calcolabile && !nc.Figli[0].Calcolabile && nc.Figli[0].InizioTardivo is null && nc.Cause.SequenceEqual(new[] { "S" }), "no readings: the cause is the usual one");
        });

        check("CONTRACT v0.4.42 (SP-3) la parità dell'indizio di spostamento: vince |k| più piccolo, poi il k positivo; un profilo simmetrico dà «12 ore dopo»", () =>
        {
            decimal[] P = { 1, 1, 1, 1, 1, 2, 4, 7, 9, 10, 10, 9, 6, 9, 10, 9, 8, 6, 4, 3, 2, 1, 1, 1 };
            DateTime s0 = U(2026, 1, 5), s1 = U(2026, 1, 15);
            // (a) period 24: m(t) = P[h], s(t) = P[h + 12]: s(t + 12) = s(t − 12) = m(t) exactly → +12 and −12 tie at r = 1.00 → the positive one: «12 ore dopo». k = 0 is far worse.
            var sym = Verdetto.IndizioSpostamento(Ore(s0, s1, t => (P[(t.Hour + 12) % 24], P[t.Hour])));
            Must(sym is not null && sym.Frase.Contains("Possibile spostamento di 12 ore") && sym.Frase.Contains("modello di 12 ore dopo"), "tie +12 / −12 → +12: " + sym?.Frase);
            // (b) a profile with period 8 (Q repeated three times a day): m(t) = Q[(h + 3) % 8], s(t) = Q[h % 8] → m(t) = s(t + 3) = s(t − 5) = s(t + 11): the same correlation 1.00 for k = 3, −5 and 11 → the smallest |k|: 3
            decimal[] Q = { 1, 4, 9, 3, 7, 2, 8, 5 };
            var per8 = Verdetto.IndizioSpostamento(Ore(s0, s1, t => (Q[t.Hour % 8], Q[(t.Hour + 3) % 8])));
            Must(per8 is not null && per8.Frase.Contains("Possibile spostamento di 3 ore") && per8.Frase.Contains("modello di 3 ore dopo"), "k = 3, −5, 11 tie → 3: " + per8?.Frase);
            // (c) the same series with k = −3 the only best (m(t) = s(t − 3) on a profile without repetition): −3 wins when it is strictly better ((a) of 24.8 H): «3 ore prima»
            decimal[] P2 = { 1, 1, 1, 1, 1, 2, 4, 7, 9, 10, 10, 9, 6, 9, 10, 9, 8, 6, 4, 3, 2, 1, 1, 1 };
            var back = Verdetto.IndizioSpostamento(Ore(s0, s1, t => (P2[t.Hour], P2[(t.Hour + 21) % 24])));
            Must(back is not null && back.Frase.Contains("Possibile spostamento di 3 ore") && back.Frase.Contains("modello di 3 ore prima"), "−3 strictly better: " + back?.Frase);
            Must(Verdetto.PariCorrelazione == 1e-9, "the tolerance of a tie is declared");
        });

        check("CONTRACT v0.4.42 (ST-2, regola 13) il separatore svizzero nelle frasi degli indizi: «su 7’353 ore», non «7353»", () =>
        {
            // 7'354 hourly pairs with m(t) = P[h + 1]: at k = +1 the last hour has no shifted hour in the period → 7'353 paired hours (the same at k = 0: 7'354 → the hint needs both ≥ 168)
            decimal[] P = { 1, 1, 1, 1, 1, 2, 4, 7, 9, 10, 10, 9, 6, 9, 10, 9, 8, 6, 4, 3, 2, 1, 1, 1 };
            DateTime s0 = U(2026, 1, 1);
            var sh = Verdetto.IndizioSpostamento(Ore(s0, s0.AddHours(7354), t => (P[t.Hour], P[(t.Hour + 1) % 24])));
            Must(sh is not null && sh.Frase.EndsWith("su 7’353 ore).") && !sh.Frase.Contains("7353"), "7’353: " + sh?.Frase);
            // 999 paired hours stay «999», 1'000 is «1’000»
            var t999 = Verdetto.IndizioSpostamento(Ore(s0, s0.AddHours(1000), t => (P[t.Hour], P[(t.Hour + 1) % 24])));
            Must(t999 is not null && t999.Frase.EndsWith("su 999 ore)."), "999: " + t999?.Frase);
            var t1000 = Verdetto.IndizioSpostamento(Ore(s0, s0.AddHours(1001), t => (P[t.Hour], P[(t.Hour + 1) % 24])));
            Must(t1000 is not null && t1000.Frase.EndsWith("su 1’000 ore)."), "1’000: " + t1000?.Frase);
        });

        check("CONTRACT v0.4.42 (24.3, 24.8 A e C) n e non n − 1; il limite si confronta con il numero ARROTONDATO: 5.04 → 5.0 «coerente», 5.05 → 5.1 «da rivedere»", () =>
        {
            // n against n − 1 where the ROUNDED results differ: (m, s) = (200, 180) (200, 190) (200, 210): d = 20, 10, −10; Σd = 20; Σm = 600; mean 200.
            // n = 3: NMBE = 20 / (3 · 200) · 100 = 3.333 → 3.3; Σd² = 600; √(600 / 3) = 14.142; CV = 7.071 → 7.1.
            // n − 1 = 2 would give: 20 / (2 · 200) · 100 = 5.0 and √(600 / 2) = 17.32 → 8.7 (different numbers: the program must not give them)
            var x = Verdetto.Metriche(new List<(decimal, decimal)> { (200m, 180m), (200m, 190m), (200m, 210m) });
            Must(x.NmbePct == 3.3m && x.CvRmsePct == 7.1m, "n: " + x.NmbePct + " / " + x.CvRmsePct);
            Must(x.NmbePct != 5.0m && x.CvRmsePct != 8.7m && Math.Round(20m / (2 * 200m) * 100m, 1) == 5.0m && Math.Round((decimal)Math.Sqrt(600.0 / 2) / 200m * 100m, 1) == 8.7m, "the n − 1 numbers are different, worked out here by hand");
            // C · the rounded number decides. Four months m = 100: s = 94.96 → every d = 5.04; Σd = 20.16, Σm = 400 → NMBE 5.04 → shows 5.0 (inside 5, equal is inside); CV = √(4 × 5.04² / 4) / 100 · 100 = 5.04 → 5.0.
            // An exact comparison (5.04 > 5) would say «da rivedere».
            var inside = Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 94.96m), 4).ToList(), 3, 5.0m, 15.0m, false);
            Must(inside.Metriche!.NmbePct == 5.0m && inside.Esito == EsitoVerdetto.Coerente && inside.Parola == "coerente", "5.04 shows 5.0: coherent: " + inside.Frase);
            // s = 94.95 → d = 5.05 → NMBE 5.05 → rounded half away from zero 5.1 > 5: «da rivedere», «lo scarto medio»; CV 5.05 → 5.1 ≤ 15
            var outside = Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 94.95m), 4).ToList(), 3, 5.0m, 15.0m, false);
            Must(outside.Metriche!.NmbePct == 5.1m && outside.Metriche.CvRmsePct == 5.1m && outside.Esito == EsitoVerdetto.DaRivedere && outside.Frase.EndsWith("lo scarto medio."), "5.05 shows 5.1: " + outside.Frase);
            // and the negative side: the measured above the model by 5.04 in the other direction (s = 105.04) → −5.04 → −5.0 inside; 105.05 → −5.05 → −5.1 outside
            Must(Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 105.04m), 4).ToList(), 3, 5.0m, 15.0m, false).Esito == EsitoVerdetto.Coerente
                && Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 105.05m), 4).ToList(), 3, 5.0m, 15.0m, false).Esito == EsitoVerdetto.DaRivedere, "−5.04 inside, −5.05 outside");
        });

        check("CONTRACT v0.4.42 (punto 9) sensori finti v4: origine 21 giorni prima, passato di 21 giorni, somme prefisse = somma ora per ora; il verdetto sui giorni è calcolabile subito, quello sui mesi no", () =>
        {
            Must(SensoriFinti.Metodo == "sensori finti v4" && SensoriFinti.GiorniPassato == 21 && SensoriFinti.OrePassato == 504, "method and days");
            long seed = SensoriFinti.SemePredefinito;
            // created 06.12.2026 10:00 UTC = 11:00 solar → origin = solar midnight of 15.11 = 14.11.2026 23:00 UTC; the first instant of the past (10:00 UTC of 15.11) is after it
            var created = U(2026, 12, 6, 10);
            var origin = SensoriFinti.Origine(created);
            Must(origin == U(2026, 11, 14, 23) && SensoriFinti.IstantiPassato(created).First() > origin && SensoriFinti.IstantiPassato(created).First() == U(2026, 11, 15, 10), "origin and first instant");
            // the counter at an instant, added hour by hour as the definition says (12'000 kWh + the energy of every whole hour + the running hour in proportion to its seconds), with its rounding to the
            // thousandth; the program (prefix sums) must give the SAME number for the main counter and for the three sub-counters, in every hour of the 21 days and at awkward seconds
            long Brute(TipoFinto k, DateTime utc)
            {
                var (share, start) = k == TipoFinto.Energia ? (1m, 12000000L) : SensoriFinti.Sotto(k);
                decimal kwh = 0m; long hours = (utc.Ticks - origin.Ticks) / TimeSpan.TicksPerHour;
                for (long i = 0; i <= hours; i++)
                {
                    var h = origin.AddHours(i); decimal e = SensoriFinti.EnergiaOra(seed, h);
                    if (i == hours) e = e * ((utc.Ticks - h.Ticks) / TimeSpan.TicksPerSecond) / 3600m;
                    if (k == TipoFinto.EnergiaClima && SensoriFinti.ClimaInFinestra(h)) e *= SensoriFinti.FattoreClimaInFinestra;
                    kwh += e;
                }
                decimal total = k == TipoFinto.Energia ? 12000m + kwh : kwh * share / SensoriFinti.DivisoreResto;
                return (k == TipoFinto.Energia ? 0L : start) + (long)(Math.Round(total, 3, MidpointRounding.AwayFromZero) * 1000m);
            }
            int compared = 0;
            for (var t = origin.AddMinutes(5); t < created.AddDays(1); t = t.AddMinutes(45))
                foreach (var k in new[] { TipoFinto.Energia, TipoFinto.EnergiaClima, TipoFinto.EnergiaLuci, TipoFinto.EnergiaPrese })
                {
                    // the counter transmits at whole minutes, the sub-counters at multiples of five minutes: take only instants where the sensor speaks
                    long? v = SensoriFinti.Valore(k, seed, origin, t);
                    if (v is null) continue;
                    long expected = Brute(k, t);
                    if (k == TipoFinto.Energia && SensoriFinti.Solare(t).Hour == 3 && SensoriFinti.Solare(t).Minute == 17) expected -= 50000;   // oddity (b)
                    Must(v == expected, "prefix sums = hour by hour for " + k + " at " + t.ToString("u", Inv) + ": " + v + " / " + expected);
                    compared++;
                }
            Must(compared > 1000, "enough instants compared: " + compared);

            // the daily verdict of the invented model, from the invented counter alone: every minute of the 21 days (the counter speaks every minute), model = the invented day profile (solar = Swiss in winter)
            var rows = new List<(string, string)>();
            for (var t = new DateTime(2023, 1, 1); t.Year == 2023; t = t.AddHours(1)) rows.Add((t.ToString("yyyy-MM-dd HH:mm:ss", Inv), SensoriFinti.ModelloKwh(t.Hour).ToString(Inv)));
            var model = ModelloOrario.Costruisci(rows, false).Modello!;
            var readings = SensoriFinti.IstantiPassato(created).Select(t => new Lettura(t, SensoriFinti.Valore(TipoFinto.Energia, seed, origin, t)!.Value,
                SensoriFinti.Solare(t).Hour == 3 && SensoriFinti.Solare(t).Minute == 17 ? QualitaLettura.DaVerificare : QualitaLettura.Valida)).ToList();
            DateTime da = U(2026, 11, 14, 23), a = U(2026, 12, 6, 23);   // 15.11 … 06.12.2026 whole Swiss days
            var r = ConfrontoModello.Calcola(model, new List<DatiMisura> { new(true, false, 60, readings) }, da, a, created, Zurigo);
            var v4 = Verdetto.Calcola(r.OreSoloValide, da, a, created, Zurigo);
            // 15.11 starts at 11:00 solar (the first reading of the past is at 10:01 UTC; the first whole hour with both ends is 11:00 → 12:00 solar): hours 12..23 = 12 of 24 → counts (exactly half);
            // 16.11 … 05.12 are whole days (20 days, 24 hours each); 06.12 has 11 hours (to 11:00 solar): not yet half. Counted days: 1 + 20 = 21 ≥ 14.
            var full = v4.Giorni.Where(g => g.Nome.CompareTo("2026-11-16") >= 0 && g.Nome.CompareTo("2026-12-05") <= 0).ToList();
            Must(full.Count == 20 && full.All(g => g.Contato && g.Parti == 24 && g.PartiUsate == 24), "twenty whole days counted: " + string.Join(",", full.Select(g => g.Nome + ":" + g.PartiUsate)));
            // the model of a whole day, by hand: 0.9 × (3.0 × 24 + 12.0 × 8.45) = 0.9 × 173.4 = 156.06 kWh; the measured of a whole day is 72.0 + 101.4·f within 24 thousandths of a kWh (every hour is the
            // difference of two readings rounded to the thousandth)
            Must(full.All(g => g.ModelloKwh == 156.06m), "the model of a whole day: 156.06 kWh");
            foreach (var g in full)
            {
                var mid = DateTime.ParseExact(g.Nome, "yyyy-MM-dd", Inv).AddHours(12);
                decimal f = SensoriFinti.Fattore(seed, TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(mid, DateTimeKind.Unspecified), Zurigo));
                Must(Math.Abs(g.MisuratoKwh!.Value - (72.0m + 101.4m * f)) <= 0.03m, g.Nome + ": " + g.MisuratoKwh + " / " + (72.0m + 101.4m * f));
            }
            Must(v4.Giornaliera.Calcolabile && v4.Giornaliera.Contati >= 14 && v4.Giornaliera.Contati == 21, "the daily verdict is computable at once: counted " + v4.Giornaliera.Contati);
            // months: November 2026 has 16 counted days of 30 (15.11 … 30.11): 32 ≥ 30 → it counts; December has 5 of 31 → it does not: one month of three needed → not computable
            Must(!v4.Mensile.Calcolabile && v4.Mensile.Motivo == "servono almeno 3 mesi contati: ne conta 1." && v4.Mesi.Single(x => x.Nome == "2026-11").Contato && !v4.Mesi.Single(x => x.Nome == "2026-12").Contato, "the monthly verdict is not: " + v4.Mensile.Motivo);
            Must(v4.Base == "giorno" && v4.Esito != EsitoVerdetto.NonCalcolabile && v4.Giornaliera.Provvisorio, "the verdict is on the days, provisional: " + v4.Frase);
        });
    }
}
