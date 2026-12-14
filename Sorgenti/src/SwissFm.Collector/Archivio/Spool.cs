using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Text;
using System.Security.Cryptography;

namespace SwissFm.Collector.ArchivioDati;

public sealed class SpoolSaturoException():InvalidOperationException("Spool telemetrico saturo: conferma MQTT sospesa.") { }

public enum EsitoAccodamento { Accodato, DuplicatoIdentico, ConflittoIdentita, IdentitaNonValida }

public sealed partial class Archivio
{
    // Experimental G02: same SQLite database and transaction as readings; the row is removed only when the processing commits.
    internal const string SchemaSpool="""
        CREATE TABLE IF NOT EXISTS spool_mqtt_dev(
          id INTEGER PRIMARY KEY AUTOINCREMENT, evento_id TEXT NOT NULL UNIQUE,
          topic TEXT NOT NULL, payload BLOB NOT NULL, ricevuta_ticks INTEGER NOT NULL,
          ripetuta INTEGER NOT NULL CHECK(ripetuta IN (0,1)), nota TEXT,
          collegato_ticks INTEGER, sensori_json TEXT NOT NULL, bytes INTEGER NOT NULL CHECK(bytes>0))
        """;
    internal const string SchemaConflitti="""
        CREATE TABLE IF NOT EXISTS conflitti_letture(
          id INTEGER PRIMARY KEY, evento_id TEXT NOT NULL, codice TEXT NOT NULL,
          osservata_utc TEXT NOT NULL, ricevuta_utc TEXT NOT NULL,
          valore_originale_milli INTEGER NOT NULL, valore_ricevuto_milli INTEGER NOT NULL)
        """;
    internal const string SchemaRicevute="""
        CREATE TABLE IF NOT EXISTS ricevute_mqtt_dev(
          sorgente TEXT NOT NULL, topic TEXT NOT NULL, id_produttore TEXT NOT NULL,
          sha_payload TEXT NOT NULL, evento_locale TEXT NOT NULL, ricevuta_ticks INTEGER NOT NULL,
          PRIMARY KEY(sorgente,topic,id_produttore)) WITHOUT ROWID
        """;
    internal const string SchemaConflittiIdentita="""
        CREATE TABLE IF NOT EXISTS conflitti_identita_mqtt_dev(
          sorgente TEXT NOT NULL, topic TEXT NOT NULL, id_produttore TEXT NOT NULL,
          sha_payload TEXT NOT NULL, payload BLOB NOT NULL, ricevuta_ticks INTEGER NOT NULL,
          PRIMARY KEY(sorgente,topic,id_produttore,sha_payload)) WITHOUT ROWID
        """;
    internal const string SchemaIdentitaNonValide="""
        CREATE TABLE IF NOT EXISTS identita_non_valide_mqtt_dev(
          topic TEXT NOT NULL, sha_payload TEXT NOT NULL, payload BLOB NOT NULL,
          ricevuta_ticks INTEGER NOT NULL, PRIMARY KEY(topic,sha_payload)) WITHOUT ROWID
        """;
    // Opt-in envelope: IDs are asserted by the producer and must never be reused in its namespace.
    // No inference from the MQTT packet ID or from equal values.
    private static (string Sorgente,string Id)? IdentitaProduttore(byte[] payload)
    {
        JsonDocument doc;
        try{doc=JsonDocument.Parse(payload,new JsonDocumentOptions{MaxDepth=8});}
        catch(JsonException){return null;} // historical parser will classify unreadable data
        using(doc)
        {
            if(doc.RootElement.ValueKind!=JsonValueKind.Object||!doc.RootElement.TryGetProperty("swissfm_event_v1",out var id))return null;
            static bool Valido(string? s)=>s is {Length:>0 and <=128}&&s.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.' or ':');
            if(doc.RootElement.EnumerateObject().Count(x=>x.NameEquals("swissfm_event_v1"))!=1||id.ValueKind!=JsonValueKind.Object||id.EnumerateObject().Count()!=2||
                !id.TryGetProperty("source",out var src)||src.ValueKind!=JsonValueKind.String||
                !id.TryGetProperty("id",out var evt)||evt.ValueKind!=JsonValueKind.String||
                !Valido(src.GetString())||!Valido(evt.GetString()))throw new InvalidDataException("Identità produttore non valida: evento non confermato.");
            return (src.GetString()!,evt.GetString()!);
        }
    }
    public const long LimiteSpoolBytes=64L*1024*1024;
    public const int LimiteSpoolEventi=10000;
    // Only fields actually read by RegistraCore. Capture them at durable admission, not on replay.
    private sealed record SensoreSpool(string Codice,string Indirizzo,string Valore,string Unita,string Tipo,int IntervalloMinimo,decimal? RisoluzioneEsatta=null)
    {
        public Sensore Ricostruisci()=>new Sensore(Codice,Codice,Indirizzo,Valore,Unita,Tipo,IntervalloMinimo){RisoluzioneEsatta=RisoluzioneEsatta};
    }
    private sealed record VoceSpool(long Id,string EventoId,string Topic,byte[] Payload,DateTime Ricevuta,bool Ripetuta,string? Nota,DateTime? Collegato,SensoreSpool[] Sensori);
    // Persistent marker: the legacy backup/restore contract cannot qualify an archive that has accepted durable messages.
    internal const string ChiaveSpoolDurevole="spool_durevole_sperimentale_v1";
    internal static bool ArchivioDurevole(SqliteConnection c,SqliteTransaction? tx)
    {
        bool Tabella(string nome)=>Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",nome);
        return (Tabella("archivio_meta")&&Exists(c,tx,"SELECT 1 FROM archivio_meta WHERE chiave=@p0",ChiaveSpoolDurevole))||
            (Tabella("spool_mqtt_dev")&&Exists(c,tx,"SELECT 1 FROM spool_mqtt_dev LIMIT 1"))||
            (Tabella("conflitti_letture")&&Exists(c,tx,"SELECT 1 FROM conflitti_letture LIMIT 1"))||
            (Tabella("ricevute_mqtt_dev")&&Exists(c,tx,"SELECT 1 FROM ricevute_mqtt_dev LIMIT 1"))||
            (Tabella("conflitti_identita_mqtt_dev")&&Exists(c,tx,"SELECT 1 FROM conflitti_identita_mqtt_dev LIMIT 1"))||
            (Tabella("identita_non_valide_mqtt_dev")&&Exists(c,tx,"SELECT 1 FROM identita_non_valide_mqtt_dev LIMIT 1"));
    }
    public bool HaUsatoSpoolDurevole(){lock(gate){return ArchivioDurevole(Writer(),null);}}
    private static void EnsureSpoolSchema(SqliteConnection c,SqliteTransaction tx)
    {
        // Do not switch an active ordinary ledger to a second, unrelated store.
        // This guard precedes DEV DDL and runs inside the admission transaction.
        if(!Exists(c,tx,"SELECT 1 FROM archivio_meta WHERE chiave=@p0",ChiaveSpoolDurevole)&&
           Exists(c,tx,"SELECT 1 FROM archivio_meta WHERE chiave GLOB 'mqtt.v1.*' LIMIT 1"))
            throw new InvalidOperationException("Ricevute MQTT ordinarie presenti. Per la modalità sperimentale serve un archivio separato.");
        foreach(var ddl in new[]{SchemaSpool,SchemaRicevute,SchemaConflittiIdentita,SchemaIdentitaNonValide,SchemaConflitti})Exec(c,tx,ddl);
    }
    public void AbilitaSpoolDurevole()
    {
        lock(gate)
        {
            var c=Writer();using var tx=c.BeginTransaction(deferred:false);
            EnsureSpoolSchema(c,tx);
            Exec(c,tx,"INSERT OR IGNORE INTO archivio_meta(chiave,valore) VALUES(@p0,'1')",ChiaveSpoolDurevole);
            tx.Commit();
        }
    }
    public long NumeroConflittiIdentita(){lock(gate){return Scalar(Writer(),null,"SELECT count(*) FROM conflitti_identita_mqtt_dev")??0;}}
    public long NumeroIdentitaNonValide(){lock(gate){return Scalar(Writer(),null,"SELECT count(*) FROM identita_non_valide_mqtt_dev")??0;}}
    public int NumeroSpool(){lock(gate){return checked((int)(Scalar(Writer(),null,"SELECT count(*) FROM spool_mqtt_dev")??0));}}
    public EsitoAccodamento AccodaDurevole(string topic,byte[] payload,DateTime received,bool repeat,string? note,DateTime? connectedUtc)
        =>AccodaDurevoleCore(topic,payload,received,repeat,note,connectedUtc,false);

