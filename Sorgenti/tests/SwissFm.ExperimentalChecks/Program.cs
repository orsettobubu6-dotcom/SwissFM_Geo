using SwissFm.Domain;
using SwissFm.Analisi;
using SwissFm.Collector;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Acquisizione;
using Microsoft.Data.Sqlite;
using System.Text;

static void Check(bool ok,string name)
{
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
// v0.4.44.8: radial topology reuses the existing LoC implementation.
{
    var topology = TopologiaEnergeticaDev.Crea(new NodoEnergeticoDev[] { new("POD",null),new("Q1","POD"),new("a","Q1"),new("b","Q1"),new("c","POD") });
    Check(topology.Foglie("Q1").SequenceEqual(new[]{"a","b"}),"topology terminal leaves");
    var start = new DateTime(2026,12,1,0,0,0,DateTimeKind.Utc);
    var topologyBranches = new RamoEnergeticoDev[]{new("a","HVAC",400,OriginePesoEnergetico.Misurato,"demo"),new("b","LIGHT",100,OriginePesoEnergetico.Stimato,"demo"),new("c","OTHER",500,OriginePesoEnergetico.Stimato,"demo")};
    var coverage = topology.Copertura("kWh",start,start.AddDays(1),1000,topologyBranches,new MisuratoreTopologicoDev[]{new("M1","Q1","demo")});
    Check(coverage.LocFisico==0.25m&&coverage.QuotaFisica==0.5m,"topology to LoC");
    bool rejected = false;
    try { topology.Copertura("kWh",start,start.AddDays(1),1000,topologyBranches,new MisuratoreTopologicoDev[]{new("M1","Q1","demo"),new("M2","a","demo")}); }
    catch(ArgumentException){rejected=true;}
    Check(rejected,"topology overlapping meters rejected");
    rejected=false;
    try { TopologiaEnergeticaDev.Crea(new NodoEnergeticoDev[]{new("POD",null),new("a","b"),new("b","a")}); }
    catch(ArgumentException){rejected=true;}
    Check(rejected,"topology disconnected cycle rejected");
    var bounds = TopologiaEnergeticaDev.LimitiResiduo(500,new decimal?[]{10,5});
    Check(bounds.Inferiore==485&&bounds.Superiore==515,"conservative residual bounds");
    Check(TopologiaEnergeticaDev.LimitiResiduo(500,new decimal?[]{10,null}).Inferiore is null,"unknown bounds not zero");
}
Check(RegistroMetrologico.CodiciStorici().Length==17,"G01 17 unità");
Check(RegistroMetrologico.TryConverti(1,"m3","L",out var litri)&&litri==1000,"G01 m3/L");
Check(RegistroMetrologico.TryConverti(1,"kWh","MJ",out var mj)&&mj==3.6m,"G01 kWh/MJ");
Check(RegistroMetrologico.TryConverti(0,"C","K",out var kelvin)&&kelvin==273.15m,"G01 C/K");
Check(RegistroMetrologico.TryConverti(10,"dC","dK",out var delta)&&delta==10,"G01 delta");
Check(!RegistroMetrologico.TryConverti(10,"dC","K",out _),"G01 delta non assoluto");
Check(!RegistroMetrologico.TryConverti(1,"kWh","kW",out _),"G01 dimensioni");
Check(!RegistroMetrologico.TryConverti(7,"pH","pH",out _),"G01 pH non lineare");
Check(!RegistroMetrologico.TryConverti(-1,"K","C",out _),"G01 Kelvin negativo");
Check(!RegistroMetrologico.TryMilli(decimal.MaxValue,true,out _),"G01 overflow");
Check(!RegistroMetrologico.TryMilli(1.2345m,false,out _),"G01 precisione stretta");
Check(RegistroMetrologico.TryMilli(-1.2345m,true,out var rounded)&&rounded==-1235,"G01 arrotondamento legacy");
var rpolicy=new RisoluzioneMetrologica("C",0.1m,-20,50);
Check(rpolicy.TryQuantizza(12.34m,true,out var quant,out var err)&&quant==12.3m&&err== -0.04m,"G01 quantizzazione con residuo");
Check(!rpolicy.TryQuantizza(12.34m,false,out _,out _),"G01 quantizzazione non autorizzata");
Check(!rpolicy.TryQuantizza(50.01m,true,out _,out _),"G01 dominio prima di arrotondare");
Check(!new RisoluzioneMetrologica("K",1).TryQuantizza(-0.01m,true,out _,out _),"G01 zero assoluto");
Check(!new RisoluzioneMetrologica("W",0).TryQuantizza(1,true,out _,out _),"G01 passo nullo");
Check(new RisoluzioneMetrologica("W",0.01m).TryQuantizza(decimal.MaxValue,false,out var maxExact,out _)&&maxExact==decimal.MaxValue,"G01 valore esatto senza divisione overflow");
DateTime t=new(2026,12,1,0,0,0,DateTimeKind.Utc);
var segmenti=SegmentiContatore.Calcola(new[]{new IndiceSegmentato(t,990000,"a"),new IndiceSegmentato(t.AddMinutes(1),1000000,"a"),new IndiceSegmentato(t.AddMinutes(2),0,"b",EventoContatore.ResetConfermato),new IndiceSegmentato(t.AddMinutes(3),4000,"b")});
Check(segmenti.Sum(x=>x.Milli??0)==14000&&segmenti[1].Milli is null,"G02 reset: 14 unità note, buco esplicito");
var roll=SegmentiContatore.Calcola(new[]{new IndiceSegmentato(t,990,"a"),new IndiceSegmentato(t.AddMinutes(1),4,"a",EventoContatore.RolloverConfermato)},1000);
Check(roll[0].Milli==14&&roll[0].Stato==StatoDeltaContatore.RolloverNoto,"G02 rollover esplicito");
var drop=SegmentiContatore.Calcola(new[]{new IndiceSegmentato(t,990,"a"),new IndiceSegmentato(t.AddMinutes(1),4,"a")},1000);
Check(drop[0].Milli is null&&drop[0].Stato==StatoDeltaContatore.CaloNonSpiegato,"G02 calo non inferito come rollover");
var qualified = new[]{new IndiceQualificato(new(t,990000,"a"),QualitaLettura.Valida),new IndiceQualificato(new(t.AddMinutes(1),1000000,"a"),QualitaLettura.Valida),new IndiceQualificato(new(t.AddMinutes(2),0,"b",EventoContatore.ResetConfermato),QualitaLettura.Valida),new IndiceQualificato(new(t.AddMinutes(3),4000,"b"),QualitaLettura.Valida)};
var partial = TotaliSegmentati.Calcola(qualified,t,t.AddMinutes(3),TimeSpan.FromMinutes(1));
Check(partial.ConsumoNotoMilli==14000 && partial.TotaleMilli is null && partial.CoperturaTicks==TimeSpan.FromMinutes(2).Ticks,"G02 segmented period partial");
Check(TotaliSegmentati.Calcola(qualified,t,t.AddMinutes(1),TimeSpan.FromMinutes(1)).TotaleMilli==10000,"G02 period complete");
Check(TotaliSegmentati.Calcola(qualified,t.AddSeconds(30),t.AddMinutes(1),TimeSpan.FromMinutes(1)).TotaleMilli is null,"G02 no interpolation at edge");
Check(TotaliSegmentati.Calcola(qualified,t,t.AddMinutes(1),TimeSpan.FromSeconds(30)).IntervalliContati==0,"G02 gap rejected");
Check(TotaliSegmentati.Calcola(qualified,t,t.AddMinutes(1),TimeSpan.FromMinutes(1),limiti:new LimitiOrari(null,599999)).IntervalliContati==0,"G02 rate limit");
var uncertain=qualified.ToArray();uncertain[1]=uncertain[1] with {Qualita=QualitaLettura.DaVerificare};
Check(TotaliSegmentati.Calcola(uncertain,t,t.AddMinutes(1),TimeSpan.FromMinutes(1)).TotaleMilli is null,"G02 nonvalid excluded");
var cal=new CalibrazioneLineare("C","cert-1",1.02m,-0.1m,0.01,0.2,-40,100);
Check(cal.TryApplica(20,0.3,out var corrected)&&corrected is not null&&corrected.Corretto==20.3m&&corrected.Originale==20&&Math.Abs(corrected.IncertezzaStandard-Math.Sqrt(0.306*0.306+0.2*0.2+0.2*0.2))<1e-12,"G01 calibration and uncertainty");
Check(!cal.TryApplica(101,0.3,out _),"G01 no extrapolation");
Check(!cal.TryApplica(20,double.NaN,out _),"G01 no NaN uncertainty");
Check(!(cal with {Unita="pH"}).TryApplica(7,0.1,out _),"G01 nonlinear forbidden");
Check(!(cal with {Guadagno=0}).TryApplica(20,0.1,out _),"G01 invalid gain");
var codes=RegistroMetrologico.CodiciStorici();codes[0]="alterato";
Check(RegistroMetrologico.CodiciStorici()[0]=="kWh","G01 immutabilità catalogo");
// G03/G06 experimental thesis-inspired analysis, no BIM.
var end = t.AddHours(1);
RamoEnergeticoDev R(string id,string uso,decimal e) => new(id,uso,e,OriginePesoEnergetico.Misurato,"fixture");
GruppoMonitoraggioDev G(string id,TipoMonitoraggioEnergetico tipo,params string[] ids) => new(id,tipo,ids,"fixture");
var branches = new[]{R("a","HVAC",400),R("b","LIGHT",100),R("c","WATER",300),R("d","OTHER",200)};
var groups = new[]{G("M1",TipoMonitoraggioEnergetico.Fisico,"a","b"),G("V1",TipoMonitoraggioEnergetico.Virtuale,"c")};
var loc = CoperturaEnergeticaDev.Calcola("kWh",t,end,1000,branches,groups);
Check(loc.QuotaFisica==0.5m&&loc.QuotaConVirtuali==0.8m&&loc.LocFisico==0.25m&&loc.LocConVirtuali==0.55m&&loc.RamiNonCoperti.SequenceEqual(new[]{"d"}),"G03/G06 LoC B distinguishes virtual and physical");
foreach (var (dominant, coeff) in new[]{(50m,0m),(50.01m,0.25m),(75m,0.25m),(75.01m,0.5m),(100m,1m)})
{
    var z = CoperturaEnergeticaDev.Calcola("kWh",t,end,100,new[]{R("a","A",dominant),R("b","B",100-dominant)},new[]{G("M",TipoMonitoraggioEnergetico.Fisico,"a","b")});
    Check(z.LocFisico==coeff,"LoC B threshold "+dominant);
}
static bool Rejects(Action action) { try { action(); return false; } catch(ArgumentException) { return true; } }
Check(Rejects(()=>CoperturaEnergeticaDev.Calcola("kWh",t,end,1000,branches,new[]{G("1",TipoMonitoraggioEnergetico.Fisico,"a"),G("2",TipoMonitoraggioEnergetico.Virtuale,"a")})),"LoC no overlap");
Check(Rejects(()=>CoperturaEnergeticaDev.Calcola("kWh",t,end,1100,branches,groups)),"LoC denominator reconciliation");
Check(Rejects(()=>CoperturaEnergeticaDev.Calcola("kW",t,end,1000,branches,groups)),"LoC no power units");
TotaleSegmentato Total(decimal e) => new(TotaliSegmentati.Metodo,t,end,e,(end-t).Ticks,(end-t).Ticks,1,0,true,e);
var vp = new VoceVirtualeDev("main","kWh",new[]{"a","b","c"},Total(1000000));
var va = new VoceVirtualeDev("a","kWh",new[]{"a"},Total(400000));
var vb = new VoceVirtualeDev("b","kWh",new[]{"b"},Total(300000));
var vr = ContatoreVirtualeDev.Calcola(vp,new[]{va,vb});
Check(vr.ResiduoMilli==300000&&vr.RamiNonAttribuiti.SequenceEqual(new[]{"c"}),"Virtual meter correct residue");
Check(ContatoreVirtualeDev.Calcola(vp,new[]{va,vb with {Totale=Total(700000)}}).Stato==StatoVirtualeDev.ResiduoNegativo,"Virtual meter negative not clamped");
Check(ContatoreVirtualeDev.Calcola(vp,new[]{va with {Totale=Total(400000) with {Completo=false,TotaleMilli=null}}}).ResiduoMilli is null,"Virtual meter partial total refused");
Check(Rejects(()=>ContatoreVirtualeDev.Calcola(vp,new[]{va,vb with {Rami=new[]{"a"}}})),"Virtual meter overlap refused");
Check(Rejects(()=>ContatoreVirtualeDev.Calcola(vp,new[]{va with {Unita="MWh"}})),"Virtual meter different units refused");
var resetMain=vp with {Totale=partial};
var resetChild=va with {Totale=TotaliSegmentati.Calcola(new[]{new IndiceQualificato(new(t,0,"a"),QualitaLettura.Valida),new IndiceQualificato(new(t.AddMinutes(3),1000,"a"),QualitaLettura.Valida)},t,t.AddMinutes(3),TimeSpan.FromMinutes(3))};
Check(ContatoreVirtualeDev.Calcola(resetMain,new[]{resetChild}).Stato==StatoVirtualeDev.Incompleto,"Virtual meter actual reset result refused");
Check(Rejects(()=>ContatoreVirtualeDev.Calcola(vp,new[]{va with {Totale=Total(400000) with {AUtc=end.AddHours(1)}}})),"Virtual meter different period refused");

string dir=Path.Combine(Path.GetTempPath(),"SwissFM-dev-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try
{
    string db=Path.Combine(dir,"archive.sqlite");
    const string cfg="""{"sensori":[{"codice":"S1","indirizzo":"test/1","unita":"kWh","tipo":"CUMULATIVE","risoluzione_esatta":0.1}],"modelli":[{"codice":"M1","file":"missing.csv","colonna":"E_sys_kWh","sensori":["S1"]}]}""";
    Check(LettoreConfigurazione.Analizza(cfg,cartella:dir).Config is null,"G02 strict validation missing model");
    var degraded=LettoreConfigurazione.AnalizzaConModelloOpzionale(cfg,cartella:dir,consentiModelloAssente:true).Config??throw new Exception("Degraded config not loaded");
    Check(degraded.Sensori[0].RisoluzioneEsatta==0.1m&&degraded.ElencoModelli[0].AssenteAllAvvio,"G01/G02 degraded config and exact resolution");
    var registry=new SwissFm.Collector.Modelli.RegistroModelli(degraded.ElencoModelli,null);
    Check(registry.Ottieni(degraded.ElencoModelli[0]).Modello is null,"G02 no model result while absent");
    File.WriteAllText(Path.Combine(dir,"missing.csv"),"invalid");
    Check(registry.Ottieni(degraded.ElencoModelli[0]).Modello is null,"G02 model stays disabled pending validated reload");
    Check(LettoreConfigurazione.AnalizzaConModelloOpzionale(cfg,cartella:dir,consentiModelloAssente:true).Config is null,"G02 invalid present model not bypassed");
    Check(LettoreConfigurazione.AnalizzaConModelloOpzionale(cfg.Replace("0.1","0.0001"),cartella:dir,consentiModelloAssente:true).Config is null,"G01 unsupported resolution rejected");
    var sensor=new Sensore("S1","Sensor","test/1","value","kWh","CUMULATIVE",1);
    DateTime now=new(2026,12,1,12,0,0,DateTimeKind.Utc);
    byte[] Payload(int value)=>Encoding.UTF8.GetBytes($$"""{"value":{{value}},"ts":"2026-12-01T11:59:00Z"}""");
    using(var a=new Archivio(db,new[]{sensor},Arrivo.DecidiConOra))
    {
        a.Apri();
        using(var legacy=new SqliteConnection(Archivio.Connection(db,"ro")))
        {
            legacy.Open();using var schema=legacy.CreateCommand();
            schema.CommandText="SELECT count(*) FROM sqlite_master WHERE name LIKE '%_dev' OR name='conflitti_letture'";
            Check(Convert.ToInt64(schema.ExecuteScalar())==0,"v044424 default Collector schema has no DEV tables");
        }
        a.AccodaDurevole("test/1",Payload(10),now,false,null,null);Check(a.NumeroSpool()==1,"G02 durable admission");
    }
    // Reopen with a different configuration: pending record still uses original sensor mapping.
    using(var a=new Archivio(db,Array.Empty<Sensore>(),Arrivo.DecidiConOra))
    {
        a.Apri();Check(a.NumeroSpool()==1,"G02 restart replay");
        Check(a.ElaboraPrimoSpool()?.Scritte==1&&a.NumeroSpool()==0,"G02 mapping captured and consumed");
        Check(a.ElaboraPrimoSpool() is null,"G02 no second effect");
        a.ImpostaSensori(new[]{sensor});a.AccodaDurevole("test/1",Payload(11),now,false,null,null);
        Check(a.ElaboraPrimoSpool()?.Doppioni==1,"G02 conflicting duplicate detected");
        Check(a.HaUsatoSpoolDurevole(),"G02 marcatore persistente");
        byte[] malformed=Encoding.UTF8.GetBytes("{\"value\":99,\"swissfm_event_v1\":{\"id\":\"x\"}}");
        Check(a.AccodaDurevole("test/1",malformed,now,false,null,null)==EsitoAccodamento.IdentitaNonValida,"G02 malformed identity quarantined");
        Check(a.AccodaDurevole("test/1",malformed,now,true,null,null)==EsitoAccodamento.IdentitaNonValida&&a.NumeroIdentitaNonValide()==1&&a.NumeroSpool()==0,"G02 quarantine repeat idempotent");
        var strict=sensor with {RisoluzioneEsatta=0.1m};
        a.ImpostaSensori(new[]{strict});
        a.AccodaDurevole("test/1",Encoding.UTF8.GetBytes("{\"value\":10.04,\"ts\":\"2026-12-01T11:59:02Z\"}"),now,false,null,null);
        a.ImpostaSensori(new[]{sensor});
        Check(a.ElaboraPrimoSpool()?.Scritte==0,"G01 captured resolution rejects off-grid despite config change");

        byte[] Identificato(int value,string source="gw1")=>System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { value,ts="2026-12-01T11:59:01Z",swissfm_event_v1=new {source,id="event1"} });
        Check(a.AccodaDurevole("test/1",Identificato(12),now,false,null,null)==EsitoAccodamento.Accodato,"G02 ammissione ID produttore");
        Check(a.AccodaDurevole("test/1",Identificato(12),now,true,null,null)==EsitoAccodamento.DuplicatoIdentico&&a.NumeroSpool()==1,"G02 duplicato prima del replay");
        Check(a.ElaboraPrimoSpool()?.Scritte==1,"G02 elaborazione identificata");
        Check(a.AccodaDurevole("test/1",Identificato(12),now,true,null,null)==EsitoAccodamento.DuplicatoIdentico&&a.NumeroSpool()==0,"G02 duplicato dopo replay");
        Check(a.AccodaDurevole("test/1",Identificato(13),now,false,null,null)==EsitoAccodamento.ConflittoIdentita&&a.NumeroSpool()==0,"G02 conflitto identità non sovrascrive");
        Check(a.AccodaDurevole("test/1",Identificato(12,"gw2"),now,false,null,null)==EsitoAccodamento.Accodato,"G02 sorgenti distinte");
        Check(!Copia.CopiaDiSicurezza(db,Path.Combine(dir,"legacy.sqlite"),false,"dev",now,null,null,null).Riuscito,"G02 backup legacy rifiutato");
        using var conn=new SqliteConnection(Archivio.Connection(db,"ro"));conn.Open();
        using var cmd=conn.CreateCommand();cmd.CommandText="SELECT count(*) FROM conflitti_letture WHERE valore_originale_milli=10000 AND valore_ricevuto_milli=11000";
        Check(Convert.ToInt64(cmd.ExecuteScalar())==1,"G02 conflict quarantined");
        // Separate archive: exact time of arrival cannot collide with the older fixtures.
        using var dupArchive=new Archivio(Path.Combine(dir,"dup.sqlite"),new[]{sensor},Arrivo.DecidiConOra);
        dupArchive.Apri();
        byte[] eventWithoutClock=Encoding.UTF8.GetBytes("{\"value\":10,\"swissfm_event_v1\":{\"source\":\"gw\",\"id\":\"dup1\"}}");
        Check(dupArchive.AccodaDurevoleCore("test/1",eventWithoutClock,now,true,null,null,true)==EsitoAccodamento.Accodato,"v044424 first identified DUP without clock admitted");
        Check(dupArchive.ElaboraPrimoSpool()?.Scritte==1,"v044424 first identified DUP without clock stored");
        Check(dupArchive.AccodaDurevoleCore("test/1",eventWithoutClock,now.AddSeconds(1),true,null,null,true)==EsitoAccodamento.DuplicatoIdentico,"v044424 same identified DUP not stored twice");
        var anonymous=Encoding.UTF8.GetBytes("{\"value\":11}");
        dupArchive.AccodaDurevoleCore("test/1",anonymous,now.AddSeconds(2),true,null,null,true);
        Check(dupArchive.ElaboraPrimoSpool()?.Ripetute==1,"v044424 anonymous DUP without clock remains conservative");
        var retained=Encoding.UTF8.GetBytes("{\"value\":12,\"swissfm_event_v1\":{\"source\":\"gw\",\"id\":\"retained1\"}}");
        dupArchive.AccodaDurevoleCore("test/1",retained,now.AddSeconds(3),true,null,null,false);
        Check(dupArchive.ElaboraPrimoSpool()?.Ripetute==1,"v044424 retained message without clock remains conservative");
    }
    // REV6 · ordinary MQTT receipt ledger (REV5), offline.
    RicevuteOrdinarieRev6.Esegui((ok,name)=>Check(ok,name),dir);
    // R0 REV11 · the backup covers the ordinary MQTT delivery state («stato consegne v1»).
    ImprontaConsegneRev11.Esegui((ok,name)=>Check(ok,name),dir);
    // R0 REV11 · retention of the receipts by age; visible count of the messages without identity and without time.
    RicevuteRev11.Esegui((ok,name)=>Check(ok,name),dir);
}
finally{Directory.Delete(dir,true);}
