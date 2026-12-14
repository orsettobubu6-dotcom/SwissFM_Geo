using SwissFm.Analisi;
using System.Globalization;

namespace SwissFm.Collector.Presentazione;

/// <summary>
/// v0.4.35 (design 17) · What the line at the top of the page says about each sensor: «trasmette» (a reading that is not rejected in the last 2·T, the tolerance of copertura v1: a SUSPECT one right after a connection still shows that the sensor works), «muto» (it did transmit
/// but not for more than 2·T, or only rejected readings) or «mai» (not one reading ever: the address is probably wrong). Pure: the clock is passed in.
/// </summary>
public static class RiepilogoSensori
{
    public const string Trasmette="trasmette",Muto="muto",Mai="mai";

    /// <summary>The state of one sensor and, for a mute one, since when (the end of the last 2·T that its last valid reading covered; null: it never had a valid reading).</summary>
    /// <remarks>v0.4.39 (design 21.4) · ONE source of truth: the state is derived from «freschezza v1» (<see cref="Freschezza"/>), it is not decided a second time here.</remarks>
    public static (string Stato,DateTime? MutoDaUtc) Classifica(DateTime? ultima,DateTime? ultimaUtilizzabile,int intervalloAttesoSecondi,DateTime adesso)
    {
        var f=Freschezza.Calcola(ultima,ultimaUtilizzabile,intervalloAttesoSecondi,adesso);
        if(f.Stato==StatoFreschezza.Mai)return (Mai,null);
        if(Freschezza.Trasmette(f.Stato))return (Trasmette,null);
        return (Muto,ultimaUtilizzabile is DateTime v?v.AddSeconds((double)intervalloAttesoSecondi*Regole.FattoreTolleranza):null);
    }

    /// <summary>
    /// v0.4.39 (design 21.4) · The freshness of one sensor for «Adesso»: the state of «freschezza v1», its word, the delay and ONE sentence. The words of a delay are those the page
    /// already uses for the collection point («da N minuti»: <c>StatoCollegamento.DaQuanto</c>); the sentence for a sensor that never transmitted is <see cref="FraseMai"/>.
    /// </summary>
    public static (StatoFreschezza Stato,string Codice,string Parola,long? RitardoSecondi,string Frase) Fresco(DateTime? ultima,DateTime? ultimaUtilizzabile,int intervalloAttesoSecondi,DateTime adesso)
    {
        var f=Freschezza.Calcola(ultima,ultimaUtilizzabile,intervalloAttesoSecondi,adesso);
        string sentence=f.Stato switch
        {
            StatoFreschezza.Mai=>FraseMai,
            StatoFreschezza.SenzaUtilizzabili=>"Arrivano solo letture rifiutate: nessuna è utilizzabile.",
            StatoFreschezza.OraNelFuturo=>"L'ultima lettura ha un'ora più avanti di adesso di "+SwissFm.Collector.Acquisizione.StatoCollegamento.DaQuanto(TimeSpan.FromSeconds(-(f.RitardoSecondi??0)))+": controllare l'orologio del sensore.",
            _=>"Ultima lettura "+SwissFm.Collector.Acquisizione.StatoCollegamento.DaQuanto(TimeSpan.FromSeconds(Math.Max(0,f.RitardoSecondi??0)))+" fa."
        };
        return (f.Stato,Freschezza.Codice(f.Stato),Freschezza.Parola(f.Stato),f.RitardoSecondi,sentence);
    }

    /// <summary>
    /// v0.4.36 (design 18.10) · The three steps of the first start, decided here and nowhere else: 1 the collection point is set, 2 there is at least one sensor, 3 at least one configured sensor
    /// has at least one reading in the archive («maiTrasmesso» = how many sensors have none). «InCorso» is the first step that is not done (0: all done, the steps are not shown any more).
    /// </summary>
    public static (bool Punto,bool Sensore,bool Lettura,int InCorso) PrimiPassi(bool puntoImpostato,int sensori,int maiTrasmesso)
    {
        bool sensor=sensori>0,reading=sensor&&maiTrasmesso<sensori;
        return (puntoImpostato,sensor,reading,!puntoImpostato?1:!sensor?2:!reading?3:0);
    }

    /// <summary>
    /// v0.4.38 (design 20.2) · What is shown at the top of the page, decided here and nowhere else. The line of the summary and the row of the views: only with at least one sensor (without,
    /// they say «no sensor yet» and lead to empty views: the first steps say it already). The box of the connection: with a sensor, or when the collection point is set (whatever it says:
    /// a fault is NEVER hidden), or when the receiving service stopped. «statoCollegamento» is the code of <c>StatoCollegamento.Istantanea</c>.
    /// </summary>
    public static (bool Riepilogo,bool Collegamento,bool Viste) InAlto(int sensori,bool puntoImpostato,string statoCollegamento)
    {
        bool any=sensori>0;
        return (any,any||puntoImpostato||statoCollegamento=="STOPPED",any);
    }

    /// <summary>The sentence for a sensor that never transmitted: what to check, no technical word.</summary>
    public const string FraseMai="Non ha ancora mai trasmesso: controllare che l'indirizzo sia scritto esattamente come lo usa il sensore e che il sensore sia acceso e collegato al punto di raccolta.";

    public static string Istante(DateTime utc)=>utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
}
