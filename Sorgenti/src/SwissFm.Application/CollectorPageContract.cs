using System.Text.Json;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SwissFm.Application;

/// <summary>Validates pagination before any ingestion. Gaps in IDs are legitimate; skipped IDs invented by a page are not.</summary>
public static class CollectorPageContract
{
    // v0.4.44.16: canonical exported-row fingerprint, shared by the two programs. Not a signature.
    public static string Fingerprint(long id,string topic,string key,string utc,long milli,string quality,string reason,string timeSource)
    {
        string[] fields=[id.ToString(CultureInfo.InvariantCulture),topic,key,utc,milli.ToString(CultureInfo.InvariantCulture),quality,reason,timeSource];
        string canonical="SWISSFM-EXPORTED-ROW-1:"+string.Concat(fields.Select(value=>Encoding.UTF8.GetByteCount(value).ToString(CultureInfo.InvariantCulture)+":"+value));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static bool Valid(JsonElement rows,long requested,long lastId,bool more,int limit,bool legacy)
    {
        if(requested<0||lastId<0||limit<1||rows.ValueKind!=JsonValueKind.Array)return false;
        int count=rows.GetArrayLength();
        if(count>limit||(more&&count!=limit))return false;
        if(count==0)return !more&&(lastId==requested||(legacy&&lastId<requested));
        long previous=requested;
        foreach(var item in rows.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object||!item.TryGetProperty("id",out var id)||
                id.ValueKind!=JsonValueKind.Number||!id.TryGetInt64(out long n)||n<=previous)return false;
            previous=n;
        }
        return previous==lastId;
    }
}
