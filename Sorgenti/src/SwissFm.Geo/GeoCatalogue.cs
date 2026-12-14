using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SwissFm.Geo;

/// <summary>
/// Approximate Swiss polynomial conversions for CARTOGRAPHIC display only. Crosschecked against
/// PROJ on 150 source buildings: sample max error 0.666 m. NOT for cadastral measurement.
/// Authoritative coordinate values remain EPSG:2056 in the source GeoPackage.
/// </summary>
public static class SwissCrs
{
    // v0.4.4.2: rigorous formulas (swisstopo, "Formule e costanti per il calcolo della proiezione cilindrica a asse obliquo
    // e della trasformazione tra sistemi di riferimento"): oblique Mercator on Bessel 1841, then the three-parameter shift
    // CH1903+ → WGS84, which is exact by definition. Checked against swisstopo REFRAME on 14 points (see GeoReferenceChecks).
    // The ellipsoidal height is not known here and is taken as 0: the effect on the position is below 2 cm at 4000 m.
    private const double A=6377397.155,E2=0.006674372230614,Aw=6378137.0,E2w=0.00669437999014;
    private const double Dx=674.374,Dy=15.056,Dz=405.346;
    private static readonly double E=Math.Sqrt(E2);
    private static readonly double Phi0=(46+57/60d+8.66/3600d)*Math.PI/180d,Lambda0=(7+26/60d+22.50/3600d)*Math.PI/180d;
    private static readonly double R=A*Math.Sqrt(1-E2)/(1-E2*Math.Sin(Phi0)*Math.Sin(Phi0));
    private static readonly double Alpha=Math.Sqrt(1+E2/(1-E2)*Math.Pow(Math.Cos(Phi0),4));
    private static readonly double B0=Math.Asin(Math.Sin(Phi0)/Alpha);
    private static readonly double K=Math.Log(Math.Tan(Math.PI/4+B0/2))-Alpha*Math.Log(Math.Tan(Math.PI/4+Phi0/2))
        +Alpha*E/2*Math.Log((1+E*Math.Sin(Phi0))/(1-E*Math.Sin(Phi0)));

    private static (double Lon,double Lat) Shift(double lon,double lat,double a1,double e1,double a2,double e2,double sign)
    {
        double n=a1/Math.Sqrt(1-e1*Math.Sin(lat)*Math.Sin(lat));
        double x=n*Math.Cos(lat)*Math.Cos(lon)+sign*Dx,y=n*Math.Cos(lat)*Math.Sin(lon)+sign*Dy,z=n*(1-e1)*Math.Sin(lat)+sign*Dz;
        double p=Math.Sqrt(x*x+y*y),phi=Math.Atan2(z,p*(1-e2));
        for(int i=0;i<8;i++){double m=a2/Math.Sqrt(1-e2*Math.Sin(phi)*Math.Sin(phi));phi=Math.Atan2(z+e2*m*Math.Sin(phi),p);}
        return (Math.Atan2(y,x),phi);
    }
    public static (double Lon,double Lat) ToWgs(double e,double n)
    {
        double y=e-2_600_000d,x=n-1_200_000d;
        double l1=y/R,b1=2*(Math.Atan(Math.Exp(x/R))-Math.PI/4);
        double b=Math.Asin(Math.Cos(B0)*Math.Sin(b1)+Math.Sin(B0)*Math.Cos(b1)*Math.Cos(l1));
        double l=Math.Atan2(Math.Sin(l1),Math.Cos(B0)*Math.Cos(l1)-Math.Sin(B0)*Math.Tan(b1));
        double lambda=Lambda0+l/Alpha,phi=b;
        for(int i=0;i<12;i++)
        {
            double s=(Math.Log(Math.Tan(Math.PI/4+b/2))-K)/Alpha+E*Math.Log(Math.Tan(Math.PI/4+Math.Asin(E*Math.Sin(phi))/2));
            phi=2*Math.Atan(Math.Exp(s))-Math.PI/2;
        }
        var w=Shift(lambda,phi,A,E2,Aw,E2w,+1);
        return (w.Lon*180d/Math.PI,w.Lat*180d/Math.PI);
    }
    public static (double E,double N) ToLv95(double lon,double lat)
    {
        var c=Shift(lon*Math.PI/180d,lat*Math.PI/180d,Aw,E2w,A,E2,-1);
        double phi=c.Lat,lambda=c.Lon;
        double s=Alpha*Math.Log(Math.Tan(Math.PI/4+phi/2))-Alpha*E/2*Math.Log((1+E*Math.Sin(phi))/(1-E*Math.Sin(phi)))+K;
        double b=2*(Math.Atan(Math.Exp(s))-Math.PI/4),l=Alpha*(lambda-Lambda0);
        double l1=Math.Atan2(Math.Sin(l),Math.Sin(B0)*Math.Tan(b)+Math.Cos(B0)*Math.Cos(l));
        double b1=Math.Asin(Math.Cos(B0)*Math.Sin(b)-Math.Sin(B0)*Math.Cos(b)*Math.Cos(l));
        return (2_600_000d+R*l1,1_200_000d+R/2*Math.Log((1+Math.Sin(b1))/(1-Math.Sin(b1))));
    }
}

