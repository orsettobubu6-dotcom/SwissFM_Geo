using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SwissFm.Collector;
using SwissFm.Collector.Acquisizione;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Impostazioni;

// v0.4.44.24 R0 REV11 · Offline checks of the retention by age of the ORDINARY MQTT receipts and of the visible count of the QoS 1 messages
// without producer ID and without time. Same method as RicevuteOrdinarieRev6: a real archive file, RegistraQos1 called directly, no broker.
// The age of a receipt is measured on the ledger clock (it advances with the deliveries, at most one hour each): «one hour later» below is
// one delivery on an address no sensor uses, which commits and moves the clock without writing a reading.
internal static class RicevuteRev11
{
    private static readonly DateTime Ora=new(2026,12,1,12,0,0,DateTimeKind.Utc);
    private static readonly Sensore Sensore=new("S1","Sensor","test/1","value","kWh","CUMULATIVE",1);
    private const string Host="broker.test";
    private const string Client="collector-rev11";
    private static readonly System.Globalization.CultureInfo Inv=System.Globalization.CultureInfo.InvariantCulture;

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
        return Convert.ToInt64(k.ExecuteScalar(),Inv);
    }
    private static void Scrivi(string db,string sql)
    {
        using var c=new SqliteConnection(Archivio.Connection(db,"rw"));c.Open();
        using var k=c.CreateCommand();k.CommandText=sql;k.ExecuteNonQuery();
    }
    private static long Letture(string db)=>Conta(db,"SELECT count(*) FROM letture");
    private static long Ricevute(string db)=>Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'");
    private static Archivio Apri(string db,int giorni)
    {
        var a=new Archivio(db,new[]{Sensore},Arrivo.DecidiConOra){ConservazioneRicevuteGiorni=giorni};
        a.Apri();
        return a;
    }
    private static int pacchetto;
    /// <summary>R0 REV11 · One delivery at «quando» that only moves the ledger clock (unknown address: nothing is stored).</summary>
    private static void Passa(Archivio a,DateTime quando)=>
        a.RegistraQos1("test/altro",Messaggio(1,true,null),quando,new ConsegnaMqtt((ushort)(++pacchetto%60000+1),false,false,true),null,Ora);
    /// <summary>R0 REV11 · Lets «ore» whole hours of activity pass after «da», one delivery per hour; returns the last instant.</summary>
    private static DateTime PassaOre(Archivio a,DateTime da,int ore)
    {
        for(int i=1;i<=ore;i++)Passa(a,da.AddHours(i));
        return da.AddHours(ore);
    }
    private static string ChiaveRicevuta(string source,string topic,string id)=>
        "mqtt.v1.evento."+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{source,topic,id})));

    public static void Esegui(Action<bool,string> check,string dir)
    {
        // R0 REV11 · Default and bounds of the retention.
        {
            string db=Path.Combine(dir,"rev11-default.sqlite");
            using var a=new Archivio(db,new[]{Sensore},Arrivo.DecidiConOra);
            a.Apri();
            check(Archivio.ConservazioneRicevutePredefinitaGiorni==30&&a.ConservazioneRicevuteGiorni==30&&a.StatoRicevuteMqtt().ConservazioneGiorni==30,"REV11 default retention is 30 days");
            int refused=0;
            foreach(int bad in new[]{0,-1,3651})try{a.ConservazioneRicevuteGiorni=bad;}catch(ArgumentOutOfRangeException){refused++;}
            check(refused==3&&a.ConservazioneRicevuteGiorni==30,"REV11 retention below 1 or above 3650 refused by the archive");
            check(Archivio.PassoMassimoOrologioSecondi<86400&&Archivio.LottoScadenzaRicevute>1,"REV11 clock step shorter than the shortest retention; batch larger than one");
            check(Conta(db,"SELECT count(*) FROM sqlite_master WHERE name LIKE 'consegne_mqtt%'")==0,"REV11 an archive that never used MQTT QoS 1 gets no table, column or index");
        }
        // R0 REV11 · Configuration: absent = 30, a value is taken, a wrong one is an error of the file that names the field; old files load unchanged.
        {
            const string vecchio="{\"punto_di_raccolta\":{\"indirizzo\":\"localhost\"},\"sensori\":[]}";
            var (c0,e0)=LettoreConfigurazione.Analizza(vecchio);
            check(c0 is not null&&e0.Count==0&&c0.ConservazioneRicevuteGiorni==30,"REV11 configuration without the key: valid, 30 days");
            check(Configurazione.Vuota.ConservazioneRicevuteGiorni==30,"REV11 empty configuration: 30 days");
            var (c1,e1)=LettoreConfigurazione.Analizza("{\"conservazione_ricevute_giorni\":7}");
            check(c1 is not null&&e1.Count==0&&c1.ConservazioneRicevuteGiorni==7,"REV11 configuration with 7 days");
            check(LettoreConfigurazione.Analizza("{\"conservazione_ricevute_giorni\":1}").Config?.ConservazioneRicevuteGiorni==1&&LettoreConfigurazione.Analizza("{\"conservazione_ricevute_giorni\":3650}").Config?.ConservazioneRicevuteGiorni==3650,"REV11 configuration: 1 and 3650 accepted");
            foreach(string bad in new[]{"0","-5","3651","1.5","\"30\"","true"})
            {
                var (cb,eb)=LettoreConfigurazione.Analizza("{\"conservazione_ricevute_giorni\":"+bad+"}");
                check(cb is null&&eb.Count==1&&eb[0].Contains("«conservazione_ricevute_giorni»",StringComparison.Ordinal)&&eb[0].Contains("da 1 a 3650",StringComparison.Ordinal),"REV11 configuration: "+bad+" refused with a sentence that names the field");
            }
            var albero=ModificheConfigurazione.Albero("{\"conservazione_ricevute_giorni\":7,\"sensori\":[]}");
            check(albero is not null&&ModificheConfigurazione.Testo(albero).Contains("\"conservazione_ricevute_giorni\": 7",StringComparison.Ordinal),"REV11 the key survives a rewrite of the file from the page");
            check(LettoreConfigurazione.Analizza(LettoreConfigurazione.Esempio).Config?.ConservazioneRicevuteGiorni==30&&LettoreConfigurazione.Esempio.Contains("conservazione_ricevute_giorni",StringComparison.Ordinal),"REV11 the example file explains the key and stays valid");
        }
        // R0 REV11 · The boundary: exactly N days old is kept, one second more is removed; the counter follows.
        {
            string db=Path.Combine(dir,"rev11-boundary.sqlite");
            using var a=Apri(db,1);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            check(a.RegistraQos1("test/1",Messaggio(10,true,"e1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora).Scritte==1,"REV11 boundary: identified event stored");
            var t=PassaOre(a,Ora,23);
            Passa(a,t.AddMinutes(59).AddSeconds(59));
            check(Ricevute(db)==1&&a.StatoRicevuteMqtt().Usate==1,"REV11 boundary: one second under N days the receipt is kept");
            Passa(a,Ora.AddHours(24));
            check(Ricevute(db)==1&&a.StatoRicevuteMqtt().Usate==1,"REV11 boundary: exactly N days old the receipt is kept");
            Passa(a,Ora.AddHours(24).AddSeconds(1));
            check(Ricevute(db)==0&&a.StatoRicevuteMqtt().Usate==0,"REV11 boundary: one second over N days the receipt is removed and the counter says zero");
            check(Letture(db)==1,"REV11 boundary: the reading is untouched by the expiry of its receipt");
        }
        // R0 REV11 · A longer retention keeps what a shorter one removes (the number comes from the archive property, i.e. from the configuration).
        {
            string db=Path.Combine(dir,"rev11-two-days.sqlite");
            using var a=Apri(db,2);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            a.RegistraQos1("test/1",Messaggio(10,true,"e1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
            PassaOre(a,Ora,30);
            check(Ricevute(db)==1,"REV11 with 2 days a receipt 30 hours old is kept");
            a.ConservazioneRicevuteGiorni=1;   // R0 REV11 · as a change of the configuration while the program runs
            Passa(a,Ora.AddHours(30).AddSeconds(1));
            check(Ricevute(db)==0&&a.StatoRicevuteMqtt().ConservazioneGiorni==1,"REV11 a shorter retention set while running is applied at the next delivery");
        }
        // R0 REV11 · Time with the program stopped does not age a receipt: after 40 days off, the redelivery of the message in flight is still recognised.
        {
            string db=Path.Combine(dir,"rev11-stopped.sqlite");
            byte[] bytes=Messaggio(11,false,"s1");   // R0 REV11 · producer ID, NO time: only the receipt protects it
            using(var a=Apri(db,1))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                check(a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(4,false,false,true),null,Ora).Scritte==1,"REV11 stop: event stored, acknowledgement never sent");
            }
            using(var a=Apri(db,1))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,true);
                Passa(a,Ora.AddDays(40));   // R0 REV11 · even a delivery that comes before the redelivery removes nothing
                var again=a.RegistraQos1("test/1",bytes,Ora.AddDays(40).AddSeconds(1),new ConsegnaMqtt(4,true,false,true),null,Ora.AddDays(40));
                check(again.Scritte==0&&again.Doppioni==1&&Letture(db)==1&&Ricevute(db)==1,"REV11 stop of 40 days with 1 day of retention: the redelivery is still a duplicate, one reading");
                check(Conta(db,"SELECT CAST(substr(valore,1,instr(valore,'|')-1) AS INTEGER) FROM consegne_mqtt WHERE chiave='mqtt.v1.orologio'")<=Archivio.PassoMassimoOrologioSecondi+1,"REV11 stop: the ledger clock moved by one step at most");
            }
        }
        // R0 REV11 · The batch bound: one write removes at most LottoScadenzaRicevute receipts; the counter equals the real number at every step.
        {
            string db=Path.Combine(dir,"rev11-batch.sqlite");
            int n=2*Archivio.LottoScadenzaRicevute+50;
            using var a=Apri(db,1);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            for(int i=0;i<n;i++)a.RegistraQos1("test/1",Messaggio(10,true,"b"+i.ToString(Inv)),Ora,new ConsegnaMqtt((ushort)(i+1),false,false,true),null,Ora);
            check(Ricevute(db)==n&&a.StatoRicevuteMqtt().Usate==n,"REV11 batch: "+n.ToString(Inv)+" receipts written, counter exact");
            PassaOre(a,Ora,24);
            check(Ricevute(db)==n,"REV11 batch: nothing removed at exactly N days");
            var t=Ora.AddHours(24);
            Passa(a,t.AddSeconds(1));
            check(Ricevute(db)==n-Archivio.LottoScadenzaRicevute&&a.StatoRicevuteMqtt().Usate==Ricevute(db),"REV11 batch: the first write removes exactly one batch, counter exact");
            Passa(a,t.AddSeconds(2));
            check(Ricevute(db)==50&&a.StatoRicevuteMqtt().Usate==50,"REV11 batch: the second write removes one more batch, counter exact");
            // R0 REV11 · the last 50 go while a NEW identified event arrives: removed and added in the same transaction
            check(a.RegistraQos1("test/1",Messaggio(10,true,"nuovo"),t.AddSeconds(3),new ConsegnaMqtt(9,false,false,true),null,Ora).Doppioni==1,"REV11 batch: new event accepted while old receipts expire");
            check(Ricevute(db)==1&&a.StatoRicevuteMqtt().Usate==1&&Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave='"+ChiaveRicevuta("gw1","test/1","nuovo")+"'")==1,"REV11 batch: only the new receipt is left, counter exact");
            check(Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.slot.*'")>0&&Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave='mqtt.v1.sessione'")==1,"REV11 batch: session and packet slots are never touched by the expiry");
        }
        // R0 REV11 · A full ledger: with nothing expired the REV6 behaviour stays (refused as a whole); the refusals let the clock go on, and the
        // held message passes as soon as receipts have expired. With something already expired, room is made in the same transaction.
        {
            string db=Path.Combine(dir,"rev11-full.sqlite");
            using var a=Apri(db,1);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            a.RegistraQos1("test/1",Messaggio(10,true,"primo"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
            Scrivi(db,"WITH RECURSIVE n(i) AS(SELECT 2 UNION ALL SELECT i+1 FROM n WHERE i<"+Archivio.LimiteRicevuteOrdinarie.ToString(Inv)+") "+
                "INSERT INTO consegne_mqtt(chiave,valore,registrata_s) SELECT 'mqtt.v1.evento.pieno'||i,'00',0 FROM n;"+
                "UPDATE consegne_mqtt SET valore='"+Archivio.LimiteRicevuteOrdinarie.ToString(Inv)+"' WHERE chiave='mqtt.v1.ricevute'");
            var pieno=a.StatoRicevuteMqtt();
            check(pieno.Usate==Archivio.LimiteRicevuteOrdinarie&&pieno.Allerta&&Ricevute(db)==pieno.Usate,"REV11 full: ledger at the limit");
            byte[] held=Messaggio(12,false,"trattenuto");
            bool Prova(DateTime quando){try{return a.RegistraQos1("test/1",held,quando,new ConsegnaMqtt(2,quando!=Ora.AddSeconds(1),false,true),null,Ora).Scritte==1;}catch(SpoolSaturoException){return false;}}
            check(!Prova(Ora.AddSeconds(1))&&Letture(db)==1&&a.StatoRicevuteMqtt().Usate==Archivio.LimiteRicevuteOrdinarie,"REV11 full, nothing expired: refused as a whole, as in REV6");
            check(a.RegistraQos1("test/1",Messaggio(10,true,"primo"),Ora.AddSeconds(2),new ConsegnaMqtt(3,true,false,true),null,Ora).Doppioni==1,"REV11 full: a known duplicate is still recognised");
            bool passed=false;int tries=0;
            for(int h=1;h<=24&&!passed;h++){passed=Prova(Ora.AddHours(h));tries++;}
            check(!passed&&tries==24,"REV11 full: still refused until the receipts are N days old");
            passed=Prova(Ora.AddHours(24).AddSeconds(2));
            check(passed&&Letture(db)==2,"REV11 full: the held message is stored once receipts have expired (the refusals let the clock go on)");
            check(a.StatoRicevuteMqtt().Usate==Ricevute(db)&&Ricevute(db)==Archivio.LimiteRicevuteOrdinarie-Archivio.LottoScadenzaRicevute+1,"REV11 full: one batch removed in total, the new receipt added, counter exact");
        }
        // R0 REV11 · Migration of an archive written by REV7 to REV10 (table without the age): receipts kept, aged from the migration, never earlier.
        {
            string db=Path.Combine(dir,"rev11-migra.sqlite");
            byte[] bytes=Messaggio(22,false,"m1");
            string sha=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            using(var a=Apri(db,1)){}
            Scrivi(db,"CREATE TABLE consegne_mqtt(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL) WITHOUT ROWID;"+
                "INSERT INTO consegne_mqtt(chiave,valore) VALUES('"+ChiaveRicevuta("gw1","test/1","m1")+"','"+sha+"'),('"+ChiaveRicevuta("gw1","test/1","m2")+"','"+sha+"'),('mqtt.v1.ricevute','2'),('mqtt.v1.quarantena.x','{}'),('mqtt.v1.anomalie','1')");
            using(var a=Apri(db,1))
            {
                check(a.StatoRicevuteMqtt().Usate==2&&Conta(db,"SELECT count(*) FROM pragma_table_info('consegne_mqtt') WHERE name='registrata_s'")==0,"REV11 migration: the old ledger is readable before the migration, which a reading does not start");
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                check(Conta(db,"SELECT count(*) FROM pragma_table_info('consegne_mqtt') WHERE name='registrata_s'")==1&&Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*' AND registrata_s IS NULL")==0,"REV11 migration: every old receipt gets an age");
                check(Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE registrata_s IS NOT NULL")==2&&Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave IN('mqtt.v1.quarantena.x','mqtt.v1.anomalie','mqtt.v1.ricevute')")==3,"REV11 migration: only receipts carry an age; quarantine and counters are kept");
                var r=a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(1,true,false,true),null,Ora);
                check(r.Scritte==0&&r.Doppioni==1&&Letture(db)==0&&a.StatoRicevuteMqtt().Usate==2,"REV11 migration: a migrated receipt still recognises its redelivery");
                PassaOre(a,Ora,24);
                check(Ricevute(db)==2,"REV11 migration: N days after the migration the old receipts are still there");
                Passa(a,Ora.AddHours(24).AddSeconds(1));
                check(Ricevute(db)==0&&a.StatoRicevuteMqtt().Usate==0&&Conta(db,"SELECT count(*) FROM consegne_mqtt WHERE chiave='mqtt.v1.quarantena.x'")==1,"REV11 migration: later they expire like the others; the quarantine never does");
            }
            // R0 REV11 · An older program used the archive after the migration: its new receipt has no age and gets one at the next opening.
            Scrivi(db,"INSERT INTO consegne_mqtt(chiave,valore) VALUES('"+ChiaveRicevuta("gw1","test/1","m3")+"','"+sha+"');UPDATE consegne_mqtt SET valore='1' WHERE chiave='mqtt.v1.ricevute'");
            using(var a=Apri(db,1))
            {
                a.ApriSessioneMqtt(Host,1883,false,Client,true);
                long clock=Conta(db,"SELECT CAST(substr(valore,1,instr(valore,'|')-1) AS INTEGER) FROM consegne_mqtt WHERE chiave='mqtt.v1.orologio'");
                check(clock>86400&&Conta(db,"SELECT registrata_s FROM consegne_mqtt WHERE chiave='"+ChiaveRicevuta("gw1","test/1","m3")+"'")==clock,"REV11 migration: a receipt added by an older program is aged from the present clock");
                Passa(a,Ora.AddHours(25));
                check(Ricevute(db)==1&&a.StatoRicevuteMqtt().Usate==1,"REV11 migration: and is not removed with the expired ones");
            }
        }
        // R0 REV11 · Redelivery AFTER the receipt expired. What protects the reading then is only the key of the readings (sensor, instant):
        // it holds when the message carries a time the program still believes (not older than 7 days at the redelivery).
        {
            string db=Path.Combine(dir,"rev11-after-clock.sqlite");
            byte[] bytes=Messaggio(30,true,"d1");
            using var a=Apri(db,1);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            check(a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(1,false,false,true),null,Ora).Scritte==1,"REV11 after expiry (with time): stored");
            PassaOre(a,Ora,24);Passa(a,Ora.AddHours(24).AddSeconds(1));
            check(Ricevute(db)==0,"REV11 after expiry (with time): receipt expired");
            var again=a.RegistraQos1("test/1",bytes,Ora.AddHours(24).AddSeconds(2),new ConsegnaMqtt(1,true,false,true),null,Ora);
            check(again.Scritte==0&&again.Doppioni==1&&Letture(db)==1&&Conta(db,"SELECT valore_milli FROM letture")==30000,"REV11 after expiry (with time): the redelivery is not stored twice, the key of the readings holds");
            check(Ricevute(db)==1&&a.StatoRicevuteMqtt().Usate==1,"REV11 after expiry (with time): the receipt is written again, counter exact");
        }
        // R0 REV11 · KNOWN LIMIT (stated, not hidden): once the receipt has expired, a message with a producer ID but WITHOUT a time in its content has
        // no other protection: the same bytes sent again are stored as a new reading at the instant of arrival. The same holds for a time older
        // than 7 days, which the program does not believe. The ledger clock makes this unreachable for a broker redelivery (see «stop» above);
        // it remains for a producer that sends an old event again after more than N days of reception.
        {
            string db=Path.Combine(dir,"rev11-after-noclock.sqlite");
            byte[] bytes=Messaggio(31,false,"d2");
            using var a=Apri(db,1);
            a.ApriSessioneMqtt(Host,1883,false,Client,false);
            a.RegistraQos1("test/1",bytes,Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
            PassaOre(a,Ora,24);Passa(a,Ora.AddHours(24).AddSeconds(1));
            var again=a.RegistraQos1("test/1",bytes,Ora.AddHours(24).AddSeconds(2),new ConsegnaMqtt(2,false,false,true),null,Ora);
            check(again.Scritte==1&&Letture(db)==2,"REV11 LIMITE NOTO: after the expiry an identified event without time sent again is stored a second time");
            string db8=Path.Combine(dir,"rev11-after-oldclock.sqlite");
            byte[] old=Messaggio(32,true,"d3");
            using var a8=Apri(db8,8);
            a8.ApriSessioneMqtt(Host,1883,false,Client,false);
            a8.RegistraQos1("test/1",old,Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
            PassaOre(a8,Ora,8*24);Passa(a8,Ora.AddDays(8).AddSeconds(1));
            check(Ricevute(db8)==0,"REV11 limit: receipt expired after 8 days");
            check(a8.RegistraQos1("test/1",old,Ora.AddDays(8).AddSeconds(2),new ConsegnaMqtt(2,false,false,true),null,Ora).Scritte==1&&Letture(db8)==2,"REV11 LIMITE NOTO: after the expiry a time older than 7 days does not protect either");
        }
        // R0 REV11 · Task 2 · QoS 1 messages without producer ID and without time: accepted exactly as before, and counted.
        {
            string db=Path.Combine(dir,"rev11-anonymous.sqlite");
            using(var a=Apri(db,30))
            {
                check(a.StatoRicevuteMqtt().SenzaIdentitaNeOra==0,"REV11 anonymous: zero on a new archive");
                a.ApriSessioneMqtt(Host,1883,false,Client,false);
                check(a.RegistraQos1("test/1",Messaggio(40,false,null),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora.AddMinutes(-30)).Scritte==1&&a.StatoRicevuteMqtt().SenzaIdentitaNeOra==1,"REV11 anonymous: without ID and without time, stored as before and counted");
                check(a.RegistraQos1("test/1",Messaggio(40,false,null),Ora.AddSeconds(5),new ConsegnaMqtt(1,true,false,true),null,Ora.AddMinutes(-30)).Doppioni==1&&a.StatoRicevuteMqtt().SenzaIdentitaNeOra==1,"REV11 anonymous: its recognised redelivery is not counted again");
                check(a.RegistraQos1("test/1",Messaggio(41,false,null),Ora.AddSeconds(10),new ConsegnaMqtt(2,false,false,true),null,Ora.AddMinutes(-30)).Scritte==1&&a.StatoRicevuteMqtt().SenzaIdentitaNeOra==2,"REV11 anonymous: a second one counted");
                a.RegistraQos1("test/1",Encoding.UTF8.GetBytes("{\"value\":42,\"ts\":\"2026-12-01T11:58:00Z\"}"),Ora.AddSeconds(20),new ConsegnaMqtt(3,false,false,true),null,Ora.AddMinutes(-30));
                a.RegistraQos1("test/1",Messaggio(43,false,"a1"),Ora.AddSeconds(30),new ConsegnaMqtt(4,false,false,true),null,Ora.AddMinutes(-30));
                a.RegistraQos1("test/1",Messaggio(44,false,null),Ora.AddSeconds(40),new ConsegnaMqtt(5,false,true,true),null,Ora.AddMinutes(-30));
                a.RegistraQos1("test/altro",Messaggio(45,false,null),Ora.AddSeconds(50),new ConsegnaMqtt(6,false,false,true),null,Ora.AddMinutes(-30));
                a.RegistraQos1("test/1",Encoding.UTF8.GetBytes("non json"),Ora.AddSeconds(55),new ConsegnaMqtt(7,false,false,true),null,Ora.AddMinutes(-30));
                a.Registra("test/1",Messaggio(46,false,null),Ora.AddSeconds(60),false);   // R0 REV11 · QoS 0
                check(a.StatoRicevuteMqtt().SenzaIdentitaNeOra==2,"REV11 anonymous: with a time, with an ID, retained, unknown address, unreadable and QoS 0 are not counted");
                check(Letture(db)==5,"REV11 anonymous: acceptance unchanged (five readings stored)");
            }
            using(var a=Apri(db,30))
                check(a.StatoRicevuteMqtt().SenzaIdentitaNeOra==2&&Conta(db,"SELECT count(*) FROM archivio_meta")==1,"REV11 anonymous: the count survives a restart and lives in the delivery table");
        }
        // R0 REV11 · What the person reads: plain Italian, Swiss separator, no internal names; the page has the place for the notice.
        {
            check(ServizioMqtt.FraseSenzaIdentitaNeOra(0).Length==0,"REV11 notice: none when the count is zero");
            string uno=ServizioMqtt.FraseSenzaIdentitaNeOra(1),molti=ServizioMqtt.FraseSenzaIdentitaNeOra(12345);
            check(uno.StartsWith("È arrivato 1 messaggio ",StringComparison.Ordinal)&&molti.StartsWith("Sono arrivati 12’345 messaggi ",StringComparison.Ordinal),"REV11 notice: singular, plural and Swiss separator");
            foreach(string f in new[]{uno,molti})
                check(f.Contains("ripetizione identica non si può distinguere da una riconsegna",StringComparison.Ordinal)&&f.Contains("identificativo dell'evento oppure l'ora della misura",StringComparison.Ordinal)&&f.Contains("Le letture vengono salvate come prima",StringComparison.Ordinal),"REV11 notice: says the limit and how to remove it");
            string ric=ServizioMqtt.FraseRicevute(12345,Archivio.LimiteRicevuteOrdinarie,30);
            check(ric.Contains("12’345 ricevute conservate",StringComparison.Ordinal)&&ric.Contains("al massimo 100’000",StringComparison.Ordinal)&&ric.Contains("dopo 30 giorni",StringComparison.Ordinal),"REV11 receipts sentence: how many are kept and after how many days they expire");
            check(ServizioMqtt.FraseRicevute(1,100000,1).Contains("1 ricevuta conservata",StringComparison.Ordinal)&&ServizioMqtt.FraseRicevute(1,100000,1).Contains("dopo 1 giorno ",StringComparison.Ordinal),"REV11 receipts sentence: singular");
            foreach(string f in new[]{uno,molti,ric,ServizioMqtt.FraseRegistroPieno,ServizioMqtt.FraseRegistroQuasiPieno(80000,100000)})
                check(!f.Contains("mqtt.v1",StringComparison.Ordinal)&&!f.Contains("PUBACK",StringComparison.Ordinal)&&!f.Contains("QoS",StringComparison.Ordinal)&&!f.Contains("DUP",StringComparison.Ordinal),"REV11 sentences without internal names");
            check(ServizioMqtt.FraseRegistroPieno.Contains("scadute vengono tolte da sole",StringComparison.Ordinal)&&ServizioMqtt.FraseRegistroPieno.Contains("non vengono confermati",StringComparison.Ordinal),"REV11 full ledger sentence: still explains the hold, and that receipts expire");
            // R0 REV11 · the page takes the numbers from memory (the receiving service puts them there), never from the archive while answering
            var st=new StatoCollegamento();
            check(st.UltimoRegistroConsegne is null,"REV11 status: no ledger numbers before the first reading");
            st.RegistroConsegne(new Archivio.StatoRicevute(7,Archivio.LimiteRicevuteOrdinarie,false,12,3));
            check(st.UltimoRegistroConsegne is { Usate:7,ConservazioneGiorni:12,SenzaIdentitaNeOra:3 },"REV11 status: the last ledger numbers are kept for the page");
            static string Risorsa(string name){using var s=typeof(Archivio).Assembly.GetManifestResourceStream("Pagina/"+name)!;using var r=new StreamReader(s,Encoding.UTF8);return r.ReadToEnd();}
            string html=Risorsa("index.html"),js=Risorsa("pagina.js");
            check(html.Contains("id=\"avviso-senza-identita\"",StringComparison.Ordinal)&&html.Contains("id=\"ricevute-mqtt\"",StringComparison.Ordinal),"REV11 page: places for the notice and for the receipts sentence");
            check(js.Contains("avviso('avviso-senza-identita', st.consegne_mqtt && st.consegne_mqtt.avviso_senza_identita)",StringComparison.Ordinal)&&js.Contains("avviso('ricevute-mqtt', st.consegne_mqtt && st.consegne_mqtt.frase)",StringComparison.Ordinal),"REV11 page: shows the sentences of the program");
        }
    }
}
