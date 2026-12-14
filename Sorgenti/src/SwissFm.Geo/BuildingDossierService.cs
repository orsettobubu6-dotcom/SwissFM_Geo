using System.Globalization;
using SwissFm.Infrastructure;

namespace SwissFm.Geo;

/// <summary>
/// Read-only professional dossier of the supplied REA/GWR snapshot. No private FM data,
/// inferred cadastral outlines, insurance values or estimated FM costs may be added here.
/// In particular, a value tagged "registro" is not a surveyed/certified SIA 416 area.
/// </summary>
public sealed class BuildingDossierService
{
    private readonly SqliteStore db;
    public BuildingDossierService(SqliteStore store) => db = store;

    private static string? S(Dictionary<string,object?> row, string key)
        => row.TryGetValue(key,out var value) && value is not null
            ? Convert.ToString(value,CultureInfo.InvariantCulture) : null;
    private static long? L(Dictionary<string,object?> row, string key)
        => row.TryGetValue(key,out var value) && value is not null
            ? Convert.ToInt64(value,CultureInfo.InvariantCulture) : null;
    private static double? D(Dictionary<string,object?> row, string key)
        => row.TryGetValue(key,out var value) && value is not null
            ? Convert.ToDouble(value,CultureInfo.InvariantCulture) : null;

    public object Get(long egid)
    {
        if(egid<1 || egid>=10_000_000_000L)
            throw new ArgumentException("EGID fuori dominio");
        using var c=db.GeoRead();
        // Keep one consistent read snapshot even if a future version imports in parallel.
        using var tx=c.BeginTransaction(deferred:true);
        var b=SqliteStore.Row(c,tx,"""
            SELECT e.id,e.egid,e.numero_ufficiale,e.denominazione,e.stato,e.categoria,e.classe,
                   e.anno_costruzione,e.periodo_costruzione,e.anno_demolizione,
                   e.piani,e.abitazioni,e.volume_m3,e.volume_norma,e.volume_origine,
                   e.risc_generatore_1,e.risc_vettore_1,e.risc_origine_1,e.risc_data_1,
                   e.risc_generatore_2,e.risc_vettore_2,
                   e.acs_generatore_1,e.acs_vettore_1,e.acs_origine_1,e.acs_data_1,
                   e.coord_e,e.coord_n,e.coord_origine,e.data_rif,e.id_fonte,
                   t.codice AS municipality_code,t.nome AS municipality
            FROM edificio e JOIN territorio t ON t.id=e.id_territorio WHERE e.egid=@p0
            """,egid) ?? throw new KeyNotFoundException("Edificio non trovato nel GeoPackage");
        long id=L(b,"id")!.Value;
        // Official Swiss code lists from the same GeoPackage, not a handwritten translation.
        var knownCodes=SqliteStore.Rows(c,tx,
            "SELECT lista,codice,etichetta_it FROM codice WHERE etichetta_it IS NOT NULL");
        var labels=new Dictionary<(string,long),string>();
        foreach(var row in knownCodes)
            if(S(row,"lista") is string list && L(row,"codice") is long code && S(row,"etichetta_it") is string label)
                labels[(list,code)]=label;
        object? Code(string list,object? value)
        {
            if(value is null)return null;
            long code=Convert.ToInt64(value,CultureInfo.InvariantCulture);
            return new {code,label=labels.GetValueOrDefault((list,code))};
        }
        object? Coded(string list,string key)=>Code(list,b[key]);

        double? e=D(b,"coord_e"), n=D(b,"coord_n");
        (double Lon,double Lat)? wgs=e is not null && n is not null
            ? SwissCrs.ToWgs(e.Value,n.Value) : null;
        var registry=new {
            egid=L(b,"egid")!.Value,
            municipality=S(b,"municipality"),municipality_code=S(b,"municipality_code"),
            official_number=S(b,"numero_ufficiale"),designation=S(b,"denominazione"),
            status=Coded("GSTAT","stato"),category=Coded("GKAT","categoria"),
            building_class=Coded("GKLAS","classe"),
            construction_year=L(b,"anno_costruzione"),
            construction_period=Coded("GBAUP","periodo_costruzione"),
            demolition_year=L(b,"anno_demolizione"),
            floors=L(b,"piani"),dwellings_declared=L(b,"abitazioni"),
            volume_m3=D(b,"volume_m3"),volume_norm=Coded("GVOLNORM","volume_norma"),
            coord_e=e,coord_n=n,longitude=wgs?.Lon,latitude=wgs?.Lat,
            coord_origin=Coded("GKSCE","coord_origine"),
            reference_date=S(b,"data_rif")
        };

