using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SwissFm.Collector;
using SwissFm.Collector.Acquisizione;
using SwissFm.Collector.ArchivioDati;

// R0 REV11 · The backup covers the ordinary MQTT delivery state («consegne_mqtt», REV7) with a SECOND fingerprint, «stato consegne v1», stored in the object «stato_consegne» of the reference file.
// The «impronta logica v1» and the reference of an archive without MQTT are unchanged. The fingerprint is recomputed here INDEPENDENTLY of Copia.CalcolaConsegne (own SQL, own encoding): the two must agree.
// An altered copy is simulated the hard way: the row is changed AND the reference's file size and SHA-256 are rewritten, so that only the delivery-state fingerprint can notice.
internal static class ImprontaConsegneRev11
{
    private static readonly DateTime Ora=new(2026,12,1,12,0,0,DateTimeKind.Utc);
    private static readonly Sensore Sensore=new("S1","Sensor","test/1","value","kWh","CUMULATIVE",1);
    private static readonly System.Globalization.CultureInfo Inv=System.Globalization.CultureInfo.InvariantCulture;
    private static readonly string[] ChiaviStoriche={"impronta_versione","programma","copiato_utc","archivio_id","istantanea","righe_totali","impronta","tabelle","file_sha256","file_byte"};

    private static byte[] Messaggio(int value,string id)=>
        JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string,object>{["value"]=value,["ts"]=new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc).AddSeconds(value).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv),["swissfm_event_v1"]=new Dictionary<string,string>{["source"]="gw1",["id"]=id}});
    private static Archivio Apri(string db){var a=new Archivio(db,new[]{Sensore},Arrivo.DecidiConOra);a.Apri();return a;}
    private static string Sha(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();}
    private static string Hex(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    private static SqliteConnection Conn(string db,bool write)
    {
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=db,Mode=write?SqliteOpenMode.ReadWrite:SqliteOpenMode.ReadOnly,Pooling=false}.ToString());c.Open();return c;
    }
    private static long Conta(string db,string sql){using var c=Conn(db,false);using var k=c.CreateCommand();k.CommandText=sql;return Convert.ToInt64(k.ExecuteScalar(),Inv);}
    private static void Sql(string db,string sql){using var c=Conn(db,true);using var k=c.CreateCommand();k.CommandText=sql;k.ExecuteNonQuery();}

    /// <summary>R0 REV11 · «stato consegne v1» redone from its written definition, for the one table «consegne_mqtt»; null when the table is not there.</summary>
    private static (string Hash,long Righe)? Indipendente(string db)
    {
        using var c=Conn(db,false);
        using(var k=c.CreateCommand()){k.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name='consegne_mqtt'";if(Convert.ToInt64(k.ExecuteScalar(),Inv)==0)return null;}
        var cols=new List<string>();
        using(var k=c.CreateCommand()){k.CommandText="PRAGMA table_info(consegne_mqtt)";using var r=k.ExecuteReader();while(r.Read())cols.Add(r.GetString(1));}
        cols.Sort(StringComparer.Ordinal);
        var body=new MemoryStream();
        void Raw(string s)=>body.Write(Encoding.UTF8.GetBytes(s));
        void Campo(char tag,byte[] bytes){Raw(tag+bytes.Length.ToString(Inv)+":");body.Write(bytes);}
        Raw("tabella consegne_mqtt\n");
        foreach(string col in cols)Campo('T',Encoding.UTF8.GetBytes(col));
        Raw("\n");
        var rows=new List<object?[]>();
        using(var k=c.CreateCommand())
        {
            k.CommandText="SELECT "+string.Join(",",cols.Select(x=>"\""+x+"\""))+" FROM consegne_mqtt";
            using var r=k.ExecuteReader();
            while(r.Read()){var row=new object?[cols.Count];for(int i=0;i<row.Length;i++)row[i]=r.IsDBNull(i)?null:r.GetValue(i);rows.Add(row);}
        }
        // R0 REV11 · the order of SQLite between values, redone here: NULL, then integers, then text (bytes of UTF-8), then blobs; the checks below use no real number
        static int Classe(object? v)=>v switch{null=>0,long=>1,string=>2,_=>3};
        static int Confronta(object? a,object? b)
        {
            int ca=Classe(a),cb=Classe(b);
            if(ca!=cb)return ca.CompareTo(cb);
            return a switch{null=>0,long l=>l.CompareTo((long)b!),string s=>Encoding.UTF8.GetBytes(s).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes((string)b!)),_=>((byte[])a).AsSpan().SequenceCompareTo((byte[])b!)};
        }
        rows.Sort((x,y)=>{for(int i=0;i<x.Length;i++){int d=Confronta(x[i],y[i]);if(d!=0)return d;}return 0;});
        foreach(var row in rows)
        {
            foreach(object? v in row)
                switch(v)
                {
                    case null:Campo('N',Array.Empty<byte>());break;
                    case long l:Campo('I',Encoding.ASCII.GetBytes(l.ToString(Inv)));break;
                    case string s:Campo('T',Encoding.UTF8.GetBytes(s));break;
                    case byte[] b:Campo('B',b);break;
                    default:throw new InvalidOperationException("unexpected value type in the check");
                }
            Raw("\n");
        }
        Raw("fine consegne_mqtt "+rows.Count.ToString(Inv)+"\n");
        string table=Hex(body.ToArray());
        return (Hex(Encoding.ASCII.GetBytes("stato consegne v1\nconsegne_mqtt "+rows.Count.ToString(Inv)+" "+table+"\n")),rows.Count);
    }

    /// <summary>R0 REV11 · A copy of «copia» and of its reference under a new name; «cambia» alters the SQLite file, then the reference's file size and SHA-256 are rewritten to the altered file (what a careful forger would do).</summary>
    private static string Altera(string copia,string nome,string? sql,Action<JsonObject>? riferimento=null)
    {
        string to=Path.Combine(Path.GetDirectoryName(copia)!,nome);
        File.Copy(copia,to);
        if(sql is not null)Sql(to,sql);
        var root=JsonNode.Parse(File.ReadAllText(copia+Copia.SuffissoRiferimento))!.AsObject();
        root["file_sha256"]=Sha(to);root["file_byte"]=new FileInfo(to).Length;
        riferimento?.Invoke(root);
        File.WriteAllText(to+Copia.SuffissoRiferimento,root.ToJsonString(new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
        return to;
    }
    private static string[] Chiavi(string riferimento)=>JsonNode.Parse(File.ReadAllText(riferimento))!.AsObject().Select(p=>p.Key).ToArray();
    private static bool Dice(EsitoCopia e,string frase)=>e.Righe.Any(l=>l.Contains(frase,StringComparison.Ordinal));
    private static string[] Accanto(string db)=>Directory.GetFiles(Path.GetDirectoryName(db)!,Path.GetFileName(db)+"*").Select(Path.GetFileName).OrderBy(x=>x,StringComparer.Ordinal).ToArray()!;

    public static void Esegui(Action<bool,string> check,string radice)
    {
        string dir=Path.Combine(radice,"rev11");Directory.CreateDirectory(dir);

        // R0 REV11 · an archive that never used MQTT: no delivery table, the backup and its reference are the ones of before
        {
            string db=Path.Combine(dir,"senza.sqlite"),copia=Path.Combine(dir,"senza-copia.sqlite");
            using(var a=Apri(db))a.Registra("test/1",Encoding.UTF8.GetBytes("{\"value\":5,\"ts\":\"2026-12-01T11:59:00Z\"}"),Ora,false);
            check(Conta(db,"SELECT count(*) FROM sqlite_master WHERE name='consegne_mqtt'")==0&&Conta(db,"SELECT count(*) FROM letture")==1,"REV11 archive without MQTT has no delivery table");
            var made=Copia.CopiaDiSicurezza(db,copia,false,"dev",Ora,null,null,null);
            check(made.Riuscito&&made.Consegne is null&&!Dice(made,"consegne"),"REV11 no MQTT: backup succeeds and says nothing about a delivery state");
            string testo=File.ReadAllText(copia+Copia.SuffissoRiferimento);
            check(Chiavi(copia+Copia.SuffissoRiferimento).SequenceEqual(ChiaviStoriche)&&!testo.Contains("stato_consegne",StringComparison.Ordinal)&&testo.EndsWith("  \"file_byte\": "+new FileInfo(copia).Length.ToString(Inv)+"\n}\n",StringComparison.Ordinal),"REV11 no MQTT: the reference has exactly the fields and the ending of before");
            check(Conta(copia,"SELECT count(*) FROM sqlite_master WHERE name='consegne_mqtt'")==0,"REV11 no MQTT: the backup creates no delivery table in the copy");
            var seen=Copia.Verifica(copia);
            check(seen.Riuscito&&seen.Codice==0&&seen.Consegne is null&&!Dice(seen,"consegne")&&seen.Impronta!.Uguale(made.Impronta!),"REV11 no MQTT: the copy verifies as before");
            string nuovo=Path.Combine(dir,"senza-ripristinato.sqlite");
            var back=Copia.Ripristina(copia,nuovo,false,"dev",null,null,Ora);
            check(back.Riuscito&&back.Consegne is null&&!Dice(back,"consegne")&&Conta(nuovo,"SELECT count(*) FROM letture")==1&&Conta(nuovo,"SELECT count(*) FROM sqlite_master WHERE name='consegne_mqtt'")==0,"REV11 no MQTT: the copy restores as before, still without a delivery table");
        }

        // R0 REV11 · an archive with ordinary MQTT deliveries
        string dbMqtt=Path.Combine(dir,"mqtt.sqlite"),copiaMqtt=Path.Combine(dir,"mqtt-copia.sqlite");
        {
            using(var a=Apri(dbMqtt))
            {
                a.ApriSessioneMqtt("broker.test",1883,false,"collector-rev11",false);
                a.RegistraQos1("test/1",Messaggio(20,"b1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
                a.RegistraQos1("test/1",Encoding.UTF8.GetBytes("{\"value\":21,\"ts\":\"2026-12-01T11:59:10Z\"}"),Ora.AddSeconds(1),new ConsegnaMqtt(2,false,false,true),null,Ora);
                a.RegistraQos1("test/1",Messaggio(22,"b2"),Ora.AddSeconds(2),new ConsegnaMqtt(3,false,false,true),null,Ora);
            }
            long righe=Conta(dbMqtt,"SELECT count(*) FROM consegne_mqtt");
            check(righe>=5,"REV11 fixture: session, slots, receipts and counter in the delivery table");
            var made=Copia.CopiaDiSicurezza(dbMqtt,copiaMqtt,false,"dev",Ora,null,null,null);
            var expected=Indipendente(dbMqtt)!.Value;
            check(made.Riuscito&&made.Consegne is not null&&made.Consegne.Hash==expected.Hash&&made.Consegne.TotaleRighe==righe&&expected.Righe==righe,"REV11 backup carries the delivery-state fingerprint, equal to the independent computation");
            check(made.Consegne!.Tabelle.Count==1&&made.Consegne.Tabelle[0].Tabella=="consegne_mqtt"&&Copia.VersioneConsegne=="stato consegne v1"&&Copia.VersioneImpronta=="impronta logica v1","REV11 the delivery state has its own version; the logical hash is still v1");
            check(made.Impronta!.Tabelle.Count==7&&made.Impronta.Tabelle.All(x=>x.Tabella!="consegne_mqtt")&&made.Impronta.Tabelle.Single(x=>x.Tabella=="archivio_meta").Righe==1,"REV11 logical hash v1 unchanged: seven tables, delivery table not one of them");
            string rif=copiaMqtt+Copia.SuffissoRiferimento;
            var root=JsonNode.Parse(File.ReadAllText(rif))!.AsObject();
            check(Chiavi(rif).SequenceEqual(ChiaviStoriche.Append("stato_consegne"))&&(string?)root["impronta_versione"]=="impronta logica v1"&&(string?)root["impronta"]==made.Impronta.Hash,"REV11 reference: the fields of before, unchanged and in the same order, then «stato_consegne»");
            var sc=root["stato_consegne"]!.AsObject();
            check((string?)sc["versione"]=="stato consegne v1"&&(string?)sc["impronta"]==expected.Hash&&sc["righe_totali"]!.GetValue<long>()==righe&&sc["tabelle"]!["consegne_mqtt"]!["righe"]!.GetValue<long>()==righe&&(string?)sc["tabelle"]!["consegne_mqtt"]!["hash"]==made.Consegne.Tabelle[0].Hash,"REV11 reference: version, rows and hashes of the delivery state");
            var seen=Copia.Verifica(copiaMqtt);
            check(seen.Riuscito&&seen.Codice==0&&seen.Consegne is not null&&seen.Consegne.Uguale(made.Consegne)&&Dice(seen,"stato delle consegne MQTT (stato consegne v1): "+expected.Hash),"REV11 a new backup verifies and says the delivery-state fingerprint");
            check(Indipendente(copiaMqtt)!.Value.Hash==expected.Hash,"REV11 the copy holds the delivery state of the archive");
        }

        // R0 REV11 · the copy is altered in the delivery table only (reference's file size and SHA-256 rewritten): verification fails, restore refuses, the archive is untouched
        {
            using(var c=Conn(copiaMqtt,false)){var v1=Copia.Calcola(c,null);check(v1.Hash==(string?)JsonNode.Parse(File.ReadAllText(copiaMqtt+Copia.SuffissoRiferimento))!["impronta"],"REV11 fixture: logical hash v1 of the copy as recorded");}
            string vivo=Path.Combine(dir,"vivo.sqlite");
            using(var a=Apri(vivo))
            {
                a.ApriSessioneMqtt("broker.test",1883,false,"collector-vivo",false);
                a.RegistraQos1("test/1",Messaggio(30,"v1"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
            }
            Sql(vivo,"PRAGMA journal_mode=DELETE");   // R0 REV11 · one file: its bytes can be compared before and after
            string prima=Sha(vivo);var accanto=Accanto(vivo);
            var casi=new (string Nome,string Sql)[]
            {
                ("one character of one value flipped","UPDATE consegne_mqtt SET valore=CASE substr(valore,1,1) WHEN '0' THEN '1' ELSE '0' END||substr(valore,2) WHERE chiave=(SELECT min(chiave) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*')"),
                ("one receipt deleted","DELETE FROM consegne_mqtt WHERE chiave=(SELECT min(chiave) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*')"),
                ("one row added","INSERT INTO consegne_mqtt(chiave,valore) VALUES('mqtt.v1.evento.FALSA','00')"),
                ("counter changed","UPDATE consegne_mqtt SET valore='0' WHERE chiave='mqtt.v1.ricevute'"),
                ("table emptied","DELETE FROM consegne_mqtt"),
                ("table dropped","DROP TABLE consegne_mqtt"),
            };
            int n=0;
            foreach(var (nome,sql) in casi)
            {
                string alterata=Altera(copiaMqtt,"alterata-"+(++n).ToString(Inv)+".sqlite",sql);
                using(var c=Conn(alterata,false))check(Copia.Calcola(c,null).Hash==(string?)JsonNode.Parse(File.ReadAllText(alterata+Copia.SuffissoRiferimento))!["impronta"],"REV11 "+nome+": the logical hash v1 alone does not notice");
                var seen=Copia.Verifica(alterata);
                check(!seen.Riuscito&&seen.Codice==1&&seen.Righe.Count==1&&seen.Righe[0].StartsWith("Lo stato delle consegne MQTT nella copia non corrisponde",StringComparison.Ordinal)&&seen.Righe[0].EndsWith("Non è stata usata.",StringComparison.Ordinal),"REV11 "+nome+": verification fails (exit 1) and says the delivery state does not match");
                var back=Copia.Ripristina(alterata,vivo,true,"dev",null,null,Ora);
                check(!back.Riuscito&&back.Codice==1&&back.Righe[0]=="Il ripristino non è stato fatto: la copia non passa la verifica."&&Dice(back,"Lo stato delle consegne MQTT nella copia non corrisponde"),"REV11 "+nome+": restore refuses");
                check(Sha(vivo)==prima&&Accanto(vivo).SequenceEqual(accanto),"REV11 "+nome+": the archive is untouched, byte for byte, and nothing is left next to it");
                string assente=Path.Combine(dir,"assente-"+n.ToString(Inv)+".sqlite");
                check(!Copia.Ripristina(alterata,assente,false,"dev",null,null,Ora).Riuscito&&!File.Exists(assente),"REV11 "+nome+": restore to a new place refuses and creates nothing");
            }
            // R0 REV11 · the reference is altered in its delivery-state object
            var incoerente=Copia.Verifica(Altera(copiaMqtt,"rif-impronta.sqlite",null,r=>r["stato_consegne"]!["impronta"]=new string('0',64)));
            check(!incoerente.Riuscito&&incoerente.Codice==1&&Dice(incoerente,"Il file di riferimento non è coerente con sé stesso")&&Dice(incoerente,"stato delle consegne MQTT"),"REV11 reference whose delivery-state fingerprint disagrees with its tables is refused");
            var righe=Copia.Verifica(Altera(copiaMqtt,"rif-righe.sqlite",null,r=>r["stato_consegne"]!["righe_totali"]=1));
            check(!righe.Riuscito&&Dice(righe,"Il file di riferimento non è coerente con sé stesso"),"REV11 reference whose delivery-state row total disagrees with its tables is refused");
            var futura=Copia.Verifica(Altera(copiaMqtt,"rif-versione.sqlite",null,r=>r["stato_consegne"]!["versione"]="stato consegne v2"));
            check(!futura.Riuscito&&futura.Codice==1&&Dice(futura,"non è leggibile o non è quello che scrive questo programma"),"REV11 reference with an unknown delivery-state version is refused, never skipped");
            var ignota=Copia.Verifica(Altera(copiaMqtt,"rif-tabella.sqlite",null,r=>r["stato_consegne"]!["tabelle"]!["altra"]=JsonNode.Parse("{\"righe\":0,\"hash\":\"00\"}")));
            check(!ignota.Riuscito&&Dice(ignota,"non è leggibile o non è quello che scrive questo programma"),"REV11 reference with an unknown delivery table is refused");
            var vuota=Copia.Verifica(Altera(copiaMqtt,"rif-vuoto.sqlite",null,r=>r["stato_consegne"]=new JsonObject()));
            check(!vuota.Riuscito&&Dice(vuota,"non è leggibile o non è quello che scrive questo programma"),"REV11 reference with an empty delivery-state object is refused");
            check(Sha(vivo)==prima,"REV11 archive still untouched after the refused references");

            // R0 REV11 · restore of the intact new backup over the archive
            var ok=Copia.Ripristina(copiaMqtt,vivo,true,"dev",null,null,Ora);
            var atteso=Indipendente(copiaMqtt)!.Value;
            check(ok.Riuscito&&ok.Consegne is not null&&ok.Consegne.Hash==atteso.Hash&&Dice(ok,"stato delle consegne MQTT (stato consegne v1): "+atteso.Hash),"REV11 an intact new backup restores and says the delivery state");
            check(Indipendente(vivo)!.Value.Hash==atteso.Hash&&Conta(vivo,"SELECT count(*) FROM letture")==3,"REV11 the restored archive has the delivery state and the readings of the copy");
            string tenuta=Directory.GetFiles(dir,"vivo.sqlite.prima-del-ripristino-*").Single(f=>!f.EndsWith(Copia.SuffissoRiferimento,StringComparison.Ordinal));
            var tenutaVista=Copia.Verifica(tenuta);
            check(tenutaVista.Riuscito&&tenutaVista.Consegne is not null&&tenutaVista.Consegne.TotaleRighe==Conta(tenuta,"SELECT count(*) FROM consegne_mqtt"),"REV11 the copy kept before the restore carries and verifies its own delivery state");
        }

        // R0 REV11 · a v1 backup (reference without «stato_consegne», as written by the earlier revisions) of an archive WITH the delivery table still verifies and restores
        {
            string v1=Altera(copiaMqtt,"v1-copia.sqlite",null,r=>r.Remove("stato_consegne"));
            check(Chiavi(v1+Copia.SuffissoRiferimento).SequenceEqual(ChiaviStoriche)&&Conta(v1,"SELECT count(*) FROM consegne_mqtt")>=5,"REV11 fixture: v1 reference (historic fields only) next to a copy with the delivery table");
            var seen=Copia.Verifica(v1);
            check(seen.Riuscito&&seen.Codice==0&&seen.Consegne is null&&!Dice(seen,"consegne")&&seen.Righe.Count==11,"REV11 a v1 backup verifies exactly as before (same lines, no delivery-state line)");
            string nuovo=Path.Combine(dir,"v1-ripristinato.sqlite");
            var back=Copia.Ripristina(v1,nuovo,false,"dev",null,null,Ora);
            check(back.Riuscito&&back.Consegne is null&&!Dice(back,"consegne")&&Indipendente(nuovo)!.Value.Hash==Indipendente(v1)!.Value.Hash,"REV11 a v1 backup restores as before; the delivery table travels with the file");
            // R0 REV11 · the reference text exactly as an earlier revision wrote it (hand-built from the historic layout), not a re-serialised one
            string v1b=Path.Combine(dir,"v1b-copia.sqlite");File.Copy(copiaMqtt,v1b);
            string nuovoTesto=File.ReadAllText(copiaMqtt+Copia.SuffissoRiferimento);
            int taglio=nuovoTesto.IndexOf(",\n  \"stato_consegne\"",StringComparison.Ordinal);
            File.WriteAllText(v1b+Copia.SuffissoRiferimento,nuovoTesto[..taglio]+"\n}\n",new UTF8Encoding(false));
            check(taglio>0&&Copia.Verifica(v1b) is{Riuscito:true,Consegne:null},"REV11 the new reference is the historic text plus the delivery-state object: cut off, it is a v1 reference that verifies");
            check(Copia.CopiaDiSicurezza(dbMqtt,v1b,true,"dev",Ora,null,null,null) is{Riuscito:true,Consegne:not null}&&Copia.Verifica(v1b).Consegne is not null,"REV11 a v1 backup can be replaced (--sovrascrivi) by a new one that covers the delivery state");
        }

        // R0 REV11 · the columns are read from the schema: a column added later to the delivery table is covered, and NULL is not the empty text
        {
            string db=Path.Combine(dir,"colonna.sqlite"),copia=Path.Combine(dir,"colonna-copia.sqlite");
            File.Copy(copiaMqtt,db);
            string senza=Indipendente(db)!.Value.Hash;
            Sql(db,"ALTER TABLE consegne_mqtt ADD COLUMN annotazione TEXT");
            Sql(db,"ALTER TABLE consegne_mqtt ADD COLUMN aaa_numero INTEGER");
            Sql(db,"ALTER TABLE consegne_mqtt ADD COLUMN zz_dato BLOB");
            Sql(db,"UPDATE consegne_mqtt SET annotazione='è qui',aaa_numero=-7,zz_dato=x'00ff0a' WHERE chiave='mqtt.v1.ricevute'");
            Sql(db,"UPDATE consegne_mqtt SET zz_dato=7 WHERE chiave='mqtt.v1.sessione'");
            var made=Copia.CopiaDiSicurezza(db,copia,false,"dev",Ora,null,null,null);
            var expected=Indipendente(db)!.Value;
            check(made.Riuscito&&made.Consegne!.Hash==expected.Hash&&expected.Hash!=senza&&Copia.Verifica(copia).Riuscito,"REV11 added columns (integer, text, blob, NULL) are part of the fingerprint, equal to the independent computation");
            foreach(var (nome,sql) in new[]{("text of the added column","UPDATE consegne_mqtt SET annotazione='e qui' WHERE chiave='mqtt.v1.ricevute'"),("NULL turned into the empty text","UPDATE consegne_mqtt SET annotazione='' WHERE chiave='mqtt.v1.sessione'"),
                ("integer turned into the same digits as text","UPDATE consegne_mqtt SET zz_dato='7' WHERE chiave='mqtt.v1.sessione'"),("one byte of a blob","UPDATE consegne_mqtt SET zz_dato=x'00fe0a' WHERE chiave='mqtt.v1.ricevute'"),("integer changed","UPDATE consegne_mqtt SET aaa_numero=7 WHERE chiave='mqtt.v1.ricevute'")})
            {
                var seen=Copia.Verifica(Altera(copia,"colonna-"+Guid.NewGuid().ToString("N")+".sqlite",sql));
                check(!seen.Riuscito&&Dice(seen,"Lo stato delle consegne MQTT nella copia non corrisponde"),"REV11 added column, "+nome+": verification fails");
            }
            string nuovo=Path.Combine(dir,"colonna-ripristinato.sqlite");
            check(Copia.Ripristina(copia,nuovo,false,"dev",null,null,Ora).Riuscito&&Indipendente(nuovo)!.Value.Hash==expected.Hash,"REV11 a backup with added delivery columns restores with the same delivery state");
        }

        // R0 REV11 · a delivery table that exists but is empty has a fingerprint of its own (not «no table»)
        {
            string db=Path.Combine(dir,"vuota.sqlite"),copia=Path.Combine(dir,"vuota-copia.sqlite");
            using(var a=Apri(db)){}
            Sql(db,Archivio.SchemaConsegne);
            var made=Copia.CopiaDiSicurezza(db,copia,false,"dev",Ora,null,null,null);
            check(made.Riuscito&&made.Consegne is not null&&made.Consegne.TotaleRighe==0&&made.Consegne.Hash==Indipendente(db)!.Value.Hash&&Copia.Verifica(copia).Riuscito,"REV11 an empty delivery table is recorded as empty");
            var seen=Copia.Verifica(Altera(copia,"vuota-alterata.sqlite","INSERT INTO consegne_mqtt(chiave,valore) VALUES('mqtt.v1.ricevute','1')"));
            check(!seen.Riuscito&&Dice(seen,"Lo stato delle consegne MQTT nella copia non corrisponde"),"REV11 a row added to an empty delivery table is noticed");
        }

        // R0 REV11 · a backup taken while the Collector writes is self-consistent: readings and delivery state are those of ONE instant
        {
            string db=Path.Combine(dir,"scrive.sqlite"),copia=Path.Combine(dir,"scrive-copia.sqlite");
            using var a=Apri(db);
            a.ApriSessioneMqtt("broker.test",1883,false,"collector-scrive",false);
            a.RegistraQos1("test/1",Messaggio(40,"s0"),Ora,new ConsegnaMqtt(1,false,false,true),null,Ora);
            var prima=Indipendente(db)!.Value;
            // R0 REV11 · the seam of the existing checks: a delivery committed between the reading of the original and the copy must NOT be in the copy, neither its reading nor its receipt
            var made=Copia.CopiaDiSicurezza(db,copia,false,"dev",Ora,()=>a.RegistraQos1("test/1",Messaggio(41,"s1"),Ora.AddSeconds(1),new ConsegnaMqtt(2,false,false,true),null,Ora),null,null);
            check(made.Riuscito&&made.Consegne!.Hash==prima.Hash&&Indipendente(copia)!.Value.Hash==prima.Hash&&Conta(copia,"SELECT count(*) FROM letture")==1&&Conta(copia,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'")==1,"REV11 a delivery committed during the backup is not in the copy: one reading, one receipt, the delivery state of the instant");
            check(Conta(db,"SELECT count(*) FROM letture")==2&&Indipendente(db)!.Value.Hash!=prima.Hash&&Copia.Verifica(copia).Riuscito,"REV11 the archive went on; the copy verifies");
            // R0 REV11 · a writer thread that keeps committing deliveries while backups are taken one after the other
            using var stop=new CancellationTokenSource();
            int scritte=0;Exception? errore=null;
            var writer=new Thread(()=>
            {
                try{for(int i=0;!stop.IsCancellationRequested&&i<60000;i++){a.RegistraQos1("test/1",Messaggio(100+i,"w"+i.ToString(Inv)),Ora.AddSeconds(10+i),new ConsegnaMqtt((ushort)(1+i%60000),false,false,true),null,Ora);Interlocked.Increment(ref scritte);}}
                catch(Exception ex){errore=ex;}
            });
            writer.Start();
            bool tutte=true;long ultime=-1;int diverse=0;
            for(int i=0;i<8;i++)
            {
                SpinWait.SpinUntil(()=>Volatile.Read(ref scritte)>=(i+1)*5||!writer.IsAlive,5000);
                string f=Path.Combine(dir,"scrive-"+i.ToString(Inv)+".sqlite");
                var m=Copia.CopiaDiSicurezza(db,f,false,"dev",Ora,null,null,null);
                var v=Copia.Verifica(f);
                long letture=m.Riuscito?Conta(f,"SELECT count(*) FROM letture"):-1;
                // R0 REV11 · inside one copy: every identified reading has its receipt, and the counter says how many receipts there are
                tutte&=m.Riuscito&&v.Riuscito&&v.Consegne is not null&&v.Consegne.Hash==Indipendente(f)!.Value.Hash
                    &&Conta(f,"SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'")==letture&&Conta(f,"SELECT valore FROM consegne_mqtt WHERE chiave='mqtt.v1.ricevute'")==letture;
                if(letture!=ultime)diverse++;
                ultime=letture;
            }
            stop.Cancel();writer.Join();
            check(errore is null&&tutte,"REV11 eight backups under a writing Collector: each verifies, and in each the receipts, their counter and the readings agree");
            check(diverse>=2,"REV11 the backups under load were taken at different instants of the archive");
        }
    }
}
