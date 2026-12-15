using SwissFm.Domain;
using Microsoft.Data.Sqlite;
using SwissFm.Application;
using System.Globalization;
using System.Text;

// v0.4.32 · Layer «Archivio»: knows no other layer. The folder is Archivio/; the namespace is ArchivioDati because a namespace called Archivio would hide the class Archivio.
namespace SwissFm.Collector.ArchivioDati;

// v0.4.31 · The collector's own SQLite file (ADR 0005: one file for one purpose). Readings are append-only (triggers refuse UPDATE and
// DELETE). The rules of arrival are those of LiveTelemetryService.Ingest; the rules that decide a quality or an estimate are CALLED, not copied.
public sealed record EsitoMessaggio(int Corrispondenti,int Scritte,int Doppioni,int TroppoVicine,int Illeggibili,int Ripetute);

/// <summary>v0.4.32 · What the analyses need of one sensor in one period: the VALID readings (the last one before the period first, if any) and the counts of the others.</summary>
public sealed record DatiSensore(List<(DateTime Utc,long Milli)> Valide,long DaVerificare,long Rifiutate,long OraArrivo=0,long OraNonRegistrata=0);

/// <summary>
/// v0.4.34 (design 15.1) · What the Archivio knows about the instant of a reading and tells the rule of arrival: whether the instant is the clock of the sensor,
/// when the connection to the broker was made (null: unknown) and when the message arrived. The Archivio decides nothing from it.
/// </summary>
public readonly record struct ProvenienzaOra(bool DelSensore,DateTime? CollegatoUtc,DateTime RicevutoUtc);

/// <summary>v0.4.33 · The quality and the reason of a reading, decided by the layer «Acquisizione» (the Archivio only writes what it is told). v0.4.34: plus where the instant comes from.</summary>
public delegate (string Qualita,string Motivo) DecisioneArrivo(string unita,string tipo,long milli,long? precedente,long? successivo,ProvenienzaOra ora);

/// <summary>v0.4.34 (minacce M3, aspnet 1) · The period asked holds more readings than one analysis may load: the caller says so with a sentence.</summary>
public sealed class TroppeLettureException(long letture,long massimo):Exception("Il periodo contiene "+letture.ToString(CultureInfo.InvariantCulture)+" letture, più del massimo di "+massimo.ToString(CultureInfo.InvariantCulture))
{
    public long Letture{get;}=letture;
    public long Massimo{get;}=massimo;
}

/// <summary>v0.4.33 · A reading of any quality with the reason of its exclusion (empty: valid, or written before v0.4.33).</summary>
public sealed record LetturaCompleta(DateTime Utc,long Milli,string Qualita,string Motivo,string OraFonte="");

/// <summary>v0.4.33 · What the analyses on excluded readings need of one sensor: the last reading of ANY quality and the last VALID one before the period, then the readings of the period.</summary>
public sealed record DatiCompleti(LetturaCompleta? PrecedenteQualsiasi,LetturaCompleta? PrecedenteValida,List<LetturaCompleta> Periodo);

/// <summary>v0.4.33 · A row of the register of discards.</summary>
public sealed record RigaScarto(long Id,DateTime RicevutoUtc,string Indirizzo,string Motivo,string Contenuto);

public sealed partial class Archivio:IDisposable
{
    public const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    private static readonly DateTime Earliest=new(2000,1,1,0,0,0,DateTimeKind.Utc);
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private readonly string path;
    private Dictionary<string,List<Sensore>> byTopic;   // v0.4.35: replaced as a whole by ImpostaSensori (under «gate») when the configuration changes
    private readonly object gate=new();
    private readonly DecisioneArrivo? decide;
    private SqliteConnection? writer;
    private string? archiveId;
    /// <summary>Stable identity of this archive, created when the service first opens it. Reading IDs restart from 1 after a reinstall; this does not.</summary>
    public string Identificativo=>archiveId??throw new InvalidOperationException("L'archivio non è ancora stato aperto.");
    /// <summary>v0.4.33 · The register of discards keeps at most this many rows (the newest).</summary>
    public const int MaxScarti=200000;
    /// <summary>v0.4.33 · A discard keeps at most this many characters of the content.</summary>
    public const int MaxContenuto=200;
    /// <summary>v0.4.34 (minacce M2) · The register is also pruned every this many new rows (not only at start and once a day).</summary>
    public const int PotaOgniScarti=5000;
    /// <summary>v0.4.34 · Rows removed by one DELETE of the pruning (the register is pruned in blocks).</summary>
    private const int BloccoPotatura=20000;
    /// <summary>v0.4.34 (minacce M3, aspnet 1) · The most readings one analysis may load (memory): beyond, the request is refused with a sentence.</summary>
    public const long MaxLettureAnalisi=2000000;
    private int scartiDaPotatura;
    /// <summary>v0.4.43.1 (design 26.1) · The clock of the archive (only the register of the changes reads it, when no instant is given); production: the system clock.</summary>
    public TimeProvider Tempo{get;init;}=TimeProvider.System;

    /// <param name="decidi">Decides quality and reason of a reading at arrival. Needed only to write (Registra); the reads and the reports do not need it.</param>
    public Archivio(string dbPath,IEnumerable<Sensore> sensors,DecisioneArrivo? decidi=null)
    {
        decide=decidi;
        path=dbPath;
        byTopic=PerIndirizzo(sensors);
    }
    private static Dictionary<string,List<Sensore>> PerIndirizzo(IEnumerable<Sensore> sensors)=>sensors.GroupBy(s=>s.Indirizzo,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.Ordinal);
    /// <summary>
    /// v0.4.35 (design 16.7) · The sensors of the new configuration, from the next message on. The messages already waiting in memory are written under the new list; readings already
    /// in the file are never touched (a sensor taken away only stops receiving).
    /// </summary>
    public void ImpostaSensori(IEnumerable<Sensore> sensors){var map=PerIndirizzo(sensors);lock(gate){byTopic=map;}}
    public string Percorso=>path;
    public static string Connection(string p,string mode)=>new SqliteConnectionStringBuilder{DataSource=p,Mode=mode=="ro"?SqliteOpenMode.ReadOnly:SqliteOpenMode.ReadWriteCreate,Pooling=false}.ToString();

