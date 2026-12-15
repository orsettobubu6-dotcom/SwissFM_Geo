using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Modelli;
using System.Text;
using System.Text.Json.Nodes;

namespace SwissFm.Collector.Impostazioni;

/// <summary>v0.4.35 · The outcome of a change asked from the page. «Errore» is the sentence of the validation of the file, word for word; «Frase» the same without the name of the field (for the form); «Campo» the field of the form.</summary>
/// <summary>v0.4.43.3 correction cycle 1 (H-8) · The configuration in force and the fingerprint of the file, both taken INSIDE the critical section of the write: the answer of a write shows a pair that belongs together, even when another change follows a moment later.</summary>
public sealed record FotografiaConfigurazione(Configurazione Config,string Impronta);

public sealed record EsitoModifica(bool Riuscita,int Stato,string? Errore,string? Campo,string? Frase,IReadOnlyList<string> Errori,bool Conflitto=false,FotografiaConfigurazione? Dopo=null)
{
    public static EsitoModifica Ok=>new(true,200,null,null,null,Array.Empty<string>());
    /// <summary>v0.4.43.3 (RR-27) · The precondition of the page did not hold: the configuration on the program is not the one the page read (409 with a sentence; the route adds the configuration as it is now).</summary>
    public static EsitoModifica ConflittoDiConfigurazione=>new(false,409,FraseConflitto,null,FraseConflitto,new[]{FraseConflitto},true);
    public const string FraseConflitto="La configurazione sul programma è cambiata dopo che questa pagina l'ha letta (da un'altra pagina o a mano nel file): non è stato cambiato nulla. Ricaricare la configurazione, oppure salvare lo stesso per sovrascrivere.";
    public static EsitoModifica No(int status,string sentence,string? field=null,string? text=null,IReadOnlyList<string>? all=null)=>new(false,status,sentence,field,text??sentence,all??new[]{sentence});
}

/// <summary>
/// v0.4.35 (design 16.5, 16.7) · The configuration that is in force NOW, and the only place that changes it: from the page (<see cref="Modifica"/>) or because the file was changed by hand
/// (<see cref="Ricarica"/>, called every 2 seconds by the service: the date of modification is looked at, no FileSystemWatcher). Whatever changes it, the same validation as the file runs
/// on the WHOLE resulting configuration first; an invalid one is never written and, when it comes from a hand edit, never applied (the previous one stays in force and the page shows the sentence).
/// A change of «ascolto» needs a restart: it is said with a sentence. Everything is under one lock: two changes never mix.
/// </summary>
public sealed class ConfigurazioneViva
{
    private readonly object gate=new();
    private ILogger? log;
    private readonly Archivio? archive;
    private Configurazione current;
    private RegistroModelli? models;
    private (long Ticks,long Length)? seen;          // the date and size of the file read last (applied or refused)
    private string? fileWarning;
    private TaskCompletionSource changed=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long version;
    public const string FrasePrefisso="Il file di configurazione fatto a mano non è valido e non è stato toccato: ";

    public string Percorso{get;}
    public string Cartella{get;}
    /// <summary>The listening address the program was started with: Kestrel keeps it until the next start.</summary>
    public Ascolto AscoltoAvviato{get;}
    public Func<DateTime> Orologio{get;set;}=()=>TimeProvider.System.Utc();   // v0.4.43.1: replaced by the TimeProvider of the program (constructor) or by the checks
    /// <summary>The logger of the program, set once it exists (the configuration is read before the host is built).</summary>
    public ILogger? Log{set{log=value;lock(gate)models=new RegistroModelli(current.ElencoModelli,value);}}   // the registry is made again with the logger: the files of the models are read (and said so) at start

