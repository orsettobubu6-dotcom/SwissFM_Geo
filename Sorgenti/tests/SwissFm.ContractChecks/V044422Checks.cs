using System.Globalization;
using Microsoft.Data.Sqlite;
using SwissFm.Application;
using static DiagnosticsChecks;
using static V0430Checks1;

// Native, real service and real database tests. No production archive or HTTP endpoint.
static class V044422Checks
{
    private const string Archive="00000000-0000-4000-8000-000000000001";
    private static DateTime Now()=>DateTime.UnixEpoch.AddSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private static string Stamp(DateTime utc)=>utc.ToString(CollectorCheckpointStore.Iso,CultureInfo.InvariantCulture);
    private static CollectorCheckpoint Open(Scene s,DateTime now)=>new CollectorCheckpointStore(s.W.Db).Open(new string('a',64),Archive,Stamp(now.AddDays(-30)),now);
    private static long Point(Scene s,DateTime now)
    {
        long point=s.Point("CO2-BATCH");
        s.W.Sql("""
            INSERT INTO fm_telemetry_live_bindings_v0430(portfolio_id,point_id,topic,value_key,min_interval_seconds,evidence_ref,created_by,created_at_utc)
            VALUES(@p0,@p1,'e/batch','',1,'test',@p2,@p3)
            """,s.W.Pid,point,s.W.Manager.Id,Stamp(now.AddDays(-20)));
        return point;
    }
    private static CollectorBatchReading Row(long id,DateTime at,decimal value=640m,string topic="e/batch")
        =>new(id,new string('b',64),topic,"",value,at,false);
    private static void AssertEmpty(Scene s,long point,CollectorCheckpoint before,DateTime now)
    {
        Must(s.Samples(point).Count==0,"unexpected sample");
        Must(s.W.Count("SELECT count(*) FROM fm_collector_receipts_dev")==0,"unexpected receipt");
        Must(s.W.Count("SELECT count(*) FROM fm_collector_dispositions_dev")==0,"unexpected disposition");
        Must(Open(s,now)==before,"unexpected checkpoint");
    }
    public static void Run(Action<string,Action> check,string root)
    {
        check("V044422 native batch commit and receipts",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=Point(s,now);var at=now.AddDays(-15);
            var result=s.Live.IngestCheckpointedBatch(cp,10,new[]{Row(7,at),Row(8,at.AddMinutes(1),650m)},now,CancellationToken.None);
            Must(result.Outcomes.Count==2&&result.Outcomes.All(x=>x.Stored==1),"both measurements stored");
            Must(result.Checkpoint.LastId==8&&Open(s,now)==result.Checkpoint,"durable checkpoint");
            Must(s.Samples(point).Count==2&&s.W.Count("SELECT count(*) FROM fm_collector_receipts_dev")==2&&s.W.Count("SELECT count(*) FROM fm_collector_dispositions_dev")==2,"individual evidence");
        });
        check("V044422 native batch rollback on second receipt failure",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=Point(s,now);var at=now.AddDays(-15);
            s.W.Sql("CREATE TRIGGER test_abort_receipt BEFORE INSERT ON fm_collector_receipts_dev WHEN NEW.row_id=8 BEGIN SELECT RAISE(ABORT,'injected test failure'); END;");
            Throws<SqliteException>(()=>s.Live.IngestCheckpointedBatch(cp,10,new[]{Row(7,at),Row(8,at.AddMinutes(1))},now,CancellationToken.None));
            AssertEmpty(s,point,cp,now);
            s.W.Sql("DROP TRIGGER test_abort_receipt");
            var result=s.Live.IngestCheckpointedBatch(cp,10,new[]{Row(7,at),Row(8,at.AddMinutes(1))},now,CancellationToken.None);
            Must(result.Checkpoint.LastId==8&&s.Samples(point).Count==2,"retry succeeds");
        });
        check("V044422 native batch pre-cancelled leaves archive untouched",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=Point(s,now);
            using var stop=new CancellationTokenSource();stop.Cancel();
            Throws<OperationCanceledException>(()=>s.Live.IngestCheckpointedBatch(cp,10,new[]{Row(7,now.AddDays(-15))},now,stop.Token));
            AssertEmpty(s,point,cp,now);
        });
        check("V044422 native invalid later row rejects whole batch",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=Point(s,now);var at=now.AddDays(-15);
            Throws<ArgumentException>(()=>s.Live.IngestCheckpointedBatch(cp,10,new[]{Row(7,at),Row(8,now.AddMinutes(11))},now,CancellationToken.None));
            AssertEmpty(s,point,cp,now);
        });
        check("V044422 native unmatched receipt is recorded",()=>
        {
            using var s=new Scene(root);var now=Now();var cp=Open(s,now);long point=Point(s,now);var at=now.AddDays(-15);
            var result=s.Live.IngestCheckpointedBatch(cp,10,new[]{Row(7,at),Row(8,at,topic:"e/unmatched")},now,CancellationToken.None);
            Must(result.Outcomes[1].Matched==0&&s.Samples(point).Count==1,"unmatched not a sample");
            Must(s.W.Count("SELECT count(*) FROM fm_collector_receipts_dev")==2&&s.W.Count("SELECT count(*) FROM fm_collector_dispositions_dev")==1,"unmatched recorded");
            Must(Open(s,now).LastId==8&&s.W.Count("SELECT unmatched FROM fm_collector_checkpoint_dev")==1,"unmatched durable");
        });
    }
}
