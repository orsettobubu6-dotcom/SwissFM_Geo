using System.Globalization;
using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;

namespace SwissFm.Application;

// v0.4.44.16 DEV: one explicitly pinned source per management database. No credentials or payloads are stored.
public sealed record CollectorCheckpoint(string EndpointHash,string ArchiveId,string FromUtc,long LastId,string Anchor,long HighWater);
public sealed record CollectorCheckpointAdvance(CollectorCheckpoint Before,long RowId,string Anchor,long HighWater);

public sealed class CollectorCheckpointStore(SqliteStore db)
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    public static bool TryUtc(string? value,out DateTime utc)=>DateTime.TryParseExact(value,Iso,Inv,
        DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out utc);
    public static bool Hex(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private const string SelectSql="SELECT endpoint_sha256,archive_id,from_utc,last_id,anchor_sha256,high_water FROM fm_collector_checkpoint_dev WHERE slot=1";
    private static CollectorCheckpoint? Read(SqliteConnection c,SqliteTransaction? tx)
    {
        if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_collector_checkpoint_dev'"))return null;
        using var cmd=SqliteStore.Cmd(c,tx,SelectSql);
        using var r=cmd.ExecuteReader();
        return r.Read()?new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.GetString(4),r.GetInt64(5)):null;
    }
    public bool HasCheckpoint()
    {
        using var c=db.Read();
        return SqliteStore.Exists(c,null,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_collector_checkpoint_dev'")&&Read(c,null) is not null;
    }
    public CollectorCheckpoint Open(string endpointHash,string archiveId,string fromUtc,DateTime nowUtc,bool initialize=true)
    {
        if(!Hex(endpointHash)||!Guid.TryParseExact(archiveId,"D",out var guid)||guid.ToString("D")!=archiveId||guid==Guid.Empty||
           !TryUtc(fromUtc,out var from)||nowUtc.Kind!=DateTimeKind.Utc||from<new DateTime(2000,1,1,0,0,0,DateTimeKind.Utc)||from>nowUtc)
            throw new ArgumentException("Invalid durable collector configuration");
        return db.Transaction((c,tx)=>
        {
            var current=Read(c,tx);
            if(current is null)
            {
                if(from<nowUtc.AddDays(-90))throw new InvalidOperationException("Initial historical window exceeds 90 days");
                if(!initialize)return new CollectorCheckpoint(endpointHash,archiveId,fromUtc,0,"",0);
                SqliteStore.EnsureCollectorCheckpointSchema(c,tx);
                SqliteStore.Execute(c,tx,SqliteStore.InsertCollectorCheckpointSql,endpointHash,archiveId,fromUtc);
                current=Read(c,tx)??throw new InvalidOperationException("Checkpoint not created");
            }
            if(current.EndpointHash!=endpointHash||current.ArchiveId!=archiveId||current.FromUtc!=fromUtc)
                throw new InvalidOperationException("Collector checkpoint configuration changed; offline reconciliation required");
            return current;
        });
    }
    public static bool ValidPage(CollectorCheckpoint before,string? archiveId,string? anchor,long highWater)
        =>archiveId==before.ArchiveId&&highWater>=before.HighWater&&highWater>=before.LastId&&
          (before.LastId==0?anchor=="":Hex(anchor)&&anchor==before.Anchor);

    // Called inside the SAME immediate transaction as the samples/conflicts. Compare-and-swap prevents stale workers from committing.
    internal static void Advance(SqliteConnection c,SqliteTransaction tx,CollectorCheckpointAdvance advance,LiveIngestResult result,IReadOnlyList<(long BindingId,string Outcome)> dispositions)
    {
        var b=advance.Before;
        if(advance.RowId<=b.LastId||!Hex(advance.Anchor)||advance.HighWater<advance.RowId||advance.HighWater<b.HighWater)
            throw new InvalidOperationException("Invalid collector checkpoint advance");
        if(dispositions.Count!=result.Matched||result.Repeated!=0)throw new InvalidOperationException("Incomplete collector dispositions");
        using(var receipt=SqliteStore.Cmd(c,tx,SqliteStore.InsertCollectorReceiptSql,advance.RowId,advance.Anchor,result.Matched,b.ArchiveId,b.LastId))
            if(receipt.ExecuteNonQuery()!=1)throw new InvalidOperationException("Collector receipt not created");
        foreach(var d in dispositions)
            SqliteStore.Execute(c,tx,SqliteStore.InsertCollectorDispositionSql,advance.RowId,d.BindingId,d.Outcome);
        using var cmd=SqliteStore.Cmd(c,tx,SqliteStore.AdvanceCollectorCheckpointSql,advance.RowId,advance.Anchor,advance.HighWater,
            result.Stored,result.Duplicate,result.ConflictingDuplicate,result.TooClose,result.Unreadable,result.OutOfScope,result.Matched==0?1:0,
            b.EndpointHash,b.ArchiveId,b.FromUtc,b.LastId,b.Anchor,b.HighWater);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Collector checkpoint changed concurrently; transaction rolled back");
    }
}
