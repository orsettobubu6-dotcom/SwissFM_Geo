using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using static DiagnosticsChecks;
using static V0443Checks1;

/// <summary>
/// v0.4.43, correction cycle 1 after the independent audit (design 25.12). Pure and deterministic like V0443Checks1 (fixed instants, temporary files, the real code through reflection).
/// SP-1 the snapshot binds the configuration, the model files and the pruning of the discards; SP-2 a restore gives the archive a new identity; SP-3 a copy without its reference, empty,
/// foreign or altered is refused; SP-4 instants that cannot be real; SP-5 the lock on the archive; SP-6 what may be a destination; SP-7/SP-8 sentences and no leftovers; ST-7 the REAL text.
/// </summary>
static class V0443Checks2
{
    private const string Sensori = "\"sensori\": [ { \"codice\": \"C1\", \"nome\": \"Contatore\", \"indirizzo\": \"t/c1\", \"unita\": \"kWh\", \"tipo\": \"CUMULATIVE\", \"intervallo_atteso_secondi\": 3600, \"in_servizio_dal\": \"2026-01-01\", \"soglie\": [ { \"codice\": \"S\", \"nome\": \"Soglia\", \"confronto\": \"sopra\", \"valore\": 100, \"durata_minima_minuti\": 0 } ] } ]";
    // R0 REV8 · Windows: SQLite keeps the archive open for writing, so a plain File.ReadAllBytes (FileShare.Read) is refused there.
    private static byte[] SharedBytes(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var m = new MemoryStream(); f.CopyTo(m); return m.ToArray();
    }
    private static bool CaseSensitiveNames(string dir)
    {
        string name = "maiuscole-" + Guid.NewGuid().ToString("N"), probe = Path.Combine(dir, name);
        File.WriteAllText(probe, "");
        try { return !File.Exists(Path.Combine(dir, name.ToUpperInvariant())); } finally { File.Delete(probe); }
    }
    internal static string ModelFile(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var sb = new StringBuilder("Date/Time,Electricity:Facility [kWh](Hourly)\n");
        for (var d = new DateTime(2001, 1, 1); d.Year == 2001; d = d.AddDays(1)) for (int h = 0; h < 24; h++) sb.Append(' ').Append(d.ToString("MM'/'dd", Inv)).Append("  ").Append((h + 1).ToString("00", Inv)).Append(":00:00,").Append(value).Append('\n');
        File.WriteAllText(path, sb.ToString()); return path;
    }
    /// <summary>A configuration text with the sensor C1 (a threshold) and, if «model», the model M1 on C1 (its file is written in «dir»/modelli/m.csv).</summary>
    internal static object Config(string root, string dir, string soglia, bool model, int atteso = 3600, Func<string, string>? edit = null, string modelFile = "modelli/m.csv")
    {
        string text = "{ " + Sensori.Replace("\"valore\": 100", "\"valore\": " + soglia).Replace("3600", atteso.ToString(Inv)) + (model ? ", \"modelli\": [ { \"codice\": \"M1\", \"nome\": \"Modello\", \"file\": \"" + modelFile + "\", \"colonna\": \"Electricity:Facility\", \"ora_del_modello\": \"solare\", \"sensori\": [\"C1\"] } ]" : "") + " }";
        if (edit is not null) text = edit(text);
        var r = T(root, "SwissFm.Collector.LettoreConfigurazione").GetMethod("Analizza")!.Invoke(null, new object?[] { text, null, dir })!;
        var errors = (List<string>)Item(r, 2)!;
        Must(Item(r, 1) is not null && errors.Count == 0, "the test configuration is valid: " + string.Join(" | ", errors));
        return Item(r, 1)!;
    }
    internal static object Copy(string root) => T(root, "SwissFm.Collector.ArchivioDati.Copia");
    internal static object? Do(string root, string method, params object?[] args)
    {
        var m = Copy(root) is Type t ? t : (Type)Copy(root);
        return m.GetMethod(method)!.Invoke(null, args);
    }
    internal static bool Ok(object? r) => (bool)Prop(r!, "Riuscito")!;
    internal static string Says(object? r) => string.Join(" | ", (IEnumerable<string>)Prop(r!, "Righe")!);
    internal static int Code(object? r) => (int)Prop(r!, "Codice")!;
    /// <summary>CopiaDiSicurezza(origine, destinazione, sovrascrivi, programma, adesso, dopoLaLettura, configurazione, codiceRiservato)</summary>
    internal static object? Backup(string root, string src, string dst, bool over, string? cfg = null, Func<string, bool>? reserved = null) => Do(root, "CopiaDiSicurezza", src, dst, over, "0.4.43", null, null, cfg, reserved);
    internal static object? Verify(string root, string copy, string? cfg = null, string? live = null) => Do(root, "Verifica", copy, cfg, live, null);
    internal static object? Restore(string root, string copy, string archive, bool over, string? cfg = null) => Do(root, "Ripristina", copy, archive, over, "0.4.43", null, cfg, null);
    internal static void Sql(string file, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString());
        c.Open(); using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery();
    }
    internal static object Parsed(string root, string text) => T(root, "SwissFm.Collector.ArchivioDati.Istantanea").GetMethod("Analizza")!.Invoke(null, new object?[] { text, null })!;
    internal static void NoLeftovers(string dir, string what)
    {
        var left = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Where(n => n!.Contains(".parziale-") || n.Contains(".ripristino-") || (!n.StartsWith("sensori.sqlite") && !n.StartsWith("altro.sqlite") && (n.EndsWith("-journal") || n.EndsWith("-wal") || n.EndsWith("-shm")))).ToList();
        Must(left.Count == 0, what + ": no temporary or journal file left: " + string.Join(",", left));
    }

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.43 (SP-1) l'istantanea lega la configurazione e i file dei modelli: se cambiano (soglia, intervallo, sensore tolto o aggiunto, voce o file del modello) lo stesso rapporto non si rifà (409 con la frase che dice che cosa), se non cambiano si rifà identico", () =>
        {
            string dir = Temp("sp1");
            try
            {
                ModelFile(Path.Combine(dir, "modelli", "m.csv"), "1.0");
                var (archive, _) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var cfg = Config(root, dir, "100", true);
                var now = U(2026, 12, 6, 12);
                var snap = Snap(root, cfg, archive, U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var z1 = Report(root, cfg, archive, primo, primo, snap);
                Must(Controlla(root, archive, snap, now, CfgFp(root, cfg), ModFp(root, cfg)) is null, "the same configuration and model: accepted");
                // the same configuration read again from the same text: the same fingerprints (no dependence on the object, the order in memory or the run)
                var cfgAgain = Config(root, dir, "100", true);
                Must(CfgFp(root, cfg) == CfgFp(root, cfgAgain) && ModFp(root, cfg) == ModFp(root, cfgAgain), "fingerprints depend on the content only");
                Must(CfgFp(root, cfg).Length == 16 && ModFp(root, cfg).Length == 16, "16 hexadecimal characters each");
                var z2 = Report(root, cfgAgain, archive, primo, primo, snap);
                foreach (var k in z1.Keys) Must(z1[k] == z2[k], k + ": the same snapshot and the same configuration give the same bytes");
                // a threshold, an expected interval, a sensor added (here: a second configuration without the model entry), the model entry: every one changes the configuration fingerprint and is refused naming it
                // a sensor ADDED (C2 next to C1) and a sensor REMOVED (the snapshot is taken on the configuration with two sensors, the other one has only C1): both are a different configuration
                const string C2 = "{ \"codice\": \"C2\", \"nome\": \"Secondo\", \"indirizzo\": \"t/c2\", \"unita\": \"kWh\", \"tipo\": \"CUMULATIVE\", \"intervallo_atteso_secondi\": 3600, \"in_servizio_dal\": \"2026-01-01\" }";
                var cfgTwo = Config(root, dir, "100", true, 3600, t => t.Replace("\"sensori\": [ ", "\"sensori\": [ " + C2 + ", "));
                Must(CfgFp(root, cfgTwo) != CfgFp(root, cfg), "a sensor added: the configuration fingerprint changes");
                var snapTwo = Snap(root, cfgTwo, archive, U(2026, 12, 6, 11, 45, 55));
                var removed = Controlla(root, archive, snapTwo, now, CfgFp(root, cfg), ModFp(root, cfg));
                Must(removed is { Stato: 409 } && removed.Value.Frase.Contains("configurazione") && removed.Value.Frase.Contains("cambiat"), "a sensor removed (snapshot with two sensors, configuration with one): 409 naming the configuration: " + removed?.Frase);
                Must(Controlla(root, archive, snapTwo, now, CfgFp(root, cfgTwo), ModFp(root, cfgTwo)) is null, "(the snapshot is fine on the configuration it was taken on)");
                foreach (var (name, other) in new (string, object)[] { ("threshold 100 -> 90", Config(root, dir, "90", true)), ("expected interval 3600 -> 600", Config(root, dir, "100", true, 600)), ("sensor added", cfgTwo), ("model entry taken away", Config(root, dir, "100", false)) })
                {
                    Must(CfgFp(root, other) != CfgFp(root, cfg), name + ": the configuration fingerprint changes");
                    var r = Controlla(root, archive, snap, now, CfgFp(root, other), ModFp(root, other));
                    Must(r is { Stato: 409 } && r.Value.Frase.Contains("configurazione") && r.Value.Frase.Contains("cambiat"), name + ": 409 and the sentence names the configuration: " + r?.Frase);
                }
                // the content of the model file changes, the configuration does not: the model fingerprint changes and the sentence names the model
                string modelBefore = ModFp(root, cfg);
                ModelFile(Path.Combine(dir, "modelli", "m.csv"), "2.0");
                Must(ModFp(root, cfg) != modelBefore && ModFp(root, cfgAgain) != modelBefore, "the model fingerprint of the SAME configuration changes when the content of the file changes (both objects read the file now)");
                var cm = Controlla(root, archive, snap, now, CfgFp(root, cfg), ModFp(root, cfg));
                Must(cm is { Stato: 409 } && cm.Value.Frase.Contains("modello") && !cm.Value.Frase.Contains("configurazione"), "a model file changed: 409 naming the model only: " + cm?.Frase);
                // a report on the snapshot with the changed model refuses to be written instead of writing a different content
                var ex = Throws<System.Reflection.TargetInvocationException>(() => Report(root, cfg, archive, primo, primo, snap));
                Must(ex.InnerException?.GetType().Name == "IstantaneaCambiataException" && ex.InnerException.Message.Contains("cambiato"), "the report itself refuses when the model is no longer the one of the snapshot: " + ex.InnerException?.Message);
                ModelFile(Path.Combine(dir, "modelli", "m.csv"), "1.0");
                Must(Controlla(root, archive, snap, now, CfgFp(root, cfg), ModFp(root, cfg)) is null, "with the model file as it was: accepted again, and the report is again the same");
                var z3 = Report(root, cfg, archive, primo, primo, snap);
                foreach (var k in z1.Keys) Must(z1[k] == z3[k], k + ": the same bytes again");
                Must(z1["copertura.csv"].Contains("# Istantanea: " + (string)Prop(snap, "Testo")! + " (") && z1["copertura.csv"].Contains("non sono coperti"), "the line of the snapshot says what is NOT covered");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-1) la potatura degli scarti: il minimo id degli scarti sta nell'istantanea; se il registro è stato potato dopo, lo stesso rapporto non si rifà (409), mai un contenuto diverso", () =>
        {
            string dir = Temp("sp1p");
            try
            {
                var (archive, cfg) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 1, 3));
                string path = (string)Prop(archive, "Percorso")!;
                for (int i = 0; i < 10; i++) Sql(path, "INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES('2026-12-01T10:" + (10 + i) + ":00Z','t/x','DOPPIONE','x')");
                var snap = Snap(root, cfg, archive, U(2026, 12, 1, 12));
                string text = (string)Prop(snap, "Testo")!;
                Must(text.Contains(":4:10:1:"), "the snapshot says: 4 readings, last discard 10, lowest discard 1: " + text);
                var now = U(2026, 12, 1, 13); string c = CfgFp(root, cfg), m = ModFp(root, cfg);
                Must(Controlla(root, archive, snap, now, c, m) is null, "before the pruning: accepted");
                Sql(path, "INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES('2026-12-01T12:03:00Z','t/x','DOPPIONE','x')");   // a discard that arrives after the cut: not a problem
                Must(Controlla(root, archive, snap, now, c, m) is null, "a discard added after the cut: still accepted (it is above the cut)");
                var pruned = archive.GetType().GetMethod("Pota")!.Invoke(archive, new object?[] { 5 });   // keeps the newest 5 rows of the register
                Must((long)pruned! == 6, "the pruning removed the 6 oldest rows: " + pruned);
                var r = Controlla(root, archive, snap, now, c, m);
                Must(r is { Stato: 409 } && r.Value.Frase.Contains("potato"), "after the pruning: 409 and the sentence says the register was pruned: " + r?.Frase);
                var fresh = Snap(root, cfg, archive, U(2026, 12, 1, 12));
                Must(((string)Prop(fresh, "Testo")!).Contains(":4:11:7:"), "a new snapshot is fine: last discard 11, lowest 7: " + Prop(fresh, "Testo"));
                Must(Controlla(root, archive, fresh, now, c, m) is null, "and it is accepted");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-4) un'istantanea con istante futuro, prima del 2000, o che non va d'accordo con gli id (prima dell'arrivo dell'ultima lettura o dopo l'arrivo della successiva) si rifiuta", () =>
        {
            string dir = Temp("sp4");
            try
            {
                var (archive, cfg) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));   // readings 1..10, received at their instant (01.12 00:00 ... 09:00)
                string c = CfgFp(root, cfg), m = ModFp(root, cfg);
                string id = (string)Prop(Snap(root, cfg, archive, U(2026, 12, 1, 12)), "Testo")!; id = id[..id.IndexOf(':')];
                string Text(int cut, string at) => id + ":" + cut + ":0:0:" + c + ":" + m + "@" + at;
                var now = U(2026, 12, 1, 12);
                Must(Controlla(root, archive, Parsed(root, Text(10, "2026-12-01T12:00:00Z")), now, c, m) is null, "(a consistent snapshot at 12:00 with all 10 readings is accepted)");
                // by hand: the program's clock is 12:00 and the tolerance 5 minutes: 12:05:00 is still accepted, 12:05:01 is the future
                Must(Controlla(root, archive, Parsed(root, Text(10, "2026-12-01T12:05:00Z")), now, c, m) is null, "exactly the tolerance: accepted");
                foreach (var (name, at, status) in new[] { ("future by a second beyond the tolerance", "2026-12-01T12:05:01Z", 400), ("year 2099", "2099-01-01T00:00:00Z", 400), ("year 9999", "9999-12-31T23:59:59Z", 400), ("year 0001", "0001-01-01T00:00:00Z", 400), ("year 1999", "1999-12-31T23:59:59Z", 400) })
                {
                    var r = Controlla(root, archive, Parsed(root, Text(10, at)), now, c, m);
                    Must(r is not null && r.Value.Stato == status && r.Value.Frase.Length > 20, name + ": refused with " + status + ": " + r?.Frase);
                }
                // reading 10 was received at 09:00: an instant of 08:00 for a cut at 10 is impossible (the reading did not exist yet); 08:54 is inside the tolerance
                var before = Controlla(root, archive, Parsed(root, Text(10, "2026-12-01T08:00:00Z")), now, c, m);
                Must(before is { Stato: 409 } && before.Value.Frase.Contains("prima del momento in cui è arrivata"), "before the arrival of the last reading: 409: " + before?.Frase);
                Must(Controlla(root, archive, Parsed(root, Text(10, "2026-12-01T08:55:00Z")), now, c, m) is null, "within the tolerance of the arrival: accepted");
                // cut 5 means reading 6 (received 05:00) did not exist yet; an instant of 12:00 says it did: impossible
                var after = Controlla(root, archive, Parsed(root, Text(5, "2026-12-01T12:00:00Z")), now, c, m);
                Must(after is { Stato: 409 } && after.Value.Frase.Contains("dopo l'arrivo della lettura che segue"), "after the arrival of the next reading: 409: " + after?.Frase);
                Must(Controlla(root, archive, Parsed(root, Text(5, "2026-12-01T04:30:00Z")), now, c, m) is null, "an instant between the two arrivals: accepted");
                // an empty archive: no reading received, only the plain limits apply
                Must(Controlla(root, archive, Parsed(root, Text(0, "2026-12-01T00:00:00Z")), now, c, m) is null, "cut 0 at the very start: accepted");
                var zero = Controlla(root, archive, Parsed(root, Text(0, "2026-12-01T12:00:00Z")), now, c, m);
                Must(zero is { Stato: 409 }, "cut 0 with an instant long after the first reading arrived: 409: " + zero?.Frase);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-2) il ripristino dà una IDENTITÀ NUOVA: l'istantanea presa prima non vale più (409), le letture riusano gli id ma l'archivio_id è diverso, e il registro dei ripristini (solo in aggiunta) tiene l'id di prima e l'istante", () =>
        {
            string dir = Temp("sp2");
            try
            {
                var (archive, cfg) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string live = (string)Prop(archive, "Percorso")!, copy = Path.Combine(dir, "c.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "copy at 10 readings");
                Add(archive, "C1", U(2026, 12, 1, 10), U(2026, 12, 1, 14), 3600, 1000);   // 5 more (ids 11..15)
                var old = Snap(root, cfg, archive, U(2026, 12, 6, 12));
                string oldText = (string)Prop(old, "Testo")!, c = CfgFp(root, cfg), m = ModFp(root, cfg);
                Must(oldText.Contains(":15:0:0:"), "the snapshot before the restore: cut 15: " + oldText);
                archive.GetType().GetMethod("Dispose")!.Invoke(archive, null);   // the program is off: it holds no connection
                var r = Restore(root, copy, live, true);
                Must(Ok(r), "restored: " + Says(r));
                Must(Says(r).Contains("Nuova identità dell'archivio"), "the sentence says that the identity is new: " + Says(r));
                var type = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
                var decide = Delegate.CreateDelegate(T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo"), T(root, "SwissFm.Collector.Acquisizione.Arrivo").GetMethod("DecidiConOra")!);
                var restored = Activator.CreateInstance(type, live, Prop(cfg, "Sensori"), decide)!;
                type.GetMethod("Apri")!.Invoke(restored, null);
                Add(restored, "C1", U(2026, 12, 3), U(2026, 12, 3, 4), 3600, 1000);   // new readings: they reuse the ids 11..15
                string newId = (string)Prop(restored, "Identificativo")!;
                Must(newId != oldText[..oldText.IndexOf(':')], "the archive id is not the old one");
                var refusal = Controlla(root, restored, old, U(2026, 12, 6, 13), c, m);
                Must(refusal is { Stato: 409 } && refusal.Value.Frase.Contains("ripristinato"), "the old snapshot is refused (the ids 1..15 mean other readings now): " + refusal?.Frase);
                // the rows of the register: before = the id of the old archive, after = the new one; a second restore keeps the first row
                string before1 = oldText[..oldText.IndexOf(':')];
                using (var cn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    cn.Open(); using var k = cn.CreateCommand(); k.CommandText = "SELECT archivio_id_prima,archivio_id_dopo,quando_utc FROM ripristini ORDER BY id";
                    using var rd = k.ExecuteReader(); Must(rd.Read() && rd.GetString(0) == before1 && rd.GetString(1) == newId && rd.GetString(2).Length == 20, "one row: the old id, the new id, the instant");
                }
                // append only: no update, no delete
                var up = Throws<Exception>(() => Sql(live, "UPDATE ripristini SET archivio_id_prima='x'"));
                Must(up.Message.Contains("solo aggiungere"), "the register of the restores cannot be changed: " + up.Message);
                var del = Throws<Exception>(() => Sql(live, "DELETE FROM ripristini"));
                Must(del.Message.Contains("solo aggiungere"), "nor emptied");
                type.GetMethod("Dispose")!.Invoke(restored, null);
                var again2 = Restore(root, copy, live, true); Must(Ok(again2), "a second restore: " + Says(again2));
                using (var cn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    cn.Open(); using var k = cn.CreateCommand(); k.CommandText = "SELECT COUNT(*) FROM ripristini"; Must((long)k.ExecuteScalar()! == 2, "the register of the archive that was replaced is carried over: 2 rows");
                    k.CommandText = "SELECT archivio_id_prima FROM ripristini WHERE id=2"; Must((string)k.ExecuteScalar()! == newId, "the second row starts from the id of the first restore");
                }
                // a never restored archive has no row and keeps its own identity (the table is empty and not part of the logical hash v1)
                var (fresh, _) = Make(root, dir, "mai.sqlite", U(2026, 12, 1), U(2026, 12, 1, 2));
                using (var cn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = (string)Prop(fresh, "Percorso")!, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                { cn.Open(); using var k = cn.CreateCommand(); k.CommandText = "SELECT COUNT(*) FROM ripristini"; Must((long)k.ExecuteScalar()! == 0, "a never restored archive: no restore in the register"); }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-3) una copia senza riferimento, di 0 byte, estranea (un altro SQLite), con schema sbagliato, con riferimento che non torna o con le righe cambiate: --verifica-copia e --ripristina la rifiutano (uscita 1) con la frase; non entra nessun dato inventato", () =>
        {
            string dir = Temp("sp3");
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string live = (string)Prop(archive, "Percorso")!, good = Path.Combine(dir, "c", "good.sqlite");
                Must(Ok(Backup(root, live, good, false)), "the copy");
                string Dup(string name) { string f = Path.Combine(dir, "c", name); File.Copy(good, f, true); if (File.Exists(good + ".verifica.json")) File.Copy(good + ".verifica.json", f + ".verifica.json", true); return f; }
                void Refused(string f, string needle, string why)
                {
                    var v = Verify(root, f);
                    Must(!Ok(v) && Code(v) == 1 && Says(v).Contains(needle), why + ": verification refused with «" + needle + "»: " + Says(v));
                    string target = Path.Combine(dir, "t_" + Path.GetFileName(f), "sensori.sqlite");
                    var r = Restore(root, f, target, false);
                    Must(!Ok(r) && Code(r) == 1 && !File.Exists(target), why + ": restore refused, nothing written: " + Says(r));
                }
                // no reference file
                string bare = Path.Combine(dir, "c", "senza.sqlite"); File.Copy(good, bare); Refused(bare, "Manca il file di riferimento", "no reference");
                // altered rows, reference of the original left in place: the SHA-256 of the file differs
                string alt = Dup("alt.sqlite"); Sql(alt, "DROP TRIGGER letture_no_update; UPDATE letture SET valore_milli=999999999 WHERE id=1");
                Refused(alt, "non è più quella che è stata scritta", "altered rows");
                // altered rows AND the reference rewritten for the file (size and SHA-256 of the file), but not the logical hash: the logical hash catches it
                string alt2 = Dup("alt2.sqlite"); Sql(alt2, "DROP TRIGGER letture_no_update; UPDATE letture SET valore_milli=999999999 WHERE id=1");
                string refText = File.ReadAllText(alt2 + ".verifica.json");
                refText = System.Text.RegularExpressions.Regex.Replace(refText, "\"file_sha256\": \"[0-9a-f]+\"", "\"file_sha256\": \"" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(alt2))).ToLowerInvariant() + "\"");
                refText = System.Text.RegularExpressions.Regex.Replace(refText, "\"file_byte\": \\d+", "\"file_byte\": " + new FileInfo(alt2).Length);
                File.WriteAllText(alt2 + ".verifica.json", refText);
                Refused(alt2, "impronta logica", "the recomputed logical hash differs from the reference");
                // a reference edited in one place only (the hash of a table changed, the aggregate not): it does not agree with itself
                string ed = Dup("ed.sqlite"); string et = File.ReadAllText(ed + ".verifica.json");
                File.WriteAllText(ed + ".verifica.json", System.Text.RegularExpressions.Regex.Replace(et, "(\"letture\": \\{ \"righe\": \\d+, \"hash\": \")[0-9a-f]{64}", "${1}" + new string('0', 64)));
                Refused(ed, "non è coerente con sé stesso", "a reference edited in one place");
                // empty file, with a reference copied from a good one
                string empty = Path.Combine(dir, "c", "vuoto.sqlite"); File.WriteAllBytes(empty, Array.Empty<byte>()); File.Copy(good + ".verifica.json", empty + ".verifica.json"); Refused(empty, "vuoto", "0 bytes");
                // a foreign SQLite (a table of customers) with a reference that is a copy of a good one: the file hash differs; and then with the reference rewritten for it
                string foreign = Path.Combine(dir, "c", "estraneo.sqlite"); Sql(foreign, "CREATE TABLE clienti(nome TEXT); INSERT INTO clienti VALUES('x')"); File.Copy(good + ".verifica.json", foreign + ".verifica.json");
                Refused(foreign, "non è più quella", "foreign sqlite with a foreign reference");
                // wrong schema with a reference built for it by the program itself is impossible (the backup refuses a foreign source): the source is refused
                var bf = Backup(root, foreign, Path.Combine(dir, "c", "da-estraneo.sqlite"), false);
                Must(!Ok(bf) && Code(bf) == 1 && Says(bf).Contains("non è un archivio del Raccoglitore") && !File.Exists(Path.Combine(dir, "c", "da-estraneo.sqlite")), "a foreign sqlite is not copied either: " + Says(bf));
                var be = Backup(root, empty, Path.Combine(dir, "c", "da-vuoto.sqlite"), false);
                Must(!Ok(be) && !File.Exists(Path.Combine(dir, "c", "da-vuoto.sqlite")), "an empty file is not copied: " + Says(be));
                Must(Ok(Verify(root, good)), "(the good copy is still verified)");
                // an unreadable reference
                string junk = Dup("junk.sqlite"); File.WriteAllText(junk + ".verifica.json", "{ not json"); Refused(junk, "non è leggibile", "an unreadable reference");
                // the invented data cannot come in through a restore: the altered copy never became an archive
                Must(Directory.GetDirectories(dir).All(d => !Directory.GetFiles(d, "sensori.sqlite").Any()), "no archive was created from any refused copy");
                // and a reference of ANOTHER copy given to this file (identity differs)
                var (archive2, _) = Make(root, dir, "altro.sqlite", U(2026, 12, 1), U(2026, 12, 1, 2));
                string other = Path.Combine(dir, "c", "other.sqlite"); Must(Ok(Backup(root, (string)Prop(archive2, "Percorso")!, other, false)), "another copy");
                string swapped = Path.Combine(dir, "c", "scambiata.sqlite"); File.Copy(good, swapped); File.Copy(other + ".verifica.json", swapped + ".verifica.json");
                Refused(swapped, "non è più quella", "the reference of another copy");
                NoLeftovers(dir, "after the refusals");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-6) come destinazione o sorgente si rifiutano sensori.json, prova.*, l'archivio vivo e i suoi -wal/-shm/-journal/.lock, una cartella, un file che esiste e non è una copia (anche con --sovrascrivi); si sostituisce solo una copia precedente (con il suo riferimento)", () =>
        {
            string dir = Temp("sp6");
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string live = (string)Prop(archive, "Percorso")!, cfg = Path.Combine(dir, "sensori.json");
                File.WriteAllText(cfg, "{ \"sensori\": [] }\n"); byte[] cfgBytes = File.ReadAllBytes(cfg);
                byte[] liveBytes = SharedBytes(live);
                string notBackup = Path.Combine(dir, "documento.txt"); File.WriteAllText(notBackup, "importante"); string folder = Path.Combine(dir, "una-cartella"); Directory.CreateDirectory(folder);
                foreach (var (name, dst) in new[] { ("sensori.json (the configuration)", cfg), ("a sensori.json elsewhere", Path.Combine(dir, "altrove", "sensori.json")), ("the live archive", live), ("its -wal", live + "-wal"), ("its -shm", live + "-shm"), ("its -journal", live + "-journal"),
                    ("its lock file", live + ".lock"), ("a folder", folder), ("a file that is not a backup", notBackup), ("a prova.* file", Path.Combine(dir, "prova.sqlite")), ("a reference file", Path.Combine(dir, "x.sqlite.verifica.json")) })
                    foreach (bool over in new[] { false, true })
                    {
                        var r = Backup(root, live, dst, over, cfg);
                        Must(!Ok(r) && Code(r) == 1, name + (over ? " with --sovrascrivi" : "") + ": refused: " + Says(r));
                    }
                Must(File.ReadAllBytes(cfg).SequenceEqual(cfgBytes), "sensori.json untouched");
                Must(File.ReadAllText(notBackup) == "importante" && Directory.Exists(folder), "the other file and the folder untouched");
                Must(SharedBytes(live).SequenceEqual(liveBytes), "the live archive untouched");
                Must(!Directory.Exists(Path.Combine(dir, "altrove")), "no folder was created for a refused destination");
                // a previous copy: replaced only with the flag
                string c1 = Path.Combine(dir, "c1.sqlite"); Must(Ok(Backup(root, live, c1, false, cfg)), "first copy");
                Must(!Ok(Backup(root, live, c1, false, cfg)), "without the flag: refused");
                Must(Ok(Backup(root, live, c1, true, cfg)), "with the flag a previous copy is replaced");
                // a copy whose reference is gone is not recognised any more: not replaced
                File.Delete(c1 + ".verifica.json");
                var lost = Backup(root, live, c1, true, cfg);
                Must(!Ok(lost) && Says(lost).Contains("non è una copia fatta da questo programma"), "a copy without its reference is not recognised: " + Says(lost));
                // the sources of a verification and of a restore
                foreach (var (name, src) in new[] { ("the configuration", cfg), ("the live archive", live), ("its -journal", live + "-journal"), ("a folder", folder), ("prova.*", Path.Combine(dir, "prova.sqlite")) })
                {
                    var v = Verify(root, src, cfg, live); Must(!Ok(v) && Code(v) == 1, name + " as a copy to verify: refused: " + Says(v));
                    var r = Restore(root, src, Path.Combine(dir, "rip", "sensori.sqlite"), false, cfg); Must(!Ok(r) && Code(r) == 1, name + " as a copy to restore: refused: " + Says(r));
                }
                var toCfg = Restore(root, c1, cfg, true, cfg); Must(!Ok(toCfg) && File.ReadAllBytes(cfg).SequenceEqual(cfgBytes), "the configuration as the archive to restore: refused");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-7, SP-8) percorsi sbagliati (vuoto, NUL, sotto un file, troppo lungo, una cartella al posto del file) e file vuoti o estranei danno UNA frase (mai un'eccezione) e nessun provvisorio o -journal resta", () =>
        {
            string dir = Temp("sp7");
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 5));
                string live = (string)Prop(archive, "Percorso")!, file = Path.Combine(dir, "file.txt"); File.WriteAllText(file, "x");
                string good = Path.Combine(dir, "good.sqlite"); Must(Ok(Backup(root, live, good, false)), "copy");
                var bad = new[] { "", "   ", "a\0b", Path.Combine(file, "sub", "x.sqlite"), Path.Combine(dir, new string('x', 400), "y.sqlite"), dir };
                foreach (string p in bad)
                {
                    foreach (var (what, r) in new (string, object?)[] { ("backup to", Backup(root, live, p, false)), ("backup from", Backup(root, p, Path.Combine(dir, "out.sqlite"), false)), ("verify", Verify(root, p)), ("restore from", Restore(root, p, Path.Combine(dir, "ar.sqlite"), false)), ("restore to", Restore(root, good, p, true)) })
                    {
                        string shown = p.Length > 20 ? p[..20] + "..." : p.Replace("\0", "NUL");
                        Must(!Ok(r) && Code(r) == 1 && ((IEnumerable<string>)Prop(r!, "Righe")!).Count() >= 1 && !Says(r).Contains("   at "), what + " «" + shown + "»: a refusal with a sentence, no exception: " + Says(r));
                    }
                }
                NoLeftovers(dir, "after the bad paths");
                Must(!File.Exists(Path.Combine(dir, "out.sqlite")) && !File.Exists(Path.Combine(dir, "ar.sqlite")), "nothing written");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (SP-5) il blocco sull'archivio: chi lo tiene (il programma acceso, con qualunque configurazione o porta) impedisce il ripristino con uscita 4 e senza toccare nulla; anche un altro processo che ha l'archivio aperto, senza blocco, lo impedisce; a blocco libero il ripristino riesce", () =>
        {
            string dir = Temp("sp5");
            try
            {
                var (archive, cfg) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));   // the program's connection to the archive stays open (WAL)
                string live = (string)Prop(archive, "Percorso")!, copy = Path.Combine(dir, "c.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "copy");
                var lockType = T(root, "SwissFm.Collector.ArchivioDati.BloccoArchivio");
                var take = lockType.GetMethod("Prendi")!;
                // 1. the lock file is held by the "program": the restore finds it, whatever the configuration says
                object? held = take.Invoke(null, new object?[] { live });
                Must(held is not null, "the first holder takes the lock");
                Must(take.Invoke(null, new object?[] { live }) is null, "a second holder does not");
                byte[] before = SharedBytes(live);
                var r1 = Restore(root, copy, live, true);
                Must(!Ok(r1) && Code(r1) == 4 && Says(r1).Contains("Non è stato toccato nulla") && SharedBytes(live).SequenceEqual(before), "lock held: exit 4, nothing touched: " + Says(r1));
                ((IDisposable)held!).Dispose();
                // 2. no lock file (an older program), but another connection has the archive open in WAL mode: SQLite says so
                var r2 = Restore(root, copy, live, true);
                Must(!Ok(r2) && Code(r2) == 4 && Says(r2).Contains("ha ancora aperto l'archivio"), "an open connection without a lock file: exit 4: " + Says(r2));
                Must(Directory.GetFiles(dir, "*.prima-del-ripristino-*").Length == 0 && SharedBytes(live).Length > 0, "no copy made, the archive is still there");
                NoLeftovers(dir, "after the refusals");
                // 3. nobody holds it: the restore works
                archive.GetType().GetMethod("Dispose")!.Invoke(archive, null);
                var r3 = Restore(root, copy, live, true);
                Must(Ok(r3), "free: restored: " + Says(r3));
                var again = take.Invoke(null, new object?[] { live });
                Must(again is IDisposable, "and the lock is free again after the restore");
                ((IDisposable)again!).Dispose();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // R0 REV11 · Since REV8 the restore on Windows asks the SYSTEM first (Copia.ApertoDaAltri: an exclusive open, refused while any other handle to the file is open), so case 2 of SP-5 above is answered there and
        // the question to SQLITE that follows is no longer reached in that scenario. What still reaches it, on every system, is a program that opens the archive AFTER the question to the system: here a connection is
        // opened at the point «preimmagine» (the seam of the checks, which comes after that question and before the one to SQLite). The points seen prove where the restore stopped.
        check("CONTRACT R0 REV11 (SP-5, la domanda a SQLite) un programma che apre l'archivio dopo la domanda al sistema e prima di quella a SQLite è trovato da SQLite: uscita 4 con «ha ancora aperto l'archivio», il ripristino si ferma tra «preimmagine» e «dopo-verifica», nulla è toccato e nulla resta; chiusa quella connessione il ripristino riesce", () =>
        {
            string dir = Temp("sp5q");
            var seam = ((Type)Copy(root)).GetProperty("PuntoDiGuasto", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            SqliteConnection? late = null;
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string live = (string)Prop(archive, "Percorso")!, copy = Path.Combine(dir, "c.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "copy");
                archive.GetType().GetMethod("Dispose")!.Invoke(archive, null);   // nobody has the archive when the restore starts: neither the lock file nor the question to the system (Windows) stops it
                byte[] before = SharedBytes(live);
                var points = new List<string>();
                seam.SetValue(null, (Action<string>)(p =>
                {
                    points.Add(p);
                    if (p != "preimmagine" || late is not null) return;
                    late = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
                    late.Open(); using var k = late.CreateCommand(); k.CommandText = "SELECT COUNT(*) FROM letture"; k.ExecuteScalar();   // it has read: in WAL mode it now keeps the archive
                }));
                var r = Restore(root, copy, live, true);
                Must(late is not null && points.SequenceEqual(new[] { "preimmagine" }), "the restore went past the question to the system and stopped before «dopo-verifica»: " + string.Join(",", points) + " · " + Says(r));
                Must(!Ok(r) && Code(r) == 4 && Says(r).Contains("ha ancora aperto l'archivio") && Says(r).Contains("Non è stato toccato nulla"), "a connection opened after the question to the system: SQLite finds it, exit 4: " + Says(r));
                Must(SharedBytes(live).SequenceEqual(before), "the archive is byte for byte as it was");
                var left = Directory.GetFiles(dir).Select(Path.GetFileName).Where(n => n!.Contains(".prima-del-ripristino-") || n.Contains(".preimmagine-") || n.Contains(".analisi-") || n.Contains(".guasto-") || n.Contains(".sospeso-")).ToList();
                Must(left.Count == 0, "no copy made, no pre-image or scratch copy left: " + string.Join(",", left));
                NoLeftovers(dir, "after the refusal");
                // the connection is closed: the same restore works
                late!.Dispose(); late = null; seam.SetValue(null, null);
                var r2 = Restore(root, copy, live, true);
                Must(Ok(r2), "free: restored: " + Says(r2));
            }
            finally { seam.SetValue(null, null); late?.Dispose(); try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (ciclo 2, N-3, N-4, N-5) l'impronta dei modelli: il NOME del file entra (è nel rapporto), il contenuto è quello dei byte LETTI (non quello del disco adesso), A poi B poi A si vede; indirizzo MQTT, chiave del valore e intervallo minimo NON entrano e il rapporto è identico byte per byte", () =>
        {
            string dir = Temp("c2fp");
            try
            {
                string mfile = Path.Combine(dir, "modelli", "m.csv");
                ModelFile(mfile, "1.0");
                var (archive, _) = Make(root, dir, "a.sqlite", U(2026, 12, 1), U(2026, 12, 6, 9));
                var cfg = Config(root, dir, "100", true);
                var snap = Snap(root, cfg, archive, U(2026, 12, 6, 11, 45, 55));
                var primo = new DateTime(2026, 12, 5);
                var z1 = Report(root, cfg, archive, primo, primo, snap);
                var now = U(2026, 12, 6, 12);
                // N-3: the same content under another NAME: the note «Modello: … (file m2.csv …)» of the report differs, so the fingerprint must differ too
                ModelFile(Path.Combine(dir, "modelli", "m2.csv"), "1.0");
                var cfgM2 = Config(root, dir, "100", true, 3600, null, "modelli/m2.csv");
                Must(ModFp(root, cfgM2) != ModFp(root, cfg), "N-3: the model file under another name gives another model fingerprint");
                var r3 = Controlla(root, archive, snap, now, CfgFp(root, cfgM2), ModFp(root, cfgM2));
                Must(r3 is { Stato: 409 } && r3.Value.Frase.Contains("modello"), "N-3: a repetition on the renamed file is refused naming the model: " + r3?.Frase);
                var ex3 = Throws<System.Reflection.TargetInvocationException>(() => Report(root, cfgM2, archive, primo, primo, snap));
                Must(ex3.InnerException?.GetType().Name == "IstantaneaCambiataException", "N-3: the report on the renamed file refuses instead of printing another note");
                var zM2 = Report(root, cfgM2, archive, primo, primo, Snap(root, cfgM2, archive, U(2026, 12, 6, 11, 45, 55)));
                Must(zM2["confronto_M1.csv"].Contains("file m2.csv") && !z1["confronto_M1.csv"].Contains("file m2.csv"), "N-3: (the name really is in the content of the report, that is why it is in the fingerprint)");
                // the folder of the file does not matter, only the name the report prints
                Must(ModFp(root, Config(root, dir, "100", true, 3600, null, "./modelli/m.csv")) == ModFp(root, cfg), "N-3: the same file written as ./modelli/m.csv: the same fingerprint (the report prints the name only)");
                // N-4: topic, key of the value and minimum interval do not enter a report: changing all three changes neither the fingerprint nor one byte of the report
                var cfgOther = Config(root, dir, "100", true, 3600, t => t.Replace("\"indirizzo\": \"t/c1\"", "\"indirizzo\": \"t/altro\", \"valore\": \"kwh_totali\", \"intervallo_minimo_secondi\": 5"));
                Must(CfgFp(root, cfgOther) == CfgFp(root, cfg), "N-4: topic, value key and minimum interval are not in the configuration fingerprint");
                Must(Controlla(root, archive, snap, now, CfgFp(root, cfgOther), ModFp(root, cfgOther)) is null, "N-4: the repetition on the changed topic is accepted (no false 409)");
                var zO = Report(root, cfgOther, archive, primo, primo, snap);
                foreach (var k in z1.Keys) Must(z1[k] == zO[k], "N-4: " + k + " is the same byte for byte with another topic, value key and minimum interval");
                // N-5: the fingerprint is the hash of the bytes that were READ. The file is rewritten with another content of the SAME size and its date of modification put back: the registry
                // (which looks at date and size) keeps the model it read and says so; hashing the disk now would have named a model that was never used.
                var regType = T(root, "SwissFm.Collector.Modelli.RegistroModelli");
                var models = Prop(cfg, "ElencoModelli")!;
                var registry = Activator.CreateInstance(regType, models, null)!;
                var entry = ((System.Collections.IEnumerable)models).Cast<object>().First();
                string FpOf(object reg) => (string)regType.GetMethod("ImprontaDi")!.Invoke(reg, new[] { entry })!;
                long Changes(object reg) => (long)regType.GetMethod("Cambi")!.Invoke(reg, null)!;
                string Sha(string f) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))).ToLowerInvariant();
                string shaA = Sha(mfile); var mtimeA = File.GetLastWriteTimeUtc(mfile);
                Must(FpOf(registry) == shaA && Changes(registry) == 0, "N-5: the model fingerprint is the SHA-256 of the bytes read");
                ModelFile(mfile, "2.0"); string shaB = Sha(mfile); File.SetLastWriteTimeUtc(mfile, mtimeA);   // same size, same date: the registry does not read it again
                Must(shaB != shaA && new FileInfo(mfile).Length == new FileInfo(Path.Combine(dir, "modelli", "m2.csv")).Length, "(the test file really has another content and the same size)");
                Must(FpOf(registry) == shaA, "N-5: the fingerprint stays the one of the bytes the model was made from (the disk now holds another content: it was not used)");
                File.SetLastWriteTimeUtc(mfile, mtimeA.AddSeconds(30));   // now the registry sees a change and reads the file again
                Must(FpOf(registry) == shaB && Changes(registry) == 1, "N-5: after a new date the registry reads the new content, hashes it, and counts one change");
                ModelFile(mfile, "1.0"); File.SetLastWriteTimeUtc(mfile, mtimeA.AddSeconds(60));
                Must(FpOf(registry) == shaA && Changes(registry) == 2, "N-5: A, then B, then A again: the fingerprint is A again but the registry has counted TWO changes, which is what a report that read B in the middle sees at its end");
                // a file read as «assente» or «illeggibile» is a value of its own
                File.Delete(mfile);
                Must(FpOf(registry) == "assente" && Changes(registry) == 3, "N-5: a missing file is «assente»");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (ciclo 2, N-1) il ripristino sopra un archivio guasto (byte a caso), di 0 byte o senza identità riesce: il file guasto resta accanto, identico byte per byte, come «.guasto-…»; la frase nomina QUALE file (l'archivio, non la copia) ed è corretta; una copia illeggibile si rifiuta e nomina la copia", () =>
        {
            string dir = Temp("c2n1");
            try
            {
                var (archive, _) = Make(root, dir, "src.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string good = Path.Combine(dir, "good.sqlite"); Must(Ok(Backup(root, (string)Prop(archive, "Percorso")!, good, false)), "the copy");
                archive.GetType().GetMethod("Dispose")!.Invoke(archive, null);
                var rnd = new Random(43); byte[] junk = new byte[8192]; rnd.NextBytes(junk);
                var header = Encoding.ASCII.GetBytes("SQLite format 3\0"); Array.Copy(header, junk, header.Length);
                string noIdentity = Path.Combine(dir, "noid.sqlite"); Sql(noIdentity, "CREATE TABLE altro(x TEXT); INSERT INTO altro VALUES('mai aperto dal programma')");
                foreach (var (name, bytes, said) in new (string, byte[], string)[] { ("header + random bytes", junk, "SQLite"), ("0 bytes", Array.Empty<byte>(), "vuoto"), ("a SQLite file without the identity of the archive", File.ReadAllBytes(noIdentity), "non è un archivio del Raccoglitore"), ("plain text", Encoding.UTF8.GetBytes("non sono un archivio\n"), "SQLite") })
                {
                    string target = Path.Combine(dir, "t_" + Math.Abs(name.GetHashCode()), "sensori.sqlite"); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, bytes);
                    var plain = Restore(root, good, target, false);
                    Must(!Ok(plain) && Code(plain) == 1 && File.ReadAllBytes(target).SequenceEqual(bytes), name + ": without --sovrascrivi it is refused and untouched: " + Says(plain));
                    var r = Restore(root, good, target, true);
                    Must(Ok(r), name + ": the restore goes on: " + Says(r));
                    string says = Says(r);
                    var aside = Directory.GetFiles(Path.GetDirectoryName(target)!, "sensori.sqlite.guasto-*");
                    Must(aside.Length == 1 && File.ReadAllBytes(aside[0]).SequenceEqual(bytes), name + ": the damaged file is kept next to it, byte for byte, as .guasto-…");
                    Must(says.Contains("L'archivio che c'era (" + target + ")") && says.Contains("messo da parte COM'È") && says.Contains(aside[0]) && says.Contains(said), name + ": the sentence names the ARCHIVE, says it was set aside as it is, and why: " + says);
                    Must(!says.Contains("La copia") || !says.Contains("non è riuscit"), name + ": no sentence blames the copy");
                    Must(Directory.GetFiles(Path.GetDirectoryName(target)!, "sensori.sqlite.prima-del-ripristino-*").Length == 0, name + ": no «prima-del-ripristino» copy was made of a file that cannot be copied as a verified copy");
                    using var cn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); cn.Open();
                    using var k = cn.CreateCommand(); k.CommandText = "PRAGMA integrity_check"; Must((string)k.ExecuteScalar()! == "ok", name + ": the restored archive is intact");
                    k.CommandText = "SELECT COUNT(*) FROM letture"; Must((long)k.ExecuteScalar()! == 10, name + ": it holds the 10 readings of the copy");
                    k.CommandText = "SELECT archivio_id_prima FROM ripristini"; Must(((string)k.ExecuteScalar()!).StartsWith("sconosciuta"), name + ": the register says the previous identity was unknown");
                    Must(says.Contains("a mano"), name + ": the sentence says who deletes the files left next to it");
                }
                // the sentences are grammatical: «Il ripristino non è riuscito», «La copia non è riuscita» (and the file is named)
                var fe = Copy(root) is Type ct ? ct.GetMethod("FraseErrore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)! : throw new Exception("no type");
                string F(Exception e, string a, string q) => (string)fe.Invoke(null, new object?[] { e, a, q })!;
                Must(F(new UnauthorizedAccessException("x"), "Il ripristino", "Il file").StartsWith("Il ripristino non è riuscito:"), "«Il ripristino non è riuscito»: " + F(new UnauthorizedAccessException("x"), "Il ripristino", "Il file"));
                Must(F(new UnauthorizedAccessException("x"), "La copia", "Il file").StartsWith("La copia non è riuscita:") && F(new UnauthorizedAccessException("x"), "La verifica", "Il file").StartsWith("La verifica non è riuscita:"), "«La copia non è riuscita», «La verifica non è riuscita»");
                Must(!F(new UnauthorizedAccessException("x"), "Il ripristino", "Il file").Contains("riuscita"), "no wrong agreement left");
                // an UNREADABLE COPY (random bytes under a reference that agrees with them in size and SHA-256): refused, and the sentence names the COPY; the archive is untouched, no .guasto- file
                string badCopy = Path.Combine(dir, "copia-illeggibile.sqlite"); File.WriteAllBytes(badCopy, junk);
                string refText = File.ReadAllText(good + ".verifica.json");
                refText = System.Text.RegularExpressions.Regex.Replace(refText, "\"file_sha256\": \"[0-9a-f]+\"", "\"file_sha256\": \"" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(junk)).ToLowerInvariant() + "\"");
                refText = System.Text.RegularExpressions.Regex.Replace(refText, "\"file_byte\": \\d+", "\"file_byte\": " + junk.Length);
                File.WriteAllText(badCopy + ".verifica.json", refText);
                string keepTarget = Path.Combine(dir, "keep", "sensori.sqlite"); Directory.CreateDirectory(Path.GetDirectoryName(keepTarget)!); File.Copy(good, keepTarget); byte[] keepBytes = File.ReadAllBytes(keepTarget);
                var rc = Restore(root, badCopy, keepTarget, true);
                string rcSays = Says(rc);
                Must(!Ok(rc) && Code(rc) == 1 && rcSays.Contains("la copia non passa la verifica") && rcSays.Contains("la copia non è un archivio leggibile") && !rcSays.Contains("L'archivio che c'era"), "an unreadable copy: refused, the sentence names the COPY: " + rcSays);
                Must(File.ReadAllBytes(keepTarget).SequenceEqual(keepBytes) && Directory.GetFiles(Path.GetDirectoryName(keepTarget)!, "*.guasto-*").Length == 0, "an unreadable copy: the archive is untouched and nothing was set aside");
                NoLeftovers(dir, "after the restores over damaged archives");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (ciclo 2, N-6) blocco e controlli «stesso file» sul percorso VERO: un collegamento al file o alla cartella dà lo stesso blocco; il ripristino attraverso un collegamento al file è rifiutato con una frase (il file vero non cambia); attraverso una cartella-collegamento sostituisce il file vero; con il .lock cancellato un archivio aperto da un altro processo è comunque riconosciuto", () =>
        {
            string dir = Temp("c2n6");
            try
            {
                string realDir = Path.Combine(dir, "vero"); Directory.CreateDirectory(realDir);
                var (archive, _) = Make(root, realDir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string live = (string)Prop(archive, "Percorso")!;
                string fileLink = Path.Combine(dir, "link-al-file.sqlite"), dirLink = Path.Combine(dir, "link-cartella"), chain = Path.Combine(dir, "catena.sqlite");
                try { File.CreateSymbolicLink(fileLink, live); Directory.CreateSymbolicLink(dirLink, realDir); File.CreateSymbolicLink(chain, fileLink); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { Console.WriteLine("       NOT RUN: no symbolic links here (" + e.Message + ")"); return; }
                var real = Copy(root) is Type t ? t.GetMethod("Reale", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)! : throw new Exception("no type");
                string Real(string p) => (string)real.Invoke(null, new object?[] { p })!;
                Must(Real(fileLink) == Real(live) && Real(chain) == Real(live) && Real(Path.Combine(dirLink, "sensori.sqlite")) == Real(live), "a link to the file, a chain of links and a link to the folder all give the same real path");
                // one lock for all the names of the archive
                var take = T(root, "SwissFm.Collector.ArchivioDati.BloccoArchivio").GetMethod("Prendi")!;
                var held = take.Invoke(null, new object?[] { fileLink });
                Must(held is not null, "the lock is taken through the link to the file");
                Must(take.Invoke(null, new object?[] { live }) is null && take.Invoke(null, new object?[] { Path.Combine(dirLink, "sensori.sqlite") }) is null && take.Invoke(null, new object?[] { chain }) is null, "the real path, the folder link and the chain find it taken (one lock, not one per name)");
                ((IDisposable)held!).Dispose();
                // the lock file is deleted while another process still has the archive open: asked of SQLite, it is open (the program keeps its connection)
                var open = T(root, "SwissFm.Collector.ArchivioDati.BloccoArchivio").GetMethod("ArchivioAperto")!;
                Must((bool)open.Invoke(null, new object?[] { live })! && (bool)open.Invoke(null, new object?[] { fileLink })!, "the archive open in WAL by another connection is recognised, by its real name or through a link, whatever the lock file says");
                string copy = Path.Combine(dir, "c.sqlite"); Must(Ok(Backup(root, live, copy, false)), "copy (an open archive is copied)");
                // restore through a link to the FILE: refused, nothing changes, the link is still a link
                archive.GetType().GetMethod("Dispose")!.Invoke(archive, null);
                Must(!(bool)open.Invoke(null, new object?[] { live })!, "the archive that nobody has open is not «open»");
                byte[] before = File.ReadAllBytes(live);
                var viaLink = Restore(root, copy, fileLink, true);
                Must(!Ok(viaLink) && Code(viaLink) == 1 && Says(viaLink).Contains("collegamento") && Says(viaLink).Contains("Non è stato toccato nulla"), "restore through a link to the file: refused with a sentence: " + Says(viaLink));
                Must(File.ReadAllBytes(live).SequenceEqual(before) && new FileInfo(fileLink).LinkTarget is not null, "the real archive is as it was and the link is still a link");
                var viaChain = Restore(root, copy, chain, true); Must(!Ok(viaChain) && Says(viaChain).Contains("collegamento"), "restore through a chain of links: refused too: " + Says(viaChain));
                // a link to the FOLDER is fine: the real file is replaced
                var viaDir = Restore(root, copy, Path.Combine(dirLink, "sensori.sqlite"), true);
                Must(Ok(viaDir), "restore through a link to the folder: done: " + Says(viaDir));
                Must(!File.ReadAllBytes(live).SequenceEqual(before) && Directory.GetFiles(realDir, "sensori.sqlite.prima-del-ripristino-*").Count(f => !f.EndsWith(".verifica.json")) == 1 && new FileInfo(Path.Combine(dirLink, "sensori.sqlite")).LinkTarget is null, "the real file was replaced (and a copy of the old one kept next to it)");
                // the copy as a link to the archive, and the archive as a link to the configuration: the same real file is refused
                Must(!Ok(Restore(root, fileLink, live, true)), "a link to the archive given as the copy: refused (same file)");
                Must(!Ok(Backup(root, copy, chain, true)), "a link to the archive given as the destination of a backup: refused");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (ciclo 2, N-7) i file «.ripristino-…» di un ripristino interrotto si tolgono al ripristino successivo (solo il nome esatto, accanto all'archivio); dopo ogni ripristino la frase dice quante copie «prima-del-ripristino» ci sono e quanto spazio occupano e che le cancella chi gestisce il computer", () =>
        {
            string dir = Temp("c2n7");
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 1, 9));
                string live = (string)Prop(archive, "Percorso")!, copy = Path.Combine(dir, "c.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "copy");
                archive.GetType().GetMethod("Dispose")!.Invoke(archive, null);
                string hex = new string('a', 32), hex2 = new string('0', 31) + "f";
                var gone = new[] { live + ".ripristino-" + hex, live + ".ripristino-" + hex + "-journal", live + ".ripristino-" + hex2 };
                var stay = new List<string> { live + ".ripristino-xyz", live + ".ripristino-" + hex + ".bak", Path.Combine(dir, "altro.sqlite.ripristino-" + hex), live + ".parziale-" + hex, live + ".ripristino-" + new string('a', 31), live + ".ripristino-" + hex + "0" };
                // R0 REV8 · The upper-case name is a different file only where names are case-sensitive; elsewhere (Windows) it IS the first leftover.
                if (CaseSensitiveNames(dir)) stay.Add(live + ".ripristino-" + hex.ToUpperInvariant());
                foreach (string f in gone.Concat(stay)) File.WriteAllText(f, "residuo");
                var r1 = Restore(root, copy, live, true);
                Must(Ok(r1), "restore: " + Says(r1));
                Must(gone.All(f => !File.Exists(f)), "the leftovers with the exact name are gone");
                Must(stay.All(File.Exists), "every other file stays: " + string.Join(",", stay.Where(f => !File.Exists(f)).Select(Path.GetFileName)));
                Must(Says(r1).Contains("Tolti 2 file provvisori"), "the sentence says how many temporary archives were removed (the -journal is not counted): " + Says(r1));
                Must(Says(r1).Contains("«.prima-del-ripristino-…»): 1,") && Says(r1).Contains("a mano"), "after the first restore: 1 copy kept, and who deletes it: " + Says(r1));
                var r2 = Restore(root, copy, live, true); var r3 = Restore(root, copy, live, true);
                Must(Ok(r2) && Ok(r3), "two more restores");
                var kept = Directory.GetFiles(dir, "sensori.sqlite.prima-del-ripristino-*").Where(f => !f.EndsWith(".verifica.json")).ToArray();
                long bytes = Directory.GetFiles(dir, "sensori.sqlite.prima-del-ripristino-*").Sum(f => new FileInfo(f).Length);
                Must(kept.Length == 3, "three copies on the disk");
                Must(Says(r3).Contains("«.prima-del-ripristino-…»): 3, ") && Says(r3).Contains("(" + bytes.ToString(Inv) + " byte)"), "after the third restore the sentence says 3 copies and exactly their bytes (" + bytes + "): " + Says(r3));
                Must(!Says(r3).Contains("Tolti"), "nothing to remove the second time: no sentence about leftovers");
                // nothing is ever deleted by the program: the three copies and their references are all there
                Must(Directory.GetFiles(dir, "sensori.sqlite.prima-del-ripristino-*.verifica.json").Length == 3, "no copy was deleted by the program");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        check("CONTRACT v0.4.43 (ST-7) il campo R dell'impronta logica: testo decimale posizionale, il più corto che rilegge lo stesso numero, senza esponente, con punto e almeno una cifra per parte (esempi calcolati a mano)", () =>
        {
            var f = Copy(root) is Type t ? t.GetMethod("TestoReale")! : throw new Exception("no type");
            string R(double d) => (string)f.Invoke(null, new object?[] { d })!;
            // by hand from the rule: shortest digits, positional, a point, one digit on each side, minus for negatives and minus zero
            foreach (var (d, want) in new (double, string)[] { (1e-05, "0.00001"), (1e22, "10000000000000000000000.0"), (0.1, "0.1"), (5, "5.0"), (0, "0.0"), (-0.0, "-0.0"), (-2.5, "-2.5"), (123456789.125, "123456789.125"), (100, "100.0"),
                (1.5e-7, "0.00000015"), (0.30000000000000004, "0.30000000000000004"), (5e-324, "0." + new string('0', 323) + "5"), (1234.5, "1234.5"), (12345678901234567890.0, "12345678901234567000.0") })
                Must(R(d) == want, d.ToString("R", Inv) + " -> " + R(d) + ", by hand " + want);
            Must(double.Parse(R(1.7976931348623157e308), Inv) == 1.7976931348623157e308 && R(1.7976931348623157e308).StartsWith("17976931348623157") && R(1.7976931348623157e308).EndsWith(".0") && R(1.7976931348623157e308).Length == 311, "the largest number: 309 digits, a point and a zero");
        });
    }
}