        var entrances=SqliteStore.Rows(c,tx,"""
            SELECT edid,egaid,esid,via,numero,npa,localita,ufficiale,
                   coord_e,coord_n,data_rif
            FROM ingresso WHERE id_edificio=@p0
            ORDER BY ufficiale DESC,via,numero,id
            """,id).Select(r=>new {
                edid=L(r,"edid"),egaid=L(r,"egaid"),esid=L(r,"esid"),
                street=S(r,"via"),house_number=S(r,"numero"),postcode=L(r,"npa"),
                locality=S(r,"localita"),official=L(r,"ufficiale")==1,
                east_lv95=D(r,"coord_e"),north_lv95=D(r,"coord_n"),
                reference_date=S(r,"data_rif")
            }).ToArray();

        var areas=SqliteStore.Rows(c,tx,"""
            SELECT ts.codice AS code,ts.nome AS name,ts.definizione AS definition,
                   ts.norma AS normative_reference,s.valore_m2 AS value_m2,
                   s.origine AS origin,s.metodo AS method,s.data_rif AS reference_date,
                   f.codice AS source_code,f.nome AS source_name
            FROM tipo_superficie ts
            LEFT JOIN superficie s ON s.id_tipo_superficie=ts.id
                                   AND s.id_edificio=@p0 AND s.in_uso=1
            LEFT JOIN fonte f ON f.id=s.id_fonte
            ORDER BY CASE ts.codice WHEN 'SUP' THEN 1 WHEN 'SP' THEN 2
                     WHEN 'SRE' THEN 3 WHEN 'SAB' THEN 4 ELSE 5 END, s.id
            """,id).Select(r=>new {
                code=S(r,"code"),name=S(r,"name"),definition=S(r,"definition"),
                normative_reference=S(r,"normative_reference"),value_m2=D(r,"value_m2"),
                origin=S(r,"origin"),method=S(r,"method"),
                reference_date=S(r,"reference_date"),source_code=S(r,"source_code"),
                source_name=S(r,"source_name"),
                evidence_class=S(r,"origin")=="stimato" ? "ESTIMATED" :
                    S(r,"origin")=="registro" ? "REGISTERED" : "UNAVAILABLE",
                certified_sia416=false
            }).ToArray();

        var dwelling=SqliteStore.Row(c,tx,"""
            SELECT COUNT(*) AS all_rows,
                   COALESCE(SUM(CASE WHEN stato=3004 THEN 1 ELSE 0 END),0) AS existing_count,
                   COALESCE(SUM(CASE WHEN stato=3004 AND superficie_m2 IS NOT NULL THEN 1 ELSE 0 END),0) AS existing_with_area,
                   SUM(CASE WHEN stato=3004 THEN superficie_m2 END) AS existing_area_sum_m2,
                   COALESCE(SUM(CASE WHEN stato=3004 AND locali IS NOT NULL THEN 1 ELSE 0 END),0) AS existing_with_rooms
            FROM abitazione WHERE id_edificio=@p0
            """,id)!;
        var rooms=SqliteStore.Rows(c,tx,"""
            SELECT locali AS rooms,COUNT(*) AS dwellings
            FROM abitazione WHERE id_edificio=@p0 AND stato=3004
            GROUP BY locali ORDER BY locali
            """,id).Select(r=>new {rooms=L(r,"rooms"),count=L(r,"dwellings")!.Value}).ToArray();
        var dwellings=new {
            all_registry_rows=L(dwelling,"all_rows")!.Value,
            existing_count=L(dwelling,"existing_count")!.Value,
            existing_with_area=L(dwelling,"existing_with_area")!.Value,
            existing_area_sum_m2=D(dwelling,"existing_area_sum_m2"),
            existing_with_rooms=L(dwelling,"existing_with_rooms")!.Value,
            rooms_distribution=rooms,
            note="Aggregati REA delle abitazioni esistenti (WSTAT 3004); nessun dettaglio personale o occupante."
        };

        object Heat(string gen,string carrier,string origin,string date,string generationCode,string carrierCode,string originCode)
            => new {generator=Coded(generationCode,gen),energy_carrier=Coded(carrierCode,carrier),
                origin=Coded(originCode,origin),reference_date=S(b,date)};
        var energy=new {
            heating_primary=Heat("risc_generatore_1","risc_vettore_1","risc_origine_1","risc_data_1", "GWAERZH1","GENH1","GWAERSCEH1"),
            heating_secondary= new {generator=Coded("GWAERZH2","risc_generatore_2"),
                                   energy_carrier=Coded("GENH2","risc_vettore_2")},
            hot_water=Heat("acs_generatore_1","acs_vettore_1","acs_origine_1","acs_data_1", "GWAERZW1","GENW1","GWAERSCEW1"),
            measured_consumption_available=false,
            notice="REA indica caratteristiche impiantistiche dichiarate, non consumi energetici misurati o attestati."
        };

