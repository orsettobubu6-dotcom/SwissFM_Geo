using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using SwissFm.Application;
using SwissFm.Domain;
using SwissFm.Geo;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

const string CookieName="swissfm_net_sid";
string root=Directory.GetCurrentDirectory();
string localDb=Environment.GetEnvironmentVariable("SWISSFM_DB") ?? Path.Combine(root,"data","swissfm.sqlite");
string gpkg=Environment.GetEnvironmentVariable("SWISSFM_GPKG") ?? Path.Combine(root,"data","gestionale_fm_ticino.gpkg");
var db=new SqliteStore(localDb,gpkg);
string schema=Path.Combine(root,"db","schema");

// v0.4.18: "--open" is not a command: it starts the program and opens the browser when the program is ready.
bool openBrowser=args.Length==1&&args[0]=="--open";
// v0.4.19: any argument is a command. Only "--open" and no arguments start the server: "help", "-h", "/?" show the help and
// anything else unknown is refused, instead of starting the program in silence.
if(!openBrowser && args.Length>0)
{
    // used by the generic message below: commands that work on a database other than the program's own
    bool ownDb=args[0] is not ("--upgrade-display-name-copy" or "--upgrade-telemetry-copy" or "--upgrade-alarm-copy" or "--upgrade-condition-copy" or "--migrate-copy" or "--signature");
    try
    {
        string command=args[0] is "help" or "-h" or "/?"?"--help":args[0];
        if(args.Length>1&&command is "--status" or "--list-users" or "--prepare" or "--init" or "--help" or "--geo-status" or "--sqlite-version" or "--build-search-index")
            throw new ArgumentException("«"+args[0]+"» non vuole altri argomenti (trovato: "+string.Join(' ',args.Skip(1))+"). Usare --help per l'elenco dei comandi.");
        // v0.4.28 (TM-08): the command line has no login; the commands that change users or permissions record the Windows user, the machine and the command
        string via=AuthService.CliVia(string.Join(' ',args));
        switch(command)
        {
            case "--init":
                db.InitializeNew(schema);
                Console.WriteLine("SQLite inizializzato senza costi sintetici: "+db.ManagementPath);
                break;
            case "--bootstrap-admin":
                if(args.Length<2) throw new ArgumentException("Uso: --bootstrap-admin <username> [Nome visualizzato]");
                // v0.4.4.4: the name is checked before the password is asked, and the password is asked twice.
                if(!AuthService.UsernameValid(args[1].Trim().ToLowerInvariant()))throw new ArgumentException(AuthService.UsernameRule);
                if(new AuthService(db).HasUsers())throw new ArgumentException(AuthService.AdminExists);
                var password=ReadNewPassword("Password dell'amministratore");
                string? bootstrapName=args.Length>=3?string.Join(' ',args.Skip(2)):null;
                var id=new AuthService(db).BootstrapAdmin(args[1],password,bootstrapName,via);
                Console.WriteLine("Amministratore creato: «"+args[1].Trim().ToLowerInvariant()+"» (utente numero "+id+"). Per entrare nel programma si usano questo nome e la password appena scritta.");
                break;
            case "--set-display-name":
                if(args.Length<3) throw new ArgumentException("Uso: --set-display-name <utente|id> <Nome visualizzato>");
                var named=new AuthService(db).SetDisplayNameCli(args[1],string.Join(' ',args.Skip(2)),via);
                Console.WriteLine(JsonSerializer.Serialize(named));
                break;
            case "--upgrade-display-name-copy":
                if(args.Length!=3)throw new ArgumentException("Uso: --upgrade-display-name-copy <db-v035> <db-v036-nuovo>");
                var beforeName=new SqliteStore(args[1],gpkg);
                Console.WriteLine("SHA256 copia privata: "+beforeName.BackupTo(args[2]));
                new SqliteStore(args[2],gpkg).UpgradeDisplayNameCopyOnly();
                Console.WriteLine("Copia v0.3.6 validata; il DB originale non è stato modificato.");
                break;
            case "--reset-user":
                if(args.Length!=2)throw new ArgumentException("Uso: --reset-user <numero o nome dell'utente>");
                // v0.4.19: the user is looked for before the password is asked (it used to be asked twice and then refused)
                var found=FindUser(db,args[1]);
                if(found.Id is null)throw new KeyNotFoundException("L'utente «"+args[1].Trim()+"» non esiste. Il numero è il primo di ogni riga di --list-users.");
                if(!found.Active)throw new InvalidOperationException("L'utente «"+args[1].Trim()+"» è disattivato: la password non si può cambiare.");
                long uid=found.Id.Value;
                var reset=ReadNewPassword("Nuova password");
                new AuthService(db).ResetExisting(uid,reset,via);
                Console.WriteLine("Nuova password impostata. Le sessioni aperte di questo utente sono state chiuse.");
                break;
            case "--upgrade-telemetry-copy":
                if(args.Length!=3)throw new ArgumentException("Uso: --upgrade-telemetry-copy <db-v030> <db-v031-nuovo>");
                var oldStore=new SqliteStore(args[1],gpkg);
                Console.WriteLine("SHA256 copia privata: "+oldStore.BackupTo(args[2]));
                new SqliteStore(args[2],gpkg).UpgradeTelemetryCopyOnly();
                Console.WriteLine("Copia v0.3.1 validata. Database precedente invariato.");
                break;
            case "--upgrade-alarm-copy":
                if(args.Length!=3)throw new ArgumentException("Uso: --upgrade-alarm-copy <db-v031> <db-v033-nuovo>");
                var previous=new SqliteStore(args[1],gpkg);
                Console.WriteLine("SHA256 copia privata: "+previous.BackupTo(args[2]));
                new SqliteStore(args[2],gpkg).UpgradeAlarmCopyOnly();
                Console.WriteLine("Copia v0.3.3 validata; il DB originale non è stato modificato.");
                break;
            case "--status":
                // v0.4.19: the exit code says the same as the sentence (0 up to date, 3 absent or empty, 4 to upgrade, 5 damaged, 8 read-only)
                var inspected=db.Inspect(deep:true);
                switch(inspected.State)
                {
                    case SqliteStore.DbState.Absent:
                        Console.WriteLine("DATABASE ASSENTE: "+db.ManagementPath+(inspected.Reason=="DB_EMPTY"?" (il file c'è ma è vuoto: una copia non riuscita)":""));Environment.ExitCode=3;break;
                    case SqliteStore.DbState.Damaged:
                        Console.WriteLine("DATABASE DANNEGGIATO: "+db.ManagementPath+". "+inspected.Sentence+" Ripristinare l'ultima copia di sicurezza.");Environment.ExitCode=5;break;
                    case SqliteStore.DbState.NeedsUpgrade:
                        Console.WriteLine("DATABASE DA AGGIORNARE: manca "+string.Join(", ",db.Status().Missing()));Environment.ExitCode=4;break;
                    case SqliteStore.DbState.NotWritable:
                        Console.WriteLine("DATABASE IN SOLA LETTURA: "+db.ManagementPath+". "+inspected.Sentence+" Togliere «Sola lettura» dalle proprietà del file e della cartella, oppure spostare la cartella del programma in un posto dove si può scrivere (per esempio Documenti).");Environment.ExitCode=8;break;
                    default: Console.WriteLine("DATABASE AGGIORNATO");break;
                }
                break;
            case "--prepare":  // v0.3.21: one command for "make this folder ready to start"
                var preparing=db.Inspect(deep:true);
                if(preparing.State==SqliteStore.DbState.NotWritable)
                    throw new InvalidOperationException(preparing.Sentence+" Togliere «Sola lettura» dalle proprietà, oppure spostare la cartella del programma in un posto dove si può scrivere (per esempio Documenti).");
                if(preparing.State==SqliteStore.DbState.Damaged)
                    throw new InvalidDataException(preparing.Sentence+" Il file "+db.ManagementPath+" non viene toccato né sostituito. Ripristinare l'ultima copia di sicurezza (cartella copie).");
                var now=db.Status();
                if(!now.FileExists){db.InitializeNew(schema);Console.WriteLine("Creato un database nuovo: "+db.ManagementPath);break;}
                if(now.Current){Console.WriteLine("Il database è già aggiornato: nessuna modifica.");break;}
                string target=Path.Combine(Path.GetDirectoryName(db.ManagementPath)!,Path.GetFileNameWithoutExtension(db.ManagementPath)+"-aggiornato-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".sqlite");
                var done=db.UpgradeToCurrentOnCopy(target,gpkg);
                Console.WriteLine("Copia aggiornata: "+target);Console.WriteLine("Blocchi applicati: "+string.Join(", ",done.Applied));
                Console.WriteLine("SHA256 della copia prima dell'aggiornamento: "+done.Sha256);Console.WriteLine("Il database originale non è stato modificato.");
                break;
            case "--add-user": // v0.3.21: the second person a four-eyes approval needs
            {
                if(args.Length<3)throw new ArgumentException("Uso: --add-user <username> <ADMIN|MANAGER|ANALYST> [tutti | id portafoglio ...]");
                bool everyPortfolio=args.Length==4&&args[3].Equals("tutti",StringComparison.OrdinalIgnoreCase);
                var wanted=everyPortfolio?new List<long>():args.Skip(3).Select(a=>long.TryParse(a,NumberStyles.Integer,CultureInfo.InvariantCulture,out long n)?n:throw new ArgumentException("ID portafoglio non valido: "+a)).ToList();
                if(!AuthService.UsernameValid(args[1].Trim().ToLowerInvariant()))throw new ArgumentException(AuthService.UsernameRule);
                if(args[2].ToUpperInvariant() is not("ADMIN" or "MANAGER" or "ANALYST"))throw new ArgumentException("Ruolo: ADMIN, MANAGER o ANALYST");
                var pw=ReadNewPassword("Password del nuovo utente");
                var users=new AuthService(db);
                long newId=users.CreateUser(args[1],pw,args[2].ToUpperInvariant(),null,wanted,everyPortfolio,via);
                Console.WriteLine("Utente ID: "+newId);
                foreach(var line in users.DescribeUsers())Console.WriteLine("  "+line);
                // v0.4.19: a manager or analyst without a portfolio sees nothing: said now, not discovered at the first login
                if(args[2].ToUpperInvariant()!="ADMIN")
                {
                    using var granted=db.Read();
                    if(SqliteStore.Count(granted,null,"SELECT COUNT(*) FROM fm_user_portfolios WHERE user_id=@p0",newId)==0)
                        Console.WriteLine("ATTENZIONE: «"+args[1].Trim().ToLowerInvariant()+"» non ha alcun portafoglio e, entrando, non vedrà nulla. Assegnarne almeno uno con --grant-portfolio "+args[1].Trim().ToLowerInvariant()+" <tutti | id portafoglio ...> (oppure con 4_Utenti_e_permessi.cmd).");
                }
                break;
            }
            case "--grant-portfolio":
            {
                if(args.Length<3)throw new ArgumentException("Uso: --grant-portfolio <username> <tutti | id portafoglio ...>");
                bool everyPortfolio=args.Length==3&&args[2].Equals("tutti",StringComparison.OrdinalIgnoreCase);
                var wanted=everyPortfolio?new List<long>():args.Skip(2).Select(a=>long.TryParse(a,NumberStyles.Integer,CultureInfo.InvariantCulture,out long n)?n:throw new ArgumentException("ID portafoglio non valido: "+a)).ToList();
                // v0.4.19: the number of the user (the first of each line of --list-users) is accepted like the name, as --user-exists and --reset-user do
                string grantee=args[1].Trim();
                if(long.TryParse(grantee,NumberStyles.Integer,CultureInfo.InvariantCulture,out long granteeId)&&granteeId>0)
                {
                    using var lookup=db.Read();
                    grantee=SqliteStore.Scalar(lookup,null,"SELECT username FROM fm_users WHERE id=@p0",granteeId)?.ToString()??grantee;
                }
                var users=new AuthService(db);var granted=users.GrantPortfolios(grantee,wanted,everyPortfolio,via);
                Console.WriteLine(granted.Role=="ADMIN"?$"Utente «{grantee.ToLowerInvariant()}»: un amministratore vede già tutti i portafogli."
                    :$"Utente «{grantee.ToLowerInvariant()}». Portafogli aggiunti: {granted.Added}. Portafogli accessibili in totale: {granted.Total}.");
                if(granted.Role!="ADMIN"&&granted.Total==0)Console.WriteLine("Non esiste ancora alcun portafoglio: crearlo nel programma come amministratore e ripetere questo comando.");
                break;
            }
            case "--disable-user":   // v0.4.28 (TM-09): the way out of the office; the sessions end at once
            case "--enable-user":
            {
                bool off=command=="--disable-user";
                if(args.Length!=2)throw new ArgumentException("Uso: "+command+" <numero o nome dell'utente>");
                var subject=FindUser(db,args[1]);
                if(subject.Id is null)throw new KeyNotFoundException("L'utente «"+args[1].Trim()+"» non esiste. Il numero è il primo di ogni riga di --list-users.");
                var changed=new AuthService(db).SetUserDisabled(subject.Id.Value,off,via);
                Console.WriteLine(!changed.Changed?"L'utente «"+changed.Username+"» era già "+(off?"disattivato":"attivo")+": nessuna modifica."
                    :off?"Utente «"+changed.Username+"» disattivato: non può più entrare e le sue sessioni aperte sono state chiuse. Per riattivarlo: --enable-user "+changed.Username
                    :"Utente «"+changed.Username+"» riattivato: può entrare con la password che aveva (per cambiarla: --reset-user "+changed.Username+").");
                break;
            }
            case "--revoke-portfolio":   // v0.4.28 (TM-09): the mirror of --grant-portfolio
            {
                if(args.Length!=3)throw new ArgumentException("Uso: --revoke-portfolio <numero o nome dell'utente> <id portafoglio>");
                var subject=FindUser(db,args[1]);
                if(subject.Id is null)throw new KeyNotFoundException("L'utente «"+args[1].Trim()+"» non esiste. Il numero è il primo di ogni riga di --list-users.");
                if(!long.TryParse(args[2],NumberStyles.Integer,CultureInfo.InvariantCulture,out long revokedPortfolio)||revokedPortfolio<=0)throw new ArgumentException("ID portafoglio non valido: "+args[2]);
                var revoked=new AuthService(db).RevokePortfolio(subject.Id.Value,revokedPortfolio,via);
                Console.WriteLine(revoked.Role=="ADMIN"?"Utente «"+revoked.Username+"»: un amministratore vede tutti i portafogli, non si possono togliere uno per uno."+(revoked.Removed?" (L'assegnazione registrata è stata tolta.)":"")
                    :revoked.Removed?"Utente «"+revoked.Username+"»: portafoglio "+revokedPortfolio+" tolto. Portafogli accessibili in totale: "+revoked.Total+". L'effetto è immediato."
                    :"Utente «"+revoked.Username+"»: non aveva accesso al portafoglio "+revokedPortfolio+" (nessuna modifica). Portafogli accessibili: "+revoked.Total+".");
                break;
            }
            case "--list-users":
                foreach(var line in new AuthService(db).DescribeUsers())Console.WriteLine(line);
                break;
            case "--user-exists": // v0.4.19: for the .cmd files. Exit code 0 the user exists, 6 does not exist, 7 exists but is switched off
            {
                if(args.Length!=2)throw new ArgumentException("Uso: --user-exists <nome utente o numero>");
                string who=args[1].Trim().ToLowerInvariant();
                if(!long.TryParse(who,NumberStyles.Integer,CultureInfo.InvariantCulture,out _)&&!AuthService.UsernameValid(who))throw new ArgumentException(AuthService.UsernameRule);
                var user=FindUser(db,who);
                if(user.Id is null){Console.WriteLine("L'utente «"+who+"» non esiste.");Environment.ExitCode=6;}
                else if(!user.Active){Console.WriteLine("L'utente «"+who+"» esiste ma è disattivato.");Environment.ExitCode=7;}
                else Console.WriteLine("L'utente «"+who+"» esiste.");
                break;
            }
            case "--upgrade-condition-copy":
                if(args.Length!=3)throw new ArgumentException("Uso: --upgrade-condition-copy <db-attuale> <db-v0318-nuovo>");
                var beforeCondition=new SqliteStore(args[1],gpkg);
                Console.WriteLine("SHA256 copia privata: "+beforeCondition.BackupTo(args[2]));
                new SqliteStore(args[2],gpkg).UpgradeConditionCopyOnly();
                Console.WriteLine("Copia v0.3.19 validata; il DB originale non è stato modificato.");
                break;
            case "--backup":
                if(args.Length!=2)throw new ArgumentException("Uso: --backup <percorso-nuovo-file.sqlite>");
                // v0.4.19: an absent or empty database is not copied (a copy of nothing is not a backup)
                if(db.Inspect().State==SqliteStore.DbState.Absent)throw new InvalidOperationException("Manca la banca dati "+db.ManagementPath+" (assente o vuota): niente da copiare.");
                {string sha=db.BackupTo(args[1]);Console.WriteLine("Copia di sicurezza creata: "+Path.GetFullPath(args[1]));Console.WriteLine("Backup SHA256: "+sha);}
                break;
            case "--migrate-copy":
                if(args.Length!=3)throw new ArgumentException("Uso: --migrate-copy <db-python-originale> <db-net-copia-nuova>");
                var source=new SqliteStore(args[1],gpkg);
                Console.WriteLine("SHA backup: "+source.BackupTo(args[2]));
                new SqliteStore(args[2],gpkg).UpgradeCopyOnly();
                Console.WriteLine("Copia migrata; DB Python originale invariato. Impostare SWISSFM_DB sulla copia.");
                break;
            case "--sqlite-version":
                // v0.4.19: no GeoPackage is not an error of the database: it is optional, the version is read from the management database
                if(!File.Exists(db.GeoPackagePath))Console.WriteLine("Nessun GeoPackage in "+db.GeoPackagePath+" (è facoltativo): la versione è letta dalla banca dati di gestione.");
                using(var c=File.Exists(db.GeoPackagePath)?db.GeoRead():db.Read())
                {
                    var version=SqliteStore.NativeSqliteVersion(c);
                    SqliteStore.RequireSecureNativeSqlite(c);
                    Console.WriteLine("SQLite runtime: "+version+" (>= 3.50.2: OK)");
                }
                break;
            case "--geo-status":
                NoGeoPackage(db);
                Console.WriteLine(JsonSerializer.Serialize(new GeoCatalogue(db).Status()));
                break;
            case "--build-search-index":
                NoGeoPackage(db);
                var searchIndex=new GeoSearchService(db);
                searchIndex.EnsureIndex();
                Console.WriteLine("Indice REA aggiornato: "+searchIndex.IndexPath);
                break;
            case "--signature":
                if(args.Length!=5)throw new ArgumentException("Uso: --signature <db-path> <building-id> <year> <portfolio-id>");
                using(var c=new SqliteStore(args[1],gpkg).Read())
                    Console.WriteLine(LedgerSignature.Compute(c,null,long.Parse(args[2]),int.Parse(args[3]),long.Parse(args[4])));
                break;
            case "--help":
                Console.WriteLine("""
                    SwissFM Geo - comandi (senza comandi: avvia il programma su http://localhost:8765/)
                      --open                                avvia il programma e apre il browser quando è pronto
                      --status                              dice se il database è aggiornato. Codici di uscita:
                                                              0 aggiornato, 3 assente o vuoto, 4 da aggiornare, 5 danneggiato o illeggibile, 8 in sola lettura
                      --prepare                             crea il database se manca; altrimenti aggiorna una COPIA
                      --bootstrap-admin <username>          crea il primo amministratore (solo su database senza utenti)
                      --add-user <username> <ADMIN|MANAGER|ANALYST> [tutti | id portafoglio ...]
                      --grant-portfolio <username> <tutti | id portafoglio ...>
                      --revoke-portfolio <numero o nome> <id portafoglio>   toglie un portafoglio a un utente (effetto immediato)
                      --disable-user <numero o nome>        disattiva un utente: perde subito le sessioni e non può più entrare
                      --enable-user <numero o nome>         riattiva un utente disattivato
                      --list-users                          utenti, ruoli e portafogli
                      --reset-user <numero o nome>          nuova password per un utente
                      --user-exists <nome o numero>         dice se l'utente esiste. Codici di uscita: 0 esiste, 6 non esiste, 7 esiste ma è disattivato
                      --backup <file di destinazione>       copia di sicurezza, anche a programma acceso
                    Anche "help", "-h" e "/?" mostrano questo elenco. Ogni altro argomento è un comando sconosciuto e non avvia nulla.
                    I comandi che cambiano utenti o permessi registrano nel registro di sicurezza chi li ha eseguiti (utente e computer Windows).
                    File usati: data/swissfm.sqlite (oppure la variabile SWISSFM_DB). Il GeoPackage è facoltativo.
                    """);
                break;
            case "--open": throw new ArgumentException("--open si usa da solo, senza altri comandi: avvia il programma e apre il browser.");
            default: throw new ArgumentException("Comando sconosciuto: "+args[0]+". Usare --help per l'elenco dei comandi.");
        }
    }
    // v0.4.14: the commands answer in plain Italian too, like the start of the program
    catch(Microsoft.Data.Sqlite.SqliteException ex) when(ownDb&&db.Inspect().State==SqliteStore.DbState.Absent)
    {
        // v0.4.19: a missing or empty file is not a "damaged" database
        Console.Error.WriteLine("Manca la banca dati "+db.ManagementPath+" (assente o vuota). Eseguire 1_Primo_avvio.cmd (oppure --prepare) per crearla, o copiarvi la propria. (Dettaglio: "+ex.Message+")");
        Environment.ExitCode=1;
    }
    catch(Microsoft.Data.Sqlite.SqliteException ex) when(ownDb&&db.Inspect(deep:true).State==SqliteStore.DbState.NotWritable)
    {
        Console.Error.WriteLine("Il programma non può scrivere nella banca dati "+db.ManagementPath+": il file o la cartella sono in sola lettura. La banca dati non è danneggiata: togliere «Sola lettura» dalle proprietà, oppure spostare la cartella del programma in un posto dove si può scrivere. (Dettaglio: "+ex.Message+")");
        Environment.ExitCode=1;
    }
    catch(Microsoft.Data.Sqlite.SqliteException ex)
    {
        Console.Error.WriteLine(db.ManagementPath+" non è una banca dati leggibile, oppure è danneggiata o in uso esclusivo da un altro programma. Ripristinare l'ultima copia di sicurezza. (Dettaglio: "+ex.Message+")");
        Environment.ExitCode=1;
    }
    catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException)
    {
        Console.Error.WriteLine("Nella cartella del programma manca un file necessario (cartella db\\schema): scaricare di nuovo il pacchetto completo. (Dettaglio: "+ex.Message+")");
        Environment.ExitCode=1;
    }
    catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}
    return;
}

