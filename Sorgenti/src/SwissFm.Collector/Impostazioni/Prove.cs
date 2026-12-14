using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Exceptions;
using System.Buffers;
using SwissFm.Application;
using SwissFm.Collector.ArchivioDati;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;

namespace SwissFm.Collector.Impostazioni;

/// <summary>v0.4.35 (design 16.8) · The outcome of a test of the connection: a category (for the code) and ONE sentence (for the person). Never an address, a user, a password or the text of an error.</summary>
public sealed record EsitoProva(string Categoria,string Frase)
{
    public const string Collegato="collegato",Irraggiungibile="irraggiungibile",Rifiutato="rifiutato",Certificato="certificato",TempoMassimo="tempo_massimo",Altro="non_riuscito";
    public bool Riuscita=>Categoria==Collegato;
    /// <summary>v0.4.38 (design 20.H) · The short sentence shown first (at most 60 characters); the whole explanation («Frase») goes under «Cosa fare».</summary>
    public string Breve{get;init;}=Prove.FraseBreve(Categoria);
}

/// <summary>
/// v0.4.35 (design 16.7, 16.8) · The tests that the page can ask: «Prova il collegamento» (a temporary connection with the data typed in the form) and «Prova» of the address of a sensor
/// (listens to ONE exact address and tells what it heard and how it would be read). Both use a temporary MQTT client with its own random name and a clean session, so the connection that
/// is collecting is never disturbed (the broker would drop a session with the same name), and both write NOTHING in the archive and nothing in the register of discards.
/// </summary>
public static class Prove
{
    public static readonly TimeSpan TempoMassimoCollegamento=TimeSpan.FromSeconds(10);
    public static readonly TimeSpan TempoMassimoAscolto=TimeSpan.FromSeconds(30);
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    /// <summary>Pure: the category of a failed connection, found in the exception and the ones inside it.</summary>
    public static string Categoria(Exception? ex)
    {
        for(var e=ex;e is not null;e=e.InnerException)
        {
            if(e is AuthenticationException)return EsitoProva.Certificato;
            if(e is MqttConnectingFailedException m)
            {
                string code=m.Message;   // this version of the library gives the result code of the broker only in the text of the error («…failed (BadUserNameOrPassword)»)
                if(code.Contains("BadUserNameOrPassword",StringComparison.Ordinal)||code.Contains("NotAuthorized",StringComparison.Ordinal)||code.Contains("ClientIdentifierNotValid",StringComparison.Ordinal)
                   ||code.Contains("BadAuthenticationMethod",StringComparison.Ordinal))return EsitoProva.Rifiutato;
                return EsitoProva.Altro;
            }
            if(e is MqttCommunicationTimedOutException||e is TimeoutException)return EsitoProva.TempoMassimo;
            if(e is SocketException)return EsitoProva.Irraggiungibile;
        }
        if(ex is OperationCanceledException)return EsitoProva.TempoMassimo;
        return EsitoProva.Altro;
    }

    /// <summary>Pure: the sentence for a category.</summary>
    public static string Frase(string category)=>category switch
    {
        EsitoProva.Collegato=>"Collegato: il punto di raccolta ha risposto e ha accettato l'utente e la password.",
        EsitoProva.Irraggiungibile=>"Indirizzo non raggiungibile: nessun punto di raccolta risponde a quell'indirizzo e a quella porta. Controllare che sia acceso e che indirizzo e porta siano giusti.",
        EsitoProva.Rifiutato=>"Utente o password rifiutati: il punto di raccolta c'è, ma non accetta questi dati.",
        EsitoProva.Certificato=>"Certificato non valido: il punto di raccolta usa un certificato che questo computer non riconosce. Controllare l'indirizzo, oppure togliere «TLS» se il punto di raccolta non lo usa.",
        EsitoProva.TempoMassimo=>"Nessuna risposta entro 10 secondi: l'indirizzo non è raggiungibile, oppure alla porta indicata non c'è un punto di raccolta (o «TLS» non è quello giusto).",
        _=>"Il collegamento non è riuscito: controllare indirizzo, porta, utente, password e «TLS»."
    };

