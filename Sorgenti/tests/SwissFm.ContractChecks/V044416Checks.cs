using System.Globalization;
using SwissFm.Application;
using static DiagnosticsChecks;
using static V0430Checks1;

static class V044416Checks
{
    private const string Archive="00000000-0000-4000-8000-000000000001";
    private static string Endpoint=>new('a',64);
    private static string Anchor=>new('b',64);
    private static DateTime Now()=>DateTime.UnixEpoch.AddSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private static string Stamp(DateTime utc)=>utc.ToString(CollectorCheckpointStore.Iso,CultureInfo.InvariantCulture);
    private static CollectorCheckpoint Open(Scene s,DateTime now)=>new CollectorCheckpointStore(s.W.Db).Open(Endpoint,Archive,Stamp(now.AddDays(-30)),now);
    public static void Run(Action<string,Action> check,string root)
    {
        check("V044416 fingerprint UTF-8 canonical test vector",()=>
            Must(CollectorPageContract.Fingerprint(7,"é/s","t","2026-01-01T00:00:00Z",1234,"VALID","","SENSORE")==
                "9a23a50e57b2b4866d4d3bfee54b0a1e73bb10e8d3386a663e6220d66ee17234","anchor mismatch"));
        check("V044416 checkpoint initialization and pin",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);var store=new CollectorCheckpointStore(s.W.Db);
            Must(cp.LastId==0&&cp.Anchor==""&&store.HasCheckpoint(),"initial state");
            Must(store.Open(Endpoint,Archive,cp.FromUtc,now)==cp,"reopen");
            Throws<InvalidOperationException>(()=>store.Open(new string('c',64),Archive,cp.FromUtc,now));
            Throws<InvalidOperationException>(()=>store.Open(Endpoint,"00000000-0000-4000-8000-000000000002",cp.FromUtc,now));
            Throws<InvalidOperationException>(()=>store.Open(Endpoint,Archive,Stamp(now.AddDays(-29)),now));
        });
        check("V044416 preview does not pin an unverified source",()=>
        {
            using var s=new Scene(root);var now=Now();var store=new CollectorCheckpointStore(s.W.Db);
            Must(s.W.Count("SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('fm_collector_checkpoint_dev','fm_collector_receipts_dev','fm_collector_dispositions_dev','fm_collector_receipt_origin_dev')")==0,"fresh Geo archive has no durable tables");
            var preview=store.Open(Endpoint,Archive,Stamp(now.AddDays(-30)),now,initialize:false);
            Must(s.W.Count("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='fm_collector_checkpoint_dev'")==0,"preview does not migrate");
            Must(preview.LastId==0&&!store.HasCheckpoint(),"no persistent state before first valid page");
            Must(store.Open(Endpoint,Archive,preview.FromUtc,now)==preview&&store.HasCheckpoint(),"confirmed pin");
        });
        check("V044416 initial 90 day bound",()=>
        {
            using var s=new Scene(root);var now=Now();var store=new CollectorCheckpointStore(s.W.Db);
            Throws<InvalidOperationException>(()=>store.Open(Endpoint,Archive,Stamp(now.AddDays(-91)),now));
            Must(!store.HasCheckpoint(),"invalid initial request cannot initialize");
        });
        check("V044416 resume window stays pinned after long downtime",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);
            Must(new CollectorCheckpointStore(s.W.Db).Open(Endpoint,Archive,cp.FromUtc,now.AddDays(180))==cp,"no moving historical window");
        });
        check("V044416 archive and anchor high-water contract",()=>
        {
            var cp=new CollectorCheckpoint(Endpoint,Archive,"2026-01-01T00:00:00Z",7,Anchor,10);
            Must(CollectorCheckpointStore.ValidPage(cp,Archive,Anchor,10),"same anchor");
            Must(!CollectorCheckpointStore.ValidPage(cp,Archive,Anchor,9),"rollback");
            Must(!CollectorCheckpointStore.ValidPage(cp,Archive,null,10),"missing anchor");
            Must(!CollectorCheckpointStore.ValidPage(cp,Archive,new string('c',64),10),"altered anchor");
            Must(!CollectorCheckpointStore.ValidPage(cp,null,Anchor,10),"missing identity");
        });
        check("V044416 original historical timestamp with bound",()=>
        {
            var now=Now();var from=now.AddDays(-30);
            Must(LiveTelemetryService.IstanteStoricoAmmesso(now.AddDays(-15),now,from),"historical");
            Must(!LiveTelemetryService.IstanteStoricoAmmesso(from.AddSeconds(-1),now,from),"too old");
            Must(!LiveTelemetryService.IstanteStoricoAmmesso(now.AddMinutes(11),now,from),"future");
            Must(!LiveTelemetryService.IstanteStoricoAmmesso(from.AddMilliseconds(1),now,from),"subsecond");
        });
        check("V044416 real ingestion and checkpoint atomic on stale CAS",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=s.Point("CO2-HIST");
            // Synthetic fixture: an existing historical binding, not a retroactive update to a real binding.
            s.W.Sql("""
                INSERT INTO fm_telemetry_live_bindings_v0430(portfolio_id,point_id,topic,value_key,min_interval_seconds,evidence_ref,created_by,created_at_utc)
                VALUES(@p0,@p1,'e/hist','',1,'test',@p2,@p3)
                """,s.W.Pid,point,s.W.Manager.Id,Stamp(now.AddDays(-20)));
            var at=now.AddDays(-15);
            var r=s.Live.IngestCheckpointedReading("e/hist","",640m,at,now,false,new(cp,7,Anchor,10));
            Must(r.Stored==1&&s.Samples(point).Single().At==Stamp(at),"historical reading must not be moved");
            var resumed=Open(s,now);Must(resumed.LastId==7&&resumed.HighWater==10,"durable cursor");
            Throws<InvalidOperationException>(()=>s.Live.IngestCheckpointedReading("e/hist","",650m,at.AddMinutes(1),now,false,new(cp,8,Anchor,10)));
            Must(s.Samples(point).Count==1&&Open(s,now)==resumed,"stale writer rolls back sample");
        });
        check("V044416 no retroactive link and unknown topic disposition",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=s.Point("CO2-NEW");s.Bind(point,"e/new","",1);
            var r=s.Live.IngestCheckpointedReading("e/new","",640m,now.AddDays(-15),now,false,new(cp,7,Anchor,10));
            Must(r.OutOfScope==1&&s.Samples(point).Count==0,"no retroactive link");
            var resumed=Open(s,now);
            r=s.Live.IngestCheckpointedReading("e/unknown","",1m,now.AddDays(-15),now,false,new(resumed,8,Anchor,10));
            Must(r.Matched==0&&Open(s,now).LastId==8,"unknown disposition advances explicitly");
            Must(s.W.Count("SELECT unmatched FROM fm_collector_checkpoint_dev")==1&&s.W.Count("SELECT out_of_scope FROM fm_collector_checkpoint_dev")==1,"durable exclusions");
        });
    }
}
