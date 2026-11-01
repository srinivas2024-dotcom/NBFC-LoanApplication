using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Loans.Application.Documents;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Api.Controllers.V1;

public sealed record ReviewDocumentRequest(bool Approve, [StringLength(500)] string? Reason);

/// <summary>Documents attached to an application: the customer uploads, a Loan Officer verifies; staff and the owner can view.</summary>
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/loans/applications/{id:guid}/documents")]
public sealed class DocumentsController(DocumentService documents) : ApiControllerBase
{
    private const long RequestLimit = DocumentService.MaxBytes + 64 * 1024;

    /// <summary>The required documents for this application and the current file (and its review) for each.</summary>
    [HttpGet]
    [Authorize]
    public async Task<IActionResult> List(Guid id, CancellationToken ct) => FromResult(await documents.GetAsync(id, ct));

    /// <summary>Uploads (or replaces a rejected) document. PDF, JPG or PNG, at most 5 MB.</summary>
    [HttpPost]
    [Authorize(Policy = Policies.Customer)]
    [RequestSizeLimit(RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimit)]
    public async Task<IActionResult> Upload(Guid id, [FromForm] DocumentType documentType, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new ProblemDetails { Title = "Choose a file to upload.", Status = 400 });
        if (file.Length > DocumentService.MaxBytes)
            return BadRequest(new ProblemDetails { Title = "Files can be at most 5 MB.", Status = 400, Extensions = { ["code"] = "documents.too_large" } });

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return FromResult(await documents.UploadAsync(id, documentType, file.FileName, buffer.ToArray(), ct));
    }

    /// <summary>Streams the file inline so the browser can preview it.</summary>
    [HttpGet("{documentId:guid}/content")]
    [Authorize]
    public async Task<IActionResult> Content(Guid id, Guid documentId, CancellationToken ct)
    {
        var result = await documents.ContentAsync(id, documentId, ct);
        if (!result.IsSuccess) return Failure(result.Error!);
        var file = result.Value;
        Response.Headers[HeaderNames.ContentDisposition] = new ContentDispositionHeaderValue("inline") { FileNameStar = file.FileName }.ToString();
        Response.Headers[HeaderNames.CacheControl] = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Data, file.ContentType);
    }

    [HttpPost("{documentId:guid}/review")]
    [Authorize(Policy = Policies.LoanOfficer)]
    public async Task<IActionResult> Review(Guid id, Guid documentId, ReviewDocumentRequest r, CancellationToken ct) =>
        FromResult(await documents.ReviewAsync(id, documentId, r.Approve, r.Reason, ct));
}
