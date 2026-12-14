namespace SwissFm.Domain;
public sealed record PortfolioFilter(long PortfolioId, int Year, string Region = "TI");
public sealed record InvoiceAllocation(long BuildingId, int FiscalYear, string AllocatedChf, string AllocationMethod, string EvidenceRef);
public sealed record InvoiceLine(int LineNo, string CostType, string? ServiceCode, string GrossChf,
    string PeriodStart, string PeriodEnd, List<InvoiceAllocation> Allocations,
    string VatStatus = "NOT_PROVIDED", string Recoverability = "UNVERIFIED",
    string? NetChf = null, string? VatChf = null, string? TaxEvidenceRef = null,
    string? SourceSystem = null, string? AccountCode = null, string? MappingEvidence = null);
public sealed record InvoiceCreate(long PortfolioId, string DocumentType, string Supplier, string DocumentRef,
    string DocumentDate, string GrossChf, string EvidenceRef, List<InvoiceLine> Lines);
public sealed record InvoiceVerify(long PortfolioId, string VerificationRef);
/// <summary>v0.4.6: a pending invoice is set aside, with the reason. Its number becomes free again for the corrected entry.</summary>
public sealed record InvoiceReject(long PortfolioId, string Reason);
public sealed record Reconcile(long PortfolioId, long BuildingId, int Year, string GlOpexTotalChf,
    string ReconciliationDocument, string? ReopenReason = null);
public sealed record LoginRequest(string Username, string Password);
public sealed record CreateAsset(long PortfolioId, long BuildingId, string Name, int? ConditionGrade,
    string? InspectedOn, string EvidenceRef);
public sealed record MeterReading(long PortfolioId, long MeterId, string PeriodStart, string PeriodEnd,
    string Quantity, string SourceRef);
