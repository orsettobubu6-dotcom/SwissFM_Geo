using System.Globalization;
using System.Text;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.30 · Live telemetry (readings that arrive from a sensor through MQTT) and the estimate of the people present from CO2.
/// The network client is not here (see tools/test_live_mqtt_v0430.py): these checks cover what a message is worth and where it goes.
/// </summary>
static class V0430Checks1
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    internal static byte[] B(string s)=>Encoding.UTF8.GetBytes(s);
    private static long Id(object o)=>Tree(o).GetProperty("id").GetInt64();

    internal sealed class Scene:IDisposable
    {
        public readonly World W;public readonly TelemetryService T;public readonly LiveTelemetryStatus Status=new();
        public readonly LiveTelemetryService Live;public readonly OccupancyService Occ;public readonly long Device;
        public Scene(string root)
        {
            W=new World(root);T=new TelemetryService(W.Db);Live=new LiveTelemetryService(W.Db,Status);Occ=new OccupancyService(W.Db);
            Device=Id(T.AddDevice(W.Manager,new TelemetryDeviceCreate(W.Pid,W.B1,null,"GW-1","MQTT","","","","ACTIVE",null,"Verbale posa")));
        }
        public long Point(string code,string unit="ppm",string kind="INSTANT",string origin="SENSOR",int? sampling=300,long? building=null)
            =>Id(T.AddPoint(W.Manager,new TelemetryPointCreate(W.Pid,building??W.B1,null,origin is "SENSOR" or "METER"?Device:null,code,"Canale "+code,
                unit=="ppm"?13:1,"m_"+code.ToLowerInvariant().Replace('-','_'),unit,kind,origin,sampling,"BUILDING","Verbale posa")));
        public long Bind(long point,string topic,string key="",int? gap=null)=>Id(Live.AddBinding(W.Manager,new LiveBindingCreate(W.Pid,point,topic,key,gap,"Verbale posa")));
        public List<(string At,long Milli,string Quality)> Samples(long point)
        {
            using var c=W.Db.Read();
            return SqliteStore.Rows(c,null,"SELECT observed_at_utc,value_milli,quality FROM fm_telemetry_samples_v031 WHERE point_id=@p0 ORDER BY observed_at_utc",point)
                .Select(r=>((string)r["observed_at_utc"]!,Convert.ToInt64(r["value_milli"],Inv),(string)r["quality"]!)).ToList();
        }
        public void Dispose()=>W.Dispose();
    }
    internal static string Msg(double value,DateTime utc)=>"{\"value\":"+value.ToString("0.###",Inv)+",\"ts\":\""+utc.ToString(Iso,Inv)+"\"}";

    public static void Run(Action<string,Action> check,string root)
    {
        check("CONTRACT v0.4.30 live schema: a new database has the tables, and the start-up step can be repeated",()=>
        {
            using var s=new Scene(root);
            foreach(string t in new[]{"fm_telemetry_live_bindings_v0430","fm_occupancy_models_v0430","fm_occupancy_runtime_v0430"})
                Must(s.W.Count("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@p0",t)==1,"missing "+t);
            s.W.Db.EnsureOperationalIndexes();s.W.Db.EnsureOperationalIndexes();
            Must(s.W.Db.Status().Current,"a database with the live tables is still current: no «aggiorna database»");
        });

        check("CONTRACT v0.4.30 a message: number, JSON, nested name, clock of the sensor; what is not a reading is refused",()=>
        {
            var p=LiveTelemetryService.Parse(B(" 812.5 "),"");Must(p is not null&&p.Value.Value==812.5m&&p.Value.Utc is null,"plain number");
            p=LiveTelemetryService.Parse(B("{\"value\":21.5,\"ts\":\"2026-11-30T10:00:00+01:00\"}"),"");
            Must(p!.Value.Value==21.5m&&p.Value.Utc==new DateTime(2026,11,30,9,0,0,DateTimeKind.Utc),"JSON with a zone: "+p);
            p=LiveTelemetryService.Parse(B("{\"dati\":{\"co2\":\"640\"},\"timestamp\":1790000000}"),"dati.co2");
            Must(p!.Value.Value==640m&&p.Value.Utc==DateTime.UnixEpoch.AddSeconds(1790000000),"nested name, epoch seconds");
            Must(LiveTelemetryService.Parse(B("{\"co2\":640,\"time\":1790000000123}"),"co2")!.Value.Utc==DateTime.UnixEpoch.AddSeconds(1790000000),"epoch milliseconds");
            Must(LiveTelemetryService.Parse(B("{\"on\":true}"),"on")!.Value.Value==1m,"true is 1");
            foreach(string bad in new[]{"","NaN","Infinity","abc","12,5;3","[1,2]","{rotto","{\"value\":null}","{\"altro\":1}","{\"value\":1,\"ts\":\"boh\"}","{\"value\":{\"x\":1}}",new string('1',5000)})
                Must(LiveTelemetryService.Parse(B(bad),"") is null,"must be refused: "+(bad.Length>20?bad[..20]:bad));
            Must(LiveTelemetryService.Parse(new byte[]{0xff,0xfe,0x31},"") is null,"bytes that are not UTF-8");
            Must(LiveTelemetryService.Parse(B("640"),"co2") is null,"a link that expects JSON does not take a bare number");
        });

        check("CONTRACT v0.4.30 a link: exact topic only, a sensor channel only, one per channel, with the right to write and a line in the journal",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1");
            foreach(string bad in new[]{"","edificio/+/co2","edificio/#","$SYS/broker","/a","a/","a//b","a b",new string('x',201)})
                Throws<ArgumentException>(()=>s.Live.AddBinding(w.Manager,new LiveBindingCreate(w.Pid,co2,bad,"",null,"prova")));
            Throws<ArgumentException>(()=>s.Live.AddBinding(w.Manager,new LiveBindingCreate(w.Pid,co2,"e/s/co2","a..b",null,"prova")));
            Throws<ArgumentException>(()=>s.Live.AddBinding(w.Manager,new LiveBindingCreate(w.Pid,co2,"e/s/co2","",0,"prova")));
            Throws<UnauthorizedAccessException>(()=>s.Live.AddBinding(w.Analyst,new LiveBindingCreate(w.Pid,co2,"e/s/co2","",null,"prova")));
            Throws<UnauthorizedAccessException>(()=>s.Live.AddBinding(w.Outsider,new LiveBindingCreate(w.Pid,co2,"e/s/co2","",null,"prova")));
            long manual=s.Point("MAN-1","kW","INSTANT","MANUAL");
            Must(Throws<RuleConflictException>(()=>s.Live.AddBinding(w.Manager,new LiveBindingCreate(w.Pid,manual,"e/s/kw","",null,"prova"))).Code=="LIVE_POINT_ORIGIN","manual channel");
            long id=s.Bind(co2,"e/s/co2");
            Must(w.Count("SELECT min_interval_seconds FROM fm_telemetry_live_bindings_v0430 WHERE id=@p0",id)==150,"default: half the sampling interval");
            Must(Throws<RuleConflictException>(()=>s.Bind(co2,"e/s/altro")).Code=="LIVE_ALREADY_BOUND","one active link per channel");
            Must(s.Live.ActiveTopics().SequenceEqual(new[]{"e/s/co2"}),"topics to subscribe");
            Throws<UnauthorizedAccessException>(()=>s.Live.RetireBinding(w.Analyst,id,new LiveRetire(w.Pid,"prova")));
            Throws<KeyNotFoundException>(()=>s.Live.RetireBinding(w.Manager,id+99,new LiveRetire(w.Pid,"prova")));
            s.Live.RetireBinding(w.Manager,id,new LiveRetire(w.Pid,"Sensore tolto"));
            Must(Throws<RuleConflictException>(()=>s.Live.RetireBinding(w.Manager,id,new LiveRetire(w.Pid,"x"))).Code=="LIVE_ALREADY_RETIRED","retired twice");
            Must(s.Live.ActiveTopics().Count==0,"a retired link is not subscribed");
            s.Bind(co2,"e/s/co2-nuovo");
            Must(w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='telemetry_live_binding'")==3,"create, retire, create in the journal");
            Throws<Microsoft.Data.Sqlite.SqliteException>(()=>w.Sql("UPDATE fm_telemetry_live_bindings_v0430 SET topic='x' WHERE id=@p0",id));
            Throws<Microsoft.Data.Sqlite.SqliteException>(()=>w.Sql("DELETE FROM fm_telemetry_live_bindings_v0430 WHERE id=@p0",id));
            var page=Tree(s.Live.Building(w.Analyst,w.Pid,w.B1));
            Must(page.GetProperty("bindings").GetArrayLength()==2&&!page.GetProperty("can_edit").GetBoolean()&&page.GetProperty("connection").GetProperty("state").GetString()=="OFF","the page for an analyst: "+page);
            Throws<UnauthorizedAccessException>(()=>s.Live.Building(w.Outsider,w.Pid,w.B1));
        });

        check("CONTRACT v0.4.30 arrival: stored once, a repeat is not a second reading, too close is left out, an unknown topic writes nothing",()=>
        {
            using var s=new Scene(root);long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2","",60);
            var t0=DateTime.UtcNow.AddHours(-2);t0=new DateTime(t0.Ticks-t0.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
            var r=s.Live.Ingest("e/s/co2",B(Msg(640,t0)),DateTime.UtcNow);Must(r is{Matched:1,Stored:1},"first: "+r);
            r=s.Live.Ingest("e/s/co2",B(Msg(640,t0)),DateTime.UtcNow);Must(r is{Stored:0,Duplicate:1},"the broker sent it again: "+r);
            r=s.Live.Ingest("e/s/co2",B(Msg(700,t0.AddSeconds(20))),DateTime.UtcNow);Must(r is{Stored:0,TooClose:1},"20 s later with a minimum of 60: "+r);
            r=s.Live.Ingest("e/s/co2",B(Msg(700,t0.AddSeconds(-20))),DateTime.UtcNow);Must(r is{Stored:0,TooClose:1},"20 s earlier: "+r);
            r=s.Live.Ingest("e/s/co2",B(Msg(655.25,t0.AddSeconds(60))),DateTime.UtcNow);Must(r.Stored==1,"exactly the minimum: "+r);
            r=s.Live.Ingest("e/s/co2",B("pippo"),DateTime.UtcNow);Must(r is{Stored:0,Unreadable:1},"not a number: "+r);
            r=s.Live.Ingest("altro/argomento",B("640"),DateTime.UtcNow);Must(r is{Matched:0,Stored:0},"unknown topic: "+r);
            r=s.Live.Ingest("e/s/co2",new byte[5000],DateTime.UtcNow);Must(r is{Stored:0,Unreadable:1},"too large: "+r);
            var rows=s.Samples(co2);
            Must(rows.Count==2&&rows[0]==(t0.ToString(Iso,Inv),640000,"VALID")&&rows[1].Milli==655250,"what is in the channel: "+string.Join(" ",rows));
            var c=Tree(s.Status.Snapshot()).GetProperty("counters");
            Must(c.GetProperty("received").GetInt64()==8&&c.GetProperty("stored").GetInt64()==2&&c.GetProperty("unknown_topic").GetInt64()==1&&c.GetProperty("too_close").GetInt64()==2,"counters: "+c);
        });

        check("CONTRACT v0.4.30 arrival: a clock in the future or absent means the instant of arrival; an impossible value is kept as rejected; a meter that goes down is to verify",()=>
        {
            using var s=new Scene(root);long temp=s.Point("T-1","C"),kwh=s.Point("E-1","kWh","CUMULATIVE","METER");
            s.Bind(temp,"e/s/t","",1);s.Bind(kwh,"e/s/kwh","",1);
            var now=new DateTime(DateTime.UtcNow.Ticks-DateTime.UtcNow.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
            s.Live.Ingest("e/s/t",B("{\"value\":21.4,\"ts\":\"2031-01-01T00:00:00Z\"}"),now.AddMinutes(-30));
            s.Live.Ingest("e/s/t",B("21.6"),now.AddMinutes(-20));
            s.Live.Ingest("e/s/t",B("{\"value\":999,\"ts\":\"1990-01-01T00:00:00Z\"}"),now.AddMinutes(-10));
            var t=s.Samples(temp);
            Must(t.Count==3&&t[0].At==now.AddMinutes(-30).ToString(Iso,Inv)&&t[1]==(now.AddMinutes(-20).ToString(Iso,Inv),21600,"VALID")&&t[2].Quality=="REJECTED"&&t[2].At==now.AddMinutes(-10).ToString(Iso,Inv),"temperature: "+string.Join(" ",t));
            s.Live.Ingest("e/s/kwh",B(Msg(1000,now.AddHours(-3))),now);s.Live.Ingest("e/s/kwh",B(Msg(1010,now.AddHours(-2))),now);
            s.Live.Ingest("e/s/kwh",B(Msg(900,now.AddHours(-1))),now);s.Live.Ingest("e/s/kwh",B(Msg(1020,now.AddMinutes(-30))),now);s.Live.Ingest("e/s/kwh",B(Msg(-5,now.AddMinutes(-5))),now);
            var k=s.Samples(kwh);
            Must(string.Join(",",k.Select(x=>x.Quality))=="VALID,VALID,SUSPECT,VALID,REJECTED","meter index: "+string.Join(" ",k));
            var diff=Tree(s.T.Consumption(s.W.Manager,s.W.Pid,kwh,now.AddHours(-3).ToString(Iso,Inv),now.AddHours(-2).ToString(Iso,Inv)));
            Must(diff.GetProperty("consumption").GetDecimal()==10m,"the difference of indices still works on live readings: "+diff);
            Must(LiveTelemetryService.Quality("pct","INSTANT",100001,null)=="REJECTED"&&LiveTelemetryService.Quality("kW","INSTANT",-5000,null)=="VALID","101 % is impossible, a negative power is not");
        });

        check("CONTRACT v0.4.30 arrival: one message feeds several channels; a building taken out of the portfolio and a retired link receive nothing",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1"),temp=s.Point("T-1","C");
            s.Bind(co2,"gw/sala","co2",1);long bt=s.Bind(temp,"gw/sala","t",1);
            var r=s.Live.Ingest("gw/sala",B("{\"co2\":800,\"t\":22.1}"),DateTime.UtcNow.AddMinutes(-9));
            Must(r is{Matched:2,Stored:2},"both: "+r);
            r=s.Live.Ingest("gw/sala",B("{\"co2\":810}"),DateTime.UtcNow.AddMinutes(-8));Must(r is{Stored:1,Unreadable:1},"only one name present: "+r);
            s.Live.RetireBinding(w.Manager,bt,new LiveRetire(w.Pid,"tolto"));
            r=s.Live.Ingest("gw/sala",B("{\"co2\":820,\"t\":22.3}"),DateTime.UtcNow.AddMinutes(-7));Must(r is{Matched:1,Stored:1},"retired link: "+r);
            w.Sql("UPDATE portfolio_buildings SET valid_to=date('now','-1 day') WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B1);
            r=s.Live.Ingest("gw/sala",B("{\"co2\":830}"),DateTime.UtcNow.AddMinutes(-6));Must(r is{Stored:0,OutOfScope:1},"building no longer in the portfolio: "+r);
            Must(s.Samples(co2).Count==3&&s.Samples(temp).Count==1,"what was written");
        });

        check("CONTRACT v0.4.30 the connection says its state in one sentence",()=>
        {
            var st=new LiveTelemetryStatus();
            Must(Tree(st.Snapshot()).GetProperty("state").GetString()=="OFF","not configured");
            st.Configure("localhost:1883");Must(Tree(st.Snapshot()).GetProperty("state").GetString()=="WAITING","configured, not connected");
            st.Connected(DateTime.UtcNow);var on=Tree(st.Snapshot());
            Must(on.GetProperty("state").GetString()=="CONNECTED"&&on.GetProperty("sentence").GetString()!.Contains("arrivano da sole"),"connected: "+on);
            st.Disconnected("Connection refused",DateTime.UtcNow);var off=Tree(st.Snapshot(true));
            Must(off.GetProperty("state").GetString()=="WAITING"&&off.GetProperty("last_error").GetString()=="Connection refused"&&off.GetProperty("sentence").GetString()!.Contains("riprova da solo"),"lost: "+off);
        });

        check("CONTRACT v0.4.30 occupancy, the formula: exact over any step, never negative, null when it cannot be computed",()=>
        {
            foreach(double dt in new[]{1.0,0.25,1.0/12})
            foreach(int n in new[]{0,3,10,20})
            {
                double eq=420.0+18000.0*n/(120.0*1.5),next=eq+(500.0-eq)*Math.Exp(-1.5*dt);
                double? got=OccupancyService.Estimate(500.0,next,120.0,1.5,dt);
                Must(got is double g&&Math.Abs(g-n)<1e-6,"n="+n+" dt="+dt+" → "+got);
            }
            Must(OccupancyService.Estimate(900,420,120,1.5,1)==0.0,"a room that empties gives zero, not a negative number");
            foreach(var bad in new[]{(500.0,600.0,120.0,1.5,0.0),(500.0,600.0,120.0,0.0,1.0),(500.0,double.NaN,120.0,1.5,1.0),(500.0,600.0,0.0,1.5,1.0)})
                Must(OccupancyService.Estimate(bad.Item1,bad.Item2,bad.Item3,bad.Item4,bad.Item5) is null,"cannot be computed: "+bad);
        });

        check("CONTRACT v0.4.30 occupancy, the model: only on a CO2 channel, a calculated restricted channel, one per channel, journal, analysts do not see it",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1"),temp=s.Point("T-1","C");
            Must(Throws<RuleConflictException>(()=>s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,temp,"120","1.5","Piano"))).Code=="OCC_NOT_CO2","temperature channel");
            foreach(var (v,a) in new[]{("0","1.5"),("120","0"),("abc","1.5"),("120","99"),("120.12345","1.5")})
                Throws<ArgumentException>(()=>s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,v,a,"Piano")));
            Throws<UnauthorizedAccessException>(()=>s.Occ.AddModel(w.Analyst,new OccupancyModelCreate(w.Pid,co2,"120","1.5","Piano")));
            Throws<UnauthorizedAccessException>(()=>s.Occ.AddModel(w.Outsider,new OccupancyModelCreate(w.Pid,co2,"120","1.5","Piano")));
            var made=Tree(s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,"120","1,5","Piano del locale")));
            long target=made.GetProperty("target_point_id").GetInt64(),id=made.GetProperty("id").GetInt64();
            using(var c=w.Db.Read())
            {
                var p=SqliteStore.Row(c,null,"SELECT channel_code,origin,privacy_class,unit_code,sensor_family,label FROM fm_telemetry_points_v031 WHERE id=@p0",target)!;
                string G(string k)=>(string)p[k]!;
                Must(G("channel_code")=="CO2-1_OCC"&&G("origin")=="CALCULATED"&&G("privacy_class")=="RESTRICTED"&&G("unit_code")=="count"&&G("label").StartsWith("Occupanti stimati"),"the calculated channel: "+string.Join(",",p.Values));
            }
            Must(Throws<RuleConflictException>(()=>s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,"120","1.5","Piano"))).Code=="OCC_ALREADY","second model");
            Must(Tree(s.Occ.Building(w.Analyst,w.Pid,w.B1)).GetProperty("models").GetArrayLength()==0&&Tree(s.Occ.Building(w.Manager,w.Pid,w.B1)).GetProperty("models").GetArrayLength()==1,"analyst sees none, manager sees one");
            Must(!Tree(s.T.Building(w.Analyst,w.Pid,w.B1)).GetProperty("points").EnumerateArray().Any(x=>x.GetProperty("id").GetInt64()==target),"the estimated channel is not in the sheet of an analyst");
            s.Occ.RetireModel(w.Manager,id,new LiveRetire(w.Pid,"Locale cambiato"));
            Must(Tree(s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,"150","2","Nuovo piano"))).GetProperty("channel_code").GetString()=="CO2-1_OCC2","a new model after a retired one takes a new channel");
            Must(w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='occupancy_model'")==3,"journal");
        });

        check("CONTRACT v0.4.30 occupancy, the estimate: ten people read every five minutes are ten people; nothing across a hole; repeating writes nothing twice",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2","",1);
            long target=Tree(s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,"120","1.5","Piano"))).GetProperty("target_point_id").GetInt64();
            var t0=DateTime.UtcNow.AddHours(-9);t0=new DateTime(t0.Ticks-t0.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
            var rnd=new Random(7);double c=420.0;
            // two hours with ten people, a hole of four hours, then one hour with four people; sensor noise of a few ppm
            void Feed(DateTime from,int steps,int people)
            {
                for(int i=0;i<steps;i++)
                {
                    double eq=420.0+18000.0*people/(120.0*1.5);c=eq+(c-eq)*Math.Exp(-1.5*5.0/60.0);
                    s.Live.Ingest("e/s/co2",B(Msg(c+(rnd.NextDouble()-0.5)*10.0,from.AddMinutes(5*i))),DateTime.UtcNow);
                }
            }
            Feed(t0,24,10);
            var run=s.Occ.ComputePending();Must(run is{Models:1,Failed:0}&&run.Estimates==22,"first part: "+run.Estimates+" estimates (the first two readings have no reference ten minutes back)");
            Must(s.Occ.ComputePending().Estimates==0,"nothing new, nothing written");
            var first=s.Samples(target);
            Must(first.Skip(6).All(x=>Math.Abs(x.Milli/1000-10)<=1)&&Math.Abs(first.Skip(6).Average(x=>x.Milli/1000.0)-10.0)<0.5,"about ten people: "+string.Join(",",first.Select(x=>x.Milli/1000)));
            c=420.0;Feed(t0.AddHours(6),12,4);
            run=s.Occ.ComputePending();Must(run.Estimates==10,"after the hole the first two readings again have no reference: "+run.Estimates);
            var all=s.Samples(target);
            Must(all.Count==32&&all.Skip(22).Skip(4).All(x=>Math.Abs(x.Milli/1000-4)<=1),"about four people: "+string.Join(",",all.Skip(22).Select(x=>x.Milli/1000)));
            Must(all.All(x=>x.Quality=="VALID")&&w.Count("SELECT COUNT(*) FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND evidence_ref LIKE 'Stima dalla CO₂%'",target)==32,"every estimate says it is an estimate");
        });

        check("CONTRACT v0.4.30 occupancy: readings typed by hand are used too, readings not valid are not, and a retired model stops",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-M","ppm","INSTANT","MANUAL");
            var made=Tree(s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,"120","1.5","Piano")));long target=made.GetProperty("target_point_id").GetInt64();
            var t0=DateTime.UtcNow.AddHours(-3);t0=new DateTime(t0.Ticks-t0.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
            string At(int minutes)=>t0.AddMinutes(minutes).ToString(Iso,Inv);
            s.T.AddSamples(w.Manager,new TelemetrySampleBatch(w.Pid,co2,new List<TelemetrySampleItem>{
                new(At(0),"420","VALID",false,"","Lettura"),new(At(30),"900","VALID",false,"","Lettura"),new(At(60),"5000","SUSPECT",false,"","Lettura"),new(At(90),"1100","VALID",false,"","Lettura")}));
            Must(s.Occ.ComputePending().Estimates==2&&s.Samples(target).Select(x=>x.At).SequenceEqual(new[]{At(30),At(90)}),"two estimates, none on the reading to verify: "+string.Join(" ",s.Samples(target)));
            s.Occ.RetireModel(w.Manager,made.GetProperty("id").GetInt64(),new LiveRetire(w.Pid,"fine prova"));
            s.T.AddSamples(w.Manager,new TelemetrySampleBatch(w.Pid,co2,new List<TelemetrySampleItem>{new(At(120),"1000","VALID",false,"","Lettura")}));
            Must(s.Occ.ComputePending() is{Models:0,Estimates:0}&&s.Samples(target).Count==2,"a retired model computes nothing");
        });
    }
}