    private static readonly string[] Schema=
    {
        """
        CREATE TABLE IF NOT EXISTS letture(
          id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL,
          osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL,
          qualita TEXT NOT NULL CHECK(qualita IN ('VALID','SUSPECT','REJECTED')), ricevuta_utc TEXT NOT NULL,
          motivo TEXT NOT NULL DEFAULT '', ora_fonte TEXT NOT NULL DEFAULT '',
          UNIQUE(codice,osservata_utc))
        """,
        "CREATE INDEX IF NOT EXISTS letture_osservata ON letture(osservata_utc)",
        "CREATE TRIGGER IF NOT EXISTS letture_no_update BEFORE UPDATE ON letture BEGIN SELECT RAISE(ABORT,'Le letture si possono solo aggiungere.'); END",
        "CREATE TRIGGER IF NOT EXISTS letture_no_delete BEFORE DELETE ON letture BEGIN SELECT RAISE(ABORT,'Le letture si possono solo aggiungere.'); END",
        "CREATE TABLE IF NOT EXISTS stime(codice_co2 TEXT NOT NULL, osservata_utc TEXT NOT NULL, persone INTEGER NOT NULL, UNIQUE(codice_co2,osservata_utc))",
        // Identity of the archive, independent from the row IDs. Reports open the file read-only and never come through Writer().
        "CREATE TABLE IF NOT EXISTS archivio_meta(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL)",
        // Where the estimation stopped (last examined reading id) for each CO2 sensor.
        "CREATE TABLE IF NOT EXISTS cursori(nome TEXT PRIMARY KEY, ultimo_id INTEGER NOT NULL)",
        // The topics the broker may still remember for this client (persistent session): a topic removed from the file is unsubscribed.
        "CREATE TABLE IF NOT EXISTS abbonamenti(indirizzo TEXT PRIMARY KEY)",
        // v0.4.33 · The register of discards: every message (or part of it) that did not become a reading. Append only, except the pruning to MaxScarti rows.
        """
        CREATE TABLE IF NOT EXISTS scarti(
          id INTEGER PRIMARY KEY, ricevuto_utc TEXT NOT NULL, indirizzo TEXT NOT NULL,
          motivo TEXT NOT NULL CHECK(motivo IN ('ILLEGGIBILE','DOPPIONE','TROPPO_VICINA','RIPETUTA','INDIRIZZO_SCONOSCIUTO')),
          contenuto TEXT NOT NULL)
        """,
        "CREATE INDEX IF NOT EXISTS scarti_ricevuto ON scarti(ricevuto_utc)",
        "CREATE TRIGGER IF NOT EXISTS scarti_no_update BEFORE UPDATE ON scarti BEGIN SELECT RAISE(ABORT,'Il registro degli scarti si può solo aggiungere.'); END",
        // v0.4.35 (design 16.5) · The register of the changes of the configuration (when, what: never a password or a key). Append only: no UPDATE, no DELETE, not even a pruning.
        "CREATE TABLE IF NOT EXISTS modifiche(id INTEGER PRIMARY KEY, quando_utc TEXT NOT NULL, cosa TEXT NOT NULL)",
        "CREATE TRIGGER IF NOT EXISTS modifiche_no_update BEFORE UPDATE ON modifiche BEGIN SELECT RAISE(ABORT,'Il registro delle modifiche si può solo aggiungere.'); END",
        "CREATE TRIGGER IF NOT EXISTS modifiche_no_delete BEFORE DELETE ON modifiche BEGIN SELECT RAISE(ABORT,'Il registro delle modifiche si può solo aggiungere.'); END",
        // v0.4.43 (design 25.12, SP-2) · The register of the restores: when an archive was restored from a copy, which identity it had before and which it has now. Append only. It is NOT part of
        // the logical hash v1 (a table added later is a new version of the hash, never a silent change of this one).
        SchemaRipristini,
        TriggerRipristiniAggiorna,
        TriggerRipristiniCancella
    };
    public const string TriggerRipristiniAggiorna="CREATE TRIGGER IF NOT EXISTS ripristini_no_update BEFORE UPDATE ON ripristini BEGIN SELECT RAISE(ABORT,'Il registro dei ripristini si può solo aggiungere.'); END";
    public const string TriggerRipristiniCancella="CREATE TRIGGER IF NOT EXISTS ripristini_no_delete BEFORE DELETE ON ripristini BEGIN SELECT RAISE(ABORT,'Il registro dei ripristini si può solo aggiungere.'); END";
    /// <summary>v0.4.43 (SP-2) · The table of the restores (also created by the restore command in the file it writes).</summary>
    public const string SchemaRipristini="CREATE TABLE IF NOT EXISTS ripristini(id INTEGER PRIMARY KEY, quando_utc TEXT NOT NULL, archivio_id_prima TEXT NOT NULL, archivio_id_dopo TEXT NOT NULL, archivio_id_copia TEXT NOT NULL, istantanea_copia TEXT NOT NULL)";

    /// <summary>v0.4.35 (design 16.5) · One line in the register of the changes. The text is cut to 500 characters; the caller never puts a secret in it.</summary>
    public void RegistraModifica(string what,DateTime? nowUtc=null)
    {
        string text=what.Length>500?what[..500]:what;
        string when=(nowUtc??Tempo.Utc()).ToString(Iso,Inv);
        lock(gate)
        {
            try{Exec(Writer(),null,"INSERT INTO modifiche(quando_utc,cosa) VALUES(@p0,@p1)",when,text);}
            catch{try{writer?.Dispose();}catch(Exception){/* already unusable */}writer=null;throw;}
        }
    }
    /// <summary>The newest lines of the register of the changes (for the checks and for support), newest first.</summary>
    public List<(DateTime QuandoUtc,string Cosa)> ElencoModifiche(int limit=50)
    {
        var list=new List<(DateTime,string)>();
        using var c=Lettura();
        if(!HaTabella(c,"modifiche"))return list;
        using var k=Cmd(c,null,"SELECT quando_utc,cosa FROM modifiche ORDER BY id DESC LIMIT @p0",limit);
        using var r=k.ExecuteReader();
        while(r.Read())list.Add((Utc(r.GetString(0)),r.GetString(1)));
        return list;
    }

