using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Geo;
using SwissFm.Infrastructure;

/// <summary>
/// v0.4.4.2 — geographic and register reference cases. Offline and deterministic: the federal register is replaced by a
/// scripted HTTP handler, the coordinate references are values returned by swisstopo's REFRAME service on 21.11.2026
/// (geodesy.geo.admin.ch/reframe, lv95towgs84 and back). The rule under test everywhere: a correct result or an explicit error, never an invented value.
/// </summary>
static class GeoReferenceChecks
{
    // name, LV95 E, LV95 N, WGS84 lon, WGS84 lat (REFRAME, rigorous transformation)
    private static readonly (string Name,double E,double N,double Lon,double Lat)[] Reference=
    {
        ("Berna, origine",2600000,1200000,7.438632495274896,46.951082876677035),
        ("Mendrisio",2720113.5,1081027.25,8.985439244635904,45.87021695924197),
        ("Chiasso",2723500,1077000,9.027987285905951,45.8333889871034),
        ("Lugano",2717000,1096000,8.949066595625837,46.00542293589276),
        ("Bellinzona",2722000,1117000,9.01905855051558,46.193406734402465),
        ("Airolo",2689500,1153700,8.605186961579884,46.52861480293658),
        ("Ginevra",2500000,1118000,6.142954250133073,46.20600709153606),
        ("Müstair",2830000,1168000,10.442368328750552,46.62362229112218),
        ("Sciaffusa",2690000,1290000,8.63887552776814,47.754378354675474),
        ("Basilea",2611000,1267000,7.5847593233837305,47.553625541513966),
        ("Zermatt",2624000,1097000,7.748565228622086,46.02412104507898),
        ("St. Moritz",2784000,1152000,9.835659601572912,46.494018964443065),
        ("Angolo sud-ovest",2485000,1075000,5.959163532942798,45.81687340891648),
        ("Angolo nord-est",2834000,1296000,10.561059504015235,47.77263944675506),
    };
    private static double Metres(double lon1,double lat1,double lon2,double lat2)
    {
        double dy=(lat2-lat1)*111_320d,dx=(lon2-lon1)*111_320d*Math.Cos(lat1*Math.PI/180d);
        return Math.Sqrt(dx*dx+dy*dy);
    }
    private static void Must(bool ok,string why){if(!ok)throw new Exception(why);}
    private static T Throws<T>(Action f) where T:Exception
    {
        try{f();}catch(T ex){return ex;}catch(Exception other){throw new Exception("Expected "+typeof(T).Name+", got "+other.GetType().Name+": "+other.Message);}
        throw new Exception("Expected "+typeof(T).Name+", nothing was thrown");
    }
    private static RegistryException Fails(Func<Task> f,int status)
    {
        try{f().GetAwaiter().GetResult();}
        catch(RegistryException ex){Must(ex.Status==status,$"status {ex.Status}, expected {status}: {ex.Message}");Must(ex.Message.Length>20,"message must be a sentence");return ex;}
        catch(Exception other){throw new Exception("Expected RegistryException, got "+other.GetType().Name+": "+other.Message);}
        throw new Exception("Expected RegistryException "+status+", nothing was thrown");
    }

