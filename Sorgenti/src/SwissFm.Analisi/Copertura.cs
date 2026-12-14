namespace SwissFm.Analisi;

public sealed record Buco(DateTime InizioUtc,DateTime FineUtc,long DurataSecondi);

public sealed record RisultatoCopertura(
    Base Base,
    bool Calcolabile,
    string? Motivo,
    DateTime PeriodoUtileDaUtc,
    DateTime PeriodoUtileAUtc,
    long PeriodoUtileSecondi,
    long TempoCopertoSecondi,
    decimal? CoperturaPct,
    ClasseCopertura? Classe,
    int NumeroBuchi,
    long DurataTotaleBuchiSecondi,
    IReadOnlyList<Buco> BuchiPiuLunghi,
    long LettureValide,
    LettureEscluse Escluse,
    decimal? QuotaEscluse,
    bool Muto,
    DateTime? MutoDaUtc,
    DateTime? UltimaValidaUtc,
    int IntervalloAttesoSecondi,
    string Metodo);

/// <summary>v0.4.32 · Analysis 1, «copertura v1» (design, section 4). Pure: same input, same result; the input is never changed.</summary>
public static class Copertura
{
    /// <summary>
    /// The useful period: from the latest of «da», «in servizio dal» and the first reading ever, to the earlier of «a» and now.
    /// Null when it is empty.
    /// </summary>
    public static (DateTime DaUtc,DateTime AUtc)? PeriodoUtile(DateTime da,DateTime a,DateTime adesso,DateTime? inServizioDal,DateTime? primaLetturaUtc)
    {
        var start=da;
        if(inServizioDal is DateTime s&&s>start)start=s;
        if(primaLetturaUtc is DateTime f&&f>start)start=f;
        var end=a<adesso?a:adesso;
        if(start>=end)return null;
        return (Regole.Utc(start),Regole.Utc(end));
    }

