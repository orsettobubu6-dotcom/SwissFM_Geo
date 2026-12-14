using SwissFm.Analisi;
using System.Globalization;
using System.Text;

namespace SwissFm.Collector.Modelli;

// v0.4.33 · Reading of the FILE of a model (the library SwissFm.Analisi gets rows already read: it does no I/O). Format of CityEnergyAnalyst
// (outputs/data/demand/<building>.csv): a header line with «DATE» and energy columns in kWh per hour (E_sys_kWh, QH_sys_kWh…); capital or small letters.
// The simple sample format «timestamp;…» is accepted too. Separator «,» or «;» (the one more frequent in the header). Numbers with a point.
public static class LettoreModello
{
    public const long MaxByte=20L*1024*1024;
    /// <summary>The marker that starts the list of the columns found: the log and the check at start print it, the answers of the page never do (<see cref="SenzaDettaglio"/>).</summary>
    public const string ColonneTrovate=" Colonne trovate: ";

    /// <summary>
    /// v0.4.34 (minacce B2) · The sentence for the HTTP answers: the same as in the log WITHOUT the names of the columns found in the file (they are the first row of a
    /// file that may not be the model any more), without the name of the column asked and without the text of a system error. The complete sentence stays in the log of the program and in the check at start.
    /// </summary>
    public static string SenzaDettaglio(string? frase)
    {
        if(frase is null)return "";
        int i=frase.IndexOf(ColonneTrovate,StringComparison.Ordinal);
        string s=i<0?frase:frase[..i];
        s=System.Text.RegularExpressions.Regex.Replace(s,@"la colonna «[^»]*»","la colonna indicata nella configurazione");   // no name of column: it is typed in the configuration
        s=System.Text.RegularExpressions.Regex.Replace(s,@" \([^)]*\)","");                                                // no text of a system error (it may hold a path)
        return s;
    }

    /// <summary>The names of the columns of the header (trimmed, without quotes), or null if the file has no readable header.</summary>
    private static (string[]? Header,char Separator,string[] Lines) Righe(string text)
    {
        var lines=text.TrimStart('﻿').Split('\n').Select(l=>l.TrimEnd('\r')).ToArray();
        int first=Array.FindIndex(lines,l=>l.Trim().Length>0);
        if(first<0)return (null,',',lines);
        string h=lines[first];
        int semi=h.Count(c=>c==';'),comma=h.Count(c=>c==',');
        if(semi==0&&comma==0)return (null,',',lines);
        char sep=semi>comma?';':',';
        return (Celle(h,sep),sep,lines.Skip(first+1).ToArray());
    }
    private static string[] Celle(string line,char sep)=>line.Split(sep).Select(c=>c.Trim().Trim('"').Trim()).ToArray();

    /// <summary>
    /// Reads and checks a model file. «Dove» tells which field of the configuration the problem belongs to: "file" or "colonna".
    /// </summary>
    public static (ModelloOrario? Modello,string? Dove,string? Frase) Carica(string path,string colonna,bool legale)
    {
        var r=CaricaConFormato(path,colonna,legale);
        return (r.Modello,r.Dove,r.Frase);
    }

    /// <summary>
    /// v0.4.40 (design 22.2) · The same reading, which also says the format recognised FROM THE FILE: a time column called «Date/Time» is the hourly CSV of EnergyPlus / OpenStudio
    /// (rules in <see cref="ModelloEnergyPlus"/>: end of the interval moved to its start, unit of the column converted to kWh, the year ignored); anything else is read as before
    /// (CityEnergyAnalyst, or the simple sample format), by the same code.
    /// </summary>
    public static (ModelloOrario? Modello,string? Dove,string? Frase,string Formato,string? Unita) CaricaConFormato(string path,string colonna,bool legale)
    {
        var (bytes,sentence)=LeggiByte(path);
        return bytes is null?(null,"file",sentence,ModelloEnergyPlus.FormatoCea,null):CaricaDaByte(bytes,colonna,legale);
    }

    /// <summary>
    /// v0.4.43 (cycle 2, N-5) · The file read ONCE: its bytes, or the sentence of why it cannot be used (missing, too big, not readable). The caller hashes THESE bytes and gives them to
    /// <see cref="CaricaDaByte"/>, so the fingerprint of a model is the one of the content that was really used.
    /// </summary>
    public static (byte[]? Bytes,string? Frase) LeggiByte(string path)
    {
        FileInfo info;
        try{info=new FileInfo(path);}
        catch(Exception ex){return (null,"Il file del modello non si può aprire ("+ex.Message+").");}
        if(!info.Exists)return (null,"Il file del modello non esiste.");
        if(info.Length>MaxByte)return (null,"Il file del modello è troppo grande: al massimo 20 MiB.");
        try
        {
            var bytes=File.ReadAllBytes(path);
            return bytes.LongLength>MaxByte?(null,"Il file del modello è troppo grande: al massimo 20 MiB."):(bytes,null);
        }
        catch(Exception ex){return (null,"Il file del modello non si può leggere ("+ex.Message+").");}
    }