    public ConfigurazioneViva(string path,Configurazione initial,Archivio? archive,ILogger? log,TimeProvider? time)
        :this(path,initial,archive,log)
    {
        if(time is not null)Orologio=()=>time.Utc();
    }
    public ConfigurazioneViva(string path,Configurazione initial,Archivio? archive,ILogger? log)
    {
        Percorso=Path.GetFullPath(path);Cartella=Path.GetDirectoryName(Percorso)??".";
        current=initial;AscoltoAvviato=initial.Ascolto;this.archive=archive;this.log=log;
        seen=Impronta();
        models=new RegistroModelli(initial.ElencoModelli,log);
    }

    public Configurazione Corrente=>Volatile.Read(ref current);
    public RegistroModelli Modelli{get{lock(gate)return models!;}}
    /// <summary>The sentence of a hand-edited file that is not valid (null: the file is fine or there is none).</summary>
    public string? AvvisoFile{get{lock(gate)return fileWarning;}}
    /// <summary>The sentence when the file asks for another listening address than the one in use (null: none).</summary>
    public string? AvvisoRiavvio
    {
        get
        {
            var c=Corrente;
            return c.Ascolto==AscoltoAvviato?null
                :"Il cambio dell'ascolto (indirizzo, porta o chiave della pagina) vale solo dopo aver chiuso e riaperto il programma: per ora la pagina resta come prima.";
        }
    }
    public long Versione=>Interlocked.Read(ref version);
    /// <summary>
    /// v0.4.43.3 (RR-27) · The fingerprint of the configuration FILE as it is now (SHA-256 of its text, first 32 hex characters; «vuota» for a file that does not exist yet). It is given with the reading
    /// of the configuration and may be sent back (header «X-Impronta-Configurazione») with a write: a write that carries it is refused with 409 when the file is no longer the one that was read.
    /// A write WITHOUT it works exactly as before. It is a protection against a lost update (a second page, a hand edit), not a security feature.
    /// </summary>
    public string ImprontaConfigurazione()
    {
        lock(gate)
        {
            string? text=null;
            try{if(File.Exists(Percorso))text=File.ReadAllText(Percorso);}
            catch(IOException){/* unreadable: treated as empty; a write says why it cannot go on */}
            return ImprontaDi(text);
        }
    }
    /// <summary>The fingerprint of a text of the configuration (null or missing file: «vuota»).</summary>
    public static string ImprontaDi(string? text)
        =>text is null?"vuota":Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();
    /// <summary>A task that ends when the configuration changes (a new one after each change): the receiving service waits on it instead of waiting the whole pause.</summary>
    public Task ProssimoCambio{get{lock(gate)return changed.Task;}}

    private (long,long)? Impronta()
    {
        try{var f=new FileInfo(Percorso);return f.Exists?(f.LastWriteTimeUtc.Ticks,f.Length):null;}
        catch(IOException){return null;}
    }

    private void Imposta(Configurazione c)
    {
        var old=current;
        Volatile.Write(ref current,c);
        if(!SwissFm.Collector.Impostazioni.ConfigurazioneViva.StessiModelli(old.ElencoModelli,c.ElencoModelli))models=new RegistroModelli(c.ElencoModelli,log);
        archive?.ImpostaSensori(c.Sensori);
        if(archive is not null)archive.ConservazioneRicevuteGiorni=c.ConservazioneRicevuteGiorni;   // R0 REV11 · in force at once, like the sensors
        Interlocked.Increment(ref version);
        var done=changed;changed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        done.TrySetResult();
    }
    internal static bool StessiModelli(IReadOnlyList<Modello> a,IReadOnlyList<Modello> b)
        =>a.Count==b.Count&&a.Zip(b).All(p=>p.First.Codice==p.Second.Codice&&p.First.File==p.Second.File&&p.First.Colonna==p.Second.Colonna&&p.First.Legale==p.Second.Legale
            &&p.First.Sensori.SequenceEqual(p.Second.Sensori)&&p.First.Nome==p.Second.Nome);

