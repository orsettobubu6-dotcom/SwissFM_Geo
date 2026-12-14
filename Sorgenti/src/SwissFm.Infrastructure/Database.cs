using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Security.Cryptography;

namespace SwissFm.Infrastructure;

public sealed class SqliteStore
{
    public string ManagementPath { get; }
    public string GeoPackagePath { get; }
    public SqliteStore(string managementPath, string geoPackagePath)
    {
        ManagementPath = Path.GetFullPath(managementPath);
        GeoPackagePath = Path.GetFullPath(geoPackagePath);
    }
    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000;" +
            (mode == SqliteOpenMode.ReadOnly ? "PRAGMA query_only=ON;" : "");
        command.ExecuteNonQuery();
        return connection;
    }
    /// <summary>Active native SQLite runtime version (not the managed NuGet assembly version).</summary>
    public static string NativeSqliteVersion(SqliteConnection connection)
        => Scalar(connection, null, "SELECT sqlite_version()")?.ToString()
           ?? throw new InvalidDataException("Versione SQLite non disponibile");
    public static void RequireSecureNativeSqlite(SqliteConnection connection)
    {
        var text = NativeSqliteVersion(connection);
        if (!Version.TryParse(text, out var version) || version.CompareTo(new Version(3, 50, 2)) < 0)
            throw new InvalidOperationException("SQLite nativo obsoleto (richiesto >= 3.50.2): " + text);
    }
    public SqliteConnection Read() => Open(ManagementPath, SqliteOpenMode.ReadOnly);
    public SqliteConnection GeoRead() => Open(GeoPackagePath, SqliteOpenMode.ReadOnly);
    private SqliteConnection Write() => Open(ManagementPath, SqliteOpenMode.ReadWrite);
    public T Transaction<T>(Func<SqliteConnection, SqliteTransaction, T> body)
    {
        using var con = Write();
        // NOT deferred: acquire RESERVED write lock before authorization/check/insert.
        using var tx = con.BeginTransaction(deferred: false);
        try
        {
            T result = body(con, tx);
            tx.Commit();
            return result;
        }
        catch(Exception original)
        {
            // v0.4.25: a rollback that fails (connection already closed or broken) must not replace the error that caused it.
            try{tx.Rollback();}
            catch(Exception rollback){original.Data["rollback_failure"]=rollback.Message;}
            throw;
        }
    }
    /// <summary>v0.4.25: the index the map and the positions use to read the journal of one resource (portfolio-wide index is the older one).</summary>
    private const string ActivityResourceIndexSql="CREATE INDEX IF NOT EXISTS idx_fm_activity_resource_v0425 ON fm_activity_log_v030(resource_type,resource_id,occurred_at)";
    /// <summary>v0.4.25: adds the indexes that need no data change, to a database that already has the tables. Repeatable. It is a
    /// start-up step, not a schema block: a v0.4.24 database stays current and needs no «aggiorna database».</summary>
    public void EnsureOperationalIndexes()
    {
        using var c=Write();
        EnsureOperationalIndexes(c,null);
    }
    private static void EnsureOperationalIndexes(SqliteConnection c,SqliteTransaction? tx)
    {
        if(Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_activity_log_v030'"))
            Execute(c,tx,ActivityResourceIndexSql);
        EnsureMembershipColumns(c,tx);
        EnsureLiveTelemetrySchema(c,tx);   // v0.4.30
    }
    /// <summary>
    /// v0.4.30 · Live telemetry: the link between a channel and the MQTT topic of a sensor, and the model that estimates the people
    /// present from a CO₂ channel. Only new tables (nothing existing changes), so it is a start-up step like the indexes: a v0.4.29
    /// database stays current and needs no «aggiorna database». No broker address and no credential is ever stored here.
    /// </summary>
    public const string LiveTelemetrySchemaSql="""
        CREATE TABLE IF NOT EXISTS fm_telemetry_live_bindings_v0430(
          id INTEGER PRIMARY KEY,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
          point_id INTEGER NOT NULL REFERENCES fm_telemetry_points_v031(id) ON DELETE RESTRICT,
          topic TEXT NOT NULL CHECK(length(topic) BETWEEN 1 AND 200),
          value_key TEXT NOT NULL DEFAULT '' CHECK(length(value_key)<=80),
          min_interval_seconds INTEGER NOT NULL CHECK(min_interval_seconds BETWEEN 1 AND 86400),
          state TEXT NOT NULL DEFAULT 'ACTIVE' CHECK(state IN ('ACTIVE','RETIRED')),
          evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) BETWEEN 1 AND 240),
          created_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
          created_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
          retired_by INTEGER REFERENCES fm_users(id) ON DELETE RESTRICT,
          retired_at_utc TEXT CHECK(retired_at_utc IS NULL OR retired_at_utc GLOB '????-??-??T??:??:??Z'),
          CHECK((state='RETIRED')=(retired_by IS NOT NULL AND retired_at_utc IS NOT NULL))
        );
        CREATE UNIQUE INDEX IF NOT EXISTS idx_fm_live_one_active_v0430 ON fm_telemetry_live_bindings_v0430(point_id) WHERE state='ACTIVE';
        CREATE INDEX IF NOT EXISTS idx_fm_live_topic_v0430 ON fm_telemetry_live_bindings_v0430(topic) WHERE state='ACTIVE';
        CREATE TRIGGER IF NOT EXISTS fm_live_binding_scope_v0430 BEFORE INSERT ON fm_telemetry_live_bindings_v0430 BEGIN
          SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM fm_telemetry_points_v031 p WHERE p.id=NEW.point_id AND p.portfolio_id=NEW.portfolio_id AND p.state='ACTIVE')
            THEN RAISE(ABORT,'live binding outside portfolio or inactive point') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_live_binding_immutable_v0430
          BEFORE UPDATE OF portfolio_id,point_id,topic,value_key,min_interval_seconds,evidence_ref,created_by,created_at_utc ON fm_telemetry_live_bindings_v0430
          BEGIN SELECT RAISE(ABORT,'live binding immutable; retire and create a new one'); END;
        CREATE TRIGGER IF NOT EXISTS fm_live_binding_retire_only_v0430 BEFORE UPDATE OF state ON fm_telemetry_live_bindings_v0430 BEGIN
          SELECT CASE WHEN NOT (OLD.state='ACTIVE' AND NEW.state='RETIRED') THEN RAISE(ABORT,'live binding can only be retired') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_live_binding_retired_kept_v0430 BEFORE UPDATE OF retired_by,retired_at_utc ON fm_telemetry_live_bindings_v0430
          WHEN OLD.state='RETIRED' BEGIN SELECT RAISE(ABORT,'who retired a live binding cannot be rewritten'); END;
        CREATE INDEX IF NOT EXISTS idx_fm_live_portfolio_v0430 ON fm_telemetry_live_bindings_v0430(portfolio_id,state);
        CREATE TRIGGER IF NOT EXISTS fm_live_binding_no_delete_v0430 BEFORE DELETE ON fm_telemetry_live_bindings_v0430
          BEGIN SELECT RAISE(ABORT,'live bindings are kept'); END;

        CREATE TABLE IF NOT EXISTS fm_occupancy_models_v0430(
          id INTEGER PRIMARY KEY,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
          building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
          co2_point_id INTEGER NOT NULL REFERENCES fm_telemetry_points_v031(id) ON DELETE RESTRICT,
          target_point_id INTEGER NOT NULL UNIQUE REFERENCES fm_telemetry_points_v031(id) ON DELETE RESTRICT,
          volume_milli_m3 INTEGER NOT NULL CHECK(volume_milli_m3 BETWEEN 5000 AND 100000000),
          air_changes_milli_h INTEGER NOT NULL CHECK(air_changes_milli_h BETWEEN 50 AND 30000),
          outdoor_milli_ppm INTEGER NOT NULL DEFAULT 420000 CHECK(outdoor_milli_ppm BETWEEN 300000 AND 600000),
          person_milli_l_h INTEGER NOT NULL DEFAULT 18000 CHECK(person_milli_l_h BETWEEN 5000 AND 60000),
          state TEXT NOT NULL DEFAULT 'ACTIVE' CHECK(state IN ('ACTIVE','RETIRED')),
          evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) BETWEEN 1 AND 240),
          created_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
          created_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
          retired_by INTEGER REFERENCES fm_users(id) ON DELETE RESTRICT,
          retired_at_utc TEXT CHECK(retired_at_utc IS NULL OR retired_at_utc GLOB '????-??-??T??:??:??Z'),
          CHECK(co2_point_id<>target_point_id),
          CHECK((state='RETIRED')=(retired_by IS NOT NULL AND retired_at_utc IS NOT NULL))
        );
        CREATE UNIQUE INDEX IF NOT EXISTS idx_fm_occ_one_active_v0430 ON fm_occupancy_models_v0430(co2_point_id) WHERE state='ACTIVE';
        CREATE TRIGGER IF NOT EXISTS fm_occ_model_scope_v0430 BEFORE INSERT ON fm_occupancy_models_v0430 BEGIN
          SELECT CASE WHEN (SELECT COUNT(*) FROM fm_telemetry_points_v031 p WHERE p.id IN (NEW.co2_point_id,NEW.target_point_id)
              AND p.portfolio_id=NEW.portfolio_id AND p.building_id=NEW.building_id)<>2
            THEN RAISE(ABORT,'occupancy model outside portfolio or building') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_occ_model_immutable_v0430
          BEFORE UPDATE OF portfolio_id,building_id,co2_point_id,target_point_id,volume_milli_m3,air_changes_milli_h,outdoor_milli_ppm,person_milli_l_h,evidence_ref,created_by,created_at_utc ON fm_occupancy_models_v0430
          BEGIN SELECT RAISE(ABORT,'occupancy model immutable; retire and create a new one'); END;
        CREATE TRIGGER IF NOT EXISTS fm_occ_model_retire_only_v0430 BEFORE UPDATE OF state ON fm_occupancy_models_v0430 BEGIN
          SELECT CASE WHEN NOT (OLD.state='ACTIVE' AND NEW.state='RETIRED') THEN RAISE(ABORT,'occupancy model can only be retired') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_occ_model_retired_kept_v0430 BEFORE UPDATE OF retired_by,retired_at_utc ON fm_occupancy_models_v0430
          WHEN OLD.state='RETIRED' BEGIN SELECT RAISE(ABORT,'who retired an occupancy model cannot be rewritten'); END;
        CREATE INDEX IF NOT EXISTS idx_fm_occ_portfolio_v0430 ON fm_occupancy_models_v0430(portfolio_id,building_id,state);
        CREATE TRIGGER IF NOT EXISTS fm_occ_model_no_delete_v0430 BEFORE DELETE ON fm_occupancy_models_v0430
          BEGIN SELECT RAISE(ABORT,'occupancy models are kept'); END;
        -- Processing state (not curated data): the last CO2 reading already examined by each model, in order of ARRIVAL (row id),
        -- so a reading that arrives late (a backlog, an import of older readings) is still examined.
        CREATE TABLE IF NOT EXISTS fm_occupancy_runtime_v0430(
          model_id INTEGER PRIMARY KEY REFERENCES fm_occupancy_models_v0430(id) ON DELETE RESTRICT,
          last_sample_id INTEGER NOT NULL
        );
        """;
    public static void EnsureLiveTelemetrySchema(SqliteConnection c,SqliteTransaction? tx)
    {
        if(!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_telemetry_points_v031'")) return;
        if(!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_occupancy_runtime_v0430'"))
        {
            using var cmd=Cmd(c,tx,LiveTelemetrySchemaSql);cmd.ExecuteNonQuery();
        }
        // No experimental tables on ordinary startup. Preserve existing experimental data.
        if(Environment.GetEnvironmentVariable("SWISSFM_EXPERIMENTAL_LIVE_CONFLICTS")=="1" || HasLiveConflictSchema(c,tx))
            EnsureLiveConflictSchema(c,tx);
        if(Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_collector_checkpoint_dev'"))
            EnsureCollectorCheckpointSchema(c,tx);
    }
    public static bool HasLiveConflictSchema(SqliteConnection c,SqliteTransaction? tx)
        => Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_live_conflicts_dev'");
    public static void EnsureLiveConflictSchema(SqliteConnection c,SqliteTransaction? tx)
    {
        using var conflicts=Cmd(c,tx,LiveConflictSchemaSql);conflicts.ExecuteNonQuery();
    }
    public static void EnsureCollectorCheckpointSchema(SqliteConnection c,SqliteTransaction? tx)
    {
        EnsureLiveConflictSchema(c,tx);
        using var checkpoint=Cmd(c,tx,CollectorCheckpointSchemaSql);checkpoint.ExecuteNonQuery();
        using var receipts=Cmd(c,tx,CollectorReceiptSchemaSql);receipts.ExecuteNonQuery();
    }
    // DEV: distinct conflicting candidate values, not a count of MQTT deliveries. No payload or credential stored.
    // The finite append-only capacity fails closed rather than silently discarding new anomalies.
    public const string LiveConflictSchemaSql="""
        CREATE TABLE IF NOT EXISTS fm_live_conflicts_dev(
          id INTEGER PRIMARY KEY CHECK(id BETWEEN 1 AND 100000),
          sample_id INTEGER NOT NULL REFERENCES fm_telemetry_samples_v031(id) ON DELETE RESTRICT,
          binding_id INTEGER NOT NULL REFERENCES fm_telemetry_live_bindings_v0430(id) ON DELETE RESTRICT,
          candidate_milli INTEGER NOT NULL CHECK(typeof(candidate_milli)='integer' AND candidate_milli BETWEEN -9000000000000000 AND 9000000000000000),
          source_kind TEXT NOT NULL CHECK(source_kind IN ('MQTT','COLLECTOR')),
          first_received_utc TEXT NOT NULL CHECK(first_received_utc GLOB '????-??-??T??:??:??Z'),
          UNIQUE(sample_id,binding_id,candidate_milli,source_kind)
        );
        CREATE INDEX IF NOT EXISTS idx_fm_live_conflicts_binding_dev ON fm_live_conflicts_dev(binding_id,id);
        CREATE TRIGGER IF NOT EXISTS fm_live_conflicts_scope_dev BEFORE INSERT ON fm_live_conflicts_dev BEGIN
          SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM fm_telemetry_samples_v031 s
             JOIN fm_telemetry_live_bindings_v0430 b ON b.point_id=s.point_id
             WHERE s.id=NEW.sample_id AND b.id=NEW.binding_id AND b.state='ACTIVE' AND s.value_milli<>NEW.candidate_milli)
             THEN RAISE(ABORT,'live conflict outside binding or equal value') END;
          SELECT CASE WHEN EXISTS(SELECT 1 FROM fm_live_conflicts_dev q WHERE q.id=NEW.id OR
             (q.sample_id=NEW.sample_id AND q.binding_id=NEW.binding_id AND q.candidate_milli=NEW.candidate_milli AND q.source_kind=NEW.source_kind))
             THEN RAISE(ABORT,'live conflict immutable duplicate') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_live_conflicts_no_update_dev BEFORE UPDATE ON fm_live_conflicts_dev
          BEGIN SELECT RAISE(ABORT,'live conflicts append-only'); END;
        CREATE TRIGGER IF NOT EXISTS fm_live_conflicts_no_delete_dev BEFORE DELETE ON fm_live_conflicts_dev
          BEGIN SELECT RAISE(ABORT,'live conflicts append-only'); END;
        """;
    // The WHERE clause is important: an already recorded conflict can be replayed even when the archive is full.
    public const string InsertLiveConflictSql="""
        INSERT INTO fm_live_conflicts_dev(sample_id,binding_id,candidate_milli,source_kind,first_received_utc)
        SELECT @p0,@p1,@p2,@p3,@p4 WHERE NOT EXISTS(
          SELECT 1 FROM fm_live_conflicts_dev WHERE sample_id=@p0 AND binding_id=@p1 AND candidate_milli=@p2 AND source_kind=@p3)
        """;
    // v0.4.44.16 DEV: optional durable Collector cursor in the same database as the samples.
    public const string CollectorCheckpointSchemaSql="""
        CREATE TABLE IF NOT EXISTS fm_collector_checkpoint_dev(
          slot INTEGER PRIMARY KEY CHECK(slot=1),
          endpoint_sha256 TEXT NOT NULL CHECK(length(endpoint_sha256)=64 AND endpoint_sha256 NOT GLOB '*[^0-9a-f]*'),
          archive_id TEXT NOT NULL CHECK(length(archive_id)=36),
          from_utc TEXT NOT NULL CHECK(from_utc GLOB '????-??-??T??:??:??Z'),
          last_id INTEGER NOT NULL DEFAULT 0 CHECK(typeof(last_id)='integer' AND last_id>=0),
          anchor_sha256 TEXT NOT NULL DEFAULT '' CHECK((last_id=0 AND anchor_sha256='') OR
            (last_id>0 AND length(anchor_sha256)=64 AND anchor_sha256 NOT GLOB '*[^0-9a-f]*')),
          high_water INTEGER NOT NULL DEFAULT 0 CHECK(typeof(high_water)='integer' AND high_water>=last_id),
          rows_seen INTEGER NOT NULL DEFAULT 0 CHECK(typeof(rows_seen)='integer' AND rows_seen>=0),
          stored INTEGER NOT NULL DEFAULT 0 CHECK(typeof(stored)='integer' AND stored>=0),
          duplicates INTEGER NOT NULL DEFAULT 0 CHECK(typeof(duplicates)='integer' AND duplicates>=0),
          conflicts INTEGER NOT NULL DEFAULT 0 CHECK(typeof(conflicts)='integer' AND conflicts BETWEEN 0 AND duplicates),
          too_close INTEGER NOT NULL DEFAULT 0 CHECK(typeof(too_close)='integer' AND too_close>=0),
          unreadable INTEGER NOT NULL DEFAULT 0 CHECK(typeof(unreadable)='integer' AND unreadable>=0),
          out_of_scope INTEGER NOT NULL DEFAULT 0 CHECK(typeof(out_of_scope)='integer' AND out_of_scope>=0),
          unmatched INTEGER NOT NULL DEFAULT 0 CHECK(typeof(unmatched)='integer' AND unmatched BETWEEN 0 AND rows_seen),
          updated_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now'))
        );
        CREATE TRIGGER IF NOT EXISTS fm_collector_checkpoint_update_dev BEFORE UPDATE ON fm_collector_checkpoint_dev BEGIN
          SELECT CASE WHEN NEW.slot<>OLD.slot OR NEW.endpoint_sha256<>OLD.endpoint_sha256 OR NEW.archive_id<>OLD.archive_id OR
            NEW.from_utc<>OLD.from_utc OR NEW.last_id<=OLD.last_id OR NEW.high_water<OLD.high_water OR NEW.rows_seen<>OLD.rows_seen+1 OR
            NEW.stored<OLD.stored OR NEW.duplicates<OLD.duplicates OR NEW.conflicts<OLD.conflicts OR NEW.too_close<OLD.too_close OR
            NEW.unreadable<OLD.unreadable OR NEW.out_of_scope<OLD.out_of_scope OR NEW.unmatched<OLD.unmatched
            THEN RAISE(ABORT,'collector checkpoint monotonic and pinned') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_checkpoint_no_delete_dev BEFORE DELETE ON fm_collector_checkpoint_dev
          BEGIN SELECT RAISE(ABORT,'collector checkpoint cannot be reset silently'); END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_checkpoint_no_replace_dev BEFORE INSERT ON fm_collector_checkpoint_dev
          WHEN EXISTS(SELECT 1 FROM fm_collector_checkpoint_dev) OR NEW.last_id<>0 OR NEW.high_water<>0 OR NEW.rows_seen<>0 OR
            NEW.stored<>0 OR NEW.duplicates<>0 OR NEW.conflicts<>0 OR NEW.too_close<>0 OR NEW.unreadable<>0 OR NEW.out_of_scope<>0 OR NEW.unmatched<>0
          BEGIN SELECT RAISE(ABORT,'collector checkpoint must start empty and cannot be replaced'); END;
        """;
    public const string InsertCollectorCheckpointSql="""
        INSERT INTO fm_collector_checkpoint_dev(slot,endpoint_sha256,archive_id,from_utc) VALUES(1,@p0,@p1,@p2)
        """;
    public const string AdvanceCollectorCheckpointSql="""
        UPDATE fm_collector_checkpoint_dev SET last_id=@p0,anchor_sha256=@p1,high_water=@p2,rows_seen=rows_seen+1,
          stored=stored+@p3,duplicates=duplicates+@p4,conflicts=conflicts+@p5,too_close=too_close+@p6,unreadable=unreadable+@p7,
          out_of_scope=out_of_scope+@p8,unmatched=unmatched+@p9,updated_utc=strftime('%Y-%m-%dT%H:%M:%SZ','now')
        WHERE slot=1 AND endpoint_sha256=@p10 AND archive_id=@p11 AND from_utc=@p12 AND last_id=@p13 AND anchor_sha256=@p14 AND high_water=@p15
        """;
    // DEV: immutable receipts for every checkpointed input, including zero matched bindings.
    // The ledger begins at the next processed row; earlier aggregate-only history is not reconstructed.
    public const string CollectorReceiptSchemaSql="""
        CREATE TABLE IF NOT EXISTS fm_collector_receipt_origin_dev(
          slot INTEGER PRIMARY KEY CHECK(slot=1),
          archive_id TEXT NOT NULL CHECK(length(archive_id)=36),
          last_id INTEGER NOT NULL CHECK(last_id>=0),
          rows_seen INTEGER NOT NULL CHECK(rows_seen>=0),
          stored INTEGER NOT NULL CHECK(stored>=0),
          duplicates INTEGER NOT NULL CHECK(duplicates>=0),
          conflicts INTEGER NOT NULL CHECK(conflicts BETWEEN 0 AND duplicates),
          too_close INTEGER NOT NULL CHECK(too_close>=0),
          unreadable INTEGER NOT NULL CHECK(unreadable>=0),
          out_of_scope INTEGER NOT NULL CHECK(out_of_scope>=0),
          unmatched INTEGER NOT NULL CHECK(unmatched BETWEEN 0 AND rows_seen)
        );
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_origin_insert_dev BEFORE INSERT ON fm_collector_receipt_origin_dev BEGIN
          SELECT CASE WHEN EXISTS(SELECT 1 FROM fm_collector_receipt_origin_dev) OR NOT EXISTS(
            SELECT 1 FROM fm_collector_checkpoint_dev c WHERE c.slot=1 AND c.archive_id=NEW.archive_id AND c.last_id=NEW.last_id AND c.rows_seen=NEW.rows_seen
             AND c.stored=NEW.stored AND c.duplicates=NEW.duplicates AND c.conflicts=NEW.conflicts AND c.too_close=NEW.too_close AND c.unreadable=NEW.unreadable AND c.out_of_scope=NEW.out_of_scope AND c.unmatched=NEW.unmatched)
            THEN RAISE(ABORT,'receipt origin must be current checkpoint') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_origin_no_update_dev BEFORE UPDATE ON fm_collector_receipt_origin_dev BEGIN SELECT RAISE(ABORT,'receipt origin immutable'); END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_origin_no_delete_dev BEFORE DELETE ON fm_collector_receipt_origin_dev BEGIN SELECT RAISE(ABORT,'receipt origin immutable'); END;
        INSERT INTO fm_collector_receipt_origin_dev
          SELECT slot,archive_id,last_id,rows_seen,stored,duplicates,conflicts,too_close,unreadable,out_of_scope,unmatched FROM fm_collector_checkpoint_dev
          WHERE NOT EXISTS(SELECT 1 FROM fm_collector_receipt_origin_dev);
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_origin_init_dev AFTER INSERT ON fm_collector_checkpoint_dev BEGIN
          INSERT INTO fm_collector_receipt_origin_dev VALUES(NEW.slot,NEW.archive_id,NEW.last_id,NEW.rows_seen,NEW.stored,NEW.duplicates,NEW.conflicts,NEW.too_close,NEW.unreadable,NEW.out_of_scope,NEW.unmatched);
        END;
        CREATE TABLE IF NOT EXISTS fm_collector_receipts_dev(
          row_id INTEGER PRIMARY KEY CHECK(row_id>0),
          previous_id INTEGER NOT NULL UNIQUE CHECK(previous_id>=0 AND previous_id<row_id),
          ordinal INTEGER NOT NULL UNIQUE CHECK(typeof(ordinal)='integer' AND ordinal>0),
          archive_id TEXT NOT NULL CHECK(length(archive_id)=36),
          anchor_sha256 TEXT NOT NULL CHECK(length(anchor_sha256)=64 AND anchor_sha256 NOT GLOB '*[^0-9a-f]*'),
          matched INTEGER NOT NULL CHECK(typeof(matched)='integer' AND matched BETWEEN 0 AND 50)
        );
        CREATE TABLE IF NOT EXISTS fm_collector_dispositions_dev(
          row_id INTEGER NOT NULL REFERENCES fm_collector_receipts_dev(row_id) ON DELETE RESTRICT,
          binding_id INTEGER NOT NULL CHECK(typeof(binding_id)='integer' AND binding_id>0),
          outcome TEXT NOT NULL CHECK(outcome IN ('STORED_VALID','STORED_SUSPECT','STORED_REJECTED','DUPLICATE','CONFLICT','TOO_CLOSE','UNREADABLE','OUT_OF_SCOPE','HISTORICAL_SCOPE')),
          PRIMARY KEY(row_id,binding_id)
        );
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_insert_dev BEFORE INSERT ON fm_collector_receipts_dev BEGIN
          SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM fm_collector_checkpoint_dev c WHERE c.slot=1 AND c.archive_id=NEW.archive_id AND c.last_id=NEW.previous_id AND c.rows_seen+1=NEW.ordinal)
            OR EXISTS(SELECT 1 FROM fm_collector_receipts_dev r WHERE r.row_id=NEW.row_id OR r.previous_id=NEW.previous_id OR r.ordinal=NEW.ordinal)
            THEN RAISE(ABORT,'receipt must extend current checkpoint') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_disposition_insert_dev BEFORE INSERT ON fm_collector_dispositions_dev BEGIN
          SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM fm_collector_receipts_dev r JOIN fm_collector_checkpoint_dev c ON c.slot=1 WHERE r.row_id=NEW.row_id AND r.previous_id=c.last_id AND r.ordinal=c.rows_seen+1)
            OR EXISTS(SELECT 1 FROM fm_collector_dispositions_dev d WHERE d.row_id=NEW.row_id AND d.binding_id=NEW.binding_id)
            THEN RAISE(ABORT,'disposition must belong to pending receipt') END;
        END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_no_update_dev BEFORE UPDATE ON fm_collector_receipts_dev BEGIN SELECT RAISE(ABORT,'receipt immutable'); END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_receipt_no_delete_dev BEFORE DELETE ON fm_collector_receipts_dev BEGIN SELECT RAISE(ABORT,'receipt immutable'); END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_disposition_no_update_dev BEFORE UPDATE ON fm_collector_dispositions_dev BEGIN SELECT RAISE(ABORT,'disposition immutable'); END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_disposition_no_delete_dev BEFORE DELETE ON fm_collector_dispositions_dev BEGIN SELECT RAISE(ABORT,'disposition immutable'); END;
        CREATE TRIGGER IF NOT EXISTS fm_collector_checkpoint_receipt_dev BEFORE UPDATE ON fm_collector_checkpoint_dev BEGIN
          SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM fm_collector_receipt_origin_dev o WHERE o.slot=1 AND o.archive_id=NEW.archive_id) OR NOT EXISTS(SELECT 1 FROM fm_collector_receipts_dev r WHERE r.row_id=NEW.last_id AND r.previous_id=OLD.last_id AND r.ordinal=NEW.rows_seen AND r.archive_id=NEW.archive_id AND r.anchor_sha256=NEW.anchor_sha256
            AND r.matched=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id)
            AND NEW.unmatched-OLD.unmatched=(CASE WHEN r.matched=0 THEN 1 ELSE 0 END)
            AND NEW.stored-OLD.stored=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id AND d.outcome IN ('STORED_VALID','STORED_SUSPECT','STORED_REJECTED'))
            AND NEW.duplicates-OLD.duplicates=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id AND d.outcome IN ('DUPLICATE','CONFLICT'))
            AND NEW.conflicts-OLD.conflicts=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id AND d.outcome='CONFLICT')
            AND NEW.too_close-OLD.too_close=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id AND d.outcome='TOO_CLOSE')
            AND NEW.unreadable-OLD.unreadable=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id AND d.outcome='UNREADABLE')
            AND NEW.out_of_scope-OLD.out_of_scope=(SELECT count(*) FROM fm_collector_dispositions_dev d WHERE d.row_id=r.row_id AND d.outcome IN ('OUT_OF_SCOPE','HISTORICAL_SCOPE')))
            THEN RAISE(ABORT,'checkpoint requires matching receipt and dispositions') END;
        END;
        """;
    public const string InsertCollectorReceiptSql="""
        INSERT INTO fm_collector_receipts_dev(row_id,previous_id,ordinal,archive_id,anchor_sha256,matched)
        SELECT @p0,last_id,rows_seen+1,archive_id,@p1,@p2 FROM fm_collector_checkpoint_dev
        WHERE slot=1 AND archive_id=@p3 AND last_id=@p4
        """;
    public const string InsertCollectorDispositionSql="""
        INSERT INTO fm_collector_dispositions_dev(row_id,binding_id,outcome) VALUES(@p0,@p1,@p2)
        """;
    /// <summary>
    /// v0.4.29: who put a building in a portfolio (<c>added_by</c>) and, for «Togli dal portafoglio», when and by whom it was taken out
    /// (<c>removed_at</c>, <c>removed_by</c>). The removal itself is <c>valid_to</c> = yesterday, which every page already filters on; these
    /// columns only say that it was a removal (not a closed period) and who did it. Nullable, existing rows stay NULL. Repeatable.
    /// </summary>
    public static void EnsureMembershipColumns(SqliteConnection c,SqliteTransaction? tx)
    {
        if(!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='portfolio_buildings'")) return;
        if(!Exists(c,tx,"SELECT 1 FROM pragma_table_info('portfolio_buildings') WHERE name='added_by'"))
            Execute(c,tx,"ALTER TABLE portfolio_buildings ADD COLUMN added_by INTEGER REFERENCES fm_users(id)");
        if(!Exists(c,tx,"SELECT 1 FROM pragma_table_info('portfolio_buildings') WHERE name='removed_at'"))
            Execute(c,tx,"ALTER TABLE portfolio_buildings ADD COLUMN removed_at TEXT");
        if(!Exists(c,tx,"SELECT 1 FROM pragma_table_info('portfolio_buildings') WHERE name='removed_by'"))
            Execute(c,tx,"ALTER TABLE portfolio_buildings ADD COLUMN removed_by INTEGER REFERENCES fm_users(id)");
    }
    /// <summary>v0.4.25: puts the file in write-ahead mode (a copy made by an upgrade, or an older file, can be in rollback mode).
    /// Returns the mode SQLite reports; the caller warns when it is not «wal». A file that cannot be written throws SqliteException.</summary>
    public string? EnsureWal()
    {
        using var c=Write();
        return Scalar(c,null,"PRAGMA journal_mode=WAL")?.ToString();
    }
    /// <summary>Idempotency keys older than this are never replayed (v0.4.25: the code had no limit, so 7 days).</summary>
    public static readonly TimeSpan IdempotencyKeepFor=TimeSpan.FromDays(7);
    /// <summary>v0.4.25: removes expired sign-in sessions and idempotency rows older than <see cref="IdempotencyKeepFor"/>.</summary>
    public (int Sessions,int IdempotencyKeys) PruneExpired(DateTimeOffset now)
    {
        string cutoff=now.UtcDateTime.Subtract(IdempotencyKeepFor).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture);
        return Transaction((c,tx)=>
        {
            int sessions=DeleteRows(c,tx,"DELETE FROM fm_net_sessions WHERE expires_unix<=@p0",now.ToUnixTimeSeconds());
            int keys=DeleteRows(c,tx,"DELETE FROM fm_idempotency WHERE created_at<@p0",cutoff);
            return (sessions,keys);
        });
    }
    private static int DeleteRows(SqliteConnection c,SqliteTransaction tx,string sql,object arg)
    {
        using var cmd=Cmd(c,tx,sql,arg);
        return cmd.ExecuteNonQuery();
    }
    public void InitializeNew(string schemaDir)
    {
        // v0.4.14: a file of zero bytes holds nothing: it is replaced. Any other existing file is never overwritten.
        if (File.Exists(ManagementPath) && new FileInfo(ManagementPath).Length == 0) File.Delete(ManagementPath);
        if (File.Exists(ManagementPath)) throw new InvalidOperationException("La banca dati esiste già e non viene mai sovrascritta. Per aggiornarla usare il comando di aggiornamento.");
        Directory.CreateDirectory(Path.GetDirectoryName(ManagementPath)!);
        using var con = Open(ManagementPath, SqliteOpenMode.ReadWriteCreate);
        try
        {
            foreach (string name in new[] {"schema.sql", "schema_portfolio.sql", "schema_gestionale.sql",
                "schema_v04.sql", "schema_v08.sql", "auth_schema.sql", "schema_v09.sql",
                "security_schema.sql", "identity_schema.sql", "schema_v092.sql", "schema_v093.sql", "schema_fm_v030.sql", "schema_telemetry_v031.sql", "schema_alarm_v032.sql", "schema_condition_v0318.sql", "schema_condition_v0319.sql"})
            {
                using var cmd = con.CreateCommand();
                cmd.CommandText = File.ReadAllText(Path.Combine(schemaDir, name));
                cmd.ExecuteNonQuery();
            }
            using var create = con.CreateCommand();
            create.CommandText = NetSchema;
            create.ExecuteNonQuery();
            using var named = con.CreateCommand();
            named.CommandText = "INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-display-name-v0.3.6')";
            named.ExecuteNonQuery();
            EnsureOperationalIndexes(con,null);
            using var wal = con.CreateCommand(); wal.CommandText = "PRAGMA journal_mode=WAL"; wal.ExecuteScalar();
            using var check = con.CreateCommand(); check.CommandText = "PRAGMA integrity_check";
            if (!"ok".Equals(check.ExecuteScalar()?.ToString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Integrity check failed");
        }
        catch
        {
            con.Close();
            if (File.Exists(ManagementPath)) File.Delete(ManagementPath);
            throw;
        }
    }
    public static string NetSchema => """
        CREATE TABLE IF NOT EXISTS fm_net_passwords (
          user_id INTEGER PRIMARY KEY REFERENCES fm_users(id) ON DELETE CASCADE,
          iterations INTEGER NOT NULL CHECK(iterations >= 200000),
          salt BLOB NOT NULL, password_hash BLOB NOT NULL,
          algorithm TEXT NOT NULL CHECK(algorithm='PBKDF2-SHA256'));
        CREATE TABLE IF NOT EXISTS fm_net_sessions (
          token_hash TEXT PRIMARY KEY,
          user_id INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE CASCADE,
          csrf_hash TEXT NOT NULL, csrf_value TEXT NOT NULL, created_unix INTEGER NOT NULL,
          expires_unix INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS idx_fm_net_sessions_expiry ON fm_net_sessions(expires_unix);
        CREATE TABLE IF NOT EXISTS fm_net_migrations (
          name TEXT PRIMARY KEY, applied_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP);
        """;
    /// <summary>Use only on a verified backup COPY of an existing v0.9.3 management DB.</summary>
    public void UpgradeCopyOnly()
    {
        if (!File.Exists(ManagementPath)) throw new FileNotFoundException("DB inesistente",ManagementPath);
        Transaction((c,tx) =>
        {
            using var cmd = Cmd(c,tx,NetSchema);
            cmd.ExecuteNonQuery();
            // Apply the additive operational schema on a COPY only. Existing data are never inferred.
            string newSchema=Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_fm_v030.sql");
            if (!File.Exists(newSchema)) throw new FileNotFoundException("Schema gestionale v0.3.0 assente",newSchema);
            using (var extend=Cmd(c,tx,File.ReadAllText(newSchema))) extend.ExecuteNonQuery();
            using (var telemetry=Cmd(c,tx,File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_telemetry_v031.sql")))) telemetry.ExecuteNonQuery();
            using (var alarm=Cmd(c,tx,File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_alarm_v032.sql")))) alarm.ExecuteNonQuery();
            using (var condition=Cmd(c,tx,File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_condition_v0318.sql")))) condition.ExecuteNonQuery();
            using (var condition2=Cmd(c,tx,File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_condition_v0319.sql")))) condition2.ExecuteNonQuery();
            using var ver=Cmd(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('net-preview-schema-1')");
            ver.ExecuteNonQuery();
            using var version=Cmd(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-operations-v0.3.0')");
            version.ExecuteNonQuery();
            EnsureDisplayNameSchema(c,tx);
            EnsureMembershipColumns(c,tx);   // v0.4.29
            return 0;
        });
    }
    /// <summary>Apply telemetry v0.3.1 only to a previously-created COPY of the management DB.</summary>
    public void UpgradeTelemetryCopyOnly()
    {
        if(!File.Exists(ManagementPath))throw new FileNotFoundException("Copia gestionale non trovata",ManagementPath);
        string file=Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_telemetry_v031.sql");
        Transaction((c,tx)=>
        {
            if(!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_work_orders_v030'"))
                throw new InvalidOperationException("DB v0.3.0 richiesto prima della migrazione telemetria");
            using(var cmd=Cmd(c,tx,File.ReadAllText(file)))cmd.ExecuteNonQuery();
            using(var cmd=Cmd(c,tx,NetSchema))cmd.ExecuteNonQuery();
            Execute(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-telemetry-v0.3.1')");
            EnsureDisplayNameSchema(c,tx);
            EnsureMembershipColumns(c,tx);   // v0.4.29
            return 0;
        });
        using var check=Read();
        if(Scalar(check,null,"PRAGMA integrity_check")?.ToString()!="ok")
            throw new InvalidDataException("Integrità della copia telemetrica non verificata");
        if(Count(check,null,"SELECT count(*) FROM pragma_foreign_key_check")>0)
            throw new InvalidDataException("Foreign key della copia non valide");
    }
    /// <summary>Add approved alarm workflows on a NEW copy of a v0.3.1 management DB.</summary>
    /// <summary>v0.3.18: adds the condition / life-cycle / investment tables. Use only on a verified backup COPY; nothing existing is altered.</summary>
    public void UpgradeConditionCopyOnly()
    {
        if(!File.Exists(ManagementPath))throw new FileNotFoundException("Copia gestionale non trovata",ManagementPath);
        string file=Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_condition_v0318.sql");
        if(!File.Exists(file))throw new FileNotFoundException("Schema v0.3.18 assente",file);
        Transaction((c,tx)=>
        {
            if(!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_activity_log_v030'"))
                throw new InvalidOperationException("La copia deve contenere il gestionale v0.3.0");
            using(var cmd=Cmd(c,tx,File.ReadAllText(file)))cmd.ExecuteNonQuery();
            // v0.3.19 adds to the same block; the command is safe to repeat on a copy that already has the v0.3.18 tables.
            using(var cmd=Cmd(c,tx,File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_condition_v0319.sql"))))cmd.ExecuteNonQuery();
            using(var cmd=Cmd(c,tx,NetSchema))cmd.ExecuteNonQuery();
            Execute(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-condition-v0.3.18')");
            Execute(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-condition-v0.3.19')");
            return 0;
        });
        using var check=Read();
        if(Scalar(check,null,"PRAGMA integrity_check")?.ToString()!="ok")throw new InvalidOperationException("Controllo di integrità fallito dopo l'aggiornamento v0.3.18");
        if(Scalar(check,null,"PRAGMA foreign_key_check") is not null)throw new InvalidOperationException("Chiavi esterne incoerenti dopo l'aggiornamento v0.3.18");
    }
    // v0.3.21: one question "what does this database need?" and one answer "bring a COPY up to date". The original is never written.
    public sealed record SchemaStatus(bool FileExists,bool Operations030,bool Telemetry031,bool Alarm032,bool DisplayName036,bool Condition0319)
    {
        public bool Current=>FileExists&&Operations030&&Telemetry031&&Alarm032&&DisplayName036&&Condition0319;
        public IEnumerable<string> Missing(){if(!Operations030)yield return "gestionale v0.3.0";if(!Telemetry031)yield return "telemetria v0.3.1";
            if(!Alarm032)yield return "allarmi v0.3.2";if(!DisplayName036)yield return "nome visualizzato v0.3.6";if(!Condition0319)yield return "stato e investimenti v0.3.19";}
    }
    public SchemaStatus Status()
    {
        // v0.4.14: a file of zero bytes (a copy that failed) is not a database to upgrade: it counts as absent, and --prepare creates a new one
        if(!File.Exists(ManagementPath)||new FileInfo(ManagementPath).Length==0)return new(false,false,false,false,false,false);
        using var c=Read();
        bool T(string name)=>Exists(c,null,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",name);
        bool users=T("fm_users");
        return new(true,T("fm_work_orders_v030"),T("fm_telemetry_samples_v031"),T("fm_alarm_cases_v032"),
            users&&Exists(c,null,"SELECT 1 FROM pragma_table_info('fm_users') WHERE name='display_name'"),T("fm_fund_balances_v0319"));
    }
    // v0.4.19: one honest answer to "can this file be served?". Absent (missing or zero bytes), damaged (not a database, or
    // without the base tables), to upgrade, or current. The exit codes of --status and /api/health both come from here.
    public enum DbState { Absent, Damaged, NeedsUpgrade, Current, NotWritable }
    public sealed record DbInspection(DbState State,string Reason,string Sentence);
    /// <summary>The tables without which the program cannot do anything: a file lacking them is not a SwissFM database.</summary>
    private static readonly string[] BaseTables={"fm_users","fm_user_portfolios","portfolios","buildings"};
    public DbInspection Inspect(bool deep=false)
    {
        bool absent=!File.Exists(ManagementPath),empty=!absent&&new FileInfo(ManagementPath).Length==0;
        // a first start in a folder where nothing can be written: said as it is, not "run the first start" (which would say it again)
        if(deep&&(absent||empty)&&!FolderWritable())
            return new(DbState.NotWritable,"DB_READONLY","Il programma non può scrivere nella cartella «data» (o non può crearla): la cartella del programma è in un posto protetto o in sola lettura.");
        if(absent)return new(DbState.Absent,"DB_MISSING","La banca dati non c'è: il file è assente.");
        if(empty)return new(DbState.Absent,"DB_EMPTY","La banca dati è vuota (file di zero byte), per esempio una copia non riuscita.");
        // v0.4.19 (independent verification): a sound database the program cannot write to (file marked read-only, folder without
        // the right to write) was called "up to date" and then every sign-in failed, or it was called "damaged" and the person was told to
        // restore a copy. It is neither: the sentence says what it is.
        if(!Writable(deep))return new(DbState.NotWritable,"DB_READONLY","Il programma non può scrivere nella banca dati: il file o la cartella «data» sono in sola lettura. La banca dati non è danneggiata.");
        try
        {
            using var c=Read();
            if(deep&&Scalar(c,null,"PRAGMA quick_check(1)")?.ToString()!="ok")
                return new(DbState.Damaged,"DB_UNREADABLE","La banca dati è danneggiata.");
            foreach(string t in BaseTables)
                if(!Exists(c,null,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",t))
                    return new(DbState.Damaged,"DB_INCOMPLETE","Il file non contiene le tabelle di base: è danneggiato o non è una banca dati di SwissFM.");
            return Status().Current?new(DbState.Current,"OK","La banca dati è aggiornata.")
                :new(DbState.NeedsUpgrade,"DB_OLD","La banca dati è di una versione precedente e va aggiornata.");
        }
        catch(SqliteException){return new(DbState.Damaged,"DB_UNREADABLE","La banca dati non è leggibile: è danneggiata oppure è in uso esclusivo da un altro programma.");}
    }
    /// <summary>Can the program write to the database? The file is never opened directly here: on POSIX closing any handle of a file
    /// drops the locks SQLite holds on it in this process. The quick answer reads the read-only mark of the file; the thorough one
    /// (commands and start-up, before anything is served) also creates a file next to it, as SQLite does for its journal, and asks
    /// SQLite itself for a write lock.</summary>
    /// <summary>Can a file be created where the database is (or will be)? The nearest folder that exists is tried.</summary>
    private bool FolderWritable()
    {
        string? dir=Path.GetDirectoryName(Path.GetFullPath(ManagementPath));
        while(dir is not null&&!Directory.Exists(dir))dir=Path.GetDirectoryName(dir);
        if(dir is null)return false;
        string probe=Path.Combine(dir,".swissfm-prova-"+Guid.NewGuid().ToString("N"));
        try{using(File.Create(probe,1,FileOptions.DeleteOnClose)){} return true;}
        catch(UnauthorizedAccessException){return false;}
        catch(IOException){return true;}
        // v0.4.25: best-effort removal of our own probe file (DeleteOnClose normally did it already); a failure here changes nothing for the caller
        finally{try{File.Delete(probe);}catch(Exception){}}
    }
    private bool Writable(bool thorough)
    {
        // the read-only mark of Windows; on other systems the mark is derived from the permission bits and says nothing for an administrator
        if(OperatingSystem.IsWindows())
            // v0.4.25: a probe only: if the attribute cannot be read the thorough check below (write lock) decides
            try{if(File.GetAttributes(ManagementPath).HasFlag(FileAttributes.ReadOnly))return false;}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        if(!thorough)return true;
        if(!FolderWritable())return false;
        try
        {
            using var c=Open(ManagementPath,SqliteOpenMode.ReadWrite);
            using var cmd=c.CreateCommand();cmd.CommandText="BEGIN IMMEDIATE";cmd.ExecuteNonQuery();cmd.CommandText="ROLLBACK";cmd.ExecuteNonQuery();
        }
        catch(SqliteException ex) when(ex.SqliteErrorCode==8){return false;}
        catch(SqliteException){/* busy, or not a database: the other checks say it */}
        return true;
    }
    /// <summary>Copies this database to <paramref name="destination"/> and applies, on the copy only, every block it lacks, in order.</summary>
    public (string Sha256,List<string> Applied) UpgradeToCurrentOnCopy(string destination,string geoPackage)
    {
        string sha=BackupTo(destination);var copy=new SqliteStore(destination,geoPackage);var applied=new List<string>();
        void Step(Func<SchemaStatus,bool> missing,string label,Action run){if(missing(copy.Status())){run();applied.Add(label);}}
        Step(s=>!s.Operations030,"gestionale v0.3.0 e blocchi successivi",copy.UpgradeCopyOnly);
        Step(s=>!s.Telemetry031,"telemetria v0.3.1",copy.UpgradeTelemetryCopyOnly);
        Step(s=>!s.Alarm032,"allarmi v0.3.2",copy.UpgradeAlarmCopyOnly);
        Step(s=>!s.DisplayName036,"nome visualizzato v0.3.6",copy.UpgradeDisplayNameCopyOnly);
        Step(s=>!s.Condition0319,"stato e investimenti v0.3.19",copy.UpgradeConditionCopyOnly);
        if(!copy.Status().Current)throw new InvalidDataException("La copia non risulta aggiornata: "+string.Join(", ",copy.Status().Missing()));
        // The person will rename one file by hand: nothing may be left only in the journal next to it.
        using(var done=Open(Path.GetFullPath(destination),SqliteOpenMode.ReadWrite))
        {
            using var flush=done.CreateCommand();flush.CommandText="PRAGMA wal_checkpoint(TRUNCATE)";flush.ExecuteNonQuery();
            using var verify=done.CreateCommand();verify.CommandText="PRAGMA integrity_check";
            if((string?)verify.ExecuteScalar()!="ok")throw new InvalidDataException("La copia aggiornata non supera il controllo di integrità");
        }
        return (sha,applied);
    }
    public void UpgradeAlarmCopyOnly()
    {
        if(!File.Exists(ManagementPath))throw new FileNotFoundException("Copia gestionale non trovata",ManagementPath);
        string file=Path.Combine(Directory.GetCurrentDirectory(),"db","schema","schema_alarm_v032.sql");
        Transaction((c,tx)=>
        {
            if(!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_telemetry_samples_v031'"))
                throw new InvalidOperationException("La copia deve contenere la telemetria v0.3.1");
            using(var cmd=Cmd(c,tx,File.ReadAllText(file)))cmd.ExecuteNonQuery();
            using(var cmd=Cmd(c,tx,NetSchema))cmd.ExecuteNonQuery();
            Execute(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-alarms-v0.3.2')");
            Execute(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-energy-analytics-v0.3.3')");
            EnsureDisplayNameSchema(c,tx);
            EnsureMembershipColumns(c,tx);   // v0.4.29
            return 0;
        });
        using var check=Read();
        if(Scalar(check,null,"PRAGMA integrity_check")?.ToString()!="ok"
           || Count(check,null,"SELECT count(*) FROM pragma_foreign_key_check")!=0)
            throw new InvalidDataException("Migrazione v0.3.3: integrità della copia non verificata");
    }
    /// <summary>Add nullable fm_users.display_name if missing. Safe to call repeatedly on a COPY.</summary>
    public static void EnsureDisplayNameSchema(SqliteConnection c, SqliteTransaction tx)
    {
        if (!Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_users'"))
            throw new InvalidOperationException("Tabella fm_users assente");
        using var net=Cmd(c,tx,NetSchema);
        net.ExecuteNonQuery();
        if (!Exists(c,tx,"SELECT 1 FROM pragma_table_info('fm_users') WHERE name='display_name'"))
            Execute(c,tx,"ALTER TABLE fm_users ADD COLUMN display_name TEXT");
        Execute(c,tx,"INSERT OR IGNORE INTO fm_net_migrations(name) VALUES('fm-display-name-v0.3.6')");
    }
    /// <summary>Apply the v0.3.6 display-name column only to a previously-created COPY. Existing rows stay unchanged (NULL).</summary>
    public void UpgradeDisplayNameCopyOnly()
    {
        if(!File.Exists(ManagementPath))throw new FileNotFoundException("Copia gestionale non trovata",ManagementPath);
        Transaction((c,tx)=>
        {
            EnsureDisplayNameSchema(c,tx);
            EnsureMembershipColumns(c,tx);   // v0.4.29
            return 0;
        });
        using var check=Read();
        if(Scalar(check,null,"PRAGMA integrity_check")?.ToString()!="ok"
           || Count(check,null,"SELECT count(*) FROM pragma_foreign_key_check")!=0)
            throw new InvalidDataException("Migrazione v0.3.6: integrità della copia non verificata");
        if(!Exists(check,null,"SELECT 1 FROM pragma_table_info('fm_users') WHERE name='display_name'"))
            throw new InvalidDataException("Migrazione v0.3.6: colonna display_name assente");
    }
    /// <summary>
    /// API start-up guard: refuse to serve a management DB that predates the running version,
    /// instead of answering HTTP 500 on every login. A missing or not yet initialised DB is left
    /// to the existing checks.
    /// </summary>
    public void RequireCurrentSchema()
    {
        if(!File.Exists(ManagementPath))return;
        // v0.4.19: a file without the base tables is not "not yet initialised": it is damaged, and it must not end in "ready".
        using var c=Read();
        foreach(string t in BaseTables)
            if(!Exists(c,null,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",t))
                throw new InvalidDataException("Il file "+ManagementPath+" non contiene le tabelle di base di SwissFM: è danneggiato oppure non è una banca dati di SwissFM. Ripristinare l'ultima copia di sicurezza (cartella copie) oppure, se non c'è nulla da salvare, rinominarlo ed eseguire 1_Primo_avvio.cmd.");
        if(!Exists(c,null,"SELECT 1 FROM pragma_table_info('fm_users') WHERE name='display_name'"))
            throw new InvalidOperationException(
                "Database gestionale non aggiornato alla v0.3.6 (manca fm_users.display_name). "+
                "Eseguire 3_Aggiorna_database.cmd (oppure --prepare): prepara una copia aggiornata e lascia intatto l'originale.");
    }
    public string BackupTo(string destination)
    {
        // v0.4.19: a problem of the destination is said as such (it used to be reported as a damaged database), in Italian,
        // and no partial copy is left behind. Problems of the source database stay SqliteException/FileNotFound for the caller.
        string shown=destination;
        string Fail(string why)=>"Impossibile scrivere la copia in "+shown+": "+why;
        if(string.IsNullOrWhiteSpace(destination))throw new ArgumentException("Manca il file di destinazione: indicare il nome del nuovo file, per esempio copie\\swissfm-copia.sqlite.");
        try{destination=Path.GetFullPath(destination);}
        catch(Exception ex) when(ex is ArgumentException or NotSupportedException or PathTooLongException){throw new IOException(Fail("il percorso non è valido."));}
        if (Directory.Exists(destination)) throw new IOException(Fail("è una cartella, non un file: indicare anche il nome del nuovo file."));
        if (File.Exists(destination) || destination == ManagementPath) throw new IOException("Il file di destinazione esiste già: scegliere un nome nuovo. Una copia non sovrascrive mai un file.");
        using var src = Read();
        try{Directory.CreateDirectory(Path.GetDirectoryName(destination)!);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException){throw new IOException(Fail("la cartella non esiste o non è scrivibile."));}
        bool done=false;SqliteConnection? dst=null;
        try
        {
            try{dst = Open(destination, SqliteOpenMode.ReadWriteCreate);}
            catch(Exception ex) when(ex is SqliteException or IOException or UnauthorizedAccessException){throw new IOException(Fail("la cartella non esiste o non è scrivibile."));}
            try{src.BackupDatabase(dst);}
            catch(SqliteException ex) when(ex.SqliteErrorCode is 13 or 10 or 8 or 3){throw new IOException(Fail("lo spazio è esaurito o la destinazione non è scrivibile."));}
            using var check = dst.CreateCommand(); check.CommandText = "PRAGMA integrity_check";
            if ((string?)check.ExecuteScalar() != "ok") throw new InvalidDataException("La copia scritta non supera il controllo di integrità: non usarla e ripetere la copia.");
            dst.Dispose();dst=null;
            string sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(destination))).ToLowerInvariant();
            done=true;return sha;
        }
        finally
        {
            dst?.Dispose();
            if(!done)foreach(string leftover in new[]{destination,destination+"-journal",destination+"-wal",destination+"-shm"})
            // v0.4.25: cleanup of a failed copy, best effort: the original error is the one the caller must see, a leftover file is not worth masking it
            {try{if(File.Exists(leftover))File.Delete(leftover);}catch(Exception){}}
        }
    }
    public static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("@p"+i.ToString(CultureInfo.InvariantCulture),args[i] ?? DBNull.Value);
        return cmd;
    }
    public static long Count(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Cmd(c,tx,sql,args);
        var v = cmd.ExecuteScalar();
        return v == null || v == DBNull.Value ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
    }
    public static object? Scalar(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Cmd(c,tx,sql,args);
        var value = cmd.ExecuteScalar();
        return value == DBNull.Value ? null : value;
    }
    public static long Execute(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Cmd(c,tx,sql,args);
        cmd.ExecuteNonQuery();
        // Microsoft.Data.Sqlite has no LastInsertRowId (that is System.Data.SQLite).
        return Count(c, tx, "SELECT last_insert_rowid()");
    }
    public static List<Dictionary<string,object?>> Rows(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Cmd(c,tx,sql,args);
        using var reader = cmd.ExecuteReader();
        var list = new List<Dictionary<string,object?>>();
        while (reader.Read())
        {
            var r = new Dictionary<string,object?>(StringComparer.Ordinal);
            for (var i=0;i<reader.FieldCount;i++) r[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            list.Add(r);
        }
        return list;
    }
    public static Dictionary<string,object?>? Row(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
        => Rows(c,tx,sql,args).FirstOrDefault();
    public static bool Exists(SqliteConnection c, SqliteTransaction? tx, string sql, params object?[] args)
        => Scalar(c,tx,sql,args) is not null;
}
