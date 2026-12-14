using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SwissFm.Application;
using SwissFm.Domain;
using SwissFm.Infrastructure;

/// <summary>
/// v0.4.5 — reference cases for the register comparison and for every diagnostic rule. Deterministic: a new database,
/// rows written by hand, a fixed clock (Monday 15.06.2026, 12:00). Every rule gets a case that must be reported, a
/// neighbouring case that must not, and the proof that too little history gives "insufficient data" and no finding.
/// </summary>
static class DiagnosticsChecks
{
    private static readonly DateTime Clock=new(2026,6,15,12,0,0,DateTimeKind.Utc);
    internal static void Must(bool ok,string why){if(!ok)throw new Exception(why);}
    internal static T Throws<T>(Action f) where T:Exception
    {
        try{f();}catch(T ex){return ex;}catch(Exception other){throw new Exception("Expected "+typeof(T).Name+", got "+other.GetType().Name+": "+other.Message);}
        throw new Exception("Expected "+typeof(T).Name+", nothing was thrown");
    }
    internal static JsonElement Tree(object o)=>JsonSerializer.SerializeToElement(o,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower});

    internal sealed class World:IDisposable
    {
        public readonly string Path;public readonly SqliteStore Db;public readonly Actor Admin,Manager,Analyst,Outsider;public readonly long Pid,Other;
        public readonly long B1,B2,B3;   // B1 and B2 in the portfolio, B3 in another one
        public World(string root)
        {
            Path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"swissfm-diag-"+Guid.NewGuid().ToString("N")+".sqlite");
            Db=new SqliteStore(Path,System.IO.Path.Combine(System.IO.Path.GetTempPath(),"no-geopackage.gpkg"));Db.InitializeNew(System.IO.Path.Combine(root,"db","schema"));
            var auth=new AuthService(Db);long admin=auth.BootstrapAdmin("capo","Secure!AdminPassword2026");Admin=new Actor(admin,"capo","ADMIN","");
            var fm=new FacilityService(Db);
            Pid=Tree(fm.CreatePortfolio(Admin,new PortfolioCreate("Diagnostica"))).GetProperty("id").GetInt64();Other=Tree(fm.CreatePortfolio(Admin,new PortfolioCreate("Altro"))).GetProperty("id").GetInt64();
            Manager=new Actor(auth.CreateUser("anna","Secure!ManagerPassword2026","MANAGER",null,new[]{Pid}),"anna","MANAGER","");
            Analyst=new Actor(auth.CreateUser("lea","Secure!AnalystPassword2026","ANALYST",null,new[]{Pid}),"lea","ANALYST","");
            Outsider=new Actor(auth.CreateUser("bruno","Secure!OtherPassword2026","MANAGER",null,new[]{Other}),"bruno","MANAGER","");
            B1=Building(101,"Via Uno 1",Pid);B2=Building(102,"Via Due 2",Pid);B3=Building(103,"Via Tre 3",Other);
        }
        public long Sql(string sql,params object?[] args)=>Db.Transaction((c,tx)=>SqliteStore.Execute(c,tx,sql,args));
        public long Count(string sql,params object[] args)=>Db.Transaction((c,tx)=>SqliteStore.Count(c,tx,sql,args));
        public long Building(long egid,string name,long portfolio)
        {
            long b=Sql("INSERT INTO buildings(egid,name,municipality,canton,construction_year,footprint_m2,lv95_e,lv95_n,lat,lon,source) VALUES(@p0,@p1,'Mendrisio','TI',1980,400.0,2720000.0,1081000.0,45.87,8.98,'REA')",egid,name);
            Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",portfolio,b);return b;
        }
        public long Meter(long building,string code,string vector,string unit,long portfolio,string created="2024-01-01 00:00:00")
        {
            long m=Sql("INSERT INTO fm_meters(building_id,meter_code,vector,unit,source_ref,created_at) VALUES(@p0,@p1,@p2,@p3,'test',@p4)",building,code,vector,unit,created);
            Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('meter',@p0,@p1,@p2,'test')",m,portfolio,Admin.Id);return m;
        }
        public void Reading(long meter,string start,string end,double quantity)=>Sql("INSERT INTO fm_meter_consumption(meter_id,period_start,period_end,quantity_milli,source_ref) VALUES(@p0,@p1,@p2,@p3,'test')",meter,start,end,(long)Math.Round(quantity*1000));
        /// <summary>Monthly readings from the first month given, one value per month.</summary>
        public void Monthly(long meter,int year,int month,params double[] values)
        {
            var d=new DateOnly(year,month,1);
            foreach(double v in values){Reading(meter,d.ToString("yyyy-MM-dd"),d.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd"),v);d=d.AddMonths(1);}
        }
        private int docs;
        public long Invoice(long building,string service,string date,long rappen,string supplier="Fornitore SA",string? start=null,string? end=null,string status="VERIFIED",long? lineRappen=null,long? allocated=null,string cost="OPEX",long? portfolio=null,string approval="APPROVED")
        {
            docs++;long d=Sql("INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,verification_status,evidence_ref) VALUES(@p0,@p1,'INVOICE',@p2,@p3,@p4,'test')",supplier,"F-"+docs.ToString("0000"),date,rappen,status);
            Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('document',@p0,@p1,@p2,'test')",d,portfolio??Pid,Admin.Id);
            long l=Sql("INSERT INTO fm_document_lines(document_id,line_no,service_code,cost_type,gross_rappen,period_start,period_end) VALUES(@p0,1,@p1,@p2,@p3,@p4,@p5)",d,service,cost,lineRappen??rappen,start??date,end??date);
            Sql("INSERT INTO fm_cost_allocations(line_id,building_id,fiscal_year,allocated_rappen,allocation_method,approval_status,evidence_ref) VALUES(@p0,@p1,@p2,@p3,'DIRECT',@p4,'test')",l,building,int.Parse(date[..4]),allocated??lineRappen??rappen,approval);
            return d;
        }
        public long Order(long building,string title,string created,string status="OPEN",string priority="NORMAL",string type="CORRECTIVE",string? due=null,string? done=null,long? asset=null,long? portfolio=null)
        {
            long o=Sql("INSERT INTO fm_work_orders_v030(portfolio_id,building_id,asset_id,title,priority,order_type,status,due_on,evidence_ref,created_by,created_at,updated_at) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,'test',@p8,@p9,@p9)",
                portfolio??Pid,building,asset,title,priority,type,status,due,Admin.Id,created+" 08:00:00");
            if(done is not null)Sql("INSERT INTO fm_work_order_events_v030(work_order_id,portfolio_id,from_status,to_status,note,evidence_ref,actor_id,at_utc) VALUES(@p0,@p1,'IN_PROGRESS','DONE','eseguito','test',@p2,@p3)",o,portfolio??Pid,Admin.Id,done+" 16:00:00");
            return o;
        }
        public long Point(long building,string code,string unit="kW",string kind="INSTANT",string privacy="BUILDING",long? portfolio=null)
            =>Sql("INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,sampling_seconds,privacy_class,evidence_ref,created_by) VALUES(@p0,@p1,@p2,@p2,1,'active_power',@p3,@p4,'MANUAL',900,@p5,'test',@p6)",
                portfolio??Pid,building,code,unit,kind,privacy,Admin.Id);
        /// <summary>One sample every 15 minutes for the given number of days ending at the clock; the value is chosen from the Swiss local time.</summary>
        public void Samples(long point,int days,Func<DateTime,double> value,int endHoursAgo=0,int everyNth=1)
        {
            var zone=TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
            Db.Transaction<object?>((c,tx)=>
            {
                using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText="INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(@p,@t,@v,'VALID')";
                var p=cmd.Parameters.Add("@p",SqliteType.Integer);var t=cmd.Parameters.Add("@t",SqliteType.Text);var v=cmd.Parameters.Add("@v",SqliteType.Integer);p.Value=point;
                int n=0;for(var at=Clock.AddDays(-days);at<=Clock.AddHours(-endHoursAgo);at=at.AddMinutes(15))
                {
                    if(n++%everyNth!=0)continue;
                    t.Value=at.ToString("yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture);v.Value=(long)Math.Round(value(TimeZoneInfo.ConvertTimeFromUtc(at,zone))*1000);cmd.ExecuteNonQuery();
                }
                return null;
            });
        }
        public JsonElement Board(Actor? actor=null,long? building=null)=>Tree(new DiagnosticsService(Db,()=>Clock).Board(actor??Manager,Pid,building));
        public void Dispose(){SqliteConnection.ClearAllPools();foreach(string f in new[]{Path,Path+"-wal",Path+"-shm"})if(File.Exists(f))File.Delete(f);}
    }
    private static List<JsonElement> Of(JsonElement board,string rule)=>board.GetProperty("findings").EnumerateArray().Where(f=>f.GetProperty("rule").GetString()==rule).ToList();
    private static JsonElement Rule(JsonElement board,string rule)=>board.GetProperty("rules").EnumerateArray().First(r=>r.GetProperty("code").GetString()==rule);
    private static bool About(JsonElement f,string text)=>(f.GetProperty("subject").GetString()+" "+f.GetProperty("what").GetString()).Contains(text,StringComparison.Ordinal);
    private static void Explained(IEnumerable<JsonElement> findings)
    {
        foreach(var f in findings)
        {
            Must(f.GetProperty("what").GetString()!.Length>=40,"a finding must be a full sentence with its numbers: "+f);
            Must(f.GetProperty("value").ValueKind==JsonValueKind.String&&f.GetProperty("subject").GetString()!.Length>0,"a finding must carry the measured value and its subject: "+f);
            Must(f.GetProperty("severity").GetString() is "HIGH" or "MEDIUM","severity: "+f);
        }
    }

    public static void Run(Action<string,Action> check,string root)
    {
        // ------------------------------------------------------------------ statistics
        check("DIAG statistics: median, robust spread and Theil–Sen trend give the textbook values",()=>
        {
            Must(DiagnosticsService.Median(new double[]{5,1,3})==3&&DiagnosticsService.Median(new double[]{4,1,3,2})==2.5,"median");
            Must(Math.Abs(DiagnosticsService.RobustSpread(new double[]{1,2,3,4,100})-1.4826)<1e-9,"MAD of 1,2,3,4,100 is 1 (one outlier does not move it)");
            var up=DiagnosticsService.Trend(Enumerable.Range(0,8).Select(i=>((double)i,10+2.0*i)).ToList());Must(Math.Abs(up.Slope-2)<1e-9&&up.Agreement==1,"straight line: slope 2, full agreement");
            var noisy=DiagnosticsService.Trend(new (double,double)[]{(0,10),(1,10),(2,10),(3,10),(4,10),(5,500)});Must(noisy.Slope==0&&noisy.Agreement==0,"one outlier is not a trend");
            Must(DiagnosticsService.Trend(new (double,double)[]{(1,5)}).Slope==0,"a single point has no trend");
        });
        // ------------------------------------------------------------------ empty portfolio
        check("DIAG empty portfolio: every rule says 'insufficient data' with its reason, and nothing is reported",()=>
        {
            using var w=new World(root);var b=w.Board();
            Must(b.GetProperty("findings").GetArrayLength()==0&&b.GetProperty("summary").GetProperty("findings").GetInt32()==0,"no findings without data");
            var rules=b.GetProperty("rules").EnumerateArray().ToList();
            Must(rules.Count==9&&rules.All(r=>r.GetProperty("status").GetString()=="INSUFFICIENT_DATA"&&r.GetProperty("reason").GetString()!.Length>10&&r.GetProperty("how").GetString()!.Length>80),"nine rules, each explained and each without data");
            Must(b.GetProperty("sla_summary").EnumerateArray().All(s=>s.GetProperty("median_days").ValueKind==JsonValueKind.Null&&s.GetProperty("on_time_share").ValueKind==JsonValueKind.Null),"no median and no share are invented");
        });
        // ------------------------------------------------------------------ R1
        check("DIAG meters: a jump is reported with value, median and threshold; normal variation and short history are not",()=>
        {
            using var w=new World(root);
            long jump=w.Meter(w.B1,"EL-SALTO","electricity","kWh",w.Pid);w.Monthly(jump,2025,11,3000,3100,3100,2800,3100,3000,6200);        // May 2026: twice the usual
            long calm=w.Meter(w.B1,"EL-CALMO","electricity","kWh",w.Pid);w.Monthly(calm,2025,11,3000,3100,3100,2800,3100,3000,3400);        // +10%: inside the 30%
            long drop=w.Meter(w.B2,"H2O-CALO","water","m3",w.Pid);w.Monthly(drop,2025,11,300,310,310,280,310,300,90);                       // −70%
            long few=w.Meter(w.B2,"EL-NUOVO","electricity","kWh",w.Pid);w.Monthly(few,2026,2,3000,3100,3000,9000);                          // only 3 earlier periods
            long heat=w.Meter(w.B1,"GAS-INVERNO","gas","m3",w.Pid);w.Reading(heat,"2025-01-01","2025-01-31",1000);w.Reading(heat,"2025-07-01","2025-07-31",100);w.Reading(heat,"2026-01-01","2026-01-31",1500);
            long heatOk=w.Meter(w.B2,"GAS-ESTATE","gas","m3",w.Pid);w.Reading(heatOk,"2025-01-01","2025-01-31",1000);w.Reading(heatOk,"2025-07-01","2025-07-31",100);w.Reading(heatOk,"2026-07-01","2026-07-31",110);
            long foreign=w.Meter(w.B3,"EL-ALTRUI","electricity","kWh",w.Other);w.Monthly(foreign,2025,11,3000,3100,3100,2800,3100,3000,9900);
            var b=w.Board();var f=Of(b,"METER_JUMP");Explained(f);
            Must(f.Count==3,"three findings expected (jump, drop, winter gas), got "+f.Count+": "+string.Join(" | ",f.Select(x=>x.GetProperty("subject").GetString())));
            var j=f.Single(x=>About(x,"EL-SALTO"));Must(j.GetProperty("what").GetString()!.Contains("+10")&&j.GetProperty("reference").GetString()!.Contains("mediana")&&j.GetProperty("severity").GetString()=="HIGH","the jump: about +103%, against the median, high: "+j);
            Must(f.Any(x=>About(x,"H2O-CALO")&&x.GetProperty("what").GetString()!.Contains('−')),"a drop is reported too, with its sign");
            Must(f.Any(x=>About(x,"GAS-INVERNO")&&x.GetProperty("what").GetString()!.Contains("anno prima")&&x.GetProperty("what").GetString()!.Contains("+50%")),"heating: January against January, +50%");
            Must(!f.Any(x=>About(x,"EL-CALMO")||About(x,"EL-NUOVO")||About(x,"GAS-ESTATE")||About(x,"EL-ALTRUI")),"calm, too new, summer gas and another portfolio's meter must not appear");
            Must(Rule(b,"METER_JUMP").GetProperty("examined").GetInt32()==5,"examined: 3 with history + 2 seasonal with last year; the new meter is not counted");
        });
        // ------------------------------------------------------------------ R2
        check("DIAG missing readings: late meters, holes between periods, silent channels and thin coverage",()=>
        {
            using var w=new World(root);
            long late=w.Meter(w.B1,"EL-RITARDO","electricity","kWh",w.Pid);w.Monthly(late,2025,9,100,100,100,100,100);                    // last reading to 31.01.2026: 135 days
            long fresh=w.Meter(w.B1,"EL-PUNTUALE","electricity","kWh",w.Pid);w.Monthly(fresh,2026,1,100,100,100,100,100);                  // to 31.05.2026: 15 days
            long hole=w.Meter(w.B2,"EL-BUCO","electricity","kWh",w.Pid);w.Monthly(hole,2026,1,100,100);w.Monthly(hole,2026,4,100,100);     // March missing
            long never=w.Meter(w.B2,"EL-MAI","electricity","kWh",w.Pid,"2026-01-01 00:00:00");
            long justMade=w.Meter(w.B2,"EL-APPENA","electricity","kWh",w.Pid,"2026-06-01 00:00:00");
            long silent=w.Point(w.B1,"P-MUTO");w.Samples(silent,10,_=>5,endHoursAgo:30);
            long alive=w.Point(w.B1,"P-VIVO");w.Samples(alive,10,_=>5);
            long thin=w.Point(w.B2,"P-RADO");w.Samples(thin,10,_=>5,everyNth:2);                                                           // half of the samples
            long empty=w.Point(w.B2,"P-VUOTO");
            var f=Of(w.Board(),"READING_MISSING");Explained(f);
            Must(f.Any(x=>About(x,"EL-RITARDO")&&x.GetProperty("value").GetString()=="135 giorni"),"late meter: 135 days");
            Must(f.Any(x=>About(x,"EL-BUCO")&&x.GetProperty("what").GetString()!.Contains("01.03.2026")&&x.GetProperty("what").GetString()!.Contains("31.03.2026")&&x.GetProperty("value").GetString()=="31 giorni"),"hole: the whole of March");
            Must(f.Any(x=>About(x,"EL-MAI")&&About(x,"nessuna lettura")),"registered five months ago, never read");
            Must(f.Any(x=>About(x,"P-MUTO")&&x.GetProperty("value").GetString()=="30 ore"),"silent for 30 hours");
            Must(f.Any(x=>About(x,"P-RADO")&&x.GetProperty("value").GetString()=="50%"),"half of the expected samples");
            Must(f.Any(x=>About(x,"P-VUOTO")&&About(x,"mai ricevuto")),"active channel without any sample");
            Must(!f.Any(x=>About(x,"EL-PUNTUALE")||About(x,"EL-APPENA")||About(x,"P-VIVO")),"punctual meter, meter created two weeks ago and live channel must not appear");
            Must(f.Count==6,"exactly six findings, got "+f.Count);
        });
        // ------------------------------------------------------------------ R3
        check("DIAG unusual expenses: an invoice far above its own history, and a budget overrun; ordinary invoices and investments are not",()=>
        {
            using var w=new World(root);
            for(int m=1;m<=8;m++)w.Invoice(w.B1,"PUL",$"2025-{m+4:00}-10",100_000+m*1000);
            long big=w.Invoice(w.B1,"PUL","2026-05-20",320_000);                                     // three times the median
            for(int m=1;m<=8;m++)w.Invoice(w.B2,"PUL",$"2025-{m+4:00}-10",100_000+m*1000);
            w.Invoice(w.B2,"PUL","2026-05-20",118_000);                                              // +13%
            for(int m=1;m<=3;m++)w.Invoice(w.B2,"CUS",$"2026-0{m}-10",50_000);
            w.Invoice(w.B2,"CUS","2026-05-20",900_000);                                              // only 3 earlier invoices
            for(int m=1;m<=8;m++)w.Invoice(w.B1,"EDI",$"2025-{m+4:00}-10",100_000,cost:"CAPEX");
            w.Invoice(w.B1,"EDI","2026-05-20",5_000_000,cost:"CAPEX");                               // investments are lumpy: out of scope
            long second=w.Analyst.Id;
            w.Sql("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,status,evidence_ref,created_by,approved_by,approved_at) VALUES(@p0,@p1,2026,'OPEX','PUL',300000,'APPROVED','test',@p2,@p3,'2026-01-05')",w.Pid,w.B1,w.Admin.Id,second);
            w.Sql("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,status,evidence_ref,created_by,approved_by,approved_at) VALUES(@p0,@p1,2026,'OPEX','PUL',2000000,'APPROVED','test',@p2,@p3,'2026-01-05')",w.Pid,w.B2,w.Admin.Id,second);
            var f=Of(w.Board(),"COST_UNUSUAL");Explained(f);
            var hit=f.Single(x=>x.GetProperty("object_id").ValueKind==JsonValueKind.Number&&x.GetProperty("object_id").GetInt64()==big);
            Must(hit.GetProperty("value").GetString()=="CHF 3’200.00"&&hit.GetProperty("reference").GetString()!.StartsWith("CHF 1’04",StringComparison.Ordinal)&&hit.GetProperty("what").GetString()!.Contains("8 fatture"),"the invoice, its amount, the median of the 8 earlier ones: "+hit);
            Must(f.Any(x=>About(x,"Budget 2026")&&x.GetProperty("building_id").GetInt64()==w.B1&&x.GetProperty("what").GetString()!.Contains("superato")),"budget of building 1 exceeded (CHF 3'000 against CHF 4'200+ spent)");
            Must(f.Count==2,"only these two: no +13% invoice, no invoice with 3 predecessors, no investment, no budget within its limit. Got "+f.Count+": "+string.Join(" | ",f.Select(x=>x.GetProperty("subject").GetString())));
        });
        // ------------------------------------------------------------------ R4
        check("DIAG repeated maintenance: three corrective orders on one asset or with one title in twelve months",()=>
        {
            using var w=new World(root);
            long boiler=w.Sql("INSERT INTO assets(building_id,name) VALUES(@p0,'Caldaia CT-01')",w.B1);long lift=w.Sql("INSERT INTO assets(building_id,name) VALUES(@p0,'Ascensore A')",w.B1);
            foreach(string d in new[]{"2025-09-01","2026-01-10","2026-05-02"})w.Order(w.B1,"Blocco bruciatore",d,asset:boiler,status:"CLOSED");
            foreach(string d in new[]{"2025-09-01","2026-01-10"})w.Order(w.B1,"Porta bloccata",d,asset:lift,status:"CLOSED");                    // two only
            w.Order(w.B1,"Porta bloccata","2024-12-01",asset:lift,status:"CLOSED");                                                              // older than a year
            foreach(string d in new[]{"2025-08-01","2025-11-10","2026-02-02","2026-04-02","2026-06-01"})w.Order(w.B2,"Perdita rubinetto n. "+d[5..7],d,status:"CLOSED");   // same title once digits are dropped
            foreach(string d in new[]{"2025-09-01","2026-01-10","2026-05-02"})w.Order(w.B2,"Controllo estintori",d,type:"PREVENTIVE",status:"CLOSED"); // planned work is expected to repeat
            foreach(string d in new[]{"2025-09-01","2026-01-10","2026-05-02"})w.Order(w.B2,"Vetro rotto",d,status:"CANCELLED");
            var f=Of(w.Board(),"REPEAT_MAINTENANCE");Explained(f);
            Must(f.Count==2,"two findings expected, got "+f.Count+": "+string.Join(" | ",f.Select(x=>x.GetProperty("subject").GetString())));
            Must(f.Any(x=>About(x,"Caldaia CT-01")&&x.GetProperty("value").GetString()=="3 interventi"&&x.GetProperty("severity").GetString()=="MEDIUM"),"the boiler: three");
            Must(f.Any(x=>About(x,"Perdita rubinetto")&&x.GetProperty("value").GetString()=="5 interventi"&&x.GetProperty("severity").GetString()=="HIGH"),"the tap: five, high");
        });
        // ------------------------------------------------------------------ R5
        check("DIAG deadlines: overdue open orders per building, punctuality below 80%, orders open far longer than usual; drafts are not counted",()=>
        {
            using var w=new World(root);
            w.Order(w.B1,"Citofono guasto","2026-04-01",status:"OPEN",due:"2026-05-01",priority:"HIGH");w.Order(w.B1,"Lampada scala","2026-05-20",status:"ASSIGNED",due:"2026-06-10");
            w.Order(w.B1,"Bozza vecchia","2025-01-01",status:"DRAFT",due:"2025-02-01");w.Order(w.B1,"Non scaduto","2026-06-10",status:"OPEN",due:"2026-07-01");
            for(int i=0;i<6;i++)w.Order(w.B2,"Lavoro "+(char)('A'+i),"2026-03-0"+(i+1),status:"CLOSED",due:"2026-03-15",done:i<2?"2026-03-10":"2026-04-0"+(i+1));      // 2 of 6 on time, 5–30 days
            for(int i=0;i<6;i++)w.Order(w.B1,"Rapido "+(char)('A'+i),"2026-04-0"+(i+1),status:"CLOSED",due:"2026-04-20",done:"2026-04-0"+(i+3));                        // all on time, 2 days
            w.Order(w.B2,"Aperto da mesi","2026-01-05",status:"IN_PROGRESS");                                                                                         // 161 days, no due date
            var b=w.Board();var f=Of(b,"SLA");Explained(f);
            var overdue=f.Single(x=>About(x,"oltre la scadenza"));
            Must(overdue.GetProperty("building_id").GetInt64()==w.B1&&overdue.GetProperty("subject").GetString()=="2 interventi oltre la scadenza"&&overdue.GetProperty("what").GetString()!.Contains("Citofono")&&overdue.GetProperty("what").GetString()!.Contains("45 giorni")&&overdue.GetProperty("severity").GetString()=="HIGH","two overdue in building 1, the oldest 45 days, one of high priority: "+overdue);
            Must(f.Any(x=>About(x,"Puntualità")&&x.GetProperty("building_id").GetInt64()==w.B2&&x.GetProperty("value").GetString()=="33%"),"building 2: 2 of 6 on time");
            Must(!f.Any(x=>About(x,"Puntualità")&&x.GetProperty("building_id").GetInt64()==w.B1),"building 1 is punctual");
            Must(f.Any(x=>About(x,"Aperto da mesi")&&x.GetProperty("value").GetString()=="161 giorni"),"open for 161 days against a median of a few days");
            Must(!f.Any(x=>About(x,"Bozza")||About(x,"Non scaduto")),"drafts and orders not yet due are not reported");
            var normal=b.GetProperty("sla_summary").EnumerateArray().First(s=>s.GetProperty("priority").GetString()=="NORMAL");
            Must(normal.GetProperty("done").GetInt32()==12&&normal.GetProperty("on_time").GetInt32()==8&&Math.Abs(normal.GetProperty("on_time_share").GetDouble()-8/12.0)<1e-9,"summary: 12 done, 8 on time");
            Must(b.GetProperty("sla_summary").EnumerateArray().First(s=>s.GetProperty("priority").GetString()=="URGENT").GetProperty("median_days").ValueKind==JsonValueKind.Null,"no urgent order done: no median is shown");
        });
        // ------------------------------------------------------------------ R6
        check("DIAG spending against use: cost up and use flat is reported; cost and use moving together is not; a half-read year gives no result",()=>
        {
            using var w=new World(root);
            long m1=w.Meter(w.B1,"EL-1","electricity","kWh",w.Pid);w.Monthly(m1,2024,1,Enumerable.Repeat(10000.0,24).ToArray());           // 2024 = 2025 = 120 000 kWh
            w.Invoice(w.B1,"ELE","2024-12-31",2_400_000);w.Invoice(w.B1,"ELE","2025-12-31",3_360_000);                                      // +40%
            long m2=w.Meter(w.B2,"EL-2","electricity","kWh",w.Pid);w.Monthly(m2,2024,1,Enumerable.Repeat(10000.0,12).Concat(Enumerable.Repeat(13000.0,12)).ToArray());   // +30%
            w.Invoice(w.B2,"ELE","2024-12-31",2_400_000);w.Invoice(w.B2,"ELE","2025-12-31",3_240_000);                                      // +35%: together
            long m3=w.Meter(w.B2,"H2O-2","water","m3",w.Pid);w.Monthly(m3,2024,1,Enumerable.Repeat(100.0,12).ToArray());w.Monthly(m3,2025,1,100,100,100,100,100);   // 2025 read for five months only
            w.Invoice(w.B2,"ACQ","2024-12-31",500_000);w.Invoice(w.B2,"ACQ","2025-12-31",1_500_000);
            var b=w.Board();var f=Of(b,"COST_VS_USE");Explained(f);
            Must(f.Count==1&&f[0].GetProperty("building_id").GetInt64()==w.B1,"only building 1, got "+f.Count);
            string what=f[0].GetProperty("what").GetString()!;
            Must(what.Contains("Spesa +40%")&&what.Contains("consumo +0%")&&what.Contains("0.200")&&what.Contains("0.280")&&what.Contains("tariffe"),"+40% cost, flat use, unit cost from 0.200 to 0.280 CHF/kWh: "+what);
            Must(Rule(b,"COST_VS_USE").GetProperty("examined").GetInt32()==2,"two pairs examined; the water meter read for five months is not");
        });
        // ------------------------------------------------------------------ R7
        check("DIAG outside working hours: night and weekend load compared with working hours, in Swiss time",()=>
        {
            using var w=new World(root);
            static bool Work(DateTime t)=>t.DayOfWeek is not(DayOfWeek.Saturday or DayOfWeek.Sunday)&&t.Hour>=7&&t.Hour<19;
            long night=w.Point(w.B1,"P-NOTTE");w.Samples(night,28,t=>Work(t)?20:t.Hour>=23||t.Hour<5?15:8);                                 // night 75% of working hours
            long weekend=w.Point(w.B1,"P-WEEKEND");w.Samples(weekend,28,t=>t.Hour>=7&&t.Hour<19?20:2);                                      // weekends like weekdays
            long office=w.Point(w.B2,"P-UFFICIO");w.Samples(office,28,t=>Work(t)?20:3);                                                     // a well-behaved office: 15%
            long shortData=w.Point(w.B2,"P-CORTO");w.Samples(shortData,6,_=>20);                                                            // six days only
            long temperature=w.Point(w.B2,"T-ARIA","C");w.Samples(temperature,28,_=>21);                                                    // not a load
            long home=w.Building(104,"Casa Quattro 4",w.Pid);long housing=w.Point(home,"P-CASA");w.Samples(housing,28,_=>5);
            w.Sql("CREATE TABLE IF NOT EXISTS fm_registry_snapshot_v045(building_id INTEGER PRIMARY KEY,outcome TEXT NOT NULL,checked_at_utc TEXT NOT NULL,checked_by INTEGER NOT NULL,registry_json TEXT,differences_json TEXT NOT NULL DEFAULT '[]',accepted_json TEXT NOT NULL DEFAULT '{}',last_attempt_utc TEXT,last_error TEXT)");
            w.Sql("INSERT INTO fm_registry_snapshot_v045(building_id,outcome,checked_at_utc,checked_by,accepted_json) VALUES(@p0,'OK','2026-06-01T00:00:00Z',@p1,'{\"category\":\"1020\"}')",home,w.Admin.Id);
            var b=w.Board();var f=Of(b,"OFF_HOURS");Explained(f);
            Must(f.Count==2,"two findings expected, got "+f.Count+": "+string.Join(" | ",f.Select(x=>x.GetProperty("subject").GetString()+" "+x.GetProperty("value").GetString())));
            Must(f.Any(x=>About(x,"P-NOTTE")&&x.GetProperty("value").GetString()=="75%"&&About(x,"notte")),"night at 75% of working hours");
            Must(f.Any(x=>About(x,"P-WEEKEND")&&x.GetProperty("value").GetString()=="100%"&&About(x,"fine settimana")),"weekend equal to weekdays");
            Must(Rule(b,"OFF_HOURS").GetProperty("examined").GetInt32()==3,"three channels examined: not the six-day one, not the thermometer, not the residential building");
        });
        // ------------------------------------------------------------------ R8
        check("DIAG slow drift: a steady rise of a few percent a period is found although no single period stands out",()=>
        {
            using var w=new World(root);
            long drift=w.Meter(w.B1,"H2O-DERIVA","water","m3",w.Pid);w.Monthly(drift,2025,6,300,306,312,318,325,331,338,345,352,359,366,373);        // +2% a month: +24% a year
            long flat=w.Meter(w.B1,"H2O-PIATTO","water","m3",w.Pid);w.Monthly(flat,2025,6,300,310,295,305,300,290,310,300,305,295,300,310);
            long spike=w.Meter(w.B2,"H2O-PICCO","water","m3",w.Pid);w.Monthly(spike,2025,6,300,300,300,300,300,300,300,300,300,300,300,900);          // a jump is not a drift
            long gas=w.Meter(w.B2,"GAS-DERIVA","gas","m3",w.Pid);w.Monthly(gas,2024,6,Enumerable.Repeat(100.0,12).Concat(Enumerable.Repeat(125.0,12)).ToArray());
            long week=w.Point(w.B1,"P-DERIVA");w.Samples(week,84,t=>10*(1+0.03*((t-Clock.AddDays(-84)).TotalDays/7)));                                // +3% a week
            long steady=w.Point(w.B2,"P-STABILE");w.Samples(steady,84,_=>10);
            var b=w.Board();var f=Of(b,"SLOW_DRIFT");Explained(f);
            Must(f.Any(x=>About(x,"H2O-DERIVA")&&x.GetProperty("value").GetString()!.StartsWith("+2",StringComparison.Ordinal)&&About(x,"stessa direzione")),"the rising water meter: about +24% a year: "+string.Join(" | ",f.Select(x=>x.GetProperty("subject").GetString()+" "+x.GetProperty("value").GetString())));
            Must(f.Any(x=>About(x,"GAS-DERIVA")&&x.GetProperty("value").GetString()=="+25%"&&About(x,"clima")),"gas: last twelve months against the twelve before, with the climate caveat");
            Must(f.Any(x=>About(x,"P-DERIVA")&&About(x,"settimane")),"the channel rising 3% a week");
            Must(!f.Any(x=>About(x,"H2O-PIATTO")||About(x,"H2O-PICCO")||About(x,"P-STABILE")),"flat, single spike and steady channel are not drifts");
            Must(Of(b,"METER_JUMP").Any(x=>About(x,"H2O-PICCO"))&&!Of(b,"METER_JUMP").Any(x=>About(x,"H2O-DERIVA")),"the spike belongs to the jump rule; the drift is invisible to it — that is why both rules exist");
        });
        // ------------------------------------------------------------------ R9
        check("DIAG billing: double entry, total against lines, over-allocation, future date, late invoice, same period twice, unverified",()=>
        {
            using var w=new World(root);
            w.Invoice(w.B1,"PUL","2026-05-02",123_450,"Pulizie SA");long twin=w.Invoice(w.B1,"PUL","2026-05-06",123_450,"pulizie sa ");            // same supplier (case, spaces), same amount, 4 days
            w.Invoice(w.B1,"PUL","2026-03-02",77_700,"Pulizie SA");w.Invoice(w.B1,"PUL","2026-04-02",77_700,"Pulizie SA");                         // same amount a month apart: a normal subscription
            long sum=w.Invoice(w.B1,"ADM","2026-05-10",100_000,"Studio A",lineRappen:90_000);
            long over=w.Invoice(w.B1,"ADM","2026-05-11",50_000,"Studio B",allocated:60_000);
            long future=w.Invoice(w.B1,"ADM","2026-07-01",10_000,"Studio C");
            long late=w.Invoice(w.B1,"ADM","2026-05-12",20_000,"Studio D",start:"2024-01-01",end:"2024-12-31");
            w.Invoice(w.B2,"RISC","2026-02-10",300_000,"Calore SA",start:"2026-01-01",end:"2026-01-31");long again=w.Invoice(w.B2,"RISC","2026-03-10",310_000,"Calore SA",start:"2026-01-10",end:"2026-02-09");
            w.Invoice(w.B2,"RISC","2026-04-10",305_000,"Calore SA",start:"2026-03-01",end:"2026-03-31");                                          // the next month: no overlap
            long pending=w.Invoice(w.B2,"ADM","2026-04-01",30_000,"Studio E",status:"PENDING");w.Invoice(w.B2,"ADM","2026-06-10",30_000,"Studio F",status:"PENDING");   // five days: still fine
            w.Invoice(w.B3,"PUL","2026-05-02",999_900,"Altrui SA",portfolio:w.Other);w.Invoice(w.B3,"PUL","2026-05-03",999_900,"Altrui SA",portfolio:w.Other);
            var f=Of(w.Board(),"BILLING");Explained(f);
            bool Has(long doc,string text)=>f.Any(x=>x.GetProperty("object_id").GetInt64()==doc&&About(x,text));
            Must(Has(twin,"doppia registrazione")&&Has(twin,"4 giorni"),"double entry four days apart");
            Must(Has(sum,"somma delle righe")&&Has(sum,"CHF 100.00"),"total CHF 1'000 against lines CHF 900");
            Must(Has(over,"più dell'importo"),"allocated more than the line");
            Must(Has(future,"futuro"),"dated in the future");
            Must(Has(late,"giorni dopo"),"invoiced 497 days after the period");
            Must(Has(again,"sovrapposto")&&Has(again,"22 giorni"),"the same January billed twice: 22 days in common");
            Must(Has(pending,"non ancora verificata")&&Has(pending,"75 giorni"),"unverified for 75 days");
            Must(f.Count==7,"exactly these seven, got "+f.Count+": "+string.Join(" | ",f.Select(x=>x.GetProperty("subject").GetString()+" → "+x.GetProperty("what").GetString()![..40])));
        });
        // ------------------------------------------------------------------ scope and roles
        check("DIAG scope: one building, another portfolio, read-only users and private channels",()=>
        {
            using var w=new World(root);
            long m1=w.Meter(w.B1,"EL-B1","electricity","kWh",w.Pid);w.Monthly(m1,2025,11,3000,3100,3100,2800,3100,3000,6200);
            long m2=w.Meter(w.B2,"EL-B2","electricity","kWh",w.Pid);w.Monthly(m2,2025,11,3000,3100,3100,2800,3100,3000,6200);
            long secret=w.Point(w.B1,"P-RISERVATO",privacy:"RESTRICTED");long open=w.Point(w.B1,"P-EDIFICIO");
            var all=w.Board();Must(Of(all,"METER_JUMP").Count==2&&Of(all,"READING_MISSING").Count(x=>About(x,"P-"))==2,"manager: both buildings, both channels");
            var one=w.Board(building:w.B2);Must(one.GetProperty("findings").EnumerateArray().All(x=>x.GetProperty("building_id").GetInt64()==w.B2)&&Of(one,"METER_JUMP").Count==1,"filter by building");
            var reader=w.Board(w.Analyst);Must(Of(reader,"METER_JUMP").Count==2,"the read-only user sees the findings");
            Must(!reader.ToString().Contains("P-RISERVATO",StringComparison.Ordinal)&&reader.ToString().Contains("P-EDIFICIO",StringComparison.Ordinal),"but not the restricted channel");
            var svc=new DiagnosticsService(w.Db,()=>Clock);
            Throws<UnauthorizedAccessException>(()=>svc.Board(w.Outsider,w.Pid,null));
            Throws<UnauthorizedAccessException>(()=>svc.Board(w.Manager,w.Pid,w.B3));
            Throws<UnauthorizedAccessException>(()=>svc.Board(w.Manager,w.Other,null));
            string before=Fingerprint(w.Db);svc.Board(w.Admin,w.Pid,null);Must(before==Fingerprint(w.Db),"the diagnostics write nothing");
        });
        check("DIAG volume: at most 40 findings per rule are listed, the total is still declared",()=>
        {
            using var w=new World(root);
            for(int i=0;i<60;i++)w.Invoice(w.B1,"ADM","2026-07-"+(i%28+1).ToString("00"),1000+i,"Futuro "+i);
            var b=w.Board();
            Must(Of(b,"BILLING").Count==40&&Rule(b,"BILLING").GetProperty("findings").GetInt32()==60&&b.GetProperty("summary").GetProperty("findings").GetInt32()==60,"40 shown, 60 declared");
        });

        // ------------------------------------------------------------------ register comparison
        var stored=new Dictionary<string,object?>{["id"]=1L,["egid"]=11158706L,["name"]="Via Municipio 13 · Edificio Comunale",["municipality"]="Mendrisio",["canton"]="TI",
            ["construction_year"]=1930L,["footprint_m2"]=1282.0,["lv95_e"]=2720183.18,["lv95_n"]=1081187.06};
        RegistryFacts Facts()=>new(11158706,"Via Municipio 13 · Edificio Comunale","6850","Mendrisio","Mendrisio","TI",1060,1220,1004,1930,1282,2,null,2720183.18,1081187.06,8.98634,45.87164,"BUILDING","2026-11-19");
        var none=new Dictionary<string,string?>();
        check("REA compare: identical data gives no difference; values never recorded are proposed as new, not as errors",()=>
        {
            var d=RegistryCompareService.Compare(stored,none,Facts());
            Must(d.All(x=>x.Kind=="NEW")&&d.Select(x=>x.Field).OrderBy(x=>x).SequenceEqual(new[]{"building_class","category","floors","postcode","status"}),"only the five kept fields, as new: "+string.Join(",",d.Select(x=>x.Field+":"+x.Kind)));
            var kept=new Dictionary<string,string?>{["postcode"]="6850 Mendrisio",["status"]="1004",["category"]="1060",["building_class"]="1220",["floors"]="2"};
            Must(RegistryCompareService.Compare(stored,kept,Facts()).Count==0,"once recorded, nothing is left");
            Must(RegistryCompareService.Compare(stored,kept,Facts() with{East=2720183.90,North=1081187.06,FootprintM2=1282.4,Municipality="MENDRISIO ",Canton="ti"}).Count==0,"0.72 m, 0.4 m², capitals and spaces are not differences");
        });
        check("REA compare: each kind of change is found, with the right default and severity",()=>
        {
            var kept=new Dictionary<string,string?>{["postcode"]="6850 Mendrisio",["status"]="1004",["category"]="1060",["building_class"]="1220",["floors"]="2"};
            var d=RegistryCompareService.Compare(stored,kept,Facts() with{Address="Via Municipio 15 · Edificio Comunale",Municipality="Coldrerio",ConstructionYear=1935,FootprintM2=1310,
                Category=1040,BuildingClass=1122,Status=1007,Dwellings=6,East=2720283.18,North=1081187.06,Lon=8.98763,Lat=45.87164}).ToDictionary(x=>x.Field);
            Must(d.Count==9,"nine differences, got "+string.Join(",",d.Keys));
            Must(d["address"].Applicable&&!d["address"].Selected&&d["address"].Note!.Contains("scelto da voi"),"the name is proposed but not selected: it may be the user's own");
            Must(d["municipality"].Selected&&d["municipality"].Registry=="Coldrerio"&&d["construction_year"].Registry=="1935"&&d["footprint_m2"].Registry=="1310 m²","plain fields selected by default");
            Must(d["status"].Severity=="HIGH"&&d["status"].Note!.Contains("demolito"),"demolished: high");
            Must(d["category"].Severity=="MEDIUM"&&d["category"].Stored=="1060"&&d["category"].Registry=="1040","a changed destination: medium");
            Must(d["dwellings"].Kind=="NEW","dwellings were not recorded before");
            Must(d["coordinates"].Severity=="MEDIUM"&&d["coordinates"].Note!.Contains("100 m"),"moved by 100 m: "+d["coordinates"].Note);
        });
        check("REA compare: what the register does not give is never proposed, and never erases a stored value",()=>
        {
            var kept=new Dictionary<string,string?>{["postcode"]="6850 Mendrisio",["status"]="1004",["category"]="1060",["building_class"]="1220",["floors"]="2"};
            var d=RegistryCompareService.Compare(stored,kept,new RegistryFacts(11158706,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null));
            Must(d.Count>0&&d.All(x=>x.Kind=="MISSING_IN_REGISTRY"&&!x.Applicable&&!x.Selected&&x.Registry is null),"only notes, nothing applicable: "+string.Join(",",d.Select(x=>x.Field+":"+x.Kind)));
            var outside=RegistryCompareService.Compare(stored,kept,Facts() with{East=600000,North=200000}).Single();
            Must(outside.Field=="coordinates"&&!outside.Applicable,"a point outside Switzerland is not a proposal");
            var entrance=RegistryCompareService.Compare(stored,kept,Facts() with{East=2720176.14,North=1081184.56,CoordinateSource="ENTRANCE"}).Single();
            Must(entrance.Applicable&&!entrance.Selected&&entrance.Note!.Contains("ingresso"),"an entrance point is shown as such and not selected by default");
            var old=RegistryCompareService.Compare(stored,kept,Facts() with{ConstructionYear=1650}).Single();
            Must(!old.Applicable&&old.Note!.Contains("1700"),"a year the building table cannot hold is shown but cannot be applied");
        });
        check("REA service: check, apply, keep, history — and every refusal",()=>
        {
            using var w=new World(root);var svc=new RegistryCompareService(w.Db);
            RegistryFacts F(long egid)=>new(egid,"Via Uno 1 A","6850","Mendrisio","Mendrisio","TI",1020,1122,1004,1985,400,3,6,2720000,1081000,8.98,45.87,"BUILDING","2026-06-10");
            Must(Tree(svc.Overview(w.Manager,w.Pid)).GetProperty("summary").GetProperty("never").GetInt32()==2,"before the first check nothing exists, and reading creates nothing");
            Throws<UnauthorizedAccessException>(()=>svc.Due(w.Analyst,w.Pid,null));Throws<UnauthorizedAccessException>(()=>svc.Due(w.Outsider,w.Pid,null));
            Throws<UnauthorizedAccessException>(()=>svc.Due(w.Manager,w.Pid,w.B3));Throws<UnauthorizedAccessException>(()=>svc.Overview(w.Outsider,w.Pid));
            var due=svc.Due(w.Manager,w.Pid,null);Must(due.Count==2&&due.All(d=>d.Egid is 101 or 102),"both buildings are due");
            Throws<InvalidOperationException>(()=>svc.Record(w.Manager,w.Pid,w.B1,F(999),true));                                   // an answer about another EGID is discarded
            svc.Record(w.Manager,w.Pid,w.B1,F(101),true);svc.Record(w.Manager,w.Pid,w.B2,null,false);
            Throws<UnauthorizedAccessException>(()=>svc.Record(w.Manager,w.Pid,w.B3,F(103),true));
            var o=Tree(svc.Overview(w.Analyst,w.Pid));var items=o.GetProperty("items").EnumerateArray().ToDictionary(i=>i.GetProperty("building_id").GetInt64());
            Must(items[w.B1].GetProperty("state").GetString()=="DIFFERENCES"&&items[w.B1].GetProperty("open").GetInt32()==2,"two differences: year 1980→1985 and address; the six register-only values are taken as reference, not reported: "+items[w.B1].GetProperty("differences"));
            Must(items[w.B1].GetProperty("known").GetArrayLength()==6&&items[w.B1].GetProperty("known").EnumerateArray().Any(k=>k.GetProperty("field").GetString()=="status"&&k.GetProperty("value").GetString()=="1004"),"the reference values are shown");
            Must(items[w.B2].GetProperty("state").GetString()=="NOT_FOUND"&&items[w.B2].GetProperty("severity").GetString()=="HIGH","an EGID the register no longer knows is the most serious case");
            Must(!o.GetProperty("can_check").GetBoolean()&&!o.GetProperty("can_apply").GetBoolean(),"the read-only user can do neither");
            string at=items[w.B1].GetProperty("checked_at_utc").GetString()!;
            using(var c=w.Db.Read())Must(SqliteStore.Count(c,null,"SELECT construction_year FROM buildings WHERE id=@p0",w.B1)==1980&&(string)SqliteStore.Scalar(c,null,"SELECT name FROM buildings WHERE id=@p0",w.B1)! =="Via Uno 1","checking changed no building data");
            string before=Fingerprint(w.Db);
            Throws<UnauthorizedAccessException>(()=>svc.Apply(w.Manager,new RegistryApply(w.Pid,w.B1,new[]{"construction_year"},null,at)));
            Throws<UnauthorizedAccessException>(()=>svc.Apply(w.Analyst,new RegistryApply(w.Pid,w.B1,new[]{"construction_year"},null,at)));
            Throws<ArgumentException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,Array.Empty<string>(),null,at)));
            Throws<ArgumentException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"password_hash"},null,at)));
            Throws<ArgumentException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"address"},new[]{"address"},at)));
            Throws<InvalidOperationException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"construction_year"},null,"2020-01-01T00:00:00Z")));     // not the comparison that was shown
            Throws<InvalidOperationException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"municipality"},null,at)));                             // no difference there
            Throws<InvalidOperationException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B2,new[]{"construction_year"},null,Tree(svc.Overview(w.Admin,w.Pid)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("building_id").GetInt64()==w.B2).GetProperty("checked_at_utc").GetString()!)));   // not found: nothing to apply
            Throws<UnauthorizedAccessException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Other,w.B1,new[]{"construction_year"},null,at)));                    // the building is not in that portfolio
            Must(before==Fingerprint(w.Db),"no refused request changed anything");
            var r=Tree(svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"construction_year"},new[]{"address"},at)));
            Must(r.GetProperty("remaining").GetInt32()==0,"one applied, one kept, nothing left: "+r);
            using(var c=w.Db.Read())
            {
                Must(SqliteStore.Count(c,null,"SELECT construction_year FROM buildings WHERE id=@p0",w.B1)==1985,"the year is updated");
                Must((string)SqliteStore.Scalar(c,null,"SELECT name FROM buildings WHERE id=@p0",w.B1)! =="Via Uno 1"&&SqliteStore.Count(c,null,"SELECT construction_year FROM buildings WHERE id=@p0",w.B2)==1980,"the kept name and the other building are untouched");
                Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_registry_changes_v045 WHERE building_id=@p0",w.B1)==8,"log: six reference values, one applied, one kept");
            }
            var h=Tree(svc.History(w.Analyst,w.Pid,w.B1)).GetProperty("items").EnumerateArray().ToList();
            Must(h.Count==8&&h.Any(x=>x.GetProperty("field").GetString()=="construction_year"&&x.GetProperty("old_value").GetString()=="1980"&&x.GetProperty("new_value").GetString()=="1985"&&x.GetProperty("applied_by").GetString()=="capo"),"history: who, what, from, to");
            Throws<UnauthorizedAccessException>(()=>svc.History(w.Outsider,w.Pid,w.B1));
            // the register repeats itself: the kept value is not proposed again; the register changes: it is
            svc.Record(w.Manager,w.Pid,w.B1,F(101),true);
            var again=Tree(svc.Overview(w.Admin,w.Pid)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("building_id").GetInt64()==w.B1);
            Must(again.GetProperty("state").GetString()=="OK"&&again.GetProperty("open").GetInt32()==0&&again.GetProperty("differences").EnumerateArray().Any(d=>d.GetProperty("field").GetString()=="address"&&d.GetProperty("kind").GetString()=="KEPT"),"in order: the address stays 'kept'");
            svc.Record(w.Manager,w.Pid,w.B1,F(101) with{Address="Via Uno 1 bis",Floors=4,Status=1007},true);
            var changed=Tree(svc.Overview(w.Admin,w.Pid)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("building_id").GetInt64()==w.B1);
            Must(changed.GetProperty("differences").EnumerateArray().Any(d=>d.GetProperty("field").GetString()=="address"&&d.GetProperty("applicable").GetBoolean()&&d.GetProperty("registry").GetString()=="Via Uno 1 bis"),"a new register value is proposed again");
            Must(changed.GetProperty("differences").EnumerateArray().Any(d=>d.GetProperty("field").GetString()=="floors"&&d.GetProperty("stored").GetString()=="3"&&d.GetProperty("registry").GetString()=="4"),"floors: 3 at the first reading, 4 now");
            Must(changed.GetProperty("severity").GetString()=="HIGH"&&changed.GetProperty("differences").EnumerateArray().Any(d=>d.GetProperty("field").GetString()=="status"&&d.GetProperty("stored").GetString()=="1004"&&d.GetProperty("registry").GetString()=="1007"),"existing → demolished is caught against the reference");
            // register not reachable: the last good comparison stays, the failure is noted
            svc.RecordFailure(w.Manager,w.Pid,w.B1,"Registro federale non raggiungibile");
            var failed=Tree(svc.Overview(w.Admin,w.Pid)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("building_id").GetInt64()==w.B1);
            Must(failed.GetProperty("last_error").GetString()=="Registro federale non raggiungibile"&&failed.GetProperty("state").GetString()=="DIFFERENCES"&&failed.GetProperty("differences").GetArrayLength()>0,"failure noted, last comparison kept");
            long fresh=w.Building(105,"Via Cinque 5",w.Pid);svc.RecordFailure(w.Manager,w.Pid,fresh,"Registro federale non raggiungibile");
            var never=Tree(svc.Overview(w.Admin,w.Pid)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("building_id").GetInt64()==fresh);
            Must(never.GetProperty("state").GetString()=="NEVER"&&never.GetProperty("checked_at_utc").ValueKind==JsonValueKind.Null&&never.GetProperty("last_error").ValueKind==JsonValueKind.String&&never.GetProperty("differences").GetArrayLength()==0,"never verified stays never verified: an unreachable register is not 'in order'");
            // a reading older than a day cannot be applied
            w.Sql("UPDATE fm_registry_snapshot_v045 SET checked_at_utc='2026-01-01T00:00:00Z' WHERE building_id=@p0",w.B1);
            var ex=Throws<InvalidOperationException>(()=>svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"floors"},null,"2026-01-01T00:00:00Z")));Must(ex.Message.Contains("24 ore"),"stale reading: "+ex.Message);
        });
    }
    /// <summary>v0.4.6 — one-click verification, rejection and withdrawal of an invoice, and the suggestions for the invoice window.</summary>
    public static void RunInvoices(Action<string,Action> check,string root)
    {
        static InvoiceCreate Invoice(long pid,long building,string supplier,string number,string chf="1250.50",string service="PUL")
            =>new(pid,"INVOICE",supplier,number,"2026-05-20",chf,"prova",new(){new(1,"OPEX",service,chf,"2026-01-01","2026-12-31",new(){new(building,2026,chf,"DIRECT_DOCUMENTED","prova")})});
        int n=0;string Key()=>"contract-check-invoice-"+(++n).ToString("000000");string Hash()=>new string((char)('a'+n%20),64);
        check("INVOICE reject: a colleague rejects with a reason, the author withdraws; nothing is deleted and the number is free again",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            long first=Tree(fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Pulizie SA","F-1"),Key(),Hash())).GetProperty("id").GetInt64();
            // refusals first: none of them may change anything
            string before=Fingerprint(w.Db);
            Throws<UnauthorizedAccessException>(()=>fin.RejectInvoice(w.Analyst,first,new InvoiceReject(w.Pid,"motivo"),Key(),Hash()));
            Throws<UnauthorizedAccessException>(()=>fin.RejectInvoice(w.Outsider,first,new InvoiceReject(w.Pid,"motivo"),Key(),Hash()));
            Throws<UnauthorizedAccessException>(()=>fin.RejectInvoice(w.Outsider,first,new InvoiceReject(w.Other,"motivo"),Key(),Hash()));
            Throws<UnauthorizedAccessException>(()=>fin.RejectInvoice(w.Admin,999999,new InvoiceReject(w.Pid,"motivo"),Key(),Hash()));
            Throws<ArgumentException>(()=>fin.RejectInvoice(w.Admin,first,new InvoiceReject(w.Pid,"   "),Key(),Hash()));
            Throws<ArgumentException>(()=>fin.RejectInvoice(w.Admin,first,new InvoiceReject(w.Pid,new string('x',301)),Key(),Hash()));
            Throws<UnauthorizedAccessException>(()=>fin.VerifyInvoice(w.Manager,first,new InvoiceVerify(w.Pid,"da sola"),Key(),Hash()));   // four eyes still hold
            Must(before==Fingerprint(w.Db),"a refused request changed something");
            string key=Key(),hash=Hash();
            var r=Tree(fin.RejectInvoice(w.Admin,first,new InvoiceReject(w.Pid,"Importo errato"),key,hash));
            Must(r.GetProperty("status").GetString()=="REJECTED"&&!r.GetProperty("withdrawn").GetBoolean()&&r.GetProperty("document_ref").GetString()=="F-1","rejected by a colleague: "+r);
            Must(Tree(fin.RejectInvoice(w.Admin,first,new InvoiceReject(w.Pid,"Importo errato"),key,hash)).ToString()==r.ToString(),"the same request repeated gives the same answer and does nothing twice");
            using(var c=w.Db.Read())
            {
                var d=SqliteStore.Row(c,null,"SELECT * FROM fm_documents WHERE id=@p0",first)!;
                Must((string)d["verification_status"]! =="REJECTED"&&(string)d["document_ref"]! =="F-1 (respinta n. "+first+")"&&Convert.ToInt64(d["gross_rappen"])==125050,"the document stays, marked and with its amount");
                Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=@p0 AND a.approval_status='REJECTED'",first)==1,"its amount does not count");
                Must((string)SqliteStore.Scalar(c,null,"SELECT review_evidence FROM fm_document_reviews WHERE document_id=@p0",first)! =="RESPINTA: Importo errato","the reason is kept with the document");
                Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_journal WHERE action='ATTEST_REJECTED' AND entity_id=@p0 AND detail LIKE '%F-1%Importo errato%'",first)==1,"and in the journal, with the original number");
                Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_document_reviews")==1,"one review row, not two");
            }
            Throws<InvalidOperationException>(()=>fin.VerifyInvoice(w.Admin,first,new InvoiceVerify(w.Pid,"troppo tardi"),Key(),Hash()));
            Throws<InvalidOperationException>(()=>fin.RejectInvoice(w.Admin,first,new InvoiceReject(w.Pid,"di nuovo"),Key(),Hash()));
            // the corrected invoice takes the same number; its author may withdraw it; a verified one can no longer be rejected
            long second=Tree(fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Pulizie SA","F-1","890.00"),Key(),Hash())).GetProperty("id").GetInt64();
            Must(second!=first,"same number accepted after the rejection");
            var own=Tree(fin.RejectInvoice(w.Manager,second,new InvoiceReject(w.Pid,"Edificio sbagliato"),Key(),Hash()));
            Must(own.GetProperty("withdrawn").GetBoolean(),"the author withdraws");
            using(var c=w.Db.Read())Must((string)SqliteStore.Scalar(c,null,"SELECT review_evidence FROM fm_document_reviews WHERE document_id=@p0",second)! =="RITIRATA: Edificio sbagliato"&&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_journal WHERE action='ATTEST_WITHDRAWN'")==1,"recorded as withdrawn, not as rejected");
            long third=Tree(fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Pulizie SA","F-1","890.00"),Key(),Hash())).GetProperty("id").GetInt64();
            fin.VerifyInvoice(w.Admin,third,new InvoiceVerify(w.Pid,"verifica"),Key(),Hash());
            Throws<InvalidOperationException>(()=>fin.RejectInvoice(w.Admin,third,new InvoiceReject(w.Pid,"ripensamento"),Key(),Hash()));
            using(var c=w.Db.Read())Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_documents")==3&&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_documents WHERE verification_status='VERIFIED'")==1,"three documents in the end: two set aside, one verified");
            // the Costs page shows who may verify
            var ops=new OperationsService(w.Db);long fourth=Tree(fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B2,"Custodi SA","C-9","300.00","CUS"),Key(),Hash())).GetProperty("id").GetInt64();
            JsonElement Row(Actor a)=>Tree(ops.CostBoard(a,w.Pid,2026)).GetProperty("invoices").EnumerateArray().First(i=>i.GetProperty("document_id").GetInt64()==fourth);
            Must(Row(w.Manager).GetProperty("created_by_you").GetBoolean()&&!Row(w.Admin).GetProperty("created_by_you").GetBoolean()&&Row(w.Admin).GetProperty("state").GetString()=="PENDING","'entered by you' is true for the author only");
        });
        check("INVOICE window: suppliers and contracts are proposed only from this portfolio and this building",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Pulizie SA","F-1"),Key(),Hash());fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B2,"pulizie sa","F-2"),Key(),Hash());
            long gone=Tree(fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Fornitore Sbagliato","F-3"),Key(),Hash())).GetProperty("id").GetInt64();fin.RejectInvoice(w.Admin,gone,new InvoiceReject(w.Pid,"errore"),Key(),Hash());
            fin.CreateInvoice(w.Outsider,Invoice(w.Other,w.B3,"Fornitore Altrui SA","X-1"),Key(),Hash());
            long Contract(long building,string service,string provider,string reference,string from,string? to,long portfolio)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,'doc')",building,service,provider,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,portfolio,w.Admin.Id);return k;
            }
            Contract(w.B1,"RISC","Calore SA","C-1","2020-01-01",null,w.Pid);Contract(w.B1,"ASC","Ascensori Vecchi SA","C-0","2018-01-01","2020-12-31",w.Pid);
            Contract(w.B2,"RISC","Altro Calore SA","C-2","2020-01-01",null,w.Pid);Contract(w.B3,"RISC","Calore Altrui SA","C-9","2020-01-01",null,w.Other);
            var all=Tree(fin.InvoiceContext(w.Analyst,w.Pid,null));
            Must(all.GetProperty("suppliers").GetArrayLength()==1&&all.GetProperty("suppliers")[0].GetProperty("name").GetString()!.Equals("Pulizie SA",StringComparison.OrdinalIgnoreCase)&&all.GetProperty("contracts").GetArrayLength()==0,"one supplier (same name once, rejected and foreign ones left out); no contracts without a building: "+all);
            var sup=all.GetProperty("suppliers")[0];
            Must(sup.GetProperty("last_building_id").GetInt64()==w.B2&&sup.GetProperty("last_service_code").GetString()=="PUL"&&sup.GetProperty("last_cost_type").GetString()=="OPEX"&&sup.GetProperty("last_date").GetString()=="2026-05-20","the newest invoice of the supplier (F-2, building 2) is the proposal: "+sup);
            Must(all.GetProperty("recent_buildings").GetArrayLength()==0,"the read-only user entered nothing: no recent buildings");
            var mine=Tree(fin.InvoiceContext(w.Manager,w.Pid,null)).GetProperty("recent_buildings").EnumerateArray().Select(x=>x.GetInt64()).ToList();
            Must(mine.SequenceEqual(new[]{w.B2,w.B1}),"recent buildings of the person who entered them, newest first, the rejected invoice's building counted once: "+string.Join(",",mine));
            // an invoice split over two buildings proposes no building the next time
            fin.CreateInvoice(w.Manager,new InvoiceCreate(w.Pid,"INVOICE","Giardini SA","G-1","2026-06-01","100.00","prova",new(){new(1,"OPEX","EXT","100.00","2026-01-01","2026-12-31",
                new(){new(w.B1,2026,"60.00","MANUAL_SPLIT","prova"),new(w.B2,2026,"40.00","MANUAL_SPLIT","prova")})}),Key(),Hash());
            var garden=Tree(fin.InvoiceContext(w.Manager,w.Pid,null)).GetProperty("suppliers").EnumerateArray().First(x=>x.GetProperty("name").GetString()=="Giardini SA");
            Must(garden.GetProperty("last_building_id").ValueKind==JsonValueKind.Null&&garden.GetProperty("last_service_code").GetString()=="EXT","split invoice: service proposed, building not");
            var one=Tree(fin.InvoiceContext(w.Manager,w.Pid,w.B1)).GetProperty("contracts").EnumerateArray().ToList();
            Must(one.Count==1&&one[0].GetProperty("provider").GetString()=="Calore SA"&&one[0].GetProperty("service_code").GetString()=="RISC","only the contract in force for this building: "+one.Count);
            Must(!Tree(fin.InvoiceContext(w.Manager,w.Pid,w.B1)).ToString().Contains("Altrui",StringComparison.Ordinal),"nothing from the other portfolio");
            Throws<UnauthorizedAccessException>(()=>fin.InvoiceContext(w.Outsider,w.Pid,null));
            Throws<UnauthorizedAccessException>(()=>fin.InvoiceContext(w.Manager,w.Pid,w.B3));
            Throws<UnauthorizedAccessException>(()=>fin.InvoiceContext(w.Manager,w.Other,null));
        });
        check("INVOICE duplicates: the warning finds the same number and the same amount nearby, only inside the user's portfolio",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Pulizie Ceresio SA","F-2026/101","1250.50"),Key(),Hash());
            long gone=Tree(fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Pulizie Ceresio SA","F-OLD","777.00"),Key(),Hash())).GetProperty("id").GetInt64();fin.RejectInvoice(w.Admin,gone,new InvoiceReject(w.Pid,"errore"),Key(),Hash());
            fin.CreateInvoice(w.Outsider,Invoice(w.Other,w.B3,"Fornitore Altrui SA","X-1","500.00"),Key(),Hash());
            JsonElement D(Actor a,long pid,string? s,string? r,string? amount=null,string? date=null)=>Tree(fin.InvoiceDuplicates(a,pid,s,r,amount,date));
            var hit=D(w.Analyst,w.Pid,"  pulizie CERESIO sa ","f-2026/101");
            Must(hit.GetProperty("exact").GetProperty("document_ref").GetString()=="F-2026/101"&&hit.GetProperty("exact").GetProperty("gross_chf").GetString()=="1250.50"&&hit.GetProperty("exact").GetProperty("status").GetString()=="PENDING"&&hit.GetProperty("exact").GetProperty("building").GetString()=="Via Uno 1","same number, whatever the capitals and spaces: "+hit);
            Must(D(w.Manager,w.Pid,"Pulizie Ceresio SA","F-2026/102").GetProperty("exact").ValueKind==JsonValueKind.Null,"another number is not a duplicate");
            Must(D(w.Manager,w.Pid,"Altre Pulizie SA","F-2026/101").GetProperty("exact").ValueKind==JsonValueKind.Null,"the same number of another supplier is not a duplicate");
            Must(D(w.Manager,w.Pid,"Pulizie Ceresio SA","NUOVA","1250.50","2026-05-27").GetProperty("similar").GetArrayLength()==1,"same supplier and amount a week later: possible duplicate");
            Must(D(w.Manager,w.Pid,"Pulizie Ceresio SA","NUOVA","1250.50","2026-06-20").GetProperty("similar").GetArrayLength()==0,"a month later: a normal recurring invoice");
            Must(D(w.Manager,w.Pid,"Pulizie Ceresio SA","NUOVA","1250.51","2026-05-27").GetProperty("similar").GetArrayLength()==0,"one cent of difference: not the same amount");
            Must(D(w.Manager,w.Pid,"Pulizie Ceresio SA","NUOVA","abc","2026-05-27").GetProperty("similar").GetArrayLength()==0&&D(w.Manager,w.Pid,"Pulizie Ceresio SA","NUOVA","1250.50","domani").GetProperty("similar").GetArrayLength()==0,"an amount or a date that cannot be read gives no warning and no error");
            Must(D(w.Manager,w.Pid,"Pulizie Ceresio SA","F-OLD","777.00","2026-05-20").ToString()=="{\"exact\":null,\"similar\":[]}","a rejected invoice is not a duplicate: its number is free");
            Must(D(w.Manager,w.Pid,"Fornitore Altrui SA","X-1","500.00","2026-05-20").ToString()=="{\"exact\":null,\"similar\":[]}","an invoice of another portfolio is never revealed");
            Must(D(w.Manager,w.Pid,"","F-2026/101").GetProperty("exact").ValueKind==JsonValueKind.Null&&D(w.Manager,w.Pid,null,null).GetProperty("exact").ValueKind==JsonValueKind.Null&&D(w.Manager,w.Pid,new string('x',500),"1").GetProperty("exact").ValueKind==JsonValueKind.Null,"empty or oversized input: no warning");
            Throws<UnauthorizedAccessException>(()=>fin.InvoiceDuplicates(w.Outsider,w.Pid,"Pulizie Ceresio SA","F-2026/101",null,null));
            Throws<UnauthorizedAccessException>(()=>fin.InvoiceDuplicates(w.Manager,w.Other,"Fornitore Altrui SA","X-1",null,null));
            string before=Fingerprint(w.Db);D(w.Manager,w.Pid,"Pulizie Ceresio SA","F-2026/101","1250.50","2026-05-20");fin.InvoiceContext(w.Manager,w.Pid,w.B1);Must(before==Fingerprint(w.Db),"asking writes nothing");
        });
    }
    /// <summary>v0.4.8 — the last day to give notice. Reference date for every case: 15.06.2026.</summary>
    public static void RunContracts(Action<string,Action> check,string root)
    {
        var today=new DateOnly(2026,6,15);
        static DateOnly Day(string s)=>DateOnly.ParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        ContractDeadline C(string from,string? to,string? renewal,int? months=null,int? days=null,int? every=null,string? rule=null,string? on=null)
            =>ContractDeadline.Compute(Day(from),to is null?null:Day(to),renewal,months,days,every,rule,on is null?today:Day(on));
        void Is(ContractDeadline d,string state,string? ends,string? by,string? send,string what)
            =>Must(d.State==state&&d.EndsOn==(ends is null?null:Day(ends))&&d.NoticeBy==(by is null?null:Day(by))&&d.SendBy==(send is null?null:Day(send)),
                $"{what}: got {d.State} ends {d.EndsOn:yyyy-MM-dd} by {d.NoticeBy:yyyy-MM-dd} send {d.SendBy:yyyy-MM-dd} — {d.Sentence}");
        check("CONTRACT notice date: tacit renewal, term by term",()=>
        {
            // 1.1.2025–31.12.2025, renews every 12 months, 3 months' notice: 2026 is running; next end 31.12.2026, notice by 30.09.2026
            Is(C("2025-01-01","2025-12-31","AUTOMATIC",3,null,12),"TERMINABLE","2026-12-31","2026-09-30","2026-09-23","annual contract in its second year");
            // the same contract seen on 1.10.2026: the notice date has passed, it runs until the end of 2027
            Is(C("2025-01-01","2025-12-31","AUTOMATIC",3,null,12,null,"2026-10-01"),"TERMINABLE","2027-12-31","2027-09-30","2027-09-23","one day too late: a whole year more");
            Is(C("2025-01-01","2025-12-31","AUTOMATIC",3,null,12,null,"2026-09-30"),"TERMINABLE","2026-12-31","2026-09-30","2026-09-23","on the last day it is still possible");
            // first term still running
            Is(C("2026-01-01","2026-12-31","AUTOMATIC",6,null,12),"TERMINABLE","2026-12-31","2026-06-30","2026-06-23","first term, six months' notice");
            // no end date but start and renewal length: the term is derived from the start
            Is(C("2024-03-01",null,"AUTOMATIC",1,null,12),"TERMINABLE","2027-02-28","2027-01-31","2027-01-24","no end date: anniversaries of the start (28.02.2026 has passed)");
            Is(C("2024-03-01",null,"AUTOMATIC",1,null,12,null,"2026-01-15"),"TERMINABLE","2026-02-28","2026-01-31","2026-01-24","same contract in January");
            // notice in days (the field that existed before)
            Is(C("2025-01-01","2025-12-31","AUTOMATIC",null,90,12),"TERMINABLE","2026-12-31","2026-10-02","2026-09-25","90 days before 31.12 is 2.10");
            Is(C("2025-01-01","2025-12-31","AUTOMATIC",null,0,6),"TERMINABLE","2026-06-30","2026-06-30","2026-06-23","no notice period: until the last day");
            // months end correctly: a term ending 29.02 and one ending on the 30th
            Is(C("2023-03-01","2024-02-29","AUTOMATIC",2,null,12),"TERMINABLE","2027-02-28","2026-12-31","2026-12-24","leap day: the next ends are 28.02");
            Is(C("2025-12-01","2026-05-31","AUTOMATIC",1,null,3),"TERMINABLE","2026-08-31","2026-07-31","2026-07-24","quarterly renewal after a six-month term");
            Must(C("2025-01-01","2025-12-31","AUTOMATIC",3,null,12).Sentence.Contains("Senza disdetta continua dal 01.01.2027",StringComparison.Ordinal)&&C("2025-01-01","2025-12-31","AUTOMATIC",3,null,12).DaysLeft==107,"sentence and days left");
            var late=C("2026-01-01","2026-12-31","AUTOMATIC",6,null,12,null,"2026-06-26");
            Must(late.State=="TERMINABLE"&&late.NoticeBy==Day("2026-06-30")&&late.Sentence.Contains("margine per la posta sono già passati",StringComparison.Ordinal),"inside the mail margin it says so: "+late.Sentence);
        });
        check("CONTRACT notice date: notice effective at the end of a month, a quarter or a year",()=>
        {
            Is(C("2020-01-01",null,"AUTOMATIC",3,null,null,"YEAR_END"),"TERMINABLE","2026-12-31","2026-09-30","2026-09-23","end of year, three months");
            Is(C("2020-01-01",null,"AUTOMATIC",6,null,null,"YEAR_END","2026-07-01"),"TERMINABLE","2027-12-31","2027-06-30","2027-06-23","end of year, six months, asked on 1 July: next year");
            Is(C("2020-01-01",null,"AUTOMATIC",1,null,null,"QUARTER_END"),"TERMINABLE","2026-09-30","2026-08-31","2026-08-24","end of quarter: 30.06 is too close, 30.09 is next");
            Is(C("2020-01-01",null,"AUTOMATIC",1,null,null,"MONTH_END"),"TERMINABLE","2026-07-31","2026-06-30","2026-06-23","end of month, one month");
            Is(C("2020-01-01",null,"AUTOMATIC",null,10,null,"MONTH_END"),"TERMINABLE","2026-06-30","2026-06-20","2026-06-13","end of month, ten days");
            Is(C("2026-01-01","2027-06-30","AUTOMATIC",3,null,null,"YEAR_END"),"TERMINABLE","2027-12-31","2027-09-30","2027-09-23","a minimum duration is respected: not before 30.06.2027");
        });
        check("CONTRACT notice date: contracts that end, that must be renewed, that have expired",()=>
        {
            Is(C("2025-01-01","2026-12-31","NO_RENEWAL"),"ENDS","2026-12-31",null,null,"fixed term: ends by itself");
            Must(C("2025-01-01","2026-12-31","NO_RENEWAL").Sentence.Contains("non serve disdetta",StringComparison.Ordinal),"says no notice is needed");
            Is(C("2025-01-01","2026-05-31","NO_RENEWAL"),"ENDED","2026-05-31",null,null,"fixed term already over");
            Is(C("2025-01-01","2026-12-31","MANUAL",2),"DECIDE","2026-12-31","2026-10-31","2026-10-31","to be renewed: decide two months before");
            Is(C("2025-01-01","2026-12-31","MANUAL"),"DECIDE","2026-12-31","2026-12-31","2026-12-31","to be renewed, no notice given: until the end");
            Is(C("2025-01-01","2026-06-30","MANUAL",2),"DECIDE","2026-06-30","2026-06-15","2026-06-15","the decision date has passed but the contract still runs: today");
            Is(C("2025-01-01","2026-06-14","MANUAL",2),"ENDED","2026-06-14",null,null,"expired yesterday without renewal");
        });
        check("CONTRACT notice date: when a piece of data is missing nothing is computed, and the missing piece is named",()=>
        {
            void Lacks(ContractDeadline d,string what){Must(d.State=="INSUFFICIENT"&&d.EndsOn is null&&d.NoticeBy is null&&d.SendBy is null&&d.DaysLeft is null&&d.Missing.Length==1&&d.Missing[0].Contains(what,StringComparison.Ordinal),"expected missing «"+what+"», got "+d.State+": "+d.Sentence);}
            Lacks(C("2025-01-01","2025-12-31",null,3,null,12),"tipo di rinnovo");Lacks(C("2025-01-01","2025-12-31","UNKNOWN",3,null,12),"tipo di rinnovo");
            Lacks(C("2025-01-01","2025-12-31","AUTOMATIC",null,null,12),"preavviso");
            Lacks(C("2025-01-01",null,"AUTOMATIC",3,null,null),"fine del primo periodo");
            Lacks(C("2025-01-01","2025-12-31","AUTOMATIC",3,null,null),"durata di ogni rinnovo");           // the first term is over: by how much does it renew?
            Lacks(C("2025-01-01","2025-12-31","AUTOMATIC",3,null,0),"durata di ogni rinnovo");
            Lacks(C("2025-01-01",null,"NO_RENEWAL"),"data di scadenza");Lacks(C("2025-01-01",null,"MANUAL",2),"data di scadenza");
            Is(C("2026-01-01","2026-12-31","AUTOMATIC",3,null,null),"TERMINABLE","2026-12-31","2026-09-30","2026-09-23","while the first term runs the renewal length is not needed yet");
            Is(C("1990-01-01","1990-12-31","AUTOMATIC",3,null,1),"TERMINABLE","2026-09-30","2026-06-30","2026-06-23","432 monthly renewals later: still exact, no drift");
        });
        check("CONTRACT list and editing: three groups, nothing disappears; roles and portfolios are respected",()=>
        {
            using var w=new World(root);var svc=new ContractService(w.Db,()=>new DateTime(2026,6,15,10,0,0));var ops=new OperationsService(w.Db);
            long Contract(long building,string service,string provider,string reference,string from,string? to,long portfolio)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,'doc')",building,service,provider,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,portfolio,w.Admin.Id);return k;
            }
            long tacit=Contract(w.B1,"PUL","Pulizie SA","C-1","2025-01-01","2025-12-31",w.Pid),bare=Contract(w.B1,"ASC","Ascensori SA","C-2","2024-01-01",null,w.Pid);
            long fixedTerm=Contract(w.B2,"SIC","Sicurezza SA","C-3","2025-01-01","2026-12-31",w.Pid),old=Contract(w.B2,"EXT","Giardini SA","C-4","2024-01-01","2025-12-31",w.Pid),foreign=Contract(w.B3,"PUL","Altrui SA","C-9","2025-01-01","2025-12-31",w.Other);
            var empty=Tree(svc.List(w.Analyst,w.Pid,null));
            Must(empty.GetProperty("total").GetInt32()==4&&empty.GetProperty("insufficient").GetArrayLength()==4&&empty.GetProperty("dated").GetArrayLength()==0,"before any term is entered all four are listed as insufficient, none is hidden");
            Must(!empty.ToString().Contains("Altrui",StringComparison.Ordinal),"the other portfolio's contract is not listed");
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,tacit,null,"1200.00","MONTH",90,"AUTOMATIC","","contratto"));
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,fixedTerm,null,null,"YEAR",null,"NO_RENEWAL","","contratto"));
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,old,null,null,"YEAR",null,"NO_RENEWAL","","contratto"));
            // refusals first
            string before=Fingerprint(w.Db);
            var good=new ContractNotice(w.Pid,tacit,"SERVICE",3,12,"TERM_END","Contratto C-1, art. 8");
            Throws<UnauthorizedAccessException>(()=>svc.SetNotice(w.Analyst,good));Throws<UnauthorizedAccessException>(()=>svc.SetNotice(w.Outsider,good));
            Throws<UnauthorizedAccessException>(()=>svc.SetNotice(w.Manager,good with{ContractId=foreign}));Throws<UnauthorizedAccessException>(()=>svc.SetNotice(w.Outsider,good with{PortfolioId=w.Other}));
            Throws<UnauthorizedAccessException>(()=>svc.SetNotice(w.Manager,good with{ContractId=999999}));
            Throws<ArgumentException>(()=>svc.SetNotice(w.Manager,good with{ContractType="PIZZA"}));Throws<ArgumentException>(()=>svc.SetNotice(w.Manager,good with{TerminationRule="DOMANI"}));
            Throws<ArgumentException>(()=>svc.SetNotice(w.Manager,good with{NoticeMonths=-1}));Throws<ArgumentException>(()=>svc.SetNotice(w.Manager,good with{NoticeMonths=121}));
            Throws<ArgumentException>(()=>svc.SetNotice(w.Manager,good with{RenewalMonths=0}));Throws<ArgumentException>(()=>svc.SetNotice(w.Manager,good with{EvidenceRef="  "}));
            Throws<UnauthorizedAccessException>(()=>svc.List(w.Outsider,w.Pid,null));Throws<UnauthorizedAccessException>(()=>svc.List(w.Manager,w.Pid,w.B3));Throws<UnauthorizedAccessException>(()=>svc.List(w.Manager,w.Other,null));
            Must(before==Fingerprint(w.Db),"a refused request changed something");
            svc.SetNotice(w.Manager,good);svc.SetNotice(w.Manager,good with{ContractType="LEASE"});
            var all=Tree(svc.List(w.Analyst,w.Pid,null));
            var dated=all.GetProperty("dated").EnumerateArray().ToList();
            Must(dated.Count==2&&dated[0].GetProperty("id").GetInt64()==tacit&&dated[0].GetProperty("state").GetString()=="TERMINABLE"&&dated[0].GetProperty("notice_by").GetString()=="2026-09-30"&&dated[0].GetProperty("send_by").GetString()=="2026-09-23"&&dated[0].GetProperty("ends_on").GetString()=="2026-12-31","the tacit one first, with its dates (3 months entered now win over the old 90 days): "+dated[0]);
            Must(dated[0].GetProperty("caveat").GetString()!.Contains("266a",StringComparison.Ordinal)&&dated[0].GetProperty("contract_type").GetString()=="LEASE"&&dated[0].GetProperty("recurring_chf").GetString()=="1200.00","a lease carries the legal caveat");
            Must(dated[1].GetProperty("id").GetInt64()==fixedTerm&&dated[1].GetProperty("state").GetString()=="ENDS"&&dated[1].GetProperty("caveat").GetString()=="","then the one that simply ends");
            Must(all.GetProperty("insufficient").GetArrayLength()==1&&all.GetProperty("insufficient")[0].GetProperty("id").GetInt64()==bare&&all.GetProperty("insufficient")[0].GetProperty("missing")[0].GetString()!.Contains("tipo di rinnovo",StringComparison.Ordinal),"the contract without terms stays visible, with what is missing");
            Must(all.GetProperty("ended").GetArrayLength()==1&&all.GetProperty("ended")[0].GetProperty("id").GetInt64()==old,"the expired one is listed apart");
            Must(!all.GetProperty("can_edit").GetBoolean()&&Tree(svc.List(w.Manager,w.Pid,null)).GetProperty("can_edit").GetBoolean(),"read-only users cannot edit");
            Must(Tree(svc.List(w.Manager,w.Pid,w.B2)).GetProperty("total").GetInt32()==2,"filter by building");
            using var c=w.Db.Read();Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_contract_notice_events_v048 WHERE contract_id=@p0",tacit)==2&&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_contract_notice_v048")==1,"every change is kept in the history; one current row");
        });
        check("CONTRACT reminders: steps at 90, 30 and 7 days, exact at the boundaries",()=>
        {
            Must(ContractDeadline.AlertDays.SequenceEqual(new[]{90,30,7}),"the three steps");
            foreach(var state in new[]{"TERMINABLE","DECIDE","ENDS"})
            {
                foreach(var (days,stage) in new (int,string?)[]{(400,null),(91,null),(90,"D90"),(31,"D90"),(30,"D30"),(8,"D30"),(7,"D7"),(1,"D7"),(0,"D7"),(-1,null)})
                    Must(ContractDeadline.Stage(state,days)==stage,$"{state} at {days} days: expected {stage??"none"}, got {ContractDeadline.Stage(state,days)??"none"}");
                Must(ContractDeadline.Stage(state,null) is null,"no date, no reminder");
            }
            Must(ContractDeadline.Stage("ENDED",5) is null&&ContractDeadline.Stage("INSUFFICIENT",5) is null&&ContractDeadline.Stage("INSUFFICIENT",null) is null,"expired or incomplete contracts never raise a reminder");
            // one annual contract followed day by day over two years: the steps come in order, and after the notice date the next term starts again from none
            var seen=new List<string>();string last="start";
            for(var day=new DateOnly(2026,1,1);day<=new DateOnly(2027,12,31);day=day.AddDays(1))
            {
                var d=ContractDeadline.Compute(new DateOnly(2025,1,1),new DateOnly(2025,12,31),"AUTOMATIC",3,null,12,"TERM_END",day);
                Must(d.State=="TERMINABLE"&&d.DaysLeft is >=0,"always a next usable date, never in the past: "+day);
                string now=ContractDeadline.Stage(d.State,d.DaysLeft)??"none";if(now!=last){seen.Add(now+"@"+day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));last=now;}
            }
            Must(string.Join(" ",seen)=="none@2026-01-01 D90@2026-07-02 D30@2026-08-31 D7@2026-09-23 none@2026-10-01 D90@2027-07-02 D30@2027-08-31 D7@2027-09-23 none@2027-10-01","sequence over two years: "+string.Join(" ",seen));
        });
        check("CONTRACT reminders in the list: counted by step; incomplete contracts counted apart; each user sees only their portfolio",()=>
        {
            using var w=new World(root);var clock=new DateTime(2026,6,15,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long Contract(long building,string reference,string from,string? to,long portfolio)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,@p2,@p3,'doc')",building,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,portfolio,w.Admin.Id);return k;
            }
            void Terms(long k,string renewal,int? days)=>ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",days,renewal,"","contratto"));
            long week=Contract(w.B1,"C-7","2025-01-01","2026-06-20",w.Pid),month=Contract(w.B1,"C-30","2025-01-01","2026-07-10",w.Pid),quarter=Contract(w.B2,"C-90","2025-01-01","2026-09-13",w.Pid);
            long far=Contract(w.B2,"C-far","2025-01-01","2026-09-14",w.Pid),tacit=Contract(w.B1,"C-tacit","2025-07-01","2026-06-30",w.Pid),bare=Contract(w.B1,"C-bare","2024-01-01",null,w.Pid),gone=Contract(w.B2,"C-gone","2024-01-01","2026-06-14",w.Pid);
            long foreign=Contract(w.B3,"C-foreign","2025-01-01","2026-06-20",w.Other);
            foreach(var k in new[]{week,month,quarter,far,gone})Terms(k,"NO_RENEWAL",null);
            Terms(tacit,"AUTOMATIC",null);svc.SetNotice(w.Manager,new ContractNotice(w.Pid,tacit,"SERVICE",0,12,"TERM_END","art. 8")); // no notice period: until 30.06, 15 days away
            var list=Tree(svc.List(w.Analyst,w.Pid,null));var a=list.GetProperty("alerts");
            string Alert(long id)=>list.GetProperty("dated").EnumerateArray().Concat(list.GetProperty("insufficient").EnumerateArray()).Concat(list.GetProperty("ended").EnumerateArray())
                .Single(i=>i.GetProperty("id").GetInt64()==id).GetProperty("alert").GetString()??"none";
            Must(Alert(week)=="D7"&&Alert(month)=="D30"&&Alert(quarter)=="D90"&&Alert(far)=="none"&&Alert(tacit)=="D30"&&Alert(bare)=="none"&&Alert(gone)=="none",
                $"steps: {Alert(week)} {Alert(month)} {Alert(quarter)} {Alert(far)} {Alert(tacit)} {Alert(bare)} {Alert(gone)}");
            Must(a.GetProperty("within_7").GetInt32()==1&&a.GetProperty("within_30").GetInt32()==2&&a.GetProperty("within_90").GetInt32()==1&&a.GetProperty("total").GetInt32()==4&&a.GetProperty("insufficient").GetInt32()==1,"counts: "+a);
            Must(!list.ToString().Contains("C-foreign",StringComparison.Ordinal),"the other portfolio's contract raises nothing here");
            Throws<UnauthorizedAccessException>(()=>svc.List(w.Outsider,w.Pid,null));
            var one=Tree(svc.List(w.Manager,w.Pid,w.B2)).GetProperty("alerts");Must(one.GetProperty("total").GetInt32()==1&&one.GetProperty("within_90").GetInt32()==1,"by building: "+one);
            clock=new DateTime(2026,6,21,10,0,0); // the week contract has ended: it leaves the reminders and is listed as expired, not lost
            var later=Tree(svc.List(w.Analyst,w.Pid,null));
            Must(later.GetProperty("alerts").GetProperty("within_7").GetInt32()==0&&later.GetProperty("ended").EnumerateArray().Any(i=>i.GetProperty("id").GetInt64()==week)&&later.GetProperty("total").GetInt32()==7,"after the date: "+later.GetProperty("alerts"));
        });
        check("CONTRACT decision: renew, terminate, renegotiate; a sent notice ends the contract; nothing is overwritten",()=>
        {
            using var w=new World(root);var clock=new DateTime(2026,6,15,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long Contract(long building,string reference,string from,string? to,long portfolio)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,@p2,@p3,'doc')",building,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,portfolio,w.Admin.Id);return k;
            }
            void Terms(long k,string renewal)=>ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,renewal,"","contratto"));
            long tacit=Contract(w.B1,"C-tacit","2025-01-01","2025-12-31",w.Pid),tacit2=Contract(w.B1,"C-tacit2","2025-01-01","2025-12-31",w.Pid),manual=Contract(w.B1,"C-manual","2025-01-01","2026-07-10",w.Pid);
            long fixedTerm=Contract(w.B2,"C-fixed","2025-01-01","2026-06-20",w.Pid),bare=Contract(w.B2,"C-bare","2024-01-01",null,w.Pid),old=Contract(w.B2,"C-old","2024-01-01","2025-12-31",w.Pid),foreign=Contract(w.B3,"C-foreign","2025-01-01","2026-06-20",w.Other);
            Terms(tacit,"AUTOMATIC");Terms(tacit2,"AUTOMATIC");Terms(manual,"MANUAL");Terms(fixedTerm,"NO_RENEWAL");Terms(old,"NO_RENEWAL");
            foreach(var k in new[]{tacit,tacit2})svc.SetNotice(w.Manager,new ContractNotice(w.Pid,k,"SERVICE",3,12,"TERM_END","art. 8"));
            JsonElement One(long id,Actor? who=null)
            {
                var l=Tree(svc.List(who??w.Analyst,w.Pid,null));
                return l.GetProperty("dated").EnumerateArray().Concat(l.GetProperty("insufficient").EnumerateArray()).Concat(l.GetProperty("ended").EnumerateArray()).Single(i=>i.GetProperty("id").GetInt64()==id);
            }
            string S(JsonElement e,string name)=>e.GetProperty(name).ValueKind==JsonValueKind.Null?"null":e.GetProperty(name).ToString();
            JsonElement Alerts()=>Tree(svc.List(w.Analyst,w.Pid,null)).GetProperty("alerts");
            ContractDecision D(long k,string term,string code,string? sent=null,string note="")=>new(w.Pid,k,term,code,sent,note);

            var t0=One(tacit);
            Must(S(t0,"state")=="TERMINABLE"&&S(t0,"ends_on")=="2026-12-31"&&S(t0,"decision")=="null"&&t0.GetProperty("can_send").GetBoolean()&&string.Join(",",t0.GetProperty("options").EnumerateArray().Select(x=>x.GetString()))=="RENEW,TERMINATE,RENEGOTIATE","tacit before any decision: "+t0);
            Must(S(t0.GetProperty("renewed"),"from")=="2026-01-01"&&S(t0.GetProperty("renewed"),"decision")=="null","the running term began with a tacit renewal nobody decided: "+t0.GetProperty("renewed"));
            Must(string.Join(",",One(fixedTerm).GetProperty("options").EnumerateArray().Select(x=>x.GetString()))=="TERMINATE,RENEGOTIATE"&&One(bare).GetProperty("options").GetArrayLength()==0&&One(old).GetProperty("options").GetArrayLength()==0,"what can be decided depends on the contract");
            // refusals: nothing changes
            string before=Fingerprint(w.Db);
            Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Analyst,D(manual,"2026-07-10","RENEW")));Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Outsider,D(manual,"2026-07-10","RENEW")));
            Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Manager,D(foreign,"2026-06-20","TERMINATE")));Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Manager,D(999999,"2026-06-20","TERMINATE")));
            Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Manager,D(foreign,"2026-06-20","TERMINATE") with{PortfolioId=w.Other}));Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Outsider,D(manual,"2026-07-10","RENEW") with{PortfolioId=w.Other}));
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(manual,"2026-07-10","PIZZA")));Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(manual,"10.07.2026","RENEW")));
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(manual,"2026-07-10","RENEW",null,new string('x',301))));
            Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D(manual,"2026-07-11","RENEW")));          // not the running term
            Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D(tacit,"2025-12-31","TERMINATE")));       // a term already renewed
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(fixedTerm,"2026-06-20","RENEW")));               // cannot renew what does not renew
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(manual,"2026-07-10","TERMINATE","2026-06-10"))); // no notice letter for a contract that just ends
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(tacit,"2026-12-31","RENEW","2026-06-10")));
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(tacit,"2026-12-31","TERMINATE","2026-06-16"))); // tomorrow
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(tacit,"2026-12-31","TERMINATE","2024-12-31"))); // before the contract
            Throws<ArgumentException>(()=>svc.Decide(w.Manager,D(tacit,"2026-12-31","TERMINATE","ieri")));
            Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D(bare,"2026-12-31","RENEW")));Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D(old,"2025-12-31","TERMINATE")));
            Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D(manual,"2026-07-10","REOPEN")));         // nothing to take back
            Must(before==Fingerprint(w.Db),"a refused decision changed something");
            Must(Alerts().GetProperty("total").GetInt32()==2&&Alerts().GetProperty("decided").GetInt32()==0,"at the start: the manual one (30) and the fixed one (7): "+Alerts());

            // renew a contract that must be renewed: the reminder closes and is counted as decided
            svc.Decide(w.Manager,D(manual,"2026-07-10","RENEW",null,"Offerta accettata"));
            var m=One(manual);Must(S(m,"alert")=="null"&&S(m,"state")=="DECIDE"&&S(m.GetProperty("decision"),"code")=="RENEW"&&S(m.GetProperty("decision"),"note")=="Offerta accettata"&&S(m.GetProperty("decision"),"by")==w.Manager.Username&&S(m.GetProperty("decision"),"term_end")=="2026-07-10","renewed: "+m);
            Must(Alerts().GetProperty("total").GetInt32()==1&&Alerts().GetProperty("decided").GetInt32()==1,"one reminder left, one decided: "+Alerts());
            // renegotiate: the date still counts, the reminder stays
            svc.Decide(w.Admin,D(fixedTerm,"2026-06-20","RENEGOTIATE"));
            Must(S(One(fixedTerm),"alert")=="D7"&&S(One(fixedTerm).GetProperty("decision"),"code")=="RENEGOTIATE"&&Alerts().GetProperty("total").GetInt32()==1,"renegotiating keeps the reminder");
            // change of mind: a new row, the last one counts
            svc.Decide(w.Manager,D(fixedTerm,"2026-06-20","TERMINATE"));
            Must(S(One(fixedTerm),"alert")=="null"&&S(One(fixedTerm).GetProperty("decision"),"code")=="TERMINATE"&&S(One(fixedTerm),"state")=="ENDS","let it end: closed, and it still simply ends");
            svc.Decide(w.Manager,D(fixedTerm,"2026-06-20","REOPEN"));
            Must(S(One(fixedTerm),"alert")=="D7"&&S(One(fixedTerm),"decision")=="null","decision taken back: the reminder returns");

            // tacit renewal, 20 days before the notice date
            clock=new DateTime(2026,9,10,10,0,0);
            Must(S(One(tacit),"alert")=="D30"&&S(One(tacit2),"alert")=="D30","both tacit contracts remind at 20 days");
            svc.Decide(w.Manager,D(tacit,"2026-12-31","TERMINATE"));
            var open=One(tacit);Must(S(open,"alert")=="D30"&&S(open,"state")=="TERMINABLE"&&S(open.GetProperty("decision"),"code")=="TERMINATE"&&S(open.GetProperty("decision"),"sent_on")=="null","notice decided but not sent: the reminder stays: "+open);
            svc.Decide(w.Manager,D(tacit,"2026-12-31","TERMINATE","2026-09-08","Raccomandata"));
            var done=One(tacit);
            Must(S(done,"state")=="TERMINATED"&&S(done,"ends_on")=="2026-12-31"&&S(done,"alert")=="null"&&S(done,"notice_by")=="null"&&S(done,"send_by")=="null"&&done.GetProperty("days_left").GetInt32()==112
                &&S(done,"sentence").Contains("Disdetta spedita il 08.09.2026",StringComparison.Ordinal)&&S(done,"sentence").Contains("termina il 31.12.2026",StringComparison.Ordinal)&&done.GetProperty("options").GetArrayLength()==0,"notice sent: "+done);
            Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D(tacit,"2026-12-31","RENEW")));
            svc.Decide(w.Manager,D(tacit2,"2026-12-31","RENEW"));Must(S(One(tacit2),"alert")=="null","let it renew: closed");
            // after the notice date: the terminated one does NOT roll to 2027; the renewed one does, and says it was decided
            clock=new DateTime(2026,10,5,10,0,0);
            Must(S(One(tacit),"state")=="TERMINATED"&&S(One(tacit),"ends_on")=="2026-12-31","terminated contract stays on its end date after the notice date");
            var r2=One(tacit2);Must(S(r2,"ends_on")=="2027-12-31"&&S(r2,"decision")=="null"&&S(r2,"alert")=="null"&&S(r2.GetProperty("renewed"),"from")=="2027-01-01"&&S(r2.GetProperty("renewed"),"decision")=="RENEW","renewed as decided, new term without decision: "+r2);
            clock=new DateTime(2027,3,1,10,0,0);
            var gone=One(tacit);Must(S(gone,"state")=="ENDED"&&S(gone,"ends_on")=="2026-12-31"&&S(gone,"sentence").Contains("per disdetta",StringComparison.Ordinal)&&Tree(svc.List(w.Analyst,w.Pid,null)).GetProperty("ended").EnumerateArray().Any(i=>i.GetProperty("id").GetInt64()==tacit),"after the end: expired by notice, not running: "+gone);
            // a notice recorded by mistake can be taken back: the contract runs again as the calendar says
            clock=new DateTime(2026,11,1,10,0,0);
            svc.Decide(w.Admin,D(tacit,"2026-12-31","REOPEN",null,"Registrata per errore"));
            var back=One(tacit);Must(S(back,"state")=="TERMINABLE"&&S(back,"ends_on")=="2027-12-31"&&S(back,"decision")=="null"&&S(back.GetProperty("renewed"),"from")=="2027-01-01"&&S(back.GetProperty("renewed"),"decision")=="null","taken back: "+back);
            using var c=w.Db.Read();
            Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_contract_decision_v0410")==8&&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_contract_decision_v0410 WHERE contract_id=@p0",tacit)==3,"every decision is a row of its own: nothing overwritten");
            Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_contract_decision_v0410 WHERE portfolio_id<>@p0",w.Pid)==0,"nothing written for the other portfolio");
        });
    }
    public static void RunMessages(Action<string,Action> check,string root)
    {
        check("MESSAGES a refused request names the field in words; a missing thing names its kind and number, the same way in another portfolio",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            string Refused(Action a){try{a();}catch(Exception e) when(e is ArgumentException or UnauthorizedAccessException or InvalidOperationException){return e.Message;}return "";}
            string empty=Refused(()=>DomainRules.Required("","provider"));
            if(empty!="Campo obbligatorio mancante: fornitore.")throw new Exception("empty: "+empty);
            string longText=Refused(()=>DomainRules.Required(new string('x',300),"title"));
            if(longText!="Testo troppo lungo: titolo (al massimo 240 caratteri).")throw new Exception("long: "+longText);
            string unknown=Refused(()=>DomainRules.Required("","campo_senza_nome"));
            // v0.4.19: a field without words of its own is no longer shown with its technical name
            if(unknown!="Campo obbligatorio mancante: un campo della richiesta.")throw new Exception("unknown: "+unknown);
            // "today" is the local day: today's date is accepted at any hour, tomorrow's is refused with its own sentence
            DomainRules.Date(DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"document_date");
            string tomorrow=Refused(()=>DomainRules.Date(DateTime.Today.AddDays(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"document_date"));
            if(tomorrow!="La data non può essere futura: data del documento.")throw new Exception("tomorrow: "+tomorrow);
            string broken=Refused(()=>DomainRules.Date("31.12.2025","valid_from"));
            if(broken!="Data non valida: data di inizio.")throw new Exception("broken: "+broken);
            using var c=w.Db.Read();
            string none=Refused(()=>AuthService.RequireResource(c,null,"contract",987654,w.Pid));
            if(none!="Contratto n. 987654: non esiste in questo portafoglio oppure non è accessibile.")throw new Exception("none: "+none);
            // an existing contract of this portfolio, asked from another one: the same sentence, so the answer does not reveal that it exists
            long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','C-msg','2025-01-01',NULL,'doc')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
            string other=Refused(()=>AuthService.RequireResource(c,null,"contract",k,w.Pid+1000));
            if(other!=$"Contratto n. {k}: non esiste in questo portafoglio oppure non è accessibile.")throw new Exception("other: "+other);
            AuthService.RequireResource(c,null,"contract",k,w.Pid);
        });
        check("MESSAGES an empty database file counts as absent; a copy never overwrites a file, and says so in Italian",()=>
        {
            string dir=Path.Combine(Path.GetTempPath(),"swissfm-msg-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            try
            {
                string file=Path.Combine(dir,"vuoto.sqlite");File.WriteAllBytes(file,Array.Empty<byte>());
                var st=new SqliteStore(file,Path.Combine(dir,"none.gpkg")).Status();
                if(st.FileExists||st.Current)throw new Exception("an empty file counts as absent");
                using var w=new World(root);string target=Path.Combine(dir,"copia.sqlite");File.WriteAllText(target,"x");
                try{w.Db.BackupTo(target);throw new Exception("overwrote");}
                catch(IOException e){if(!e.Message.StartsWith("Il file di destinazione esiste già"))throw new Exception(e.Message);}
                if(File.ReadAllText(target)!="x")throw new Exception("the existing file was changed");
            }
            finally{try{Directory.Delete(dir,true);}catch{}}
        });
    }
    public static void RunApprovals(Action<string,Action> check,string root)
    {
        check("APPROVALS full list: pages add up to the total, in the order of Oggi, own portfolio only, bad parameters refused",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            for(int i=1;i<=57;i++)
                w.Sql("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,status,evidence_ref,created_by,created_at,approved_by,approved_at) VALUES(@p0,@p1,2026,'OPEX',NULL,@p2,@p3,'prova',@p4,'2026-01-01T00:00:00Z',@p5,@p6)",
                    w.Pid,i%2==0?w.B1:(object)DBNull.Value,i*100,i<=50?"DRAFT":"APPROVED",w.Manager.Id,i<=50?(object)DBNull.Value:w.Admin.Id,i<=50?(object)DBNull.Value:"2026-01-02T00:00:00Z");
            w.Sql("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,status,evidence_ref,created_by,created_at) VALUES(@p0,NULL,2026,'OPEX',NULL,999,'DRAFT','altro',@p1,'2026-01-01T00:00:00Z')",w.Other,w.Admin.Id);
            string Json(object o)=>System.Text.Json.JsonSerializer.Serialize(o);
            using var p1=System.Text.Json.JsonDocument.Parse(Json(ops.Approvals(w.Manager,w.Pid,"budgets",1,20)));
            using var p3=System.Text.Json.JsonDocument.Parse(Json(ops.Approvals(w.Manager,w.Pid,"budgets",3,20)));
            using var p4=System.Text.Json.JsonDocument.Parse(Json(ops.Approvals(w.Manager,w.Pid,"budgets",4,20)));
            using var inbox=System.Text.Json.JsonDocument.Parse(Json(ops.Inbox(w.Manager,w.Pid)));
            var r1=p1.RootElement;var r3=p3.RootElement;
            if(r1.GetProperty("total").GetInt64()!=50||r1.GetProperty("items").GetArrayLength()!=20||!r1.GetProperty("has_more").GetBoolean())throw new Exception("page 1: "+r1.GetRawText()[..200]);
            if(r3.GetProperty("items").GetArrayLength()!=10||r3.GetProperty("has_more").GetBoolean())throw new Exception("page 3");
            if(p4.RootElement.GetProperty("items").GetArrayLength()!=0||p4.RootElement.GetProperty("total").GetInt64()!=50)throw new Exception("page 4 is empty, total stays");
            var ap=inbox.RootElement.GetProperty("approvals");
            if(ap.GetProperty("budgets_total").GetInt64()!=50||ap.GetProperty("budgets").GetArrayLength()!=6)throw new Exception("inbox");
            for(int i=0;i<6;i++)if(ap.GetProperty("budgets")[i].GetRawText()!=r1.GetProperty("items")[i].GetRawText())throw new Exception("the first six are the six of Oggi, with the same fields");
            if(!r1.GetProperty("items")[0].GetProperty("created_by_you").GetBoolean())throw new Exception("created_by_you");
            using var a1=System.Text.Json.JsonDocument.Parse(Json(ops.Approvals(w.Admin,w.Pid,"budgets",1,100)));
            if(a1.RootElement.GetProperty("items").GetArrayLength()!=50||a1.RootElement.GetProperty("items")[0].GetProperty("created_by_you").GetBoolean())throw new Exception("another user, 100 per page");
            foreach(var kind in new[]{"invoices","investments"})
            {
                using var e=System.Text.Json.JsonDocument.Parse(Json(ops.Approvals(w.Analyst,w.Pid,kind,1,25)));
                if(e.RootElement.GetProperty("total").GetInt64()!=0||e.RootElement.GetProperty("has_more").GetBoolean())throw new Exception(kind);
            }
            void Refused<T>(Action a,string what) where T:Exception{try{a();}catch(T){return;}throw new Exception("not refused: "+what);}
            Refused<UnauthorizedAccessException>(()=>ops.Approvals(w.Outsider,w.Pid,"budgets",1,25),"another portfolio");
            Refused<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,"orders",1,25),"unknown kind");
            Refused<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,null,1,25),"no kind");
            Refused<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,"budgets",0,25),"page 0");
            Refused<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,"budgets",1,101),"page too large");
            Refused<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,"budgets",1,0),"page size 0");
        });
    }
    public static void RunChoices(Action<string,Action> check,string root)
    {
        check("CHOICES lists of the building sheet: only this building and this portfolio, own drafts marked, another portfolio refused",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            long Order(long building,long portfolio,string title,string status)=>w.Sql("INSERT INTO fm_work_orders_v030(portfolio_id,building_id,title,description,priority,order_type,status,evidence_ref,created_by) VALUES(@p0,@p1,@p2,'','NORMAL','CORRECTIVE',@p3,'prova',@p4)",portfolio,building,title,status,w.Manager.Id);
            long mine=Order(w.B1,w.Pid,"Perdita","OPEN");long closed=Order(w.B1,w.Pid,"Vecchio","CLOSED");Order(w.B2,w.Pid,"Altro edificio","OPEN");
            long asset=w.Sql("INSERT INTO assets(building_id,name) VALUES(@p0,'Caldaia')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('asset',@p0,@p1,@p2,'test')",asset,w.Pid,w.Admin.Id);
            long foreign=w.Sql("INSERT INTO assets(building_id,name) VALUES(@p0,'Di un altro portafoglio')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('asset',@p0,@p1,@p2,'test')",foreign,w.Other,w.Admin.Id);
            w.Sql("INSERT INTO fm_suppliers_v030(portfolio_id,name,identifier,contact,evidence_ref,created_by) VALUES(@p0,'Idraulica SA','CHE-1','',@p1,@p2)",w.Pid,"registro",w.Manager.Id);
            w.Sql("INSERT INTO fm_suppliers_v030(portfolio_id,name,identifier,contact,evidence_ref,created_by) VALUES(@p0,'Fornitore altrui','','',@p1,@p2)",w.Other,"registro",w.Admin.Id);
            foreach(var (building,by) in new (object,long)[]{(w.B1,w.Manager.Id),(DBNull.Value,w.Admin.Id),(w.B2,w.Admin.Id)})
                w.Sql("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,status,evidence_ref,created_by,created_at) VALUES(@p0,@p1,2026,'OPEX',NULL,100000,'DRAFT','prova',@p2,'2026-01-01T00:00:00Z')",w.Pid,building,by);
            using var doc=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(ops.Choices(w.Manager,w.Pid,w.B1)));var r=doc.RootElement;
            string Ids(string list)=>string.Join(",",r.GetProperty(list).EnumerateArray().Select(x=>x.GetProperty("id").GetInt64()));
            if(Ids("orders")!=$"{closed},{mine}")throw new Exception("orders: "+Ids("orders"));
            if(Ids("assets")!=asset.ToString(CultureInfo.InvariantCulture))throw new Exception("assets: "+Ids("assets"));
            if(r.GetProperty("suppliers").GetArrayLength()!=1||r.GetProperty("suppliers")[0].GetProperty("name").GetString()!="Idraulica SA")throw new Exception("suppliers");
            var budgets=r.GetProperty("budgets");
            if(budgets.GetArrayLength()!=2)throw new Exception("budgets: this building and the general one, not the other building's: "+budgets.GetRawText());
            if(budgets.EnumerateArray().Count(b=>b.GetProperty("own").GetInt64()==1)!=1)throw new Exception("own draft marked once");
            if(r.GetProperty("truncated").GetArrayLength()!=0||r.GetProperty("limit").GetInt32()!=300)throw new Exception("limit");
            foreach(var name in new[]{"plans","controls","contracts","invoices"})if(r.GetProperty(name).ValueKind!=System.Text.Json.JsonValueKind.Array)throw new Exception(name);
            // more than the limit: the newest 300 and the list is named as cut
            for(int i=0;i<305;i++)Order(w.B1,w.Pid,"Serie "+i,"OPEN");
            using var big=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(ops.Choices(w.Analyst,w.Pid,w.B1)));
            if(big.RootElement.GetProperty("orders").GetArrayLength()!=300||big.RootElement.GetProperty("truncated")[0].GetString()!="orders")throw new Exception("truncation");
            if(big.RootElement.GetProperty("orders").EnumerateArray().Any(o=>o.GetProperty("id").GetInt64()==mine))throw new Exception("the oldest are the ones left out");
            void Refused(Action a,string what){try{a();}catch(UnauthorizedAccessException){return;}throw new Exception("not refused: "+what);}
            Refused(()=>ops.Choices(w.Outsider,w.Pid,w.B1),"user of another portfolio");
            Refused(()=>ops.Choices(w.Manager,w.Pid,w.B3),"building of another portfolio");
        });
    }
    public static void RunInputRules(Action<string,Action> check,string root)
    {
        static string Refused(Action a){try{a();}catch(ArgumentException e){return e.Message;}return "";}
        check("INPUT texts: no control characters, a line break only where a text has several lines, no text without a limit",()=>
        {
            foreach(var bad in new[]{"a\0b","riga\nriga","col\tcol","a\rb","a\u0007b","a\u007Fb","a\u0085b","a\u2028b","\u001B[31mrosso","fattura\u202Efdp.exe","a\u2066b"})
                if(!Refused(()=>InputGuard.Text(bad,"title")).StartsWith("Carattere non ammesso nel campo «titolo»"))throw new Exception("accepted in a title: "+string.Join(",",bad.Select(ch=>((int)ch).ToString("X4"))));
            foreach(var good in new[]{"","Verifica pompa di circolazione","Müller & Söhne AG – «Zürich» 5’000.–","日本語 🙂 ñ","spazio non\u00A0divisibile","famiglia 👨\u200D👩\u200D👧","עברית عربي",null})InputGuard.Text(good,"title");
            InputGuard.Text("prima riga\nseconda riga\r\n\tcon rientro","description");InputGuard.Text("nota\nsu due righe","notes");
            if(!Refused(()=>InputGuard.Text("riga\nriga\0","description")).EndsWith("togliere i caratteri di controllo."))throw new Exception("a null byte in a multi-line text");
            InputGuard.Text(new string('x',InputGuard.MaxText),"description");
            if(Refused(()=>InputGuard.Text(new string('x',InputGuard.MaxText+1),"description"))!="Testo troppo lungo: descrizione (al massimo 4000 caratteri).")throw new Exception("4001 characters");
            InputGuard.Text(new string('A',700000),"base64");
            if(Refused(()=>InputGuard.Text("AAAA\0",  "base64"))=="")throw new Exception("a control character in the attachment field");
            // a whole request: nested lists, escaped characters, the field named in the answer
            static byte[] U(string json)=>System.Text.Encoding.UTF8.GetBytes(json);
            InputGuard.Json(U("{\"title\":\"Perdita\",\"lines\":[{\"allocations\":[{\"evidence_ref\":\"ok\",\"n\":3,\"x\":null,\"t\":true}]}],\"tags\":[\"a\",\"b\"]}"));
            string m=Refused(()=>InputGuard.Json(U("{\"title\":\"Perdita\",\"lines\":[{\"allocations\":[{\"evidence_ref\":\"prova\\u0000\"}]}]}")));
            if(m!="Carattere non ammesso nel campo «prova documentale»: togliere a capo, tabulazioni e caratteri di controllo.")throw new Exception("nested: "+m);
            if(Refused(()=>InputGuard.Json(U("{\"tags\":[\"a\",\"b\\nc\"]}")))=="")throw new Exception("a text inside a list");
            if(Refused(()=>InputGuard.Json(U("{\"provider\":\""+new string('x',4001)+"\"}")))!="Testo troppo lungo: fornitore (al massimo 4000 caratteri).")throw new Exception("long text in a request");
            InputGuard.Json(U("{\"description\":\"a\\nb\"}"));InputGuard.Json(ReadOnlySpan<byte>.Empty);InputGuard.Json(U("[1,2,3]"));
            // v0.4.19: a body this check cannot read is refused here (it was let through unchecked, and a route bound by the framework read it)
            foreach(var unreadable in new[]{U("questo non è JSON"),U("{\"a\":"),new byte[]{0x7B,0x22,0x61,0x22,0x3A,0x22,0xFF,0xFE,0x22,0x7D}})
                if(Refused(()=>InputGuard.Json(unreadable))!=InputGuard.NotJson)throw new Exception("a body that is not JSON was let through");
        });
        check("INPUT dates and years: at most 30 years ahead, the end of a contract 100; a sent date fits its term; lengths and allocation method",()=>
        {
            string Iso(DateOnly d)=>d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);string It(DateOnly d)=>d.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture);
            var today=DateOnly.FromDateTime(DateTime.Today);var limit=today.AddYears(30);
            DomainRules.Date(Iso(limit),"due_on",true);
            if(Refused(()=>DomainRules.Date(Iso(limit.AddDays(1)),"due_on",true))!=$"Data troppo lontana: scadenza (al massimo il {It(limit)}).")throw new Exception("30 years and a day");
            if(!Refused(()=>DomainRules.Date("9999-12-31","period_end",true)).StartsWith("Data troppo lontana: fine del periodo"))throw new Exception("year 9999");
            DomainRules.Date(Iso(today.AddYears(100)),"valid_to",true,DomainRules.ContractYears);
            if(Refused(()=>DomainRules.Date(Iso(today.AddYears(100).AddDays(1)),"valid_to",true,DomainRules.ContractYears))=="")throw new Exception("100 years and a day");
            if(Refused(()=>DomainRules.Date(Iso(today.AddDays(1)),"document_date"))!="La data non può essere futura: data del documento.")throw new Exception("past-only dates keep their own sentence");
            if(Refused(()=>DomainRules.Date("1999-12-31","valid_from",true))!="Data non valida: data di inizio.")throw new Exception("before 2000");
            DomainRules.Year(today.Year+30,true);DomainRules.Year(2000);DomainRules.Year(today.Year);
            if(Refused(()=>DomainRules.Year(today.Year+31,true))!=$"Anno non valido: deve essere tra il 2000 e il {today.Year+30}.")throw new Exception("year too far");
            if(Refused(()=>DomainRules.Year(today.Year+1))==""||Refused(()=>DomainRules.Year(1999,true))=="")throw new Exception("year bounds");
            if(DomainRules.Optional(null,"model")!=""||DomainRules.Optional("  Vitocrossal  ","model")!="Vitocrossal"||DomainRules.Optional(new string('x',240),"model").Length!=240)throw new Exception("optional text");
            if(Refused(()=>DomainRules.Optional(new string('x',241),"manufacturer"))!="Testo troppo lungo: produttore (al massimo 240 caratteri).")throw new Exception("241 characters");
            foreach(var ok in new[]{"DIRECT","DIRECT_DOCUMENTED","EQUAL_SHARES","BY_GROSS_FLOOR_AREA","MANUAL_SPLIT"})DomainRules.AllocationMethod(ok);
            foreach(var bad in new[]{"PIZZA","direct","",null,"DIRECT "+new string('x',60)})if(Refused(()=>DomainRules.AllocationMethod(bad))=="")throw new Exception("method accepted: "+bad);
            // through the services
            using var w=new World(root);var ops=new OperationsService(w.Db);var fac=new FacilityService(w.Db);var fin=new FinancialService(w.Db);
            string big=new string('x',10000);
            if(Refused(()=>ops.CreateSupplier(w.Manager,new SupplierCreate(w.Pid,"Idraulica SA",big,"","registro")))!="Testo troppo lungo: numero d'impresa (al massimo 240 caratteri).")throw new Exception("supplier identifier");
            if(Refused(()=>ops.CreateSupplier(w.Manager,new SupplierCreate(w.Pid,"Idraulica SA","CHE-1",big,"registro")))=="")throw new Exception("supplier contact");
            ops.CreateSupplier(w.Manager,new SupplierCreate(w.Pid,"Idraulica SA","CHE-1","info@example.ch","registro"));
            if(!Refused(()=>fac.CreateContract(w.Manager,new ContractCreate(w.Pid,w.B1,"PUL","Pulizie SA","C-9999","2025-01-01","9999-12-31","contratto",null))).StartsWith("Data troppo lontana: data di fine"))throw new Exception("contract ending in 9999");
            fac.CreateContract(w.Manager,new ContractCreate(w.Pid,w.B1,"PUL","Pulizie SA","C-lungo","2025-01-01",Iso(today.AddYears(90)),"contratto","locazione di lunga durata"));
            if(Refused(()=>fac.CreateContract(w.Manager,new ContractCreate(w.Pid,w.B1,"PUL","Pulizie SA","C-note","2025-01-01",null,"contratto",big)))!="Testo troppo lungo: note (al massimo 2000 caratteri).")throw new Exception("contract notes");
            InvoiceCreate Invoice(string number,string method,string end)=>new(w.Pid,"INVOICE","Pulizie SA",number,"2026-05-20","100.00","prova",new(){new(1,"OPEX","PUL","100.00","2026-01-01",end,new(){new(w.B1,2026,"100.00",method,"prova")})});
            if(!Refused(()=>fin.CreateInvoice(w.Manager,Invoice("F-pizza","PIZZA","2026-12-31"),"contract-check-input-000001",new string('a',64))).StartsWith("Metodo di riparto non ammesso"))throw new Exception("invoice with an invented method");
            if(!Refused(()=>fin.CreateInvoice(w.Manager,Invoice("F-9999","DIRECT","9999-12-31"),"contract-check-input-000002",new string('b',64))).StartsWith("Data troppo lontana: fine del periodo"))throw new Exception("invoice line until 9999");
            fin.CreateInvoice(w.Manager,Invoice("F-ok","EQUAL_SHARES","2026-12-31"),"contract-check-input-000003",new string('c',64));
            if(w.Count("SELECT COUNT(*) FROM fm_documents")!=1||w.Count("SELECT COUNT(*) FROM fm_contracts")!=1||w.Count("SELECT COUNT(*) FROM fm_suppliers_v030")!=1)throw new Exception("a refused request leaves nothing behind");
        });
        check("INPUT sent date of a notice: within the running period or the one before, not years earlier",()=>
        {
            using var w=new World(root);var clock=new DateTime(2026,11,26,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','C-tacito','2019-01-01','2019-12-31','doc')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,"AUTOMATIC","","contratto"));
            svc.SetNotice(w.Manager,new ContractNotice(w.Pid,k,"SERVICE",1,12,"TERM_END","art"));
            ContractDecision D(string? sent)=>new(w.Pid,k,"2026-12-31","TERMINATE",sent,"");
            if(Refused(()=>svc.Decide(w.Manager,D("2020-01-01")))!="Data di spedizione troppo vecchia: al più presto il 01.12.2024 per il termine del 31.12.2025 (disdetta tardiva, con ricezione e prova), oppure dal 01.12.2025 per il termine del 31.12.2026.")throw new Exception("2020: "+Refused(()=>svc.Decide(w.Manager,D("2020-01-01"))));
            {string why=Refused(()=>svc.Decide(w.Manager,D("2025-11-30")));if(!why.StartsWith("Data di spedizione troppo vecchia"))throw new Exception("2025-11-30: "+why);}
            if(Refused(()=>svc.Decide(w.Manager,D("2026-11-27")))!="La data di spedizione non può essere futura.")throw new Exception("future");
            svc.Decide(w.Manager,D("2025-12-15")); // sent too late for the term of 2025: it counts for 2026
            // a notice period of ten years: the notice for 2036 is sent now, and that is not "too old"
            long far=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','C-lungo','2015-01-01','2016-12-31','doc')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",far,w.Pid,w.Admin.Id);
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,far,null,null,"YEAR",null,"AUTOMATIC","","contratto"));
            svc.SetNotice(w.Manager,new ContractNotice(w.Pid,far,"LEASE",120,12,"TERM_END","art"));
            using var list=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(svc.List(w.Manager,w.Pid,null)));
            var item=list.RootElement.GetProperty("dated").EnumerateArray().Single(x=>x.GetProperty("id").GetInt64()==far);
            string end=item.GetProperty("ends_on").GetString()!;
            if(string.CompareOrdinal(end,"2035-01-01")<0)throw new Exception("with ten years of notice the next term is far: "+end);
            svc.Decide(w.Manager,new ContractDecision(w.Pid,far,end,"TERMINATE","2026-11-20",""));
            if(w.Count("SELECT COUNT(*) FROM fm_contract_decision_v0410")!=2)throw new Exception("two decisions recorded, none from the refused requests");
        });
    }
    public static void RunContractRule(Action<string,Action> check,string root)
    {
        check("CONTRACT one rule: the number at the top equals the reminders of the list; the invoice window proposes the contracts that run today",()=>
        {
            using var w=new World(root);var clock=new DateTime(DateTime.Today.Year,DateTime.Today.Month,DateTime.Today.Day,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);var fin=new FinancialService(w.Db);
            string Day(int n)=>DateTime.Today.AddDays(n).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            long Contract(long building,string reference,string from,string? to,long portfolio)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,@p2,@p3,'doc')",building,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,portfolio,w.Admin.Id);return k;
            }
            void Terms(long k,string renewal)=>ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,renewal,"","contratto"));
            // tacit, first end long past, renews every 12 months; its notice date is 20 days away → running, and a reminder
            long tacit=Contract(w.B1,"C-tacit",Day(-720),Day(-356+20+31-1),w.Pid);Terms(tacit,"AUTOMATIC");
            svc.SetNotice(w.Manager,new ContractNotice(w.Pid,tacit,"SERVICE",1,12,"TERM_END","art"));
            long fixedSoon=Contract(w.B1,"C-fixed",Day(-200),Day(40),w.Pid);Terms(fixedSoon,"NO_RENEWAL");      // ends in 40 days: running, reminder
            long fixedFar=Contract(w.B1,"C-far",Day(-200),Day(200),w.Pid);Terms(fixedFar,"NO_RENEWAL");          // running, no reminder
            long ended=Contract(w.B1,"C-ended",Day(-400),Day(-10),w.Pid);Terms(ended,"NO_RENEWAL");              // over
            long bareOpen=Contract(w.B1,"C-bare-open",Day(-100),null,w.Pid);                                      // no terms, no end: running
            long barePast=Contract(w.B1,"C-bare-past",Day(-400),Day(-30),w.Pid);                                  // no terms, written end passed: not running
            long future=Contract(w.B1,"C-future",Day(30),Day(400),w.Pid);Terms(future,"NO_RENEWAL");             // not started yet
            long elsewhere=Contract(w.B2,"C-b2",Day(-100),Day(50),w.Pid);Terms(elsewhere,"NO_RENEWAL");          // another building: reminder, not in B1's window
            long foreign=Contract(w.B3,"C-foreign",Day(-100),Day(20),w.Other);
            var list=Tree(svc.List(w.Analyst,w.Pid,null));int reminders=list.GetProperty("alerts").GetProperty("total").GetInt32();
            var t=list.GetProperty("dated").EnumerateArray().Single(i=>i.GetProperty("id").GetInt64()==tacit);
            Must(t.GetProperty("state").GetString()=="TERMINABLE"&&t.GetProperty("alert").ValueKind!=JsonValueKind.Null,"the tacit contract runs and reminds: "+t);
            int top=Tree(ops.DailyQueue(w.Analyst,w.Pid,Day(0))).GetProperty("contract_terms_90d").GetInt32();
            Must(reminders==3&&top==reminders,$"number at the top {top}, reminders in the list {reminders} (the old rule counted the two contracts whose first end date falls within 60 days and missed the tacit one)");
            string[] Window()=>Tree(fin.InvoiceContext(w.Manager,w.Pid,w.B1)).GetProperty("contracts").EnumerateArray().Select(k=>k.GetProperty("contract_ref").GetString()!).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            Must(string.Join(",",Window())=="C-bare-open,C-far,C-fixed,C-tacit","invoice window before any decision: "+string.Join(",",Window()));
            // decisions move both numbers the same way
            svc.Decide(w.Manager,new ContractDecision(w.Pid,fixedSoon,Day(40),"TERMINATE",null,""));                                           // let it end: closed
            svc.Decide(w.Manager,new ContractDecision(w.Pid,tacit,t.GetProperty("ends_on").GetString()!,"TERMINATE",Day(-1),"raccomandata"));   // notice sent: ends on its term
            int after=Tree(svc.List(w.Analyst,w.Pid,null)).GetProperty("alerts").GetProperty("total").GetInt32();
            Must(after==1&&Tree(ops.DailyQueue(w.Analyst,w.Pid,Day(0))).GetProperty("contract_terms_90d").GetInt32()==1,"after two decisions both say 1: "+after);
            Must(string.Join(",",Window())=="C-bare-open,C-far,C-fixed,C-tacit","a contract under notice still runs until its term, so invoices can still be booked on it");
            Must(Tree(ops.DailyQueue(w.Outsider,w.Other,Day(0))).GetProperty("contract_terms_90d").GetInt32()==0,"the other portfolio's contract has no terms: no reminder there, and nothing leaks here");
            Throws<UnauthorizedAccessException>(()=>ops.DailyQueue(w.Outsider,w.Pid,Day(0)));Throws<UnauthorizedAccessException>(()=>fin.InvoiceContext(w.Outsider,w.Pid,w.B1));
        });
    }
    public static void RunMeterReadings(Action<string,Action> check,string root)
    {
        static string Day(int offset)=>DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        check("METER reading: a date after today is refused; today and the past are accepted",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);long meter=w.Meter(w.B1,"EL-1","electricity","kWh",w.Pid);
            MeterIndexCreate R(string day,string value)=>new(w.Pid,meter,day,value,false,"foto");
            string before=Fingerprint(w.Db);
            Throws<ArgumentException>(()=>ops.AddMeterIndex(w.Manager,R(Day(1),"100")));
            Throws<ArgumentException>(()=>ops.AddMeterIndex(w.Manager,R(Day(3650),"100")));       // the typo: ten years ahead
            Must(before==Fingerprint(w.Db),"a refused reading changed something");
            ops.AddMeterIndex(w.Manager,R(Day(-30),"1000"));ops.AddMeterIndex(w.Manager,R(Day(0),"1250.5"));
            var m=Tree(ops.MeterReadings(w.Analyst,w.Pid,w.B1)).GetProperty("meters")[0];
            Must(m.GetProperty("reading_total").GetInt32()==2&&!m.GetProperty("blocked").GetBoolean()&&m.GetProperty("readings")[0].GetProperty("value").GetString()=="1250.5"&&m.GetProperty("readings")[0].GetProperty("observed_on").GetString()==Day(0)
                &&m.GetProperty("readings")[1].GetProperty("value").GetString()=="1000"&&m.GetProperty("readings")[0].GetProperty("recorded_by").GetString()==w.Manager.Username,"list, the newest first: "+m);
        });
        check("METER reading: one entered by mistake can be annulled; a meter blocked by an old future reading works again",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);long meter=w.Meter(w.B1,"EL-1","electricity","kWh",w.Pid),other=w.Meter(w.B3,"EL-9","electricity","kWh",w.Other);
            MeterIndexCreate R(string day,string value,long m=0)=>new(w.Pid,m==0?meter:m,day,value,false,"foto");
            ops.AddMeterIndex(w.Manager,R(Day(-60),"1000"));
            // a reading stored by an earlier version with the year typed wrong
            long future=w.Sql("INSERT INTO fm_meter_indexes_v030(portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by) VALUES(@p0,@p1,@p2,5000000,0,'foto',@p3)",w.Pid,meter,Day(3650),w.Manager.Id);
            long foreign=w.Sql("INSERT INTO fm_meter_indexes_v030(portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by) VALUES(@p0,@p1,@p2,1000,0,'foto',@p3)",w.Other,other,Day(-5),w.Admin.Id);
            Throws<InvalidOperationException>(()=>ops.AddMeterIndex(w.Manager,R(Day(0),"5100")));          // the block described in the beta test
            var blocked=Tree(ops.MeterReadings(w.Manager,w.Pid,w.B1)).GetProperty("meters")[0];
            Must(blocked.GetProperty("blocked").GetBoolean()&&blocked.GetProperty("readings")[0].GetProperty("in_future").GetBoolean()&&blocked.GetProperty("readings")[0].GetProperty("id").GetInt64()==future,"the list says which reading blocks the meter: "+blocked);
            // refusals
            string before=Fingerprint(w.Db);
            var good=new MeterIndexAnnul(w.Pid,future,"Anno sbagliato: 2036 invece di 2026");
            Throws<UnauthorizedAccessException>(()=>ops.AnnulMeterIndex(w.Analyst,good));Throws<UnauthorizedAccessException>(()=>ops.AnnulMeterIndex(w.Outsider,good));
            Throws<UnauthorizedAccessException>(()=>ops.AnnulMeterIndex(w.Manager,good with{IndexId=foreign}));Throws<UnauthorizedAccessException>(()=>ops.AnnulMeterIndex(w.Manager,good with{IndexId=999999}));
            Throws<UnauthorizedAccessException>(()=>ops.AnnulMeterIndex(w.Manager,good with{PortfolioId=w.Other}));
            Throws<ArgumentException>(()=>ops.AnnulMeterIndex(w.Manager,good with{Reason="  "}));Throws<ArgumentException>(()=>ops.AnnulMeterIndex(w.Manager,good with{Reason=new string('x',301)}));
            Throws<UnauthorizedAccessException>(()=>ops.MeterReadings(w.Outsider,w.Pid,w.B1));Throws<UnauthorizedAccessException>(()=>ops.MeterReadings(w.Manager,w.Pid,w.B3));
            Must(before==Fingerprint(w.Db),"a refused annulment changed something");
            ops.AnnulMeterIndex(w.Manager,good);
            Throws<InvalidOperationException>(()=>ops.AnnulMeterIndex(w.Manager,good));                     // already taken out: said as such (v0.4.19; it said "not accessible")
            ops.AddMeterIndex(w.Manager,R(Day(0),"5100"));                                                 // the meter works again
            var after=Tree(ops.MeterReadings(w.Analyst,w.Pid,w.B1)).GetProperty("meters")[0];
            Must(!after.GetProperty("blocked").GetBoolean()&&after.GetProperty("reading_total").GetInt32()==2&&after.GetProperty("readings")[0].GetProperty("value").GetString()=="5100","after: "+after);
            var gone=after.GetProperty("annulled")[0];
            Must(after.GetProperty("annulled").GetArrayLength()==1&&gone.GetProperty("id").GetInt64()==future&&gone.GetProperty("value").GetString()=="5000"&&gone.GetProperty("reason").GetString()=="Anno sbagliato: 2036 invece di 2026"&&gone.GetProperty("annulled_by").GetString()==w.Manager.Username,"the annulled reading is kept with who and why: "+gone);
            // a wrong value on a past day: annul, then the same day takes the right value; a middle reading can go without breaking the others
            ops.AddMeterIndex(w.Manager,R(Day(-20),"4000"));long wrong=Tree(ops.MeterReadings(w.Manager,w.Pid,w.B1)).GetProperty("meters")[0].GetProperty("readings").EnumerateArray().Single(x=>x.GetProperty("observed_on").GetString()==Day(-20)).GetProperty("id").GetInt64();
            Throws<InvalidOperationException>(()=>ops.AddMeterIndex(w.Manager,R(Day(-20),"1500")));       // the day is taken
            ops.AnnulMeterIndex(w.Admin,new MeterIndexAnnul(w.Pid,wrong,"Valore sbagliato"));ops.AddMeterIndex(w.Manager,R(Day(-20),"1500"));
            using var c=w.Db.Read();
            Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_meter_indexes_v030 WHERE meter_id=@p0",meter)==3&&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_meter_index_annulled_v0412")==2
                &&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='meter_index' AND operation='ANNUL'")==2&&SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_meter_indexes_v030 WHERE id=@p0",foreign)==1,"three readings left, two annulled and logged, the other portfolio untouched");
        });
    }
    private static string Fingerprint(SqliteStore db)
    {
        using var c=db.Read();var sb=new System.Text.StringBuilder();
        foreach(var t in SqliteStore.Rows(c,null,"SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name NOT IN ('fm_security_events') ORDER BY name"))
            sb.Append(t["name"]).Append(':').Append(JsonSerializer.Serialize(SqliteStore.Rows(c,null,$"SELECT * FROM \"{t["name"]}\""))).Append('\n');
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
