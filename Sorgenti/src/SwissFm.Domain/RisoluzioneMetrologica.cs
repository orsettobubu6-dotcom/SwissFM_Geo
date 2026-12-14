namespace SwissFm.Domain;

/// <summary>Opt-in resolution policy for new contracts; does not alter historical milli storage.
/// Resolution is expressed in the source unit. Values outside the domain are rejected BEFORE rounding.</summary>
public sealed record RisoluzioneMetrologica(string Unita, decimal Passo, decimal? Minimo=null, decimal? Massimo=null)
{
    public bool TryQuantizza(decimal originale, bool consentiArrotondamento, out decimal valore, out decimal errore)
    {
        valore=0;errore=0;
        if(Passo<=0||!RegistroMetrologico.Tutte.Any(u=>u.Codice==Unita)||
            (Minimo is decimal min&&Massimo is decimal max&&min>max)||
            (Minimo is decimal lo&&originale<lo)||(Massimo is decimal hi&&originale>hi))return false;
        if((Unita=="K"&&originale<0)||(Unita=="C"&&originale< -273.15m))return false;
        try
        {
            decimal rest=originale%Passo;
            if(rest==0){valore=originale;return true;}
            if(!consentiArrotondamento)return false;
            decimal rounded=checked(decimal.Round(originale/Passo,0,MidpointRounding.AwayFromZero)*Passo);
            if((Minimo is decimal l&&rounded<l)||(Massimo is decimal h&&rounded>h)||
                (Unita=="K"&&rounded<0)||(Unita=="C"&&rounded< -273.15m))return false;
            decimal delta=checked(rounded-originale);
            valore=rounded;errore=delta;return true;
        }
        catch(OverflowException){return false;}
    }
}
