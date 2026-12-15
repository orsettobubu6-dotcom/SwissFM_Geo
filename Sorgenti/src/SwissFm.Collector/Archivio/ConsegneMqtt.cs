using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SwissFm.Collector.ArchivioDati;

// A packet number is meaningful only inside this broker session. A producer ID
// instead survives session changes and is qualified by source AND topic.
internal readonly record struct ConsegnaMqtt(ushort Numero,bool Dup,bool Retained,bool SessioneNota);

public sealed partial class Archivio
{
    // The ordinary path creates no DEV tables and never enables the experimental spool.
    private const string ChiaveSessione="mqtt.v1.sessione";
    private const string Slot="mqtt.v1.slot.";
    private const string Evento="mqtt.v1.evento.";
    private const string Anomalia="mqtt.v1.quarantena.";
    /// <summary>REV5 · Producer IDs the ordinary ledger may hold; beyond, new identified events stay unacknowledged (no automatic expiry).</summary>
    // R0 REV11 · «no automatic expiry» held until REV10: receipts now expire by age (below); the limit and what happens when it is reached are unchanged.
    public const int LimiteRicevuteOrdinarie=100000;
    private const int LimiteRicevute=LimiteRicevuteOrdinarie;
    /// <summary>REV6 · From this share of the limit the page warns in advance (G02-C05, G09-C08), long before acknowledgements stop.</summary>
    public const int SogliaAllertaRicevutePercento=80;
    // R0 REV11 · Receipts expire by age. The age is NOT wall-clock time: it is measured on the ledger's own clock, which advances only while
    // QoS 1 deliveries are being processed and by at most PassoMassimoOrologioSecondi per delivery. Time spent with the program stopped (or with
    // nothing arriving) therefore does not age a receipt: after a long stop the broker's redeliveries still find the receipts of the messages
    // that were in flight. A receipt is never removed earlier than N real days after it was written; it may be removed later.
    public const int ConservazioneRicevutePredefinitaGiorni=30;
    public const int ConservazioneRicevuteMassimaGiorni=3650;
    /// <summary>R0 REV11 · Receipts removed at most by one write transaction (bounded work per message).</summary>
    public const int LottoScadenzaRicevute=200;
    /// <summary>R0 REV11 · The ledger clock advances at most this much per delivery (less than the shortest retention, one day).</summary>
    public const int PassoMassimoOrologioSecondi=3600;
    private const string ChiaveOrologio="mqtt.v1.orologio";
    private const string ChiaveSenzaIdentita="mqtt.v1.senza_identita";
    private int conservazioneRicevuteGiorni=ConservazioneRicevutePredefinitaGiorni;
    /// <summary>R0 REV11 · After how many days (of the ledger clock) a receipt may be removed. From the configuration; 1 to 3650.</summary>
    public int ConservazioneRicevuteGiorni
    {
        get=>Volatile.Read(ref conservazioneRicevuteGiorni);
        set{if(value<1||value>ConservazioneRicevuteMassimaGiorni)throw new ArgumentOutOfRangeException(nameof(value));Volatile.Write(ref conservazioneRicevuteGiorni,value);}
    }

