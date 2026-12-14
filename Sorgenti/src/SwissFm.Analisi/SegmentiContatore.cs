namespace SwissFm.Analisi;

/// <summary>Experimental explicit counter epochs. Values are non-negative, measured in milli-units.
/// Does not replace the historical Contatore v1 or infer a reset from a decrease.</summary>
public enum EventoContatore { Nessuno, ResetConfermato, SostituzioneConfermata, RolloverConfermato }
public enum StatoDeltaContatore { Noto, IntervalloSconosciuto, RolloverNoto, CaloNonSpiegato, DatoNonValido }
public sealed record IndiceSegmentato(DateTime Utc,long Milli,string Segmento,EventoContatore Evento=EventoContatore.Nessuno);
public sealed record DeltaSegmentato(IndiceSegmentato Da,IndiceSegmentato A,StatoDeltaContatore Stato,long? Milli);
public static class SegmentiContatore
{
    public const string Metodo="segmenti contatore dev v1";
    /// <param name="moduloMilli">Exclusive upper bound of the counter; valid only for explicitly confirmed single rollovers.</param>
    public static IReadOnlyList<DeltaSegmentato> Calcola(IEnumerable<IndiceSegmentato> indici,long? moduloMilli=null)
    {
        if(moduloMilli is <=0)throw new ArgumentOutOfRangeException(nameof(moduloMilli));
        var serie=indici.OrderBy(x=>x.Utc).ToArray();
        if(serie.Any(x=>x.Utc.Kind!=DateTimeKind.Utc||string.IsNullOrWhiteSpace(x.Segmento)))throw new ArgumentException("UTC e segmento obbligatori.");
        if(serie.Zip(serie.Skip(1)).Any(x=>x.First.Utc==x.Second.Utc))throw new ArgumentException("Timestamp duplicato: risolvere il conflitto prima del calcolo.");
        var result=new List<DeltaSegmentato>();
        for(int i=1;i<serie.Length;i++)
        {
            var a=serie[i-1];var b=serie[i];
            var stato=StatoDeltaContatore.IntervalloSconosciuto;long? delta=null;
            if(a.Milli<0||b.Milli<0||!Enum.IsDefined(a.Evento)||!Enum.IsDefined(b.Evento)||(moduloMilli is long m&&(a.Milli>=m||b.Milli>=m)))stato=StatoDeltaContatore.DatoNonValido;
            else if(a.Segmento!=b.Segmento&&b.Evento==EventoContatore.RolloverConfermato)stato=StatoDeltaContatore.DatoNonValido;
            else if(a.Segmento!=b.Segmento||b.Evento is EventoContatore.ResetConfermato or EventoContatore.SostituzioneConfermata) { /* no inference across epochs */ }
            else if(b.Evento==EventoContatore.RolloverConfermato)
            {
                if(moduloMilli is long modulo&&b.Milli<a.Milli){delta=checked(modulo-a.Milli+b.Milli);stato=StatoDeltaContatore.RolloverNoto;}
                else stato=StatoDeltaContatore.DatoNonValido;
            }
            else if(b.Milli<a.Milli)stato=StatoDeltaContatore.CaloNonSpiegato;
            else {delta=b.Milli-a.Milli;stato=StatoDeltaContatore.Noto;}
            result.Add(new(a,b,stato,delta));
        }
        return result;
    }
}
