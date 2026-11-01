using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Loans.Domain;

public enum DocumentType { PanCard, AddressProof, SalarySlips, BankStatement, IncomeTaxReturns, BusinessProof }

/// <summary>Uploaded → Verified / Rejected by a Loan Officer; a re-upload of the same type supersedes the previous file.</summary>
public enum DocumentStatus { Uploaded, Verified, Rejected, Superseded }

public sealed record DocumentRequirement(DocumentType Type, string Label, string Hint);

/// <summary>The documents a credit decision needs, by product and how the applicant earns.</summary>
public static class DocumentRequirements
{
    public static IReadOnlyList<DocumentRequirement> For(ProductType product, EmploymentType employment)
    {
        var list = new List<DocumentRequirement>
        {
            new(DocumentType.PanCard, "PAN card", "A clear copy of your PAN card."),
            new(DocumentType.AddressProof, "Address proof", "Aadhaar, passport, voter ID, or a utility bill less than 3 months old."),
        };
        if (product == ProductType.Gold) return list;

        if (employment == EmploymentType.Salaried)
        {
            list.Add(new(DocumentType.SalarySlips, "Salary slips", "Your last 3 months' salary slips, in one file."));
            list.Add(new(DocumentType.BankStatement, "Bank statement", "Your salary account statement for the last 6 months."));
            return list;
        }

        list.Add(new(DocumentType.IncomeTaxReturns, "Income tax returns", "ITR with computation of income for the last 2 years."));
        list.Add(product == ProductType.Business
            ? new(DocumentType.BankStatement, "Bank statement", "Business current account statement for the last 12 months.")
            : new(DocumentType.BankStatement, "Bank statement", "Your primary account statement for the last 6 months."));
        if (product == ProductType.Business)
            list.Add(new(DocumentType.BusinessProof, "Business proof", "GST certificate, Udyam registration or shop and establishment licence."));
        return list;
    }
}

public sealed class ApplicationDocument : AuditableEntity
{
    private ApplicationDocument() { }

    public Guid ApplicationId { get; private set; }
    public DocumentType DocumentType { get; private set; }
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = "";
    public DocumentStatus Status { get; private set; } = DocumentStatus.Uploaded;
    public Guid UploadedBy { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? RejectionReason { get; private set; }

    /// <summary>Superseded files are kept for the audit trail but no longer count.</summary>
    public bool IsCurrent => Status != DocumentStatus.Superseded;

    public static ApplicationDocument Upload(Guid applicationId, DocumentType type, string fileName, string contentType, long size, string sha256,
        Guid uploadedBy, DateTimeOffset now) => new()
    {
        ApplicationId = applicationId,
        DocumentType = type,
        FileName = fileName,
        ContentType = contentType,
        SizeBytes = size,
        Sha256 = sha256,
        UploadedBy = uploadedBy,
        UploadedAt = now,
    };

    public void Verify(Guid officerId, DateTimeOffset now)
    {
        if (Status != DocumentStatus.Uploaded) throw new DomainException("document.not_pending", "Only a newly uploaded document can be verified.");
        Status = DocumentStatus.Verified;
        ReviewedBy = officerId;
        ReviewedAt = now;
        RejectionReason = null;
    }

    public void Reject(Guid officerId, string reason, DateTimeOffset now)
    {
        if (Status is not (DocumentStatus.Uploaded or DocumentStatus.Verified))
            throw new DomainException("document.not_current", "This document has been replaced.");
        Status = DocumentStatus.Rejected;
        ReviewedBy = officerId;
        ReviewedAt = now;
        RejectionReason = reason.Trim();
    }

    public void Supersede()
    {
        if (Status == DocumentStatus.Verified)
            throw new DomainException("document.verified", "This document is already verified and cannot be replaced.");
        Status = DocumentStatus.Superseded;
    }
}

/// <summary>File bytes, kept apart from the metadata so listing documents never loads them.</summary>
public sealed class DocumentContent : Entity
{
    private DocumentContent() { }

    public byte[] Data { get; private set; } = [];

    public static DocumentContent For(ApplicationDocument document, byte[] data) => new() { Id = document.Id, Data = data };
}
