using System.Globalization;
using System.Text.Json;
using SwissFm.Domain;

/// <summary>
/// v0.4.24 · agent S24, number format (docs/designs/formato-numeri.md): the shared table tools/format-cases.json read by the web as well,
/// «’» for thousands and «−» (U+2212) for negatives in every text SwissFormat writes.
/// </summary>
static class V0424Checks1
{
    private const string Minus="−",Quote="’";

    public static void Run(Action<string,Action> check,string root)
    {
        check("FORMAT v0.4.24 (1) SwissFormat.Integer and Chf give the expected text of every shared case (tools/format-cases.json) that is not webOnly",()=>
        {
            using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"tools","format-cases.json")));
            int seen=0;
            foreach(var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                if(c.TryGetProperty("webOnly",out var w)&&w.ValueKind==JsonValueKind.True)continue;
                string kind=c.GetProperty("kind").GetString()??"";
                long value=c.GetProperty("value").GetInt64();
                string expected=c.GetProperty("expected").GetString()??"";
                string actual=kind=="int"?SwissFormat.Integer(value):kind=="chf"?SwissFormat.Chf(value):throw new Exception("unknown kind "+kind);
                if(actual!=expected)throw new Exception($"{kind}({value}): expected «{expected}», got «{actual}»");
                seen++;
            }
            if(seen<10)throw new Exception("too few shared cases read: "+seen);
        });
        check("FORMAT v0.4.24 (2) negatives use U+2212, never ASCII '-' nor the straight apostrophe, in Integer, Chf and Measure",()=>
        {
            foreach(var s in new[]{SwissFormat.Integer(-1493000),SwissFormat.Chf(-123456789),SwissFormat.Measure(-1493500,"kWh")})
            {
                if(!s.StartsWith(Minus,StringComparison.Ordinal))throw new Exception("no U+2212 at the start: "+s);
                if(s.Contains('-')||s.Contains('\''))throw new Exception("ASCII '-' or ' in: "+s);
                if(!s.Contains(Quote))throw new Exception("no thousands quote in: "+s);
            }
            if(SwissFormat.Chf(-1250)!=Minus+"CHF 12.50")throw new Exception(SwissFormat.Chf(-1250));
            if(SwissFormat.Measure(-500,"kWh")!=Minus+"0.5 kWh")throw new Exception(SwissFormat.Measure(-500,"kWh"));
        });
        check("FORMAT v0.4.24 (3) Measure writes the thousands with U+2019",()=>
        {
            string s=SwissFormat.Measure(1493500,"kWh");
            if(s!="1"+Quote+"493.5 kWh")throw new Exception(s);
            if(SwissFormat.Measure(1493000000,"m3")!="1"+Quote+"493"+Quote+"000 m3")throw new Exception(SwissFormat.Measure(1493000000,"m3"));
        });
        check("FORMAT v0.4.24 (4) Amount (the Chf text without «CHF ») works for credits and charges, with the real minus",()=>
        {
            if(SwissFormat.Amount(123450)!="1"+Quote+"234.50")throw new Exception(SwissFormat.Amount(123450));
            if(SwissFormat.Amount(-1250)!=Minus+"12.50")throw new Exception(SwissFormat.Amount(-1250));
            if(SwissFormat.Amount(-123456789)!=Minus+"1"+Quote+"234"+Quote+"567.89")throw new Exception(SwissFormat.Amount(-123456789));
        });
    }
}
