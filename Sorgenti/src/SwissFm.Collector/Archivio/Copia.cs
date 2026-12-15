using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SwissFm.Collector.ArchivioDati;

/// <summary>
/// v0.4.43 (design 25.3, G00-C08, G02-C09) · The LOGICAL HASH of an archive: what two archives must have in common to be «the same record» whatever their physical layout (page
/// order, free pages, VACUUM, journal mode, rowid layout of the file). Versioned: «impronta logica v1». Defined in the design text (25.3) and re-implemented independently in
/// tools/test_base_v0443.py: the two must agree. A column or a table added later is a NEW version, never a silent change of this one.
/// </summary>
/// <param name="Tabelle">For each table of the definition, in the fixed order: name, number of rows, SHA-256 (hex, lower case) of its rows.</param>
/// <param name="Hash">SHA-256 (hex, lower case) of the text «impronta logica v1\n» followed by one line «tabella righe hash\n» for each table, in the fixed order.</param>
public sealed record Impronta(IReadOnlyList<(string Tabella,long Righe,string Hash)> Tabelle,string Hash)
{
    public long TotaleRighe=>Tabelle.Sum(t=>t.Righe);
    public bool Uguale(Impronta other)=>Hash==other.Hash&&Tabelle.Count==other.Tabelle.Count&&Tabelle.Zip(other.Tabelle).All(p=>p.First==p.Second);
}

/// <summary>What the commands of the backup say: the lines to print and whether it worked (exit code 0 or 1). Never an exception for a normal refusal.</summary>
/// <param name="Consegne">R0 REV11 · The fingerprint of the MQTT delivery state («stato consegne v1») when the archive or the copy has a delivery table and (for a verification) the reference records it; otherwise null.</param>
public sealed record EsitoCopia(bool Riuscito,IReadOnlyList<string> Righe,Impronta? Impronta=null,string? Istantanea=null,int Uscita=-1,Impronta? Consegne=null)
{
    /// <summary>The exit code of the command: 0 done; 1 refused or failed; 4 the archive is held by a running program (or another process); «Uscita» says it when it is not the plain 1.</summary>
    public int Codice=>Uscita>=0?Uscita:Riuscito?0:1;
}

/// <summary>
/// v0.4.43 (design 25.3) · Backup, verification and restore of the archive. The copy is made with the ONLINE backup API of SQLite from a connection that holds ONE read transaction:
/// the copy is the state of the archive at the instant of that transaction (WAL-consistent, while the program runs and writes), and the counts and the hash of the ORIGINAL are
/// read in that same transaction, so they are the ones the copy must have. The copy is a single file in the plain journal mode, with a small file «.verifica.json» next to it
/// (counts, hash, SHA-256 of the file). Nothing here reads or writes sensori.json, and nothing touches the archive of the invented sensors (a name that starts with «prova.»).
/// </summary>
public static class Copia
{
    public const string VersioneImpronta="impronta logica v1";
    public const string SuffissoRiferimento=".verifica.json";
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    /// <summary>The tables of the definition, their columns in the order they are hashed, and the order of the rows (a key of the table, never the physical order).</summary>
    public static readonly (string Tabella,string[] Colonne,string Ordine)[] Definizione=
    {
        ("letture",new[]{"id","codice","indirizzo","valore_chiave","osservata_utc","valore_milli","qualita","ricevuta_utc","motivo","ora_fonte"},"id"),
        ("scarti",new[]{"id","ricevuto_utc","indirizzo","motivo","contenuto"},"id"),
        ("stime",new[]{"codice_co2","osservata_utc","persone"},"codice_co2,osservata_utc"),
        ("cursori",new[]{"nome","ultimo_id"},"nome"),
        ("abbonamenti",new[]{"indirizzo"},"indirizzo"),
        ("archivio_meta",new[]{"chiave","valore"},"chiave"),
        ("modifiche",new[]{"id","quando_utc","cosa"},"id"),
    };

    /// <summary>
    /// v0.4.43 (ST-7; design 25.3 point 2) · The text of a REAL field, defined without reference to any programming language: the SHORTEST string of decimal digits that, read back as an IEEE 754
    /// binary64 number, gives exactly the same number; written in positional notation (never an exponent), with a point and at least one digit on each side of it, with a «-» for a negative
    /// number (and for minus zero: «-0.0»). Examples: 1e-05 → «0.00001»; 1e22 → «10000000000000000000000.0»; 0.1 → «0.1»; 5 → «5.0»; 0 → «0.0». SQLite stores no NaN and no infinity, so none occurs.
    /// No column of the archive is REAL today: the rule exists so that it cannot be a silent choice of the language of the program.
    /// </summary>
    public static string TestoReale(double d)
    {
        if(double.IsNaN(d))return "nan";
        if(double.IsInfinity(d))return d>0?"inf":"-inf";
        string r=d.ToString("R",Inv);   // .NET: the shortest digits that read back as the same number, maybe with an exponent («1E-05»)
        bool neg=r.StartsWith('-');if(neg)r=r[1..];
        int exp=0,ex=r.IndexOfAny(new[]{'E','e'});
        if(ex>=0){exp=int.Parse(r[(ex+1)..],NumberStyles.AllowLeadingSign,Inv);r=r[..ex];}
        int dot=r.IndexOf('.');
        string digits=dot<0?r:r.Remove(dot,1);
        int point=(dot<0?r.Length:dot)+exp;   // the point sits after this many digits (it may be ≤ 0 or beyond the end)
        int lead=0;while(lead<digits.Length-1&&digits[lead]=='0')lead++;
        digits=digits[lead..];point-=lead;
        if(digits.TrimStart('0').Length==0)return neg?"-0.0":"0.0";
        string text;
        if(point<=0)text="0."+new string('0',-point)+digits.TrimEnd('0');
        else if(point>=digits.Length)text=digits+new string('0',point-digits.Length)+".0";
        else{string frac=digits[point..].TrimEnd('0');text=digits[..point]+"."+(frac.Length==0?"0":frac);}
        return neg?"-"+text:text;
    }

    private static string Hex(byte[] b)=>Convert.ToHexString(b).ToLowerInvariant();

    /// <summary>The fields of one row as the definition writes them: tag («N» null, «I» integer, «T» text, «B» blob, «R» real), the number of bytes in decimal, «:», the bytes (text as UTF-8); then a line feed.</summary>
    internal static void ScriviRiga(Stream to,Microsoft.Data.Sqlite.SqliteDataReader r,int fields)
    {
        for(int i=0;i<fields;i++)
        {
            byte[] bytes;char tag;
            if(r.IsDBNull(i)){tag='N';bytes=Array.Empty<byte>();}
            else
            {
                object v=r.GetValue(i);
                switch(v)
                {
                    case long l:tag='I';bytes=Encoding.ASCII.GetBytes(l.ToString(Inv));break;
                    case string s:tag='T';bytes=new UTF8Encoding(false).GetBytes(s);break;
                    case byte[] b:tag='B';bytes=b;break;
                    case double d:tag='R';bytes=Encoding.ASCII.GetBytes(TestoReale(d));break;
                    default:tag='T';bytes=new UTF8Encoding(false).GetBytes(Convert.ToString(v,Inv)??"");break;
                }
            }
            var head=Encoding.ASCII.GetBytes(tag+bytes.Length.ToString(Inv)+":");
            to.Write(head,0,head.Length);to.Write(bytes,0,bytes.Length);
        }
        to.WriteByte((byte)'\n');
    }

