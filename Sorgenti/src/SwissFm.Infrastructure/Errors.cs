namespace SwissFm.Infrastructure;

/// <summary>
/// v0.4.28 · Stored data that no longer matches its own checksum or integrity check (a damaged attachment, a damaged search index).
/// It is a local fault, never a failure of the federal service: the answer is 500 with a stable <see cref="Code"/>.
/// </summary>
public sealed class DataIntegrityException:Exception
{
    public string Code{get;}
    public DataIntegrityException(string code,string message):base(message){Code=code;}
}

/// <summary>
/// v0.4.29 · A refusal of a business rule (answer 409) with a stable <see cref="Code"/> for programs; the message is the sentence for the person.
/// It is an InvalidOperationException, so every existing 409 handling keeps working.
/// </summary>
public sealed class RuleConflictException:InvalidOperationException
{
    public string Code{get;}
    public RuleConflictException(string code,string message):base(message){Code=code;}
}

/// <summary>v0.4.28 · A function that is switched off on purpose (answer 503). Any other NotSupportedException is a bug (500).</summary>
public sealed class FeatureDisabledException:NotSupportedException
{
    public FeatureDisabledException(string message):base(message){}
}

/// <summary>v0.4.28 · The date in Switzerland, not the date of the PC (an office PC set to another zone must not change the default year).</summary>
public static class SwissClock
{
    private static readonly TimeZoneInfo Zone=Find();
    private static TimeZoneInfo Find()
    {
        foreach(var id in new[]{"Europe/Zurich","W. Europe Standard Time"})
        {
            try{return TimeZoneInfo.FindSystemTimeZoneById(id);}catch(Exception e) when(e is TimeZoneNotFoundException or InvalidTimeZoneException){}
        }
        return TimeZoneInfo.Local;
    }
    public static DateTime Now=>TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,Zone);
    public static int CurrentYear=>Now.Year;
}