    /// <summary>All the sentences that make a text of the configuration unusable (the validation of the file, then the two consents to clear text); empty when it is fine.</summary>
    public static (Configurazione? Config,List<string> Errori) Valida(string text,string folder)
    {
        var (cfg,errors)=LettoreConfigurazione.Analizza(text,new List<string>(),folder);
        if(cfg is null)return (null,errors);
        var consents=LettoreConfigurazione.ControllaConsensi(cfg);
        return consents.Count>0?(null,consents):(cfg,new List<string>());
    }

    /// <summary>The file is read again if its date or size changed (design 16.7). True if a new configuration is now in force.</summary>
    public bool Ricarica()
    {
        lock(gate)
        {
            var stamp=Impronta();
            if(stamp is null)
            {
                if(seen is not null)
                {
                    seen=null;
                    fileWarning="Il file di configurazione non c'è più: resta in vigore la configurazione di prima. Salvando un cambiamento dalla pagina il file viene scritto di nuovo.";
                    log?.LogWarning("The configuration file is gone: the previous configuration stays in force");
                }
                return false;
            }
            if(seen==stamp)return false;
            string text;
            try{text=File.ReadAllText(Percorso);}
            catch(IOException){return false;}   // being written by an editor: tried again in two seconds
            seen=stamp;
            var (cfg,errors)=Valida(text,Cartella);
            if(cfg is null)
            {
                fileWarning=errors[0]+(errors.Count>1?" (e altri "+(errors.Count-1).ToString(System.Globalization.CultureInfo.InvariantCulture)+" problemi)":"");
                log?.LogWarning("The configuration file is not valid: the previous configuration stays in force ({Count} problem(s))",errors.Count);
                return false;
            }
            fileWarning=null;
            Imposta(cfg);
            log?.LogInformation("The configuration file changed and was read again: {Count} sensor(s)",cfg.Sensori.Count);
            try{archive?.RegistraModifica(ModificheConfigurazione.TestoFileCambiatoAMano+" ("+cfg.Sensori.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)+(cfg.Sensori.Count==1?" sensore)":" sensori)"),Orologio());}
            catch(Exception ex){log?.LogError("The change could not be written in the register of the changes ({Reason})",ex.Message);}
            return true;
        }
    }

    /// <summary>v0.4.38 (design 20.3) · One line in the register of the changes for something the page changed that is NOT in the configuration file (the automatic start). Never a path, a password or a key.</summary>
    public void Annota(string what)
    {
        log?.LogInformation("Changed from the page: {What}",what);
        try{archive?.RegistraModifica(what,Orologio());}
        catch(Exception ex){log?.LogError("The change could not be written in the register of the changes ({Reason})",ex.Message);}
    }

    /// <summary>
    /// A change from the page. «apply» changes the JSON tree of the file and returns the line for the register; «position» tells the 1-based place of the sensor that is being changed (to find the
    /// field of the form a sentence is about). The whole resulting configuration is validated BEFORE anything is written; the previous file is copied (dated) first; the new one is written aside
    /// and swapped in; one line goes in the register of the changes; the new configuration is in force at once.
    /// </summary>
    /// <remarks>v0.4.38 (design 20.1) · «map», when given, finds the field of the form for a sentence of the validation instead of <see cref="ModificheConfigurazione.Associa"/> (several sensors added together).
    /// v0.4.43.3 (RR-27) · «impronta», when given, is the fingerprint of the file the page read (<see cref="ImprontaConfigurazione"/>): if the file is not that one any more nothing is changed and the answer is
    /// <see cref="EsitoModifica.ConflittoDiConfigurazione"/>. Null (the older clients, the other routes): no precondition, the behaviour of before.</remarks>
    public EsitoModifica Modifica(Func<JsonObject,string> apply,Func<JsonObject,int?>? position=null,Func<JsonObject,string,(string? Campo,string Testo)>? map=null,string? impronta=null)
    {
        lock(gate)
        {
            string? oldText=null;
            bool existed=File.Exists(Percorso);
            JsonObject root;
            if(existed)
            {
                try{oldText=File.ReadAllText(Percorso);}
                catch(IOException ex){return EsitoModifica.No(500,"Il file di configurazione non si può leggere ("+ex.Message+"): non è stato cambiato nulla.");}
                // A file that is broken (a hand edit) is never overwritten: the page asks to correct it first.
                var (now,nowErrors)=Valida(oldText,Cartella);
                if(now is null)return EsitoModifica.No(409,FrasePrefisso+nowErrors[0]+" Correggerlo con il Blocco note, oppure rimettere una copia della cartella «copie», e poi riprovare.");
                root=ModificheConfigurazione.Albero(oldText)??throw new InvalidOperationException("The file was valid a moment ago.");
            }
            else root=ModificheConfigurazione.Scheletro();
            if(impronta is not null&&!string.Equals(impronta,ImprontaDi(oldText),StringComparison.Ordinal))return EsitoModifica.ConflittoDiConfigurazione with{Dopo=new FotografiaConfigurazione(current,ImprontaDi(oldText))};   // v0.4.43.3 (RR-27): checked under the same lock as the write; H-8: the configuration and fingerprint shown with the conflict are those of this same moment

            string what;int? place;
            try{what=apply(root);place=position?.Invoke(root);}
            catch(ModificaNonValida m){return EsitoModifica.No(400,m.Message,m.Campo,m.Message);}

            string text=ModificheConfigurazione.Testo(root);
            var (cfg,errors)=Valida(text,Cartella);
            if(cfg is null)
            {
                var (field,sentence)=map is not null?map(root,errors[0]):ModificheConfigurazione.Associa(errors[0],place);
                return EsitoModifica.No(400,errors[0],field,sentence,errors);
            }

            // write: a dated copy of what is there, then the new file aside and swapped in
            Directory.CreateDirectory(Cartella);
            if(existed)
            {
                string copies=Path.Combine(Cartella,"copie");
                Directory.CreateDirectory(copies);
                File.WriteAllText(Path.Combine(copies,ModificheConfigurazione.NomeCopia(Percorso,Orologio())),oldText!,new UTF8Encoding(false));
                ModificheConfigurazione.PotaCopie(copies,Percorso);
            }
            string temp=Path.Combine(Cartella,Path.GetFileName(Percorso)+"."+Guid.NewGuid().ToString("N")[..8]+".tmp");
            try
            {
                File.WriteAllText(temp,text,new UTF8Encoding(false));
                File.Move(temp,Percorso,true);
            }
            catch(Exception ex)
            {
                try{File.Delete(temp);}catch(Exception){/* nothing to clean */}
                return EsitoModifica.No(500,"Il file di configurazione non si può scrivere ("+ex.Message+"): non è stato cambiato nulla.");
            }
            seen=Impronta();
            fileWarning=null;
            Imposta(cfg);
            log?.LogInformation("Configuration changed from the page: {What}",what);
            try{archive?.RegistraModifica(what,Orologio());}
            catch(Exception ex){log?.LogError("The change could not be written in the register of the changes ({Reason})",ex.Message);}
            return EsitoModifica.Ok with{Dopo=new FotografiaConfigurazione(cfg,ImprontaDi(text))};   // H-8: taken here, under the lock (the file now holds exactly «text»)
        }
    }
}

/// <summary>v0.4.35 · Reads the file again when it changes, every 2 seconds (the date of modification: no FileSystemWatcher, which is fragile on network and synchronised folders).</summary>
public sealed class ServizioConfigurazione(ConfigurazioneViva viva,ILogger<ServizioConfigurazione> log):BackgroundService
{
    public static readonly TimeSpan Ogni=TimeSpan.FromSeconds(2);
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer=new PeriodicTimer(Ogni);
        try
        {
            while(await timer.WaitForNextTickAsync(stoppingToken))
            {
                try{viva.Ricarica();}
                catch(Exception ex){log.LogError("The configuration file could not be checked ({Reason})",ex.Message);}
            }
        }
        catch(OperationCanceledException){/* stopping */}
    }
}