    private static string Impronta(params string[] parts)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));

    // REV7 · The ordinary MQTT delivery state (session, packet slots, receipts, quarantine, counters) lives in its OWN table, not in
    // archivio_meta: the logical backup v1 counts exactly one row of archivio_meta (the identity) and must keep doing so. The table is
    // created only when an MQTT session is opened or a QoS 1 delivery is recorded, never by Apri(): the static schema is unchanged.
    // It is not part of the logical hash v1 (like «ripristini»); the copy is a copy of the file, so it travels with it, consistent
    // with the readings of the same snapshot.
    // R0 REV11 · The backup covers it with a second fingerprint, «stato consegne v1» (Copia.CalcolaConsegne), recorded next to the v1 hash in the reference file.
    internal const string TabellaConsegne="consegne_mqtt";
    internal const string SchemaConsegne="CREATE TABLE IF NOT EXISTS consegne_mqtt(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL) WITHOUT ROWID";
    private SqliteConnection? consegnePronte;   // the connection on which the table was ensured (a new connection ensures again)
    private void AssicuraConsegne(SqliteConnection c,SqliteTransaction tx)
    {
        if(ReferenceEquals(consegnePronte,c))return;
        Exec(c,tx,SchemaConsegne);
        // An archive written by REV5 or REV6 kept these keys in archivio_meta: moved once, in this same transaction.
        if(Exists(c,tx,"SELECT 1 FROM archivio_meta WHERE chiave GLOB 'mqtt.v1.*' LIMIT 1"))
        {
            Exec(c,tx,"INSERT OR IGNORE INTO consegne_mqtt(chiave,valore) SELECT chiave,valore FROM archivio_meta WHERE chiave GLOB 'mqtt.v1.*'");
            Exec(c,tx,"DELETE FROM archivio_meta WHERE chiave GLOB 'mqtt.v1.*'");
        }
        // R0 REV11 · The age of a receipt: a nullable column added to the table (REV7 to REV10 archives have none; a fresh table gets it the
        // same way, so every archive has the same schema). Only receipts carry a value. Receipts found without one (older revisions, or an
        // older program that used this archive in between) get the present ledger clock: they expire N days from now, never earlier.
        if(!Exists(c,tx,"SELECT 1 FROM pragma_table_info('consegne_mqtt') WHERE name='registrata_s'"))
            Exec(c,tx,"ALTER TABLE consegne_mqtt ADD COLUMN registrata_s INTEGER");
        Exec(c,tx,"CREATE INDEX IF NOT EXISTS consegne_mqtt_registrata ON consegne_mqtt(registrata_s) WHERE registrata_s IS NOT NULL");
        Exec(c,tx,"UPDATE consegne_mqtt SET registrata_s=@p0 WHERE registrata_s IS NULL AND chiave GLOB 'mqtt.v1.evento.*'",OrologioRicevute(c,tx).Secondi);
        consegnePronte=c;
    }
    /// <summary>REV7 · True when the ordinary ledger holds anything, in its table or (REV5/REV6 archive not yet migrated) in archivio_meta.</summary>
    private static bool HaConsegneOrdinarie(SqliteConnection c,SqliteTransaction? tx)=>
        (HaTabella(c,TabellaConsegne,tx)&&Exists(c,tx,"SELECT 1 FROM consegne_mqtt LIMIT 1"))||
        Exists(c,tx,"SELECT 1 FROM archivio_meta WHERE chiave GLOB 'mqtt.v1.*' LIMIT 1");

    private static string? Meta(SqliteConnection c,SqliteTransaction tx,string key)
    {
        using var q=Cmd(c,tx,"SELECT valore FROM consegne_mqtt WHERE chiave=@p0",key);
        return q.ExecuteScalar() as string;
    }
    private static void ScriviMeta(SqliteConnection c,SqliteTransaction tx,string key,string value)=>
        Exec(c,tx,"INSERT INTO consegne_mqtt(chiave,valore) VALUES(@p0,@p1) ON CONFLICT(chiave) DO UPDATE SET valore=excluded.valore",key,value);

    // R0 REV11 · The ledger clock: «seconds of observed activity|wall-clock second last seen», one row.
    private static (long Secondi,long Visto) OrologioRicevute(SqliteConnection c,SqliteTransaction tx)
    {
        string? saved=Meta(c,tx,ChiaveOrologio);
        int bar=saved?.IndexOf('|')??-1;
        if(bar>0&&long.TryParse(saved!.AsSpan(0,bar),System.Globalization.NumberStyles.None,Inv,out long s)&&
            long.TryParse(saved.AsSpan(bar+1),System.Globalization.NumberStyles.None,Inv,out long v))return (s,v);
        return (0,-1);
    }
    // R0 REV11 · Advances the ledger clock to «now»: by the real time elapsed since the previous delivery, at most one step. A wall clock set
    // back advances nothing; one set far ahead advances one step. Returns the ledger clock.
    private static long AvanzaOrologio(SqliteConnection c,SqliteTransaction tx,DateTime now)
    {
        var (seconds,seen)=OrologioRicevute(c,tx);
        long t=now.Ticks/TimeSpan.TicksPerSecond;
        if(t==seen)return seconds;
        if(seen>=0)seconds+=Math.Clamp(t-seen,0,PassoMassimoOrologioSecondi);
        ScriviMeta(c,tx,ChiaveOrologio,seconds.ToString(Inv)+"|"+t.ToString(Inv));
        return seconds;
    }
    // R0 REV11 · Removes the receipts older than the retention, oldest first, at most one batch; the use counter follows exactly.
    private int ScadiRicevute(SqliteConnection c,SqliteTransaction tx,long clock)
    {
        long before=clock-ConservazioneRicevuteGiorni*86400L;
        if(before<=0)return 0;
        int removed=Exec(c,tx,"DELETE FROM consegne_mqtt WHERE chiave IN(SELECT chiave FROM consegne_mqtt WHERE registrata_s IS NOT NULL AND registrata_s<@p0 ORDER BY registrata_s LIMIT @p1)",before,LottoScadenzaRicevute);
        if(removed>0)
        {
            long used=Meta(c,tx,"mqtt.v1.ricevute") is string saved&&long.TryParse(saved,System.Globalization.NumberStyles.None,Inv,out long n)?n:0;
            ScriviMeta(c,tx,"mqtt.v1.ricevute",Math.Max(0,used-removed).ToString(Inv));
        }
        return removed;
    }
    // R0 REV11 · A full ledger refuses the write as a whole (rollback), which would also undo the advance of the clock and the expiry made in
    // that transaction: nothing would ever expire while acknowledgements are held. So, after the refusal, the clock and one batch of expiry
    // are committed on their own; the held message is tried again shortly and passes as soon as there is room.
    private void ScadiDopoRifiuto(DateTime now)
    {
        var c=Writer();
        using var tx=c.BeginTransaction(deferred:false);
        AssicuraConsegne(c,tx);
        ScadiRicevute(c,tx,AvanzaOrologio(c,tx,now));
        tx.Commit();
    }

    internal bool ApriSessioneMqtt(string host,int port,bool tls,string client,bool resumed)
    {
        string scope=Impronta(Identificativo,host,port.ToString(Inv),tls?"tls":"tcp",client);
        lock(gate)
        {
            var c=Writer();
            using var tx=c.BeginTransaction(deferred:false);
            AssicuraConsegne(c,tx);
            bool known=Meta(c,tx,ChiaveSessione)==scope;
            if(!resumed||!known)
            {
                // The archive may have been restored, or the broker/client changed.
                // A resumed session never observed from its start is not evidence
                // that an anonymous message has not already been processed.
                Exec(c,tx,"DELETE FROM consegne_mqtt WHERE chiave GLOB @p0",Slot+"*");
                ScriviMeta(c,tx,ChiaveSessione,resumed?"sconosciuta":scope);
            }
            tx.Commit();
            return !resumed||known;
        }
    }

    // At most one slot per 16-bit QoS 1 packet number. Non-DUP always starts a
    // new delivery, even for identical bytes. A commit and its slot are atomic.
    private static bool GiaConsegnata(SqliteConnection c,SqliteTransaction tx,ConsegnaMqtt m,
        string topic,byte[] bytes,ref bool repeat)
    {
        if(m.Numero==0||!m.SessioneNota||m.Retained)return false;
        string key=Slot+m.Numero.ToString(Inv);
        string digest=Impronta(topic,Convert.ToHexString(SHA256.HashData(bytes)));
        if(m.Dup&&Meta(c,tx,key)==digest)return true;
        ScriviMeta(c,tx,key,digest);
        if(m.Dup)repeat=false;
        return false;
    }

    private static void IncrementaQuota(SqliteConnection c,SqliteTransaction tx,string key,long amount,long maximum)
    {
        string? saved=Meta(c,tx,key);
        long used=saved is null?0:long.Parse(saved,Inv);
        if(used<0||amount>maximum-used)throw new SpoolSaturoException();
        ScriviMeta(c,tx,key,(used+amount).ToString(Inv));
    }

    private EsitoMessaggio Isola(SqliteConnection c,SqliteTransaction tx,string key,string reason,
        string topic,byte[] bytes,string received)
    {
        if(Meta(c,tx,key) is null)
        {
            string record=JsonSerializer.Serialize(new{motivo=reason,indirizzo=topic,ricevuta=received,contenuto=bytes});
            IncrementaQuota(c,tx,"mqtt.v1.anomalie",1,10000);
            IncrementaQuota(c,tx,"mqtt.v1.bytes",Encoding.UTF8.GetByteCount(record)+key.Length,LimiteSpoolBytes);
            ScriviMeta(c,tx,key,record);
            Scarta(c,tx,received,topic,"ILLEGGIBILE",reason);
        }
        return new EsitoMessaggio(1,0,0,0,1,0);
    }

    private EsitoMessaggio? AmmettiOrdinaria(SqliteConnection c,SqliteTransaction tx,ConsegnaMqtt m,
        string topic,byte[] bytes,string received,DateTime now,ref bool repeat,out (string Key,string Sha)? receipt,out bool anonymous)
    {
        receipt=null;anonymous=false;
        AssicuraConsegne(c,tx);
        long clock=AvanzaOrologio(c,tx,now);
        (string Sorgente,string Id)? id;
        try{id=IdentitaProduttore(bytes);}
        catch(InvalidDataException)
        {
            string invalid=Impronta(topic,Convert.ToHexString(SHA256.HashData(bytes)));
            return Isola(c,tx,Anomalia+invalid,"Identità MQTT non valida",topic,bytes,received);
        }
        if(id is not { } producer)
        {
            ScadiRicevute(c,tx,clock);
            if(GiaConsegnata(c,tx,m,topic,bytes,ref repeat))return new EsitoMessaggio(1,0,1,0,0,0);
            anonymous=!m.Retained;
            return null;
        }
        string key=Evento+Impronta(producer.Sorgente,topic,producer.Id);
        string sha=Convert.ToHexString(SHA256.HashData(bytes));
        string? saved=Meta(c,tx,key);
        // R0 REV11 · Expiry after the receipt of THIS event was looked up (its own redelivery is always recognised) and before the quota is
        // checked (a full ledger makes room in the same transaction).
        ScadiRicevute(c,tx,clock);
        if(saved==sha)return new EsitoMessaggio(1,0,1,0,0,0);
        if(saved is not null)
            return Isola(c,tx,Anomalia+Impronta(key,sha),"Conflitto di identità MQTT",topic,bytes,received);
        // RETAIN still needs a sensor timestamp. Never consume a producer ID
        // solely because a retained copy without a clock was discarded.
        if(m.Retained)receipt=(key,sha);
        else
        {
            SalvaRicevuta(c,tx,key,sha);
            repeat=false;
        }
        return null;
    }

    private static void SalvaRicevuta(SqliteConnection c,SqliteTransaction tx,string key,string sha)
    {
        IncrementaQuota(c,tx,"mqtt.v1.ricevute",1,LimiteRicevute);
        Exec(c,tx,"INSERT INTO consegne_mqtt(chiave,valore,registrata_s) VALUES(@p0,@p1,@p2) ON CONFLICT(chiave) DO UPDATE SET valore=excluded.valore,registrata_s=excluded.registrata_s",key,sha,OrologioRicevute(c,tx).Secondi);
    }
    // R0 REV11 · One more QoS 1 message accepted without producer ID and without a time in its content (see StatoRicevute.SenzaIdentitaNeOra).
    private static void ContaSenzaIdentitaNeOra(SqliteConnection c,SqliteTransaction tx)
    {
        long n=Meta(c,tx,ChiaveSenzaIdentita) is string saved&&long.TryParse(saved,System.Globalization.NumberStyles.None,Inv,out long k)?k:0;
        if(n<long.MaxValue)ScriviMeta(c,tx,ChiaveSenzaIdentita,(n+1).ToString(Inv));
    }

    /// <summary>REV6 · Use of the ordinary receipt ledger. Read only: on an archive that never used it, nothing is created.</summary>
    // R0 REV11 · plus the retention in days and the number of QoS 1 messages processed without producer ID and without a time in the content
    // (for those an identical repeat cannot be told apart from a redelivery: the known limit, made visible, not a refusal).
    public readonly record struct StatoRicevute(long Usate,long Limite,bool Allerta,int ConservazioneGiorni=ConservazioneRicevutePredefinitaGiorni,long SenzaIdentitaNeOra=0);
    public StatoRicevute StatoRicevuteMqtt()
    {
        lock(gate)
        {
            var c=Writer();
            // Not migrated yet (REV5/REV6 archive before its first session): the counter is still in archivio_meta.
            string from=HaTabella(c,TabellaConsegne)&&Exists(c,null,"SELECT 1 FROM consegne_mqtt WHERE chiave='mqtt.v1.ricevute'")?TabellaConsegne:"archivio_meta";
            using var q=Cmd(c,null,"SELECT valore FROM "+from+" WHERE chiave='mqtt.v1.ricevute'");
            long used=q.ExecuteScalar() is string saved&&long.TryParse(saved,System.Globalization.NumberStyles.None,Inv,out long n)?n:0;
            using var qa=Cmd(c,null,"SELECT valore FROM "+(HaTabella(c,TabellaConsegne)?TabellaConsegne:"archivio_meta")+" WHERE chiave=@p0",ChiaveSenzaIdentita);   // R0 REV11 · written only by this revision: never left in archivio_meta
            long anonymous=qa.ExecuteScalar() is string sa&&long.TryParse(sa,System.Globalization.NumberStyles.None,Inv,out long na)?na:0;
            return new StatoRicevute(used,LimiteRicevute,used*100>=(long)LimiteRicevute*SogliaAllertaRicevutePercento,ConservazioneRicevuteGiorni,anonymous);
        }
    }

    internal EsitoMessaggio RegistraQos1(string topic,byte[] bytes,DateTime received,ConsegnaMqtt m,
        string? note,DateTime? connected)=>
        RegistraCore(topic,bytes,received,m.Dup||m.Retained,note,connected,null,m);
}
