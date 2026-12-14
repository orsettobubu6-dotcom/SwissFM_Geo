using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.29 · «portafoglio»: the manager adds buildings to his own portfolios only; «Togli dal portafoglio» keeps the building and its
/// history, the manager may take out only a building he added himself and only while no intervention or cost is tied to it, the
/// administrator always; a removed building comes back on the same membership.
/// </summary>
static class V0429Checks2
{
    private static string Day(int offset)=>DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static string Hash(string body)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    private static JsonElement Add(DiagnosticsChecks.World w,Actor who,long pid,long egid,string? from=null,string key="p29-add-key-0000001",string body="x")
        =>Tree(new FacilityService(w.Db).AddBuilding(who,new BuildingAdd(pid,egid,null,from,null),key,Hash(body),null));
    private static JsonElement Remove(DiagnosticsChecks.World w,Actor who,long pid,long building,string key="p29-rem-key-0000001",string body="x")
        =>Tree(new FacilityService(w.Db).RemoveBuilding(who,new BuildingRemove(pid,building),key,Hash(body)));
    private static RuleConflictException Refused(Action f,string code)
    {
        var ex=Throws<RuleConflictException>(f);
        Must(ex.Code==code,"code "+code+" expected, got "+ex.Code+": "+ex.Message);
        return ex;
    }
    private static bool Visible(DiagnosticsChecks.World w,Actor who,long pid,long building)
        =>w.Db.Transaction<bool>((c,tx)=>AuthService.CanBuilding(c,tx,who,pid,building));

