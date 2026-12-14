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
    // archivio_meta is already part of the logical backup, including unknown keys.
    // The ordinary path creates no DEV tables and never enables the experimental spool.
    private const string ChiaveSessione="mqtt.v1.sessione";
    private const string Slot="mqtt.v1.slot.";
    private const string Evento="mqtt.v1.evento.";
    private const string Anomalia="mqtt.v1.quarantena.";
    /// <summary>REV5 · Producer IDs the ordinary ledger may hold; beyond, new identified events stay unacknowledged (no automatic expiry).</summary>
    public const int LimiteRicevuteOrdinarie=100000;
    private const int LimiteRicevute=LimiteRicevuteOrdinarie;
    /// <summary>REV6 · From this share of the limit the page warns in advance (G02-C05, G09-C08), long before acknowledgements stop.</summary>
    public const int SogliaAllertaRicevutePercento=80;

    private static string Impronta(params string[] parts)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));

    private static string? Meta(SqliteConnection c,SqliteTransaction tx,string key)
    {
        using var q=Cmd(c,tx,"SELECT valore FROM archivio_meta WHERE chiave=@p0",key);
        return q.ExecuteScalar() as string;
    }
    private static void ScriviMeta(SqliteConnection c,SqliteTransaction tx,string key,string value)=>
        Exec(c,tx,"INSERT INTO archivio_meta(chiave,valore) VALUES(@p0,@p1) ON CONFLICT(chiave) DO UPDATE SET valore=excluded.valore",key,value);

    internal bool ApriSessioneMqtt(string host,int port,bool tls,string client,bool resumed)
    {
        string scope=Impronta(Identificativo,host,port.ToString(Inv),tls?"tls":"tcp",client);
        lock(gate)
        {
            var c=Writer();
            using var tx=c.BeginTransaction(deferred:false);
            bool known=Meta(c,tx,ChiaveSessione)==scope;
            if(!resumed||!known)
            {
                // The archive may have been restored, or the broker/client changed.
                // A resumed session never observed from its start is not evidence
                // that an anonymous message has not already been processed.
                Exec(c,tx,"DELETE FROM archivio_meta WHERE chiave GLOB @p0",Slot+"*");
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
        string topic,byte[] bytes,string received,ref bool repeat,out (string Key,string Sha)? receipt)
    {
        receipt=null;
        (string Sorgente,string Id)? id;
        try{id=IdentitaProduttore(bytes);}
        catch(InvalidDataException)
        {
            string invalid=Impronta(topic,Convert.ToHexString(SHA256.HashData(bytes)));
            return Isola(c,tx,Anomalia+invalid,"Identità MQTT non valida",topic,bytes,received);
        }
        if(id is not { } producer)
        {
            if(GiaConsegnata(c,tx,m,topic,bytes,ref repeat))return new EsitoMessaggio(1,0,1,0,0,0);
            return null;
        }
        string key=Evento+Impronta(producer.Sorgente,topic,producer.Id);
        string sha=Convert.ToHexString(SHA256.HashData(bytes));
        string? saved=Meta(c,tx,key);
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
        ScriviMeta(c,tx,key,sha);
    }

    /// <summary>REV6 · Use of the ordinary receipt ledger. Read only: on an archive that never used it, nothing is created.</summary>
    public readonly record struct StatoRicevute(long Usate,long Limite,bool Allerta);
    public StatoRicevute StatoRicevuteMqtt()
    {
        lock(gate)
        {
            using var q=Cmd(Writer(),null,"SELECT valore FROM archivio_meta WHERE chiave='mqtt.v1.ricevute'");
            long used=q.ExecuteScalar() is string saved&&long.TryParse(saved,System.Globalization.NumberStyles.None,Inv,out long n)?n:0;
            return new StatoRicevute(used,LimiteRicevute,used*100>=(long)LimiteRicevute*SogliaAllertaRicevutePercento);
        }
    }

    internal EsitoMessaggio RegistraQos1(string topic,byte[] bytes,DateTime received,ConsegnaMqtt m,
        string? note,DateTime? connected)=>
        RegistraCore(topic,bytes,received,m.Dup||m.Retained,note,connected,null,m);
}
