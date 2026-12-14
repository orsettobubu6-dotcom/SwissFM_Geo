namespace SwissFm.Domain;

/// <summary>DEV, derived values only: y = gain*x + offset in the same unit. Standard uncertainty
/// (k=1) assumes independent input, gain and offset, first-order propagation, no covariances.
/// Not a calibration certificate; raw values are never overwritten.</summary>
public sealed record EsitoCalibrazione(decimal Originale, decimal Corretto, double IncertezzaStandard, string Unita, string Versione);
public sealed record CalibrazioneLineare(string Unita, string Versione, decimal Guadagno, decimal Offset,
    double UGuadagno, double UOffset, decimal Minimo, decimal Massimo)
{
    public bool TryApplica(decimal originale, double uOriginale, out EsitoCalibrazione? esito)
    {
        esito = null;
        var unit = RegistroMetrologico.Tutte.FirstOrDefault(x => x.Codice == Unita);
        if (unit is null || !unit.Lineare || unit.Grandezza is "stato" or "conteggio" || string.IsNullOrWhiteSpace(Versione) ||
            Guadagno <= 0 || Minimo > Massimo || originale < Minimo || originale > Massimo ||
            !ValidU(UGuadagno) || !ValidU(UOffset) || !ValidU(uOriginale)) return false;
        if ((Unita == "K" && originale < 0) || (Unita == "C" && originale < -273.15m)) return false;
        try
        {
            decimal y = checked(Guadagno * originale + Offset);
            if ((Unita == "K" && y < 0) || (Unita == "C" && y < -273.15m)) return false;
            double a = (double)Guadagno * uOriginale, b = (double)originale * UGuadagno, c = UOffset;
            if (!double.IsFinite(a) || !double.IsFinite(b)) return false;
            // Scale before squaring to avoid intermediate overflows/underflows.
            double scale = Math.Max(Math.Abs(a), Math.Max(Math.Abs(b), c));
            double u = scale == 0 ? 0 : scale * Math.Sqrt(Math.Pow(a/scale,2) + Math.Pow(b/scale,2) + Math.Pow(c/scale,2));
            if (!double.IsFinite(u)) return false;
            esito = new(originale,y,u,Unita,Versione); return true;
        }
        catch (OverflowException) { return false; }
    }
    private static bool ValidU(double u) => double.IsFinite(u) && u >= 0;
}
