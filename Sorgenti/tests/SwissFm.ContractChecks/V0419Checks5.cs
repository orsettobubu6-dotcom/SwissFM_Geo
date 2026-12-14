using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;

/// <summary>
/// v0.4.19 (agent 5) - what can be proved without starting the program: the state of a database file (absent, empty, damaged,
/// without base tables, to upgrade, current), the refusal to serve a file without base tables, and the way a copy fails.
/// The command line, /api/health and the .cmd files are proved by work/prove_v0419.sh (they need a process).
/// </summary>
static class V0419Checks5
{
    public static void Run(Action<string,Action> check,string root)
    {
        string tmp=Path.Combine(Path.GetTempPath(),"swissfm-v0419-5-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(tmp);
        string gpkg=Path.Combine(tmp,"none.gpkg");
        SqliteStore At(string name)=>new(Path.Combine(tmp,name),gpkg);
        check("V0419-5 database state: absent, empty, damaged, no base tables, to upgrade, current",()=>
        {
            DiagnosticsChecks.Must(At("manca.sqlite").Inspect().Reason=="DB_MISSING"&&At("manca.sqlite").Inspect().State==SqliteStore.DbState.Absent,"missing file");
            File.WriteAllBytes(Path.Combine(tmp,"zero.sqlite"),Array.Empty<byte>());
            var zero=At("zero.sqlite").Inspect();
            DiagnosticsChecks.Must(zero.State==SqliteStore.DbState.Absent&&zero.Reason=="DB_EMPTY","zero bytes counts as absent: "+zero.State);
            File.WriteAllBytes(Path.Combine(tmp,"junk.sqlite"),Enumerable.Range(0,5000).Select(i=>(byte)(i*31+7)).ToArray());
            var junk=At("junk.sqlite").Inspect();
            DiagnosticsChecks.Must(junk.State==SqliteStore.DbState.Damaged&&junk.Reason=="DB_UNREADABLE","garbage is damaged: "+junk.State+" "+junk.Reason);
            string other=Path.Combine(tmp,"altro.sqlite");
            using(var c=new SqliteConnection("Data Source="+other)){c.Open();SqliteStore.Execute(c,null,"CREATE TABLE altro(x)");}
            SqliteConnection.ClearAllPools();
            var nobase=At("altro.sqlite").Inspect();
            DiagnosticsChecks.Must(nobase.State==SqliteStore.DbState.Damaged&&nobase.Reason=="DB_INCOMPLETE","a valid file without the base tables is damaged, never ready: "+nobase.State);
            DiagnosticsChecks.Must(!nobase.Sentence.Contains(tmp)&&!junk.Sentence.Contains(tmp)&&!zero.Sentence.Contains(tmp),"the sentences carry no path (health shows them)");
            using var w=new DiagnosticsChecks.World(root);
            DiagnosticsChecks.Must(w.Db.Inspect(deep:true).State==SqliteStore.DbState.Current,"a database made by the program is current");
            w.Sql("DROP TABLE fm_telemetry_samples_v031");
            DiagnosticsChecks.Must(w.Db.Inspect().State==SqliteStore.DbState.NeedsUpgrade&&w.Db.Inspect().Reason=="DB_OLD","a block missing means to upgrade");
        });
        check("V0419-5 start-up refuses a file without the base tables (it used to return in silence and end in \"ready\")",()=>
        {
            DiagnosticsChecks.Throws<InvalidDataException>(()=>At("altro.sqlite").RequireCurrentSchema());
            DiagnosticsChecks.Must(DiagnosticsChecks.Throws<InvalidDataException>(()=>At("altro.sqlite").RequireCurrentSchema()).Message.Contains("tabelle di base"),"the sentence says what is wrong");
            At("manca.sqlite").RequireCurrentSchema();   // absent: left to the absent check, as before
            using var w=new DiagnosticsChecks.World(root);
            w.Db.RequireCurrentSchema();                 // a good database passes
        });
        check("V0419-5 a copy that cannot be written blames the destination, in Italian, and leaves nothing behind",()=>
        {
            using var w=new DiagnosticsChecks.World(root);
            string Say(string dest)=>DiagnosticsChecks.Throws<IOException>(()=>w.Db.BackupTo(dest)).Message;
            string folder=Path.Combine(tmp,"cartella");Directory.CreateDirectory(folder);
            string m=Say(folder);
            DiagnosticsChecks.Must(m.StartsWith("Impossibile scrivere la copia in ")&&!m.Contains("danneggiata"),"destination is a folder: "+m);
            string file=Path.Combine(tmp,"un-file.txt");File.WriteAllText(file,"x");
            m=Say(Path.Combine(file,"dentro.sqlite"));
            DiagnosticsChecks.Must(m.StartsWith("Impossibile scrivere la copia in ")&&m.Contains("non è scrivibile"),"a file where a folder should be: "+m);
            DiagnosticsChecks.Must(!Directory.Exists(Path.Combine(tmp,"un-file.txt","dentro.sqlite")),"nothing created");
            string empty=DiagnosticsChecks.Throws<ArgumentException>(()=>w.Db.BackupTo("")).Message;
            DiagnosticsChecks.Must(empty.StartsWith("Manca il file di destinazione"),"empty path: "+empty);
            string good=Path.Combine(tmp,"copie","ok.sqlite");
            DiagnosticsChecks.Must(w.Db.BackupTo(good).Length==64&&File.Exists(good),"a good copy still works");
            DiagnosticsChecks.Must(Directory.GetFiles(Path.Combine(tmp,"copie")).Length==1,"no side files");
            DiagnosticsChecks.Must(DiagnosticsChecks.Throws<IOException>(()=>w.Db.BackupTo(good)).Message.StartsWith("Il file di destinazione esiste già"),"an existing file is never overwritten");
        });
    }
}
