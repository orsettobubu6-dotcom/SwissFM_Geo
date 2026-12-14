using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SwissFm.Collector.Modelli;

namespace SwissFm.Collector.Presentazione;

/// <summary>
/// v0.4.43 (corrections after the audit, SP-1; design 25.12) · The two fingerprints that the snapshot of a report carries besides the cut of the archive: what the report depends on
/// that is NOT a reading. «Configurazione»: the fields of every sensor and of every threshold that a report shows or uses (code, name, unit, type, local, in service from, expected interval, hourly
/// limits, silence, parent, rest, associated meter, zone, and the thresholds with their pause), and the entries of the models (code, name, column, format, sensors), in the order of their
/// codes; the collection point, the listening address, the key and the occupancy estimates do not enter a report and do not enter this; cycle 2 (N-4): neither do the MQTT topic, the key of the
/// JSON value and the minimum interval of a sensor: they decide only what ARRIVES, no report reads them (proven: a report is the same byte for byte after changing all three).
/// «Modelli»: for every model of the configuration its code, the NAME of its file as the report prints it (cycle 2, N-3) and the SHA-256 of the bytes that were really read from it (cycle 2, N-5:
/// from <see cref="RegistroModelli"/>, or «assente»). Both are the first 16 hexadecimal characters of a SHA-256: they tell an accident, not an attack.
/// </summary>
public static class ImprontaRapporto
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static void F(StringBuilder sb,string? s){s??="";sb.Append(Encoding.UTF8.GetByteCount(s).ToString(Inv)).Append(':').Append(s).Append(';');}
    private static void F(StringBuilder sb,long? n)=>F(sb,n is null?"-":n.Value.ToString(Inv));
    private static string Corta(byte[] data)=>Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()[..16];

    /// <summary>The fingerprint of the part of the configuration that enters a report.</summary>
    public static string Configurazione(Configurazione c)
    {
        var sb=new StringBuilder("configurazione del rapporto v2\n");
        foreach(var s in c.Sensori.OrderBy(x=>x.Codice,StringComparer.Ordinal))
        {
            sb.Append("sensore ");
            F(sb,s.Codice);F(sb,s.Nome);F(sb,s.Unita);F(sb,s.Tipo);F(sb,s.Locale);   // v0.4.43 cycle 2 (N-4): no topic, value key or minimum interval
            F(sb,s.InServizioDal?.ToString(Archivio_Iso,Inv));F(sb,s.IntervalloAttesoSecondi);F(sb,s.LimiteOrarioMinMilli);F(sb,s.LimiteOrarioMaxMilli);F(sb,s.SilenzioMinuti);
            F(sb,s.Padre);F(sb,s.RestoMassimoPct?.ToString(Inv));F(sb,s.ContatoreAssociato);F(sb,s.Zona);
            foreach(var t in s.ElencoSoglie.OrderBy(x=>x.Codice,StringComparer.Ordinal))
            {sb.Append("soglia ");F(sb,t.Codice);F(sb,t.Nome);F(sb,t.Confronto);F(sb,t.ValoreMilli);F(sb,t.DurataMinimaMinuti);F(sb,t.PausaMinuti);}
            sb.Append('\n');
        }
        foreach(var m in c.ElencoModelli.OrderBy(x=>x.Codice,StringComparer.Ordinal))
        {
            sb.Append("modello ");
            F(sb,m.Codice);F(sb,m.Nome);F(sb,m.Colonna);F(sb,m.Legale?"1":"0");F(sb,m.Contatore?"1":"0");F(sb,m.Formato);F(sb,m.UnitaFile);
            foreach(string code in m.Sensori.OrderBy(x=>x,StringComparer.Ordinal))F(sb,code);
            sb.Append('\n');
        }
        return Corta(Encoding.UTF8.GetBytes(sb.ToString()));
    }
    private const string Archivio_Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>The fingerprint of the model files that the configuration names, with a registry made now (every file is read once).</summary>
    public static string Modelli(Configurazione c)=>ModelliDa(c,new RegistroModelli(c.ElencoModelli,null));

    /// <summary>
    /// The fingerprint of the model files as the registry «registro» holds them: the name of each file as a report prints it, and the hash of the bytes the registry read to make the model. A report that
    /// uses the same registry hashes exactly what it used.
    /// </summary>
    public static string ModelliDa(Configurazione c,RegistroModelli registro)
    {
        var sb=new StringBuilder("file dei modelli v2\n");
        foreach(var m in c.ElencoModelli.OrderBy(x=>x.Codice,StringComparer.Ordinal))
        {
            sb.Append("modello ");F(sb,m.Codice);F(sb,RispostaAnalisi.NomeFile(m.FileScritto));F(sb,registro.ImprontaDi(m));sb.Append('\n');
        }
        return Corta(Encoding.UTF8.GetBytes(sb.ToString()));
    }
}

/// <summary>The configuration or a model file changed while a report was being made: the report is not written (it would mix two states).</summary>
public sealed class IstantaneaCambiataException(string frase):Exception(frase);
