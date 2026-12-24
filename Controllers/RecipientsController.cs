using System.Text.RegularExpressions;
using mail_automation.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/recipients")]
public class RecipientsController : ControllerBase
{
    [HttpPost("extract")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Extract(IFormFile file)
    {
        if (file == null || file.Length == 0) return BadRequest(new ApiResponse<object>(false, "An image file is required", null));
        if (!file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ApiResponse<object>(false, "Only image files are supported", null));
        return Ok(new ApiResponse<object>(false, "OCR extraction is handled locally by the frontend. Review every extracted address before sending.", Array.Empty<string>()));
    }
}
