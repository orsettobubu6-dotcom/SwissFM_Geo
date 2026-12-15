using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SwissFm.Collector;
using SwissFm.Collector.Acquisizione;
using SwissFm.Collector.ArchivioDati;

// v0.4.44.24 R0 REV6 · Offline checks of the ORDINARY MQTT receipt ledger introduced by REV5 (Archivio/ConsegneMqtt.cs), which had none.
// A crash is simulated at the archive level: "before the commit" means the first delivery never reached SQLite; "after the commit" means it was
// committed but the PUBACK never left. Each case uses a fresh archive, a restart (new Archivio on the same file) and a resumed broker session,
// then the broker's redelivery with DUP=1 and the same packet number. These checks do not replace the native Mosquitto runs of the collaudo.
internal static class RicevuteOrdinarieRev6
{
    private static readonly DateTime Ora=new(2026,12,1,12,0,0,DateTimeKind.Utc);
    private static readonly Sensore Sensore=new("S1","Sensor","test/1","value","kWh","CUMULATIVE",1);
    private const string Host="broker.test";
    private const string Client="collector-rev6";

    private static byte[] Messaggio(int value,bool clock,string? id,string source="gw1")
    {
        var body=new Dictionary<string,object>{["value"]=value};
        if(clock)body["ts"]="2026-12-01T11:59:00Z";
        if(id is not null)body["swissfm_event_v1"]=new Dictionary<string,string>{["source"]=source,["id"]=id};
        return JsonSerializer.SerializeToUtf8Bytes(body);
    }

    private static long Conta(string db,string sql)
    {
        using var c=new SqliteConnection(Archivio.Connection(db,"ro"));c.Open();
        using var k=c.CreateCommand();k.CommandText=sql;
        return Convert.ToInt64(k.ExecuteScalar(),System.Globalization.CultureInfo.InvariantCulture);
    }
    private static long Letture(string db)=>Conta(db,"SELECT count(*) FROM letture");

    private static Archivio Apri(string db)
    {
        var a=new Archivio(db,new[]{Sensore},Arrivo.DecidiConOra);
        a.Apri();
        return a;
    }

    public static void Esegui(Action<bool,string> check,string dir)
    {
        // ---- The 12 cases of the REV4 sheet «Riconsegne», ordinary mode only (6 cases; the durable ones live in Program.cs).
        foreach(bool dopoIlCommit in new[]{false,true})
        foreach(var (nome,clock,id) in new[]{("ora e ID",true,(string?)"e1"),("solo ID",false,"e1"),("senza ora e ID",false,null)})
        {
            string caso=(dopoIlCommit?"dopo il":"prima del")+" commit, "+nome;
            string db=Path.Combine(dir,"rev6-"+Guid.NewGuid().ToString("N")+".sqlite");
            byte[] bytes=Messaggio(10,clock,id);
            using(var a=Apri(db))
            {
                check(a.ApriSessioneMqtt(Host,1883,false,Client,false),"REV6 "+caso+": new session is known");
                if(dopoIlCommit)
                {
                    var first=a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(7,false,false,true),null,Ora);
                    check(first.Scritte==1,"REV6 "+caso+": first delivery committed");
                }
                // crash: no PUBACK; before the commit the archive never saw the message
            }
            using(var a=Apri(db))
            {
                check(a.ApriSessioneMqtt(Host,1883,false,Client,true),"REV6 "+caso+": resumed session still known after restart");
                var again=a.RegistraQos1("test/1",bytes,Ora.AddSeconds(30),new ConsegnaMqtt(7,true,false,true),null,Ora.AddSeconds(29));
                check(Letture(db)==1,"REV6 "+caso+": exactly one reading after redelivery (DUP)");
                if(dopoIlCommit)check(again.Scritte==0&&again.Doppioni==1,"REV6 "+caso+": redelivery recognised as duplicate");
                else check(again.Scritte==1&&again.Ripetute==0,"REV6 "+caso+": first effective delivery not discarded as repeated");
                // A second redelivery (another crash, same packet) never adds a reading.
                var third=a.RegistraQos1("test/1",bytes,Ora.AddSeconds(60),new ConsegnaMqtt(7,true,false,true),null,Ora.AddSeconds(59));
                check(Letture(db)==1&&third.Scritte==0,"REV6 "+caso+": second redelivery has no effect");
            }
        }

