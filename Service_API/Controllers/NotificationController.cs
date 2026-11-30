using Contracts.DTOs.Notification;
using Contracts.interfaces.Repository;
using Contracts.Responses;
using Entities.Models.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Service_API.BaseControllers;
using System.Security.Claims;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class NotificationController : BaseController<Notification, NotificationDto, NotificationCreateDto, NotificationUpdateDto>
{
    private readonly IRepositoryWrapper _repositoryWrapper;

    public NotificationController(IRepositoryWrapper repositoryWrapper)
    {
        _repositoryWrapper = repositoryWrapper;
        _repository = repositoryWrapper.Notifications;
    }

    [HttpPost]
    public override async Task<IActionResult> Create([FromBody] NotificationCreateDto createDto)
    {
        if (createDto.UserId <= 0)
        {
            createDto.UserId = GetCurrentUserId();
        }

        if (createDto.UserId <= 0)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "Recipient UserId is required and must be greater than 0."
            });
        }

        var recipient = await _repositoryWrapper.Users.GetByIdWithGroupAsync(createDto.UserId);
        if (recipient == null)
        {
            return BadRequest(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = $"Recipient user with ID {createDto.UserId} does not exist."
            });
        }

        return await base.Create(createDto);
    }

    [HttpGet("my-notifications")]
    public async Task<IActionResult> GetMyNotifications([FromQuery] bool unreadOnly = false)
    {
        long userId = GetCurrentUserId();
        if (userId <= 0)
        {
            return Unauthorized(new SingleObjectResponseModel
            {
                IsDone = false,
                ReturnMessage = "Invalid user claims."
            });
        }

        var notifications = await _repositoryWrapper.Notifications.GetNotificationsForUserAsync(userId, unreadOnly);
        return Ok(new SingleObjectResponseModel<List<NotificationDto>>
        {
            IsDone = true,
            ReturnMessage = "Notifications retrieved successfully.",
            SingleObject = notifications
        });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount()
    {
        long userId = GetCurrentUserId();
        int count = await _repositoryWrapper.Notifications.GetUnreadCountAsync(userId);

        return Ok(new SingleObjectResponseModel<int>
        {
            IsDone = true,
            ReturnMessage = "Unread notifications count retrieved.",
            SingleObject = count
        });
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkAsRead([FromRoute] int id)
    {
        long userId = GetCurrentUserId();
        await _repositoryWrapper.Notifications.MarkAsReadAsync(id, userId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "Notification marked as read."
        });
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllAsRead()
    {
        long userId = GetCurrentUserId();
        await _repositoryWrapper.Notifications.MarkAllAsReadAsync(userId);

        return Ok(new SingleObjectResponseModel
        {
            IsDone = true,
            ReturnMessage = "All notifications marked as read."
        });
    }

    private long GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier) 
                 ?? User.FindFirst("sub")
                 ?? User.FindFirst("nameid")
                 ?? User.FindFirst("user_id")
                 ?? User.FindFirst("id");
        return claim != null && long.TryParse(claim.Value, out long userId) ? userId : 0;
    }
}