// Never accept the known vulnerable native SQLite runtime in an operational API.
// v0.4.3: the GeoPackage is optional. Without it the building register is read online, on request, from geo.admin.ch.
bool localRegistry=File.Exists(db.GeoPackagePath);
// v0.4.19 (independent verification): never "ready" with a database that cannot be written; a protected folder is said before "missing"
var first=db.Inspect(deep:true);
if(first.State==SqliteStore.DbState.NotWritable)
{
    Console.Error.WriteLine("SwissFM non può partire: "+first.Sentence+" ("+db.ManagementPath+") Togliere «Sola lettura» dalle proprietà del file e della cartella, oppure spostare la cartella del programma in un posto dove si può scrivere (per esempio Documenti).");
    Environment.ExitCode=1;return;
}
// v0.4.19: a file of zero bytes (a copy that failed) is as absent as no file: same refusal, same sentence
if(db.Inspect().State==SqliteStore.DbState.Absent)
{
    Console.Error.WriteLine("SwissFM non può partire: manca la banca dati "+db.ManagementPath+(File.Exists(db.ManagementPath)?" (il file c'è ma è vuoto, per esempio una copia non riuscita)":"")+". Eseguire 1_Primo_avvio.cmd (oppure --prepare) per crearla, o copiarvi la propria.");
    Environment.ExitCode=1;return;
}
// v0.4.19 (independent verification): never "ready" with a database that must be upgraded first
{
    if(first.State==SqliteStore.DbState.NeedsUpgrade)
    {
        Console.Error.WriteLine("SwissFM non può partire: la banca dati "+db.ManagementPath+" è di una versione precedente (manca "+string.Join(", ",db.Status().Missing())+"). Eseguire 3_Aggiorna_database.cmd (oppure --prepare): prepara una copia aggiornata e lascia intatto l'originale.");
        Environment.ExitCode=1;return;
    }
}
try
{
    using (var conn=localRegistry?db.GeoRead():db.Read()) SqliteStore.RequireSecureNativeSqlite(conn);
    using (var check=db.Read()) SqliteStore.Count(check,null,"SELECT COUNT(*) FROM sqlite_master");
}
catch(Microsoft.Data.Sqlite.SqliteException ex)
{
    Console.Error.WriteLine("SwissFM non può partire: "+db.ManagementPath+(localRegistry?" o il GeoPackage":"")+" non è una banca dati leggibile, oppure è danneggiato o in uso esclusivo da un altro programma. Ripristinare l'ultima copia di sicurezza. (Dettaglio: "+ex.Message+")");
    Environment.ExitCode=1;return;
}
// v0.4.25: on a current database the journal mode (WAL) and the journal index are imposed at every start. A file that cannot
// be written (read-only) is served as it is, with a warning.
try
{
    if(db.Status().Current)
    {
        string? journal=db.EnsureWal();
        if(!"wal".Equals(journal,StringComparison.OrdinalIgnoreCase))
            Console.WriteLine("ATTENZIONE: la banca dati non è in modalità WAL (modo attuale: "+(journal??"sconosciuto")+"): le scritture saranno più lente e le letture possono attendere.");
        db.EnsureOperationalIndexes();
    }
}
catch(Microsoft.Data.Sqlite.SqliteException ex)
{
    Console.WriteLine("ATTENZIONE: non è stato possibile impostare la modalità WAL e gli indici (file in sola lettura o in uso): "+ex.Message);
}
if(!localRegistry) Console.WriteLine("Registro edifici: nessun GeoPackage in "+db.GeoPackagePath+". Ricerca online nel registro federale (geo.admin.ch); sulla mappa solo gli edifici dei portafogli.");
// Stop here with a clear message when the management DB was not upgraded to this version.
try { db.RequireCurrentSchema(); }
catch(Exception ex) when(ex is InvalidOperationException or InvalidDataException){Console.Error.WriteLine("SwissFM non può partire: "+ex.Message);Environment.ExitCode=1;return;}
catch(Microsoft.Data.Sqlite.SqliteException ex)
{
    Console.Error.WriteLine("SwissFM non può partire: "+db.ManagementPath+" non è una banca dati leggibile, oppure è danneggiata. Ripristinare l'ultima copia di sicurezza. (Dettaglio: "+ex.Message+")");
    Environment.ExitCode=1;return;
}
var builder=WebApplication.CreateBuilder(openBrowser?Array.Empty<string>():args);
// v0.4.18: the start is told in the program's own words ("SwissFM Geo è pronto"). The framework's English lines are left out,
// and so is its thirty-line trace when the port is taken: that case has its own sentence below. Set here, not in
// appsettings.json, so that a settings file copied from an older version cannot bring them back.
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime",LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host",LogLevel.None);
builder.WebHost.ConfigureKestrel(o=>
{
    o.ListenLocalhost(8765);
    o.AddServerHeader=false;
    o.Limits.MaxRequestBodySize=1_048_576;
    o.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(12);
    o.Limits.KeepAliveTimeout=TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton(db);
// v0.4.28: gzip and brotli for the text files of the interface only (the middleware is attached to the static files, see below)
builder.Services.AddResponseCompression(o=>o.MimeTypes=new[]{"text/javascript","application/javascript","text/css","image/svg+xml","application/json"});
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<FinancialService>();
builder.Services.AddSingleton<PortfolioService>();
builder.Services.AddSingleton<FacilityService>();
builder.Services.AddSingleton<OperationsService>();
builder.Services.AddSingleton<ConditionService>();
builder.Services.AddSingleton<TelemetryService>();
builder.Services.AddSingleton<AlarmService>();
builder.Services.AddSingleton<EnergyAnalyticsService>();
builder.Services.AddSingleton<EnergyOverviewService>();
builder.Services.AddSingleton<RegistryCompareService>();
builder.Services.AddSingleton<ContractService>();
builder.Services.AddSingleton<DiagnosticsService>();
// v0.4.20: the map of the portfolio (every page as a theme) and the position of a building
builder.Services.AddSingleton(sp=>new MapService(db,sp.GetRequiredService<OperationsService>(),sp.GetRequiredService<ContractService>(),SwissCrs.ToWgs,SwissCrs.ToLv95));
builder.Services.AddHostedService<AlarmHostedService>();
// v0.4.30: live telemetry (outbound MQTT client, off unless SWISSFM_MQTT_HOST is set) and the estimate of the people present
builder.Services.AddSingleton<LiveTelemetryStatus>();
builder.Services.AddSingleton<LiveTelemetryService>();
builder.Services.AddSingleton<OccupancyService>();
builder.Services.AddHostedService<LiveTelemetryHostedService>();
builder.Services.AddHostedService<OccupancyHostedService>();
// v0.4.31: pulls the readings kept by the sensor collector (outbound HTTP, off unless SWISSFM_COLLECTOR_URL is set)
builder.Services.AddHostedService<CollectorPullHostedService>();
builder.Services.AddSingleton(new LedgerService(db,parityVerified:false));
builder.Services.AddSingleton<GeoCatalogue>();
builder.Services.AddSingleton<BuildingDossierService>();
builder.Services.AddSingleton<CartographyService>();
builder.Services.AddSingleton<GeoSearchService>();
builder.Services.AddSingleton<CredentialLimiter>();
const string ActorItem="swissfm.actor";   // v0.4.25: HttpContext.Items key of the actor found by the write guard
// v0.4.25: a singleton HttpClient keeps its connections for ever and never sees a changed DNS answer: the pool is renewed every 10 minutes.
static HttpClient NewRegistryClient()=>new(new SocketsHttpHandler{PooledConnectionLifetime=TimeSpan.FromMinutes(10)});
builder.Services.AddSingleton(sp=>new FederalReaClient(NewRegistryClient(), Environment.GetEnvironmentVariable("SWISSFM_CONTACT")??""));
builder.Services.AddSingleton(sp=>new OnlineRegistry(NewRegistryClient(), Environment.GetEnvironmentVariable("SWISSFM_CONTACT")??""));
// v0.4.19: a request the framework cannot bind raises an exception, so that the answer carries a sentence (it had no text)
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o=>o.ThrowOnBadRequest=true);
builder.Services.ConfigureHttpJsonOptions(o=>
{
    o.SerializerOptions.PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.PropertyNameCaseInsensitive=true;
});
var app=builder.Build();
var loginWorkers = new SemaphoreSlim(3,3);

// No remote binding or configurable wildcard listening in this preview.
app.Use(async(ctx,next)=>
{
    // Set on every response, including the early rejections below.
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Referrer-Policy"]="no-referrer";
    ctx.Response.Headers["X-Frame-Options"]="DENY";
    ctx.Response.Headers["Cache-Control"]="no-store";
    ctx.Response.Headers["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self'; " +
        "img-src 'self' data: blob: https://*.geo.admin.ch; connect-src 'self' https://*.geo.admin.ch https://api3.geo.admin.ch; " +
        "worker-src 'self' blob:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
    // v0.4.19 (independent verification): the server accepts "post" as well as "POST" and routes it the same, while the checks below
    // (origin, CSRF, the guard on texts) compare the method exactly: a lower-case method went through all of them, and "head" on a page
    // ended in an internal error. A method is case-sensitive (RFC 9110): any other spelling is not a method this program has.
    if(ctx.Request.Method!=ctx.Request.Method.ToUpperInvariant())
    {
        ctx.Response.StatusCode=405;
        if(ctx.Request.Path.StartsWithSegments("/api"))await ctx.Response.WriteAsJsonAsync(ErrorBody("Metodo della richiesta non ammesso.",ctx,405));
        return;
    }
    var hostname=ctx.Request.Host.Host;
    if(hostname is not ("127.0.0.1" or "localhost")) {ctx.Response.StatusCode=400;return;}
    if(ctx.Request.Method is "POST" or "PUT" or "PATCH" or "DELETE")
    {
        string? origin=ctx.Request.Headers.Origin.FirstOrDefault();
        if(origin!=null && origin!=$"{ctx.Request.Scheme}://{ctx.Request.Host}")
        {ctx.Response.StatusCode=403;return;}
        if(ctx.Request.Path.StartsWithSegments("/api") &&
           ctx.Request.Path!="/api/auth/login")
        {
            var user=ctx.RequestServices.GetRequiredService<AuthService>()
                .FromCookie(ctx.Request.Cookies[CookieName]);
            if(user is null){ctx.Response.StatusCode=401;return;}
            ctx.Items[ActorItem]=user;   // v0.4.25: one lookup (one connection) per request; RequireActor reuses it
            if(!AuthService.ValidateCsrf(user,ctx.Request.Headers["X-CSRF-Token"]))
            {
                // v0.4.28 (TM-07): a refusal for a missing or wrong CSRF token of a signed-in user is recorded (throttled), like the other 403
                ctx.RequestServices.GetRequiredService<AuthService>().RecordDenied(user,ctx.Request.Method,ctx.Request.Path.Value??"","CSRF_TOKEN");
                ctx.Response.StatusCode=403;return;
            }
        }
    }
    try
    {
        await next();
        // v0.4.19: an answer of refusal that the framework (or a route) left without a text gets one, like every other answer.
        // A 400 or 415 before the route (empty body, wrong type of a field, missing Content-Type), or a 404 for an address that matches
        // no route (/orders/abc), had no text at all. Other codes keep their empty answer on purpose: the same 401 for a wrong password
        // and an unknown user, 410 for the old routes.
        if(ctx.Response.StatusCode is 400 or 404 or 405 or 413 or 415&&!ctx.Response.HasStarted&&ctx.Request.Path.StartsWithSegments("/api")&&
           ctx.Response.ContentLength is null&&string.IsNullOrEmpty(ctx.Response.ContentType))
            await ctx.Response.WriteAsJsonAsync(ErrorBody(EmptyRefusal(ctx.Response.StatusCode),ctx,ctx.Response.StatusCode));
    }
    catch(Exception ex)
    {
        // v0.4.28: the client closed the tab or reloaded while the program was waiting: nothing to answer, nothing to alarm about (one line, no trace)
        if(ex is OperationCanceledException&&ctx.RequestAborted.IsCancellationRequested)
        {
            app.Logger.LogInformation("Request cancelled by the client {Method} {Path} RequestId={RequestId}",ctx.Request.Method,ctx.Request.Path,ctx.TraceIdentifier);
            return;
        }
        if(ctx.Response.HasStarted){app.Logger.LogError(ex,"Failure after headers sent");throw;}
        // v0.4.19: a request the framework refused before the route (body over 1 MiB with chunked transfer, a body that cannot be bound
        // to the route's data, a type of content that is not JSON) is a refusal, not an internal error: it answered 500 or 400 without text.
        if(ex is BadHttpRequestException bad)
        {
            int code=bad.StatusCode==StatusCodes.Status413PayloadTooLarge?400:bad.StatusCode is >=400 and <500?bad.StatusCode:400;
            string sentence=bad.StatusCode==StatusCodes.Status413PayloadTooLarge?"La richiesta è troppo grande (oltre 1 MiB).":
                bad.StatusCode==StatusCodes.Status415UnsupportedMediaType?EmptyRefusal(415):
                bad.InnerException is JsonException json?InputGuard.Unreadable(json.Path):
                bad.Message.StartsWith("Implicit body",StringComparison.Ordinal)||bad.Message.Contains("from body",StringComparison.Ordinal)?"La richiesta è vuota: mancano i dati da salvare.":
                InputGuard.Unreadable(null);
            app.Logger.LogWarning("Request rejected {Status} {Method} {Path} RequestId={RequestId}: {Reason}",code,ctx.Request.Method,ctx.Request.Path,ctx.TraceIdentifier,bad.Message);
            ctx.Response.StatusCode=code;
            await ctx.Response.WriteAsJsonAsync(ErrorBody(sentence,ctx,code));
            return;
        }
        // Only exceptions raised by SwissFM code carry a message written for the user. The same
        // exception types thrown inside the framework or SQLite (schema names, internal state)
        // get a generic text and are logged with the request id instead.
        // A missing declaring type means a SwissFM helper inlined into the endpoint delegate.
        string? thrower=ex.TargetSite?.DeclaringType?.Assembly.GetName().Name;
        bool own=thrower is null||thrower.StartsWith("SwissFm",StringComparison.Ordinal);
        int status=ex switch {
            MissingSessionException=>401,UnauthorizedAccessException=>403,
            RegistryException registry=>registry.Status,RegistryDataException data=>data.Status,
            ArgumentException or FormatException or JsonException or OverflowException=>400,
            KeyNotFoundException or FileNotFoundException=>404,
            FeatureDisabledException=>503,   // v0.4.28: only a function switched off on purpose; any other NotSupportedException is a bug (falls to 500)
            InvalidOperationException=>own?409:500,
            SqliteException s when s.SqliteErrorCode==19=>409,
            SqliteException s when s.SqliteErrorCode is 5 or 6=>503,
            HttpRequestException=>502,   // v0.4.28: InvalidDataException is no longer a «federal service» error: it falls to 500 with its trace
            _=>500};
        // The federal register being down is not our failure: the person is told exactly that, with the service status code.
        string text=ex is RegistryException or RegistryDataException or DataIntegrityException or FeatureDisabledException?ex.Message:ex is HttpRequestException?"Servizio federale non disponibile o risposta non utilizzabile: nessun dato è stato letto":status>=500?"Operazione non disponibile":
            ex is SqliteException?"Conflitto con dati esistenti: duplicato o riferimento non valido":
            own?ex.Message:
            ex is JsonException readerError?InputGuard.Unreadable(readerError.Path):
            status switch {400=>"Richiesta non valida",403=>"Operazione non autorizzata",404=>"Risorsa non trovata",_=>"Richiesta non eseguibile"};
        if(ex is RegistryException or RegistryDataException) app.Logger.LogWarning("Federal register unavailable {Status} {Path}: {Message}",status,ctx.Request.Path,ex.Message);
        else if(ex is FeatureDisabledException) app.Logger.LogWarning("Function switched off {Path}: {Message}",ctx.Request.Path,ex.Message);
        else if(ex is DataIntegrityException integrity) app.Logger.LogError("Data integrity {Code} {Method} {Path} RequestId={RequestId}",integrity.Code,ctx.Request.Method,ctx.Request.Path,ctx.TraceIdentifier);
        else if(status>=500) app.Logger.LogError(ex,"Request failed {Method} {Path} RequestId={RequestId}",
            ctx.Request.Method,ctx.Request.Path,ctx.TraceIdentifier);
        // v0.4.19: a refusal is one line, without the trace (a malformed JSON wrote 24 lines); traces stay for real failures (500)
        // v0.4.25: an exception raised inside the framework (not by SwissFM code) is an error with its trace, whatever status it gets
        else if(!own) app.Logger.LogError(ex,"Framework exception {Status} {Method} {Path} RequestId={RequestId}",
            status,ctx.Request.Method,ctx.Request.Path,ctx.TraceIdentifier);
        else if(ex is SqliteException) app.Logger.LogWarning("Request rejected {Status} {Method} {Path} RequestId={RequestId}: {Reason}",
            status,ctx.Request.Method,ctx.Request.Path,ctx.TraceIdentifier,ex.GetType().Name);
        // v0.4.28 (TM-07): an authorization refusal of a signed-in user is recorded (user, route pattern; throttled, no message text, no data)
        if(ex is UnauthorizedAccessException)
        {
            string route=(ctx.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText??ctx.Request.Path.Value??"";
            ctx.RequestServices.GetRequiredService<AuthService>().RecordDenied(ctx.Items[ActorItem] as Actor,ctx.Request.Method,route,"FORBIDDEN");
        }
        ctx.Response.StatusCode=status;
        // v0.4.21: a far position says how to confirm it (code, field to send, distance); every other answer keeps its two fields
        if(ex is PositionFarException far&&status==409) await ctx.Response.WriteAsJsonAsync(far.Body(text,ctx.TraceIdentifier));
        else await ctx.Response.WriteAsJsonAsync(ErrorBody(text,ctx,status,ex switch{
            DataIntegrityException d=>d.Code,
            RegistryException r=>r.Status switch{429=>"REGISTRY_RATE_LIMIT",502=>"REGISTRY_BAD_RESPONSE",503=>"REGISTRY_UNAVAILABLE",_=>"REGISTRY_ERROR"},
            RegistryDataException=>"REGISTRY_BAD_RESPONSE",
            FeatureDisabledException=>"FEATURE_DISABLED",
            RuleConflictException rule=>rule.Code,
            _=>null}));
    }
});
// v0.4.28 · every refusal has the same three fields: error (the sentence), code (stable, for programs) and request_id.
static object ErrorBody(string error,HttpContext ctx,int status,string? code=null)=>new{error,code=code??status switch{
    400=>"BAD_REQUEST",401=>"UNAUTHENTICATED",403=>"FORBIDDEN",404=>"NOT_FOUND",405=>"METHOD_NOT_ALLOWED",409=>"CONFLICT",413=>"PAYLOAD_TOO_LARGE",
    415=>"UNSUPPORTED_MEDIA_TYPE",429=>"TOO_MANY_REQUESTS",502=>"BAD_GATEWAY",503=>"UNAVAILABLE",_=>status>=500?"INTERNAL_ERROR":"REFUSED"},request_id=ctx.TraceIdentifier};

// v0.4.19 · The sentence of a refusal that came without one, by its status code.
static string EmptyRefusal(int status)=>status switch {
    404=>"Risorsa non trovata.",413=>"La richiesta è troppo grande (oltre 1 MiB).",
    415=>"I dati devono essere inviati in formato JSON (application/json).",
    405=>"Metodo non ammesso per questo indirizzo.",
    _=>"Richiesta non valida: i dati inviati non sono completi o non sono leggibili."};

// v0.4.17: every text of every write is checked once, here, before the route reads it: no control characters, no text
// without a limit. The body is kept so that the route reads it again. The login is left out: a password is not a text to clean.
app.Use(async(ctx,next)=>
{
    if(ctx.Request.Method=="POST"&&ctx.Request.Path.StartsWithSegments("/api")&&ctx.Request.Path!="/api/auth/login"&&ctx.Request.ContentLength!=0)
    {
        if(ctx.Request.ContentLength>1_048_576)throw new ArgumentException("La richiesta è troppo grande (oltre 1 MiB).");
        // v0.4.28: the six POSTs that read the body by hand answered any Content-Type; the others answer 415. One check for all, before the body is read.
        if(!ctx.Request.HasJsonContentType())throw new BadHttpRequestException("Content-Type",StatusCodes.Status415UnsupportedMediaType);
        // v0.4.28: the framework buffer keeps only 30 KB in memory and then writes the body in clear to %TEMP%. The threshold is the body limit (1 MiB, already
        // imposed by Kestrel and by the checks here), so the body never reaches the disk.
        ctx.Request.EnableBuffering(bufferThreshold:1_048_576);
        using var mem=new MemoryStream();var chunk=new byte[81920];int read;
        while((read=await ctx.Request.Body.ReadAsync(chunk,ctx.RequestAborted))>0)
        {
            mem.Write(chunk,0,read);
            if(mem.Length>1_048_576)throw new ArgumentException("La richiesta è troppo grande (oltre 1 MiB).");
        }
        InputGuard.Json(mem.GetBuffer().AsSpan(0,(int)mem.Length),ctx.Request.ContentType);
        ctx.Request.Body.Position=0;
    }
    await next();
});

// v0.4.19: READY only while the database is there and readable. Otherwise 503 with a sentence in Italian (no paths); mode and
// ledger_attestation stay, so that "SwissFM is already running" is still recognised by --open.
app.MapGet("/api/health",()=>
{
    var seen=DbWatch.Check(db);
    if(seen.State==SqliteStore.DbState.Current)return Results.Ok(new {status="READY",backend="C# / ASP.NET Core",mode="LOCAL_PREVIEW",ledger_attestation="PARITY_NOT_VERIFIED"});
    return Results.Json(new {status="NOT_READY",reason=seen.Reason,message=DbWatch.Advice(seen),backend="C# / ASP.NET Core",mode="LOCAL_PREVIEW",ledger_attestation="PARITY_NOT_VERIFIED"},statusCode:503);
});
app.MapPost("/api/auth/login",async (HttpContext ctx,AuthService auth,CredentialLimiter limiter)=>
{
    // v0.4.4.3: a form posted by another site (text/plain, form-urlencoded) is refused before it is read.
    if(!ctx.Request.HasJsonContentType())return Results.StatusCode(415);
    var input=await ctx.Request.ReadFromJsonAsync<LoginRequest>() ?? throw new ArgumentException("Login mancante");
    string ip=ctx.Connection.RemoteIpAddress?.ToString()??"local";
    string name=(input.Username??"").Trim().ToLowerInvariant();
    // Malformed names can never match an account: reject them without hashing or tracking.
    if(!AuthService.UsernameValid(name) || input.Password is null)return Results.Unauthorized();
    if(!limiter.Reserve(ip,name))
    {
        auth.RecordLoginBlocked(name,"BLOCKED");
        app.Logger.LogWarning("Accesso sospeso per {User}: troppi tentativi sbagliati",name);
        return Results.StatusCode(429);
    }
    LoginSession? account;
    bool settled=false;
    try
    {
        if (!await loginWorkers.WaitAsync(0))
        {
            auth.RecordLoginBlocked(name,"BUSY");
            app.Logger.LogWarning("Accesso sospeso per {User}: server occupato",name);
            return Results.StatusCode(429);
        }
        try { account=auth.Login(name,input.Password); }
        finally { loginWorkers.Release(); }
        // Only wrong credentials count; a busy server or an aborted request does not.
        if(account is null)
        {
            limiter.Failure(ip,name);settled=true;
            // v0.4.28 (TM-07): the failure is written to the security log (user tried and reason, never the password)
            auth.RecordLoginFailure(name);
            app.Logger.LogWarning("Accesso rifiutato per {User}: credenziali errate",name);
            return Results.Unauthorized();
        }
        limiter.Success(ip,name);settled=true;
    }
    finally { if(!settled)limiter.Release(ip,name); }
    ctx.Response.Cookies.Append(CookieName,account.Token,new CookieOptions {
        HttpOnly=true,SameSite=SameSiteMode.Strict,Secure=ctx.Request.IsHttps,Path="/",MaxAge=TimeSpan.FromHours(8)});
    return Results.Ok(AuthService.SessionPayload(account.User.Id,account.User.Username,account.User.Role,account.User.DisplayName,account.Csrf));
});
app.MapGet("/api/auth/me",(HttpContext ctx,AuthService auth)=>
{
    var actor=RequireActor(ctx,auth);
    return Results.Ok(auth.SessionView(actor));
});
app.MapPost("/api/auth/me/display-name",(DisplayNameUpdate body,HttpContext ctx,AuthService auth)=>
{
    var actor=RequireActor(ctx,auth);
    return Results.Ok(auth.SetDisplayName(actor,actor.Id,body.DisplayName));
});
app.MapPost("/api/users/{uid:long}/display-name",(long uid,DisplayNameUpdate body,HttpContext ctx,AuthService auth)=>
{
    var actor=RequireActor(ctx,auth);
    return Results.Ok(auth.SetDisplayName(actor,uid,body.DisplayName));
});
app.MapPost("/api/auth/logout",(HttpContext ctx,AuthService auth)=>
{
    var actor=RequireActor(ctx,auth);
    auth.Logout(ctx.Request.Cookies[CookieName],actor);
    ctx.Response.Cookies.Delete(CookieName,new CookieOptions{Path="/",HttpOnly=true,SameSite=SameSiteMode.Strict});
    return Results.Ok(new{status="LOGGED_OUT"});
});
app.MapGet("/api/registry/mode",()=>Results.Ok(new{local=localRegistry,source=localRegistry?"GeoPackage locale":"Registro federale online (geo.admin.ch)"}));
// v0.4.3: one step for the administrator: read the building from the federal register and put it in the portfolio.
// v0.4.29: the manager does the same, but only on a portfolio assigned to him (the service checks it against the database: 403 otherwise); the analyst never.
app.MapPost("/api/buildings/add",async (HttpContext ctx,AuthService auth,FacilityService service,OnlineRegistry online)=>
{
    var actor=RequireActor(ctx,auth);
    if(actor.Role=="ANALYST") throw new UnauthorizedAccessException("Solo l'amministratore o il responsabile del portafoglio può aggiungere edifici");
    var bytes=await RequestBytes(ctx);
    var req=JsonSerializer.Deserialize<BuildingAdd>(bytes,ApiJson.Options)??throw new ArgumentException("Payload mancante");
    string key=IdempotencyKey(ctx),hash=Sha(bytes);
    // v0.4.26: the register is asked only for an EGID this database does not know yet (and not for a repeated request).
    NewBuildingFacts? facts=null;
    if(service.AddNeedsRegistry(actor,req,key,hash))
    {
        var b=await online.BuildingAsync(req.Egid,ctx.RequestAborted)??throw new KeyNotFoundException("Edificio non trovato nel registro federale");
        string address=string.Join(" ",new[]{b.Street,b.HouseNumber}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        string name=address.Length>0?address+(string.IsNullOrWhiteSpace(b.Designation)?"":" · "+b.Designation):b.Designation??"EGID "+b.Egid;
        var wgs=b.East is not null&&b.North is not null?SwissCrs.ToWgs(b.East.Value,b.North.Value):((double Lon,double Lat)?)null;
        facts=new NewBuildingFacts(name,b.Municipality,b.Canton,b.ConstructionYear,b.FootprintM2,b.East,b.North,wgs?.Lon,wgs?.Lat,b.ReferenceDate,b.CoordinateSource);
    }
    return Results.Ok(service.AddBuilding(actor,req,key,hash,facts));
});
// v0.4.29 «Togli dal portafoglio»: the building stays in the database and in the history, it only leaves the portfolio's lists. Idempotency-Key as for the add.
app.MapPost("/api/buildings/remove",async (HttpContext ctx,AuthService auth,FacilityService service)=>
{
    var actor=RequireActor(ctx,auth);
    var bytes=await RequestBytes(ctx);
    var req=JsonSerializer.Deserialize<BuildingRemove>(bytes,ApiJson.Options)??throw new ArgumentException("Payload mancante");
    return Results.Ok(service.RemoveBuilding(actor,req,IdempotencyKey(ctx),Sha(bytes)));
});
// v0.4.26: what the search results show for each EGID (known, in this portfolio, in another one). Administrator, and from v0.4.29 the manager of that portfolio.
app.MapGet("/api/portfolio/{pid:long}/egid-status",(long pid,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.EgidStatus(RequireActor(ctx,auth),pid,ctx.Request.Query["egids"].ToString())));
// v0.4.5 · comparison with the federal register. Reading the stored result is for everyone with access to the portfolio;
// asking the register needs the right to work on it; taking values over is for the administrator.
app.MapGet("/api/portfolio/{pid:long}/registry-check",(long pid,HttpContext ctx,AuthService auth,RegistryCompareService service)=>
    Results.Ok(service.Overview(RequireActor(ctx,auth),pid)));
app.MapGet("/api/portfolio/{pid:long}/building/{bid:long}/registry-history",(long pid,long bid,HttpContext ctx,AuthService auth,RegistryCompareService service)=>
    Results.Ok(service.History(RequireActor(ctx,auth),pid,bid)));
app.MapPost("/api/buildings/registry-check",async (RegistryCheckRequest req,HttpContext ctx,AuthService auth,RegistryCompareService service,OnlineRegistry online)=>
{
    var actor=RequireActor(ctx,auth);
    var due=service.Due(actor,req.PortfolioId,req.BuildingId);
    int asked=0,failed=0;string? stopped=null;
    foreach(var (building,egid) in due)
    {
        if(egid is null){service.Record(actor,req.PortfolioId,building,null,false);continue;}
        try
        {
            var b=await online.BuildingAsync(egid.Value,ctx.RequestAborted);asked++;
            service.Record(actor,req.PortfolioId,building,b is null?null:ToFacts(b),b is not null);
        }
        catch(RegistryException ex)
        {
            // The local request limit ends the batch; any other failure is noted on the building and the batch goes on.
            if(ex.Status==429){stopped=ex.Message;break;}
            failed++;service.RecordFailure(actor,req.PortfolioId,building,ex.Message);
        }
    }
    return Results.Ok(new{requested=due.Count,asked,failed,stopped,overview=service.Overview(actor,req.PortfolioId)});
});
app.MapPost("/api/buildings/registry-apply",(RegistryApply req,HttpContext ctx,AuthService auth,RegistryCompareService service)=>
    Results.Ok(service.Apply(RequireActor(ctx,auth),req)));
app.MapGet("/api/fm/{pid:long}/diagnostics",(long pid,HttpContext ctx,AuthService auth,DiagnosticsService service)=>
    Results.Ok(service.Board(RequireActor(ctx,auth),pid,OptionalLong(ctx.Request,"building"))));
app.MapGet("/api/portfolio/{pid:long}/building/{bid:long}/membership",(long pid,long bid,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.Membership(RequireActor(ctx,auth),pid,bid)));
app.MapPost("/api/buildings/membership-start",(MembershipStart req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.SetMembershipStart(RequireActor(ctx,auth),req)));
if(!localRegistry)
{
    // Same routes and same shapes as the local archive, answered from the federal register or left empty.
    // Signed-in users only: every call here leaves this computer.
    app.MapGet("/api/geo/status",()=>Results.Ok(new{status="ONLINE",buildings=0,source="Registro federale online (geo.admin.ch) · solo ricerche mirate",source_date=(string?)null,crs="EPSG:2056",financial_records="NOT_IMPORTED"}));
    app.MapGet("/api/geo/municipalities",()=>Results.Ok(Array.Empty<object>()));
    app.MapGet("/api/geo/layers",()=>Results.Ok(GeoCatalogue.Layers()));
    app.MapGet("/api/geo/search-filters",()=>Results.Ok(new{municipalities=Array.Empty<object>(),categories=Array.Empty<object>()}));
    app.MapGet("/api/geo/search-v2",async (HttpContext ctx,AuthService auth,OnlineRegistry online)=>
        {RequireActor(ctx,auth);return Results.Ok(await online.SearchAsync(ctx.Request.Query["q"].ToString(),ctx.RequestAborted));});
    app.MapGet("/api/geo/search",async (HttpContext ctx,AuthService auth,OnlineRegistry online)=>
        {RequireActor(ctx,auth);return Results.Ok(await online.SearchAsync(ctx.Request.Query["q"].ToString(),ctx.RequestAborted));});
    app.MapGet("/api/geo/building",async (HttpContext ctx,AuthService auth,OnlineRegistry online)=>
        {RequireActor(ctx,auth);return Results.Ok(await online.BuildingAsync(QueryLong(ctx.Request,"egid"),ctx.RequestAborted)??throw new KeyNotFoundException("Edificio non trovato nel registro federale"));});
    app.MapGet("/api/geo/building-dossier",async (HttpContext ctx,AuthService auth,OnlineRegistry online)=>
        {RequireActor(ctx,auth);return Results.Ok(await online.DossierAsync(QueryLong(ctx.Request,"egid"),ctx.RequestAborted));});
    app.MapGet("/api/geo/viewport",()=>Results.Ok(new{type="FeatureCollection",features=Array.Empty<object>(),
        metadata=new{total_in_bbox=0,represented_buildings=0,truncated=false,aggregation="none"}}));
    app.MapGet("/api/geo/coordinates",(HttpRequest r)=>Results.Ok(CartographyService.ParseCoordinate(r.Query["q"].ToString())));
    app.MapGet("/api/geo/area-summary",()=>Results.Ok(new{total_buildings=0,without_category=0,categories=Array.Empty<object>(),
        warning="Senza archivio locale il conteggio degli edifici nella vista non è disponibile."}));
    app.MapGet("/api/geo/federal-rea",async (HttpContext ctx,AuthService auth,OnlineRegistry online)=>
        {RequireActor(ctx,auth);return Results.Ok(await online.DossierAsync(QueryLong(ctx.Request,"egid"),ctx.RequestAborted));});
}
else
{
// Public catalog: GeoPackage is strictly read-only; public costs are never shown.
app.MapGet("/api/geo/status",(GeoCatalogue g)=>Results.Ok(g.Status()));
app.MapGet("/api/geo/municipalities",(GeoCatalogue g)=>Results.Ok(g.Municipalities()));
app.MapGet("/api/geo/layers",()=>Results.Ok(GeoCatalogue.Layers()));
// Address/house-number search is a distinct API; preserve the original EGID/municipality endpoint.
app.MapGet("/api/geo/search-filters",(GeoSearchService g)=>Results.Ok(g.Filters()));
app.MapGet("/api/geo/search-v2",(HttpRequest r,GeoSearchService g)=>Results.Ok(g.Search(
    r.Query["q"].ToString(),QueryInt(r,"page",1),QueryInt(r,"page_size",20),
    r.Query["municipality_code"].ToString(),
    OptionalInt(r,"category"))));
app.MapGet("/api/geo/search",(HttpRequest r,GeoCatalogue g)=>Results.Ok(g.Search(r.Query["q"].ToString(),QueryInt(r,"limit",25))));
app.MapGet("/api/geo/building",(HttpRequest r,GeoCatalogue g)=>Results.Ok(g.Building(QueryLong(r,"egid"))));
app.MapGet("/api/geo/building-dossier",(HttpRequest r,BuildingDossierService g)=>Results.Ok(g.Get(QueryLong(r,"egid"))));
app.MapGet("/api/geo/viewport",(HttpRequest r,GeoCatalogue g)=>Results.Ok(g.Viewport(
    r.Query["bbox"].ToString(),QueryDouble(r,"zoom",10),QueryInt(r,"limit",750),r.Query["municipality"].ToString(),
    OptionalInt(r,"category"),OptionalInt(r,"year_min"),OptionalInt(r,"year_max"),
    OptionalDouble(r,"sup_min"),OptionalDouble(r,"sup_max"))));
// Public cartographic operations on REA point coordinates only. No private portfolio data.
app.MapGet("/api/geo/coordinates",(HttpRequest r)=>Results.Ok(CartographyService.ParseCoordinate(r.Query["q"].ToString())));
app.MapGet("/api/geo/area-summary",(HttpRequest r,CartographyService g)=>Results.Ok(g.AreaSummary(
    r.Query["bbox"].ToString(),OptionalInt(r,"category"),OptionalInt(r,"year_min"),OptionalInt(r,"year_max"),
    OptionalDouble(r,"sup_min"),OptionalDouble(r,"sup_max"))));
app.MapGet("/api/geo/federal-rea",async (HttpRequest r,AuthService auth,GeoCatalogue g,FederalReaClient fed)=>
{
    // v0.4.4.3: this call leaves the computer, so it is for signed-in users only, as in the online mode.
    RequireActor(r.HttpContext,auth);
    long id=QueryLong(r,"egid");g.Building(id);
    return Results.Ok(await fed.FindAsync(id,r.HttpContext.RequestAborted));
});
}
// Private APIs require actor and explicit portfolio scope on every request.
app.MapGet("/api/portfolios",(HttpContext ctx,AuthService auth,PortfolioService p)=>Results.Ok(p.Portfolios(RequireActor(ctx,auth))));
app.MapGet("/api/portfolio/{pid:long}/overview",(long pid,HttpContext ctx,AuthService auth,PortfolioService p)=>
    Results.Ok(p.Overview(RequireActor(ctx,auth),pid,QueryInt(ctx.Request,"year",SwissClock.CurrentYear),ctx.Request.Query["region"].ToString() is {Length:>0} x ? x : "TI")));
app.MapGet("/api/portfolio/{pid:long}/building/{bid:long}/management",(long pid,long bid,HttpContext ctx,AuthService auth,PortfolioService p)=>
    Results.Ok(p.Management(RequireActor(ctx,auth),pid,bid,QueryInt(ctx.Request,"year",SwissClock.CurrentYear),QueryInt(ctx.Request,"page",1))));
app.MapPost("/api/portfolios",(PortfolioCreate req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.CreatePortfolio(RequireActor(ctx,auth),req)));
app.MapPost("/api/membership",(MembershipCreate req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.AssignBuilding(RequireActor(ctx,auth),req)));
app.MapPost("/api/membership/close",(MembershipClose req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.CloseMembership(RequireActor(ctx,auth),req)));
app.MapPost("/api/areas",(AreaCreate req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.AddArea(RequireActor(ctx,auth),req)));
app.MapPost("/api/areas/close",(AreaClose req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.CloseArea(RequireActor(ctx,auth),req)));
app.MapPost("/api/assets",async (HttpContext ctx,AuthService auth,FacilityService service)=>
{
    var bytes=await RequestBytes(ctx);
    var req=JsonSerializer.Deserialize<CreateAsset>(bytes,ApiJson.Options) ?? throw new ArgumentException("Payload mancante");
    var output=service.CreateAsset(RequireActor(ctx,auth),req,IdempotencyKey(ctx),Sha(bytes));
    return Results.Ok(output);
});
app.MapPost("/api/meters",(MeterCreate req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.CreateMeter(RequireActor(ctx,auth),req)));
app.MapPost("/api/meters/consumption",(MeterReading req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.AddMeterReading(RequireActor(ctx,auth),req)));
app.MapPost("/api/contracts",(ContractCreate req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.CreateContract(RequireActor(ctx,auth),req)));
app.MapPost("/api/controls",(ControlCreate req,HttpContext ctx,AuthService auth,FacilityService service)=>
    Results.Ok(service.CreateControl(RequireActor(ctx,auth),req)));
app.MapPost("/api/documents",async (HttpContext ctx,AuthService auth,FinancialService f)=>
{
    var bytes=await RequestBytes(ctx);
    var req=JsonSerializer.Deserialize<InvoiceCreate>(bytes,ApiJson.Options)??throw new ArgumentException("Documento mancante");
    return Results.Ok(f.CreateInvoice(RequireActor(ctx,auth),req,IdempotencyKey(ctx),Sha(bytes)));
});
app.MapPost("/api/documents/{id:long}/verify",async (long id,HttpContext ctx,AuthService auth,FinancialService f)=>
{
    var bytes=await RequestBytes(ctx);
    var req=JsonSerializer.Deserialize<InvoiceVerify>(bytes,ApiJson.Options)??throw new ArgumentException("Verifica mancante");
    return Results.Ok(f.VerifyInvoice(RequireActor(ctx,auth),id,req,IdempotencyKey(ctx),Sha(bytes)));
});
// v0.4.6 · reject (or withdraw) a pending invoice with one click, and the suggestions for the "Nuova fattura" window.
app.MapPost("/api/documents/{id:long}/reject",async (long id,HttpContext ctx,AuthService auth,FinancialService f)=>
{
    var bytes=await RequestBytes(ctx);
    var req=JsonSerializer.Deserialize<InvoiceReject>(bytes,ApiJson.Options)??throw new ArgumentException("Motivo mancante");
    return Results.Ok(f.RejectInvoice(RequireActor(ctx,auth),id,req,IdempotencyKey(ctx),Sha(bytes)));
});
// v0.4.8 · contracts with their notice dates, and the data those dates need.
app.MapGet("/api/fm/{pid:long}/contracts",(long pid,HttpContext ctx,AuthService auth,ContractService service)=>
    Results.Ok(service.List(RequireActor(ctx,auth),pid,OptionalLong(ctx.Request,"building"))));
app.MapPost("/api/fm/contract-notice",(ContractNotice req,HttpContext ctx,AuthService auth,ContractService service)=>
    Results.Ok(service.SetNotice(RequireActor(ctx,auth),req)));
// v0.4.10 · what was decided for the running term of a contract: renew, terminate, renegotiate, or take the decision back.
app.MapPost("/api/fm/contract-decision",(ContractDecision req,HttpContext ctx,AuthService auth,ContractService service)=>
    Results.Ok(service.Decide(RequireActor(ctx,auth),req)));
// v0.4.29 · a late notice (received by the last day of the last term passed) waits for a second person: confirm or reject.
app.MapPost("/api/fm/contract-late",(ContractLateResolve req,HttpContext ctx,AuthService auth,ContractService service)=>
    Results.Ok(service.ResolveLate(RequireActor(ctx,auth),req)));
app.MapGet("/api/fm/{pid:long}/invoice-duplicates",(long pid,HttpContext ctx,AuthService auth,FinancialService f)=>
    Results.Ok(f.InvoiceDuplicates(RequireActor(ctx,auth),pid,ctx.Request.Query["supplier"],ctx.Request.Query["ref"],ctx.Request.Query["amount"],ctx.Request.Query["date"])));
app.MapGet("/api/fm/{pid:long}/invoice-context",(long pid,HttpContext ctx,AuthService auth,FinancialService f)=>
    Results.Ok(f.InvoiceContext(RequireActor(ctx,auth),pid,OptionalLong(ctx.Request,"building"))));
app.MapPost("/api/ledger/reconcile",(Reconcile req,HttpContext ctx,AuthService auth,LedgerService l)=>
    Results.Ok(l.Reconcile(RequireActor(ctx,auth),req)));
// SwissFM v0.3.0: private work orders, documented maintenance, budgets and evidence.
app.MapGet("/api/fm/service-codes",(HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.ServiceCodes(RequireActor(ctx,auth))));
app.MapGet("/api/fm/{pid:long}/queue",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.DailyQueue(RequireActor(ctx,auth),pid,ctx.Request.Query["as_of"].ToString() is {Length:>0} date ? date : DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"))));
app.MapGet("/api/fm/{pid:long}/building/{bid:long}",(long pid,long bid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.BuildingOperations(RequireActor(ctx,auth),pid,bid,QueryInt(ctx.Request,"year",DateTime.Today.Year),QueryInt(ctx.Request,"page",1))));
app.MapGet("/api/fm/{pid:long}/orders",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.ListOrders(RequireActor(ctx,auth),pid,
        QueryOpt(ctx.Request,"status",80),QueryOpt(ctx.Request,"priority",20),
        OptionalLong(ctx.Request,"building"),QueryOpt(ctx.Request,"q",80),
        QueryOptBool(ctx.Request,"overdue"),QueryInt(ctx.Request,"page",1),
        QueryInt(ctx.Request,"page_size",50),QueryOpt(ctx.Request,"sort",20),QueryOpt(ctx.Request,"dir",8),
        QueryOpt(ctx.Request,"mine",12),QueryOpt(ctx.Request,"due_from",10),QueryOpt(ctx.Request,"due_to",10))));
app.MapGet("/api/fm/{pid:long}/orders/counts",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.OrderCounts(RequireActor(ctx,auth),pid,OptionalLong(ctx.Request,"building"))));
app.MapGet("/api/fm/{pid:long}/assignees",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.Assignees(RequireActor(ctx,auth),pid)));
app.MapGet("/api/fm/{pid:long}/condition/board",(long pid,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.Board(RequireActor(ctx,auth),pid,ctx.Request.Query.TryGetValue("building",out var b)&&long.TryParse(b.ToString(),NumberStyles.Integer,CultureInfo.InvariantCulture,out long bid)?bid:null)));
app.MapPost("/api/fm/condition/assess",(ConditionAssess dto,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.Assess(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/condition/lifecycle",(LifecycleSet dto,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.SetLifecycle(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/investments",(InvestmentCreate dto,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.CreateInvestment(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/investments/action",(InvestmentAction dto,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.ActOnInvestment(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/renewal-fund",(FundSnapshot dto,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.RecordFund(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/renewal-fund/withdraw",(FundWithdraw dto,HttpContext ctx,AuthService auth,ConditionService condition)=>
    Results.Ok(condition.WithdrawFund(RequireActor(ctx,auth),dto)));
app.MapGet("/api/fm/{pid:long}/costs/board",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.CostBoard(RequireActor(ctx,auth),pid,QueryInt(ctx.Request,"year",DateTime.Today.Year))));
app.MapGet("/api/fm/{pid:long}/buildings/status",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.BuildingStatus(RequireActor(ctx,auth),pid)));
// v0.4.20 «la mappa al centro»: the seven themes of every building in one read, the same as a file for QGIS, and the position of a building
app.MapGet("/api/fm/{pid:long}/map",(long pid,HttpContext ctx,AuthService auth,MapService map)=>
    Results.Ok(map.Build(RequireActor(ctx,auth),pid,ctx.Request.Query["year"].ToString().Length==0?null:QueryInt(ctx.Request,"year",0))));
app.MapGet("/api/fm/{pid:long}/map.geojson",(long pid,HttpContext ctx,AuthService auth,MapService map)=>
{
    var file=map.GeoJson(RequireActor(ctx,auth),pid,ctx.Request.Query["year"].ToString().Length==0?null:QueryInt(ctx.Request,"year",0));
    ctx.Response.Headers.ContentDisposition=$"attachment; filename=\"{file.FileName}\"";
    return Results.Bytes(file.Bytes,"application/geo+json; charset=utf-8");
});
// v0.4.20: the position of a building and every change of it in this portfolio (the latest first), for «Torna alla posizione precedente»
app.MapGet("/api/fm/{pid:long}/buildings/{bid:long}/positions",(long pid,long bid,HttpContext ctx,AuthService auth,MapService map)=>
    Results.Ok(map.Positions(RequireActor(ctx,auth),pid,bid)));
app.MapPost("/api/fm/buildings/position",(BuildingPositionSet dto,HttpContext ctx,AuthService auth,MapService map)=>
    Results.Ok(map.SetPosition(RequireActor(ctx,auth),dto)));
app.MapGet("/api/fm/{pid:long}/inbox",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.Inbox(RequireActor(ctx,auth),pid)));
// v0.4.16: what the forms of the building sheet offer to choose from, instead of numbers typed by hand
app.MapGet("/api/fm/{pid:long}/choices",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.Choices(RequireActor(ctx,auth),pid,long.TryParse(ctx.Request.Query["building"].ToString(),NumberStyles.Integer,CultureInfo.InvariantCulture,out var building)?building:throw new ArgumentException("Indicare l'edificio."))));
// v0.4.15: the full list behind "Da approvare", one page at a time
// v0.4.19: a page number or a page size that is not a whole number (abc, 1.5, repeated, too large) is refused in words instead of
// being read as page 1; `after` continues after the last line of the previous page (the key given as `next`).
app.MapGet("/api/fm/{pid:long}/approvals",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
{
    var actor=RequireActor(ctx,auth);
    int Whole(string key,int fallback,string what){try{return QueryInt(ctx.Request,key,fallback);}catch(ArgumentException){throw new ArgumentException(what);}}
    int page=Whole("page",1,"Numero di pagina non valido: scrivere un numero intero da 1 a 100000.");
    int size=Whole("page_size",25,"Le righe per pagina vanno da 1 a 100: scrivere un numero intero.");
    var after=ctx.Request.Query["after"];
    if(after.Count>1)throw new ArgumentException("Punto da cui continuare l'elenco non valido: tornare alla prima pagina.");
    return Results.Ok(ops.Approvals(actor,pid,ctx.Request.Query["kind"].ToString(),page,size,after.Count==1?after.ToString():null));
});
app.MapGet("/api/fm/{pid:long}/orders/{oid:long}",(long pid,long oid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.GetOrder(RequireActor(ctx,auth),pid,oid)));
app.MapGet("/api/fm/{pid:long}/orders/{oid:long}/events",(long pid,long oid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.OrderEvents(RequireActor(ctx,auth),pid,oid)));
app.MapGet("/api/fm/{pid:long}/plans",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.ListPlans(RequireActor(ctx,auth),pid,QueryOpt(ctx.Request,"status",40),
        OptionalLong(ctx.Request,"building"),QueryInt(ctx.Request,"page",1),QueryInt(ctx.Request,"page_size",50))));
app.MapGet("/api/fm/{pid:long}/controls",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.ListControls(RequireActor(ctx,auth),pid,QueryOpt(ctx.Request,"result",80),
        OptionalLong(ctx.Request,"building"),QueryInt(ctx.Request,"page",1),QueryInt(ctx.Request,"page_size",50))));
app.MapPost("/api/fm/orders",async (HttpContext ctx,AuthService auth,OperationsService ops)=>
{
    var bytes=await RequestBytes(ctx);
    var dto=JsonSerializer.Deserialize<WorkOrderCreate>(bytes,ApiJson.Options)??throw new ArgumentException("Intervento non trovato in questo portafoglio: controllare il numero.");
    return Results.Ok(ops.CreateOrder(RequireActor(ctx,auth),dto,IdempotencyKey(ctx),Sha(bytes)));
});
app.MapPost("/api/fm/orders/transition",(WorkOrderTransition dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.Transition(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/orders/time",(WorkTimeCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.RecordTime(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/orders/material",(WorkMaterialCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.RecordMaterial(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/plans",(MaintenancePlanCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.CreatePlan(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/plans/action",(PlanAction dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.UpdatePlan(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/asset-specs",(AssetSpecUpsert dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.UpsertSpec(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/suppliers",(SupplierCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.CreateSupplier(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/contract-terms",(ContractTermsCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.SetContractTerms(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/meter-indexes",(MeterIndexCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.AddMeterIndex(RequireActor(ctx,auth),dto)));
// v0.4.12 · the readings of a building's meters, and taking out one entered by mistake.
app.MapGet("/api/fm/{pid:long}/meter-readings",(long pid,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.MeterReadings(RequireActor(ctx,auth),pid,QueryLong(ctx.Request,"building"))));
app.MapPost("/api/fm/meter-indexes/annul",(MeterIndexAnnul dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.AnnulMeterIndex(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/budgets",(BudgetCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.CreateBudget(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/budgets/approve",(BudgetApprove dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.ApproveBudget(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/budgets/withdraw",(BudgetWithdraw dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.WithdrawBudget(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/evidence",(EvidenceCreate dto,HttpContext ctx,AuthService auth,OperationsService ops)=>
    Results.Ok(ops.UploadEvidence(RequireActor(ctx,auth),dto)));
app.MapGet("/api/fm/{pid:long}/evidence/{eid:long}",(long pid,long eid,HttpContext ctx,AuthService auth,OperationsService ops)=>
{
    var blob=ops.DownloadEvidence(RequireActor(ctx,auth),pid,eid);
    return Results.File(blob.Bytes,blob.Media,blob.FileName,enableRangeProcessing:false);
});
// SwissFM v0.3.1 telemetry: strictly private, portfolio+building scoped, manual/documented import only.
app.MapGet("/api/fm/telemetry/catalog",(HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    { RequireActor(ctx,auth); return Results.Ok(telemetry.Catalogue()); });
app.MapGet("/api/fm/{pid:long}/telemetry/building/{bid:long}",
    (long pid,long bid,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.Building(RequireActor(ctx,auth),pid,bid)));
app.MapGet("/api/fm/{pid:long}/telemetry/series",
    (long pid,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.Series(RequireActor(ctx,auth),pid,QueryLong(ctx.Request,"point_id"),
        ctx.Request.Query["from"].ToString(),ctx.Request.Query["to"].ToString(),QueryInt(ctx.Request,"limit",500))));
app.MapGet("/api/fm/{pid:long}/telemetry/consumption",
    (long pid,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.Consumption(RequireActor(ctx,auth),pid,QueryLong(ctx.Request,"point_id"),
        ctx.Request.Query["from"].ToString(),ctx.Request.Query["to"].ToString())));
app.MapPost("/api/fm/telemetry/devices",
    (TelemetryDeviceCreate dto,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.AddDevice(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/telemetry/points",
    (TelemetryPointCreate dto,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.AddPoint(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/telemetry/samples",
    (TelemetrySampleBatch dto,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.AddSamples(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/telemetry/degree-days",
    (TelemetryDegreeDayCreate dto,HttpContext ctx,AuthService auth,TelemetryService telemetry)=>
    Results.Ok(telemetry.AddDegreeDay(RequireActor(ctx,auth),dto)));
// v0.4.30 · Live telemetry: links between a channel and the topic of a sensor, and the estimate of the people present from CO2.
app.MapGet("/api/fm/{pid:long}/telemetry/live/building/{bid:long}",
    (long pid,long bid,HttpContext ctx,AuthService auth,LiveTelemetryService live)=>
    Results.Ok(live.Building(RequireActor(ctx,auth),pid,bid)));
app.MapPost("/api/fm/telemetry/live/bindings",
    (LiveBindingCreate dto,HttpContext ctx,AuthService auth,LiveTelemetryService live)=>
    Results.Ok(live.AddBinding(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/telemetry/live/bindings/{id:long}/retire",
    (long id,LiveRetire dto,HttpContext ctx,AuthService auth,LiveTelemetryService live)=>
    Results.Ok(live.RetireBinding(RequireActor(ctx,auth),id,dto)));
app.MapGet("/api/fm/{pid:long}/telemetry/occupancy/building/{bid:long}",
    (long pid,long bid,HttpContext ctx,AuthService auth,OccupancyService occupancy)=>
    Results.Ok(occupancy.Building(RequireActor(ctx,auth),pid,bid)));
app.MapPost("/api/fm/telemetry/occupancy-models",
    (OccupancyModelCreate dto,HttpContext ctx,AuthService auth,OccupancyService occupancy)=>
    Results.Ok(occupancy.AddModel(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/telemetry/occupancy-models/{id:long}/retire",
    (long id,LiveRetire dto,HttpContext ctx,AuthService auth,OccupancyService occupancy)=>
    Results.Ok(occupancy.RetireModel(RequireActor(ctx,auth),id,dto)));
// Deprecated endpoints must never re-expose unscoped private data.
// SwissFM v0.3.2: no OT actuation; rule approval is independent of creation.
app.MapGet("/api/fm/{pid:long}/alarms/building/{bid:long}",
    (long pid,long bid,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.Building(RequireActor(ctx,auth),pid,bid)));
app.MapGet("/api/fm/{pid:long}/alarms",(long pid,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.ListCases(RequireActor(ctx,auth),pid,QueryOpt(ctx.Request,"status",80),
        QueryOpt(ctx.Request,"severity",40),OptionalLong(ctx.Request,"building"),
        QueryInt(ctx.Request,"page",1),QueryInt(ctx.Request,"page_size",50))));
app.MapPost("/api/fm/alarms/rules",(AlarmRuleCreate dto,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.AddRule(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/alarms/rules/action",(AlarmRuleAction dto,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.ActOnRule(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/alarms/evaluate",(AlarmEvaluateRequest dto,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.EvaluateBuilding(RequireActor(ctx,auth),dto.PortfolioId,dto.BuildingId)));
app.MapPost("/api/fm/alarms/cases/action",(AlarmCaseAction dto,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.ActOnCase(RequireActor(ctx,auth),dto)));
app.MapPost("/api/fm/alarms/cases/work-order",(AlarmWorkOrderRequest dto,HttpContext ctx,AuthService auth,AlarmService alarms)=>
    Results.Ok(alarms.LinkWorkOrder(RequireActor(ctx,auth),dto)));
// SwissFM v0.3.3: strict 15-minute curves, provenance and coverage (never inferred invoices).
app.MapGet("/api/fm/{pid:long}/energy/board",(long pid,HttpContext ctx,AuthService auth,EnergyAnalyticsService energy)=>
    Results.Ok(energy.Board(RequireActor(ctx,auth),pid,OptionalLong(ctx.Request,"building")??throw new ArgumentException("Manca l'edificio: scegliere un edificio."),OptionalLong(ctx.Request,"point"))));
app.MapGet("/api/fm/{pid:long}/energy/overview",(long pid,HttpContext ctx,AuthService auth,EnergyOverviewService energy)=>
    Results.Ok(energy.Overview(RequireActor(ctx,auth),pid,QueryInt(ctx.Request,"year",DateTime.Today.Year),OptionalLong(ctx.Request,"building"))));
app.MapGet("/api/fm/{pid:long}/energy/profile",(long pid,HttpContext ctx,AuthService auth,EnergyAnalyticsService energy)=>
    Results.Ok(energy.Profile(RequireActor(ctx,auth),pid,QueryLong(ctx.Request,"point_id"),
      ctx.Request.Query["from"].ToString(),ctx.Request.Query["to"].ToString())));
app.MapGet("/api/fm/{pid:long}/energy/compare",(long pid,HttpContext ctx,AuthService auth,EnergyAnalyticsService energy)=>
    Results.Ok(energy.Compare(RequireActor(ctx,auth),pid,QueryLong(ctx.Request,"point_id"),
      ctx.Request.Query["from"].ToString(),ctx.Request.Query["to"].ToString(),
      ctx.Request.Query["compare_from"].ToString(),ctx.Request.Query["compare_to"].ToString())));
app.MapGet("/api/fm/{pid:long}/energy/hdd-summary",(long pid,HttpContext ctx,AuthService auth,EnergyAnalyticsService energy)=>
    Results.Ok(energy.DegreeDaySummary(RequireActor(ctx,auth),pid,QueryLong(ctx.Request,"building_id"),
      ctx.Request.Query["from"].ToString(),ctx.Request.Query["to"].ToString(),
      ctx.Request.Query["station"].ToString(),ctx.Request.Query["method"].ToString())));

app.MapMethods("/api/expenses",new[]{"GET","POST"},()=>Results.StatusCode(410));
app.MapGet("/api/summary",()=>Results.StatusCode(410));
var dist=Path.Combine(root,"web","dist");
if(Directory.Exists(dist))
{
    // v0.4.28: compression only for the text files of the interface (never for /api and never for the page "/"); a file under /assets/ whose name carries the
    // build hash (Vite: name-AbC123xY.js) never changes, so it is cached for a year. Everything else keeps the no-store set above (index.html, files without a hash, the API).
    app.UseWhen(c=>!c.Request.Path.StartsWithSegments("/api")&&c.Request.Path!="/",branch=>branch.UseResponseCompression());
    app.UseDefaultFiles(new DefaultFilesOptions{FileProvider=new PhysicalFileProvider(dist)});
    app.UseStaticFiles(new StaticFileOptions{FileProvider=new PhysicalFileProvider(dist),OnPrepareResponse=prepared=>
    {
        if(System.Text.RegularExpressions.Regex.IsMatch(prepared.Context.Request.Path.Value??"",@"^/assets/[^/]+-[A-Za-z0-9_-]{8}\.[A-Za-z0-9]+$"))
            prepared.Context.Response.Headers["Cache-Control"]="public, max-age=31536000, immutable";
    }});
    app.MapMethods("/",new[]{"GET","HEAD"},()=>Results.File(Path.Combine(dist,"index.html"),"text/html; charset=utf-8"));
}
else app.MapGet("/",()=>Results.Text("SwissFM Geo è avviato, ma l'interfaccia non c'è: nella cartella del programma manca web\\dist. Scaricare di nuovo il pacchetto completo e usare tutta la cartella. (Per chi sviluppa: in web/ eseguire npm ci e npm run build.)","text/plain; charset=utf-8"));
// v0.3.21: say at start-up, in plain words, what would otherwise surface later as a page that cannot work.
try
{
    var startStatus=db.Status();
    if(startStatus.FileExists&&!startStatus.Current)
        Console.WriteLine("ATTENZIONE: il database non è aggiornato (manca "+string.Join(", ",startStatus.Missing())+"). Fermare il programma ed eseguire --prepare: lavora su una copia.");
    else if(startStatus.Current)
    {
        using var startRead=db.Read();
        if(SqliteStore.Count(startRead,null,"SELECT COUNT(*) FROM fm_users WHERE disabled=0 AND role<>'ANALYST'")<2)
            Console.WriteLine("ATTENZIONE: esiste un solo utente che può approvare. Le doppie approvazioni (budget, fatture, investimenti, regole) non possono concludersi: aggiungere un secondo utente con --add-user.");
    }
}
catch(Exception ex){Console.WriteLine("Controllo iniziale del database non riuscito: "+ex.Message);}
// v0.4.3: the two start-up failures a person actually meets, in one sentence instead of a stack trace.
// v0.4.18: "ready" is said, and the browser is opened, only once the program answers. The start script used to open the
// browser first, and the page could show a connection error for some seconds.
const string Home="http://localhost:8765/";
app.Lifetime.ApplicationStarted.Register(()=>
{
    Console.WriteLine("SwissFM Geo è pronto: "+Home);
    DbWatch.Start(db,app.Logger);
    if(openBrowser)BrowserOpener.Open(Home);
});
try{app.Run();}
catch(IOException ex) when(ex.InnerException is Microsoft.AspNetCore.Connections.AddressInUseException||ex.Message.Contains("address already in use",StringComparison.OrdinalIgnoreCase))
{
    // Asked to open the browser while SwissFM already runs in another window: the page is there, so it is opened.
    if(openBrowser&&BrowserOpener.SwissFmAnswers(Home))
    {
        Console.WriteLine("SwissFM Geo è già avviato in un'altra finestra: apro il browser su quella. Questa finestra si può chiudere.");
        BrowserOpener.Open(Home);Environment.ExitCode=0;return;
    }
    Console.Error.WriteLine("SwissFM non può partire: la porta 8765 è già in uso. Probabilmente il programma è già avviato in un'altra finestra: chiuderla, oppure aprire http://localhost:8765/ nel browser.");
    Environment.ExitCode=2;
}

/// <summary>v0.4.19 · A message for the case "no GeoPackage": it is optional, nothing is wrong.</summary>
static void NoGeoPackage(SqliteStore store)
{
    if(!File.Exists(store.GeoPackagePath))
        throw new InvalidOperationException("Il GeoPackage non c'è ("+store.GeoPackagePath+"). È facoltativo: senza di esso il programma funziona lo stesso, con la ricerca online degli edifici. Questo comando serve solo a chi ha copiato il GeoPackage nella cartella data.");
}
/// <summary>v0.4.19 · Looks a user up by number or by name. Id is null when there is none; Active is false when switched off.</summary>
static (long? Id,bool Active) FindUser(SqliteStore store,string who)
{
    who=(who??"").Trim();
    using var c=store.Read();
    var row=long.TryParse(who,NumberStyles.Integer,CultureInfo.InvariantCulture,out long number)&&number>0
        ?SqliteStore.Row(c,null,"SELECT id,disabled FROM fm_users WHERE id=@p0",number)
        :SqliteStore.Row(c,null,"SELECT id,disabled FROM fm_users WHERE username=@p0",who.ToLowerInvariant());
    return row is null?(null,false):(Convert.ToInt64(row["id"],CultureInfo.InvariantCulture),Convert.ToInt64(row["disabled"],CultureInfo.InvariantCulture)==0);
}

// v0.4.4.4: a new password is asked twice and checked at once; a mistake is explained and asked again (three tries) instead of ending the command.
static string ReadNewPassword(string label)
{
    for(int attempt=1;attempt<=3;attempt++)
    {
        string first=ReadSecret(label+" (da 12 a 128 caratteri; non compare mentre si scrive): ");
        if(AuthService.PasswordProblem(first) is string problem){Console.WriteLine("  "+problem+(attempt<3?". Riprovare.":"."));continue;}
        if(first!=ReadSecret("Ripetere la stessa password: ")){Console.WriteLine("  Le due password non coincidono"+(attempt<3?". Riprovare.":"."));continue;}
        return first;
    }
    throw new ArgumentException("Password non impostata dopo 3 tentativi: nulla è stato creato o modificato.");
}
static string ReadSecret(string prompt)
{
    Console.Write(prompt);
    // Input that is not a keyboard (a file, another program): read the line as it is instead of failing.
    if(Console.IsInputRedirected){string line=Console.ReadLine()??"";Console.WriteLine();return line;}
    var chars=new List<char>();
    ConsoleKeyInfo k;
    while((k=Console.ReadKey(intercept:true)).Key!=ConsoleKey.Enter)
    {
        if(k.Key==ConsoleKey.Backspace) {if(chars.Count>0)chars.RemoveAt(chars.Count-1);}
        else if(!char.IsControl(k.KeyChar))chars.Add(k.KeyChar);
    }
    Console.WriteLine();
    var secret=new string(chars.ToArray());
    chars.Clear();return secret;
}
static Actor RequireActor(HttpContext ctx,AuthService auth)
{
    if(ctx.Items[ActorItem] is Actor known)return known;
    var found=auth.FromCookie(ctx.Request.Cookies["swissfm_net_sid"])??throw new MissingSessionException();
    ctx.Items[ActorItem]=found;   // v0.4.28: the error handler records who was refused
    return found;
}
static int? OptionalInt(HttpRequest r,string name)
{
    var raw=r.Query[name].ToString();
    if(raw.Length==0)return null;
    if(!int.TryParse(raw,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int value))
        throw new ArgumentException($"Numero intero non valido: {DomainRules.FieldLabel(name)}.");
    return value;
}
// v0.4.5: the register's answer in the neutral form the comparison works on. The display name follows the same rule as when a building is added.
static RegistryFacts ToFacts(RegistryBuilding b)
{
    string address=string.Join(" ",new[]{b.Street,b.HouseNumber}.Where(x=>!string.IsNullOrWhiteSpace(x)));
    string? name=address.Length>0?address+(string.IsNullOrWhiteSpace(b.Designation)?"":" · "+b.Designation):string.IsNullOrWhiteSpace(b.Designation)?null:b.Designation;
    var wgs=b.East is not null&&b.North is not null?SwissCrs.ToWgs(b.East.Value,b.North.Value):((double Lon,double Lat)?)null;
    return new RegistryFacts(b.Egid,name,b.Postcode?.ToString(CultureInfo.InvariantCulture),b.Locality,b.Municipality,b.Canton,b.Category,b.BuildingClass,b.Status,
        b.ConstructionYear,b.FootprintM2,b.Floors,b.Dwellings,b.East,b.North,wgs?.Lon,wgs?.Lat,b.CoordinateSource,b.ReferenceDate);
}
static long? OptionalLong(HttpRequest r,string name)
{
    var raw=r.Query[name].ToString();
    if(raw.Length==0)return null;
    if(!long.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out long value)||value<=0)
        throw new ArgumentException($"Scelta non valida: {DomainRules.FieldLabel(name)}.");
    return value;
}
static string? QueryOpt(HttpRequest r,string name,int max)
{
    var raw=r.Query[name].ToString().Trim();
    if(raw.Length==0)return null;
    if(raw.Length>max)throw new ArgumentException($"Testo troppo lungo: {DomainRules.FieldLabel(name)} (al massimo {max} caratteri).");
    return raw;
}
static bool? QueryOptBool(HttpRequest r,string name)
{
    var raw=r.Query[name].ToString().Trim();
    if(raw.Length==0)return null;
    if(raw is "1" or "true" or "yes" or "si" or "sì")return true;
    if(raw is "0" or "false" or "no")return false;
    throw new ArgumentException($"Valore non valido: {DomainRules.FieldLabel(name)} (sì o no).");
}
static double? OptionalDouble(HttpRequest r,string name)
{
    var raw=r.Query[name].ToString();
    if(raw.Length==0)return null;
    if(!double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)||!double.IsFinite(value))
        throw new ArgumentException($"Numero non valido: {DomainRules.FieldLabel(name)}.");
    return value;
}
static int QueryInt(HttpRequest request,string key,int fallback)
{
    var raw=request.Query[key].ToString();
    if(raw.Length==0)return fallback;
    if(!int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int result))
        throw new ArgumentException($"Numero intero non valido: {DomainRules.FieldLabel(key)}.");
    return result;
}
static long QueryLong(HttpRequest request,string key)
{
    if(!long.TryParse(request.Query[key].ToString(),NumberStyles.None,CultureInfo.InvariantCulture,out long id))
        throw new ArgumentException($"Scelta mancante o non valida: {DomainRules.FieldLabel(key)}.");
    return id;
}
static double QueryDouble(HttpRequest request,string key,double fallback)
{
    var raw=request.Query[key].ToString();
    if(raw.Length==0)return fallback;
    if(!double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out double value))
        throw new ArgumentException($"Numero non valido: {DomainRules.FieldLabel(key)}.");
    return value;
}
static string IdempotencyKey(HttpContext ctx)
{
    string key=ctx.Request.Headers["Idempotency-Key"].ToString();
    if(key.Length is <16 or >96)throw new ArgumentException("Idempotency-Key: 16-96 caratteri");
    return key;
}
static async Task<byte[]> RequestBytes(HttpContext ctx)
{
    if(ctx.Request.ContentLength>1_048_576)throw new ArgumentException("La richiesta è troppo grande (oltre 1 MiB).");
    using var mem=new MemoryStream();
    await ctx.Request.Body.CopyToAsync(mem,ctx.RequestAborted);
    if(mem.Length>1_048_576)throw new ArgumentException("La richiesta è troppo grande (oltre 1 MiB).");
    return mem.ToArray();
}
static string Sha(byte[] buffer)=>Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant();
internal static class ApiJson { public static readonly JsonSerializerOptions Options = new(){PropertyNameCaseInsensitive=true,PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower}; }

/// <summary>
/// v0.4.19 · Watches the database while the program runs. Health answers from it, and a timer asks every 15 seconds, so that a
/// database that disappears or becomes unreadable is said once, in Italian, with what to do (the framework's trace is English).
/// </summary>
internal static class DbWatch
{
    private static string last="OK";
    private static readonly object gate=new();
    private static Timer? timer;
    private static ILogger? log;
    private static string lastError="";
    private static DateTimeOffset lastPrune=DateTimeOffset.MinValue;
    public static void Start(SqliteStore db,ILogger logger)
    {
        log=logger;
        timer??=new Timer(_=>Tick(db),null,TimeSpan.FromSeconds(15),TimeSpan.FromSeconds(15));
    }
    private static void Tick(SqliteStore db)
    {
        try
        {
            var seen=Check(db);
            // v0.4.25: expired sessions and old idempotency keys are removed at the first tick after start and then once a day
            if(seen.State==SqliteStore.DbState.Current&&DateTimeOffset.UtcNow-lastPrune>=TimeSpan.FromDays(1))
            {
                var (sessions,keys)=db.PruneExpired(DateTimeOffset.UtcNow);
                lastPrune=DateTimeOffset.UtcNow;
                if(sessions+keys>0)log?.LogInformation("Pruned {Sessions} expired sessions and {Keys} old idempotency keys",sessions,keys);
            }
            lastError="";
        }
        catch(Exception ex)
        {
            // the previous state stays; the same failure is written once, not every 15 seconds
            string key=ex.GetType().Name+": "+ex.Message;
            if(key!=lastError){lastError=key;log?.LogError(ex,"Database watch failed; previous state kept");}
        }
    }
    public static SqliteStore.DbInspection Check(SqliteStore db)
    {
        var seen=db.Inspect();
        lock(gate)
        {
            if(seen.Reason==last)return seen;
            last=seen.Reason;
            if(seen.State==SqliteStore.DbState.Current)Console.WriteLine("La banca dati è di nuovo a posto: il programma può essere usato.");
            else Console.WriteLine("ATTENZIONE: "+seen.Sentence+" ("+db.ManagementPath+") Finché non è sistemata il programma non funziona come deve. Che cosa fare: "+What(seen)+" Le eventuali righe in inglese sono il dettaglio tecnico.");
        }
        return seen;
    }
    public static string Advice(SqliteStore.DbInspection seen){string what=What(seen);return seen.Sentence+" "+char.ToUpperInvariant(what[0])+what[1..];}
    /// <summary>What to do, by cause: restoring a copy is the answer only when the file is missing or damaged.</summary>
    private static string What(SqliteStore.DbInspection seen)=>seen.State switch
    {
        SqliteStore.DbState.NeedsUpgrade=>"chiudere il programma ed eseguire 3_Aggiorna_database.cmd (oppure --prepare): prepara una copia aggiornata e lascia intatto l'originale.",
        SqliteStore.DbState.NotWritable=>"togliere «Sola lettura» dalle proprietà del file e della cartella «data», oppure spostare la cartella del programma in un posto dove si può scrivere.",
        _=>"chiudere il programma, rimettere in data\\swissfm.sqlite l'ultima copia di sicurezza (cartella copie) e riavviare con 2_Avvia_SwissFM.cmd."
    };
}

/// <summary>v0.4.18 · Opens the default browser on the program's page. It never stops the program: when it cannot, the address is printed.</summary>
internal static class BrowserOpener
{
    public static void Open(string url)
    {
        try
        {
            var start=OperatingSystem.IsWindows()?new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true}
                :new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS()?"open":"xdg-open"){UseShellExecute=false,ArgumentList={url}};
            using var process=System.Diagnostics.Process.Start(start);
            Console.WriteLine("Il browser si apre da solo. Se non compare, aprire "+url);
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException or PlatformNotSupportedException)
        {
            Console.WriteLine("Non è stato possibile aprire il browser da solo: aprire "+url+" a mano.");
        }
    }
    /// <summary>True when the program that holds the port is SwissFM itself (its health page), not something else.</summary>
    public static bool SwissFmAnswers(string url)
    {
        try
        {
            // no proxy: the question goes to this computer only
            using var http=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(3)};
            // v0.4.19: the answer counts whatever its status: a SwissFM whose database is gone answers 503 and is still SwissFM
            using var reply=http.GetAsync(url+"api/health").GetAwaiter().GetResult();
            string body=reply.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return body.Contains("\"mode\":\"LOCAL_PREVIEW\"",StringComparison.Ordinal)&&body.Contains("ledger_attestation",StringComparison.Ordinal);
        }
        catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or InvalidOperationException){return false;}
    }
}

internal sealed class MissingSessionException:Exception { public MissingSessionException():base("Accesso richiesto") { } }

internal sealed record DisplayNameUpdate(string? DisplayName);
internal sealed record RegistryCheckRequest(long PortfolioId,long? BuildingId);
