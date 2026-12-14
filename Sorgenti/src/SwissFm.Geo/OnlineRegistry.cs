using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SwissFm.Geo;

/// <summary>One building as the federal register (GWR/REA) describes it at the moment of the lookup. Nothing is estimated.</summary>
public sealed record RegistryBuilding(long Egid,string? Street,string? HouseNumber,int? Postcode,string? Locality,string? Municipality,
    int? MunicipalityCode,string? Canton,string? Designation,int? Category,int? ConstructionYear,double? FootprintM2,
    double? East,double? North,string? ReferenceDate)
{
    /// <summary>Where East/North come from: "BUILDING" (GKODE/GKODN), "ENTRANCE" (DKODE/DKODN, used only when the building point is missing or unusable), or null.</summary>
    public string? CoordinateSource{get;init;}
    /// <summary>v0.4.5: GSTAT, GKLAS, GASTW, GANZWHG as given; null when the register is silent (a negative or zero count of floors is treated as silent).</summary>
    public int? Status{get;init;}
    public int? BuildingClass{get;init;}
    public int? Floors{get;init;}
    public int? Dwellings{get;init;}
}

/// <summary>
/// v0.4.4.2: the federal register could not give an answer. Never reported as "building not found" and never replaced by a guess.
/// Status: 503 not reachable or too slow, 502 answer not usable, 429 local request limit.
/// </summary>
public sealed class RegistryException:Exception
{
    public int Status{get;}
    public RegistryException(int status,string message):base(message){Status=status;}
}

/// <summary>
/// v0.4.3: targeted lookups in the federal building register through the public geo.admin.ch API, used when no local
/// GeoPackage is installed. Only what the user searches for is requested: no bulk download, no map of every building.
/// Local limit 15 requests/minute (the service's fair use is about 20/minute), one-hour cache, 8 s timeout, 512 kB cap.
/// </summary>
public sealed partial class OnlineRegistry
{
    private const string Api="https://api3.geo.admin.ch/rest/services/ech/";
    private const string Layer="ch.bfs.gebaeude_wohnungs_register";
    private readonly HttpClient client;
    private readonly string contact;
    private readonly object gate=new();
    private readonly Queue<DateTimeOffset> requests=new();
    private readonly Dictionary<string,(DateTimeOffset At,JsonDocument Value)> cache=new();
    public OnlineRegistry(HttpClient http,string contact){client=http;this.contact=contact.Trim();}