    private static bool HaColonna(SqliteConnection c,string table,string column,SqliteTransaction? tx=null)
    {
        using var k=Cmd(c,tx,"SELECT 1 FROM pragma_table_info(@p0) WHERE name=@p1",table,column);
        return k.ExecuteScalar() is not null;
    }
    private static bool HaTabella(SqliteConnection c,string table,SqliteTransaction? tx=null)
    {
        using var k=Cmd(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",table);
        return k.ExecuteScalar() is not null;
    }

    private SqliteConnection Writer()
    {
        if(writer is { State: System.Data.ConnectionState.Open })return writer;
        writer?.Dispose();writer=null;
        string dir=Path.GetDirectoryName(Path.GetFullPath(path))??".";
        Directory.CreateDirectory(dir);
        var c=new SqliteConnection(Connection(path,"rw"));
        try
        {
            c.Open();
            Exec(c,null,"PRAGMA journal_mode=WAL");
            Exec(c,null,"PRAGMA synchronous=FULL");
            Exec(c,null,"PRAGMA busy_timeout=5000");
            foreach(string s in Schema)Exec(c,null,s);
            // v0.4.33 · A v0.4.32 archive has no column «motivo»: it is added once, nothing is lost; old rows keep an empty reason («motivo non registrato»).
            if(!HaColonna(c,"letture","motivo"))Exec(c,null,"ALTER TABLE letture ADD COLUMN motivo TEXT NOT NULL DEFAULT ''");
            // v0.4.34 (design 15.1) · where the instant of a reading comes from: 'SENSORE' or 'ARRIVO'; '' = not recorded (rows written before v0.4.34, never rebuilt). Repeatable.
            if(!HaColonna(c,"letture","ora_fonte"))Exec(c,null,"ALTER TABLE letture ADD COLUMN ora_fonte TEXT NOT NULL DEFAULT ''");
            string? saved;
            using(var k=Cmd(c,null,"SELECT valore FROM archivio_meta WHERE chiave='archivio_id'"))saved=k.ExecuteScalar() as string;
            if(saved is null)
            {
                Exec(c,null,"INSERT OR IGNORE INTO archivio_meta(chiave,valore) VALUES('archivio_id',@p0)",Guid.NewGuid().ToString("D"));
                using var k=Cmd(c,null,"SELECT valore FROM archivio_meta WHERE chiave='archivio_id'");saved=k.ExecuteScalar() as string;
            }
            if(saved is null||!Guid.TryParseExact(saved,"D",out _))throw new InvalidDataException("L'identificativo dell'archivio non è valido.");
            archiveId=saved;
        }
        catch{c.Dispose();throw;}
        writer=c;return c;
    }
    /// <summary>Opens the file (creating or migrating it) and prunes the register of discards.</summary>
    public void Apri(){lock(gate){Writer();}Pota();}

    /// <summary>
    /// v0.4.33 · Keeps the newest <see cref="MaxScarti"/> rows of the register of discards. Returns how many were removed. The only table rows are ever removed from, by declaration.
    /// v0.4.34 (aspnet 9) · In blocks of <see cref="BloccoPotatura"/> rows, the lock is taken for one block at a time: a long pruning does not stop the writing for its whole length.
    /// </summary>
    public long Pota(int massimo=MaxScarti)
    {
        long removed=0;
        while(true)
        {
            lock(gate)
            {
                try
                {
                    var c=Writer();
                    long? cut=Scalar(c,null,"SELECT id FROM scarti ORDER BY id DESC LIMIT 1 OFFSET @p0",massimo);
                    scartiDaPotatura=0;
                    if(cut is null)return removed;
                    int n=Exec(c,null,"DELETE FROM scarti WHERE id IN (SELECT id FROM scarti WHERE id<=@p0 ORDER BY id ASC LIMIT @p1)",cut.Value,BloccoPotatura);
                    removed+=n;
                    if(n<BloccoPotatura)return removed;
                }
                catch{try{writer?.Dispose();}catch(Exception){/* already unusable */}writer=null;throw;}
            }
        }
    }
    /// <summary>
    /// v0.4.43 (O-1) · «PRAGMA wal_checkpoint(TRUNCATE)»: the content of the write-ahead log goes into the file and the log file becomes empty (0 bytes). Used after a big write that is not going to
    /// be followed by many others (the creation of the invented archive), so the size on disk is the size of the data, not the data plus a log of the same size.
    /// </summary>
    public void Checkpoint()
    {
        lock(gate)
        {
            try{using var k=Cmd(Writer(),null,"PRAGMA wal_checkpoint(TRUNCATE)");k.ExecuteNonQuery();}
            catch{try{writer?.Dispose();}catch(Exception){/* already unusable */}writer=null;throw;}
        }
    }

    public void Dispose(){lock(gate){writer?.Dispose();writer=null;}}

    /// <summary>A short-lived read-only connection for the pages (WAL: it never blocks the writer).</summary>
    public SqliteConnection Lettura()
    {
        var c=new SqliteConnection(Connection(path,"ro"));
        try{c.Open();using var k=c.CreateCommand();k.CommandText="PRAGMA busy_timeout=5000";k.ExecuteNonQuery();}
        catch{c.Dispose();throw;}
        return c;
    }

    // ---------- small SQL helpers (always parameterised, as @p0, @p1…) ----------
    public static SqliteCommand Cmd(SqliteConnection c,SqliteTransaction? tx,string sql,params object?[] args)
    {
        var k=c.CreateCommand();k.Transaction=tx;k.CommandText=sql;
        for(int i=0;i<args.Length;i++)k.Parameters.AddWithValue("@p"+i.ToString(Inv),args[i]??DBNull.Value);
        return k;
    }
    private static int Exec(SqliteConnection c,SqliteTransaction? tx,string sql,params object?[] args){using var k=Cmd(c,tx,sql,args);return k.ExecuteNonQuery();}
    private static bool Exists(SqliteConnection c,SqliteTransaction? tx,string sql,params object?[] args){using var k=Cmd(c,tx,sql,args);return k.ExecuteScalar() is not null;}
    private static long? Scalar(SqliteConnection c,SqliteTransaction? tx,string sql,params object?[] args)
    {
        using var k=Cmd(c,tx,sql,args);var v=k.ExecuteScalar();
        return v is null or DBNull?null:Convert.ToInt64(v,Inv);
    }

    // ---------- subscriptions remembered ----------
    public List<string> AbbonamentiRicordati()
    {
        lock(gate)
        {
            var c=Writer();var list=new List<string>();
            using var k=Cmd(c,null,"SELECT indirizzo FROM abbonamenti ORDER BY indirizzo");using var r=k.ExecuteReader();
            while(r.Read())list.Add(r.GetString(0));
            return list;
        }
    }
    public void RicordaAbbonamento(string topic){lock(gate){Exec(Writer(),null,"INSERT OR IGNORE INTO abbonamenti(indirizzo) VALUES(@p0)",topic);}}
    public void DimenticaAbbonamento(string topic){lock(gate){Exec(Writer(),null,"DELETE FROM abbonamenti WHERE indirizzo=@p0",topic);}}

    // ---------- reading one message ----------
    /// <summary>
    /// Writes the reading of one message for every sensor of the configuration that listens on its topic. A topic nobody listens on is
    /// ignored. An exception means the file could not be written: nothing of the message was kept, the caller keeps it and tries again.
    /// v0.4.34 · «collegatoUtc» is the instant of the latest (re)connection to the broker when the message arrived (null: unknown): the rule of arrival uses it for «ora incerta» (design 15.1).
    /// </summary>
    public EsitoMessaggio Registra(string topic,byte[] payload,DateTime receivedUtc,bool mayBeRepeat,string? contenutoAlternativo=null,DateTime? collegatoUtc=null)
        =>RegistraCore(topic,payload,receivedUtc,mayBeRepeat,contenutoAlternativo,collegatoUtc,null);

    private EsitoMessaggio RegistraCore(string topic,byte[] payload,DateTime receivedUtc,bool mayBeRepeat,string? contenutoAlternativo,DateTime? collegatoUtc,VoceSpool? spool,ConsegnaMqtt? mqtt=null)
    {
        if(decide is null)throw new InvalidOperationException("This Archivio was opened without the rule of arrival: it cannot write readings.");
        var receivedExact=receivedUtc;   // v0.4.34 · the rule of the uncertain time compares the exact instants: cut to the second, a message of the first second after the connection would look earlier than it
        receivedUtc=new DateTime(receivedUtc.Ticks-receivedUtc.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
        string received=receivedUtc.ToString(Iso,Inv);
        string content=ContenutoSicuro(payload,contenutoAlternativo);
        lock(gate)
        {
            try
            {
                var c=Writer();
                var sensors=spool is null?byTopic.GetValueOrDefault(topic):spool.Sensori.Select(x=>x.Ricostruisci()).ToList();
                using var tx=c.BeginTransaction(deferred:false);
                (string Key,string Sha)? retainedReceipt=null;
                bool anonymous=false,noClock=false;   // R0 REV11 · QoS 1 without producer ID / without a time in the content
                if(mqtt is { } delivery&&AmmettiOrdinaria(c,tx,delivery,topic,payload,received,receivedUtc,ref mayBeRepeat,out retainedReceipt,out anonymous) is { } result)
                {
                    tx.Commit();
                    return result;
                }
                if(sensors is null||sensors.Count==0)
                {
                    Scarta(c,tx,received,topic,"INDIRIZZO_SCONOSCIUTO",content);
                    CompletaSpool(c,tx,spool);
                    tx.Commit();
                    return new EsitoMessaggio(0,0,0,0,0,0);
                }
                int stored=0,duplicate=0,tooClose=0,unreadable=0,repeated=0;
                foreach(var s in sensors)
                {
                    var parsed=LiveTelemetryService.Parse(payload,s.Valore);
                    if(parsed is null){unreadable++;Scarta(c,tx,received,topic,"ILLEGGIBILE",content);continue;}
                    if(parsed.Value.Utc is null)noClock=true;
                    if(mayBeRepeat&&parsed.Value.Utc is null){repeated++;Scarta(c,tx,received,topic,"RIPETUTA",content);continue;}   // kept or sent again, without a clock: not written
                    if(s.RisoluzioneEsatta is decimal passo && !new RisoluzioneMetrologica(s.Unita,passo).TryQuantizza(parsed.Value.Value,false,out _,out _))
                    {unreadable++;Scarta(c,tx,received,topic,"ILLEGGIBILE",content);continue;}
                    if(!RegistroMetrologico.TryMilli(parsed.Value.Value,s.RisoluzioneEsatta is null,out long milli)){unreadable++;Scarta(c,tx,received,topic,"ILLEGGIBILE",content);continue;}
                    if(s.Tipo=="STATE"&&milli is not (0 or 1000)){unreadable++;Scarta(c,tx,received,topic,"ILLEGGIBILE",content);continue;}
                    // The clock of the sensor is believed from MaxBacklog ago to ten minutes ahead; outside, the instant of arrival counts.
                    // v0.4.34 (design 15.1) · «ora_fonte»: SENSORE when that clock was believed, otherwise ARRIVO (no clock, or one that is not believable).
                    bool sensorClock=parsed.Value.Utc is DateTime sc&&sc>=Earliest&&sc>=receivedUtc-LiveTelemetryService.MaxBacklog&&sc<=receivedUtc.AddMinutes(10);
                    DateTime at=sensorClock?new DateTime(parsed.Value.Utc!.Value.Ticks-parsed.Value.Utc!.Value.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc):receivedUtc;
                    string stamp=at.ToString(Iso,Inv);
                    if(Scalar(c,tx,"SELECT valore_milli FROM letture WHERE codice=@p0 AND osservata_utc=@p1",s.Codice,stamp) is long precedenteStessoIstante)
                    {
                        duplicate++;
                        if(spool is not null&&precedenteStessoIstante!=milli)
                            Exec(c,tx,"INSERT INTO conflitti_letture(evento_id,codice,osservata_utc,ricevuta_utc,valore_originale_milli,valore_ricevuto_milli) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",spool.EventoId,s.Codice,stamp,received,precedenteStessoIstante,milli);
                        Scarta(c,tx,received,topic,"DOPPIONE",content);continue;
                    }
                    if(s.IntervalloMinimo>1&&Exists(c,tx,"SELECT 1 FROM letture WHERE codice=@p0 AND osservata_utc>@p1 AND osservata_utc<@p2 AND qualita<>'REJECTED'",
                        s.Codice,at.AddSeconds(-s.IntervalloMinimo).ToString(Iso,Inv),at.AddSeconds(s.IntervalloMinimo).ToString(Iso,Inv))){tooClose++;Scarta(c,tx,received,topic,"TROPPO_VICINA",content);continue;}
                    long? previous=null,next=null;
                    if(s.Tipo=="CUMULATIVE")
                    {
                        next=Scalar(c,tx,"SELECT valore_milli FROM letture WHERE codice=@p0 AND osservata_utc>@p1 AND qualita='VALID' ORDER BY osservata_utc ASC LIMIT 1",s.Codice,stamp);
                        previous=Scalar(c,tx,"SELECT valore_milli FROM letture WHERE codice=@p0 AND osservata_utc<@p1 AND qualita='VALID' ORDER BY osservata_utc DESC LIMIT 1",s.Codice,stamp);
                    }
                    var (quality,reason)=decide(s.Unita,s.Tipo,milli,previous,next,new ProvenienzaOra(sensorClock,collegatoUtc,receivedExact));
                    // v0.4.34 (minacce M1, design 15.2) · A rejected reading never hides a valid one that is close (rule of v0.4.30, unchanged), but a second REJECTED reading of the
                    // same sensor closer than the minimum interval is not written: it goes in the register as «troppo vicina». A faulty or hostile sensor cannot fill the archive.
                    if(quality=="REJECTED"&&s.IntervalloMinimo>1&&Exists(c,tx,"SELECT 1 FROM letture WHERE codice=@p0 AND osservata_utc>@p1 AND osservata_utc<@p2 AND qualita='REJECTED'",
                        s.Codice,at.AddSeconds(-s.IntervalloMinimo).ToString(Iso,Inv),at.AddSeconds(s.IntervalloMinimo).ToString(Iso,Inv))){tooClose++;Scarta(c,tx,received,topic,"TROPPO_VICINA",content);continue;}
                    Exec(c,tx,"INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                        s.Codice,s.Indirizzo,s.Valore,stamp,milli,quality,received,reason,sensorClock?"SENSORE":"ARRIVO");
                    stored++;
                }
                if(stored>0&&retainedReceipt is { } receipt)
                    SalvaRicevuta(c,tx,receipt.Key,receipt.Sha);
                if(anonymous&&noClock)ContaSenzaIdentitaNeOra(c,tx);
                CompletaSpool(c,tx,spool);
                tx.Commit();
                // v0.4.34 (minacce M2) · pruned also every PotaOgniScarti new rows, not only at start and once a day. A failure here never undoes the reading just written.
                if(scartiDaPotatura>=PotaOgniScarti){try{Pota();}catch(Exception){/* tried again at the next message: the counter is still above the limit */}}
                return new EsitoMessaggio(sensors.Count,stored,duplicate,tooClose,unreadable,repeated);
            }
            catch(Exception ex)
            {
                // A broken connection is dropped: the next call opens a new one.
                try{writer?.Dispose();}catch(Exception){/* already unusable */}
                writer=null;
                // R0 REV11 · the ledger is full: let its clock and the expiry go on (see ScadiDopoRifiuto); a failure here changes nothing
                if(ex is SpoolSaturoException&&mqtt is not null)
                {
                    try{ScadiDopoRifiuto(receivedUtc);}
                    catch(Exception){try{writer?.Dispose();}catch(Exception){/* already unusable */}writer=null;}
                }
                throw;
            }
        }
    }

    /// <summary>v0.4.40 (design 22.3, rule 3) · True only for the SEPARATE archive of the invented sensors: the only one that accepts generated readings.</summary>
    public bool DiProva{get;init;}

    /// <summary>
    /// v0.4.40 (design 22.3) · Writes readings GENERATED by the program for the invented sensors, in one transaction. Refused (exception) unless this is the archive of the
    /// invented sensors AND every code has the reserved prefix: the real archive has no such door. Quality and reason are decided by the SAME rule of arrival as for a real
    /// reading (the instant is the one of the «sensor», so it is never «ora incerta»); an instant already written is skipped. Returns how many were written.
    /// </summary>
    public int RegistraGenerate(IReadOnlyList<(Sensore Sensore,DateTime Utc,long Milli)> rows,DateTime receivedUtc)
    {
        if(decide is null)throw new InvalidOperationException("This Archivio was opened without the rule of arrival: it cannot write readings.");
        if(!DiProva)throw new InvalidOperationException("Generated readings can only be written in the archive of the invented sensors.");
        foreach(var r in rows)if(!r.Sensore.Finto)throw new InvalidOperationException("Generated readings are only for the invented sensors.");
        if(rows.Count==0)return 0;
        string received=new DateTime(receivedUtc.Ticks-receivedUtc.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc).ToString(Iso,Inv);
        lock(gate)
        {
            try
            {
                var c=Writer();
                using var tx=c.BeginTransaction(deferred:false);
                int stored=0;
                // v0.4.42 (point 9) · four prepared commands reused for every row (the same statements, the same rule of arrival; 21 days of invented past are about 139'000 rows)
                using var existsK=Cmd(c,tx,"SELECT 1 FROM letture WHERE codice=@p0 AND osservata_utc=@p1","",""); 
                using var nextK=Cmd(c,tx,"SELECT valore_milli FROM letture WHERE codice=@p0 AND osservata_utc>@p1 AND qualita='VALID' ORDER BY osservata_utc ASC LIMIT 1","","");
                using var previousK=Cmd(c,tx,"SELECT valore_milli FROM letture WHERE codice=@p0 AND osservata_utc<@p1 AND qualita='VALID' ORDER BY osservata_utc DESC LIMIT 1","","");
                using var insertK=Cmd(c,tx,"INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,'SENSORE')","","","","",0L,"","","");
                foreach(var k in new[]{existsK,nextK,previousK,insertK})k.Prepare();
                static void Set(SqliteCommand k,params object?[] args){for(int i=0;i<args.Length;i++)k.Parameters[i].Value=args[i]??DBNull.Value;}
                static long? One(SqliteCommand k){var v=k.ExecuteScalar();return v is null or DBNull?null:Convert.ToInt64(v,Inv);}
                foreach(var (s,at,milli) in rows)
                {
                    string stamp=at.ToString(Iso,Inv);
                    Set(existsK,s.Codice,stamp);
                    if(existsK.ExecuteScalar() is not null)continue;
                    long? previous=null,next=null;
                    if(s.Tipo=="CUMULATIVE")
                    {
                        Set(nextK,s.Codice,stamp);next=One(nextK);
                        Set(previousK,s.Codice,stamp);previous=One(previousK);
                    }
                    var (quality,reason)=decide(s.Unita,s.Tipo,milli,previous,next,new ProvenienzaOra(true,null,receivedUtc));
                    Set(insertK,s.Codice,s.Indirizzo,s.Valore,stamp,milli,quality,received,reason);
                    insertK.ExecuteNonQuery();
                    stored++;
                }
                tx.Commit();
                return stored;
            }
            catch
            {
                try{writer?.Dispose();}catch(Exception){/* already unusable */}
                writer=null;
                throw;
            }
        }
    }

    private void Scarta(SqliteConnection c,SqliteTransaction? tx,string received,string topic,string reason,string content)
    {
        Exec(c,tx,"INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES(@p0,@p1,@p2,@p3)",received,topic.Length>200?topic[..200]:topic,reason,content);
        scartiDaPotatura++;
    }

    /// <summary>
    /// v0.4.33 · The content of a discarded message as kept in the register: at most <see cref="MaxContenuto"/> characters, control, format and
    /// line-separator characters replaced by «?», bytes that are not text shown as the replacement character. Never throws, never longer than the limit.
    /// «alternativo» replaces the payload (for a message too long to be kept).
    /// </summary>
    public static string ContenutoSicuro(byte[] payload,string? alternativo=null)
    {
        string text=alternativo??Encoding.UTF8.GetString(payload,0,Math.Min(payload.Length,4*MaxContenuto));
        var sb=new StringBuilder(MaxContenuto);
        for(int i=0;i<text.Length&&sb.Length<MaxContenuto;i++)
        {
            char ch=text[i];
            if(char.IsHighSurrogate(ch))
            {
                if(i+1<text.Length&&char.IsLowSurrogate(text[i+1])){if(sb.Length+2>MaxContenuto)break;sb.Append(ch).Append(text[i+1]);i++;}
                else sb.Append('?');
                continue;
            }
            var cat=char.GetUnicodeCategory(ch);
            if(char.IsLowSurrogate(ch)||char.IsControl(ch)||cat is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)sb.Append('?');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>v0.4.33 · Number of discards per reason in the register (for the counters of the page after a restart). Zero rows or a missing table: empty.</summary>
    public Dictionary<string,long> ContaScarti()
    {
        var result=new Dictionary<string,long>(StringComparer.Ordinal);
        lock(gate)
        {
            var c=Writer();
            using var k=Cmd(c,null,"SELECT motivo,COUNT(*) FROM scarti GROUP BY motivo");using var r=k.ExecuteReader();
            while(r.Read())result[r.GetString(0)]=r.GetInt64(1);
        }
        return result;
    }

    // ---------- estimates of the people present ----------
    private const int PerRun=500;
    /// <summary>Estimates for the VALID CO2 readings not examined yet (cursor by id). Safe to repeat. Returns how many estimates were written.</summary>
    public int CalcolaStime(StimaOccupanti model,CancellationToken ct=default)
    {
        int written=0;
        while(true)
        {
            ct.ThrowIfCancellationRequested();   // v0.4.34 (aspnet 5) · a stop does not wait for the whole backlog of estimates: the cursor keeps the work done
            int examined;
            lock(gate)
            {
                var c=Writer();
                using var tx=c.BeginTransaction(deferred:false);
                string cursorName="stime:"+model.CodiceCo2;
                long cursor=Scalar(c,tx,"SELECT ultimo_id FROM cursori WHERE nome=@p0",cursorName)??0;
                var fresh=new List<(long Id,string At,long Milli)>();
                using(var k=Cmd(c,tx,"SELECT id,osservata_utc,valore_milli FROM letture WHERE codice=@p0 AND qualita='VALID' AND id>@p1 ORDER BY id ASC LIMIT @p2",model.CodiceCo2,cursor,PerRun))
                using(var r=k.ExecuteReader())while(r.Read())fresh.Add((r.GetInt64(0),r.GetString(1),r.GetInt64(2)));
                foreach(var now in fresh)
                {
                    DateTime at=Utc(now.At);
                    // The reference: the latest VALID reading at least MinStep earlier, if it is not further than MaxStep.
                    string? beforeAt=null;long beforeMilli=0;
                    using(var k=Cmd(c,tx,"SELECT osservata_utc,valore_milli FROM letture WHERE codice=@p0 AND qualita='VALID' AND osservata_utc<=@p1 AND osservata_utc>=@p2 ORDER BY osservata_utc DESC LIMIT 1",
                        model.CodiceCo2,(at-OccupancyService.MinStep).ToString(Iso,Inv),(at-OccupancyService.MaxStep).ToString(Iso,Inv)))
                    using(var r=k.ExecuteReader())if(r.Read()){beforeAt=r.GetString(0);beforeMilli=r.GetInt64(1);}
                    if(beforeAt is null)continue;
                    double? people=OccupancyService.Estimate(beforeMilli/1000.0,now.Milli/1000.0,model.VolumeM3,model.RicambiOra,(at-Utc(beforeAt)).TotalHours);
                    if(people is null||people>100000)continue;
                    written+=Exec(c,tx,"INSERT OR IGNORE INTO stime(codice_co2,osservata_utc,persone) VALUES(@p0,@p1,@p2)",model.CodiceCo2,now.At,(long)Math.Round(people.Value));
                }
                if(fresh.Count>0)
                    Exec(c,tx,"INSERT INTO cursori(nome,ultimo_id) VALUES(@p0,@p1) ON CONFLICT(nome) DO UPDATE SET ultimo_id=excluded.ultimo_id",cursorName,fresh[^1].Id);
                tx.Commit();
                examined=fresh.Count;
            }
            if(examined<PerRun)break;
        }
        return written;
    }
    private static DateTime Utc(string s)=>DateTime.ParseExact(s,Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);

    // ---------- reads for the analyses (v0.4.32) ----------
    /// <summary>Readings are read this many at a time (keyset paging), so no query holds a long result open.</summary>
    public const int PerBlocco=20000;

    /// <summary>v0.4.35 · The instant of the latest VALID reading of a sensor (null: none), for the summary at the top of the page.</summary>
    public DateTime? UltimaValida(SqliteConnection c,string code)
    {
        using var k=Cmd(c,null,"SELECT osservata_utc FROM letture WHERE codice=@p0 AND qualita='VALID' ORDER BY osservata_utc DESC LIMIT 1",code);
        return k.ExecuteScalar() is string v?Utc(v):null;
    }

    /// <summary>v0.4.35 · The latest reading of a sensor that is not REJECTED (a SUSPECT one, for example in the first seconds after a connection, still shows that the sensor transmits).</summary>
    public DateTime? UltimaUtilizzabile(SqliteConnection c,string code)
    {
        using var k=Cmd(c,null,"SELECT osservata_utc FROM letture WHERE codice=@p0 AND qualita<>'REJECTED' ORDER BY osservata_utc DESC LIMIT 1",code);
        return k.ExecuteScalar() is string v?Utc(v):null;
    }

    /// <summary>The first reading ever of a sensor (any quality) and its latest VALID reading at or before «upTo».</summary>
    public (DateTime? Prima,DateTime? UltimaValida) Estremi(string code,DateTime upTo,Istantanea? istantanea=null)
    {
        using var c=Lettura();
        using var tx=c.BeginTransaction();   // v0.4.43 · the two reads see the same state of the file
        string? first=null,last=null;
        using(var k=Cmd(c,tx,"SELECT MIN(osservata_utc) FROM letture WHERE codice=@p0"+Taglio(istantanea,1),Con(new object?[]{code},istantanea))){var v=k.ExecuteScalar();if(v is string s)first=s;}
        using(var k=Cmd(c,tx,"SELECT MAX(osservata_utc) FROM letture WHERE codice=@p0 AND qualita='VALID' AND osservata_utc<=@p1"+Taglio(istantanea,2),Con(new object?[]{code,upTo.ToString(Iso,Inv)},istantanea))){var v=k.ExecuteScalar();if(v is string s)last=s;}
        return (first is null?null:Utc(first),last is null?null:Utc(last));
    }

    /// <summary>
    /// v0.4.43 (design 25.2) · « AND id&lt;=@pN»: the cut of a snapshot on the readings (nothing when there is no snapshot: the query stays the one of before). The value is passed by <see cref="Con"/>.
    /// </summary>
    private static string Taglio(Istantanea? i,int param)=>i is null?"":" AND id<=@p"+param.ToString(Inv);
    private static string TaglioScarti(Istantanea? i,int param)=>i is null?"":" AND id<=@p"+param.ToString(Inv);
    /// <summary>The arguments of a query plus, when there is a snapshot, the highest reading id (the placeholder is the one written by <see cref="Taglio"/>, always the next index).</summary>
    private static object?[] Con(object?[] args,Istantanea? i)=>i is null?args:args.Append(i.UltimoIdLetture).ToArray();
    private static object?[] ConScarti(object?[] args,Istantanea? i)=>i is null?args:args.Append(i.UltimoIdScarti).ToArray();

    /// <summary>
    /// v0.4.43 (design 25.2, G02-C08) · Fixes the snapshot of the archive: the id of the archive, the highest ids of the readings and of the discards and the lowest id of the discards, read in
    /// ONE read transaction, together with the single «adesso» of the report (cut to the second) and the two fingerprints that the caller worked out (configuration, model files).
    /// Opens nothing for writing, so it can be called on an archive that no service has opened. An archive that has no identity yet (never opened by a service) is called «senza-id».
    /// </summary>
    public Istantanea Fissa(DateTime adesso,string improntaConfigurazione,string improntaModelli)
    {
        using var c=Lettura();
        using var tx=c.BeginTransaction();
        var (id,reads,discards,minimum)=Stato(c,tx);
        return new Istantanea(id,reads,discards,minimum,improntaConfigurazione,improntaModelli,new DateTime(adesso.Ticks-adesso.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc));
    }
    private static (string Id,long Letture,long Scarti,long MinimoScarti) Stato(SqliteConnection c,SqliteTransaction tx)
    {
        string id="senza-id";
        if(HaTabella(c,"archivio_meta",tx)){using var k=Cmd(c,tx,"SELECT valore FROM archivio_meta WHERE chiave='archivio_id'");if(k.ExecuteScalar() is string v&&v.Length>0)id=v;}
        long reads=HaTabella(c,"letture",tx)?Scalar(c,tx,"SELECT MAX(id) FROM letture")??0:0;
        bool hasDiscards=HaTabella(c,"scarti",tx);
        long discards=hasDiscards?Scalar(c,tx,"SELECT MAX(id) FROM scarti")??0:0;
        long minimum=hasDiscards?Scalar(c,tx,"SELECT MIN(id) FROM scarti")??0:0;
        return (id,reads,discards,minimum);
    }

    /// <summary>A refusal of a snapshot given from outside: the HTTP status (400 = it cannot be a snapshot of any archive, 409 = it does not fit THIS archive as it is now) and ONE sentence.</summary>
    public sealed record ErroreIstantanea(int Stato,string Frase);
    /// <summary>The tolerance, in seconds, between the instant of a snapshot and the instants written in the archive (the clock of the computer moves, and the instant is cut to the second).</summary>
    public const int ToleranzaSecondi=300;

    /// <summary>
    /// v0.4.43 (SP-1, SP-2, SP-4) · Whether a snapshot given from outside (a text typed on the command line or in the address of the page) belongs to THIS archive as it is now: null if it does,
    /// otherwise the status and ONE sentence. It must be of this archive (a restore gives the archive a new identity), its instant must not be in the future (beyond the tolerance) nor
    /// before 2000, must agree with the ids (the reading with the cut id was received before the instant, the next one after it, within the tolerance), the register of discards must not
    /// have been pruned since, and the configuration and the model files must be the ones of the snapshot. «adesso» is the clock of the program; the two fingerprints are the ones of NOW.
    /// </summary>
    public ErroreIstantanea? Controlla(Istantanea i,DateTime adesso,string improntaConfigurazione,string improntaModelli)
    {
        if(i.AdessoUtc<Earliest)return new(400,"L'istante dell'istantanea è prima del 01.01.2000: non può essere quello di un rapporto di questo programma.");
        if(i.AdessoUtc>adesso.AddSeconds(ToleranzaSecondi))return new(400,"L'istante dell'istantanea è nel futuro (dopo l'ora di questo computer): un'istantanea non si può inventare, si prende da un rapporto già fatto.");
        using var c=Lettura();
        using var tx=c.BeginTransaction();
        var (id,reads,discards,minimum)=Stato(c,tx);
        if(!string.Equals(id,i.ArchivioId,StringComparison.Ordinal))
            return new(409,"L'istantanea è di un altro archivio, oppure questo archivio è stato ripristinato da una copia dopo che l'istantanea è stata presa (un ripristino dà all'archivio un'identità nuova).");
        if(i.UltimoIdLetture>reads||i.UltimoIdScarti>discards)
            return new(409,"L'istantanea è più recente di questo archivio: l'archivio ha meno letture di quante ne aveva l'istantanea.");
        string? Received(string table,string column,long idRow)
        {
            if(idRow<=0||!HaTabella(c,table,tx))return null;
            using var k=Cmd(c,tx,"SELECT "+column+" FROM "+table+" WHERE id=@p0",idRow);   // table and column are constants of this method
            return k.ExecuteScalar() as string;
        }
        if(Received("letture","ricevuta_utc",i.UltimoIdLetture) is string lastReceived&&TryUtc(lastReceived) is DateTime lr&&lr>i.AdessoUtc.AddSeconds(ToleranzaSecondi))
            return new(409,"L'istante dell'istantanea è prima del momento in cui è arrivata la lettura che porta il suo ultimo numero: i numeri e l'istante non vanno d'accordo, l'istantanea non è stata presa da questo archivio.");
        if(Received("letture","ricevuta_utc",i.UltimoIdLetture+1) is string nextReceived&&TryUtc(nextReceived) is DateTime nr&&nr<i.AdessoUtc.AddSeconds(-ToleranzaSecondi))
            return new(409,"L'istante dell'istantanea è dopo l'arrivo della lettura che segue il suo ultimo numero: i numeri e l'istante non vanno d'accordo, l'istantanea non è stata presa da questo archivio.");
        if(Received("scarti","ricevuto_utc",i.UltimoIdScarti) is string lastDiscard&&TryUtc(lastDiscard) is DateTime ld&&ld>i.AdessoUtc.AddSeconds(ToleranzaSecondi))
            return new(409,"L'istante dell'istantanea è prima dell'arrivo dell'ultimo scarto che porta il suo numero: i numeri e l'istante non vanno d'accordo, l'istantanea non è stata presa da questo archivio.");
        if(i.MinimoIdScarti>0&&(minimum==0||minimum>i.MinimoIdScarti))
            return new(409,"Il registro degli scarti è stato potato dopo l'istantanea (ne sono state tolte le righe più vecchie): lo stesso rapporto non si può rifare. Fare un rapporto nuovo.");
        bool cfg=!string.Equals(improntaConfigurazione,i.ImprontaConfigurazione,StringComparison.Ordinal),mod=!string.Equals(improntaModelli,i.ImprontaModelli,StringComparison.Ordinal);
        if(cfg||mod)
            return new(409,(cfg&&mod?"La configurazione dei sensori e i file dei modelli sono cambiati":cfg?"La configurazione dei sensori è cambiata":"Un file di modello è cambiato")+" dopo l'istantanea: lo stesso rapporto non si può rifare (avrebbe un contenuto diverso). Fare un rapporto nuovo.");
        return null;
    }
    private static DateTime? TryUtc(string s)=>DateTime.TryParseExact(s,Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var d)?d:null;

    /// <summary>
    /// VALID readings with «from» ≤ instant &lt; «to» in time order, preceded by the last VALID one before «from» (if any), and the counts of
    /// SUSPECT and REJECTED readings in the same period. One snapshot (a read transaction), read in blocks.
    /// </summary>
    public DatiSensore LeggiPeriodo(string code,DateTime from,DateTime to,CancellationToken ct=default,long massimo=MaxLettureAnalisi,Istantanea? istantanea=null)
    {
        string f=from.ToString(Iso,Inv),t=to.ToString(Iso,Inv);
        using var c=Lettura();
        using var tx=c.BeginTransaction();   // deferred: a stable snapshot under WAL
        ControllaQuantita(c,tx,code,f,t,massimo,ct,istantanea);
        var valid=new List<(DateTime Utc,long Milli)>();
        using(var k=Cmd(c,tx,"SELECT osservata_utc,valore_milli FROM letture WHERE codice=@p0 AND qualita='VALID' AND osservata_utc<@p1"+Taglio(istantanea,2)+" ORDER BY osservata_utc DESC LIMIT 1",Con(new object?[]{code,f},istantanea)))
        using(var r=k.ExecuteReader())if(r.Read())valid.Add((Utc(r.GetString(0)),r.GetInt64(1)));
        string after=f;bool inclusive=true;   // the first block includes «from» itself
        while(true)
        {
            ct.ThrowIfCancellationRequested();   // v0.4.34 · an abandoned request stops here (aspnet 1)
            int n=0;string lastSeen=after;
            using(var k=Cmd(c,tx,"SELECT osservata_utc,valore_milli FROM letture WHERE codice=@p0 AND qualita='VALID' AND osservata_utc<@p1 AND (osservata_utc>@p2 OR (@p3 AND osservata_utc=@p2))"+Taglio(istantanea,5)+" ORDER BY osservata_utc ASC LIMIT @p4",
                Con(new object?[]{code,t,after,inclusive?1:0,PerBlocco},istantanea)))
            using(var r=k.ExecuteReader())
                while(r.Read()){lastSeen=r.GetString(0);valid.Add((Utc(lastSeen),r.GetInt64(1)));n++;}
            if(n<PerBlocco)break;
            after=lastSeen;inclusive=false;
        }
        long suspect=0,rejected=0;
        using(var k=Cmd(c,tx,"SELECT qualita,COUNT(*) FROM letture WHERE codice=@p0 AND qualita<>'VALID' AND osservata_utc>=@p1 AND osservata_utc<@p2"+Taglio(istantanea,3)+" GROUP BY qualita",Con(new object?[]{code,f,t},istantanea)))
        using(var r=k.ExecuteReader())
            while(r.Read()){if(r.GetString(0)=="SUSPECT")suspect=r.GetInt64(1);else rejected=r.GetInt64(1);}
        // v0.4.34 (design 15.1) · how many of the VALID readings of the period have the instant of arrival / an unrecorded source (an archive that has no column yet: all unrecorded)
        long arrival=0,unknown=0;
        string src=ColonnaOraFonte(c,tx);
        using(var k=Cmd(c,tx,"SELECT "+src+",COUNT(*) FROM letture WHERE codice=@p0 AND qualita='VALID' AND osservata_utc>=@p1 AND osservata_utc<@p2"+Taglio(istantanea,3)+" GROUP BY 1",Con(new object?[]{code,f,t},istantanea)))
        using(var r=k.ExecuteReader())
            while(r.Read()){string v=r.GetString(0);long n=r.GetInt64(1);if(v=="ARRIVO")arrival+=n;else if(v!="SENSORE")unknown+=n;}
        return new DatiSensore(valid,suspect,rejected,arrival,unknown);
    }

    /// <summary>The column of the source of the instant, or an empty text on an archive that no v0.4.34 service has opened yet (a report must not write to it).</summary>
    private static string ColonnaOraFonte(SqliteConnection c,SqliteTransaction? tx=null)=>HaColonna(c,"letture","ora_fonte",tx)?"ora_fonte":"''";

    /// <summary>
    /// v0.4.34 (minacce M3, aspnet 1) · Refuses a period with more than «massimo» readings BEFORE loading anything. The count is read from the index alone
    /// (UNIQUE(codice, osservata_utc) covers it), so it is cheap even for millions of rows.
    /// </summary>
    private static void ControllaQuantita(SqliteConnection c,SqliteTransaction tx,string code,string f,string t,long massimo,CancellationToken ct,Istantanea? istantanea=null)
    {
        ct.ThrowIfCancellationRequested();
        long n=Scalar(c,tx,"SELECT COUNT(*) FROM letture WHERE codice=@p0 AND osservata_utc>=@p1 AND osservata_utc<@p2"+Taglio(istantanea,3),Con(new object?[]{code,f,t},istantanea))??0;
        if(n>massimo)throw new TroppeLettureException(n,massimo);
    }

    // ---------- reads for the analyses on excluded readings (v0.4.33) ----------
    /// <summary>The column of the reason, or an empty text on an archive of v0.4.32 that no service has opened yet (a report must not write to it).</summary>
    private static string ColonnaMotivo(SqliteConnection c,SqliteTransaction? tx=null)=>HaColonna(c,"letture","motivo",tx)?"motivo":"''";

    /// <summary>
    /// Readings of ANY quality with «from» ≤ instant &lt; «to» in time order, with the last reading of any quality and the last VALID one before «from»
    /// (each only if it exists). One snapshot, read in blocks.
    /// </summary>
    public DatiCompleti LeggiPeriodoCompleto(string code,DateTime from,DateTime to,CancellationToken ct=default,long massimo=MaxLettureAnalisi,Istantanea? istantanea=null)
    {
        string f=from.ToString(Iso,Inv),t=to.ToString(Iso,Inv);
        using var c=Lettura();
        using var tx=c.BeginTransaction();
        ControllaQuantita(c,tx,code,f,t,massimo,ct,istantanea);
        string m=ColonnaMotivo(c,tx),o=ColonnaOraFonte(c,tx);
        LetturaCompleta? Prior(bool validOnly)
        {
            using var k=Cmd(c,tx,"SELECT osservata_utc,valore_milli,qualita,"+m+","+o+" FROM letture WHERE codice=@p0 AND osservata_utc<@p1"+(validOnly?" AND qualita='VALID'":"")+Taglio(istantanea,2)+" ORDER BY osservata_utc DESC LIMIT 1",Con(new object?[]{code,f},istantanea));
            using var r=k.ExecuteReader();
            return r.Read()?new LetturaCompleta(Utc(r.GetString(0)),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4)):null;
        }
        var anyBefore=Prior(false);var validBefore=Prior(true);
        var list=new List<LetturaCompleta>();
        string after=f;bool inclusive=true;
        while(true)
        {
            ct.ThrowIfCancellationRequested();   // v0.4.34 · an abandoned request stops here (aspnet 1)
            int n=0;string lastSeen=after;
            using(var k=Cmd(c,tx,"SELECT osservata_utc,valore_milli,qualita,"+m+","+o+" FROM letture WHERE codice=@p0 AND osservata_utc<@p1 AND (osservata_utc>@p2 OR (@p3 AND osservata_utc=@p2))"+Taglio(istantanea,5)+" ORDER BY osservata_utc ASC LIMIT @p4",
                Con(new object?[]{code,t,after,inclusive?1:0,PerBlocco},istantanea)))
            using(var r=k.ExecuteReader())
                while(r.Read()){lastSeen=r.GetString(0);list.Add(new LetturaCompleta(Utc(lastSeen),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4)));n++;}
            if(n<PerBlocco)break;
            after=lastSeen;inclusive=false;
        }
        return new DatiCompleti(anyBefore,validBefore,list);
    }

    /// <summary>
    /// v0.4.34 (minacce M2) · Discards received in [from, to) counted per HOUR of arrival (UTC) and reason, grouped in SQL: the register (up to 200'000 rows) is never loaded
    /// row by row. A missing register (archive not opened by v0.4.33 yet): empty.
    /// </summary>
    public List<(DateTime OraUtc,string Motivo,long Numero)> LeggiScartiPerOra(DateTime from,DateTime to,CancellationToken ct=default,Istantanea? istantanea=null)
    {
        var list=new List<(DateTime,string,long)>();
        using var c=Lettura();
        if(!HaTabella(c,"scarti"))return list;
        ct.ThrowIfCancellationRequested();
        using var k=Cmd(c,null,"SELECT substr(ricevuto_utc,1,13),motivo,COUNT(*) FROM scarti WHERE ricevuto_utc>=@p0 AND ricevuto_utc<@p1"+TaglioScarti(istantanea,2)+" GROUP BY 1,2 ORDER BY 1,2",ConScarti(new object?[]{from.ToString(Iso,Inv),to.ToString(Iso,Inv)},istantanea));
        using var r=k.ExecuteReader();
        while(r.Read())list.Add((Utc(r.GetString(0)+":00:00Z"),r.GetString(1),r.GetInt64(2)));
        return list;
    }

    /// <summary>The newest discards of [from, to) with their content, newest first, at most «limit» (the caller keeps it ≤ 200).</summary>
    public List<RigaScarto> ElencoScarti(DateTime from,DateTime to,int limit,Istantanea? istantanea=null)
    {
        var list=new List<RigaScarto>();
        using var c=Lettura();
        if(!HaTabella(c,"scarti"))return list;
        using var k=Cmd(c,null,"SELECT id,ricevuto_utc,indirizzo,motivo,contenuto FROM scarti WHERE ricevuto_utc>=@p0 AND ricevuto_utc<@p1"+TaglioScarti(istantanea,3)+" ORDER BY id DESC LIMIT @p2",ConScarti(new object?[]{from.ToString(Iso,Inv),to.ToString(Iso,Inv),limit},istantanea));
        using var r=k.ExecuteReader();
        while(r.Read())list.Add(new RigaScarto(r.GetInt64(0),Utc(r.GetString(1)),r.GetString(2),r.GetString(3),r.GetString(4)));
        return list;
    }

    /// <summary>Milli-units as a decimal string with a point and at most three decimals ("812.5").</summary>
    public static string Decimale(long milli)
    {
        bool neg=milli<0;ulong a=neg?(ulong)(-(milli+1))+1UL:(ulong)milli;
        ulong whole=a/1000,frac=a%1000;
        string s=whole.ToString(Inv);
        if(frac!=0)s+="."+frac.ToString("000",Inv).TrimEnd('0');
        return neg?"-"+s:s;
    }
}