        // ---- G02-C04 on the ORDINARY path: identical duplicate ignored, discordant duplicate quarantined, measurement never overwritten.
        {
            string db=Path.Combine(dir,"rev6-conflict.sqlite");
            using var a=Apri(db);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            check(a.RegistraQos1("test/1",Messaggio(10,true,"c1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora).Scritte==1,"REV6 ordinary: identified event stored");
            var same=a.RegistraQos1("test/1",Messaggio(10,true,"c1"),Ora.AddSeconds(5),new ConsegnaMqtt(2,false,false,true),null,Ora);
            check(same.Scritte==0&&same.Doppioni==1&&Letture(db)==1,"REV6 ordinary: identical producer duplicate ignored (new packet, no DUP)");
            var other=a.RegistraQos1("test/1",Messaggio(11,true,"c1"),Ora.AddSeconds(6),new ConsegnaMqtt(3,false,false,true),null,Ora);
            check(other.Scritte==0&&other.Illeggibili==1&&Letture(db)==1,"REV6 ordinary: discordant producer duplicate not stored");
            check(Conta(db,"SELECT valore_milli FROM letture")==10000,"REV6 ordinary: original measurement unchanged");
            check(Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.quarantena.*'")==1,"REV6 ordinary: conflict kept in quarantine");
            a.RegistraQos1("test/1",Messaggio(11,true,"c1"),Ora.AddSeconds(7),new ConsegnaMqtt(3,true,false,true),null,Ora);
            check(Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.quarantena.*'")==1&&Conta(db,"SELECT valore FROM consegne_mqtt WHERE chiave='mqtt.v1.anomalie'")==1,"REV6 ordinary: quarantine idempotent on redelivery");
            check(a.RegistraQos1("test/1",Messaggio(10,true,"c1","gw2"),Ora.AddSeconds(8),new ConsegnaMqtt(4,false,false,true),null,Ora).Doppioni==1,"REV6 ordinary: other source, same instant, is a measurement duplicate only");
            check(Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'")==2,"REV6 ordinary: receipts qualified by source");
            byte[] malformed=Encoding.UTF8.GetBytes("{\"value\":99,\"ts\":\"2026-12-01T11:59:30Z\",\"swissfm_event_v1\":{\"id\":\"x\"}}");
            var bad=a.RegistraQos1("test/1",malformed,Ora.AddSeconds(9),new ConsegnaMqtt(5,false,false,true),null,Ora);
            check(bad.Scritte==0&&bad.Illeggibili==1&&Letture(db)==1,"REV6 ordinary: malformed identity never becomes a measurement");
            bool refused=false;
            try{a.AbilitaSpoolDurevole();}catch(InvalidOperationException){refused=true;}
            check(refused&&!a.HaUsatoSpoolDurevole(),"REV6 ordinary ledger refuses switch to the experimental spool");
        }

        // ---- RETAIN: a retained copy without clock never consumes the producer ID; a later live delivery is stored once.
        {
            string db=Path.Combine(dir,"rev6-retained.sqlite");
            using var a=Apri(db);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            byte[] bytes=Messaggio(12,false,"r1");
            var kept=a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(1,false,true,true),null,Ora);
            check(kept.Scritte==0&&kept.Ripetute==1,"REV6 retained without clock not stored");
            check(Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'")==0,"REV6 retained without clock does not consume the ID");
            check(a.RegistraQos1("test/1",bytes,Ora.AddMinutes(20),new ConsegnaMqtt(2,false,false,true),null,Ora).Scritte==1,"REV6 live delivery after retained stored");
            check(a.RegistraQos1("test/1",bytes,Ora.AddMinutes(21),new ConsegnaMqtt(3,false,true,true),null,Ora).Doppioni==1&&Letture(db)==1,"REV6 retained copy after live delivery is a duplicate");
        }

        // ---- Unknown session (resumed but never observed by this archive): anonymous DUP without clock stays conservative.
        {
            string db=Path.Combine(dir,"rev6-unknown.sqlite");
            using var a=Apri(db);
            check(!a.ApriSessioneMqtt(Host,1883,false,Client,true),"REV6 resumed session never observed is unknown");
            var r=a.RegistraQos1("test/1",Messaggio(13,false,null),Ora,new ConsegnaMqtt(9,true,false,false),null,Ora);
            check(r.Scritte==0&&r.Ripetute==1,"REV6 anonymous DUP in unknown session discarded as repeated");
            check(!a.ApriSessioneMqtt("other.test",1883,false,Client,true),"REV6 another broker is another session");
        }

        // ---- KNOWN LIMIT (documented, not a fix): an anonymous message whose payload is byte-identical to the previous message that used the same packet
        // number, lost before its commit, is taken for the redelivery of that earlier message. MQTT reuses a packet number once acknowledged and the
        // archive cannot know whether the earlier PUBACK reached the broker. Only a producer ID removes the ambiguity (second half of this check).
        {
            string db=Path.Combine(dir,"rev6-reuse.sqlite");
            byte[] same=Messaggio(17,false,null);
            using(var a=Apri(db))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                check(a.RegistraQos1("test/1",same,Ora,new ConsegnaMqtt(5,false,false,true),null,Ora.AddMinutes(-30)).Scritte==1,"REV6 limit: first anonymous message on packet 5");
                // acknowledged; the broker reuses 5 for a NEW message with the same bytes; crash before its commit
            }
            using(var a=Apri(db))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,true);
                var r=a.RegistraQos1("test/1",same,Ora.AddMinutes(5),new ConsegnaMqtt(5,true,false,true),null,Ora.AddMinutes(5));
                check(r.Scritte==0&&r.Doppioni==1&&Letture(db)==1,"REV6 LIMITE NOTO: anonymous identical payload on a reused packet number taken as duplicate");
            }
            string db2=Path.Combine(dir,"rev6-reuse-id.sqlite");
            using(var a=Apri(db2))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                a.RegistraQos1("test/1",Messaggio(17,false,"u1"),Ora,new ConsegnaMqtt(5,false,false,true),null,Ora.AddMinutes(-30));
            }
            using(var a=Apri(db2))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,true);
                check(a.RegistraQos1("test/1",Messaggio(17,false,"u2"),Ora.AddMinutes(5),new ConsegnaMqtt(5,true,false,true),null,Ora.AddMinutes(5)).Scritte==1&&Letture(db2)==2,"REV6 with a producer ID the reused packet number is not ambiguous");
            }
        }

