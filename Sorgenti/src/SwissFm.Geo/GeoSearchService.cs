using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SwissFm.Geo;

/// <summary>
/// Public-only address index, derived from the REA/GWR GeoPackage ingresso table.
/// The source GPKG remains read-only. The search index is rebuilt atomically if the
/// source digest changes. No financial, account or private portfolio records are indexed.
/// </summary>
public sealed class GeoSearchService
{
    private const string SchemaVersion = "SwissFM-REA-search-v3";
    private readonly SqliteStore db;
    private readonly object buildGate = new();
    private volatile bool ready;
    private string? currentSha;
    public string IndexPath { get; }

    public GeoSearchService(SqliteStore store)
    {
        db = store;
        IndexPath = Path.GetFullPath(Environment.GetEnvironmentVariable("SWISSFM_SEARCH_DB")
            ?? Path.Combine(Path.GetDirectoryName(db.ManagementPath)!, "geo_search_v013.sqlite"));
        if (string.Equals(IndexPath, db.GeoPackagePath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(IndexPath, db.ManagementPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("L'indice non può sovrascrivere un database originale");
    }

    private static string? StringOrNull(SqliteDataReader r,int col) => r.IsDBNull(col) ? null : r.GetString(col);
    public static string CivicKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        return new string(text.Normalize(NormalizationForm.FormKC).ToUpperInvariant()
            .Where(char.IsLetterOrDigit).ToArray());
    }
    private static string SourceHash(string path)
    {
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
    private static SqliteConnection OpenIndex(string path,SqliteOpenMode mode)
    {
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=mode,
            Pooling=false,Cache=SqliteCacheMode.Private}.ToString());
        c.Open();
        return c;
    }
    private static bool MatchesIndex(string path,string expected)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var c=OpenIndex(path,SqliteOpenMode.ReadOnly);
            return string.Equals(SqliteStore.Scalar(c,null,"SELECT value FROM meta WHERE key='fingerprint'")?.ToString(),expected,StringComparison.Ordinal)
                && SqliteStore.Count(c,null,"SELECT count(*) FROM addresses")>0;
        }
        catch (SqliteException) { return false; }
    }
    public void EnsureIndex()
    {
        if (ready) return;
        lock (buildGate)
        {
            if (ready) return;
            if (!File.Exists(db.GeoPackagePath)) throw new FileNotFoundException("GeoPackage pubblico assente",db.GeoPackagePath);
            string digest=SourceHash(db.GeoPackagePath);
            string fingerprint=SchemaVersion+":"+digest;
            if (!MatchesIndex(IndexPath,fingerprint)) BuildIndex(fingerprint);
            currentSha=digest;
            ready=true;
        }
    }
    private void BuildIndex(string fingerprint)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(IndexPath)!);
        string temp=IndexPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var source=db.GeoRead())
            using (var target=OpenIndex(temp,SqliteOpenMode.ReadWriteCreate))
            {
                using(var init=target.CreateCommand())
                {
                    init.CommandText="""
                       PRAGMA journal_mode=DELETE;
                       CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL);
                       CREATE TABLE addresses(
                         id INTEGER PRIMARY KEY, entrance_id INTEGER NOT NULL UNIQUE,
                         egid INTEGER NOT NULL, edid INTEGER, via TEXT, numero TEXT, numero_key TEXT,
                         npa INTEGER, localita TEXT, municipality TEXT, municipality_code TEXT,
                         coord_e REAL NOT NULL, coord_n REAL NOT NULL, categoria INTEGER);
                       CREATE TABLE municipalities(code TEXT PRIMARY KEY,name TEXT NOT NULL);
                       CREATE INDEX ix_addresses_egid ON addresses(egid);
                       CREATE INDEX ix_addresses_number ON addresses(numero_key);
                       CREATE INDEX ix_addresses_comune ON addresses(municipality_code);
                       CREATE VIRTUAL TABLE address_fts USING fts5(via,localita,municipality,postcode,
                         content='',tokenize='unicode61 remove_diacritics 2',prefix='2 3');
                       """;
                    init.ExecuteNonQuery();
                }
                using var geoCmd=source.CreateCommand();
                geoCmd.CommandText="""
                   SELECT i.id, i.edid,e.egid,i.via,i.numero,i.npa,i.localita,t.nome,t.codice,
                          COALESCE(i.coord_e,e.coord_e),COALESCE(i.coord_n,e.coord_n),e.categoria
                   FROM ingresso i JOIN edificio e ON e.id=i.id_edificio
                   JOIN territorio t ON t.id=e.id_territorio ORDER BY i.id
                   """;
                using var reader=geoCmd.ExecuteReader();
                using var tx=target.BeginTransaction(deferred:false);
                using var add=target.CreateCommand();
                add.Transaction=tx;
                add.CommandText="""
                  INSERT INTO addresses(id,entrance_id,edid,egid,via,numero,numero_key,npa,localita,
                                        municipality,municipality_code,coord_e,coord_n,categoria)
                  VALUES(@id,@entrance,@edid,@egid,@via,@numero,@key,@npa,@localita,@municipality,
                         @code,@e,@n,@category)
                  """;
                foreach (var key in new[]{"id","entrance","edid","egid","via","numero","key","npa",
                         "localita","municipality","code","e","n","category"})
                    add.Parameters.Add(new SqliteParameter("@"+key, DBNull.Value));
                using var fts=target.CreateCommand();
                fts.Transaction=tx;
                fts.CommandText="""
                   INSERT INTO address_fts(rowid,via,localita,municipality,postcode)
                   VALUES(@id,@via,@localita,@municipality,@npa)
                   """;
                foreach(var key in new[]{"id","via","localita","municipality","npa"})
                    fts.Parameters.Add(new SqliteParameter("@"+key, DBNull.Value));
                while(reader.Read())
                {
                    long id=reader.GetInt64(0);
                    string? street=StringOrNull(reader,3), number=StringOrNull(reader,4);
                    string? locality=StringOrNull(reader,6), municipality=StringOrNull(reader,7);
                    object? npa=reader.IsDBNull(5)?null:reader.GetInt64(5);
                    var fields=new Dictionary<string,object?> {
                        ["id"]=id,["entrance"]=id,["edid"]=reader.IsDBNull(1)?null:reader.GetInt64(1),
                        ["egid"]=reader.GetInt64(2),["via"]=street,["numero"]=number,
                        ["key"]=CivicKey(number),["npa"]=npa,["localita"]=locality,
                        ["municipality"]=municipality,["code"]=StringOrNull(reader,8),
                        ["e"]=reader.GetDouble(9),["n"]=reader.GetDouble(10),
                        ["category"]=reader.IsDBNull(11)?null:reader.GetInt64(11)
                    };
                    foreach(var kv in fields) add.Parameters["@"+kv.Key].Value=kv.Value??DBNull.Value;
                    add.ExecuteNonQuery();
                    fts.Parameters["@id"].Value=id;
                    fts.Parameters["@via"].Value=street??"";
                    fts.Parameters["@localita"].Value=locality??"";
                    fts.Parameters["@municipality"].Value=municipality??"";
                    fts.Parameters["@npa"].Value=npa?.ToString()??"";
                    fts.ExecuteNonQuery();
                }
                using(var muni=SqliteStore.Cmd(target,tx,
                    "INSERT INTO municipalities(code,name) SELECT municipality_code,MIN(municipality) FROM addresses WHERE municipality_code IS NOT NULL GROUP BY municipality_code"))
                    muni.ExecuteNonQuery();
                using var record=SqliteStore.Cmd(target,tx,"INSERT INTO meta(key,value) VALUES('fingerprint',@p0)",fingerprint);
                record.ExecuteNonQuery();
                tx.Commit();
                using var check=target.CreateCommand();check.CommandText="PRAGMA quick_check";
                if (!string.Equals(check.ExecuteScalar()?.ToString(),"ok",StringComparison.OrdinalIgnoreCase))
                    throw new DataIntegrityException("SEARCH_INDEX_DAMAGED","La ricostruzione dell'indice di ricerca degli edifici non è riuscita: il controllo di integrità del nuovo indice è fallito. Non è un problema di internet. Riprovare; se si ripete, controllare lo spazio libero e lo stato del disco.");
            }
            // Replace only the derived index after a complete successful build.
            File.Move(temp,IndexPath,overwrite:true);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    private static string Fts(string[] words)=>string.Join(" AND ",words.Select((x,i)=>"\""+x.Replace("\"","")+"\""+(i==words.Length-1?"*":"")));
    private static int EditDistance(string a,string b)
    {
        a=a.ToUpperInvariant();b=b.ToUpperInvariant();
        int[] prev=Enumerable.Range(0,b.Length+1).ToArray(),cur=new int[b.Length+1];
        for(int i=1;i<=a.Length;i++)
        {
            cur[0]=i;
            for(int j=1;j<=b.Length;j++)
                cur[j]=Math.Min(Math.Min(cur[j-1]+1,prev[j]+1),prev[j-1]+(a[i-1]==b[j-1]?0:1));
            (prev,cur)=(cur,prev);
        }
        return prev[b.Length];
    }
    private static string Fold(string s)
    {
        var d=s.Normalize(NormalizationForm.FormD);
        return new string(d.Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark)
            .ToArray()).Normalize(NormalizationForm.FormKC).ToUpperInvariant();
    }
    private static List<string> Words(string s)=>Regex.Matches(s.Normalize(NormalizationForm.FormKC),@"[\p{L}\p{N}]+")
        .Cast<Match>().Select(x=>x.Value).Take(12).ToList();
    private static string? FindMunicipalityCorrection(string word,SqliteConnection c)
    {
        if(word.Length<4||word.Length>35)return null;
        string folded=Fold(word);
        var entries=SqliteStore.Rows(c,null,"SELECT name FROM municipalities");
        int distance=3;string? best=null;bool tied=false;
        foreach(var item in entries)
        {
            var name=item["name"]?.ToString()??"";
            if(name.Contains(' ')) continue; // only single-word corrections; avoids splitting official names
            int d=EditDistance(folded,Fold(name));
            if(d<distance){distance=d;best=name;tied=false;}
            else if(d==distance)tied=true;
        }
        return !tied && distance<=2 ? best:null;
    }
    private static object MapAddress(Dictionary<string,object?> r)
    {
        var lonlat=SwissCrs.ToWgs(Convert.ToDouble(r["coord_e"],CultureInfo.InvariantCulture),
                                     Convert.ToDouble(r["coord_n"],CultureInfo.InvariantCulture));
        return new {type="address",egid=r["egid"],edid=r["edid"],street=r["via"],house_number=r["numero"],
            postcode=r["npa"],locality=r["localita"],municipality=r["municipality"],
            municipality_code=r["municipality_code"],category=r["categoria"],lon=lonlat.Lon,lat=lonlat.Lat};
    }
    public object Filters()
    {
        EnsureIndex();
        using var c=OpenIndex(IndexPath,SqliteOpenMode.ReadOnly);
        var municipalities=SqliteStore.Rows(c,null,
            "SELECT code,name FROM municipalities ORDER BY name");
        var categories=SqliteStore.Rows(c,null,
            "SELECT categoria AS category,COUNT(DISTINCT egid) AS buildings FROM addresses WHERE categoria IS NOT NULL GROUP BY categoria ORDER BY buildings DESC,categoria");
        return new{municipalities,categories};
    }

    /// <summary>Ranked public address/EGID suggestions; page counts refer to entrances, not buildings.</summary>
    public object Search(string? input,int page=1,int pageSize=20,string? municipalityCode=null,int? category=null)
    {
        string q=(input??"").Trim();
        if (q.Length is <2 or >120 || q.Any(char.IsControl))throw new ArgumentException("Ricerca: 2-120 caratteri senza controlli");
        if(page<1||page>200 || pageSize<1 || pageSize>50)throw new ArgumentException("Paginazione fuori dominio");
        if(!string.IsNullOrEmpty(municipalityCode) && (municipalityCode.Length>6 || !municipalityCode.All(char.IsDigit)))
            throw new ArgumentException("Codice Comune non valido");
        if(category is <0 or >9999)throw new ArgumentException("Categoria non valida");
        EnsureIndex();
        using var c=OpenIndex(IndexPath,SqliteOpenMode.ReadOnly);
        string? house=null,correction=null;
        string normalized=q.Normalize(NormalizationForm.FormKC);
        normalized=Regex.Replace(normalized,@"(?<!\p{L})(\d{1,3})\s*[/\-]\s*(\p{L}{1,3})(?!\p{L})",m=>m.Groups[1].Value+m.Groups[2].Value);
        var tokens=Words(normalized);
        bool exactEgid=tokens.Count==1 && Regex.IsMatch(tokens[0],@"^\d{1,10}$");
        if(!exactEgid && tokens.Count>1)
        {
            int index=tokens.FindLastIndex(x=>Regex.IsMatch(x,@"^\d{1,3}[\p{L}]{0,3}$"));
            if(index>=0){house=CivicKey(tokens[index]);tokens.RemoveAt(index);}
        }
        if(tokens.Count==0)throw new ArgumentException("Termini di ricerca mancanti");
        var filterSql="";
        var pars=new List<object?>();
        string querySql;
        if(exactEgid)
        {
            if(!long.TryParse(tokens[0],NumberStyles.None,CultureInfo.InvariantCulture,out long id)||id<=0||id>=10_000_000_000L)
                throw new ArgumentException("EGID fuori dominio");
            querySql="SELECT a.* FROM addresses a WHERE a.egid=@p0";
            pars.Add(id);
        }
        else
        {
            string fts=Fts(tokens.ToArray());
            querySql="SELECT a.* FROM address_fts JOIN addresses a ON a.id=address_fts.rowid WHERE address_fts MATCH @p0";
            pars.Add(fts);
            if(house!=null){filterSql+=" AND a.numero_key=@p"+pars.Count;pars.Add(house);}
        }
        if(!string.IsNullOrWhiteSpace(municipalityCode))
        {filterSql+=" AND a.municipality_code=@p"+pars.Count;pars.Add(municipalityCode);}
        if(category.HasValue){filterSql+=" AND a.categoria=@p"+pars.Count;pars.Add(category.Value);}
        string baseSql=querySql+filterSql;
        long total=SqliteStore.Count(c,null,"SELECT COUNT(*) FROM ("+baseSql+")",pars.ToArray());
        if(total==0 && exactEgid && tokens[0].Length==4)
        {
            // A four-digit number may also be a Swiss postcode. Only use it if
            // there was no matching EGID, so exact identifiers win.
            exactEgid=false;
            querySql="SELECT a.* FROM address_fts JOIN addresses a ON a.id=address_fts.rowid WHERE address_fts MATCH @p0";
            pars[0]=Fts(tokens.ToArray());
            baseSql=querySql+filterSql;
            total=SqliteStore.Count(c,null,"SELECT COUNT(*) FROM ("+baseSql+")",pars.ToArray());
        }
        if(total==0 && !exactEgid)
        {
            // Deliberately restricted to an unambiguous single-word municipality typo.
            // Never replace streets, house numbers or a matching official identifier.
            if(tokens.Count==1)
            {
                correction=FindMunicipalityCorrection(tokens[0],c);
                if(correction!=null)
                {
                    pars[0]=Fts(new[]{correction});
                    total=SqliteStore.Count(c,null,"SELECT COUNT(*) FROM ("+baseSql+")",pars.ToArray());
                    if(total==0)correction=null;
                }
            }
        }
        long totalBuildings=total==0?0:SqliteStore.Count(c,null,"SELECT COUNT(DISTINCT a.egid) FROM ("+baseSql+") a",pars.ToArray());
        var pageArgs=pars.Concat(new object?[]{pageSize,(page-1)*pageSize}).ToArray();
        string sorting=exactEgid ? " ORDER BY a.id" : " ORDER BY bm25(address_fts),a.id";
        // Avoid the nested alias in pagination: all columns are provided by addresses.
        var items=SqliteStore.Rows(c,null,baseSql+sorting+" LIMIT @p"+pars.Count+" OFFSET @p"+(pars.Count+1),pageArgs)
            .Select(MapAddress).ToList();
        string folded=Fold(correction??q);
        var municipalities=SqliteStore.Rows(c,null,
                "SELECT name,code FROM municipalities")
            .Where(x=>Fold(x["name"]?.ToString()??"").StartsWith(folded,StringComparison.Ordinal))
            .OrderBy(x=>x["name"]?.ToString(),StringComparer.Ordinal)
            .Take(6)
            .Select(x=>new{type="municipality",name=x["name"],code=x["code"]}).ToArray();
        return new{query=q,effective_query=correction??q,did_you_mean=correction,items,municipalities,
            total_addresses=total,total_buildings=totalBuildings,page,page_size=pageSize,has_more=(long)page*pageSize<total,
            source="UST/REA — indirizzi ingresso nel GeoPackage",index_source_sha256=currentSha};
    }
}
