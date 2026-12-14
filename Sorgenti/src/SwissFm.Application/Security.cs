using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SwissFm.Application;

public sealed record Actor(long Id, string Username, string Role, string CsrfValue, string? DisplayName=null);
public sealed record LoginSession(string Token, string Csrf, Actor User);

/// <summary>
/// Per-username throttle that counts FAILED logins only.
/// - No per-IP/global bucket: the API listens on localhost, so every client shares one IP and a
///   global cap let any local process lock out all accounts. CPU is bounded by the login semaphore.
/// - Up to five attempts may be in flight or failed; from the fifth failure the account is paused
///   with a growing delay (30 s doubling to 5 min) instead of a fixed 5-minute hard block.
/// - A successful login clears the entry. Entries are capped to keep memory bounded.
/// The ip argument is kept for API compatibility and is not part of the key.
/// </summary>
public sealed class CredentialLimiter
{
    private const int FreeAttempts = 5, MaxEntries = 4096;
    private static readonly TimeSpan Forget = TimeSpan.FromMinutes(15);
    private sealed class Entry { public int Failures; public int Pending; public DateTimeOffset LastFailure; public DateTimeOffset LockedUntil; public DateTimeOffset Touched; }
    private readonly object gate = new();
    private readonly Dictionary<string,Entry> entries = new(StringComparer.Ordinal);
    private static string Key(string? username) => (username ?? "").Trim().ToLowerInvariant();
    /// <summary>Reserve one login attempt. Every true result must be followed by Success, Failure or Release.</summary>
    public bool Reserve(string ip, string username)
    {
        lock(gate)
        {
            var now = DateTimeOffset.UtcNow;
            string key = Key(username);
            if (key.Length > 64) return false;
            if (!entries.TryGetValue(key, out var e))
            {
                if (entries.Count >= MaxEntries)
                {
                    foreach (var stale in entries.Where(x=>x.Value.Pending==0 && now-x.Value.Touched>Forget).Select(x=>x.Key).ToArray())
                        entries.Remove(stale);
                    if (entries.Count >= MaxEntries)
                    {
                        var oldest = entries.Where(x=>x.Value.Pending==0).OrderBy(x=>x.Value.Touched).Select(x=>x.Key).FirstOrDefault();
                        if (oldest is null) return false;
                        entries.Remove(oldest);
                    }
                }
                entries[key] = e = new Entry();
            }
            else if (e.Pending==0 && e.Failures>0 && now-e.LastFailure>Forget) e.Failures = 0;
            e.Touched = now;
            if (now < e.LockedUntil) return false;
            // Below the threshold: parallel attempts count against it. Above it: one probe at a time.
            bool allowed = e.Failures < FreeAttempts ? e.Failures + e.Pending < FreeAttempts : e.Pending == 0;
            if (allowed) e.Pending++;
            return allowed;
        }
    }
    /// <summary>The reserved attempt was rejected for wrong credentials.</summary>
    public void Failure(string ip, string username)
    {
        lock(gate)
        {
            if (!entries.TryGetValue(Key(username), out var e)) return;
            var now = DateTimeOffset.UtcNow;
            if (e.Pending > 0) e.Pending--;
            e.Failures++; e.LastFailure = e.Touched = now;
            if (e.Failures >= FreeAttempts)
                e.LockedUntil = now + TimeSpan.FromSeconds(Math.Min(300, 30 * Math.Pow(2, Math.Min(e.Failures - FreeAttempts, 4))));
        }
    }
    /// <summary>The reserved attempt did not reach a credential check (server busy, aborted request).</summary>
    public void Release(string ip, string username)
    {
        lock(gate)
        {
            if (entries.TryGetValue(Key(username), out var e) && e.Pending > 0) e.Pending--;
        }
    }
    public void Success(string ip,string username)
    {
        lock(gate) entries.Remove(Key(username));
    }
}

