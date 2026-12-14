using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;
using static V0430Checks1;

/// <summary>v0.4.30 · The defects found by the independent review of the live telemetry, each with its check.</summary>
static class V0430Checks2
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    private static DateTime Now(){var n=DateTime.UtcNow;return new DateTime(n.Ticks-n.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);}

    public static void Run(Action<string,Action> check,string root)
    {
        check("CONTRACT v0.4.30 review: the address of a sensor belongs to one portfolio (nobody receives a copy of the readings of another portfolio)",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2");
            long dev=Tree(s.T.AddDevice(w.Outsider,new TelemetryDeviceCreate(w.Other,w.B3,null,"GW-X","MQTT","","","","ACTIVE",null,"prova"))).GetProperty("id").GetInt64();
            long theirs=Tree(s.T.AddPoint(w.Outsider,new TelemetryPointCreate(w.Other,w.B3,null,dev,"SPIA","Canale spia",13,"co2","ppm","INSTANT","SENSOR",300,"BUILDING","prova"))).GetProperty("id").GetInt64();
            var ex=Throws<RuleConflictException>(()=>s.Live.AddBinding(w.Outsider,new LiveBindingCreate(w.Other,theirs,"e/s/co2","",null,"prova")));
            Must(ex.Code=="LIVE_TOPIC_TAKEN","refused with a stable code: "+ex.Code);
            Must(s.Live.Ingest("e/s/co2",B("640"),Now()) is{Matched:1,Stored:1},"one message, one channel");
            long second=s.Point("CO2-2");s.Bind(second,"e/s/co2");   // inside the same portfolio a second channel on the same address is allowed
        });

        check("CONTRACT v0.4.30 review: a message the broker kept or sent again, without the clock of the sensor, is not a new reading",()=>
        {
            using var s=new Scene(root);long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2","",1);var now=Now();
            Must(s.Live.Ingest("e/s/co2",B("640"),now.AddMinutes(-20),true) is{Stored:0,Repeated:1},"kept message without a clock");
            Must(s.Live.Ingest("e/s/co2",B("640"),now.AddMinutes(-10),true) is{Stored:0,Repeated:1},"again at the next reconnection");
            Must(s.Live.Ingest("e/s/co2",B(Msg(640,now.AddMinutes(-30))),now,true).Stored==1,"with the clock of the sensor it is a reading, once");
            Must(s.Live.Ingest("e/s/co2",B(Msg(640,now.AddMinutes(-30))),now,true) is{Stored:0,Duplicate:1},"and only once");
            Must(s.Samples(co2).Count==1&&Tree(s.Status.Snapshot()).GetProperty("counters").GetProperty("repeated").GetInt64()==2,"one reading in the channel, two repeats counted");
        });

        check("CONTRACT v0.4.30 review: a wrong value next to a right one does not hide it; a meter reading that arrives late and too high is to verify; a backlog older than a week is not believed",()=>
        {
            using var s=new Scene(root);long hum=s.Point("UR-1","pct"),kwh=s.Point("E-1","kWh","CUMULATIVE","METER");
            s.Bind(hum,"e/s/ur","",120);s.Bind(kwh,"e/s/kwh","",1);var now=Now();
            s.Live.Ingest("e/s/ur",B(Msg(255,now.AddSeconds(-90))),now);
            Must(s.Live.Ingest("e/s/ur",B(Msg(45,now.AddSeconds(-60))),now).Stored==1,"the right reading 30 s after an impossible one is kept");
            Must(string.Join(",",s.Samples(hum).Select(x=>x.Quality))=="REJECTED,VALID","both visible");
            s.Live.Ingest("e/s/kwh",B(Msg(1000,now.AddHours(-3))),now);s.Live.Ingest("e/s/kwh",B(Msg(2000,now.AddHours(-1))),now);
            s.Live.Ingest("e/s/kwh",B(Msg(3000,now.AddHours(-2))),now);
            Must(s.Samples(kwh).Single(x=>x.Milli==3000000).Quality=="SUSPECT","3000 between 1000 and 2000 is not a valid index");
            s.Live.Ingest("e/s/kwh",B(Msg(2500,now.AddDays(-30))),now.AddMinutes(-5));
            Must(s.Samples(kwh).Any(x=>x.At==now.AddMinutes(-5).ToString(Iso,Inv)&&x.Milli==2500000),"a clock a month old is replaced by the instant of arrival");
        });

        check("CONTRACT v0.4.30 review: occupancy also for readings that arrive late or after a sensor with its clock ahead; it stops while the building is out of the portfolio",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2","",1);
            long target=Tree(s.Occ.AddModel(w.Manager,new OccupancyModelCreate(w.Pid,co2,"120","1.5","Piano"))).GetProperty("target_point_id").GetInt64();
            var now=Now();string At(int m)=>now.AddMinutes(m).ToString(Iso,Inv);
            s.Live.Ingest("e/s/co2",B(Msg(500,now.AddMinutes(-120))),now);s.Live.Ingest("e/s/co2",B(Msg(800,now.AddMinutes(-60))),now);
            Must(s.Occ.ComputePending().Estimates==1,"first estimate");
            s.Live.Ingest("e/s/co2",B(Msg(700,now.AddMinutes(-90))),now);   // arrives after the estimates have run
            Must(s.Occ.ComputePending().Estimates==1&&s.Samples(target).Any(x=>x.At==At(-90)),"the late reading has its estimate: "+string.Join(" ",s.Samples(target).Select(x=>x.At)));
            s.Live.Ingest("e/s/co2",B(Msg(900,now.AddMinutes(9))),now);s.Occ.ComputePending();   // a clock nine minutes ahead
            s.Live.Ingest("e/s/co2",B(Msg(850,now.AddMinutes(-15))),now);
            Must(s.Occ.ComputePending().Estimates==1&&s.Samples(target).Any(x=>x.At==At(-15)),"a normal reading after a clock ahead still has its estimate");
            w.Sql("UPDATE portfolio_buildings SET valid_to=date('now','-1 day') WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B1);
            w.Sql("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,evidence_ref) VALUES(@p0,@p1,950000,'VALID','x')",co2,At(-2));
            int before=s.Samples(target).Count;
            Must(s.Occ.ComputePending().Estimates==0&&s.Samples(target).Count==before,"no estimate for a building taken out of the portfolio");
        });

        check("CONTRACT v0.4.30 review: who retired a link cannot be rewritten; the address of the broker and the text of an error are for the administrator only",()=>
        {
            using var s=new Scene(root);var w=s.W;long co2=s.Point("CO2-1");long id=s.Bind(co2,"e/s/co2");
            s.Live.RetireBinding(w.Manager,id,new LiveRetire(w.Pid,"tolto"));
            Throws<Microsoft.Data.Sqlite.SqliteException>(()=>w.Sql("UPDATE fm_telemetry_live_bindings_v0430 SET retired_by=@p1 WHERE id=@p0",id,w.Admin.Id));
            Must(s.Live.RetiredTopics().SequenceEqual(new[]{"e/s/co2"}),"a topic with no link left is to be unsubscribed");
            s.Status.Configure("broker.interno:1883");s.Status.Disconnected("SQLite Error 1: no such table",DateTime.UtcNow);
            var manager=Tree(s.Live.Building(w.Manager,w.Pid,w.B1)).GetProperty("connection");var admin=Tree(s.Live.Building(w.Admin,w.Pid,w.B1)).GetProperty("connection");
            Must(manager.GetProperty("broker").GetString()==""&&manager.GetProperty("last_error").GetString()==""&&manager.GetProperty("state").GetString()=="WAITING","a manager sees the state, not the details: "+manager);
            Must(admin.GetProperty("broker").GetString()=="broker.interno:1883"&&admin.GetProperty("last_error").GetString()!.StartsWith("SQLite"),"the administrator sees them: "+admin);
            s.Status.Connected(DateTime.UtcNow);s.Status.Problem("Collegato, ma il punto di raccolta rifiuta un indirizzo dei sensori: controllare i permessi dell'utente del collegamento.");
            Must(Tree(s.Status.Snapshot()).GetProperty("sentence").GetString()!.Contains("rifiuta"),"a refused subscription is said in the sentence");
        });
    }
}