        long footprintCount=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM impronta WHERE id_edificio=@p0",id);
        var source=SqliteStore.Row(c,tx,"SELECT codice,nome,ente,url FROM fonte WHERE id=@p0",b["id_fonte"]);
        var issues=new List<object>();
        void Flag(string code,string severity,string title,string detail)
            => issues.Add(new {code,severity,title,detail});
        if(registry.construction_year is null)
            Flag("CONSTRUCTION_YEAR_MISSING","NOTICE","Anno di costruzione non disponibile",
                "Il periodo di costruzione, se noto, non equivale all'anno puntuale.");
        if(entrances.Length==0)
            Flag("ADDRESS_MISSING","WARNING","Nessun ingresso collegato",
                "Indirizzo non disponibile nel GeoPackage consegnato.");
        if(areas.Any(a=>a.evidence_class=="ESTIMATED"))
            Flag("ESTIMATED_AREAS","NOTICE","Superfici derivate da stima",
                "Le superfici stimate non costituiscono una misurazione certificata secondo SIA 416.");
        if(areas.All(a=>a.code!="SRE" || a.value_m2 is null))
            Flag("SRE_MISSING","NOTICE","Superficie di riferimento energetico assente",
                "Non sostituire SRE/EBF con SUP o SP senza una metodologia esplicita.");
        if(footprintCount==0)
            Flag("FOOTPRINT_MISSING","NOTICE","Sagoma catastale non disponibile",
                "La mappa localizza il punto REA, non il perimetro giuridicamente rilevante dell'edificio.");
        if(b["risc_generatore_1"] is null)
            Flag("HEATING_UNKNOWN","NOTICE","Generatore di riscaldamento non indicato",
                "Non dedurre combustibile o prestazioni in assenza di dati registrati.");
        foreach(var dup in areas.GroupBy(x=>x.code).Where(g=>g.Count(x=>x.value_m2 is not null)>1))
            Flag("DUPLICATE_ACTIVE_AREA","WARNING","Superficie ripetuta: "+dup.Key,
                "Più superfici attive dello stesso tipo: verificare la provenienza prima di aggregarle.");
        // The publicly supplied GPKG does not establish parcel ownership or private FM membership.
        string? geoAdmin=e is not null && n is not null
            ? "https://map.geo.admin.ch/#/map?lang=it&topic=ech&center="+
              Math.Round(e.Value,3).ToString("0.###",CultureInfo.InvariantCulture)+","+
              Math.Round(n.Value,3).ToString("0.###",CultureInfo.InvariantCulture)+
              "&z=10&crosshair=marker,"+
              Math.Round(e.Value,3).ToString("0.###",CultureInfo.InvariantCulture)+","+
              Math.Round(n.Value,3).ToString("0.###",CultureInfo.InvariantCulture)
            : null;
        var result=new {
            schema_version=1,building=registry,addresses=entrances,areas,
            energy,dwellings,
            geography=new {source_crs="EPSG:2056",display_crs="EPSG:4326",point_type="REA_BUILDING_POINT",
                footprint_count=footprintCount,has_outline_in_archive=footprintCount>0,has_cadastral_geometry=false,
                map_swiss_coordinate_precision="approximate_for_display_only",
                geo_admin_url=geoAdmin,
                note="La geometria rappresentata è il punto REA; una eventuale impronta archivio non certifica il perimetro catastale."},
            provenance=new {source_code=source is null?null:S(source,"codice"),
                source_name=source is null?null:S(source,"nome"),
                source_institution=source is null?null:S(source,"ente"),
                source_url=source is null?null:S(source,"url"),
                snapshot_reference_date=S(b,"data_rif"),live_federal_lookup=false,
                estimated_costs_included=false,private_fm_data_included=false,
                note="Scheda generata dallo snapshot GeoPackage fornito. Non sostituisce una verifica REA in tempo reale."},
            quality=new {issues,certified_sia416_areas=false,
                source_measurement_verified=false,
                comment="Segnalazioni di completezza e classificazione, non valutazione strutturale o certificazione tecnica."}
        };
        tx.Commit();
        return result;
    }
}