    private async Task<JsonDocument> Get(string url,CancellationToken cancellation)
    {
        lock(gate)
        {
            var now=DateTimeOffset.UtcNow;
            foreach(var key in cache.Where(x=>now-x.Value.At>TimeSpan.FromHours(1)).Select(x=>x.Key).ToArray())cache.Remove(key);
            if(cache.TryGetValue(url,out var hit))return hit.Value;
            while(requests.Count>0&&now-requests.Peek()>TimeSpan.FromMinutes(1))requests.Dequeue();
            if(requests.Count>=15)throw new RegistryException(429,"Troppe ricerche nel registro federale in un minuto: attendere qualche secondo e riprovare");
            requests.Enqueue(now);
        }
        using var req=new HttpRequestMessage(HttpMethod.Get,url);
        req.Headers.UserAgent.ParseAdd(contact.Length>0&&!contact.Any(char.IsControl)?"SwissFMGeo-NET/0.4 ("+contact+")":"SwissFMGeo-NET/0.4");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        cancel.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var resp=await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
            if(!resp.IsSuccessStatusCode)throw new RegistryException(502,"Il registro federale ha risposto con un errore ("+(int)resp.StatusCode+"): riprovare più tardi");
            await using var stream=await resp.Content.ReadAsStreamAsync(cancel.Token);
            using var buffer=new MemoryStream();
            var block=new byte[8192];int size;
            while((size=await stream.ReadAsync(block,cancel.Token))>0)
            {
                if(buffer.Length+size>512_000)throw new RegistryException(502,"Risposta del registro federale troppo grande: non è stata usata");
                buffer.Write(block,0,size);
            }
            buffer.Position=0;
            var doc=await JsonDocument.ParseAsync(buffer,cancellationToken:cancel.Token);
            // A valid JSON that is not the documented shape (an error object, a maintenance notice) is NOT "no results".
            if(doc.RootElement.ValueKind!=JsonValueKind.Object||!doc.RootElement.TryGetProperty("results",out var shape)||shape.ValueKind!=JsonValueKind.Array)
                throw new RegistryException(502,"Risposta del registro federale non riconosciuta: nessun dato è stato usato");
            lock(gate)
            {
                cache[url]=(DateTimeOffset.UtcNow,doc);
                // v0.4.25: at most 256 entries (as FederalReaClient); the oldest leave first
                while(cache.Count>256)cache.Remove(cache.OrderBy(x=>x.Value.At).First().Key);
            }
            return doc;
        }
        catch(OperationCanceledException) when(!cancellation.IsCancellationRequested)
        {throw new RegistryException(503,"Il registro federale non ha risposto entro 8 secondi: controllare la connessione a internet e riprovare");}
        catch(HttpRequestException)
        {throw new RegistryException(503,"Registro federale non raggiungibile: controllare la connessione a internet");}
        catch(JsonException)
        {throw new RegistryException(502,"Risposta del registro federale non leggibile: nessun dato è stato usato");}
    }

    private static string? Text(JsonElement a,string name)
        =>a.TryGetProperty(name,out var v)?v.ValueKind switch
        {
            JsonValueKind.String=>string.IsNullOrWhiteSpace(v.GetString())||v.GetString()=="-"?null:v.GetString()!.Trim(),
            JsonValueKind.Number=>v.GetRawText(),
            JsonValueKind.Array=>v.GetArrayLength()>0&&v[0].ValueKind==JsonValueKind.String?v[0].GetString():null,
            _=>null
        }:null;
    private static double? Number(JsonElement a,string name)
    {
        if(!a.TryGetProperty(name,out var v))return null;
        if(v.ValueKind==JsonValueKind.Number&&v.TryGetDouble(out double d))return d;
        return v.ValueKind==JsonValueKind.String&&double.TryParse(v.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out d)?d:null;
    }
    private static int? Whole(JsonElement a,string name){var d=Number(a,name);return d is null||d!=Math.Floor(d.Value)||Math.Abs(d.Value)>2_000_000_000?null:(int)d.Value;}
    private static object? Code(JsonElement a,string name){var c=Whole(a,name);return c is null?null:new{code=c.Value,label=(string?)null};}
    /// <summary>The register writes dates as dd.MM.yyyy; the rest of the program uses yyyy-MM-dd.</summary>
    private static string? IsoDate(string? value)
        =>DateOnly.TryParseExact(value,"dd.MM.yyyy",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):null;
    private static bool InSwitzerland(double? e,double? n)=>e is >=2_400_000 and <=2_900_000&&n is >=1_000_000 and <=1_400_000;

    private async Task<List<JsonElement>> Features(long egid,CancellationToken cancellation)
    {
        if(egid<1||egid>=10_000_000_000L)throw new ArgumentException("EGID non valido");
        var doc=await Get(Api+"MapServer/find?layer="+Layer+"&searchText="+egid.ToString(CultureInfo.InvariantCulture)+
            "&searchField=egid&contains=false&returnGeometry=false&sr=2056&lang=it",cancellation);
        var list=new List<JsonElement>();
        if(doc.RootElement.TryGetProperty("results",out var results)&&results.ValueKind==JsonValueKind.Array)
            foreach(var f in results.EnumerateArray())
                if(f.TryGetProperty("attributes",out var a)&&Text(a,"egid")==egid.ToString(CultureInfo.InvariantCulture))list.Add(a);
        return list;
    }
    private static RegistryBuilding ToBuilding(long egid,JsonElement a)
    {
        // Coordinates are taken as the register gives them or not at all: a pair outside Switzerland (zero, swapped, another
        // reference system) is discarded, never corrected. The entrance point is used only when the building point is unusable, and says so.
        double? e=Number(a,"gkode"),n=Number(a,"gkodn");string? source="BUILDING";
        if(!InSwitzerland(e,n)){e=Number(a,"dkode");n=Number(a,"dkodn");source="ENTRANCE";}
        if(!InSwitzerland(e,n)){e=null;n=null;source=null;}
        int? year=Whole(a,"gbauj");if(year is not null&&(year<1000||year>DateTime.Today.Year+5))year=null;
        double? area=Number(a,"garea");if(area is <=0 or >10_000_000)area=null;
        return new RegistryBuilding(egid,Text(a,"strname"),Text(a,"deinr"),Whole(a,"dplz4"),Text(a,"dplzname"),Text(a,"ggdename"),
            Whole(a,"ggdenr"),Text(a,"gdekt"),Text(a,"gbez"),Whole(a,"gkat"),year,area,e,n,IsoDate(Text(a,"gexpdat"))){CoordinateSource=source,Status=Whole(a,"gstat"),BuildingClass=Whole(a,"gklas"),
            Floors=Whole(a,"gastw") is int fl&&fl>0?fl:null,Dwellings=Whole(a,"ganzwhg") is int dw&&dw>=0?dw:null};
    }
    /// <summary>The building with this EGID as the federal register returns it now, or null when the register does not know it.</summary>
    public async Task<RegistryBuilding?> BuildingAsync(long egid,CancellationToken cancellation=default)
    {
        var rows=await Features(egid,cancellation);
        if(rows.Count==0)return null;
        // Several rows = several entrances of the same building: prefer the official address.
        var best=rows.FirstOrDefault(r=>Whole(r,"doffadr")==1&&Text(r,"strname") is not null);
        return ToBuilding(egid,best.ValueKind==JsonValueKind.Undefined?rows[0]:best);
    }

    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"^egid\s*[:#]?\s*(\d{1,10})$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)] private static partial Regex EgidPrefix();
    [GeneratedRegex(@"\s(\d{1,4})\s[^0-9]+\sch\s([a-z]{2})$",RegexOptions.CultureInvariant)] private static partial Regex DetailTail();
    private static object Item(RegistryBuilding b,int? edid)
    {
        var wgs=b.East is not null&&b.North is not null?SwissCrs.ToWgs(b.East.Value,b.North.Value):((double Lon,double Lat)?)null;
        return new{type="address",egid=b.Egid,edid,street=b.Street,house_number=b.HouseNumber,postcode=b.Postcode,locality=b.Locality,
            municipality=b.Municipality??"",municipality_code=b.MunicipalityCode?.ToString(CultureInfo.InvariantCulture),category=b.Category,
            construction_year=b.ConstructionYear,lon=wgs?.Lon,lat=wgs?.Lat,east_lv95=b.East,north_lv95=b.North,coordinate_source=b.CoordinateSource};
    }
    /// <summary>Address or EGID search, in the same shape the local-archive search returns, so the interface does not change.</summary>
    public async Task<object> SearchAsync(string? query,CancellationToken cancellation=default)
    {
        // v0.4.14: a search with control characters is refused here; it used to be sent on and came back as "riprovare più tardi"
        if(query is not null&&query.Any(char.IsControl))throw new ArgumentException("La ricerca contiene caratteri non validi: scrivere solo via, numero, località o EGID.");
        string q=(query??"").Trim();
        if(q.Length>120)q=q[..120];
        var items=new List<object>();
        // An EGID is recognised as a number of at least five digits (a four-digit number is a postcode), or with the word in front: "EGID 2001".
        var named=EgidPrefix().Match(q);
        string digits=named.Success?named.Groups[1].Value:q;
        if(digits.Length>=1&&digits.Length<=10&&digits.All(char.IsAsciiDigit)&&(named.Success||digits.Length>=5)&&long.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out long egid)&&egid>=1)
        {
            var b=await BuildingAsync(egid,cancellation);
            if(b is not null)items.Add(Item(b,null));
        }
        else if(q.Length>=2)
        {
            var doc=await Get(Api+"SearchServer?type=locations&origins=address&sr=2056&limit=20&lang=it&searchText="+Uri.EscapeDataString(q),cancellation);
            var listed=new HashSet<string>(StringComparer.Ordinal);
            if(doc.RootElement.TryGetProperty("results",out var results)&&results.ValueKind==JsonValueKind.Array)
                foreach(var r in results.EnumerateArray())
                {
                    if(r.ValueKind!=JsonValueKind.Object||!r.TryGetProperty("attrs",out var a)||a.ValueKind!=JsonValueKind.Object)continue;
                    string feature=Text(a,"featureId")??"";
                    var id=feature.Split('_');
                    if(id.Length==0||!long.TryParse(id[0],NumberStyles.None,CultureInfo.InvariantCulture,out long found)||found<1||found>=10_000_000_000L)continue;
                    if(!listed.Add(feature))continue;   // the same entrance listed twice is one result
                    // label: "Via Municipio 13 <b>6850 Mendrisio</b>"
                    string label=Text(a,"label")??"";int cut=label.IndexOf("<b>",StringComparison.Ordinal);
                    string first=Tags().Replace(cut>=0?label[..cut]:label,"").Trim(),second=cut>=0?Tags().Replace(label[cut..],"").Trim():"";
                    // The service writes "#" where an address has no house number.
                    if(first.EndsWith(" #",StringComparison.Ordinal))first=first[..^2].Trim();else if(first=="#")first="";
                    string? number=Text(a,"num") is {Length:>0} num&&num!="0"&&first.EndsWith(" "+num,StringComparison.Ordinal)?num:null;
                    int? plz=null;string? locality=second.Length>0?second:null;
                    var parts=second.Split(' ',2);
                    if(parts.Length==2&&int.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out int p)){plz=p;locality=parts[1];}
                    // In this service "y" is the easting and "x" the northing.
                    double? east=Number(a,"y"),north=Number(a,"x");if(!InSwitzerland(east,north)){east=null;north=null;}
                    // "detail" ends with "<BFS number> <municipality> ch <canton>": the number is taken as it is; the municipality NAME is not
                    // (it comes in lower case only), so the result carries the postal locality and no municipality name. "Rancate" is not "Mendrisio".
                    int? bfs=null;var tail=DetailTail().Match(Text(a,"detail")??"");
                    if(tail.Success&&int.TryParse(tail.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out int code))bfs=code;
                    var b=new RegistryBuilding(found,(number is null?first:first[..^(number.Length+1)].Trim()) is {Length:>0} street?street:null,number,plz,locality,null,bfs,
                        tail.Success?tail.Groups[2].Value.ToUpperInvariant():null,null,null,null,null,east,north,null){CoordinateSource=east is null?null:"ENTRANCE"};
                    items.Add(Item(b,id.Length>1&&int.TryParse(id[1],out int ed)?ed:null));
                }
        }
        return new{query=q,effective_query=q,did_you_mean=(string?)null,items,municipalities=Array.Empty<object>(),
            total_addresses=items.Count,total_buildings=items.Count,page=1,page_size=20,has_more=false,source="geo.admin.ch"};
    }

    /// <summary>The public building sheet, built only from what the register returns for this EGID.</summary>
    public async Task<object> DossierAsync(long egid,CancellationToken cancellation=default)
    {
        var rows=await Features(egid,cancellation);
        if(rows.Count==0)throw new KeyNotFoundException("Edificio non trovato nel registro federale");
        var a=rows.FirstOrDefault(r=>Whole(r,"doffadr")==1&&Text(r,"strname") is not null);
        if(a.ValueKind==JsonValueKind.Undefined)a=rows[0];
        var b=ToBuilding(egid,a);
        var wgs=b.East is not null&&b.North is not null?SwissCrs.ToWgs(b.East.Value,b.North.Value):((double Lon,double Lat)?)null;
        object Thermal(string generator,string carrier,string origin,string date)
            =>new{generator=Code(a,generator),energy_carrier=Code(a,carrier),origin=Code(a,origin),reference_date=IsoDate(Text(a,date))};
        var areas=new List<object>();
        void Area(string code,string name,string field,string definition)
        {
            double? v=Number(a,field);
            areas.Add(new{code,name,definition,normative_reference=(string?)null,value_m2=v is >=0?v:null,origin=(string?)null,method=(string?)null,
                reference_date=b.ReferenceDate,source_code="GWR",source_name="Registro federale degli edifici e delle abitazioni",
                evidence_class=v is >=0?"REGISTERED":"UNAVAILABLE",certified_sia416=false});
        }
        Area("GAREA","Superficie dell'edificio","garea","Superficie al suolo registrata nel REA (GAREA)");
        Area("GEBF","Superficie di riferimento energetico","gebf","Superficie di riferimento energetico registrata nel REA (GEBF)");
        var seen=new HashSet<string>();var addresses=new List<object>();
        foreach(var r in rows)
        {
            string key=(Text(r,"edid")??"")+"|"+(Text(r,"strname")??"")+"|"+(Text(r,"deinr")??"");
            if(!seen.Add(key))continue;
            double? ee=Number(r,"dkode"),nn=Number(r,"dkodn");if(!InSwitzerland(ee,nn)){ee=null;nn=null;}
            addresses.Add(new{edid=Whole(r,"edid"),egaid=Whole(r,"egaid"),esid=Whole(r,"esid"),street=Text(r,"strname"),house_number=Text(r,"deinr"),
                postcode=Whole(r,"dplz4"),locality=Text(r,"dplzname"),official=Whole(r,"doffadr")==1,east_lv95=ee,north_lv95=nn,reference_date=IsoDate(Text(r,"dexpdat"))});
        }
        const string none="Non richiesto al registro federale in questa modalità.";
        return new
        {
            schema_version=1,
            building=new{egid,municipality=b.Municipality,municipality_code=b.MunicipalityCode?.ToString(CultureInfo.InvariantCulture),
                official_number=Text(a,"gebnr"),designation=b.Designation,status=Code(a,"gstat"),category=Code(a,"gkat"),building_class=Code(a,"gklas"),
                construction_year=b.ConstructionYear,construction_period=Code(a,"gbaup"),demolition_year=Whole(a,"gabbj"),floors=Whole(a,"gastw"),
                dwellings_declared=Whole(a,"ganzwhg") is int declared&&declared>=0?declared:(int?)null,volume_m3=Number(a,"gvol") is double vol&&vol>0?vol:(double?)null,volume_norm=Code(a,"gvolnorm"),
                coord_e=b.East,coord_n=b.North,longitude=wgs?.Lon,latitude=wgs?.Lat,coord_origin=Code(a,"gksce"),reference_date=b.ReferenceDate},
            addresses,areas,
            energy=new{heating_primary=Thermal("gwaerzh1","genh1","gwaersceh1","gwaerdath1"),heating_secondary=Thermal("gwaerzh2","genh2","gwaersceh2","gwaerdath2"),
                hot_water=Thermal("gwaerzw1","genw1","gwaerscew1","gwaerdatw1"),measured_consumption_available=false,
                notice="Dati del registro: generatore e vettore dichiarati, nessun consumo misurato."},
            // detail_available=false: the zeros below are "not requested", not "none". The interface shows only the declared number.
            dwellings=new{detail_available=false,all_registry_rows=0,existing_count=0,existing_with_area=0,existing_area_sum_m2=(double?)null,existing_with_rooms=0,
                rooms_distribution=Array.Empty<object>(),note="Il dettaglio delle singole abitazioni non viene richiesto al registro: è riportato solo il numero dichiarato per l'edificio, quando il registro lo indica."},
            geography=new{source_crs="EPSG:2056",display_crs="EPSG:4326",coordinate_source=b.CoordinateSource,
                point_type=b.CoordinateSource switch{"BUILDING"=>"Punto dell'edificio (REA)","ENTRANCE"=>"Punto dell'ingresso (REA): il registro non indica un punto utilizzabile per l'edificio",_=>"Il registro non indica coordinate utilizzabili: l'edificio non è posizionato"},
                footprint_count=0,has_outline_in_archive=false,
                has_cadastral_geometry=false,map_swiss_coordinate_precision="Conversione con le formule rigorose di swisstopo; il punto resta quello del registro, non una misura catastale",
                geo_admin_url=b.East is not null&&b.North is not null?string.Create(CultureInfo.InvariantCulture,$"https://map.geo.admin.ch/?E={b.East:0}&N={b.North:0}&zoom=10&layers={Layer}"):null,
                note="Il programma mostra solo il punto dell'edificio; l'impronta non viene scaricata."},
            provenance=new{source_code="GWR",source_name="Registro federale degli edifici e delle abitazioni (REA)",source_institution="Ufficio federale di statistica",
                source_url="https://www.housing-stat.ch/",snapshot_reference_date=b.ReferenceDate,live_federal_lookup=true,
                estimated_costs_included=false,private_fm_data_included=false,note="Letto in questo momento da geo.admin.ch. "+none},
            quality=new{issues=Array.Empty<object>(),certified_sia416_areas=false,source_measurement_verified=false,
                comment="Dati registrati, non verificati sul posto."}
        };
    }
}
