using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.41 · Section 23.10 of docs/designs/analisi-telemetria.md: the corrections after the independent review. Every expected number is worked out BY HAND in the comment next to it,
/// never taken from the code. Fixed instants only (never the clock). The real program is tried by tools/test_collegare_v0441.py, the page by tools/browser_collegare_v0441.mjs.
/// </summary>
static class V0441Checks2
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);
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
    private static MethodInfo Method(Type t, string method, int args)
        => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(m => m.Name == method).OrderBy(m => m.GetParameters().Length == args ? 0 : 1).FirstOrDefault() ?? throw new Exception(t.Name + "." + method + " not found");
    private static object? Call(Type t, string method, params object?[] args) => Method(t, method, args.Length).Invoke(null, args);
    private static object? Prop(object o, string name) => (o.GetType().GetProperty(name) ?? throw new Exception(o.GetType().Name + "." + name + " not found")).GetValue(o);
    private static object? Item(object tuple, int n) => tuple.GetType().GetField("Item" + n)!.GetValue(tuple);
    private static string Src(string root, params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "src", "SwissFm.Collector" }.Concat(parts).ToArray()));
    private static string Temp(string name)
    {
        string d = Path.Combine(Path.GetTempPath(), "swissfm-v0441-" + name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d); return d;
    }
    private static (List<string> Errors, object? Config) Parse(string root, string text)
    {
        var r = Call(T(root, "SwissFm.Collector.LettoreConfigurazione"), "Analizza", text, null, null)!;
        return ((List<string>)Item(r, 2)!, Item(r, 1));
    }
    private static string Config(params string[] sensors)
        => "{ \"sensori\": [" + string.Join(",", sensors.Select((s, i) =>
        {
            var p = s.Split('|');
            return "{ \"codice\": \"" + p[0] + "\", \"nome\": \"" + p[0] + "\", \"indirizzo\": \"t/" + i.ToString(Inv) + "\", \"unita\": \"" + p[1] + "\", \"tipo\": \"" + p[2] + "\"" + (p.Length > 3 && p[3].Length > 0 ? ", " + p[3] : "") + " }";
        })) + "] }";

    // the day of the examples: 02.12.2026 in Switzerland = from 23:00 UTC of 01.12 to 23:00 UTC of 02.12 (24 hours)
    private static readonly DateTime Da = U(2026, 12, 1, 23), A = U(2026, 12, 2, 23), Adesso = U(2026, 12, 10);
    private static readonly PeriodoCalendario[] Giorno = { new("2026-12-02", Da, A) };
    private static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    /// <summary>One valid reading every «stepSeconds» from «first» to «last» (both included), each «stepMilli» above the previous one, starting at «start».</summary>
    private static List<Lettura> Serie(DateTime first, DateTime last, int stepSeconds, long start, long stepMilli)
    {
        var list = new List<Lettura>(); long v = start;
        for (var t = first; t <= last; t = t.AddSeconds(stepSeconds), v += stepMilli) list.Add(new Lettura(t, v, QualitaLettura.Valida));
        return list;
    }
    private static RisultatoTotali Tot(List<Lettura> r, PeriodoCalendario[] periods, DateTime now, int t = 3600) => Totali.Calcola(r, true, periods, now, t);

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.41 (23.10 punto 1, SP-1) bilancio e coerenza: tutti i sensori devono coprire lo STESSO periodo intero; un contatore che comincia tardi rende il periodo «non calcolabile» e la frase dice quale e da quando (le tre riproduzioni della revisione)", () =>
        {
            // 02.12.2026, T = 3'600 s. Main +10.0 an hour from 23:00 UTC = 240.0 over the day.
            var main = Tot(Serie(Da, A, 3600, 1000000, 10000), Giorno, Adesso);
            // (1) the child begins at 11:00 UTC (12:00 Swiss): readings 11:00 … 23:00 = 13 readings, 12 increments of +4.0 = 48.0
            var late = Serie(U(2026, 12, 2, 11), A, 3600, 0, 4000);
            var lateTot = Tot(late, Giorno, Adesso);
            // the premise of the review: «totali v1» says calculable, coverage 100 % on ITS useful period (it does NOT change: that is why the new rule is in the balance)
            Must(lateTot.Periodi[0].Calcolabile && lateTot.Periodi[0].TotaleMilli == 48000 && lateTot.Periodi[0].CoperturaPct == 100.0m && lateTot.Periodi[0].UtileDaUtc == U(2026, 12, 2, 11), "«totali v1» unchanged: 48.000 kWh, 100 %: " + lateTot.Periodi[0]);
            // before the correction: rest 240.0 − 48.0 = 192.0 (80 %). Now: not computable, the cause is the child and the sentence says since when (UTC, then Swiss time)
            var b = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", lateTot) }).Periodi[0];
            Must(!b.Calcolabile && b.RestoMilli is null && b.QuotaPct is null && b.Cause.SequenceEqual(new[] { "S" }) && !b.SuperanoIlPrincipale && !b.RestoAlto, "child from 11:00 UTC: not computable, cause S: " + b);
            Must(b.Motivo!.Contains("il contatore «S» ha letture solo dalle 11:00 UTC del 02.12.2026: non copre tutto il periodo") && b.Motivo.Contains("non si calcola da dati parziali"), "the sentence: " + b.Motivo);
            var bz = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", lateTot) }, null, Zurigo).Periodi[0];
            Must(bz.Motivo!.Contains("il contatore «S» ha letture solo dalle 12:00 del 02.12.2026: non copre tutto il periodo"), "in Swiss time 11:00 UTC is 12:00: " + bz.Motivo);
            // the twin with all the readings has the same rule
            Must(!Bilancio.Calcola("G", Totali.Calcola(Serie(Da, A, 3600, 1000000, 10000), false, Giorno, Adesso, 3600), new List<(string, RisultatoTotali)> { ("S", Totali.Calcola(late, false, Giorno, Adesso, 3600)) }).Periodi[0].Calcolabile, "all the readings: the same");
            // (2) the PARENT begins at 11:00 UTC: 12 increments of +10.0 = 120.0; child +6.0 all day = 144.0. Before: rest −24.0 and «superano». Now: not computable, cause G
            var parentLate = Tot(Serie(U(2026, 12, 2, 11), A, 3600, 1000000, 10000), Giorno, Adesso);
            var allDay = Tot(Serie(Da, A, 3600, 0, 6000), Giorno, Adesso);
            Must(parentLate.Periodi[0].TotaleMilli == 120000 && allDay.Periodi[0].TotaleMilli == 144000, "the totals alone: 120.000 and 144.000");
            var pb = Bilancio.Calcola("G", parentLate, new List<(string, RisultatoTotali)> { ("S", allDay) }).Periodi[0];
            Must(!pb.Calcolabile && pb.Cause.SequenceEqual(new[] { "G" }) && !pb.SuperanoIlPrincipale && pb.RestoMilli is null && pb.Motivo!.Contains("il contatore «G» ha letture solo dalle 11:00 UTC del 02.12.2026"), "parent from 11:00 UTC: " + pb);
            // the edge: with T = 3'600 s the first reading may come 2·T = 2 hours after the start (01:00:00 UTC) and the day is still whole; one second later it is not
            var edgeOk = Tot(Serie(U(2026, 12, 2, 1), A, 3600, 0, 4000), Giorno, Adesso);   // 01:00:00 … 23:00 = 22 increments = 88.0
            var okB = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", edgeOk) }).Periodi[0];
            Must(edgeOk.Periodi[0].TotaleMilli == 88000 && okB.Calcolabile && okB.RestoMilli == 152000, "first reading exactly 2·T after the start: still the whole period, rest 240.0 − 88.0 = 152.0: " + okB);
            var edgeLate = Tot(Serie(U(2026, 12, 2, 1, 0, 1), A, 3600, 0, 4000), Giorno, Adesso);   // 01:00:01 … 22:00:01: 21 increments
            Must(!Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S", edgeLate) }).Periodi[0].Calcolabile, "one second beyond 2·T: not computable");
            // (3) the day in progress is compared only between its start and now, the same for everybody: now = 13:00 UTC (14 hours from 23:00): main 140.0, child +4.0 = 56.0, rest 84.0 (60.0 %)
            var now13 = U(2026, 12, 2, 13);
            var m13 = Tot(Serie(Da, now13, 3600, 1000000, 10000), Giorno, now13); var k13 = Tot(Serie(Da, now13, 3600, 0, 4000), Giorno, now13);
            var c13 = Bilancio.Calcola("G", m13, new List<(string, RisultatoTotali)> { ("S", k13) }).Periodi[0];
            Must(c13.Calcolabile && c13.Principale.TotaleMilli == 140000 && c13.Figli[0].TotaleMilli == 56000 && c13.RestoMilli == 84000 && c13.QuotaPct == 60.0m, "the day in progress, up to now for all: " + c13);
            // a child that begins at 07:00 UTC (the readings 07:00 … 13:00 are 6 increments = 24.0, 100 % of its own useful period): not computable
            var l13 = Tot(Serie(U(2026, 12, 2, 7), now13, 3600, 0, 4000), Giorno, now13);
            Must(l13.Periodi[0].Calcolabile && !Bilancio.Calcola("G", m13, new List<(string, RisultatoTotali)> { ("S", l13) }).Periodi[0].Calcolabile, "in progress, a late start: not computable");
            // (4) coherence, the review's reproduction: power 10 kW all day = 240.0 kWh against a counter that begins at 11:00 UTC (+10.0 an hour = 120.0): before «da controllare» with 240.0 vs 120.0
            var power = Serie(Da, A, 3600, 10000, 0);
            var meter = Tot(Serie(U(2026, 12, 2, 11), A, 3600, 5000000, 10000), Giorno, Adesso);
            Must(meter.Periodi[0].Calcolabile && meter.Periodi[0].TotaleMilli == 120000, "the counter alone: 120.000, calculable");
            var c = Coerenza.Calcola(power, false, 3600, meter, 3600, Giorno, Adesso).Periodi[0];
            Must(c.Esito == EsitoCoerenza.NonCalcolabile && c.PotenzaMilli == 240000 && c.ContatoreMilli is null && c.DifferenzaMilli is null && c.TolleranzaMilli is null
                && c.Motivo!.Contains("il contatore dello stesso circuito ha letture solo dalle 11:00 UTC del 02.12.2026: non copre tutto il periodo"), "coherence, counter from 11:00 UTC: " + c);
            Must(Coerenza.Calcola(power, false, 3600, meter, 3600, Giorno, Adesso, Zurigo).Periodi[0].Motivo!.Contains("dalle 12:00 del 02.12.2026"), "Swiss time");
            // the same pair with a counter from the start: 240.0 against 240.0, «coerenti»
            var whole = Tot(Serie(Da, A, 3600, 5000000, 10000), Giorno, Adesso);
            var cw = Coerenza.Calcola(power, false, 3600, whole, 3600, Giorno, Adesso).Periodi[0];
            Must(cw.Esito == EsitoCoerenza.Coerenti && cw.PotenzaMilli == 240000 && cw.ContatoreMilli == 240000 && cw.DifferenzaMilli == 0, "whole: 240.0 and 240.0, coherent: " + cw);
            // (5, punto 10) a counter that covers only 14 hours of 24 (readings 23:00 … 13:00, none after): 14 × 10.0 = 140.0, coverage 14/24 = 58.3 % (above 50: calculable by «totali v1»,
            // below 95): coherence is not computable and says so; the 58.3 % is told
            var partial = Tot(Serie(Da, U(2026, 12, 2, 13), 3600, 5000000, 10000), Giorno, Adesso);
            Must(partial.Periodi[0].Calcolabile && partial.Periodi[0].TotaleMilli == 140000 && partial.Periodi[0].CoperturaPct == 58.3m, "the counter alone: 140.000, 58.3 %: " + partial.Periodi[0]);
            var cp = Coerenza.Calcola(power, false, 3600, partial, 3600, Giorno, Adesso).Periodi[0];
            Must(cp.Esito == EsitoCoerenza.NonCalcolabile && cp.Motivo!.Contains("il contatore copre solo il 58.3 %") && cp.DifferenzaMilli is null, "a counter at 58.3 % does not enter the coherence: " + cp);
            // the balance keeps the rule of before for coverage (note below 95 %, not a refusal): the day above with the child at 87.5 % is example D of 23.8, tried in V0441Checks1
        });

        check("CONTRACT v0.4.41 (23.10 punto 2, SP-2) «resto alto» confronta la STESSA quota arrotondata che si mostra: 12.040 su 240.000 è 5.0 % e con limite 5 non è alto", () =>
        {
            // 240.000 − 227.960 = 12.040; 12.040 / 240.000 = 5.01667 % → shown 5.0; limit 5: 5.0 > 5 is false
            Must(Bilancio.Quota(12040, 240000) == 5.0m && !Bilancio.Alto(12040, 240000, 5m) && Bilancio.Alto(12040, 240000, 4.9m), "pure: shown 5.0, limit 5 → not high; limit 4.9 → high");
            // equal is inside; just above the rounding: 12.200 / 240.000 = 5.0833 % → shown 5.1 > 5 → high
            Must(!Bilancio.Alto(12000, 240000, 5m) && Bilancio.Alto(12200, 240000, 5m) && !Bilancio.Alto(12040, 0, 5m) && !Bilancio.Alto(12040, 240000, null), "equal inside; above high; nothing without a main or a limit");
            // the same through the balance: child readings 0, 9.498, … (23 steps of 9.498) and a last step of 9.506: 23 × 9.498 + 9.506 = 218.454 + 9.506 = 227.960
            var kid = Enumerable.Range(0, 25).Select(i => new Lettura(Da.AddHours(i), i <= 23 ? 9498L * i : 9498L * 23 + 9506, QualitaLettura.Valida)).ToList();
            var main = Tot(Serie(Da, A, 3600, 1000000, 10000), Giorno, Adesso);
            var k = new List<(string, RisultatoTotali)> { ("S", Tot(kid, Giorno, Adesso)) };
            var five = Bilancio.Calcola("G", main, k, 5m).Periodi[0];
            Must(five.RestoMilli == 12040 && five.QuotaPct == 5.0m && !five.RestoAlto && Bilancio.Calcola("G", main, k, 4.9m).Periodi[0].RestoAlto, "the balance: rest 12.040, 5.0 %, limit 5 no finding, limit 4.9 finding: " + five);
        });

        check("CONTRACT v0.4.41 (23.10 punto 3, SP-3 e ST-1) un solo posto per «chi usa questo sensore»: codici confrontati dopo lo stesso Trim; TogliSensore lo usa e rifiuta anche con \"padre\": \" G \"", () =>
        {
            var col = T(root, "SwissFm.Collector.Collegamenti");
            var links = new List<(string, string?, string?)> { ("G", null, null), ("S", " G ", null), ("P", null, "G"), ("  Q ", "X", " G"), ("Z", "  ", null) };
            // the pure overload (the plain links), not the one that takes sensors
            MethodInfo Pure() => col.GetMethods(BindingFlags.Public | BindingFlags.Static).First(m => m.Name == "UsatoDa" && m.GetParameters()[0].ParameterType.GetGenericArguments()[0].IsGenericType);
            var users = (IReadOnlyList<string>)Pure().Invoke(null, new object?[] { links, " G " })!;
            Must(users.SequenceEqual(new[] { "S", "P", "Q" }), "pure: users of « G » (trimmed): " + string.Join(",", users));
            Must(((IReadOnlyList<string>)Pure().Invoke(null, new object?[] { links, "" })!).Count == 0 && ((IReadOnlyList<string>)Pure().Invoke(null, new object?[] { links, "Nobody" })!).Count == 0, "nobody");
            // the route of the file: the real function on the raw JSON, with spaces in the link
            var mod = T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione");
            var tree = JsonNode.Parse("{\"sensori\":[{\"codice\":\"G\",\"nome\":\"G\"},{\"codice\":\"S\",\"nome\":\"S\",\"padre\":\" G \"},{\"codice\":\"P\",\"nome\":\"P\",\"contatore_associato\":\" G\"}]}")!.AsObject();
            Exception? refused = null;
            try { Call(mod, "TogliSensore", tree, "G"); } catch (TargetInvocationException ex) { refused = ex.InnerException; }
            Must(refused is not null && refused.GetType().Name == "ModificaNonValida" && refused.Message.Contains("Questo sensore non si può togliere finché i sensori «S», «P» lo usano come contatore principale o come contatore dello stesso circuito")
                && tree["sensori"]!.AsArray().Count == 3, "refused with the intended sentence: " + refused?.Message);
            // and no second copy of the logic: TogliSensore asks Collegamenti.UsatoDa, nothing else reads «padre» there
            string text = Src(root, "Impostazioni", "ModificheConfigurazione.cs");
            int a = text.IndexOf("public static string TogliSensore", StringComparison.Ordinal), z = text.IndexOf("// ---------------- from a sentence", StringComparison.Ordinal);
            string body = text.Substring(a, z - a);
            Must(body.Contains("Collegamenti.UsatoDa(") && !body.Contains("\"padre\")==code") && !body.Contains("\"contatore_associato\")==code"), "one place");
        });

        check("CONTRACT v0.4.41 (23.10 punto 4, SP-4) il rifacimento dell'archivio finto che fallisce lo dice (FALLITO e perché), non risulta attivo, non tocca l'archivio vero né sensori.json; riuscito, lo dice come prima", () =>
        {
            var type = T(root, "SwissFm.Collector.Finti.SensoriDiProva");
            // the pure decision
            var failed = Call(type, "EsitoRifacimento", "sensori finti v2", false, "Non tutti i file si sono lasciati cancellare.")!;
            Must(Item(failed, 1) is null && ((string)Item(failed, 2)!).Contains("rebuilding FAILED") && ((string)Item(failed, 2)!).Contains("sensori finti v2") && ((string)Item(failed, 2)!).Contains("Non tutti i file") && ((string)Item(failed, 3)!).Contains("non sono partiti") && (bool)Item(failed, 4)! == false, "failed: nothing rebuilt, the reason told, not active");
            var ok = Call(type, "EsitoRifacimento", "sensori finti v2", true, "x")!;
            var none = Call(type, "EsitoRifacimento", "", true, "x")!;
            Must((string?)Item(ok, 1) == "sensori finti v2" && Item(ok, 2) is null && Item(ok, 3) is null && (bool)Item(ok, 4)! && (string?)Item(none, 1) == "(non dichiarato)", "succeeded: «rifatto da» set, no failure");
            // the file seam: a state file of the old method; the model file path is a DIRECTORY, so the new start cannot write it and fails; the real files are canaries
            string dir = Temp("rifacimento");
            try
            {
                string realConfig = Path.Combine(dir, "sensori.json"), realArchive = Path.Combine(dir, "archivio.sqlite");
                File.WriteAllText(realConfig, "{ \"sensori\": [] }"); File.WriteAllBytes(realArchive, new byte[] { 1, 2, 3, 4, 5 });
                var configBefore = File.ReadAllBytes(realConfig); var archiveBefore = File.ReadAllBytes(realArchive);
                File.WriteAllText(Path.Combine(dir, "prova.json"), "{ \"metodo\": \"sensori finti v2\", \"attivi\": true, \"seme\": 4040, \"creati_utc\": \"2026-12-04T10:00:30Z\", \"origine_utc\": \"2026-12-02T23:00:00Z\" }");
                Directory.CreateDirectory(Path.Combine(dir, "prova_modello.csv"));
                var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
                var p = Activator.CreateInstance(type, dir, decide, null)!;
                type.GetMethod("Riprendi")!.Invoke(p, new object?[] { U(2026, 12, 5, 10) });
                Must(Prop(p, "Attivi") is null, "not active after a failed rebuilding");
                Must(Prop(p, "RifattoDa") is null && ((string?)Prop(p, "RifacimentoFallito"))?.Contains("rebuilding FAILED") == true, "the failure is set, «rifatto da» is not: " + Prop(p, "RifacimentoFallito"));
                Must(((string?)Prop(p, "Avviso"))?.Contains("non si sono potuti rifare") == true, "the page says so: " + Prop(p, "Avviso"));
                Must(File.ReadAllBytes(realConfig).SequenceEqual(configBefore) && File.ReadAllBytes(realArchive).SequenceEqual(archiveBefore), "the real archive and sensori.json are untouched");
                // the program logs it as an error: the code says FAILED and does not claim «was rebuilt» for it
                string prog = Src(root, "Program.cs");
                Must(prog.Contains("prova.RifacimentoFallito is string failed)log.LogError(") && prog.Contains("could NOT be rebuilt"), "the log of the program");
            }
            finally { Directory.Delete(dir, true); }
        });

        check("CONTRACT v0.4.41 (23.10 punto 5 e 10) la zona: «Senza zona» è riservato (maiuscole indifferenti), niente caratteri bidirezionali né separatori di riga; __proto__, constructor, toString sono nomi come gli altri", () =>
        {
            string Err(string zone) => string.Join(" | ", Parse(root, Config("C|ppm|INSTANT|\"zona\": \"" + zone + "\"")).Errors);
            foreach (string z in new[] { "Senza zona", "SENZA ZONA", "senza zona", "  Senza zona  " })
                Must(Err(z).Contains("Campo «sensori[1].zona»: «Senza zona» è il nome del gruppo dei sensori senza zona: scegliere un altro nome o lasciare il campo vuoto."), "reserved: «" + z + "»: " + Err(z));
            Must(Err("Senza zona 2") == "" && Err("Zona senza") == "", "a name that only contains the words is fine");
            foreach (string z in new[] { "__proto__", "constructor", "toString", "hasOwnProperty", "valueOf" }) Must(Err(z) == "", z + ": " + Err(z));
            var bad = new List<string>();
            for (int c = 0x202A; c <= 0x202E; c++) bad.Add(c.ToString("X4"));
            for (int c = 0x2066; c <= 0x2069; c++) bad.Add(c.ToString("X4"));
            bad.Add("2028"); bad.Add("2029"); bad.Add("0085"); bad.Add("0007");
            foreach (string c in bad)
                Must(Err("Piano\\u" + c + " 2").Contains("Campo «sensori[1].zona»: il nome della zona non può contenere caratteri di controllo"), "U+" + c + ": " + Err("Piano\\u" + c + " 2"));
            // a plain accented name is fine
            Must(Err("Sala riunioni 1 · piano terra") == "" && Err("Centrale termica") == "", "ordinary names");
            // the page: a Map, no object keyed by the text of a zone
            string zone = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "zone.js"));
            Must(zone.Contains("new Map()") && !zone.Contains("hasOwnProperty.call(by") && zone.Contains("z === null ? SENZA : z"), "grouped with a Map; the group without a zone has the key null");
            Must(!zone.Contains("getAttribute('data-zona') !== g.nome") && zone.Contains("teste.length !== gr.length"), "the summaries follow the groups by position, not by the text of the name");
        });

        check("CONTRACT v0.4.41 (23.10 punto 6, SP-6) altezze e livelli una volta per richiesta: con 2'000 contatori i candidati di tutta la vista si calcolano in meno di 3 secondi e coincidono con quelli di ogni singolo sensore", () =>
        {
            // 2'000 counters in 500 chains of four levels (C0 ← C1 ← C2 ← C3, C4 ← C5 …): the review measured 5'147 ms for 50 sensors of such a configuration
            var sensors = new List<string>();
            for (int i = 0; i < 2000; i++) sensors.Add("C" + i.ToString("0000", Inv) + "|kWh|CUMULATIVE" + (i % 4 == 0 ? "" : "|\"padre\": \"C" + (i - 1).ToString("0000", Inv) + "\""));
            var cfg = Parse(root, Config(sensors.ToArray()));
            Must(cfg.Errors.Count == 0, "valid: " + string.Join(" | ", cfg.Errors.Take(3)));
            var list = Prop(cfg.Config!, "Sensori")!;
            var col = T(root, "SwissFm.Collector.Collegamenti");
            var clock = Stopwatch.StartNew();
            var all = Call(col, "PadriPossibiliPerTutti", list)!;
            clock.Stop();
            Must(clock.ElapsedMilliseconds < 3000, "candidates of all 2'000 counters: " + clock.ElapsedMilliseconds + " ms (the bound is 3'000 ms; before: 5'147 ms for 50 sensors)");
            var item = all.GetType().GetProperty("Item")!;
            var items = ((System.Collections.IEnumerable)list).Cast<object>().ToList();
            // by hand (candidate level + height of the subtree of the sensor ≤ 4, and never one of its own descendants): the root C0 (height 4) has no level to go to: 0; C1 (height 3) needs a
            // parent of level 1: the 500 roots; C2 (height 2) a parent of level 1 or 2: 500 + 500 = 1'000; the leaf C3 (height 1) a parent of level 1, 2 or 3: 1'500 (no candidate is a descendant)
            int Count(string code) => ((System.Collections.IEnumerable)item.GetValue(all, new object[] { code })!).Cast<object>().Count();
            Must(Count("C0000") == 0 && Count("C0001") == 500 && Count("C0002") == 1000 && Count("C0003") == 1500, "counts: " + Count("C0000") + " " + Count("C0001") + " " + Count("C0002") + " " + Count("C0003"));
            // the answer of every sensor is the same as the one of the single function (sampled: 60 sensors)
            foreach (int i in Enumerable.Range(0, 60).Select(k => k * 33))
            {
                var one = ((System.Collections.IEnumerable)Call(col, "PadriPossibili", list, items[i])!).Cast<object>().Select(s => (string)Prop(s, "Codice")!).ToList();
                var many = ((System.Collections.IEnumerable)item.GetValue(all, new object[] { (string)Prop(items[i], "Codice")! })!).Cast<object>().Select(s => (string)Prop(s, "Codice")!).ToList();
                Must(one.SequenceEqual(many), "sensor " + i + ": the same candidates");
            }
            // the pure pass of the library: levels and heights of the chains
            var map = new Dictionary<string, string?> { ["A"] = null, ["B"] = "A", ["C"] = "B", ["D"] = "C", ["Z"] = null, ["X"] = "missing", ["Y"] = "Y2", ["Y2"] = "Y" };
            var lv = new Albero.Livelli(map);
            Must(lv.Livello("A") == 1 && lv.Livello("D") == 4 && lv.Altezza("A") == 4 && lv.Altezza("D") == 1 && lv.Altezza("B") == 3 && lv.Livello("X") == 0 && lv.Livello("Y") == 0 && lv.Livello("Y2") == 0 && lv.Livello("Z") == 1, "levels and heights");
            Must(map.Keys.All(k => map.Keys.All(c => lv.PuoEsserePadre(k, c) == Albero.PuoEsserePadre(map, k, c))), "same answers as the single function, for every pair");
        });

        check("CONTRACT v0.4.41 (23.10 punto 7) la tessera ingrandita: un archivio troppo grande per un'analisi dà la frase semplice, mai un errore; ogni altro errore non è nascosto", () =>
        {
            var col = T(root, "SwissFm.Collector.Presentazione.Collegare");
            var tooMany = T(root, "SwissFm.Collector.ArchivioDati.TroppeLettureException");
            Func<object?> big = () => throw (Exception)Activator.CreateInstance(tooMany, 2000001L, 2000000L)!;
            var r = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Call(col, "ConGuardia", "kWh", "2026-12-04", big)))!;
            Must(!(bool)r["giorno"]!["calcolabile"]! && ((string)r["giorno"]!["motivo"]!).Contains("troppe letture") && ((string)r["giorno"]!["motivo"]!).Contains("2’000’000") && (string)r["giorno"]!["periodo"]! == "2026-12-04"
                && (string)r["unita"]! == "kWh" && (string)r["etichetta"]! == "dati certi", "the plain sentence: " + r.ToJsonString());
            Func<object?> other = () => throw new InvalidOperationException("another error");
            Exception? thrown = null;
            try { Call(col, "ConGuardia", "kWh", "2026-12-04", other); } catch (TargetInvocationException ex) { thrown = ex.InnerException; }
            Must(thrown is InvalidOperationException, "another error is not hidden");
            Must(Call(col, "ConGuardia", "kWh", "x", (Func<object?>)(() => null)) is null, "nothing to say stays nothing");
            // the route calls it through RestoPerTessera, the only call of the enlarged tile; the body of that function holds the guard
            string graphs = Src(root, "Presentazione", "RotteGrafici.cs"), links = Src(root, "Presentazione", "Collegare.cs");
            int a = links.IndexOf("public static object? RestoPerTessera", StringComparison.Ordinal), z = links.IndexOf("public static object? ConGuardia", StringComparison.Ordinal);
            Must(graphs.Contains("Collegare.RestoPerTessera(") && links.Substring(a, z - a).Contains("ConGuardia(") && links.Substring(z).Contains("catch(TroppeLettureException)"), "the call of the tile goes through the guard");
        });

        check("CONTRACT v0.4.41 (23.10 punto 8) la tolleranza del confine del contatore nel giorno in corso usa i secondi davvero confrontati, non quelli del giorno intero", () =>
        {
            // now = 13:00 UTC: 14 hours = 50'400 s compared. T = 3'600 both. Power 10 kW (readings every hour) and counter +10.0 an hour: 140.0 and 140.0.
            // tolerance: 2 + 4 × 3'600 / 86'400 × 100 (16.6667) + 4 × 3'600 / 50'400 × 100 (28.5714) = 47.2381 → 47.3 %  (with the seconds of the whole day it would be 2 + 16.6667 + 16.6667 = 35.3333 → 35.4 %)
            var now13 = U(2026, 12, 2, 13);
            var power = Serie(Da, now13, 3600, 10000, 0);
            var meter = Tot(Serie(Da, now13, 3600, 5000000, 10000), Giorno, now13);
            var c = Coerenza.Calcola(power, false, 3600, meter, 3600, Giorno, now13).Periodi[0];
            Must(c.TempoPeriodoSecondi == 50400 && c.PotenzaMilli == 140000 && c.ContatoreMilli == 140000 && c.DifferenzaMilli == 0 && c.TolleranzaPct == 47.3m && c.Esito == EsitoCoerenza.Coerenti, "partial day: tolerance 47.3 %: " + c);
            // a whole day: unchanged (35.3 %)
            var whole = Coerenza.Calcola(Serie(Da, A, 3600, 10000, 0), false, 3600, Tot(Serie(Da, A, 3600, 5000000, 10000), Giorno, Adesso), 3600, Giorno, Adesso).Periodi[0];
            Must(whole.TolleranzaPct == 35.4m, "a whole day, unchanged: 2 + 16.6667 + 16.6667 = 35.3333 → 35.4 %: " + whole.TolleranzaPct);
        });

        check("CONTRACT v0.4.41 (23.10 punto 9) i giorni di 23 e di 25 ore: bilancio e coerenza con i numeri a mano (29.03.2026 e 25.10.2026)", () =>
        {
            // the instants of the two days are those of the Swiss zone (guard against a typo)
            var d23 = new PeriodoCalendario("2026-03-29", U(2026, 3, 28, 23), U(2026, 3, 29, 22));
            var d25 = new PeriodoCalendario("2026-10-25", U(2026, 10, 24, 22), U(2026, 10, 25, 23));
            Must(TimeZoneInfo.ConvertTimeFromUtc(d23.DaUtc, Zurigo).ToString("yyyy-MM-dd HH:mm", Inv) == "2026-03-29 00:00" && TimeZoneInfo.ConvertTimeFromUtc(d23.AUtc, Zurigo).ToString("yyyy-MM-dd HH:mm", Inv) == "2026-03-30 00:00"
                && TimeZoneInfo.ConvertTimeFromUtc(d25.DaUtc, Zurigo).ToString("yyyy-MM-dd HH:mm", Inv) == "2026-10-25 00:00" && TimeZoneInfo.ConvertTimeFromUtc(d25.AUtc, Zurigo).ToString("yyyy-MM-dd HH:mm", Inv) == "2026-10-26 00:00"
                && d23.Secondi == 23 * 3600 && d25.Secondi == 25 * 3600, "23 and 25 hours");
            var now = U(2026, 12, 10);
            foreach (var (p, hours) in new[] { (d23, 23), (d25, 25) })
            {
                var day = new[] { p };
                // balance (T = 3'600 s, one reading an hour): main +10.0, sub-counters +4.0, +3.0, +2.5 an hour; the day has «hours» increments
                // 23 hours: 230.0; 92.0 + 69.0 + 57.5 = 218.5; rest 11.5 = 5.0 %.  25 hours: 250.0; 100.0 + 75.0 + 62.5 = 237.5; rest 12.5 = 5.0 %
                var main = Tot(Serie(p.DaUtc, p.AUtc, 3600, 1000000, 10000), day, now);
                var kids = new List<(string, RisultatoTotali)> { ("S1", Tot(Serie(p.DaUtc, p.AUtc, 3600, 0, 4000), day, now)), ("S2", Tot(Serie(p.DaUtc, p.AUtc, 3600, 500000, 3000), day, now)), ("S3", Tot(Serie(p.DaUtc, p.AUtc, 3600, 70000, 2500), day, now)) };
                var b = Bilancio.Calcola("G", main, kids).Periodi[0];
                long m = hours * 10000L, s = hours * 9500L, rest = m - s;   // 10.0 − (4.0 + 3.0 + 2.5) = 0.5 an hour
                Must(b.Calcolabile && b.Principale.TotaleMilli == m && b.SommaFigliMilli == s && b.RestoMilli == rest && b.QuotaPct == 5.0m && b.Principale.CoperturaPct == 100.0m, hours + " h balance: main " + m + ", sum " + s + ", rest " + rest + ": " + b);
                Must(hours == 23 ? b.RestoMilli == 11500 && b.TolleranzaMilli == 500 + 230000 * 2 / 100 : b.RestoMilli == 12500 && b.TolleranzaMilli == 500 + 250000 * 2 / 100, "the numbers of the design: 11.5 / 12.5 kWh, tolerance 0.5 + 2 %");
                // coherence (T = 300 s, readings every 5 minutes): counter +6.0 an hour (+0.500 kWh every five minutes); power 7.2 kW all day
                // 23 hours: counter 138.000, power 7.2 × 23 = 165.600, difference +27.600 = +20.0 %; seconds 82'800: tolerance 2 + 1.3889 + 1.4493 = 4.8382 → 4.9 %; 0.2 + 4.9 % × 138.000 = 0.2 + 6.762 = 6.962 → «da controllare»
                // 25 hours: counter 150.000, power 180.000, +30.000 = +20.0 %; seconds 90'000: 2 + 1.3889 + 1.3333 = 4.7222 → 4.8 %; 0.2 + 7.200 = 7.400 → «da controllare»
                var counter = Tot(Serie(p.DaUtc, p.AUtc, 300, 5000000, 500), day, now, 300);
                var power = Serie(p.DaUtc, p.AUtc, 300, 7200, 0);
                var c = Coerenza.Calcola(power, false, 300, counter, 300, day, now).Periodi[0];
                long mc = hours * 6000L, mp = hours * 7200L;
                Must(c.ContatoreMilli == mc && c.PotenzaMilli == mp && c.DifferenzaMilli == mp - mc && c.DifferenzaPct == 20.0m && c.CoperturaPotenzaPct == 100.0m, hours + " h coherence: counter " + mc + ", power " + mp + ": " + c);
                Must(c.TolleranzaPct == (hours == 23 ? 4.9m : 4.8m) && c.TolleranzaMilli == (hours == 23 ? 6962 : 7400) && c.Esito == EsitoCoerenza.DaControllare, hours + " h tolerance and verdict: " + c);
                // the same power as the counter (6.0 kW): zero difference, «coerenti»
                var same = Coerenza.Calcola(Serie(p.DaUtc, p.AUtc, 300, 6000, 0), false, 300, counter, 300, day, now).Periodi[0];
                Must(same.DifferenzaMilli == 0 && same.Esito == EsitoCoerenza.Coerenti, hours + " h: 6.0 kW against +6.0 an hour is coherent");
            }
        });

        check("CONTRACT v0.4.41 (23.10 punto 11) la pagina: le energie con tre decimali sotto 10 e uno da 10 in su (stesso testo in albero, bilancio, coerenza e tessera); il nome del principale una volta sola; il CSV a precisione piena", () =>
        {
            string common = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "pagina.js")), js = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "collegare.js"));
            Must(common.Contains("function valueFine(v, unit)") && common.Contains("Math.abs(n) < 10 ? 3 : 1, true") && common.Contains("valueFine: valueFine"), "the common function: three decimals below 10, one from 10 up, always written");
            Must(js.Contains("var fine = C.valueFine;") && !js.Contains("C.value(") && js.Contains("fine(v.totale_parziale, unita)") && js.Contains("fine(g.resto, b.unita)"), "tree, balance, coherence and tile all use it");
            Must(!js.Contains("uno.appendChild(el('h4', null, radice.nome));"), "the name of the main counter is not written twice");
            // the CSV keeps the full number: the rows of the report use «D» (thousandths), never the screen format
            string col = Src(root, "Presentazione", "Collegare.cs");
            Must(col.Contains("private static string D(long milli)=>Archivio.Decimale(milli);") && !col.Contains("valueFine"), "the report is in full precision");
        });
    }
}
