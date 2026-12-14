using System.Globalization;

namespace SwissFm.Collector.ArchivioDati;

/// <summary>
/// v0.4.43 (design 25.2, G00-C05, G02-C08, E11) · The SNAPSHOT of a report: one instant, one cut of the archive and the fingerprint of what the report depends on besides the readings.
/// «AdessoUtc» is the only «now» of the whole report; «UltimoIdLetture» and «UltimoIdScarti» are the highest row ids of the readings and of the discards at that moment (every read of the
/// report adds «id ≤ cut»); «MinimoIdScarti» is the lowest id of the register of discards at that moment (0: it was empty): the register is pruned from the bottom, so a higher minimum
/// later means that discards the report counted are gone; «ImprontaConfigurazione» and «ImprontaModelli» are the first 16 hexadecimal characters of the SHA-256 of the part of the
/// configuration that enters a report and of the model files used (corrections after the audit, SP-1).
/// Text form: «archivio_id:id_letture:id_scarti:minimo_scarti:impronta_configurazione:impronta_modelli@aaaa-mm-ggThh:mm:ssZ» (the archive id is a GUID: it holds neither «:» nor «@»).
/// </summary>
public sealed record Istantanea(string ArchivioId,long UltimoIdLetture,long UltimoIdScarti,long MinimoIdScarti,string ImprontaConfigurazione,string ImprontaModelli,DateTime AdessoUtc)
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    /// <summary>The text form (the one written in the report and accepted back as a parameter).</summary>
    public string Testo=>ArchivioId+":"+UltimoIdLetture.ToString(Inv)+":"+UltimoIdScarti.ToString(Inv)+":"+MinimoIdScarti.ToString(Inv)+":"+ImprontaConfigurazione+":"+ImprontaModelli+"@"+AdessoUtc.ToString(Archivio.Iso,Inv);

    private static bool Esadecimale(string s)=>s.Length==16&&s.All(ch=>ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Reads the text form. On a problem: null and ONE sentence (never an exception).</summary>
    public static Istantanea? Analizza(string? text,out string? errore)
    {
        errore=null;
        const string Forma="L'istantanea deve avere la forma identificativo:numero:numero:numero:impronta:impronta@aaaa-mm-ggThh:mm:ssZ, come quella scritta nella riga «# Istantanea» di un rapporto.";
        if(string.IsNullOrWhiteSpace(text)||text.Length>2000){errore=Forma;return null;}
        text=text.Trim();
        if(text.StartsWith("# Istantanea:",StringComparison.Ordinal))text=text[13..].TrimStart();   // the whole line of a report may be pasted
        int space=text.IndexOf(' ');
        if(space>0)text=text[..space];   // ... with the explanation that follows the text
        if(text.Length>300){errore=Forma;return null;}
        int at=text.IndexOf('@');
        if(at<=0){errore=Forma;return null;}
        var parts=text[..at].Split(':');
        if(parts.Length!=6||parts[0].Length==0||parts[0].Length>64||parts[0].Any(ch=>!(char.IsAsciiLetterOrDigit(ch)||ch=='-'))){errore=Forma;return null;}
        if(!long.TryParse(parts[1],NumberStyles.None,Inv,out long reads)||!long.TryParse(parts[2],NumberStyles.None,Inv,out long discards)||!long.TryParse(parts[3],NumberStyles.None,Inv,out long minimum)){errore=Forma;return null;}
        if(!Esadecimale(parts[4])||!Esadecimale(parts[5])){errore=Forma;return null;}
        if(!DateTime.TryParseExact(text[(at+1)..],Archivio.Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var now)){errore=Forma;return null;}
        return new Istantanea(parts[0],reads,discards,minimum,parts[4],parts[5],DateTime.SpecifyKind(now,DateTimeKind.Utc));
    }
}