    /// <summary>v0.4.36 (design 18.7) · The sentence when the collection point should be on THIS computer and nothing listens on that port: one must be installed and started. Only text: never a link.</summary>
    public const string FraseNessunoQui="Su questo computer nessun punto di raccolta risponde a quella porta. Bisogna installare e avviare un punto di raccolta (un broker MQTT, per esempio Mosquitto) e poi riprovare; se c'è già, controllare che sia avviato e che la porta sia quella giusta.";

    /// <summary>v0.4.38 (design 20.H) · Pure: the SHORT sentence for a category (at most 60 characters), shown before the whole explanation of <see cref="Frase"/>. One vocabulary: both live here.</summary>
    public static string FraseBreve(string category)=>category switch
    {
        EsitoProva.Collegato=>"Collegato.",
        EsitoProva.Irraggiungibile=>"Nessuna risposta a questo indirizzo e a questa porta.",
        EsitoProva.Rifiutato=>"Utente o password rifiutati.",
        EsitoProva.Certificato=>"Certificato non valido.",
        EsitoProva.TempoMassimo=>"Nessuna risposta entro 10 secondi.",
        _=>"Il collegamento non è riuscito."
    };
    /// <summary>v0.4.38 (design 20.H) · The short sentence of <see cref="FraseNessunoQui"/>.</summary>
    public const string FraseBreveNessunoQui="Nessuna risposta su questa porta.";
    /// <summary>v0.4.38 (design 20.H) · The short sentences of a listening that heard nothing, or that the collection point does not allow.</summary>
    public const string FraseBreveNessunMessaggio="Nessun messaggio in 30 secondi.",FraseBreveNessunMessaggioQui="Nessun messaggio in 30 secondi su questo indirizzo.",FraseBreveNonPermesso="Il punto di raccolta non permette questo ascolto.";
    /// <summary>v0.4.38 · Pure: «Nessun messaggio in N secondi…» for a listening shorter than the usual 30 (only the checks ask for one).</summary>
    public static string BreveNessuno(int seconds,bool oneAddress)=>"Nessun messaggio in "+seconds.ToString(Inv)+" secondi"+(oneAddress?" su questo indirizzo.":".");

    /// <summary>v0.4.36 · Pure: true for a name of this computer («localhost», 127.0.0.1, ::1, any capitals).</summary>
    public static bool QuestoComputer(string? host)=>(host??"").Trim().ToLowerInvariant() is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    /// <summary>v0.4.36 (design 18.7) · Pure: true when the connection was REFUSED (nothing listens on the port) and the address is this computer.</summary>
    public static bool RifiutataQui(Exception? ex,string? host)
    {
        if(!QuestoComputer(host))return false;
        for(var e=ex;e is not null;e=e.InnerException)
            if(e is SocketException s&&s.SocketErrorCode==SocketError.ConnectionRefused)return true;
        return false;
    }

    /// <summary>v0.4.36 · Pure: the sentence of a failed connection for the person: the one of the category, or «nobody answers on this computer» when that is what happened.</summary>
    public static string FraseFallimento(Exception? ex,string category,string? host)=>category==EsitoProva.Irraggiungibile&&RifiutataQui(ex,host)?FraseNessunoQui:Frase(category);
    /// <summary>v0.4.38 (design 20.H) · Pure: the short sentence of the same failure (decided by the same rule as <see cref="FraseFallimento"/>).</summary>
    public static string FraseBreveFallimento(Exception? ex,string category,string? host)=>category==EsitoProva.Irraggiungibile&&RifiutataQui(ex,host)?FraseBreveNessunoQui:FraseBreve(category);

