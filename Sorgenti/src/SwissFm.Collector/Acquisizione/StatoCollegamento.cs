using SwissFm.Collector.ArchivioDati;
using System.Globalization;

namespace SwissFm.Collector.Acquisizione;

// v0.4.31 · The state of the connection and the counters, in memory (lost at stop, like any connection). The sentence for the person is
// decided here, once (CODING_STANDARDS 6). It never holds an address, a user, a password or the text of an error.
// v0.4.35 · plus the state «da configurare» (no collection point set: no attempt is made) and, for a connection that does not answer, since when and what to check.
public sealed class StatoCollegamento
{
    private readonly object gate=new();
    private bool connected;
    private bool unconfigured;      // v0.4.35 (design 17) · the collection point is not set: no attempt is made
    private string problem="";
    private string spoolProblem="";
    private string receiptWarning="";   // REV6 · the ordinary MQTT receipt ledger is close to its limit (shown only when nothing more urgent is)
    private string failure="";      // v0.4.35 · the category of the last failed attempt (see ProveCollegamento.Categoria*), never the text of an error
    private long received,written,duplicate,tooClose,unreadable,repeated,pending,lost;
    private DateTime? connectedSince;   // v0.4.34 · when the latest (re)connection to the broker was made: the Acquisizione knows it (design 15.1)
    private DateTime notAnsweringSince; // v0.4.35 · since when the broker does not answer (the start of the program counts)
    private bool stopped;               // v0.4.34 (aspnet 12) · the receiving service ended by an error: the page must say so

    /// <summary>The clock (UTC); replaced only by the checks.</summary>
    public Func<DateTime> Orologio{get;set;}
    /// <summary>v0.4.43.1 (design 26.1) · The clock is a <see cref="TimeProvider"/> (production: the system clock; the checks give a fixed or advancing one).</summary>
    public StatoCollegamento():this(TimeProvider.System){}
    public StatoCollegamento(TimeProvider time){Orologio=()=>time.Utc();notAnsweringSince=time.Utc();}

    public void Collegato(){lock(gate){connected=true;failure="";}}
    public void Scollegato(){lock(gate){if(connected)notAnsweringSince=Orologio();connected=false;}}
    public void Problema(string sentence){lock(gate)problem=sentence;}
    public void ProblemaSpool(string sentence){lock(gate)spoolProblem=sentence;}
    /// <summary>REV6 · Early warning about the ordinary MQTT receipt ledger; empty clears it.</summary>
    public void AvvisoRicevute(string sentence){lock(gate)receiptWarning=sentence;}
    private Archivio.StatoRicevute? ledger;
    /// <summary>R0 REV11 · The last known use of the MQTT delivery ledger, kept in memory so that the page never waits for the archive (null until it has been read once).</summary>
    public void RegistroConsegne(Archivio.StatoRicevute state){lock(gate)ledger=state;}
    public Archivio.StatoRicevute? UltimoRegistroConsegne{get{lock(gate)return ledger;}}
    /// <summary>v0.4.35 · The last attempt failed for this reason (a category from <c>EsitoProva</c>: unreachable, refused, certificate, timeout, other).</summary>
    public void Fallimento(string category){lock(gate)failure=category;}
    /// <summary>v0.4.35 (design 17) · True: no collection point is set (nothing is tried). False when it is set (the time of not answering starts now).</summary>
    public void DaConfigurare(bool value){lock(gate){if(unconfigured&&!value)notAnsweringSince=Orologio();unconfigured=value;if(value){connected=false;failure="";}}}
    /// <summary>v0.4.34 · The instant of the latest (re)connection to the broker (set before the attempt and again when it succeeds).</summary>
    public void Collegamento(DateTime utc){lock(gate)connectedSince=utc;}
    public DateTime? CollegatoDalUtc{get{lock(gate)return connectedSince;}}
    /// <summary>v0.4.34 (aspnet 12) · The receiving service stopped by an unexpected error: nothing arrives any more until the program is restarted.</summary>
    public void Fermato(){lock(gate){stopped=true;connected=false;}}
    public void InAttesa(int n){lock(gate)pending=n;}
    public void Persa(){lock(gate)lost++;}
    /// <summary>v0.4.33 · After a restart the four counters of the discards start from the numbers of the register (the other counters count from this start).</summary>
    public void Ripristina(IReadOnlyDictionary<string,long> scarti)
    {
        lock(gate)
        {
            duplicate=scarti.GetValueOrDefault("DOPPIONE");tooClose=scarti.GetValueOrDefault("TROPPO_VICINA");
            unreadable=scarti.GetValueOrDefault("ILLEGGIBILE");repeated=scarti.GetValueOrDefault("RIPETUTA");
        }
    }
    public void Conta(EsitoMessaggio r)
    {
        lock(gate){received++;written+=r.Scritte;duplicate+=r.Doppioni;tooClose+=r.TroppoVicine;unreadable+=r.Illeggibili;repeated+=r.Ripetute;}
    }

