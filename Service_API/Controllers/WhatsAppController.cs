using Contracts.DTOs.WhatsApp;
using Contracts.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Service_API.Services;

namespace Service_API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class WhatsAppController : ControllerBase
{
    private readonly IWhatsAppService _whatsAppService;

    public WhatsAppController(IWhatsAppService whatsAppService)
    {
        _whatsAppService = whatsAppService;
    }

    private int GetBranchId()
    {
        var claim = User.FindFirst("branch_id")?.Value ?? User.FindFirst("BranchId")?.Value;
        if (int.TryParse(claim, out var bId) && bId > 0)
            return bId;
        if (HttpContext.Request.Headers.TryGetValue("X-Branch-Id", out var hVal) && int.TryParse(hVal, out var hId) && hId > 0)
            return hId;
        return 1;
    }

    private string GetPublicBaseUrl()
    {
        return $"{Request.Scheme}://{Request.Host}";
    }

    // ==========================================
    // 1. Booking Reminder Endpoints
    // ==========================================

    [HttpGet("booking/{id:int}/preview")]
    public async Task<IActionResult> GetBookingReminderPreview([FromRoute] int id)
    {
        try
        {
            var branchId = GetBranchId();
            var preview = await _whatsAppService.GetBookingReminderPreviewAsync(id, branchId);
            return Ok(new SingleObjectResponseModel<WhatsAppPreviewDto>
            {
                IsDone = true,
                ReturnMessage = "تم تجهيز معاينة رسالة تذكير الحجز بنجاح.",
                SingleObject = preview
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = ex.Message });
        }
    }

    [HttpPost("booking/{id:int}/send")]
    public async Task<IActionResult> SendBookingReminder([FromRoute] int id)
    {
        try
        {
            var branchId = GetBranchId();
            var result = await _whatsAppService.SendBookingReminderAsync(id, branchId);
            return Ok(new SingleObjectResponseModel<WhatsAppSendResult>
            {
                IsDone = result.Success,
                ReturnMessage = result.ReturnMessage,
                SingleObject = result
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = ex.Message });
        }
    }

    // ==========================================
    // 2. Car Ready Endpoints
    // ==========================================

    [HttpGet("jobcard/{id:int}/car-ready-preview")]
    public async Task<IActionResult> GetCarReadyPreview([FromRoute] int id)
    {
        try
        {
            var branchId = GetBranchId();
            var preview = await _whatsAppService.GetCarReadyPreviewAsync(id, branchId);
            return Ok(new SingleObjectResponseModel<WhatsAppPreviewDto>
            {
                IsDone = true,
                ReturnMessage = "تم تجهيز معاينة إشعار جاهزية السيارة بنجاح.",
                SingleObject = preview
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = ex.Message });
        }
    }

    [HttpPost("jobcard/{id:int}/car-ready-send")]
    public async Task<IActionResult> SendCarReadyNotification([FromRoute] int id)
    {
        try
        {
            var branchId = GetBranchId();
            var result = await _whatsAppService.SendCarReadyNotificationAsync(id, branchId);
            return Ok(new SingleObjectResponseModel<WhatsAppSendResult>
            {
                IsDone = result.Success,
                ReturnMessage = result.ReturnMessage,
                SingleObject = result
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = ex.Message });
        }
    }

    // ==========================================
    // 3. Invoice Endpoints
    // ==========================================

    [HttpGet("jobcard/{id:int}/invoice-preview")]
    public async Task<IActionResult> GetInvoicePreview([FromRoute] int id)
    {
        try
        {
            var branchId = GetBranchId();
            var baseUrl = GetPublicBaseUrl();
            var preview = await _whatsAppService.GetInvoicePreviewAsync(id, branchId, baseUrl);
            return Ok(new SingleObjectResponseModel<WhatsAppPreviewDto>
            {
                IsDone = true,
                ReturnMessage = "تم تجهيز معاينة رسالة الفاتورة بنجاح.",
                SingleObject = preview
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = ex.Message });
        }
    }

    [HttpPost("jobcard/{id:int}/invoice-send")]
    public async Task<IActionResult> SendInvoiceNotification([FromRoute] int id)
    {
        try
        {
            var branchId = GetBranchId();
            var baseUrl = GetPublicBaseUrl();
            var result = await _whatsAppService.SendInvoiceNotificationAsync(id, branchId, baseUrl);
            return Ok(new SingleObjectResponseModel<WhatsAppSendResult>
            {
                IsDone = result.Success,
                ReturnMessage = result.ReturnMessage,
                SingleObject = result
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = ex.Message });
        }
    }

    // ==========================================
    // 4. Custom Direct Link Generator
    // ==========================================

    [HttpPost("custom-link")]
    public IActionResult GenerateCustomLink([FromBody] SendCustomWhatsAppDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Phone))
            return BadRequest(new SingleObjectResponseModel { IsDone = false, ReturnMessage = "رقم الهاتف مطلوب." });

        var normalized = _whatsAppService.NormalizePhone(dto.Phone);
        var url = _whatsAppService.BuildWhatsAppUrl(normalized, dto.Message);

        return Ok(new SingleObjectResponseModel<object>
        {
            IsDone = true,
            ReturnMessage = "تم إنشاء الرابط بنجاح.",
            SingleObject = new { Phone = normalized, Url = url, Message = dto.Message }
        });
    }
}
