using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.43 · Gate G00 «Baseline e riproducibilità» (design 25): one snapshot for a whole report (G00-C05, E11) and the logical hash of the archive (G00-C08).
/// Pure and deterministic: fixed instants only (never the clock); the archive is a temporary file written with plain SQL, the report is the real code of the collector
/// called through reflection. Every expected number is worked out BY HAND in the comment next to it. The real program (zip against command line, backup while running)
/// is tried by tools/test_base_v0443.py.
/// </summary>
static class V0443Checks1
{
    internal static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    internal static DateTime U(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) => new(y, mo, d, h, mi, s, DateTimeKind.Utc);
    internal static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    internal static Assembly? collector;
    internal static Assembly Collector(string root)
    {
        if (collector is not null) return collector;
        foreach (string cfg in new[] { "Release", "Debug" })
        {
            string p = Path.Combine(root, "src", "SwissFm.Collector", "bin", cfg, "net10.0", "SwissFm.Raccoglitore.dll");
            if (File.Exists(p)) return collector = Assembly.LoadFrom(p);
        }
        throw new Exception("The collector is not built: build the solution first.");
    }
    internal static Type T(string root, string name) => Collector(root).GetType(name) ?? throw new Exception(name + " not found");
    internal static object? Prop(object o, string name) => (o.GetType().GetProperty(name) ?? throw new Exception(o.GetType().Name + "." + name + " not found")).GetValue(o);
    internal static object? Item(object tuple, int n) => tuple.GetType().GetField("Item" + n)!.GetValue(tuple);
    internal static string Temp(string name)
    {
        string d = Path.Combine(Path.GetTempPath(), "swissfm-v0443-" + name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d); return d;
    }
    internal static object Parse(string root, string text)
    {
        var r = T(root, "SwissFm.Collector.LettoreConfigurazione").GetMethod("Analizza")!.Invoke(null, new object?[] { text, null, null })!;
        var errors = (List<string>)Item(r, 2)!;
        Must(Item(r, 1) is not null && errors.Count == 0, "the test configuration is valid: " + string.Join(" | ", errors));
        return Item(r, 1)!;
    }
    /// <summary>An archive file made by the collector (schema, id), then filled with plain SQL: one counter reading every hour, valid, each 1 kWh above the previous one.</summary>
    internal static (object Archive, object Config) Make(string root, string dir, string name, DateTime first, DateTime last)
    {
        var config = Parse(root, "{ \"sensori\": [ { \"codice\": \"C1\", \"nome\": \"Contatore\", \"indirizzo\": \"t/c1\", \"unita\": \"kWh\", \"tipo\": \"CUMULATIVE\", \"intervallo_atteso_secondi\": 3600, \"in_servizio_dal\": \"2026-01-01\" } ] }");
        var type = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
        var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
        var archive = Activator.CreateInstance(type, Path.Combine(dir, name), Prop(config, "Sensori"), decide)!;
        type.GetMethod("Apri")!.Invoke(archive, null);
        Add(archive, "C1", first, last, 3600, 1000);
        return (archive, config);
    }
    /// <summary>Adds a reading every «step» seconds from «first» to «last»; the value is 1 kWh above the previous one, counted from the number of readings already there.</summary>
    internal static void Add(object archive, string code, DateTime first, DateTime last, int step, long stepMilli, DateTime? received = null)
    {
        string path = (string)Prop(archive, "Percorso")!;
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        c.Open();
        using var tx = c.BeginTransaction();
        long n;
        using (var k = c.CreateCommand()) { k.Transaction = tx; k.CommandText = "SELECT COUNT(*) FROM letture WHERE codice=@c"; k.Parameters.AddWithValue("@c", code); n = (long)k.ExecuteScalar()!; }
        for (var t = first; t <= last; t = t.AddSeconds(step), n++)
        {
            using var k = c.CreateCommand(); k.Transaction = tx;
            k.CommandText = "INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(@c,'t/c1','',@t,@v,'VALID',@r,'','SENSORE')";
            k.Parameters.AddWithValue("@r", (received ?? t).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv)); k.Parameters.AddWithValue("@c", code); k.Parameters.AddWithValue("@t", t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv)); k.Parameters.AddWithValue("@v", 5000000L + n * stepMilli);
            k.ExecuteNonQuery();
        }
        tx.Commit();
    }
    /// <summary>The files of a report: «when» is the old «adesso» (a DateTime: the report takes its own snapshot at that instant) or an Istantanea (the one snapshot of the report).</summary>
    internal static Dictionary<string, string> Report(string root, object config, object archive, DateTime primo, DateTime ultimo, object when)
    {
        var rapporto = T(root, "SwissFm.Collector.Presentazione.Rapporto");
        var m = rapporto.GetMethods().Where(x => x.Name == "Genera" && x.GetParameters()[6].ParameterType == when.GetType()).Single();
        var args = new object?[] { config, archive, "x", primo, ultimo, Zurigo, when, null, default(CancellationToken) };
        var r = m.Invoke(rapporto, args)!;
        var files = (System.Collections.IEnumerable)Item(r, 1)!;
        var map = new Dictionary<string, string>();
        foreach (object f in files) map[(string)Item(f, 1)!] = (string)Item(f, 2)!;
        return map;
    }
    /// <summary>The snapshot of an archive at an instant, with the fingerprints of the configuration and of the model files as they are now (the same ones the report takes).</summary>
    internal static object Snap(string root, object config, object archive, DateTime at)
        => T(root, "SwissFm.Collector.Presentazione.Rapporto").GetMethod("Fissa")!.Invoke(null, new object?[] { config, archive, at })!;
    internal static string CfgFp(string root, object config) => (string)T(root, "SwissFm.Collector.Presentazione.ImprontaRapporto").GetMethod("Configurazione")!.Invoke(null, new object?[] { config })!;
    internal static string ModFp(string root, object config) => (string)T(root, "SwissFm.Collector.Presentazione.ImprontaRapporto").GetMethod("Modelli")!.Invoke(null, new object?[] { config })!;
    /// <summary>Asks the archive whether a snapshot given from outside applies to it now: null if yes, otherwise (status, sentence).</summary>
    internal static (int Stato, string Frase)? Controlla(string root, object archive, object snap, DateTime now, string cfg, string mod)
    {
        var r = archive.GetType().GetMethod("Controlla")!.Invoke(archive, new object?[] { snap, now, cfg, mod });
        return r is null ? null : ((int)Prop(r, "Stato")!, (string)Prop(r, "Frase")!);
    }
    /// <summary>A report without the lines «Prodotto il», «Istantanea» and (0.4.43.1) «Identità dell'istantanea» (the lines that say WHEN: they hold the «adesso» of the snapshot).</summary>
    internal static string NoStamp(string text) => string.Join("\n", text.Split('\n').Where(l => !l.StartsWith("# Prodotto il:", StringComparison.Ordinal) && !l.StartsWith("# Istantanea:", StringComparison.Ordinal) && !l.StartsWith("# Identità dell'istantanea", StringComparison.Ordinal)));   // v0.4.43.1: the identity line also says WHEN (the instant, the last reading id)

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.43 (G00-C05, T3) la causa dell'intermittente (riprodotta sulla 0.4.42 prima della correzione): lo stesso archivio fermo, due «adesso» a 7 secondi di distanza, dà due totali.csv diversi nel mese in corso; è per questo che serve UNA istantanea", () =>
        {
            string dir = Temp("causa");
            try
            {
                // December 2026 so far: one valid reading per hour from 01.12 00:00 UTC to 06.12 09:00 UTC. Nothing is written while the two reports are made.
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var primo = new DateTime(2026, 12, 5); var ultimo = new DateTime(2026, 12, 5);
                // By hand. The coverage of a month of a COUNTER is measured on the increments: from the first reading (01.12 00:00) to the last one (06.12 09:00) = 5 d 9 h = 464'400 s are
                // covered; the period is counted up to «adesso»: total = adesso - 01.12 00:00. It is truncated to 0.1: pct = floor(464'400'000 / total) / 10.
                //   adesso 11:46:01 -> total 474'361 s (5 d = 432'000, 11 h = 39'600, 46 min = 2'760, 1 s) -> 979 x 474'361 = 464'399'419 <= 464'400'000 -> 979 -> «97.9»
                //   adesso 11:46:02 -> total 474'362 s -> 979 x 474'362 = 464'400'398 > 464'400'000 -> 978 -> «97.8»
                // So two reports of the same archive that start 7 seconds apart across 11:46:01/02 differ in ONE cell (the coverage of the running month); 7 seconds apart elsewhere do not.
                string Month(DateTime now) => NoStamp(Report(root, config, archive, primo, ultimo, now)["totali.csv"]);
                string t1 = Month(U(2026, 12, 6, 11, 45, 55)), t2 = Month(U(2026, 12, 6, 11, 46, 2));
                var different = t1.Split('\n').Zip(t2.Split('\n')).Where(p => p.First != p.Second).ToList();
                Must(different.Count == 1, "exactly one row differs: " + different.Count + "\n" + string.Join("\n", t1.Split((char)10).Where(l => l.Contains("mese"))));
                Must(different[0].First.StartsWith("C1;Contatore;kWh;contatore;mese;2026-12;") && different[0].First.Contains(";97.9;") && different[0].Second.Contains(";97.8;"), "the running month, 97.9 against 97.8: " + different[0].First + " <> " + different[0].Second);
                Must(Month(U(2026, 12, 6, 11, 45, 0)) == Month(U(2026, 12, 6, 11, 45, 7)), "7 seconds apart far from the step: identical (that is why the difference is intermittent)");
                // the same archive, the same «adesso»: identical (the report itself is deterministic; only the clock moved)
                Must(Month(U(2026, 12, 6, 11, 46, 2)) == t2, "same adesso, same file");
                Console.WriteLine("  causa riprodotta: " + different[0].First + "  <>  " + different[0].Second);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (G00-C05, E11) una sola istantanea: lo stesso testo dà gli stessi byte in ogni file anche se intanto arrivano letture (anche con l'orario dentro il passato), e un'istantanea nuova le vede", () =>
        {
            string dir = Temp("istantanea");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var primo = new DateTime(2026, 12, 5); var ultimo = new DateTime(2026, 12, 5);
                var iType = T(root, "SwissFm.Collector.ArchivioDati.Istantanea");
                var snap = Snap(root, config, archive, U(2026, 12, 6, 11, 45, 55));
                string text = (string)Prop(snap, "Testo")!;
                // by hand: 130 readings (01.12 00:00 ... 06.12 09:00, one an hour) are rows 1..130 of the file; the discards table is empty -> «0»
                Must(System.Text.RegularExpressions.Regex.IsMatch(text, @":130:0:0:[0-9a-f]{16}:[0-9a-f]{16}@2026-12-06T11:45:55Z$"), "the text of the snapshot (130 readings, 0 discards, no discard at all, the two fingerprints): " + text);
                Must(Guid.TryParse(text[..text.IndexOf(':')], out _), "the archive id leads the text");
                var before = Report(root, config, archive, primo, ultimo, snap);
                // arrivals AFTER the snapshot: the hour of 10:00 and 11:00 (valid, before «adesso») and a late reading of 12:00 on the 5th (id above the cut, instant in the middle of the report)
                Add(archive, "C1", U(2026, 12, 6, 10), U(2026, 12, 6, 11), 3600, 1000, U(2026, 12, 6, 11, 50));   // received after the instant of the snapshot (a real arrival is never received before the snapshot that does not hold it)
                var after = Report(root, config, archive, primo, ultimo, snap);
                Must(before.Keys.OrderBy(k => k).SequenceEqual(after.Keys.OrderBy(k => k)), "the same files");
                foreach (var k in before.Keys) Must(before[k] == after[k], k + ": the same bytes with the same snapshot (readings that arrived after the cut do not enter)");
                string month = before["totali.csv"].Split('\n').First(l => l.StartsWith("C1;Contatore;kWh;contatore;mese;2026-12;"));
                Must(month.Contains(";calcolabile;97.9;129;"), "the month as of the snapshot: 129 increments, coverage 97.9: " + month);
                // a NEW snapshot sees them: 132 readings, the increments become 131 (130 - 1 + 2 more) ... by hand: 132 readings = 131 increments of 1 kWh
                var snap2 = Snap(root, config, archive, U(2026, 12, 6, 11, 45, 55));
                Must(((string)Prop(snap2, "Testo")!).Contains(":132:0:0:"), "the new snapshot ends at row 132: " + Prop(snap2, "Testo"));
                string month2 = Report(root, config, archive, primo, ultimo, snap2)["totali.csv"].Split('\n').First(l => l.StartsWith("C1;Contatore;kWh;contatore;mese;2026-12;"));
                Must(month2.Contains(";calcolabile;") && month2.Contains(";131;"), "the new snapshot has 131 increments: " + month2);
                // every file says which snapshot it is, on the line after «Prodotto il», and the line of the snapshot is the text that can be given back
                foreach (var (name, content) in before)
                {
                    var lines = content.Split('\n');
                    int stamp = Array.FindIndex(lines, l => l.StartsWith("# Prodotto il: 2026-12-06T11:45:55Z (UTC)", StringComparison.Ordinal));
                    Must(stamp > 0 && lines[stamp + 1].StartsWith("# Istantanea: " + text + " (", StringComparison.Ordinal), name + ": the line of the snapshot follows «Prodotto il»");
                }
                // the text is read back: the whole line of a report, or the bare text
                var again = iType.GetMethod("Analizza")!.Invoke(null, new object?[] { "# Istantanea: " + text + " (spiegazione che segue)", null })!;
                Must((string)Prop(again, "Testo")! == text, "the line of a report is accepted");
                foreach (string bad in new[] { "", "x", "a:1:2", "a:1:2@2026-12-06", "a:-1:2@2026-12-06T11:45:55Z", "a:1:b@2026-12-06T11:45:55Z", "a b:1:2@2026-12-06T11:45:55Z".Replace(' ', '/'), "a:1:2@2026-13-06T11:45:55Z", "a:1:2@2026-12-06T11:45:55Z".Replace("a:1:2", "a:1:2:3:4:5"), "a:1:2:0:0123456789abcdeg:0123456789abcdef@2026-12-06T11:45:55Z", "a:1:2@2026-12-06T11:45:55Z" })
                {
                    var args = new object?[] { bad, null };
                    Must(iType.GetMethod("Analizza")!.Invoke(null, args) is null && args[1] is string sentence && sentence.StartsWith("L'istantanea deve avere la forma"), "refused with a sentence: «" + bad + "»");
                }
                // another archive and an archive that has fewer readings than the snapshot: a sentence each (status 409)
                string cfgFp = CfgFp(root, config), modFp = ModFp(root, config), idText = text[..text.IndexOf(':')];
                object Parsed(string t) => iType.GetMethod("Analizza")!.Invoke(null, new object?[] { t, null })!;
                string tail = ":0:" + cfgFp + ":" + modFp + "@2026-12-06T11:45:55Z";
                var now = U(2026, 12, 6, 12);
                var other = Controlla(root, archive, Parsed("00000000-0000-0000-0000-000000000001:1:0" + tail), now, cfgFp, modFp);
                Must(other is { Stato: 409 } && other.Value.Frase.StartsWith("L'istantanea è di un altro archivio"), "another archive: 409 " + other?.Frase);
                var missing = Controlla(root, archive, Parsed(idText + ":999:0" + tail), now, cfgFp, modFp);
                Must(missing is { Stato: 409 } && missing.Value.Frase.StartsWith("L'istantanea è più recente di questo archivio"), "readings missing: 409 " + missing?.Frase);
                Must(Controlla(root, archive, snap, now, cfgFp, modFp) is null, "its own snapshot is accepted");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (G00-C05) il registro degli scarti segue la stessa istantanea: gli scarti arrivati dopo il taglio non si contano", () =>
        {
            string dir = Temp("scarti");
            try
            {
                var (archive, config) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 1, 3));
                string path = (string)Prop(archive, "Percorso")!;
                void Discard(string at)
                {
                    using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
                    c.Open(); using var k = c.CreateCommand();
                    k.CommandText = "INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES(@t,'t/x','DOPPIONE','x')"; k.Parameters.AddWithValue("@t", at); k.ExecuteNonQuery();
                }
                Discard("2026-12-01T10:05:00Z"); Discard("2026-12-01T10:40:00Z");
                var snap = Snap(root, config, archive, U(2026, 12, 1, 12));
                Discard("2026-12-01T10:50:00Z");   // arrives after the snapshot, but its instant is inside the hour of the report
                Must(((string)Prop(snap, "Testo")!).Contains(":4:2:1:"), "the cut: 4 readings (00:00..03:00 is 4 rows), 2 discards, the lowest discard is row 1: " + Prop(snap, "Testo"));
                var m = archive.GetType().GetMethod("LeggiScartiPerOra")!;
                long Count(object? i) { var rows = (System.Collections.IEnumerable)m.Invoke(archive, new object?[] { U(2026, 12, 1, 10), U(2026, 12, 1, 11), default(CancellationToken), i })!; long n = 0; foreach (object r in rows) n += (long)Item(r, 3)!; return n; }
                Must(Count(snap) == 2, "with the snapshot: the 2 of before the cut, not the third");
                Must(Count(null) == 3, "without a snapshot the query is the old one: 3");
                var list = (System.Collections.IList)archive.GetType().GetMethod("ElencoScarti")!.Invoke(archive, new object?[] { U(2026, 12, 1, 10), U(2026, 12, 1, 11), 50, snap })!;
                Must(list.Count == 2, "the list of the discards follows the snapshot too");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------- the logical hash (design 25.3) ----------------
        static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        /// <summary>The hash of the definition worked out here from the text of the definition, never by calling the code under test.</summary>
        static string ByHand(Dictionary<string, string[]> rowsOfTable)
        {
            string[] order = { "letture", "scarti", "stime", "cursori", "abbonamenti", "archivio_meta", "modifiche" };
            var sb = new StringBuilder("impronta logica v1\n");
            foreach (string t in order)
            {
                var rows = rowsOfTable.TryGetValue(t, out var r) ? r : Array.Empty<string>();
                sb.Append(t).Append(' ').Append(rows.Length).Append(' ').Append(Sha("tabella " + t + "\n" + string.Concat(rows.Select(x => x + "\n")) + "fine " + t + " " + rows.Length + "\n")).Append('\n');
            }
            return Sha(sb.ToString());
        }
        static object Calc(string root, string file)
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            return T(root, "SwissFm.Collector.ArchivioDati.Copia").GetMethod("Calcola")!.Invoke(null, new object?[] { c, null })!;
        }

        check("CONTRACT v0.4.43 (G00-C08) l'impronta logica v1: quella calcolata a mano dal testo della definizione, uguale dopo VACUUM e con le righe inserite in un altro ordine, diversa se cambia una cella", () =>
        {
            string dir = Temp("impronta");
            try
            {
                // an archive with two readings and nothing else but its identity. A row is «tag + bytes + ":" + content» for each field then a line feed: I = integer, T = text.
                string file = Path.Combine(dir, "x.sqlite");
                void Exec(string path, string sql) { using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()); c.Open(); using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery(); }
                const string create = "CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL, osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL, qualita TEXT NOT NULL, ricevuta_utc TEXT NOT NULL, motivo TEXT NOT NULL DEFAULT '', ora_fonte TEXT NOT NULL DEFAULT '', UNIQUE(codice,osservata_utc));"
                    + "CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL);";
                Exec(file, create + "INSERT INTO archivio_meta VALUES('archivio_id','abc');"
                    + "INSERT INTO letture VALUES(2,'B','t/b','','2026-12-01T00:01:00Z',2500,'SUSPECT','2026-12-01T00:01:01Z','INDICE_IN_CALO','ARRIVO');"
                    + "INSERT INTO letture VALUES(1,'A','t/a','v','2026-12-01T00:00:00Z',-1500,'VALID','2026-12-01T00:00:01Z','','SENSORE');");
                // by hand: ids 1, 2 in the order of the id (not the order they were written); «-1500» is 5 bytes; «à» in a text would be 2 bytes (not used here)
                string r1 = "I1:1" + "T1:A" + "T3:t/a" + "T1:v" + "T20:2026-12-01T00:00:00Z" + "I5:-1500" + "T5:VALID" + "T20:2026-12-01T00:00:01Z" + "T0:" + "T7:SENSORE";
                string r2 = "I1:2" + "T1:B" + "T3:t/b" + "T0:" + "T20:2026-12-01T00:01:00Z" + "I4:2500" + "T7:SUSPECT" + "T20:2026-12-01T00:01:01Z" + "T14:INDICE_IN_CALO" + "T6:ARRIVO";
                string meta = "T11:archivio_id" + "T3:abc";
                string expected = ByHand(new() { ["letture"] = new[] { r1, r2 }, ["archivio_meta"] = new[] { meta } });
                var imp = Calc(root, file);
                Must((string)Prop(imp, "Hash")! == expected, "hash by hand " + expected + " against " + Prop(imp, "Hash"));
                Must((long)Prop(imp, "TotaleRighe")! == 3, "3 rows");
                // the same rows written in the other order into a new file, then VACUUM: the same hash (the layout does not count)
                string file2 = Path.Combine(dir, "y.sqlite");
                Exec(file2, create + "INSERT INTO letture VALUES(1,'A','t/a','v','2026-12-01T00:00:00Z',-1500,'VALID','2026-12-01T00:00:01Z','','SENSORE');"
                    + "INSERT INTO letture VALUES(2,'B','t/b','','2026-12-01T00:01:00Z',2500,'SUSPECT','2026-12-01T00:01:01Z','INDICE_IN_CALO','ARRIVO');INSERT INTO archivio_meta VALUES('archivio_id','abc');VACUUM;");
                Must((string)Prop(Calc(root, file2), "Hash")! == expected, "the other order of writing and a VACUUM: the same hash");
                // one cell changed (2500 -> 2501), one row more: both different
                string file3 = Path.Combine(dir, "z.sqlite");
                File.Copy(file, file3); Exec(file3, "UPDATE letture SET valore_milli=2501 WHERE id=2;");
                Must((string)Prop(Calc(root, file3), "Hash")! != expected, "one cell changed");
                string file4 = Path.Combine(dir, "w.sqlite");
                File.Copy(file, file4); Exec(file4, "INSERT INTO archivio_meta VALUES('altro','x');");
                Must((string)Prop(Calc(root, file4), "Hash")! != expected && (long)Prop(Calc(root, file4), "TotaleRighe")! == 4, "one row more");
                // an archive of an older program (no «motivo», no «ora_fonte») has the same hash as after the migration adds the two columns with their empty default
                string old = Path.Combine(dir, "old.sqlite");
                Exec(old, "CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL, osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL, qualita TEXT NOT NULL, ricevuta_utc TEXT NOT NULL);"
                    + "INSERT INTO letture VALUES(1,'A','t/a','v','2026-12-01T00:00:00Z',-1500,'VALID','2026-12-01T00:00:01Z');");
                string oldHash = (string)Prop(Calc(root, old), "Hash")!;
                Exec(old, "ALTER TABLE letture ADD COLUMN motivo TEXT NOT NULL DEFAULT '';ALTER TABLE letture ADD COLUMN ora_fonte TEXT NOT NULL DEFAULT '';");
                Must((string)Prop(Calc(root, old), "Hash")! == oldHash, "the migration does not change the logical hash");
                // the empty archive: seven tables, zero rows each
                string empty = Path.Combine(dir, "e.sqlite"); Exec(empty, "CREATE TABLE altro(x);");
                Must((string)Prop(Calc(root, empty), "Hash")! == ByHand(new()) && (long)Prop(Calc(root, empty), "TotaleRighe")! == 0, "an empty archive");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------- backup and restore (design 25.3) ----------------
        check("CONTRACT v0.4.43 (G00-C08, G02-C09) la copia di sicurezza è lo stato dell'archivio all'istante della lettura: righe scritte mentre si copia non entrano, conteggi e impronta uguali; ripristino con le stesse righe", () =>
        {
            string dir = Temp("copia");
            try
            {
                var (archive, config) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 23));   // by hand: 24 readings
                var copia = T(root, "SwissFm.Collector.ArchivioDati.Copia");
                var backup = copia.GetMethods().First(m => m.Name == "CopiaDiSicurezza");
                string source = (string)Prop(archive, "Percorso")!, dest = Path.Combine(dir, "copie", "c1.sqlite");
                Action write = () => Add(archive, "C1", U(2026, 12, 2), U(2026, 12, 2, 4), 3600, 1000);   // 5 more readings, written by ANOTHER connection while the copy holds its read transaction
                var r = backup.Invoke(null, new object?[] { source, dest, false, "0.4.43", U(2026, 12, 6, 12), write, null, null })!;
                Must((bool)Prop(r, "Riuscito")!, "the copy worked (the check inside compares the copy with the original at the instant of the reading): " + string.Join(" | ", (IEnumerable<string>)Prop(r, "Righe")!));
                var imp = Prop(r, "Impronta")!;
                Must((long)Prop(imp, "TotaleRighe")! == 25, "by hand 24 readings + 1 row of identity (archivio_meta) = 25 rows, without the 5 written meanwhile: " + Prop(imp, "TotaleRighe"));
                Must((long)Prop(Calc(root, source), "TotaleRighe")! == 30, "the original went on: 29 readings + identity = 30");
                Must((string)Prop(Calc(root, dest), "Hash")! == (string)Prop(imp, "Hash")! && (string)Prop(Calc(root, source), "Hash")! != (string)Prop(imp, "Hash")!, "the copy has the hash of the original at the instant, not of the original now");
                Must(File.Exists(dest + ".verifica.json") && !File.Exists(dest + "-wal") && !File.Exists(dest + "-shm") && Directory.GetFiles(Path.GetDirectoryName(dest)!).All(f => !f.Contains(".parziale-")), "one file, its reference, no leftovers");
                Must(((string)Prop(r, "Istantanea")!).EndsWith(":24:0@2026-12-06T12:00:00Z"), "the snapshot of the copy: " + Prop(r, "Istantanea"));
                // refuses to replace a file that exists, without the flag; the file is not touched; with the flag it is replaced
                byte[] bytes = File.ReadAllBytes(dest);
                var refused = backup.Invoke(null, new object?[] { source, dest, false, "0.4.43", null, null, null, null })!;
                Must(!(bool)Prop(refused, "Riuscito")! && ((IEnumerable<string>)Prop(refused, "Righe")!).First().Contains("--sovrascrivi") && File.ReadAllBytes(dest).SequenceEqual(bytes), "refused, untouched");
                var replaced = backup.Invoke(null, new object?[] { source, dest, true, "0.4.43", null, null, null, null })!;
                Must((bool)Prop(replaced, "Riuscito")! && (long)Prop(Prop(replaced, "Impronta")!, "TotaleRighe")! == 30, "with --sovrascrivi it is replaced by the copy of now (30 rows)");
                // the verification: intact -> yes
                var verify = copia.GetMethod("Verifica")!;
                Must((bool)Prop(verify.Invoke(null, new object?[] { dest, null, null, null })!, "Riuscito")!, "an intact copy is verified");
                // restore into a new archive: the same rows, the same hash; the restored file is a real archive that the program opens
                string restored = Path.Combine(dir, "nuovo", "sensori.sqlite");
                var restore = copia.GetMethod("Ripristina")!;
                var ok = restore.Invoke(null, new object?[] { dest, restored, false, "0.4.43", null, null, null })!;
                Must((bool)Prop(ok, "Riuscito")!, "restored: " + string.Join(" | ", (IEnumerable<string>)Prop(ok, "Righe")!));
                // the same rows (every table of the hash but the identity) and a NEW identity (SP-2): archivio_meta differs only in the archive id, and the restore is written in the register of the restores
                var hashRestored = Calc(root, restored); var hashCopy = Calc(root, dest);
                var tR = (System.Collections.IList)Prop(hashRestored, "Tabelle")!; var tC = (System.Collections.IList)Prop(hashCopy, "Tabelle")!;
                for (int i = 0; i < tC.Count; i++)
                {
                    string name = (string)Item(tC[i]!, 1)!; bool same = (string)Item(tR[i]!, 3)! == (string)Item(tC[i]!, 3)!;
                    Must(name == "archivio_meta" ? !same : same, "table " + name + (name == "archivio_meta" ? ": only the identity differs" : ": the same hash as the copy"));
                }
                Must((long)Prop(hashRestored, "TotaleRighe")! == (long)Prop(hashCopy, "TotaleRighe")!, "the same number of rows");
                string IdOf(string f) { using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = f, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); c.Open(); using var k = c.CreateCommand(); k.CommandText = "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'"; return (string)k.ExecuteScalar()!; }
                string idCopy = IdOf(dest), idRestored = IdOf(restored);
                Must(idCopy != idRestored && Guid.TryParseExact(idRestored, "D", out _), "a new archive id: " + idCopy + " -> " + idRestored);
                // an archive that exists is not replaced without the flag; with it, a copy of it is made next to it first, and the old journal files go
                byte[] before = File.ReadAllBytes(restored);
                var no = restore.Invoke(null, new object?[] { dest, restored, false, "0.4.43", null, null, null })!;
                Must(!(bool)Prop(no, "Riuscito")! && File.ReadAllBytes(restored).SequenceEqual(before), "the archive that exists is not touched without the flag");
                File.WriteAllBytes(restored + "-wal", new byte[] { 1, 2, 3 });   // a stale journal of the OLD file
                var yes = restore.Invoke(null, new object?[] { dest, restored, true, "0.4.43", null, null, null })!;
                Must((bool)Prop(yes, "Riuscito")! && !File.Exists(restored + "-wal") && Directory.GetFiles(Path.GetDirectoryName(restored)!, "sensori.sqlite.prima-del-ripristino-*").Length == 2, "replaced; the stale journal removed; the old archive kept next to it (file and its reference): " + string.Join(" | ", (IEnumerable<string>)Prop(yes, "Righe")!));
                using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = restored, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    c.Open(); using var k = c.CreateCommand(); k.CommandText = "SELECT archivio_id_prima || '>' || archivio_id_dopo FROM ripristini ORDER BY id";
                    var hist = new List<string>(); using var rd = k.ExecuteReader(); while (rd.Read()) hist.Add(rd.GetString(0));
                    Must(hist.Count == 2 && hist[0].StartsWith("nessuno") && hist[0].EndsWith(">" + idRestored) && hist[1].StartsWith(idRestored + ">") && !hist[1].EndsWith(">" + idRestored), "the register of the restores keeps both restores and the old identity: " + string.Join(" ; ", hist));
                }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (O-2) la nota dei sensori finti dice che il verdetto dimostrativo puo' essere «coerente» o «da rivedere» secondo la data di creazione; il resto della nota non cambia", () =>
        {
            string nota = (string)T(root, "SwissFm.Collector.Presentazione.RispostaVerdetto").GetField("NotaFinti")!.GetRawConstantValue()!;
            Must(nota.Contains("può essere «coerente» oppure «da rivedere» secondo la data di creazione dei sensori finti"), "the O-2 sentence");
            Must(nota.StartsWith("Sensori finti: l'archivio inventato contiene gli ultimi 21 giorni prima dell'avvio") && nota.Contains("servono 14 giorni contati") && nota.Contains("servono 3 mesi contati"), "the 0.4.42 text is still there");
        });

        check("CONTRACT v0.4.43 (G00-C08) una copia rovinata si rifiuta (byte cambiato, troncata, riferimento illeggibile); i sensori finti e il loro nome si escludono; mai nell'archivio vero", () =>
        {
            string dir = Temp("rifiuti");
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 23));
                var copia = T(root, "SwissFm.Collector.ArchivioDati.Copia");
                var backup = copia.GetMethods().First(m => m.Name == "CopiaDiSicurezza"); var verify = copia.GetMethod("Verifica")!; var restore = copia.GetMethod("Ripristina")!;
                string source = (string)Prop(archive, "Percorso")!, good = Path.Combine(dir, "good.sqlite");
                Must((bool)Prop(backup.Invoke(null, new object?[] { source, good, false, "0.4.43", null, null, null, null })!, "Riuscito")!, "the copy");
                bool Ok(string f) => (bool)Prop(verify.Invoke(null, new object?[] { f, null, null, null })!, "Riuscito")!;
                Must(Ok(good), "intact");
                // one byte changed in the middle of the file (a reading value): the SHA-256 of the file in the reference no longer matches
                string flipped = Path.Combine(dir, "flipped.sqlite"); File.Copy(good, flipped); File.Copy(good + ".verifica.json", flipped + ".verifica.json");
                var b = File.ReadAllBytes(flipped); b[b.Length / 2] ^= 0x01; File.WriteAllBytes(flipped, b);
                Must(!Ok(flipped), "a byte changed: refused");
                string cut = Path.Combine(dir, "cut.sqlite"); File.Copy(good, cut); File.Copy(good + ".verifica.json", cut + ".verifica.json");
                File.WriteAllBytes(cut, File.ReadAllBytes(good).Take(5000).ToArray());
                Must(!Ok(cut), "truncated: refused");
                // truncated and WITHOUT a reference: refused; an intact copy WITHOUT its reference file is refused too (SP-3: nothing says what it ought to hold)
                string cutBare = Path.Combine(dir, "cutbare.sqlite"); File.WriteAllBytes(cutBare, File.ReadAllBytes(good).Take(5000).ToArray());
                Must(!Ok(cutBare), "truncated without a reference: refused by the integrity check");
                string bare = Path.Combine(dir, "bare.sqlite"); File.Copy(good, bare);
                var bareResult = verify.Invoke(null, new object?[] { bare, null, null, null })!;
                Must(!(bool)Prop(bareResult, "Riuscito")! && ((IEnumerable<string>)Prop(bareResult, "Righe")!).Any(l => l.Contains("Manca il file di riferimento")), "without the reference file: refused, and the sentence says why");
                string garbage = Path.Combine(dir, "garbage.sqlite"); File.Copy(good, garbage); File.WriteAllText(garbage + ".verifica.json", "{ not json");
                Must(!Ok(garbage), "an unreadable reference: refused");
                string text = Path.Combine(dir, "text.sqlite"); File.WriteAllText(text, "this is not a database");
                Must(!Ok(text), "not an archive: refused");
                Must(!Ok(Path.Combine(dir, "missing.sqlite")), "a copy that does not exist");
                // restore from a bad copy writes nothing
                string target = Path.Combine(dir, "t", "sensori.sqlite");
                Must(!(bool)Prop(restore.Invoke(null, new object?[] { flipped, target, false, "0.4.43", null, null, null })!, "Riuscito")! && !File.Exists(target) && (!Directory.Exists(Path.Combine(dir, "t")) || Directory.GetFiles(Path.Combine(dir, "t")).Length == 0), "nothing written from a bad copy");
                // the invented sensors: by name (prova.*) in both directions, and by content (a reserved code in a copy) never into the real archive
                Must(!(bool)Prop(backup.Invoke(null, new object?[] { Path.Combine(dir, "prova.sqlite"), Path.Combine(dir, "x.sqlite"), false, "0.4.43", null, null, null, null })!, "Riuscito")!, "prova.* as the source");
                Must(!(bool)Prop(backup.Invoke(null, new object?[] { source, Path.Combine(dir, "PROVA.copia.sqlite"), false, "0.4.43", null, null, null, null })!, "Riuscito")! && !File.Exists(Path.Combine(dir, "PROVA.copia.sqlite")), "prova.* as the destination (any case)");
                Must(!(bool)Prop(restore.Invoke(null, new object?[] { good, Path.Combine(dir, "prova.sqlite"), false, "0.4.43", null, null, null })!, "Riuscito")!, "prova.* as the archive to restore");
                var ownMake = Make(root, dir, "con-finti.sqlite", U(2026, 12, 1), U(2026, 12, 1, 2));
                using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = (string)Prop(ownMake.Archive, "Percorso")!, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
                { c.Open(); using var k = c.CreateCommand(); k.CommandText = "INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(@c,'t','','2026-12-01T05:00:00Z',1,'VALID','2026-12-01T05:00:00Z')"; k.Parameters.AddWithValue("@c", "PROVA-X"); k.ExecuteNonQuery(); }
                string mixed = Path.Combine(dir, "mixed.sqlite");
                Func<string, bool> isReserved = SwissFm.Analisi.SensoriFinti.Riservato;
                Must(isReserved("PROVA-X") && !isReserved("C1"), "the reserved prefix of the invented sensors");
                // a real archive that holds an invented reading is NOT copied (invented data cannot enter a backup), and a copy made without the check is refused at verification and at restore
                var refusedMixed = backup.Invoke(null, new object?[] { (string)Prop(ownMake.Archive, "Percorso")!, mixed, false, "0.4.43", null, null, null, isReserved })!;
                Must(!(bool)Prop(refusedMixed, "Riuscito")! && !File.Exists(mixed) && !File.Exists(mixed + ".verifica.json"), "the archive with an invented reading is not copied: " + string.Join(" | ", (IEnumerable<string>)Prop(refusedMixed, "Righe")!));
                Must((bool)Prop(backup.Invoke(null, new object?[] { (string)Prop(ownMake.Archive, "Percorso")!, mixed, false, "0.4.43", null, null, null, null })!, "Riuscito")!, "(without the check the copy is made: the next two lines are the protection of the other side)");
                Must(!(bool)Prop(verify.Invoke(null, new object?[] { mixed, null, null, isReserved })!, "Riuscito")!, "the verification flags the invented reading in a copy");
                string real = Path.Combine(dir, "r", "sensori.sqlite");
                Must(!(bool)Prop(restore.Invoke(null, new object?[] { mixed, real, false, "0.4.43", isReserved, null, null })!, "Riuscito")! && !File.Exists(real), "a copy with invented readings is not restored as the real archive");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
    }
}
