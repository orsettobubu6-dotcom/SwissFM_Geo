namespace SwissFm.Analisi;

/// <summary>One episode over a threshold. «EstremoMilli» is the highest (sopra) or lowest (sotto) value among the readings of the period; null if none is in the period.</summary>
public sealed record Episodio(DateTime InizioUtc,DateTime FineUtc,long DurataSecondi,long? EstremoMilli,int Letture,bool ChiusoDaBuco,bool InCorso);

public sealed record RisultatoSuperamenti(
    Base Base,
    bool Calcolabile,
    bool Parziale,
    string? Motivo,
    Confronto Confronto,
    long SogliaMilli,
    int DurataMinimaMinuti,
    IReadOnlyList<Episodio> Episodi,
    int EpisodiBrevi,
    int? TotaleEpisodi,
    long? TempoOltreSogliaSecondi,
    RisultatoCopertura Copertura,
    string Metodo);

/// <summary>v0.4.32 · Analysis 3, «superamenti v1» (design, section 5). Pure: same input, same result; the input is never changed.</summary>
public static class Superamenti
{
    public static RisultatoSuperamenti Calcola(IReadOnlyList<(DateTime Utc,long Milli)> valide,LettureEscluse escluse,Confronto confronto,long sogliaMilli,int durataMinimaMinuti,
        DateTime da,DateTime a,DateTime adesso,int intervalloSecondi=Regole.IntervalloPredefinitoSecondi,DateTime? inServizioDal=null,DateTime? primaLetturaUtc=null,DateTime? ultimaValidaUtc=null,ConteggioOra ora=default)
    {
        if(durataMinimaMinuti<0||durataMinimaMinuti>Regole.DurataMinimaMassimaMinuti)
            throw new ArgumentOutOfRangeException(nameof(durataMinimaMinuti),"The minimum duration must be from 0 to "+Regole.DurataMinimaMassimaMinuti+" minutes.");
        var cov=Copertura.Calcola(valide,escluse,da,a,adesso,intervalloSecondi,inServizioDal,primaLetturaUtc,ultimaValidaUtc,ora);
        bool computable=cov.Calcolabile&&cov.CoperturaPct>=Regole.CoperturaMinimaPct;
        string? reason=cov.Calcolabile?(computable?null:"La copertura dei dati in questo periodo è sotto il "+Regole.CoperturaMinimaPct+" %: i totali non si possono calcolare."):cov.Motivo;
        var bas=new Base(cov.Base.DaUtc,cov.Base.AUtc,cov.Base.LettureValide,cov.Base.CoperturaPct,Regole.MetodoSuperamenti,ora);
        var episodes=new List<Episodio>();int brief=0;
        if(cov.Calcolabile)
        {
            var sorted=Copertura.Ordinate(valide);
            long window=(long)intervalloSecondi*Regole.FattoreTolleranza*TimeSpan.TicksPerSecond;
            long t=(long)intervalloSecondi*TimeSpan.TicksPerSecond;
            long S=cov.PeriodoUtileDaUtc.Ticks,E=cov.PeriodoUtileAUtc.Ticks;
            long minSeconds=(long)durataMinimaMinuti*60;
            bool Over(long v)=>confronto==Confronto.Sopra?v>sogliaMilli:v<sogliaMilli;   // equal to the threshold is not over
            bool open=false;long start=0,last=0;long? extreme=null;int count=0;
            void Close(long end,bool byGap,bool ongoing)
            {
                open=false;
                long s=Math.Max(start,S),e=Math.Min(end,E);
                if(e<=s){extreme=null;count=0;return;}   // entirely outside the period
                long dur=(e-s)/TimeSpan.TicksPerSecond;
                if(dur<minSeconds)brief++;
                else episodes.Add(new Episodio(Regole.Utc(new DateTime(s)),Regole.Utc(new DateTime(e)),dur,extreme,count,byGap,ongoing));
                extreme=null;count=0;
            }
            foreach(var r in sorted)
            {
                long rt=r.Utc.Ticks;
                if(rt>=E)break;
                if(open&&rt-last>window)Close(last+t,true,false);   // a hole after the last reading over: closed at that reading + T
                bool over=Over(r.Milli);
                if(open)
                {
                    if(!over){Close(rt,false,false);continue;}
                }
                else if(over){open=true;start=rt;extreme=null;count=0;}
                else continue;
                last=rt;
                if(rt>=S)
                {
                    count++;
                    extreme=extreme is null?r.Milli:confronto==Confronto.Sopra?Math.Max(extreme.Value,r.Milli):Math.Min(extreme.Value,r.Milli);
                }
            }
            if(open)
            {
                if(E-last>window)Close(last+t,true,false);
                else Close(E,false,true);              // still over at the end of the useful period
            }
        }
        episodes.Sort((x,y)=>x.InizioUtc.CompareTo(y.InizioUtc));
        int? totalCount=computable?episodes.Count:null;
        long? totalTime=computable?episodes.Sum(x=>x.DurataSecondi):null;
        return new RisultatoSuperamenti(bas,computable,!computable,reason,confronto,sogliaMilli,durataMinimaMinuti,episodes,brief,totalCount,totalTime,cov,Regole.MetodoSuperamenti);
    }
}