        // ---- The receipt limit: the message that would exceed it is refused as a whole (no reading, no receipt, no partial counter).
        {
            string db=Path.Combine(dir,"rev6-limit.sqlite");
            using var a=Apri(db);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            using(var c=new SqliteConnection(Archivio.Connection(db,"rw")))
            {
                c.Open();using var k=c.CreateCommand();
                k.CommandText="INSERT INTO consegne_mqtt(chiave,valore) VALUES('mqtt.v1.ricevute',@n)";
                k.Parameters.AddWithValue("@n",(Archivio.LimiteRicevuteOrdinarie-1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                k.ExecuteNonQuery();
            }
            var stato=a.StatoRicevuteMqtt();
            check(stato.Usate==Archivio.LimiteRicevuteOrdinarie-1&&stato.Limite==Archivio.LimiteRicevuteOrdinarie&&stato.Allerta,"REV6 receipt ledger near the limit is reported");
            check(a.RegistraQos1("test/1",Messaggio(14,true,"l1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora).Scritte==1,"REV6 last receipt below the limit accepted");
            bool full=false;
            try{a.RegistraQos1("test/1",Encoding.UTF8.GetBytes("{\"value\":15,\"ts\":\"2026-12-01T11:59:40Z\",\"swissfm_event_v1\":{\"source\":\"gw1\",\"id\":\"l2\"}}"),Ora.AddSeconds(1),new ConsegnaMqtt(2,false,false,true),null,Ora);}
            catch(SpoolSaturoException){full=true;}
            check(full&&Letture(db)==1&&a.StatoRicevuteMqtt().Usate==Archivio.LimiteRicevuteOrdinarie,"REV6 receipt limit: refused atomically, nothing written");
            check(a.RegistraQos1("test/1",Messaggio(14,true,"l1"),Ora.AddSeconds(2),new ConsegnaMqtt(3,true,false,true),null,Ora).Doppioni==1,"REV6 at the limit a known duplicate is still recognised");
            check(a.RegistraQos1("test/1",Encoding.UTF8.GetBytes("{\"value\":16,\"ts\":\"2026-12-01T11:59:50Z\"}"),Ora.AddSeconds(3),new ConsegnaMqtt(4,false,false,true),null,Ora).Scritte==1,"REV6 at the limit anonymous messages are still stored");
        }
        // ---- What the page says: the early warning only when nothing more urgent is shown; the full ledger wins over it.
        {
            static string Frase(StatoCollegamento st)=>JsonSerializer.SerializeToElement(st.Istantanea()).GetProperty("sentence").GetString()??"";
            var st=new StatoCollegamento();
            st.Collegato();
            string ok=Frase(st);
            string quasi=ServizioMqtt.FraseRegistroQuasiPieno(80000,Archivio.LimiteRicevuteOrdinarie);
            check(quasi.Contains("80’000 su 100’000",StringComparison.Ordinal),"REV6 warning uses the Swiss separator");
            st.AvvisoRicevute(quasi);
            check(Frase(st)==quasi,"REV6 early warning shown while connected");
            st.ProblemaSpool(ServizioMqtt.FraseRegistroPieno);
            check(Frase(st)==ServizioMqtt.FraseRegistroPieno,"REV6 full ledger sentence wins over the warning");
            st.ProblemaSpool("");st.AvvisoRicevute("");
            check(Frase(st)==ok,"REV6 warning cleared");
            check(!ServizioMqtt.FraseRegistroPieno.Contains("mqtt.v1",StringComparison.Ordinal)&&!quasi.Contains("PUBACK",StringComparison.Ordinal),"REV6 sentences without internal names");
        }
        {
            string db=Path.Combine(dir,"rev6-empty.sqlite");
            using var a=Apri(db);
            var vuoto=a.StatoRicevuteMqtt();
            check(vuoto.Usate==0&&!vuoto.Allerta,"REV6 empty ledger reports zero without alert");
            check(Conta(db,"SELECT count(*) FROM sqlite_master WHERE name='consegne_mqtt'")==0&&Conta(db,"SELECT count(*) FROM archivio_meta")==1,"REV6 reading the ledger state writes nothing");
        }

        // ---- REV7 · the delivery state is outside archivio_meta: the legacy logical backup counts one row there (the identity), as before REV5.
        {
            string db=Path.Combine(dir,"rev7-backup.sqlite");
            using(var a=Apri(db))
            {
                check(Conta(db,"SELECT count(*) FROM sqlite_master WHERE name='consegne_mqtt'")==0,"REV7 opening the archive does not create the delivery table");
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                a.RegistraQos1("test/1",Messaggio(20,true,"b1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
                a.RegistraQos1("test/1",Encoding.UTF8.GetBytes("{\"value\":21,\"ts\":\"2026-12-01T11:59:10Z\"}"),Ora.AddSeconds(1),new ConsegnaMqtt(2,false,false,true),null,Ora);
                check(Letture(db)==2&&Conta(db,"SELECT count(*) FROM archivio_meta")==1,"REV7 MQTT deliveries leave archivio_meta with the identity only");
                check(Conta(db,"SELECT count(*) FROM consegne_mqtt")>=4,"REV7 session, slots, receipt and counter are in the delivery table");
                string copia=Path.Combine(dir,"rev7-copia.sqlite");
                check(Copia.CopiaDiSicurezza(db,copia,false,"dev",Ora,null,null,null).Riuscito,"REV7 legacy backup of an archive with ordinary MQTT deliveries succeeds");
                using var cc=new SqliteConnection(Archivio.Connection(copia,"ro"));cc.Open();
                var impronta=Copia.Calcola(cc,null);
                check(impronta.Tabelle.Single(x=>x.Tabella=="archivio_meta").Righe==1&&impronta.Tabelle.All(x=>x.Tabella!="consegne_mqtt"),"REV7 logical hash v1: one row of archivio_meta, delivery table not part of it");
                check(Conta(copia,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'")==1,"REV7 the copy of the file carries the receipts of its own snapshot");
            }
        }
        // ---- REV7 · an archive written by REV5/REV6 (keys in archivio_meta) is migrated once, at the first session; nothing is lost.
        {
            string db=Path.Combine(dir,"rev7-migra.sqlite");
            byte[] bytes=Messaggio(22,true,"m1");
            string sha=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            string chiave="mqtt.v1.evento."+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{"gw1","test/1","m1"})));
            using(var a=Apri(db)){}
            using(var c=new SqliteConnection(Archivio.Connection(db,"rw")))
            {
                c.Open();using var k=c.CreateCommand();
                k.CommandText="INSERT INTO archivio_meta(chiave,valore) VALUES(@k,@v),('mqtt.v1.ricevute','1')";
                k.Parameters.AddWithValue("@k",chiave);k.Parameters.AddWithValue("@v",sha);k.ExecuteNonQuery();
            }
            using(var a=Apri(db))
            {
                check(a.StatoRicevuteMqtt().Usate==1,"REV7 ledger use readable before the migration");
                bool refused=false;
                try{a.AbilitaSpoolDurevole();}catch(InvalidOperationException){refused=true;}
                check(refused,"REV7 unmigrated ordinary ledger still refuses the experimental spool");
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                check(Conta(db,"SELECT count(*) FROM archivio_meta")==1&&Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'")==1,"REV7 REV5/REV6 keys moved out of archivio_meta");
                var r=a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(1,true,false,true),null,Ora);
                check(r.Scritte==0&&r.Doppioni==1&&Letture(db)==0&&a.StatoRicevuteMqtt().Usate==1,"REV7 a migrated receipt still recognises its redelivery");
            }
        }
    }
}
