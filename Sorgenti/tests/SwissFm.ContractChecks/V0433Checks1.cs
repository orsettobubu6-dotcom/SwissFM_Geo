using System.Globalization;
using System.Reflection;
using System.Text.Json;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.33 · The new rules of the library (docs/designs/analisi-telemetria.md, sections 9-13): excluded readings («escluse v1»), the side-by-side
/// comparison, the hourly model, the measured energy of an hour, the comparison with the model («confronto v1») and the reason of an exclusion
/// decided at arrival. Fixed instants only (never the clock); the Swiss time zone is handed in, as the Collector does.
/// </summary>
static class V0433Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);
    private static string Js(object o) => JsonSerializer.Serialize(o);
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

    private static Lettura V(DateTime t, long milli = 800000) => new(t, milli, QualitaLettura.Valida, null);
    private static Lettura S(DateTime t, long milli, string? why) => new(t, milli, QualitaLettura.DaVerificare, why);
    private static Lettura R(DateTime t, long milli, string? why) => new(t, milli, QualitaLettura.Rifiutata, why);

    /// <summary>A model of the year 2023 (not a leap year) whose value for each hour is «f(key)».</summary>
    private static ModelloOrario Model(Func<int, decimal> f, bool legale = false, int year = 2023, bool withLeapDay = false)
    {
        var rows = new List<(string, string)>();
        var t = new DateTime(year, 1, 1, 0, 0, 0);
        for (; t.Year == year; t = t.AddHours(1))
        {
            if (t.Month == 2 && t.Day == 29 && !withLeapDay) continue;
            int key = ModelloOrario.Chiave(t.Month, t.Day, t.Hour);
            rows.Add((t.ToString("yyyy-MM-dd HH:mm:ss", Inv), f(key).ToString(Inv)));
        }
        var (m, why, _, _) = ModelloOrario.Costruisci(rows, legale);
        return m ?? throw new Exception("model refused: " + why);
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
        throw new Exception("The collector is not built (src/SwissFm.Collector/bin/<configuration>/net10.0/SwissFm.Raccoglitore.dll): build the solution first.");
    }

    public static void Run(Action<string, Action> check, string root)
    {
        // ---------------- excluded readings ----------------
        check("CONTRACT v0.4.33 escluse: per motivo, per giorno locale svizzero (a cavallo della mezzanotte), per ora, serie più lunga, minimo, massimo e mediana", () =>
        {
            var l = new List<Lettura>
            {
                R(U(2026,11,20,10,0), 5000000, "VALORE_IMPOSSIBILE"),
                R(U(2026,11,20,10,5), -300000, "INDICE_NEGATIVO"),
                V(U(2026,11,20,10,10)),
                S(U(2026,11,20,22,59,59), 7000000, "INDICE_IN_CALO"),     // 23:59:59 local, day 20
                S(U(2026,11,20,23,0,0), 9000000, "INDICE_FUORI_ORDINE"),  // 00:00:00 local, day 21
                S(U(2026,11,21,5,0), 100000, null),                        // written before v0.4.33: no reason
                R(U(2026,11,21,5,5), 250000, ""),
            };
            var r = Escluse.Calcola(l, U(2026,11,20), U(2026,11,22), U(2026,12,1), Fuso());
            Must(r.Calcolabile && r.Metodo == "escluse v1" && r.Base.Metodo == "escluse v1", Js(r));
            Must(r.LettureTotali == 7 && r.LettureValide == 1 && r.Escluse == 6 && r.DaVerificare == 3 && r.Rifiutate == 3 && r.QuotaEscluse == 85.7m, Js(r));
            Must(r.Base.LettureTotali == 7 && r.Base.LettureValide == 1 && r.Base.LettureEscluse == 6, Js(r.Base));
            var by = r.PerMotivo.ToDictionary(x => x.Motivo, x => x.Letture);
            Must(by["VALORE_IMPOSSIBILE"] == 1 && by["INDICE_NEGATIVO"] == 1 && by["INDICE_IN_CALO"] == 1 && by["INDICE_FUORI_ORDINE"] == 1 && by["MOTIVO_NON_REGISTRATO"] == 2, Js(r.PerMotivo));
            Must(r.PerMotivo.Select(x => x.Motivo).SequenceEqual(MotiviEsclusione.Tutti), "fixed order of the reasons");
            Must(r.PerGiorno.Count == 3 && r.PerGiorno[0].Giorno == "2026-11-20" && r.PerGiorno[1].Giorno == "2026-11-21" && r.PerGiorno[2].Giorno == "2026-11-22", Js(r.PerGiorno));
            Must(r.PerGiorno[0] == new GiornoEscluse("2026-11-20", 3, 1, 2) && r.PerGiorno[1] == new GiornoEscluse("2026-11-21", 3, 2, 1) && r.PerGiorno[2] == new GiornoEscluse("2026-11-22", 0, 0, 0), Js(r.PerGiorno));
            Must(r.PerOra.Count == 24 && r.PerOra[11] == 2 && r.PerOra[23] == 1 && r.PerOra[0] == 1 && r.PerOra[6] == 2 && r.PerOra.Sum() == 6, Js(r.PerOra));
            Must(r.SeriePiuLunga is { Numero: 4 } s && s.InizioUtc == U(2026,11,20,22,59,59) && s.FineUtc == U(2026,11,21,5,5), Js(r.SeriePiuLunga!));
            Must(r.MinimoMilli == -300000 && r.MassimoMilli == 9000000 && r.MedianoMilli == 250000, "min, max, median by nearest rank (lower middle of 6): " + Js(r));
        });
        check("CONTRACT v0.4.33 escluse: i giorni locali nel cambio dell'ora (29.03.2026 ha 23 ore, 25.10.2026 ne ha 25) e le ore del giorno", () =>
        {
            var spring = new List<Lettura>
            {
                R(U(2026,3,28,22,59,59), 1, "VALORE_IMPOSSIBILE"), R(U(2026,3,28,23,0,0), 2, "VALORE_IMPOSSIBILE"), R(U(2026,3,29,0,59,59), 3, "VALORE_IMPOSSIBILE"),
                R(U(2026,3,29,1,0,0), 4, "VALORE_IMPOSSIBILE"), R(U(2026,3,29,21,59,59), 5, "VALORE_IMPOSSIBILE"), R(U(2026,3,29,22,0,0), 6, "VALORE_IMPOSSIBILE"),
            };
            var r = Escluse.Calcola(spring, U(2026,3,28), U(2026,3,30), U(2026,12,1), Fuso());
            Must(r.PerGiorno.Select(g => (g.Giorno, g.Escluse)).SequenceEqual(new[] { ("2026-03-28", 1L), ("2026-03-29", 4L), ("2026-03-30", 1L) }), Js(r.PerGiorno));
            Must(r.PerOra[23] == 2 && r.PerOra[0] == 2 && r.PerOra[1] == 1 && r.PerOra[2] == 0 && r.PerOra[3] == 1, "hour 2 does not exist on 29.03: " + Js(r.PerOra));
            var autumn = new List<Lettura>
            {
                R(U(2026,10,24,21,59,59), 1, "VALORE_IMPOSSIBILE"), R(U(2026,10,24,22,0,0), 2, "VALORE_IMPOSSIBILE"), R(U(2026,10,25,0,30,0), 3, "VALORE_IMPOSSIBILE"),
                R(U(2026,10,25,1,30,0), 4, "VALORE_IMPOSSIBILE"), R(U(2026,10,25,22,59,59), 5, "VALORE_IMPOSSIBILE"), R(U(2026,10,25,23,0,0), 6, "VALORE_IMPOSSIBILE"),
            };
            var a = Escluse.Calcola(autumn, U(2026,10,24), U(2026,10,26), U(2026,12,1), Fuso());
            Must(a.PerGiorno.Select(g => (g.Giorno, g.Escluse)).SequenceEqual(new[] { ("2026-10-24", 1L), ("2026-10-25", 4L), ("2026-10-26", 1L) }), Js(a.PerGiorno));
            Must(a.PerOra[2] == 2 && a.PerOra[23] == 2 && a.PerOra[0] == 2, "hour 2 happens twice on 25.10: " + Js(a.PerOra));
            // summer midnight: 21:59:59 UTC is still the 14th, 22:00:00 UTC is the 15th
            var summer = Escluse.Calcola(new[] { R(U(2026,7,14,21,59,59), 1, null), R(U(2026,7,14,22,0,0), 1, null) }, U(2026,7,14), U(2026,7,15,12), U(2026,12,1), Fuso());
            Must(summer.PerGiorno.Select(g => (g.Giorno, g.Escluse)).SequenceEqual(new[] { ("2026-07-14", 1L), ("2026-07-15", 1L) }), Js(summer.PerGiorno));
        });
        check("CONTRACT v0.4.33 escluse: la serie più lunga si spezza con una lettura valida, vince la prima fra pari; le fuori periodo non contano; zero escluse è un risultato certo", () =>
        {
            var l = new List<Lettura> { S(U(2026,11,20,9,0), 1, null), S(U(2026,11,20,10,0), 1, null), V(U(2026,11,20,10,5)), S(U(2026,11,20,10,10), 2, null), S(U(2026,11,20,10,15), 3, null), V(U(2026,11,20,10,20)) };
            var r = Escluse.Calcola(l, U(2026,11,20,10), U(2026,11,20,12), U(2026,12,1), Fuso());
            Must(r.Escluse == 3 && r.LettureTotali == 5 && r.SeriePiuLunga is { Numero: 2 } s && s.InizioUtc == U(2026,11,20,10,10) && s.FineUtc == U(2026,11,20,10,15), "09:00 is outside: " + Js(r));
            var tie = Escluse.Calcola(new List<Lettura> { S(U(2026,11,20,10,0), 1, null), V(U(2026,11,20,10,5)), S(U(2026,11,20,10,10), 1, null) }, U(2026,11,20,10), U(2026,11,20,12), U(2026,12,1), Fuso());
            Must(tie.SeriePiuLunga is { Numero: 1 } t && t.InizioUtc == U(2026,11,20,10,0), "equal runs: the first");
            var none = Escluse.Calcola(new List<Lettura> { V(U(2026,11,20,10,0)), V(U(2026,11,20,10,5)) }, U(2026,11,20,10), U(2026,11,20,12), U(2026,12,1), Fuso());
            Must(none.Calcolabile && none.Escluse == 0 && none.LettureTotali == 2 && none.QuotaEscluse == 0m && none.SeriePiuLunga is null && none.MinimoMilli is null && none.MassimoMilli is null && none.MedianoMilli is null, Js(none));
            Must(none.PerMotivo.All(x => x.Letture == 0) && none.PerOra.All(x => x == 0) && none.PerGiorno.All(g => g.Escluse == 0), "zero is a result: " + Js(none));
            var empty = Escluse.Calcola(new List<Lettura>(), U(2026,11,20,10), U(2026,11,20,12), U(2026,12,1), Fuso());
            Must(empty.Calcolabile && empty.LettureTotali == 0 && empty.QuotaEscluse is null, "no readings: share is not a zero: " + Js(empty));
            var future = Escluse.Calcola(new List<Lettura>(), U(2026,12,2), U(2026,12,3), U(2026,12,1), Fuso());
            Must(!future.Calcolabile && !string.IsNullOrWhiteSpace(future.Motivo), "a period that has not begun is not computable");
            var input = l.ToList();var again = Escluse.Calcola(l, U(2026,11,20,10), U(2026,11,20,12), U(2026,12,1), Fuso());
            Must(l.SequenceEqual(input) && Js(again) == Js(r), "same input, same result, input untouched");
        });
        check("CONTRACT v0.4.33 scarti: numero per motivo e per giorno locale, sempre calcolabile, solo i messaggi del periodo", () =>
        {
            var d = new List<(DateTime, string)>
            {
                (U(2026,11,20,22,59,59), "DOPPIONE"), (U(2026,11,20,23,0,0), "ILLEGGIBILE"), (U(2026,11,21,3,0,0), "ILLEGGIBILE"), (U(2026,11,21,4,0,0), "TROPPO_VICINA"),
                (U(2026,11,21,5,0,0), "RIPETUTA"), (U(2026,11,21,6,0,0), "INDIRIZZO_SCONOSCIUTO"), (U(2026,11,19,12,0,0), "DOPPIONE"),   // the last one is before the period
            };
            var r = Escluse.CalcolaScarti(d, U(2026,11,20), U(2026,11,22), U(2026,12,1), Fuso());
            Must(r.Totale == 6 && r.Metodo == "escluse v1", Js(r));
            var by = r.PerMotivo.ToDictionary(x => x.Motivo, x => x.Scarti);
            Must(by["DOPPIONE"] == 1 && by["ILLEGGIBILE"] == 2 && by["TROPPO_VICINA"] == 1 && by["RIPETUTA"] == 1 && by["INDIRIZZO_SCONOSCIUTO"] == 1, Js(r.PerMotivo));
            Must(r.PerGiorno.Select(g => (g.Giorno, g.Totale)).SequenceEqual(new[] { ("2026-11-20", 1L), ("2026-11-21", 5L), ("2026-11-22", 0L) }), Js(r.PerGiorno));
            var zero = Escluse.CalcolaScarti(new List<(DateTime, string)>(), U(2026,11,20), U(2026,11,22), U(2026,12,1), Fuso());
            Must(zero.Totale == 0 && zero.PerMotivo.All(x => x.Scarti == 0), "no discards is a certain zero");
        });

        // ---------------- side-by-side comparison ----------------
        check("CONTRACT v0.4.33 raffronto: una lettura rifiutata che riempie un buco: copertura «tutte» maggiore, effetto positivo", () =>
        {
            var l = new List<Lettura> { V(U(2026,11,20,10,0)), R(U(2026,11,20,10,10), -5, "VALORE_IMPOSSIBILE"), V(U(2026,11,20,10,20)), V(U(2026,11,20,10,25)) };
            var r = Raffronto.CalcolaCopertura(l, U(2026,11,20,10), U(2026,11,20,10,30), U(2026,11,20,13), 300);
            Must(r.Metodo == "raffronto v1" && r.SoloValide.Calcolabile && r.Tutte.Calcolabile, Js(r));
            Must(r.SoloValide.CoperturaPct == 66.6m && r.SoloValide.NumeroBuchi == 1 && r.SoloValide.DurataTotaleBuchiSecondi == 600, "valid only: hole 10:10-10:20: " + Js(r.SoloValide));
            Must(r.Tutte.CoperturaPct == 100.0m && r.Tutte.NumeroBuchi == 0, "all readings: no hole: " + Js(r.Tutte));
            Must(r.Effetto.Calcolabile && r.Effetto.Punti == 33.4m && r.Effetto.TempoCopertoSecondi == 600, Js(r.Effetto));
            Must(r.SoloValide.LettureValide == 3 && r.SoloValide.Escluse.Rifiutate == 1 && r.Tutte.LettureValide == 4, "valid: 3 + 1 excluded; all: 4 readings used");
            Must(r.SoloValide.Base.Metodo == "copertura v1" && r.Tutte.Base.Metodo == "copertura v1", "the two calculations are those of copertura v1");
        });
        check("CONTRACT v0.4.33 raffronto: una soglia superata solo da una lettura rifiutata: 0 episodi certi, 1 con tutte; uno dei due non calcolabile: effetto nullo", () =>
        {
            var l = new List<Lettura>();
            for (int i = 0; i < 24; i++) if (i != 6) l.Add(V(U(2026,11,20,10,0).AddMinutes(5 * i)));   // 10:30 missing among the valid ones
            l.Add(R(U(2026,11,20,10,30), 1500000, "VALORE_IMPOSSIBILE"));
            var r = Raffronto.CalcolaSoglia(l, Confronto.Sopra, 1000000, 0, U(2026,11,20,10), U(2026,11,20,12), U(2026,11,20,13), 300);
            Must(r.SoloValide.Calcolabile && r.SoloValide.TotaleEpisodi == 0 && r.SoloValide.TempoOltreSogliaSecondi == 0, "certain: " + Js(r.SoloValide.TotaleEpisodi!));
            Must(r.Tutte.Calcolabile && r.Tutte.TotaleEpisodi == 1 && r.Tutte.TempoOltreSogliaSecondi == 300, Js(r.Tutte));
            Must(r.Effetto.Calcolabile && r.Effetto.Episodi == 1 && r.Effetto.TempoOltreSogliaSecondi == 300, Js(r.Effetto));
            // valid readings too few: «solo valide» is not computable, so the difference is null with a sentence
            var few = new List<Lettura> { V(U(2026,11,20,10,0)), V(U(2026,11,20,10,5)) };
            for (int i = 2; i < 24; i++) few.Add(S(U(2026,11,20,10,0).AddMinutes(5 * i), 800000, null));
            var f = Raffronto.CalcolaSoglia(few, Confronto.Sopra, 1000000, 0, U(2026,11,20,10), U(2026,11,20,12), U(2026,11,20,13), 300);
            Must(!f.SoloValide.Calcolabile && f.Tutte.Calcolabile && !f.Effetto.Calcolabile && f.Effetto.Episodi is null && f.Effetto.TempoOltreSogliaSecondi is null && !string.IsNullOrWhiteSpace(f.Effetto.Motivo), Js(f.Effetto));
            var c = Raffronto.CalcolaCopertura(few, U(2026,11,20,10), U(2026,11,20,12), U(2026,11,20,13), 300);
            Must(!c.SoloValide.Calcolabile || c.SoloValide.CoperturaPct < 50, "valid only is under 50 %");
            var none = Raffronto.CalcolaCopertura(new List<Lettura>(), U(2026,11,20,10), U(2026,11,20,12), U(2026,11,20,13), 300);
            Must(!none.Effetto.Calcolabile && none.Effetto.Punti is null && none.Effetto.TempoCopertoSecondi is null, "no reading at all: effect null");
            var input = l.ToList();Raffronto.CalcolaSoglia(l, Confronto.Sopra, 1000000, 0, U(2026,11,20,10), U(2026,11,20,12), U(2026,11,20,13), 300);
            Must(l.SequenceEqual(input), "input untouched");
        });

        // ---------------- hourly model ----------------
        check("CONTRACT v0.4.33 modello: allineamento solare (UTC+1) e legale, in inverno e in estate, qualunque sia l'anno", () =>
        {
            var m = Model(k => k + 1);   // value = key + 1, key = (day of a non-leap year − 1)·24 + hour
            Must(m.Ore == 8760 && ModelloOrario.Chiave(11, 20, 11) == 7763 && ModelloOrario.Chiave(7, 14, 12) == 4668, "keys by hand: Nov 20 = day 324, Jul 14 = day 195");
            Must(m.Valore(U(2026,11,20,10), null) == 7764m, "solar, winter: 10:00 UTC = 11:00 → key 7763");
            var legale = Model(k => k + 1, true);
            Must(legale.Valore(U(2026,11,20,10), Fuso()) == 7764m, "legal, winter: CET = UTC+1, same as solar");
            Must(m.Valore(U(2026,7,14,10), null) == 4668m, "solar, summer: 10:00 UTC = 11:00 → key 4667");
            Must(legale.Valore(U(2026,7,14,10), Fuso()) == 4669m, "legal, summer: 10:00 UTC = 12:00 CEST → key 4668");
            Must(m.Valore(U(2031,7,14,10), null) == m.Valore(U(2026,7,14,10), null), "the year does not matter");
            Must(m.Valore(U(2026,12,31,23), null) == 1m, "solar: 23:00 UTC on Dec 31 is 00:00 on Jan 1 → key 0");
            Must(legale.Valore(U(2026,6,30,22), Fuso()) == 4345m, "legal: 22:00 UTC on Jun 30 is 00:00 CEST on Jul 1 → key 4344");
            Must(legale.Valore(U(2026,10,25,0), Fuso()) == 7131m && legale.Valore(U(2026,10,25,1), Fuso()) == 7131m, "the repeated hour 02:00 of 25.10 meets the same row twice");
            Must(legale.Legale && !m.Legale, "the flag is kept");
            Throws<ArgumentNullException>(() => legale.Valore(U(2026,7,14,10), null));
        });
        check("CONTRACT v0.4.33 modello: il 29 febbraio usa il 28; un file di un anno bisestile vale come uno di un anno comune", () =>
        {
            var m = Model(k => k + 1);
            Must(m.Valore(U(2024,2,29,10), null) == 1404m && m.Valore(U(2024,2,28,10), null) == 1404m, "29 February → 28 February, 11:00 solar → key 58·24+11 = 1403");
            Must(m.Valore(U(2024,3,1,10), null) == 1428m, "1 March is the day after the 28th in the typical year (no shift): key 59·24+11 = 1427");
            var leap = Model(k => k + 1, false, 2024, true);   // 8784 rows with 29 February: its rows are left out
            Must(leap.Ore == 8760 && leap.Valore(U(2026,2,28,10), null) == 1404m && leap.Valore(U(2026,3,1,10), null) == 1428m, "leap-year file accepted: 8760 hours");
        });
        check("CONTRACT v0.4.33 modello: meno di 8'760 ore valide è rifiutato con una frase; la stessa ora due volte pure; righe non leggibili non contano", () =>
        {
            var rows = new List<(string, string)>();
            for (var t = new DateTime(2023, 1, 1); t.Year == 2023; t = t.AddHours(1)) rows.Add((t.ToString("yyyy-MM-dd HH:mm:ss", Inv), "1.5"));
            Must(ModelloOrario.Costruisci(rows, false).Modello is not null, "8760 rows are accepted");
            var short1 = rows.Take(8759).ToList();
            var (m1, why1, valid1, bad1) = ModelloOrario.Costruisci(short1, false);
            Must(m1 is null && valid1 == 8759 && why1!.Contains("8759") && why1.Contains("8760"), why1 ?? "");
            var broken = rows.ToList();broken[100] = ("non è una data", "1.5");broken[200] = (rows[200].Item1, "abc");broken[300] = (rows[300].Item1, "-4");
            var (m2, why2, valid2, bad2) = ModelloOrario.Costruisci(broken, false);
            Must(m2 is null && valid2 == 8757 && bad2 == 3 && why2!.Contains("8757") && why2.Contains("3 righe"), why2 ?? "");
            var twice = rows.ToList();twice.Add(rows[10]);
            var (m3, why3, _, _) = ModelloOrario.Costruisci(twice, false);
            Must(m3 is null && why3!.Contains("ripete la stessa ora"), why3 ?? "");
            var halfHour = rows.ToList();halfHour[50] = ("2023-01-03 02:30:00", "1.5");
            Must(ModelloOrario.Costruisci(halfHour, false).Modello is null, "a row that is not a whole hour is not valid");
            var formats = new List<(string, string)>(rows);formats[0] = ("01.01.2023 00:00", "2");formats[1] = ("2023-01-01T01:00:00", "1e0");
            var (m4, why4, _, _) = ModelloOrario.Costruisci(formats, false);
            Must(m4 is not null && m4.Valori[0] == 2m && m4.Valori[1] == 1m, why4 ?? "other date forms and exponents are read");
            Must(ModelloOrario.Costruisci(new List<(string, string)>(), false).Modello is null, "an empty list is refused");
        });
        check("CONTRACT v0.4.33 modello: la colonna si trova anche in minuscolo e il formato semplice «timestamp;…» si legge (lettura del file nel Collector)", () =>
        {
            var asm = Collector(root);
            var type = asm.GetType("SwissFm.Collector.Modelli.LettoreModello") ?? throw new Exception("LettoreModello not found");
            var load = type.GetMethod("Carica", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("Carica not found");
            string dir = Path.Combine(Path.GetTempPath(), "v0433-" + Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            try
            {
                var lines = new List<string> { "date,e_sys_kwh,qh_sys_kwh" };
                for (var t = new DateTime(2023, 1, 1); t.Year == 2023; t = t.AddHours(1)) lines.Add(t.ToString("yyyy-MM-dd HH:mm:ss", Inv) + ",3.5,1");
                string f1 = Path.Combine(dir, "a.csv");File.WriteAllText(f1, string.Join("\n", lines) + "\n");
                var r1 = ((ModelloOrario? M, string? W, string? P))Tuple2(load.Invoke(null, new object[] { f1, "E_SYS_KWH", false })!);
                Must(r1.M is not null && r1.M.Valori.All(v => v == 3.5m), "column found whatever the capitals: " + r1.P);
                var r2 = Tuple2(load.Invoke(null, new object[] { f1, "Non_c_e", false })!);
                Must(r2.M is null && r2.W == "colonna" && r2.P!.Contains("Non_c_e") && r2.P.Contains("e_sys_kwh"), "absent column: " + r2.P);
                var semi = new List<string> { "timestamp;valore" };
                for (var t = new DateTime(2023, 1, 1); t.Year == 2023; t = t.AddHours(1)) semi.Add(t.ToString("dd.MM.yyyy HH:mm", Inv) + ";2.25");
                string f2 = Path.Combine(dir, "b.csv");File.WriteAllText(f2, "﻿" + string.Join("\r\n", semi) + "\r\n");
                var r3 = Tuple2(load.Invoke(null, new object[] { f2, "Valore", true })!);
                Must(r3.M is not null && r3.M.Legale && r3.M.Valori.All(v => v == 2.25m), "timestamp;… with a BOM and CRLF: " + r3.P);
                var r4 = Tuple2(load.Invoke(null, new object[] { Path.Combine(dir, "manca.csv"), "x", false })!);
                Must(r4.M is null && r4.W == "file" && r4.P!.Contains("non esiste"), r4.P ?? "");
                File.WriteAllText(Path.Combine(dir, "c.csv"), "# commento\nDATE,E_sys_kWh\n");
                var r5 = Tuple2(load.Invoke(null, new object[] { Path.Combine(dir, "c.csv"), "E_sys_kWh", false })!);
                Must(r5.M is null, "a first line of comment is not a header: it is refused");
            }
            finally { Directory.Delete(dir, true); }
        });

        // ---------------- measured energy of one hour ----------------
        check("CONTRACT v0.4.33 energia oraria da contatore: differenza esatta; lettura più vecchia di 2·T, mancante, stessa lettura o differenza negativa: non calcolabile", () =>
        {
            var h = U(2026,11,20,10);
            var exact = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,10,0), 500000), (U(2026,11,20,11,0), 503250) }, h, 300);
            Must(exact.Kwh == 3.25m && exact.Motivo is null && exact.OraUtc == h, Js(exact));
            var near = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,9,55), 1000000), (U(2026,11,20,10,55), 1012500) }, h, 300);
            Must(near.Kwh == 12.5m, "readings 5 minutes before the borders are fine: " + Js(near));
            var edge = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,9,50,0), 1000000), (U(2026,11,20,10,50,0), 1005000) }, h, 300);
            Must(edge.Kwh == 5m, "exactly 2·T old is accepted: " + Js(edge));
            var old1 = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,9,49,59), 1000000), (U(2026,11,20,10,50,0), 1005000) }, h, 300);
            Must(old1.Kwh is null && !string.IsNullOrWhiteSpace(old1.Motivo), "start reading 2·T + 1 s old: " + Js(old1));
            var old2 = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,10,0,0), 1000000), (U(2026,11,20,10,49,59), 1005000) }, h, 300);
            Must(old2.Kwh is null, "end reading 2·T + 1 s before the end of the hour: " + Js(old2));
            Must(EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,10,0), 5) }, h, 300).Kwh is null, "no reading at the end of the hour");
            Must(EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,11,0), 5) }, h, 300).Kwh is null, "no reading at the start of the hour");
            Must(EnergiaOraria.DaContatore(new List<(DateTime, long)>(), h, 300).Kwh is null, "no reading");
            var neg = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,10,0), 500000), (U(2026,11,20,10,55), 499000) }, h, 300);
            Must(neg.Kwh is null && !string.IsNullOrWhiteSpace(neg.Motivo), "negative difference: " + Js(neg));
            var same = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,9,55), 500000) }, h, 3600);
            Must(same.Kwh is null, "the same reading at both ends: nothing was read inside the hour, not a zero: " + Js(same));
            var zero = EnergiaOraria.DaContatore(new List<(DateTime, long)> { (U(2026,11,20,10,0), 500000), (U(2026,11,20,10,55), 500000) }, h, 300);
            Must(zero.Kwh == 0m, "a real zero consumption is a zero");
            Throws<ArgumentException>(() => EnergiaOraria.DaContatore(new List<(DateTime, long)>(), U(2026,11,20,10,30), 300));
        });
        check("CONTRACT v0.4.33 energia oraria da potenza: media delle letture dell'ora, copertura dell'ora sotto il 50 % non calcolabile (50.0 % sì), W convertiti in kW", () =>
        {
            var h = U(2026,11,20,10);
            var six = Enumerable.Range(0, 6).Select(i => (U(2026,11,20,10,0).AddMinutes(10 * i), (long)(2000 * (i + 1)))).ToList();   // 2,4,6,8,10,12 kW
            var mean = EnergiaOraria.DaPotenza(six, h, 600, false);
            Must(mean.Kwh == 7m, "mean of 2…12 kW times one hour: " + Js(mean));
            var low = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,10,0), 5000) }, h, 300, false);
            Must(low.Kwh is null && !string.IsNullOrWhiteSpace(low.Motivo), "10 of 60 minutes covered: " + Js(low));
            var half = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,10,0,0), 5000) }, h, 900, false);
            Must(half.Kwh == 5m, "exactly 50.0 % covered is computable: " + Js(half));
            var half2 = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,10,30,0), 5000) }, h, 900, false);
            Must(half2.Kwh == 5m, "a reading at 10:30:00 covers 10:30-11:00 = 50.0 %: " + Js(half2));
            var under = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,10,30,1), 5000) }, h, 900, false);
            Must(under.Kwh is null, "a reading at 10:30:01 covers 1799 s = 49.9 %, not computable: " + Js(under));
            var watt = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,10,0), 2000000), (U(2026,11,20,10,30), 4000000) }, h, 900, true);
            Must(watt.Kwh == 3m, "2000 W and 4000 W: mean 3000 W = 3 kW → 3 kWh: " + Js(watt));
            var prior = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,9,50), 5000) }, h, 3600, false);
            Must(prior.Kwh is null, "the reading before the hour covers it but nothing was read inside: not computable: " + Js(prior));
            var coverPrior = EnergiaOraria.DaPotenza(new List<(DateTime, long)> { (U(2026,11,20,9,50), 3000), (U(2026,11,20,10,40), 6000) }, h, 900, false);
            Must(coverPrior.Kwh == 6m, "the reading before the hour covers its start (1800 s window → until 10:20), the one at 10:40 covers until 11:00: 100 %, mean of the readings inside the hour: " + Js(coverPrior));
            var series = EnergiaOraria.Serie(six, false, false, 600, new[] { h, h.AddHours(1) });
            Must(series.Count == 2 && series[0].Kwh == 7m, "series: the hour with the readings");
        });

        // ---------------- comparison with the model ----------------
        // value of the model for a given key = hour of the day (local, solar): 11 kWh at 11:00 … 16 kWh at 16:00
        var byHour = Model(k => k % 24);
        check("CONTRACT v0.4.33 confronto: il modello conta solo le ore usate; scarto in kWh e %, ore usate su ore del periodo, doppio calcolo, ore con escluse a parte", () =>
        {
            var l = new List<Lettura>
            {
                V(U(2026,11,20,10), 100000), V(U(2026,11,20,11), 110000), V(U(2026,11,20,12), 125000), V(U(2026,11,20,13), 145000), V(U(2026,11,20,16), 200000),
                S(U(2026,11,20,14), 150000, "INDICE_FUORI_ORDINE"), R(U(2026,11,20,15), 170000, "INDICE_FUORI_ORDINE"),
            };
            var data = new List<DatiMisura> { new(true, false, 300, l) };
            var r = ConfrontoModello.Calcola(byHour, data, U(2026,11,20,10), U(2026,11,20,16), U(2026,12,1), Fuso());
            Must(r.Metodo == "confronto v1" && r.Base.Metodo == "confronto v1" && r.Base.OreDelPeriodo == 6 && r.Base.OreUsate == 3 && r.Base.QuotaOrePct == 50.0m && !r.Base.OraLegale, Js(r.Base));
            var v = r.SoloValide;
            Must(v.Etichetta == "solo valide" && v.OreDelPeriodo == 6 && v.OreUsate == 3 && v.Calcolabile && !v.Parziale && v.TotaleParziale is null, "exactly 50 % of the hours is computable: " + Js(v));
            Must(v.Totale!.MisuratoKwh == 45m && v.Totale.ModelloKwh == 36m && v.Totale.ScartoKwh == 9m && v.Totale.ScartoPct == 25.0m, "the model counts only the three hours used (11+12+13), not 81: " + Js(v.Totale));
            var t = r.Tutte;
            Must(t.Etichetta == "tutte le letture" && t.OreUsate == 6 && t.Calcolabile && t.Totale!.MisuratoKwh == 100m && t.Totale.ModelloKwh == 81m && t.Totale.ScartoKwh == 19m && t.Totale.ScartoPct == 23.5m, Js(t.Totale!));
            Must(r.OreConEscluse == 2, "hours 14 and 15 hold an excluded reading: " + r.OreConEscluse);
            var sv = v.Scarto;
            Must(sv.OreUsate == new StatisticheScarto(3, 3m, 3m, -1m, 7m, 2, 1, 0), "hand-made: -1, 3, 7: " + Js(sv.OreUsate));
            Must(sv.OreSenzaEscluse == sv.OreUsate && sv.OreConEscluse.Ore == 0 && sv.OreConEscluse.Media is null, "no used hour holds an excluded reading in «solo valide»: " + Js(sv));
            var st = t.Scarto;
            Must(st.OreUsate == new StatisticheScarto(6, 3.167m, 3m, -9m, 14m, 4, 2, 0), "-9,-1,3,5,7,14: mean 19/6 = 3.167, median rank 3, p10 rank 1, p90 rank 6: " + Js(st.OreUsate));
            Must(st.OreSenzaEscluse == new StatisticheScarto(4, 0m, -1m, -9m, 7m, 2, 2, 0), "hours 10-13: -9,-1,3,7: " + Js(st.OreSenzaEscluse));
            Must(st.OreConEscluse == new StatisticheScarto(2, 9.5m, 5m, 5m, 14m, 2, 0, 0), "hours 14-15: 5, 14: " + Js(st.OreConEscluse));
            var e = r.Effetto;
            Must(e.Calcolabile && e.OreUsate == 3 && e.ScartoKwh == 10m && e.ScartoPctPunti == -1.5m, Js(e));
            Must(v.PerGiorno.Count == 1 && v.PerGiorno[0].Giorno == "2026-11-20" && v.PerGiorno[0].OreDelGiorno == 6 && v.PerGiorno[0].OreUsate == 3 && v.PerGiorno[0].Totale!.ScartoKwh == 9m && v.PerGiorno[0].OreConEscluse == 2, Js(v.PerGiorno));
            Must(r.Limiti.SequenceEqual(Regole.LimitiConfronto) && r.Limiti.Count == 4, "the declared limits travel with the result");
        });
        check("CONTRACT v0.4.33 confronto: sotto il 50 % delle ore il totale è nullo e ciò che si è trovato è «parziale»; senza ore usate niente; il modello a zero non dà percentuale", () =>
        {
            var l = new List<Lettura> { V(U(2026,11,20,10), 100000), V(U(2026,11,20,11), 110000), V(U(2026,11,20,13), 145000), V(U(2026,11,20,16), 200000) };
            var r = ConfrontoModello.Calcola(byHour, new List<DatiMisura> { new(true, false, 300, l) }, U(2026,11,20,10), U(2026,11,20,16), U(2026,12,1), Fuso());
            var v = r.SoloValide;
            Must(v.OreUsate == 1 && !v.Calcolabile && v.Parziale && v.Totale is null && v.TotaleParziale is { MisuratoKwh: 10m, ModelloKwh: 11m, ScartoKwh: -1m } && !string.IsNullOrWhiteSpace(v.Motivo), "1 of 6 hours: " + Js(v));
            Must(!r.Effetto.Calcolabile && r.Effetto.OreUsate is null && r.Effetto.ScartoKwh is null && r.Effetto.ScartoPctPunti is null, "one of the two is not computable: the difference is null: " + Js(r.Effetto));
            var none = ConfrontoModello.Calcola(byHour, new List<DatiMisura> { new(true, false, 300, new List<Lettura>()) }, U(2026,11,20,10), U(2026,11,20,16), U(2026,12,1), Fuso());
            Must(!none.SoloValide.Calcolabile && !none.SoloValide.Parziale && none.SoloValide.Totale is null && none.SoloValide.TotaleParziale is null && none.SoloValide.OreUsate == 0, "nothing measured: no total and no «parziale» either: " + Js(none.SoloValide));
            var noHours = ConfrontoModello.Calcola(byHour, new List<DatiMisura> { new(true, false, 300, l) }, U(2026,11,20,10,10), U(2026,11,20,10,50), U(2026,12,1), Fuso());
            Must(noHours.Base.OreDelPeriodo == 0 && !noHours.SoloValide.Calcolabile && noHours.Base.QuotaOrePct is null, "no whole hour in the period");
            var zero = Model(_ => 0m);
            var p = Enumerable.Range(0, 3).SelectMany(i => new[] { V(U(2026,11,20,10).AddHours(i), 2000), V(U(2026,11,20,10,30).AddHours(i), 2000) }).ToList();
            var z = ConfrontoModello.Calcola(zero, new List<DatiMisura> { new(false, false, 900, p) }, U(2026,11,20,10), U(2026,11,20,13), U(2026,12,1), Fuso());
            Must(z.SoloValide.Calcolabile && z.SoloValide.Totale!.MisuratoKwh == 6m && z.SoloValide.Totale.ModelloKwh == 0m && z.SoloValide.Totale.ScartoKwh == 6m && z.SoloValide.Totale.ScartoPct is null, "model total zero: the percentage is null, not infinite: " + Js(z.SoloValide.Totale!));
        });
        check("CONTRACT v0.4.33 confronto: per giorno locale svizzero a cavallo della mezzanotte, con la regola del 50 % sulle ore del giorno", () =>
        {
            var model5 = Model(_ => 5m);
            var l = new List<Lettura>();
            foreach (int h in new[] { 20, 21, 23 }) l.Add(V(U(2026,11,20,h), (h - 19) * 1000));          // 22:00 missing
            l.Add(V(U(2026,11,21,0), 5000)); l.Add(V(U(2026,11,21,1), 6000)); l.Add(V(U(2026,11,21,2), 7000));
            // readings: 20:00=1 21:00=2 23:00=4 00:00=5 01:00=6 02:00=7 (kWh); hours 21 and 22 lose an end → not usable
            var r = ConfrontoModello.Calcola(model5, new List<DatiMisura> { new(true, false, 300, l) }, U(2026,11,20,20), U(2026,11,21,2), U(2026,12,1), Fuso());
            Must(r.Base.OreDelPeriodo == 6 && r.SoloValide.OreUsate == 4 && r.SoloValide.Calcolabile && r.SoloValide.Totale!.MisuratoKwh == 4m && r.SoloValide.Totale.ModelloKwh == 20m && r.SoloValide.Totale.ScartoKwh == -16m && r.SoloValide.Totale.ScartoPct == -80.0m, Js(r.SoloValide));
            var d = r.SoloValide.PerGiorno;
            Must(d.Count == 2 && d[0].Giorno == "2026-11-20" && d[1].Giorno == "2026-11-21", "the local day changes at 23:00 UTC in winter: " + Js(d.Select(x => x.Giorno)));
            Must(d[0].OreDelGiorno == 3 && d[0].OreUsate == 1 && !d[0].Calcolabile && d[0].Totale is null && d[0].Parziale is { MisuratoKwh: 1m, ModelloKwh: 5m }, "day 20: 1 of 3 hours: " + Js(d[0]));
            Must(d[1].OreDelGiorno == 3 && d[1].OreUsate == 3 && d[1].Calcolabile && d[1].Totale is { MisuratoKwh: 3m, ModelloKwh: 15m, ScartoKwh: -12m, ScartoPct: -80.0m }, "day 21: 3 of 3 hours: " + Js(d[1]));
        });
        check("CONTRACT v0.4.33 confronto: più sensori si sommano e un'ora conta solo se TUTTI i sensori sono calcolabili; percentili su una serie nota (rango più vicino)", () =>
        {
            var vals = new[] { 3, 1, 4, 1, 5, 9, 2, 6, 5, 3 };   // kW, hour by hour; the model is zero: the difference is the measured energy
            var a = new List<Lettura>();
            for (int i = 0; i < 10; i++) { a.Add(V(U(2026,11,20,0).AddHours(i), vals[i] * 1000L)); a.Add(V(U(2026,11,20,0,30).AddHours(i), vals[i] * 1000L)); }
            var r = ConfrontoModello.Calcola(Model(_ => 0m), new List<DatiMisura> { new(false, false, 900, a) }, U(2026,11,20,0), U(2026,11,20,10), U(2026,12,1), Fuso());
            Must(r.SoloValide.OreUsate == 10 && r.SoloValide.Scarto.OreUsate == new StatisticheScarto(10, 3.9m, 3m, 1m, 6m, 10, 0, 0),
                "sorted 1,1,2,3,3,4,5,5,6,9: p10 = rank 1, median = rank 5, p90 = rank 9, mean 3.9: " + Js(r.SoloValide.Scarto.OreUsate));
            // a second sensor in W: 1000 W = 1 kW all the time, but missing in hour 4 → that hour is not used; every other hour adds 1 kWh
            var b = new List<Lettura>();
            for (int i = 0; i < 10; i++) if (i != 4) { b.Add(V(U(2026,11,20,0).AddHours(i), 1000000)); b.Add(V(U(2026,11,20,0,30).AddHours(i), 1000000)); }
            var two = ConfrontoModello.Calcola(Model(_ => 0m), new List<DatiMisura> { new(false, false, 900, a), new(false, true, 900, b) }, U(2026,11,20,0), U(2026,11,20,10), U(2026,12,1), Fuso());
            Must(two.SoloValide.OreUsate == 9 && two.SoloValide.Totale!.MisuratoKwh == vals.Sum() - 5 + 9, "9 hours: (39 − 5) + 9 · 1 kWh = 43: " + Js(two.SoloValide.Totale!));
            var odd = Enumerable.Range(0, 7).Select(i => (decimal)(i + 1)).ToArray();   // 1..7: p10 rank ceil(0.7) = 1, median rank 4, p90 rank ceil(6.3) = 7
            var c = new List<Lettura>();
            for (int i = 0; i < 7; i++) { c.Add(V(U(2026,11,20,0).AddHours(i), (long)(odd[i] * 1000))); c.Add(V(U(2026,11,20,0,30).AddHours(i), (long)(odd[i] * 1000))); }
            var s7 = ConfrontoModello.Calcola(Model(_ => 0m), new List<DatiMisura> { new(false, false, 900, c) }, U(2026,11,20,0), U(2026,11,20,7), U(2026,12,1), Fuso()).SoloValide.Scarto.OreUsate;
            Must(s7.Mediana == 4m && s7.P10 == 1m && s7.P90 == 7m && s7.Media == 4m, "n = 7: " + Js(s7));
            Must(ConfrontoModello.Ore(U(2026,11,20,10,10), U(2026,11,20,13,10), U(2026,12,1)).Count == 2, "only whole hours: 11:00-12:00 and 12:00-13:00");
            Must(ConfrontoModello.Ore(U(2026,11,20,10), U(2026,11,20,16), U(2026,11,20,12,30)).Count == 2, "cut at now: only the hours already complete");
        });
        check("CONTRACT v0.4.33 confronto: con il modello «legale» le ore del modello seguono l'ora svizzera in estate", () =>
        {
            var legale = Model(k => k % 24, true);
            var l = new List<Lettura> { V(U(2026,7,14,10), 0), V(U(2026,7,14,11), 1000) };
            var r = ConfrontoModello.Calcola(legale, new List<DatiMisura> { new(true, false, 300, l) }, U(2026,7,14,10), U(2026,7,14,11), U(2026,12,1), Fuso());
            Must(r.Base.OraLegale && r.SoloValide.Totale!.ModelloKwh == 12m, "10:00 UTC is 12:00 CEST: the model value of hour 12: " + Js(r.SoloValide.Totale!));
            var solare = ConfrontoModello.Calcola(Model(k => k % 24), new List<DatiMisura> { new(true, false, 300, l) }, U(2026,7,14,10), U(2026,7,14,11), U(2026,12,1), Fuso());
            Must(solare.SoloValide.Totale!.ModelloKwh == 11m && !solare.Base.OraLegale, "solar: 11:00");
        });

        // ---------------- reason of an exclusion = fact of the arrival ----------------
        check("CONTRACT v0.4.33 motivo: presente se e solo se la qualità non è VALID, su una griglia di casi; la qualità è quella di LiveTelemetryService.Quality", () =>
        {
            var type = Collector(root).GetType("SwissFm.Collector.Acquisizione.Arrivo") ?? throw new Exception("Arrivo not found");
            var m = type.GetMethod("Decidi", BindingFlags.Public | BindingFlags.Static) ?? throw new Exception("Decidi not found");
            (string Q, string R) Decide(string unit, string kind, long v, long? p, long? n) => ((string, string))Tuple2s(m.Invoke(null, new object?[] { unit, kind, v, p, n })!);
            var units = new[] { "C", "K", "ppm", "pct", "kWh", "kW", "W", "m3", "bool", "count" };
            var kinds = new[] { "INSTANT", "CUMULATIVE", "STATE" };
            var values = new long[] { -2000000000L, -70000, -1000, -1, 0, 1, 1000, 50000, 100000, 150001, 199999, 300000, 450001, 500000, 100000001 };
            var neighbours = new long?[] { null, -5000, 0, 10000, 200000, 500000 };
            int n = 0, bad = 0, notValid = 0;
            foreach (string u in units) foreach (string k in kinds) foreach (long v in values) foreach (var p in neighbours) foreach (var nx in neighbours)
            {
                var (q, why) = Decide(u, k, v, p, nx);
                string expected = SwissFm.Application.LiveTelemetryService.Quality(u, k, v, p, nx);
                n++;
                if (q != expected) throw new Exception("quality differs from Quality() for " + u + "/" + k + "/" + v + "/" + p + "/" + nx + ": " + q + " vs " + expected);
                if ((why.Length > 0) != (q != "VALID")) { bad++; throw new Exception("reason and quality disagree for " + u + "/" + k + "/" + v + "/" + p + "/" + nx + ": " + q + " «" + why + "»"); }
                if (q != "VALID") { notValid++; if (!MotiviEsclusione.Tutti.Contains(why) || why == MotiviEsclusione.NonRegistrato) throw new Exception("unknown reason «" + why + "»"); }
            }
            Must(n == units.Length * kinds.Length * values.Length * neighbours.Length * neighbours.Length && bad == 0 && notValid > 1000, "grid of " + n + " cases, " + notValid + " not valid");
            Must(Decide("ppm", "INSTANT", -5000, null, null) == ("REJECTED", "VALORE_IMPOSSIBILE"), "impossible value");
            Must(Decide("C", "INSTANT", 200000, null, null) == ("REJECTED", "VALORE_IMPOSSIBILE"), "200 °C");
            Must(Decide("kWh", "CUMULATIVE", -1000, null, null) == ("REJECTED", "INDICE_NEGATIVO"), "negative index");
            Must(Decide("ppm", "CUMULATIVE", -1000, null, null) == ("REJECTED", "VALORE_IMPOSSIBILE"), "impossible comes first, as in Quality()");
            Must(Decide("kWh", "CUMULATIVE", 90000, 110000, null) == ("SUSPECT", "INDICE_IN_CALO"), "index fell");
            Must(Decide("kWh", "CUMULATIVE", 130000, null, 120000) == ("SUSPECT", "INDICE_FUORI_ORDINE"), "index above the next one");
            Must(Decide("kWh", "CUMULATIVE", 90000, 110000, 80000) == ("SUSPECT", "INDICE_IN_CALO"), "both: «in calo» first, as in Quality()");
            Must(Decide("kWh", "CUMULATIVE", 120000, 110000, 130000) == ("VALID", ""), "valid: no reason");
            Must(Decide("kWh", "CUMULATIVE", 110000, 110000, 110000) == ("VALID", ""), "equal is valid");
        });
        check("CONTRACT v0.4.33 motivi: i nomi dei motivi dell'esclusione e dello scarto sono fissi (l'archivio e le pagine li usano)", () =>
        {
            Must(MotiviEsclusione.Tutti.SequenceEqual(new[] { "VALORE_IMPOSSIBILE", "INDICE_NEGATIVO", "INDICE_IN_CALO", "INDICE_FUORI_ORDINE", "MOTIVO_NON_REGISTRATO" }), "reasons of exclusion");
            Must(MotiviScarto.Tutti.SequenceEqual(new[] { "ILLEGGIBILE", "DOPPIONE", "TROPPO_VICINA", "RIPETUTA", "INDIRIZZO_SCONOSCIUTO" }), "reasons of discard");
            Must(Famiglie.DatiCerti == "DATI_CERTI" && Famiglie.Raffronto == "RAFFRONTO" && Famiglie.Escluse == "ESCLUSE", "families");
            Must(Regole.MetodoEscluse == "escluse v1" && Regole.MetodoRaffronto == "raffronto v1" && Regole.MetodoConfronto == "confronto v1" && Regole.OreAnnoTipo == 8760, "methods");
            Must(Regole.LimitiConfronto.Count == 4 && Regole.LimitiConfronto.Any(x => x.Contains("anno tipo")) && Regole.LimitiConfronto.Any(x => x.Contains("guasti, ferie e occupazione reale"))
                && Regole.LimitiConfronto.Any(x => x.Contains("differenza da spiegare")) && Regole.LimitiConfronto.Any(x => x.Contains("Non provato con un file prodotto da CEA")), "declared limits");
        });

        // ---------------- structure ----------------
        check("CONTRACT v0.4.33 structure: la libreria resta senza pacchetti, progetti, SQLite, rete, orologio e senza lettura di file", () =>
        {
            string csproj = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Analisi", "SwissFm.Analisi.csproj"));
            Must(!csproj.Contains("PackageReference", StringComparison.Ordinal) && !csproj.Contains("ProjectReference", StringComparison.Ordinal), "no reference");
            var files = Directory.GetFiles(Path.Combine(root, "src", "SwissFm.Analisi"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)).ToList();
            foreach (string need in new[] { "Escluse.cs", "Raffronto.cs", "ModelloOrario.cs", "EnergiaOraria.cs", "ConfrontoModello.cs" })
                Must(files.Any(f => Path.GetFileName(f) == need), need + " is a rule of the library");
            foreach (string f in files)
            {
                string text = File.ReadAllText(f);
                foreach (string banned in new[] { "Microsoft.Data.Sqlite", "System.Net", "DateTime.UtcNow", "DateTime.Now", "DateTimeOffset.Now", "DateTimeOffset.UtcNow", "System.IO", "File.", "Directory.", "TimeZoneInfo.Local", "FindSystemTimeZoneById", "Environment." })
                    Must(!text.Contains(banned, StringComparison.Ordinal), Path.GetFileName(f) + " uses " + banned);
            }
        });
    }

    // The tuples that come back from a call by reflection (the types are those of the loaded assemblies).
    private static (ModelloOrario? M, string? W, string? P) Tuple2(object t)
    {
        var f = t.GetType().GetFields();
        return ((ModelloOrario?)f[0].GetValue(t), (string?)f[1].GetValue(t), (string?)f[2].GetValue(t));
    }
    private static (string, string) Tuple2s(object t)
    {
        var f = t.GetType().GetFields();
        return ((string)f[0].GetValue(t)!, (string)f[1].GetValue(t)!);
    }
}