    internal static MqttClientOptions Opzioni(PuntoDiRaccolta p)
    {
        // A random name and a clean session: the temporary client never takes the place of the one that collects.
        var b=new MqttClientOptionsBuilder().WithTcpServer(p.Indirizzo,p.Porta).WithClientId("prova-"+Guid.NewGuid().ToString("N")[..16]).WithCleanSession(true)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311).WithKeepAlivePeriod(TimeSpan.FromSeconds(30)).WithTimeout(TempoMassimoCollegamento);
        if(p.Utente.Length>0)b=b.WithCredentials(p.Utente,p.Password);
        if(p.Tls)b=b.WithTlsOptions(o=>o.UseTls());
        return b.Build();
    }

    /// <summary>«Prova il collegamento»: connects with the data given, at most 10 seconds, then disconnects. The password is only used for this connection: never kept, never written.</summary>
    public static async Task<EsitoProva> ProvaCollegamento(PuntoDiRaccolta punto,CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TempoMassimoCollegamento);
        using var client=new MqttClientFactory().CreateMqttClient();
        try
        {
            var answer=await client.ConnectAsync(Opzioni(punto),limit.Token);
            try{await client.DisconnectAsync();}catch(Exception){/* already closed */}
            // v0.4.35 · the library may answer with a code instead of throwing: only «Success» is a connection
            if(answer.ResultCode!=MQTTnet.MqttClientConnectResultCode.Success)
            {
                string c0=Categoria(new MqttConnectingFailedException("Connecting failed ("+answer.ResultCode+")",null));
                return new EsitoProva(c0,Frase(c0));
            }
            return new EsitoProva(EsitoProva.Collegato,Frase(EsitoProva.Collegato));
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}   // the page was closed: nobody to answer
        catch(Exception ex)
        {
            // the time ran out while waiting for the answer: the library then reports a closed connection, but the cause is the time
            string c=limit.IsCancellationRequested&&!ct.IsCancellationRequested?EsitoProva.TempoMassimo:Categoria(ex);
            return new EsitoProva(c,FraseFallimento(ex,c,punto.Indirizzo)){Breve=FraseBreveFallimento(ex,c,punto.Indirizzo)};   // v0.4.36: «nobody answers on this computer» has its own sentence (v0.4.38: and its short one)
        }
    }

    /// <summary>How the program would read a message: the value, whether the sensor sent its clock, and the names of the numbers it could be asked to read.</summary>
    public sealed record ComeLetto(bool Leggibile,string? Valore,bool OraDelSensore,IReadOnlyList<string> NomiValori,string Frase)
    {
        /// <summary>v0.4.38 (design 20.D, 20.A) · The values found in a message that is an object, each with its name and its text for the person («21,5», «sì»); empty for anything else.</summary>
        public IReadOnlyList<ValoreTrovato> Valori{get;init;}=Array.Empty<ValoreTrovato>();
        /// <summary>v0.4.38 (design 20.D) · What the message says in a few words («co2 = 812, temperatura = 21,5», or the number alone); null when the program cannot read it.</summary>
        public string? Riassunto{get;init;}
    }

    /// <summary>v0.4.38 (design 20.D) · One value found in a message: its name, its text for the person and whether it is a number (false: true/false).</summary>
    public sealed record ValoreTrovato(string Nome,string Testo,bool Numero);

    /// <summary>v0.4.38 (design 20.A) · At most this many numbers of one message can be registered together; beyond, only the single choice.</summary>
    public const int MaxInsieme=8;

    /// <summary>v0.4.38 (design 20.D) · Pure: a number as THIS sentence shows it: decimal comma, no thousands separator (decided by the owner for this sentence only).</summary>
    public static string NumeroInFrase(string invariant)=>invariant.Replace('.',',');

    /// <summary>v0.4.38 (design 20.D) · Pure: «co2 = 812, temperatura = 21,5» (at most 8 of them, then how many more).</summary>
    public static string ElencoValori(IReadOnlyList<ValoreTrovato> values)
    {
        string text=string.Join(", ",values.Take(MaxInsieme).Select(v=>v.Nome+" = "+v.Testo));
        return values.Count>MaxInsieme?text+" e altri "+(values.Count-MaxInsieme).ToString(Inv):text;
    }

    /// <summary>v0.4.38 (design 20.D) · Pure: the main sentence for a message with named values: no technical word, the values in words, and what to do.</summary>
    public static string FraseValori(IReadOnlyList<ValoreTrovato> values)
    {
        bool onlyNumbers=values.All(v=>v.Numero);
        if(values.Count==1)return "Il sensore manda 1 "+(onlyNumbers?"numero":"valore")+": "+ElencoValori(values)+". Confermarlo con il pulsante qui sotto.";
        return "Il sensore manda "+values.Count.ToString(Inv)+" "+(onlyNumbers?"numeri":"valori")+": "+ElencoValori(values)+". Quale registrare?";
    }

    /// <summary>
    /// Pure: how a message would be read with the name of the value «valueKey» (empty: the message is only a number). Uses the rule of arrival itself
    /// (<see cref="LiveTelemetryService.Parse"/>): nothing is copied. If the message is JSON the names of its numbers (and true/false) are proposed, at most 20, only names that
    /// the program accepts as the name of a value.
    /// </summary>
    public static ComeLetto Leggi(byte[] payload,string valueKey)
    {
        var found=ValoriTrovati(payload);
        var names=found.Select(v=>v.Nome).ToList();
        var parsed=LiveTelemetryService.Parse(payload,valueKey);
        string? summary=found.Count>0?ElencoValori(found):null;
        if(parsed is null)
        {
            // v0.4.38 (design 20.D) · no «JSON» in the sentence: what the sensor sends, in words
            string why=names.Count>0&&valueKey.Length==0?FraseValori(found)
                :names.Count>0?"Il nome del valore scritto non c'è nel messaggio. "+FraseValori(found)
                :payload.Length>LiveTelemetryService.MaxPayloadBytes?"Il messaggio è troppo lungo: il programma non lo legge."
                :"Il programma non riesce a leggere un valore da questo messaggio.";
            return new ComeLetto(false,null,false,names,why){Valori=found,Riassunto=summary};
        }
        string value=Archivio.Decimale(decimal.ToInt64(Math.Round(parsed.Value.Value*1000m,0,MidpointRounding.AwayFromZero)));
        string clock=parsed.Value.Utc is null?"senza l'ora del sensore (varrà l'ora di arrivo)":"con l'ora del sensore";
        return new ComeLetto(true,value,parsed.Value.Utc is not null,names,"Verrebbe letto il valore "+value+", "+clock+"."){Valori=found,Riassunto=summary??NumeroInFrase(value)};
    }

    /// <summary>
    /// v0.4.38 (design 20.D) · Pure: the numeric and true/false values of a message that is an object, with their names (the same names as <see cref="NomiProposti"/>, at most 20) and
    /// their text for the person. The number is the one the rule of arrival would read (<see cref="LiveTelemetryService.Parse"/>): nothing is computed here.
    /// </summary>
    public static List<ValoreTrovato> ValoriTrovati(byte[] payload)
    {
        var list=new List<ValoreTrovato>();
        foreach(var (name,isNumber,raw) in Trovati(payload))
        {
            if(!isNumber){list.Add(new ValoreTrovato(name,raw=="true"?"sì":"no",false));continue;}
            var parsed=LiveTelemetryService.Parse(payload,name);
            string text=parsed is null?raw:Archivio.Decimale(decimal.ToInt64(Math.Round(parsed.Value.Value*1000m,0,MidpointRounding.AwayFromZero)));
            list.Add(new ValoreTrovato(name,NumeroInFrase(text),true));
        }
        return list;
    }

    /// <summary>Pure: the names (levels divided by a dot) of the numeric and true/false values of a JSON message; empty for anything else.</summary>
    public static List<string> NomiProposti(byte[] payload)=>Trovati(payload).Select(v=>v.Nome).ToList();

    private static List<(string Nome,bool Numero,string Grezzo)> Trovati(byte[] payload)
    {
        var list=new List<(string,bool,string)>();
        if(payload.Length is 0 or > LiveTelemetryService.MaxPayloadBytes)return list;
        try
        {
            string text=new UTF8Encoding(false,true).GetString(payload).Trim();
            if(text.Length==0||text[0]!='{')return list;
            using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=8});
            void Walk(JsonElement node,string prefix,int depth)
            {
                foreach(var p in node.EnumerateObject())
                {
                    if(list.Count>=20)return;
                    string name=prefix.Length==0?p.Name:prefix+"."+p.Name;
                    if(p.Value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                    {
                        try
                        {
                            LiveTelemetryService.ValueKey(name);
                            string raw=p.Value.ValueKind==JsonValueKind.Number?p.Value.GetRawText():p.Value.ValueKind==JsonValueKind.True?"true":"false";
                            list.Add((name,p.Value.ValueKind==JsonValueKind.Number,raw.Length>40?raw[..40]:raw));
                        }
                        catch(ArgumentException){/* not a name the program accepts */}
                    }
                    else if(p.Value.ValueKind==JsonValueKind.Object&&depth<4)Walk(p.Value,name,depth+1);
                }
            }
            Walk(doc.RootElement,"",0);
        }
        catch(Exception ex) when(ex is JsonException or DecoderFallbackException){list.Clear();}
        return list;
    }

    /// <summary>v0.4.37 (review SP-1) · Pure: the limit of a whole test of listening (connection, subscription and listening together): what is asked, never more than <see cref="TempoMassimoAscolto"/>.</summary>
    public static TimeSpan LimiteTotale(TimeSpan? chiesto)
    {
        var t=chiesto??TempoMassimoAscolto;
        return t>TempoMassimoAscolto?TempoMassimoAscolto:t<TimeSpan.Zero?TimeSpan.Zero:t;
    }

    /// <summary>v0.4.37 (review SP-1) · Pure: the limit of the connection inside a test: its own limit, never more than the whole test.</summary>
    public static TimeSpan LimiteCollegamento(TimeSpan totale)=>totale<TempoMassimoCollegamento?totale:TempoMassimoCollegamento;

    /// <summary>v0.4.37 (review SP-1) · Pure: what is left of the whole limit after the time already spent (never negative).</summary>
    public static TimeSpan TempoResiduo(TimeSpan totale,TimeSpan trascorso)=>trascorso>=totale?TimeSpan.Zero:totale-trascorso;

    /// <summary>The result of listening to an address.</summary>
    public sealed record EsitoAscolto(string Esito,string Frase,string? Contenuto,bool Ritenuto,ComeLetto? Letto)
    {
        /// <summary>v0.4.38 (design 20.H) · For a test that did not succeed: the short sentence shown first (null for a message that arrived).</summary>
        public string? Breve{get;init;}
        public const string Messaggio="messaggio",Nessuno="nessun_messaggio",NonCollegato="non_collegato";
    }

    /// <summary>
    /// «Prova» of the address: listens to the exact address for at most 30 seconds (it answers at once when a message arrives) with a temporary connection, subscribe only. The content shown is at most
    /// 200 characters made safe (<see cref="Archivio.ContenutoSicuro"/>). Nothing is written anywhere. «ct» is the request of the page: if the page leaves, the listening stops.
    /// </summary>
    public static async Task<EsitoAscolto> ProvaIndirizzo(PuntoDiRaccolta punto,string topic,string valueKey,CancellationToken ct,TimeSpan? maxListen=null)
    {
        // v0.4.37 (review SP-1) · ONE limit for the whole test, counted from here: connecting and subscribing use part of it, the listening only what is left
        var total=LimiteTotale(maxListen);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        using var client=new MqttClientFactory().CreateMqttClient();
        var got=new TaskCompletionSource<(byte[] Payload,bool Retained)>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ApplicationMessageReceivedAsync+=e=>
        {
            if(string.Equals(e.ApplicationMessage.Topic,topic,StringComparison.Ordinal))got.TrySetResult((e.ApplicationMessage.Payload.ToArray(),e.ApplicationMessage.Retain));
            return Task.CompletedTask;
        };
        try
        {
            using(var connect=CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connect.CancelAfter(LimiteCollegamento(total));
                await client.ConnectAsync(Opzioni(punto),connect.Token);
                var answer=await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f=>f.WithTopic(topic).WithAtLeastOnceQoS()).Build(),connect.Token);
                if(answer.Items.Any(i=>(int)i.ResultCode>=0x80))
                    return new EsitoAscolto(EsitoAscolto.NonCollegato,"Il punto di raccolta non permette di ascoltare questo indirizzo: controllare i permessi dell'utente del collegamento.",null,false,null){Breve=FraseBreveNonPermesso};
            }
            using var listen=CancellationTokenSource.CreateLinkedTokenSource(ct);
            listen.CancelAfter(TempoResiduo(total,watch.Elapsed));
            try
            {
                var m=await got.Task.WaitAsync(listen.Token);
                string content=Archivio.ContenutoSicuro(m.Payload);
                var read=Leggi(m.Payload,valueKey);
                return new EsitoAscolto(EsitoAscolto.Messaggio,FraseMessaggio(m.Retained,read),content,m.Retained,read);
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested)
            {
                return new EsitoAscolto(EsitoAscolto.Nessuno,"Nessun messaggio in "+((int)total.TotalSeconds).ToString(Inv)+" secondi su questo indirizzo: controllare che sia scritto esattamente come lo usa il sensore, e che il sensore trasmetta.",null,false,null){Breve=BreveNessuno((int)total.TotalSeconds,true)};
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)
        {
            string c=Categoria(ex);
            return new EsitoAscolto(EsitoAscolto.NonCollegato,FraseFallimento(ex,c,punto.Indirizzo),null,false,null){Breve=FraseBreveFallimento(ex,c,punto.Indirizzo)};
        }
        finally
        {
            try{if(client.IsConnected)await client.DisconnectAsync();}catch(Exception){/* closing */}
        }
    }

    /// <summary>v0.4.36 · The sentence of a message that was heard (the same for «Prova» and for each address of «Ascolta tutto»).</summary>
    public static string FraseMessaggio(bool retained,ComeLetto read)=>"È arrivato un messaggio"+(retained?" (era conservato dal punto di raccolta: potrebbe non essere recente)":"")+". "+read.Frase;

    /// <summary>
    /// v0.4.36 (design 18.4) · Pure: the kind of measure («co2», «temperatura», «umidita», «potenza», «energia») that the name of a value, or the last level of an address, lets one guess; null when
    /// it says nothing. Only a proposal for the form: a short table of whole words, never a rule of the data. The kinds are those of <see cref="ModificheConfigurazione.TipiDiMisura"/>.
    /// </summary>
    public static string? ProponiTipoDiMisura(string? nomeValore,string? indirizzo)
    {
        static string? Da(string text)
        {
            int cut=Math.Max(text.LastIndexOf('/'),text.LastIndexOf('.'));
            foreach(string word in text[(cut+1)..].ToLowerInvariant().Replace('₂','2').Split(new[]{'_','-',' '},StringSplitOptions.RemoveEmptyEntries))
            {
                if(word is "co2" or "eco2")return "co2";
                if(word.StartsWith("temp",StringComparison.Ordinal))return "temperatura";
                if(word.StartsWith("umid",StringComparison.Ordinal)||word.StartsWith("humid",StringComparison.Ordinal))return "umidita";
                if(word=="kwh")return "energia";
                if(word=="kw")return "potenza";
            }
            return null;
        }
        string name=(nomeValore??"").Trim();
        return name.Length>0?Da(name):Da((indirizzo??"").Trim());
    }

    /// <summary>The proposals for a message: for each name of a value found in it, and for the address alone (a message that is only a number).</summary>
    public static (string? PerIndirizzo,Dictionary<string,string> PerNome) Proposte(string indirizzo,IReadOnlyList<string> nomi)
    {
        var byName=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string n in nomi)if(ProponiTipoDiMisura(n,null) is string id)byName[n]=id;
        return (ProponiTipoDiMisura(null,indirizzo),byName);
    }

    /// <summary>v0.4.38 (design 20.B) · The word of a kind of measure inside a proposed name («CO₂», «Temperatura»…): the name of the list without its unit.</summary>
    public static string ParolaDelTipo(string id)
    {
        string name=ModificheConfigurazione.TipiDiMisura.FirstOrDefault(t=>t.Id==id&&t.Id!="altro")?.Nome??"";
        int cut=name.LastIndexOf(" (",StringComparison.Ordinal);
        return cut>0?name[..cut]:name;
    }

    /// <summary>
    /// v0.4.38 (design 20.B) · Pure: the name proposed for a sensor from its address and the name of its value: the word of the measure when the program recognises it, otherwise the name of
    /// the value, followed by the address; for a message that is only a number, the word of the measure (if the address says it) and the address, otherwise the address alone. At most 200
    /// characters (the limit of the file). Only a proposal: the person can change it, and a name typed by hand is never replaced.
    /// </summary>
    public static string ProponiNome(string? indirizzo,string? nomeValore)
    {
        string topic=(indirizzo??"").Trim(),value=(nomeValore??"").Trim();
        string? kind=ProponiTipoDiMisura(value.Length>0?value:null,topic);
        string what=kind is not null?ParolaDelTipo(kind):value;
        string name=what.Length==0?topic:topic.Length==0?what:what+" "+topic;
        return name.Length>200?name[..200].TrimEnd():name;
    }

    /// <summary>v0.4.38 (design 20.B) · The names proposed for a message: for each name of a value found in it, and for the address alone.</summary>
    public static (string PerIndirizzo,Dictionary<string,string> PerNome) NomiPerSensori(string indirizzo,IReadOnlyList<string> nomi)
    {
        var byName=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string n in nomi)byName[n]=ProponiNome(indirizzo,n);
        return (ProponiNome(indirizzo,null),byName);
    }

    /// <summary>v0.4.36 (design 18.4) · One address heard by «Ascolta tutto»: how many messages, the last one (at most 200 characters made safe) and how it would be read.</summary>
    public sealed record IndirizzoSentito(string Indirizzo,long Messaggi,string Contenuto,bool Ritenuto,ComeLetto Letto,string Frase);

    /// <summary>
    /// v0.4.36 (design 18.4) · Pure: what «Ascolta tutto» remembers while it listens. At most <see cref="MaxIndirizzi"/> different addresses (then it only says that there are more), system
    /// addresses («$…») and addresses the program would not accept for a sensor are ignored and counted, and of each address only the LAST message is kept (only its first bytes when it is
    /// longer than what the program reads). Nothing is written anywhere: the result lives in the answer only.
    /// </summary>
    public sealed class ElencoAscolto
    {
        public const int MaxIndirizzi=200;
        private sealed class Voce{public long N;public byte[] Testa=Array.Empty<byte>();public long Lunghezza;public bool Ritenuto;}
        private readonly object gate=new();
        private readonly Dictionary<string,Voce> items=new(StringComparer.Ordinal);
        private bool more;
        private long ignored;
        /// <summary>True when messages arrived on more addresses than the list keeps.</summary>
        public bool Altri{get{lock(gate)return more;}}
        /// <summary>How many messages were ignored because their address is a system one or not usable for a sensor.</summary>
        public long Ignorati{get{lock(gate)return ignored;}}
        public int Indirizzi{get{lock(gate)return items.Count;}}

        /// <summary>How many bytes of a message are worth keeping: all of it when the program would read it, otherwise only what is shown.</summary>
        public static int DaTenere(long length)=>length<=LiveTelemetryService.MaxPayloadBytes?(int)length:4*Archivio.MaxContenuto;

        /// <summary>A message arrived. «testa» is the message, or its first <see cref="DaTenere"/> bytes when it is longer than the program reads; «lunghezza» its whole length.</summary>
        public void Aggiungi(string? topic,byte[] testa,long lunghezza,bool ritenuto)
        {
            lock(gate)
            {
                if(string.IsNullOrEmpty(topic)||topic[0]=='$'||topic.Length>200){ignored++;return;}
                if(!items.TryGetValue(topic,out var v))
                {
                    // v0.4.37 (review SP-3) · first whether the address is usable at all, then the room in the list: an address that is not usable is never one of the «others»
                    try{LiveTelemetryService.Topic(topic);}
                    catch(ArgumentException){ignored++;return;}
                    if(items.Count>=MaxIndirizzi){more=true;return;}
                    items[topic]=v=new Voce();
                }
                v.N++;v.Testa=testa;v.Lunghezza=lunghezza;v.Ritenuto=ritenuto;
            }
        }

        /// <summary>The addresses heard, in alphabetical order, each with its last message and how it would be read.</summary>
        public List<IndirizzoSentito> Elenco()
        {
            lock(gate)
            {
                var list=new List<IndirizzoSentito>(items.Count);
                foreach(var (topic,v) in items.OrderBy(p=>p.Key,StringComparer.Ordinal))
                {
                    var read=v.Lunghezza>LiveTelemetryService.MaxPayloadBytes
                        ?new ComeLetto(false,null,false,Array.Empty<string>(),"Il messaggio è troppo lungo: il programma non lo legge.")
                        :Leggi(v.Testa,"");
                    list.Add(new IndirizzoSentito(topic,v.N,Archivio.ContenutoSicuro(v.Testa),v.Ritenuto,read,FraseMessaggio(v.Ritenuto,read)));
                }
                return list;
            }
        }
    }

    /// <summary>The result of «Ascolta tutto».</summary>
    public sealed record EsitoAscoltoTutto(string Esito,string Frase,IReadOnlyList<IndirizzoSentito> Indirizzi,bool Altri,long Ignorati)
    {
        /// <summary>v0.4.38 (design 20.H) · For a listening that did not succeed or heard nothing: the short sentence shown first (null when there is a list).</summary>
        public string? Breve{get;init;}
        public const string Elenco="elenco",Nessuno="nessun_messaggio",NonCollegato="non_collegato";
    }

    /// <summary>Pure: the sentence that sums up what «Ascolta tutto» heard.</summary>
    public static string FraseElenco(int addresses,bool more,int seconds)
    {
        string s=seconds.ToString(Inv);
        if(addresses==0)return "Nessun messaggio in "+s+" secondi: controllare che i sensori siano accesi e trasmettano a questo punto di raccolta. Un sensore che trasmette di rado può non essersi fatto sentire: si può riprovare.";
        string text=addresses==1?"In "+s+" secondi ha trasmesso 1 indirizzo: sceglierlo per usarlo come indirizzo del sensore."
            :"In "+s+" secondi hanno trasmesso "+addresses.ToString(Inv)+" indirizzi: sceglierne uno per usarlo come indirizzo del sensore.";
        return more?text+" Ce ne sono altri: l'elenco si ferma ai primi "+ElencoAscolto.MaxIndirizzi.ToString(Inv)+" indirizzi sentiti.":text;
    }

    /// <summary>
    /// v0.4.36 (design 18.4) · «Ascolta tutto per 30 secondi»: a temporary connection (random name, clean session) to the SAVED collection point, subscribed to every address, for the whole
    /// time; then the list of the addresses that transmitted. Nothing is written anywhere. «ct» is the request of the page: if the page leaves, the listening stops at once.
    /// </summary>
    public static async Task<EsitoAscoltoTutto> AscoltaTutto(PuntoDiRaccolta punto,CancellationToken ct,TimeSpan? maxListen=null)
    {
        var time=LimiteTotale(maxListen);   // v0.4.37 (review SP-1) · the whole test, connection included
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var heard=new ElencoAscolto();
        using var client=new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync+=e=>
        {
            var body=e.ApplicationMessage.Payload;
            int keep=ElencoAscolto.DaTenere(body.Length);
            heard.Aggiungi(e.ApplicationMessage.Topic,body.Slice(0,keep).ToArray(),body.Length,e.ApplicationMessage.Retain);
            return Task.CompletedTask;
        };
        try
        {
            using(var connect=CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connect.CancelAfter(LimiteCollegamento(time));
                await client.ConnectAsync(Opzioni(punto),connect.Token);
                var answer=await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f=>f.WithTopic("#").WithAtMostOnceQoS()).Build(),connect.Token);
                if(answer.Items.Any(i=>(int)i.ResultCode>=0x80))
                    return new EsitoAscoltoTutto(EsitoAscoltoTutto.NonCollegato,"Il punto di raccolta non permette di ascoltare tutti gli indirizzi: controllare i permessi dell'utente del collegamento, oppure scrivere l'indirizzo del sensore a mano e usare «Prova questo indirizzo».",Array.Empty<IndirizzoSentito>(),false,0){Breve=FraseBreveNonPermesso};
            }
            await Task.Delay(TempoResiduo(time,watch.Elapsed),ct);   // only what is left of the whole limit; the page left: OperationCanceledException, caught below and thrown again
            var list=heard.Elenco();
            return new EsitoAscoltoTutto(list.Count>0?EsitoAscoltoTutto.Elenco:EsitoAscoltoTutto.Nessuno,FraseElenco(list.Count,heard.Altri,(int)time.TotalSeconds),list,heard.Altri,heard.Ignorati)
                {Breve=list.Count>0?null:BreveNessuno((int)time.TotalSeconds,false)};
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)
        {
            string c=ex is OperationCanceledException?EsitoProva.TempoMassimo:Categoria(ex);
            return new EsitoAscoltoTutto(EsitoAscoltoTutto.NonCollegato,FraseFallimento(ex,c,punto.Indirizzo),Array.Empty<IndirizzoSentito>(),false,0){Breve=FraseBreveFallimento(ex,c,punto.Indirizzo)};
        }
        finally
        {
            try{if(client.IsConnected)await client.DisconnectAsync();}catch(Exception){/* closing */}
        }
    }
}
