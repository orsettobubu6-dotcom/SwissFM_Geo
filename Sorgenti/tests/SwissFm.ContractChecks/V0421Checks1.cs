using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SwissFm.Application;
using SwissFm.Geo;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.21 · agent S, the server after the review of v0.4.20: the energy theme counts channels whose last reading is to be checked,
/// the contracts sentence says how many contracts lack data, the far-position 409 carries a code, one rectangle of Switzerland
/// for positions (the same as the web), and Swiss numbers in the sentences of the map (also in the GeoJSON).
/// </summary>
static class V0421Checks1
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static string Day(int offset)=>DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd",Inv);
    private static MapService Map(DiagnosticsChecks.World w)
        =>new(w.Db,new OperationsService(w.Db),new ContractService(w.Db),SwissCrs.ToWgs,SwissCrs.ToLv95);
    private static JsonElement Cell(MapResponse m,long building,string theme)=>Tree(m.Buildings.Single(b=>b.Id==building).Themes[theme]);
    private static string Cls(MapResponse m,long building,string theme)=>Cell(m,building,theme).GetProperty("cls").GetString()!;
    private static string Text(MapResponse m,long building,string theme)=>Cell(m,building,theme).GetProperty("text").GetString()!;
    private static void SampleQ(DiagnosticsChecks.World w,long point,DateTime utc,string quality)
        =>w.Sql("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(@p0,@p1,1000,@p2)",point,utc.ToString("yyyy-MM-ddTHH:mm:ssZ",Inv),quality);
    private static long Contract(DiagnosticsChecks.World w,long building,string reference,int endsInDays,bool withTerms)
    {
        long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,'2020-01-01',@p2,'doc')",building,reference,Day(endsInDays));
        w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
        if(withTerms)new OperationsService(w.Db).SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,"MANUAL","","contratto"));
        return k;
    }
    private static long Unlocated(DiagnosticsChecks.World w,string name)
    {
        long b=w.Sql("INSERT INTO buildings(name,municipality,canton,source) VALUES(@p0,'Stabio','TI','manual')",name);
        w.Sql("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref) VALUES(@p0,@p1,'2020-01-01',NULL,'test')",w.Pid,b);
        return b;
    }

    public static void Run(Action<string,Action> check,string root)
    {
        check("MAP v0.4.21 (1) energy: a channel whose last reading is SUSPECT or REJECTED is WARN, with a sentence and a legend that say so",()=>
        {
            using var w=new World(root);var map=Map(w);var tel=new TelemetryService(w.Db);
            long x=w.Building(160,"Un dubbio",w.Pid),y=w.Building(161,"Due da verificare",w.Pid),z=w.Building(162,"Fermo e dubbio",w.Pid),ok=w.Building(163,"Tutto bene",w.Pid);
            var recent=DateTime.UtcNow.AddMinutes(-2);
            SampleQ(w,w.Point(x,"X-S"),recent,"SUSPECT");
            SampleQ(w,w.Point(y,"Y-R"),recent,"REJECTED");SampleQ(w,w.Point(y,"Y-S"),recent,"SUSPECT");SampleQ(w,w.Point(y,"Y-V"),recent,"VALID");
            SampleQ(w,w.Point(z,"Z-OLD"),DateTime.UtcNow.AddDays(-10),"VALID");SampleQ(w,w.Point(z,"Z-S"),recent,"SUSPECT");
            SampleQ(w,w.Point(ok,"O-V"),recent,"VALID");
            var m=map.Build(w.Manager,w.Pid,null);
            // the telemetry sheet is the reference: it says SUSPECT and REJECTED for those channels
            var sheet=Tree(tel.Building(w.Manager,w.Pid,y)).GetProperty("points").EnumerateArray().ToDictionary(p=>p.GetProperty("channel_code").GetString()!,p=>p.GetProperty("data_state").GetString()!);
            Must(sheet["Y-R"]=="REJECTED"&&sheet["Y-S"]=="SUSPECT"&&sheet["Y-V"]=="VALID","the sheet: "+string.Join(",",sheet.Select(k=>k.Key+"="+k.Value)));
            Must(Cls(m,x,"energy")=="WARN"&&Cell(m,x,"energy").GetProperty("count").GetInt32()==1&&Text(m,x,"energy")=="1 canale con l'ultima lettura da verificare","x: "+Cls(m,x,"energy")+" "+Text(m,x,"energy"));
            Must(Cls(m,y,"energy")=="WARN"&&Cell(m,y,"energy").GetProperty("count").GetInt32()==2&&Text(m,y,"energy")=="2 canali con l'ultima lettura da verificare","y: "+Text(m,y,"energy"));
            Must(Cls(m,z,"energy")=="WARN"&&Text(m,z,"energy")=="1 canale non aggiornato · 1 canale con l'ultima lettura da verificare","z: "+Text(m,z,"energy"));
            Must(Cls(m,ok,"energy")=="OK","a valid recent channel stays OK");
            var legend=m.Themes.Single(t=>t.Key=="energy").Legend;
            Must(string.Join(",",legend.Keys)=="WARN,OK,NONE"&&legend["WARN"]=="Senza dati recenti o da verificare","the legend of Energia: only the classes it produces, WARN with the new words: "+string.Join(" / ",legend.Select(k=>k.Key+"="+k.Value)));
        });

        check("MAP v0.4.21 (2) contracts: a near term and a contract with missing data say both; the class does not change",()=>
        {
            using var w=new World(root);var map=Map(w);
            long crit=w.Building(170,"Termine urgente e due senza dati",w.Pid),warn=w.Building(171,"Termine a 60 giorni e uno senza dati",w.Pid);
            Contract(w,crit,"C-1",3,true);Contract(w,crit,"C-2",300,false);Contract(w,crit,"C-3",300,false);
            Contract(w,warn,"W-1",60,true);Contract(w,warn,"W-2",300,false);
            var m=map.Build(w.Manager,w.Pid,null);
            Must(new ContractService(w.Db).List(w.Manager,w.Pid,null) is {} list&&Tree(list).GetProperty("insufficient").GetArrayLength()==3,"the deadline list has three contracts with missing data");
            Must(Cls(m,crit,"contracts")=="CRIT"&&Text(m,crit,"contracts")==$"1 termine entro 7 giorni: {DateTime.Today.AddDays(3):dd.MM.yyyy}; per 2 mancano i dati","crit: "+Text(m,crit,"contracts"));
            Must(Cls(m,warn,"contracts")=="WARN"&&Text(m,warn,"contracts")==$"1 termine entro 90 giorni: {DateTime.Today.AddDays(60):dd.MM.yyyy}; per 1 mancano i dati","warn: "+Text(m,warn,"contracts"));
        });

        check("POSITION v0.4.21 (3) the far-position refusal is a PositionFarException with a code, the name of the field and the distance; the sentence is unchanged",()=>
        {
            using var w=new World(root);var map=Map(w);
            long a=w.B1,d=Unlocated(w,"Deposito");
            w.Sql("UPDATE buildings SET lv95_e=2720000,lv95_n=1081000,lat=NULL,lon=NULL WHERE id=@p0",a);
            // far from every other building of the portfolio: 87 km (to E 2720000, N 1168000)
            var far=Throws<PositionFarException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,d,2_720_000.0,1_168_000.0,null,null,"Rilievo")));
            Must(far.Message=="La posizione dista 87 km dall'edificio più vicino del portafoglio: controllare le coordinate e confermare."&&far is InvalidOperationException,"the same sentence and still an InvalidOperationException: "+far.Message);
            Must(far.DistanceMetres==87000&&PositionFarException.ErrorCode=="POSITION_FAR"&&PositionFarException.ConfirmField=="confirm_far","code, field and the distance as a whole number of metres");
            // the body of the 409 as the handler writes it: «error» is the sentence, the other three fields are new, nothing else changes
            string json=JsonSerializer.Serialize(far.Body(far.Message,"req-1"));
            Must(json==$"{{\"error\":{JsonSerializer.Serialize(far.Message,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})},\"code\":\"POSITION_FAR\",\"confirm\":\"confirm_far\",\"distance_m\":87000,\"request_id\":\"req-1\"}}"
                ||json.Contains("\"code\":\"POSITION_FAR\",\"confirm\":\"confirm_far\",\"distance_m\":87000,\"request_id\":\"req-1\"}",StringComparison.Ordinal)&&json.StartsWith("{\"error\":",StringComparison.Ordinal),"the body: "+json);
            // far from the register position: 3.0 km, rounded to metres
            var reg=Throws<PositionFarException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,a,2_723_000.0,1_081_000.0,null,null,"Correzione")));
            Must(reg.Message=="La posizione dista 3.0 km da quella del registro federale: controllare le coordinate e confermare."&&reg.DistanceMetres==3000,"registry: "+reg.Message+" "+reg.DistanceMetres);
            // the other refusals are not this exception, and the confirmation still passes
            Throws<ArgumentException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,d,2_300_000.0,1_081_000.0,null,null,"Rilievo")));   // an outside position stays a 400 (ArgumentException), not this one
            map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,d,2_720_000.0,1_168_000.0,null,null,"Rilievo confermato",true));
        });

        check("POSITION v0.4.21 (4) «inside Switzerland» for a position is the rectangle of the web (position-model.ts), and the server refuses what the web refuses",()=>
        {
            // the constants of the web file and of the server are the same numbers
            string web=File.ReadAllText(Path.Combine(root,"web","src","position-model.ts"));
            double Const(string name)
            {
                var m=Regex.Match(web,@"\b"+name+@"\s*=\s*([0-9_]+(?:\.[0-9]+)?)");
                Must(m.Success,"web/src/position-model.ts has no constant "+name);
                return double.Parse(m.Groups[1].Value.Replace("_",""),Inv);
            }
            Must(Const("LV95_E_MIN")==MapService.PosMinE&&Const("LV95_E_MAX")==MapService.PosMaxE&&Const("LV95_N_MIN")==MapService.PosMinN&&Const("LV95_N_MAX")==MapService.PosMaxN,"E and N limits differ between web and server");
            Must(Const("WGS_LAT_MIN")==MapService.PosMinLat&&Const("WGS_LAT_MAX")==MapService.PosMaxLat&&Const("WGS_LON_MIN")==MapService.PosMinLon&&Const("WGS_LON_MAX")==MapService.PosMaxLon,"lat and lon limits differ between web and server");
            Must(MapService.PosMinE==2_485_000&&MapService.PosMaxE==2_834_000&&MapService.PosMinN==1_075_000&&MapService.PosMaxN==1_296_000
                &&MapService.PosMinLat==45.8&&MapService.PosMaxLat==47.85&&MapService.PosMinLon==5.95&&MapService.PosMaxLon==10.55,"the agreed extent of Switzerland");
            // what the old server rectangle accepted and the web refuses is refused now (and the register-import limits are untouched)
            using var w=new World(root);var map=Map(w);long b=Unlocated(w,"Deposito");
            string outside="fuori dall'area delle coordinate svizzere";
            foreach(var (e,n) in new[]{(2_450_000.0,1_080_000.0),(2_850_000.0,1_080_000.0),(2_720_000.0,1_050_000.0),(2_720_000.0,1_310_000.0)})
                Must(Throws<ArgumentException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,b,e,n,null,null,"Rilievo",true))).Message.Contains(outside,StringComparison.Ordinal),$"E {e} N {n} is outside");
            foreach(var (lat,lon) in new[]{(45.5,9.0),(47.9,8.5),(46.5,5.5),(46.5,10.7)})   // Milan, north of the border, west of Geneva, east of the Engadin
                Must(Throws<ArgumentException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,b,null,null,lat,lon,"Rilievo",true))).Message.Contains(outside,StringComparison.Ordinal),$"{lat},{lon} is outside");
            var ex=Throws<ArgumentException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,b,2_450_000.0,1_080_000.0,null,null,"Rilievo",true)));
            Must(ex.Message=="La posizione è fuori dall'area delle coordinate svizzere (E fra 2’485’000 e 2’834’000, N fra 1’075’000 e 1’296’000).","the sentence names the real rectangle: "+ex.Message);
            var ex2=Throws<ArgumentException>(()=>map.SetPosition(w.Manager,new BuildingPositionSet(w.Pid,b,null,null,47.9,8.5,"Rilievo",true)));
            Must(ex2.Message=="La posizione è fuori dall'area delle coordinate svizzere (latitudine fra 45,8 e 47,85, longitudine fra 5,95 e 10,55).","and the latitudes: "+ex2.Message);
            Must(MapService.MinE==2_400_000&&MapService.MaxE==2_900_000&&MapService.MinN==1_000_000&&MapService.MaxN==1_400_000,"the schema limits stay for what else needs them");
        });

        check("MAP v0.4.21 (5) numbers from 1000 up are written with the Swiss apostrophe in every sentence of the map, also in the GeoJSON",()=>
        {
            using var w=new World(root);var map=Map(w);
            long big=w.Building(180,"Tanti interventi",w.Pid);
            for(int i=0;i<1019;i++)w.Order(big,"Lavoro "+i,Day(-30),"OPEN","NORMAL","CORRECTIVE",i<1005?Day(-5):Day(20));
            var m=map.Build(w.Manager,w.Pid,null);
            Must(Text(m,big,"orders")=="1’019 interventi aperti, 1’005 in ritardo","orders: "+Text(m,big,"orders"));
            Must(Text(m,big,"today")=="1’005 interventi in ritardo","today: "+Text(m,big,"today"));
            Must(Cell(m,big,"orders").GetProperty("count").GetInt32()==1019,"the number in the data stays a plain number");
            string geo=new UTF8Encoding(false,true).GetString(map.GeoJson(w.Manager,w.Pid,null).Bytes);
            Must(geo.Contains("1’019 interventi aperti, 1’005 in ritardo",StringComparison.Ordinal)&&geo.Contains("\"orders_numero\":1019",StringComparison.Ordinal),"the GeoJSON says it with the apostrophe, the number as a number");
            Must(!Regex.IsMatch(geo,@"""[a-z]+_testo"":""[^""]*\b\d{4,}\b"),"no four-digit number without the apostrophe in any sentence");
            // a count below 1000 has none
            long few=w.Building(181,"Pochi",w.Pid);w.Order(few,"Uno",Day(-3));
            Must(Text(Map(w).Build(w.Manager,w.Pid,null),few,"orders")=="1 intervento aperto, nessuno in ritardo","small numbers are unchanged");
        });
    }
}
