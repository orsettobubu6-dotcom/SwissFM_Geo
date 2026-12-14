using System.Globalization;

namespace SwissFm.Geo;

/// <summary>
/// Single WGS84 point-in-rectangle definition shared by the viewport and area summary.
/// EPSG:2056 bounds are only a conservative SQL prefilter. Never count candidates until
/// they have passed the same WGS84 test used by both public endpoints.
/// </summary>
internal readonly record struct GeoExtent(double West, double South, double East, double North)
{
    internal static GeoExtent Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 150)
            throw new ArgumentException("bbox minLon,minLat,maxLon,maxLat richiesta");
        var parts = raw.Split(',');
        if (parts.Length != 4 || !parts.All(v => double.TryParse(v, NumberStyles.Float,
                CultureInfo.InvariantCulture, out _)))
            throw new ArgumentException("bbox minLon,minLat,maxLon,maxLat richiesta");
        var values = parts.Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var (w,s,e,n) = (values[0],values[1],values[2],values[3]);
        if (!values.All(double.IsFinite) || w < -180 || e > 180 || s < -90 || n > 90 ||
            w >= e || s >= n || e - w > 30 || n - s > 15)
            throw new ArgumentException("Estensione geografica fuori dominio");
        return new GeoExtent(w,s,e,n);
    }

    internal (double MinE,double MaxE,double MinN,double MaxN) CandidateLv95()
    {
        // Reproject the whole rectangle envelope, sampling its edges and interior.
        // The generous buffer is a conservative coarse filter, NOT inclusion criteria.
        var es = new List<double>(81);
        var ns = new List<double>(81);
        for (int i=0;i<=8;i++) for(int j=0;j<=8;j++)
        {
            var (e,n)=SwissCrs.ToLv95(West+(East-West)*i/8d,South+(North-South)*j/8d);
            es.Add(e); ns.Add(n);
        }
        return (es.Min()-2000d,es.Max()+2000d,ns.Min()-2000d,ns.Max()+2000d);
    }

    internal bool Contains(double east,double north)
    {
        if (!double.IsFinite(east) || !double.IsFinite(north)) return false;
        var (lon,lat)=SwissCrs.ToWgs(east,north);
        return double.IsFinite(lon) && double.IsFinite(lat) &&
               lon >= West && lon <= East && lat >= South && lat <= North;
    }

    internal double[] ToArray() => [West,South,East,North];
}
