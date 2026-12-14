using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.41 · Section 23 of docs/designs/analisi-telemetria.md: the tree of the counters («albero v1»), the balance («bilancio v1»), power against counter («coerenza v1»),
/// the zones, the invented sensors as a small circuit («sensori finti v2», v0.4.41 «sensori finti v3»). The worked examples are those of section 23.8: every expected number is worked out BY HAND in
/// the comment next to it, never taken from the code. Fixed instants only (never the clock).
/// The real program is tried by tools/test_collegare_v0441.py, the page in a browser by tools/browser_collegare_v0441.mjs.
/// </summary>
static class V0441Checks1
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
    private static string Page(string root, string name) => File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", name));
    private static string Src(string root, params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "src", "SwissFm.Collector" }.Concat(parts).ToArray()));
    private static (List<string> Errors, object? Config) Parse(string root, string text)
    {
        var r = Call(T(root, "SwissFm.Collector.LettoreConfigurazione"), "Analizza", text, null, null)!;
        return ((List<string>)Item(r, 2)!, Item(r, 1));
    }
    /// <summary>A configuration with the sensors written as «codice|unita|tipo|other fields of the JSON object».</summary>
    private static string Config(params string[] sensors)
        => "{ \"sensori\": [" + string.Join(",", sensors.Select((s, i) =>
        {
            var p = s.Split('|');
            return "{ \"codice\": \"" + p[0] + "\", \"nome\": \"" + p[0] + "\", \"indirizzo\": \"t/" + i.ToString(Inv) + "\", \"unita\": \"" + p[1] + "\", \"tipo\": \"" + p[2] + "\"" + (p.Length > 3 && p[3].Length > 0 ? ", " + p[3] : "") + " }";
        })) + "] }";

    // the day of the examples: 02.12.2026 in Switzerland = from 23:00 UTC of 01.12 to 23:00 UTC of 02.12 (24 hours)
    private static readonly DateTime Da = U(2026, 12, 1, 23), A = U(2026, 12, 2, 23), Adesso = U(2026, 12, 10);
    private static readonly PeriodoCalendario[] Giorno = { new("2026-12-02", Da, A) };
    /// <summary>«n» valid readings, one an hour from 23:00 UTC of 01.12, each «stepMilli» above the previous one; the readings whose index is in «suspect» are «da verificare».</summary>
    private static List<Lettura> Orarie(long start, long stepMilli, int n = 25, params int[] suspect)
        => Enumerable.Range(0, n).Select(i => new Lettura(Da.AddHours(i), start + stepMilli * i, suspect.Contains(i) ? QualitaLettura.DaVerificare : QualitaLettura.Valida, suspect.Contains(i) ? MotiviEsclusione.OraIncerta : null)).ToList();
    private static RisultatoTotali Tot(List<Lettura> r, bool valid = true, int t = 3600) => Totali.Calcola(r, valid, Giorno, Adesso, t);

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.41 (23.1) albero v1, esempio G: nessun ciclo, al più 4 livelli, mai padre di sé stesso; i candidati validi escludono sé stesso, i discendenti e ciò che supererebbe i livelli", () =>
        {
            Must(Albero.Metodo == "albero v1" && Albero.ProfonditaMassima == 4, "name and levels");
            // A → B → C → D (each the parent of the next): 4 levels, valid
            var chain = new Dictionary<string, string?> { ["A"] = null, ["B"] = "A", ["C"] = "B", ["D"] = "C" };
            Must(chain.Keys.All(k => Albero.Controlla(chain, k) == ErroreAlbero.Nessuno) && Albero.Livello(chain, "A") == 1 && Albero.Livello(chain, "D") == 4, "a chain of four is valid");
            // a fifth one, E under D: level 5 → refused
            var five = new Dictionary<string, string?>(chain) { ["E"] = "D" };
            Must(Albero.Controlla(five, "E") == ErroreAlbero.TroppoProfondo && Albero.Controlla(five, "D") == ErroreAlbero.Nessuno, "a fifth level is refused, for the counter that would be there");
            // A with parent C: A → C → B → A, a cycle (every counter of it has the error)
            var cycle = new Dictionary<string, string?> { ["A"] = "C", ["B"] = "A", ["C"] = "B" };
            Must(cycle.Keys.All(k => Albero.Controlla(cycle, k) == ErroreAlbero.Ciclo) && Albero.Livello(cycle, "A") == 0, "a cycle");
            Must(Albero.Controlla(new Dictionary<string, string?> { ["A"] = "A" }, "A") == ErroreAlbero.SeStesso, "its own parent");
            Must(Albero.Controlla(new Dictionary<string, string?> { ["A"] = "X" }, "A") == ErroreAlbero.PadreInesistente, "a parent that does not exist");
            // candidates for B in A → B → C → D plus a lonely Z: A (its parent now) and Z; never B itself, never C or D (descendants).
            // B has two levels below it (C, D: height 3), so its parent must be on level 1: Z (level 1) is fine, a counter on level 2 would not be.
            var more = new Dictionary<string, string?>(chain) { ["Z"] = null, ["Y"] = "Z" };
            Must(Albero.PuoEsserePadre(more, "B", "A") && Albero.PuoEsserePadre(more, "B", "Z") && !Albero.PuoEsserePadre(more, "B", "B") && !Albero.PuoEsserePadre(more, "B", "C") && !Albero.PuoEsserePadre(more, "B", "D"), "candidates of B");
            Must(!Albero.PuoEsserePadre(more, "B", "Y") && Albero.PuoEsserePadre(more, "D", "Y") && Albero.Altezza(more, "B") == 3, "level of the candidate + height of the subtree stays within 4: Y (level 2) + B (height 3) = 5 is refused");
            // display order: depth first, roots with children only
            var order = Albero.Ordina(more, new[] { "Z", "A", "B", "C", "D", "Y" });
            Must(string.Join(" ", order.Select(n => n.Codice + n.Livello.ToString(Inv))) == "Z1 Y2 A1 B2 C3 D4", "order: " + string.Join(" ", order.Select(n => n.Codice + n.Livello.ToString(Inv))));
        });

        check("CONTRACT v0.4.41 (23.1, 23.3, 23.4, 23.7) i campi nuovi di sensori.json sono facoltativi e controllati in un solo posto: padre (contatore, stessa unità, niente cicli, 4 livelli, mai un PROVA-), resto massimo, contatore associato (kWh, una sola potenza), zona", () =>
        {
            // a file of before stays valid, and so does the example of the program
            Must(Parse(root, Config("G|kWh|CUMULATIVE", "P|kW|INSTANT", "C|ppm|INSTANT")).Errors.Count == 0, "a configuration without the new fields");
            Must(Parse(root, (string)T(root, "SwissFm.Collector.LettoreConfigurazione").GetField("Esempio")!.GetValue(null)!).Errors.Count == 0, "the example of the program");
            var ok = Parse(root, Config("G|kWh|CUMULATIVE|\"resto_massimo_percento\": 7.5, \"zona\": \"Centrale termica\"", "S1|kWh|CUMULATIVE|\"padre\": \"G\", \"zona\": \"Piano 2\"", "S2|kWh|CUMULATIVE|\"padre\": \"G\"", "P|kW|INSTANT|\"contatore_associato\": \"G\""));
            Must(ok.Errors.Count == 0, "a tree and a pair: " + string.Join(" | ", ok.Errors));
            var sensors = ((System.Collections.IEnumerable)Prop(ok.Config!, "Sensori")!).Cast<object>().ToList();
            Must((string?)Prop(sensors[1], "Padre") == "G" && (decimal?)Prop(sensors[0], "RestoMassimoPct") == 7.5m && (string?)Prop(sensors[3], "ContatoreAssociato") == "G" && (string)Prop(sensors[1], "Zona")! == "Piano 2" && (string)Prop(sensors[2], "Zona")! == "", "the fields are read");
            void Refused(string what, string field, string words, params string[] cfg)
            {
                var e = Parse(root, Config(cfg)).Errors;
                Must(e.Count >= 1 && e.Any(x => x.StartsWith("Campo «" + field + "»: ") && x.Contains(words)), what + ": " + string.Join(" | ", e));
            }
            Refused("its own parent", "sensori[1].padre", "sé stesso", "G|kWh|CUMULATIVE|\"padre\": \"G\"");
            Refused("a parent that does not exist", "sensori[1].padre", "nessun sensore ha il codice «X»", "G|kWh|CUMULATIVE|\"padre\": \"X\"");
            Refused("a parent that is not a counter", "sensori[2].padre", "non è un contatore che sale", "P|kW|INSTANT", "S|kWh|CUMULATIVE|\"padre\": \"P\"");
            Refused("another unit", "sensori[2].padre", "stessa unità", "W|m3|CUMULATIVE", "S|kWh|CUMULATIVE|\"padre\": \"W\"");
            Refused("a parent on a sensor that is not a counter", "sensori[2].padre", "solo per un contatore che sale", "G|kWh|CUMULATIVE", "P|kW|INSTANT|\"padre\": \"G\"");
            Refused("a cycle", "sensori[1].padre", "un ciclo", "A|kWh|CUMULATIVE|\"padre\": \"C\"", "B|kWh|CUMULATIVE|\"padre\": \"A\"", "C|kWh|CUMULATIVE|\"padre\": \"B\"");
            Refused("a fifth level", "sensori[5].padre", "al più 4 livelli", "A|kWh|CUMULATIVE", "B|kWh|CUMULATIVE|\"padre\": \"A\"", "C|kWh|CUMULATIVE|\"padre\": \"B\"", "D|kWh|CUMULATIVE|\"padre\": \"C\"", "E|kWh|CUMULATIVE|\"padre\": \"D\"");
            Refused("real and invented never mix", "sensori[1].padre", "non entrano mai nell'albero dei sensori veri", "S|kWh|CUMULATIVE|\"padre\": \"PROVA-ENERGIA\"");
            Refused("real power, invented counter", "sensori[1].contatore_associato", "non si collegano mai ai sensori veri", "P|kW|INSTANT|\"contatore_associato\": \"PROVA-ENERGIA\"");
            Refused("the rest limit on a sensor that is not a counter", "sensori[1].resto_massimo_percento", "solo per un contatore che sale", "P|kW|INSTANT|\"resto_massimo_percento\": 5");
            Refused("the rest limit out of range", "sensori[1].resto_massimo_percento", "maggiore di 0 e al più 100", "G|kWh|CUMULATIVE|\"resto_massimo_percento\": 0");
            Refused("the rest limit with two decimals", "sensori[1].resto_massimo_percento", "un decimale", "G|kWh|CUMULATIVE|\"resto_massimo_percento\": 5.25");
            Refused("an associated counter on a sensor that is not a power", "sensori[2].contatore_associato", "solo per una potenza", "G|kWh|CUMULATIVE", "C|ppm|INSTANT|\"contatore_associato\": \"G\"");
            Refused("an associated counter that is not in kWh", "sensori[2].contatore_associato", "non è un contatore di energia", "W|m3|CUMULATIVE", "P|kW|INSTANT|\"contatore_associato\": \"W\"");
            Refused("two powers on one counter", "sensori[3].contatore_associato", "una sola potenza", "G|kWh|CUMULATIVE", "P1|kW|INSTANT|\"contatore_associato\": \"G\"", "P2|W|INSTANT|\"contatore_associato\": \"G\"");
            Refused("a zone that is too long", "sensori[1].zona", "troppo lungo", "C|ppm|INSTANT|\"zona\": \"" + new string('z', 81) + "\"");
            Refused("a zone with a control character", "sensori[1].zona", "caratteri di controllo", "C|ppm|INSTANT|\"zona\": \"Piano\\u0007 2\"");
            Must(Parse(root, Config("C|ppm|INSTANT|\"zona\": \"" + new string('z', 80) + "\"")).Errors.Count == 0, "eighty characters are fine");
        });

        check("CONTRACT v0.4.41 (23.2) bilancio v1, esempio A: principale 240.0, sottocontatori 96.0 + 72.0 + 60.0, resto 12.0 kWh = 5.0 % del principale; «resto alto» solo oltre il limite indicato (uguale è dentro)", () =>
        {
            // main +10.0 kWh an hour for 24 hours = 240.0; sub-counters +4.0, +3.0, +2.5 an hour = 96.0, 72.0, 60.0; sum 228.0; rest 240.0 − 228.0 = 12.0; 12.0 / 240.0 = 5.0 %
            var main = Tot(Orarie(1000000, 10000));
            var kids = new List<(string, RisultatoTotali)> { ("S1", Tot(Orarie(0, 4000))), ("S2", Tot(Orarie(500000, 3000))), ("S3", Tot(Orarie(70000, 2500))) };
            var b = Bilancio.Calcola("G", main, kids).Periodi[0];
            Must(Bilancio.Metodo == "bilancio v1" && b.Calcolabile && b.Principale.TotaleMilli == 240000 && string.Join(",", b.Figli.Select(v => v.TotaleMilli)) == "96000,72000,60000" && b.SommaFigliMilli == 228000, "the entries: " + b);
            Must(b.RestoMilli == 12000 && b.QuotaPct == 5.0m && !b.SuperanoIlPrincipale && !b.EntroTolleranza && !b.RestoAlto && b.Cause.Count == 0 && b.CoperturaMinimaPct == 100.0m && !b.CoperturaIncompleta, "rest 12.0 kWh, 5.0 %: " + b);
            // tolerance of a negative rest for 240.0 kWh: 0.5 + 2 % × 240.0 = 0.5 + 4.8 = 5.3 kWh
            Must(b.TolleranzaMilli == 5300 && Bilancio.TolleranzaAssolutaMilli == 500 && Bilancio.TolleranzaPercento == 2, "tolerance 5.3: " + b.TolleranzaMilli);
            // limit 4 %: 5.0 > 4 → «resto alto»; limit 5 %: equal is inside → no finding; no limit: only the number
            Must(Bilancio.Calcola("G", main, kids, 4m).Periodi[0].RestoAlto && !Bilancio.Calcola("G", main, kids, 5m).Periodi[0].RestoAlto && Bilancio.Calcola("G", main, kids, 4.9m).Periodi[0].RestoAlto, "«resto alto» above the limit only");
        });

        check("CONTRACT v0.4.41 (23.2) bilancio v1, esempio B: un sottocontatore non calcolabile rende il bilancio «non calcolabile» e ne è la causa dichiarata; il resto non si calcola da dati parziali e il totale mancante non vale zero", () =>
        {
            // the second sub-counter has 12 readings (23:00 … 10:00): 11 increments = 11 hours of 24 = 45.8 % → not computable, partial 11 × 3.0 = 33.0
            var main = Tot(Orarie(1000000, 10000));
            var s2 = Tot(Orarie(500000, 3000, 12));
            Must(!s2.Periodi[0].Calcolabile && s2.Periodi[0].Parziale && s2.Periodi[0].TrovatoMilli == 33000 && s2.Periodi[0].CoperturaPct == 45.8m, "the sub-counter alone: " + s2.Periodi[0]);
            var b = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S1", Tot(Orarie(0, 4000))), ("S2", s2), ("S3", Tot(Orarie(70000, 2500))) }).Periodi[0];
            Must(!b.Calcolabile && b.Cause.SequenceEqual(new[] { "S2" }) && b.Motivo!.Contains("«S2»") && b.Motivo.Contains("non si calcola da dati parziali"), "not computable, cause S2: " + b.Motivo);
            // never 240 − 96 − 60 = 84 (missing treated as zero), never 240 − 96 − 33 − 60 = 51 (partial used)
            Must(b.RestoMilli is null && b.QuotaPct is null && b.SommaFigliMilli is null && b.TolleranzaMilli is null && !b.SuperanoIlPrincipale && !b.RestoAlto, "no rest at all: " + b);
            Must(b.Principale.TotaleMilli == 240000 && b.Figli[0].TotaleMilli == 96000 && b.Figli[1].TotaleMilli is null && b.Figli[1].Parziale && b.Figli[2].TotaleMilli == 60000, "the totals that exist stay written next to it");
            // the main counter not computable: the cause is the main counter; two causes are both named
            var none = Tot(Orarie(1000000, 10000, 5));
            var b2 = Bilancio.Calcola("G", none, new List<(string, RisultatoTotali)> { ("S1", Tot(Orarie(0, 4000))), ("S2", s2) }).Periodi[0];
            Must(!b2.Calcolabile && b2.Cause.SequenceEqual(new[] { "G", "S2" }) && b2.Motivo!.Contains("«G», «S2»"), "two causes: " + b2.Motivo);
        });

        check("CONTRACT v0.4.41 (23.2) bilancio v1, esempio C: resto negativo oltre la tolleranza (0.5 + 2 % del principale) = «i sottocontatori superano il principale», mai portato a zero; dentro la tolleranza resta negativo con una nota", () =>
        {
            var main = Tot(Orarie(1000000, 10000));
            // sub-counters +6.0 and +4.3 an hour: 144.0 + 103.2 = 247.2; rest 240.0 − 247.2 = −7.2 kWh = −3.0 %; tolerance 5.3: 7.2 > 5.3 → finding
            var over = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S1", Tot(Orarie(0, 6000))), ("S2", Tot(Orarie(0, 4300))) }).Periodi[0];
            Must(over.Calcolabile && over.RestoMilli == -7200 && over.QuotaPct == -3.0m && over.TolleranzaMilli == 5300 && over.SuperanoIlPrincipale && !over.EntroTolleranza, "−7.2 kWh, finding: " + over);
            // +6.0 and +4.1: 144.0 + 98.4 = 242.4; rest −2.4 kWh = −1.0 %: inside 5.3 → negative, a note, no finding
            var inside = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S1", Tot(Orarie(0, 6000))), ("S2", Tot(Orarie(0, 4100))) }).Periodi[0];
            Must(inside.RestoMilli == -2400 && inside.QuotaPct == -1.0m && !inside.SuperanoIlPrincipale && inside.EntroTolleranza, "−2.4 kWh, inside: " + inside);
            // exactly at the tolerance is inside: main 240.0, one sub-counter 245.3 → rest −5.3
            var edge = Bilancio.Calcola("G", main, new List<(string, RisultatoTotali)> { ("S1", Tot(new List<Lettura> { new(Da, 0, QualitaLettura.Valida), new(Da.AddHours(1), 245300, QualitaLettura.Valida) }.Concat(Enumerable.Range(2, 23).Select(i => new Lettura(Da.AddHours(i), 245300, QualitaLettura.Valida))).ToList())) }).Periodi[0];
            Must(edge.RestoMilli == -5300 && !edge.SuperanoIlPrincipale && edge.EntroTolleranza, "−5.3 is inside: " + edge);
            // a main counter that consumed nothing: the share is not computed, the rest stays written; the tolerance is the absolute part alone
            var zero = Bilancio.Calcola("G", Tot(Orarie(1000000, 0)), new List<(string, RisultatoTotali)> { ("S1", Tot(Orarie(0, 100))) }).Periodi[0];
            Must(zero.RestoMilli == -2400 && zero.QuotaPct is null && zero.TolleranzaMilli == 500 && zero.SuperanoIlPrincipale, "main 0.0, sub 2.4: " + zero);
        });

        check("CONTRACT v0.4.41 (23.2) bilancio v1, esempio D: ciascun contatore con la sua regola; la copertura più bassa è scritta nella riga; il gemello «tutte le letture» sta nel raffronto con l'effetto delle escluse", () =>
        {
            // as A, but the last three readings of the first sub-counter (21:00, 22:00, 23:00: indexes 22, 23, 24) are «da verificare»
            var main = Orarie(1000000, 10000); var s1 = Orarie(0, 4000, 25, 22, 23, 24); var s2 = Orarie(500000, 3000); var s3 = Orarie(70000, 2500);
            List<(string, RisultatoTotali)> Kids(bool valid) => new() { ("S1", Tot(s1, valid)), ("S2", Tot(s2, valid)), ("S3", Tot(s3, valid)) };
            // valid only: S1 has 21 increments = 84.0 kWh, coverage 21/24 = 87.5 % (computable); rest 240.0 − (84.0 + 72.0 + 60.0) = 24.0 kWh = 10.0 %
            var v = Bilancio.Calcola("G", Tot(main), Kids(true)).Periodi[0];
            Must(v.Calcolabile && v.Figli[0].TotaleMilli == 84000 && v.Figli[0].CoperturaPct == 87.5m && v.RestoMilli == 24000 && v.QuotaPct == 10.0m, "valid only: " + v);
            Must(v.CoperturaMinimaPct == 87.5m && v.CoperturaMinimaDi == "S1" && v.CoperturaIncompleta, "the lowest coverage and whose it is, below 95 %: " + v);
            // all the readings: rest 12.0 kWh; effect of the excluded ones: 12.0 − 24.0 = −12.0 kWh
            var t = Bilancio.Calcola("G", Tot(main, false), Kids(false)).Periodi[0];
            Must(t.RestoMilli == 12000 && !t.CoperturaIncompleta && Raffronto.EffettoMilli(v.RestoMilli, t.RestoMilli) == -12000, "all the readings and the effect: " + t);
            // the two calculations are never mixed
            bool thrown = false;
            try { Bilancio.Calcola("G", Tot(main), Kids(false)); } catch (ArgumentException) { thrown = true; }
            Must(thrown, "valid totals of the main counter with «all the readings» of the sub-counters are refused");
        });

        check("CONTRACT v0.4.41 (23.3) coerenza v1, esempio F: potenza tenuta ferma fra due letture, 34.300 kWh contro 34.500 del contatore: −0.200 kWh (−0.6 %), tolleranza 4.8 % + 0.2 kWh = 1.856: «coerenti»; con il contatore al 110 % «da controllare»; sotto il 50 % «non calcolabile»", () =>
        {
            Must(Coerenza.Metodo == "coerenza v1" && Coerenza.StrumentiPct == 2 && Coerenza.FattoreForma == 4 && Coerenza.SogliaAssolutaMilli == 200, "the named constants");
            // T = 300 s for both; readings at every multiple of 5 minutes from 23:00 to 23:00 (289 readings).
            // True load: 1.2 kW all day (28.8 kWh) plus 6 kW from 09:27 to 10:24 UTC (57 minutes = 5.7 kWh): 34.500 kWh, which is what the counter shows.
            // Counter at the 5-minute marks: +0.100 every 5 minutes; plus 0.300 at 09:30 (3 minutes of 6 kW), +0.500 at each mark from 09:35 to 10:20 (10 marks), +0.400 at 10:25 (4 minutes).
            // Power read: 7.2 kW at the marks from 09:30 to 10:20, 1.2 kW at every other mark.
            var t0930 = U(2026, 12, 2, 9, 30); var t1020 = U(2026, 12, 2, 10, 20); var t1025 = U(2026, 12, 2, 10, 25);
            var power = new List<Lettura>(); var meter = new List<Lettura>(); long index = 5000000;
            for (int i = 0; i <= 288; i++)
            {
                var t = Da.AddMinutes(5 * i);
                if (i > 0) index += 100 + (t == t0930 ? 300 : t > t0930 && t <= t1020 ? 500 : t == t1025 ? 400 : 0);
                meter.Add(new Lettura(t, index, QualitaLettura.Valida));
                power.Add(new Lettura(t, t >= t0930 && t <= t1020 ? 7200 : 1200, QualitaLettura.Valida));
            }
            var totals = Totali.Calcola(meter, true, Giorno, Adesso, 300);
            Must(totals.Periodi[0].TotaleMilli == 34500 && totals.Periodi[0].CoperturaPct == 100.0m, "the counter: 34.500 kWh");
            var c = Coerenza.Calcola(power, false, 300, totals, 300, Giorno, Adesso).Periodi[0];
            // held between the readings, the extra 6 kW last from 09:30 to 10:25 = 55 minutes = 5.5 kWh: 28.8 + 5.5 = 34.300 kWh
            // (whole numbers: 1'200 × 86'400 + 6'000 × 3'300 = 123'480'000 milli-kW·s; ÷ 3'600 = 34'300 thousandths of kWh)
            Must(c.PotenzaMilli == 34300 && c.TempoIntegratoSecondi == 86400 && c.CoperturaPotenzaPct == 100.0m && c.Buchi == 0 && c.Tratti == 1, "energy from the power 34.300 kWh, coverage 100.0 %: " + c);
            // difference 34.300 − 34.500 = −0.200 kWh = −0.58 % → −0.6 % (the rise seen 3 minutes late: −0.3; the fall seen 1 minute late: +0.1)
            Must(c.ContatoreMilli == 34500 && c.DifferenzaMilli == -200 && c.DifferenzaPct == -0.6m, "difference −0.200 kWh, −0.6 %: " + c);
            // tolerance: 2 + 4 × 300 / 86'400 × 100 (1.3889) + 4 × 300 / 86'400 × 100 (1.3889) + 0 = 4.7778 → rounded up 4.8 %; 0.2 + 4.8 % × 34.500 (1.656) = 1.856 kWh
            Must(c.TolleranzaPct == 4.8m && c.TolleranzaMilli == 1856 && c.Esito == EsitoCoerenza.Coerenti && Coerenza.Parola(c.Esito) == "coerenti", "tolerance 4.8 %, 1.856 kWh, «coerenti»: " + c);
            // the same power against a counter that shows 10 % more: 37.950 kWh; difference −3.650 kWh = −9.62 % → −9.6 %; tolerance 0.2 + 4.8 % × 37.950 (1.8216 → 1.821) = 2.021: «da controllare»
            var more = meter.Select((r, i) => new Lettura(r.Utc, 5000000 + (r.Milli - 5000000) * 11 / 10, QualitaLettura.Valida)).ToList();
            var tm = Totali.Calcola(more, true, Giorno, Adesso, 300);
            var d = Coerenza.Calcola(power, false, 300, tm, 300, Giorno, Adesso).Periodi[0];
            Must(tm.Periodi[0].TotaleMilli == 37950 && d.DifferenzaMilli == -3650 && d.DifferenzaPct == -9.6m && d.TolleranzaMilli == 2021 && d.Esito == EsitoCoerenza.DaControllare && Coerenza.Parola(d.Esito) == "da controllare", "«da controllare»: " + d);
            // the power only for the first 11 hours (133 readings, 132 stretches of 5 minutes = 39'600 s of 86'400 = 45.8 %): «non calcolabile», what was found is partial
            // (11 h × 1.2 kW = 13.2 kWh, plus the extra 6 kW held from 09:30 to 10:00 = 3.0 kWh: 16.2 kWh)
            var n = Coerenza.Calcola(power.Take(133).ToList(), false, 300, totals, 300, Giorno, Adesso).Periodi[0];
            Must(n.Esito == EsitoCoerenza.NonCalcolabile && n.PotenzaMilli is null && n.PotenzaTrovataMilli == 16200 && n.CoperturaPotenzaPct == 45.8m && n.DifferenzaMilli is null && n.TolleranzaMilli is null && n.Motivo!.Contains("potenza") && n.ContatoreMilli == 34500, "«non calcolabile»: " + n);
            // the counter not computable (5 readings only): «non calcolabile», and the sentence names the counter
            var few = Totali.Calcola(meter.Take(5).ToList(), true, Giorno, Adesso, 300);
            var n2 = Coerenza.Calcola(power, false, 300, few, 300, Giorno, Adesso).Periodi[0];
            Must(n2.Esito == EsitoCoerenza.NonCalcolabile && n2.Motivo!.StartsWith("Il contatore non è calcolabile") && n2.PotenzaMilli == 34300 && n2.ContatoreMilli is null, "the counter is the cause: " + n2);
            // nothing changes any reading: the inputs are as they were
            Must(power.All(r => r.Qualita == QualitaLettura.Valida) && power.Count == 289, "the readings are not touched");
        });

        check("CONTRACT v0.4.41 (23.3) coerenza v1: un buco non si attraversa e non è coperto; solo le letture valide; in W l'energia è mille volte più piccola; la tolleranza segue gli intervalli, il periodo e la copertura", () =>
        {
            // 2.0 kW, T = 300 s, readings every 5 minutes, but none between 06:00 and 08:00 UTC (the readings at 06:00 and at 08:00 are there): 2 hours of hole.
            // Integrated: 24 h − 2 h = 22 h → 44.000 kWh; coverage 79'200 / 86'400 = 91.6 % (91.66 truncated); the hole is 1.
            var power = Enumerable.Range(0, 289).Select(i => Da.AddMinutes(5 * i)).Where(t => t <= U(2026, 12, 2, 6) || t >= U(2026, 12, 2, 8)).Select(t => new Lettura(t, 2000, QualitaLettura.Valida)).ToList();
            // a counter that shows 48.000 kWh for the day (hourly readings, T = 3600): +2.0 an hour
            var totals = Tot(Orarie(0, 2000));
            var c = Coerenza.Calcola(power, false, 300, totals, 3600, Giorno, Adesso).Periodi[0];
            Must(c.PotenzaMilli == 44000 && c.TempoIntegratoSecondi == 79200 && c.CoperturaPotenzaPct == 91.6m && c.Buchi == 1 && c.Tratti == 2, "the hole is not bridged: " + c);
            // tolerance: 2 + 4 × 300/86'400 × 100 (1.3889) + 4 × 3'600/86'400 × 100 (16.6667) + (100 − 91.6 = 8.4) = 28.4556 → 28.5 %; 0.2 + 28.5 % × 48.000 = 13.880 kWh; difference −4.000: «coerenti» (a loose verdict, and the row says how loose)
            Must(c.TolleranzaPct == 28.5m && c.TolleranzaMilli == 13880 && c.DifferenzaMilli == -4000 && c.DifferenzaPct == -8.3m && c.Esito == EsitoCoerenza.Coerenti, "tolerance with a hole and a counter read hourly: " + c);
            // a «da verificare» reading of 900 kW in the middle of a stretch is not used: same result
            var dirty = power.Select(r => r.Utc == U(2026, 12, 2, 12) ? new Lettura(r.Utc, 900000, QualitaLettura.DaVerificare, MotiviEsclusione.OraIncerta) : r).ToList();
            Must(Coerenza.Calcola(dirty, false, 300, totals, 3600, Giorno, Adesso).Periodi[0].PotenzaMilli == 44000, "an excluded reading is never integrated (10 minutes between its neighbours: not a hole)");
            // the same numbers in W: 2'000 W … the series above read as W is 2 W: 0.044 kWh
            Must(Coerenza.Calcola(power, true, 300, totals, 3600, Giorno, Adesso).Periodi[0].PotenzaTrovataMilli == 44, "in W: a thousand times smaller");
            // the tolerance by hand: T = 60 s both, a day, full coverage: 2 + 0.2778 + 0.2778 = 2.5556 → 2.6 %; T = 300: 4.8 %;
            // counter read hourly, a day: 2 + 1.3889 + 16.6667 = 20.0556 → 20.1 %; the same on December (31 days = 2'678'400 s): 2 + 1.3889 + 0.5376 = 3.9265 → 4.0 %
            Must(Coerenza.TolleranzaPct(60, 60, 86400, 100m) == 2.6m && Coerenza.TolleranzaPct(300, 300, 86400, 100m) == 4.8m && Coerenza.TolleranzaPct(300, 3600, 86400, 100m) == 20.1m && Coerenza.TolleranzaPct(300, 3600, 2678400, 100m) == 4.0m, "the examples of the design");
            Must(Coerenza.TolleranzaPct(60, 60, 86400, 98.6m) == 4.0m && Coerenza.TolleranzaMilli(36627, 4.0m) == 1665, "with 1.4 % not covered: 3.9556 → 4.0 %; 0.2 + 4.0 % × 36.627 = 1.665");
            // a period that has not started yet
            var future = Coerenza.Calcola(power, false, 300, Totali.Calcola(Orarie(0, 2000), true, Giorno, U(2026, 12, 1, 12), 3600), 3600, Giorno, U(2026, 12, 1, 12)).Periodi[0];
            Must(future.Esito == EsitoCoerenza.NonCalcolabile && future.TempoPeriodoSecondi == 0, "before the period: " + future);
        });

        check("CONTRACT v0.4.41 (23.4) zone: i tre gruppi del riepilogo vengono da freschezza v1, decisi nel programma; le zone usate sono proposte una volta sola, in ordine", () =>
        {
            Must(Freschezza.Gruppo(StatoFreschezza.Aggiornato) == "aggiornato" && Freschezza.Gruppo(StatoFreschezza.OraNelFuturo) == "aggiornato"
                && Freschezza.Gruppo(StatoFreschezza.InRitardo) == "in_ritardo" && Freschezza.Gruppo(StatoFreschezza.MoltoInRitardo) == "in_ritardo" && Freschezza.Gruppo(StatoFreschezza.SenzaUtilizzabili) == "in_ritardo"
                && Freschezza.Gruppo(StatoFreschezza.Fermo) == "fermo" && Freschezza.Gruppo(StatoFreschezza.Mai) == "fermo", "the three groups");
            var cfg = Parse(root, Config("A|ppm|INSTANT|\"zona\": \"Piano 2\"", "B|C|INSTANT|\"zona\": \"Centrale termica\"", "C|kW|INSTANT|\"zona\": \"Piano 2\"", "D|kW|INSTANT"));
            Must(cfg.Errors.Count == 0, string.Join(" | ", cfg.Errors));
            var zones = ((System.Collections.IEnumerable)Call(T(root, "SwissFm.Collector.Collegamenti"), "Zone", Prop(cfg.Config!, "Sensori"))!).Cast<string>().ToList();
            Must(zones.SequenceEqual(new[] { "Centrale termica", "Piano 2" }), "zones in use: " + string.Join(",", zones));
            string web = Src(root, "Presentazione", "Web.cs"), zone = Page(root, "zone.js"), html = Page(root, "index.html");
            Must(web.Contains("zona=s.Zona") && web.Contains("gruppo=SwissFm.Analisi.Freschezza.Gruppo(fresh.Stato)") && Src(root, "Presentazione", "RotteGrafici.cs").Contains("[\"zona\"]=s.Zona"), "the state and the tiles carry the zone and the group");
            Must(html.Contains("id=\"raggruppa-letture\"") && html.Contains("id=\"raggruppa-grafici\"") && System.Text.RegularExpressions.Regex.Matches(html, "role=\"switch\" id=\"raggruppa-").Count == 2 && html.Contains("Raggruppa per zona</label>"), "one labelled switch in each view");
            Must(zone.Contains("'raccoglitore.raggruppa-per-zona'") && zone.Contains("localStorage") && zone.Contains("'Senza zona'") && zone.Contains("s.freschezza.gruppo") && !zone.Contains("AGGIORNATO"), "remembered in the browser; the page counts the groups of the program, it does not decide them");
        });

        check("CONTRACT v0.4.41 (23.5) sensori finti v3: sette sensori, tre sottocontatori ogni 5 minuti; principale = somma dei tre + 5 %; il clima segna il 12 % in meno dalle 13 alle 16; nei giorni pari la potenza segna il 60 % in più dalle 10 alle 11", () =>
        {
            Must(SensoriFinti.Metodo == "sensori finti v4" && SensoriFinti.MetodoV3 == "sensori finti v3" && SensoriFinti.MetodoV2 == "sensori finti v2" && SensoriFinti.MetodoV1 == "sensori finti v1" && SensoriFinti.PassoSottocontatoriSecondi == 300 && SensoriFinti.CaricoBase == 3.0m && SensoriFinti.CaricoPresenza == 12.0m, "method, load and cadence");
            long seed = SensoriFinti.SemePredefinito;
            // created on 06.12.2026 at 10:00 UTC → the origin is the solar midnight of the day 21 days before (v0.4.42, «sensori finti v4»): 15.11, that is 14.11.2026 23:00 UTC (v3: 05.12)
            var origin = SensoriFinti.Origine(U(2026, 12, 6, 10));
            Must(origin == U(2026, 11, 14, 23), "origin");
            var kinds = new[] { TipoFinto.EnergiaClima, TipoFinto.EnergiaLuci, TipoFinto.EnergiaPrese };
            // at the origin: 5'000, 3'000 and 2'000 kWh; they transmit at the multiples of five minutes only
            Must(string.Join(",", kinds.Select(k => SensoriFinti.Valore(k, seed, origin, origin))) == "5000000,3000000,2000000", "values at the origin");
            Must(kinds.All(k => SensoriFinti.Valore(k, seed, origin, origin.AddMinutes(5)) is not null && SensoriFinti.Valore(k, seed, origin, origin.AddMinutes(4)) is null && SensoriFinti.Valore(k, seed, origin, origin.AddSeconds(305)) is null), "one reading every five minutes");
            // night, 00:00–01:00 solar (presence 0): the main counter rises by 3.0 kWh; the sub-counters by 0.50, 0.30, 0.20 of 3.0 / 1.05 = 2.857143:
            // 1.428571 → 1.429, 0.857143 → 0.857, 0.571429 → 0.571 (thousandths); sum 2.857; the rest of that hour is 3.0 − 2.857 = 0.143 kWh = 4.8 %
            long main0 = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin)!.Value, main1 = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddHours(1))!.Value;
            var night = kinds.Select(k => SensoriFinti.Valore(k, seed, origin, origin.AddHours(1))!.Value - SensoriFinti.Valore(k, seed, origin, origin)!.Value).ToList();
            Must(main1 - main0 == 3000 && string.Join(",", night) == "1429,857,571", "the first hour: " + string.Join(",", night));
            // oddity (e): the window is the solar hours 13, 14, 15 (12:00–14:59 UTC), every day. In hour 14 solar (presence 1.00) the main counter rises by 3.0 + 12.0·f;
            // «clima» rises by 0.88 × 0.50 × (0.4 + 3.2·f) / 1.05, «luci» by 0.30 × … / 1.05 (no oddity): their ratio is 0.88 × 0.50 / 0.30 = 1.4667 instead of 1.6667
            Must(SensoriFinti.ClimaInFinestra(U(2026, 12, 5, 12)) && SensoriFinti.ClimaInFinestra(U(2026, 12, 5, 14, 59, 59)) && !SensoriFinti.ClimaInFinestra(U(2026, 12, 5, 11, 59, 59)) && !SensoriFinti.ClimaInFinestra(U(2026, 12, 5, 15)), "the window of «clima»");
            long D(TipoFinto k, DateTime a, DateTime b) => SensoriFinti.Valore(k, seed, origin, b)!.Value - SensoriFinti.Valore(k, seed, origin, a)!.Value;
            decimal inWindow = (decimal)D(TipoFinto.EnergiaClima, U(2026, 12, 5, 13), U(2026, 12, 5, 14)) / D(TipoFinto.EnergiaLuci, U(2026, 12, 5, 13), U(2026, 12, 5, 14));
            decimal outside = (decimal)D(TipoFinto.EnergiaClima, U(2026, 12, 5, 9), U(2026, 12, 5, 10)) / D(TipoFinto.EnergiaLuci, U(2026, 12, 5, 9), U(2026, 12, 5, 10));
            Must(Math.Abs(inWindow - 1.4667m) < 0.005m && Math.Abs(outside - 1.6667m) < 0.005m, "12 % less in the window: " + inWindow + " / " + outside);
            // oddity (f): solar hour 10 (09:00–09:59 UTC) of an EVEN day of the month: 06.12 yes, 05.12 no
            Must(SensoriFinti.PotenzaInDisaccordo(U(2026, 12, 6, 9)) && SensoriFinti.PotenzaInDisaccordo(U(2026, 12, 6, 9, 59, 55)) && !SensoriFinti.PotenzaInDisaccordo(U(2026, 12, 6, 10)) && !SensoriFinti.PotenzaInDisaccordo(U(2026, 12, 5, 9)), "the hour of disagreement");
            // in that hour (presence 1.00) the power is 1.6 × (3.0 + 12.0·f + 0.2·n): with f from 0.90 to 1.10 between 1.6 × (13.8 − 0.2) = 21.76 and 1.6 × (16.2 + 0.2) = 26.24 kW; the day before, same hour, between 13.6 and 16.4
            long even = SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, U(2026, 12, 6, 9, 30))!.Value, odd = SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, U(2026, 12, 5, 9, 30))!.Value;
            Must(even >= 21760 && even <= 26240 && odd >= 13600 && odd <= 16400, "power in the hour of disagreement: " + even + " / " + odd);
            // the seven sensors of the program: links among invented sensors only, three zones
            var list = ((System.Collections.IEnumerable)Call(T(root, "SwissFm.Collector.Finti.SensoriDiProva"), "Elenco")!).Cast<object>().Select(x => Item(x, 1)!).ToList();
            Must(list.Count == 7 && list.Skip(4).All(s => (string?)Prop(s, "Padre") == "PROVA-ENERGIA") && list.Take(4).All(s => Prop(s, "Padre") is null) && (string?)Prop(list[2], "ContatoreAssociato") == "PROVA-ENERGIA", "tree and pair");
            Must(list.Select(s => (string)Prop(s, "Zona")!).Distinct().Count() == 3 && list.All(s => ((string)Prop(s, "Zona")!).Contains("(fint")), "three zones, each says that it is invented");
            var sensors = Activator.CreateInstance(typeof(List<>).MakeGenericType(T(root, "SwissFm.Collector.Sensore")))!;
            foreach (var s in list) sensors.GetType().GetMethod("Add")!.Invoke(sensors, new[] { s });
            Must(((List<string>)Call(T(root, "SwissFm.Collector.Collegamenti"), "Controlla", sensors)!).Count == 0, "the links of the invented sensors pass the same check as the real ones");
        });

        check("CONTRACT v0.4.41 (23.5, 23.8 E e H) sensori finti v3, un giorno intero: il resto del bilancio segue la formula (5 % voluto + finestra del 12 %); la coerenza dice «coerenti» nel giorno dispari e «da controllare» nel giorno pari", () =>
        {
            long seed = SensoriFinti.SemePredefinito;
            var origin = U(2026, 12, 4, 23);   // the solar midnight of 05.12.2026
            var now = U(2026, 12, 10);
            // every reading of two whole solar days (05.12 odd, 06.12 even; in winter the Swiss day is the solar day), as the generator makes them. The quality is the one the
            // rule of arrival gives: the counter at 03:17 solar is lower than the previous one → «da verificare»; everything else here is valid.
            List<Lettura> Serie(TipoFinto k, int stepSeconds)
            {
                var list = new List<Lettura>();
                for (var t = origin; t <= origin.AddDays(2); t = t.AddSeconds(stepSeconds))
                    if (SensoriFinti.Valore(k, seed, origin, t) is long v)
                        list.Add(new Lettura(t, v, k == TipoFinto.Energia && list.Count > 0 && v < list[^1].Milli ? QualitaLettura.DaVerificare : QualitaLettura.Valida));
                return list;
            }
            var days = new[] { new PeriodoCalendario("2026-12-05", origin, origin.AddDays(1)), new PeriodoCalendario("2026-12-06", origin.AddDays(1), origin.AddDays(2)) };
            var main = Totali.Calcola(Serie(TipoFinto.Energia, 60), true, days, now, 60);
            var kids = new[] { TipoFinto.EnergiaClima, TipoFinto.EnergiaLuci, TipoFinto.EnergiaPrese }.Select(k => (k.ToString(), Totali.Calcola(Serie(k, 300), true, days, now, 300))).ToList();
            var bal = Bilancio.Calcola("PROVA-ENERGIA", main, kids);
            var power = Serie(TipoFinto.Potenza, 5);
            var coe = Coerenza.Calcola(power, false, 60, main, 60, days, now);
            for (int k = 0; k < 2; k++)
            {
                // the factor of the solar day, taken from a constant worked out ONCE with an independent implementation (Python) of the published mixing function (SplitMix64) and the
                // formula 0.90 + trunc4(0.20 × u), with u from seed 4040 and the day number 739'954 (05.12.2026) and 739'955 (06.12.2026): u = 0.372600 and 0.172251 → 0.9745 and 0.9344.
                // Not read from the code: the code is checked against it on the next line.
                decimal f = k == 0 ? 0.9745m : 0.9344m;
                Must(SensoriFinti.Fattore(seed, days[k].DaUtc.AddHours(12)) == f, "the factor of the day " + days[k].Nome);
                // by hand (23.8 E): main of a whole day = 72.0 + 101.4·f, less the 2 minutes around 03:17 that «contatore v1» does not count (3.0 × 2/60 = 0.100);
                // true sum of the sub-counters = (72.0 + 101.4·f) / 1.05; «clima» misses 0.12 × 0.50 × (9.0 + 33.0·f) / 1.05 (hours 13, 14, 15: 3 × 3.0 + 12.0 × 2.75·f)
                decimal day = 72.0m + 101.4m * f, expectedMain = day - 3.0m * 2 / 60, expectedRest = expectedMain - day / 1.05m + 0.06m * (9.0m + 33.0m * f) / 1.05m;
                var p = bal.Periodi[k];
                Must(p.Calcolabile && Math.Abs(p.Principale.TotaleMilli!.Value / 1000m - expectedMain) < 0.005m && p.Principale.Esclusi == 1, "the main counter of " + p.Periodo + ": " + p.Principale + " expected " + expectedMain);
                Must(Math.Abs(p.RestoMilli!.Value / 1000m - expectedRest) < 0.01m && p.QuotaPct >= 5.9m && p.QuotaPct <= 6.3m && !p.SuperanoIlPrincipale, "the rest of " + p.Periodo + ": " + p.RestoMilli + " expected " + expectedRest + ", share " + p.QuotaPct);
                // without the oddity the rest would be 0.05/1.05 of the day less 0.100: about 4.7 %; with it about 6.1 % (f = 1: 10.557 kWh of 173.300)
                Must(expectedRest - (day * 0.05m / 1.05m - 3.0m * 2 / 60) > 2.0m, "the window adds more than two kWh to the rest");
                // coherence (23.8 H): hole of the power 02:00–02:19:59 solar (20 minutes and the 5 seconds to the next reading: 1'205 s not covered → 98.6 %): tolerance 2 + 0.28 + 0.28 + 1.4 → 4.0 %
                var c = coe.Periodi[k];
                Must(c.CoperturaPotenzaPct == 98.6m && c.TolleranzaPct == 4.0m && c.Buchi == 1, "coverage and tolerance of " + c.Periodo + ": " + c);
                // odd day: power − counter ≈ −1.004 (the hole at 3.0 kW) + 0.100 (the two minutes the counter does not count) ± noise: «coerenti»;
                // even day: + 0.6 × (3.0 + 12.0·f) in the hour of disagreement (f = 0.9344: +8.528 kWh): beyond 0.2 + 4.0 % of about 166.6 (6.866): «da controllare»
                bool evenDay = k == 1;
                decimal expectedDiff = -3.0m * 1205 / 3600 + 3.0m * 2 / 60 + (evenDay ? 0.6m * (3.0m + 12.0m * f) : 0m);
                Must(c.Esito == (evenDay ? EsitoCoerenza.DaControllare : EsitoCoerenza.Coerenti) && Math.Abs(c.DifferenzaMilli!.Value / 1000m - expectedDiff) < 0.1m, c.Periodo + ": " + Coerenza.Parola(c.Esito) + ", difference " + c.DifferenzaMilli + " expected about " + expectedDiff);
            }
        });

        check("CONTRACT v0.4.41 (23.6, 23.7) il modulo: i campi dei legami sono scritti, tolti se vuoti e lasciati se non mandati; i candidati sono decisi dal programma; un sensore usato da un altro non si toglie", () =>
        {
            var mod = T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione");
            var tree = (JsonObject)Call(mod, "Albero", Config("G|kWh|CUMULATIVE", "S|kWh|CUMULATIVE|\"padre\": \"G\", \"zona\": \"Piano 2\"", "P|kW|INSTANT|\"contatore_associato\": \"G\"", "W|m3|CUMULATIVE", "X|kWh|CUMULATIVE"))!;
            JsonObject Sensor(string code) => tree["sensori"]!.AsArray().OfType<JsonObject>().First(s => (string)s["codice"]! == code);
            object?[] Args(JsonObject request) => new object?[] { tree, request, false, null };
            JsonObject Req(string code, string unit, string kind) => new() { ["codice"] = code, ["nome"] = code, ["indirizzo"] = "t/x", ["tipo_di_misura"] = "altro", ["unita"] = unit, ["tipo"] = kind };
            var set = Method(mod, "ImpostaSensore", 4);
            // a request that does not carry the fields (an older page, «Registra entrambi») leaves them as they are
            set.Invoke(null, Args(Req("S", "kWh", "CUMULATIVE")));
            Must((string?)Sensor("S")["padre"] == "G" && (string?)Sensor("S")["zona"] == "Piano 2", "not sent: kept");
            // sent: written; sent empty: taken away (never written as null or as an empty text)
            var r = Req("S", "kWh", "CUMULATIVE"); r["padre"] = "X"; r["zona"] = "  Centrale termica  "; r["resto_massimo_percento"] = "7.5";
            set.Invoke(null, Args(r));
            Must((string?)Sensor("S")["padre"] == "X" && (string?)Sensor("S")["zona"] == "Centrale termica" && Sensor("S")["resto_massimo_percento"]!.GetValue<decimal>() == 7.5m, "sent: written");
            r = Req("S", "kWh", "CUMULATIVE"); r["padre"] = ""; r["zona"] = ""; r["resto_massimo_percento"] = "";
            set.Invoke(null, Args(r));
            Must(!Sensor("S").ContainsKey("padre") && !Sensor("S").ContainsKey("zona") && !Sensor("S").ContainsKey("resto_massimo_percento"), "sent empty: taken away");
            // a sensor that another one names is not taken away: the sentence says who uses it
            Exception? refused = null;
            try { Call(mod, "TogliSensore", tree, "G"); } catch (TargetInvocationException ex) { refused = ex.InnerException; }
            Must(refused is not null && refused.Message.Contains("«P»") && refused.Message.Contains("prima togliere quel legame") && tree["sensori"]!.AsArray().Count == 5, "refused: " + refused?.Message);
            Call(mod, "TogliSensore", tree, "X");
            Must(tree["sensori"]!.AsArray().Count == 4, "a sensor nobody names is taken away as before");
            // the view for the page: the candidates of each sensor, decided by the program
            var cfg = Parse(root, Config("G|kWh|CUMULATIVE", "S|kWh|CUMULATIVE|\"padre\": \"G\"", "S2|kWh|CUMULATIVE|\"padre\": \"S\"", "W|m3|CUMULATIVE", "P|kW|INSTANT|\"contatore_associato\": \"G\"", "P2|W|INSTANT"));
            Must(cfg.Errors.Count == 0, string.Join(" | ", cfg.Errors));
            var view = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Call(mod, "Vista", cfg.Config)))!;
            string Codes(JsonNode? list) => string.Join(",", list!.AsArray().Select(x => (string)x!["codice"]!));
            JsonNode Vs(string code) => view["sensori"]!.AsArray().First(s => (string)s!["codice"]! == code)!;
            // G is the root: its candidates are no counter at all (S and S2 are its descendants; W has another unit); S: only G; S2: G and S
            Must(Codes(Vs("G")["padri_possibili"]) == "" && Codes(Vs("S")["padri_possibili"]) == "G" && Codes(Vs("S2")["padri_possibili"]) == "G,S" && Codes(Vs("W")["padri_possibili"]) == "", "candidates: no descendant, same unit");
            // P already has G; P2 may only take a kWh counter no other power names: S and S2
            Must(Codes(Vs("P")["contatori_possibili"]) == "G,S,S2" && Codes(Vs("P2")["contatori_possibili"]) == "S,S2" && (string)Vs("S")["padre"]! == "G" && (string)Vs("P")["contatore_associato"]! == "G", "counters for a power sensor");
            Must(Codes(view["collegamenti"]!["padri_per_unita"]!["kWh"]) == "G,S,S2" && Codes(view["collegamenti"]!["padri_per_unita"]!["m3"]) == "W" && Codes(view["collegamenti"]!["contatori_liberi"]) == "S,S2" && (int)view["collegamenti"]!["livelli_massimi"]! == 4, "for a new sensor");
            string imp = Page(root, "impostazioni.js");
            Must(imp.Contains("'Contatore principale'") && imp.Contains("'Resto massimo atteso (%)'") && imp.Contains("'Contatore dello stesso circuito'") && imp.Contains("campo(prefix, 'zona', 'Zona'") && imp.Contains("el('datalist'"), "the four fields of the form");
            Must(imp.Contains("b.padre = contatore ? v(prefix, 'padre') : '';") && imp.Contains("s.padri_possibili") && imp.Contains("lk.padri_per_unita"), "the choices are the program's; the links of a counter are sent only for a counter");
        });

        check("CONTRACT v0.4.41 (23.6) presentazione: tre rotte di sola lettura in più sotto /api e /pagina; GET /api/letture intatta; nessuna rotta di scrittura nuova; tre file del rapporto solo se ci sono legami, ciascuno con la sua famiglia; la pagina ha le due sezioni e la riga della tessera", () =>
        {
            string routes = Src(root, "Presentazione", "RotteAnalisi.cs"), web = Src(root, "Presentazione", "Web.cs"), rep = Src(root, "Presentazione", "Rapporto.cs"), col = Src(root, "Presentazione", "Collegare.cs");
            foreach (string r in new[] { "albero", "bilancio", "coerenza" })
                Must(routes.Contains("app.MapGet(\"/api/analisi/" + r + "\",") && routes.Contains("app.MapGet(\"/pagina/analisi/" + r + "\","), "the route and its twin: " + r);
            Must(!routes.Contains("MapPost") && !col.Contains("MapPost"), "read-only");
            Must(web.Contains("app.MapGet(\"/api/letture\",async ctx=>") && web.Contains("await Write(ctx,200,new{letture=rows,ultimo_id=lastId,altre=more,archivio_id=archive.Identificativo});") && !web.Contains("zona=r."), "GET /api/letture is unchanged");
            string cfgRoutes = Src(root, "Impostazioni", "RotteConfigurazione.cs");
            // v0.4.41 (23.10, point 9) · a REAL count: every write route (MapPost, MapPut, MapDelete, MapPatch) of the whole collector, found in all its source files, is one of the ten of 0.4.40
            // (eight of 0.4.36–0.4.38 plus the two for the invented sensors), all in one file and all under the prefix of the configuration; this version adds none
            var allSources = Directory.EnumerateFiles(Path.Combine(root, "src", "SwissFm.Collector"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)).ToList();
            var writeRoutes = allSources.SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "app\\.Map(Post|Put|Delete|Patch)\\(").Select(m => Path.GetFileName(f))).ToList();
            Must(writeRoutes.Count == 10 && writeRoutes.All(f => f == "RotteConfigurazione.cs"), "ten write routes, all in RotteConfigurazione.cs: " + writeRoutes.Count + " in " + string.Join(",", writeRoutes.Distinct()));
            Must(System.Text.RegularExpressions.Regex.Matches(cfgRoutes, "app\\.MapPost\\((?:Radice|\"/pagina/configurazione)").Count == 10, "each of the ten is under the prefix of the configuration");
            Must(rep.Contains("if(trees){files.Add((\"bilancio.csv\"") && rep.Contains("files.Add((\"bilancio_raffronto.csv\"") && rep.Contains("if(pairs){files.Add((\"coerenza.csv\""), "the three files, only with links");
            Must(rep.Contains("primo,ultimo,da,a,adesso,\"dati certi\",RegolaDatiCerti));\n            bil.Add(") && rep.Contains("Regole.MetodoRaffronto+\" (su \"+SwissFm.Analisi.Bilancio.Metodo+\")\",primo,ultimo,da,a,adesso,\"raffronto\",RegolaRaffronto)")
                && rep.Contains("SwissFm.Analisi.Coerenza.Metodo+\" (su \"+Regole.MetodoTotali+\")\",primo,ultimo,da,a,adesso,\"raffronto\",RegolaRaffronto)"), "each file declares its family: bilancio «dati certi», the other two «raffronto»");
            Must(col.Contains("famiglia=Famiglie.DatiCerti,etichetta=\"dati certi\",metodo=x.Valide.Metodo") && col.Contains("famiglia=Famiglie.Raffronto,etichetta=\"raffronto\",metodo=x.Risultato.Metodo") && col.Contains("famiglia=Famiglie.Raffronto,metodo=Regole.MetodoRaffronto"), "the families in the answers");
            string html = Page(root, "index.html"), js = Page(root, "collegare.js"), ana = Page(root, "analisi.js"), gra = Page(root, "grafici.js");
            Must(html.Contains("<script src=\"/assets/zone.js\"></script>\n<script src=\"/assets/collegare.js\"></script>\n<script src=\"/assets/analisi.js\"></script>") && html.Contains("<link rel=\"stylesheet\" href=\"/assets/collegare.css\">") && !html.Contains("<script>") && !html.Contains("style=") && !html.Contains("http"), "two scripts and one style of the program, nothing inline, nothing from outside");
            Must(js.Contains("'Albero dei contatori'") && js.Contains("'Coerenza potenza–contatore'") && js.Contains("'Resto (non attribuito)'") && js.Contains("'Bilancio per giorno e per mese'") && js.Contains("t.classList.add('schede')"), "the sections and the cards on a phone");
            Must(js.Contains("/pagina/analisi/albero") && js.Contains("/pagina/analisi/bilancio?codice=") && js.Contains("/pagina/analisi/coerenza?codice=") && !js.Contains("/api/"), "the page asks its own twins");
            Must(js.Contains("data-forma") && js.Contains("FORME_ESITO") && js.Contains("p.parola") && !js.Contains("Math.round("), "verdicts with a shape and the word of the program; the page computes no share");
            Must(ana.Contains("if (C.collegare) body.appendChild(C.collegare.sezioni(r));") && gra.Contains("if (j.bilancio && C.collegare) C.collegare.rigaTessera(DB, j.bilancio, t);") && html.Contains("<div id=\"dettaglio-bilancio\"></div>"), "the hooks in «Qualità dei dati» and in the enlarged tile");
            string css = Page(root, "collegare.css");
            Must(!css.Contains("transition") && !css.Contains("animation") && !css.Contains("url(") && css.Contains("focus-visible"), "no motion, nothing from outside, visible focus");
        });

        check("CONTRACT v0.4.41 versione 0.4.43 (dal 06.12.2026) per il Raccoglitore e la biblioteca; SwissFM Geo resta 0.4.34; LEGGIMI con le novità della 0.4.41 sopra quelle della 0.4.40, ASCII con CRLF; i tre file .cmd; disegno, sezione 23, scritta con le scelte non decise dal proprietario", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24" && Collector(root).GetName().Version!.ToString(3) == "0.4.44", "Collector version");
            Must(typeof(Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version");
            Must(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>"), "SwissFM Geo DEV version");
            string dir = Path.Combine(root, "packaging", "raccoglitore");
            byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "LEGGIMI.txt"));
            string readme = Encoding.ASCII.GetString(bytes);
            Must(bytes.All(b => b < 128) && !readme.Replace("\r\n", "").Contains('\n') && !readme.Replace("\r\n", "").Contains('\r'), "LEGGIMI: ASCII, CRLF only");
            int n41 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.41", StringComparison.Ordinal), n40 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.40", StringComparison.Ordinal);
            Must(readme.StartsWith("RACCOGLITORE DEI SENSORI - versione 0.4.44.24") && n41 > 0 && n41 < n40, "title, news above those of 0.4.40");
            Must(readme.Contains("\"padre\"") && readme.Contains("\"contatore_associato\"") && readme.Contains("\"zona\"") && readme.Contains("\"resto_massimo_percento\"") && readme.Contains("non si calcola mai da dati parziali") && readme.Contains("Raggruppa per zona") && readme.Contains("NON PROVATO: Windows"), "the news name the fields, the rule of the rest and what is not tried");
            foreach (string f in new[] { "Avvia_Raccoglitore.cmd", "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" })
            {
                byte[] b = File.ReadAllBytes(Path.Combine(dir, f)); string text = Encoding.ASCII.GetString(b);
                Must(b.All(x => x < 128) && !text.Replace("\r\n", "").Contains('\n') && text.Contains("v0.4.44.24"), f + ": ASCII, CRLF, version 0.4.43");
            }
            string design = File.ReadAllText(Path.Combine(root, "docs", "designs", "analisi-telemetria.md"));
            Must(design.Contains("# Aggiunta del 04.12.2026 (v0.4.41) · Collegare i sensori: albero dei contatori, bilancio, coerenza, zone") && design.Contains("## 23 · I cinque punti") && design.Contains("## 23.8 · Esempi con i numeri") && design.Contains("## 23.9 · Scelte fatte da chi ha realizzato") && design.Contains("## 23.10 · Correzioni dopo la revisione indipendente") && design.Contains("DA CONFERMARE DAL PROPRIETARIO")
                && design.IndexOf("(v0.4.41)", StringComparison.Ordinal) > design.IndexOf("## 22.9", StringComparison.Ordinal), "the design has section 23, after section 22");
            Must(File.ReadAllText(Path.Combine(root, "docs", "RACCOGLITORE_V0431.md")).Contains("## v0.4.41 ·") && File.ReadAllText(Path.Combine(root, "README.md")).Contains("\n# Raccoglitore dei sensori v0.4.41 ") /* v0.4.42: the block of 0.4.41 is now the second one */, "the note and the README");
            Must(Src(root, "Program.cs").Contains("bilancio.csv, bilancio_raffronto.csv e coerenza.csv"), "the help names the new files of the report");
        });
    }
}
