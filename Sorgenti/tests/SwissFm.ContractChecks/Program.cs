using SwissFm.Domain;
using SwissFm.Infrastructure;
using SwissFm.Application;
using SwissFm.Geo;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

/// <summary>
/// Deterministic contract and security smoke runner. Unlike tests using mocked SQLite,
/// these use the original real schema and a signed SYNTHETIC v0.9.3 fixture.
/// Invoke from repository root: dotnet run --project tests/SwissFm.ContractChecks
/// </summary>
static class Program
{
    private static int passed=0,failed=0,skipped=0;
    private static readonly string? OnlyFilter=Environment.GetEnvironmentVariable("SWISSFM_CHECK_FILTER");   // v0.4.43 · optional: run only the checks whose name contains this text (the full run takes 3-4 minutes)
    private static void Check(string name,Action test)
    {
        if(Filtered(name))return;
        try {test();Console.WriteLine("PASS "+name);passed++;}
        catch(Exception ex){Console.Error.WriteLine("FAIL "+name+": "+ex);failed++;}
    }
    /// <summary>v0.4.43 (ST-6) · A check left out by SWISSFM_CHECK_FILTER is NOT silent: it prints «SKIP name: filtro SWISSFM_CHECK_FILTER» and counts as skipped, so the inventory of the skips (tools/inventario_skip.py) sees it and calls it critical (an unclassified reason): a filtered run is never evidence.</summary>
    private static bool Filtered(string name)
    {
        if(OnlyFilter is not { Length: > 0 }||name.Contains(OnlyFilter,StringComparison.Ordinal))return false;
        Console.WriteLine("SKIP "+name+": filtro SWISSFM_CHECK_FILTER");skipped++;
        return true;
    }
    private static void GeoCheck(string name,string gpkgPath,Action test)
    {
        if(Filtered(name))return;
        if(!File.Exists(gpkgPath))
        {
            if(Environment.GetEnvironmentVariable("SWISSFM_REQUIRE_GPKG")=="1")
            {
                Console.Error.WriteLine("FAIL "+name+": trusted GeoPackage missing"); failed++;
            }
            else
            {
                Console.WriteLine("SKIP "+name+": trusted GeoPackage absent (source-only build)");skipped++;
            }
            return;
        }
        Check(name,test);
    }
    private static void Equal<T>(T expected,T actual,string name)
    {
        if(!EqualityComparer<T>.Default.Equals(expected,actual))
            throw new Exception($"{name}: expected={expected}, actual={actual}");
    }
    private static void Must(bool value,string reason)
    {
        if(!value)throw new Exception(reason);
    }
    private static void ThrowsAny(Action f,params Type[] types)
    {
        try{f();}catch(Exception ex) when(types.Any(t=>t.IsInstanceOfType(ex))){return;}
        throw new Exception("Expected one of "+string.Join(",",types.Select(t=>t.Name)));
    }
    private static void Throws<T>(Action f) where T:Exception
    {
        try{f();}catch(T){return;}throw new Exception("Expected "+typeof(T).Name);
    }
    private static string Root()
    {
        var p=new DirectoryInfo(Directory.GetCurrentDirectory());
        while(p!=null && !File.Exists(Path.Combine(p.FullName,"SwissFm.sln")))p=p.Parent;
        return p?.FullName??throw new DirectoryNotFoundException("Start in repository root");
    }
    private static void Main()
    {
        string root=Root();
        string fixture=Path.Combine(root,"fixtures","management_synthetic_2025.sqlite");
        var gold=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"fixtures","ledger_golden_expected.json"))).RootElement;
        var store=new SqliteStore(fixture,Path.Combine(root,"data","gestionale_fm_ticino.gpkg"));
        Check("Money 100.00 => 10000 rappen",()=>Equal(10000L,Money.Parse("100.00").Rappen,"100 CHF"));
        Check("Money CHF separators",()=>Equal(123450L,Money.Parse("1'234,50").Rappen,"separator"));
        Check("Money rejects milli-rappen",()=>Throws<ArgumentException>(()=>Money.Parse("5.005")));
        Check("Money rejects negative unless credit",()=>Throws<ArgumentException>(()=>Money.Parse("-3.00")));
        Check("Money handles credit notes",()=>Equal(-300L,Money.Parse("-3.00",true).Rappen,"credit"));
        Check("Unicode MÜLLER=Müller",()=>Equal(CanonicalInvoice.Canonical("MÜLLER SA"),CanonicalInvoice.Canonical("Müller SA"),"casefold"));
        Check("Unicode Straße=STRASSE",()=>Equal(CanonicalInvoice.Canonical("Straße"),CanonicalInvoice.Canonical("STRASSE"),"casefold"));
        Check("Unicode fullwidth NFKC",()=>Equal(CanonicalInvoice.Canonical("Ｆ-２０２５-１"),CanonicalInvoice.Canonical("F-2025-1"),"NFKC"));
        Check("Unicode golden cases",()=>
        {
            using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"fixtures","unicode_casefold_golden.json")));
            foreach(var x in doc.RootElement.GetProperty("cases").EnumerateArray())
                // v0.4.19: the comparison key also leaves out spaces and format characters (the golden file has Python's NFKC + casefold)
                Equal(x.GetProperty("canonical").GetString()!.Replace(" ",""),CanonicalInvoice.Canonical(x.GetProperty("input").GetString()!),"unicode case");
        });
        Check("Certified ledger signature byte parity",()=>
        {
            using var c=store.Read();
            var signature=LedgerSignature.Compute(c,null,1,2025,1);
            Equal(gold.GetProperty("expected_signature_sha256").GetString()!,signature,"ledger digest");
        });
        Check("Portfolio overview null-vs-zero and certified 100 CHF",()=>
        {
            object result=new PortfolioService(store).Overview(new Actor(2,"reviewer","MANAGER",""),1,2025);
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(result));
            var obj=doc.RootElement;
            Equal("COMPLETE",obj.GetProperty("data_state").GetString(),"state");
            Equal(100m,obj.GetProperty("portfolio_total_chf").GetDecimal(),"total CHF");
            Equal(1m,obj.GetProperty("portfolio_chf_per_gf_m2").GetDecimal(),"CHF/GF");
        });
        Check("Cross-portfolio access denied by membership",()=>
        {
            using var c=store.Read();
            Must(AuthService.CanBuilding(c,null,new Actor(1,"writer","MANAGER",""),1,1),"member should access portfolio 1");
            Must(!AuthService.CanBuilding(c,null,new Actor(1,"writer","MANAGER",""),2,1),"must reject foreign portfolio");
        });
        Check("Cartography LV95 entry accepts Swiss digit-grouping",()=>
        {
            var c=CartographyService.ParseCoordinate("LV95: 2'713'759.088 / 1'090'207.807");
            Equal("EPSG:2056",c.input_crs,"LV95 input");
            Must(Math.Abs(c.east_lv95-2713759.088)<0.0001 && Math.Abs(c.north_lv95-1090207.807)<0.0001,
                "LV95 coordinates must be retained without polynomial roundtrip");
            Must(c.longitude_wgs84>8 && c.longitude_wgs84<10,"invalid output longitude");
        });
        Check("Cartography WGS84 supports both input orders",()=>
        {
            var a=CartographyService.ParseCoordinate("WGS84 8.98, 46.00");
            var b=CartographyService.ParseCoordinate("46.00 / 8.98");
            Equal("EPSG:4326",a.input_crs,"WGS84 input");
            Equal("lat,lon",b.interpreted_order,"lat lon recognized");
            Must(Math.Abs(a.east_lv95-b.east_lv95)<0.01,"same geographic point");
            Throws<ArgumentException>(()=>CartographyService.ParseCoordinate("WGS84 200 / 46"));
        });
        Check("Cartography invalid and ambiguous coordinates rejected",()=>
        {
            Throws<ArgumentException>(()=>CartographyService.ParseCoordinate("2713759 46"));
            Throws<ArgumentException>(()=>CartographyService.ParseCoordinate("LV95 2713759 / 999999999"));
            Throws<ArgumentException>(()=>CartographyService.ParseCoordinate("WGS84 NaN,Infinity"));
        });
        GeoCheck("Cartography bbox category totals conserve REA point population",store.GeoPackagePath,()=>
        {
            var carto=new CartographyService(store);
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(carto.AreaSummary("8.85,45.95,9.05,46.06")));
            var json=doc.RootElement;
            long total=json.GetProperty("total_buildings").GetInt64();
            Must(total>1000,"unexpectedly empty point selection");
            long categories=json.GetProperty("categories").EnumerateArray().Sum(x=>x.GetProperty("count").GetInt64());
            Equal(total,categories+json.GetProperty("without_category").GetInt64(),"area categories sum");
            Equal("REA_COORDINATE_POINT_INSIDE_BBOX",json.GetProperty("inclusion").GetString(),"point based inclusion");
            Throws<ArgumentException>(()=>carto.AreaSummary("8.9,46.0,8.0,46.1"));
        });
        Check("REA map filter validation rejects inconsistent numeric ranges",()=>
        {
            Throws<ArgumentException>(()=>new ReaMapFilter(1030,2020,1990,null,null).Validate());
            Throws<ArgumentException>(()=>new ReaMapFilter(1030,null,null,500,100).Validate());
            Throws<ArgumentException>(()=>new ReaMapFilter(1030,null,null,double.NaN,200).Validate());
            Throws<ArgumentException>(()=>new ReaMapFilter(-1,null,null,null,null).Validate());
        });
        GeoCheck("REA viewport filter count matches area summary after construction/SUP/category filtering",store.GeoPackagePath,()=>
        {
            const string bbox="8.85,45.95,9.05,46.06";
            var viewport=new GeoCatalogue(store).Viewport(bbox,10,300,"",1030,1900,2026,50,3000);
            var summary=new CartographyService(store).AreaSummary(bbox,1030,1900,2026,50,3000);
            using var vd=JsonDocument.Parse(JsonSerializer.Serialize(viewport));
            using var ad=JsonDocument.Parse(JsonSerializer.Serialize(summary));
            long count=vd.RootElement.GetProperty("metadata").GetProperty("total_in_bbox").GetInt64();
            Equal(count,ad.RootElement.GetProperty("total_buildings").GetInt64(),"map filter parity");
            Equal(count,vd.RootElement.GetProperty("metadata").GetProperty("represented_buildings").GetInt64(),"no missing clusters");
            long represented=vd.RootElement.GetProperty("features").EnumerateArray().Sum(feature=>
                feature.GetProperty("properties").GetProperty("count").GetInt64());
            Equal(count,represented,"filtered cluster count");
        });
        GeoCheck("REA points include real construction year and null-safe SUP metadata",store.GeoPackagePath,()=>
        {
            var viewport=new GeoCatalogue(store).Viewport("8.92,45.95,8.97,45.99",17,900);
            using var vd=JsonDocument.Parse(JsonSerializer.Serialize(viewport));
            var features=vd.RootElement.GetProperty("features").EnumerateArray().ToArray();
            Must(features.Length>0,"expected some buildings");
            if(vd.RootElement.GetProperty("metadata").GetProperty("aggregation").GetString()=="BUILDINGS")
                Must(features.All(f=>f.GetProperty("properties").TryGetProperty("construction_year",out _)),
                    "missing year provenance in point payload");
        });
        Check("Swiss map approximation for sample LV95",()=>
        {
            var (lon,lat)=SwissCrs.ToWgs(2_715_000,1_115_000);
            var (e,n)=SwissCrs.ToLv95(lon,lat);
            Must(Math.Abs(e-2_715_000)<4 && Math.Abs(n-1_115_000)<4,"map-only approximation deviation");
        });
        Check("SQLite busy lock and concurrent meter insert",()=>
        {
            var temp=Path.Combine(Path.GetTempPath(),"swissfm-contract-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,temp);
                var copy=new SqliteStore(temp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var act=new Actor(1,"writer","MANAGER","");
                var meter=new FacilityService(copy).CreateMeter(act,new MeterCreate(1,1,"M-CONCURRENT","water","m3","TEST"));
                using var v=JsonDocument.Parse(JsonSerializer.Serialize(meter));
                long mid=v.RootElement.GetProperty("id").GetInt64();
                var inputs=new[]{new MeterReading(1,mid,"2025-01-01","2025-06-30","5.123","TEST-A"),
                    new MeterReading(1,mid,"2025-03-01","2025-09-30","7.123","TEST-B")};
                var tasks=inputs.Select(m=>Task.Run(()=>
                {
                    try {new FacilityService(copy).AddMeterReading(act,m);return true;}
                    catch(InvalidOperationException){return false;}
                    catch(SqliteException){return false;}
                })).ToArray();
                Task.WaitAll(tasks);
                Equal(1,tasks.Count(t=>t.Result),"one allowed insert");
                using var c=copy.Read();
                Equal(1L,SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_meter_consumption WHERE meter_id=@p0",mid),"one meter row");
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        });
        Check("Existing Python scrypt password is NOT silently accepted",()=>
        {
            var temp=Path.Combine(Path.GetTempPath(),"swissfm-auth-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,temp);
                var copy=new SqliteStore(temp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var auth=new AuthService(copy);
                Must(auth.Login("writer","Writer!UniqueTest123") is null,"legacy hash must require controlled reset");
                auth.ResetExisting(1,"NewStrong!PasswordExample");
                Must(auth.Login("writer","NewStrong!PasswordExample") is not null,"new auth login failed");
                Must(auth.Login("writer","Writer!UniqueTest123") is null,"legacy credentials still accepted");
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        });
        GeoCheck("GeoPackage read-only status / 197857 buildings",store.GeoPackagePath,()=>
        {
            using var c=store.GeoRead();
            Equal(197857L,SqliteStore.Count(c,null,"SELECT COUNT(*) FROM edificio"),"total edifici");
            Throws<SqliteException>(()=>SqliteStore.Execute(c,null,"CREATE TABLE should_not_exist(x INT)"));
        });
        GeoCheck("Geo viewport GRID covers all visible buildings",store.GeoPackagePath,()=>
        {
            var result=new GeoCatalogue(store).Viewport("8.85,45.95,9.05,46.06",10,750);
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(result));
            var json=doc.RootElement;
            Equal("FeatureCollection",json.GetProperty("type").GetString(),"GeoJSON feature collection");
            var meta=json.GetProperty("metadata");
            Equal("GRID",meta.GetProperty("aggregation").GetString(),"clustered at low zoom");
            Must(meta.GetProperty("total_in_bbox").GetInt64()>0,"empty Ticino viewport");
            Must(!meta.GetProperty("truncated").GetBoolean(),"grid unexpectedly truncated");
            long represented=0;
            foreach(var feature in json.GetProperty("features").EnumerateArray())
            {
                var p=feature.GetProperty("properties");
                Equal("cluster",p.GetProperty("kind").GetString(),"cluster property");
                represented+=p.GetProperty("count").GetInt64();
            }
            Equal(meta.GetProperty("total_in_bbox").GetInt64(),represented,"cluster sum must equal population");
        });
        GeoCheck("Geo viewport and area summary use identical WGS84 membership",store.GeoPackagePath,()=>
        {
            var catalogue=new GeoCatalogue(store);
            var cartography=new CartographyService(store);
            foreach(var bbox in new[]{"8.85,45.95,9.05,46.06","8.935,45.96,8.945,45.97",
                                    "8.80,45.90,9.30,46.20"})
            {
                using var view=JsonDocument.Parse(JsonSerializer.Serialize(catalogue.Viewport(bbox,10,750)));
                using var area=JsonDocument.Parse(JsonSerializer.Serialize(cartography.AreaSummary(bbox)));
                var meta=view.RootElement.GetProperty("metadata");
                long exact=area.RootElement.GetProperty("total_buildings").GetInt64();
                Equal(exact,meta.GetProperty("total_in_bbox").GetInt64(),"viewport/area agreement "+bbox);
                Equal(exact,meta.GetProperty("represented_buildings").GetInt64(),"represented coverage "+bbox);
                Must(!meta.GetProperty("truncated").GetBoolean(),"truncated clusters");
                long fromFeatures=view.RootElement.GetProperty("features").EnumerateArray().Sum(f=>
                    f.GetProperty("properties").GetProperty("count").GetInt64());
                Equal(exact,fromFeatures,"cluster counts "+bbox);
            }
        });
        GeoCheck("Small cluster limit never hides visible REA buildings",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(
                new GeoCatalogue(store).Viewport("8.85,45.95,9.05,46.06",10,1)));
            var meta=doc.RootElement.GetProperty("metadata");
            Must(!meta.GetProperty("truncated").GetBoolean(),"cluster truncated at limit=1");
            Equal(1,doc.RootElement.GetProperty("features").GetArrayLength(),"one covering cluster");
            Equal(meta.GetProperty("total_in_bbox").GetInt64(),
                  meta.GetProperty("represented_buildings").GetInt64(),"low limit coverage");
        });
        GeoCheck("Geo viewport BUILDINGS returns EGIDs at high zoom",store.GeoPackagePath,()=>
        {
            var geo=new GeoCatalogue(store);
            using var c=store.GeoRead();
            var r=SqliteStore.Row(c,null,"SELECT coord_e, coord_n FROM edificio WHERE egid=728736")
                ??throw new Exception("Known EGID missing");
            var (lon,lat)=SwissCrs.ToWgs(Convert.ToDouble(r["coord_e"]),Convert.ToDouble(r["coord_n"]));
            string bbox=string.Join(",",new[]{lon-0.0002d,lat-0.0002d,lon+0.0002d,lat+0.0002d}
                .Select(v=>v.ToString("R",CultureInfo.InvariantCulture)));
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(geo.Viewport(bbox,17,900)));
            Equal("BUILDINGS",doc.RootElement.GetProperty("metadata").GetProperty("aggregation").GetString(),"building mode");
            Must(doc.RootElement.GetProperty("features").EnumerateArray().Any(f=>
                f.GetProperty("properties").GetProperty("egid").GetInt64()==728736L),"selected EGID absent in viewport");
        });
        Check("REA civic key normalizes suffix and punctuation",()=>
        {
            Equal("15A",GeoSearchService.CivicKey("15/a"),"number suffix");
            Equal("150",GeoSearchService.CivicKey("150"),"150 must stay distinct");
            Must(GeoSearchService.CivicKey("15")!=GeoSearchService.CivicKey("150"),"civic overlap");
        });
        GeoCheck("REA professional search Via Casoro 14 -> EGID 728736",store.GeoPackagePath,()=>
        {
            var result=new GeoSearchService(store).Search("Via Casoro 14");
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(result));
            var root=doc.RootElement;
            Must(root.GetProperty("total_addresses").GetInt64()>0,"No civic match");
            Must(root.GetProperty("items").EnumerateArray().Any(x=>
                x.GetProperty("egid").GetInt64()==728736 &&
                x.GetProperty("house_number").GetString()=="14"),"Via Casoro 14 mapping");
        });
        GeoCheck("REA professional search Via Campagna 15 Camorino",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new GeoSearchService(store).Search("Via Campagna 15 Camorino")));
            Must(doc.RootElement.GetProperty("items").EnumerateArray().Any(x=>
                x.GetProperty("egid").GetInt64()==690099 &&
                x.GetProperty("house_number").GetString()=="15"),"Camorino EGID absent");
        });
        GeoCheck("REA EGID exact search returns street and house number",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new GeoSearchService(store).Search("728736")));
            Must(doc.RootElement.GetProperty("items").EnumerateArray().Any(x=>
                x.GetProperty("street").GetString()=="Via Casoro" &&
                x.GetProperty("house_number").GetString()=="14"),"EGID address mismatch");
        });
        GeoCheck("REA fuzzy Lugao proposes Lugano",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new GeoSearchService(store).Search("Lugao",1,5)));
            Equal("Lugano",doc.RootElement.GetProperty("did_you_mean").GetString()!,"municipality correction");
            Must(doc.RootElement.GetProperty("total_buildings").GetInt64()>0,"no buildings after correction");
        });
        GeoCheck("REA address pagination and count invariants",store.GeoPackagePath,()=>
        {
            var search=new GeoSearchService(store);
            using var one=JsonDocument.Parse(JsonSerializer.Serialize(search.Search("Lugano",1,1)));
            using var two=JsonDocument.Parse(JsonSerializer.Serialize(search.Search("Lugano",2,1)));
            Must(one.RootElement.GetProperty("has_more").GetBoolean(),"missing next page");
            Must(one.RootElement.GetProperty("total_addresses").GetInt64()>=
                 one.RootElement.GetProperty("total_buildings").GetInt64(),"more buildings than entrances");
            long e1=one.RootElement.GetProperty("items")[0].GetProperty("egid").GetInt64();
            long e2=two.RootElement.GetProperty("items")[0].GetProperty("egid").GetInt64();
            // The same building can own several entrances: compare the actual address identifier.
            string first=one.RootElement.GetProperty("items")[0].ToString();
            string second=two.RootElement.GetProperty("items")[0].ToString();
            Must(first!=second,"pagination repeats an identical entrance");
        });
        Check("REA search rejects invalid page and blank request",()=>
        {
            var search=new GeoSearchService(store);
            Throws<ArgumentException>(()=>search.Search(" "));
            Throws<ArgumentException>(()=>search.Search("Lugano",0));
            Throws<ArgumentException>(()=>search.Search("Lugano",1,51));
        });
        Check("Geo viewport rejects invalid coordinates",()=>
        {
            var geo=new GeoCatalogue(store);
            Throws<ArgumentException>(()=>geo.Viewport("nan,45,9,46",10));
            Throws<ArgumentException>(()=>geo.Viewport("8.9,45.9,8.8,46.0",10));
            Throws<ArgumentException>(()=>geo.Viewport("8.8,45.9,9.0,46.0",double.NaN));
        });
        Check("Fresh installation: admin bootstrap + session + second bootstrap denied",()=>
        {
            string temp=Path.Combine(Path.GetTempPath(),"swissfm-new-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                var copy=new SqliteStore(temp,store.GeoPackagePath);
                copy.InitializeNew(Path.Combine(root,"db","schema"));
                var auth=new AuthService(copy);
                long id=auth.BootstrapAdmin("csharp-admin","Secure!AdminPassword2026");
                Must(id>0,"Invalid bootstrap id");
                var session=auth.Login("csharp-admin","Secure!AdminPassword2026") ?? throw new Exception("Bootstrap login failed");
                Equal("ADMIN",session.User.Role,"Admin role");
                Must(auth.FromCookie(session.Token) is not null,"Admin session not persisted");
                Throws<UnauthorizedAccessException>(()=>auth.BootstrapAdmin("second-admin","Secure!OtherPassword2026"));
            }
            finally
            {
                foreach(var suffix in new[]{"","-wal","-shm"})
                    if(File.Exists(temp+suffix))File.Delete(temp+suffix);
            }
        });
        Check("Same building in two portfolios never shares private document scope",()=>
        {
            string temp=Path.Combine(Path.GetTempPath(),"swissfm-scope-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,temp);
                var copy=new SqliteStore(temp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var admin=new Actor(2,"reviewer","ADMIN","");
                var service=new FacilityService(copy);
                var response=service.CreatePortfolio(admin,new PortfolioCreate("PORTAFOGLIO TEST B"));
                using var json=JsonDocument.Parse(JsonSerializer.Serialize(response));
                long secondPortfolio=json.RootElement.GetProperty("id").GetInt64();
                service.AssignBuilding(admin,new MembershipCreate(secondPortfolio,1,"2025-01-01",null,"DOC-SAME-EGID"));
                copy.Transaction((c,tx)=>
                {
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_user_portfolios(user_id,portfolio_id) VALUES(2,@p0)",secondPortfolio);
                    return 0;
                });
                using var c=copy.Read();
                var managerA=new Actor(1,"writer","MANAGER","");
                var managerB=new Actor(2,"reviewer","MANAGER","");
                Must(!AuthService.CanBuilding(c,null,managerA,secondPortfolio,1),"Manager A entered foreign portfolio");
                Must(AuthService.CanBuilding(c,null,managerB,secondPortfolio,1),"Manager B should access shared building");
                Must(!AuthService.Owns(c,null,"document",1,secondPortfolio),"Shared EGID leaked document");
                Must(AuthService.Owns(c,null,"document",1,1),"Owner of original document lost");
                Throws<UnauthorizedAccessException>(()=>AuthService.RequireResource(c,null,"document",1,secondPortfolio));
            }
            finally
            {
                foreach(var suffix in new[]{"","-wal","-shm"})
                    if(File.Exists(temp+suffix))File.Delete(temp+suffix);
            }
        });
        Check("Native SQLite runtime >= 3.50.2",()=>
        {
            using var c=store.Read();
            SqliteStore.RequireSecureNativeSqlite(c);
            Console.WriteLine("  runtime sqlite_version()="+SqliteStore.NativeSqliteVersion(c));
        });
        Check("Login limiter stops concurrent bursts per user",()=>
        {
            var limiter=new CredentialLimiter();
            var results=Enumerable.Range(0,40).Select(_=>Task.Run(()=>limiter.Reserve("127.0.0.1","test-login"))).ToArray();
            Task.WaitAll(results);
            Equal(5,results.Count(t=>t.Result),"max five attempts per username");
            Must(!limiter.Reserve("127.0.0.1","test-login"),"username bucket bypassed");
            Must(limiter.Reserve("127.0.0.1","different-user"),"separate username should be allowed");
        });
        Check("Password reset revokes .NET sessions, including previous valid token",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-reset-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var auth=new AuthService(copy);
                auth.ResetExisting(1,"First!LongUniquePassword2026");
                var session=auth.Login("writer","First!LongUniquePassword2026") ?? throw new Exception("Login failed");
                Must(auth.FromCookie(session.Token) is not null,"Session not created");
                auth.ResetExisting(1,"Second!LongUniquePassword2026");
                Must(auth.FromCookie(session.Token) is null,"Reset must revoke prior session");
                Must(auth.Login("writer","First!LongUniquePassword2026") is null,"Old password accepted");
                var fresh=auth.Login("writer","Second!LongUniquePassword2026") ?? throw new Exception("New password rejected");
                auth.Logout(fresh.Token,fresh.User);
                Must(auth.FromCookie(fresh.Token) is null,"Logout must revoke token");
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("Invoice: scope, rappen, four eyes, idempotency and review",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-invoice-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var service=new FinancialService(copy);
                var creator=new Actor(1,"writer","MANAGER","");
                var reviewer=new Actor(2,"reviewer","MANAGER","");
                var request=new InvoiceCreate(1,"INVOICE","CONTROLLI TEST SRL","CSP-2025-02",
                    "2025-11-18","12.34","DOC-CSP-2",new List<InvoiceLine>{
                    new(1,"OPEX","ADM","12.34","2025-01-01","2025-12-31",
                        new List<InvoiceAllocation>{new(1,2025,"12.34","DIRECT","EVID-CSP-2")})
                    });
                const string createKey="create-invoice-2025-test-001";
                const string verifyKey="verify-invoice-2025-test-001";
                var hash=new string('a',64);
                var created=service.CreateInvoice(creator,request,createKey,hash);
                using var createdJson=JsonDocument.Parse(JsonSerializer.Serialize(created));
                long id=createdJson.RootElement.GetProperty("id").GetInt64();
                var replay=service.CreateInvoice(creator,request,createKey,hash);
                using var replayJson=JsonDocument.Parse(JsonSerializer.Serialize(replay));
                Equal(id,replayJson.RootElement.GetProperty("id").GetInt64(),"idempotent invoice id");
                Throws<InvalidOperationException>(()=>service.CreateInvoice(creator,request,createKey,new string('b',64)));
                Throws<UnauthorizedAccessException>(()=>service.VerifyInvoice(creator,id,new InvoiceVerify(1,"SELF-REVIEW"),verifyKey,new string('c',64)));
                service.VerifyInvoice(reviewer,id,new InvoiceVerify(1,"INDEPENDENT-EVIDENCE"),verifyKey,new string('d',64));
                using var c=copy.Read();
                Equal(1L,SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_resource_scopes WHERE resource_type='document' AND resource_id=@p0 AND portfolio_id=1",id),"document ownership");
                Equal(1L,SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_document_reviews WHERE document_id=@p0 AND reviewed_by=2",id),"four eyes review");
                Equal(1234L,SqliteStore.Count(c,null,"SELECT SUM(a.allocated_rappen) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=@p0 AND a.approval_status='APPROVED'",id),"1234 rappen approved");
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        GeoCheck("Building dossier: EGID, official Casoro 14 and municipal identity",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736)));
            var root=doc.RootElement;
            Equal(1,root.GetProperty("schema_version").GetInt32(),"dossier schema");
            var b=root.GetProperty("building");
            Equal(728736L,b.GetProperty("egid").GetInt64(),"REA EGID");
            Equal("Lugano",b.GetProperty("municipality").GetString()!,"municipality");
            Must(root.GetProperty("addresses").EnumerateArray().Any(a=>
                a.GetProperty("street").GetString()=="Via Casoro"&&
                a.GetProperty("house_number").GetString()=="14"&&
                a.GetProperty("official").GetBoolean()),"official entrance missing");
        });
        GeoCheck("Building dossier: category/status translated from official REA codes",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736)));
            var b=doc.RootElement.GetProperty("building");
            Equal(1030L,b.GetProperty("category").GetProperty("code").GetInt64(),"category 1030");
            Must(!string.IsNullOrEmpty(b.GetProperty("category").GetProperty("label").GetString()),"category without label");
            Equal(1004L,b.GetProperty("status").GetProperty("code").GetInt64(),"existing status");
        });
        GeoCheck("Building dossier: estimated SUP/SP and registered SAB are not certified",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736)));
            var rows=doc.RootElement.GetProperty("areas").EnumerateArray().ToArray();
            var sup=rows.Single(a=>a.GetProperty("code").GetString()=="SUP");
            var sp=rows.Single(a=>a.GetProperty("code").GetString()=="SP");
            var sab=rows.Single(a=>a.GetProperty("code").GetString()=="SAB");
            var sre=rows.Single(a=>a.GetProperty("code").GetString()=="SRE");
            Equal("ESTIMATED",sup.GetProperty("evidence_class").GetString()!,"SUP origin");
            Equal(100d,sup.GetProperty("value_m2").GetDouble(),"SUP area");
            Equal(666d,sp.GetProperty("value_m2").GetDouble(),"SP estimate");
            Equal("REGISTERED",sab.GetProperty("evidence_class").GetString()!,"SAB origin");
            Equal(JsonValueKind.Null,sre.GetProperty("value_m2").ValueKind,"SRE unknown must be null");
            Must(rows.All(a=>!a.GetProperty("certified_sia416").GetBoolean()),"unauthorised SIA 416 certificate");
        });
        GeoCheck("Building dossier: dwelling aggregation does not expose unit identities",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736)));
            var d=doc.RootElement.GetProperty("dwellings");
            Equal(1L,d.GetProperty("existing_count").GetInt64(),"existing flats");
            Equal(100d,d.GetProperty("existing_area_sum_m2").GetDouble(),"housing area");
            Must(d.GetProperty("rooms_distribution").EnumerateArray().Any(x=>
                x.GetProperty("rooms").GetInt64()==3 && x.GetProperty("count").GetInt64()==1),"3-room dwelling missing");
            Must(!d.TryGetProperty("ewid",out _),"private unit identity exposed");
        });
        GeoCheck("Building dossier: energy codes, origin and date",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736)));
            var h=doc.RootElement.GetProperty("energy").GetProperty("heating_primary");
            Equal(7432L,h.GetProperty("generator").GetProperty("code").GetInt64(),"heater generator");
            Equal(7520L,h.GetProperty("energy_carrier").GetProperty("code").GetInt64(),"heater carrier");
            Must(!string.IsNullOrEmpty(h.GetProperty("generator").GetProperty("label").GetString()),"missing REA heater label");
            Equal("2023-10-11",h.GetProperty("reference_date").GetString()!,"heat source date");
            Must(!doc.RootElement.GetProperty("energy").GetProperty("measured_consumption_available").GetBoolean(),"invented consumption");
        });
        GeoCheck("Building dossier: data quality, geometry and source provenance",store.GeoPackagePath,()=>
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736)));
            var root=doc.RootElement;
            var geo=root.GetProperty("geography");
            Equal(0L,geo.GetProperty("footprint_count").GetInt64(),"cadastral footprint missing");
            Must(!geo.GetProperty("has_cadastral_geometry").GetBoolean(),"unverified geometry claimed");
            Must(geo.GetProperty("geo_admin_url").GetString()!.StartsWith("https://map.geo.admin.ch/#/map?lang=it&"),"invalid external map link");
            Must(root.GetProperty("quality").GetProperty("issues").EnumerateArray().Any(x=>
                x.GetProperty("code").GetString()=="ESTIMATED_AREAS"),"estimation flag missing");
            Equal("2026-11-13",root.GetProperty("provenance").GetProperty("snapshot_reference_date").GetString()!,"snapshot date");
            Must(!root.GetProperty("provenance").GetProperty("private_fm_data_included").GetBoolean(),"private data erroneously exposed");
        });
        GeoCheck("Building dossier: idempotent GET and coherent address membership",store.GeoPackagePath,()=>
        {
            string first=JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736));
            string again=JsonSerializer.Serialize(new BuildingDossierService(store).Get(728736));
            Equal(first,again,"read-only deterministic dossier");
            using var c=store.GeoRead();
            Equal(1L,SqliteStore.Count(c,null,"SELECT COUNT(*) FROM ingresso i JOIN edificio e ON e.id=i.id_edificio WHERE e.egid=@p0",728736L),"linked entrance count");
        });
        // v0.4.43.1 (phase I, step 2) · this check used to PASS while silently leaving out its GeoPackage part. It is split in two, so the omitted part prints its own SKIP line (21 skips without the GeoPackage):
        // the part that needs no data (a bad EGID is refused before any lookup) stays a Check, the lookup of an EGID that does not exist needs the real GeoPackage and is a GeoCheck. Assertions unchanged.
        Check("Building dossier: bad EGID rejected",()=>
        {
            var service=new BuildingDossierService(store);
            Throws<ArgumentException>(()=>service.Get(0));
            Throws<ArgumentException>(()=>service.Get(10_000_000_000L));
        });
        GeoCheck("Building dossier: missing EGID rejected",store.GeoPackagePath,()=>
        {
            var service=new BuildingDossierService(store);
            Throws<KeyNotFoundException>(()=>service.Get(9_999_999_999L));
        });
        Check("FM 0.3.0 maintenance state machine, idempotency, 4-eyes and ACL",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-fm030-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var ops=new OperationsService(copy);
                var first=new Actor(1,"writer","MANAGER","");
                var second=new Actor(2,"reviewer","MANAGER","");
                var data=new WorkOrderCreate(1,1,null,null,"Caldaia: ispezione","Test documentato","HIGH","INSPECTION","2026-12-15","WO-EVID-01");
                const string key="new-work-order-test-01";
                var output=ops.CreateOrder(first,data,key,new string('a',64));
                using var json=JsonDocument.Parse(JsonSerializer.Serialize(output));
                long id=json.RootElement.GetProperty("id").GetInt64();
                var same=ops.CreateOrder(first,data,key,new string('a',64));
                using var replay=JsonDocument.Parse(JsonSerializer.Serialize(same));
                Equal(id,replay.RootElement.GetProperty("id").GetInt64(),"idempotent order");
                Throws<InvalidOperationException>(()=>ops.CreateOrder(first,data,key,new string('b',64)));
                Throws<UnauthorizedAccessException>(()=>ops.CreateOrder(first,data with {PortfolioId=2},"new-work-order-other",new string('a',64)));
                void Advance(string status,string? assignee=null) => ops.Transition(first,new WorkOrderTransition(1,id,status,"Stato verificato","WO-EVID-02",assignee));
                Advance("OPEN");
                Throws<InvalidOperationException>(()=>Advance("CLOSED"));
                Advance("ASSIGNED","Tecnico documentato");Advance("IN_PROGRESS");
                ops.RecordTime(first,new WorkTimeCreate(1,id,"2026-11-15","Tecnico prova",90,"TIME-EVID"));
                ops.RecordMaterial(first,new WorkMaterialCreate(1,id,"Guarnizione di prova","2.500","pcs","MAT-EVID"));
                Advance("DONE");
                Throws<UnauthorizedAccessException>(()=>Advance("CLOSED"));
                ops.Transition(second,new WorkOrderTransition(1,id,"CLOSED","Controllo indipendente","WO-EVID-03"));
                Throws<InvalidOperationException>(()=>ops.RecordTime(first,new WorkTimeCreate(1,id,"2026-11-15","Test",2,"EVID")));
                var planCreated=ops.CreatePlan(first,new MaintenancePlanCreate(1,1,null,"Verifica annuale sintetica",12,"2026-12-15","TEST-STANDARD","PLAN-EVID"));
                using var planJson=JsonDocument.Parse(JsonSerializer.Serialize(planCreated));
                long planId=planJson.RootElement.GetProperty("id").GetInt64();
                var planned=ops.CreateOrder(first,data with {PlanId=planId,OrderType="PREVENTIVE",Title="Manutenzione periodica"},"new-planned-work-order-test",new string('e',64));
                using var plannedJson=JsonDocument.Parse(JsonSerializer.Serialize(planned));
                long plannedId=plannedJson.RootElement.GetProperty("id").GetInt64();
                Throws<InvalidOperationException>(()=>ops.UpdatePlan(first,new PlanAction(1,planId,"ADVANCE",plannedId,"NOT-CLOSED")));
                foreach(var status in new[]{"OPEN","IN_PROGRESS","DONE"})
                    ops.Transition(first,new WorkOrderTransition(1,plannedId,status,"Completamento pianificato","PLANNED-TRACE"));
                ops.Transition(second,new WorkOrderTransition(1,plannedId,"CLOSED","Verifica indipendente","PLANNED-CLOSE"));
                var nextDue=ops.UpdatePlan(first,new PlanAction(1,planId,"ADVANCE",plannedId,"PLAN-ADVANCED"));
                using var nextJson=JsonDocument.Parse(JsonSerializer.Serialize(nextDue));
                Equal("2027-12-15",nextJson.RootElement.GetProperty("next_due_on").GetString()!,"next maintenance occurrence");
                Throws<InvalidOperationException>(()=>ops.UpdatePlan(first,new PlanAction(1,planId,"ADVANCE",plannedId,"AGAIN")));
                using var dbcopy=copy.Read();
                Equal(6L,SqliteStore.Count(dbcopy,null,"SELECT COUNT(*) FROM fm_work_order_events_v030 WHERE work_order_id=@p0",id),"append only history");
                Throws<SqliteException>(()=>copy.Transaction<object>((c,tx)=>
                {
                    SqliteStore.Execute(c,tx,"DELETE FROM fm_work_order_events_v030 WHERE work_order_id=@p0",id);
                    return new { deleted=true };
                }));
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.0 separate budget approvals and evidence integrity",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-fm030-budget-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);copy.UpgradeCopyOnly();
                var ops=new OperationsService(copy);
                var first=new Actor(1,"writer","MANAGER","");
                var second=new Actor(2,"reviewer","MANAGER","");
                var draft=ops.CreateBudget(first,new BudgetCreate(1,1,2025,"OPEX","ADM","250.75","BUDGET-EVID"));
                using var j=JsonDocument.Parse(JsonSerializer.Serialize(draft));
                long id=j.RootElement.GetProperty("id").GetInt64();
                Throws<UnauthorizedAccessException>(()=>ops.ApproveBudget(first,new BudgetApprove(1,id,"SELF")));
                ops.ApproveBudget(second,new BudgetApprove(1,id,"APPROVED-DOC"));
                Throws<UnauthorizedAccessException>(()=>ops.ApproveBudget(second,new BudgetApprove(1,id,"AGAIN")));
                var supplier=ops.CreateSupplier(first,new SupplierCreate(1,"Tecnica TEST SA","CHE-123","Non reale","SUP-EVID"));
                using var s=JsonDocument.Parse(JsonSerializer.Serialize(supplier));
                Must(s.RootElement.GetProperty("id").GetInt64()>0,"missing synthetic supplier");
                var doc=ops.UploadEvidence(first,new EvidenceCreate(1,1,"invoice",1,"prova.pdf","application/pdf",
                    Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n%%EOF")),"EVID-ATTACH"));
                using var v=JsonDocument.Parse(JsonSerializer.Serialize(doc));
                long evidenceId=v.RootElement.GetProperty("id").GetInt64();
                var download=ops.DownloadEvidence(second,1,evidenceId);
                Equal("application/pdf",download.Media,"mime");
                Must(download.Bytes.Length>8,"missing private evidence bytes");
                Throws<UnauthorizedAccessException>(()=>ops.DownloadEvidence(first,2,evidenceId));
                using var c=copy.Read();
                Equal(25075L,SqliteStore.Count(c,null,"SELECT amount_rappen FROM fm_budget_lines_v030 WHERE id=@p0 AND status='APPROVED'",id),"budget rappen");
                Equal(1L,SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_budget_events_v030 WHERE budget_id=@p0 AND action='APPROVE'",id),"approval audit");
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.0 asset specs, contract terms and meter indexes",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-fm030-assets-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);copy.UpgradeCopyOnly();
                var actor=new Actor(1,"writer","MANAGER","");
                var ops=new OperationsService(copy);
                var facility=new FacilityService(copy);
                var asset=facility.CreateAsset(actor,new CreateAsset(1,1,"Synthetic boiler",3,"2025-06-01","ASSET-DOC"),"asset-create-mgmt-2025",new string('f',64));
                using var assetJson=JsonDocument.Parse(JsonSerializer.Serialize(asset));
                long aid=assetJson.RootElement.GetProperty("id").GetInt64();
                ops.UpsertSpec(actor,new AssetSpecUpsert(1,aid,"Boiler test","Model A","SERIAL TEST","Central plant", "2024-01-01",null,"HIGH",null,"SPEC-DOC"));
                var contract=facility.CreateContract(actor,new ContractCreate(1,1,"ADM","TEST FORNITORE SA","CT-TEST","2025-01-01",null,"CT-DOC",null));
                using var contractJson=JsonDocument.Parse(JsonSerializer.Serialize(contract));
                long cid=contractJson.RootElement.GetProperty("id").GetInt64();
                var sup=ops.CreateSupplier(actor,new SupplierCreate(1,"TEST FORNITORE SA","CHE-TEST","Synthetic","SUP-EVID"));
                using var supJson=JsonDocument.Parse(JsonSerializer.Serialize(sup));
                long sid=supJson.RootElement.GetProperty("id").GetInt64();
                ops.SetContractTerms(actor,new ContractTermsCreate(1,cid,sid,"1200.00","YEAR",60,"MANUAL","SLA-TEST","TERM-EVID"));
                Throws<ArgumentException>(()=>ops.SetContractTerms(actor,new ContractTermsCreate(1,cid,sid,"1200.005","YEAR",60,"MANUAL","SLA","DOC")));
                var meter=facility.CreateMeter(actor,new MeterCreate(1,1,"METER-TEST","electricity","kWh","METER-EVID"));
                using var meterJson=JsonDocument.Parse(JsonSerializer.Serialize(meter));
                long mid=meterJson.RootElement.GetProperty("id").GetInt64();
                ops.AddMeterIndex(actor,new MeterIndexCreate(1,mid,"2025-01-01","100.000",false,"METER-01"));
                Throws<InvalidOperationException>(()=>ops.AddMeterIndex(actor,new MeterIndexCreate(1,mid,"2025-02-01","99.000",false,"METER-02")));
                ops.AddMeterIndex(actor,new MeterIndexCreate(1,mid,"2025-02-01","99.000",true,"RESET-PROOF"));
                using var conn=copy.Read();
                Equal(120000L,SqliteStore.Count(conn,null,"SELECT recurring_amount_rappen FROM fm_contract_terms_v030 WHERE contract_id=@p0",cid),"contract annual amount rappen");
                Equal(2L,SqliteStore.Count(conn,null,"SELECT COUNT(*) FROM fm_meter_indexes_v030 WHERE meter_id=@p0",mid),"documented meter reset history");
                Equal(1L,SqliteStore.Count(conn,null,"SELECT COUNT(*) FROM fm_asset_spec_events_v030 WHERE asset_id=@p0",aid),"asset spec provenance");
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.0 completed controls are not overdue",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-fm030-controls-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);copy.UpgradeCopyOnly();
                var actor=new Actor(1,"writer","MANAGER","");
                new FacilityService(copy).CreateControl(actor,new ControlCreate(1,1,null,"Ispezione sintetica","2025-06-01","2025-06-01","PASSED","DOC-CTRL",null,null));
                var overview=new PortfolioService(copy).Overview(actor,1,2025);
                using var json=JsonDocument.Parse(JsonSerializer.Serialize(overview));
                Equal(0L,json.RootElement.GetProperty("operations").GetProperty("controls_due_as_of").GetInt64(),"false overdue control");
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.1 telemetry integration: devices, channels, samples, ACL, UTC and consumption",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-telemetry-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                copy.UpgradeTelemetryCopyOnly(); // schema migration must be repeatable on a copy
                var t=new TelemetryService(copy);
                var owner=new Actor(1,"writer","MANAGER","");
                long Id(object obj)
                {
                    using var doc=JsonDocument.Parse(JsonSerializer.Serialize(obj));
                    return doc.RootElement.GetProperty("id").GetInt64();
                }
                var device=Id(t.AddDevice(owner,new TelemetryDeviceCreate(1,1,null,"ELEC-01","MANUAL","Test","Model","", "ACTIVE",null,"TEST-DEVICE")));
                var point=Id(t.AddPoint(owner,new TelemetryPointCreate(1,1,null,device,"ELEC_KWH","Energia totale",1,
                    "electricity_import","kWh","CUMULATIVE","MANUAL",null,"BUILDING","TEST-POINT")));
                Throws<UnauthorizedAccessException>(()=>t.AddPoint(owner,new TelemetryPointCreate(2,1,null,device,"BAD","Bad",1,
                    "electricity_import","kWh","CUMULATIVE","MANUAL",null,"BUILDING","PROOF")));
                Throws<ArgumentException>(()=>t.AddSamples(owner,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem("2025-02-30T08:00:00Z","100","VALID",false,"bad-date","PROOF")})));
                t.AddSamples(owner,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem("2025-01-02T00:00:00Z","100.000","VALID",false,"test-event-1","TEST-R1"),
                    new TelemetrySampleItem("2025-01-03T00:00:00Z","102.500","VALID",false,"test-event-2","TEST-R2")}));
                Throws<SqliteException>(()=>t.AddSamples(owner,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem("2025-01-03T00:00:00Z","103","VALID",false,"duplicate","TEST-R3")})));
                Throws<InvalidOperationException>(()=>t.AddSamples(owner,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem("2025-01-04T00:00:00Z","99","VALID",false,"decreasing","TEST-R4")})));
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(t.Consumption(owner,1,point,
                    "2025-01-02T00:00:00Z","2025-01-03T00:00:00Z"))))
                    Equal(2.5m,d.RootElement.GetProperty("consumption").GetDecimal(),"energy delta");
                var restricted=Id(t.AddPoint(owner,new TelemetryPointCreate(1,1,null,null,"PERSON_RESTRICTED","Privato",14,
                    "aggregated_presence","count","INSTANT","MANUAL",null,"RESTRICTED","PRIVACY-DOC")));
                var analyst=new Actor(1,"analyst","ANALYST","");
                Throws<UnauthorizedAccessException>(()=>t.Series(analyst,1,restricted,
                    "2025-01-02T00:00:00Z","2025-01-03T00:00:00Z",50));
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(t.Building(analyst,1,1))))
                    Equal(1,doc.RootElement.GetProperty("points").GetArrayLength(),"hide restricted points");
                t.AddSamples(owner,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem("2025-01-04T00:00:00Z","1.000","VALID",true,"reset-1","RESET-PROOF")}));
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(t.Consumption(owner,1,point,
                    "2025-01-02T00:00:00Z","2025-01-04T00:00:00Z"))))
                    Must(d.RootElement.GetProperty("consumption").ValueKind==JsonValueKind.Null,"reset cannot yield fabricated consumption");
                var degree=t.AddDegreeDay(owner,new TelemetryDegreeDayCreate(1,1,"2025-11-14","LUG", "9.000","18.000","SIMPLE_18C_V1","METEO-SOURCE"));
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(degree)))
                    Equal(9000L,d.RootElement.GetProperty("heating_degree_days_milli").GetInt64(),"simple HDD");
                using var con=copy.Read();
                Equal(3L,SqliteStore.Count(con,null,"SELECT count(*) FROM fm_telemetry_samples_v031 WHERE point_id=@p0",point),"immutable sample history");
                Equal("ok",SqliteStore.Scalar(con,null,"PRAGMA integrity_check")?.ToString(),"SQLite integrity");
                Equal(0L,SqliteStore.Count(con,null,"SELECT count(*) FROM pragma_foreign_key_check"),"SQLite foreign key consistency");
            }
            finally {if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.2 approved alarms, rising edges, four eyes and work orders",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-alarm-v032-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly(); // v0.3.0 -> telemetry -> alarms
                copy.UpgradeAlarmCopyOnly(); // repeat migration on verified private copy
                var t=new TelemetryService(copy);
                var alarms=new AlarmService(copy);
                var creator=new Actor(1,"writer","MANAGER","");
                var reviewer=new Actor(2,"reviewer","MANAGER","");
                var analyst=new Actor(1,"analyst","ANALYST","");
                long Id(object o)
                {
                    using var j=JsonDocument.Parse(JsonSerializer.Serialize(o));
                    return j.RootElement.GetProperty("id").GetInt64();
                }
                var anchor=DateTime.UtcNow;
                anchor=new DateTime(anchor.Year,anchor.Month,anchor.Day,anchor.Hour,anchor.Minute,0,DateTimeKind.Utc);
                string At(int minutes)=>anchor.AddMinutes(minutes).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
                long point=Id(t.AddPoint(creator,new TelemetryPointCreate(1,1,null,null,"ALARM_KW","Potenza prova",1,
                    "electric_power","kW","INSTANT","MANUAL",900,"BUILDING","SRC-ALARM")));
                t.AddSamples(creator,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem(At(-60),"10","VALID",false,"a01","SOURCE"),
                    new TelemetrySampleItem(At(-45),"18","VALID",false,"a02","SOURCE"),
                    new TelemetrySampleItem(At(-30),"20","VALID",false,"a03","SOURCE")
                }));
                long rule=Id(alarms.AddRule(creator,new AlarmRuleCreate(1,point,"ELECTRIC_HIGH","GT","15",2,1800,null,
                    "HIGH","PROC-CHECK","ALARM-PROOF")));
                Throws<UnauthorizedAccessException>(()=>alarms.ActOnRule(creator,new AlarmRuleAction(1,rule,"APPROVE","SELF")));
                Throws<UnauthorizedAccessException>(()=>alarms.EvaluateBuilding(analyst,1,1));
                alarms.ActOnRule(reviewer,new AlarmRuleAction(1,rule,"APPROVE","REVIEW-DOC"));
                alarms.EvaluateBuilding(creator,1,1);
                alarms.EvaluateBuilding(creator,1,1);
                using(var c=copy.Read())
                    Equal(1L,SqliteStore.Count(c,null,"SELECT count(*) FROM fm_alarm_cases_v032 WHERE rule_id=@p0",rule),"one rising edge");
                var overview=alarms.Building(creator,1,1);
                long caseId;
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(overview)))
                    caseId=d.RootElement.GetProperty("cases")[0].GetProperty("id").GetInt64();
                var linked=alarms.LinkWorkOrder(creator,new AlarmWorkOrderRequest(1,caseId,"Verifica impianto","ALARM-ORDER"));
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(linked)))
                    Must(d.RootElement.GetProperty("created").GetBoolean(),"work order created once");
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(
                    alarms.LinkWorkOrder(creator,new AlarmWorkOrderRequest(1,caseId,"Riprova","ALARM-ORDER")))))
                    Must(!d.RootElement.GetProperty("created").GetBoolean(),"idempotent alarm -> order link");
                Throws<InvalidOperationException>(()=>alarms.ActOnCase(creator,
                    new AlarmCaseAction(1,caseId,"RESOLVE","without acknowledgement","PROOF")));
                alarms.ActOnCase(creator,new AlarmCaseAction(1,caseId,"ACKNOWLEDGE","prendo in carico","ACK-EVID"));
                alarms.ActOnCase(reviewer,new AlarmCaseAction(1,caseId,"RESOLVE","risolto e verificato","CLOSE-EVID"));
                alarms.EvaluateBuilding(creator,1,1);
                using(var c=copy.Read())
                    Equal(1L,SqliteStore.Count(c,null,"SELECT count(*) FROM fm_alarm_cases_v032 WHERE rule_id=@p0",rule),"no repeated alarm without recovery");
                t.AddSamples(creator,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem(At(-15),"3","VALID",false,"a04","SOURCE")
                }));
                alarms.EvaluateBuilding(creator,1,1); // verified recovery disarms the rising-edge latch
                t.AddSamples(creator,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem(At(-10),"19","VALID",false,"a05","SOURCE"),
                    new TelemetrySampleItem(At(-5),"21","VALID",false,"a06","SOURCE")
                }));
                alarms.EvaluateBuilding(creator,1,1);
                using var final=copy.Read();
                Equal(2L,SqliteStore.Count(final,null,"SELECT count(*) FROM fm_alarm_cases_v032 WHERE rule_id=@p0",rule),"new episode after verified recovery");
                Equal("ok",SqliteStore.Scalar(final,null,"PRAGMA integrity_check")?.ToString(),"alarm SQLite integrity");
                Equal(0L,SqliteStore.Count(final,null,"SELECT count(*) FROM pragma_foreign_key_check"),"alarm foreign keys");
            }
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.3 15-minute load profiles, incomplete coverage and comparability",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-energy-v033-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var owner=new Actor(1,"writer","MANAGER","");
                var analyst=new Actor(1,"analyst","ANALYST","");
                var t=new TelemetryService(copy);
                var energy=new EnergyAnalyticsService(copy);
                long Id(object o)
                {
                    using var j=JsonDocument.Parse(JsonSerializer.Serialize(o));
                    return j.RootElement.GetProperty("id").GetInt64();
                }
                var anchor=DateTime.UtcNow;
                anchor=new DateTime(anchor.Year,anchor.Month,anchor.Day,anchor.Hour,anchor.Minute,0,DateTimeKind.Utc);
                string At(int mins)=>anchor.AddMinutes(mins).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
                long point=Id(t.AddPoint(owner,new TelemetryPointCreate(1,1,null,null,"ENERGY_KWH","Indice elettrico",1,
                    "electricity_import","kWh","CUMULATIVE","MANUAL",900,"BUILDING","METER-PROOF")));
                t.AddSamples(owner,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem(At(-90),"100.000","VALID",false,"en1","READING"),
                    new TelemetrySampleItem(At(-75),"101.500","VALID",false,"en2","READING"),
                    new TelemetrySampleItem(At(-60),"103.000","VALID",false,"en3","READING"),
                    new TelemetrySampleItem(At(-45),"104.000","VALID",false,"en4","READING"),
                    new TelemetrySampleItem(At(-30),"105.000","VALID",false,"en5","READING"),
                    new TelemetrySampleItem(At(-15),"106.000","VALID",false,"en6","READING")
                }));
                var profile=energy.Profile(owner,1,point,At(-90),At(-60));
                Equal(2,profile.ExpectedIntervals,"two expected 15-minute intervals");
                Equal(2,profile.ValidIntervals,"two valid intervals");
                Equal(100m,profile.CoveragePercent,"complete interval coverage");
                Equal(3m,profile.CompletePeriodConsumption!.Value,"measured 3 kWh, no invented values");
                Equal(6m,profile.PeakRatePerHour!.Value,"two 1.5 kWh intervals imply 6 kW");
                var compare=energy.Compare(owner,1,point,At(-90),At(-60),At(-45),At(-15));
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(compare)))
                    Must(d.RootElement.GetProperty("comparison_valid").GetBoolean(),"equal duration, fully measured periods");
                var partial=energy.Profile(owner,1,point,At(-90),At(-31));
                Must(partial.CompletePeriodConsumption is null,"non-aligned or missing-end period is partial");
                // Cross-portfolio access must be refused; "not found" is accepted (no existence disclosure).
                ThrowsAny(()=>energy.Profile(analyst,2,point,At(-90),At(-60)),typeof(UnauthorizedAccessException),typeof(KeyNotFoundException));
                long kw=Id(t.AddPoint(owner,new TelemetryPointCreate(1,1,null,null,"INSTANT_KW","Potenza puntuale",1,
                    "electric_power","kW","INSTANT","MANUAL",900,"BUILDING","PROOF-INSTANT")));
                t.AddSamples(owner,new TelemetrySampleBatch(1,kw,new(){
                    new TelemetrySampleItem(At(-90),"7.500","VALID",false,"ik1","PROOF"),
                    new TelemetrySampleItem(At(-75),"10.000","VALID",false,"ik2","PROOF")
                }));
                var power=energy.Profile(owner,1,kw,At(-90),At(-75));
                Must(power.ObservedConsumption is null,"spot kW must not be summed as kWh");
                Equal(10m,power.PeakRatePerHour!.Value,"spot peak power");
                // 0.3.14 energy board: measured hours next to a historical reference, never an estimate.
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(energy.Board(owner,1,1,point))))
                {
                    var root=d.RootElement;var sel=root.GetProperty("selected");
                    Must(root.GetProperty("points").GetArrayLength()>=2,"board lists the measuring points of the building");
                    Must(sel.GetProperty("point_id").GetInt64()==point&&sel.GetProperty("analysable").GetBoolean(),"requested point is analysed");
                    Equal(24,sel.GetProperty("hours").GetArrayLength(),"24 local hours");
                    Equal(7,sel.GetProperty("days").GetArrayLength(),"7 local days");
                    int measuredIntervals=0;
                    foreach(var hour in sel.GetProperty("hours").EnumerateArray())
                    {
                        Must(hour.GetProperty("reference").ValueKind==JsonValueKind.Null,"no reference without at least 3 past days of the same kind");
                        measuredIntervals+=hour.GetProperty("intervals").GetInt32();
                    }
                    Equal(measuredIntervals,sel.GetProperty("quality").GetProperty("valid_intervals").GetInt32(),"quality counts the intervals shown in the profile");
                    Must(sel.GetProperty("delta_percent").ValueKind==JsonValueKind.Null,"no comparison without a reference");
                    Must(sel.GetProperty("thresholds").GetArrayLength()==0,"no threshold line on a cumulative index");
                }
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(energy.Board(owner,1,1,kw))))
                    Must(d.RootElement.GetProperty("selected").GetProperty("observed_today").ValueKind==JsonValueKind.Null,"spot kW is not summed as kWh on the board either");
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(energy.Board(owner,1,1,null))))
                    Must(d.RootElement.GetProperty("selected").ValueKind!=JsonValueKind.Null,"a point is chosen when none is requested");
                using(var d=JsonDocument.Parse(JsonSerializer.Serialize(energy.Board(owner,1,1,point))))
                {
                    var sel=d.RootElement.GetProperty("selected");
                    Must(sel.GetProperty("flows").ValueKind==JsonValueKind.Array,"every open alarm of the point is listed");
                    Must(sel.GetProperty("flow").ValueKind==JsonValueKind.Null==(sel.GetProperty("flows").GetArrayLength()==0),"flow and flows agree");
                    Equal(24,sel.GetProperty("hours").GetArrayLength(),"24 hourly slots");
                    Must(sel.GetProperty("reference_basis").GetProperty("holiday_calendar").GetString()=="TI","holiday calendar is declared");
                }
                Throws<KeyNotFoundException>(()=>energy.Board(owner,1,1,987654321));
                ThrowsAny(()=>energy.Board(analyst,2,1,null),typeof(UnauthorizedAccessException),typeof(KeyNotFoundException));
            }
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        });
        Check("FM 0.3.5 portfolio orders, detail, timeline, alarms, plans, controls and ACL",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-fm035-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var ops=new OperationsService(copy);
                var facility=new FacilityService(copy);
                var alarms=new AlarmService(copy);
                var telemetry=new TelemetryService(copy);
                var writer=new Actor(1,"writer","MANAGER","");
                var reviewer=new Actor(2,"reviewer","MANAGER","");
                JsonElement J(object o)
                {
                    using var doc=JsonDocument.Parse(JsonSerializer.Serialize(o));
                    return doc.RootElement.Clone();
                }
                long Id(object o)=>J(o).GetProperty("id").GetInt64();
                var open=ops.CreateOrder(writer,new WorkOrderCreate(1,1,null,null,"Perdita collettore","doc","URGENT","CORRECTIVE","2020-01-01","EV-OPEN"),"fm035-open-order-01",new string('a',64));
                long openId=Id(open);
                ops.Transition(writer,new WorkOrderTransition(1,openId,"OPEN","Apertura","EV-OPEN-T"));
                var done=ops.CreateOrder(writer,new WorkOrderCreate(1,1,null,null,"Riparazione pompa","doc","HIGH","CORRECTIVE","2026-12-01","EV-DONE"),"fm035-done-order-01",new string('b',64));
                long doneId=Id(done);
                ops.Transition(writer,new WorkOrderTransition(1,doneId,"OPEN","Apertura","EV-DONE-T1"));
                ops.Transition(writer,new WorkOrderTransition(1,doneId,"IN_PROGRESS","In corso","EV-DONE-T2"));
                ops.RecordTime(writer,new WorkTimeCreate(1,doneId,"2026-11-15","Tecnico prova",45,"EV-TIME"));
                ops.Transition(writer,new WorkOrderTransition(1,doneId,"DONE","Eseguito","EV-DONE-T3"));
                var listed=J(ops.ListOrders(writer,1,null,null,null,null,null,1,50,null,null));
                Equal(listed.GetProperty("order_total").GetInt64(),listed.GetProperty("orders").GetArrayLength()>0?listed.GetProperty("order_total").GetInt64():-1,"total present");
                Must(listed.GetProperty("order_total").GetInt64()>=2,"at least two orders");
                var first=listed.GetProperty("orders")[0];
                Must(first.GetProperty("created_by").GetProperty("username").GetString() is "writer","created_by username");
                Must(first.GetProperty("created_by_you").GetBoolean(),"created_by_you on author list");
                Must(first.GetProperty("building_name").GetString()!.Length>0,"building label");
                var urgent=J(ops.ListOrders(writer,1,null,"URGENT",null,null,null,1,50,null,null));
                Equal(1L,urgent.GetProperty("order_total").GetInt64(),"priority filter");
                var todo=J(ops.ListOrders(writer,1,"DRAFT,OPEN,ASSIGNED,IN_PROGRESS",null,null,null,null,1,50,null,null));
                Must(todo.GetProperty("orders").EnumerateArray().All(o=>o.GetProperty("status").GetString() is "DRAFT" or "OPEN" or "ASSIGNED" or "IN_PROGRESS"),"status filter");
                var overdue=J(ops.ListOrders(writer,1,null,null,null,null,true,1,50,null,null));
                Must(overdue.GetProperty("orders").EnumerateArray().Any(o=>o.GetProperty("id").GetInt64()==openId),"overdue filter finds open past due");
                Must(!overdue.GetProperty("orders").EnumerateArray().Any(o=>o.GetProperty("id").GetInt64()==doneId),"done is not overdue");
                var search=J(ops.ListOrders(writer,1,null,null,null,"OL-"+doneId.ToString("0000",CultureInfo.InvariantCulture),null,1,50,null,null));
                Equal(1L,search.GetProperty("order_total").GetInt64(),"search by code");
                var byBuilding=J(ops.ListOrders(writer,1,null,null,1,null,null,1,50,null,null));
                Must(byBuilding.GetProperty("order_total").GetInt64()>=2,"building filter");
                var page1=J(ops.ListOrders(writer,1,null,null,null,null,null,1,1,"id","desc"));
                Must(page1.GetProperty("has_more").GetBoolean(),"page_size=1 has_more");
                Equal(1,page1.GetProperty("orders").GetArrayLength(),"one row on page 1");
                var detail=J(ops.GetOrder(writer,1,doneId));
                Must(detail.GetProperty("four_eyes_required").GetBoolean(),"four eyes required on DONE");
                Must(detail.GetProperty("four_eyes_blocked").GetBoolean(),"author cannot close");
                Must(detail.GetProperty("created_by_you").GetBoolean(),"detail creato da te");
                Must(detail.GetProperty("next_transitions").EnumerateArray().Any(t=>t.GetProperty("status").GetString()=="CLOSED" && !t.GetProperty("allowed").GetBoolean()),"close not allowed to author");
                var review=J(ops.GetOrder(reviewer,1,doneId));
                Must(!review.GetProperty("four_eyes_blocked").GetBoolean(),"reviewer can close");
                Must(!review.GetProperty("created_by_you").GetBoolean(),"reviewer is not creator");
                Must(review.GetProperty("next_transitions").EnumerateArray().Any(t=>t.GetProperty("status").GetString()=="CLOSED" && t.GetProperty("allowed").GetBoolean()),"close allowed to reviewer");
                var ev=J(ops.OrderEvents(writer,1,doneId));
                Must(ev.GetProperty("events").GetArrayLength()>=4,"timeline has create, transitions and time");
                Must(ev.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="status"),"status events");
                Must(ev.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="time"),"time events");
                // Second portfolio owned only by reviewer: no existence leak toward writer.
                copy.Transaction((c,tx)=>
                {
                    long p2=SqliteStore.Execute(c,tx,"INSERT INTO portfolios(name) VALUES(@p0)","Portfolio isolato");
                    long b2=SqliteStore.Execute(c,tx,"INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(@p0,@p1,@p2,@p3,@p4)",7654321,"EDIFICIO ISOLATO","Mendrisio","TI","manual");
                    SqliteStore.Execute(c,tx,"INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,evidence_ref) VALUES(@p0,@p1,@p2,@p3)",p2,b2,"2025-01-01","ISO-SCOPE");
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_user_portfolios(user_id,portfolio_id) VALUES(@p0,@p1)",2,p2);
                    return p2;
                });
                long isolated=Id(ops.CreateOrder(reviewer,new WorkOrderCreate(2,2,null,null,"Ordine isolato","segreto","NORMAL","INSPECTION",null,"ISO-EV"),"fm035-isolated-order-01",new string('c',64)));
                Throws<UnauthorizedAccessException>(()=>ops.ListOrders(writer,2,null,null,null,null,null,1,50,null,null));
                Throws<UnauthorizedAccessException>(()=>ops.GetOrder(writer,2,isolated));
                Throws<UnauthorizedAccessException>(()=>ops.OrderEvents(writer,2,isolated));
                Throws<KeyNotFoundException>(()=>ops.GetOrder(writer,1,isolated));
                Throws<KeyNotFoundException>(()=>ops.OrderEvents(writer,1,isolated));
                var visible=J(ops.ListOrders(writer,1,null,null,null,null,null,1,50,null,null));
                Must(!visible.GetProperty("orders").EnumerateArray().Any(o=>o.GetProperty("id").GetInt64()==isolated),"no cross-portfolio row in list");
                // ANALYST is read-only.
                long analystId=copy.Transaction((c,tx)=>
                {
                    long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role) VALUES(@p0,@p1,@p2,'ANALYST')","analyst",new byte[16],new byte[32]);
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_user_portfolios(user_id,portfolio_id) VALUES(@p0,@p1)",id,1);
                    return id;
                });
                var analyst=new Actor(analystId,"analyst","ANALYST","");
                var asList=J(ops.ListOrders(analyst,1,null,null,null,null,null,1,50,null,null));
                Must(asList.GetProperty("order_total").GetInt64()>=2,"analyst can list");
                var asDetail=J(ops.GetOrder(analyst,1,doneId));
                Must(asDetail.GetProperty("read_only").GetBoolean(),"analyst read_only");
                Must(asDetail.GetProperty("next_transitions").EnumerateArray().All(tr=>!tr.GetProperty("allowed").GetBoolean()),"analyst cannot transition");
                Throws<UnauthorizedAccessException>(()=>ops.Transition(analyst,new WorkOrderTransition(1,openId,"ASSIGNED","no","EV")));
                Throws<UnauthorizedAccessException>(()=>ops.ListOrders(analyst,2,null,null,null,null,null,1,50,null,null));
                var plan=Id(ops.CreatePlan(writer,new MaintenancePlanCreate(1,1,null,"Verifica annuale 035",12,"2026-12-20","STD","PLAN-035")));
                var plans=J(ops.ListPlans(writer,1,null,null,1,50));
                Must(plans.GetProperty("plan_total").GetInt64()>=1,"plans listed");
                Must(plans.GetProperty("plans").EnumerateArray().Any(x=>x.GetProperty("id").GetInt64()==plan),"created plan visible");
                Throws<UnauthorizedAccessException>(()=>ops.ListPlans(writer,2,null,null,1,50));
                facility.CreateControl(writer,new ControlCreate(1,1,null,"Ispezione 035","2026-11-01",null,"PASSED","DOC-035",null,null));
                var controls=J(ops.ListControls(writer,1,null,null,1,50));
                Must(controls.GetProperty("control_total").GetInt64()>=1,"controls listed");
                Throws<UnauthorizedAccessException>(()=>ops.ListControls(writer,2,null,null,1,50));
                var anchor=DateTime.UtcNow;
                anchor=new DateTime(anchor.Year,anchor.Month,anchor.Day,anchor.Hour,anchor.Minute,0,DateTimeKind.Utc);
                string At(int minutes)=>anchor.AddMinutes(minutes).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
                long point=Id(telemetry.AddPoint(writer,new TelemetryPointCreate(1,1,null,null,"FM035_KW","Potenza 035",1,
                    "electric_power","kW","INSTANT","MANUAL",900,"BUILDING","SRC-035")));
                telemetry.AddSamples(writer,new TelemetrySampleBatch(1,point,new(){
                    new TelemetrySampleItem(At(-60),"10","VALID",false,"f01","SOURCE"),
                    new TelemetrySampleItem(At(-45),"18","VALID",false,"f02","SOURCE"),
                    new TelemetrySampleItem(At(-30),"20","VALID",false,"f03","SOURCE")
                }));
                long rule=Id(alarms.AddRule(writer,new AlarmRuleCreate(1,point,"ELECTRIC_HIGH_035","GT","15",2,1800,null,"HIGH","PROC-035","ALARM-035")));
                alarms.ActOnRule(reviewer,new AlarmRuleAction(1,rule,"APPROVE","REVIEW-035"));
                alarms.EvaluateBuilding(writer,1,1);
                var cases=J(alarms.ListCases(writer,1,null,null,null,1,50));
                Must(cases.GetProperty("case_total").GetInt64()>=1,"alarm cases listed");
                Must(cases.GetProperty("can_create_work_order").GetBoolean(),"manager can draft WO from alarm");
                long caseId=cases.GetProperty("cases")[0].GetProperty("id").GetInt64();
                Equal("HIGH",cases.GetProperty("cases")[0].GetProperty("severity").GetString(),"severity present");
                var high=J(alarms.ListCases(writer,1,null,"HIGH",null,1,50));
                Must(high.GetProperty("case_total").GetInt64()>=1,"severity filter");
                var raised=J(alarms.ListCases(writer,1,"RAISED",null,null,1,50));
                Must(raised.GetProperty("case_total").GetInt64()>=1,"status filter");
                Throws<UnauthorizedAccessException>(()=>alarms.ListCases(writer,2,null,null,null,1,50));
                var asAlarms=J(alarms.ListCases(analyst,1,null,null,null,1,50));
                Must(asAlarms.GetProperty("case_total").GetInt64()>=1,"analyst reads building-class alarms");
                Must(!asAlarms.GetProperty("can_create_work_order").GetBoolean(),"analyst cannot draft WO");
                var linked=J(alarms.LinkWorkOrder(writer,new AlarmWorkOrderRequest(1,caseId,"Da allarme","ALARM-WO-035")));
                Must(linked.GetProperty("created").GetBoolean(),"draft WO from alarm");
                Equal("DRAFT",linked.GetProperty("order_status").GetString(),"alarm WO starts as draft");

                // 0.3.7 read models: assignee at creation, "mine" filters, chip counters, inbox, assignee list.
                ops.CreateOrder(writer,new WorkOrderCreate(1,1,null,null,"Ordine assegnato","doc","URGENT","CORRECTIVE","2026-12-02","EV-ASG","WRITER"),"fm037-assignee-order-1",new string('c',64));
                var mineAssigned=J(ops.ListOrders(writer,1,null,null,null,null,null,1,50,null,null,"assigned"));
                Equal(1L,mineAssigned.GetProperty("order_total").GetInt64(),"assigned-to-me matches the username, case-insensitive");
                Equal("DRAFT",mineAssigned.GetProperty("orders")[0].GetProperty("status").GetString(),"assignee at creation keeps the order in draft");
                Must(J(ops.ListOrders(writer,1,null,null,null,null,null,1,50,null,null,"created")).GetProperty("order_total").GetInt64()>=3,"created-by-me filter");
                Equal(0L,J(ops.ListOrders(analyst,1,null,null,null,null,null,1,50,null,null,"created")).GetProperty("order_total").GetInt64(),"created-by-me is per user");
                Equal(1L,J(ops.ListOrders(writer,1,null,null,null,null,null,1,50,null,null,null,"2026-12-02","2026-12-02")).GetProperty("order_total").GetInt64(),"due date window");
                Throws<ArgumentException>(()=>ops.ListOrders(writer,1,null,null,null,null,null,1,50,null,null,"everyone"));
                var counts=J(ops.OrderCounts(writer,1,null));
                Equal(1L,counts.GetProperty("assigned_to_me").GetInt64(),"assigned counter");
                Must(counts.GetProperty("urgent").GetInt64()>=1&&counts.GetProperty("to_verify").GetInt64()>=1,"urgent and to-verify counters");
                Equal(counts.GetProperty("to_verify").GetInt64(),counts.GetProperty("board").GetProperty("review").GetInt64(),"board review column equals to-verify");
                Throws<UnauthorizedAccessException>(()=>ops.OrderCounts(writer,2,null));
                var inbox=J(ops.Inbox(writer,1));
                Must(inbox.GetProperty("approvals").GetProperty("orders_total").GetInt64()>=1,"inbox lists orders awaiting a second person");
                Must(inbox.GetProperty("approvals").GetProperty("orders")[0].GetProperty("created_by_you").GetBoolean(),"inbox flags own orders (four-eyes)");
                Throws<UnauthorizedAccessException>(()=>ops.Inbox(writer,2));
                var people=J(ops.Assignees(writer,1)).GetProperty("assignees");
                Must(people.GetArrayLength()>=1,"assignee list");
                foreach(var person in people.EnumerateArray())Must(person.GetProperty("role").GetString()!="ANALYST","read-only users are not assignable");
                Throws<UnauthorizedAccessException>(()=>ops.Assignees(writer,2));
                // 0.3.12 map read model: one operational state per building, consistent with its counters.
                var mapStatus=J(ops.BuildingStatus(writer,1));
                var mapBuildings=mapStatus.GetProperty("buildings");
                Must(mapBuildings.GetArrayLength()>=1,"building status lists the portfolio buildings");
                long statusCrit=0,statusWarn=0,statusOk=0,statusOpen=0;
                foreach(var b in mapBuildings.EnumerateArray())
                {
                    string st=b.GetProperty("state").GetString()!;
                    long al=b.GetProperty("alarms_open").GetInt64(),ov=b.GetProperty("orders_overdue").GetInt64(),ds=b.GetProperty("orders_due_soon").GetInt64();
                    Must(st==(al>0||ov>0?"CRIT":ds>0?"WARN":"OK"),"building state follows its counters");
                    Must(b.GetProperty("orders_open").GetInt64()>=ov,"overdue orders are open orders");
                    statusOpen+=b.GetProperty("orders_open").GetInt64();
                    if(st=="CRIT")statusCrit++;else if(st=="WARN")statusWarn++;else statusOk++;
                }
                var statusTotals=mapStatus.GetProperty("totals");
                Must(statusTotals.GetProperty("crit").GetInt64()==statusCrit&&statusTotals.GetProperty("warn").GetInt64()==statusWarn
                    &&statusTotals.GetProperty("ok").GetInt64()==statusOk,"building status totals match the rows");
                Must(statusOpen==J(ops.OrderCounts(writer,1,null)).GetProperty("open").GetInt64(),"open orders per building add up to the portfolio counter");
                Throws<UnauthorizedAccessException>(()=>ops.BuildingStatus(writer,2));
                // 0.3.15 cost board: spend is what the ledger accepts, a draft budget never counts as budget.
                var costBefore=J(ops.CostBoard(writer,1,2026));
                decimal draftBefore=costBefore.GetProperty("totals").GetProperty("budget_draft_chf").GetDecimal();
                string budgetBefore=costBefore.GetProperty("totals").GetProperty("budget_chf").GetRawText();
                long firstBuilding=costBefore.GetProperty("buildings")[0].GetProperty("id").GetInt64();
                ops.CreateBudget(writer,new BudgetCreate(1,firstBuilding,2026,"OPEX",null,"1200.50","BUDGET-0315"));
                var cost=J(ops.CostBoard(writer,1,2026));
                Equal(draftBefore+1200.50m,cost.GetProperty("totals").GetProperty("budget_draft_chf").GetDecimal(),"a draft budget is reported apart");
                Equal(budgetBefore,cost.GetProperty("totals").GetProperty("budget_chf").GetRawText(),"a draft budget does not change the approved budget");
                decimal costSpent=0,costPending=0,invSpent=0,invPending=0,monthSpent=0;
                foreach(var b in cost.GetProperty("buildings").EnumerateArray())
                {
                    costSpent+=b.GetProperty("spent_chf").GetDecimal();costPending+=b.GetProperty("pending_chf").GetDecimal();
                    bool hasBudget=b.GetProperty("budget_chf").ValueKind!=JsonValueKind.Null;
                    Must((b.GetProperty("state").GetString()=="NOBUDGET")==!hasBudget,"a building without approved budget says so");
                }
                foreach(var i in cost.GetProperty("invoices").EnumerateArray())
                {
                    string st=i.GetProperty("state").GetString()!;
                    Must(st is "CONFIRMED" or "PENDING" or "REJECTED","invoice state domain");
                    if(st=="CONFIRMED")invSpent+=i.GetProperty("amount_chf").GetDecimal();else if(st=="PENDING")invPending+=i.GetProperty("amount_chf").GetDecimal();
                }
                foreach(var m in cost.GetProperty("months").EnumerateArray())monthSpent+=m.GetProperty("spent_chf").GetDecimal();
                Equal(costSpent,cost.GetProperty("totals").GetProperty("spent_chf").GetDecimal(),"portfolio spend is the sum of its buildings");
                Equal(costSpent,invSpent,"spend equals the confirmed invoice rows");
                Equal(costPending,invPending,"pending equals the unconfirmed invoice rows");
                Must(monthSpent<=costSpent,"monthly bars never exceed the confirmed spend");
                Equal(12,cost.GetProperty("months").GetArrayLength(),"twelve months");
                bool ownDraft=false;
                foreach(var g in cost.GetProperty("budgets").EnumerateArray())
                    if(g.GetProperty("evidence_ref").GetString()=="BUDGET-0315"){ownDraft=true;Must(!g.GetProperty("can_approve").GetBoolean(),"the author cannot approve the own budget");}
                Must(ownDraft,"the new draft is listed");
                Throws<UnauthorizedAccessException>(()=>ops.CostBoard(writer,2,2026));
                // 0.3.16: the one-statement acceptance rule returns exactly what the ledger accepts, building by building.
                long ledgerCompared=0;
                foreach(int ledgerYear in new[]{2024,2025,2026})
                {
                    using var lc=copy.Read();
                    var owner0=SqliteStore.Rows(lc,null,"SELECT id,building_id FROM fm_cost_allocations")
                        .ToDictionary(r=>Convert.ToInt64(r["id"],CultureInfo.InvariantCulture),r=>Convert.ToInt64(r["building_id"],CultureInfo.InvariantCulture));
                    var fast=LedgerService.ConfirmedAllocationIds(lc,null,1,ledgerYear);
                    foreach(var b in cost.GetProperty("buildings").EnumerateArray())
                    {
                        long bid0=b.GetProperty("id").GetInt64();
                        var slow=LedgerService.Postings(lc,null,bid0,ledgerYear,1).Valid.Select(v=>Convert.ToInt64(v["id"],CultureInfo.InvariantCulture)).ToHashSet();
                        var mine=fast.Where(id=>owner0[id]==bid0).ToHashSet();
                        Must(slow.SetEquals(mine),"same accepted postings for building "+bid0+" in "+ledgerYear+": ledger "+slow.Count+", board "+mine.Count);
                        ledgerCompared+=slow.Count;
                    }
                }
                Console.WriteLine("  ledger equivalence compared "+ledgerCompared+" accepted postings");
                // 0.3.16: a wrong budget is withdrawn (append-only) and stops counting; a service line is a part of the building budget.
                long ownBudget=0;
                foreach(var g in cost.GetProperty("budgets").EnumerateArray())if(g.GetProperty("evidence_ref").GetString()=="BUDGET-0315")ownBudget=g.GetProperty("id").GetInt64();
                Throws<ArgumentException>(()=>ops.WithdrawBudget(writer,new BudgetWithdraw(1,ownBudget," ","EV")));
                long draftsBeforeWithdraw=J(ops.Inbox(reviewer,1)).GetProperty("approvals").GetProperty("budgets_total").GetInt64();
                ops.WithdrawBudget(writer,new BudgetWithdraw(1,ownBudget,"Importo errato","WITHDRAW-0316"));
                // 0.3.19 regression: the "withdrawn" filter compared the wrong column and let a withdrawn budget through.
                Throws<KeyNotFoundException>(()=>ops.ApproveBudget(reviewer,new BudgetApprove(1,ownBudget,"EV-LATE")));
                Equal(draftsBeforeWithdraw-1,J(ops.Inbox(reviewer,1)).GetProperty("approvals").GetProperty("budgets_total").GetInt64(),"a withdrawn budget leaves the inbox count");
                var afterWithdraw=J(ops.CostBoard(writer,1,2026));
                Equal(draftBefore,afterWithdraw.GetProperty("totals").GetProperty("budget_draft_chf").GetDecimal(),"a withdrawn budget no longer counts");
                bool listedWithdrawn=false;
                foreach(var g in afterWithdraw.GetProperty("budgets").EnumerateArray())
                    if(g.GetProperty("id").GetInt64()==ownBudget){listedWithdrawn=g.GetProperty("status").GetString()=="WITHDRAWN"&&!g.GetProperty("can_withdraw").GetBoolean()&&!g.GetProperty("can_approve").GetBoolean();}
                Must(listedWithdrawn,"a withdrawn budget stays listed as withdrawn and offers no action");
                Throws<InvalidOperationException>(()=>ops.WithdrawBudget(writer,new BudgetWithdraw(1,ownBudget,"Ancora","EV")));
                Throws<UnauthorizedAccessException>(()=>ops.WithdrawBudget(writer,new BudgetWithdraw(2,ownBudget,"Altro portafoglio","EV")));
                decimal DraftOf(int y){foreach(var b in J(ops.CostBoard(writer,1,y)).GetProperty("buildings").EnumerateArray())
                    if(b.GetProperty("id").GetInt64()==firstBuilding)return b.GetProperty("budget_draft_chf").GetDecimal();return -1;}
                decimal split2027=DraftOf(2027);
                long part=J(ops.CreateBudget(writer,new BudgetCreate(1,firstBuilding,2027,"OPEX","ADM","300","BUDGET-PART"))).GetProperty("id").GetInt64();
                Equal(split2027+300m,DraftOf(2027),"without a general line the service lines add up");
                long whole=J(ops.CreateBudget(writer,new BudgetCreate(1,firstBuilding,2027,"OPEX",null,"1000","BUDGET-WHOLE"))).GetProperty("id").GetInt64();
                Equal(1000m,DraftOf(2027),"with a general line the service lines are a part of it, not an addition");
                ops.WithdrawBudget(writer,new BudgetWithdraw(1,whole,"Prova","EV"));ops.WithdrawBudget(writer,new BudgetWithdraw(1,part,"Prova","EV"));
                Equal(split2027,DraftOf(2027),"withdrawing restores the previous figure");
                Must(J(ops.CostBoard(writer,1,2026)).GetProperty("year_elapsed_percent").GetDecimal() is >=0 and <=100,"elapsed share of the year");
                // 0.3.16: Ticino public holidays count as non-working days in the energy reference.
                foreach(var (date,expected) in new[]{("2026-04-06",true),("2026-05-14",true),("2026-05-25",true),("2026-06-04",true),("2025-04-21",true),("2026-08-01",true),
                    ("2026-03-19",true),("2026-12-08",true),("2026-11-18",false),("2026-04-07",false),("2026-05-15",false)})
                    Equal(expected,EnergyAnalyticsService.IsTicinoHoliday(DateOnly.ParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture)),"Ticino holiday "+date);
                // 0.3.18: state of conservation, life cycle and investment plan. Everything is a dated statement with a proof.
                var condition=new ConditionService(copy);
                int nowYear=DateTime.Today.Year;string todayIso=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                var emptyBoard=J(condition.Board(writer,1,firstBuilding));
                Must(emptyBoard.GetProperty("ready").GetBoolean(),"the upgraded copy carries the v0.3.18 tables");
                Equal(11,emptyBoard.GetProperty("selected").GetProperty("elements").GetArrayLength(),"eleven building elements, graded or not");
                Equal(ConditionService.HorizonYears,emptyBoard.GetProperty("plan").GetProperty("years").GetArrayLength(),"ten-year horizon");
                long boiler=Id(facility.CreateAsset(writer,new CreateAsset(1,firstBuilding,"Caldaia di prova",3,"2025-06-01","ASSET-0318"),"fm0318-asset-create-01",new string('c',64)));
                JsonElement Comp(long asset){foreach(var x in J(condition.Board(writer,1,firstBuilding)).GetProperty("selected").GetProperty("components").EnumerateArray())
                    if(x.GetProperty("asset_id").GetInt64()==asset)return x;throw new InvalidOperationException("component not listed");}
                Equal("INITIAL",Comp(boiler).GetProperty("grade_source").GetString(),"a grade typed at registration is shown as initial");
                Throws<ArgumentException>(()=>condition.Assess(writer,new ConditionAssess(1,firstBuilding,boiler,null,6,todayIso,"Tecnico","","EV")));
                Throws<ArgumentException>(()=>condition.Assess(writer,new ConditionAssess(1,firstBuilding,boiler,"TETTO",3,todayIso,"Tecnico","","EV")));
                Throws<ArgumentException>(()=>condition.Assess(writer,new ConditionAssess(1,firstBuilding,null,null,3,todayIso,"Tecnico","","EV")));
                Throws<ArgumentException>(()=>condition.Assess(writer,new ConditionAssess(1,firstBuilding,null,"CANTINA",3,todayIso,"Tecnico","","EV")));
                Throws<ArgumentException>(()=>condition.Assess(writer,new ConditionAssess(1,firstBuilding,null,"TETTO",3,"2999-01-01","Tecnico","","EV")));
                Throws<ArgumentException>(()=>condition.Assess(writer,new ConditionAssess(1,firstBuilding,null,"TETTO",3,todayIso,"Tecnico",""," ")));
                Throws<UnauthorizedAccessException>(()=>condition.Assess(writer,new ConditionAssess(2,firstBuilding,null,"TETTO",3,todayIso,"Tecnico","","EV")));
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,boiler,null,2,"2025-01-10","Tecnico","vecchia","EV-A"));
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,boiler,null,5,"2026-01-10","Tecnico","fine vita","EV-B"));
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,boiler,null,1,"2024-01-10","Tecnico","registrata dopo ma più vecchia","EV-C"));
                Equal(5,Comp(boiler).GetProperty("grade").GetInt32(),"the assessment in force is the latest by date, not the last typed");
                Equal("ASSESSMENT",Comp(boiler).GetProperty("grade_source").GetString(),"a dated assessment replaces the initial grade");
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,null,"TETTO",4,todayIso,"Tecnico","","EV-T"));
                // Refused by the database itself, with the trigger's own message (not by a read-only connection).
                void Refused(string sql,string expected,params object?[] args)
                {
                    try{copy.Transaction((rc,rtx)=>{SqliteStore.Execute(rc,rtx,sql,args);return 0;});}
                    catch(SqliteException e) when(e.Message.Contains(expected,StringComparison.Ordinal)){return;}
                    throw new Exception("Expected the database to refuse: "+sql);
                }
                Refused("UPDATE fm_condition_assessments_v0318 SET grade=1","append-only");
                Refused("DELETE FROM fm_condition_assessments_v0318","append-only");
                Throws<ArgumentException>(()=>condition.SetLifecycle(writer,new LifecycleSet(1,boiler,nowYear+1,20,null,"Scheda","EV")));
                Throws<ArgumentException>(()=>condition.SetLifecycle(writer,new LifecycleSet(1,boiler,2000,0,null,"Scheda","EV")));
                Throws<ArgumentException>(()=>condition.SetLifecycle(writer,new LifecycleSet(1,boiler,2000,20,null," ","EV")));
                Throws<UnauthorizedAccessException>(()=>condition.SetLifecycle(writer,new LifecycleSet(2,boiler,2000,20,null,"Scheda","EV")));
                Must(Comp(boiler).GetProperty("end_of_life_year").ValueKind==JsonValueKind.Null,"no service life is assumed when none was stated");
                condition.SetLifecycle(writer,new LifecycleSet(1,boiler,nowYear-25,20,"85000","Scheda del costruttore","EV-L1"));
                Equal(nowYear-5,Comp(boiler).GetProperty("end_of_life_year").GetInt32(),"end of life = stated year + stated life");
                Must(Comp(boiler).GetProperty("past_end_of_life").GetBoolean(),"a component beyond its stated life is flagged");
                Equal("PAST_ASSESSED",Comp(boiler).GetProperty("life_status").GetString(),"assessed after its stated end of life");
                Equal(2,Comp(boiler).GetProperty("severity").GetInt32(),"grade 5 needs an intervention");
                Equal(125m,Comp(boiler).GetProperty("life_used_percent").GetDecimal(),"share of the stated life already used");
                condition.SetLifecycle(writer,new LifecycleSet(1,boiler,nowYear-25,30,null,"Perizia","EV-L2"));
                Equal(nowYear+5,Comp(boiler).GetProperty("end_of_life_year").GetInt32(),"the last life-cycle statement is the one in force");
                Must(Comp(boiler).GetProperty("replacement_cost_chf").ValueKind==JsonValueKind.Null,"a cost is not carried over from an older statement");
                Throws<ArgumentException>(()=>condition.CreateInvestment(writer,new InvestmentCreate(1,firstBuilding,null,"Tetto",nowYear-1,"1000","NECESSARY","","EV")));
                Throws<ArgumentException>(()=>condition.CreateInvestment(writer,new InvestmentCreate(1,firstBuilding,null,"Tetto",nowYear+1,"0","NECESSARY","","EV")));
                Throws<ArgumentException>(()=>condition.CreateInvestment(writer,new InvestmentCreate(1,firstBuilding,null,"Tetto",nowYear+1,"1000","URGENTE","","EV")));
                Throws<UnauthorizedAccessException>(()=>condition.CreateInvestment(writer,new InvestmentCreate(2,firstBuilding,null,"Tetto",nowYear+1,"1000","NECESSARY","","EV")));
                long roof=Id(condition.CreateInvestment(writer,new InvestmentCreate(1,firstBuilding,null,"Risanamento tetto",nowYear+1,"240000.50","NECESSARY","Infiltrazioni","EV-I1")));
                long swap=Id(condition.CreateInvestment(writer,new InvestmentCreate(1,firstBuilding,boiler,"Sostituzione caldaia",nowYear+1,"85000","RECOMMENDED","","EV-I2")));
                JsonElement YearRow(int y){foreach(var x in J(condition.Board(writer,1,null)).GetProperty("plan").GetProperty("years").EnumerateArray())
                    if(x.GetProperty("year").GetInt32()==y)return x;throw new InvalidOperationException("year not in horizon");}
                Equal(325000.50m,YearRow(nowYear+1).GetProperty("draft_chf").GetDecimal(),"drafts are summed apart");
                Equal(0m,YearRow(nowYear+1).GetProperty("approved_chf").GetDecimal(),"a draft is not an approved investment");
                Throws<UnauthorizedAccessException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,roof,"APPROVE",null,"EV")));
                condition.ActOnInvestment(reviewer,new InvestmentAction(1,roof,"APPROVE",null,"EV-APP"));
                Throws<InvalidOperationException>(()=>condition.ActOnInvestment(reviewer,new InvestmentAction(1,roof,"APPROVE",null,"EV-APP")));
                Equal(240000.50m,YearRow(nowYear+1).GetProperty("approved_chf").GetDecimal(),"approval by a second person moves the line to the approved plan");
                Throws<UnauthorizedAccessException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,roof,"WITHDRAW","Errore","EV")));
                Throws<ArgumentException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,swap,"WITHDRAW"," ","EV")));
                Throws<ArgumentException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,swap,"DELETE","x","EV")));
                condition.ActOnInvestment(writer,new InvestmentAction(1,swap,"WITHDRAW","Doppione","EV-W"));
                Throws<InvalidOperationException>(()=>condition.ActOnInvestment(reviewer,new InvestmentAction(1,swap,"APPROVE",null,"EV")));
                Equal(0m,YearRow(nowYear+1).GetProperty("draft_chf").GetDecimal(),"a withdrawn line no longer counts");
                Refused("UPDATE fm_investment_items_v0318 SET amount_rappen=1 WHERE id=@p0","immutable except for approval",roof);
                Refused("DELETE FROM fm_investment_items_v0318 WHERE id=@p0","never deleted",roof);
                Refused("DELETE FROM fm_investment_events_v0318","append-only");
                Refused("UPDATE fm_asset_lifecycle_v0318 SET expected_life_years=99","append-only");
                Throws<ArgumentException>(()=>condition.RecordFund(writer,new FundSnapshot(1,firstBuilding,"2999-12-31","1000","DOC")));
                condition.RecordFund(writer,new FundSnapshot(1,firstBuilding,"2024-12-31","300000","Consuntivo 2024"));
                condition.RecordFund(writer,new FundSnapshot(1,firstBuilding,"2025-12-31","420000.25","Consuntivo 2025"));
                Throws<InvalidOperationException>(()=>condition.RecordFund(writer,new FundSnapshot(1,firstBuilding,"2025-12-31","1","Doppio")));
                // 0.3.19: a wrong balance is withdrawn and replaced; balances belong to one portfolio.
                JsonElement Funds()=>J(condition.Board(writer,1,firstBuilding)).GetProperty("selected").GetProperty("fund_history");
                long wrong=0;foreach(var f in Funds().EnumerateArray())if(f.GetProperty("as_of").GetString()=="2025-12-31")wrong=f.GetProperty("id").GetInt64();
                Throws<ArgumentException>(()=>condition.WithdrawFund(writer,new FundWithdraw(1,wrong," ","EV")));
                // v0.4.4.3: the writer has no access to portfolio 2, so the answer is "not authorised", not "not found" (no hint about which numbers exist).
                Throws<UnauthorizedAccessException>(()=>condition.WithdrawFund(writer,new FundWithdraw(2,wrong,"x","EV")));
                condition.WithdrawFund(writer,new FundWithdraw(1,wrong,"Cifra errata","EV-FW"));
                Throws<InvalidOperationException>(()=>condition.WithdrawFund(writer,new FundWithdraw(1,wrong,"Ancora","EV")));
                foreach(var b in J(condition.Board(writer,1,null)).GetProperty("buildings").EnumerateArray())
                    if(b.GetProperty("id").GetInt64()==firstBuilding)Equal(300000m,b.GetProperty("fund_chf").GetDecimal(),"after a withdrawal the previous balance is the one in force");
                condition.RecordFund(writer,new FundSnapshot(1,firstBuilding,"2025-12-31","420000.25","Consuntivo 2025 corretto"));
                Equal(3,Funds().GetArrayLength(),"the withdrawn balance stays listed");
                Refused("UPDATE fm_fund_balances_v0319 SET balance_rappen=1","append-only");
                Refused("DELETE FROM fm_fund_withdrawals_v0319","append-only");
                // 0.3.19: beyond the stated life is a reason to look again, not a verdict.
                long pump=Id(facility.CreateAsset(writer,new CreateAsset(1,firstBuilding,"Pompa di prova",null,null,"ASSET-0319"),"fm0319-asset-create-01",new string('d',64)));
                condition.SetLifecycle(writer,new LifecycleSet(1,pump,nowYear-30,20,null,"Scheda","EV"));
                Equal("PAST_UNCHECKED",Comp(pump).GetProperty("life_status").GetString(),"never assessed since the stated end of life");
                Equal(1,Comp(pump).GetProperty("severity").GetInt32(),"to be looked at again, not an emergency");
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,pump,null,2,(nowYear-15)+"-06-01","Tecnico","","EV"));
                Equal("PAST_UNCHECKED",Comp(pump).GetProperty("life_status").GetString(),"an assessment older than the end of life does not confirm it");
                Must(Comp(pump).GetProperty("stale").GetBoolean(),"an assessment older than the review period is flagged");
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,pump,null,2,todayIso,"Tecnico","","EV"));
                Equal("PAST_ASSESSED",Comp(pump).GetProperty("life_status").GetString(),"assessed after the end of life");
                Equal(0,Comp(pump).GetProperty("severity").GetInt32(),"beyond stated life but found in order: no escalation");
                Must(!Comp(pump).GetProperty("stale").GetBoolean(),"a fresh assessment is not stale");
                condition.Assess(writer,new ConditionAssess(1,firstBuilding,pump,null,4,todayIso,"Tecnico","","EV"));
                Equal(2,Comp(pump).GetProperty("severity").GetInt32(),"grade 4 beyond the stated life needs an intervention");
                // 0.3.19: components and building elements are counted apart.
                foreach(var b in J(condition.Board(writer,1,null)).GetProperty("buildings").EnumerateArray())
                {
                    if(b.GetProperty("id").GetInt64()!=firstBuilding)continue;
                    int comps=0,els=0;foreach(var n in b.GetProperty("grades").EnumerateArray())comps+=n.GetInt32();foreach(var n in b.GetProperty("element_grades").EnumerateArray())els+=n.GetInt32();
                    Equal(b.GetProperty("components").GetInt32()-b.GetProperty("unassessed").GetInt32(),comps,"component grades count components only");
                    Equal(1,els,"element grades count elements only");
                }
                // 0.3.19: an approved line can be reported as carried out, once, with its final amount.
                Throws<InvalidOperationException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,swap,"COMPLETE",null,"EV",todayIso)));
                long drafted=Id(condition.CreateInvestment(writer,new InvestmentCreate(1,firstBuilding,null,"Facciata",nowYear+2,"1000","OPTIONAL","","EV")));
                Throws<InvalidOperationException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,drafted,"COMPLETE",null,"EV",todayIso)));
                Throws<ArgumentException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,roof,"COMPLETE",null,"EV","2999-01-01")));
                Throws<ArgumentException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,roof,"COMPLETE",null,"EV",todayIso,"100",987654321)));
                condition.ActOnInvestment(writer,new InvestmentAction(1,roof,"COMPLETE",null,"EV-DONE",todayIso,"251300.40"));
                Throws<InvalidOperationException>(()=>condition.ActOnInvestment(writer,new InvestmentAction(1,roof,"COMPLETE",null,"EV",todayIso)));
                Throws<InvalidOperationException>(()=>condition.ActOnInvestment(reviewer,new InvestmentAction(1,roof,"WITHDRAW","Tardi","EV")));
                Equal(0m,YearRow(nowYear+1).GetProperty("approved_chf").GetDecimal(),"a line carried out no longer weighs on the plan");
                var planNow=J(condition.Board(writer,1,null)).GetProperty("plan");
                Equal(251300.40m,planNow.GetProperty("completed_chf").GetDecimal(),"final amounts of the lines carried out");
                foreach(var i in planNow.GetProperty("items").EnumerateArray())
                    if(i.GetProperty("id").GetInt64()==roof){Equal("COMPLETED",i.GetProperty("status").GetString(),"status of a line carried out");Must(!i.GetProperty("can_complete").GetBoolean()&&!i.GetProperty("can_withdraw").GetBoolean(),"a completed line offers no action");}
                Refused("DELETE FROM fm_investment_completions_v0319","append-only");
                // 0.3.19: drafts of the plan reach the inbox; the map gets the worst grade as a separate fact.
                var inbox0319=J(ops.Inbox(reviewer,1)).GetProperty("approvals");
                Must(inbox0319.GetProperty("investments_total").GetInt64()>=1,"plan drafts wait in the inbox");
                foreach(var b in J(ops.BuildingStatus(writer,1)).GetProperty("buildings").EnumerateArray())
                    if(b.GetProperty("building_id").GetInt64()==firstBuilding)Equal(5,b.GetProperty("condition_worst_grade").GetInt32(),"worst grade in force reaches the map");
                foreach(var b in J(condition.Board(writer,1,null)).GetProperty("buildings").EnumerateArray())
                {
                    if(b.GetProperty("id").GetInt64()!=firstBuilding)continue;
                    Equal(420000.25m,b.GetProperty("fund_chf").GetDecimal(),"the fund shown is the latest stated balance");
                    Equal("CRIT",b.GetProperty("state").GetString(),"worst grade 5 makes the building critical");
                    Equal(5,b.GetProperty("worst_grade").GetInt32(),"worst grade over components and elements");
                }
                Throws<UnauthorizedAccessException>(()=>condition.Board(writer,2,null));
                Throws<UnauthorizedAccessException>(()=>condition.Board(writer,1,987654321));
            }
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        });

        Check("FM 0.3.6 display_name migration, validation, me endpoint and ACL",()=>
        {
            var src=Path.Combine(Path.GetTempPath(),"swissfm-dn035-"+Guid.NewGuid().ToString("N")+".sqlite");
            var dst=Path.Combine(Path.GetTempPath(),"swissfm-dn036-"+Guid.NewGuid().ToString("N")+".sqlite");
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-dn036b-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,src);
                static bool HasColumn(string path,string col)
                {
                    using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly}.ToString());
                    c.Open();
                    using var cmd=c.CreateCommand();
                    cmd.CommandText="SELECT 1 FROM pragma_table_info('fm_users') WHERE name=@n";
                    cmd.Parameters.AddWithValue("@n",col);
                    return cmd.ExecuteScalar() is not null;
                }
                static List<(long id,string username,string role)> Users(string path)
                {
                    using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly}.ToString());
                    c.Open();
                    using var cmd=c.CreateCommand();
                    cmd.CommandText="SELECT id,username,role FROM fm_users ORDER BY id";
                    using var r=cmd.ExecuteReader();
                    var list=new List<(long,string,string)>();
                    while(r.Read()) list.Add((r.GetInt64(0),r.GetString(1),r.GetString(2)));
                    return list;
                }
                Must(!HasColumn(src,"display_name"),"v0.3.5 fixture has no display_name");
                var before=Users(src);
                Must(before.Count>=2,"fixture users present");
                var origin=new SqliteStore(src,store.GeoPackagePath);
                origin.BackupTo(dst);
                new SqliteStore(dst,store.GeoPackagePath).UpgradeDisplayNameCopyOnly();
                Must(HasColumn(dst,"display_name"),"copy gained display_name");
                Must(!HasColumn(src,"display_name"),"original v0.3.5 DB unchanged");
                var after=Users(dst);
                Equal(before.Count,after.Count,"user count preserved");
                for(int i=0;i<before.Count;i++)
                {
                    Equal(before[i].id,after[i].id,"id preserved");
                    Equal(before[i].username,after[i].username,"username preserved");
                    Equal(before[i].role,after[i].role,"role preserved");
                }
                using(var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dst,Mode=SqliteOpenMode.ReadOnly}.ToString()))
                {
                    c.Open();
                    using var cmd=c.CreateCommand();
                    cmd.CommandText="SELECT COUNT(*) FROM fm_users WHERE display_name IS NOT NULL";
                    Equal(0L,Convert.ToInt64(cmd.ExecuteScalar(),CultureInfo.InvariantCulture),"existing names stay NULL");
                }

                Equal("Marco Bernasconi",AuthService.NormalizeDisplayName("  Marco   Bernasconi  "),"trim and collapse spaces");
                Equal("D'Angelo",AuthService.NormalizeDisplayName("D'Angelo"),"apostrophe allowed");
                Must(AuthService.NormalizeDisplayName("   ") is null,"blank clears");
                Throws<ArgumentException>(()=>AuthService.NormalizeDisplayName(new string('A',81)));
                Throws<ArgumentException>(()=>AuthService.NormalizeDisplayName("Nome <script>"));
                Throws<ArgumentException>(()=>AuthService.NormalizeDisplayName("User@Host"));

                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                Must(HasColumn(tmp,"display_name"),"UpgradeCopyOnly also applies v0.3.6");
                var ops=new OperationsService(copy);
                var auth=new AuthService(copy);
                var writer=new Actor(1,"writer","MANAGER","csrf-w");
                var reviewer=new Actor(2,"reviewer","MANAGER","csrf-r");
                Throws<UnauthorizedAccessException>(()=>auth.SetDisplayName(writer,2,"Laura Ferrari"));
                var self=auth.SetDisplayName(writer,1,"Marco Bernasconi");
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(self)))
                {
                    Equal("Marco Bernasconi",doc.RootElement.GetProperty("display_name").GetString(),"self update");
                    Equal("csrf-w",doc.RootElement.GetProperty("csrf").GetString(),"self update keeps csrf");
                }
                // SessionView includes csrf from the actor
                var me=auth.SessionView(writer);
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(me)))
                {
                    Equal("writer",doc.RootElement.GetProperty("username").GetString(),"me username");
                    Equal("Marco Bernasconi",doc.RootElement.GetProperty("display_name").GetString(),"me display_name");
                    Equal("csrf-w",doc.RootElement.GetProperty("csrf").GetString(),"me csrf");
                }
                long adminId=copy.Transaction((c,tx)=>
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role,display_name) VALUES(@p0,@p1,@p2,'ADMIN',@p3)",
                        "admin036",new byte[16],new byte[32],"Amministratore Prova"));
                var admin=new Actor(adminId,"admin036","ADMIN","csrf-a");
                var other=auth.SetDisplayName(admin,2,"Laura Ferrari");
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(other)))
                    Equal("Laura Ferrari",doc.RootElement.GetProperty("display_name").GetString(),"admin can set another user");
                Throws<UnauthorizedAccessException>(()=>auth.SetDisplayName(reviewer,1,"Intruso"));
                var order=ops.CreateOrder(writer,new WorkOrderCreate(1,1,null,null,"Ordine nome visibile","doc","NORMAL","INSPECTION",null,"EV-036"),
                    "fm036-display-order-01",new string('d',64));
                long oid;
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(order)))
                    oid=doc.RootElement.GetProperty("id").GetInt64();
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(ops.ListOrders(reviewer,1,null,null,null,null,null,1,50,null,null))))
                {
                    var found=doc.RootElement.GetProperty("orders").EnumerateArray().First(x=>x.GetProperty("id").GetInt64()==oid);
                    var cb=found.GetProperty("created_by");
                    Equal("writer",cb.GetProperty("username").GetString(),"list username");
                    Equal("Marco Bernasconi",cb.GetProperty("display_name").GetString(),"list display_name");
                    Must(!found.GetProperty("created_by_you").GetBoolean(),"reviewer is not the creator");
                }
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(ops.GetOrder(reviewer,1,oid))))
                    Equal("Marco Bernasconi",doc.RootElement.GetProperty("created_by").GetProperty("display_name").GetString(),"detail display_name");
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(ops.ListOrders(reviewer,1,null,null,null,"Bernasconi",null,1,50,null,null))))
                    Must(doc.RootElement.GetProperty("orders").EnumerateArray().Any(x=>x.GetProperty("id").GetInt64()==oid),"search by display_name");
                Throws<InvalidOperationException>(()=>origin.RequireCurrentSchema());
                new SqliteStore(dst,store.GeoPackagePath).RequireCurrentSchema();
                Throws<InvalidOperationException>(()=>auth.SetDisplayName(writer,1,"Laura Ferrari"));
                Throws<InvalidOperationException>(()=>auth.SetDisplayName(writer,1,"  laura   ferrari "));
                Throws<InvalidOperationException>(()=>auth.SetDisplayName(writer,1,"reviewer"));
                var again=auth.SetDisplayName(writer,1,"Marco Bernasconi");
                using(var keep=JsonDocument.Parse(JsonSerializer.Serialize(again)))
                    Equal("Marco Bernasconi",keep.RootElement.GetProperty("display_name").GetString(),"keeping own name is allowed");
                // clearing the name
                auth.SetDisplayName(writer,1,"");
                using(var doc=JsonDocument.Parse(JsonSerializer.Serialize(auth.SessionView(writer))))
                    Must(doc.RootElement.GetProperty("display_name").ValueKind==JsonValueKind.Null,"cleared name is null");
            }
            finally
            {
                SqliteConnection.ClearAllPools(); // R0 REV8 · Windows does not delete a file that a pooled connection still holds
                foreach(var f in new[]{src,dst,tmp}) if(File.Exists(f)) File.Delete(f);
            }
        });

        Check("Swiss format CHF grouping, dates and CSV formula injection",()=>
        {
            Equal("CHF 1\u2019234.50",SwissFormat.Chf(123450),"chf");
            Equal("CHF 100.00",SwissFormat.Chf(10000),"100");
            Equal("\u2212CHF 250.00",SwissFormat.Chf(-25000),"credit");
            Equal("1\u2019234.50",SwissFormat.Amount(123450),"amount");
            Equal("17.11.2026",SwissFormat.Date("2026-11-17"),"date");
            Equal("'=cmd",SwissFormat.CsvCell("=cmd"),"formula =");
            Equal("'+123",SwissFormat.CsvCell("+123"),"formula +");
            Equal("hello",SwissFormat.CsvCell("hello"),"plain");
            Must(SwissFormat.CsvLine("a","=b").StartsWith("a;'",StringComparison.Ordinal),"csv line escapes");
        });

        Check("FM 0.3.15 costs board: totals match confirmed OPEX, ACL non-member/analyst/anonymous",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-costs-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var fin=new FinancialService(copy);
                var ops=new OperationsService(copy);
                var auth=new AuthService(copy);
                var writer=new Actor(1,"writer","MANAGER","");
                var reviewer=new Actor(2,"reviewer","MANAGER","");
                long outsiderId=copy.Transaction((c,tx)=>
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role) VALUES(@p0,@p1,@p2,'MANAGER')","outsider",new byte[16],new byte[32]));
                var outsider=new Actor(outsiderId,"outsider","MANAGER","");
                long analystId=copy.Transaction((c,tx)=>
                {
                    long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role) VALUES(@p0,@p1,@p2,'ANALYST')","analyst-cost",new byte[16],new byte[32]);
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_user_portfolios(user_id,portfolio_id) VALUES(@p0,@p1)",id,1);
                    return id;
                });
                var analyst=new Actor(analystId,"analyst-cost","ANALYST","");
                decimal spentBefore;
                using(var before=JsonDocument.Parse(JsonSerializer.Serialize(ops.CostBoard(writer,1,2025))))
                    spentBefore=before.RootElement.GetProperty("totals").GetProperty("spent_chf").GetDecimal();
                fin.CreateInvoice(writer,new InvoiceCreate(1,"INVOICE","ELETTRO TI","F-2025-200","2025-03-10","200.00","EV-200",
                    new List<InvoiceLine>{new(1,"OPEX","ADM","200.00","2025-01-01","2025-12-31",
                        new List<InvoiceAllocation>{new(1,2025,"200.00","DIRECT","EV-200-A")})}),
                    "create-invoice-cost-200-001",new string('a',64));
                using(var created=JsonDocument.Parse(JsonSerializer.Serialize(
                    fin.CreateInvoice(writer,new InvoiceCreate(1,"CREDIT_NOTE","FACCHINI SA","NC-2025-20","2025-07-15","-20.00","EV-NC",
                        new List<InvoiceLine>{new(1,"OPEX","ADM","-20.00","2025-01-01","2025-12-31",
                            new List<InvoiceAllocation>{new(1,2025,"-20.00","DIRECT","EV-NC-A")})}),
                    "create-invoice-cost-nc-001",new string('b',64)))))
                    fin.VerifyInvoice(reviewer,created.RootElement.GetProperty("id").GetInt64(),new InvoiceVerify(1,"NC-REVIEW"),"verify-invoice-cost-nc-001",new string('c',64));
                long pending200;
                using(var c200=copy.Read())
                    pending200=SqliteStore.Count(c200,null,"SELECT id FROM fm_documents WHERE document_ref='F-2025-200'");
                fin.VerifyInvoice(reviewer,pending200,new InvoiceVerify(1,"OK-200"),"verify-invoice-cost-200-001",new string('d',64));
                var pendingCreate=fin.CreateInvoice(writer,new InvoiceCreate(1,"INVOICE","FACCHINI SA","F-2025-PEND","2025-06-02","50.00","EV-PEND",
                    new List<InvoiceLine>{new(1,"OPEX","ADM","50.00","2025-01-01","2025-12-31",
                        new List<InvoiceAllocation>{new(1,2025,"50.00","DIRECT","EV-PEND-A")})}),
                    "create-invoice-cost-pend-001",new string('e',64));
                long pendingId;
                using(var pdoc=JsonDocument.Parse(JsonSerializer.Serialize(pendingCreate)))
                    pendingId=pdoc.RootElement.GetProperty("id").GetInt64();
                var draft=ops.CreateBudget(writer,new BudgetCreate(1,1,2025,"OPEX","ADM","400.00","BUDGET-EV-COST"));
                long budgetId;
                using(var bdoc=JsonDocument.Parse(JsonSerializer.Serialize(draft)))
                    budgetId=bdoc.RootElement.GetProperty("id").GetInt64();
                ops.ApproveBudget(reviewer,new BudgetApprove(1,budgetId,"BUDGET-OK"));

                using var boardJson=JsonDocument.Parse(JsonSerializer.Serialize(ops.CostBoard(writer,1,2025)));
                var board=boardJson.RootElement;
                var totals=board.GetProperty("totals");
                Equal(spentBefore+180.00m,totals.GetProperty("spent_chf").GetDecimal(),"verified 200 minus credit 20 reaches the board");
                Must(totals.GetProperty("pending_chf").GetDecimal()>=50.00m,"unverified invoice stays pending");
                Must(board.GetProperty("invoices").GetArrayLength()>=1,"invoices are on the board (no separate /invoices endpoint)");
                Throws<UnauthorizedAccessException>(()=>ops.CostBoard(outsider,1,2025));
                using var asJson=JsonDocument.Parse(JsonSerializer.Serialize(ops.CostBoard(analyst,1,2025)));
                Equal(totals.GetProperty("spent_chf").GetDecimal(),asJson.RootElement.GetProperty("totals").GetProperty("spent_chf").GetDecimal(),"analyst can read the board");
                Throws<UnauthorizedAccessException>(()=>ops.ApproveBudget(analyst,new BudgetApprove(1,budgetId,"NO")));
                Throws<UnauthorizedAccessException>(()=>fin.VerifyInvoice(analyst,pendingId,new InvoiceVerify(1,"NO"),"verify-invoice-cost-analyst-001",new string('f',64)));
                Must(auth.FromCookie(null) is null,"anonymous has no session (HTTP 401)");
                Must(auth.FromCookie("") is null,"empty cookie is not a session (HTTP 401)");
            }
            finally { if(File.Exists(tmp))File.Delete(tmp); }
        });

        Check("FM 0.4.0 energy overview: totals match SQL, ACL non-member/analyst/anonymous",()=>
        {
            var tmp=Path.Combine(Path.GetTempPath(),"swissfm-energy-"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                File.Copy(fixture,tmp);
                var copy=new SqliteStore(tmp,store.GeoPackagePath);
                copy.UpgradeCopyOnly();
                var fac=new FacilityService(copy);
                var energy=new EnergyOverviewService(copy);
                var auth=new AuthService(copy);
                var writer=new Actor(1,"writer","MANAGER","");
                long outsiderId=copy.Transaction((c,tx)=>
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role) VALUES(@p0,@p1,@p2,'MANAGER')","outsider-e",new byte[16],new byte[32]));
                var outsider=new Actor(outsiderId,"outsider-e","MANAGER","");
                long analystId=copy.Transaction((c,tx)=>
                {
                    long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role) VALUES(@p0,@p1,@p2,'ANALYST')","analyst-energy",new byte[16],new byte[32]);
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_user_portfolios(user_id,portfolio_id) VALUES(@p0,@p1)",id,1);
                    return id;
                });
                var analyst=new Actor(analystId,"analyst-energy","ANALYST","");
                // YTD windows end today, so readings must cover through DateTime.Today.
                string ytd=DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                string ytdPrev=DateOnly.FromDateTime(DateTime.Today).AddYears(-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                var meter=(JsonElement)JsonSerializer.SerializeToElement(fac.CreateMeter(writer,new MeterCreate(1,1,"EL-TEST","electricity","kWh","EV-M1")));
                long meterId=meter.GetProperty("id").GetInt64();
                fac.AddMeterReading(writer,new MeterReading(1,meterId,"2025-01-01",ytdPrev,"10000.000","EV-2025"));
                fac.AddMeterReading(writer,new MeterReading(1,meterId,"2026-01-01",ytd,"11200.000","EV-2026"));
                var heat=(JsonElement)JsonSerializer.SerializeToElement(fac.CreateMeter(writer,new MeterCreate(1,1,"HEAT-TEST","heat","kWh","EV-M2")));
                long heatId=heat.GetProperty("id").GetInt64();
                fac.AddMeterReading(writer,new MeterReading(1,heatId,"2026-01-01","2026-06-30","2000.000","EV-H-P"));
                using var ovJson=JsonDocument.Parse(JsonSerializer.Serialize(energy.Overview(writer,1,2026,null)));
                var ov=ovJson.RootElement;
                long sqlCurrent=copy.Transaction((c,tx)=>Convert.ToInt64(SqliteStore.Scalar(c,tx,$"""
                    SELECT COALESCE(SUM(c.quantity_milli),0) FROM fm_meter_consumption c
                    JOIN fm_meters m ON m.id=c.meter_id
                    JOIN portfolio_buildings pb ON pb.building_id=m.building_id AND pb.portfolio_id=1
                    WHERE m.vector='electricity' AND m.unit='kWh'
                      AND c.period_start>='2026-01-01' AND c.period_end<='{ytd}'
                      AND pb.valid_from<='{ytd}' AND (pb.valid_to IS NULL OR pb.valid_to>='{ytd}')
                    """)??0,CultureInfo.InvariantCulture));
                long sqlPrev=copy.Transaction((c,tx)=>Convert.ToInt64(SqliteStore.Scalar(c,tx,$"""
                    SELECT COALESCE(SUM(c.quantity_milli),0) FROM fm_meter_consumption c
                    JOIN fm_meters m ON m.id=c.meter_id
                    JOIN portfolio_buildings pb ON pb.building_id=m.building_id AND pb.portfolio_id=1
                    WHERE m.vector='electricity' AND m.unit='kWh'
                      AND c.period_start>='2025-01-01' AND c.period_end<='{ytdPrev}'
                      AND pb.valid_from<='{ytd}' AND (pb.valid_to IS NULL OR pb.valid_to>='{ytd}')
                    """)??0,CultureInfo.InvariantCulture));
                // Overview is YTD to today; readings cover through DateTime.Today so they are comparable.
                Equal(sqlCurrent,ov.GetProperty("electricity_current_milli").GetInt64(),"current matches SQL");
                Equal(sqlPrev,ov.GetProperty("electricity_previous_milli").GetInt64(),"previous matches SQL");
                Equal(11200000L,sqlCurrent,"11200 kWh");
                Equal(10000000L,sqlPrev,"10000 kWh");
                Equal("alert",ov.GetProperty("electricity_tone").GetString(),"12 percent over");
                Must(ov.GetProperty("partial").GetBoolean(),"heat half-year is partial");
                Must(ov.GetProperty("baseline").ValueKind==System.Text.Json.JsonValueKind.Null,"no invented baseline");
                Must(ov.GetProperty("target").ValueKind==System.Text.Json.JsonValueKind.Null,"no invented target");
                Throws<UnauthorizedAccessException>(()=>energy.Overview(outsider,1,2026,null));
                using var asJson=JsonDocument.Parse(JsonSerializer.Serialize(energy.Overview(analyst,1,2026,null)));
                Equal(sqlCurrent,asJson.RootElement.GetProperty("electricity_current_milli").GetInt64(),"analyst can read");
                Must(auth.FromCookie(null) is null,"anonymous has no session (HTTP 401)");
                Must(auth.FromCookie("") is null,"empty cookie is not a session (HTTP 401)");
            }
            finally { if(File.Exists(tmp))File.Delete(tmp); }
        });


        GeoReferenceChecks.Run(Check,root);
        DiagnosticsChecks.Run(Check,root);
        DiagnosticsChecks.RunInvoices(Check,root);
        DiagnosticsChecks.RunContracts(Check,root);
        DiagnosticsChecks.RunMeterReadings(Check,root);
        DiagnosticsChecks.RunContractRule(Check,root);
        DiagnosticsChecks.RunMessages(Check,root);
        DiagnosticsChecks.RunApprovals(Check,root);
        DiagnosticsChecks.RunChoices(Check,root);
        DiagnosticsChecks.RunInputRules(Check,root);
        V0419Checks5.Run(Check,root);
        V0419Checks3.Run(Check,root);
        V0419Checks1.Run(Check,root);
        V0419Checks2.Run(Check,root);
        V0419Checks4.Run(Check,root);
        V0419Checks6.Run(Check,root);
        V0420Checks1.Run(Check,root);
        V0421Checks1.Run(Check,root);
        V0422Checks1.Run(Check,root);
        V0424Checks1.Run(Check,root);
        V0425Checks1.Run(Check,root);
        V0425Checks2.Run(Check,root);
        V0426Checks1.Run(Check,root);
        V0428Checks1.Run(Check,root);
        V0429Checks2.Run(Check,root);
        V0429Checks3.Run(Check,root);
        V0430Checks1.Run(Check,root);
        V0430Checks2.Run(Check,root);
        V0431Checks1.Run(Check,root);
        V0432Checks1.Run(Check,root);
        V0433Checks1.Run(Check,root);
        V0434Checks1.Run(Check,root);
        V0435Checks1.Run(Check,root);   // v0.4.35
        V0436Checks1.Run(Check,root);   // v0.4.36
        V0437Checks1.Run(Check,root);   // v0.4.37
        V0438Checks1.Run(Check,root);   // v0.4.38
        V0439Checks1.Run(Check,root);   // v0.4.39
        V0440Checks1.Run(Check,root);   // v0.4.40
        V0441Checks1.Run(Check,root);   // v0.4.41
        V0441Checks2.Run(Check,root);   // v0.4.41 · section 23.10, the corrections after the independent review
        V0442Checks1.Run(Check,root);   // v0.4.42 · section 24, «Misure contro modello» (verdetto v1)
        V0442Checks2.Run(Check,root);   // v0.4.42 · correction cycle 1 after the review (design 24.13): safe CSV lines, late counters, tie rule, «sensori finti v4»
        V0443Checks1.Run(Check,root);   // v0.4.43 · section 25, gate G00: one snapshot per report, logical hash of the archive
        V0443Checks2.Run(Check,root);   // v0.4.43 · correction cycle 1 after the audit (design 25.12): what the snapshot binds, new identity at restore, refusals of copies and paths, lock on the archive
        V04431Checks1.Run(Check,root);
        V04431Checks2.Run(Check,root);
        V04431Checks3.Run(Check,root);   // v0.4.43.1 · phase E (design 26.4): SQLite, backup and restore, DB-001 … DB-020 (those that need a second process are in tools/test_sqlite_v04431.py)   // v0.4.43.1 · phase D (design 26.3): «verdetto v2», MAT-001 … MAT-018   // v0.4.43.1 · phase C (design 26.1, 26.2): the injected clock, the identity «istantanea v2», DET-001 … DET-015
        V04432Checks1.Run(Check,root);   // v0.4.43.2 · phase H (design 27): MAT-001 … MAT-020 of the 0.4.43.2 numbering, classes of the coverage qualification, RMSE/MAE/bias (the old checks are the «MAT431-» ones)
        V04433Checks1.Run(Check,root);   // v0.4.43.3 · phase H (design 28, G16-001 …): rule «qualificazione v1» against «v2»; phase G (RR-27): fingerprint of the configuration and page of the settings
        V044415Checks.Run(Check);
        V044416Checks.Run(Check,root);
        V044422Checks.Run(Check,root);
        Console.WriteLine($"TOTAL PASSED={passed} FAILED={failed} SKIPPED={skipped}");
        if(failed!=0)Environment.ExitCode=1;
    }
}
