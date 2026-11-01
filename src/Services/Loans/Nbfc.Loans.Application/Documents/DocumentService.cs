using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Loans;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Application.Documents;

public sealed record ApplicationDocumentDto(
    Guid Id, string DocumentType, string FileName, string ContentType, long SizeBytes, string Status, DateTimeOffset UploadedAt,
    DateTimeOffset? ReviewedAt, string? RejectionReason);

public sealed record DocumentRequirementDto(string DocumentType, string Label, string Hint, ApplicationDocumentDto? Document);

public sealed record ApplicationDocumentsDto(
    Guid ApplicationId, IReadOnlyList<DocumentRequirementDto> Requirements, int RequiredCount, int UploadedCount, int VerifiedCount,
    bool AllUploaded, bool AllVerified, bool CanUpload, bool CanReview);

public sealed record DocumentFile(string FileName, string ContentType, byte[] Data);

/// <summary>
/// KYC and income documents attached to an application. Customers upload (and re-upload rejected files) until the
/// credit decision; a Loan Officer verifies or rejects each one. Every change after submission publishes
/// <see cref="ApplicationDocumentsReviewed"/>, which Credit uses to hold recommendation and approval until all
/// required documents are verified.
/// </summary>
public sealed class DocumentService(ILoansDbContext db, IMessagePublisher bus, ICurrentUser currentUser, TimeProvider clock)
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly ApplicationStatus[] UploadOpen =
    [
        ApplicationStatus.Draft, ApplicationStatus.Submitted, ApplicationStatus.KycPending, ApplicationStatus.KycManualReview,
        ApplicationStatus.CreditCheckPending, ApplicationStatus.UnderReview,
    ];

    private static readonly ApplicationStatus[] ReviewOpen =
    [
        ApplicationStatus.Submitted, ApplicationStatus.KycPending, ApplicationStatus.KycManualReview, ApplicationStatus.CreditCheckPending,
        ApplicationStatus.UnderReview,
    ];

    public async Task<Result<ApplicationDocumentsDto>> GetAsync(Guid applicationId, CancellationToken ct)
    {
        var app = await LoadVisibleAsync(applicationId, ct);
        if (app is null) return Error.NotFound("Application");
        return await BuildAsync(app, ct);
    }

    public async Task<Result<ApplicationDocumentsDto>> UploadAsync(Guid applicationId, DocumentType type, string fileName, byte[] data, CancellationToken ct)
    {
        var app = await db.Applications.SingleOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == currentUser.UserId, ct);
        if (app is null) return Error.NotFound("Application");
        if (!UploadOpen.Contains(app.Status))
            return Error.Conflict("documents.closed", "Documents can no longer be changed for this application.");
        if (!DocumentRequirements.For(app.ProductType, app.Applicant.EmploymentType).Any(r => r.Type == type))
            return Error.Validation("documents.not_required", "This document is not needed for this application.");
        if (data.Length == 0) return Error.Validation("documents.empty", "The file is empty.");
        if (data.Length > MaxBytes) return Error.Validation("documents.too_large", "Files can be at most 5 MB.");
        if (DetectContentType(data) is not { } contentType)
            return Error.Validation("documents.type", "Upload a PDF, JPG or PNG file.");

        var previous = await db.Documents
            .Where(d => d.ApplicationId == app.Id && d.DocumentType == type && d.Status != DocumentStatus.Superseded)
            .ToListAsync(ct);
        if (previous.Any(d => d.Status == DocumentStatus.Verified))
            return Error.Conflict("documents.verified", "This document is already verified.");
        foreach (var d in previous) d.Supersede();

        var document = ApplicationDocument.Upload(app.Id, type, CleanFileName(fileName, contentType), contentType, data.Length,
            Convert.ToHexStringLower(SHA256.HashData(data)), currentUser.UserId, clock.GetUtcNow());
        db.Documents.Add(document);
        db.DocumentContents.Add(DocumentContent.For(document, data));

        var result = await BuildAsync(app, ct, pending: document);
        PublishIfSubmitted(app, result);
        await db.SaveChangesAsync(ct);
        return result;
    }

    public async Task<Result<DocumentFile>> ContentAsync(Guid applicationId, Guid documentId, CancellationToken ct)
    {
        if (await LoadVisibleAsync(applicationId, ct) is null) return Error.NotFound("Application");
        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.ApplicationId == applicationId, ct);
        if (document is null) return Error.NotFound("Document");
        var content = await db.DocumentContents.AsNoTracking().SingleAsync(c => c.Id == documentId, ct);
        return new DocumentFile(document.FileName, document.ContentType, content.Data);
    }

    /// <summary>Loan Officer decision on one document.</summary>
    public async Task<Result<ApplicationDocumentsDto>> ReviewAsync(Guid applicationId, Guid documentId, bool approve, string? reason, CancellationToken ct)
    {
        var app = await db.Applications.SingleOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return Error.NotFound("Application");
        if (!ReviewOpen.Contains(app.Status))
            return Error.Conflict("documents.review_closed", "Documents can only be reviewed after submission and before the credit decision.");
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId && d.ApplicationId == applicationId, ct);
        if (document is null) return Error.NotFound("Document");

        if (approve) document.Verify(currentUser.UserId, clock.GetUtcNow());
        else
        {
            if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
                return Error.Validation("documents.reason", "Tell the customer why the document was rejected (at least 5 characters).");
            document.Reject(currentUser.UserId, reason, clock.GetUtcNow());
        }

        var result = await BuildAsync(app, ct);
        PublishIfSubmitted(app, result);
        await db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>Labels of required documents not yet uploaded (or rejected and not replaced); empty when ready to submit.</summary>
    public async Task<IReadOnlyList<string>> MissingAsync(LoanApplication app, CancellationToken ct)
    {
        var result = await BuildAsync(app, ct);
        return result.Requirements.Where(r => r.Document is null || r.Document.Status == nameof(DocumentStatus.Rejected))
            .Select(r => r.Label).ToList();
    }

    private void PublishIfSubmitted(LoanApplication app, ApplicationDocumentsDto state)
    {
        if (app.Status == ApplicationStatus.Draft) return;
        bus.Publish(new ApplicationDocumentsReviewed(app.Id, state.AllVerified, state.VerifiedCount, state.RequiredCount, clock.GetUtcNow()), app.Id);
    }

    /// <param name="pending">A document added in this unit of work (not yet saved, so not visible to the query).</param>
    private async Task<ApplicationDocumentsDto> BuildAsync(LoanApplication app, CancellationToken ct, ApplicationDocument? pending = null)
    {
        var saved = await db.Documents.AsNoTracking()
            .Where(d => d.ApplicationId == app.Id && d.Status != DocumentStatus.Superseded)
            .ToListAsync(ct);
        // A tracked change in this unit of work (verify / reject / supersede) wins over the stored row.
        var tracked = db.Documents.Local.Where(d => d.ApplicationId == app.Id).ToDictionary(d => d.Id);
        var current = saved.Select(d => tracked.GetValueOrDefault(d.Id) ?? d)
            .Concat(pending is null ? [] : [pending])
            .Where(d => d.IsCurrent)
            .GroupBy(d => d.DocumentType)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.UploadedAt).First());

        var requirements = DocumentRequirements.For(app.ProductType, app.Applicant.EmploymentType)
            .Select(r => new DocumentRequirementDto(r.Type.ToString(), r.Label, r.Hint,
                current.TryGetValue(r.Type, out var d) ? ToDto(d) : null))
            .ToList();

        var uploaded = requirements.Count(r => r.Document?.Status is nameof(DocumentStatus.Uploaded) or nameof(DocumentStatus.Verified));
        var verified = requirements.Count(r => r.Document?.Status == nameof(DocumentStatus.Verified));
        var canUpload = currentUser.IsInRole(Roles.Customer) && app.CustomerId == currentUser.UserId && UploadOpen.Contains(app.Status);
        var canReview = currentUser.IsInRole(Roles.LoanOfficer) && ReviewOpen.Contains(app.Status);
        return new ApplicationDocumentsDto(app.Id, requirements, requirements.Count, uploaded, verified,
            uploaded == requirements.Count, verified == requirements.Count, canUpload, canReview);
    }

    private Task<LoanApplication?> LoadVisibleAsync(Guid applicationId, CancellationToken ct) =>
        currentUser.IsStaff
            ? db.Applications.SingleOrDefaultAsync(a => a.Id == applicationId, ct)
            : db.Applications.SingleOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == currentUser.UserId, ct);

    private static ApplicationDocumentDto ToDto(ApplicationDocument d) => new(d.Id, d.DocumentType.ToString(), d.FileName, d.ContentType,
        d.SizeBytes, d.Status.ToString(), d.UploadedAt, d.ReviewedAt, d.RejectionReason);

    /// <summary>The type comes from the file's own bytes, never from the client's header or extension.</summary>
    private static string? DetectContentType(byte[] data) => data switch
    {
        [0x25, 0x50, 0x44, 0x46, ..] => "application/pdf",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        _ => null,
    };

    private static string CleanFileName(string fileName, string contentType)
    {
        var name = Path.GetFileName(fileName ?? "").Trim();
        name = new string(name.Where(c => !char.IsControl(c) && c is not ('"' or '\\' or '/')).ToArray());
        if (name.Length == 0) name = "document";
        if (name.Length > 150) name = name[..150];
        var ext = contentType switch { "application/pdf" => ".pdf", "image/jpeg" => ".jpg", _ => ".png" };
        return name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || (ext == ".jpg" && name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            ? name
            : name + ext;
    }
}