public sealed class GeoCatalogue
{
    private readonly SqliteStore db;
    public GeoCatalogue(SqliteStore s)=>db=s;
    private static long Num(object? value) => Convert.ToInt64(value,CultureInfo.InvariantCulture);
    private static double Doub(object? value) => Convert.ToDouble(value,CultureInfo.InvariantCulture);
    public object Status()
    {
        using var c=db.GeoRead();
        return new {
            status="READY",buildings=SqliteStore.Count(c,null,"SELECT COUNT(*) FROM edificio"),
            source="GPKG/REA · dati registrati, non verificati online",
            source_date=SqliteStore.Scalar(c,null,"SELECT MAX(data_rif) FROM edificio"),
            crs="EPSG:2056",financial_records="NOT_IMPORTED"
        };
    }
    public object Municipalities()
    {
        using var c=db.GeoRead();
        return SqliteStore.Rows(c,null,"SELECT codice,nome FROM territorio WHERE tipo='comune' ORDER BY nome");
    }
    public object Search(string text,int limit=25)
    {
        string q=(text??"").Trim();
        if(q.Length is <1 or >80) throw new ArgumentException("Ricerca: 1-80 caratteri");
        limit=Math.Clamp(limit,1,50);
        using var c=db.GeoRead();
        List<Dictionary<string,object?>> rows;
        if(q.All(char.IsDigit))
        {
            if(q.Length>10 || !long.TryParse(q,out long egid) || egid<=0 || egid>=10_000_000_000L)
                return new {items=Array.Empty<object>(),limit};
            rows=SqliteStore.Rows(c,null,"""
              SELECT e.egid,e.coord_e,e.coord_n,t.nome AS comune,e.anno_costruzione
              FROM edificio e JOIN territorio t ON t.id=e.id_territorio
              WHERE e.egid=@p0 LIMIT @p1
              """,egid,limit);
        }
        else
        {
            string escaped=q.Replace("\\","\\\\").Replace("%","\\%").Replace("_","\\_");
            rows=SqliteStore.Rows(c,null,"""
              SELECT e.egid,e.coord_e,e.coord_n,t.nome AS comune,e.anno_costruzione
              FROM edificio e JOIN territorio t ON t.id=e.id_territorio
              WHERE t.nome LIKE @p0 ESCAPE '\' ORDER BY t.nome,e.id LIMIT @p1
              ""","%"+escaped+"%",limit);
        }
        var items=rows.Select(r=>
        {
            var (lon,lat)=SwissCrs.ToWgs(Doub(r["coord_e"]),Doub(r["coord_n"]));
            return new {egid=r["egid"],municipality=r["comune"],construction_year=r["anno_costruzione"],lon,lat};
        }).ToList();
        return new {items,limit};
    }
    public object Building(long egid)
    {
        if(egid<=0 || egid>=10_000_000_000L) throw new ArgumentException("EGID fuori dominio");
        using var c=db.GeoRead();
        var row=SqliteStore.Row(c,null,"""
             SELECT e.id,e.egid,e.numero_ufficiale,e.denominazione,e.anno_costruzione,
             e.categoria,e.classe,e.stato,e.piani,e.abitazioni,e.coord_e,e.coord_n,
             e.risc_generatore_1,e.risc_vettore_1,e.risc_data_1,e.acs_generatore_1,e.acs_vettore_1,
             e.data_rif,e.id_fonte,t.codice AS municipality_code,t.nome AS municipality
             FROM edificio e JOIN territorio t ON t.id=e.id_territorio WHERE e.egid=@p0
             """,egid);
        if(row is null) throw new KeyNotFoundException("EGID assente nel GeoPackage");
        var (lon,lat)=SwissCrs.ToWgs(Doub(row["coord_e"]),Doub(row["coord_n"]));
        row["lon"]=lon;row["lat"]=lat;
        var areas=SqliteStore.Rows(c,null,"""
           SELECT ts.codice AS code,s.valore_m2 AS value_m2,s.origine,s.metodo,s.data_rif
           FROM superficie s JOIN tipo_superficie ts ON ts.id=s.id_tipo_superficie
           WHERE s.id_edificio=@p0 AND s.in_uso=1 ORDER BY ts.codice
           """,row["id"]);
        return new {building=row,areas,provenance=new {publisher="UST / REA (archivio fornito)",
            status="REGISTRY_NOT_CROSSCHECKED",local_reference_date=row["data_rif"],
            note="Superfici possono essere stimate. Nessun costo FM effettivo in questo archivio."}};
    }
    /// <summary>Every visible point is tested against the same filters BEFORE grid aggregation.
    /// Counts reflect the filtered REA population, never the optional GPU display layer.</summary>
    public object Viewport(string rawBbox,double zoom,int limit=750,string municipality="",
        int? category=null,int? yearMin=null,int? yearMax=null,double? supMin=null,double? supMax=null)
    {
        if (!double.IsFinite(zoom) || zoom < 0 || zoom > 25)
            throw new ArgumentException("Zoom non valido");
        limit=Math.Clamp(limit,1,900);
        var filters=new ReaMapFilter(category,yearMin,yearMax,supMin,supMax);
        var box=GeoExtent.Parse(rawBbox);
        var (minE,maxE,minN,maxN)=box.CandidateLv95();
        bool selectedMunicipality=!string.IsNullOrWhiteSpace(municipality);
        if(selectedMunicipality&&(municipality.Length>6||!municipality.All(char.IsDigit)))
            throw new ArgumentException("Codice Comune non valido");
        var args=new List<object?>{minE,maxE,minN,maxN};
        string where="e.coord_e BETWEEN @p0 AND @p1 AND e.coord_n BETWEEN @p2 AND @p3";
        if(selectedMunicipality){where+=$" AND t.codice=@p{args.Count}";args.Add(municipality);}
        where+=filters.Where(args);
        using var c=db.GeoRead();
        var visible=new List<(long Egid,double E,double N,string Municipality,long? Category,
            double? Sup,string? Origin,long? Year)>();
        string sql="""
            SELECT e.egid,e.coord_e,e.coord_n,t.nome,e.categoria,s.sup_m2,s.sup_origine,e.anno_costruzione
            FROM edificio e JOIN territorio t ON t.id=e.id_territorio
            LEFT JOIN sintesi_edificio s ON s.id=e.id
            WHERE
            """+" "+where+" ORDER BY e.id";
        using(var cmd=SqliteStore.Cmd(c,null,sql,args.ToArray()))
        using(var reader=cmd.ExecuteReader())
        {
            while(reader.Read())
            {
                if(reader.IsDBNull(1)||reader.IsDBNull(2))continue;
                double east=reader.GetDouble(1),north=reader.GetDouble(2);
                if(!box.Contains(east,north))continue;
                visible.Add((reader.GetInt64(0),east,north,reader.GetString(3),
                    reader.IsDBNull(4)?null:reader.GetInt64(4),
                    reader.IsDBNull(5)?null:reader.GetDouble(5),
                    reader.IsDBNull(6)?null:reader.GetString(6),
                    reader.IsDBNull(7)?null:reader.GetInt64(7)));
            }
        }
        long count=visible.Count;
        bool grid=zoom<12.25d||count>limit;
        var features=new List<object>();
        if(grid)
        {
            double cell=Math.Max(50d,Math.Max(maxE-minE,maxN-minN)/24d);
            Dictionary<(long X,long Y),(long Count,double SumE,double SumN)> groups;
            for(int iteration=0;;iteration++)
            {
                groups=new();
                foreach(var p in visible)
                {
                    var key=(X:(long)Math.Floor(p.E/cell),Y:(long)Math.Floor(p.N/cell));
                    if(groups.TryGetValue(key,out var g))groups[key]=(g.Count+1,g.SumE+p.E,g.SumN+p.N);
                    else groups[key]=(1L,p.E,p.N);
                }
                if(groups.Count<=limit)break;
                if(iteration>=30)throw new InvalidOperationException("Impossibile produrre cluster completi");
                cell*=1.8d;
            }
            foreach(var g in groups.OrderByDescending(x=>x.Value.Count).ThenBy(x=>x.Key.X).ThenBy(x=>x.Key.Y))
            {
                var (lon,lat)=SwissCrs.ToWgs(g.Value.SumE/g.Value.Count,g.Value.SumN/g.Value.Count);
                features.Add(new {type="Feature",geometry=new {type="Point",coordinates=new[]{lon,lat}},
                    properties=new {kind="cluster",count=g.Value.Count}});
            }
        }
        else
        {
            foreach(var p in visible)
            {
                var (lon,lat)=SwissCrs.ToWgs(p.E,p.N);
                features.Add(new {type="Feature",geometry=new {type="Point",coordinates=new[]{lon,lat}},
                    properties=new {kind="building",egid=p.Egid,municipality=p.Municipality,
                        category_code=p.Category,area_sup_m2=p.Sup,area_origin=p.Origin,
                        construction_year=p.Year}});
            }
        }
        return new {type="FeatureCollection",features,metadata=new {total_in_bbox=count,shown=features.Count,
            represented_buildings=count,truncated=false,aggregation=grid?"GRID":"BUILDINGS",
            source_crs="EPSG:2056",map_crs="EPSG:4326",geometry_kind="REA_POINT",
            inclusion="REA_COORDINATE_POINT_INSIDE_BBOX",filters,
            excluded_null_values_when_filtered=true,
            note="Cluster e totali calcolati dopo i filtri REA. Anno = costruzione, SUP = stima quando presente. Nessun dato FM privato."}};
    }
    public static object Layers()
    {
        var x=new (string Id,string Title,string Layer,string Kind)[] {
            ("solar_roofs","UFE · Potenziale solare dei tetti","ch.bfe.solarenergie-eignung-daecher","MODELED"),
            ("solar_facades","UFE · Potenziale solare delle facciate","ch.bfe.solarenergie-eignung-fassaden","MODELED"),
            ("minergie","UFE · Edifici Minergie","ch.bfe.minergiegebaeude","REGISTRY"),
            ("thermal","UFE · Reti termiche","ch.bfe.thermische-netze","CONTEXT"),
            ("noise","UFAM · Rumore stradale diurno","ch.bafu.laerm-strassenlaerm_tag","MODELED")};
        return new {layers=x.Select(a=>new {id=a.Id,title=a.Title,layer=a.Layer,kind=a.Kind,
            attribution="© Confederazione Svizzera / geo.admin.ch",
            wms_url="https://wms.geo.admin.ch/it/?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap&LAYERS="+a.Layer+
                "&STYLES=default&CRS=EPSG:3857&BBOX={bbox-epsg-3857}&WIDTH=256&HEIGHT=256&FORMAT=image/png&TRANSPARENT=TRUE"}).ToList(),
            warning="Sovrapposizione territoriale: non associare automaticamente a EGID né a costi effettivi"};
    }
}

