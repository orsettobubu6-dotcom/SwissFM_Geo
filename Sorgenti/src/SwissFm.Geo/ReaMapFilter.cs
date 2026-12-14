using System.Globalization;

namespace SwissFm.Geo;

/// <summary>One authoritative predicate for the public viewport and public area summary.
/// Missing attributes are excluded only when their respective dimension is filtered.</summary>
public sealed record ReaMapFilter(int? Category=null,int? YearMin=null,int? YearMax=null,
    double? SupMin=null,double? SupMax=null)
{
    public ReaMapFilter Validate()
    {
        if(Category.HasValue&&(Category.Value<1||Category.Value>9999))throw new ArgumentException("Categoria REA fuori dominio");
        if(YearMin.HasValue&&(YearMin.Value<1000||YearMin.Value>2100) ||
           YearMax.HasValue&&(YearMax.Value<1000||YearMax.Value>2100) ||
           YearMin.HasValue&&YearMax.HasValue&&YearMin.Value>YearMax.Value)
            throw new ArgumentException("Intervallo anno di costruzione non valido");
        if(SupMin.HasValue&&(!double.IsFinite(SupMin.Value)||SupMin.Value<0||SupMin.Value>1_000_000) ||
           SupMax.HasValue&&(!double.IsFinite(SupMax.Value)||SupMax.Value<0||SupMax.Value>1_000_000) ||
           SupMin.HasValue&&SupMax.HasValue&&SupMin.Value>SupMax.Value)
            throw new ArgumentException("Intervallo SUP non valido");
        return this;
    }
    public string Where(List<object?> args)
    {
        Validate();
        var sql="";
        void Add(string condition,object value){sql+=$" AND {condition.Replace("?",$"@p{args.Count}")}";args.Add(value);}
        if(Category.HasValue)Add("e.categoria=?",Category.Value);
        if(YearMin.HasValue)Add("e.anno_costruzione>=?",YearMin.Value);
        if(YearMax.HasValue)Add("e.anno_costruzione<=?",YearMax.Value);
        if(SupMin.HasValue)Add("s.sup_m2>=?",SupMin.Value);
        if(SupMax.HasValue)Add("s.sup_m2<=?",SupMax.Value);
        return sql;
    }
}
