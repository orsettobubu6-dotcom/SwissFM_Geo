using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.26 · agent S26, server side of «aggiungi edifici»: a building already in the database is added without the register,
/// the add is idempotent, the entry date is checked, and egid-status says what the search results need to know.
/// </summary>
static class V0426Checks1
{
    private static string Today=>DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static string Day(int offset)=>DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private const string Key="add-key-000000000001";
    private static string Hash(string body)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    private static JsonElement Add(DiagnosticsChecks.World w,Actor who,long pid,long egid,string? from=null,string key=Key,string body="x",NewBuildingFacts? facts=null)
        =>Tree(new FacilityService(w.Db).AddBuilding(who,new BuildingAdd(pid,egid,null,from,null),key,Hash(body),facts));
    private static NewBuildingFacts Facts(string? municipality="Chiasso")=>new("Via Registro 9",municipality,"TI",1995,320.0,2723000.0,1078000.0,9.03,45.83,"2026-11-01","ENTRANCE");

    public static void Run(Action<string,Action> check,string root)
    {
        check("v0.4.26 known building: added to another portfolio with no register data, saved name and position kept, shared=true",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            var r=Add(w,w.Admin,w.Pid,103);
            Must(!r.GetProperty("created").GetBoolean(),"created must be false for a known building");
            Must(r.GetProperty("shared").GetBoolean(),"B3 is in another portfolio: shared");
            Must(r.GetProperty("name").GetString()=="Via Tre 3","saved name reused: "+r.GetProperty("name"));
            Must(r.GetProperty("building_id").GetInt64()==w.B3,"same building row");
            Must(r.GetProperty("located").GetBoolean(),"saved position reused");
            Must(w.Count("SELECT count(*) FROM buildings WHERE egid=103")==1,"no second building row");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B3)==1,"one new membership");
        });
        check("v0.4.26 known building: the register's values never overwrite the saved ones, even when the caller has them",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            var r=Add(w,w.Admin,w.Pid,103,facts:Facts());
            Must(!r.GetProperty("created").GetBoolean()&&r.GetProperty("name").GetString()=="Via Tre 3","saved name kept: "+r.GetProperty("name"));
            Must(w.Count("SELECT count(*) FROM buildings WHERE egid=103 AND name='Via Tre 3' AND municipality='Mendrisio' AND lv95_e=2720000.0 AND construction_year=1980")==1,"building row untouched");
        });
        check("v0.4.26 new building: created from the register facts, shared=false; no Comune from the register: refused with the old sentence (502)",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            Throws<InvalidOperationException>(()=>Add(w,w.Admin,w.Pid,555,facts:null));   // unknown and nothing from the register: nothing invented
            var ex=Throws<RegistryDataException>(()=>Add(w,w.Admin,w.Pid,555,key:"add-key-000000000002",facts:Facts(null)));
            Must(ex.Status==502&&ex.Message=="Il registro federale non indica il Comune di questo edificio: non è stato aggiunto","sentence: "+ex.Message);
            Throws<RegistryDataException>(()=>Add(w,w.Admin,w.Pid,555,key:"add-key-000000000003",facts:Facts("  ")));
            Must(w.Count("SELECT count(*) FROM buildings WHERE egid=555")==0,"nothing written on refusal");
            var r=Add(w,w.Admin,w.Pid,555,key:"add-key-000000000004",facts:Facts());
            Must(r.GetProperty("created").GetBoolean()&&!r.GetProperty("shared").GetBoolean(),"created, not shared");
            Must(r.GetProperty("name").GetString()=="Via Registro 9"&&r.GetProperty("located").GetBoolean()&&r.GetProperty("coordinate_source").GetString()=="ENTRANCE","answer shape: "+r);
            Must(w.Count("SELECT count(*) FROM buildings WHERE egid=555 AND municipality='Chiasso' AND canton='TI'")==1,"register values stored");
        });
        check("v0.4.26 AddNeedsRegistry: only an unknown EGID needs the register; a known one, or a repeated request, does not",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            Must(fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,777,null,null,null),Key,Hash("x")),"unknown EGID needs the register");
            Must(!fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,103,null,null,null),Key,Hash("x")),"known EGID: no register");
            Must(!fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,101,null,null,null),Key,Hash("x")),"known and already in the portfolio: no register (the 409 comes from the add)");
            Add(w,w.Admin,w.Pid,777,key:"add-key-000000000009",facts:Facts());
            Must(!fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,777,null,null,null),"add-key-000000000009",Hash("x")),"answered request repeated: no register");
            Throws<InvalidOperationException>(()=>fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,777,null,null,null),"add-key-000000000009",Hash("other")));
            Throws<KeyNotFoundException>(()=>fm.AddNeedsRegistry(w.Admin,new BuildingAdd(987654,777,null,null,null),Key,Hash("x")));
            Throws<ArgumentException>(()=>fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,0,null,null,null),Key,Hash("x")));
            Throws<ArgumentException>(()=>fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,777,null,Day(3),null),Key,Hash("x")));
            Throws<ArgumentException>(()=>fm.AddNeedsRegistry(w.Admin,new BuildingAdd(w.Pid,777,null,null,null),"short",Hash("x")));
        });
        check("v0.4.26 already in the portfolio: 409 sentence as today; after an exit (valid_to in the past) the building can come back",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            var ex=Throws<InvalidOperationException>(()=>Add(w,w.Admin,w.Pid,101));
            Must(ex.Message=="L'edificio è già in questo portafoglio","sentence: "+ex.Message);
            w.Sql("UPDATE portfolio_buildings SET valid_to='2021-12-31' WHERE building_id=@p0",w.B1);
            var r=Add(w,w.Admin,w.Pid,101,from:"2023-01-01",key:"add-key-000000000005");
            Must(!r.GetProperty("created").GetBoolean()&&!r.GetProperty("shared").GetBoolean(),"re-entry of a known building, in no other portfolio");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B1)==2,"new membership next to the closed one");
        });
        check("v0.4.26 shared: a membership of another portfolio closed in the past does not make the building shared",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            w.Sql("UPDATE portfolio_buildings SET valid_to='2022-12-31' WHERE building_id=@p0",w.B3);
            Must(!Add(w,w.Admin,w.Pid,103).GetProperty("shared").GetBoolean(),"closed elsewhere: not shared");
        });
        check("v0.4.26 entry date: tomorrow and dates before the floor refused with the SetMembershipStart sentences; today, 2000-01-01 and no date accepted",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            const string sentence="Data d'ingresso: non nel futuro e non prima del 2000";
            Must(Throws<ArgumentException>(()=>Add(w,w.Admin,w.Pid,103,from:Day(1))).Message==sentence,"tomorrow");
            // Before 2000 the shared date parser answers first (DomainRules.Date), in SetMembershipStart as here: the sentences must be the same.
            foreach(var old in new[]{"1899-12-31","1900-01-01","1999-12-31"})
            {
                string expected=Throws<ArgumentException>(()=>new FacilityService(w.Db).SetMembershipStart(w.Admin,new MembershipStart(w.Pid,w.B1,old,null))).Message;
                Must(Throws<ArgumentException>(()=>Add(w,w.Admin,w.Pid,103,from:old)).Message==expected,old+" refused like SetMembershipStart: "+expected);
            }
            Must(Throws<ArgumentException>(()=>Add(w,w.Admin,w.Pid,103,from:DateTime.Today.AddYears(5).ToString("yyyy-MM-dd"))).Message==sentence,"five years ahead");
            Throws<ArgumentException>(()=>Add(w,w.Admin,w.Pid,103,from:"non è una data"));
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B3)==0,"nothing written by the refusals");
            Must(Add(w,w.Admin,w.Pid,103,from:"2000-01-01",key:"add-key-000000000006").GetProperty("created").ValueKind==JsonValueKind.False,"2000-01-01 accepted");
            Add(w,w.Admin,w.Other,101,from:Today,key:"add-key-000000000007");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND valid_from=@p2",w.Other,w.B1,Today)==1,"today accepted");
            Add(w,w.Admin,w.Other,102,key:"add-key-000000000008");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND valid_from=@p2",w.Other,w.B2,DateTime.Today.Year+"-01-01")==1,"default 1 January of this year");
        });
        check("v0.4.26 idempotency: same key and body, same answer and one membership; same key, other body, refused; key per user; key length 16-96",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            var first=Add(w,w.Admin,w.Pid,103,body:"corpo");
            var again=Add(w,w.Admin,w.Pid,103,body:"corpo");
            Must(first.GetRawText()==again.GetRawText(),"same answer: "+first+" vs "+again);
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B3)==1,"one membership after the repeat");
            Must(w.Count("SELECT count(*) FROM fm_idempotency WHERE action='add-building'")==1,"one stored key");
            Throws<InvalidOperationException>(()=>Add(w,w.Admin,w.Pid,103,body:"altro corpo"));
            var other=Throws<InvalidOperationException>(()=>Add(w,w.Admin,w.Pid,103,key:"add-key-000000000010",body:"corpo"));
            Must(other.Message=="L'edificio è già in questo portafoglio","a new key on the same building is the plain 409: "+other.Message);
            Throws<ArgumentException>(()=>Add(w,w.Admin,w.Pid,102,key:"corta"));
            Throws<ArgumentException>(()=>Add(w,w.Admin,w.Pid,102,key:new string('k',97)));
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0",w.Other)==1,"refusals wrote nothing");
            var second=new Actor(new AuthService(w.Db).CreateUser("capo2","Secure!AdminPassword2026b","ADMIN",null,Array.Empty<long>()),"capo2","ADMIN","");
            Add(w,second,w.Other,101,body:"corpo");   // the same key text, another user: independent
        });
        check("v0.4.26 permissions (v0.4.29: the manager of the portfolio may): analyst and a user of another portfolio can neither add nor ask the status; a manager only on his own portfolio",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            foreach(var who in new[]{w.Analyst,w.Outsider})
            {
                Throws<UnauthorizedAccessException>(()=>Add(w,who,w.Pid,103));
                Throws<UnauthorizedAccessException>(()=>fm.AddNeedsRegistry(who,new BuildingAdd(w.Pid,103,null,null,null),Key,Hash("x")));
                Throws<UnauthorizedAccessException>(()=>fm.EgidStatus(who,w.Pid,"101"));
            }
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE building_id=@p0",w.B3)==1,"nothing written");
        });
        check("v0.4.26 egid-status: in this portfolio, left (valid_to past), closing today, in another portfolio, unknown",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            long left=w.Building(104,"Via Uscita 4",w.Pid),today=w.Building(105,"Via Oggi 5",w.Pid),both=w.Building(106,"Via Due 6",w.Pid);
            w.Sql("UPDATE portfolio_buildings SET valid_to=@p0 WHERE building_id=@p1",Day(-1),left);
            w.Sql("UPDATE portfolio_buildings SET valid_to=@p0 WHERE building_id=@p1",Today,today);
            w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'t')",w.Other,both);
            var items=Tree(fm.EgidStatus(w.Admin,w.Pid,"101, 103,104,105,106,999 ,101")).GetProperty("items");
            (bool known,bool here,bool other) Of(long egid){foreach(var i in items.EnumerateArray())if(i.GetProperty("egid").GetInt64()==egid)return(i.GetProperty("known").GetBoolean(),i.GetProperty("in_portfolio").GetBoolean(),i.GetProperty("in_other").GetBoolean());throw new Exception("missing "+egid);}
            Must(items.GetArrayLength()==6,"duplicates folded, order kept: "+items.GetArrayLength());
            Must(Of(101)==(true,true,false),"101 in this portfolio");
            Must(Of(103)==(true,false,true),"103 only in another");
            Must(Of(104)==(true,false,false),"104 left yesterday: not in");
            Must(Of(105)==(true,true,false),"105 closes today: still in");
            Must(Of(106)==(true,true,true),"106 in both");
            Must(Of(999)==(false,false,false),"999 unknown");
            Must(items[0].GetProperty("egid").GetInt64()==101&&items[5].GetProperty("egid").GetInt64()==999,"order of the request");
            w.Sql("UPDATE portfolio_buildings SET valid_to=@p0 WHERE portfolio_id=@p1",Day(-1),w.Other);
            Must(Tree(fm.EgidStatus(w.Admin,w.Pid,"103")).GetProperty("items")[0].GetProperty("in_other").GetBoolean()==false,"other portfolio closed in the past: not in_other");
        });
        check("v0.4.26 egid-status: at most 50 EGID, invalid or missing list 400, unknown portfolio 404; 50 accepted",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            Must(Tree(fm.EgidStatus(w.Admin,w.Pid,string.Join(",",Enumerable.Range(1,50)))).GetProperty("items").GetArrayLength()==50,"50 accepted");
            Throws<ArgumentException>(()=>fm.EgidStatus(w.Admin,w.Pid,string.Join(",",Enumerable.Range(1,51))));
            foreach(var bad in new[]{null,"","  ","abc","1,,2","1,x","0","-5","10000000000","1.5","1;2","+3"})
                Throws<ArgumentException>(()=>fm.EgidStatus(w.Admin,w.Pid,bad));
            Throws<KeyNotFoundException>(()=>fm.EgidStatus(w.Admin,987654,"101"));
        });
    }
}