    public static void Run(Action<string,Action> check,string root)
    {
        check("v0.4.29 add: the manager adds to his own portfolio (added_by is him); another portfolio and the analyst: refused (403) in add, AddNeedsRegistry and egid-status",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            long egid=104;w.Building(egid,"Via Quattro 4",w.Other);
            var r=Add(w,w.Manager,w.Pid,egid);
            Must(!r.GetProperty("created").GetBoolean()&&!r.GetProperty("reactivated").GetBoolean(),"known building, new membership");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND added_by=@p1",w.Pid,w.Manager.Id)==1,"added_by is the manager");
            Must(w.Count("SELECT count(*) FROM fm_activity_log_v030 WHERE resource_type='building_membership' AND operation='MEMBERSHIP_ADDED' AND actor_id=@p0",w.Manager.Id)==1,"activity event");
            Throws<UnauthorizedAccessException>(()=>Add(w,w.Manager,w.Other,103,key:"p29-add-key-0000002"));      // anna is not assigned to «Altro»
            Throws<UnauthorizedAccessException>(()=>Add(w,w.Outsider,w.Pid,103,key:"p29-add-key-0000003"));
            Throws<UnauthorizedAccessException>(()=>Add(w,w.Analyst,w.Pid,103,key:"p29-add-key-0000004"));
            Throws<UnauthorizedAccessException>(()=>fm.AddNeedsRegistry(w.Manager,new BuildingAdd(w.Other,103,null,null,null),"p29-add-key-0000005",Hash("x")));
            Throws<UnauthorizedAccessException>(()=>fm.AddNeedsRegistry(w.Analyst,new BuildingAdd(w.Pid,103,null,null,null),"p29-add-key-0000005",Hash("x")));
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE building_id=@p0",w.B3)==1,"nothing written by the refused ones");
            Must(fm.AddNeedsRegistry(w.Manager,new BuildingAdd(w.Pid,777,null,null,null),"p29-add-key-0000006",Hash("x")),"the manager's own portfolio: same logic as the administrator");
            Must(Tree(fm.EgidStatus(w.Manager,w.Pid,"101,104,777")).GetProperty("items").GetArrayLength()==3,"egid-status for the manager of the portfolio");
            Throws<UnauthorizedAccessException>(()=>fm.EgidStatus(w.Manager,w.Other,"101"));
            Throws<UnauthorizedAccessException>(()=>fm.EgidStatus(w.Analyst,w.Pid,"101"));
            Throws<UnauthorizedAccessException>(()=>fm.EgidStatus(w.Outsider,w.Pid,"101"));
        });
        check("v0.4.29 remove: the manager takes out a building he added (nothing tied): it leaves the lists, stays in the database; the same membership comes back on re-adding",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            w.Building(104,"Via Quattro 4",w.Other);
            var added=Add(w,w.Manager,w.Pid,104,from:"2025-01-01");long b=added.GetProperty("building_id").GetInt64(),mid=added.GetProperty("membership_id").GetInt64();
            Must(Visible(w,w.Manager,w.Pid,b),"visible after adding");
            var r=Remove(w,w.Manager,w.Pid,b);
            Must(r.GetProperty("removed").GetBoolean()&&r.GetProperty("valid_to").GetString()==Day(-1)&&r.GetProperty("membership_id").GetInt64()==mid,"answer: "+r);
            Must(!Visible(w,w.Manager,w.Pid,b),"no longer visible in the portfolio");
            Must(w.Count("SELECT count(*) FROM buildings WHERE id=@p0",b)==1,"the building is not deleted");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE id=@p0 AND valid_from='2025-01-01' AND valid_to=@p1 AND removed_at=@p2 AND removed_by=@p3 AND added_by=@p3",mid,Day(-1),Day(0),w.Manager.Id)==1,"membership closed with date and author, history kept");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_REMOVE_BUILDING' AND actor_user_id=@p0",w.Manager.Id)==1,"security event");
            Must(w.Count("SELECT count(*) FROM fm_activity_log_v030 WHERE resource_type='building_membership' AND resource_id=@p0 AND operation='MEMBERSHIP_REMOVED' AND actor_id=@p1",mid,w.Manager.Id)==1,"activity event");
            var st=Tree(fm.EgidStatus(w.Manager,w.Pid,"104")).GetProperty("items")[0];
            Must(st.GetProperty("known").GetBoolean()&&!st.GetProperty("in_portfolio").GetBoolean(),"egid-status: known, not in the portfolio");
            Throws<UnauthorizedAccessException>(()=>fm.Membership(w.Manager,w.Pid,b));
            // back: the same membership, reactivated (no second row)
            var back=Add(w,w.Manager,w.Pid,104,key:"p29-add-key-0000010");
            Must(back.GetProperty("reactivated").GetBoolean()&&back.GetProperty("membership_id").GetInt64()==mid,"reactivated on the same membership: "+back);
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,b)==1,"no duplicate");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE id=@p0 AND valid_to IS NULL AND removed_at IS NULL AND removed_by IS NULL AND valid_from='2025-01-01'",mid)==1,"open again, original start kept");
            Must(Visible(w,w.Manager,w.Pid,b),"visible again");
            Must(Tree(fm.Membership(w.Manager,w.Pid,b)).GetProperty("can_remove").GetBoolean(),"membership says the manager may remove it");
        });
        check("v0.4.29 remove: a membership that began today is moved to yesterday as a zero-length period (never counted); re-adding reactivates it",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            w.Building(104,"Via Quattro 4",w.Other);
            var added=Add(w,w.Manager,w.Pid,104,from:Day(0));long b=added.GetProperty("building_id").GetInt64(),mid=added.GetProperty("membership_id").GetInt64();
            Remove(w,w.Manager,w.Pid,b);
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE id=@p0 AND valid_from=@p1 AND valid_to=@p1 AND removed_at=@p2",mid,Day(-1),Day(0))==1,"same-day: yesterday..yesterday");
            Must(!Visible(w,w.Manager,w.Pid,b),"not visible");
            var back=Add(w,w.Manager,w.Pid,104,key:"p29-add-key-0000011");
            Must(back.GetProperty("reactivated").GetBoolean()&&Visible(w,w.Manager,w.Pid,b),"back");
        });
        check("v0.4.29 remove (manager): a building the administrator added, or an old one with no author: 409 REMOVE_NOT_ADDED_BY_YOU; the administrator may",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            var ex=Refused(()=>Remove(w,w.Manager,w.Pid,w.B1),"REMOVE_NOT_ADDED_BY_YOU");
            Must(ex.Message=="Questo edificio non l'hai aggiunto tu: solo l'amministratore può toglierlo.","sentence: "+ex.Message);
            w.Building(104,"Via Quattro 4",w.Other);
            long b=Add(w,w.Admin,w.Pid,104,key:"p29-add-key-0000012").GetProperty("building_id").GetInt64();
            Refused(()=>Remove(w,w.Manager,w.Pid,b,key:"p29-rem-key-0000002"),"REMOVE_NOT_ADDED_BY_YOU");
            Must(Visible(w,w.Manager,w.Pid,b)&&Visible(w,w.Manager,w.Pid,w.B1),"nothing changed by the refusals");
            Must(Remove(w,w.Admin,w.Pid,w.B1,key:"p29-rem-key-0000003").GetProperty("removed").GetBoolean(),"administrator removes an old building");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE building_id=@p0 AND removed_by=@p1",w.B1,w.Admin.Id)==1,"author recorded");
            Must(!Visible(w,w.Admin,w.Pid,w.B1),"gone for the administrator too");
        });
        check("v0.4.29 remove (manager): interventions or costs tied to the building: 409 with the count in the sentence; the administrator may remove anyway and history stays",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            for(int i=0;i<4;i++)w.Building(110+i,"Via Prova "+i,w.Other);
            long[] b=new long[4];for(int i=0;i<4;i++)b[i]=Add(w,w.Manager,w.Pid,110+i,key:"p29-add-key-00001"+i.ToString("00")).GetProperty("building_id").GetInt64();
            // 0: three interventions (the sentence of the brief), 1: an invoice, 2: a contract and a reading, 3: nothing
            for(int i=0;i<3;i++)w.Order(b[0],"Intervento "+i,Day(-5));
            var ex=Refused(()=>Remove(w,w.Manager,w.Pid,b[0],key:"p29-rem-key-0000010"),"REMOVE_HAS_INTERVENTIONS");
            Must(ex.Message=="L'edificio ha già 3 interventi: solo l'amministratore può toglierlo.","sentence: "+ex.Message);
            w.Order(b[3],"Uno",Day(-1));
            ex=Refused(()=>Remove(w,w.Manager,w.Pid,b[3],key:"p29-rem-key-0000011"),"REMOVE_HAS_INTERVENTIONS");
            Must(ex.Message=="L'edificio ha già 1 intervento: solo l'amministratore può toglierlo.","singular: "+ex.Message);
            w.Invoice(b[1],"PUL",Day(-10),10000);
            ex=Refused(()=>Remove(w,w.Manager,w.Pid,b[1],key:"p29-rem-key-0000012"),"REMOVE_HAS_COSTS");
            Must(ex.Message=="L'edificio ha già 1 fattura o voce di costo: solo l'amministratore può toglierlo.","invoice: "+ex.Message);
            long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','K-1','2025-01-01',NULL,'doc')",b[2]);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
            long m=w.Meter(b[2],"M-1","electricity","kWh",w.Pid);w.Reading(m,"2026-01-01","2026-01-31",120);
            ex=Refused(()=>Remove(w,w.Manager,w.Pid,b[2],key:"p29-rem-key-0000013"),"REMOVE_HAS_COSTS");
            Must(ex.Message=="L'edificio ha già 1 contratto e 1 lettura: solo l'amministratore può toglierlo.","contract+reading: "+ex.Message);
            Must(Visible(w,w.Manager,w.Pid,b[0])&&Visible(w,w.Manager,w.Pid,b[1])&&Visible(w,w.Manager,w.Pid,b[2]),"nothing removed by refusals");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_REMOVE_BUILDING'")==0,"no event for a refusal");
            // the administrator may take out a building with interventions and costs; the data stays where it is
            Must(Remove(w,w.Admin,w.Pid,b[1],key:"p29-rem-key-0000014").GetProperty("removed").GetBoolean(),"administrator removes a building with an invoice");
            Must(!Visible(w,w.Admin,w.Pid,b[1]),"gone from the portfolio");
            Must(w.Count("SELECT count(*) FROM fm_cost_allocations WHERE building_id=@p0",b[1])==1,"the invoice allocation is still there");
            Must(Remove(w,w.Admin,w.Pid,b[0],key:"p29-rem-key-0000015").GetProperty("removed").GetBoolean()&&w.Count("SELECT count(*) FROM fm_work_orders_v030 WHERE building_id=@p0",b[0])==3,"interventions kept");
        });
        check("v0.4.29 remove: idempotent per user and key (same answer, other body refused), a new key on a removed building: 409 BUILDING_NOT_IN_PORTFOLIO; rights and unknown ids",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var fm=new FacilityService(w.Db);
            w.Building(104,"Via Quattro 4",w.Other);
            long b=Add(w,w.Manager,w.Pid,104).GetProperty("building_id").GetInt64();
            var first=Remove(w,w.Manager,w.Pid,b);
            var again=Remove(w,w.Manager,w.Pid,b);
            Must(first.ToString()==again.ToString(),"same key and body: same answer");
            Must(w.Count("SELECT count(*) FROM fm_activity_log_v030 WHERE operation='MEMBERSHIP_REMOVED'")==1,"written once");
            Throws<InvalidOperationException>(()=>Remove(w,w.Manager,w.Pid,b,body:"other"));
            Refused(()=>Remove(w,w.Manager,w.Pid,b,key:"p29-rem-key-0000020"),"BUILDING_NOT_IN_PORTFOLIO");
            Throws<UnauthorizedAccessException>(()=>Remove(w,w.Analyst,w.Pid,b,key:"p29-rem-key-0000021"));
            Throws<UnauthorizedAccessException>(()=>Remove(w,w.Outsider,w.Pid,b,key:"p29-rem-key-0000022"));
            Throws<UnauthorizedAccessException>(()=>Remove(w,w.Manager,w.Other,w.B3,key:"p29-rem-key-0000023"));   // not his portfolio: 403, whatever the building
            Throws<ArgumentException>(()=>Remove(w,w.Manager,w.Pid,b,key:"short"));
            Throws<KeyNotFoundException>(()=>Remove(w,w.Admin,w.Pid,987654,key:"p29-rem-key-0000024"));
            Throws<KeyNotFoundException>(()=>Remove(w,w.Admin,987654,b,key:"p29-rem-key-0000025"));
            Must(Visible(w,w.Admin,w.Other,w.B3),"the other portfolio's building is untouched");
            // a shared building: taking it out of one portfolio leaves the other membership
            var shared=Add(w,w.Admin,w.Pid,103,key:"p29-add-key-0000030");Must(shared.GetProperty("shared").GetBoolean(),"shared");
            Remove(w,w.Admin,w.Pid,w.B3,key:"p29-rem-key-0000026");
            Must(!Visible(w,w.Admin,w.Pid,w.B3)&&Visible(w,w.Admin,w.Other,w.B3),"removed here, still in the other portfolio");
        });
        check("v0.4.29 schema: added_by, removed_at, removed_by are added by an idempotent step; rows without an author stay NULL",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            w.Db.EnsureOperationalIndexes();w.Db.EnsureOperationalIndexes();   // repeatable
            Must(w.Count("SELECT count(*) FROM pragma_table_info('portfolio_buildings') WHERE name IN ('added_by','removed_at','removed_by')")==3,"three columns, once each");
            Must(w.Count("SELECT count(*) FROM portfolio_buildings WHERE added_by IS NULL AND removed_at IS NULL AND removed_by IS NULL")==3,"the three hand-written memberships stay NULL");
            Must(w.Count("SELECT count(*) FROM pragma_foreign_key_check")==0,"foreign keys intact");
        });
    }
}
