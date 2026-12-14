using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.25 · agent B25, API and infrastructure: the journal mode and the journal index are imposed at start-up on a current
/// database, the periodic pruning keeps live rows, and a failed rollback never hides the error that caused it.
/// </summary>
static class V0425Checks2
{
    private const string Index="idx_fm_activity_resource_v0425";

    private static string Mode(SqliteStore db){using var c=db.Read();return SqliteStore.Scalar(c,null,"PRAGMA journal_mode")?.ToString()??"";}
    private static bool HasIndex(SqliteStore db){using var c=db.Read();return SqliteStore.Exists(c,null,"SELECT 1 FROM sqlite_master WHERE type='index' AND name=@p0",Index);}

    public static void Run(Action<string,Action> check,string root)
    {
        check("v0.4.25 journal: a current database left in rollback mode is put back in WAL at start-up, and the answer says so",()=>
        {
            using var w=new World(root);
            using(var raw=new SqliteConnection("Data Source="+w.Path+";Pooling=False"))
            {raw.Open();SqliteStore.Scalar(raw,null,"PRAGMA journal_mode=DELETE");}
            Must(Mode(w.Db)=="delete","precondition: rollback mode, got "+Mode(w.Db));
            string? mode=w.Db.EnsureWal();
            Must(mode=="wal","EnsureWal returned "+mode);
            Must(Mode(w.Db)=="wal","the file is in "+Mode(w.Db));
        });
        check("v0.4.25 index: the journal index exists on a new database and is added to a v0.4.24 one without «aggiorna database»",()=>
        {
            using var w=new World(root);
            Must(HasIndex(w.Db),"a new database has the index");
            w.Sql("DROP INDEX "+Index);
            Must(!HasIndex(w.Db),"precondition: index dropped, as in a v0.4.24 file");
            Must(w.Db.Status().Current,"a database without the index is still current: no mandatory upgrade");
            w.Db.EnsureOperationalIndexes();
            Must(HasIndex(w.Db),"the index exists after the start-up step");
            w.Db.EnsureOperationalIndexes();   // repeatable
            using var c=w.Db.Read();
            var plan=SqliteStore.Rows(c,null,"EXPLAIN QUERY PLAN SELECT id FROM fm_activity_log_v030 WHERE resource_type='building' AND resource_id=1 ORDER BY occurred_at");
            Must(plan.Any(r=>(r["detail"]?.ToString()??"").Contains(Index,StringComparison.Ordinal)),"the planner uses the index: "+string.Join(" | ",plan.Select(r=>r["detail"])));
        });
        check("v0.4.25 prune: expired sessions and idempotency rows older than 7 days go, the others stay",()=>
        {
            using var w=new World(root);
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string hash=new string('a',64);
            w.Sql("INSERT INTO fm_net_sessions(token_hash,user_id,csrf_hash,csrf_value,created_unix,expires_unix) VALUES('old',@p0,'h','v',@p1,@p2)",w.Admin.Id,now-9000,now-100);
            w.Sql("INSERT INTO fm_net_sessions(token_hash,user_id,csrf_hash,csrf_value,created_unix,expires_unix) VALUES('live',@p0,'h','v',@p1,@p2)",w.Admin.Id,now-10,now+3600);
            string Day(int ago)=>DateTime.UtcNow.AddDays(-ago).ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
            foreach(var (key,ago) in new[]{("key-old-0000000001",8),("key-new-0000000002",6)})
                w.Sql("INSERT INTO fm_idempotency(actor_user_id,action,request_key,request_hash,response_json,created_at) VALUES(@p0,'t',@p1,@p2,'{}',@p3)",w.Admin.Id,key,hash,Day(ago));
            var (sessions,keys)=w.Db.PruneExpired(DateTimeOffset.UtcNow);
            Must(sessions==1&&keys==1,$"removed {sessions} sessions and {keys} keys");
            Must(w.Count("SELECT count(*) FROM fm_net_sessions WHERE token_hash='live'")==1,"live session kept");
            Must(w.Count("SELECT count(*) FROM fm_net_sessions")==1,"expired session removed");
            Must(w.Count("SELECT count(*) FROM fm_idempotency WHERE request_key='key-new-0000000002'")==1,"recent key kept");
            Must(w.Count("SELECT count(*) FROM fm_idempotency")==1,"old key removed");
        });
        check("v0.4.25 transaction: when the rollback itself fails the caller still sees the original error",()=>
        {
            using var w=new World(root);
            var ex=Throws<ArgumentException>(()=>w.Db.Transaction<int>((c,tx)=>{c.Close();throw new ArgumentException("original");}));
            Must(ex.Message=="original","message: "+ex.Message);
        });
    }
}
