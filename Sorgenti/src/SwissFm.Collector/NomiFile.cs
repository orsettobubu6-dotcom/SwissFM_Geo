using System.Globalization;

namespace SwissFm.Collector;

/// <summary>
/// v0.4.34 (minacce B6) · Safe names for the files the program writes from a sensor code (--esporta, --rapporto): only ASCII letters, digits, «_», «-» and «.»;
/// no name that Windows reserves for a device (CON, PRN, AUX, NUL, COM1-9, LPT1-9, with or without an extension: «NUL.csv» is still the device), no name that starts
/// with a dot or ends with one. A reserved name gets a leading «_». Pure, never throws.
/// </summary>
public static class NomiFile
{
    private static readonly HashSet<string> Riservati=new(StringComparer.OrdinalIgnoreCase)
    {
        "CON","PRN","AUX","NUL","COM0","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT0","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"
    };
    public const int Massimo=100;

    /// <summary>The safe stem of a file name (without extension) for a code.</summary>
    public static string Sicuro(string? code)
    {
        string safe=new string((code??"").Select(ch=>char.IsAsciiLetterOrDigit(ch)||ch is '_' or '-' or '.'?ch:'_').ToArray());
        if(safe.Length>Massimo)safe=safe[..Massimo];
        safe=safe.TrimEnd('.');
        if(safe.Length==0)return "sensore";
        if(safe[0]=='.')safe="_"+safe;
        string first=safe.Split('.')[0];
        if(Riservati.Contains(first))safe="_"+safe;
        return safe;
    }

    /// <summary>The safe stem, made different from every stem already used (a number is added: «_2», «_3»…); «used» is updated.</summary>
    public static string Univoco(string? code,HashSet<string> used)
    {
        string safe=Sicuro(code);
        string stem=safe;
        for(int n=2;!used.Add(stem);n++)stem=safe+"_"+n.ToString(CultureInfo.InvariantCulture);
        return stem;
    }
}
