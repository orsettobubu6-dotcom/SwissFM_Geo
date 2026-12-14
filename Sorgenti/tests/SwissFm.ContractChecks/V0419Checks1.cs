using System.Globalization;
using SwissFm.Application;
using static DiagnosticsChecks;

/// <summary>v0.4.19 · Agent 1 — telemetry: the rule of a period is not the rule of a reading, 31 Swiss calendar days for the
/// energy analysis, the earliest date accepted, field names in words.</summary>
static class V0419Checks1
{
    private static string Iso(DateTime d)=>d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
    private static TelemetrySampleBatch One(long pid,long point,string at,string value="1",string evidence="prova")
        =>new(pid,point,new(){new TelemetrySampleItem(at,value,"VALID",false,"",evidence)});

    public static void Run(Action<string,Action> check,string root)
    {
        check("v0.4.19 telemetry: a period ending in the future is accepted and shows the reading of today",()=>
        {
            using var w=new World(root);var t=new TelemetryService(w.Db);
            long kwh=w.Point(w.B1,"KWH-1","kWh","CUMULATIVE");
            var now=DateTime.UtcNow;now=new DateTime(now.Year,now.Month,now.Day,now.Hour,now.Minute,0,DateTimeKind.Utc);
            t.AddSamples(w.Manager,One(w.Pid,kwh,Iso(now.AddDays(-2)),"100"));
            t.AddSamples(w.Manager,One(w.Pid,kwh,Iso(now.AddMinutes(-5)),"104.5"));
            // the interface asks for the last second of today in Switzerland: up to 24 hours ahead
            var series=Tree(t.Series(w.Manager,w.Pid,kwh,Iso(now.AddDays(-30)),Iso(now.AddHours(23)),500));
            Must(series.GetProperty("samples").GetArrayLength()==2,"both readings, the one of today included: "+series);
            var far=Tree(t.Series(w.Manager,w.Pid,kwh,Iso(now.AddDays(-30)),"9999-12-31T23:59:59Z",500));
            Must(far.GetProperty("samples").GetArrayLength()==2,"an end far in the future is cut, not refused");
            var delta=Tree(t.Consumption(w.Manager,w.Pid,kwh,Iso(now.AddDays(-2)),Iso(now.AddHours(23))));
            Must(delta.GetProperty("consumption").GetDecimal()==4.5m,"difference of indices up to today: "+delta);
            var single=Tree(t.Series(w.Manager,w.Pid,kwh,Iso(now.AddDays(-2)),Iso(now.AddDays(-2)),500));
            Must(single.GetProperty("samples").GetArrayLength()==1,"a period of one instant stays valid for the series");
        });
        check("v0.4.19 telemetry: an inverted period has its own sentence; a reading in the future is still refused",()=>
        {
            using var w=new World(root);var t=new TelemetryService(w.Db);
            long kwh=w.Point(w.B1,"KWH-1","kWh","CUMULATIVE");
            var ex=Throws<ArgumentException>(()=>t.Series(w.Manager,w.Pid,kwh,"2026-11-20T00:00:00Z","2026-11-10T00:00:00Z",500));
            Must(ex.Message.Contains("la data di fine viene prima della data d'inizio",StringComparison.Ordinal),ex.Message);
            ex=Throws<ArgumentException>(()=>t.Consumption(w.Manager,w.Pid,kwh,"2026-11-20T00:00:00Z","2026-11-20T00:00:00Z"));
            Must(ex.Message.Contains("data di fine",StringComparison.Ordinal),ex.Message);
            ex=Throws<ArgumentException>(()=>t.Series(w.Manager,w.Pid,kwh,"","2026-11-10T00:00:00Z",500));
            Must(ex.Message.Contains("Inizio del periodo",StringComparison.Ordinal),ex.Message);
            ex=Throws<ArgumentException>(()=>t.AddSamples(w.Manager,One(w.Pid,kwh,Iso(DateTime.UtcNow.AddHours(2)))));
            Must(ex.Message=="La lettura non può avere una data e ora future.",ex.Message);
        });
        check("v0.4.19 telemetry: readings and dates before 2000 are refused with a sentence",()=>
        {
            using var w=new World(root);var t=new TelemetryService(w.Db);
            long kwh=w.Point(w.B1,"KWH-1","kWh","CUMULATIVE");
            foreach(var old in new[]{"0001-01-01T00:00:00Z","1970-01-01T00:00:00Z","1999-12-31T23:59:59Z"})
            {
                var ex=Throws<ArgumentException>(()=>t.AddSamples(w.Manager,One(w.Pid,kwh,old)));
                Must(ex.Message.Contains("dal 01.01.2000 in poi",StringComparison.Ordinal),old+": "+ex.Message);
            }
            t.AddSamples(w.Manager,One(w.Pid,kwh,"2000-01-01T00:00:00Z"));
            TelemetryDeviceCreate Dev(string code,string? on)=>new(w.Pid,w.B1,null,code,"MANUAL","","","","ACTIVE",on,"prova");
            var e2=Throws<ArgumentException>(()=>t.AddDevice(w.Manager,Dev("D-1900","1900-01-01")));
            Must(e2.Message.Contains("data di messa in servizio",StringComparison.Ordinal)&&e2.Message.Contains("01.01.2000",StringComparison.Ordinal),e2.Message);
            t.AddDevice(w.Manager,Dev("D-2000","2000-01-01"));
            Must(w.Count("SELECT count(*) FROM fm_telemetry_samples_v031 WHERE observed_at_utc<'2000-01-01'")==0,"nothing before 2000 was saved");
        });
        check("v0.4.19 telemetry: messages name fields in words, not with internal names",()=>
        {
            using var w=new World(root);var t=new TelemetryService(w.Db);
            long kwh=w.Point(w.B1,"KWH-1","kWh","CUMULATIVE");
            var ex=Throws<ArgumentException>(()=>t.AddSamples(w.Manager,One(w.Pid,kwh,"2026-11-01T00:00:00Z","1e3")));
            Must(ex.Message.StartsWith("Numero non valido: valore.",StringComparison.Ordinal),ex.Message);
            ex=Throws<ArgumentException>(()=>t.AddSamples(w.Manager,One(w.Pid,kwh,"2026-11-01T00:00:00Z","1","")));
            Must(!ex.Message.Contains("evidence_ref",StringComparison.Ordinal)&&ex.Message.Contains("prova documentale",StringComparison.Ordinal),ex.Message);
            ex=Throws<ArgumentException>(()=>t.AddDevice(w.Manager,new TelemetryDeviceCreate(w.Pid,w.B1,null,"D1","FAX","","","","ACTIVE",null,"prova")));
            Must(ex.Message=="Valore non ammesso: protocollo.",ex.Message);
        });
        check("v0.4.19 energy: 31 Swiss calendar days with the change of time pass, 32 do not, also in the comparison",()=>
        {
            using var w=new World(root);var e=new EnergyAnalyticsService(w.Db);
            long kw=w.Point(w.B1,"KW-1");
            // 01.10–31.10.2026 in Swiss time: 745 hours (the clocks go back on 25.10)
            var october=e.Profile(w.Manager,w.Pid,kw,"2026-09-30T22:00:00Z","2026-10-31T23:00:00Z");
            Must(october.ToUtc=="2026-10-31T23:00:00Z","whole October analysed");
            // 01.03–31.03.2026: 743 hours
            e.Profile(w.Manager,w.Pid,kw,"2026-02-28T23:00:00Z","2026-03-31T22:00:00Z");
            var ex=Throws<ArgumentException>(()=>e.Profile(w.Manager,w.Pid,kw,"2026-09-30T22:00:00Z","2026-11-01T23:00:00Z"));
            Must(ex.Message.Contains("al massimo 31 giorni",StringComparison.Ordinal),ex.Message);
            ex=Throws<ArgumentException>(()=>e.Profile(w.Manager,w.Pid,kw,"2025-12-31T23:00:00Z","2026-02-01T23:00:00Z"));
            Must(ex.Message.Contains("al massimo 31 giorni",StringComparison.Ordinal),"32 days in winter: "+ex.Message);
            // the comparison asks for October and for the 745 hours before it, as the interface does
            var cmp=Tree(e.Compare(w.Manager,w.Pid,kw,"2026-08-30T21:00:00Z","2026-09-30T22:00:00Z","2026-09-30T22:00:00Z","2026-10-31T23:00:00Z"));
            Must(cmp.GetProperty("periods_equal_duration").GetBoolean(),"same duration: "+cmp.GetProperty("periods_equal_duration"));
            ex=Throws<ArgumentException>(()=>e.Profile(w.Manager,w.Pid,kw,"2026-10-10T00:00:00Z","2026-10-01T00:00:00Z"));
            Must(ex.Message.Contains("la data di fine deve venire dopo",StringComparison.Ordinal),ex.Message);
        });
        check("v0.4.19 energy: an analysis ending today is cut to now, not refused",()=>
        {
            using var w=new World(root);var e=new EnergyAnalyticsService(w.Db);
            long kw=w.Point(w.B1,"KW-1");
            var now=DateTime.UtcNow;
            var p=e.Profile(w.Manager,w.Pid,kw,Iso(now.AddDays(-3)),Iso(now.AddHours(20)));
            Must(DateTime.Parse(p.ToUtc,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal)<=DateTime.UtcNow.AddMinutes(11),"end cut: "+p.ToUtc);
            var ex=Throws<ArgumentException>(()=>e.Profile(w.Manager,w.Pid,kw,Iso(now.AddDays(2)),Iso(now.AddDays(3))));
            Must(ex.Message.Contains("comincia nel futuro",StringComparison.Ordinal),ex.Message);
            w.Sql("UPDATE fm_telemetry_points_v031 SET sampling_seconds=60 WHERE id=@p0",kw);
            var m=Throws<InvalidOperationException>(()=>e.Profile(w.Manager,w.Pid,kw,Iso(now.AddDays(-1)),Iso(now)));
            Must(!m.Message.Contains("v0.3.3",StringComparison.Ordinal)&&m.Message.Contains("15 minuti",StringComparison.Ordinal),m.Message);
        });
    }
}
