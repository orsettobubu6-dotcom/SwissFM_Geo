using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Geo;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.22 · agent R22, defects of the drift report of 2026-11-28: the severity filter of the alarms accepts exactly the values the rules
/// store, and a position taken from the federal register leaves a line in the journal of positions.
/// </summary>
static class V0422Checks1
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    public static void Run(Action<string,Action> check,string root)
    {
        check("ALARM v0.4.22 (1) the severity filter accepts exactly what the rules store: WARNING yes, LOW and NORMAL no",()=>
        {
            using var w=new World(root);var alarms=new AlarmService(w.Db);
            long point=w.Point(w.B1,"R22-KW");
            string now=DateTime.UtcNow.AddMinutes(-2).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv);
            w.Sql("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(@p0,@p1,5000,'VALID')",point,now);
            long rule=Tree(alarms.AddRule(w.Manager,new AlarmRuleCreate(w.Pid,point,"R22_WARN","GT","1",1,1800,null,"WARNING","PROC-R22","EV-R22"))).GetProperty("id").GetInt64();
            alarms.ActOnRule(w.Admin,new AlarmRuleAction(w.Pid,rule,"APPROVE","REV-R22"));
            alarms.EvaluateBuilding(w.Manager,w.Pid,w.B1);
            var warning=Tree(alarms.ListCases(w.Manager,w.Pid,null,"WARNING",null,1,50));
            Must(warning.GetProperty("case_total").GetInt64()==1&&warning.GetProperty("cases")[0].GetProperty("severity").GetString()=="WARNING","WARNING filter returns the WARNING case: "+warning);
            Must(Tree(alarms.ListCases(w.Manager,w.Pid,null,"warning,HIGH",null,1,50)).GetProperty("case_total").GetInt64()==1,"a list of stored values is accepted");
            foreach(string bad in new[]{"LOW","NORMAL","INFO,LOW"})
                Throws<ArgumentException>(()=>alarms.ListCases(w.Manager,w.Pid,null,bad,null,1,50));
        });
        check("MAP v0.4.22 (2) accepting the coordinates of the register writes a line in the journal of positions (here and in the other portfolios)",()=>
        {
            using var w=new World(root);var svc=new RegistryCompareService(w.Db);
            var map=new MapService(w.Db,new OperationsService(w.Db),new ContractService(w.Db),SwissCrs.ToWgs,SwissCrs.ToLv95);
            w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",w.Other,w.B1);
            double e=2720500,n=1081300;var (lon,lat)=SwissCrs.ToWgs(e,n);
            var facts=new RegistryFacts(101,"Via Uno 1","6850","Mendrisio","Mendrisio","TI",1020,1122,1004,1980,400,3,6,e,n,lon,lat,"BUILDING","2026-06-10");
            svc.Due(w.Manager,w.Pid,null);svc.Record(w.Manager,w.Pid,w.B1,facts,true);
            string at=Tree(svc.Overview(w.Admin,w.Pid)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("building_id").GetInt64()==w.B1).GetProperty("checked_at_utc").GetString()!;
            Must(Tree(map.Positions(w.Manager,w.Pid,w.B1)).GetProperty("history").GetArrayLength()==0,"no journal line before");
            svc.Apply(w.Admin,new RegistryApply(w.Pid,w.B1,new[]{"coordinates"},null,at));
            var h=Tree(map.Positions(w.Manager,w.Pid,w.B1));var hist=h.GetProperty("history");
            Must(hist.GetArrayLength()==1,"one new line: "+hist);
            var line=hist[0];
            Must(line.GetProperty("note").GetString()=="Posizione presa dal registro federale (verifica del registro)","the note: "+line);
            Must(Math.Abs(line.GetProperty("before").GetProperty("e").GetDouble()-2720000)<0.01&&Math.Abs(line.GetProperty("before").GetProperty("n").GetDouble()-1081000)<0.01,"before: "+line);
            Must(Math.Abs(line.GetProperty("after").GetProperty("e").GetDouble()-e)<0.01&&Math.Abs(line.GetProperty("after").GetProperty("n").GetDouble()-n)<0.01,"after: "+line);
            Must(!line.GetProperty("from_other_portfolio").GetBoolean(),"the portfolio of the check sees it as its own");
            var theirs=Tree(map.Positions(w.Outsider,w.Other,w.B1)).GetProperty("history");
            Must(theirs.GetArrayLength()==1&&theirs[0].GetProperty("from_other_portfolio").GetBoolean()&&theirs[0].GetProperty("note").GetString()=="Posizione presa dal registro federale (verifica del registro)","the other portfolio gets the line too: "+theirs);
        });
    }
}
