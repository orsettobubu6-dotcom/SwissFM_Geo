using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Text.Json;

namespace SwissFm.Application;

// v0.4.5 · Comparison between what this database holds about a building and what the federal register (REA/GWR) says now.
// Rules: the program only reads the register and lists the differences. Nothing is changed until an administrator chooses
// the fields to take over. A value the register does not give is never written, and a stored value is never erased because
// the register is silent. When the register cannot be reached the building is marked "not verified", with the reason.

/// <summary>One building as the register returned it. Null means "the register gives no value", never zero.</summary>
public sealed record RegistryFacts(long Egid,string? Address,string? Postcode,string? Locality,string? Municipality,string? Canton,
    int? Category,int? BuildingClass,int? Status,int? ConstructionYear,double? FootprintM2,int? Floors,int? Dwellings,
    double? East,double? North,double? Lon,double? Lat,string? CoordinateSource,string? ReferenceDate);
/// <summary>Fields: take the register's value. Keep: keep the stored value and stop proposing this register value (it is proposed again if the register changes).</summary>
public sealed record RegistryApply(long PortfolioId,long BuildingId,string[]? Fields,string[]? Keep,string CheckedAtUtc);

public sealed class RegistryCompareService(SqliteStore db)
{
    public const int BatchSize=8;            // the federal service is asked at most 15 times a minute by this program
    public const double CoordinateToleranceM=1.0,AreaToleranceM2=0.5;
    private const int SnapshotMaxAgeHours=24;
    private const string Schema="""
        CREATE TABLE IF NOT EXISTS fm_registry_snapshot_v045(
          building_id INTEGER PRIMARY KEY REFERENCES buildings(id) ON DELETE CASCADE,
          outcome TEXT NOT NULL CHECK(outcome IN ('NEVER','OK','DIFFERENCES','NOT_FOUND','NO_EGID')),
          checked_at_utc TEXT NOT NULL, checked_by INTEGER NOT NULL REFERENCES fm_users(id),
          registry_json TEXT, differences_json TEXT NOT NULL DEFAULT '[]', accepted_json TEXT NOT NULL DEFAULT '{}',
          last_attempt_utc TEXT, last_error TEXT);
        CREATE TABLE IF NOT EXISTS fm_registry_changes_v045(
          id INTEGER PRIMARY KEY, building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE CASCADE,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id), field TEXT NOT NULL, old_value TEXT, new_value TEXT,
          registry_date TEXT, applied_by INTEGER NOT NULL REFERENCES fm_users(id), applied_at_utc TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS idx_fm_registry_changes_building ON fm_registry_changes_v045(building_id,applied_at_utc);
        """;
    private static readonly JsonSerializerOptions J=new(){PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower};
    private static long L(object? v)=>Convert.ToInt64(v,CultureInfo.InvariantCulture);
    private static string Now()=>DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture);
    private static string Today()=>DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static bool HasSchema(SqliteConnection c,SqliteTransaction? tx)
        =>SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_registry_snapshot_v045'");

    /// <summary>The fields that are compared, in display order. "Kept" fields live in this feature's own table because the building table has no column for them.</summary>
    public static readonly (string Code,string Label,bool Kept)[] Fields=
    {
        ("address","Indirizzo e denominazione",false),("postcode","NPA e località",true),("municipality","Comune",false),("canton","Cantone",false),
        ("status","Stato dell'edificio",true),("category","Categoria (destinazione)",true),("building_class","Classe (destinazione)",true),
        ("construction_year","Anno di costruzione",false),("footprint_m2","Superficie al suolo",false),("floors","Numero di piani",true),
        ("dwellings","Numero di abitazioni",true),("coordinates","Coordinate LV95",false),
    };

    public sealed record Difference(string Field,string Label,string? Stored,string? Registry,string Kind,bool Applicable,bool Selected,string Severity,string? Note);

    private static string? Num(double? v,string format="0.##")=>v?.ToString(format,CultureInfo.InvariantCulture);
    private static string? Txt(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
    private static bool Same(string? a,string? b)=>string.Equals(Txt(a),Txt(b),StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Pure comparison: stored building row + values accepted earlier + register facts → the list of differences.
    /// No difference is reported for a field the register leaves empty, except a note when the database has a value.
    /// </summary>
    public static List<Difference> Compare(IReadOnlyDictionary<string,object?> building,IReadOnlyDictionary<string,string?> accepted,RegistryFacts r)
    {
        var list=new List<Difference>();
        void Add(string field,string? stored,string? registry,bool equal,bool selected=true,string severity="INFO",string? note=null)
        {
            string label=Fields.First(f=>f.Code==field).Label;
            if(registry is null)
            {
                if(stored is not null)list.Add(new(field,label,stored,null,"MISSING_IN_REGISTRY",false,false,"INFO","Il registro non indica questo dato: il valore salvato resta com'è"));
                return;
            }
            if(equal)return;
            list.Add(new(field,label,stored,registry,stored is null?"NEW":"CHANGED",true,selected,severity,note));
        }
        string? Stored(string column)=>building.TryGetValue(column,out var v)&&v is not null and not DBNull?Txt(Convert.ToString(v,CultureInfo.InvariantCulture)):null;
        string? Kept(string field)=>accepted.TryGetValue(field,out var v)?Txt(v):null;

        // The name may have been chosen by the user: proposed, but not selected by default.
        Add("address",Stored("name"),Txt(r.Address),Same(Stored("name"),r.Address),selected:Stored("name") is null,
            note:Stored("name") is null?null:"Il nome salvato può essere stato scelto da voi: selezionare solo se si vuole quello del registro");
        string? post=r.Postcode is null?null:(r.Postcode+" "+(r.Locality??"")).Trim();
        Add("postcode",Kept("postcode"),post,Same(Kept("postcode"),post));
        Add("municipality",Stored("municipality"),Txt(r.Municipality),Same(Stored("municipality"),r.Municipality));
        Add("canton",Stored("canton"),Txt(r.Canton),Same(Stored("canton"),r.Canton));
        string? status=r.Status?.ToString(CultureInfo.InvariantCulture);
        bool gone=r.Status is 1005 or 1007 or 1008;
        Add("status",Kept("status"),status,Kept("status")==status,severity:gone?"HIGH":"INFO",
            note:r.Status switch{1007=>"Il registro indica l'edificio come demolito",1005=>"Il registro indica l'edificio come non utilizzabile",1008=>"Il registro indica l'edificio come non realizzato",_=>null});
        string? cat=r.Category?.ToString(CultureInfo.InvariantCulture),cls=r.BuildingClass?.ToString(CultureInfo.InvariantCulture);
        Add("category",Kept("category"),cat,Kept("category")==cat,severity:Kept("category") is null?"INFO":"MEDIUM");
        Add("building_class",Kept("building_class"),cls,Kept("building_class")==cls,severity:Kept("building_class") is null?"INFO":"MEDIUM");
        // The building table accepts 1700–2200 only; an older year in the register is shown but cannot be taken over.
        string? year=r.ConstructionYear?.ToString(CultureInfo.InvariantCulture);
        if(r.ConstructionYear is <1700 or >2200){if(Stored("construction_year")!=year)list.Add(new("construction_year","Anno di costruzione",Stored("construction_year"),year,"CHANGED",false,false,"INFO","Anno fuori dall'intervallo che questa banca dati accetta (1700–2200): non aggiornabile"));}
        else Add("construction_year",Stored("construction_year"),year,Stored("construction_year")==year);
        double? area=building.TryGetValue("footprint_m2",out var a)&&a is not null and not DBNull?Convert.ToDouble(a,CultureInfo.InvariantCulture):null;
        Add("footprint_m2",area is null?null:Num(area)+" m²",r.FootprintM2 is null?null:Num(r.FootprintM2)+" m²",area is not null&&r.FootprintM2 is not null&&Math.Abs(area.Value-r.FootprintM2.Value)<=AreaToleranceM2);
        string? floors=r.Floors?.ToString(CultureInfo.InvariantCulture),dw=r.Dwellings?.ToString(CultureInfo.InvariantCulture);
        Add("floors",Kept("floors"),floors,Kept("floors")==floors);
        Add("dwellings",Kept("dwellings"),dw,Kept("dwellings")==dw);
        double? e=building.TryGetValue("lv95_e",out var se)&&se is not null and not DBNull?Convert.ToDouble(se,CultureInfo.InvariantCulture):null;
        double? n=building.TryGetValue("lv95_n",out var sn)&&sn is not null and not DBNull?Convert.ToDouble(sn,CultureInfo.InvariantCulture):null;
        string? storedXY=e is null||n is null?null:Num(e,"0.00")+" / "+Num(n,"0.00");
        bool usable=r.East is >=2_400_000 and <=2_900_000&&r.North is >=1_000_000 and <=1_400_000&&r.Lon is >=5 and <=12&&r.Lat is >=45 and <=48;
        if(!usable)
        {
            if(storedXY is not null)list.Add(new("coordinates","Coordinate LV95",storedXY,null,"MISSING_IN_REGISTRY",false,false,"INFO","Il registro non dà un punto utilizzabile: le coordinate salvate restano com'è"));
        }
        else
        {
            string regXY=Num(r.East,"0.00")+" / "+Num(r.North,"0.00");
            double? dist=e is null||n is null?null:Math.Sqrt(Math.Pow(e.Value-r.East!.Value,2)+Math.Pow(n.Value-r.North!.Value,2));
            string? note=(dist is null?null:"Distanza dal punto salvato: "+dist.Value.ToString(dist<100?"0.0":"0",CultureInfo.InvariantCulture)+" m")
                +(r.CoordinateSource=="ENTRANCE"?(dist is null?"":". ")+"Il registro dà solo il punto dell'ingresso, non quello dell'edificio":"");
            Add("coordinates",storedXY,regXY,dist is not null&&dist<=CoordinateToleranceM,selected:r.CoordinateSource!="ENTRANCE"||storedXY is null,
                severity:dist is >50?"MEDIUM":"INFO",note:string.IsNullOrEmpty(note)?null:note);
        }
        // A register value the administrator chose not to take over is not proposed again while the register keeps saying the same.
        for(int i=0;i<list.Count;i++)
            if(list[i].Applicable&&accepted.TryGetValue("keep:"+list[i].Field,out var kept)&&kept==list[i].Registry)
                list[i]=list[i] with{Kind="KEPT",Applicable=false,Selected=false,Severity="INFO",Note="Valore proprio mantenuto: il registro verrà riproposto solo se cambia"};
        return list;
    }

    private static Dictionary<string,string?> Accepted(object? json)
        =>json is string s&&s.Length>2?JsonSerializer.Deserialize<Dictionary<string,string?>>(s)??new():new();

    private static List<Dictionary<string,object?>> Members(SqliteConnection c,SqliteTransaction? tx,long pid)
        =>SqliteStore.Rows(c,tx,"""
            SELECT DISTINCT b.id,b.egid,b.name,b.municipality,b.canton,b.construction_year,b.footprint_m2,b.lv95_e,b.lv95_n,b.lat,b.lon
            FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1) ORDER BY b.name,b.id
            """,pid,Today());

    /// <summary>What is stored about the last comparison of every building currently in the portfolio. Reads only.</summary>
    public object Overview(Actor actor,long pid)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var members=Members(c,tx,pid);
        var snaps=HasSchema(c,tx)?SqliteStore.Rows(c,tx,"""
            SELECT s.*,u.username FROM fm_registry_snapshot_v045 s LEFT JOIN fm_users u ON u.id=s.checked_by
            WHERE s.building_id IN (SELECT building_id FROM portfolio_buildings WHERE portfolio_id=@p0)
            """,pid).ToDictionary(r=>L(r["building_id"])):new();
        var items=members.Select(b=>
        {
            snaps.TryGetValue(L(b["id"]),out var s);
            var diffs=s is null?new List<Difference>():JsonSerializer.Deserialize<List<Difference>>((string)s["differences_json"]!,J)??new();
            string state=b["egid"] is null or DBNull?"NO_EGID":s is null?"NEVER":(string)s["outcome"]!;
            return new
            {
                building_id=L(b["id"]),egid=b["egid"] is null or DBNull?(long?)null:L(b["egid"]),name=(string?)b["name"]??"",municipality=(string?)b["municipality"]??"",
                state,checked_at_utc=s?["checked_at_utc"] is string at&&at.Length>0?at:null,checked_by=s?["username"] as string,
                registry_date=s?["registry_json"] is string rj?JsonSerializer.Deserialize<RegistryFacts>(rj,J)?.ReferenceDate:null,
                last_attempt_utc=s?["last_attempt_utc"] as string,last_error=s?["last_error"] as string,
                // what the register said and was taken as reference (status, destination, postcode, floors, dwellings)
                known=Accepted(s?["accepted_json"]).Where(k=>!k.Key.StartsWith("keep:",StringComparison.Ordinal)&&k.Value is not null)
                    .OrderBy(k=>Array.FindIndex(Fields,f=>f.Code==k.Key)).Select(k=>new{field=k.Key,label=Fields.FirstOrDefault(f=>f.Code==k.Key).Label,value=k.Value}).ToList(),
                differences=diffs,open=diffs.Count(d=>d.Applicable),severity=diffs.Any(d=>d.Severity=="HIGH")||state=="NOT_FOUND"?"HIGH":diffs.Any(d=>d.Applicable&&d.Severity=="MEDIUM")?"MEDIUM":diffs.Any(d=>d.Applicable)?"INFO":"NONE",
            };
        }).ToList();
        return new
        {
            portfolio_id=pid,can_check=actor.Role!="ANALYST",can_apply=actor.Role=="ADMIN",batch_size=BatchSize,
            fields=Fields.Select(f=>new{code=f.Code,label=f.Label}),
            summary=new{buildings=items.Count,never=items.Count(i=>i.state=="NEVER"),ok=items.Count(i=>i.state=="OK"),with_differences=items.Count(i=>i.state=="DIFFERENCES"),
                not_found=items.Count(i=>i.state=="NOT_FOUND"),no_egid=items.Count(i=>i.state=="NO_EGID"),unreachable=items.Count(i=>i.last_error is not null)},
            items,
            source="Registro federale degli edifici e delle abitazioni (REA), geo.admin.ch",
            rule="Il programma legge il registro e mostra le differenze. Nessun dato dell'edificio viene modificato finché l'amministratore non sceglie che cosa aggiornare. Stato, destinazione, NPA, piani e abitazioni non hanno un valore salvato: la prima lettura diventa il riferimento per i confronti successivi."
        };
    }

    /// <summary>The buildings to ask the register about: one building, or the ones verified longest ago. Requires the right to work on the portfolio.</summary>
    public List<(long BuildingId,long? Egid)> Due(Actor actor,long pid,long? buildingId)
    {
        if(actor.Role=="ANALYST")throw new UnauthorizedAccessException("Il profilo di sola lettura non può avviare la verifica");
        return db.Transaction((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,pid,true);
            using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=Schema;cmd.ExecuteNonQuery();}
            var members=Members(c,tx,pid);
            if(buildingId is long one)
            {
                var b=members.FirstOrDefault(m=>L(m["id"])==one)??throw new UnauthorizedAccessException("Edificio non presente in questo portafoglio");
                return new List<(long,long?)>{(one,b["egid"] is null or DBNull?null:L(b["egid"]))};
            }
            var when=SqliteStore.Rows(c,tx,"SELECT building_id,COALESCE(last_attempt_utc,checked_at_utc) AS at FROM fm_registry_snapshot_v045").ToDictionary(r=>L(r["building_id"]),r=>(string?)r["at"]??"");
            return members.Select(m=>(Id:L(m["id"]),Egid:m["egid"] is null or DBNull?(long?)null:L(m["egid"])))
                .OrderBy(m=>when.TryGetValue(m.Id,out var at)?at:"").ThenBy(m=>m.Id).Take(BatchSize).Select(m=>(m.Id,m.Egid)).ToList();
        });
    }

    /// <summary>Stores the result of one question to the register. facts=null with found=true never happens; found=false means the register does not know the EGID.</summary>
    public void Record(Actor actor,long pid,long buildingId,RegistryFacts? facts,bool found)
    {
        db.Transaction<object?>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,pid,buildingId,true);
            var b=SqliteStore.Row(c,tx,"SELECT id,egid,name,municipality,canton,construction_year,footprint_m2,lv95_e,lv95_n FROM buildings WHERE id=@p0",buildingId)!;
            var old=SqliteStore.Row(c,tx,"SELECT accepted_json FROM fm_registry_snapshot_v045 WHERE building_id=@p0",buildingId);
            var accepted=Accepted(old?["accepted_json"]);
            string outcome;string diffs="[]";string? registry=null;
            if(b["egid"] is null or DBNull)outcome="NO_EGID";
            else if(!found||facts is null)outcome="NOT_FOUND";
            else
            {
                if(facts.Egid!=L(b["egid"]))throw new InvalidOperationException("Risposta del registro per un altro EGID: scartata");
                // Register attributes this database has no column for (status, destination, postcode, floors, dwellings) have nothing
                // to be compared with the first time: the first value read becomes the reference, and is logged as such. From then on
                // a different value in the register is a difference like any other. No stored building data is touched by this.
                foreach(var first in Compare(b,accepted,facts).Where(d=>d.Kind=="NEW"&&Fields.First(f=>f.Code==d.Field).Kept))
                {
                    accepted[first.Field]=first.Registry;
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_registry_changes_v045(building_id,portfolio_id,field,old_value,new_value,registry_date,applied_by,applied_at_utc) VALUES(@p0,@p1,@p2,NULL,@p3,@p4,@p5,@p6)",
                        buildingId,pid,first.Field,first.Registry,facts.ReferenceDate,actor.Id,Now());
                }
                var list=Compare(b,accepted,facts);
                outcome=list.Any(d=>d.Applicable)?"DIFFERENCES":"OK";diffs=JsonSerializer.Serialize(list,J);registry=JsonSerializer.Serialize(facts,J);
            }
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_registry_snapshot_v045(building_id,outcome,checked_at_utc,checked_by,registry_json,differences_json,accepted_json,last_attempt_utc,last_error)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p2,NULL)
                ON CONFLICT(building_id) DO UPDATE SET outcome=excluded.outcome,checked_at_utc=excluded.checked_at_utc,checked_by=excluded.checked_by,
                  registry_json=excluded.registry_json,differences_json=excluded.differences_json,last_attempt_utc=excluded.last_attempt_utc,last_error=NULL
                """,buildingId,outcome,Now(),actor.Id,registry,diffs,JsonSerializer.Serialize(accepted));
            return null;
        });
    }

    /// <summary>The register could not be asked. The last good comparison is kept; only the failed attempt is noted.</summary>
    public void RecordFailure(Actor actor,long pid,long buildingId,string message)
    {
        db.Transaction<object?>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,pid,buildingId,true);
            using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=Schema;cmd.ExecuteNonQuery();}
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_registry_snapshot_v045(building_id,outcome,checked_at_utc,checked_by,last_attempt_utc,last_error) VALUES(@p0,'NEVER','',@p1,@p2,@p3)
                ON CONFLICT(building_id) DO UPDATE SET last_attempt_utc=excluded.last_attempt_utc,last_error=excluded.last_error
                """,buildingId,actor.Id,Now(),message.Length>300?message[..300]:message);
            return null;
        });
    }

    /// <summary>
    /// Takes over the chosen fields from the last reading of the register. Administrator only. The reading must be the one
    /// the user was shown (same time stamp) and not older than a day; every change is written to the change log.
    /// </summary>
    public object Apply(Actor actor,RegistryApply dto)
    {
        if(actor.Role!="ADMIN")throw new UnauthorizedAccessException("Solo l'amministratore può aggiornare i dati di un edificio");
        var wanted=(dto.Fields??Array.Empty<string>()).Distinct().ToList();var keep=(dto.Keep??Array.Empty<string>()).Distinct().ToList();
        if(wanted.Count+keep.Count==0)throw new ArgumentException("Nessun campo selezionato");
        if(wanted.Concat(keep).Any(f=>Fields.All(k=>k.Code!=f)))throw new ArgumentException("Campo sconosciuto");
        if(wanted.Intersect(keep).Any())throw new ArgumentException("Lo stesso campo non può essere aggiornato e mantenuto insieme");
        if(string.IsNullOrWhiteSpace(dto.CheckedAtUtc))throw new ArgumentException("Manca il riferimento al confronto mostrato");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,dto.BuildingId,true);
            if(!HasSchema(c,tx))throw new InvalidOperationException("Edificio mai confrontato con il registro");
            var s=SqliteStore.Row(c,tx,"SELECT * FROM fm_registry_snapshot_v045 WHERE building_id=@p0",dto.BuildingId)??throw new InvalidOperationException("Edificio mai confrontato con il registro");
            if((s["checked_at_utc"] as string)!=dto.CheckedAtUtc)throw new InvalidOperationException("Il confronto è stato ripetuto nel frattempo: ricaricare e scegliere di nuovo");
            if(s["registry_json"] is not string json)throw new InvalidOperationException("Nessuna lettura del registro da applicare");
            var at=DateTime.Parse((string)s["checked_at_utc"]!,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal);
            if(DateTime.UtcNow-at>TimeSpan.FromHours(SnapshotMaxAgeHours))throw new InvalidOperationException("La lettura del registro ha più di 24 ore: ripetere la verifica prima di aggiornare");
            var facts=JsonSerializer.Deserialize<RegistryFacts>(json,J)!;
            var b=SqliteStore.Row(c,tx,"SELECT id,egid,name,municipality,canton,construction_year,footprint_m2,lv95_e,lv95_n FROM buildings WHERE id=@p0",dto.BuildingId)!;
            var accepted=Accepted(s["accepted_json"]);
            var before=Compare(b,accepted,facts).Where(d=>d.Applicable).ToDictionary(d=>d.Field);
            var missing=wanted.Concat(keep).Where(f=>!before.ContainsKey(f)).ToList();
            if(missing.Count>0)throw new InvalidOperationException("Nessuna differenza da applicare per: "+string.Join(", ",missing.Select(f=>Fields.First(k=>k.Code==f).Label)));
            foreach(string f in wanted)
            {
                var d=before[f];
                switch(f)
                {
                    case "address":SqliteStore.Execute(c,tx,"UPDATE buildings SET name=@p1,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",dto.BuildingId,facts.Address!.Trim());break;
                    case "municipality":SqliteStore.Execute(c,tx,"UPDATE buildings SET municipality=@p1,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",dto.BuildingId,facts.Municipality!.Trim());break;
                    case "canton":SqliteStore.Execute(c,tx,"UPDATE buildings SET canton=@p1,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",dto.BuildingId,facts.Canton!.Trim());break;
                    case "construction_year":SqliteStore.Execute(c,tx,"UPDATE buildings SET construction_year=@p1,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",dto.BuildingId,facts.ConstructionYear);break;
                    case "footprint_m2":SqliteStore.Execute(c,tx,"UPDATE buildings SET footprint_m2=@p1,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",dto.BuildingId,facts.FootprintM2);break;
                    case "coordinates":
                    {
                        var was=SqliteStore.Row(c,tx,"SELECT lv95_e,lv95_n,lat,lon FROM buildings WHERE id=@p0",dto.BuildingId)!;
                        SqliteStore.Execute(c,tx,"UPDATE buildings SET lv95_e=@p1,lv95_n=@p2,lon=@p3,lat=@p4,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",dto.BuildingId,facts.East,facts.North,facts.Lon,facts.Lat);
                        // v0.4.22: the position changed, so the history of positions (the journal MapService.Positions reads) gets its line, here and in the other portfolios
                        double? D(string k)=>was[k] is null or DBNull?null:Convert.ToDouble(was[k],CultureInfo.InvariantCulture);
                        MapService.PosPoint? prev=D("lv95_e") is double pe&&D("lv95_n") is double pn&&D("lat") is double pla&&D("lon") is double plo?new(Math.Round(pe,2),Math.Round(pn,2),Math.Round(pla,7),Math.Round(plo,7)):null;
                        var next=new MapService.PosPoint(Math.Round(facts.East!.Value,2),Math.Round(facts.North!.Value,2),Math.Round(facts.Lat!.Value,7),Math.Round(facts.Lon!.Value,7));
                        MapService.WritePositionJournal(c,tx,actor.Id,dto.PortfolioId,dto.BuildingId,MapService.RegistryNote,prev,next,Today());
                        break;
                    }
                    default:accepted[f]=d.Registry;break;   // kept fields: status, category, class, postcode, floors, dwellings
                }
                SqliteStore.Execute(c,tx,"INSERT INTO fm_registry_changes_v045(building_id,portfolio_id,field,old_value,new_value,registry_date,applied_by,applied_at_utc) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
                    dto.BuildingId,dto.PortfolioId,f,d.Stored,d.Registry,facts.ReferenceDate,actor.Id,Now());
            }
            foreach(string f in keep)
            {
                accepted["keep:"+f]=before[f].Registry;
                SqliteStore.Execute(c,tx,"INSERT INTO fm_registry_changes_v045(building_id,portfolio_id,field,old_value,new_value,registry_date,applied_by,applied_at_utc) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
                    dto.BuildingId,dto.PortfolioId,f,before[f].Stored,"valore proprio mantenuto (registro: "+before[f].Registry+")",facts.ReferenceDate,actor.Id,Now());
            }
            b=SqliteStore.Row(c,tx,"SELECT id,egid,name,municipality,canton,construction_year,footprint_m2,lv95_e,lv95_n FROM buildings WHERE id=@p0",dto.BuildingId)!;
            var after=Compare(b,accepted,facts);
            SqliteStore.Execute(c,tx,"UPDATE fm_registry_snapshot_v045 SET outcome=@p1,differences_json=@p2,accepted_json=@p3 WHERE building_id=@p0",
                dto.BuildingId,after.Any(d=>d.Applicable)?"DIFFERENCES":"OK",JsonSerializer.Serialize(after,J),JsonSerializer.Serialize(accepted));
            AuthService.Log(c,tx,actor.Id,"NET_REGISTRY_APPLY","OK");
            return new{building_id=dto.BuildingId,applied=wanted,kept=keep,remaining=after.Count(d=>d.Applicable)};
        });
    }

    /// <summary>The changes taken over from the register for one building, newest first.</summary>
    public object History(Actor actor,long pid,long buildingId)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequireBuilding(c,tx,actor,pid,buildingId);
        if(!HasSchema(c,tx))return new{items=Array.Empty<object>()};
        return new{items=SqliteStore.Rows(c,tx,"""
            SELECT ch.field,ch.old_value,ch.new_value,ch.registry_date,ch.applied_at_utc,u.username FROM fm_registry_changes_v045 ch
            LEFT JOIN fm_users u ON u.id=ch.applied_by WHERE ch.building_id=@p0 ORDER BY ch.id DESC LIMIT 200
            """,buildingId).Select(r=>new{field=(string)r["field"]!,label=Fields.FirstOrDefault(f=>f.Code==(string)r["field"]!).Label,old_value=r["old_value"] as string,
                new_value=r["new_value"] as string,registry_date=r["registry_date"] as string,applied_at_utc=(string)r["applied_at_utc"]!,applied_by=r["username"] as string})};
    }
}