public sealed class FederalReaClient
{
    private readonly HttpClient client;
    private readonly string contact;
    private readonly object gate=new();
    private readonly Queue<DateTimeOffset> requests=new();
    private readonly Dictionary<long,(DateTimeOffset At,object Value)> cache=new();
    public FederalReaClient(HttpClient http,string contact) {client=http;this.contact=contact.Trim();}
    public async Task<object> FindAsync(long egid,CancellationToken cancellation=default)
    {
        if(egid<1||egid>=10_000_000_000L) throw new ArgumentException("EGID non valido");
        if(string.IsNullOrWhiteSpace(contact) || (!contact.Contains('@')&&!contact.StartsWith("https://",StringComparison.Ordinal)))
            throw new InvalidOperationException("Per interrogare il registro federale impostare la variabile SWISSFM_CONTACT (un indirizzo e-mail o un indirizzo https://) e riavviare il programma.");
        lock(gate)
        {
            var now=DateTimeOffset.UtcNow;
            foreach(var key in cache.Where(x=>now-x.Value.At>TimeSpan.FromHours(1)).Select(x=>x.Key).ToArray()) cache.Remove(key);
            if(cache.TryGetValue(egid,out var cached)) return cached.Value;
            while(requests.Count>0 && now-requests.Peek()>TimeSpan.FromMinutes(1))requests.Dequeue();
            if(requests.Count>=15) throw new RegistryException(429,"Troppe ricerche nel registro federale in un minuto: attendere qualche secondo e riprovare.");
            requests.Enqueue(now);
        }
        var url="https://api3.geo.admin.ch/rest/services/ech/MapServer/find?layer=ch.bfs.gebaeude_wohnungs_register"+
            "&searchText="+egid.ToString(CultureInfo.InvariantCulture)+"&searchField=egid&contains=false&returnGeometry=false&sr=2056";
        using var req=new HttpRequestMessage(HttpMethod.Get,url);
        req.Headers.UserAgent.ParseAdd("SwissFMGeo-NET/preview ("+contact+")");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        cancel.CancelAfter(TimeSpan.FromSeconds(8));
        // v0.4.28: the same translation as OnlineRegistry.Get: timeout 503, unreachable 503, unusable answer 502, never a raw framework exception.
        List<JsonElement> selected;
        try
        {
            using var resp=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
            if(!resp.IsSuccessStatusCode) throw new RegistryException(502,"Il registro federale ha risposto con un errore (HTTP "+(int)resp.StatusCode+"): nessun dato è stato letto.");
            if(resp.Content.Headers.ContentLength>512000) throw new RegistryException(502,"La risposta del registro federale è troppo grande: nessun dato è stato usato.");
            await using var stream=await resp.Content.ReadAsStreamAsync(cancel.Token);
            using var buffer=new MemoryStream();
            var block=new byte[4096];
            int size;
            while((size=await stream.ReadAsync(block,cancel.Token))>0)
            {
                if(buffer.Length+size>512000)throw new RegistryException(502,"La risposta del registro federale è troppo grande: nessun dato è stato usato.");
                await buffer.WriteAsync(block.AsMemory(0,size),cancel.Token);
            }
            using var json=JsonDocument.Parse(buffer.ToArray());
            if(!json.RootElement.TryGetProperty("results",out var data) || data.ValueKind!=JsonValueKind.Array)
                throw new RegistryException(502,"La risposta del registro federale non ha la forma attesa: nessun dato è stato usato.");
            selected=new List<JsonElement>();
            foreach(var item in data.EnumerateArray())
            {
                if(item.TryGetProperty("attributes",out var a) && a.TryGetProperty("egid",out var value)
                   && value.ToString()==egid.ToString(CultureInfo.InvariantCulture)) selected.Add(item.Clone());
            }
        }
        catch(OperationCanceledException) when(!cancellation.IsCancellationRequested)
        { throw new RegistryException(503,"Il registro federale non ha risposto entro 8 secondi: controllare la connessione a internet e riprovare."); }
        catch(HttpRequestException)
        { throw new RegistryException(503,"Registro federale non raggiungibile: controllare la connessione a internet."); }
        catch(JsonException)
        { throw new RegistryException(502,"La risposta del registro federale non è leggibile: nessun dato è stato usato."); }
        object answer=new {egid,source="UST/REA via GeoAdmin",url,queried_at=DateTimeOffset.UtcNow,
            match_count=selected.Count,results=selected.Take(4).ToArray(),match_method="EGID_EXACT",
            note="Solo lookup puntuale pubblico, non import di costi"};
        lock(gate)
        {
            cache[egid]=(DateTimeOffset.UtcNow,answer);
            while(cache.Count>256) cache.Remove(cache.OrderBy(x=>x.Value.At).First().Key);
        }
        return answer;
    }
}
