using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text;

namespace SwissFm.Collector.ArchivioDati;

/// <summary>
/// v0.4.43 (corrections after the audit, SP-5; design 25.12) · The lock ON THE ARCHIVE: the running program holds the file «&lt;archive&gt;.lock» (next to the archive) open and exclusive for as
/// long as it runs; the restore takes the same lock before it touches anything. Whoever cannot take it knows that another process holds this archive, whatever configuration, port or
/// folder that process was started with. The operating system releases the lock when the process ends, however it ends (a crash leaves the file but not the lock). The file is
/// never deleted by the program. The lock file is the one next to the REAL archive (every link in the path is followed, cycle 2 N-6): two names of one archive have one lock.
/// What holds, and what does not (cycle 2, N-6): on Linux .NET takes the lock as an advisory «flock» on the OPEN HANDLE. Deleting the «.lock» file while the program runs does NOT release it, but a second
/// program would then create a new file at that path and get its own lock; so the start ALSO asks SQLite (<see cref="ArchivioAperto"/>) whether another process has the archive open, and refuses
/// if it has (the running program keeps its connection to the archive open for as long as it runs: proven with real processes). On Windows the open handle refuses to be shared and should also refuse
/// the deletion of the file: NOT proven here (no Windows machine).
/// </summary>
public sealed class BloccoArchivio:IDisposable
{
    private readonly FileStream stream;
    private BloccoArchivio(FileStream s){stream=s;}
    /// <summary>The path of the lock file of an archive.</summary>
    public static string Percorso(string archivio)=>Copia.Reale(archivio)+".lock";

    /// <summary>Takes the lock: the object, or null if another process (or another part of this one) holds it. Other problems (no permission, folder missing) are exceptions.</summary>
    public static BloccoArchivio? Prendi(string archivio)
    {
        string p=Percorso(archivio);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        FileStream f;
        try{f=new FileStream(p,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException ex) when(Occupato(ex)){return null;}   // anything else (read-only folder, full disk, no permission) is NOT «someone else holds it»: it is an error of its own and passes on
        try
        {
            f.SetLength(0);
            var text=Encoding.UTF8.GetBytes("pid "+Environment.ProcessId.ToString(CultureInfo.InvariantCulture)+"\n");
            f.Write(text,0,text.Length);f.Flush();
        }
        catch(IOException){/* the line is only for a person who looks: the lock is the open file, not its content */}
        return new BloccoArchivio(f);
    }
    /// <summary>
    /// Whether an IOException of the opening means «another handle holds the file»: on Linux .NET reports the failed «flock» with the error number 11 (EWOULDBLOCK); on Windows it is the sharing violation
    /// (32) or the lock violation (33) in the low word of the HResult. The Windows numbers are NOT proven here (no Windows machine).
    /// </summary>
    internal static bool Occupato(IOException ex)=>ex.HResult==11||(ex.HResult&0xFFFF) is 32 or 33;
    /// <summary>
    /// v0.4.43 (cycle 2, N-6) · Whether ANOTHER process has the archive open right now, asked of SQLite: it tries to leave the WAL mode (writing the log into the file), which only a lone connection can
    /// do. The same question the restore asks. Called at the start of the program after the lock was taken, so that a deleted «.lock» does not let a second program in. False if the archive is not
    /// there, is empty or cannot be asked (its own problems are reported when the archive is opened).
    /// </summary>
    public static bool ArchivioAperto(string archivio)
    {
        try
        {
            string p=Copia.Reale(archivio);
            if(!File.Exists(p)||new FileInfo(p).Length==0)return false;
            using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=p,Mode=SqliteOpenMode.ReadWrite,Pooling=false,DefaultTimeout=1}.ToString());
            c.Open();
            // v0.4.43.1 (R-2): Microsoft.Data.Sqlite sets the busy timeout again before EACH command from «Default Timeout» (30 s by default, and 0 means «wait for ever»), so the PRAGMA busy_timeout alone did not
            // make this probe answer: the program seemed to hang. One second is the longest this question may take.
            using var k=c.CreateCommand();
            k.CommandText="PRAGMA journal_mode=DELETE";
            if(!string.Equals(k.ExecuteScalar() as string,"delete",StringComparison.OrdinalIgnoreCase))return true;
            return !EsclusivoDisponibile(c);   // v0.4.43.1 (R-2): an archive that is ALREADY in DELETE mode gives no answer to the question above; a reader with a transaction open is found by asking for the exclusive lock
        }
        catch(SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){return true;}
        catch(Exception){return false;}
    }
    /// <summary>
    /// v0.4.43.1 (R-2, design 26.4) · Whether this connection can take the EXCLUSIVE lock of the file right now (and gives it back at once). In DELETE mode a reader that has a transaction open holds a shared lock,
    /// so the answer is «no». LIMIT (written and tested, not solved): a connection that is open but idle holds no lock, in DELETE mode nothing in the file says it is there, and it is NOT seen.
    /// </summary>
    internal static bool EsclusivoDisponibile(SqliteConnection c)
    {
        try
        {
            using var k=c.CreateCommand();
            k.CommandText="BEGIN EXCLUSIVE";k.ExecuteNonQuery();
            k.CommandText="ROLLBACK";k.ExecuteNonQuery();
            return true;
        }
        catch(SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){return false;}
    }
    public void Dispose()=>stream.Dispose();
}