    /// <summary>The same reading as <see cref="CaricaConFormato(string,string,bool)"/> from bytes already read.</summary>
    public static (ModelloOrario? Modello,string? Dove,string? Frase,string Formato,string? Unita) CaricaDaByte(byte[] bytes,string colonna,bool legale)
    {
        string text=new UTF8Encoding(false).GetString(bytes);
        var (header,sep,body)=Righe(text);
        if(header is not null&&ModelloEnergyPlus.Riconosce(header))return EnergyPlus(header,sep,body,colonna,legale);
        var (m,where,sentence)=CaricaCea(text,colonna,legale);
        return (m,where,sentence,ModelloEnergyPlus.FormatoCea,null);
    }
    private static (ModelloOrario? Modello,string? Dove,string? Frase,string Formato,string? Unita) EnergyPlus(string[] header,char sep,string[] body,string colonna,bool legale)
    {
        const string F=ModelloEnergyPlus.Formato;
        int dateAt=Array.FindIndex(header,c=>c.Equals(ModelloEnergyPlus.ColonnaTempo,StringComparison.OrdinalIgnoreCase));
        int valueAt=Array.FindIndex(header,c=>c.Equals(colonna,StringComparison.OrdinalIgnoreCase));
        if(valueAt<0)valueAt=Array.FindIndex(header,c=>ModelloEnergyPlus.StessaColonna(c,colonna));
        if(valueAt<0||valueAt==dateAt)
            return (null,"colonna","Nel file del modello (formato di EnergyPlus) non c'è la colonna «"+colonna+"»."+ColonneTrovate+string.Join(", ",header.Where(c=>c.Length>0).Take(30))+".",F,null);
        var unit=ModelloEnergyPlus.Unita(header[valueAt]);
        if(unit is null)
            return (null,"colonna","Nel file del modello (formato di EnergyPlus) la colonna «"+colonna+"» non dice la sua unità: nel nome serve [J], [kJ], [MJ], [GJ], [Wh], [kWh] o [MWh]."+ColonneTrovate+string.Join(", ",header.Where(c=>c.Length>0).Take(30))+".",F,null);
        var rows=new List<(string,string)>();
        foreach(string line in body)
        {
            if(line.Trim().Length==0)continue;
            var cells=Celle(line,sep);
            rows.Add((dateAt<cells.Length?cells[dateAt]:"",valueAt<cells.Length?cells[valueAt]:""));
        }
        var (model,reason,_,_)=ModelloOrario.Costruisci(ModelloEnergyPlus.Righe(rows,unit.Value.Fattore),legale);
        return model is null?(null,"file",reason,F,unit.Value.Unita):(model,null,null,F,unit.Value.Unita);
    }

    /// <summary>The reading of v0.4.33, unchanged: CityEnergyAnalyst and the simple sample format.</summary>
    private static (ModelloOrario? Modello,string? Dove,string? Frase) CaricaCea(string text,string colonna,bool legale)
    {
        var (header,sep,body)=Righe(text);
        if(header is null)return (null,"file","Il file del modello non ha una riga di intestazione con le colonne separate da virgola o da punto e virgola.");
        int dateAt=Array.FindIndex(header,c=>c.Equals("DATE",StringComparison.OrdinalIgnoreCase)||c.Equals("timestamp",StringComparison.OrdinalIgnoreCase));
        int valueAt=Array.FindIndex(header,c=>c.Equals(colonna,StringComparison.OrdinalIgnoreCase));
        if(valueAt<0)
            return (null,"colonna","Nel file del modello non c'è la colonna «"+colonna+"»."+ColonneTrovate+string.Join(", ",header.Where(c=>c.Length>0).Take(30))+".");
        if(dateAt<0)return (null,"file","Il file del modello non ha la colonna delle date: serve «DATE» (o «timestamp»).");
        var rows=new List<(string,string)>();
        foreach(string line in body)
        {
            if(line.Trim().Length==0)continue;
            var cells=Celle(line,sep);
            rows.Add((dateAt<cells.Length?cells[dateAt]:"",valueAt<cells.Length?cells[valueAt]:""));
        }
        var (model,reason,_,_)=ModelloOrario.Costruisci(rows,legale);
        return model is null?(null,"file",reason):(model,null,null);
    }
}
