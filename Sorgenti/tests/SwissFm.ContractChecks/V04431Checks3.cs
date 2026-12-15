#pragma warning disable CA1416   // DB-020 is a Linux check (the unix file modes); it returns at once on Windows
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using static DiagnosticsChecks;
using static V0443Checks1;
using static V0443Checks2;

/// <summary>
/// v0.4.43.1, phase E (design 26.4) · SQLITE, BACKUP AND RESTORE, DB-001 … DB-020 of the specification, in the process (real files in temporary folders, no clock, no network). The checks that need a SECOND
/// PROCESS (DB-003, DB-004, DB-005, DB-006), another user (DB-008) or another file system (DB-009 disk full on tmpfs, DB-019 NTFS) are in tools/test_sqlite_v04431.py; where a machine cannot run them the script
/// prints «NOT_RUN» with the reason. Fault injection: Copia.PuntoDiGuasto (a seam that throws at a named point of the restore or of the backup; null in the program).
/// A «signature» of an archive = counts and hash of its rows, its schema and its identity: the restore must give back EXACTLY this if it stops anywhere.
/// </summary>
static class V04431Checks3
{
    private static readonly string[] Points = { "preimmagine", "dopo-verifica", "dopo-temporaneo", "dopo-copia-vecchio", "dopo-sospensione", "dopo-spostamento", "dopo-verifica-finale" };