    /// <summary>The federal register as a script: each request is answered by the next entry; every URL is recorded.</summary>
    private sealed class Script:HttpMessageHandler
    {
        public readonly List<string> Urls=new();
        private readonly Queue<Func<HttpResponseMessage>> answers=new();
        public Script Json(string body,HttpStatusCode code=HttpStatusCode.OK){answers.Enqueue(()=>new HttpResponseMessage(code){Content=new StringContent(body,Encoding.UTF8,"application/json")});return this;}
        public Script Raise(Exception ex){answers.Enqueue(()=>throw ex);return this;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.AbsoluteUri);
            if(answers.Count==0)throw new InvalidOperationException("Unexpected request to the register: "+request.RequestUri);
            return Task.FromResult(answers.Dequeue()());
        }
    }
    private static (OnlineRegistry Registry,Script Net) Online(Action<Script> prepare)
    {
        var net=new Script();prepare(net);
        return (new OnlineRegistry(new HttpClient(net),""),net);
    }
    private static string Row(long egid,string extra="",int edid=0,string street="Via Municipio",string number="13",int official=1)
        =>"""{"layerBodId":"ch.bfs.gebaeude_wohnungs_register","featureId":"@G_@D","attributes":{"egid":"@G","edid":"@D","strname":["@S"],"deinr":"@N","dplz4":6850,"dplzname":"Mendrisio","ggdename":"Mendrisio","ggdenr":5254,"gdekt":"TI","gbez":"Edificio Comunale","gkat":1060,"gklas":1220,"gstat":1004,"gbauj":null,"gbaup":8012,"garea":1282,"gkode":2720183.18,"gkodn":1081187.06,"dkode":2720176.139,"dkodn":1081184.558,"doffadr":@O,"gexpdat":"19.11.2026","ganzwhg":null,"gastw":2@X}}"""
            .Replace("@G",egid.ToString(CultureInfo.InvariantCulture)).Replace("@D",edid.ToString(CultureInfo.InvariantCulture)).Replace("@S",street).Replace("@N",number)
            .Replace("@O",official.ToString(CultureInfo.InvariantCulture)).Replace("@X",extra.Length>0?","+extra:"");
    private static string Results(params string[] rows)=>"{\"results\":["+string.Join(",",rows)+"]}";
    private static JsonElement Tree(object o)=>JsonSerializer.SerializeToElement(o);

    public static void Run(Action<string,Action> check,string root)
    {
        // ------------------------------------------------------------------ LV95 <-> WGS84
        check("GEO LV95→WGS84: 14 reference points within 5 cm of swisstopo REFRAME",()=>
        {
            double worst=0;string where="";
            foreach(var p in Reference)
            {
                var (lon,lat)=SwissCrs.ToWgs(p.E,p.N);double d=Metres(p.Lon,p.Lat,lon,lat);
                if(d>worst){worst=d;where=p.Name;}
                Must(d<=0.05,$"{p.Name}: {d:0.000} m from the reference");
            }
            Console.WriteLine($"     scarto massimo LV95→WGS84: {worst:0.000} m ({where})");
        });
        check("GEO WGS84→LV95: 14 reference points within 5 cm of swisstopo REFRAME",()=>
        {
            double worst=0;string where="";
            foreach(var p in Reference)
            {
                var (e,n)=SwissCrs.ToLv95(p.Lon,p.Lat);double d=Math.Sqrt((e-p.E)*(e-p.E)+(n-p.N)*(n-p.N));
                if(d>worst){worst=d;where=p.Name;}
                Must(d<=0.05,$"{p.Name}: {d:0.000} m from the reference");
            }
            Console.WriteLine($"     scarto massimo WGS84→LV95: {worst:0.000} m ({where})");
        });
        check("GEO round trip LV95→WGS84→LV95 stays within 5 mm on a 25 km grid over Switzerland",()=>
        {
            double worst=0;
            for(double e=2_485_000;e<=2_835_000;e+=25_000)for(double n=1_075_000;n<=1_300_000;n+=25_000)
            {
                var (lon,lat)=SwissCrs.ToWgs(e,n);var (e2,n2)=SwissCrs.ToLv95(lon,lat);
                double d=Math.Sqrt((e2-e)*(e2-e)+(n2-n)*(n2-n));worst=Math.Max(worst,d);
                Must(lon is >5.8 and <10.7&&lat is >45.7 and <47.9,$"({e},{n}) lands outside Switzerland: {lon},{lat}");
            }
            Must(worst<=0.005,$"worst round trip {worst:0.0000} m");Console.WriteLine($"     scarto massimo andata e ritorno: {worst*1000:0.0} mm");
        });
        // ------------------------------------------------------------------ coordinate input
        check("GEO coordinate input: accepted forms give the same point, with the method declared",()=>
        {
            var a=CartographyService.ParseCoordinate("2720113.5 1081027.25");
            foreach(string form in new[]{"LV95 2720113.5 / 1081027.25","2'720'113.5 1'081'027.25","2’720’113,5; 1’081’027,25","EPSG:2056 2720113.5,1081027.25"})
            {
                var b=CartographyService.ParseCoordinate(form);
                Must(JsonSerializer.Serialize(a)==JsonSerializer.Serialize(b),"different result for: "+form);
            }
            var t=Tree(a);Must(t.GetProperty("input_crs").GetString()=="EPSG:2056","crs");
            Must(Metres(8.985439244635904,45.87021695924197,t.EnumerateObject().First(p=>p.Name.StartsWith("lon",StringComparison.Ordinal)).Value.GetDouble(),
                t.EnumerateObject().First(p=>p.Name.StartsWith("lat",StringComparison.Ordinal)).Value.GetDouble())<=0.05,"Mendrisio not where REFRAME puts it");
            Must(t.GetProperty("transform_method").GetString()=="SWISS_RIGOROUS_PROJECTION"&&t.GetProperty("quality_notice").GetString()!.Contains("NON sostituisce",StringComparison.Ordinal),"the result must declare method and limits");
            var w1=Tree(CartographyService.ParseCoordinate("8.985439, 45.870217"));var w2=Tree(CartographyService.ParseCoordinate("45.870217 8.985439"));
            Must(w1.GetProperty("interpreted_order").GetString()=="lon,lat"&&w2.GetProperty("interpreted_order").GetString()=="lat,lon","order must be declared");
            double E(JsonElement x)=>x.EnumerateObject().First(p=>p.Value.ValueKind==JsonValueKind.Number&&p.Value.GetDouble()>2_000_000).Value.GetDouble();
            Must(Math.Abs(E(w1)-E(w2))<0.001&&Math.Abs(E(w1)-2720113.5)<0.2,"both orders must give the same LV95 easting near 2720113.5");
        });
        check("GEO coordinate input: everything else is refused with a sentence, never guessed",()=>
        {
            foreach(string bad in new[]{"","   ","2720113","2720113 1081027 400","abc def","2720113 abc","1081027 2720113","720113 81027","2950000 1081027","2720113 1500000",
                "0 0","8.98 8.98","45.87 45.87","-8.98 45.87","8.98 -45.87","2.35 48.85","12.49 41.90","NaN NaN","1e7 1e6","∞ 1","2720113;DROP 1081027",new string('1',200)})
            {
                var ex=Throws<ArgumentException>(()=>CartographyService.ParseCoordinate(bad));
                Must(ex.Message.Length>=15,"no explanation for: "+bad);
            }
        });
        // ------------------------------------------------------------------ EGID
        check("GEO EGID: invalid numbers never reach the register",()=>
        {
            var (reg,net)=Online(_=>{});
            foreach(long bad in new[]{0L,-1L,-11158706L,10_000_000_000L,long.MaxValue})
            {
                Throws<ArgumentException>(()=>reg.BuildingAsync(bad).GetAwaiter().GetResult());
                Throws<ArgumentException>(()=>reg.DossierAsync(bad).GetAwaiter().GetResult());
            }
            Must(net.Urls.Count==0,"an invalid EGID was sent to the register");
        });
        check("GEO EGID: a building is read as the register gives it",()=>
        {
            var (reg,net)=Online(n=>n.Json(Results(Row(11158706))));
            var b=reg.BuildingAsync(11158706).GetAwaiter().GetResult()??throw new Exception("not found");
            Must(b.Egid==11158706&&b.Street=="Via Municipio"&&b.HouseNumber=="13"&&b.Postcode==6850&&b.Municipality=="Mendrisio"&&b.MunicipalityCode==5254&&b.Canton=="TI","identity fields");
            Must(b.East==2720183.18&&b.North==1081187.06&&b.CoordinateSource=="BUILDING","building point, exactly as given");
            Must(b.ConstructionYear is null,"a missing construction year stays missing");Must(b.FootprintM2==1282,"area");Must(b.ReferenceDate=="2026-11-19","reference date");
            var u=new Uri(net.Urls.Single());
            Must(u.Host=="api3.geo.admin.ch"&&u.Scheme=="https","only the federal service is contacted");
            Must(u.Query.Contains("searchField=egid")&&u.Query.Contains("contains=false")&&u.Query.Contains("sr=2056")&&u.Query.Contains("searchText=11158706"),"exact EGID query in LV95: "+u.Query);
        });
        check("GEO EGID: not in the register → not found (null / 404), and a longer EGID that only contains the digits is ignored",()=>
        {
            var (reg,_)=Online(n=>n.Json(Results()).Json(Results(Row(111587060),Row(1115870))).Json(Results()));
            Must(reg.BuildingAsync(999999999).GetAwaiter().GetResult() is null,"empty result must be null");
            Must(reg.BuildingAsync(11158706).GetAwaiter().GetResult() is null,"rows of other EGIDs must not be taken for this one");
            Throws<KeyNotFoundException>(()=>reg.DossierAsync(999999998).GetAwaiter().GetResult());
        });
        // ------------------------------------------------------------------ duplicates
        check("GEO duplicates: several entrances of one EGID are one building with its official address",()=>
        {
            string rows=Results(Row(11158706,edid:1,street:"Via Lavizzari",number:"2",official:0),Row(11158706,edid:0,street:"Corso Bello",number:"3",official:1),
                Row(11158706,edid:1,street:"Via Lavizzari",number:"2",official:0),Row(11158706,edid:2,street:"Via Lavizzari",number:"4",official:0));
            var (reg,net)=Online(n=>n.Json(rows));
            var b=reg.BuildingAsync(11158706).GetAwaiter().GetResult()!;
            Must(b.Street=="Corso Bello"&&b.HouseNumber=="3","the official address names the building, whatever its position in the answer");
            var d=Tree(reg.DossierAsync(11158706).GetAwaiter().GetResult());
            Must(d.GetProperty("addresses").GetArrayLength()==3,"three distinct entrances, the repeated row counted once");
            Must(d.GetProperty("addresses").EnumerateArray().Count(a=>a.GetProperty("official").GetBoolean())==1,"exactly one official address");
            Must(net.Urls.Count==1,"building and sheet of the same EGID share one request (cache)");
        });
        check("GEO duplicates: one EGID is one row in the database, shared by portfolios, never twice in the same one",()=>
        {
            string temp=Path.Combine(Path.GetTempPath(),"swissfm-geo-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                var db=new SqliteStore(temp,Path.Combine(Path.GetTempPath(),"no-geopackage.gpkg"));db.InitializeNew(Path.Combine(root,"db","schema"));
                var auth=new AuthService(db);long admin=auth.BootstrapAdmin("geo-admin","Secure!AdminPassword2026");
                var actor=new Actor(admin,"geo-admin","ADMIN","");var fm=new FacilityService(db);
                long p1=Tree(fm.CreatePortfolio(actor,new PortfolioCreate("Uno"))).GetProperty("id").GetInt64(),p2=Tree(fm.CreatePortfolio(actor,new PortfolioCreate("Due"))).GetProperty("id").GetInt64();
                int keys=0;
                JsonElement Add(long pid,long egid,double? e,double? n,double? lon,double? lat,string? src="BUILDING")
                    =>Tree(fm.AddBuilding(actor,new BuildingAdd(pid,egid,null,"2025-01-01",null),"geo-reference-key-"+(++keys).ToString("D6"),(new string((char)('a'+keys),64)),
                        new NewBuildingFacts("Via Municipio 13","Mendrisio","TI",null,1282,e,n,lon,lat,"2026-11-19",src)));
                var first=Add(p1,11158706,2720183.18,1081187.06,8.98634,45.87164);
                Must(first.GetProperty("created").GetBoolean()&&first.GetProperty("located").GetBoolean(),"first add creates and locates");
                Throws<InvalidOperationException>(()=>Add(p1,11158706,2720183.18,1081187.06,8.98634,45.87164));
                var second=Add(p2,11158706,2720000,1081000,8.98,45.87);
                Must(!second.GetProperty("created").GetBoolean()&&second.GetProperty("building_id").GetInt64()==first.GetProperty("building_id").GetInt64(),"second portfolio reuses the same building");
                using var c=db.Read();
                Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM buildings WHERE egid=11158706")==1,"one building row per EGID");
                Must(Convert.ToDouble(SqliteStore.Scalar(c,null,"SELECT lv95_e FROM buildings WHERE egid=11158706"),CultureInfo.InvariantCulture)==2720183.18,"the stored coordinates are those of the first reading, not silently replaced");
                Throws<ArgumentException>(()=>Add(p1,0,null,null,null,null));Throws<ArgumentException>(()=>Add(p1,-5,null,null,null,null));
                // anomalous positions: nothing is stored instead of something wrong
                foreach(var (egid,e,n,lon,lat) in new (long,double?,double?,double?,double?)[]{(201,null,null,null,null),(202,0,0,0,0),(203,1081187.06,2720183.18,45.87,8.98),
                    (204,2720183.18,1081187.06,null,null),(205,2720183.18,null,8.98,45.87),(206,2720183.18,1081187.06,2.35,48.85),(207,600000,200000,7.44,46.95),(208,double.NaN,double.NaN,double.NaN,double.NaN)})
                {
                    var r=Add(p1,egid,e,n,lon,lat);
                    Must(!r.GetProperty("located").GetBoolean()&&r.GetProperty("coordinate_source").ValueKind==JsonValueKind.Null,$"EGID {egid}: an unusable position must be reported as not located");
                    Must(SqliteStore.Count(c,null,"SELECT COUNT(*) FROM buildings WHERE egid=@p0 AND lv95_e IS NULL AND lv95_n IS NULL AND lat IS NULL AND lon IS NULL",egid)==1,$"EGID {egid}: no coordinate may be stored");
                }
                var entrance=Add(p1,209,2720176.139,1081184.558,8.98625,45.87162,"ENTRANCE");
                Must(entrance.GetProperty("located").GetBoolean()&&entrance.GetProperty("coordinate_source").GetString()=="ENTRANCE","an entrance point is stored and declared as such");
            }
            finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();foreach(string f in new[]{temp,temp+"-wal",temp+"-shm"})if(File.Exists(f))File.Delete(f);}
        });
        // ------------------------------------------------------------------ anomalous answers about one building
        check("GEO anomalies: unusable building point → entrance point, declared; both unusable → no position at all",()=>
        {
            (string Case,string Extra,string? Source)[] cases=
            {
                ("building point missing","\"gkode\":null,\"gkodn\":null","ENTRANCE"),
                ("building point zero","\"gkode\":0,\"gkodn\":0","ENTRANCE"),
                ("building point swapped","\"gkode\":1081187.06,\"gkodn\":2720183.18","ENTRANCE"),
                ("building point in LV03","\"gkode\":720183.18,\"gkodn\":81187.06","ENTRANCE"),
                ("building point as text","\"gkode\":\"2720183.18\",\"gkodn\":\"1081187.06\"","BUILDING"),
                ("both missing","\"gkode\":null,\"gkodn\":null,\"dkode\":null,\"dkodn\":null",null),
                ("both outside Switzerland","\"gkode\":2100000,\"gkodn\":1081187,\"dkode\":2720176,\"dkodn\":1500000",null),
                ("only one axis","\"gkodn\":null,\"dkode\":null",null),
                ("not numbers","\"gkode\":\"est\",\"gkodn\":[1],\"dkode\":{},\"dkodn\":true",null),
            };
            long egid=30000000;
            foreach(var k in cases)
            {
                egid++;var (reg,_)=Online(n=>n.Json(Results(Row(egid,k.Extra))));
                var b=reg.BuildingAsync(egid).GetAwaiter().GetResult()!;
                Must(b.CoordinateSource==k.Source,$"{k.Case}: source {b.CoordinateSource??"none"}, expected {k.Source??"none"}");
                if(k.Source is null)Must(b.East is null&&b.North is null,k.Case+": a position was produced");
                else Must(b.East is >=2_400_000 and <=2_900_000&&b.North is >=1_000_000 and <=1_400_000,k.Case+": position outside Switzerland");
                if(k.Source=="ENTRANCE")Must(b.East==2720176.139&&b.North==1081184.558,k.Case+": must be exactly the entrance point");
                var g=Tree(reg.DossierAsync(egid).GetAwaiter().GetResult());
                var building=g.GetProperty("building");
                Must((building.GetProperty("longitude").ValueKind==JsonValueKind.Null)==(k.Source is null),k.Case+": sheet longitude");
                Must(g.GetProperty("geography").GetProperty("point_type").GetString()!.Contains(k.Source switch{"BUILDING"=>"edificio","ENTRANCE"=>"ingresso",_=>"non"},StringComparison.Ordinal),k.Case+": the sheet must say which point it shows");
                Must((g.GetProperty("geography").GetProperty("geo_admin_url").ValueKind==JsonValueKind.Null)==(k.Source is null),k.Case+": no map link without a position");
            }
        });
        check("GEO anomalies: impossible attributes are dropped, not repaired; missing ones stay missing",()=>
        {
            var (reg,_)=Online(n=>n.Json(Results(Row(31000001,"\"gbauj\":0,\"garea\":-40,\"ganzwhg\":-3,\"gvol\":0,\"gexpdat\":\"31.02.2026\",\"ggdename\":\"-\",\"gbez\":\"   \"")))
                                    .Json(Results(Row(31000002,"\"gbauj\":9999,\"garea\":\"abc\",\"dplz4\":\"sei\"")))
                                    .Json(Results(Row(31000003,"\"gbauj\":1250,\"garea\":0.5,\"ganzwhg\":12")))
                                    .Json(Results("{\"featureId\":\"31000004_0\",\"attributes\":{\"egid\":\"31000004\"}}")));
            var a=reg.BuildingAsync(31000001).GetAwaiter().GetResult()!;
            Must(a.ConstructionYear is null&&a.FootprintM2 is null&&a.ReferenceDate is null&&a.Municipality is null&&a.Designation is null,"year 0, negative area, impossible date, placeholder names");
            var d=Tree(reg.DossierAsync(31000001).GetAwaiter().GetResult());
            Must(d.GetProperty("building").GetProperty("dwellings_declared").ValueKind==JsonValueKind.Null&&d.GetProperty("building").GetProperty("volume_m3").ValueKind==JsonValueKind.Null,"negative dwellings and zero volume are not shown");
            Must(d.GetProperty("dwellings").GetProperty("detail_available").GetBoolean()==false,"the sheet must say the dwelling detail was not requested");
            Must(d.GetProperty("energy").GetProperty("measured_consumption_available").GetBoolean()==false&&d.GetProperty("provenance").GetProperty("estimated_costs_included").GetBoolean()==false,"no measured or estimated values are claimed");
            var b=reg.BuildingAsync(31000002).GetAwaiter().GetResult()!;Must(b.ConstructionYear is null&&b.FootprintM2 is null&&b.Postcode is null,"year 9999, text area, text postcode");
            var c=reg.BuildingAsync(31000003).GetAwaiter().GetResult()!;Must(c.ConstructionYear==1250&&c.FootprintM2==0.5,"an old but possible year and a small area are kept as given");
            var e=reg.BuildingAsync(31000004).GetAwaiter().GetResult()!;
            Must(e.Egid==31000004&&e.Street is null&&e.Municipality is null&&e.East is null&&e.ConstructionYear is null,"a row with only the EGID gives a building with nothing else");
        });
        // ------------------------------------------------------------------ register not available
        check("GEO service down: every failure is an explicit error, never 'not found' and never data",()=>
        {
            long egid=40000000;
            void Case(string name,int status,Action<Script> prepare)
            {
                egid++;var (reg,net)=Online(prepare);long id=egid;
                Fails(()=>reg.BuildingAsync(id),status);
                // the failure is not remembered: the next attempt asks again and succeeds
                net.Json(Results(Row(id)));Must(reg.BuildingAsync(id).GetAwaiter().GetResult() is not null,name+": recovery after the failure");
            }
            Case("connection refused",503,n=>n.Raise(new HttpRequestException("connection refused")));
            Case("name not resolved",503,n=>n.Raise(new HttpRequestException("No such host is known")));
            Case("no answer in time",503,n=>n.Raise(new TaskCanceledException("timeout")));
            Case("HTTP 500",502,n=>n.Json("{\"error\":\"internal\"}",HttpStatusCode.InternalServerError));
            Case("HTTP 503",502,n=>n.Json("Service Unavailable",HttpStatusCode.ServiceUnavailable));
            Case("HTTP 429 from the service",502,n=>n.Json("{}",(HttpStatusCode)429));
            Case("HTTP 404",502,n=>n.Json("{}",HttpStatusCode.NotFound));
            Case("HTML page",502,n=>n.Json("<html><body>Wartung / Manutenzione</body></html>"));
            Case("empty body",502,n=>n.Json(""));
            Case("truncated JSON",502,n=>n.Json("{\"results\":[{\"attributes\":{\"egid\":\""));
            Case("JSON without results",502,n=>n.Json("{\"status\":\"error\",\"detail\":\"maintenance\"}"));
            Case("results is not a list",502,n=>n.Json("{\"results\":\"none\"}"));
            Case("a list instead of an object",502,n=>n.Json("[]"));
            Case("answer larger than 512 kB",502,n=>n.Json("{\"results\":[],\"pad\":\""+new string('x',600_000)+"\"}"));
        });
        check("GEO service down: search and sheet fail the same way; a short query asks nothing",()=>
        {
            var (reg,net)=Online(n=>n.Raise(new HttpRequestException("down")).Raise(new HttpRequestException("down")).Json("<html/>"));
            Fails(()=>reg.SearchAsync("Via Municipio 13 Mendrisio"),503);Fails(()=>reg.DossierAsync(11158706),503);Fails(()=>reg.SearchAsync("11158706"),502);
            int before=net.Urls.Count;
            foreach(string q in new[]{"",""," ","x",null!})Must(Tree(reg.SearchAsync(q).GetAwaiter().GetResult()).GetProperty("items").GetArrayLength()==0,"short query must give an empty list");
            Must(net.Urls.Count==before,"a query under two characters must not reach the register");
        });
        check("GEO service limits: the 16th request in a minute is refused locally (429); repeated questions cost nothing",()=>
        {
            var net=new Script();for(int i=0;i<15;i++)net.Json(Results(Row(50000001+i)));
            var reg=new OnlineRegistry(new HttpClient(net),"");
            for(int i=0;i<15;i++)Must(reg.BuildingAsync(50000001+i).GetAwaiter().GetResult() is not null,"request "+i);
            for(int i=0;i<15;i++)Must(reg.BuildingAsync(50000001+i).GetAwaiter().GetResult() is not null,"cached "+i);
            Must(net.Urls.Count==15,"cached answers must not be requested again");
            var ex=Fails(()=>reg.BuildingAsync(50000099),429);Must(ex.Message.Contains("attendere",StringComparison.Ordinal),"the message must say to wait");
            Must(net.Urls.Count==15,"the refused request must not reach the register");
        });
        // ------------------------------------------------------------------ address search
        check("GEO search: addresses are read exactly; the postal locality is never presented as the municipality",()=>
        {
            string body="""
            {"results":[
             {"attrs":{"label":"Via Municipio 13 <b>6850 Mendrisio</b>","detail":"via municipio 13 6850 mendrisio 5254 mendrisio ch ti","featureId":"11158706_0","num":13,"x":1081184.5,"y":2720176.25,"lat":45.87,"lon":8.98}},
             {"attrs":{"label":"Via Municipio 9a <b>6850 Mendrisio</b>","detail":"via municipio 9a 6850 mendrisio 5254 mendrisio ch ti","featureId":"400009296_0","num":9,"x":1081200.0,"y":2720150.0}},
             {"attrs":{"label":"Via ai Grotti # <b>6862 Rancate</b>","detail":"via ai grotti # 6862 rancate 5254 mendrisio ch ti","featureId":"191826446_0","num":0,"x":1081289.5,"y":2718805.25}},
             {"attrs":{"label":"Via ai Grotti # <b>6862 Rancate</b>","detail":"via ai grotti # 6862 rancate 5254 mendrisio ch ti","featureId":"191826446_0","num":0,"x":1081289.5,"y":2718805.25}},
             {"attrs":{"label":"Senza coordinate 1 <b>6850 Mendrisio</b>","detail":"senza coordinate 1 6850 mendrisio 5254 mendrisio ch ti","featureId":"777_0","num":1,"x":0,"y":0}},
             {"attrs":{"label":"Coordinate scambiate 2 <b>6850 Mendrisio</b>","featureId":"778_0","num":2,"x":2720176.25,"y":1081184.5}},
             {"attrs":{"label":"Senza identificativo 3 <b>6850 Mendrisio</b>","featureId":"abc_0","num":3,"x":1081184.5,"y":2720176.25}},
             {"attrs":{"label":"Identificativo assente 4 <b>6850 Mendrisio</b>","num":4,"x":1081184.5,"y":2720176.25}},
             {"attrs":{"label":"EGID zero <b>6850 Mendrisio</b>","featureId":"0_0","x":1081184.5,"y":2720176.25}},
             {"weight":1},
             "testo"
            ]}
            """;
            var (reg,net)=Online(n=>n.Json(body));
            var items=Tree(reg.SearchAsync("  via municipio & layer=evil  ").GetAwaiter().GetResult()).GetProperty("items").EnumerateArray().ToList();
            Must(items.Count==5,"five usable results expected, got "+items.Count);
            string S(JsonElement e,string n)=>e.GetProperty(n).ValueKind==JsonValueKind.Null?"<null>":e.GetProperty(n).ToString();
            Must(S(items[0],"street")=="Via Municipio"&&S(items[0],"house_number")=="13"&&S(items[0],"postcode")=="6850"&&S(items[0],"locality")=="Mendrisio"&&S(items[0],"egid")=="11158706","first address");
            Must(S(items[1],"street")=="Via Municipio 9a"||(S(items[1],"street")=="Via Municipio"&&S(items[1],"house_number")=="9a"),"a lettered number is not cut: "+S(items[1],"street")+" / "+S(items[1],"house_number"));
            Must(S(items[2],"street")=="Via ai Grotti"&&S(items[2],"house_number")=="<null>","'#' means no house number: "+S(items[2],"street"));
            Must(S(items[2],"locality")=="Rancate"&&S(items[2],"municipality")==""&&S(items[2],"municipality_code")=="5254","Rancate is a locality of municipality 5254; its name is not guessed");
            Must(items.All(i=>S(i,"municipality")==""),"the search never names a municipality");
            Must(Math.Abs(items[0].GetProperty("east_lv95").GetDouble()-2720176.25)<0.001&&Math.Abs(items[0].GetProperty("north_lv95").GetDouble()-1081184.5)<0.001,"in this service y is the easting and x the northing");
            Must(S(items[3],"lon")=="<null>"&&S(items[3],"lat")=="<null>"&&S(items[4],"lon")=="<null>","zero or swapped coordinates give a result without a position, not a wrong one");
            string url=net.Urls.Single();
            Must(url.Contains("origins=address")&&url.Contains("sr=2056")&&!url.Contains("&layer=evil")&&url.Contains("%26"),"the typed text is one escaped parameter: "+url);
        });
        check("GEO search: what counts as an EGID",()=>
        {
            var (reg,net)=Online(n=>n.Json(Results(Row(11158706))).Json(Results(Row(2001))).Json("{\"results\":[]}").Json("{\"results\":[]}"));
            Must(Tree(reg.SearchAsync("11158706").GetAwaiter().GetResult()).GetProperty("items").GetArrayLength()==1&&net.Urls[0].Contains("MapServer/find"),"five or more digits: looked up as EGID");
            Must(Tree(reg.SearchAsync("EGID 2001").GetAwaiter().GetResult()).GetProperty("items")[0].GetProperty("egid").GetInt64()==2001&&net.Urls[1].Contains("searchText=2001"),"'EGID 2001' is an EGID");
            reg.SearchAsync("6850").GetAwaiter().GetResult();Must(net.Urls[2].Contains("SearchServer"),"four digits are a postcode: address search");
            reg.SearchAsync("egid 12345678901").GetAwaiter().GetResult();Must(net.Urls[3].Contains("SearchServer"),"eleven digits are not an EGID");
        });
    }
}
