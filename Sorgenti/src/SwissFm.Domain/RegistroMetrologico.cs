namespace SwissFm.Domain;

/// <summary>Unità con trasformazione affine verso una base interna per famiglia, non necessariamente SI.
/// Il catalogo storico resta l'unico insieme accettato dai contratti persistenti v031.</summary>
public sealed record UnitaMetrologica(string Codice,string Grandezza,decimal Scala,decimal Offset,bool Storica,bool Lineare=true,long? MinLegacyMilli=null,long? MaxLegacyMilli=null);

public static class RegistroMetrologico
{
    private static readonly UnitaMetrologica[] Definizioni =
    [
        new("kWh","energia",3.6m,0,true), new("kW","potenza",1000m,0,true), new("W","potenza",1,0,true),
        new("m3","volume",1000m,0,true), new("L","volume",1,0,true), new("L/h","portata_volumetrica",1,0,true), new("m3/h","portata_volumetrica",1000m,0,true),
        new("C","temperatura_assoluta",1,273.15m,true,true,-60000,150000), new("K","temperatura_assoluta",1,0,true,true,200000,450000), new("Pa","pressione",1,0,true),
        new("ppm","concentrazione_ppm",1,0,true,true,0,100000000), new("pct","percentuale",1,0,true,true,0,100000), new("h","durata",3600m,0,true),
        new("count","conteggio",1,0,true), new("bool","stato",1,0,true), new("mm","lunghezza",1,0,true), new("degdays","gradi_giorno",1,0,true),
        new("MJ","energia",1,0,false), new("dC","differenza_temperatura",1,0,false), new("dK","differenza_temperatura",1,0,false),
        new("pH","pH",1,0,false,false), new("s","durata",1,0,false), new("m","lunghezza",1000m,0,false), new("kPa","pressione",1000m,0,false)
    ];
    private static readonly IReadOnlyDictionary<string,UnitaMetrologica> Indice=Definizioni.ToDictionary(x=>x.Codice,StringComparer.Ordinal);
    public static IReadOnlyList<UnitaMetrologica> Tutte {get;}=Array.AsReadOnly(Definizioni);
    public static string[] CodiciStorici()=>Definizioni.Where(x=>x.Storica).Select(x=>x.Codice).ToArray();
    public static bool TryConverti(decimal valore,string da,string a,out decimal risultato)
    {
        risultato=0;
        if(!Indice.TryGetValue(da,out var origine)||!Indice.TryGetValue(a,out var destinazione)||
           origine.Grandezza!=destinazione.Grandezza||!origine.Lineare||!destinazione.Lineare)return false;
        try
        {
            decimal baseValue=checked(valore*origine.Scala+origine.Offset);
            if(origine.Grandezza=="temperatura_assoluta"&&baseValue<0)return false;
            risultato=checked((baseValue-destinazione.Offset)/destinazione.Scala);return true;
        }
        catch(OverflowException){return false;}
    }
    /// <summary>Conserva i limiti storici di plausibilità impiantistica (non limiti fisici universali).</summary>
    public static bool FuoriDominioLegacy(string codice,long milli)
        =>Indice.TryGetValue(codice,out var u)&&((u.MinLegacyMilli is long min&&milli<min)||(u.MaxLegacyMilli is long max&&milli>max));
    public const long MaxMilli=9000000000000000L;
    /// <summary>Persistenza legacy in millesimi. Il chiamante sceglie esplicitamente se arrotondare o rifiutare cifre in eccesso.</summary>
    public static bool TryMilli(decimal valore,bool arrotonda,out long milli)
    {
        milli=0;
        try
        {
            decimal esatto=checked(valore*1000m);
            decimal scaled=decimal.Round(esatto,0,MidpointRounding.AwayFromZero);
            if((!arrotonda&&scaled!=esatto)||scaled< -MaxMilli||scaled>MaxMilli)return false;
            milli=decimal.ToInt64(scaled);return true;
        }
        catch(OverflowException){return false;}
    }
}
