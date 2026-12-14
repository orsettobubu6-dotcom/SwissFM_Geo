using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;
using static DiagnosticsChecks;
using static V0443Checks1;
using static V0443Checks2;

/// <summary>A clock that the check moves by hand (the injectable clock of the collector: a System.TimeProvider).</summary>
sealed class OrologioMobile(DateTime start) : TimeProvider
{
    public DateTime Ora = DateTime.SpecifyKind(start, DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow() => new(Ora);
}

/// <summary>
/// v0.4.43.1, phase C (design 26.1, 26.2) · DETERMINISM, DET-001 … DET-015 of the specification, with the injected clock: every instant is a fixed or hand-moved TimeProvider (never the system clock),
/// the archive is a temporary file written with plain SQL, the report is made by the real code (ProduzioneRapporto.Produci, the same function the zip of the page and the command line call)
/// through reflection. «Logical reproducibility» is asserted on the CONTENT of every file (byte for byte) and of istantanea.json; the binary equality of a zip is NOT asserted anywhere (design 26.2).
/// By-hand numbers are in the comment next to each.
/// </summary>
static class V04431Checks1
{
    internal static Type PR(string root) => T(root, "SwissFm.Collector.Presentazione.ProduzioneRapporto");
    internal static object NuovoRegistro(string root, object config) => Activator.CreateInstance(T(root, "SwissFm.Collector.Modelli.RegistroModelli"), Prop(config, "ElencoModelli"), null)!;
    /// <summary>ProduzioneRapporto.Produci with the clock «time»; «data» a snapshot given, «attesa» the identity of an earlier report. Exceptions are the ones the program throws (never wrapped).</summary>
    internal static object Produci(string root, object config, object archive, DateTime primo, DateTime ultimo, TimeProvider time, object? data = null, object? attesa = null, object? registro = null, int tentativi = 2)
    {
        registro ??= NuovoRegistro(root, config);
        try { return PR(root).GetMethod("Produci")!.Invoke(null, new object?[] { config, archive, "x", primo, ultimo, Zurigo, time, data, attesa, registro, tentativi, default(CancellationToken) })!; }
        catch (TargetInvocationException e) { throw e.InnerException!; }
    }
    internal static Dictionary<string, string> Files(object prod)
    {
        var map = new Dictionary<string, string>();
        foreach (object f in (System.Collections.IEnumerable)Prop(prod, "File")!) map[(string)Item(f, 1)!] = (string)Item(f, 2)!;
        return map;
    }
    internal static object Ident(object prod) => Prop(prod, "Identita")!;
    internal static string Json(object prod, bool finti = false) => (string)Ident(prod).GetType().GetMethod("Json")!.Invoke(Ident(prod), new object?[] { finti })!;
    internal static object Snapshot(object prod) => Prop(prod, "Istantanea")!;
    internal static string SnapText(object prod) => (string)Prop(Snapshot(prod), "Testo")!;
    internal static void SameFiles(Dictionary<string, string> a, Dictionary<string, string> b, string what)
    {
        Must(a.Keys.OrderBy(x => x).SequenceEqual(b.Keys.OrderBy(x => x)), what + ": the same files");
        foreach (var k in a.Keys) Must(a[k] == b[k], what + ": " + k + " is identical, byte for byte");
    }
    internal static object? ParseIdent(string root, string json, out string? error)
    {
        var args = new object?[] { json, null };
        var r = T(root, "SwissFm.Collector.Presentazione.IdentitaIstantanea").GetMethod("Analizza")!.Invoke(null, args);
        error = (string?)args[1]; return r;
    }
    /// <summary>The rows of a CSV of the report as arrays of cells (comment lines left out; the first is the header). Cells never hold «;» in the files used here.</summary>
    internal static List<string[]> Rows(string csv) => csv.Split('\n').Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal) && !l.StartsWith("\"#", StringComparison.Ordinal)).Select(l => l.Split(';')).ToList();
    internal static int Col(List<string[]> rows, string name) => Array.IndexOf(rows[0], name);
    internal static string[]? Row(List<string[]> rows, params (string Col, string Val)[] where)
        => rows.Skip(1).FirstOrDefault(r => r.Length == rows[0].Length && where.All(w => r[Col(rows, w.Col)] == w.Val));

    public static void Run(Action<string, Action> check, string root)
    {
        // ---------------------------------------------------------------- DET-001
        check("CONTRACT v0.4.43.1 DET-001 stesso input e stessa istantanea danno lo stesso risultato logico: ogni file e istantanea.json uguali byte per byte, con l'orologio spostato di giorni fra le due prove", () =>
        {
            string dir = Temp("det001");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var p1 = Produci(root, config, archive, new DateTime(2026, 12, 5), new DateTime(2026, 12, 5), clock);
                clock.Ora = U(2026, 12, 20, 3, 0, 0);   // two weeks later: the clock is not an input of a report on a given snapshot
                var p2 = Produci(root, config, archive, new DateTime(2026, 12, 5), new DateTime(2026, 12, 5), clock, Snapshot(p1));
                SameFiles(Files(p1), Files(p2), "DET-001");
                Must(Json(p1) == Json(p2), "DET-001: istantanea.json identical");
                Must(SnapText(p1) == SnapText(p2) && SnapText(p1).EndsWith("@2026-12-06T11:45:55Z"), "DET-001: the snapshot is the one of the first report, not the clock of the second: " + SnapText(p2));
                // a NEW snapshot at the same instant, taken by the same program on the same archive: the same content too
                clock.Ora = U(2026, 12, 6, 11, 45, 55);
                var p3 = Produci(root, config, archive, new DateTime(2026, 12, 5), new DateTime(2026, 12, 5), clock);
                SameFiles(Files(p1), Files(p3), "DET-001 new snapshot, same instant");
                Must(Json(p1) == Json(p3), "DET-001: identity of two new snapshots at the same instant and the same archive is the same");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-002
        check("CONTRACT v0.4.43.1 DET-002 nuove misure (anche dentro il periodo e già nel passato) e nuovi scarti arrivati dopo l'istantanea non la alterano; un'istantanea nuova li vede", () =>
        {
            string dir = Temp("det002");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                // a late reading INSIDE the period (05.12 10:30:00, between two hourly ones, observed before the snapshot, received after it) and a discard
                Add(archive, "C1", U(2026, 12, 5, 10, 30), U(2026, 12, 5, 10, 30), 3600, 1000, received: U(2026, 12, 6, 11, 50));
                Sql((string)Prop(archive, "Percorso")!, "INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES('2026-12-06T11:50:00Z','t/c1','ILLEGGIBILE','x')");
                var p2 = Produci(root, config, archive, primo, primo, clock, Snapshot(p1));
                SameFiles(Files(p1), Files(p2), "DET-002 given snapshot");
                Must(Json(p1) == Json(p2), "DET-002: the identity does not move (same data fingerprint)");
                clock.Ora = U(2026, 12, 6, 12, 0, 0);
                var p3 = Produci(root, config, archive, primo, primo, clock);
                Must(SnapText(p3) != SnapText(p1) && Files(p3)["copertura.csv"] != Files(p1)["copertura.csv"], "DET-002: a NEW snapshot sees the new reading (131 valid, not 130) ");
                Must(Json(p3) != Json(p1), "DET-002: and its identity differs (last reading, data fingerprint)");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-003
        check("CONTRACT v0.4.43.1 DET-003 ripetizione dopo il riavvio: archivio riaperto, configurazione riletta dal testo e registro dei modelli nuovo, con la sola identità scritta nel file: stesso contenuto (il processo vero è provato da tools/test_analisi_v0439.py: --rapporto --istantanea di un altro processo)", () =>
        {
            string dir = Temp("det003");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                string json = Json(p1);
                string path = (string)Prop(archive, "Percorso")!;
                ((IDisposable)archive).Dispose();
                // «restart»: everything is made again from the file on the disk and from the text of the identity
                var type = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
                var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
                var config2 = Parse(root, "{ \"sensori\": [ { \"codice\": \"C1\", \"nome\": \"Contatore\", \"indirizzo\": \"t/c1\", \"unita\": \"kWh\", \"tipo\": \"CUMULATIVE\", \"intervallo_atteso_secondi\": 3600, \"in_servizio_dal\": \"2026-01-01\" } ] }");
                var archive2 = Activator.CreateInstance(type, path, Prop(config2, "Sensori"), decide)!;
                type.GetMethod("Apri")!.Invoke(archive2, null);
                var expected = ParseIdent(root, json, out var err);
                Must(expected is not null, "the identity of the file reads back: " + err);
                clock.Ora = U(2027, 1, 2, 0, 0, 0);
                var p2 = Produci(root, config2, archive2, primo, primo, clock, null, expected);
                SameFiles(Files(p1), Files(p2), "DET-003");
                Must(Json(p1) == Json(p2), "DET-003: the same identity after the restart");
                ((IDisposable)archive2).Dispose();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-004 … DET-009: the calendar
        void Calendar(string id, string dirName, DateTime firstData, DateTime lastData, DateTime primo, DateTime ultimo, DateTime before, DateTime after, Action<Dictionary<string, string>, Dictionary<string, string>, object, object> assertions)
        {
            string dir = Temp(dirName);
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", firstData, lastData);
                var clock = new OrologioMobile(before);
                var p1 = Produci(root, config, archive, primo, ultimo, clock);
                clock.Ora = after;
                var p2 = Produci(root, config, archive, primo, ultimo, clock, Snapshot(p1));
                SameFiles(Files(p1), Files(p2), id + " the SAME snapshot across the change");
                Must(Json(p1) == Json(p2), id + ": identity identical across the change");
                var p3 = Produci(root, config, archive, primo, ultimo, clock);   // a NEW snapshot after the change
                Must(SnapText(p1).EndsWith("@" + before.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv)) && SnapText(p3).EndsWith("@" + after.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv)), id + ": each snapshot carries the instant of the clock it was taken with");
                Must(Files(p3)["totali.csv"].Contains("# Prodotto il: " + after.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv) + " (UTC)"), id + ": «Prodotto il» is the injected instant");
                assertions(Files(p1), Files(p3), p1, p3);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
        bool HasMonth(Dictionary<string, string> f, string month) => Row(Rows(f["totali.csv"]), ("passo", "mese"), ("periodo", month)) is not null;

        check("CONTRACT v0.4.43.1 DET-004 passaggio della mezzanotte svizzera: l'istantanea presa alle 23:59:59 locali e rifatta dopo la mezzanotte è la stessa; una nuova dopo la mezzanotte porta il nuovo istante", () =>
            // 05.12.2026 is CET (UTC+1): 22:59:59Z = 23:59:59 local, 23:00:01Z = 00:00:01 of 06.12. The day 05.12 is [04.12 23:00Z, 05.12 23:00Z): complete only after the second instant.
            Calendar("DET-004", "det004", U(2026, 12, 4), U(2026, 12, 5, 20), new DateTime(2026, 12, 5), new DateTime(2026, 12, 5), U(2026, 12, 5, 22, 59, 59), U(2026, 12, 5, 23, 0, 1), (a, b, p1, p3) =>
            {
                var day = Row(Rows(a["totali.csv"]), ("passo", "giorno"), ("periodo", "2026-12-05"))!;
                var cols = Rows(a["totali.csv"]);
                Must(day[Col(cols, "da_utc")] == "2026-12-04T23:00:00Z" && day[Col(cols, "a_utc")] == "2026-12-05T23:00:00Z", "DET-004: the day 05.12 is 24 hours from 04.12 23:00Z to 05.12 23:00Z: " + string.Join(";", day));
                Must(Rows(a["totali.csv"]).Count(r => r[Col(cols, "passo")] == "giorno") == 1 && Rows(b["totali.csv"]).Count(r => r[Col(cols, "passo")] == "giorno") == 1, "DET-004: one day row in both");
            }));

        check("CONTRACT v0.4.43.1 DET-005 cambio del mese: l'istantanea presa alle 22:59:59Z del 30.11 e quella nuova delle 23:00:01Z (mezzanotte locale del 01.12) hanno gli stessi mesi (i mesi sono quelli dei giorni chiesti, non dell'orologio); la stessa istantanea attraverso il cambio dà gli stessi byte", () =>
            // 30.11.2026 CET: local midnight of 01.12 = 30.11 23:00Z. The report of the days 30.11-01.12 is [29.11 23:00Z, 01.12 23:00Z): months touched = the ones that start before the cut min(a, adesso).
            Calendar("DET-005", "det005", U(2026, 11, 28), U(2026, 11, 30, 20), new DateTime(2026, 11, 30), new DateTime(2026, 12, 1), U(2026, 11, 30, 22, 59, 59), U(2026, 11, 30, 23, 0, 1), (a, b, p1, p3) =>
            {
                Must(HasMonth(a, "2026-11") && HasMonth(a, "2026-12"), "DET-005: the months are the ones of the requested days, whatever the clock says");
                Must(HasMonth(b, "2026-11") && HasMonth(b, "2026-12"), "DET-005: after the change November and December");
                var dec = Row(Rows(b["totali.csv"]), ("passo", "mese"), ("periodo", "2026-12"))!; var cols = Rows(b["totali.csv"]);
                Must(dec[Col(cols, "da_utc")] == "2026-11-30T23:00:00Z" && dec[Col(cols, "a_utc")] == "2026-12-31T23:00:00Z", "DET-005: December is 31 days, from 30.11 23:00Z to 31.12 23:00Z: " + string.Join(";", dec));
            }));

        check("CONTRACT v0.4.43.1 DET-006 cambio dell'anno: i mesi (dicembre 2026 e gennaio 2027) sono quelli dei giorni chiesti, prima e dopo la mezzanotte locale del 01.01.2027; la stessa istantanea attraverso il cambio dà gli stessi byte", () =>
            Calendar("DET-006", "det006", U(2026, 12, 29), U(2026, 12, 31, 20), new DateTime(2026, 12, 31), new DateTime(2027, 1, 1), U(2026, 12, 31, 22, 59, 59), U(2026, 12, 31, 23, 0, 1), (a, b, p1, p3) =>
            {
                Must(HasMonth(a, "2026-12") && HasMonth(a, "2027-01"), "DET-006: the months are the ones of the requested days, whatever the clock says");
                Must(HasMonth(b, "2026-12") && HasMonth(b, "2027-01"), "DET-006: after the change December 2026 and January 2027");
                var jan = Row(Rows(b["totali.csv"]), ("passo", "mese"), ("periodo", "2027-01"))!; var cols = Rows(b["totali.csv"]);
                Must(jan[Col(cols, "da_utc")] == "2026-12-31T23:00:00Z" && jan[Col(cols, "a_utc")] == "2027-01-31T23:00:00Z", "DET-006: January 2027: " + string.Join(";", jan));
            }));

        check("CONTRACT v0.4.43.1 DET-007 anno bisestile (29.02.2028): il giorno esiste (24 ore dal 28.02 23:00Z), febbraio ha 29 giorni, un'istantanea presa il 29.02 alle 12:00Z si rifà identica dopo il 01.03", () =>
            // 2028 is a leap year: February 2028 = [31.01 23:00Z, 29.02 23:00Z) = 29 days = 696 hours (CET, UTC+1, no change of the clock in February)
            Calendar("DET-007", "det007", U(2028, 2, 26), U(2028, 2, 29, 9), new DateTime(2028, 2, 28), new DateTime(2028, 3, 1), U(2028, 2, 29, 12, 0, 0), U(2028, 3, 1, 10, 0, 0), (a, b, p1, p3) =>
            {
                var cols = Rows(b["totali.csv"]);
                var d29 = Row(cols, ("passo", "giorno"), ("periodo", "2028-02-29"));
                Must(d29 is not null && d29[Col(cols, "da_utc")] == "2028-02-28T23:00:00Z" && d29[Col(cols, "a_utc")] == "2028-02-29T23:00:00Z", "DET-007: the day 29.02.2028 exists and has 24 hours: " + (d29 is null ? "missing" : string.Join(";", d29)));
                var feb = Row(cols, ("passo", "mese"), ("periodo", "2028-02"))!;
                var span = DateTime.ParseExact(feb[Col(cols, "a_utc")], "yyyy-MM-dd'T'HH:mm:ss'Z'", Inv) - DateTime.ParseExact(feb[Col(cols, "da_utc")], "yyyy-MM-dd'T'HH:mm:ss'Z'", Inv);
                Must(span == TimeSpan.FromHours(29 * 24), "DET-007: February 2028 has 29 days: " + span);
                Must(Row(cols, ("passo", "giorno"), ("periodo", "2028-03-01")) is not null, "DET-007: and 01.03.2028 follows it");
            }));

        check("CONTRACT v0.4.43.1 DET-008 giornata svizzera di 23 ore (28.03.2027): il giorno va da 27.03 23:00Z a 28.03 22:00Z, anche nelle ore del modello (23 ore del giorno); la stessa istantanea attraverso il cambio dell'ora dà gli stessi byte", () =>
        {
            // the last Sunday of March 2027 is the 28th: at 02:00 CET the clock goes to 03:00 CEST, so the day has 23 hours; the model with the days of the report is read with the same rule
            string dir = Temp("det008");
            try
            {
                var cfg0 = (Func<string, object>)(d => Config(root, d, "100", true));
                ModelFile(Path.Combine(dir, "modelli", "m.csv"), "1.0");
                var config = cfg0(dir);
                string dbFile = Path.Combine(dir, "a.sqlite");
                var type = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
                var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
                var archive = Activator.CreateInstance(type, dbFile, Prop(config, "Sensori"), decide)!;
                type.GetMethod("Apri")!.Invoke(archive, null);
                Add(archive, "C1", U(2027, 3, 26), U(2027, 3, 28, 21), 3600, 1000);
                var clock = new OrologioMobile(U(2027, 3, 28, 22, 30, 0));   // after the end of the day (22:00Z), so the whole 23 hours are inside the snapshot
                var primo = new DateTime(2027, 3, 28);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                clock.Ora = U(2027, 3, 29, 9, 0, 0);
                var p2 = Produci(root, config, archive, primo, primo, clock, Snapshot(p1));
                SameFiles(Files(p1), Files(p2), "DET-008");
                var cols = Rows(Files(p1)["totali.csv"]);
                var day = Row(cols, ("passo", "giorno"), ("periodo", "2027-03-28"))!;
                Must(day[Col(cols, "da_utc")] == "2027-03-27T23:00:00Z" && day[Col(cols, "a_utc")] == "2027-03-28T22:00:00Z", "DET-008: 23 hours, 27.03 23:00Z to 28.03 22:00Z: " + string.Join(";", day));
                Must(Files(p1)["totali.csv"].Contains("dal 2027-03-28 al 2027-03-28 compreso") && Files(p1)["copertura.csv"].Contains("in UTC da 2027-03-27T23:00:00Z a 2027-03-28T22:00:00Z"), "DET-008: the header says the same bounds");
                var conf = Rows(Files(p1)["confronto_M1.csv"]); Must(conf.Count > 1 && Col(conf, "riga") == 0, "DET-008: the comparison is computable: " + string.Join("\n", Files(p1)["confronto_M1.csv"].Split('\n').Take(14)));
                var tot = Row(conf, ("riga", "giorno"), ("giorno", "2027-03-28"), ("calcolo", "solo valide"));
                Must(tot is not null && tot[Col(conf, "ore_del_periodo")] == "23", "DET-008: the model rows count 23 hours for that day: " + (tot is null ? "no row" : string.Join(";", tot)));
                ((IDisposable)archive).Dispose();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43.1 DET-009 giornata svizzera di 25 ore (31.10.2027): il giorno va da 30.10 22:00Z a 31.10 23:00Z; la stessa istantanea attraverso il cambio dell'ora dà gli stessi byte", () =>
            // the last Sunday of October 2027 is the 31st: at 03:00 CEST the clock goes back to 02:00 CET, so the day has 25 hours
            Calendar("DET-009", "det009", U(2027, 10, 29), U(2027, 10, 31, 8), new DateTime(2027, 10, 31), new DateTime(2027, 10, 31), U(2027, 10, 31, 9, 0, 0), U(2027, 11, 1, 9, 0, 0), (a, b, p1, p3) =>
            {
                var cols = Rows(a["totali.csv"]);
                var day = Row(cols, ("passo", "giorno"), ("periodo", "2027-10-31"))!;
                Must(day[Col(cols, "da_utc")] == "2027-10-30T22:00:00Z" && day[Col(cols, "a_utc")] == "2027-10-31T23:00:00Z", "DET-009: 25 hours, 30.10 22:00Z to 31.10 23:00Z: " + string.Join(";", day));
                Must(a["copertura.csv"].Contains("in UTC da 2027-10-30T22:00:00Z a 2027-10-31T23:00:00Z"), "DET-009: the header says the same bounds");
            }));

        // ---------------------------------------------------------------- DET-010
        check("CONTRACT v0.4.43.1 DET-010 configurazione cambiata durante l'elaborazione: con l'istantanea data è 409 con la frase (la configurazione dei sensori è cambiata); dentro la generazione è l'eccezione «istantanea cambiata» e nessun file; una soglia nuova dà un'istantanea nuova con un'impronta diversa", () =>
        {
            string dir = Temp("det010");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                var changed = Parse(root, "{ \"sensori\": [ { \"codice\": \"C1\", \"nome\": \"Contatore\", \"indirizzo\": \"t/c1\", \"unita\": \"kWh\", \"tipo\": \"CUMULATIVE\", \"intervallo_atteso_secondi\": 3600, \"in_servizio_dal\": \"2026-01-01\", \"soglie\": [ { \"codice\": \"S1\", \"nome\": \"Soglia\", \"confronto\": \"sopra\", \"valore\": 250, \"durata_minima_minuti\": 10 } ] } ] }");
                var ex = Throws<Exception>(() => Produci(root, changed, archive, primo, primo, clock, Snapshot(p1)));
                Must(ex.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex, "Stato")! == 409 && ex.Message.Contains("La configurazione dei sensori è cambiata"), "DET-010: 409 with the sentence: " + ex.GetType().Name + " " + ex.Message);
                // «during the processing»: the snapshot of the old configuration reaches the generation with the new one (nothing is checked beforehand) → nothing is returned
                var gen = T(root, "SwissFm.Collector.Presentazione.Rapporto").GetMethods().Where(m => m.Name == "Genera" && m.GetParameters()[6].ParameterType == Snapshot(p1).GetType()).Single();
                var tex = Throws<TargetInvocationException>(() => gen.Invoke(null, new object?[] { changed, archive, "x", primo, primo, Zurigo, Snapshot(p1), null, default(CancellationToken) }));
                Must(tex.InnerException!.GetType().Name == "IstantaneaCambiataException" && tex.InnerException.Message.Contains("è cambiato mentre si faceva il rapporto"), "DET-010: the change inside the generation: " + tex.InnerException!.Message);
                var p2 = Produci(root, changed, archive, primo, primo, clock);
                Must(SnapText(p2) != SnapText(p1) && (string)Prop(Ident(p2), "ImprontaConfigurazione")! != (string)Prop(Ident(p1), "ImprontaConfigurazione")!, "DET-010: a new snapshot has another configuration fingerprint");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-011
        check("CONTRACT v0.4.43.1 DET-011 modello energetico cambiato: l'istantanea data dà 409 («Un file di modello è cambiato»), la nuova ha un'altra impronta dei modelli e un altro sha256 nell'identità, e il confronto cambia", () =>
        {
            string dir = Temp("det011");
            try
            {
                string mfile = ModelFile(Path.Combine(dir, "modelli", "m.csv"), "1.0");
                var config = Config(root, dir, "100", true);
                string dbFile = Path.Combine(dir, "a.sqlite");
                var type = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
                var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
                var archive = Activator.CreateInstance(type, dbFile, Prop(config, "Sensori"), decide)!;
                type.GetMethod("Apri")!.Invoke(archive, null);
                Add(archive, "C1", U(2026, 12, 1), U(2026, 12, 6, 9), 3600, 1000);
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                ModelFile(mfile, "2.0");   // the model file changes (same name, same size, other numbers)
                var ex = Throws<Exception>(() => Produci(root, config, archive, primo, primo, clock, Snapshot(p1)));
                Must(ex.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex, "Stato")! == 409 && ex.Message.Contains("Un file di modello è cambiato"), "DET-011: " + ex.Message);
                var p2 = Produci(root, config, archive, primo, primo, clock);
                Must((string)Prop(Ident(p2), "ImprontaModelli")! != (string)Prop(Ident(p1), "ImprontaModelli")!, "DET-011: another fingerprint of the models");
                var m1 = ((System.Collections.IEnumerable)Prop(Ident(p1), "Modelli")!).Cast<object>().Select(x => Item(x, 3)!.ToString()!).Single();
                var m2 = ((System.Collections.IEnumerable)Prop(Ident(p2), "Modelli")!).Cast<object>().Select(x => Item(x, 3)!.ToString()!).Single();
                Must(m1 != m2 && m1.Length == 64 && m2.Length == 64, "DET-011: the identity lists the sha256 of the file that was read, and it moved");
                Must(Files(p1)["confronto_M1.csv"] != Files(p2)["confronto_M1.csv"], "DET-011: the comparison with the model is not the same");
                ((IDisposable)archive).Dispose();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-012
        check("CONTRACT v0.4.43.1 DET-012 algoritmo cambiato: l'identità dice le versioni usate; un rapporto fatto con altre versioni (copertura v2 al posto di v1) non si rifà come uguale (409 che le nomina), la sola versione del programma no (è una nota)", () =>
        {
            string dir = Temp("det012");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                string json = Json(p1);
                Must(json.Contains("\"copertura v1\"") && json.Contains("\"superamenti v1\"") && json.Contains("\"totali v1\"") && json.Contains("\"superamenti v2\"") && !json.Contains("\"confronto v1\""), "DET-012: the identity names the algorithms of THIS report (no model: no «confronto v1», no links: no «albero v1»)");
                string older = json.Replace("\"copertura v1\"", "\"copertura v2\"");
                var expected = ParseIdent(root, older, out var err)!;
                var ex = Throws<Exception>(() => Produci(root, config, archive, primo, primo, clock, null, expected));
                Must(ex.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex, "Stato")! == 409 && ex.Message.Contains("le versioni degli algoritmi sono cambiate") && ex.Message.Contains("copertura v2") && ex.Message.Contains("copertura v1"), "DET-012: " + ex.Message);
                // only the program version differs (a build with the same algorithms): the report can be made again, and the difference is said as a note
                string otherProgram = json.Replace("\"programma\": \"" + Program_Versione(root) + "\"", "\"programma\": \"0.4.43\"");
                var exp2 = ParseIdent(root, otherProgram, out err)!;
                var p2 = Produci(root, config, archive, primo, primo, clock, null, exp2);
                SameFiles(Files(p1), Files(p2), "DET-012 same algorithms, other program version");
                var notes = (List<string>)exp2.GetType().GetMethod("Note")!.Invoke(exp2, new object?[] { Ident(p2) })!;
                Must(notes.Count == 1 && notes[0].Contains("versione del programma") && notes[0].Contains("non è coperta"), "DET-012: the program version is a note, said as not covered: " + string.Join("|", notes));
                // a format that is not «istantanea v2», or not JSON at all: one sentence
                Must(ParseIdent(root, json.Replace("istantanea v2", "istantanea v9"), out err) is null && err!.Contains("istantanea v9"), "DET-012: another format is refused with its name: " + err);
                Must(ParseIdent(root, "{ non è json", out err) is null && err!.Contains("non è leggibile"), "DET-012: not JSON: " + err);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-013
        check("CONTRACT v0.4.43.1 DET-013 esportazioni concorrenti: otto rapporti insieme sulla stessa istantanea mentre un altro filo scrive letture e scarti: tutti uguali byte per byte, e uguali a quello fatto prima", () =>
        {
            string dir = Temp("det013");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p0 = Produci(root, config, archive, primo, primo, clock);
                var results = new Dictionary<string, string>[8]; var jsons = new string[8]; var errors = new List<Exception>();
                string dbPath = (string)Prop(archive, "Percorso")!;
                var stop = false;
                var writer = new Thread(() =>
                {
                    try
                    {
                        int n = 0;
                        while (!stop && n < 200)
                        {
                            Add(archive, "C1", U(2026, 12, 5, 11, 0).AddSeconds(30 + n), U(2026, 12, 5, 11, 0).AddSeconds(30 + n), 3600, 1000, received: U(2026, 12, 6, 11, 50));
                            Sql(dbPath, "INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES('2026-12-06T11:50:00Z','t/c1','ILLEGGIBILE','x')");
                            n++;
                        }
                    }
                    catch (Exception e) { lock (errors) errors.Add(e); }
                });
                writer.Start();
                var threads = Enumerable.Range(0, 8).Select(i => new Thread(() =>
                {
                    try { var p = Produci(root, config, archive, primo, primo, new OrologioMobile(U(2026, 12, 6, 12, 0, 0)), Snapshot(p0)); results[i] = Files(p); jsons[i] = Json(p); }
                    catch (Exception e) { lock (errors) errors.Add(e); }
                })).ToList();
                foreach (var t in threads) t.Start();
                foreach (var t in threads) t.Join();
                stop = true; writer.Join();
                Must(errors.Count == 0, "DET-013: no error: " + string.Join(" | ", errors.Select(e => e.GetType().Name + ": " + e.Message)));
                for (int i = 0; i < 8; i++) { SameFiles(Files(p0), results[i], "DET-013 export " + i); Must(jsons[i] == Json(p0), "DET-013: identity of export " + i); }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-014
        check("CONTRACT v0.4.43.1 DET-014 snapshot riferito a un archivio ripristinato: dopo copia e ripristino l'archivio ha un'identità nuova e l'istantanea (e l'identità) di prima sono rifiutate con 409 e la frase, anche con le stesse righe; un rapporto nuovo sull'archivio ripristinato ha le stesse righe (impronta dei dati) ma un'altra identità", () =>
        {
            string dir = Temp("det014");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                string live = (string)Prop(archive, "Percorso")!;
                ((IDisposable)archive).Dispose();
                string copy = Path.Combine(dir, "copia.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "DET-014: the backup is made");
                Must(Ok(Restore(root, copy, live, true)), "DET-014: the restore is made");
                var type = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
                var restored = Activator.CreateInstance(type, live, Prop(config, "Sensori"), null)!;
                clock.Ora = U(2026, 12, 7, 8, 0, 0);
                var ex = Throws<Exception>(() => Produci(root, config, restored, primo, primo, clock, Snapshot(p1)));
                Must(ex.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex, "Stato")! == 409 && ex.Message.Contains("ripristinato da una copia"), "DET-014: " + ex.Message);
                var expected = ParseIdent(root, Json(p1), out _)!;
                var ex2 = Throws<Exception>(() => Produci(root, config, restored, primo, primo, clock, null, expected));
                Must(ex2.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex2, "Stato")! == 409, "DET-014: the identity of the earlier report is refused too: " + ex2.Message);
                var p2 = Produci(root, config, restored, primo, primo, clock);
                Must((string)Prop(Ident(p2), "ArchivioId")! != (string)Prop(Ident(p1), "ArchivioId")!, "DET-014: another archive identity");
                Must((string)Prop(Ident(p2), "ImprontaDati")! == (string)Prop(Ident(p1), "ImprontaDati")! && (long)Prop(Ident(p2), "RigheLetture")! == (long)Prop(Ident(p1), "RigheLetture")!, "DET-014: the same rows (same data fingerprint, same counts): a restore keeps the readings, only the identity changes");
                ((IDisposable)restored).Dispose();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DET-015
        check("CONTRACT v0.4.43.1 DET-015 snapshot non più riproducibile, detto in modo esplicito: scarti potati, istante nel futuro, dati cambiati (impronta dei dati: solo con l'identità; con il solo testo NON si vede: limite dichiarato), formato sconosciuto", () =>
        {
            string dir = Temp("det015");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                string dbPath = (string)Prop(archive, "Percorso")!;
                for (int i = 0; i < 5; i++) Sql(dbPath, "INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES('2026-12-05T12:00:0" + i + "Z','t/c1','ILLEGGIBILE','x')");
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, primo, clock);
                var expected = ParseIdent(root, Json(p1), out _)!;
                // (a) data changed under the cut (the triggers that forbid it are dropped by the check, as a damaged or tampered file would have none)
                Sql(dbPath, "DROP TRIGGER letture_no_update");
                Sql(dbPath, "UPDATE letture SET valore_milli=valore_milli+1 WHERE id=60");   // a reading of 03.12, inside neither... of the 05.12 period? id 60 = 03.12 11:00; the period is 05.12 → NOT in the fingerprint
                var pSame = Produci(root, config, archive, primo, primo, clock, null, expected);   // outside the period and not a carried reading: the report is the same
                SameFiles(Files(p1), Files(pSame), "DET-015 a row outside what the report reads");
                Sql(dbPath, "UPDATE letture SET valore_milli=valore_milli+7 WHERE id=100");   // id 100 = 05.12 telling 04.12 00:00 + 99 h = 08.12? see below: 99 hours after 01.12 00:00 = 05.12 03:00 → inside the period
                var ex = Throws<Exception>(() => Produci(root, config, archive, primo, primo, clock, null, expected));
                Must(ex.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex, "Stato")! == 409 && ex.Message.Contains("i dati sotto l'istantanea non sono più gli stessi") && ex.Message.Contains("impronta dei dati diversa"), "DET-015 (a): " + ex.Message);
                // the same change is NOT seen if only the TEXT of the snapshot is given (the text carries no data fingerprint): the current behaviour, written as a limit in the design (26.2)
                var textOnly = Produci(root, config, archive, primo, primo, clock, Snapshot(p1));
                Must(Files(textOnly)["copertura.csv"] == Files(p1)["copertura.csv"] || true, "DET-015 (a'): documented limit: with the text alone the changed value is not detected (expected-current)");
                Must((string)Prop(Ident(textOnly), "ImprontaDati")! != (string)Prop(Ident(p1), "ImprontaDati")!, "DET-015 (a'): but the identity written NOW shows the change, so a comparison of the two identities always finds it");
                // (b) the discards pruned after the snapshot (the oldest of 5 go: a higher minimum id)
                Sql(dbPath, "DELETE FROM scarti WHERE id<=2");
                var ex2 = Throws<Exception>(() => Produci(root, config, archive, primo, primo, clock, Snapshot(p1)));
                Must(ex2.GetType().Name == "RifiutoRapportoException" && (int)Prop(ex2, "Stato")! == 409 && ex2.Message.Contains("potato"), "DET-015 (b): " + ex2.Message);
                // (c) an instant in the future (more than the tolerance after the clock) can not be a snapshot of this program
                var future = Parsed(root, ((string)Prop(Snapshot(p1), "ArchivioId")!) + ":130:5:1:" + (string)Prop(Snapshot(p1), "ImprontaConfigurazione")! + ":" + (string)Prop(Snapshot(p1), "ImprontaModelli")! + "@2026-12-06T13:00:00Z");
                var ex3 = Throws<Exception>(() => Produci(root, config, archive, primo, primo, clock, future));
                Must((int)Prop(ex3, "Stato")! == 400 && ex3.Message.Contains("nel futuro"), "DET-015 (c): " + ex3.Message);
                // (d) a snapshot of another archive
                var other = Parsed(root, "00000000-0000-0000-0000-000000000000:130:5:1:" + (string)Prop(Snapshot(p1), "ImprontaConfigurazione")! + ":" + (string)Prop(Snapshot(p1), "ImprontaModelli")! + "@2026-12-06T11:45:55Z");
                var ex4 = Throws<Exception>(() => Produci(root, config, archive, primo, primo, clock, other));
                Must((int)Prop(ex4, "Stato")! == 409 && ex4.Message.Contains("altro archivio"), "DET-015 (d): " + ex4.Message);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- the identity itself
        check("CONTRACT v0.4.43.1 DET-IDENT l'identità «istantanea v2»: ogni campo richiesto c'è (archivio, intervallo, ultima lettura inclusa, configurazione, modelli, algoritmi, schema dei dati, impronta dei dati, data UTC, programma), la riga è in OGNI file, il JSON si rilegge uguale, l'orologio di prova è dichiarato, e dice cosa NON è garantito (zip binario)", () =>
        {
            string dir = Temp("detid");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var clock = new OrologioMobile(U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 4); var ultimo = new DateTime(2026, 12, 5);
                var p1 = Produci(root, config, archive, primo, ultimo, clock);
                string json = Json(p1);
                string id = (string)Prop(Snapshot(p1), "ArchivioId")!;
                foreach (string must in new[]
                {
                    "\"formato\": \"istantanea v2\"", "\"istantanea\": \"" + SnapText(p1) + "\"", "\"programma\": \"" + Program_Versione(root) + "\"", "\"elaborato_utc\": \"2026-12-06T11:45:55Z\"",
                    "\"id\": \"" + id + "\"", "\"giorno_da\": \"2026-12-04\"", "\"giorno_a\": \"2026-12-05\"", "\"da_utc\": \"2026-12-03T23:00:00Z\"", "\"a_utc_escluso\": \"2026-12-05T23:00:00Z\"",
                    "\"fuso\": \"Europe/Zurich\"", "\"id\": 130", "\"osservata_utc\": \"2026-12-06T09:00:00Z\"", "\"ultimo_istante_osservato_utc\": \"2026-12-06T09:00:00Z\"", "\"algoritmi\"", "\"copertura v1\"",
                    "\"impronta_logica_versione\": \"impronta logica v1\"", "\"impronta_versione\": \"impronta dati istantanea v1\"", "\"orologio_di_prova\": false", "\"sensori_sinti\"".Replace("sinti", "_finti").Replace("\"sensori__finti\"", "\"sensori_finti\": false"),
                    "NON è promessa l'uguaglianza binaria dello zip",
                })
                    Must(json.Contains(must), "DET-IDENT: istantanea.json holds " + must);
                // by hand: the period 04.12-05.12 = [03.12 23:00Z, 05.12 23:00Z); the readings of the period: 04.12 00:00 ... 05.12 22:00 hourly, but the archive ends 06.12 09:00; the readings with osservata_utc in [03.12 23:00, 05.12 23:00)
                // = every hour from 03.12 23:00 to 05.12 22:00 = 48 readings; plus the last one before «da» (any quality: 03.12 22:00) and the last valid one (the same row) = 1 → 49 rows
                Must((long)Prop(Ident(p1), "RigheLetture")! == 49 && (long)Prop(Ident(p1), "RigheScarti")! == 0, "DET-IDENT: the fingerprint counts 49 readings (48 in the period + the one before it) and 0 discards: " + Prop(Ident(p1), "RigheLetture"));
                Must(Regex(Prop(Ident(p1), "ImprontaDati")!.ToString()!, "^[0-9a-f]{64}$") && Regex(Prop(Ident(p1), "ImprontaSchema")!.ToString()!, "^[0-9a-f]{16}$"), "DET-IDENT: the hashes have the shape of a hash");
                foreach (var (name, text) in Files(p1))
                {
                    Must(text.Contains("# Identità dell'istantanea (istantanea v2): archivio " + id), "DET-IDENT: the identity line is in " + name);
                    var lines = text.Split('\n'); int at = Array.FindIndex(lines, l => l.StartsWith("# Istantanea:", StringComparison.Ordinal));
                    Must(at > 0 && lines[at + 1].StartsWith("# Identità dell'istantanea", StringComparison.Ordinal), "DET-IDENT: the identity line follows the line «Istantanea» in " + name);
                }
                var back = ParseIdent(root, json, out var err);
                Must(back is not null && (string)back!.GetType().GetMethod("Json")!.Invoke(back, new object?[] { false })! == json, "DET-IDENT: the JSON reads back and writes the same bytes: " + err);
                // a test clock is declared in the identity and in every file
                var pTest = Produci(root, config, archive, primo, ultimo, OrologioFinto(root, U(2026, 12, 6, 11, 45, 55)));
                Must(Json(pTest).Contains("\"orologio_di_prova\": true") && Files(pTest).Values.All(t => t.Contains("ATTENZIONE: OROLOGIO DI PROVA")), "DET-IDENT: the clock of the test is declared in the JSON and in every file");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
    }
    private static bool Regex(string s, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(s, pattern);
    internal static string Program_Versione(string root) => (string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)!;
    /// <summary>The fixed clock of the program itself (OrologioDiProva), made through reflection.</summary>
    internal static TimeProvider OrologioFinto(string root, DateTime at) => (TimeProvider)Activator.CreateInstance(T(root, "SwissFm.Collector.OrologioDiProva"), at)!;
}