    /// <param name="valide">VALID readings in time order. They may include the last one before the period (it covers the start) and anything else; only what matters is used.</param>
    /// <param name="escluse">Counts of the readings that are not valid (same period), reported as they are.</param>
    /// <param name="primaLetturaUtc">First reading ever of the sensor, any quality. Null: the first valid one is used.</param>
    /// <param name="ultimaValidaUtc">Latest valid reading at or before now, for the «mute» state. Null: taken from <paramref name="valide"/>.</param>
    /// <param name="ora">v0.4.34 · How many of the readings of the period have the instant of arrival; written in the basis, it changes no calculation (15.1).</param>
    public static RisultatoCopertura Calcola(IReadOnlyList<(DateTime Utc,long Milli)> valide,LettureEscluse escluse,DateTime da,DateTime a,DateTime adesso,
        int intervalloSecondi=Regole.IntervalloPredefinitoSecondi,DateTime? inServizioDal=null,DateTime? primaLetturaUtc=null,DateTime? ultimaValidaUtc=null,ConteggioOra ora=default)
    {
        Regole.ControllaIntervallo(intervalloSecondi);
        var sorted=Ordinate(valide);
        long window=(long)intervalloSecondi*Regole.FattoreTolleranza*TimeSpan.TicksPerSecond;
        long t=(long)intervalloSecondi*TimeSpan.TicksPerSecond;

        DateTime? first=primaLetturaUtc??(sorted.Length>0?sorted[0].Utc:null);
        DateTime? lastValid=ultimaValidaUtc;
        if(lastValid is null)
            for(int i=sorted.Length-1;i>=0;i--)if(sorted[i].Utc<=adesso){lastValid=sorted[i].Utc;break;}

        var useful=first is null?null:PeriodoUtile(da,a,adesso,inServizioDal,first);
        var shownEnd=a<adesso?a:adesso;
        string? reason=null;
        if(first is null)reason="Il sensore non ha ancora nessuna lettura.";
        else if(useful is null)reason=da>=adesso?"Il periodo scelto non è ancora cominciato."
            :first>=shownEnd?"In questo periodo il sensore non aveva ancora trasmesso.":inServizioDal is DateTime sd&&sd>=shownEnd?"In questo periodo il sensore non era ancora in servizio.":"Il periodo scelto è vuoto.";

        // «Mute»: now is not covered. Only for a sensor that is already in service and has transmitted something.
        bool mute=false;DateTime? muteSince=null;
        if(first is not null&&(inServizioDal is null||inServizioDal<=adesso))
        {
            if(lastValid is null)mute=true;
            else if(adesso.Ticks>lastValid.Value.Ticks+window){mute=true;muteSince=Regole.Utc(new DateTime(lastValid.Value.Ticks+window));}
        }
        DateTime? lastOut=lastValid is null?null:Regole.Utc(lastValid.Value);

        if(useful is null)
        {
            var b0=new Base(Regole.Utc(da),Regole.Utc(shownEnd>da?shownEnd:da),0,null,Regole.MetodoCopertura,ora);
            return new RisultatoCopertura(b0,false,reason,b0.DaUtc,b0.AUtc,0,0,null,null,0,0,Array.Empty<Buco>(),0,escluse,null,mute,muteSince,lastOut,intervalloSecondi,Regole.MetodoCopertura);
        }

        var (s0,e0)=useful.Value;
        long S=s0.Ticks,E=e0.Ticks,total=(E-S)/TimeSpan.TicksPerSecond;
        long coveredUntil=S;                       // end of the coverage reached so far (never before the start of the period)
        long inPeriod=0;
        var holes=new List<(long Start,long End)>();
        foreach(var r in sorted)
        {
            long rt=r.Utc.Ticks;
            if(rt>=E)break;
            if(rt<S){coveredUntil=Math.Max(coveredUntil,rt+window);continue;}   // before the start: it only covers the start
            inPeriod++;
            if(rt>coveredUntil)holes.Add((coveredUntil,rt));
            coveredUntil=Math.Max(coveredUntil,rt+window);
        }
        if(coveredUntil<E)holes.Add((coveredUntil,E));

        var all=holes.Select(h=>new Buco(Regole.Utc(new DateTime(h.Start)),Regole.Utc(new DateTime(h.End)),(h.End-h.Start)/TimeSpan.TicksPerSecond)).ToList();
        long holeSeconds=all.Sum(h=>h.DurataSecondi);
        long covered=total-holeSeconds;
        // Truncated, never rounded up: the number shown can never claim more coverage than there is, and the class agrees with it.
        decimal pct=(covered*1000/total)/10m;
        var cls=pct>=Regole.CoperturaBuonaPct?ClasseCopertura.Buona:pct>=Regole.CoperturaMinimaPct?ClasseCopertura.ConBuchi:ClasseCopertura.Insufficiente;
        decimal? share=null;
        long excl=escluse.Totale;
        if(inPeriod+excl>0)share=Math.Round(100m*excl/(inPeriod+excl),1,MidpointRounding.AwayFromZero);
        var longest=all.OrderByDescending(h=>h.DurataSecondi).ThenBy(h=>h.InizioUtc).Take(Regole.MaxBuchiRestituiti).ToList();
        var bas=new Base(s0,e0,inPeriod,pct,Regole.MetodoCopertura,ora);
        return new RisultatoCopertura(bas,true,null,s0,e0,total,covered,pct,cls,all.Count,holeSeconds,longest,inPeriod,escluse,share,mute,muteSince,lastOut,intervalloSecondi,Regole.MetodoCopertura);
    }

    internal static (DateTime Utc,long Milli)[] Ordinate(IReadOnlyList<(DateTime Utc,long Milli)> valide)
    {
        var copy=new (DateTime Utc,long Milli)[valide.Count];
        bool ordered=true;
        for(int i=0;i<copy.Length;i++){copy[i]=valide[i];if(i>0&&copy[i].Utc<copy[i-1].Utc)ordered=false;}
        // The caller's list is never touched; a copy is sorted (stable) only if it was not in time order.
        if(!ordered)copy=copy.OrderBy(x=>x.Utc).ToArray();
        return copy;
    }
}