    public EsitoAccodamento AccodaDurevoleCore(string topic,byte[] payload,DateTime received,bool repeat,string? note,DateTime? connectedUtc,bool protocolDupWithoutRetain)
        =>AccodaTrasporto(topic,payload,received,repeat,note,connectedUtc,protocolDupWithoutRetain,null);

    internal EsitoAccodamento AccodaTrasporto(string topic,byte[] payload,DateTime received,bool repeat,string? note,
        DateTime? connectedUtc,bool protocolDupWithoutRetain,ConsegnaMqtt? mqtt)
    {
        if(received.Kind!=DateTimeKind.Utc||(connectedUtc is DateTime dt&&dt.Kind!=DateTimeKind.Utc))throw new ArgumentException("Attesi timestamp UTC.");
        if(payload.Length>LivePayloadLimit||topic.Length>65535)throw new ArgumentException("Messaggio troppo grande per lo spool.");
        (string Sorgente,string Id)? identita;
        try{identita=IdentitaProduttore(payload);}
        catch(InvalidDataException)
        {
            // An explicitly malformed identity must never enter the measurements. ACK only after durable quarantine.
            lock(gate)
            {
                var c=Writer();using var tx=c.BeginTransaction(deferred:false);
                if(!HaTabella(c,"spool_mqtt_dev",tx))EnsureSpoolSchema(c,tx);
                string sha=Convert.ToHexString(SHA256.HashData(payload));
                if(!Exists(c,tx,"SELECT 1 FROM identita_non_valide_mqtt_dev WHERE topic=@p0 AND sha_payload=@p1",topic,sha))
                {
                    if((Scalar(c,tx,"SELECT count(*) FROM identita_non_valide_mqtt_dev")??0)>=10000||
                        (Scalar(c,tx,"SELECT coalesce(sum(length(payload)+length(CAST(topic AS BLOB))),0) FROM identita_non_valide_mqtt_dev")??0)>LimiteSpoolBytes-payload.Length-Encoding.UTF8.GetByteCount(topic))throw new SpoolSaturoException();
                    Exec(c,tx,"INSERT INTO identita_non_valide_mqtt_dev VALUES(@p0,@p1,@p2,@p3)",topic,sha,payload,received.Ticks);
                }
                Exec(c,tx,"INSERT OR IGNORE INTO archivio_meta(chiave,valore) VALUES(@p0,'1')",ChiaveSpoolDurevole);
                tx.Commit();return EsitoAccodamento.IdentitaNonValida;
            }
        }
        lock(gate)
        {
            var sensori=byTopic.GetValueOrDefault(topic)?.Select(s=>new SensoreSpool(s.Codice,s.Indirizzo,s.Valore,s.Unita,s.Tipo,s.IntervalloMinimo,s.RisoluzioneEsatta)).ToArray()??[];
            string json=JsonSerializer.Serialize(sensori);
            long bytes=128L+payload.Length+Encoding.UTF8.GetByteCount(topic)+Encoding.UTF8.GetByteCount(json)+(note is null?0:Encoding.UTF8.GetByteCount(note));
            var c=Writer();using var tx=c.BeginTransaction(deferred:false);
            if(!HaTabella(c,"spool_mqtt_dev",tx))EnsureSpoolSchema(c,tx);
            if(identita is null&&mqtt is { } delivery&&GiaConsegnata(c,tx,delivery,topic,payload,ref repeat))
            {
                tx.Commit();
                return EsitoAccodamento.DuplicatoIdentico;
            }
            string locale=Guid.NewGuid().ToString("D");
            if(identita is { } ident)
            {
                string sha=Convert.ToHexString(SHA256.HashData(payload));
                string? precedente;
                using(var q=Cmd(c,tx,"SELECT sha_payload FROM ricevute_mqtt_dev WHERE sorgente=@p0 AND topic=@p1 AND id_produttore=@p2",ident.Sorgente,topic,ident.Id))precedente=q.ExecuteScalar() as string;
                if(precedente is not null)
                {
                    if(precedente==sha){tx.Commit();return EsitoAccodamento.DuplicatoIdentico;}
                    if(!Exists(c,tx,"SELECT 1 FROM conflitti_identita_mqtt_dev WHERE sorgente=@p0 AND topic=@p1 AND id_produttore=@p2 AND sha_payload=@p3",ident.Sorgente,topic,ident.Id,sha))
                    {
                        if((Scalar(c,tx,"SELECT count(*) FROM conflitti_identita_mqtt_dev")??0)>=10000||
                            (Scalar(c,tx,"SELECT coalesce(sum(length(payload)),0) FROM conflitti_identita_mqtt_dev")??0)>LimiteSpoolBytes-payload.Length)throw new SpoolSaturoException();
                        Exec(c,tx,"INSERT INTO conflitti_identita_mqtt_dev VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",ident.Sorgente,topic,ident.Id,sha,payload,received.Ticks);
                    }
                    tx.Commit();return EsitoAccodamento.ConflittoIdentita;
                }
                // Never silently expire the ledger: when full, backpressure until a retention policy is qualified.
                if((Scalar(c,tx,"SELECT count(*) FROM ricevute_mqtt_dev")??0)>=100000)throw new SpoolSaturoException();
                Exec(c,tx,"INSERT INTO ricevute_mqtt_dev VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",ident.Sorgente,topic,ident.Id,sha,locale,received.Ticks);
            }
            if((Scalar(c,tx,"SELECT count(*) FROM spool_mqtt_dev")??0)>=LimiteSpoolEventi||
               (Scalar(c,tx,"SELECT coalesce(sum(bytes),0) FROM spool_mqtt_dev")??0)>LimiteSpoolBytes-bytes)throw new SpoolSaturoException();
            Exec(c,tx,"INSERT OR IGNORE INTO archivio_meta(chiave,valore) VALUES(@p0,'1')",ChiaveSpoolDurevole);
            Exec(c,tx,"INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,nota,collegato_ticks,sensori_json,bytes) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                // A first admission with a stable producer ID is not a replay of a committed receipt.
                // RETAIN and anonymous DUP keep the conservative historical policy.
                locale,topic,payload,received.Ticks,(repeat&&!(protocolDupWithoutRetain&&identita is not null))?1:0,note,connectedUtc?.Ticks,json,bytes);
            tx.Commit(); // synchronous=FULL configured by Writer(); no ACK before this return
            return EsitoAccodamento.Accodato;
        }
    }
    private const int LivePayloadLimit=SwissFm.Application.LiveTelemetryService.MaxPayloadBytes;
    public EsitoMessaggio? ElaboraPrimoSpool()
    {
        lock(gate)
        {
            VoceSpool voce;
            using(var cmd=Cmd(Writer(),null,"SELECT id,evento_id,topic,payload,ricevuta_ticks,ripetuta,nota,collegato_ticks,sensori_json FROM spool_mqtt_dev ORDER BY id LIMIT 1"))
            using(var r=cmd.ExecuteReader())
            {
                if(!r.Read())return null;
                voce=new(r.GetInt64(0),r.GetString(1),r.GetString(2),(byte[])r.GetValue(3),new DateTime(r.GetInt64(4),DateTimeKind.Utc),r.GetInt64(5)!=0,
                    r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:new DateTime(r.GetInt64(7),DateTimeKind.Utc),
                    JsonSerializer.Deserialize<SensoreSpool[]>(r.GetString(8))??throw new InvalidDataException("Mappa spool assente."));
            }
            return RegistraCore(voce.Topic,voce.Payload,voce.Ricevuta,voce.Ripetuta,voce.Nota,voce.Collegato,voce);
        }
    }
    private static void CompletaSpool(SqliteConnection c,SqliteTransaction tx,VoceSpool? voce)
    {
        if(voce is not null&&Exec(c,tx,"DELETE FROM spool_mqtt_dev WHERE id=@p0 AND evento_id=@p1",voce.Id,voce.EventoId)!=1)
            throw new InvalidDataException("Voce spool non trovata: transazione annullata.");
    }
}
