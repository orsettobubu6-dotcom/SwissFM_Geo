using SwissFm.Analisi;
using System.Globalization;

namespace SwissFm.Collector.Modelli;

// v0.4.33 · The models declared in the configuration, read from their files at start and again on a request only if the file changed
// (date of modification or size). A file that is no longer valid gives a sentence, never old numbers.
public sealed class RegistroModelli
{
    private sealed class Voce{public ModelloOrario? Modello;public string? Errore;public DateTime Modificato;public long Dimensione;public bool Esiste;public string Impronta="assente";public long Cambi;}
    private readonly object gate=new();
    private readonly Dictionary<string,Voce> cache=new(StringComparer.Ordinal);
    private readonly ILogger? log;
    public IReadOnlyList<Modello> Modelli{get;}

    public RegistroModelli(IReadOnlyList<Modello> modelli,ILogger? log)
    {
        Modelli=modelli;this.log=log;
        foreach(var m in modelli)Ottieni(m);   // read at start
    }

    public Modello? Trova(string code)=>Modelli.FirstOrDefault(m=>m.Codice==code);

    /// <summary>
    /// v0.4.43 (cycle 2, N-5) · The fingerprint of the content of the file of this entry: the SHA-256 (hex) of the bytes that were READ to make the model (the file is read once and those bytes are
    /// hashed), or «assente», «illeggibile» or «troppo grande». It is the content the numbers of a report really come from.
    /// </summary>
    public string ImprontaDi(Modello m){Ottieni(m);lock(gate)return cache[m.Codice].Impronta;}

    /// <summary>How many times a model file was read with a DIFFERENT content than the time before (all entries together): a report that sees it grow while it is made has mixed two contents (A, then B, then A again).</summary>
    public long Cambi(){lock(gate)return cache.Values.Sum(v=>v.Cambi);}

    /// <summary>The model of this entry: from the cache if its file did not change, otherwise read again.</summary>
    public (ModelloOrario? Modello,string? Errore) Ottieni(Modello m)
    {
        lock(gate)
        {
            // A model absent at startup is disabled until strict configuration reload/restart.
            // Do not guess its format if the file appears later.
            if(m.AssenteAllAvvio)
            {
                if(!cache.TryGetValue(m.Codice,out var disabled))
                {
                    disabled=new Voce{Errore="Modello assente all’avvio: ricaricare la configurazione validata.",Impronta="assente-all-avvio"};
                    cache[m.Codice]=disabled;
                }
                return (null,disabled.Errore);
            }
            var info=new FileInfo(m.File);
            bool exists=info.Exists;
            DateTime mtime=exists?info.LastWriteTimeUtc:default;long size=exists?info.Length:0;
            if(cache.TryGetValue(m.Codice,out var old)&&old.Esiste==exists&&old.Modificato==mtime&&old.Dimensione==size)return (old.Modello,old.Errore);
            ModelloOrario? model=null;string? sentence;string fingerprint;
            if(!exists){sentence="Il file del modello non c'è più.";fingerprint="assente";}
            else
            {
                var (bytes,readError)=LettoreModello.LeggiByte(m.File);   // read ONCE: the fingerprint is the hash of these bytes, and the model is made from them
                if(bytes is null){sentence=readError;fingerprint=readError!.Contains("troppo grande")?"troppo grande":"illeggibile";}
                else{fingerprint=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();(model,_,sentence,_,_)=LettoreModello.CaricaDaByte(bytes,m.Colonna,m.Legale);}
            }
            // v0.4.34 (minacce B2) · the answer for the page has no names of columns and no name of file; the complete sentence goes to the log below
            string? error=model is null?"Il file di questo modello non si può usare: "+LettoreModello.SenzaDettaglio(sentence):null;
            long changes=cache.TryGetValue(m.Codice,out var before)?before.Cambi+(before.Impronta!=fingerprint?1:0):0;
            cache[m.Codice]=new Voce{Modello=model,Errore=error,Modificato=mtime,Dimensione=size,Esiste=exists,Impronta=fingerprint,Cambi=changes};
            if(model is not null)log?.LogInformation("Model {Code} read from its file ({Hours} hours)",m.Codice,model.Ore.ToString(CultureInfo.InvariantCulture));
            else log?.LogWarning("Model {Code} cannot be used: {Reason}",m.Codice,sentence);
            return (model,error);
        }
    }
}