    internal static string Sig(string path)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        var sb = new StringBuilder();
        using (var k = c.CreateCommand())
        {
            k.CommandText = "SELECT type||'|'||name||'|'||COALESCE(sql,'') FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type,name";
            using var r = k.ExecuteReader(); while (r.Read()) sb.Append(r.GetString(0)).Append('\n');
        }
        foreach (string table in new[] { "letture", "archivio_meta", "scarti", "ripristini" })
        {
            using var k = c.CreateCommand();
            k.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='" + table + "'";
            if (k.ExecuteScalar() is null) { sb.Append(table).Append(":absent\n"); continue; }
            k.CommandText = "SELECT * FROM " + table + " ORDER BY 1";
            using var r = k.ExecuteReader();
            int n = 0;
            while (r.Read()) { for (int i = 0; i < r.FieldCount; i++) sb.Append(r.IsDBNull(i) ? "~" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)).Append('|'); sb.Append('\n'); n++; }
            sb.Append(table).Append(':').Append(n).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }
    internal static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    internal static long Count(string path, string table = "letture")
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open(); using var k = c.CreateCommand(); k.CommandText = "SELECT COUNT(*) FROM " + table; return (long)k.ExecuteScalar()!;
    }
    /// <summary>A live archive of «n» hourly readings from 2026-12-01 00:00Z, closed (no connection, no -wal).</summary>
    internal static string Live(string root, string dir, string name = "sensori.sqlite", int hours = 200)
    {
        var (archive, _) = Make(root, dir, name, U(2026, 12, 1), U(2026, 12, 1).AddHours(hours - 1));
        string path = (string)Prop(archive, "Percorso")!;
        ((IDisposable)archive).Dispose();
        SqliteConnection.ClearAllPools();
        return path;
    }
    internal static void Corrupt(string path, int page = 2)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        f.Position = 4096L * page; var junk = new byte[4096]; new Random(page).NextBytes(junk); f.Write(junk, 0, junk.Length);
    }
    /// <summary>Rewrites «file_sha256» and «file_byte» of the reference of a copy so that they describe the file as it is NOW: an attacker, or a tool, that changed the copy AND the reference; only the logical checks remain.</summary>
    internal static void RewriteReference(string copy)
    {
        string refPath = copy + ".verifica.json"; string text = File.ReadAllText(refPath);
        text = Regex.Replace(text, "\"file_sha256\": \"[0-9a-f]{64}\"", "\"file_sha256\": \"" + Sha(copy) + "\"");
        text = Regex.Replace(text, "\"file_byte\": \\d+", "\"file_byte\": " + new FileInfo(copy).Length);
        File.WriteAllText(refPath, text);
    }
    /// <summary>The names in a folder, without the ones given.</summary>
    internal static List<string> Others(string dir, params string[] known) => Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Where(n => !known.Contains(n!)).Select(n => n!).OrderBy(n => n).ToList();
    private static void Point(string root, string? name)
    {
        var prop = ((Type)Copy(root)).GetProperty("PuntoDiGuasto", BindingFlags.NonPublic | BindingFlags.Static)!;
        prop.SetValue(null, name is null ? null : (Action<string>)(p => { if (p == name) throw new IOException("guasto provocato in «" + p + "»"); }));
    }
    private static void NoPoint(string root) => Point(root, null);

    public static void Run(Action<string, Action> check, string root)
    {
        // ---------------------------------------------------------------- DB-001
        check("CONTRACT v0.4.43.1 DB-001 PRAGMA integrity_check a ogni passo: copia di sicurezza di un archivio con pagine rovinate rifiutata (nessun file, nessun residuo); verifica di una copia rovinata con il riferimento riscritto per dire sha e dimensione nuovi (resta solo l'integrità) rifiutata con «danneggiata»; il ripristino di quella copia rifiutato e l'archivio vivo com'era; le copie sane lo dicono", () =>
        {
            string dir = Temp("db001");
            try
            {
                string live = Live(root, dir);
                string copy = Path.Combine(dir, "copia.sqlite");
                var ok = Backup(root, live, copy, false);
                Must(Ok(ok) && Says(ok).Contains("Righe copiate"), "healthy backup: " + Says(ok));
                string v = Says(Verify(root, copy));
                Must(Ok(Verify(root, copy)) && v.Contains("integrità"), "healthy verify says integrity: " + v);
                // a damaged copy, the reference rewritten: only SQLite's own check can still find it
                string bad = Path.Combine(dir, "rovinata.sqlite"); File.Copy(copy, bad); File.Copy(copy + ".verifica.json", bad + ".verifica.json");
                Corrupt(bad); RewriteReference(bad);
                var r = Verify(root, bad);
                Must(!Ok(r) && (Says(r).Contains("danneggiata") || Says(r).Contains("non è un archivio") || Says(r).Contains("non si può")), "damaged copy refused: " + Says(r));
                string sigLive = Sig(live), shaLive = Sha(live);
                var rr = Restore(root, bad, live, true);
                Must(!Ok(rr) && Sha(live) == shaLive && Sig(live) == sigLive, "restore of the damaged copy refused, live archive untouched: " + Says(rr));
                // the live archive is damaged: no backup is kept
                string dmg = Path.Combine(dir, "vivo-rovinato.sqlite"); File.Copy(live, dmg); Corrupt(dmg);
                string target = Path.Combine(dir, "dalrovinato.sqlite");
                var b = Backup(root, dmg, target, false);
                Must(!Ok(b) && !File.Exists(target) && !File.Exists(target + ".verifica.json") && !Others(dir).Any(n => n.Contains(".parziale-")), "backup of a damaged archive refused, nothing left: " + Says(b));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-002
        check("CONTRACT v0.4.43.1 DB-002 PRAGMA foreign_key_check: un archivio con una tabella in più che punta a una riga che non c'è (chiave esterna violata, integrity_check dice «ok») non si copia: la frase nomina la tabella; l'archivio senza violazioni sì", () =>
        {
            string dir = Temp("db002");
            try
            {
                string live = Live(root, dir);
                string target = Path.Combine(dir, "copia.sqlite");
                Must(Ok(Backup(root, live, target, false)), "no violation: copied");
                Sql(live, "PRAGMA foreign_keys=OFF; CREATE TABLE figli(id INTEGER PRIMARY KEY, madre INTEGER REFERENCES letture(id)); INSERT INTO figli VALUES(1, 999999);");
                string t2 = Path.Combine(dir, "copia2.sqlite");
                var r = Backup(root, live, t2, false);
                Must(!Ok(r) && Says(r).Contains("chiave esterna violata nella tabella «figli»") && !File.Exists(t2), "violation refused and named: " + Says(r));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // DB-003 … DB-006 are real processes: tools/test_sqlite_v04431.py. The in-process part of DB-005/006 (the probe that asks SQLite) is here:
        check("CONTRACT v0.4.43.1 DB-006 accesso concorrente di un processo esterno, in-process: un lettore con la transazione aperta su un archivio in modo DELETE ora si vede (BEGIN EXCLUSIVE non riesce: ripristino rifiutato con uscita 4, archivio com'era); un lettore con la connessione aperta ma ferma non si vede (limite dichiarato, il ripristino riesce); in modo WAL un lettore con la transazione aperta si vede (il passaggio a DELETE non riesce)", () =>
        {
            string dir = Temp("db006");
            try
            {
                string live = Live(root, dir); string copy = Path.Combine(dir, "copia.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "copy");
                // (a) DELETE mode, a reader inside a transaction
                Sql(live, "PRAGMA journal_mode=DELETE");
                string sig = Sig(live), sha = Sha(live);
                using (var reader = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    reader.Open(); using var tx = reader.BeginTransaction();
                    using (var k = reader.CreateCommand()) { k.Transaction = tx; k.CommandText = "SELECT COUNT(*) FROM letture"; k.ExecuteScalar(); }
                    var r = Restore(root, copy, live, true);
                    Must(!Ok(r) && Code(r) == 4 && Sha(live) == sha, "reader with a transaction (DELETE mode): refused with 4, untouched: " + Says(r));
                    Must(!Others(dir).Any(n => n.Contains(".ripristino-") || n.Contains(".preimmagine-") || n.Contains(".sospeso-") || n.Contains(".guasto-") || n.Contains("prima-del-ripristino")), "nothing left behind: " + string.Join(",", Others(dir)));
                }
                // (b) the limit: an idle open connection of a DELETE-mode archive is not seen
                using (var idle = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    idle.Open();
                    var r = Restore(root, copy, live, true);
                    // R0 REV8 · Windows refuses to replace a file that somebody has open: there the restore asks the system first and refuses at once (exit 4, nothing touched, nothing left).
                    if (OperatingSystem.IsWindows())
                    {
                        Must(!Ok(r) && Code(r) == 4 && Says(r).Contains("ha ancora aperto l'archivio") && Sha(live) == sha, "Windows: an idle connection is seen: refused with 4, untouched: " + Says(r));
                        Must(!Others(dir).Any(n => n.Contains(".ripristino-") || n.Contains(".preimmagine-") || n.Contains(".sospeso-") || n.Contains(".guasto-") || n.Contains("prima-del-ripristino")), "Windows: nothing left behind: " + string.Join(",", Others(dir)));
                    }
                    else Must(Ok(r), "LIMIT (expected-current, design 26.4.3): an idle connection in DELETE mode holds no lock and is not seen; the restore goes on: " + Says(r));
                }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-007
        check("CONTRACT v0.4.43.1 DB-007 database occupato: un'altra connessione con il blocco esclusivo (modo DELETE) → la copia attende al più il tempo previsto (5 s), poi è rifiutata con una frase e non lascia nulla; con un scrittore in WAL con una transazione non conclusa la copia riesce e NON contiene la riga non confermata", () =>
        {
            string dir = Temp("db007");
            try
            {
                string live = Live(root, dir);
                Sql(live, "PRAGMA journal_mode=DELETE");
                string target = Path.Combine(dir, "copia.sqlite");
                var t0 = DateTime.UtcNow;
                using (var holder = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
                {
                    holder.Open(); using var k = holder.CreateCommand(); k.CommandText = "BEGIN EXCLUSIVE"; k.ExecuteNonQuery();
                    var r = Backup(root, live, target, false);
                    double secs = (DateTime.UtcNow - t0).TotalSeconds;
                    Must(!Ok(r) && !File.Exists(target) && secs < 20 && !Others(dir).Any(n => n.Contains(".parziale-")), $"busy: refused in {secs:0.0}s, nothing left: " + Says(r));
                    k.CommandText = "ROLLBACK"; k.ExecuteNonQuery();
                }
                Sql(live, "PRAGMA journal_mode=WAL");
                using (var w = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
                {
                    w.Open(); using var k = w.CreateCommand(); k.CommandText = "BEGIN IMMEDIATE"; k.ExecuteNonQuery();
                    k.CommandText = "INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('C1','t/c1','','2030-01-01T00:00:00Z',1,'VALID','2030-01-01T00:00:00Z','','SENSORE')"; k.ExecuteNonQuery();
                    long before = Count(live);
                    var r = Backup(root, live, target, false);
                    Must(Ok(r) && Count(target) == before, $"WAL with an open write transaction: copied, {Count(target)} rows (the unconfirmed one is not in it)");
                    k.CommandText = "ROLLBACK"; k.ExecuteNonQuery();
                }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-010
        check("CONTRACT v0.4.43.1 DB-010 backup con WAL attivo: l'archivio è aperto dal programma (modo WAL, file -wal con dati non ancora riportati nel file), la copia ha tutte le righe confermate, è un file solo (niente -wal), supera la verifica, e una riga scritta fra la lettura e la copia NON c'è", () =>
        {
            string dir = Temp("db010");
            try
            {
                var (archive, _) = Make(root, dir, "sensori.sqlite", U(2026, 12, 1), U(2026, 12, 8));
                string live = (string)Prop(archive, "Percorso")!;
                Must(File.Exists(live + "-wal") && new FileInfo(live + "-wal").Length > 0, "the writer is open and the -wal holds data");
                long rows = Count(live);
                string copy = Path.Combine(dir, "copia.sqlite");
                var r = Do(root, "CopiaDiSicurezza", live, copy, false, "0.4.43.1", null, (Action)(() => Add(archive, "C1", U(2027, 1, 1), U(2027, 1, 1), 3600, 1000)), null, null);
                Must(Ok(r) && Count(copy) == rows && Count(live) == rows + 1, $"copy has {Count(copy)} rows, live {Count(live)}: the row written during the copy is not in it");
                Must(!File.Exists(copy + "-wal") && !File.Exists(copy + "-shm") && !File.Exists(copy + "-journal") && Ok(Verify(root, copy)), "a single file that verifies");
                ((IDisposable)archive).Dispose();
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-011
        check("CONTRACT v0.4.43.1 DB-011 copia incompleta: copia tagliata a metà, a 100 byte, a 0 byte, senza file di riferimento, con il riferimento tagliato: la verifica la rifiuta ogni volta con una frase; il ripristino la rifiuta e l'archivio vivo resta identico", () =>
        {
            string dir = Temp("db011");
            try
            {
                string live = Live(root, dir); string good = Path.Combine(dir, "buona.sqlite");
                Must(Ok(Backup(root, live, good, false)), "good copy");
                string sig = Sig(live), sha = Sha(live);
                byte[] all = File.ReadAllBytes(good);
                foreach (var (name, len) in new[] { ("meta", all.Length / 2), ("cento", 100), ("zero", 0) })
                {
                    string c = Path.Combine(dir, name + ".sqlite");
                    File.WriteAllBytes(c, all.Take(len).ToArray()); File.Copy(good + ".verifica.json", c + ".verifica.json");
                    var v = Verify(root, c); var rr = Restore(root, c, live, true);
                    Must(!Ok(v) && !Ok(rr) && Sha(live) == sha, $"cut to {len}: verify and restore refuse: " + Says(v));
                }
                string noref = Path.Combine(dir, "senzariferimento.sqlite"); File.Copy(good, noref);
                Must(!Ok(Verify(root, noref)) && Says(Verify(root, noref)).Contains("Manca il file di riferimento") && !Ok(Restore(root, noref, live, true)), "no reference");
                string cutref = Path.Combine(dir, "riftagliato.sqlite"); File.Copy(good, cutref); File.WriteAllText(cutref + ".verifica.json", File.ReadAllText(good + ".verifica.json").Substring(0, 120));
                Must(!Ok(Verify(root, cutref)) && !Ok(Restore(root, cutref, live, true)), "cut reference");
                Must(Sig(live) == sig && Sha(live) == sha && !Others(dir).Any(n => n.Contains(".ripristino-") || n.Contains(".preimmagine-") || n.Contains(".guasto-")), "the live archive is as it was and nothing was left");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-012
        check("CONTRACT v0.4.43.1 DB-012 copia corrotta: un byte cambiato in una pagina → la verifica dice che non è più quella scritta (sha); con il riferimento riscritto → «danneggiata» (integrità); con un valore cambiato ma pagine sane e riferimento riscritto (le righe non sono quelle registrate) → conteggi o impronta diversi; il ripristino rifiuta tutte e tre, l'archivio vivo resta com'era", () =>
        {
            string dir = Temp("db012");
            try
            {
                string live = Live(root, dir); string good = Path.Combine(dir, "buona.sqlite");
                Must(Ok(Backup(root, live, good, false)), "good copy");
                string sig = Sig(live), sha = Sha(live);
                string a = Path.Combine(dir, "a.sqlite"); File.Copy(good, a); File.Copy(good + ".verifica.json", a + ".verifica.json");
                var bytes = File.ReadAllBytes(a); bytes[bytes.Length - 10] ^= 0xFF; File.WriteAllBytes(a, bytes);
                var ra = Verify(root, a);
                Must(!Ok(ra) && Says(ra).Contains("non è più quella che è stata scritta"), "a: " + Says(ra));
                string b = Path.Combine(dir, "b.sqlite"); File.Copy(good, b); File.Copy(good + ".verifica.json", b + ".verifica.json"); Corrupt(b); RewriteReference(b);
                Must(!Ok(Verify(root, b)), "b: " + Says(Verify(root, b)));
                string c = Path.Combine(dir, "c.sqlite"); File.Copy(good, c); File.Copy(good + ".verifica.json", c + ".verifica.json");
                Sql(c, "DROP TRIGGER IF EXISTS letture_no_update"); Sql(c, "UPDATE letture SET valore_milli=valore_milli+1 WHERE id=5"); SqliteConnection.ClearAllPools(); RewriteReference(c);
                var rc = Verify(root, c);
                Must(!Ok(rc) && Says(rc).Contains("non sono quelle registrate"), "c (logical): " + Says(rc));
                foreach (string bad in new[] { a, b, c }) Must(!Ok(Restore(root, bad, live, true)) && Sha(live) == sha && Sig(live) == sig, "restore refuses " + Path.GetFileName(bad));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-013
        check("CONTRACT v0.4.43.1 DB-013 ripristino interrotto: un guasto provocato in ognuno dei 7 punti (preimmagine, dopo-verifica, dopo-temporaneo, dopo-copia-vecchio, dopo-sospensione, dopo-spostamento, dopo-verifica-finale), su un archivio sano e su uno guasto con il file -wal accanto: il ripristino fallisce (dal quarto punto in poi con la frase «rimesso com'era (controllato…)», i primi tre sono prima del primo tocco dell'archivio), l'archivio ha la stessa firma (righe, schema, identità) o gli stessi byte, il -wal e il -shm sono tornati, e non resta nessun file di questo ripristino; senza guasto il ripristino riesce", () =>
        {
            foreach (string name in Points)
            {
                string dir = Temp("db013h");
                try
                {
                    string live = Live(root, dir, hours: 120); string copy = Path.Combine(dir, "copia.sqlite");
                    Must(Ok(Backup(root, live, copy, false)), "copy");
                    Sql(live, "PRAGMA journal_mode=DELETE"); SqliteConnection.ClearAllPools();
                    Add2(root, live, 50);   // the live archive moves on: 50 more readings than the copy
                    string sig = Sig(live), sha = Sha(live);
                    Point(root, name);
                    object? r;
                    try { r = Restore(root, copy, live, true); } finally { NoPoint(root); }
                    bool early = Array.IndexOf(Points, name) < 3;   // before the first touch of the archive's files nothing has to be put back: the stop is an error sentence and the state is checked below
                    Must(!Ok(r) && (early || Says(r).Contains("rimesso com'era (controllato")), $"healthy, stop at «{name}»: " + Says(r));
                    Must(Sig(live) == sig, $"healthy, stop at «{name}»: same signature");
                    var left = Others(dir, "sensori.sqlite", "sensori.sqlite.lock", "copia.sqlite", "copia.sqlite.verifica.json");
                    Must(left.Count == 0, $"healthy, stop at «{name}»: nothing left: " + string.Join(",", left));
                    if (name == Points[0])
                    {
                        var ok = Restore(root, copy, live, true);
                        Must(Ok(ok) && Count(live) == Count(copy) && Says(ok).Contains("schema uguale") && Says(ok).Contains("integrità e delle chiavi esterne"), "no fault: the restore works: " + Says(ok));
                    }
                }
                finally { NoPoint(root); try { Directory.Delete(dir, true); } catch { } }
            }
            foreach (string name in Points)
            {
                string dir = Temp("db013d");
                try
                {
                    string live = Live(root, dir, hours: 120); string copy = Path.Combine(dir, "copia.sqlite");
                    Must(Ok(Backup(root, live, copy, false)), "copy");
                    // a damaged archive with a -wal and a -shm next to it (their content is whatever it is: they must come back byte for byte)
                    Corrupt(live); File.WriteAllBytes(live + "-wal", Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray()); File.WriteAllBytes(live + "-shm", Enumerable.Range(0, 2000).Select(i => (byte)(i * 3)).ToArray());
                    string sha = Sha(live), shaW = Sha(live + "-wal"), shaS = Sha(live + "-shm");
                    Point(root, name);
                    object? r;
                    try { r = Restore(root, copy, live, true); } finally { NoPoint(root); }
                    bool early = Array.IndexOf(Points, name) < 3;
                    Must(!Ok(r) && (early || Says(r).Contains("rimesso com'era (controllato: stessi byte)")), $"damaged, stop at «{name}»: " + Says(r));
                    Must(Sha(live) == sha && Sha(live + "-wal") == shaW && Sha(live + "-shm") == shaS, $"damaged, stop at «{name}»: main, -wal and -shm are the same bytes");
                    var left = Others(dir, "sensori.sqlite", "sensori.sqlite.lock", "sensori.sqlite-wal", "sensori.sqlite-shm", "copia.sqlite", "copia.sqlite.verifica.json");
                    Must(left.Count == 0, $"damaged, stop at «{name}»: nothing left: " + string.Join(",", left));
                }
                finally { NoPoint(root); try { Directory.Delete(dir, true); } catch { } }
            }
            // the backup: a fault after the copy or before the name leaves the destination as it was (a copy that is already there stays verifiable) and no temporary file
            string d2 = Temp("db013b");
            try
            {
                string live = Live(root, d2); string target = Path.Combine(d2, "copia.sqlite");
                Must(Ok(Backup(root, live, target, false)), "first copy");
                string shaCopy = Sha(target), shaRef = Sha(target + ".verifica.json");
                foreach (string name in new[] { "copia-dopo-backup", "copia-prima-del-nome" })
                {
                    Point(root, name);
                    object? r; try { r = Backup(root, live, target, true); } finally { NoPoint(root); }
                    Must(!Ok(r) && Sha(target) == shaCopy && Sha(target + ".verifica.json") == shaRef && Ok(Verify(root, target)) && Others(d2, "sensori.sqlite", "sensori.sqlite.lock", "sensori.sqlite-wal", "sensori.sqlite-shm", "copia.sqlite", "copia.sqlite.verifica.json").Count == 0, $"backup fault at «{name}»: " + Says(r) + " | same copy " + (Sha(target) == shaCopy) + " same ref " + (Sha(target + ".verifica.json") == shaRef) + " verify " + Says(Verify(root, target)) + " left " + string.Join(",", Others(d2, "sensori.sqlite", "sensori.sqlite.lock", "sensori.sqlite-wal", "sensori.sqlite-shm", "copia.sqlite", "copia.sqlite.verifica.json")));
                }
            }
            finally { NoPoint(root); try { Directory.Delete(d2, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-014
        check("CONTRACT v0.4.43.1 DB-014 ripristino di una versione precedente: copie A (100 righe) e B (150 righe); ripristino di A sopra l'archivio di 200: righe di A, identità nuova, la versione di 200 righe si tiene in «prima-del-ripristino» e si verifica; poi il ripristino di B: righe di B, il registro dei ripristini ha due voci in ordine e conserva la prima; ogni ripristino cambia l'identità", () =>
        {
            string dir = Temp("db014");
            try
            {
                string live = Live(root, dir, hours: 100); string a = Path.Combine(dir, "A.sqlite"), b = Path.Combine(dir, "B.sqlite");
                Must(Ok(Backup(root, live, a, false)), "A");
                Add2(root, live, 50); Must(Ok(Backup(root, live, b, false)), "B");
                Add2(root, live, 50);
                Must(Count(live) == 200, "200 rows now");
                string id0 = Meta(live), kept200;
                var r1 = Restore(root, a, live, true);
                Must(Ok(r1) && Count(live) == 100 && Meta(live) != id0, "A restored: " + Says(r1));
                var made = Directory.GetFiles(dir, "sensori.sqlite.prima-del-ripristino-*").Where(f => !f.EndsWith(".verifica.json")).ToList();
                Must(made.Count == 1 && Count(made[0]) == 200 && Ok(Verify(root, made[0])), "the version of 200 rows is kept and verifies");
                kept200 = made[0];
                string id1 = Meta(live);
                var r2 = Restore(root, b, live, true);
                Must(Ok(r2) && Count(live) == 150 && Meta(live) != id1 && Meta(live) != id0, "B restored: " + Says(r2));
                Must(Count(live, "ripristini") == 2, "two entries in the register of restores: " + Count(live, "ripristini"));
                using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); c.Open();
                using var k = c.CreateCommand(); k.CommandText = "SELECT archivio_id_prima,archivio_id_dopo FROM ripristini ORDER BY id"; using var rd = k.ExecuteReader();
                Must(rd.Read() && rd.GetString(0) == id0 && rd.GetString(1) == id1 && rd.Read() && rd.GetString(0) == id1 && rd.GetString(1) == Meta(live), "the register links the identities in order");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-015
        check("CONTRACT v0.4.43.1 DB-015 conservazione delle configurazioni: sensori.json (e il file del modello) hanno gli stessi byte prima e dopo copia, verifica e ripristino; come destinazione della copia o come archivio da ripristinare il file di configurazione è rifiutato e resta com'è", () =>
        {
            string dir = Temp("db015");
            try
            {
                string live = Live(root, dir); string cfg = Path.Combine(dir, "sensori.json"); File.WriteAllText(cfg, "{ \"sensori\": [] }\n");
                string model = Path.Combine(dir, "modello.csv"); File.WriteAllText(model, "a;b\n1;2\n");
                string h = Sha(cfg), hm = Sha(model);
                string copy = Path.Combine(dir, "copia.sqlite");
                Must(Ok(Backup(root, live, copy, false, cfg)) && Ok(Verify(root, copy, cfg, live)) && Ok(Restore(root, copy, live, true, cfg)) && Sha(cfg) == h && Sha(model) == hm, "the configuration is untouched by the three operations");
                var toCfg = Backup(root, live, cfg, true, cfg);
                Must(!Ok(toCfg) && Sha(cfg) == h, "backup onto the configuration file refused: " + Says(toCfg));
                var overCfg = Restore(root, copy, cfg, true, cfg);
                Must(!Ok(overCfg) && Sha(cfg) == h, "restore over the configuration file refused: " + Says(overCfg));
                var cfgAsCopy = Restore(root, cfg, live, true, cfg);
                Must(!Ok(cfgAsCopy) && Sha(cfg) == h, "the configuration file as the copy refused: " + Says(cfgAsCopy));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-016
        check("CONTRACT v0.4.43.1 DB-016 confronto del numero di record: la copia e il ripristino dicono i conteggi per tabella e sono uguali a quelli dell'archivio (200 letture); una copia a cui è stata tolta una riga (riferimento riscritto per sha e dimensione) è rifiutata per i conteggi; il ripristino conta le righe e lo dice", () =>
        {
            string dir = Temp("db016");
            try
            {
                string live = Live(root, dir); string copy = Path.Combine(dir, "copia.sqlite");
                var b = Backup(root, live, copy, false);
                Must(Ok(b) && Says(b).Contains("letture: 200"), "the backup says the counts: " + Says(b));
                string cut = Path.Combine(dir, "meno.sqlite"); File.Copy(copy, cut); File.Copy(copy + ".verifica.json", cut + ".verifica.json");
                Sql(cut, "DROP TRIGGER IF EXISTS letture_no_delete"); Sql(cut, "DELETE FROM letture WHERE id=7"); SqliteConnection.ClearAllPools(); RewriteReference(cut);
                var v = Verify(root, cut);
                Must(!Ok(v) && Says(v).Contains("conteggi o impronta logica diversi"), "a row less: " + Says(v));
                var r = Restore(root, copy, live, true);
                Must(Ok(r) && Says(r).Contains("Righe ripristinate, uguali a quelle della copia: ") && Says(r).Contains("letture: 200") && Count(live) == 200, "the restore counts: " + Says(r));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-017
        check("CONTRACT v0.4.43.1 DB-017 confronto degli hash logici, non dei byte: dopo un VACUUM dell'archivio (pagine in un altro ordine, file di un'altra dimensione) la nuova copia ha un'altra impronta di file ma la STESSA impronta logica della prima; due copie con un solo valore diverso hanno impronte logiche diverse", () =>
        {
            string dir = Temp("db017");
            try
            {
                string live = Live(root, dir); string c1 = Path.Combine(dir, "c1.sqlite"), c2 = Path.Combine(dir, "c2.sqlite"), c3 = Path.Combine(dir, "c3.sqlite");
                Must(Ok(Backup(root, live, c1, false)), "c1");
                Sql(live, "DELETE FROM scarti WHERE 0; VACUUM"); SqliteConnection.ClearAllPools();
                Must(Ok(Backup(root, live, c2, false)), "c2");
                string Field(string refPath, string key) => Regex.Match(File.ReadAllText(refPath), "\"" + key + "\": \"([0-9a-f]+)\"").Groups[1].Value;
                Must(Field(c1 + ".verifica.json", "impronta") == Field(c2 + ".verifica.json", "impronta") && Field(c1 + ".verifica.json", "impronta").Length == 64, "same logical fingerprint after VACUUM");
                Sql(live, "DROP TRIGGER IF EXISTS letture_no_update"); Sql(live, "UPDATE letture SET valore_milli=valore_milli+1 WHERE id=9"); SqliteConnection.ClearAllPools();
                Must(Ok(Backup(root, live, c3, false)), "c3");
                Must(Field(c3 + ".verifica.json", "impronta") != Field(c1 + ".verifica.json", "impronta"), "one value different: another logical fingerprint");
                Must(Ok(Verify(root, c1)) && Ok(Verify(root, c2)) && Ok(Verify(root, c3)), "all verify");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-018
        check("CONTRACT v0.4.43.1 DB-018 percorsi con spazi e caratteri Unicode: cartella «con spazi è ü ñ 日本 d'arte» e archivio «arch ivio è ü.sqlite»: copia, verifica e ripristino riescono; i file di servizio (riferimento, prima-del-ripristino, .lock) hanno il nome dell'archivio; la frase riporta il percorso com'è", () =>
        {
            string dir = Path.Combine(Temp("db018"), "con spazi è ü ñ 日本 d'arte");
            Directory.CreateDirectory(dir);
            try
            {
                string live = Live(root, dir, "arch ivio è ü.sqlite"); string copy = Path.Combine(dir, "copia è ü.sqlite");
                var b = Backup(root, live, copy, false);
                Must(Ok(b) && Says(b).Contains("copia è ü.sqlite") && File.Exists(copy + ".verifica.json"), "backup: " + Says(b));
                Must(Ok(Verify(root, copy, null, live)), "verify");
                Add2(root, live, 5);
                var r = Restore(root, copy, live, true);
                Must(Ok(r) && Count(live) == 200 && Directory.GetFiles(dir, "arch ivio è ü.sqlite.prima-del-ripristino-*").Length >= 1, "restore: " + Says(r));
                using var block = (IDisposable?)T(root, "SwissFm.Collector.ArchivioDati.BloccoArchivio").GetMethod("Prendi")!.Invoke(null, new object[] { live });
                Must(block is not null && File.Exists(live + ".lock"), "the lock file is «<archive name>.lock» in the same folder");
            }
            finally { try { Directory.Delete(Path.GetDirectoryName(dir)!, true); } catch { } }
        });

        // ---------------------------------------------------------------- DB-020
        check("CONTRACT v0.4.43.1 DB-020 comportamento del filesystem Linux: i nomi che differiscono per le maiuscole sono archivi diversi (due .lock, due prese); la copia, il riferimento, la copia «prima-del-ripristino» e il file «.guasto» sono leggibili e scrivibili solo dal proprietario (0600); un archivio sostituito conserva il modo che aveva (0644 resta 0644); un collegamento all'archivio è rifiutato dal ripristino; un file di servizio con un nome simile non è toccato dalla pulizia", () =>
        {
            if (OperatingSystem.IsWindows()) return;
            string dir = Temp("db020");
            try
            {
                string a = Live(root, dir, "Archivio.sqlite", 50), b = Live(root, dir, "archivio.sqlite", 60);
                Must(Count(a) == 50 && Count(b) == 60, "two archives that differ only in case");
                var blockType = T(root, "SwissFm.Collector.ArchivioDati.BloccoArchivio");
                using (var l1 = (IDisposable?)blockType.GetMethod("Prendi")!.Invoke(null, new object[] { a }))
                using (var l2 = (IDisposable?)blockType.GetMethod("Prendi")!.Invoke(null, new object[] { b }))
                    Must(l1 is not null && l2 is not null && File.Exists(a + ".lock") && File.Exists(b + ".lock"), "two locks");
                string copy = Path.Combine(dir, "copia.sqlite");
                Must(Ok(Backup(root, a, copy, false)), "backup");
                Must(File.GetUnixFileMode(copy) == (UnixFileMode.UserRead | UnixFileMode.UserWrite) && File.GetUnixFileMode(copy + ".verifica.json") == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "the copy and its reference are 0600: " + File.GetUnixFileMode(copy) + " " + File.GetUnixFileMode(copy + ".verifica.json"));
                File.SetUnixFileMode(a, (UnixFileMode)Convert.ToInt32("644", 8));
                Must(Ok(Restore(root, copy, a, true)), "restore");
                Must(File.GetUnixFileMode(a) == (UnixFileMode)Convert.ToInt32("644", 8), "the replaced archive keeps its mode: " + File.GetUnixFileMode(a));
                var kept = Directory.GetFiles(dir, "Archivio.sqlite.prima-del-ripristino-*").Where(f => !f.EndsWith(".verifica.json")).Single();
                Must(File.GetUnixFileMode(kept) == (UnixFileMode.UserRead | UnixFileMode.UserWrite) && File.GetUnixFileMode(kept + ".verifica.json") == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "the copy kept before a restore is 0600");
                // a damaged archive with a -wal: the file set aside is owner-only too
                Corrupt(a); File.WriteAllBytes(a + "-wal", new byte[100]);
                File.SetUnixFileMode(a, (UnixFileMode)Convert.ToInt32("644", 8)); File.SetUnixFileMode(a + "-wal", (UnixFileMode)Convert.ToInt32("644", 8));
                Must(Ok(Restore(root, copy, a, true)), "restore over the damaged one");
                var guasto = Directory.GetFiles(dir, "Archivio.sqlite.guasto-*").ToList();
                Must(guasto.Count >= 1 && guasto.All(f => (File.GetUnixFileMode(f) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) == 0), "the damaged file set aside (and its -wal) are owner-only: " + string.Join(",", guasto.Select(f => File.GetUnixFileMode(f).ToString())));
                // a link to the archive
                string link = Path.Combine(dir, "collegamento.sqlite"); File.CreateSymbolicLink(link, b);
                var rl = Restore(root, copy, link, true);
                Must(!Ok(rl) && Says(rl).Contains("collegamento") && Count(b) == 60, "a link to the archive: refused, the real archive untouched: " + Says(rl));
                // the cleanup touches only the exact names (R-4: not a name that ends with a newline)
                string odd = a + ".ripristino-0123456789abcdef0123456789abcdef\n"; File.WriteAllText(odd, "x");
                string exact = a + ".ripristino-0123456789abcdef0123456789abcdef"; File.WriteAllText(exact, "x");
                int removed = (int)T(root, "SwissFm.Collector.ArchivioDati.Copia").GetMethod("TogliResidui", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { a })!;
                Must(removed == 1 && !File.Exists(exact) && File.Exists(odd), "R-4: the exact name is removed (1), the one with a newline stays");
                string pre = a + ".preimmagine-0123456789abcdef0123456789abcdef"; File.WriteAllText(pre, "x");
                Must((int)T(root, "SwissFm.Collector.ArchivioDati.Copia").GetMethod("TogliResidui", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { a })! == 1 && !File.Exists(pre), "the left-over of a stopped restore («.preimmagine-…») is removed too");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // ---------------------------------------------------------------- R-1 byte for byte
        check("CONTRACT v0.4.43.1 R-1 un archivio guasto con -wal, -shm e -journal accanto è messo da parte BYTE PER BYTE: i file «.guasto-…» hanno lo stesso sha256 dell'archivio, del -wal, del -shm e del -journal com'erano prima del ripristino (copiati prima di ogni apertura di SQLite), l'archivio guasto non è stato aperto in lettura-scrittura (nessun file «-wal» creato da SQLite, il -journal «caldo» resta com'era), e il ripristino va avanti", () =>
        {
            string dir = Temp("r1");
            try
            {
                string live = Live(root, dir, hours: 100); string copy = Path.Combine(dir, "copia.sqlite");
                Must(Ok(Backup(root, live, copy, false)), "copy");
                Corrupt(live, 1);
                var files = new Dictionary<string, byte[]> { [""] = File.ReadAllBytes(live), ["-wal"] = new byte[] { 1, 2, 3, 4, 5, 6, 7 }, ["-shm"] = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray(), ["-journal"] = Enumerable.Range(0, 900).Select(i => (byte)(255 - i % 251)).ToArray() };
                foreach (var (suffix, data) in files) File.WriteAllBytes(live + suffix, data);
                var expected = files.ToDictionary(p => p.Key, p => Convert.ToHexString(SHA256.HashData(p.Value)).ToLowerInvariant());
                var r = Restore(root, copy, live, true);
                Must(Ok(r) && Says(r).Contains("byte per byte"), "the sentence says byte for byte: " + Says(r));
                var aside = Directory.GetFiles(dir, "sensori.sqlite.guasto-*").ToList();
                var main = aside.Single(f => !f.EndsWith("-wal") && !f.EndsWith("-shm") && !f.EndsWith("-journal"));
                foreach (var (suffix, hash) in expected) Must(File.Exists(main + suffix) && Sha(main + suffix) == hash, "same bytes: «" + suffix + "»");
                Must(Count(live) == 100 && !File.Exists(live + "-wal") && !File.Exists(live + "-journal"), "the restore went on and the old journal files do not meet the new file");
                Must(!Others(dir).Any(n => n.Contains(".preimmagine-") || n.Contains(".sospeso-") || n.Contains(".ripristino-")), "no working file left: " + string.Join(",", Others(dir)));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
    }

    internal static string Meta(string path)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open(); using var k = c.CreateCommand(); k.CommandText = "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'"; return (string)k.ExecuteScalar()!;
    }
    /// <summary>Adds «n» readings after the last one of the archive file (a plain connection: the program is not running).</summary>
    internal static void Add2(string root, string path, int n)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        c.Open(); using var tx = c.BeginTransaction(); using var k = c.CreateCommand(); k.Transaction = tx;
        k.CommandText = "SELECT COALESCE(MAX(osservata_utc),'2026-12-01T00:00:00Z'), COUNT(*) FROM letture"; using var r = k.ExecuteReader(); r.Read();
        var last = DateTime.Parse(r.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal); long count = r.GetInt64(1); r.Close();
        for (int i = 1; i <= n; i++)
        {
            k.CommandText = "INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('C1','t/c1','',@t,@v,'VALID',@t,'','SENSORE')";
            k.Parameters.Clear(); k.Parameters.AddWithValue("@t", last.AddHours(i).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)); k.Parameters.AddWithValue("@v", (count + i) * 1000L); k.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
