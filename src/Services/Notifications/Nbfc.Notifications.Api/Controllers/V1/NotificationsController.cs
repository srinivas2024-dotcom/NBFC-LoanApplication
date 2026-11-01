using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Notifications.Application;

namespace Nbfc.Notifications.Api.Controllers.V1;

[ApiVersion(1)]
[Route("api/v{version:apiVersion}/notifications")]
public sealed class NotificationsController(InboxService inbox, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>The signed-in user's in-app notifications.</summary>
    [HttpGet]
    public Task<PagedResult<UserNotificationDto>> Mine(bool unreadOnly = false, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        inbox.MineAsync(currentUser.UserId, unreadOnly, page, pageSize, ct);

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) => Ok(new { count = await inbox.UnreadCountAsync(currentUser.UserId, ct) });

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct) => FromResult(await inbox.MarkReadAsync(currentUser.UserId, id, ct));

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct) => FromResult(await inbox.MarkReadAsync(currentUser.UserId, null, ct));

    /// <summary>SMS/email delivery log (masked recipients) for operations.</summary>
    [HttpGet("deliveries")]
    [Authorize(Policy = Policies.Admin)]
    public Task<PagedResult<DeliveryLogDto>> Deliveries(string? status, int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        inbox.DeliveryLogAsync(status, page, pageSize, ct);
}