public sealed class AuthService
{
    private readonly SqliteStore store;
    private const int Iterations = 600_000;
    private const long SessionSeconds = 8*3600;
    public AuthService(SqliteStore s) => store = s;
    private static string Sha(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static long Unix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static bool UsernameValid(string name) => Regex.IsMatch(name, @"^[a-z][a-z0-9._-]{2,39}$", RegexOptions.CultureInvariant);
    public const int DisplayNameMax=80;
    /// <summary>Trimmed display name, or null if cleared. Letters, spaces, apostrophe, hyphen and period only; max 80.</summary>
    public static string? NormalizeDisplayName(string? input, bool required=false)
    {
        string value=Regex.Replace((input??"").Trim(),@"\s+"," ");
        if(value.Length==0)
        {
            if(required)throw new ArgumentException("Nome visualizzato obbligatorio");
            return null;
        }
        if(value.Length>DisplayNameMax)throw new ArgumentException("Nome visualizzato: massimo 80 caratteri");
        foreach(var rune in value.EnumerateRunes())
        {
            if(Rune.IsLetter(rune) || rune.Value is ' ' or '-' or '\u0027' or '\u2019' or '\u02BC' or '.') continue;
            throw new ArgumentException("Nome visualizzato: solo lettere, spazi, apostrofo, trattino e punto");
        }
        return value;
    }
    private static string NameKey(string value) =>
        Regex.Replace(value.Trim(),@"\s+"," ").Normalize(NormalizationForm.FormKC).ToUpperInvariant();
    /// <summary>
    /// Names are shown next to four-eyes actions: one account must not be able to take the display
    /// name (or username) of another, disabled accounts included. Look-alike characters from other
    /// scripts are not covered here, which is why the UI always shows the username as well.
    /// </summary>
    private static void EnsureDisplayNameFree(SqliteConnection c,SqliteTransaction tx,long userId,string? display)
    {
        if(display is null)return;
        string key=NameKey(display);
        foreach(var other in SqliteStore.Rows(c,tx,"SELECT username,display_name FROM fm_users WHERE id<>@p0",userId))
        {
            bool sameAsUsername=other["username"] is string u && NameKey(u)==key;
            bool sameAsDisplay=other["display_name"] is string d && d.Trim().Length>0 && NameKey(d)==key;
            if(sameAsUsername||sameAsDisplay)
                throw new InvalidOperationException("Nome visualizzato già usato da un altro utente");
        }
    }
    private static string? ReadDisplay(object? v)
    {
        var s=v as string;
        return string.IsNullOrWhiteSpace(s)?null:s.Trim();
    }
    public const string UsernameRule="Nome utente non valido: da 3 a 40 caratteri, solo lettere minuscole senza accenti, cifre, punto, trattino o trattino basso; deve iniziare con una lettera; niente spazi (esempio: gabriele oppure g.peverelli)";
    /// <summary>v0.4.4.4: says in words what is wrong with a new password, or null when it is acceptable.</summary>
    public static string? PasswordProblem(string? password)
    {
        if(password is null||password.Length==0)return "Non è stata scritta alcuna password";
        if(string.IsNullOrWhiteSpace(password))return "La password non può essere fatta di soli spazi";
        if(password.Length<12)return $"Password troppo corta: servono almeno 12 caratteri, ne sono stati scritti {password.Length}";
        if(password.Length>128)return $"Password troppo lunga: al massimo 128 caratteri, ne sono stati scritti {password.Length}";
        return null;
    }
    private static void ValidatePassword(string password)
    {
        if(PasswordProblem(password) is string problem) throw new ArgumentException(problem);
    }
    private static byte[] Hash(string pass, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(pass, salt, iterations, HashAlgorithmName.SHA256, 32);
    public const string AdminExists="L'amministratore esiste già: questo comando serve solo la prima volta. Per un altro utente usare 4_Utenti_e_permessi.cmd (--add-user); per una password dimenticata 6_Password_dimenticata.cmd (--reset-user <numero>)";
    public bool HasUsers(){using var c=store.Read();return SqliteStore.Count(c,null,"SELECT COUNT(*) FROM fm_users")!=0;}
    public long BootstrapAdmin(string username, string password, string? displayName=null, string? via=null)
    {
        username = username.Trim().ToLowerInvariant();
        if (!UsernameValid(username)) throw new ArgumentException(UsernameRule);
        ValidatePassword(password);
        string? display=NormalizeDisplayName(displayName);
        return store.Transaction((c,tx) =>
        {
            if (SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_users")!=0)
                throw new UnauthorizedAccessException(AdminExists);
            var id = SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role,display_name) VALUES(@p0,@p1,@p2,'ADMIN',@p3)",
                username, RandomNumberGenerator.GetBytes(16),RandomNumberGenerator.GetBytes(32),display);
            SavePassword(c,tx,id,password);
            Log(c,tx,id,"NET_BOOTSTRAP",Outcome(via));
            return id;
        });
    }
    // v0.3.21: a second person. Without it a new installation has one administrator and no four-eyes approval can ever be completed.
    // Local operator only (command line, access to the database file): there is deliberately no network route for this.
    public long CreateUser(string username,string password,string role,string? displayName,IReadOnlyCollection<long> portfolios,bool allPortfolios=false,string? via=null)
    {
        username=username.Trim().ToLowerInvariant();
        if(!UsernameValid(username))throw new ArgumentException(UsernameRule);
        if(role is not("ADMIN" or "MANAGER" or "ANALYST"))throw new ArgumentException("Ruolo: ADMIN, MANAGER o ANALYST");
        ValidatePassword(password);string? display=NormalizeDisplayName(displayName);
        return store.Transaction((c,tx)=>
        {
            if(SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_users")==0)throw new InvalidOperationException("Creare prima l'amministratore con --bootstrap-admin");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_users WHERE username=@p0",username))throw new InvalidOperationException("Nome utente già in uso");
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_users(username,password_salt,password_hash,role,display_name) VALUES(@p0,@p1,@p2,@p3,@p4)",
                username,RandomNumberGenerator.GetBytes(16),RandomNumberGenerator.GetBytes(32),role,display);
            SavePassword(c,tx,id,password);
            Log(c,tx,id,"NET_USER_CREATE",Outcome(via));
            Grant(c,tx,id,portfolios,allPortfolios,via);
            return id;
        });
    }
    static int Grant(SqliteConnection c,SqliteTransaction tx,long userId,IReadOnlyCollection<long> portfolios,bool all,string? via=null)
    {
        var ids=all?SqliteStore.Rows(c,tx,"SELECT id FROM portfolios ORDER BY id").Select(r=>Convert.ToInt64(r["id"])).ToList():portfolios.Distinct().ToList();
        int added=0;
        foreach(long pid in ids)
        {
            if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolios WHERE id=@p0",pid))throw new KeyNotFoundException("Portafoglio "+pid+" assente");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_user_portfolios WHERE user_id=@p0 AND portfolio_id=@p1",userId,pid))continue;
            SqliteStore.Execute(c,tx,"INSERT INTO fm_user_portfolios(user_id,portfolio_id) VALUES(@p0,@p1)",userId,pid);added++;
        }
        if(added>0)Log(c,tx,userId,"NET_PORTFOLIO_GRANT",Outcome(via));
        return added;
    }
    /// <summary>Gives an existing user access to the listed portfolios, or to every portfolio present now. Returns (newly granted, total granted).</summary>
    public (int Added,int Total,string Role) GrantPortfolios(string username,IReadOnlyCollection<long> portfolios,bool allPortfolios,string? via=null)
    {
        username=username.Trim().ToLowerInvariant();
        return store.Transaction((c,tx)=>
        {
            var rows=SqliteStore.Rows(c,tx,"SELECT id,role FROM fm_users WHERE username=@p0",username);
            if(rows.Count!=1)throw new KeyNotFoundException("Utente non trovato: "+username);
            long id=Convert.ToInt64(rows[0]["id"]);
            int added=Grant(c,tx,id,portfolios,allPortfolios,via);
            return (added,(int)SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_user_portfolios WHERE user_id=@p0",id),Convert.ToString(rows[0]["role"])!);
        });
    }
    /// <summary>One line per user for the local operator: who exists, with which role and which portfolios.</summary>
    public List<string> DescribeUsers()
    {
        using var c=store.Read();
        return SqliteStore.Rows(c,null,"""
            SELECT u.id,u.username,u.role,u.disabled,
              (SELECT GROUP_CONCAT(p.id||' '||p.name,'; ') FROM fm_user_portfolios a JOIN portfolios p ON p.id=a.portfolio_id WHERE a.user_id=u.id) AS granted,
              (SELECT COUNT(*) FROM portfolios) AS every
            FROM fm_users u ORDER BY u.id
            """).Select(r=>$"{r["id"]}  {r["username"]}  {r["role"]}{(Convert.ToInt64(r["disabled"])!=0?"  [disattivato]":"")}  portafogli: "+
                (Convert.ToString(r["role"])=="ADMIN"?$"tutti ({r["every"]})":r["granted"] is null or DBNull?"nessuno":Convert.ToString(r["granted"]))).ToList();
    }
    /// <summary>CLI or admin/self-service update. Non-admin may change only their own name.</summary>
    public object SetDisplayName(Actor actor,long targetUserId,string? displayName)
    {
        if(targetUserId!=actor.Id && actor.Role!="ADMIN")
            throw new UnauthorizedAccessException("Solo un amministratore può modificare il nome di un altro utente");
        string? display=NormalizeDisplayName(displayName);
        return store.Transaction((c,tx)=>
        {
            var row=SqliteStore.Row(c,tx,"SELECT id,username,role,display_name FROM fm_users WHERE id=@p0 AND disabled=0",targetUserId)
                ??throw new KeyNotFoundException("Utente inesistente o disabilitato");
            EnsureDisplayNameFree(c,tx,targetUserId,display);
            SqliteStore.Execute(c,tx,"UPDATE fm_users SET display_name=@p0 WHERE id=@p1",display,targetUserId);
            Log(c,tx,actor.Id,"NET_DISPLAY_NAME",targetUserId==actor.Id?"SELF":"ADMIN:"+targetUserId.ToString(CultureInfo.InvariantCulture));
            return SessionPayload(targetUserId,(string)row["username"]!,(string)row["role"]!,display,targetUserId==actor.Id?actor.CsrfValue:null);
        });
    }
    /// <summary>CLI: target is a numeric id or a username.</summary>
    public object SetDisplayNameCli(string target,string? displayName,string? via=null)
    {
        string? display=NormalizeDisplayName(displayName);
        return store.Transaction((c,tx)=>
        {
            Dictionary<string,object?>? row=null;
            if(long.TryParse(target,NumberStyles.Integer,CultureInfo.InvariantCulture,out long id) && id>0)
                row=SqliteStore.Row(c,tx,"SELECT id,username,role,display_name FROM fm_users WHERE id=@p0 AND disabled=0",id);
            else
            {
                var name=(target??"").Trim().ToLowerInvariant();
                if(!UsernameValid(name))throw new ArgumentException("Utente non valido");
                row=SqliteStore.Row(c,tx,"SELECT id,username,role,display_name FROM fm_users WHERE username=@p0 AND disabled=0",name);
            }
            if(row is null)throw new KeyNotFoundException("Utente inesistente o disabilitato");
            long userId=(long)row["id"]!;
            EnsureDisplayNameFree(c,tx,userId,display);
            SqliteStore.Execute(c,tx,"UPDATE fm_users SET display_name=@p0 WHERE id=@p1",display,userId);
            Log(c,tx,userId,"NET_DISPLAY_NAME",via is null?"CLI":"CLI;"+Truncate(via));
            return SessionPayload(userId,(string)row["username"]!,(string)row["role"]!,display,null);
        });
    }
    public object SessionView(Actor actor)
    {
        using var c=store.Read();
        var row=SqliteStore.Row(c,null,"SELECT id,username,role,display_name FROM fm_users WHERE id=@p0 AND disabled=0",actor.Id)
            ??throw new UnauthorizedAccessException("Sessione non valida");
        return SessionPayload((long)row["id"]!,(string)row["username"]!,(string)row["role"]!,ReadDisplay(row["display_name"]),actor.CsrfValue);
    }
    public static object SessionPayload(long id,string username,string role,string? displayName,string? csrf)
        => csrf is null
            ? new {id,username,role,display_name=displayName}
            : new {id,username,role,display_name=displayName,csrf};
    /// <summary>CLI-only reset; never exposed over HTTP. Existing Python scrypt accounts are not verified by .NET.</summary>
    public void ResetExisting(long userId,string password,string? via=null)
    {
        ValidatePassword(password);
        store.Transaction((c,tx) =>
        {
            if (!SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_users WHERE id=@p0 AND disabled=0",userId))
                throw new KeyNotFoundException("Utente inesistente o disabilitato");
            SavePassword(c,tx,userId,password);
            SqliteStore.Execute(c,tx,"DELETE FROM fm_net_sessions WHERE user_id=@p0",userId);
            Log(c,tx,userId,"NET_RESET_PASSWORD",Outcome(via));
            return 0;
        });
    }
    private static void SavePassword(SqliteConnection c, SqliteTransaction tx, long id,string pass)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        var digest = Hash(pass,salt,Iterations);
        SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_net_passwords(user_id,iterations,salt,password_hash,algorithm)
            VALUES(@p0,@p1,@p2,@p3,'PBKDF2-SHA256')
            ON CONFLICT(user_id) DO UPDATE SET iterations=excluded.iterations,
            salt=excluded.salt,password_hash=excluded.password_hash,algorithm=excluded.algorithm
            """,id,Iterations,salt,digest);
    }
    /// <summary>
    /// Compute PBKDF2 before opening the SQLite IMMEDIATE write transaction.
    /// Afterwards, re-read and compare the exact credential material in the
    /// transaction: a concurrent password reset/disable must invalidate the login.
    /// This prevents slow password hashes from holding the global SQLite writer lock.
    /// </summary>
    public LoginSession? Login(string username,string password)
    {
        username = (username ?? "").Trim().ToLowerInvariant();
        if (!UsernameValid(username) || password is null || password.Length>128) return null;
        Dictionary<string,object?>? row;
        using (var read=store.Read())
        {
            row=SqliteStore.Row(read,null,"""
              SELECT u.id,u.username,u.role,u.display_name,n.iterations,n.salt,n.password_hash
              FROM fm_users u LEFT JOIN fm_net_passwords n ON n.user_id=u.id
              WHERE u.username=@p0 AND u.disabled=0
              """,username);
        }
        var salt=row?.GetValueOrDefault("salt") as byte[] ?? new byte[32];
        var expected=row?.GetValueOrDefault("password_hash") as byte[] ?? new byte[32];
        var count=row?.GetValueOrDefault("iterations") is long iterations ? (int)iterations : Iterations;
        // Refuse malformed credential records rather than spending unbounded CPU.
        if(count<200_000 || count>2_000_000 || salt.Length<16 || expected.Length!=32)return null;
        var test=Hash(password,salt,count);
        if(row is null || row["password_hash"] is null ||
           !CryptographicOperations.FixedTimeEquals(expected,test)) return null;
        long userId=(long)row["id"]!;
        return store.Transaction<LoginSession?>((c,tx) =>
        {
            var current=SqliteStore.Row(c,tx,"""
              SELECT u.id,u.username,u.role,u.display_name,n.iterations,n.salt,n.password_hash
              FROM fm_users u JOIN fm_net_passwords n ON n.user_id=u.id
              WHERE u.id=@p0 AND u.username=@p1 AND u.disabled=0
              """,userId,username);
            if(current is null ||
               current["iterations"] is not long currentIterations || currentIterations!=count ||
               current["salt"] is not byte[] currentSalt ||
               current["password_hash"] is not byte[] currentHash ||
               !CryptographicOperations.FixedTimeEquals(salt,currentSalt) ||
               !CryptographicOperations.FixedTimeEquals(expected,currentHash)) return null;
            var token=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_');
            var csrf=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_');
            long now=Unix();
            SqliteStore.Execute(c,tx,"DELETE FROM fm_net_sessions WHERE expires_unix<=@p0",now);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_net_sessions(token_hash,user_id,csrf_hash,csrf_value,created_unix,expires_unix) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",Sha(token),userId,Sha(csrf),csrf,now,now+SessionSeconds);
            Log(c,tx,userId,"NET_LOGIN","OK");
            return new LoginSession(token,csrf,new Actor(userId,(string)current["username"]!, (string)current["role"]!,csrf,ReadDisplay(current["display_name"])));
        });
    }
    public Actor? FromCookie(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 256) return null;
        using var c=store.Read();
        var row=SqliteStore.Row(c,null,"""
            SELECT u.id,u.username,u.role,u.display_name,s.csrf_value FROM fm_net_sessions s
            JOIN fm_users u ON u.id=s.user_id
            WHERE s.token_hash=@p0 AND s.expires_unix>@p1 AND u.disabled=0
            """,Sha(token),Unix());
        return row is null ? null : new Actor((long)row["id"]!, (string)row["username"]!,
            (string)row["role"]!, (string)row["csrf_value"]!,ReadDisplay(row["display_name"]));
    }
    public static bool ValidateCsrf(Actor actor, string? submitted)
        => submitted is {Length:>0} && submitted.Length<=256 && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(actor.CsrfValue)),
            SHA256.HashData(Encoding.UTF8.GetBytes(submitted)));
    public void Logout(string? token, Actor actor)
    {
        if (string.IsNullOrEmpty(token)) return;
        store.Transaction((c,tx) =>
        {
            SqliteStore.Execute(c,tx,"DELETE FROM fm_net_sessions WHERE token_hash=@p0 AND user_id=@p1",Sha(token),actor.Id);
            Log(c,tx,actor.Id,"NET_LOGOUT","OK"); return 0;
        });
    }
    public static bool CanPortfolio(SqliteConnection c, SqliteTransaction? tx, Actor user,long portfolioId, bool edit=false)
    {
        if (portfolioId<=0 || (edit && user.Role=="ANALYST")) return false;
        if (user.Role=="ADMIN") return SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolios WHERE id=@p0",portfolioId);
        return SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_user_portfolios WHERE user_id=@p0 AND portfolio_id=@p1",user.Id,portfolioId);
    }
    public static bool CanBuilding(SqliteConnection c,SqliteTransaction? tx, Actor user,long portfolioId,long buildingId, bool edit=false)
    {
        if (!CanPortfolio(c,tx,user,portfolioId,edit)) return false;
        string today=DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        return SqliteStore.Exists(c,tx,"""
            SELECT 1 FROM portfolio_buildings
            WHERE portfolio_id=@p0 AND building_id=@p1 AND valid_from<=@p2
            AND (valid_to IS NULL OR valid_to>=@p2)
            """,portfolioId,buildingId,today);
    }
    public static bool Owns(SqliteConnection c,SqliteTransaction? tx,string kind,long id,long portfolio)
        => SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_resource_scopes WHERE resource_type=@p0 AND resource_id=@p1 AND portfolio_id=@p2",kind,id,portfolio);
    public static void RequirePortfolio(SqliteConnection c,SqliteTransaction? tx, Actor user,long pid,bool edit=false)
    {
        if (!CanPortfolio(c,tx,user,pid,edit)) throw new UnauthorizedAccessException("Portafoglio non autorizzato");
    }
    public static void RequireBuilding(SqliteConnection c,SqliteTransaction? tx, Actor user,long pid,long bid,bool edit=false)
    {
        if (!CanBuilding(c,tx,user,pid,bid,edit)) throw new UnauthorizedAccessException("Edificio non autorizzato nel portafoglio attivo");
    }
    /// <summary>
    /// v0.4.4: a cost of fiscal year Y belongs on the pages of year Y only if the building was in the portfolio at some point of that year.
    /// Before this check a budget or an invoice for an earlier year was accepted and then shown on no page at all.
    /// </summary>
    public static void RequireMemberInYear(SqliteConnection c,SqliteTransaction? tx,long pid,long bid,int year)
    {
        string first=year.ToString("0000",CultureInfo.InvariantCulture)+"-01-01",last=year.ToString("0000",CultureInfo.InvariantCulture)+"-12-31";
        if(SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND valid_from<=@p2 AND (valid_to IS NULL OR valid_to>=@p3)",pid,bid,last,first))return;
        var from=SqliteStore.Scalar(c,tx,"SELECT MIN(valid_from) FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1",pid,bid) as string;
        var name=SqliteStore.Scalar(c,tx,"SELECT name FROM buildings WHERE id=@p0",bid) as string;
        throw new ArgumentException($"Esercizio {year}: «{name}» non era in questo portafoglio"+(from is null?"":$" (vi è dal {DateOnly.ParseExact(from,"yyyy-MM-dd",CultureInfo.InvariantCulture):dd.MM.yyyy})")+
            ". L'amministratore può cambiare la data d'ingresso nella scheda dell'edificio.");
    }
    private static string KindLabel(string kind)=>kind switch
    {
        "asset"=>"Componente","contract"=>"Contratto","control"=>"Controllo","meter"=>"Contatore","work_order"=>"Intervento","order"=>"Intervento","plan"=>"Piano periodico",
        "invoice"=>"Fattura","document"=>"Fattura","budget"=>"Budget","supplier"=>"Fornitore","device"=>"Dispositivo","point"=>"Canale di misura",_=>"Elemento",
    };
    public static void RequireResource(SqliteConnection c,SqliteTransaction? tx,string kind,long id,long pid)
    {
        // v0.4.14: says which thing and which number. Still the same sentence whether it does not exist or belongs to another portfolio.
        if (!Owns(c,tx,kind,id,pid)) throw new UnauthorizedAccessException($"{KindLabel(kind)} n. {id}: non esiste in questo portafoglio oppure non è accessibile.");
    }
    // v0.4.28: who ran a command-line command. The command line has no login: the Windows user and the machine are the only identity there is.
    // The text never contains a password (passwords are asked on the console, never taken from the arguments).
    private static string Truncate(string text)
    {
        var clean=new string(text.Select(ch=>char.IsControl(ch)?' ':ch).ToArray());
        return clean.Length<=300?clean:clean[..300];
    }
    private static string Outcome(string? via)=>via is null?"OK":"OK;"+Truncate(via);
    /// <summary>Text for the security log: «cli=utente@macchina; cmd=…» (user and machine of Windows, the command without secrets).</summary>
    public static string CliVia(string command)
        =>"cli="+Truncate(Environment.UserName)+"@"+Truncate(Environment.MachineName)+"; cmd="+Truncate(command);

    /// <summary>v0.4.28 (TM-09): switches a user off (or on). A switched-off user loses every session at once and cannot log in; the last active ADMIN cannot be switched off.</summary>
    public (string Username,bool Changed) SetUserDisabled(long userId,bool disabled,string? via=null)
        => store.Transaction((c,tx)=>
        {
            var row=SqliteStore.Row(c,tx,"SELECT username,role,disabled FROM fm_users WHERE id=@p0",userId)
                ??throw new KeyNotFoundException("L'utente numero "+userId+" non esiste.");
            string name=(string)row["username"]!;
            if((Convert.ToInt64(row["disabled"],CultureInfo.InvariantCulture)!=0)==disabled)return (name,false);
            if(disabled&&Convert.ToString(row["role"])=="ADMIN"&&
               SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_users WHERE role='ADMIN' AND disabled=0 AND id<>@p0",userId)==0)
                throw new InvalidOperationException("«"+name+"» è l'ultimo amministratore attivo: non si può disattivare. Creare prima un altro amministratore con --add-user.");
            SqliteStore.Execute(c,tx,"UPDATE fm_users SET disabled=@p0 WHERE id=@p1",disabled?1:0,userId);
            if(disabled)SqliteStore.Execute(c,tx,"DELETE FROM fm_net_sessions WHERE user_id=@p0",userId);
            Log(c,tx,userId,disabled?"NET_USER_DISABLE":"NET_USER_ENABLE",Outcome(via));
            return (name,true);
        });
    /// <summary>v0.4.28 (TM-09): takes one portfolio away from a user (the mirror of GrantPortfolios). Access is checked on every request, so it ends at once.</summary>
    public (string Username,string Role,bool Removed,int Total) RevokePortfolio(long userId,long portfolioId,string? via=null)
        => store.Transaction((c,tx)=>
        {
            var row=SqliteStore.Row(c,tx,"SELECT username,role FROM fm_users WHERE id=@p0",userId)
                ??throw new KeyNotFoundException("L'utente numero "+userId+" non esiste.");
            string name=(string)row["username"]!,role=(string)row["role"]!;
            if(portfolioId<=0)throw new ArgumentException("ID portafoglio non valido: "+portfolioId);
            bool had=SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_user_portfolios WHERE user_id=@p0 AND portfolio_id=@p1",userId,portfolioId);
            if(had)SqliteStore.Execute(c,tx,"DELETE FROM fm_user_portfolios WHERE user_id=@p0 AND portfolio_id=@p1",userId,portfolioId);
            if(had)Log(c,tx,userId,"NET_PORTFOLIO_REVOKE",Outcome(via)+"; portfolio="+portfolioId.ToString(CultureInfo.InvariantCulture));
            return (name,role,had,(int)SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_user_portfolios WHERE user_id=@p0",userId));
        });

    // v0.4.28 (TM-07): failed logins, blocks and refusals in fm_security_events, never with a password. A throttle keeps the table from filling:
    // one row per kind of event, user and route every minute, and at most 120 rows a minute in all.
    private readonly object auditGate=new();
    private readonly Dictionary<string,DateTimeOffset> auditSeen=new(StringComparer.Ordinal);
    private DateTimeOffset auditWindow=DateTimeOffset.MinValue;
    private int auditInWindow;
    private bool AuditAllowed(string key)
    {
        lock(auditGate)
        {
            var now=DateTimeOffset.UtcNow;
            if(now-auditWindow>=TimeSpan.FromMinutes(1)){auditWindow=now;auditInWindow=0;}
            if(auditInWindow>=120)return false;
            if(auditSeen.TryGetValue(key,out var last)&&now-last<TimeSpan.FromMinutes(1))return false;
            if(auditSeen.Count>=4096)
                foreach(var old in auditSeen.Where(x=>now-x.Value>=TimeSpan.FromMinutes(1)).Select(x=>x.Key).ToArray())auditSeen.Remove(old);
            if(auditSeen.Count>=4096)auditSeen.Clear();
            auditSeen[key]=now;auditInWindow++;
            return true;
        }
    }
    /// <summary>Writes a security event; never throws (the log must not turn a refusal into a failure). Returns false when the throttle skipped it.</summary>
    private bool Audit(string key,string eventName,long? userId,string outcome)
    {
        if(!AuditAllowed(key))return false;
        try{store.Transaction((c,tx)=>{Log(c,tx,userId,eventName,Truncate(outcome));return 0;});return true;}
        catch(Exception ex) when(ex is SqliteException or IOException or InvalidOperationException){return false;}
    }
    /// <summary>A login refused for wrong credentials. The name is the one that was tried (already checked by UsernameValid); the password is never stored.</summary>
    public void RecordLoginFailure(string attemptedUser)
    {
        string name=(attemptedUser??"").Trim().ToLowerInvariant();
        if(!UsernameValid(name))return;
        long? id=null;string reason="UNKNOWN_USER";
        try
        {
            using var c=store.Read();
            var row=SqliteStore.Row(c,null,"SELECT id,disabled FROM fm_users WHERE username=@p0",name);
            if(row is not null){id=Convert.ToInt64(row["id"],CultureInfo.InvariantCulture);reason=Convert.ToInt64(row["disabled"],CultureInfo.InvariantCulture)!=0?"USER_DISABLED":"BAD_PASSWORD";}
        }
        catch(Exception ex) when(ex is SqliteException or IOException or InvalidOperationException){}
        Audit("fail|"+name,"NET_LOGIN_FAIL",id,"user="+name+"; reason="+reason);
    }
    /// <summary>A login not even tried: the account is paused after repeated failures (BLOCKED) or the server was busy (BUSY).</summary>
    public void RecordLoginBlocked(string attemptedUser,string reason)
    {
        string name=(attemptedUser??"").Trim().ToLowerInvariant();
        if(!UsernameValid(name))return;
        long? id=null;
        try{using var c=store.Read();var v=SqliteStore.Scalar(c,null,"SELECT id FROM fm_users WHERE username=@p0",name);if(v is not null and not DBNull)id=Convert.ToInt64(v,CultureInfo.InvariantCulture);}
        catch(Exception ex) when(ex is SqliteException or IOException or InvalidOperationException){}
        Audit("block|"+reason+"|"+name,"NET_LOGIN_BLOCK",id,"user="+name+"; reason="+reason);
    }
    /// <summary>An authorization refusal (403) of a signed-in user: who, which route (the pattern, not the numbers in it) and why.</summary>
    public void RecordDenied(Actor? actor,string method,string route,string reason)
    {
        Audit("deny|"+(actor?.Id.ToString(CultureInfo.InvariantCulture)??"-")+"|"+method+"|"+route+"|"+reason,"NET_DENIED",actor?.Id,
            reason+"; "+method+" "+route+(actor is null?"":"; user="+actor.Username));
    }
    public static void Log(SqliteConnection c,SqliteTransaction tx,long? userId,string action,string outcome)
    {
        SqliteStore.Execute(c,tx,"INSERT INTO fm_security_events(actor_user_id,event,outcome) VALUES(@p0,@p1,@p2)",userId,action,outcome);
    }
    public static void Scope(SqliteConnection c, SqliteTransaction tx,string kind,long resourceId,long pid, Actor actor,string evidence)
    {
        SqliteStore.Execute(c,tx,"INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES(@p0,@p1,@p2,@p3,@p4)",kind,resourceId,pid,actor.Id,DomainRules.Required(evidence,"evidence"));
    }
}