    /// <summary>«meno di un minuto», «1 minuto», «37 minuti», «2 ore», «3 giorni»: the time since the collection point does not answer, in words (pure).</summary>
    public static string DaQuanto(TimeSpan t)
    {
        long minutes=(long)Math.Floor(t.TotalMinutes);
        if(minutes<1)return "meno di un minuto";
        if(minutes==1)return "1 minuto";
        if(minutes<120)return minutes.ToString(CultureInfo.InvariantCulture)+" minuti";
        long hours=minutes/60;
        if(hours<48)return hours.ToString(CultureInfo.InvariantCulture)+" ore";
        return (hours/24).ToString("#,0",CultureInfo.InvariantCulture).Replace(",","’")+" giorni";   // v0.4.39: the Swiss separator from 1’000 days on (CODING_STANDARDS 13)
    }
    /// <summary>
    /// v0.4.35 (design 17) · The sentence for a collection point that does not answer: since when, and what to check (the category of the last failed attempt picks the most useful
    /// thing to check; with none, all three). Pure: no address, user or password in it.
    /// </summary>
    public static string FraseNonRisponde(TimeSpan since,string category)
    {
        // v0.4.35 · the categories are those of EsitoProva (Italian codes); the English names stay accepted (old checks). A mismatch here once made every failure fall to the generic sentence.
        string from=DaQuanto(since);
        string check=category switch
        {
            "refused" or "rifiutato"=>"Il punto di raccolta c'è ma rifiuta l'utente o la password: controllarli in «Impostazioni».",
            "certificate" or "certificato"=>"Il certificato del punto di raccolta non è valido: controllare che l'indirizzo sia quello giusto e che «TLS» sia giusto in «Impostazioni».",
            "unreachable" or "irraggiungibile"=>"Controllare che il punto di raccolta sia acceso e raggiungibile da questo computer e che l'indirizzo e la porta in «Impostazioni» siano giusti.",
            "timeout" or "tempo_massimo"=>"Il punto di raccolta non dà risposta: controllare che sia acceso e che la porta sia giusta (con TLS, che «TLS» sia attivo solo se il punto di raccolta lo usa).",
            _=>"Controllare che il punto di raccolta sia acceso, che l'indirizzo e la porta in «Impostazioni» siano giusti e che utente e password siano quelli giusti."
        };
        return "Il punto di raccolta dei sensori non risponde da "+from+". "+check+" Il programma riprova da solo; le letture inviate nel frattempo restano in attesa presso il punto di raccolta.";
    }

    public object Istantanea()
    {
        lock(gate)
        {
            string state=stopped?"STOPPED":unconfigured?"UNCONFIGURED":connected?"CONNECTED":"WAITING";
            string sentence=stopped?"Il servizio di ricezione si è fermato per un errore: le letture non arrivano più. Chiudere il programma e avviarlo di nuovo; se succede ancora, guardare il registro del programma."
                :unconfigured?"Da configurare: il punto di raccolta dei sensori non è ancora impostato, quindi il programma non cerca di collegarsi. Scrivere il suo indirizzo nella vista «Primi passi» (o «Impostazioni»)."
                :spoolProblem.Length>0?spoolProblem
                :!connected
                ?FraseNonRisponde(Orologio()-notAnsweringSince,failure)
                :problem.Length>0?problem
                :pending>0?"Collegato, ma l'archivio non si lascia scrivere: "+pending.ToString("#,0",CultureInfo.InvariantCulture).Replace(",","’")+" letture aspettano e vengono scritte appena possibile."
                :receiptWarning.Length>0?receiptWarning
                :"Collegato al punto di raccolta dei sensori: le letture arrivano da sole.";
            return new{state,sentence,da_configurare=unconfigured,
                counters=new{ricevute=received,scritte=written,doppioni=duplicate,troppo_vicine=tooClose,illeggibili=unreadable,ripetute=repeated,in_attesa=pending,perse=lost}};
        }
    }
}
