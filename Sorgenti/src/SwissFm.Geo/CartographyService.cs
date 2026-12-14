using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;

namespace SwissFm.Geo;

/// <summary>
/// Cartographic utilities for public REA points. Do not use the Swiss polynomial
/// as a cadastral/engineering transformation. Source coordinates stay LV95.
/// The selection includes REA coordinate POINTS, not cadastral building polygons.
/// </summary>
public sealed class CartographyService
{
    private readonly SqliteStore db;
    public CartographyService(SqliteStore store) => db = store;

    public sealed record CoordinateResult(string input_crs, string interpreted_order,
        double east_lv95, double north_lv95, double longitude_wgs84, double latitude_wgs84,
        string transform_method, string quality_notice);

    private const string QualityNotice = "Proiezione svizzera con le formule rigorose di swisstopo (scarto verificato: meno di 5 cm rispetto a REFRAME, quota non considerata). Serve alla consultazione: NON sostituisce rilievi, misurazioni catastali o tracciamenti.";

    public static CoordinateResult ParseCoordinate(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 110)
            throw new ArgumentException("Inserire due coordinate, massimo 110 caratteri");
        string q = input.Trim();
        bool lvExplicit = Regex.IsMatch(q, @"^(?:LV95|EPSG\s*:\s*2056)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        bool wgsExplicit = Regex.IsMatch(q, @"^(?:WGS84|EPSG\s*:\s*4326)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        q = Regex.Replace(q, @"^(?:LV95|WGS84|EPSG\s*:\s*(?:2056|4326))\b\s*[:=\-]?\s*", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        q = Regex.Replace(q, @"(?<=\d)['’](?=\d)", "");
        var tokens = Regex.Matches(q, @"[-+]?\d+(?:[.,]\d+)?");
        if (tokens.Count != 2 || q.Any(ch => !(char.IsDigit(ch) || char.IsWhiteSpace(ch) || "'.’+-,/;|".Contains(ch))))
            throw new ArgumentException("Formato: LV95 2713759 / 1090207 oppure WGS84 8.98, 46.00");
        double[] coords = tokens.Select(m => double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture)).ToArray();
        if (!coords.All(double.IsFinite)) throw new ArgumentException("Coordinate non finite");
        bool lv = lvExplicit || (!wgsExplicit && coords[0] > 1_000_000d && coords[1] > 500_000d);
        if (lv)
        {
            double e = coords[0], n = coords[1];
            if (e < 2_400_000 || e > 2_900_000 || n < 1_000_000 || n > 1_400_000)
                throw new ArgumentException("Coordinate LV95 fuori dal dominio svizzero previsto");
            var (lon,lat) = SwissCrs.ToWgs(e,n);
            return new CoordinateResult("EPSG:2056", "E,N",e,n,lon,lat,"SWISS_RIGOROUS_PROJECTION",QualityNotice);
        }
        double longitude, latitude;
        string order;
        if (coords[0] >= 5 && coords[0] <= 12 && coords[1] >= 45 && coords[1] <= 49)
        {
            longitude = coords[0]; latitude = coords[1]; order = "lon,lat";
        }
        else if (coords[0] >= 45 && coords[0] <= 49 && coords[1] >= 5 && coords[1] <= 12)
        {
            longitude = coords[1]; latitude = coords[0]; order = "lat,lon";
        }
        else throw new ArgumentException("Coordinate WGS84 fuori dal dominio svizzero o ordine ambiguo");
        var (east,north) = SwissCrs.ToLv95(longitude,latitude);
        return new CoordinateResult("EPSG:4326",order,east,north,longitude,latitude,
            "SWISS_RIGOROUS_PROJECTION",QualityNotice);
    }

    /// <summary>Point-based geographic selection, preserving all category totals without arbitrary LIMIT.</summary>
    public object AreaSummary(string rawBbox,int? category=null,int? yearMin=null,int? yearMax=null,
        double? supMin=null,double? supMax=null)
    {
        var box=GeoExtent.Parse(rawBbox);
        var (minE,maxE,minN,maxN)=box.CandidateLv95();
        var byCategory=new Dictionary<long,long>();
        long total=0,withoutCategory=0;
        var filters=new ReaMapFilter(category,yearMin,yearMax,supMin,supMax);
        var args=new List<object?>{minE,maxE,minN,maxN};
        string where=filters.Where(args);
        using var c=db.GeoRead();
        using var cmd=SqliteStore.Cmd(c,null,"""
            SELECT e.coord_e,e.coord_n,e.categoria FROM edificio e
            LEFT JOIN sintesi_edificio s ON s.id=e.id
            WHERE e.coord_e BETWEEN @p0 AND @p1 AND e.coord_n BETWEEN @p2 AND @p3
            """+where,args.ToArray());
        using var reader=cmd.ExecuteReader();
        while(reader.Read())
        {
            if(reader.IsDBNull(0)||reader.IsDBNull(1))continue;
            if(!box.Contains(reader.GetDouble(0),reader.GetDouble(1)))continue;
            total++;
            if(reader.IsDBNull(2))withoutCategory++;
            else
            {
                long categoryCode=reader.GetInt64(2);
                byCategory[categoryCode]=byCategory.GetValueOrDefault(categoryCode)+1;
            }
        }
        return new {bbox=box.ToArray(),total_buildings=total,without_category=withoutCategory,filters,
            categories=byCategory.OrderByDescending(x=>x.Value).ThenBy(x=>x.Key)
                .Select(x=>new {category_code=x.Key,count=x.Value}).ToArray(),
            inclusion="REA_COORDINATE_POINT_INSIDE_BBOX",source_crs="EPSG:2056",output_crs="EPSG:4326",
            precise_cadastral_area=false,precision_note=QualityNotice,
            warning="Numero edifici nel rettangolo geografico. Non equivale al numero di sagome o fondi intersecati."};
    }
}
