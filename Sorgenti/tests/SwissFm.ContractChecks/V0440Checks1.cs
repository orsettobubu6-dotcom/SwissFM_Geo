using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.40 · Section 22 of docs/designs/analisi-telemetria.md: the view «Grafici» («tessera v1», «gradini v1»), the curve of the model («curva del modello v1») with the reader of the
/// hourly CSV of EnergyPlus, the invented sensors («sensori finti v1»: generator, reserved prefix, separate files, removal) and the texts of the page. The worked examples are those
/// of section 22.5: every expected number is worked out BY HAND in the comment next to it, never taken from the code. Fixed instants only (never the clock).
/// The real program is tried by tools/test_grafici_v0440.py, the page in a browser by tools/browser_grafici_v0440.mjs.
/// </summary>
static class V0440Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);
    private static Lettura V(DateTime t, long milli) => new(t, milli, QualitaLettura.Valida, null);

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
    private static object? Inst(object o, string method, params object?[] args)
        => (o.GetType().GetMethod(method) ?? throw new Exception(o.GetType().Name + "." + method + " not found")).Invoke(o, args);
    private static object? Prop(object o, string name) => (o.GetType().GetProperty(name) ?? throw new Exception(o.GetType().Name + "." + name + " not found")).GetValue(o);
    private static object? Item(object tuple, int n) => tuple.GetType().GetField("Item" + n)!.GetValue(tuple);
    private static string Page(string root, string name) => File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", name));
    private static string Src(string root, params string[] parts) => File.ReadAllText(Path.Combine(new[] { root, "src", "SwissFm.Collector" }.Concat(parts).ToArray()));
    private static string Temp(string name)
    {
        string d = Path.Combine(Path.GetTempPath(), "swissfm-v0440-" + name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d); return d;
    }
    private static (List<string> Errors, object? Config) Parse(string root, string text)
    {
        var r = Call(T(root, "SwissFm.Collector.LettoreConfigurazione"), "Analizza", text, null, null)!;
        return ((List<string>)Item(r, 2)!, Item(r, 1));
    }
    /// <summary>An hourly file in the format of EnergyPlus: for every day of a non-leap year 24 rows whose time is the END of the hour (01 … 24) and whose value is «value(start hour)».</summary>
    private static string EnergyPlusFile(string column, Func<int, string> value, int days = 365)
    {
        var sb = new StringBuilder("Date/Time," + column + ",Altro [C](Hourly)\n");
        var d = new DateTime(2001, 1, 1);
        for (int i = 0; i < days; i++, d = d.AddDays(1))
            for (int h = 0; h < 24; h++)
                sb.Append(' ').Append(d.ToString("MM'/'dd", Inv)).Append("  ").Append((h + 1).ToString("00", Inv)).Append(":00:00,").Append(value(h)).Append(",20.5\n");
        return sb.ToString();
    }

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.40 (22.2) EnergyPlus, esempio A: «01/21  14:00:00» è la FINE dell'intervallo, quindi l'ora 13 del 21 gennaio (chiave 493); «24:00:00» è l'ora 23 dello stesso giorno; l'anno non conta; solo ore intere", () =>
        {
            // By hand: end 21 January 14:00 → start 13:00. Key of the typical year = (days before 21 January = 20) · 24 + 13 = 493.
            var a = ModelloEnergyPlus.InizioIntervallo(" 01/21  14:00:00");
            Must(a == (1, 21, 13) && ModelloOrario.Chiave(1, 21, 13) == 493, "21 January, hour 13, key 493: " + a);
            // 24:00 of 1 January is the midnight that closes the day: hour 23 of 1 January (key 23); of 31 December: key 364 · 24 + 23 = 8759
            Must(ModelloEnergyPlus.InizioIntervallo("01/01  24:00:00") == (1, 1, 23) && ModelloEnergyPlus.InizioIntervallo("12/31  24:00:00") == (12, 31, 23) && ModelloOrario.Chiave(12, 31, 23) == 8759, "24:00 closes its own day");
            Must(ModelloEnergyPlus.InizioIntervallo("03/01  01:00") == (3, 1, 0), "seconds may be missing; 01:00 is hour 0");
            // 00:00 of 1 March is the end of the last hour of February: 28 February, hour 23
            Must(ModelloEnergyPlus.InizioIntervallo("03/01  00:00:00") == (2, 28, 23), "00:00 belongs to the day before");
            Must(ModelloEnergyPlus.InizioIntervallo("2025-03-01 00:00") == (2, 28, 23) && ModelloEnergyPlus.InizioIntervallo("21.01.2019 14:00:00") == (1, 21, 13), "a date with a year: the year is ignored, still the end of the interval");
            foreach (string bad in new[] { "02/29  10:00:00", "01/21  14:30:00", "01/21  14:00:30", "13/01  10:00:00", "01/32  10:00:00", "01/21  25:00:00", "ieri", "" })
                Must(ModelloEnergyPlus.InizioIntervallo(bad) is null, "not a whole hour of the typical year: «" + bad + "»");
            Must(ModelloEnergyPlus.Riconosce(new[] { "date/time", "X [J](Hourly)" }) && !ModelloEnergyPlus.Riconosce(new[] { "DATE", "E_sys_kWh" }) && !ModelloEnergyPlus.Riconosce(new[] { "timestamp", "kwh" }), "recognised from the name of the time column only");
        });

        check("CONTRACT v0.4.40 (22.2) EnergyPlus: l'unità è nel nome della colonna e i valori vanno a kWh (J ÷ 3'600'000, kJ ÷ 3'600, MJ ÷ 3.6, GJ × 1000 ÷ 3.6, Wh ÷ 1000, MWh × 1000); senza unità nulla è indovinato", () =>
        {
            decimal K(string col, string v) => ModelloEnergyPlus.Kwh(v, ModelloEnergyPlus.Unita(col)!.Value.Fattore)!.Value;
            // By hand: 7'200'000 J = 2 kWh; 3'600 kJ = 1 kWh; 9 MJ = 2.5 kWh; 0.0036 GJ = 3.6 MJ = 1 kWh; 1'500 Wh = 1.5 kWh; 2 kWh = 2 kWh; 0.002 MWh = 2 kWh
            Must(K("Electricity:Facility [J](Hourly)", "7200000") == 2m, "J");
            Must(K("X [kJ](Hourly)", "3600") == 1m && K("X [MJ](Hourly)", "9") == 2.5m && K("X [GJ](Hourly)", "0.0036") == 1m, "kJ, MJ, GJ");
            Must(K("X [Wh](Hourly)", "1500") == 1.5m && K("X [kWh](Hourly)", "2") == 2m && K("X [ mwh ](Hourly)", "0.002") == 2m, "Wh, kWh, MWh (capitals and spaces do not matter)");
            // 1 J = 0.000000277… kWh: six decimals, rounded → 0.000000; 1'800 J = 0.0005 kWh exactly
            Must(K("X [J]", "1") == 0m && K("X [J]", "1800") == 0.0005m && K("X [J]", "1.0E+07") == 2.777778m, "six decimals; the exponent form of EnergyPlus is read");
            Must(ModelloEnergyPlus.Unita("Zone Mean Air Temperature [C](Hourly)") is null && ModelloEnergyPlus.Unita("E_sys_kWh") is null && ModelloEnergyPlus.Unita("X [W](Hourly)") is null, "no known unit of energy: null");
            Must(ModelloEnergyPlus.Kwh("abc", 1m) is null && ModelloEnergyPlus.Kwh("", 1m) is null, "not a number: null");
            Must(ModelloEnergyPlus.NomeSenzaUnita("Electricity:Facility [J](Hourly)") == "Electricity:Facility", "name without the unit");
            Must(ModelloEnergyPlus.StessaColonna("Electricity:Facility [J](Hourly)", "electricity:facility") && ModelloEnergyPlus.StessaColonna("Electricity:Facility [J](Hourly)", "Electricity:Facility [J](Hourly)")
                && !ModelloEnergyPlus.StessaColonna("Electricity:Facility [J](Hourly)", "Electricity") && !ModelloEnergyPlus.StessaColonna("X [J]", ""), "the column asked: the whole name or the name without the unit");
            Must(ModelloEnergyPlus.Frase("ENERGYPLUS", "J").StartsWith("Modello nel formato di EnergyPlus: colonna in J portata a kWh") && ModelloEnergyPlus.Frase("CEA", null) == "Modello nel formato di CityEnergyAnalyst.", "the sentence that declares the format");
        });

        check("CONTRACT v0.4.40 (22.2) il file: un CSV orario di EnergyPlus è accettato come modello (formato riconosciuto dal file e dichiarato), un file di CityEnergyAnalyst si legge esattamente come prima; i rifiuti hanno una frase", () =>
        {
            string dir = Temp("modelli");
            try
            {
                var reader = T(root, "SwissFm.Collector.Modelli.LettoreModello");
                // every hour that STARTS at h holds (h + 1) kWh, written in joule: (h + 1) · 3'600'000
                string ep = Path.Combine(dir, "eplusout.csv");
                File.WriteAllText(ep, EnergyPlusFile("Electricity:Facility [J](Hourly)", h => ((h + 1) * 3600000L).ToString(Inv)));
                var r = Call(reader, "CaricaConFormato", ep, "Electricity:Facility", false)!;
                var model = (ModelloOrario?)Item(r, 1);
                Must(model is not null && (string?)Item(r, 3) is null && (string)Item(r, 4)! == "ENERGYPLUS" && (string?)Item(r, 5) == "J", "accepted, format and unit declared: " + Item(r, 3));
                // By hand: 21 January hour 13 (key 493) = 14 kWh; 1 January hour 23 (key 23, written as «01/01  24:00:00») = 24 kWh; hour 0 (written as «01:00:00») = 1 kWh
                Must(model!.Ore == 8760 && model.Valori[493] == 14m && model.Valori[23] == 24m && model.Valori[0] == 1m && model.Valori[8759] == 24m, "the end of the interval is moved to its start");
                // the same instant through the alignment of «confronto v1»: 21 January 12:00 UTC is 13:00 solar → 14 kWh, whatever the year
                Must(model.Valore(U(2026, 1, 21, 12), null) == 14m && model.Valore(U(2031, 1, 21, 12), null) == 14m, "typical year: the year of the measure does not count");
                var whole = Call(reader, "CaricaConFormato", ep, "Electricity:Facility [J](Hourly)", false)!;
                Must(Item(whole, 1) is not null, "the whole name of the column works too");
                // refusals, each with a sentence
                var noCol = Call(reader, "CaricaConFormato", ep, "Gas:Facility", false)!;
                Must(Item(noCol, 1) is null && (string)Item(noCol, 2)! == "colonna" && ((string)Item(noCol, 3)!).Contains("non c'è la colonna «Gas:Facility»"), "a column that is not there");
                var noUnit = Call(reader, "CaricaConFormato", ep, "Altro", false)!;
                Must(Item(noUnit, 1) is null && ((string)Item(noUnit, 3)!).Contains("non dice la sua unità"), "a column without a unit of energy: " + Item(noUnit, 3));
                string shortFile = Path.Combine(dir, "corto.csv");
                File.WriteAllText(shortFile, EnergyPlusFile("Electricity:Facility [J](Hourly)", h => "3600000", 10));
                var few = Call(reader, "CaricaConFormato", shortFile, "Electricity:Facility", false)!;
                // 10 days · 24 = 240 valid hours
                Must(Item(few, 1) is null && ((string)Item(few, 3)!).Contains("ha solo 240 ore valide: ne servono 8760"), "a run period shorter than a year: " + Item(few, 3));
                // CityEnergyAnalyst: the same model through the old door and the new one, format «CEA»
                string cea = Path.Combine(root, "fixtures", "cea_demand_esempio.csv");
                var before = Call(reader, "Carica", cea, "E_sys_kWh", false)!;
                var after = Call(reader, "CaricaConFormato", cea, "E_sys_kWh", false)!;
                var m1 = (ModelloOrario)Item(before, 1)!; var m2 = (ModelloOrario)Item(after, 1)!;
                Must(m1.Valori.SequenceEqual(m2.Valori) && (string)Item(after, 4)! == "CEA" && Item(after, 5) is null, "CEA: identical values, format declared");
                var wrong = Call(reader, "Carica", cea, "Non_Esiste", false)!;
                Must(((string)Item(wrong, 3)!).StartsWith("Nel file del modello non c'è la colonna «Non_Esiste».") && (string)Item(wrong, 2)! == "colonna", "the sentence of CEA for a missing column is the one of before");
                // the configuration carries the format (a field added to the description of the model)
                string json = "{\"sensori\":[{\"codice\":\"E1\",\"nome\":\"Contatore\",\"indirizzo\":\"a/b\",\"valore\":\"\",\"unita\":\"kWh\",\"tipo\":\"CUMULATIVE\",\"intervallo_minimo_secondi\":60}],"
                    + "\"modelli\":[{\"codice\":\"M1\",\"nome\":\"Edificio\",\"file\":" + System.Text.Json.JsonSerializer.Serialize(ep) + ",\"colonna\":\"Electricity:Facility\",\"sensori\":[\"E1\"]}]}";
                var (errors, config) = Parse(root, json);
                Must(errors.Count == 0, "a configuration with an EnergyPlus model is valid: " + string.Join(" | ", errors));
                var m = ((System.Collections.IEnumerable)Prop(config!, "ElencoModelli")!).Cast<object>().Single();
                Must((string)Prop(m, "Formato")! == "ENERGYPLUS" && ((string)Prop(m, "FraseFormato")!).StartsWith("Modello nel formato di EnergyPlus"), "the model of the configuration says its format");
            }
            finally { Directory.Delete(dir, true); }
        });

        check("CONTRACT v0.4.40 (22.1) gradini v1, esempio B: un contatore è disegnato come consumo all'ora fra due letture valide vicine; su un buco nessun gradino (contato); la riduzione unisce gradini consecutivi, mai attraverso il vuoto", () =>
        {
            var day = U(2026, 12, 2);
            var all = new List<Lettura> { V(day.AddHours(10), 100000), V(day.AddHours(10).AddMinutes(1), 100050), V(day.AddHours(10).AddMinutes(2), 100110), V(day.AddHours(10).AddMinutes(10), 100500), V(day.AddHours(10).AddMinutes(11), 100560) };
            var copy = all.ToList();
            var g = Tessera.Gradini(all, 60, default, day.AddHours(9), day.AddHours(11), 240);
            Must(all.SequenceEqual(copy), "the readings handed in are not changed");
            // By hand (T = 60 s): 0.050 kWh in 1 minute = 0.050 · 60 = 3.000 kWh/h; 0.060 in 1 minute = 3.600; from 10:02 to 10:10 are 8 minutes, more than 2·T: no step, counted;
            // 0.060 in 1 minute = 3.600.
            Must(g.Metodo == "gradini v1" && g.Gradini.Count == 3 && g.GradiniTotali == 3 && !g.Ridotto && g.SuBuco == 1 && g.Cali == 0 && g.FuoriLimite == 0 && g.DopoCalo == 0, "three steps, one increment on a hole: " + g.Gradini.Count + "/" + g.SuBuco);
            Must(g.Gradini[0] == new Gradino(day.AddHours(10), day.AddHours(10).AddMinutes(1), 3000, 50) && g.Gradini[1].MilliAllOra == 3600 && g.Gradini[2].MilliAllOra == 3600 && g.Gradini[2].DaUtc == day.AddHours(10).AddMinutes(10), "3.000, 3.600, (hole), 3.600");
            // reduced to 2: k = ceil(3 / 2) = 2 → the first two join: (0.050 + 0.060) kWh in 2 minutes = 0.110 · 30 = 3.300 kWh/h; the third stays alone (the hole is never crossed)
            var r = Tessera.Gradini(all, 60, default, day.AddHours(9), day.AddHours(11), 2);
            Must(r.Ridotto && r.GradiniTotali == 3 && r.Gradini.Count == 2 && r.Gradini[0] == new Gradino(day.AddHours(10), day.AddHours(10).AddMinutes(2), 3300, 110) && r.Gradini[1].MilliAllOra == 3600 && r.Gradini[1].AumentoMilli == 60, "joined: 3.300 and 3.600");
            // a decrease and an increment outside the hourly limit are not drawn and are counted: 10:12 → 50.000 (decrease), 10:13 → 50.050 (certain, 3.000), 10:14 → 60.050 (10 kWh in a minute = 600 kWh/h > limit 20)
            var more = all.Concat(new[] { V(day.AddHours(10).AddMinutes(12), 50000), V(day.AddHours(10).AddMinutes(13), 50050), V(day.AddHours(10).AddMinutes(14), 60050) }).ToList();
            var m = Tessera.Gradini(more, 60, new LimitiOrari(null, 20000), day.AddHours(9), day.AddHours(11), 240);
            Must(m.Gradini.Count == 4 && m.Cali == 1 && m.FuoriLimite == 1 && m.SuBuco == 1 && m.Gradini[3].MilliAllOra == 3000, "decrease and outside-limit counted, never drawn");
            // the window: a step that ended before it is not there; one that straddles its start is (the drawing cuts it)
            var w = Tessera.Gradini(all, 60, default, day.AddHours(10).AddSeconds(90), day.AddHours(11), 240);
            Must(w.Gradini.Count == 2 && w.Gradini[0].DaUtc == day.AddHours(10).AddMinutes(1), "only what touches the window");
            Must(Tessera.AllOra(7, 60) == 420 && Tessera.AllOra(1, 7) == 514 && Tessera.AllOra(5, 0) == 0, "rate: 7 thousandths in a minute = 0.420/h; 1 in 7 s = 514.28… → 514");
        });

        check("CONTRACT v0.4.40 (22.1) tessera v1: minimo, media aritmetica (tre decimali) e massimo delle letture valide della finestra; i periodi e i limiti della vista sono dichiarati", () =>
        {
            var t0 = U(2026, 12, 2, 10);
            var valid = new[] { (t0.AddMinutes(-1), 9000000L), (t0, 400000L), (t0.AddMinutes(10), 400000L), (t0.AddMinutes(20), 800000L), (t0.AddMinutes(61), 1L) };
            var s = Tessera.Statistiche(valid, t0, t0.AddHours(1));
            // By hand: inside [10:00, 11:00] there are 400, 400, 800 → minimum 400, maximum 800, mean 1'600 / 3 = 533.333…
            Must(s.Letture == 3 && s.MinMilli == 400000 && s.MaxMilli == 800000 && s.Media == 533.333m, "400 / 533.333 / 800: " + s);
            var none = Tessera.Statistiche(valid, t0.AddHours(5), t0.AddHours(6));
            Must(none.Letture == 0 && none.MinMilli is null && none.Media is null && none.MaxMilli is null, "no reading: nothing, never a zero");
            Must(string.Join(",", Tessera.Periodi.Select(p => p.Codice + "=" + p.Secondi.ToString(Inv))) == "15m=900,1h=3600,6h=21600,24h=86400,7g=604800" && Tessera.PeriodoPredefinito == "1h", "the five periods, 1 hour at opening");
            Must(Tessera.OgniSecondi == 5 && Tessera.PuntiPredefiniti == 240 && Tessera.PuntiMassimi == 500 && Tessera.Metodo == "tessera v1", "every 5 seconds, 240 points a tile, 500 enlarged");
        });

        check("CONTRACT v0.4.40 (22.2) curva del modello v1, esempio C: un gradino per ogni ora intera UTC che tocca la finestra; in W il valore è per mille; dove il modello non ha un valore resta vuoto (nessuna interpolazione)", () =>
        {
            var day = U(2026, 12, 2);
            // the model: 2.5 kWh in the hour that starts at 10:00 UTC, nothing known for 11:00, 1 kWh otherwise
            decimal? Model(DateTime h) => h.Hour == 10 ? 2.5m : h.Hour == 11 ? null : 1m;
            var c = Tessera.CurvaModello(Model, day.AddHours(9).AddMinutes(20), day.AddHours(11).AddMinutes(20), 1m);
            // By hand: the window 09:20–11:20 touches the hours 09, 10 and 11
            Must(c.Count == 3 && c[0] == (day.AddHours(9), 1m) && c[1] == (day.AddHours(10), 2.5m) && c[2].OraUtc == day.AddHours(11) && c[2].Valore is null, "three hours, the third without a value");
            var w = Tessera.CurvaModello(Model, day.AddHours(10), day.AddHours(11), 1000m);
            // a window that is exactly one hour touches that hour only; 2.5 kWh in an hour = 2.5 kW = 2'500 W
            Must(w.Count == 1 && w[0] == (day.AddHours(10), 2500m), "W: times 1000");
            Must(Tessera.CurvaModello(Model, day.AddHours(10), day.AddHours(10), 1m).Count == 0, "an empty window: nothing");
            Must(Tessera.EtichettaModello == "Previsto dal modello (anno tipo)" && Tessera.MetodoCurva == "curva del modello v1", "label and method");
        });

        check("CONTRACT v0.4.40 (22.3 regola 1) sensori finti v1, esempio D: il generatore è una funzione pura di seme, origine e istante; di notte CO₂ fra 405 e 435 ppm e il contatore sale di 3.0 kWh all'ora (v3: un piccolo ufficio); il modello inventato prevede il 10 % in meno", () =>
        {
            long seed = SensoriFinti.SemePredefinito;
            // created on 04.12.2026 at 10:00:30 UTC = 11:00:30 solar → the origin is the solar midnight of the day 21 days before (v0.4.42, «sensori finti v4»): 13.11, that is 12.11.2026 23:00 UTC
            // (up to v3 it was the solar midnight of the day before, 03.12 = 02.12.2026 23:00 UTC)
            var created = U(2026, 12, 4, 10, 0, 30);
            var origin = SensoriFinti.Origine(created);
            Must(origin == U(2026, 11, 12, 23) && SensoriFinti.Solare(U(2026, 7, 1, 12)) == U(2026, 7, 1, 13), "origin; solar time is UTC+1 also in summer");
            // presence: the table sums to 8.45; at 10:30 solar it is O[10] = 1.00; at 12:00 solar halfway between O[11] = 0.95 and O[12] = 0.50 → 0.725; at 03:00 solar 0
            Must(SensoriFinti.Presenza.Length == 24 && SensoriFinti.Presenza.Sum() == 8.45m, "the table: " + SensoriFinti.Presenza.Sum());
            Must(SensoriFinti.PresenzaAl(U(2026, 12, 3, 9, 30)) == 1.00m && SensoriFinti.PresenzaAl(U(2026, 12, 3, 11)) == 0.725m && SensoriFinti.PresenzaAl(U(2026, 12, 3, 2)) == 0m, "straight line between the centres of the hours");
            // same seed, same instant: same number; another seed: another curve (somewhere in a day)
            var probe = Enumerable.Range(0, 288).Select(i => U(2026, 12, 3).AddMinutes(5 * i)).ToList();
            foreach (var kind in new[] { TipoFinto.Co2, TipoFinto.Temperatura, TipoFinto.Potenza, TipoFinto.Energia })
            {
                Must(probe.All(t => SensoriFinti.Valore(kind, seed, origin, t) == SensoriFinti.Valore(kind, seed, origin, t)), "deterministic: " + kind);
                if (kind != TipoFinto.Energia) Must(probe.Any(t => SensoriFinti.Valore(kind, seed, origin, t) != SensoriFinti.Valore(kind, seed + 1, origin, t)), "the seed matters: " + kind);
            }
            decimal f = SensoriFinti.Fattore(seed, U(2026, 12, 3, 12));
            Must(f >= 0.90m && f < 1.10m && f == SensoriFinti.Fattore(seed, U(2026, 12, 3, 20)) && Enumerable.Range(0, 60).Select(i => SensoriFinti.Fattore(seed, U(2026, 10, 1).AddDays(i))).Distinct().Count() > 20, "the factor of the day: 0.90 … 1.10, one for the solar day");
            // night (01:00–05:00 solar = 00:00–04:00 UTC, presence 0): CO₂ = 420 + 15·n → 405 … 435 ppm; power = 3.0 + 0.2·n → 2.800 … 3.200 kW (v3; 0.4 + 0.05·n up to v2)
            for (int i = 0; i < 200; i++)
            {
                var t = U(2026, 12, 3, 0, 0, 5).AddSeconds(55 * i);   // up to 03:03 UTC
                long co2 = SensoriFinti.Valore(TipoFinto.Co2, seed, origin, t)!.Value;
                Must(co2 >= 405000 && co2 <= 435000 && co2 % 1000 == 0, "CO₂ at night: " + co2);
                if (SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, t) is long p) Must(p >= 2800 && p <= 3200, "power at night: " + p);
            }
            // the counter: 12'000 kWh at the origin; the hours 0 and 1 solar have presence 0 → 3.0 kWh each (v3), exactly, whatever the factor
            Must(SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin) == 12000000 && SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddHours(1)) == 12003000 && SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddHours(2)) == 12006000, "3.0 kWh an hour at night");
            // half an hour is half of it: 1.5 kWh; one minute is 3.0 / 60 = 0.050 kWh (thousandths)
            Must(SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddMinutes(30)) == 12001500 && SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddMinutes(1)) == 12000050, "the running hour in proportion");
            // from 10:00 to 11:00 solar (O = 1.00) the counter rises by 3.0 + 12.0·f kWh, f = the factor of that day
            long d10 = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddHours(11))!.Value - SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddHours(10))!.Value;
            decimal f0 = SensoriFinti.Fattore(seed, origin.AddHours(10));
            Must(Math.Abs(d10 - (3.0m + 12.0m * f0) * 1000m) <= 1m && d10 >= 13800 && d10 < 16200, "hour 10: 3.0 + 12.0·f, between 13.8 and 16.2 kWh: " + d10);
            // a whole solar day: 72.0 + 101.4·f kWh (24 · 3.0 = 72.0; 12.0 · 8.45 = 101.4)
            long dDay = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddHours(24))!.Value - 12000000;
            Must(Math.Abs(dDay - (72.0m + 101.4m * f0) * 1000m) <= 1m, "a day: 72.0 + 101.4·f: " + dDay);
            // the counter transmits at the whole minutes only
            Must(SensoriFinti.Valore(TipoFinto.Energia, seed, origin, origin.AddSeconds(5)) is null && SensoriFinti.Valore(TipoFinto.Co2, seed, origin, origin.AddSeconds(5)) is not null, "the counter once a minute, the others every five seconds");
            // the invented model: 0.9 · (3.0 + 12.0 · O[h]) → hour 10: 0.9 · 15.0 = 13.5 kWh = 48'600'000 J; hour 3: 0.9 · 3.0 = 2.7 kWh = 9'720'000 J
            Must(SensoriFinti.ModelloKwh(10) == 13.5m && SensoriFinti.ModelloKwh(3) == 2.7m, "the model expects 10 % less");
            string file = SensoriFinti.FileModello();
            var lines = file.Split('\n');
            Must(lines.Length == 8762 && lines[0] == "Date/Time,Electricity:Facility [J](Hourly)" && lines[1] == " 01/01  01:00:00,9720000" && lines[11] == " 01/01  11:00:00,48600000" && lines[24] == " 01/01  24:00:00,9720000" && lines[8760] == " 12/31  24:00:00,9720000" && lines[8761] == "", "the file of the invented model: header and 8'760 rows in joule, end of the interval");
            string dir = Temp("finto-modello");
            try
            {
                string path = Path.Combine(dir, "prova_modello.csv");
                File.WriteAllText(path, file);
                var r = Call(T(root, "SwissFm.Collector.Modelli.LettoreModello"), "CaricaConFormato", path, "Electricity:Facility", false)!;
                var model = (ModelloOrario)Item(r, 1)!;
                Must((string)Item(r, 4)! == "ENERGYPLUS" && model.Valori[10] == 13.5m && model.Valori[3] == 2.7m && model.Valori[8759] == 2.7m, "the invented model is read by the reader of EnergyPlus");
            }
            finally { Directory.Delete(dir, true); }
        });

        check("CONTRACT v0.4.40 (22.3 regole 1 e 2) le quattro stranezze volute e gli istanti: «da verificare» alle 03:17, «rifiutata» alle 04:42, buco della potenza 02:00–02:19, superamento della CO₂; passato di 21 giorni al minuto; dal vivo ogni 5 secondi", () =>
        {
            long seed = SensoriFinti.SemePredefinito;
            var origin = U(2026, 12, 2, 23);
            // solar 03:17:00 = 02:17:00 UTC: the counter sends 50 kWh less than the minute before plus its step (3.0/60 = 0.050 kWh in v3); the next minute is normal again
            long before = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, U(2026, 12, 3, 2, 16))!.Value, odd = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, U(2026, 12, 3, 2, 17))!.Value, after = SensoriFinti.Valore(TipoFinto.Energia, seed, origin, U(2026, 12, 3, 2, 18))!.Value;
            Must(odd < before && before - odd >= 49940 && before - odd <= 49960 && after > before, "the index goes back once: " + before + " " + odd + " " + after);
            // the rule of arrival (the real one) gives the quality: lower than the previous valid → «da verificare», INDICE_IN_CALO; the next, higher than the last valid → valid
            var arrivo = T(root, "SwissFm.Collector.Acquisizione.Arrivo");
            var q1 = Call(arrivo, "Decidi", "kWh", "CUMULATIVE", odd, (long?)before, null)!;
            var q2 = Call(arrivo, "Decidi", "kWh", "CUMULATIVE", after, (long?)before, null)!;
            Must((string)Item(q1, 1)! == "SUSPECT" && (string)Item(q1, 2)! == "INDICE_IN_CALO" && (string)Item(q2, 1)! == "VALID", "«da verificare» by the rule of arrival");
            // solar 04:42:00 = 03:42:00 UTC: 999 °C, impossible → rejected; five seconds later a normal temperature (20.5 + 0.8·sin(2π·(4.7 − 9)/24) ± 0.1 ≈ 19.8: between 19 and 21)
            long hot = SensoriFinti.Valore(TipoFinto.Temperatura, seed, origin, U(2026, 12, 3, 3, 42))!.Value, normal = SensoriFinti.Valore(TipoFinto.Temperatura, seed, origin, U(2026, 12, 3, 3, 42, 5))!.Value;
            var q3 = Call(arrivo, "Decidi", "C", "INSTANT", hot, null, null)!;
            Must(hot == 999000 && (string)Item(q3, 1)! == "REJECTED" && (string)Item(q3, 2)! == "VALORE_IMPOSSIBILE" && normal >= 19000 && normal <= 21000 && normal % 100 == 0, "«rifiutata»: " + normal);
            // the power is silent from 02:00:00 to 02:19:59 solar (01:00–01:19:59 UTC)
            Must(SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, U(2026, 12, 3, 1, 0, 0)) is null && SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, U(2026, 12, 3, 1, 19, 55)) is null
                && SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, U(2026, 12, 3, 0, 59, 55)) is not null && SensoriFinti.Valore(TipoFinto.Potenza, seed, origin, U(2026, 12, 3, 1, 20, 0)) is not null, "twenty minutes of silence");
            // the CO₂ passes 1000 ppm at 10:30 solar: 420 + 760 · 1.00 · f − 15 ≥ 420 + 684 − 15 = 1089 with f ≥ 0.90
            for (int d = 0; d < 30; d++) Must(SensoriFinti.Valore(TipoFinto.Co2, seed, origin, U(2026, 12, 3, 9, 30).AddDays(d))!.Value >= 1089000, "above 1000 ppm every day at 10:30 solar");
            // the past (v0.4.42, «sensori finti v4»): one a minute for the 21 days before the creation (10:00:30 → from 10:01:00 of 13.11 to 10:00:00 of 04.12): 21 × 1'440 = 30'240 instants
            // (up to v3: the 24 hours before, 1'440 instants)
            var past = SensoriFinti.IstantiPassato(U(2026, 12, 4, 10, 0, 30)).ToList();
            Must(past.Count == 30240 && past[0] == U(2026, 11, 13, 10, 1) && past[^1] == U(2026, 12, 4, 10) && past.All(t => t.Second == 0), "21 days, whole minutes: " + past.Count);
            var exact = SensoriFinti.IstantiPassato(U(2026, 12, 4, 10)).ToList();
            Must(exact.Count == 30240 && exact[0] == U(2026, 11, 13, 10) && exact[^1] == U(2026, 12, 4, 9, 59), "the instant of creation itself is not in the past");
            // live: the multiples of five seconds after the last one, up to now
            var live = SensoriFinti.IstantiVivi(U(2026, 12, 4, 10), U(2026, 12, 4, 10, 0, 17), 24);
            Must(live.Count == 3 && live[0] == U(2026, 12, 4, 10, 0, 5) && live[2] == U(2026, 12, 4, 10, 0, 15), "10:00:05, :10, :15");
            // after a long stop only the newest 24 instants (two minutes): the rest stays a hole
            var late = SensoriFinti.IstantiVivi(U(2026, 12, 4, 9), U(2026, 12, 4, 10), 24);
            Must(late.Count == 24 && late[0] == U(2026, 12, 4, 9, 58, 5) && late[^1] == U(2026, 12, 4, 10), "a long stop stays a hole");
            Must(SensoriFinti.IstantiVivi(U(2026, 12, 4, 10), U(2026, 12, 4, 10, 0, 4), 24).Count == 0, "nothing before five seconds have passed");
        });

        check("CONTRACT v0.4.40 (22.3 regola 3) il prefisso «PROVA-» è riservato: la validazione di sensori.json rifiuta un sensore o un modello vero con quel prefisso; il codice proposto dalla pagina non lo usa mai; i quattro sensori di prova lo hanno tutti", () =>
        {
            Must(SensoriFinti.Prefisso == "PROVA-" && SensoriFinti.Riservato("PROVA-CO2") && SensoriFinti.Riservato("prova-x") && !SensoriFinti.Riservato("CO2-SALA-PROVA-CLIMA") && !SensoriFinti.Riservato("PROVA") && !SensoriFinti.Riservato(null), "starts with, any capitals");
            string One(string code) => "{\"sensori\":[{\"codice\":\"" + code + "\",\"nome\":\"x\",\"indirizzo\":\"a/b\",\"valore\":\"\",\"unita\":\"ppm\",\"tipo\":\"INSTANT\",\"intervallo_minimo_secondi\":60}]}";
            foreach (string code in new[] { "PROVA-CO2", "prova-1", "Prova-Sala" })
            {
                var (errors, _) = Parse(root, One(code));
                Must(errors.Count == 1 && errors[0] == "Campo «sensori[1].codice»: i codici che cominciano con «PROVA-» sono riservati ai sensori di prova (finti) del programma: scegliere un altro codice.", code + ": " + string.Join(" | ", errors));
            }
            Must(Parse(root, One("CO2-SALA-PROVA-CLIMA")).Errors.Count == 0 && Parse(root, One("PROVA1")).Errors.Count == 0, "a code that only contains the word is fine");
            string propose = (string)Call(T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione"), "ProponiCodice", "Prova sala", null)!;
            Must(propose == "S-PROVA-SALA" && !SensoriFinti.Riservato(propose), "the proposed code: " + propose);
            Must((string)Call(T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione"), "ProponiCodice", "CO₂ sala prova", null)! == "CO2-SALA-PROVA", "other proposals are those of before");
            var list = ((System.Collections.IEnumerable)Call(T(root, "SwissFm.Collector.Finti.SensoriDiProva"), "Elenco")!).Cast<object>().Select(x => Item(x, 1)!).ToList();
            // v0.4.41 (design 23.5, «sensori finti v2») · the four of v0.4.40 are still the first four, same codes and same order; three sub-counters follow (one reading every 5 minutes)
            Must(list.Count == 7 && string.Join(",", list.Select(s => (string)Prop(s, "Codice")!)) == "PROVA-CO2,PROVA-TEMPERATURA,PROVA-POTENZA,PROVA-ENERGIA,PROVA-ENERGIA-CLIMA,PROVA-ENERGIA-LUCI,PROVA-ENERGIA-PRESE", "the four invented sensors of v0.4.40 and the three sub-counters of v0.4.41");
            Must(list.All(s => (bool)Prop(s, "Finto")! && ((string)Prop(s, "Nome")!).EndsWith(" (finto)")) && list.Take(4).All(s => (int)Prop(s, "IntervalloAttesoSecondi")! == 60) && list.Skip(4).All(s => (int)Prop(s, "IntervalloAttesoSecondi")! == 300), "every one is marked: prefix, «(finto)» in the name");
            Must(string.Join(",", list.Select(s => (string)Prop(s, "Unita")! + ":" + (string)Prop(s, "Tipo")!)) == "ppm:INSTANT,C:INSTANT,kW:INSTANT,kWh:CUMULATIVE,kWh:CUMULATIVE,kWh:CUMULATIVE,kWh:CUMULATIVE", "units and kinds");
        });

        check("CONTRACT v0.4.40 (22.3 regole 3, 6, 7) file separati e rimozione: avviare crea prova.json, prova.sqlite e prova_modello.csv e nient'altro; un secondo avvio è rifiutato; il riavvio li ritrova; togliere cancella tutto; l'archivio vero non accetta letture generate", () =>
        {
            string dir = Temp("finti");
            try
            {
                var type = T(root, "SwissFm.Collector.Finti.SensoriDiProva");
                var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
                object New() => Activator.CreateInstance(type, dir, decide, null)!;
                string[] Files() => Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
                var now = U(2026, 12, 4, 10, 0, 30);
                var p = New();
                Inst(p, "Riprendi", now);
                Must(Prop(p, "Attivi") is null && Files().Length == 0, "nothing at start without a state file");
                var r = Inst(p, "Avvia", now)!;
                Must((bool)Item(r, 1)! && (int)Item(r, 2)! == 200, "started: " + Item(r, 3));
                var active = Prop(p, "Attivi")!;
                var names = Files();
                Must(names.Contains("prova.json") && names.Contains("prova.sqlite") && names.Contains("prova_modello.csv") && names.All(n => n.StartsWith("prova")), "only files of the invented sensors: " + string.Join(",", names));
                string state = File.ReadAllText(Path.Combine(dir, "prova.json"));
                Must(state.Contains("\"seme\": 4040") && state.Contains("\"creati_utc\": \"2026-12-04T10:00:30Z\"") && state.Contains("\"origine_utc\": \"2026-11-12T23:00:00Z\"") && state.Contains("\"metodo\": \"sensori finti v4\"") && state.Contains("DATI INVENTATI") && !state.Contains("sensori\":"), "the state file: seed, creation, origin; no sensor to edit");
                var second = Inst(p, "Avvia", now)!;
                Must(!(bool)Item(second, 1)! && (int)Item(second, 2)! == 409, "a second start is refused");
                // the generator: at 10:00:47 the instants 10:00:05 … 10:00:45 are due (9), for the three sensors that transmit every five seconds: 27 readings (the counter only at whole minutes)
                Must((int)Inst(p, "Genera", now.AddSeconds(17))! == 27 && (int)Inst(p, "Genera", now.AddSeconds(17))! == 0, "27 live readings, none twice");
                // the real kind of archive has no door for generated readings: asked on the archive of the invented sensors for a sensor without the prefix, and on an archive that is not «di prova»
                var archive = Prop(active, "Archivio")!;
                Must((bool)Prop(archive, "DiProva")!, "the separate archive says what it is");
                ((IDisposable)p).Dispose();
                // restart: a new object finds the state file and goes on
                var again = New();
                Inst(again, "Riprendi", now.AddMinutes(10));
                Must(Prop(again, "Attivi") is not null && Prop(again, "Avviso") is null, "the restart keeps the invented sensors");
                // the time the program was off stays a hole: the first step after the restart writes only the instants after it
                Must((int)Inst(again, "Genera", now.AddMinutes(10).AddSeconds(5))! <= 6, "no filling of the time the program was off");
                var gone = Inst(again, "Togli")!;
                Must((bool)Item(gone, 1)! && ((string)Item(gone, 3)!).Contains("Le letture vere non sono state toccate") && Prop(again, "Attivi") is null && Files().Length == 0, "removed: no file left: " + string.Join(",", Files()));
                var nothing = Inst(again, "Togli")!;
                Must(!(bool)Item(nothing, 1)! && (int)Item(nothing, 2)! == 409, "nothing to remove");
                // a state file that cannot be read never stops the program: a sentence, no sensors; «Togli» cleans up
                File.WriteAllText(Path.Combine(dir, "prova.json"), "{ non è json");
                var broken = New();
                Inst(broken, "Riprendi", now);
                Must(Prop(broken, "Attivi") is null && ((string)Prop(broken, "Avviso")!).Contains("non si può leggere"), "an unreadable state file");
                Must((bool)Item(Inst(broken, "Togli")!, 1)! && Files().Length == 0, "cleaned up");
                // the door in the archive (source): refused unless it is the archive of the invented sensors AND the code has the prefix
                string src = Src(root, "Archivio", "Archivio.cs");
                Must(src.Contains("if(!DiProva)throw new InvalidOperationException(\"Generated readings can only be written in the archive of the invented sensors.\");")
                    && src.Contains("foreach(var r in rows)if(!r.Sensore.Finto)throw new InvalidOperationException(\"Generated readings are only for the invented sensors.\");"), "the two guards of RegistraGenerate");
                string prog = Src(root, "Program.cs");
                Must(prog.Contains("using var archive=new Archivio(dbPath,config.Sensori,Arrivo.DecidiConOra){Tempo=time};") && !prog.Contains("DiProva=true"), "the real archive is never opened as «di prova»");
            }
            finally { Directory.Delete(dir, true); }
        });

        check("CONTRACT v0.4.40 (22.3 regola 9) due rotte di scrittura in più (dieci in tutto), solo sotto /pagina/configurazione/: dalla richiesta non arriva nulla che non sia la conferma", () =>
        {
            var routes = T(root, "SwissFm.Collector.Impostazioni.RotteConfigurazione");
            var all = (string[])routes.GetField("Scritture", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            Must(all.Length == 10 && all[8] == "/pagina/configurazione/sensori-finti/avvia" && all[9] == "/pagina/configurazione/sensori-finti/togli" && all.All(p => p.StartsWith("/pagina/configurazione/")), "ten write routes, none under /api: " + all.Length);
            bool Start(string json) => (bool)Call(routes, "RichiestaAvviaFinti", JsonNode.Parse(json)!.AsObject())!;
            bool Remove(string json) => (bool)Call(routes, "RichiestaTogliFinti", JsonNode.Parse(json)!.AsObject())!;
            Must(Start("{}") && !Start("{\"file\":\"x\"}") && !Start("{\"seme\":1}") && !Start("{\"conferma\":true}"), "start: exactly {}");
            Must(Remove("{\"conferma\":true}") && !Remove("{}") && !Remove("{\"conferma\":false}") && !Remove("{\"conferma\":\"true\"}") && !Remove("{\"conferma\":1}") && !Remove("{\"conferma\":true,\"file\":\"data/sensori.sqlite\"}"), "removal: exactly { conferma: true }");
            string src = Src(root, "Impostazioni", "RotteConfigurazione.cs");
            int a = src.IndexOf("app.MapPost(Radice+\"/sensori-finti/avvia\"", StringComparison.Ordinal), b = src.IndexOf("app.MapPost(Radice+\"/sensori-finti/togli\"", StringComparison.Ordinal), end = src.IndexOf("// ---- v0.4.38 (design 20.3)", b, StringComparison.Ordinal);
            Must(a > 0 && b > a && end > b, "the two routes are there");
            foreach (string body in new[] { src[a..b], src[b..end] })
                Must(body.Contains("if(!await Ammesso(ctx,true))return;") && body.Contains("var body=await Corpo(ctx);if(body is null)return;") && body.Contains("Interlocked.CompareExchange(ref inventedBusy,1,0)")
                    && body.IndexOf("Ammesso(ctx,true)", StringComparison.Ordinal) < body.IndexOf("Corpo(ctx)", StringComparison.Ordinal) && !body.Contains("viva.Annota") && !body.Contains("viva.Modifica"), "every protection first; nothing is written in the real configuration or in its register");
            Must(!src.Contains("\"/api/") , "no write route under /api");
        });

        check("CONTRACT v0.4.40 (22.3 regola 5) GET /api/letture non cambia e legge solo l'archivio vero; le altre rotte vedono i sensori finti solo per la pagina o con «finti=si»; il rapporto dei sensori finti è un file a parte", () =>
        {
            string web = Src(root, "Presentazione", "Web.cs");
            int at = web.IndexOf("app.MapGet(\"/api/letture\"", StringComparison.Ordinal);
            Must(at > 0, "the route is there");
            string handler = web[at..];
            Must(handler.Contains("\"SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id>@p0 AND (@p1 IS NULL OR osservata_utc>=@p1) ORDER BY id ASC LIMIT @p2\"")
                && handler.Contains("using var c=archive.Lettura();") && handler.Contains("await Write(ctx,200,new{letture=rows,ultimo_id=lastId,altre=more,archivio_id=archive.Identificativo});")
                && !handler.Contains("prova") && !handler.Contains("finti") && !handler.Contains("Finti"), "the contract with SwissFM Geo: same query, the real archive, nothing about invented sensors");
            Must(web.Contains("internal static bool ConFinti(HttpContext ctx)=>ctx.Request.Path.StartsWithSegments(\"/pagina\")||ctx.Request.Query[\"finti\"].ToString()==\"si\";"), "one rule for every other route");
            Must(web.Contains("private const string Csp=\"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'\";"), "the content policy is unchanged");
            string routes = Src(root, "Presentazione", "RotteAnalisi.cs");
            Must(routes.Contains("FintiAttivi? Finti(HttpContext ctx)=>prova is not null&&Web.ConFinti(ctx)?prova.Attivi:null;") && routes.Contains("\"FINTO_\"+f.Nome") && routes.Contains("SensoriFinti.FraseRapporto") && routes.Contains("\"SENSORI-FINTI-\""), "analysis routes and the separate report");
            Must(SensoriFinti.FraseRapporto == "DATI INVENTATI: sensori di prova, letture generate dal programma. Non sono misure." && SensoriFinti.FraseBanner.StartsWith("DATI INVENTATI: sensori di prova attivi."), "the two sentences");
            string program = Src(root, "Program.cs");
            int rep = program.IndexOf("private static int Rapporta", StringComparison.Ordinal);
            Must(rep > 0 && !program[rep..].Contains("prova") && !program[rep..].Contains("Finti"), "--rapporto and --esporta never look at the invented sensors");
            string graf = Src(root, "Presentazione", "RotteGrafici.cs");
            foreach (string r in new[] { "app.MapGet(\"/pagina/grafici\",Grafici);", "app.MapGet(\"/api/grafici\",Grafici);", "app.MapGet(\"/pagina/grafici/dettaglio\",Dettaglio);", "app.MapGet(\"/api/grafici/dettaglio\",Dettaglio);" })
                Must(graf.Contains(r), r);
            Must(!graf.Contains("MapPost") && !graf.Contains("INSERT") && !graf.Contains("UPDATE ") && !graf.Contains("DELETE "), "the routes of the view only read");
        });

        check("CONTRACT v0.4.40 (22.1, 22.3, 22.4) la pagina: sei viste con «Grafici», periodi 15 minuti … 7 giorni con 1 ora scelta, fermo/ripresa, una sola zona annunciata nella vista, avviso «DATI INVENTATI», conferma scritta nella pagina, nessuna animazione, tabelle a schede sul telefono", () =>
        {
            string html = Page(root, "index.html"), js = Page(root, "grafici.js"), css = Page(root, "grafici.css"), finti = Page(root, "finti.js"), analisi = Page(root, "analisi.js"), pagina = Page(root, "pagina.js");
            var views = System.Text.RegularExpressions.Regex.Matches(html, "<button type=\"button\" class=\"vista\" id=\"b-([a-z]+)\"").Select(m => m.Groups[1].Value).ToList();
            Must(string.Join(",", views) == "letture,grafici,analisi,escluse,confronto,verdetto,impostazioni", "six views and, since 0.4.42, «Misure contro modello» (seven): " + string.Join(",", views));
            Must(analisi.Contains("var VISTE = { letture: 'Adesso', grafici: 'Grafici', analisi: 'Qualità dei dati', escluse: 'Letture scartate', confronto: 'Misurato e previsto', verdetto: 'Misure contro modello', impostazioni: 'Impostazioni' };"), "the names of the views (v0.4.42: plus «Misure contro modello»)");
            var periods = System.Text.RegularExpressions.Regex.Matches(html, "data-finestra=\"([0-9a-z]+)\" aria-pressed=\"(true|false)\">([^<]+)<").Select(m => m.Groups[1].Value + ":" + m.Groups[2].Value + ":" + m.Groups[3].Value).ToList();
            Must(string.Join("|", periods) == "15m:false:15 minuti|1h:true:1 ora|6h:false:6 ore|24h:false:24 ore|7g:false:7 giorni", "the periods: " + string.Join("|", periods));
            Must(html.Contains("id=\"grafici-ferma\" aria-pressed=\"false\">Ferma l'aggiornamento</button>") && js.Contains("'Riprendi l\\'aggiornamento'") && js.Contains("'Aggiornato alle '"), "stop / resume, «Aggiornato alle»");
            Must(js.Contains("Il programma non risponde dalle ") && js.Contains("i grafici restano quelli dell\\'ultimo aggiornamento"), "said plainly when the program does not answer");
            // inside the view: ONE polite live region for the tiles (the announcement) plus the point read in the enlarged tile (moved by the person); «Aggiornato alle» is not announced
            int v0 = html.IndexOf("<div id=\"vista-grafici\"", StringComparison.Ordinal), v1 = html.IndexOf("<div id=\"vista-analisi\"", StringComparison.Ordinal);
            string view = html[v0..v1];
            Must(System.Text.RegularExpressions.Regex.Matches(view, "aria-live=\"polite\"").Count == 2 && view.Contains("id=\"grafici-annuncio\" role=\"status\" aria-live=\"polite\"") && view.Contains("id=\"dettaglio-punto\" role=\"status\" aria-live=\"polite\"")
                && view.Contains("<p class=\"piccolo\" id=\"grafici-aggiornato\">"), "live regions used sparingly");
            Must(js.Contains("if (cambi.length) annuncioP.textContent = cambi.join(' ');") && !js.Contains("setInterval("), "announced only when a state changes; no fixed-rate timer left running");
            Must(js.Contains("if (!guardata() || fermo) return;") && js.Contains("function guardata() { return aperta && !document.hidden; }"), "no request while the tab is hidden, another view is open or the update is stopped");
            Must(js.Contains("ev.key === 'ArrowLeft'") && js.Contains("ev.key === 'ArrowRight'") && html.Contains("<div id=\"dettaglio-disegno\" tabindex=\"0\" role=\"group\""), "the point is moved with the arrow keys");
            Must(js.Contains("'stroke-dasharray': '3 4'") && js.Contains("'stroke-dasharray': '12 5'") && js.Contains("'class': 'dubbio'") && js.Contains("var ETICHETTA_MODELLO = 'Previsto dal modello (anno tipo)';") && js.Contains("'Famiglia: raffronto'"), "model: short dashes; thresholds: long dashes; «da verificare»: triangles; the family is said");
            Must(html.Contains("<summary>Tabella dei punti disegnati</summary>") && html.Contains("Apri «Qualità dei dati» per questo sensore"), "table alternative and the link to the quality view");
            // no animation, no transition (the only mentions switch them off)
            string noComments = System.Text.RegularExpressions.Regex.Replace(css, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
            Must(System.Text.RegularExpressions.Regex.Matches(noComments, "transition|animation|@keyframes").Count == 2 && noComments.Contains("transition:none!important;animation:none!important") && noComments.Contains("@media (prefers-reduced-motion:reduce)"), "no animation of the lines");
            foreach (string page in new[] { js, finti })
                Must(!page.Contains("confirm(") && !page.Contains("alert(") && !page.Contains("prompt(") && !page.Contains("http://") && !page.Contains("https://") && !page.Contains("innerHTML") && !page.Contains("toLocaleString"), "no dialog of the browser, no external address, no HTML from text, numbers through the common functions");
            Must(html.Contains("<div id=\"banner-finti\" class=\"banner-finti\" role=\"status\" hidden>") && html.IndexOf("id=\"banner-finti\"", StringComparison.Ordinal) < html.IndexOf("<nav class=\"viste\"", StringComparison.Ordinal) && html.IndexOf("id=\"banner-finti\"", StringComparison.Ordinal) < html.IndexOf("<main>", StringComparison.Ordinal), "the banner is above every view");
            Must(finti.Contains("'DATI INVENTATI: sensori di prova attivi.'") && finti.Contains("'Le letture finte vengono cancellate. Le letture vere non vengono toccate.'") && finti.Contains("'Sì, togli i sensori finti'") && finti.Contains("{ conferma: true }") && finti.Contains("invia('/sensori-finti/avvia', {})"), "banner, confirmation in the page, the two requests carry nothing else");
            Must(html.Contains("id=\"finti-avvia\">Prova con sensori finti</button>") && html.Contains("id=\"banner-togli\">Togli i sensori finti</button>") && html.Contains("id=\"finti-togli\" hidden>Togli i sensori finti</button>"), "the buttons");
            Must(pagina.Contains("' · più ' + num(finti, 0) + (finti === 1 ? ' sensore finto (di prova)' : ' sensori finti (di prova)')") && pagina.Contains("el('span', { 'class': 'tag-finto' }, 'finto')"), "the summary counts the real sensors and says the invented ones apart; the mark next to the name");
            // 22.4 · the totals on a phone: cards, every cell with the name of its column, nothing hidden
            Must(analisi.Contains("td.setAttribute('data-label', heads[k] || '');") && analisi.Contains("function (t) { t.classList.add('schede'); }"), "the totals tables are marked");
            Must(noComments.Contains("@media (max-width:600px){") && noComments.Contains("table.schede td::before{content:attr(data-label);") && noComments.Contains("table.schede,table.schede tbody,table.schede tr,table.schede td{display:block;width:100%}") && !noComments.Contains("table.schede td{display:none"), "cards on a phone, no column hidden");
        });

        check("CONTRACT v0.4.40 versione 0.4.40 per il Raccoglitore e la biblioteca; SwissFM Geo resta 0.4.34; LEGGIMI con le novità della 0.4.40 sopra quelle della 0.4.39 e «Prova con sensori finti» nei primi passi, ASCII con CRLF; disegno, sezione 22", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24" && Collector(root).GetName().Version!.ToString(3) == "0.4.44", "Collector version");
            Must(typeof(Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version");
            Must(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>"), "SwissFM Geo DEV version");
            string dir = Path.Combine(root, "packaging", "raccoglitore");
            byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "LEGGIMI.txt"));
            string readme = Encoding.ASCII.GetString(bytes);
            Must(bytes.All(b => b < 128) && !readme.Replace("\r\n", "").Contains('\n') && !readme.Replace("\r\n", "").Contains('\r'), "LEGGIMI: ASCII, CRLF only");
            int n40 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.40", StringComparison.Ordinal), n39 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.39", StringComparison.Ordinal), steps = readme.IndexOf("\"Prova con sensori finti\"", StringComparison.Ordinal), auto = readme.IndexOf("AVVIO AUTOMATICO (Windows)", StringComparison.Ordinal);
            Must(readme.StartsWith("RACCOGLITORE DEI SENSORI - versione 0.4.44.24") && n40 > 0 && n40 < n39 && steps > 0 && steps < auto, "title, news above those of 0.4.39, the first steps name «Prova con sensori finti»");
            Must(readme.Contains("DATI INVENTATI") && readme.Contains("EnergyPlus") && readme.Contains("data\\prova.sqlite") && readme.Contains("\"PROVA-\"") && readme.Contains("NON manda notifiche"), "the news name the banner, the format, the separate files and the reserved prefix");
            foreach (string f in new[] { "Avvia_Raccoglitore.cmd", "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" })
            {
                byte[] b = File.ReadAllBytes(Path.Combine(dir, f)); string text = Encoding.ASCII.GetString(b);
                Must(b.All(x => x < 128) && !text.Replace("\r\n", "").Contains('\n') && text.Contains("v0.4.44.24"), f + ": ASCII, CRLF, version 0.4.43");
            }
            string design = File.ReadAllText(Path.Combine(root, "docs", "designs", "analisi-telemetria.md"));
            Must(design.Contains("# Aggiunta del 04.12.2026 (v0.4.40) · Grafici in tempo reale, curva del modello, sensori di prova") && design.Contains("## 22 · I quattro punti") && design.Contains("## 22.3 · Sensori di prova") && design.Contains("## 22.9 · Scelte fatte da chi ha realizzato")
                && design.IndexOf("(v0.4.40)", StringComparison.Ordinal) > design.IndexOf("## 21.9", StringComparison.Ordinal), "the design has section 22, after section 21");
            Must(File.ReadAllText(Path.Combine(root, "docs", "RACCOGLITORE_V0431.md")).Contains("## v0.4.40 ·") && File.ReadAllText(Path.Combine(root, "README.md")).Contains("\n# Raccoglitore dei sensori v0.4.40 ") /* v0.4.41: the block of 0.4.40 is now the second one */, "the note and the README");
        });
    }
}