    /// <summary>
    /// The logical hash and the counts of the archive seen by <paramref name="c"/> (inside <paramref name="tx"/> if given). A table that does not exist is empty; a column that the
    /// archive does not have yet (an older archive: «motivo», «ora_fonte») counts as the empty text, which is what the migration writes: the hash is the same before and after it.
    /// </summary>
    public static Impronta Calcola(SqliteConnection c,SqliteTransaction? tx)
    {
        var tables=new List<(string,long,string)>();
        foreach(var (name,columns,order) in Definizione)
        {
            using var sha=SHA256.Create();
            using var cs=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write);
            var head=Encoding.ASCII.GetBytes("tabella "+name+"\n");cs.Write(head,0,head.Length);
            long rows=0;
            bool exists;
            using(var k=Archivio.Cmd(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",name))exists=k.ExecuteScalar() is not null;
            if(exists)
            {
                var have=new HashSet<string>(StringComparer.Ordinal);
                using(var k=Archivio.Cmd(c,tx,"SELECT name FROM pragma_table_info(@p0)",name))using(var r=k.ExecuteReader())while(r.Read())have.Add(r.GetString(0));
                string select=string.Join(",",columns.Select(col=>have.Contains(col)?col:"''"));
                // the names are the constants of the definition above, never a text from outside
                using var k2=Archivio.Cmd(c,tx,"SELECT "+select+" FROM "+name+" ORDER BY "+order);
                using var r2=k2.ExecuteReader();
                while(r2.Read()){ScriviRiga(cs,r2,columns.Length);rows++;}
            }
            var tail=Encoding.ASCII.GetBytes("fine "+name+" "+rows.ToString(Inv)+"\n");cs.Write(tail,0,tail.Length);
            cs.FlushFinalBlock();
            tables.Add((name,rows,Hex(sha.Hash!)));
        }
        var text=new StringBuilder(VersioneImpronta+"\n");
        foreach(var (n,r,h) in tables)text.Append(n).Append(' ').Append(r.ToString(Inv)).Append(' ').Append(h).Append('\n');
        return new Impronta(tables,Hex(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString()))));
    }

    // R0 REV11 · The fingerprint of the MQTT DELIVERY STATE, «stato consegne v1»: a SECOND fingerprint, stored separately in the reference file (object «stato_consegne»). The «impronta logica v1» above is
    // unchanged, byte for byte: a table added to it would be a new version of it, and every reference written so far would stop being readable. Definition (no programming language needed to redo it):
    // for each table of TabelleConsegne that EXISTS, in that fixed order, SHA-256 of: the line «tabella <name>\n»; one line with the names of its columns as text fields («T<bytes>:<name>», UTF-8), the columns
    // being the ones «PRAGMA table_info» lists (never a fixed list: a column added later is covered) sorted by name, byte order; one line per row with the fields of those columns in that order, encoded as in the
    // logical hash («N0:» null, «I» integer, «T» text, «B» blob, «R» real, then the number of bytes, «:», the bytes; a line feed ends the row), the rows sorted by all those columns in that order (the order of
    // SQLite between values: NULL, numbers, text, blob; text byte by byte, «COLLATE BINARY»); the line «fine <name> <rows>\n». The fingerprint is the SHA-256 of «stato consegne v1\n» followed by one line
    // «<name> <rows> <hash>\n» per existing table. An archive with NO delivery table (MQTT never used) has NO such fingerprint: its copy and its reference are exactly what they were before.
    public const string VersioneConsegne="stato consegne v1";
    /// <summary>R0 REV11 · The tables that hold the ordinary MQTT delivery state, in the fixed order of the definition.</summary>
    internal static readonly string[] TabelleConsegne={Archivio.TabellaConsegne};
    private static string Nome(string identifier)=>"\""+identifier.Replace("\"","\"\"")+"\"";
    /// <summary>R0 REV11 · The fingerprint «stato consegne v1» of the archive seen by <paramref name="c"/> (inside <paramref name="tx"/> if given); null when no delivery table exists.</summary>
    public static Impronta? CalcolaConsegne(SqliteConnection c,SqliteTransaction? tx)
    {
        var tables=new List<(string,long,string)>();
        foreach(string name in TabelleConsegne)
        {
            if(!HasTable(c,tx,name))continue;
            var columns=new List<string>();
            using(var k=Archivio.Cmd(c,tx,"SELECT name FROM pragma_table_info(@p0)",name))using(var r=k.ExecuteReader())while(r.Read())columns.Add(r.GetString(0));
            columns.Sort(StringComparer.Ordinal);
            using var sha=SHA256.Create();
            using var cs=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write);
            var head=new MemoryStream();
            head.Write(Encoding.ASCII.GetBytes("tabella "+name+"\n"));
            foreach(string col in columns){var b=new UTF8Encoding(false).GetBytes(col);head.Write(Encoding.ASCII.GetBytes("T"+b.Length.ToString(Inv)+":"));head.Write(b);}
            head.WriteByte((byte)'\n');
            cs.Write(head.GetBuffer(),0,(int)head.Length);
            long rows=0;
            // R0 REV11 · the table name is a constant of this program; the column names come from the schema of the file and are quoted as identifiers
            using(var k2=Archivio.Cmd(c,tx,"SELECT "+string.Join(",",columns.Select(Nome))+" FROM "+Nome(name)+" ORDER BY "+string.Join(",",columns.Select(col=>Nome(col)+" COLLATE BINARY"))))
            using(var r2=k2.ExecuteReader())
                while(r2.Read()){ScriviRiga(cs,r2,columns.Count);rows++;}
            var tail=Encoding.ASCII.GetBytes("fine "+name+" "+rows.ToString(Inv)+"\n");cs.Write(tail,0,tail.Length);
            cs.FlushFinalBlock();
            tables.Add((name,rows,Hex(sha.Hash!)));
        }
        return tables.Count==0?null:new Impronta(tables,HashDaTabelle(tables,VersioneConsegne));
    }
    /// <summary>R0 REV11 · Two delivery states are the same: both absent, or both present and equal.</summary>
    internal static bool StesseConsegne(Impronta? a,Impronta? b)=>a is null?b is null:b is not null&&a.Uguale(b);
    private const string FraseConsegne="stato delle consegne MQTT";
    private static string RigaConsegne(Impronta d)=>"  "+FraseConsegne+" ("+VersioneConsegne+"): "+d.Hash+", "+d.TotaleRighe.ToString(Inv)+(d.TotaleRighe==1?" riga":" righe");

    private static SqliteConnection Open(string path,SqliteOpenMode mode,int busyMs=5000)
    {
        // v0.4.43.1 (R-2): Microsoft.Data.Sqlite sets the busy timeout again before EACH command from «Default Timeout» (30 s; 0 means «wait for ever»), so «PRAGMA busy_timeout» alone did not make a probe fail at once
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=mode,Pooling=false,DefaultTimeout=Math.Max(1,(int)Math.Ceiling(busyMs/1000.0))}.ToString());
        try{c.Open();using var k=c.CreateCommand();k.CommandText="PRAGMA busy_timeout="+busyMs.ToString(Inv);k.ExecuteNonQuery();}
        catch{c.Dispose();throw;}
        return c;
    }
    private static string Sha256File(string path)
    {
        using var f=File.OpenRead(path);
        return Hex(SHA256.HashData(f));
    }
    /// <summary>R0 REV8 · Windows only: true when another handle to the file is open (the exclusive open is refused with a sharing violation). Elsewhere an exclusive open does not see SQLite connections: always false.
    /// R0 REV9 · three tries, 200 ms apart: a scanner that opens the file for an instant is not «another program that still has the archive open».</summary>
    private static bool ApertoDaAltri(string path)
    {
        if(!OperatingSystem.IsWindows()||!File.Exists(path))return false;
        for(int attempt=0;;attempt++)
        {
            try{using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None);return false;}
            catch(IOException ex) when((ex.HResult&0xFFFF) is 32 or 33)   // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
            {
                if(attempt==2)return true;
                Thread.Sleep(200);
            }
        }
    }
    /// <summary>Makes the content of a file reach the disk (the file is flushed to the device, not only to the cache of the system).</summary>
    private static void Sincronizza(string path)
    {
        using var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        f.Flush(true);
    }
    /// <summary>Deletes a temporary file and the journal files SQLite may have left next to it (no error if they are not there).</summary>
    private static void Togli(string tmp)
    {
        foreach(string suffix in new[]{"","-journal","-wal","-shm"})
            try{if(File.Exists(tmp+suffix))File.Delete(tmp+suffix);}catch(Exception){/* nothing more to do */}
    }
    /// <summary>
    /// v0.4.43.1 (phase F) · A backup holds every reading of the building: on Linux and macOS it is created readable and writable by its owner ONLY (mode 0600), before a byte is written into it (an empty file is made
    /// first, with that mode; SQLite then fills it). On Windows the folder decides (the access list of the folder is inherited): NOT proven here.
    /// </summary>
    internal static void CreaRiservato(string path)
    {
        if(OperatingSystem.IsWindows())return;
        const UnixFileMode mode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using var f=new FileStream(path,new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None,UnixCreateMode=mode});
    }
    // UnixCreateMode is filtered by umask. Keep the temporary database private while
    // writing it and restore the existing access bits on the open file before rename.
    private static void ApplicaPermessiArchivio(string path,UnixFileMode? mode)
    {
        if(OperatingSystem.IsWindows()||mode is null)return;
        using var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        File.SetUnixFileMode(f.SafeFileHandle,mode.Value);
        f.Flush(true);
    }
    private static void SoloProprietario(string path)
    {
        if(OperatingSystem.IsWindows()||!File.Exists(path))return;
        try{File.SetUnixFileMode(path,UnixFileMode.UserRead|UnixFileMode.UserWrite);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException){/* a file system without modes (FAT, some network shares): nothing to set */}
    }
    private static bool Finto(string path)=>Path.GetFileName(path).StartsWith("prova.",StringComparison.OrdinalIgnoreCase);
    private const string FraseFinto="Quello è un file dei sensori finti (il nome comincia con «prova.»): i sensori finti non si copiano né si ripristinano, si rifanno da soli. Il Raccoglitore copia solo l'archivio vero.";
    private static EsitoCopia Rifiuto(string frase,int uscita=-1)=>new(false,new[]{frase},null,null,uscita);

    // ---------- the paths (SP-6, SP-7): what a copy, a verification or a restore may read and write ----------
    private static bool Same(string a,string b)=>string.Equals(a,b,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
    /// <summary>
    /// v0.4.43 (cycle 2, N-6) · The REAL path: the full path with EVERY link followed, in the file and in each folder above it, however many (a loop of links stops at 40 and keeps the path as written).
    /// Every «same file» check and the lock on the archive use this path, so that a link to a protected file is recognised and two names of one archive have one lock.
    /// </summary>
    internal static string Reale(string path)
    {
        string full=Path.GetFullPath(path);
        try{return Risolvi(full,0);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){return full;}   // the plain path is used
    }
    private static string Risolvi(string full,int depth)
    {
        if(depth>40)return full;
        string root=Path.GetPathRoot(full)??"";
        var parts=full[root.Length..].Split(new[]{Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar},StringSplitOptions.RemoveEmptyEntries);
        string cur=root;
        for(int i=0;i<parts.Length;i++)
        {
            string next=Path.Combine(cur,parts[i]);
            string? target=new FileInfo(next).LinkTarget;   // the link itself, not what it points to; null for a plain file or folder (or one that is not there)
            if(target is not null)
            {
                string abs=Path.GetFullPath(target,cur);
                string rest=string.Join(Path.DirectorySeparatorChar,parts.Skip(i+1));
                return Risolvi(Path.GetFullPath(rest.Length>0?Path.Combine(abs,rest):abs),depth+1);
            }
            cur=next;
        }
        return cur;
    }
    /// <summary>The sentence if «path» is a file that this command must never read or write as a copy: the configuration, the archive in use and its service files, a folder, a file of the invented sensors.</summary>
    private static string? Vietato(string path,string? configurazione,string? vivo,string cosa)
    {
        if(Finto(path))return FraseFinto;
        string real=Reale(path);
        if(Directory.Exists(real))return cosa+" è una cartella, non un file: "+path+".";
        if(string.Equals(Path.GetFileName(real),"sensori.json",StringComparison.OrdinalIgnoreCase)||(configurazione is not null&&Same(real,Reale(configurazione))))
            return cosa+" è il file di configurazione dei sensori ("+path+"): il Raccoglitore non lo legge né lo scrive come copia. Non è stato toccato.";
        if(vivo is not null)
        {
            string live=Reale(vivo);
            foreach(string suffix in new[]{"","-wal","-shm","-journal",".lock"})
                if(Same(real,live+suffix))return cosa+" è l'archivio in uso o un suo file di servizio ("+path+"): non si usa come copia. Non è stato toccato.";
        }
        if(real.EndsWith(SuffissoRiferimento,StringComparison.OrdinalIgnoreCase))return cosa+" ha il nome di un file di riferimento («"+SuffissoRiferimento+"»): non è una copia. Non è stato toccato.";
        return null;
    }
    /// <summary>The words of a failure that nobody foresaw, in one Italian sentence (never an exception, never a trace of the stack).</summary>
    private static string FraseErrore(Exception ex,string azione,string quale="Il file")
    {
        string detail=ex.Message.Replace('\n',' ').Replace('\r',' ');
        string fail=azione+(azione.StartsWith("Il ",StringComparison.Ordinal)?" non è riuscito":" non è riuscita");   // «Il ripristino non è riuscito», «La copia non è riuscita» (cycle 2, N-1)
        return ex switch
        {
            ArgumentException or NotSupportedException or PathTooLongException=>fail+": il percorso non è valido ("+detail+").",
            UnauthorizedAccessException=>fail+": non ho il permesso di scrivere o leggere in quel posto, oppure la cartella è in sola lettura ("+detail+").",
            DirectoryNotFoundException=>fail+": la cartella non c'è e non si può creare ("+detail+").",
            SqliteException{SqliteErrorCode:13}=>fail+": il disco è pieno ("+detail+").",
            SqliteException{SqliteErrorCode:8}=>fail+": il file o la cartella è in sola lettura ("+detail+").",
            SqliteException{SqliteErrorCode:5 or 6}=>fail+": l'archivio è in uso da un altro programma ("+detail+").",
            SqliteException{SqliteErrorCode:11 or 26}=>fail+": "+quale.ToLowerInvariant()+" non è un archivio leggibile ("+detail+").",
            SqliteException=>fail+": l'archivio dà un errore ("+detail+").",
            IOException=>fail+": errore del disco, che potrebbe essere pieno o in sola lettura ("+detail+").",
            _=>fail+" ("+detail+").",
        };
    }

    /// <summary>
    /// The sentence if SQLite finds something wrong, otherwise null: «PRAGMA integrity_check» and, v0.4.43.1 (phase E), «PRAGMA foreign_key_check» (rows that point to a row that is not there; the archive
    /// declares no foreign key today, so the second check is silent, and it is made anyway: a future schema, or a file that is not ours, gets it for free).
    /// </summary>
    private static string? IntegritaFrase(SqliteConnection c)
    {
        using(var k=c.CreateCommand())
        {
            k.CommandText="PRAGMA integrity_check";
            using var r=k.ExecuteReader();
            var lines=new List<string>();
            while(r.Read()&&lines.Count<3)lines.Add(r.GetString(0));
            if(!(lines.Count==1&&lines[0]=="ok"))return string.Join("; ",lines);
        }
        using(var k=c.CreateCommand())
        {
            k.CommandText="PRAGMA foreign_key_check";
            using var r=k.ExecuteReader();
            var bad=new List<string>();
            while(r.Read()&&bad.Count<3)bad.Add("chiave esterna violata nella tabella «"+r.GetString(0)+"»");
            if(bad.Count>0)return string.Join("; ",bad);
        }
        return null;
    }
    /// <summary>
    /// v0.4.43.1 (phase E) · The schema of an archive as a comparable text: type, name and SQL of every table, index and trigger, sorted, without the internal tables of SQLite and without the table of the
    /// restores («ripristini») and its triggers (a restore adds them to the copy). Two archives with the same schema give the same text.
    /// </summary>
    internal static string SchemaImpronta(SqliteConnection c)
    {
        var rows=new List<string>();
        using var k=c.CreateCommand();
        k.CommandText="SELECT type,name,tbl_name,COALESCE(sql,'') FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type,name";
        using var r=k.ExecuteReader();
        while(r.Read())
        {
            string name=r.GetString(1),table=r.GetString(2);
            if(name=="ripristini"||table=="ripristini")continue;
            rows.Add(r.GetString(0)+"|"+name+"|"+string.Join(" ",r.GetString(3).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)));
        }
        return string.Join("\n",rows);
    }
    /// <summary>
    /// v0.4.43.1 (phase E, design 26.4) · A SEAM FOR THE CHECKS ONLY: the restore and the backup call it with the name of the point they have reached («preimmagine», «dopo-verifica», «dopo-temporaneo»,
    /// «dopo-copia-vecchio», «dopo-sospensione», «dopo-spostamento», «dopo-verifica-finale»; backup: «copia-dopo-backup», «copia-prima-del-nome»). It is null in the program; a check sets it to a function that
    /// throws, to prove that the restore puts everything back wherever it stops. Nothing in the program sets it.
    /// </summary>
    internal static Action<string>? PuntoDiGuasto{get;set;}
    private static void Punto(string nome)=>PuntoDiGuasto?.Invoke(nome);
    private static bool HasTable(SqliteConnection c,SqliteTransaction? tx,string table){using var k=Archivio.Cmd(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name=@p0",table);return k.ExecuteScalar() is not null;}
    /// <summary>The columns that an archive of the collector always has in «letture» (the ones of the oldest archive; «motivo» and «ora_fonte» came later and may be missing).</summary>
    private static readonly string[] ColonneLetture={"id","codice","indirizzo","valore_chiave","osservata_utc","valore_milli","qualita","ricevuta_utc"};
    /// <summary>The sentence if the file is not an archive of the collector (no table of readings with its columns, or no identity of the archive), otherwise null; the identity is returned.</summary>
    private static string? SchemaFrase(SqliteConnection c,SqliteTransaction? tx,out string? archiveId)
    {
        archiveId=null;
        if(!HasTable(c,tx,"letture")||!HasTable(c,tx,"archivio_meta"))return "Il file non è un archivio del Raccoglitore (manca la tabella delle letture o quella dell'identità dell'archivio).";
        var have=new HashSet<string>(StringComparer.Ordinal);
        using(var k=Archivio.Cmd(c,tx,"SELECT name FROM pragma_table_info('letture')"))using(var r=k.ExecuteReader())while(r.Read())have.Add(r.GetString(0));
        if(!ColonneLetture.All(have.Contains))return "Il file non è un archivio del Raccoglitore (la tabella delle letture non ha le colonne attese).";
        using(var k=Archivio.Cmd(c,tx,"SELECT valore FROM archivio_meta WHERE chiave='archivio_id'"))archiveId=k.ExecuteScalar() as string;
        if(archiveId is null||!Guid.TryParseExact(archiveId,"D",out _))return "Il file non è un archivio del Raccoglitore (manca l'identificativo dell'archivio, o non è valido).";
        return null;
    }
    private static List<string> CodiciLetture(SqliteConnection c,SqliteTransaction? tx)
    {
        var list=new List<string>();
        using var k=Archivio.Cmd(c,tx,"SELECT DISTINCT codice FROM letture ORDER BY codice");using var r=k.ExecuteReader();
        while(r.Read())list.Add(r.GetString(0));
        return list;
    }

    private static string Riferimento(Impronta i,string fileSha,long size,string archiveId,string istantanea,string program,DateTime nowUtc,Impronta? consegne=null)
    {
        var sb=new StringBuilder("{\n");
        sb.Append("  \"impronta_versione\": \"").Append(VersioneImpronta).Append("\",\n");
        sb.Append("  \"programma\": \"").Append(program).Append("\",\n");
        sb.Append("  \"copiato_utc\": \"").Append(nowUtc.ToString(Archivio.Iso,Inv)).Append("\",\n");
        sb.Append("  \"archivio_id\": \"").Append(archiveId).Append("\",\n");
        sb.Append("  \"istantanea\": \"").Append(istantanea).Append("\",\n");
        sb.Append("  \"righe_totali\": ").Append(i.TotaleRighe.ToString(Inv)).Append(",\n");
        sb.Append("  \"impronta\": \"").Append(i.Hash).Append("\",\n");
        sb.Append("  \"tabelle\": {\n");
        for(int k=0;k<i.Tabelle.Count;k++)
            sb.Append("    \"").Append(i.Tabelle[k].Tabella).Append("\": { \"righe\": ").Append(i.Tabelle[k].Righe.ToString(Inv)).Append(", \"hash\": \"").Append(i.Tabelle[k].Hash).Append("\" }").Append(k<i.Tabelle.Count-1?",":"").Append('\n');
        sb.Append("  },\n");
        sb.Append("  \"file_sha256\": \"").Append(fileSha).Append("\",\n");
        sb.Append("  \"file_byte\": ").Append(size.ToString(Inv)).Append(consegne is null?"":",").Append('\n');
        if(consegne is not null)
        {
            // R0 REV11 · added AFTER everything the reference had: without a delivery table the text is the one of before, and a program of before reads this reference and ignores the object
            sb.Append("  \"stato_consegne\": {\n");
            sb.Append("    \"versione\": \"").Append(VersioneConsegne).Append("\",\n");
            sb.Append("    \"righe_totali\": ").Append(consegne.TotaleRighe.ToString(Inv)).Append(",\n");
            sb.Append("    \"impronta\": \"").Append(consegne.Hash).Append("\",\n");
            sb.Append("    \"tabelle\": {\n");
            for(int k=0;k<consegne.Tabelle.Count;k++)
                sb.Append("      \"").Append(consegne.Tabelle[k].Tabella).Append("\": { \"righe\": ").Append(consegne.Tabelle[k].Righe.ToString(Inv)).Append(", \"hash\": \"").Append(consegne.Tabelle[k].Hash).Append("\" }").Append(k<consegne.Tabelle.Count-1?",":"").Append('\n');
            sb.Append("    }\n");
            sb.Append("  }\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    /// <summary>What the reference file says (null when the file is missing or is not what this program writes).</summary>
    private sealed record Rif(Impronta Impronta,string FileSha,long Byte,string Istantanea,string ArchivioId,long RigheTotali,Impronta? Consegne=null,long RigheConsegne=0);
    private static Rif? LeggiRiferimento(string path)
    {
        try
        {
            if(!File.Exists(path))return null;
            using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            var root=doc.RootElement;
            if(root.GetProperty("impronta_versione").GetString()!=VersioneImpronta)return null;
            var tables=new List<(string,long,string)>();
            var t=root.GetProperty("tabelle");
            foreach(var (name,_,_) in Definizione){var x=t.GetProperty(name);tables.Add((name,x.GetProperty("righe").GetInt64(),x.GetProperty("hash").GetString()!));}
            // R0 REV11 · the delivery state, if the reference records it (a reference of an earlier revision, or of an archive without MQTT, has none). An object that is there but is not the one this
            // program writes (another version, an unknown table, no table, a missing field) makes the whole reference unreadable: it is never silently skipped.
            Impronta? consegne=null;long righeConsegne=0;
            if(root.TryGetProperty("stato_consegne",out var sc))
            {
                if(sc.GetProperty("versione").GetString()!=VersioneConsegne)return null;
                var dt=sc.GetProperty("tabelle");
                var dtables=new List<(string,long,string)>();
                foreach(string name in TabelleConsegne)if(dt.TryGetProperty(name,out var x))dtables.Add((name,x.GetProperty("righe").GetInt64(),x.GetProperty("hash").GetString()!));
                if(dtables.Count==0||dt.EnumerateObject().Count()!=dtables.Count)return null;
                consegne=new Impronta(dtables,sc.GetProperty("impronta").GetString()!);righeConsegne=sc.GetProperty("righe_totali").GetInt64();
            }
            return new Rif(new Impronta(tables,root.GetProperty("impronta").GetString()!),root.GetProperty("file_sha256").GetString()!,root.GetProperty("file_byte").GetInt64(),root.GetProperty("istantanea").GetString()!,
                root.GetProperty("archivio_id").GetString()!,root.GetProperty("righe_totali").GetInt64(),consegne,righeConsegne);
        }
        catch(Exception ex) when(ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or IOException or FormatException or UnauthorizedAccessException){return null;}
    }
    /// <summary>The hash that follows from the table hashes written in a reference (a reference edited by hand in one place only does not agree with itself).</summary>
    private static string HashDaTabelle(IEnumerable<(string Tabella,long Righe,string Hash)> tables,string versione=VersioneImpronta)
    {
        var text=new StringBuilder(versione+"\n");
        foreach(var (n,r,h) in tables)text.Append(n).Append(' ').Append(r.ToString(Inv)).Append(' ').Append(h).Append('\n');
        return Hex(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString())));
    }

    private static List<string> Conteggi(Impronta i)
    {
        var l=new List<string>();
        foreach(var (n,r,_) in i.Tabelle)l.Add("  "+n+": "+r.ToString(Inv)+(r==1?" riga":" righe"));
        l.Add("  impronta logica ("+VersioneImpronta+"): "+i.Hash);
        return l;
    }

    /// <summary>
    /// Copies the archive «origine» (it may be in use: the program may be running and writing) to the single file «destinazione». Refuses a destination that is the configuration, the archive or its
    /// service files, a folder, or a file that exists and is not a previous copy (one with its reference file): even with «sovrascrivi» only a previous copy is replaced. Reads the counts and the
    /// hash of the original in the SAME read transaction as the copy and checks that the copy has the same (and passes the integrity check of SQLite) before it takes its final name; the
    /// copy is written to a temporary file in the same folder, made durable and renamed. A copy that does not match is deleted and the destination is left as it was. The origin must be
    /// an archive of the collector and must hold no reading of an invented sensor (a «codiceRiservato» code): such an archive is not copied. «dopoLaLettura» is a seam for the checks only.
    /// </summary>
    public static EsitoCopia CopiaDiSicurezza(string origine,string destinazione,bool sovrascrivi,string programma,DateTime? adessoUtc,Action? dopoLaLettura,string? configurazione,Func<string,bool>? codiceRiservato)
    {
        string tmp="",refTmp="";bool done=false;
        try
        {
            if(string.IsNullOrWhiteSpace(origine)||string.IsNullOrWhiteSpace(destinazione))return Rifiuto("Manca il percorso: scrivere --copia-sicurezza <file>.");
            if(Finto(origine)||Finto(destinazione))return Rifiuto(FraseFinto);
            string src=Path.GetFullPath(origine),dst=Path.GetFullPath(destinazione);
            if(!File.Exists(src))return Rifiuto("L'archivio non esiste: "+origine);
            if(Same(Reale(src),Reale(dst)))return Rifiuto("La copia non può essere scritta sopra l'archivio stesso.");
            if(Vietato(dst,configurazione,src,"La destinazione") is string no)return Rifiuto(no);
            string reference=dst+SuffissoRiferimento;
            if(File.Exists(dst)||File.Exists(reference))
            {
                if(!sovrascrivi)return Rifiuto("Il file esiste già e non è stato toccato: "+destinazione+". Per sostituirlo scrivere anche --sovrascrivi (solo una copia fatta da questo programma si può sostituire).");
                if(LeggiRiferimento(reference) is null)return Rifiuto("Il file esiste già e non è una copia fatta da questo programma (non ha il suo file di riferimento leggibile): non è stato toccato, nemmeno con --sovrascrivi: "+destinazione+".");
            }
            string? folder=Path.GetDirectoryName(dst);
            if(!string.IsNullOrEmpty(folder))Directory.CreateDirectory(folder);
            tmp=dst+".parziale-"+Guid.NewGuid().ToString("N");refTmp=reference+".parziale-"+Guid.NewGuid().ToString("N");
            var now=adessoUtc??DateTime.UtcNow;
            Impronta original;string archiveId,snapshot;Impronta? originalDelivery;
            using(var from=Open(src,SqliteOpenMode.ReadOnly))
            {
                using var tx=from.BeginTransaction();   // deferred: the first read below pins the snapshot (WAL); the writer goes on, this connection does not see it
                if(SchemaFrase(from,tx,out var id) is string bad0)return Rifiuto(bad0.Replace("Il file","L'archivio da copiare")+" Non è stata fatta nessuna copia.");
                if(Archivio.ArchivioDurevole(from,tx))return Rifiuto("Archivio durevole sperimentale: backup legacy non qualificato; nessuna copia è stata fatta.");
                archiveId=id!;
                if(codiceRiservato is not null&&CodiciLetture(from,tx).Any(codiceRiservato))
                    return Rifiuto("L'archivio contiene letture di sensori finti (codici riservati): un archivio vero non deve averne. Nessuna copia è stata fatta; va capito prima come ci sono arrivate.");
                original=Calcola(from,tx);
                originalDelivery=CalcolaConsegne(from,tx);   // R0 REV11 · in the SAME read transaction as the readings and the copy
                long reads=0,discards=0;
                using(var k=Archivio.Cmd(from,tx,"SELECT MAX(id) FROM letture"))if(k.ExecuteScalar() is long a)reads=a;
                if(HasTable(from,tx,"scarti"))using(var k=Archivio.Cmd(from,tx,"SELECT MAX(id) FROM scarti"))if(k.ExecuteScalar() is long b)discards=b;
                snapshot="copia:"+archiveId+":"+reads.ToString(Inv)+":"+discards.ToString(Inv)+"@"+new DateTime(now.Ticks-now.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc).ToString(Archivio.Iso,Inv);
                dopoLaLettura?.Invoke();   // seam for the checks: a write that arrives between the reading of the original and the copy must NOT be in the copy
                CreaRiservato(tmp);   // v0.4.43.1 (phase F): owner-only from the first byte
                using(var to=Open(tmp,SqliteOpenMode.ReadWriteCreate))
                {
                    using(var k=to.CreateCommand()){k.CommandText="PRAGMA journal_mode=MEMORY";k.ExecuteNonQuery();}   // no journal file next to the temporary copy
                    from.BackupDatabase(to);   // the online backup API: the pages of the snapshot of this connection
                    using(var k=to.CreateCommand()){k.CommandText="PRAGMA journal_mode=DELETE";k.ExecuteNonQuery();}   // one self-contained file
                }
            }
            Punto("copia-dopo-backup");
            using(var check=Open(tmp,SqliteOpenMode.ReadOnly))
            {
                string? bad=IntegritaFrase(check);
                if(bad is not null)return Rifiuto("La copia non supera il controllo di integrità di SQLite ("+bad+"): non è stata tenuta.");
                var copy=Calcola(check,null);
                if(!copy.Uguale(original))return Rifiuto("La copia non ha le stesse righe dell'originale (impronta diversa): non è stata tenuta.");
                if(!StesseConsegne(originalDelivery,CalcolaConsegne(check,null)))return Rifiuto("La copia non ha lo stesso "+FraseConsegne+" dell'originale (impronta dello stato diversa): non è stata tenuta.");
            }
            Togli(tmp+"-journal");
            Sincronizza(tmp);
            string sha=Sha256File(tmp);long size=new FileInfo(tmp).Length;
            CreaRiservato(refTmp);
            File.WriteAllText(refTmp,Riferimento(original,sha,size,archiveId,snapshot,programma,now,originalDelivery),new UTF8Encoding(false));
            Sincronizza(refTmp);
            Punto("copia-prima-del-nome");
            File.Move(tmp,dst,true);          // the copy first, then its reference: a stop between the two leaves a copy that does not agree with its (old) reference, which the verification refuses
            File.Move(refTmp,reference,true);
            done=true;
            var lines=new List<string>{"Copia scritta: "+destinazione,"Istantanea della copia: "+snapshot,"Righe copiate, uguali a quelle dell'archivio nello stesso istante: "+original.TotaleRighe.ToString(Inv)};
            lines.AddRange(Conteggi(original));
            if(originalDelivery is not null)lines.Add(RigaConsegne(originalDelivery));
            lines.Add("Riferimento per la verifica: "+reference);
            return new(true,lines,original,snapshot,-1,originalDelivery);
        }
        catch(Exception ex){return Rifiuto(FraseErrore(ex,"La copia","L'archivio da copiare"));}
        finally{if(!done){if(tmp.Length>0)Togli(tmp);if(refTmp.Length>0)Togli(refTmp);}}
    }

    /// <summary>
    /// Verifies a copy. It must have its reference file (without it nothing says what the copy ought to hold: it is refused), and the reference must agree with itself; the file is the one that was
    /// written (size and SHA-256), SQLite finds it intact, it is an archive of the collector (readings table with its columns, identity of the archive, the same as the reference's), it holds no
    /// invented sensor, and its counts and logical hash are the ones recorded at the copy. The reference protects against an accident (a byte changed, a file cut or swapped); it does NOT protect
    /// against someone who changes the copy and rewrites the reference too: it carries no signature (design 25.3).
    /// </summary>
    public static EsitoCopia Verifica(string copia,string? configurazione=null,string? archivio=null,Func<string,bool>? codiceRiservato=null)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(copia))return Rifiuto("Manca il percorso della copia: scrivere --verifica-copia <file>.");
            if(Vietato(copia,configurazione,archivio,"La copia") is string no)return Rifiuto(no);
            if(!File.Exists(copia))return Rifiuto("La copia non esiste: "+copia);
            if(new FileInfo(copia).Length==0)return Rifiuto("La copia è un file vuoto: non è una copia dell'archivio. Non è stata usata.");
            string refPath=copia+SuffissoRiferimento;
            if(!File.Exists(refPath))return Rifiuto("Manca il file di riferimento ("+refPath+"): senza, non si può sapere che cosa la copia dovrebbe contenere. La copia non è stata usata.");
            var reference=LeggiRiferimento(refPath);
            if(reference is null)return Rifiuto("Il file di riferimento ("+refPath+") non è leggibile o non è quello che scrive questo programma: la copia non si può confrontare. Non è stata usata.");
            if(HashDaTabelle(reference.Impronta.Tabelle)!=reference.Impronta.Hash||reference.Impronta.TotaleRighe!=reference.RigheTotali)
                return Rifiuto("Il file di riferimento non è coerente con sé stesso (l'impronta non corrisponde alle sue tabelle): è stato cambiato. La copia non è stata usata.");
            if(reference.Consegne is not null&&(HashDaTabelle(reference.Consegne.Tabelle,VersioneConsegne)!=reference.Consegne.Hash||reference.Consegne.TotaleRighe!=reference.RigheConsegne))
                return Rifiuto("Il file di riferimento non è coerente con sé stesso (l'impronta dello "+FraseConsegne+" non corrisponde alle sue tabelle): è stato cambiato. La copia non è stata usata.");
            if(new FileInfo(copia).Length!=reference.Byte||Sha256File(copia)!=reference.FileSha)
                return Rifiuto("La copia non è più quella che è stata scritta (dimensione o impronta del file diverse da quelle registrate): è stata cambiata o è danneggiata. Non è stata usata.");
            using var c=Open(copia,SqliteOpenMode.ReadOnly);
            string? bad=IntegritaFrase(c);
            if(bad is not null)return Rifiuto("La copia è danneggiata: SQLite dice «"+bad+"». Non è stata usata.");
            if(SchemaFrase(c,null,out var id) is string badSchema)return Rifiuto(badSchema.Replace("Il file","La copia")+" Non è stata usata.");
            if(Archivio.ArchivioDurevole(c,null))return Rifiuto("Copia durevole sperimentale: verifica legacy non qualificata.");
            if(!string.Equals(id,reference.ArchivioId,StringComparison.Ordinal))return Rifiuto("L'identificativo dell'archivio nella copia non è quello scritto nel riferimento: il riferimento è di un'altra copia. Non è stata usata.");
            if(codiceRiservato is not null&&CodiciLetture(c,null).Any(codiceRiservato))return Rifiuto("La copia contiene letture di sensori finti (codici riservati): l'archivio vero non le riceve. Non è stata usata.");
            var i=Calcola(c,null);
            if(!i.Uguale(reference.Impronta))return Rifiuto("Le righe della copia non sono quelle registrate al momento della copia (conteggi o impronta logica diversi). Non è stata usata.");
            // R0 REV11 · a reference that records the delivery state binds the copy to it; one that does not (earlier revisions, or no MQTT) is verified exactly as before
            if(reference.Consegne is not null&&!StesseConsegne(reference.Consegne,CalcolaConsegne(c,null)))
                return Rifiuto("Lo "+FraseConsegne+" nella copia non corrisponde a quello registrato al momento della copia (righe o impronta dello stato diverse). Non è stata usata.");
            var lines=new List<string>{"Copia verificata: "+copia,"Istantanea della copia: "+reference.Istantanea,"Dimensione, impronta del file, integrità, tipo di archivio, conteggi e impronta logica coincidono con quanto registrato al momento della copia."};
            lines.AddRange(Conteggi(i));
            if(reference.Consegne is not null)lines.Add(RigaConsegne(reference.Consegne));
            return new(true,lines,i,reference.Istantanea,-1,reference.Consegne);
        }
        catch(Exception ex){return Rifiuto(FraseErrore(ex,"La verifica","La copia"));}
    }

    /// <summary>The distinct sensor codes of a copy (to tell whether it holds invented sensors, which the real archive must never get).</summary>
    public static List<string> Codici(string copia)
    {
        using var c=Open(copia,SqliteOpenMode.ReadOnly);
        return CodiciLetture(c,null);
    }

    /// <summary>The pairs of the table «archivio_meta» of a file, by key.</summary>
    private static SortedDictionary<string,string> Meta(string path)
    {
        var map=new SortedDictionary<string,string>(StringComparer.Ordinal);
        using var c=Open(path,SqliteOpenMode.ReadOnly);
        using var k=Archivio.Cmd(c,null,"SELECT chiave,valore FROM archivio_meta");using var r=k.ExecuteReader();
        while(r.Read())map[r.GetString(0)]=r.GetString(1);
        return map;
    }
    /// <summary>The restored file against the copy: every table of the logical hash is the same, except «archivio_meta», where only the identity of the archive is different.</summary>
    private static bool StessoSalvoIdentita(string restored,Impronta copy,Impronta now,string copyPath,string newId)
    {
        for(int i=0;i<copy.Tabelle.Count;i++)
            if(copy.Tabelle[i].Tabella!="archivio_meta"&&copy.Tabelle[i]!=now.Tabelle[i])return false;
        var expected=Meta(copyPath);expected["archivio_id"]=newId;
        var got=Meta(restored);
        return expected.Count==got.Count&&expected.All(p=>got.TryGetValue(p.Key,out var v)&&v==p.Value);
    }

    private static readonly string[] SuffissiServizio={"-wal","-shm","-journal"};

    /// <summary>
    /// v0.4.43 (cycle 2, N-7) · Removes the temporary files that a killed restore left next to the archive: ONLY names of exactly the form «&lt;archive name&gt;.ripristino-&lt;32 hexadecimal characters&gt;»
    /// (with «-journal», «-wal» or «-shm» after it). Called under the lock on the archive (at the start of the program and at the next restore), so no restore is writing one. Returns how many
    /// temporary archives were removed; a file that cannot be removed is left (it is tried again next time).
    /// </summary>
    internal static int TogliResidui(string archivio)
    {
        string full=Path.GetFullPath(archivio);
        string? dir=Path.GetDirectoryName(full);
        if(dir is null||!Directory.Exists(dir))return 0;
        string name=Path.GetFileName(full);
        var pattern=new System.Text.RegularExpressions.Regex("^"+System.Text.RegularExpressions.Regex.Escape(name)+@"\.(ripristino|preimmagine|analisi)-[0-9a-f]{32}(-journal|-wal|-shm)?\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant|(OperatingSystem.IsWindows()?System.Text.RegularExpressions.RegexOptions.IgnoreCase:System.Text.RegularExpressions.RegexOptions.None));
        int removed=0;
        foreach(string f in Directory.EnumerateFiles(dir))
        {
            string n=Path.GetFileName(f);
            if(!pattern.IsMatch(n))continue;
            try{File.Delete(f);if(!n.EndsWith("-journal",StringComparison.Ordinal)&&!n.EndsWith("-wal",StringComparison.Ordinal)&&!n.EndsWith("-shm",StringComparison.Ordinal))removed++;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){/* left for the next time */}
        }
        return removed;
    }

    /// <summary>The copies kept next to an archive by earlier restores («&lt;archive&gt;&lt;infix&gt;…»): how many (the files of the copies, not their references or journal files) and how many bytes in all.</summary>
    internal static (int Copie,long Byte) Accumulo(string archivio,string infix)
    {
        string full=Path.GetFullPath(archivio);
        string? dir=Path.GetDirectoryName(full);
        if(dir is null||!Directory.Exists(dir))return (0,0);
        string prefix=Path.GetFileName(full)+infix;
        int copies=0;long bytes=0;
        foreach(string f in Directory.EnumerateFiles(dir))
        {
            string n=Path.GetFileName(f);
            if(!n.StartsWith(prefix,StringComparison.Ordinal))continue;
            try{bytes+=new FileInfo(f).Length;}catch(IOException){continue;}
            if(!n.EndsWith(SuffissoRiferimento,StringComparison.Ordinal)&&!SuffissiServizio.Any(x=>n.EndsWith(x,StringComparison.Ordinal)))copies++;
        }
        return (copies,bytes);
    }
    private static string Dimensione(long bytes)=>(bytes/1048576.0).ToString("0.0",Inv)+" MB ("+bytes.ToString(Inv)+" byte)";
    /// <summary>The lines said after a restore about the copies that pile up next to the archive (never deleted by the program).</summary>
    private static IEnumerable<string> FraseAccumulo(string archivio)
    {
        var (n1,b1)=Accumulo(archivio,".prima-del-ripristino-");
        var (n2,b2)=Accumulo(archivio,".guasto-");
        if(n1+n2==0)yield break;
        yield return "Copie dell'archivio di prima accanto a questo («.prima-del-ripristino-…»): "+n1.ToString(Inv)+", "+Dimensione(b1)+"; archivi guasti messi da parte («.guasto-…»): "+n2.ToString(Inv)+", "+Dimensione(b2)+".";
        yield return "Il Raccoglitore non le cancella mai da solo: quando non servono più si cancellano a mano, ciascuna insieme al suo file «.verifica.json» (e ai file «-wal», «-shm», «-journal» che ha accanto).";
    }

    /// <summary>
    /// Restores a verified copy as the archive «archivio». The refusals of the copy apply (a copy without its reference, empty, foreign, altered or with invented sensors is refused; so is the
    /// configuration, a folder, the archive's service files as the source). The restore takes the LOCK ON THE ARCHIVE (the file «.lock» the running program holds) and then asks SQLite whether
    /// any other process still has the archive open (it tries to leave the WAL mode, which only a lone connection can do): either one says «in use» → exit code 4, nothing touched. An archive
    /// that exists is replaced only with «sovrascrivi», and first a verified copy of it is made next to it («…prima-del-ripristino-…», kept). The restored file is written in the same folder
    /// as a temporary file, given a NEW identity (a new archive id; the old one, the id of the copy and the instant go to the append-only table «ripristini», together with the older entries of
    /// the archive that is replaced), checked, made durable and renamed over the archive (atomic on one volume). The old journal files are removed only after the archive was brought to a
    /// single file by the check above. The new identity is what makes a snapshot or a cursor of the previous archive refuse to apply to the restored one.
    /// </summary>
    public static EsitoCopia Ripristina(string copia,string archivio,bool sovrascrivi,string programma,Func<string,bool>? codiceRiservato,string? configurazione,DateTime? adessoUtc=null)
    {
        string tmp="";bool done=false;BloccoArchivio? block=null;string? pre=null;string? damaged=null;
        try
        {
            if(Environment.GetEnvironmentVariable("SWISSFM_EXPERIMENTAL_DURABLE_MQTT")=="1")return Rifiuto("Ripristino legacy vietato in modalità durevole sperimentale.");
            if(string.IsNullOrWhiteSpace(copia)||string.IsNullOrWhiteSpace(archivio))return Rifiuto("Manca il percorso: scrivere --ripristina <file>.");
            if(Finto(copia)||Finto(archivio))return Rifiuto(FraseFinto);
            string dst=Path.GetFullPath(archivio);
            // v0.4.43 (cycle 2, N-6) · an archive that is a LINK to another file is not replaced: the rename would swap the link for a plain file and leave the real archive as it is
            if(new FileInfo(dst).LinkTarget is string linkTarget)return Rifiuto("L'archivio ("+archivio+") è un collegamento a un altro file ("+linkTarget+"): il ripristino non lo sostituisce, perché cambierebbe il collegamento e lascerebbe com'è l'archivio vero. Scrivere il percorso del file vero. Non è stato toccato nulla.");
            if(Same(Reale(copia),Reale(dst)))return Rifiuto("La copia e l'archivio sono lo stesso file.");
            if(Vietato(copia,configurazione,dst,"La copia") is string no)return Rifiuto(no);
            if(Directory.Exists(Reale(dst)))return Rifiuto("Il posto dell'archivio è una cartella, non un file: "+archivio+".");
            if(configurazione is not null&&Same(Reale(dst),Reale(configurazione)))return Rifiuto("Il posto dell'archivio è il file di configurazione: non si ripristina lì.");
            if(File.Exists(dst)&&!sovrascrivi)return Rifiuto("L'archivio esiste già e non è stato toccato: "+archivio+". Per sostituirlo con la copia scrivere anche --sovrascrivi (prima ne viene tenuta una copia accanto; se è guasto, viene messo da parte com'è).");
            var check=Verifica(copia,configurazione,dst,codiceRiservato);
            if(!check.Riuscito)return new(false,check.Righe.Prepend("Il ripristino non è stato fatto: la copia non passa la verifica.").ToList());
            string copyId;Impronta? copyDelivery;using(var cc=Open(copia,SqliteOpenMode.ReadOnly)){SchemaFrase(cc,null,out var cid);copyId=cid!;copyDelivery=CalcolaConsegne(cc,null);}
            // R0 REV11 · the delivery state the restored archive must have is the one of the copy; if the reference records one, it is the one that was just verified
            if(check.Consegne is not null&&!StesseConsegne(check.Consegne,copyDelivery))return Rifiuto("Il ripristino non è stato fatto: lo "+FraseConsegne+" nella copia non è più quello appena verificato. Non è stato toccato nulla.");
            // the lock on the archive, then the question to SQLite: nobody else may hold it (SP-5)
            block=BloccoArchivio.Prendi(dst);
            if(block is null)return Rifiuto("Un altro programma tiene aperto l'archivio ("+archivio+"): di solito è il Raccoglitore acceso. Fermarlo prima di ripristinare. Non è stato toccato nulla.",4);
            // R0 REV8 · Windows: a connection that is open but idle holds no SQLite lock, yet Windows will not let the file be replaced. Ask the system now, before anything is touched.
            if(ApertoDaAltri(dst))return Rifiuto("Un altro processo ha ancora aperto l'archivio ("+archivio+"): fermarlo prima di ripristinare. Non è stato toccato nulla.",4);
            int leftovers=TogliResidui(dst);   // v0.4.43 (cycle 2, N-7) · under the lock: the temporary archives of a restore that was killed
            string oldId="nessuno (l'archivio non c'era)";
            var history=new List<(long Id,string Quando,string Prima,string Dopo,string Copia,string Istantanea)>();
            // v0.4.43.1 (phase E, R-1) · BEFORE any SQLite open the file that is there is copied BYTE FOR BYTE, with its «-wal», «-shm» and «-journal» (a plain file copy, not through SQLite): SQLite
            // opening a file with a «-wal» or a hot «-journal» may write them into it, and a damaged archive must be kept exactly as it was found. This copy («.preimmagine-…») becomes the «.guasto-…» file
            // if the archive turns out to be damaged, and is removed if it does not. A failure here (no space, no permission) stops the restore with nothing changed.
            if(File.Exists(dst))
            {
                pre=dst+".preimmagine-"+Guid.NewGuid().ToString("N");
                File.Copy(dst,pre,false);SoloProprietario(pre);
                if(new FileInfo(pre).Length!=new FileInfo(dst).Length)throw new IOException("la copia del file che c'è è incompleta");
                Sincronizza(pre);
                foreach(string suffix in SuffissiServizio)
                    if(File.Exists(dst+suffix)){File.Copy(dst+suffix,pre+suffix,false);SoloProprietario(pre+suffix);if(new FileInfo(pre+suffix).Length!=new FileInfo(dst+suffix).Length)throw new IOException("la copia di «"+suffix+"» è incompleta");}
            }
            Punto("preimmagine");
            // why the archive that is there cannot be kept as a verified copy (damaged, empty, not an archive of the collector, no identity): it is then set aside AS IT IS and the restore goes on.
            // v0.4.43.1 (R-1) · the diagnosis opens it READ-ONLY (never read-write: a damaged archive is not written); only an archive that is found healthy is then asked, read-write, whether another process has it.
            if(File.Exists(dst))
            {
                if(new FileInfo(dst).Length==0)damaged="è un file vuoto";
                else
                {
                    // the diagnosis is made on a SCRATCH COPY of the pre-image, opened read-write: SQLite may recover a «-wal» or a hot «-journal» into it, and that is what it would do to the real archive when the
                    // program opens it; the real file, its «-wal», «-shm» and «-journal» are NOT opened (v0.4.43.1, R-1: not even read-only, which can rewrite the «-shm»)
                    string scratch=dst+".analisi-"+Guid.NewGuid().ToString("N");
                    try
                    {
                        File.Copy(pre!,scratch,false);SoloProprietario(scratch);
                        foreach(string suffix in SuffissiServizio)if(File.Exists(pre+suffix)){File.Copy(pre+suffix,scratch+suffix,false);SoloProprietario(scratch+suffix);}
                        using(var look=Open(scratch,SqliteOpenMode.ReadWrite,1000))
                        {
                            if(Archivio.ArchivioDurevole(look,null))return Rifiuto("Archivio durevole sperimentale: ripristino legacy vietato; nessun dato sostituito.");
                            if(SchemaFrase(look,null,out var liveId) is string notArchive)damaged=notArchive.Replace("Il file ","").TrimEnd('.');
                            else
                            {
                                oldId=liveId!;
                                if(IntegritaFrase(look) is string badIntegrity)damaged="è danneggiato (SQLite dice «"+badIntegrity+"»)";
                                else if(HasTable(look,null,"ripristini"))
                                    using(var k3=Archivio.Cmd(look,null,"SELECT id,quando_utc,archivio_id_prima,archivio_id_dopo,archivio_id_copia,istantanea_copia FROM ripristini ORDER BY id"))using(var r=k3.ExecuteReader())
                                        while(r.Read())history.Add((r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5)));
                            }
                        }
                    }
                    catch(SqliteException ex) when(ex.SqliteErrorCode is 8 or 10 or 11 or 14 or 26){damaged="non si può leggere (SQLite dice «"+ex.Message.Replace('\n',' ')+"»)";history.Clear();}
                    catch(SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){damaged="non si può leggere (SQLite dice «"+ex.Message.Replace('\n',' ')+"»)";history.Clear();}
                    finally{Togli(scratch);}   // the scratch copy and its journal files
                    if(damaged is null)
                    {
                        // healthy: is anybody else using it? (read-write, as before: it tries to leave the WAL mode, and asks for the exclusive lock of a file that is already in DELETE mode)
                        try
                        {
                            using var live=Open(dst,SqliteOpenMode.ReadWrite,0);
                            using var k=live.CreateCommand();k.CommandText="PRAGMA journal_mode=DELETE";   // leaves the WAL mode (and writes the log into the file) only if no other connection has the file
                            string? mode=k.ExecuteScalar() as string;
                            if(!string.Equals(mode,"delete",StringComparison.OrdinalIgnoreCase)||!BloccoArchivio.EsclusivoDisponibile(live))   // the second test finds a reader of an archive in DELETE mode (R-2)
                                return Rifiuto("Un altro processo ha ancora aperto l'archivio ("+archivio+"): fermarlo prima di ripristinare. Non è stato toccato nulla.",4);
                        }
                        catch(SqliteException ex) when(ex.SqliteErrorCode is 5 or 6)
                        {
                            return Rifiuto("Un altro processo ha ancora aperto l'archivio ("+archivio+"): fermarlo prima di ripristinare. Non è stato toccato nulla.",4);
                        }
                    }
                }
                if(damaged is not null){oldId="sconosciuta (l'archivio che c'era non era leggibile)";history.Clear();}
            }
            // the state to give back if the restore stops: the archive as it is now (for a healthy one: its fingerprint and schema; for any: the bytes of the file)
            string? beforeSha=File.Exists(dst)?Sha256File(dst):null;
            Impronta? beforePrint=null;string? beforeSchema=null;Impronta? beforeDelivery=null;
            if(File.Exists(dst)&&damaged is null)using(var c0=Open(dst,SqliteOpenMode.ReadOnly)){beforePrint=Calcola(c0,null);beforeSchema=SchemaImpronta(c0);beforeDelivery=CalcolaConsegne(c0,null);}
            Punto("dopo-verifica");
            string? folder=Path.GetDirectoryName(dst);
            if(!string.IsNullOrEmpty(folder))Directory.CreateDirectory(folder);
            tmp=dst+".ripristino-"+Guid.NewGuid().ToString("N");
            var now=adessoUtc??DateTime.UtcNow;
            string newId=Guid.NewGuid().ToString("D");
            string copySchema;
            const UnixFileMode special=UnixFileMode.SetUser|UnixFileMode.SetGroup|UnixFileMode.StickyBit;
            UnixFileMode? previousMode=!OperatingSystem.IsWindows()&&File.Exists(dst)?File.GetUnixFileMode(dst)&~special:null;
            CreaRiservato(tmp);
            using(var from=Open(copia,SqliteOpenMode.ReadOnly))
            using(var to=Open(tmp,SqliteOpenMode.ReadWriteCreate))
            {
                copySchema=SchemaImpronta(from);
                using(var k=to.CreateCommand()){k.CommandText="PRAGMA journal_mode=MEMORY";k.ExecuteNonQuery();}
                from.BackupDatabase(to);
                using var tx=to.BeginTransaction();
                using(var k=Archivio.Cmd(to,tx,"UPDATE archivio_meta SET valore=@p0 WHERE chiave='archivio_id'",newId)){if(k.ExecuteNonQuery()!=1)throw new InvalidDataException("La copia non ha l'identificativo dell'archivio.");}
                using(var k=Archivio.Cmd(to,tx,Archivio.SchemaRipristini))k.ExecuteNonQuery();
                using(var k=Archivio.Cmd(to,tx,Archivio.TriggerRipristiniAggiorna))k.ExecuteNonQuery();
                using(var k=Archivio.Cmd(to,tx,Archivio.TriggerRipristiniCancella))k.ExecuteNonQuery();
                foreach(var h in history)using(var k=Archivio.Cmd(to,tx,"INSERT OR IGNORE INTO ripristini(id,quando_utc,archivio_id_prima,archivio_id_dopo,archivio_id_copia,istantanea_copia) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",h.Id,h.Quando,h.Prima,h.Dopo,h.Copia,h.Istantanea))k.ExecuteNonQuery();
                using(var k=Archivio.Cmd(to,tx,"INSERT INTO ripristini(quando_utc,archivio_id_prima,archivio_id_dopo,archivio_id_copia,istantanea_copia) VALUES(@p0,@p1,@p2,@p3,@p4)",now.ToString(Archivio.Iso,Inv),oldId,newId,copyId,check.Istantanea??""))k.ExecuteNonQuery();
                tx.Commit();
                using(var k=to.CreateCommand()){k.CommandText="PRAGMA journal_mode=DELETE";k.ExecuteNonQuery();}
            }
            using(var restored=Open(tmp,SqliteOpenMode.ReadOnly))
            {
                string? bad=IntegritaFrase(restored);   // integrity_check and foreign_key_check
                if(bad is not null)return Rifiuto("L'archivio ripristinato non supera il controllo di integrità ("+bad+"): il ripristino non è stato fatto.");
                if(!StessoSalvoIdentita(tmp,check.Impronta!,Calcola(restored,null),copia,newId))return Rifiuto("L'archivio ripristinato non ha le righe della copia (impronta diversa): il ripristino non è stato fatto.");
                if(!StesseConsegne(copyDelivery,CalcolaConsegne(restored,null)))return Rifiuto("L'archivio ripristinato non ha lo "+FraseConsegne+" della copia (impronta dello stato diversa): il ripristino non è stato fatto.");
                if(SchemaImpronta(restored)!=copySchema)return Rifiuto("L'archivio ripristinato non ha lo schema della copia (tabelle, indici o trigger diversi): il ripristino non è stato fatto.");
            }
            Togli(tmp+"-journal");
            Sincronizza(tmp);
            Punto("dopo-temporaneo");
            // from here the files of the archive that is there are touched: everything is done so that it can be put back (design 26.4.2)
            var lines=new List<string>();
            string? kept=null;
            var suspended=new List<(string From,string To)>();   // the «-wal», «-shm», «-journal» that are moved away so that they never meet the new file
            string? movedAside=null;                              // the «.guasto» files made from the pre-image
            bool replaced=false;
            void PutBack()
            {
                // 1) the archive: if the new file was put in place, the old one comes back from what was kept (a damaged one: the same bytes, from the pre-image); if the archive was not there, the new one goes
                if(replaced)
                {
                    if(beforeSha is null)File.Delete(dst);
                    else
                    {
                        string back=dst+".ripristino-"+Guid.NewGuid().ToString("N");
                        if(damaged is not null&&movedAside is not null)File.Copy(movedAside,back,true);
                        else if(kept is not null)
                        {
                            CreaRiservato(back);
                            using var src=Open(kept,SqliteOpenMode.ReadOnly);using var dstc=Open(back,SqliteOpenMode.ReadWriteCreate);
                            src.BackupDatabase(dstc);
                        }
                        ApplicaPermessiArchivio(back,previousMode);
                        File.Move(back,dst,true);
                    }
                }
                // 2) the journal files that were moved away go back where they were
                foreach(var (from,to) in suspended)if(File.Exists(to))File.Move(to,from,true);
                // 3) what this restore made next to the archive is taken away again: nothing of the stopped restore stays behind
                if(movedAside is not null)foreach(string suffix in new[]{""}.Concat(SuffissiServizio))try{File.Delete(movedAside+suffix);}catch(IOException){}
                if(kept is not null&&damaged is null){try{File.Delete(kept);File.Delete(kept+SuffissoRiferimento);}catch(IOException){}}
                if(pre is not null&&movedAside is not null)foreach(string suffix in new[]{""}.Concat(SuffissiServizio))try{File.Delete(pre+suffix);}catch(IOException){}
            }
            try
            {
                if(File.Exists(dst))
                {
                    string stamp=DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff'Z'",Inv);
                    if(damaged is not null)
                    {
                        // the damaged file is kept BYTE FOR BYTE: the copy that was made before SQLite was opened takes its final name, with the journal files it has next to it; the restore goes on
                        string aside=dst+".guasto-"+stamp;
                        for(int n=2;File.Exists(aside);n++)aside=dst+".guasto-"+stamp+"-"+n.ToString(Inv);
                        File.Move(pre!,aside,false);movedAside=aside;
                        foreach(string suffix in SuffissiServizio)if(File.Exists(pre+suffix))File.Move(pre+suffix,aside+suffix,false);
                        if(new FileInfo(aside).Length!=new FileInfo(dst).Length||Sha256File(aside)!=beforeSha)throw new IOException("la copia del file guasto non è uguale all'originale");
                        kept=aside;
                        lines.Add("L'archivio che c'era ("+archivio+") "+damaged+": non si può tenerne una copia verificata, quindi è stato messo da parte COM'È, byte per byte, con i suoi file «-wal», «-shm» e «-journal» se c'erano, copiati PRIMA di aprirlo con SQLite, come "+aside+". Il ripristino è andato avanti.");
                    }
                    else
                    {
                        string aside=dst+".prima-del-ripristino-"+stamp;
                        for(int n=2;File.Exists(aside)||File.Exists(aside+SuffissoRiferimento);n++)aside=dst+".prima-del-ripristino-"+stamp+"-"+n.ToString(Inv);   // never the name of a copy that is already there
                        var made=CopiaDiSicurezza(dst,aside,false,programma,null,null,configurazione,null);
                        if(!made.Riuscito)throw new IOException(string.Join(" ",made.Righe.Prepend("l'archivio che c'è non si è potuto copiare prima di sostituirlo.")));
                        kept=aside;
                        lines.Add("Copia dell'archivio che c'era (si tiene): "+aside);
                    }
                }
                Punto("dopo-copia-vecchio");
                // the archive is a single file now (the check above, or a damaged one that is kept apart): an old journal must not meet the new file. They are MOVED away (and put back if the restore stops)
                foreach(string suffix in SuffissiServizio)
                    if(File.Exists(dst+suffix)){string to=dst+".sospeso-"+Guid.NewGuid().ToString("N")+suffix;File.Move(dst+suffix,to);suspended.Add((dst+suffix,to));}
                Punto("dopo-sospensione");
                ApplicaPermessiArchivio(tmp,previousMode);
                File.Move(tmp,dst,true);   // one rename over the archive: before it the old archive, after it the new one
                replaced=true;
                Punto("dopo-spostamento");
                using var last=Open(dst,SqliteOpenMode.ReadOnly);
                var again=Calcola(last,null);
                string? badLast=IntegritaFrase(last);
                if(badLast is not null)throw new IOException("dopo il ripristino l'archivio non supera il controllo di integrità ("+badLast+")");
                if(!StessoSalvoIdentita(dst,check.Impronta!,again,copia,newId))throw new IOException("dopo il ripristino l'archivio non ha le righe della copia");
                var deliveryAgain=CalcolaConsegne(last,null);
                if(!StesseConsegne(copyDelivery,deliveryAgain))throw new IOException("dopo il ripristino l'archivio non ha lo "+FraseConsegne+" della copia");
                if(SchemaImpronta(last)!=copySchema)throw new IOException("dopo il ripristino l'archivio non ha lo schema della copia");
                Punto("dopo-verifica-finale");
                done=true;
                foreach(var (_,to) in suspended)try{File.Delete(to);}catch(IOException){}   // the old journal files: no longer needed
                if(pre is not null&&damaged is null)foreach(string suffix in new[]{""}.Concat(SuffissiServizio))try{File.Delete(pre+suffix);}catch(IOException){}
                lines.Insert(0,"Archivio ripristinato: "+archivio);
                lines.Add("Nuova identità dell'archivio: "+newId+" (prima: "+oldId+"; la copia era di: "+copyId+"). Le istantanee dei rapporti e il cursore di chi legge le letture (SwissFM Geo) dell'archivio di prima non valgono più per questo.");
                lines.Add("Righe ripristinate, uguali a quelle della copia: "+again.TotaleRighe.ToString(Inv)+"; schema uguale a quello della copia; controllo di integrità e delle chiavi esterne superato.");
                lines.AddRange(Conteggi(again));
                if(check.Consegne is not null&&deliveryAgain is not null)lines.Add(RigaConsegne(deliveryAgain));
                if(leftovers>0)lines.Add("Tolti "+leftovers.ToString(Inv)+(leftovers==1?" file provvisorio":" file provvisori")+" («.ripristino-…») lasciati da un ripristino interrotto.");
                lines.AddRange(FraseAccumulo(dst));
                return new(true,lines,again,check.Istantanea,-1,check.Consegne is null?null:deliveryAgain);
            }
            catch(Exception stop)
            {
                // the restore stopped between the first touch and the end: everything is put back, and the state is checked against what it was (design 26.4.2)
                string outcome;
                try
                {
                    PutBack();
                    string? sameNow=File.Exists(dst)?Sha256File(dst):null;
                    bool same=beforeSha is null?!File.Exists(dst):(damaged is not null?sameNow==beforeSha:true);
                    if(damaged is null&&beforeSha is not null)
                    {
                        using var c1=Open(dst,SqliteOpenMode.ReadOnly);
                        same=IntegritaFrase(c1) is null&&Calcola(c1,null).Uguale(beforePrint!)&&StesseConsegne(beforeDelivery,CalcolaConsegne(c1,null))&&SchemaImpronta(c1)==beforeSchema&&Meta(dst).GetValueOrDefault("archivio_id")==oldId;
                    }
                    outcome=same?"L'archivio è stato rimesso com'era (controllato: "+(damaged is not null?"stessi byte":"stesse righe, stesso schema, stessa identità")+")."
                              :"ATTENZIONE: dopo aver rimesso a posto l'archivio non risulta uguale a prima: controllare "+archivio+(movedAside is not null?" (la copia byte per byte è "+movedAside+")":"")+".";
                }
                catch(Exception again){outcome="ATTENZIONE: non è stato possibile rimettere tutto a posto ("+again.Message+"): controllare "+archivio+(kept is not null?" (l'archivio di prima è conservato: "+kept+")":"")+".";}
                return Rifiuto("Il ripristino non è riuscito ("+stop.Message.Replace('\n',' ')+"). "+outcome);
            }
        }
        catch(Exception ex){return Rifiuto(FraseErrore(ex,"Il ripristino","La copia"));}
        finally
        {
            if(!done&&tmp.Length>0)Togli(tmp);
            if(pre is not null)   // the pre-image: a healthy archive does not need it; for a damaged one it was renamed to «.guasto-…» (nothing is left here), or it is removed with the stop of the restore
                foreach(string suffix in new[]{""}.Concat(SuffissiServizio))try{if(File.Exists(pre+suffix))File.Delete(pre+suffix);}catch(IOException){}
            block?.Dispose();
        }
    }
}
