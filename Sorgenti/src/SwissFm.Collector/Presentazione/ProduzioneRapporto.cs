using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Modelli;

namespace SwissFm.Collector.Presentazione;

/// <summary>A refusal to make a report on a snapshot: the HTTP status the page answers (400 it cannot be a snapshot, 409 it does not fit this archive as it is now) and ONE sentence.</summary>
public sealed class RifiutoRapportoException(int stato,string frase):Exception(frase)
{
    public int Stato{get;}=stato;
}

/// <summary>A report that was made: its snapshot, its identity «istantanea v2», the files (name, content) and the sentence of the command line.</summary>
public sealed record RapportoProdotto(Istantanea Istantanea,IdentitaIstantanea Identita,List<(string Nome,string Testo)> File,string Frase);

/// <summary>A <see cref="TimeProvider"/> that reads a function: the clock a caller already holds as «Func&lt;DateTime&gt;» (the routes), seen as a provider.</summary>
public sealed class OrologioDaFunzione(Func<DateTime> now):TimeProvider
{
    public override DateTimeOffset GetUtcNow()=>new(DateTime.SpecifyKind(now(),DateTimeKind.Utc));
}

/// <summary>
/// v0.4.43.1 (design 26.1, 26.2) · THE way a report is made, for the zip of the page, the command line and the checks: ONE snapshot (new, taken at the instant of the clock given; or the one given),
/// the refusals when a given snapshot (or identity) does not fit, the second attempt when a model file or the configuration changes while a NEW snapshot is being used. The clock is read here, once,
/// from the <see cref="TimeProvider"/> the caller holds; nothing below reads the system clock.
/// </summary>
public static class ProduzioneRapporto
{
    /// <param name="data">A snapshot given from outside (the text form of 0.4.43): checked against the archive as it is now; never adapted.</param>
    /// <param name="attesa">The identity «istantanea v2» of an earlier report, if the caller has it: besides the checks of the snapshot, the data, the algorithms and the period must be the same.</param>
    /// <param name="tentativi">How many times a NEW snapshot may be taken when the configuration or a model file changes during the report (the zip: 2, the command line: 1).</param>
    public static RapportoProdotto Produci(Configurazione config,Archivio archive,string etichetta,DateTime primo,DateTime ultimo,TimeZoneInfo tz,TimeProvider time,
        Istantanea? data,IdentitaIstantanea? attesa,RegistroModelli registro,int tentativi,CancellationToken ct=default)
    {
        var (da,a)=Rapporto.Giorni(tz,primo,ultimo);
        if(attesa is not null)
        {
            var fromIdentity=Istantanea.Analizza(attesa.TestoIstantanea,out var why);
            if(fromIdentity is null)throw new RifiutoRapportoException(400,why??"L'istantanea dell'identità non è leggibile.");
            if(data is not null&&data!=fromIdentity)throw new RifiutoRapportoException(400,"L'istantanea data e quella scritta nell'identità non sono la stessa.");
            data=fromIdentity;
        }
        for(int attempt=1;;attempt++)
        {
            Istantanea snap;
            if(data is not null)
            {
                var refusal=archive.Controlla(data,time.UtcAlSecondo(),ImprontaRapporto.Configurazione(config),ImprontaRapporto.ModelliDa(config,registro));
                if(refusal is not null)throw new RifiutoRapportoException(refusal.Stato,refusal.Frase);
                snap=data;
            }
            else snap=Rapporto.FissaCon(config,archive,time.UtcAlSecondo(),registro);
            try
            {
                var identity=IdentitaIstantanea.Costruisci(config,archive,registro,snap,primo,ultimo,da,a,time is OrologioDiProva);
                if(attesa is not null&&attesa.Differenze(identity) is { Count: > 0 } why)
                    throw new RifiutoRapportoException(409,"Lo stesso rapporto non si può rifare uguale: "+string.Join("; ",why)+". Fare un rapporto nuovo.");
                var (files,sentence,id)=Rapporto.GeneraConIdentita(config,archive,etichetta,primo,ultimo,tz,snap,registro,ct,identity);
                return new RapportoProdotto(snap,id,files,sentence);
            }
            catch(IstantaneaCambiataException)
            {
                if(data is not null)throw;   // a snapshot GIVEN is never adapted
                if(attempt<tentativi)continue;
                if(tentativi>1)throw new IstantaneaCambiataException("Un file di modello o la configurazione dei sensori è cambiato mentre si faceva il rapporto, e anche al secondo tentativo: il rapporto non è stato scritto. Riprovare fra qualche istante.");
                throw;
            }
        }
    }

    /// <summary>Writes the files of a report and its «istantanea.json» in a folder (created if it is not there); returns the sentence of the command line.</summary>
    public static string Scrivi(RapportoProdotto r,string folder)
    {
        Directory.CreateDirectory(folder);
        var utf8=new System.Text.UTF8Encoding(false);
        foreach(var (name,text) in r.File)File.WriteAllText(Path.Combine(folder,name),text,utf8);
        File.WriteAllText(Path.Combine(folder,"istantanea.json"),r.Identita.Json(),utf8);
        return r.Frase;
    }
}
