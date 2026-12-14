using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.19 · building sheet: a meter reading can be annulled as many times as needed and its number is never used again
/// (also on a database that already has the v0.4.12 table of annulled readings); hours and material only from assigned to done,
/// with the real reason; a plan that is not active says so, for a new intervention and for moving forward.
/// </summary>
static class V0419Checks4
{
    private static string Day(int offset)=>DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private const string OldAnnulledTable="""
        CREATE TABLE fm_meter_index_annulled_v0412(
          id INTEGER PRIMARY KEY,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
          meter_id INTEGER NOT NULL REFERENCES fm_meters(id),
          observed_on TEXT NOT NULL,index_milli INTEGER NOT NULL,reset_documented INTEGER NOT NULL,
          evidence_ref TEXT NOT NULL,recorded_by INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL,
          reason TEXT NOT NULL CHECK(length(trim(reason))>0 AND length(reason)<=300),
          annulled_by INTEGER NOT NULL REFERENCES fm_users(id),annulled_at_utc TEXT NOT NULL);
        CREATE INDEX ix_fm_meter_index_annulled_v0412 ON fm_meter_index_annulled_v0412(meter_id,annulled_at_utc);
        """;
    public static void Run(Action<string,Action> check,string root)
    {
        check("METER v0.4.19: annul, enter the right value on the same day, annul again, three times; no number is used twice",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);long meter=w.Meter(w.B1,"AC-1","water","m3",w.Pid);
            MeterIndexCreate R(string value)=>new(w.Pid,meter,Day(-6),value,false,"foto");
            var ids=new List<long>();
            foreach(string v in new[]{"100","101","102"})
            {
                long id=Tree(ops.AddMeterIndex(w.Manager,R(v))).GetProperty("id").GetInt64();ids.Add(id);
                ops.AnnulMeterIndex(w.Manager,new MeterIndexAnnul(w.Pid,id,"Valore sbagliato "+v));   // was 409 at the second time
            }
            long last=Tree(ops.AddMeterIndex(w.Manager,R("103"))).GetProperty("id").GetInt64();ids.Add(last);
            Must(ids.Distinct().Count()==4,"every reading has its own number: "+string.Join(",",ids));
            var m=Tree(ops.MeterReadings(w.Analyst,w.Pid,w.B1)).GetProperty("meters")[0];
            var gone=m.GetProperty("annulled").EnumerateArray().Select(a=>a.GetProperty("id").GetInt64()).ToList();
            Must(m.GetProperty("reading_total").GetInt32()==1&&m.GetProperty("readings")[0].GetProperty("value").GetString()=="103"&&gone.Count==3&&gone.Distinct().Count()==3
                &&m.GetProperty("annulled")[0].GetProperty("reason").GetString()=="Valore sbagliato 102","one reading left, three annulled, the last annulled first: "+m);
            long created=w.Count("SELECT COUNT(DISTINCT resource_id) FROM fm_activity_log_v030 WHERE resource_type='meter_index' AND operation='CREATE'");
            long annulled=w.Count("SELECT COUNT(DISTINCT resource_id) FROM fm_activity_log_v030 WHERE resource_type='meter_index' AND operation='ANNUL'");
            Must(created==4&&annulled==3,$"the log tells the readings apart: {created} created, {annulled} annulled");
        });
        check("METER v0.4.19: a database with the v0.4.12 table and a number already reused is fixed at the first annulment, without manual steps",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);long meter=w.Meter(w.B1,"AC-2","water","m3",w.Pid);
            // what v0.4.18 left: reading 1 annulled, the corrected reading of the same day got number 1 again
            w.Db.Transaction<object?>((c,tx)=>{using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText=OldAnnulledTable;cmd.ExecuteNonQuery();return null;});
            w.Sql("INSERT INTO fm_meter_index_annulled_v0412(id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by,created_at,reason,annulled_by,annulled_at_utc) VALUES(1,@p0,@p1,@p2,100000,0,'foto',@p3,'2026-11-20 08:00:00','errore',@p3,'2026-11-20T08:05:00Z')",w.Pid,meter,Day(-6),w.Manager.Id);
            w.Sql("INSERT INTO fm_meter_indexes_v030(id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by) VALUES(1,@p0,@p1,@p2,101000,0,'foto',@p3)",w.Pid,meter,Day(-6),w.Manager.Id);
            ops.AnnulMeterIndex(w.Manager,new MeterIndexAnnul(w.Pid,1,"Anche questa era sbagliata"));   // 409 in v0.4.18
            Must(w.Count("SELECT COUNT(*) FROM pragma_table_info('fm_meter_index_annulled_v0412') WHERE name='annul_id'")==1
                &&w.Count("SELECT COUNT(*) FROM sqlite_master WHERE name LIKE 'fm_meter_index_annulled_v0412%' AND type='table'")==1
                &&w.Count("SELECT COUNT(*) FROM sqlite_master WHERE name='ix_fm_meter_index_annulled_v0412' AND type='index'")==1,"the table is rebuilt once, with its index, and no copy is left");
            var m=Tree(ops.MeterReadings(w.Manager,w.Pid,w.B1)).GetProperty("meters")[0];
            Must(m.GetProperty("reading_total").GetInt32()==0&&m.GetProperty("annulled").GetArrayLength()==2&&m.GetProperty("annulled")[0].GetProperty("value").GetString()=="101"
                &&m.GetProperty("annulled")[1].GetProperty("reason").GetString()=="errore","both annulled readings are kept, the newest first: "+m);
            long next=Tree(ops.AddMeterIndex(w.Manager,new MeterIndexCreate(w.Pid,meter,Day(-6),"102",false,"foto"))).GetProperty("id").GetInt64();
            Must(next>1,"the next reading takes a new number: "+next);
            ops.AnnulMeterIndex(w.Manager,new MeterIndexAnnul(w.Pid,next,"Terza correzione"));
            Must(w.Count("SELECT COUNT(*) FROM fm_meter_index_annulled_v0412")==3,"and it can be annulled too");
        });
        check("HOURS and MATERIAL v0.4.19: accepted from assigned to done; the refusal gives the real rule",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            foreach(string st in new[]{"DRAFT","OPEN","ASSIGNED","IN_PROGRESS","DONE","CLOSED","CANCELLED"})
            {
                long o=w.Order(w.B1,"Stato "+st,"2026-11-01",st);
                bool accepted=st is "ASSIGNED" or "IN_PROGRESS" or "DONE";
                Action time=()=>ops.RecordTime(w.Manager,new WorkTimeCreate(w.Pid,o,Day(0),"Rossi",30,"rapporto"));
                Action material=()=>ops.RecordMaterial(w.Manager,new WorkMaterialCreate(w.Pid,o,"Guarnizione","2","pcs","bolla"));
                if(accepted){time();material();continue;}
                foreach(var f in new[]{time,material})
                {
                    var ex=Throws<InvalidOperationException>(f);
                    Must(ex.Message=="Ore e materiale si registrano da quando l'intervento è assegnato fino a quando è eseguito.",st+": "+ex.Message);
                }
            }
            Must(w.Count("SELECT COUNT(*) FROM fm_work_time_v030")==3&&w.Count("SELECT COUNT(*) FROM fm_work_material_v030")==3,"three of each recorded");
        });
        check("PLAN v0.4.19: a suspended or closed plan says so, for a new intervention and for moving forward; no 'verified' state",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);int keys=0;
            long plan=Tree(ops.CreatePlan(w.Manager,new MaintenancePlanCreate(w.Pid,w.B1,null,"Caldaia",12,Day(30),"","contratto"))).GetProperty("id").GetInt64();
            object Create(long p)=>ops.CreateOrder(w.Manager,new WorkOrderCreate(w.Pid,w.B1,null,p,"Revisione","","NORMAL","PREVENTIVE",Day(30),"piano"),"chiave-di-prova-"+(++keys).ToString("0000"),new string('a',64));
            long order=Tree(Create(plan)).GetProperty("id").GetInt64();
            // advance with an intervention that is not closed: the reason, without "verificato"
            var open=Throws<InvalidOperationException>(()=>ops.UpdatePlan(w.Manager,new PlanAction(w.Pid,plan,"ADVANCE",order,"r")));
            Must(open.Message=="Per far avanzare il piano serve un suo intervento chiuso con la scadenza attuale del piano.","not closed: "+open.Message);
            w.Sql("UPDATE fm_work_orders_v030 SET status='CLOSED' WHERE id=@p0",order);
            ops.UpdatePlan(w.Manager,new PlanAction(w.Pid,plan,"SUSPEND",null,"r"));
            var sus=Throws<InvalidOperationException>(()=>ops.UpdatePlan(w.Manager,new PlanAction(w.Pid,plan,"ADVANCE",order,"r")));
            Must(sus.Message=="Il piano periodico è sospeso: riprenderlo prima di farlo avanzare.","suspended, advance: "+sus.Message);
            var susNew=Throws<InvalidOperationException>(()=>Create(plan));
            Must(susNew.Message=="Il piano periodico è sospeso: riprenderlo prima di creare un intervento del piano.","suspended, new intervention: "+susNew.Message);
            ops.UpdatePlan(w.Manager,new PlanAction(w.Pid,plan,"CLOSE",null,"r"));
            var closed=Throws<InvalidOperationException>(()=>ops.UpdatePlan(w.Manager,new PlanAction(w.Pid,plan,"ADVANCE",order,"r")));
            var closedNew=Throws<InvalidOperationException>(()=>Create(plan));
            Must(closed.Message=="Il piano periodico è chiuso: non avanza più."&&closedNew.Message=="Il piano periodico è chiuso: non si possono più creare interventi del piano.",closed.Message+" | "+closedNew.Message);
            // a plan of another building is still refused as such
            long other=Tree(ops.CreatePlan(w.Manager,new MaintenancePlanCreate(w.Pid,w.B2,null,"Ascensore",12,Day(30),"","contratto"))).GetProperty("id").GetInt64();
            var foreign=Throws<UnauthorizedAccessException>(()=>Create(other));
            Must(foreign.Message.Contains("altro edificio",StringComparison.Ordinal),"other building: "+foreign.Message);
            Must(w.Count("SELECT COUNT(*) FROM fm_work_orders_v030")==1,"no intervention created by a refusal");
        });
    }
}
