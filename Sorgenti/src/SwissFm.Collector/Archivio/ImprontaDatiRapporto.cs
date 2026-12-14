using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SwissFm.Collector.ArchivioDati;

/// <summary>What the logical fingerprint of the data of a snapshot counted: rows of readings, rows of discards, the hash.</summary>
public sealed record ImprontaDatiIstantanea(long Letture,long Scarti,string Hash);

/// <summary>
/// v0.4.43.1 (design 26.2) · «impronta dei dati dell'istantanea v1»: the logical fingerprint of the DATA a report of one snapshot and one period can read. It is NOT the logical hash of the whole archive
/// (<see cref="Copia"/>, «impronta logica v1»: that one covers every table and changes at every arrival), it is made only of rows that are fixed once the snapshot exists: the readings with
/// «id ≤ the cut of the snapshot» and the discards with «id ≤ the cut of the snapshot». Definition, for the period [da, a) of the report and the cut «C» (readings) and «S» (discards):
/// the text «impronta dati istantanea v1» and a line feed; then, for every code of the readings with some row of id ≤ C, in the order of the bytes of the code: the line «sensore &lt;code&gt;», the last reading
/// of ANY quality before «da» (if there is one), the last VALID reading before «da» (if there is one and it is not the same row), then the readings of the period in the order of their instant;
/// then the line «scarti» and the discards of id ≤ S with «da» ≤ the instant of arrival &lt; «a», in the order of their id. A row is written as in the logical hash v1 (<see cref="Copia.ScriviRiga"/>):
/// for the readings the fields id, codice, osservata_utc, valore_milli, qualita, ricevuta_utc, motivo, ora_fonte; for the discards id, ricevuto_utc, indirizzo, motivo, contenuto (a column that an old
/// archive does not have yet counts as the empty text). The hash is the SHA-256 (lower-case hex) of all that. It is a fingerprint of rows, not of the physical file: the same rows in another file give
/// the same hash.
/// </summary>
public static class ImprontaDatiRapporto
{
    public const string Versione="impronta dati istantanea v1";
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    private static bool HasTable(SqliteConnection c,SqliteTransaction? tx,string table){using var k=Archivio.Cmd(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",table);return k.ExecuteScalar() is not null;}
    private static HashSet<string> Columns(SqliteConnection c,SqliteTransaction? tx,string table)
    {
        var have=new HashSet<string>(StringComparer.Ordinal);
        using var k=Archivio.Cmd(c,tx,"SELECT name FROM pragma_table_info(@p0)",table);using var r=k.ExecuteReader();
        while(r.Read())have.Add(r.GetString(0));
        return have;
    }
    private static void Line(Stream to,string text){var b=Encoding.UTF8.GetBytes(text+"\n");to.Write(b,0,b.Length);}

    /// <summary>The fingerprint for the snapshot «i» and the period [da, a) (UTC instants), read in ONE read transaction of the archive.</summary>
    public static ImprontaDatiIstantanea Calcola(Archivio archive,Istantanea i,DateTime da,DateTime a)
    {
        string f=da.ToString(Archivio.Iso,Inv),t=a.ToString(Archivio.Iso,Inv);
        using var c=archive.Lettura();
        using var tx=c.BeginTransaction();
        using var sha=SHA256.Create();
        using var cs=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write);
        Line(cs,Versione);
        long reads=0,discards=0;
        if(HasTable(c,tx,"letture"))
        {
            var have=Columns(c,tx,"letture");
            string select=string.Join(",",new[]{"id","codice","osservata_utc","valore_milli","qualita","ricevuta_utc","motivo","ora_fonte"}.Select(col=>have.Contains(col)?col:"''"));
            var codes=new List<string>();
            using(var k=Archivio.Cmd(c,tx,"SELECT DISTINCT codice FROM letture WHERE id<=@p0 ORDER BY codice",i.UltimoIdLetture))using(var r=k.ExecuteReader())while(r.Read())codes.Add(r.GetString(0));
            foreach(string code in codes)
            {
                Line(cs,"sensore "+code);
                long? any=null;
                using(var k=Archivio.Cmd(c,tx,"SELECT "+select+" FROM letture WHERE codice=@p0 AND osservata_utc<@p1 AND id<=@p2 ORDER BY osservata_utc DESC LIMIT 1",code,f,i.UltimoIdLetture))
                using(var r=k.ExecuteReader())if(r.Read()){any=r.GetInt64(0);Copia.ScriviRiga(cs,r,8);reads++;}
                using(var k=Archivio.Cmd(c,tx,"SELECT "+select+" FROM letture WHERE codice=@p0 AND qualita='VALID' AND osservata_utc<@p1 AND id<=@p2 ORDER BY osservata_utc DESC LIMIT 1",code,f,i.UltimoIdLetture))
                using(var r=k.ExecuteReader())if(r.Read()&&r.GetInt64(0)!=any){Copia.ScriviRiga(cs,r,8);reads++;}
                using(var k=Archivio.Cmd(c,tx,"SELECT "+select+" FROM letture WHERE codice=@p0 AND osservata_utc>=@p1 AND osservata_utc<@p2 AND id<=@p3 ORDER BY osservata_utc",code,f,t,i.UltimoIdLetture))
                using(var r=k.ExecuteReader())while(r.Read()){Copia.ScriviRiga(cs,r,8);reads++;}
            }
        }
        Line(cs,"scarti");
        if(HasTable(c,tx,"scarti"))
        {
            var have=Columns(c,tx,"scarti");
            string select=string.Join(",",new[]{"id","ricevuto_utc","indirizzo","motivo","contenuto"}.Select(col=>have.Contains(col)?col:"''"));
            using var k=Archivio.Cmd(c,tx,"SELECT "+select+" FROM scarti WHERE id<=@p0 AND ricevuto_utc>=@p1 AND ricevuto_utc<@p2 ORDER BY id",i.UltimoIdScarti,f,t);
            using var r=k.ExecuteReader();
            while(r.Read()){Copia.ScriviRiga(cs,r,5);discards++;}
        }
        Line(cs,"fine "+reads.ToString(Inv)+" "+discards.ToString(Inv));
        cs.FlushFinalBlock();
        return new ImprontaDatiIstantanea(reads,discards,Convert.ToHexString(sha.Hash!).ToLowerInvariant());
    }

    /// <summary>
    /// The version of the DATA SCHEMA of an archive. The file has no version number of its own (the migrations are additive «ALTER TABLE»s), so the label is the fingerprint of what the schema IS:
    /// the first 16 hexadecimal characters of the SHA-256 of the lines «table.column type» of every table of the file, in the order of table name and column position (the tables and columns a migration
    /// adds change it, a row never does). Returned with the version of the definition of the logical hash that goes with it.
    /// </summary>
    public static string ImprontaSchema(Archivio archive)
    {
        using var c=archive.Lettura();
        var sb=new StringBuilder("schema dati dell'archivio v1\n");
        using(var k=Archivio.Cmd(c,null,"SELECT m.name,p.name,p.type FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type='table' AND m.name NOT LIKE 'sqlite_%' ORDER BY m.name,p.cid"))
        using(var r=k.ExecuteReader())while(r.Read())sb.Append(r.GetString(0)).Append('.').Append(r.GetString(1)).Append(' ').Append(r.GetString(2)).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant()[..16];
    }

    /// <summary>The last reading included in a snapshot: the row with the cut id, and the latest instant observed among the rows of id ≤ the cut (null for an empty archive).</summary>
    public sealed record UltimaLettura(long Id,string Codice,string OsservataUtc,string RicevutaUtc);
    public static (UltimaLettura? PerId,string? UltimoIstanteOsservato) UltimaInclusa(Archivio archive,Istantanea i)
    {
        using var c=archive.Lettura();
        using var tx=c.BeginTransaction();
        if(!HasTable(c,tx,"letture"))return (null,null);
        UltimaLettura? last=null;
        using(var k=Archivio.Cmd(c,tx,"SELECT id,codice,osservata_utc,ricevuta_utc FROM letture WHERE id=@p0",i.UltimoIdLetture))using(var r=k.ExecuteReader())
            if(r.Read())last=new UltimaLettura(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3));
        string? latest;
        using(var k=Archivio.Cmd(c,tx,"SELECT MAX(osservata_utc) FROM letture WHERE id<=@p0",i.UltimoIdLetture))latest=k.ExecuteScalar() as string;
        return (last,latest);
    }
}
