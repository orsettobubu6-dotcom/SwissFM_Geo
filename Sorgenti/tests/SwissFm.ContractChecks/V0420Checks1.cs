using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Geo;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.20 · agent M1, the server of the map: the seven themes of every building (one class for each state of each theme, the same numbers
/// as the pages they come from), the GeoJSON file, and the position of a building (set with E/N or lat/lon, every refusal, the journal).
/// </summary>
static class V0420Checks1
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static string Day(int offset)=>DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd",Inv);
    private static int Year=>DateTime.Today.Year;
    private static long Id(object o)=>Tree(o).GetProperty("id").GetInt64();
    private static MapService Map(DiagnosticsChecks.World w)
        =>new(w.Db,new OperationsService(w.Db),new ContractService(w.Db),SwissCrs.ToWgs,SwissCrs.ToLv95);
    private static JsonElement Cell(MapResponse m,long building,string theme)
        =>Tree(m.Buildings.Single(b=>b.Id==building).Themes[theme]);
    private static string Cls(MapResponse m,long building,string theme)=>Cell(m,building,theme).GetProperty("cls").GetString()!;

    /// <summary>A building without coordinates (like «Deposito comunale» of the geo database).</summary>
    private static long Unlocated(DiagnosticsChecks.World w,string name,long portfolio)
    {
        long b=w.Sql("INSERT INTO buildings(name,municipality,canton,source) VALUES(@p0,'Stabio','TI','manual')",name);
        w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",portfolio,b);
        return b;
    }
    /// <summary>A contract that is decided before its end (manual renewal, no notice period): the reminder step depends on the days left.</summary>
    private static long Contract(DiagnosticsChecks.World w,long building,string reference,int endsInDays)
    {
        var ops=new OperationsService(w.Db);
        long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,'2020-01-01',@p2,'doc')",building,reference,Day(endsInDays));
        w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
        ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,"MANUAL","","contratto"));
        return k;
    }
    /// <summary>A verified invoice of this year, reviewed by someone other than who entered it: it counts as spent on the Costi page.</summary>
    private static void Spent(DiagnosticsChecks.World w,long building,long rappen)
    {
        long d=w.Invoice(building,"PUL",$"{Year}-03-15",rappen);
        w.Sql("INSERT INTO fm_document_reviews(document_id,portfolio_id,reviewed_by,review_evidence) VALUES(@p0,@p1,@p2,'test')",d,w.Pid,w.Manager.Id);
    }
    private static void Budget(DiagnosticsChecks.World w,long building,string chf)
    {
        var ops=new OperationsService(w.Db);
        long id=Id(ops.CreateBudget(w.Manager,new BudgetCreate(w.Pid,building,Year,"OPEX",null,chf,"BUDGET")));
        ops.ApproveBudget(w.Admin,new BudgetApprove(w.Pid,id,"APPROVATO"));
    }
    private static void Grade(DiagnosticsChecks.World w,long building,string element,int grade)
        =>new ConditionService(w.Db).Assess(w.Manager,new ConditionAssess(w.Pid,building,null,element,grade,Day(-10),"Tecnico",null,"EV"));
    private static long Rule(DiagnosticsChecks.World w,long point,string privacyNote="")
    {
        var alarms=new AlarmService(w.Db);
        long rule=Id(alarms.AddRule(w.Manager,new AlarmRuleCreate(w.Pid,point,"ALTA"+privacyNote,"GT","15",1,1800,null,"HIGH","PROC","EV")));
        alarms.ActOnRule(w.Admin,new AlarmRuleAction(w.Pid,rule,"APPROVE","REVISIONE"));
        return rule;
    }
    private static void Case(DiagnosticsChecks.World w,long rule)
        =>w.Sql("INSERT INTO fm_alarm_cases_v032(rule_id,raised_at_utc,status,evidence_ref) VALUES(@p0,@p1,'RAISED','test')",rule,DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",Inv));
    private static void Reading(DiagnosticsChecks.World w,long meter,int daysAgo)
        =>w.Sql("INSERT INTO fm_meter_indexes_v030(portfolio_id,meter_id,observed_on,index_milli,evidence_ref,recorded_by) VALUES(@p0,@p1,@p2,100000,'foto',@p3)",w.Pid,meter,Day(-daysAgo),w.Manager.Id);
    private static void Sample(DiagnosticsChecks.World w,long point,int daysAgo)=>SampleAt(w,point,DateTime.UtcNow.AddDays(-daysAgo));
    private static void SampleAt(DiagnosticsChecks.World w,long point,DateTime utc)
        =>w.Sql("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(@p0,@p1,1000,'VALID')",point,utc.ToString("yyyy-MM-ddTHH:mm:ssZ",Inv));
    /// <summary>A contract with dates but without the terms of the notice: the deadline list says «dati mancanti» for it.</summary>
    private static long BareContract(DiagnosticsChecks.World w,long building,string reference,int endsInDays)
    {
        long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,'2020-01-01',@p2,'doc')",building,reference,Day(endsInDays));
        w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
        return k;
    }
    private static Dictionary<string,string> Legend(MapResponse m,string theme)=>m.Themes.Single(t=>t.Key==theme).Legend;
    private static string NodePath()
    {
        foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator).Append("/opt/node22/bin"))
            if(dir.Length>0&&File.Exists(Path.Combine(dir,"node")))return Path.Combine(dir,"node");
        return "";
    }

    /// <summary>The four buildings of the scenario: A (everything wrong), B (everything fine), C (in between), D (nothing at all, no position).</summary>
    private sealed class Scenario
    {
        public long A,B,C,D;
        public Scenario(DiagnosticsChecks.World w)
        {
            A=w.B1;B=w.B2;C=w.Building(104,"Via Quattro 4 · è",w.Pid);D=Unlocated(w,"Deposito (senza posizione)",w.Pid);
            // orders: A one overdue, C one due in three days and one without date, B none open (a closed one does not count)
            w.Order(A,"In ritardo",Day(-20),"OPEN","NORMAL","CORRECTIVE",Day(-3));
            w.Order(C,"Tra tre giorni",Day(-2),"OPEN","NORMAL","CORRECTIVE",Day(3));
            w.Order(C,"Senza data",Day(-2),"IN_PROGRESS");
            w.Order(B,"Chiuso",Day(-30),"CLOSED","NORMAL","CORRECTIVE",Day(-20));
            // contracts: A ends in 3 days (D7), C in 20 (D30), B runs for a long time, D has none
            Contract(w,A,"A-1",3);Contract(w,C,"C-1",20);Contract(w,B,"B-1",400);
            // costs: A spent 1’500 on 1’000 of budget, B 1’234.50 on 5’000, C 300 without budget, D nothing
            Budget(w,A,"1000.00");Spent(w,A,150000);Budget(w,B,"5000.00");Spent(w,B,123450);Spent(w,C,30000);
            // condition: A worst 4 (with a better element), C 3, B 2, D none
            Grade(w,A,"TETTO",4);Grade(w,A,"FACCIATA",2);Grade(w,C,"TETTO",3);Grade(w,B,"TETTO",2);
            // alarms: A a rule and an open case, B a rule without cases, C and D no rule
            long pa=w.Point(A,"A-KW"),pb=w.Point(B,"B-KW");
            Case(w,Rule(w,pa));Rule(w,pb);
            // energy: A a meter never read and a channel that never reported; B a meter read 5 days ago and a channel heard 5 minutes ago;
            // C a meter read 60 days ago and a channel (every 15 minutes) that stopped 10 days ago
            w.Meter(A,"A-EL","electricity","kWh",w.Pid);
            long mb=w.Meter(B,"B-EL","electricity","kWh",w.Pid);Reading(w,mb,5);SampleAt(w,pb,DateTime.UtcNow.AddMinutes(-5));
            long mc=w.Meter(C,"C-EL","water","m3",w.Pid);Reading(w,mc,60);Sample(w,w.Point(C,"C-KW"),10);
        }
    }

    public static void Run(Action<string,Action> check,string root)
    {
        check("MAP v0.4.20: every theme gives each of its classes, with the sentence and the number of the page it comes from",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            var m=map.Build(w.Manager,w.Pid,null);
            Must(m.Year==Year&&m.AsOf==Day(0),"the year and the day are the current ones: "+m.Year+" "+m.AsOf);
            Must(m.Themes.Select(t=>t.Key).SequenceEqual(MapService.ThemeKeys)&&MapService.ThemeKeys.SequenceEqual(new[]{"today","orders","contracts","costs","condition","alarms","energy"}),"seven themes in the agreed order");
            // v0.4.20: a legend holds only the classes its theme can produce (no «non si applica»), in the order CRIT, WARN, OK, NONE
            var possible=new Dictionary<string,string>{["today"]="CRIT,WARN,OK",["orders"]="CRIT,WARN,OK",["contracts"]="CRIT,WARN,OK,NONE",["costs"]="CRIT,WARN,OK,NONE",["condition"]="CRIT,WARN,OK,NONE",["alarms"]="CRIT,OK,NONE",["energy"]="WARN,OK,NONE"};
            Must(m.Themes.All(t=>t.Label.Length>0&&string.Join(",",t.Legend.Keys)==possible[t.Key]&&t.Legend.Values.All(v=>v.Length>0&&!v.Contains("applica",StringComparison.Ordinal))),"label and a legend of the possible classes only: "+string.Join(" / ",m.Themes.Select(t=>t.Key+"="+string.Join(",",t.Legend.Keys))));
            foreach(var b in m.Buildings)foreach(var t in m.Themes)Must(t.Legend.ContainsKey(Tree(b.Themes[t.Key]).GetProperty("cls").GetString()!),$"building {b.Id}, theme {t.Key}: its class is in the legend");
            string L(string theme,string cls)=>Legend(m,theme)[cls];
            Must(L("costs","CRIT")=="Budget superato"&&L("costs","WARN")=="Vicino al limite"&&L("costs","OK")=="Nei limiti"&&L("costs","NONE")=="Senza budget","legend of the costs: the words of the Costi page");
            Must(L("condition","CRIT")=="Grado 5: da risanare"&&L("condition","WARN")=="Grado 4: da tenere d'occhio"&&L("condition","OK")=="Gradi 1–3"&&L("condition","NONE")=="Non valutato","legend of the condition");
            Must(L("contracts","NONE")=="Senza contratti o con dati mancanti"&&L("contracts","CRIT")=="Termine entro 7 giorni"&&L("contracts","WARN")=="Termine entro 90 giorni"&&L("contracts","OK")=="Nessun termine vicino","legend of the contracts");
            Must(m.Buildings.Count==4&&m.Buildings.All(b=>b.Themes.Keys.OrderBy(k=>k,StringComparer.Ordinal).SequenceEqual(MapService.ThemeKeys.OrderBy(k=>k,StringComparer.Ordinal))),"four buildings, seven themes each");

            // a class for each state: theme -> building -> class
            void Expect(string theme,string a,string b,string c,string d)
            {
                foreach(var (id,want) in new[]{(s.A,a),(s.B,b),(s.C,c),(s.D,d)})
                    Must(Cls(m,id,theme)==want,$"{theme}, building {id}: {Cls(m,id,theme)} (wanted {want}): {Cell(m,id,theme)}");
            }
            Expect("today","CRIT","OK","WARN","OK");
            Expect("orders","CRIT","OK","WARN","OK");
            Expect("contracts","CRIT","OK","WARN","NONE");
            Expect("costs","CRIT","OK","NONE","NONE");   // v0.4.20: spent without an approved budget is «Senza budget» (NOBUDGET), as on the page
            Expect("condition","WARN","OK","OK","NONE");   // v0.4.20: the tones of the Stato page: grade 4 amber, 3 not alarming
            Expect("alarms","CRIT","OK","NONE","NONE");
            Expect("energy","WARN","OK","WARN","NONE");
            // the sentences and the numbers
            string T(long b,string t)=>Cell(m,b,t).GetProperty("text").GetString()!;
            int? N(long b,string t)=>Cell(m,b,t).GetProperty("count") is {ValueKind:JsonValueKind.Number} x?x.GetInt32():null;
            Must(T(s.A,"today")=="1 allarme aperto · 1 intervento in ritardo"&&N(s.A,"today")==2,"today A: "+T(s.A,"today"));
            Must(T(s.B,"today")=="Nessuna urgenza"&&N(s.B,"today")==0,"today B: "+T(s.B,"today"));
            Must(T(s.C,"today")=="1 intervento in scadenza entro 7 giorni"&&N(s.C,"today")==1,"today C: "+T(s.C,"today"));
            Must(T(s.A,"orders")=="1 intervento aperto, in ritardo"&&N(s.A,"orders")==1,"orders A: "+T(s.A,"orders"));
            Must(T(s.C,"orders")=="2 interventi aperti, nessuno in ritardo"&&N(s.C,"orders")==2,"orders C: "+T(s.C,"orders"));
            Must(T(s.B,"orders")=="Nessun intervento aperto"&&N(s.B,"orders")==0,"orders B: "+T(s.B,"orders"));
            Must(T(s.A,"contracts")==$"1 termine entro 7 giorni: {DateTime.Today.AddDays(3):dd.MM.yyyy}"&&N(s.A,"contracts")==1,"contracts A: "+T(s.A,"contracts"));
            Must(T(s.C,"contracts")==$"1 termine entro 30 giorni: {DateTime.Today.AddDays(20):dd.MM.yyyy}","contracts C: "+T(s.C,"contracts"));
            Must(T(s.B,"contracts")=="1 contratto in corso, nessun termine entro 90 giorni"&&N(s.B,"contracts")==0,"contracts B: "+T(s.B,"contracts"));
            Must(T(s.D,"contracts")=="Nessun contratto in corso"&&N(s.D,"contracts") is null,"contracts D: "+T(s.D,"contracts"));
            Must(T(s.B,"costs")=="Speso CHF 1’234.50 su CHF 5’000.00 di budget"&&N(s.B,"costs") is null,"costs B: "+T(s.B,"costs"));
            Must(T(s.A,"costs")=="Speso CHF 1’500.00 su CHF 1’000.00 di budget: superato di CHF 500.00","costs A: "+T(s.A,"costs"));
            Must(T(s.C,"costs")=="Speso CHF 300.00, nessun budget approvato","costs C: "+T(s.C,"costs"));
            Must(N(s.A,"condition")==4&&N(s.C,"condition")==3&&N(s.B,"condition")==2&&N(s.D,"condition") is null,"condition: the worst grade in force, not the best");
            Must(T(s.A,"condition")=="Stato di conservazione: grado 4 su 5 (il peggiore fra i componenti valutati)"&&T(s.D,"condition")=="Stato di conservazione non valutato","condition: "+T(s.A,"condition"));
            Must(T(s.A,"alarms")=="1 allarme aperto"&&N(s.A,"alarms")==1&&N(s.B,"alarms")==0&&N(s.C,"alarms") is null,"alarms: "+T(s.A,"alarms"));
            Must(T(s.A,"energy")=="1 canale senza letture · 1 contatore mai letto"&&N(s.A,"energy")==2,"energy A: "+T(s.A,"energy"));
            Must(T(s.C,"energy")=="1 canale non aggiornato · 1 contatore senza letture da più di 45 giorni"&&N(s.C,"energy")==2,"energy C: "+T(s.C,"energy"));
            Must(T(s.B,"energy")=="Letture recenti: 1 contatore e 1 canale di misura"&&N(s.B,"energy")==0,"energy B: "+T(s.B,"energy"));
            Must(m.Unlocated.SequenceEqual(new[]{s.D}),"the building without coordinates is listed apart");
        });

        check("MAP v0.4.20: the class of 'Oggi' is the one of the building status; contracts, costs and condition are those of their own pages",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);var ops=new OperationsService(w.Db);var contracts=new ContractService(w.Db);
            foreach(var who in new[]{w.Manager,w.Analyst,w.Admin})
            {
                var m=map.Build(who,w.Pid,null);
                var status=Tree(ops.BuildingStatus(who,w.Pid)).GetProperty("buildings").EnumerateArray().ToDictionary(x=>x.GetProperty("building_id").GetInt64());
                var board=Tree(ops.CostBoard(who,w.Pid,Year)).GetProperty("buildings").EnumerateArray().ToDictionary(x=>x.GetProperty("id").GetInt64());
                var list=Tree(contracts.List(who,w.Pid,null));
                var all=list.GetProperty("dated").EnumerateArray().Concat(list.GetProperty("insufficient").EnumerateArray()).Concat(list.GetProperty("ended").EnumerateArray()).ToList();
                foreach(var b in m.Buildings)
                {
                    var st=status[b.Id];
                    Must(Cls(m,b.Id,"today")==st.GetProperty("state").GetString(),$"{who.Username}: today = building status, building {b.Id}");
                    Must(Cell(m,b.Id,"today").GetProperty("count").GetInt32()==st.GetProperty("alarms_open").GetInt64()+st.GetProperty("orders_overdue").GetInt64()+st.GetProperty("orders_due_soon").GetInt64(),"today: the number is alarms + overdue + due within 7 days");
                    Must(Cell(m,b.Id,"orders").GetProperty("count").GetInt32()==st.GetProperty("orders_open").GetInt64(),"orders: the number is the open ones of the status");
                    Must(Cell(m,b.Id,"alarms").GetProperty("count") is {ValueKind:JsonValueKind.Number} ac?ac.GetInt32()==st.GetProperty("alarms_open").GetInt64():st.GetProperty("alarms_open").GetInt64()==0,"alarms: the open ones of the status");
                    var grade=st.GetProperty("condition_worst_grade");
                    Must(grade.ValueKind==JsonValueKind.Null?Cls(m,b.Id,"condition")=="NONE":Cell(m,b.Id,"condition").GetProperty("count").GetInt32()==grade.GetInt32(),"condition: the worst grade of the status");
                    // contracts: the reminders of the deadline list, and its critical step (D7) is the critical class
                    var mine=all.Where(k=>k.GetProperty("building_id").GetInt64()==b.Id&&k.GetProperty("alert").ValueKind==JsonValueKind.String).ToList();
                    int shown=Cell(m,b.Id,"contracts").GetProperty("count") is {ValueKind:JsonValueKind.Number} cn?cn.GetInt32():0;
                    Must(shown==mine.Count,$"contracts: {shown} on the map, {mine.Count} reminders in the deadline list, building {b.Id}");
                    if(mine.Count>0)Must(Cls(m,b.Id,"contracts")==(mine.Any(k=>k.GetProperty("alert").GetString()=="D7")?"CRIT":"WARN"),"contracts: D7 is critical, D30 and D90 are a warning");
                    // costs: the amounts of the Costi page, to the rappen
                    board.TryGetValue(b.Id,out var row);
                    long spent=row.ValueKind==JsonValueKind.Undefined?0:(long)Math.Round(row.GetProperty("spent_chf").GetDecimal()*100);
                    string text=Cell(m,b.Id,"costs").GetProperty("text").GetString()!;
                    if(spent>0)Must(text.Contains(MapService.Chf(spent),StringComparison.Ordinal),$"costs: the spent amount of the page ({MapService.Chf(spent)}) is in «{text}»");
                    if(row.ValueKind!=JsonValueKind.Undefined&&row.GetProperty("budget_chf").ValueKind==JsonValueKind.Number)
                    {
                        long budget=(long)Math.Round(row.GetProperty("budget_chf").GetDecimal()*100);
                        Must(text.Contains(MapService.Chf(budget),StringComparison.Ordinal),"costs: the approved budget of the page is in the sentence");
                        Must((spent>budget)==(Cls(m,b.Id,"costs")=="CRIT")&&(row.GetProperty("state").GetString()=="OVER")==(Cls(m,b.Id,"costs")=="CRIT"),"costs: over the budget = the OVER state of the page");
                    }
                }
            }
            // a year with nothing: the same building has no spend and no budget in the year before
            var before=map.Build(w.Manager,w.Pid,Year-1);
            Must(before.Year==Year-1&&before.Buildings.All(b=>Cls(before,b.Id,"costs")=="NONE"),"the year asked is the year of the amounts");
            Throws<ArgumentException>(()=>map.Build(w.Manager,w.Pid,1999));
        });

        check("MAP v0.4.20: portfolios are separate, a read-only user reads but cannot write, a restricted channel is not counted for them",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            w.Order(w.B3,"Altro portafoglio",Day(-9),"OPEN","NORMAL","CORRECTIVE",Day(-2),portfolio:w.Other);
            var m=map.Build(w.Manager,w.Pid,null);
            Must(!m.Buildings.Any(b=>b.Id==w.B3)&&!m.Unlocated.Contains(w.B3),"a building of another portfolio is not on the map");
            Throws<UnauthorizedAccessException>(()=>map.Build(w.Outsider,w.Pid,null));
            Throws<UnauthorizedAccessException>(()=>map.GeoJson(w.Outsider,w.Pid,null));
            var other=map.Build(w.Outsider,w.Other,null);
            Must(other.Buildings.Count==1&&other.Buildings[0].Id==w.B3&&Cls(other,w.B3,"today")=="CRIT","the other portfolio sees only its own building, with its own overdue order");
            Must(map.Build(w.Analyst,w.Pid,null).Buildings.Count==4,"a read-only user reads the whole map");
            // a restricted channel with an open alarm: the manager sees the alarm, the read-only user does not (same rule as the status)
            long secret=w.Point(s.B,"B-RISERVATO","kW","INSTANT","RESTRICTED");Case(w,Rule(w,secret,"R"));
            var mgr=map.Build(w.Manager,w.Pid,null);var ro=map.Build(w.Analyst,w.Pid,null);
            Must(Cls(mgr,s.B,"alarms")=="CRIT"&&Cls(mgr,s.B,"today")=="CRIT","the manager sees the restricted alarm");
            Must(Cls(ro,s.B,"alarms")=="OK"&&Cls(ro,s.B,"today")=="OK","the read-only user does not: "+Cell(ro,s.B,"alarms"));
            var denied=Throws<UnauthorizedAccessException>(()=>map.SetPosition(w.Analyst,new BuildingPositionSet(w.Pid,s.B,2720000,1081000,null,null,"Rilievo")));
            Must(denied.Message.Contains("sola lettura",StringComparison.Ordinal),"the refusal says why: "+denied.Message);
        });

        check("MAP v0.4.20: the GeoJSON file is valid for QGIS (Point, [lon,lat], flat properties, UTF-8, dot decimals) and leaves out what has no position",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            var m=map.Build(w.Manager,w.Pid,null);var (bytes,name)=map.GeoJson(w.Manager,w.Pid,null);
            Must(name==$"swissfm-portafoglio-{w.Pid}-{Day(0)}.geojson","file name: "+name);
            string text=new UTF8Encoding(false,true).GetString(bytes);   // strict UTF-8, throws otherwise
            Must(!text.Contains("\\u00",StringComparison.Ordinal)&&text.Contains("Via Quattro 4 · è",StringComparison.Ordinal)&&text.Contains("CHF 1’234.50",StringComparison.Ordinal),"accents and the CHF apostrophe are written as they are");
            using var doc=JsonDocument.Parse(bytes);var root_=doc.RootElement;
            Must(root_.GetProperty("type").GetString()=="FeatureCollection","FeatureCollection");
            var features=root_.GetProperty("features").EnumerateArray().ToList();
            Must(features.Count==3&&features.Count==m.Buildings.Count(b=>b.Located),"only the three buildings with a position: "+features.Count);
            Must(!features.Any(f=>f.GetProperty("properties").GetProperty("id").GetInt64()==s.D),"the building without a position is not in the file");
            foreach(var f in features)
            {
                var g=f.GetProperty("geometry");var props=f.GetProperty("properties");var b=m.Buildings.Single(x=>x.Id==props.GetProperty("id").GetInt64());
                Must(f.GetProperty("type").GetString()=="Feature"&&g.GetProperty("type").GetString()=="Point","a Point");
                var c=g.GetProperty("coordinates");
                Must(c.GetArrayLength()==2&&c[0].GetDouble()==b.Lon&&c[1].GetDouble()==b.Lat&&c[0].GetDouble() is >5 and <11&&c[1].GetDouble() is >45 and <48,"[lon,lat] in WGS84, in this order: "+c);
                foreach(var p in props.EnumerateObject())
                    Must(p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Null,"property "+p.Name+" is flat, not an object or a list");
                Must(props.GetProperty("e_lv95").GetDouble()==b.E&&props.GetProperty("n_lv95").GetDouble()==b.N&&props.GetProperty("origine_posizione").GetString()==(b.PositionSource=="manual"?"manuale":"registro federale"),"LV95 and origin in Italian");
                foreach(string key in MapService.ThemeKeys)
                {
                    var cell=Tree(b.Themes[key]);
                    Must(props.GetProperty(key+"_classe").GetString()==cell.GetProperty("cls").GetString()&&props.GetProperty(key+"_testo").GetString()==cell.GetProperty("text").GetString(),key+": class and text as on the map");
                    var n=props.GetProperty(key+"_numero");
                    Must(cell.GetProperty("count").ValueKind==JsonValueKind.Null?n.ValueKind==JsonValueKind.Null:n.GetInt32()==cell.GetProperty("count").GetInt32(),key+": number as on the map");
                }
                Must(props.GetProperty("egid").ValueKind is JsonValueKind.Number or JsonValueKind.Null&&props.GetProperty("nome").GetString()==b.Name&&props.GetProperty("comune").GetString()==b.Municipality,"id, name and municipality");
            }
            // the culture of the machine must not matter: dots, never commas, inside the numbers
            var old=CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture=new CultureInfo("it-CH");
                string again=Encoding.UTF8.GetString(map.GeoJson(w.Manager,w.Pid,null).Bytes);
                Must(again==text,"the same file with the Italian-Swiss culture");
            }
            finally{CultureInfo.CurrentCulture=old;}
            // a portfolio without any position gives an empty, valid collection
            using var w2=new World(root);
            using var empty=JsonDocument.Parse(Map(w2).GeoJson(w2.Outsider,w2.Other,null).Bytes);
            Must(empty.RootElement.GetProperty("features").GetArrayLength()==1,"a collection of its own buildings only");
        });

        check("POSITION v0.4.20: set with E/N and with lat/lon, round trip within 1 m, origin «manual», journal with who, before, after and note",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            // the reference point of the formulas: the old observatory of Berne
            var wgs=SwissCrs.ToWgs(2_600_000,1_200_000);var lv=SwissCrs.ToLv95(7.43864,46.95108);
            double Metres(double lat1,double lon1,double lat2,double lon2)=>Math.Sqrt(Math.Pow((lat1-lat2)*111_200,2)+Math.Pow((lon1-lon2)*111_200*Math.Cos(lat1*Math.PI/180),2));
            Must(Metres(wgs.Lat,wgs.Lon,46.95108,7.43864)<1,$"Berne E 2600000 N 1200000 -> {wgs.Lat:0.00000},{wgs.Lon:0.00000}");
            Must(Math.Abs(lv.E-2_600_000)<1&&Math.Abs(lv.N-1_200_000)<1,$"Berne 46.95108 7.43864 -> {lv.E:0.0},{lv.N:0.0}");
            // D has no position: E and N (Stabio)
            Must(!map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.D).Located,"to start with it has none");
            var r1=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.D,2_716_930.0,1_078_900.0,null,null,"  Rilievo del 12.11.2026  ")));
            Must(r1.GetProperty("building_id").GetInt64()==s.D&&r1.GetProperty("e").GetDouble()==2_716_930.0&&r1.GetProperty("n").GetDouble()==1_078_900.0&&r1.GetProperty("position_source").GetString()=="manual","answer: "+r1);
            Must(Metres(r1.GetProperty("lat").GetDouble(),r1.GetProperty("lon").GetDouble(),SwissCrs.ToWgs(2_716_930.0,1_078_900.0).Lat,SwissCrs.ToWgs(2_716_930.0,1_078_900.0).Lon)<1,"lat/lon follow from E/N");
            var m1=map.Build(w.Manager,w.Pid,null);var d=m1.Buildings.Single(b=>b.Id==s.D);
            Must(d.Located&&d.PositionSource=="manual"&&d.E==2_716_930.0&&!m1.Unlocated.Any(),"now on the map, origin manual, no longer listed apart");
            Must(Encoding.UTF8.GetString(map.GeoJson(w.Manager,w.Pid,null).Bytes).Contains($"\"id\":{s.D},",StringComparison.Ordinal),"and in the GeoJSON file");
            // a building that came from the register, corrected with lat/lon
            double lat=45.85,lon=8.94;
            Must(map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.A).PositionSource=="REA","the building of the register says REA");
            var r2=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.A,null,null,lat,lon,"Correzione dal sopralluogo",true)));
            Must(r2.GetProperty("lat").GetDouble()==lat&&r2.GetProperty("lon").GetDouble()==lon&&r2.GetProperty("position_source").GetString()=="manual","answer with lat/lon: "+r2);
            var back=SwissCrs.ToWgs(r2.GetProperty("e").GetDouble(),r2.GetProperty("n").GetDouble());
            Must(Metres(lat,lon,back.Lat,back.Lon)<1,$"lat/lon -> E/N -> lat/lon within 1 m ({Metres(lat,lon,back.Lat,back.Lon):0.000} m)");
            var a=map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.A);
            Must(a.PositionSource=="manual"&&a.Lat==lat&&a.Lon==lon,"a corrected position of the register is manual now (from the last event of position)");
            // the journal: who, when, before, after, note
            using(var c=w.Db.Read())
            {
                var log=SqliteStore.Rows(c,null,"SELECT portfolio_id,resource_id,actor_id,operation,evidence_ref,occurred_at FROM fm_activity_log_v030 WHERE resource_type='building_position' ORDER BY id");
                Must(log.Count==2,"one line per write: "+log.Count);
                string first=(string)log[0]["evidence_ref"]!,second=(string)log[1]["evidence_ref"]!;
                Must(Convert.ToInt64(log[0]["resource_id"],Inv)==s.D&&Convert.ToInt64(log[0]["actor_id"],Inv)==w.Manager.Id&&Convert.ToInt64(log[0]["portfolio_id"],Inv)==w.Pid&&log[0]["occurred_at"] is string,"who, when and for which building");
                Must(Equals(log[0]["operation"],"POSITION_SET")&&Equals(log[1]["operation"],"POSITION_CORRECT"),"the first gives a position, the second corrects one");
                Must(first.Contains("Nota: Rilievo del 12.11.2026",StringComparison.Ordinal)&&first.Contains("Prima: nessuna posizione",StringComparison.Ordinal)&&first.Contains("Dopo: E 2716930.00 N 1078900.00",StringComparison.Ordinal),"journal 1: "+first);
                Must(second.Contains("Nota: Correzione dal sopralluogo",StringComparison.Ordinal)&&second.Contains("Prima: E 2720000.00 N 1081000.00",StringComparison.Ordinal),"journal 2: "+second);
                Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_security_events WHERE event='NET_BUILDING_POSITION'")==2,"and in the security events");
            }
            // a later update from the register takes the coordinates over: the origin is the register again
            w.Sql("""
                CREATE TABLE IF NOT EXISTS fm_registry_changes_v045(
                  id INTEGER PRIMARY KEY, building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE CASCADE,
                  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id), field TEXT NOT NULL, old_value TEXT, new_value TEXT,
                  registry_date TEXT, applied_by INTEGER NOT NULL REFERENCES fm_users(id), applied_at_utc TEXT NOT NULL)
                """);
            w.Sql("INSERT INTO fm_registry_changes_v045(building_id,portfolio_id,field,old_value,new_value,applied_by,applied_at_utc) VALUES(@p0,@p1,'coordinates','x','y',@p2,@p3)",
                s.A,w.Pid,w.Admin.Id,DateTime.UtcNow.AddMinutes(5).ToString("yyyy-MM-ddTHH:mm:ssZ",Inv));
            Must(map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.A).PositionSource=="REA"&&map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.D).PositionSource=="manual","a later register update gives the origin back to the register, for that building only");
        });

        check("POSITION v0.4.20: every refusal has a sentence in Italian and writes nothing",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            long before=w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='building_position'");
            string Refuse<T>(Actor who,BuildingPositionSet r,string expected) where T:Exception
            {
                var ex=Throws<T>(()=>map.SetPosition(who,r));
                Must(ex.Message.Contains(expected,StringComparison.Ordinal),$"«{ex.Message}» should contain «{expected}»");
                Must(ex.Message.Any(ch=>ch==' ')&&!ex.Message.Contains("lv95_e",StringComparison.Ordinal),"a sentence, not a field name");
                return ex.Message;
            }
            const string note="Rilievo";long b=s.D;
            Must(Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_300_000,1_080_000,null,null,note),"fuori dall'area delle coordinate svizzere")
                =="La posizione è fuori dall'area delle coordinate svizzere (E fra 2’485’000 e 2’834’000, N fra 1’075’000 e 1’296’000).","the sentence says what the check does: a rectangle of coordinates (v0.4.21: the one of the web)");
            Refuse<ArgumentException>(w.Manager,new(0,0,null,null,null,null,null),"Indicare il portafoglio");                      // {} or keys written wrongly: the missing data, not «Portafoglio non autorizzato»
            Refuse<ArgumentException>(w.Manager,new(w.Pid,0,2_716_930,1_078_900,null,null,note),"Indicare l'edificio");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_300_000,1_080_000,null,null,note),"fuori dall'area delle coordinate svizzere");           // E too small
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_950_000,1_080_000,null,null,note),"fuori dall'area delle coordinate svizzere");           // E too large
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_720_000,900_000,null,null,note),"fuori dall'area delle coordinate svizzere");             // N too small
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_720_000,1_450_000,null,null,note),"fuori dall'area delle coordinate svizzere");           // N too large
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_720_000,1_400_000,null,null,note),"fuori dall'area delle coordinate svizzere");           // inside the box of E/N, north of the latitudes of the schema
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,null,null,52.5,13.4,note),"fuori dall'area delle coordinate svizzere");                     // Berlin
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,null,null,44.0,8.9,note),"fuori dall'area delle coordinate svizzere");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,null,null,45.85,15.0,note),"fuori dall'area delle coordinate svizzere");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_716_930,1_078_900,45.85,8.94,note),"un solo sistema");                // both systems
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_716_930,null,null,null,note),"sia E sia N");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,null,null,45.85,null,note),"sia la latitudine sia la longitudine");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_716_930,1_078_900,45.85,null,note),"un solo sistema");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,null,null,null,null,note),"Indicare la posizione");
            foreach(string empty in new[]{""," ","   "," \t "})
                Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_716_930,1_078_900,null,null,empty),"Scrivere la nota");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_716_930,1_078_900,null,null,null),"Scrivere la nota");
            Refuse<ArgumentException>(w.Manager,new(w.Pid,b,2_716_930,1_078_900,null,null,new string('x',301)),"Nota troppo lunga");
            Refuse<UnauthorizedAccessException>(w.Analyst,new(w.Pid,b,2_716_930,1_078_900,null,null,note),"sola lettura");
            Refuse<UnauthorizedAccessException>(w.Manager,new(w.Pid,w.B3,2_716_930,1_078_900,null,null,note),"non fa parte di questo portafoglio");   // a building of another portfolio
            Refuse<UnauthorizedAccessException>(w.Manager,new(w.Pid,999_999,2_716_930,1_078_900,null,null,note),"non fa parte di questo portafoglio");  // a building that does not exist
            Refuse<UnauthorizedAccessException>(w.Manager,new(w.Other,w.B3,2_716_930,1_078_900,null,null,note),"Portafoglio non autorizzato");           // someone else's portfolio
            Refuse<UnauthorizedAccessException>(w.Outsider,new(w.Pid,b,2_716_930,1_078_900,null,null,note),"Portafoglio non autorizzato");
            Must(w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='building_position'")==before,"nothing was written by the refused requests");
            Must(w.Count("SELECT COUNT(*) FROM buildings WHERE id=@p0 AND lv95_e IS NULL",b)==1,"and the building still has no position");
            // the edges are accepted: the corners of Switzerland that the schema accepts
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,b,2_485_000,1_075_000,null,null,"Confine ovest",true));
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,b,null,null,47.5,9.5,"Nord-est",true));
        });

        // ------------------------------------------------------------------------------------------------ v0.4.20 fixes after the independent check
        check("MAP v0.4.20 (1) costs: the class is the state of the Costi page (OVER, NEAR, OK, NOBUDGET), the sentence says what is pending, and the rule of the server equals costs-model.ts",()=>
        {
            using var w=new World(root);var map=Map(w);var ops=new OperationsService(w.Db);
            long over=w.B1,ok=w.B2,nobudgetSpent=w.Building(104,"Senza budget con spesa",w.Pid),nobudget=w.Building(105,"Senza budget e senza spesa",w.Pid),near=w.Building(106,"Vicino al limite",w.Pid),wait=w.Building(107,"Fatture in attesa",w.Pid);
            Budget(w,over,"1000.00");Spent(w,over,150000);Budget(w,ok,"5000.00");Spent(w,ok,123450);Spent(w,nobudgetSpent,20000);
            Budget(w,near,"1000.00");Spent(w,near,99000);                       // 99%: near the limit on any day but the last ones of the year
            Budget(w,wait,"2000.00");Spent(w,wait,50000);w.Invoice(wait,"PUL",$"{Year}-04-02",10000);   // one invoice not yet reviewed: pending
            var board=Tree(ops.CostBoard(w.Manager,w.Pid,Year));var rows=board.GetProperty("buildings").EnumerateArray().ToDictionary(x=>x.GetProperty("id").GetInt64());
            var m=map.Build(w.Manager,w.Pid,null);
            var tone=new Dictionary<string,string>{["OVER"]="CRIT",["NEAR"]="WARN",["OK"]="OK",["NOBUDGET"]="NONE"};
            foreach(var b in m.Buildings)
                Must(Cls(m,b.Id,"costs")==tone[rows[b.Id].GetProperty("state").GetString()!],$"building {b.Id}: the map says {Cls(m,b.Id,"costs")}, the page {rows[b.Id].GetProperty("state")}");
            Must(rows[over].GetProperty("state").GetString()=="OVER"&&rows[ok].GetProperty("state").GetString()=="OK"&&rows[nobudgetSpent].GetProperty("state").GetString()=="NOBUDGET"&&rows[nobudget].GetProperty("state").GetString()=="NOBUDGET","the page's own states for the scenario");
            string T(long b)=>Cell(m,b,"costs").GetProperty("text").GetString()!;
            Must(Cls(m,nobudgetSpent,"costs")=="NONE"&&T(nobudgetSpent)=="Speso CHF 200.00, nessun budget approvato","spent without budget is NONE: "+T(nobudgetSpent));
            Must(Cls(m,nobudget,"costs")=="NONE"&&T(nobudget)=="Nessuna spesa e nessun budget approvato","nothing: "+T(nobudget));
            Must(Cls(m,over,"costs")=="CRIT"&&T(over)=="Speso CHF 1’500.00 su CHF 1’000.00 di budget: superato di CHF 500.00","over: "+T(over));
            Must(Cls(m,wait,"costs")=="OK"&&T(wait)=="Speso CHF 500.00 su CHF 2’000.00 di budget; CHF 100.00 in attesa di verifica","pending invoices are said: "+T(wait));
            if(board.GetProperty("year_elapsed_percent").GetDecimal()<98)
                Must(rows[near].GetProperty("state").GetString()=="NEAR"&&Cls(m,near,"costs")=="WARN"&&T(near)=="Speso CHF 990.00 su CHF 1’000.00 di budget: vicino al limite","near the limit: "+T(near));
            // the same rule in the server (OperationsService.CostState) and in the page (costState of costs-model.ts), on the same cases and on this board
            string node=NodePath();
            if(node.Length>0)
            {
                var cases=new List<object[]>();
                foreach(long? budget in new long?[]{null,0,1000,100_000,123_456})foreach(long spent in new long[]{0,1,500,849,850,851,900,999,1000,1001,5000,84_999,85_000,85_001})
                    foreach(double? elapsed in new double?[]{null,0,50,84.9,85,90.4,99.9,100})cases.Add(new object[]{budget!,spent,elapsed!});
                var boardRows=board.GetProperty("buildings").EnumerateArray().Select(x=>new object[]{x.GetProperty("budget_chf").ValueKind==JsonValueKind.Null?null!:x.GetProperty("budget_chf").GetDecimal(),x.GetProperty("spent_chf").GetDecimal()}).ToList();
                var input=JsonSerializer.Serialize(new{cases,board=new{year=board.GetProperty("year").GetInt32(),as_of=board.GetProperty("as_of").GetString(),year_elapsed_percent=board.GetProperty("year_elapsed_percent").GetDecimal(),rows=boardRows}});
                string script="import fs from 'node:fs';const m=await import(process.env.COSTS_MODEL);const i=JSON.parse(fs.readFileSync(0,'utf8'));"
                    +"const a=i.cases.map(([b,s,e])=>m.costState(b,s,e));const e=m.elapsedShare(i.board);const r=i.board.rows.map(([b,s])=>m.costState(b,s,e));"
                    +"process.stdout.write(JSON.stringify({a,r}));";
                var psi=new ProcessStartInfo(node){RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
                foreach(string a in new[]{"--experimental-strip-types","--input-type=module","-e",script})psi.ArgumentList.Add(a);
                psi.Environment["COSTS_MODEL"]=new Uri(Path.Combine(root,"web","src","costs-model.ts")).AbsoluteUri;
                using var proc=Process.Start(psi)!;proc.StandardInput.Write(input);proc.StandardInput.Close();
                string outText=proc.StandardOutput.ReadToEnd();proc.StandardError.ReadToEnd();proc.WaitForExit(60_000);
                Must(proc.ExitCode==0,"node ran costs-model.ts");
                using var res=JsonDocument.Parse(outText);var page=res.RootElement.GetProperty("a").EnumerateArray().Select(x=>x.GetString()).ToList();
                Must(page.Count==cases.Count,"one answer per case");
                for(int k=0;k<cases.Count;k++)
                {
                    long? budget=cases[k][0] as long?;long spent=(long)cases[k][1];double? elapsed=cases[k][2] as double?;
                    string server=OperationsService.CostState(budget,spent,elapsed is not null,(decimal)(elapsed??0));
                    Must(server==page[k],$"budget {budget?.ToString()??"none"}, spent {spent}, year gone {elapsed?.ToString()??"not the current year"}: the server says {server}, the page {page[k]}");
                }
                var rowStates=res.RootElement.GetProperty("r").EnumerateArray().Select(x=>x.GetString()).ToList();
                var serverStates=board.GetProperty("buildings").EnumerateArray().Select(x=>x.GetProperty("state").GetString()).ToList();
                Must(rowStates.SequenceEqual(serverStates),"the states of the board the server sent equal the ones the page computes from the same numbers: "+string.Join(",",rowStates)+" / "+string.Join(",",serverStates));
            }
        });

        check("MAP v0.4.20 (2) condition: grade 5 red, 4 amber, 1–3 not alarming, not assessed grey; the sentence of the Stato page",()=>
        {
            using var w=new World(root);var map=Map(w);
            var byGrade=new Dictionary<int,long>();
            for(int g=1;g<=5;g++){byGrade[g]=w.Building(120+g,"Grado "+g,w.Pid);Grade(w,byGrade[g],"TETTO",g);}
            long none=w.Building(130,"Non valutato",w.Pid);
            var m=map.Build(w.Manager,w.Pid,null);
            var want=new Dictionary<int,string>{[1]="OK",[2]="OK",[3]="OK",[4]="WARN",[5]="CRIT"};
            foreach(var (g,id) in byGrade)
            {
                Must(Cls(m,id,"condition")==want[g],$"grade {g}: {Cls(m,id,"condition")}");
                Must(Cell(m,id,"condition").GetProperty("text").GetString()==$"Stato di conservazione: grado {g} su 5 (il peggiore fra i componenti valutati)"&&Cell(m,id,"condition").GetProperty("count").GetInt32()==g,$"grade {g}: the sentence");
            }
            Must(Cls(m,none,"condition")=="NONE"&&Cell(m,none,"condition").GetProperty("count").ValueKind==JsonValueKind.Null,"not assessed");
        });

        check("MAP v0.4.20 (3) energy: a channel is «non aggiornato» by its own sampling interval (as the telemetry sheet says), a meter never read says «mai letto»",()=>
        {
            using var w=new World(root);var map=Map(w);var tel=new TelemetryService(w.Db);
            long x=w.Building(140,"Energia",w.Pid),y=w.Building(141,"Energia tutto bene",w.Pid);
            // channels (every 15 minutes): stale since 10 days, alive, never heard; a meter read 60 days ago, one never read
            Sample(w,w.Point(x,"X-FERMO"),10);SampleAt(w,w.Point(x,"X-VIVO"),DateTime.UtcNow.AddMinutes(-3));w.Point(x,"X-MAI");
            Reading(w,w.Meter(x,"X-M1","electricity","kWh",w.Pid),60);w.Meter(x,"X-M2","water","m3",w.Pid);
            SampleAt(w,w.Point(y,"Y-VIVO"),DateTime.UtcNow.AddMinutes(-2));Reading(w,w.Meter(y,"Y-M1","electricity","kWh",w.Pid),3);
            var m=map.Build(w.Manager,w.Pid,null);
            var sheet=Tree(tel.Building(w.Manager,w.Pid,x)).GetProperty("points").EnumerateArray().ToDictionary(p=>p.GetProperty("channel_code").GetString()!,p=>p.GetProperty("data_state").GetString()!);
            Must(sheet["X-FERMO"]=="STALE"&&sheet["X-VIVO"]=="VALID"&&sheet["X-MAI"]=="UNAVAILABLE","the telemetry sheet: "+string.Join(",",sheet.Select(k=>k.Key+"="+k.Value)));
            Must(Cls(m,x,"energy")=="WARN"&&Cell(m,x,"energy").GetProperty("count").GetInt32()==4,"four things are wrong in X");
            string text=Cell(m,x,"energy").GetProperty("text").GetString()!;
            Must(text=="1 canale non aggiornato · 1 canale senza letture · 1 contatore senza letture da più di 45 giorni · 1 contatore mai letto","the sentence: "+text);
            Must(Cls(m,y,"energy")=="OK"&&Cell(m,y,"energy").GetProperty("text").GetString()=="Letture recenti: 1 contatore e 1 canale di misura","a building where everything is recent");
            // for every channel of every building the map agrees with the sheet: the number of stale and empty ones
            foreach(var b in new[]{x,y})
            {
                var states=Tree(tel.Building(w.Manager,w.Pid,b)).GetProperty("points").EnumerateArray().Select(p=>p.GetProperty("data_state").GetString()).ToList();
                int bad=states.Count(t=>t is "STALE" or "UNAVAILABLE");
                string t2=Cell(m,b,"energy").GetProperty("text").GetString()!;
                Must((bad>0)==(t2.Contains("canal",StringComparison.Ordinal)&&!t2.StartsWith("Letture recenti",StringComparison.Ordinal))||bad==0&&t2.StartsWith("Letture recenti",StringComparison.Ordinal),$"building {b}: {bad} channels to report, sentence «{t2}»");
            }
        });

        check("MAP v0.4.20 (4) contracts: running contracts with missing data are never «nessun termine vicino»; the sentence counts the urgent terms",()=>
        {
            using var w=new World(root);var map=Map(w);
            long onlyGap=w.Building(150,"Solo dati mancanti",w.Pid),termAndGap=w.Building(151,"Termine e dati mancanti",w.Pid),many=w.Building(152,"Molti termini",w.Pid),fine=w.Building(153,"Tutto in ordine",w.Pid);
            Contract(w,onlyGap,"G-1",400);BareContract(w,onlyGap,"G-2",400);                    // 2 running: one far away, one without data
            Contract(w,termAndGap,"T-1",3);BareContract(w,termAndGap,"T-2",300);                 // a term in 3 days, and one without data
            Contract(w,many,"M-1",3);Contract(w,many,"M-2",20);Contract(w,many,"M-3",45);Contract(w,many,"M-4",80);   // 4 terms within 90 days, one within 7
            Contract(w,fine,"F-1",400);
            var m=map.Build(w.Manager,w.Pid,null);
            string T(long b)=>Cell(m,b,"contracts").GetProperty("text").GetString()!;
            var list=Tree(new ContractService(w.Db).List(w.Manager,w.Pid,null));
            Must(list.GetProperty("insufficient").GetArrayLength()==2,"the deadline list says «dati mancanti» for the two bare contracts");
            Must(Cls(m,onlyGap,"contracts")=="NONE"&&T(onlyGap)=="2 contratti in corso; per 1 mancano i dati per calcolare il termine","gap only: "+Cls(m,onlyGap,"contracts")+" "+T(onlyGap));
            Must(Cls(m,termAndGap,"contracts")=="CRIT"&&T(termAndGap)==$"1 termine entro 7 giorni: {DateTime.Today.AddDays(3):dd.MM.yyyy}; per 1 mancano i dati","term and gap: "+T(termAndGap));
            Must(Cls(m,many,"contracts")=="CRIT"&&T(many)==$"4 termini entro 90 giorni, 1 entro 7 giorni: il più vicino il {DateTime.Today.AddDays(3):dd.MM.yyyy}"&&Cell(m,many,"contracts").GetProperty("count").GetInt32()==4,"urgent terms are counted: "+T(many));
            Must(Cls(m,fine,"contracts")=="OK"&&T(fine)=="1 contratto in corso, nessun termine entro 90 giorni","a building with all data stays OK");
        });

        check("POSITION v0.4.20 (6) a building shared by two portfolios: the number of the others on the map, the answer, and a line in the journal of each one (without names)",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",w.Other,s.B);   // B is in both
            Must(map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.B).SharedPortfolios==1&&map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.A).SharedPortfolios==0,"1 other portfolio for B, none for A");
            Must(map.Build(w.Outsider,w.Other,null).Buildings.Single(b=>b.Id==s.B).SharedPortfolios==1,"and the other portfolio sees 1 as well");
            var json=JsonSerializer.Serialize(map.Build(w.Manager,w.Pid,null));
            Must(!json.Contains("Altro",StringComparison.Ordinal),"the map has a number, never the name of the other portfolio");
            var answer=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.B,2_720_300.0,1_081_100.0,null,null,"Rilievo del 12.11.2026")));
            Must(answer.GetProperty("shared_portfolios").GetInt32()==1,"the answer says that 1 other portfolio holds it: "+answer);
            var unshared=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.A,2_720_300.0,1_081_100.0,null,null,"Rilievo del 12.11.2026")));
            Must(unshared.GetProperty("shared_portfolios").GetInt32()==0,"0 for a building of one portfolio only");
            using var c=w.Db.Read();
            var rows=SqliteStore.Rows(c,null,"SELECT portfolio_id,evidence_ref FROM fm_activity_log_v030 WHERE resource_type='building_position' AND resource_id=@p0 ORDER BY id",s.B);
            Must(rows.Count==2&&Convert.ToInt64(rows[0]["portfolio_id"],Inv)==w.Pid&&Convert.ToInt64(rows[1]["portfolio_id"],Inv)==w.Other,"one line for this portfolio and one for the other");
            string mine=(string)rows[0]["evidence_ref"]!,theirs=(string)rows[1]["evidence_ref"]!;
            Must(!mine.Contains("posizione cambiata",StringComparison.Ordinal)&&theirs.Contains("(posizione cambiata da un altro portafoglio)",StringComparison.Ordinal)&&theirs.Contains("Nota: Rilievo del 12.11.2026",StringComparison.Ordinal),"the other line says it came from another portfolio: "+theirs);
            Must(!theirs.Contains("Diagnostica",StringComparison.Ordinal)&&!theirs.Contains("Altro",StringComparison.Ordinal),"without the name of any portfolio");
            Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='building_position' AND resource_id=@p0",s.A)==1,"a building of one portfolio: one line");
            var theirHistory=Tree(map.Positions(w.Outsider,w.Other,s.B));var first=theirHistory.GetProperty("history")[0];
            Must(first.GetProperty("by").GetString()=="un altro portafoglio"&&first.GetProperty("after").GetProperty("e").GetDouble()==2_720_300.0,"the other portfolio reads the change, without who made it: "+first);
        });

        check("POSITION v0.4.20 (7) history: GET positions (latest first, «Prima» always complete, old text lines read), and a return to the previous position is an ordinary POST",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            // a building with only lat/lon, as some registry rows have
            long ll=w.Sql("INSERT INTO buildings(name,municipality,canton,lat,lon,source) VALUES('Solo lat e lon','Stabio','TI',45.85,8.94,'REA')");
            w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",w.Pid,ll);
            var move1=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,ll,2_716_990.0,1_078_990.0,null,null,"Primo rilievo")));
            var move2=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,ll,2_717_050.0,1_079_000.0,null,null,"Secondo rilievo")));
            var h=Tree(map.Positions(w.Analyst,w.Pid,ll));   // a read-only user reads it
            Must(h.GetProperty("building_id").GetInt64()==ll,"building_id");
            var cur=h.GetProperty("current");
            Must(cur.GetProperty("e").GetDouble()==2_717_050.0&&cur.GetProperty("n").GetDouble()==1_079_000.0&&cur.GetProperty("position_source").GetString()=="manual"&&cur.GetProperty("lat").ValueKind==JsonValueKind.Number&&cur.GetProperty("lon").ValueKind==JsonValueKind.Number,"current: "+cur);
            var hist=h.GetProperty("history").EnumerateArray().ToList();
            Must(hist.Count==2&&hist[0].GetProperty("note").GetString()=="Secondo rilievo"&&hist[1].GetProperty("note").GetString()=="Primo rilievo","latest first: "+hist.Count);
            Must(System.Text.RegularExpressions.Regex.IsMatch(hist[0].GetProperty("at").GetString()!,@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$")&&hist[0].GetProperty("by").GetString()=="anna","at and by: "+hist[0]);
            foreach(string part in new[]{"e","n","lat","lon"})
                Must(hist[1].GetProperty("before").GetProperty(part).ValueKind==JsonValueKind.Number,"«Prima» is complete even for a building that had only lat/lon: "+part);
            Must(Math.Abs(hist[1].GetProperty("before").GetProperty("lat").GetDouble()-45.85)<1e-6&&Math.Abs(hist[1].GetProperty("before").GetProperty("lon").GetDouble()-8.94)<1e-6&&hist[1].GetProperty("before").GetProperty("e").GetDouble()>2_700_000,"the lat/lon it had, and E/N computed from them");
            Must(hist[0].GetProperty("before").GetProperty("e").GetDouble()==hist[1].GetProperty("after").GetProperty("e").GetDouble()&&hist[0].GetProperty("after").GetProperty("n").GetDouble()==1_079_000.0,"before of the last = after of the one before");
            // back to the previous position: an ordinary POST with the values of «before»
            var b0=hist[0].GetProperty("before");
            var back=Tree(map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,ll,b0.GetProperty("e").GetDouble(),b0.GetProperty("n").GetDouble(),null,null,"Ritorno alla posizione precedente")));
            Must(back.GetProperty("e").GetDouble()==2_716_990.0&&back.GetProperty("n").GetDouble()==1_078_990.0,"back to the previous position: "+back);
            Must(Tree(map.Positions(w.Manager,w.Pid,ll)).GetProperty("history").GetArrayLength()==3,"and the return is in the history too");
            // a line in the old text format (v0.4.20 before this fix) is read as well
            w.Sql("INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref) VALUES(@p0,'building_position',@p1,@p2,'POSITION_CORRECT',@p3)",
                w.Pid,s.B,w.Manager.Id,"Nota: Vecchia riga · Prima: E 2719000.00 N 1080000.00 · Dopo: E 2720000.00 N 1081000.00 (lat 45.8700000, lon 8.9800000)");
            var old=Tree(map.Positions(w.Manager,w.Pid,s.B)).GetProperty("history")[0];
            Must(old.GetProperty("note").GetString()=="Vecchia riga"&&old.GetProperty("before").GetProperty("e").GetDouble()==2_719_000.0&&old.GetProperty("before").GetProperty("lat").ValueKind==JsonValueKind.Number&&old.GetProperty("after").GetProperty("lat").GetDouble()==45.87,"old line: "+old);
            // a building without position: current is null, history empty; permissions as for the map
            var none=Tree(map.Positions(w.Manager,w.Pid,s.D));
            Must(none.GetProperty("current").ValueKind==JsonValueKind.Null&&none.GetProperty("history").GetArrayLength()==0,"unlocated building: "+none);
            Throws<UnauthorizedAccessException>(()=>map.Positions(w.Outsider,w.Pid,s.A));
            Throws<UnauthorizedAccessException>(()=>map.Positions(w.Manager,w.Pid,w.B3));   // a building of another portfolio
        });

        check("POSITION v0.4.20 (8) the check is a rectangle and says so; a position far from the portfolio (20 km) or from the register (2 km) needs confirm_far (409)",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            // (v0.4.21: expectation changed on purpose, Milan -> Zurich) all buildings of the scenario stand at E 2720000 N 1081000 (Mendrisio); D has no position yet
            var far=Throws<InvalidOperationException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.D,2_720_000.0,1_168_000.0,null,null,"Rilievo")));
            Must(far.Message=="La posizione dista 87 km dall'edificio più vicino del portafoglio: controllare le coordinate e confermare.","the sentence: "+far.Message);
            Throws<InvalidOperationException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.D,2_720_000.0,1_168_000.0,null,null,"Rilievo",false)));
            Must(w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='building_position'")==0&&w.Count("SELECT COUNT(*) FROM buildings WHERE id=@p0 AND lv95_e IS NULL",s.D)==1,"nothing was written");
            // v0.4.21: Milan no longer passes the rectangle (the web's one: latitude from 45.8); Zurich does, so it is the distance that stops it
            Throws<ArgumentException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.D,null,null,45.4642,9.19,"Rilievo")));
            var zurich=Throws<InvalidOperationException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.D,null,null,47.3769,8.5417,"Rilievo")));
            Must(zurich.Message.Contains("dall'edificio più vicino del portafoglio",StringComparison.Ordinal),"Zurich: "+zurich.Message);
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.D,2_720_000.0,1_168_000.0,null,null,"Rilievo confermato",true));
            Must(map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.D).E==2_720_000.0,"confirmed: it is written");
            // near the others: no question
            long near=Unlocated(w,"Vicino",w.Pid);
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,near,2_725_000.0,1_085_000.0,null,null,"Rilievo"));
            // from the register: A came from it (E 2720000 N 1081000); 3 km away needs the confirmation, 1 km does not
            var reg=Throws<InvalidOperationException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.A,2_723_000.0,1_081_000.0,null,null,"Correzione")));
            Must(reg.Message=="La posizione dista 3.0 km da quella del registro federale: controllare le coordinate e confermare.","registry: "+reg.Message);
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.A,2_723_000.0,1_081_000.0,null,null,"Correzione",true));
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.A,2_720_900.0,1_081_000.0,null,null,"Seconda correzione"));   // 0.9 km from the register: accepted
            Throws<InvalidOperationException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.A,2_723_100.0,1_081_000.0,null,null,"Terza correzione")));   // the register stays the reference
            // a portfolio with a single building: nothing to compare with
            map.SetPosition(w.Outsider,new BuildingPositionSet(w.Other,w.B3,2_600_000.0,1_200_000.0,null,null,"Rilievo",true));
            long alone=w.Sql("INSERT INTO buildings(name,municipality,canton,source) VALUES('Da solo','Stabio','TI','manual')");
            w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",w.Other,alone);
            map.SetPosition(w.Outsider,new BuildingPositionSet(w.Other,alone,2_700_000.0,1_100_000.0,null,null,"Rilievo",true));
        });

        check("POSITION v0.4.20 (9) minor points: GeoJSON origin in Italian, the same POST twice writes one line, the building sheet says «manual» after a manual position",()=>
        {
            using var w=new World(root);var s=new Scenario(w);var map=Map(w);
            Must(Encoding.UTF8.GetString(map.GeoJson(w.Manager,w.Pid,null).Bytes).Contains("\"origine_posizione\":\"registro federale\"",StringComparison.Ordinal),"the register, in Italian");
            var req=new BuildingPositionSet(w.Pid,s.D,2_716_930.0,1_078_900.0,null,null,"Rilievo del 12.11.2026");
            var first=Tree(map.SetPosition(w.Manager,req));var second=Tree(map.SetPosition(w.Manager,req));
            Must(first.ToString()==second.ToString(),"the same answer the second time");
            Must(w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='building_position' AND resource_id=@p0",s.D)==1&&w.Count("SELECT COUNT(*) FROM fm_security_events WHERE event='NET_BUILDING_POSITION'")==1,"one line of the journal for the same values twice");
            // the same values for a building that still comes from the register make it manual (that is a decision, so it is written)
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.B,2_720_000.0,1_081_000.0,null,null,"Confermata sul posto"));
            Must(map.Build(w.Manager,w.Pid,null).Buildings.Single(b=>b.Id==s.B).PositionSource=="manual","confirming a register position makes it manual");
            Must(w.Count("SELECT COUNT(*) FROM fm_activity_log_v030 WHERE resource_type='building_position' AND resource_id=@p0",s.B)==1,"and it is written once");
            // the building sheet
            var sheet=Tree(new PortfolioService(w.Db).Management(w.Manager,w.Pid,s.C,Year));
            Must(sheet.GetProperty("position_source").GetString()=="REA"&&sheet.GetProperty("building").GetProperty("source").GetString()=="REA","a register position says REA: "+sheet.GetProperty("position_source"));
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,s.C,2_720_500.0,1_081_000.0,null,null,"Rilievo"));
            var after=Tree(new PortfolioService(w.Db).Management(w.Manager,w.Pid,s.C,Year));
            Must(after.GetProperty("position_source").GetString()=="manual"&&after.GetProperty("building").GetProperty("position_source").GetString()=="manual"&&after.GetProperty("building").GetProperty("source").GetString()=="REA","after a manual position: manual, and `source` is still there");
            Must(Tree(new PortfolioService(w.Db).Management(w.Manager,w.Pid,s.D,Year)).GetProperty("position_source").GetString()=="manual","a building positioned by hand");
        });

        check("MAP v0.4.20: 500 buildings are read in one pass",()=>
        {
            using var w=new World(root);var map=Map(w);
            w.Db.Transaction<object?>((c,tx)=>
            {
                for(int i=0;i<500;i++)
                {
                    long b=SqliteStore.Execute(c,tx,"INSERT INTO buildings(egid,name,municipality,canton,lv95_e,lv95_n,lat,lon,source) VALUES(@p0,@p1,'Mendrisio','TI',@p2,@p3,45.87,8.98,'REA')",1_000_000+i,"Edificio "+i,2_720_000.0+i,1_081_000.0+i);
                    SqliteStore.Execute(c,tx,"INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",w.Pid,b);
                }
                return null;
            });
            var watch=Stopwatch.StartNew();var m=map.Build(w.Manager,w.Pid,null);var file=map.GeoJson(w.Manager,w.Pid,null);watch.Stop();
            Must(m.Buildings.Count==502&&m.Buildings.Count(b=>b.Located)==502&&file.Bytes.Length>400_000,"502 buildings, all located: "+m.Buildings.Count);
            Must(watch.Elapsed.TotalSeconds<10,$"the map and the file together took {watch.Elapsed.TotalSeconds:0.0} s");
        });
    }
}
