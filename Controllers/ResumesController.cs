using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/resumes")]
public class ResumesController(CareerMailerDbContext db, ICurrentUserService current, IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
    };

    [HttpGet]
    public async Task<IActionResult> GetAll() => Ok(new ApiResponse<object>(true, "Resumes loaded",
        await db.Resumes.Where(x => x.UserId == current.UserId && x.IsActive).OrderByDescending(x => x.UpdatedDate).ToListAsync()));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        return item == null ? NotFound(new ApiResponse<object>(false, "Resume not found", null)) : Ok(new ApiResponse<object>(true, "Resume loaded", item));
    }

    [HttpPost("upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile file)
    {
        var validation = await ValidateFileAsync(file);
        if (validation != null) return validation;
        if (await current.GetAuthenticatedUserAsync(db) == null)
            return Unauthorized(new ApiResponse<object>(false, "Authenticated user record not found", null));
        foreach (var old in await db.Resumes.Where(x => x.UserId == current.UserId && x.IsDefault).ToListAsync()) old.IsDefault = false;

        var storedName = await StoreFileAsync(file);
        var item = new Resume
        {
            UserId = current.UserId,
            ResumeName = Path.GetFileNameWithoutExtension(file.FileName),
            OriginalFileName = file.FileName,
            StoredFileName = storedName,
            FilePath = GetFilePath(storedName),
            FileSize = file.Length,
            ContentType = file.ContentType,
            IsDefault = true,
            IsActive = true
        };
        db.Resumes.Add(item);
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Resume uploaded", item));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] ResumeMetadataRequest request)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Resume not found", null));
        if (request.IsDefault)
        {
            foreach (var resume in await db.Resumes.Where(x => x.UserId == current.UserId).ToListAsync()) resume.IsDefault = false;
        }
        item.ResumeName = request.ResumeName;
        item.IsDefault = request.IsDefault;
        item.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Resume updated", item));
    }

    [HttpPut("{id:int}/replace")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Replace(int id, IFormFile file)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Resume not found", null));
        var validation = await ValidateFileAsync(file);
        if (validation != null) return validation;
        var oldPath = item.FilePath;
        var storedName = await StoreFileAsync(file);
        item.OriginalFileName = file.FileName;
        item.ResumeName = Path.GetFileNameWithoutExtension(file.FileName);
        item.StoredFileName = storedName;
        item.FilePath = GetFilePath(storedName);
        item.FileSize = file.Length;
        item.ContentType = file.ContentType;
        item.Version++;
        item.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (System.IO.File.Exists(oldPath)) System.IO.File.Delete(oldPath);
        return Ok(new ApiResponse<object>(true, "Resume replaced", item));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Resume not found", null));
        item.IsActive = false;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Resume deleted", null));
    }

    [HttpGet("{id:int}/download")]
    public async Task<IActionResult> Download(int id)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Resume not found", null));
        if (!System.IO.File.Exists(item.FilePath)) return NotFound(new ApiResponse<object>(false, "Resume file not found", null));
        return PhysicalFile(item.FilePath, item.ContentType, item.OriginalFileName);
    }

    [HttpGet("{id:int}/preview")]
    public async Task<IActionResult> Preview(int id)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Resume not found", null));
        if (!System.IO.File.Exists(item.FilePath)) return NotFound(new ApiResponse<object>(false, "Resume file not found", null));
        // No fileDownloadName — browser receives Content-Disposition: inline
        return PhysicalFile(item.FilePath, item.ContentType);
    }

    [HttpPut("{id:int}/set-default")]
    public async Task<IActionResult> SetDefault(int id)
    {
        var item = await db.Resumes.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (item == null) return NotFound(new ApiResponse<object>(false, "Resume not found", null));
        foreach (var resume in await db.Resumes.Where(x => x.UserId == current.UserId).ToListAsync()) resume.IsDefault = false;
        item.IsDefault = true;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Default resume updated", item));
    }

    private async Task<IActionResult?> ValidateFileAsync(IFormFile file)
    {
        if (file == null || file.Length == 0) return BadRequest(new ApiResponse<object>(false, "A resume file is required", null));
        if (file.Length > 10 * 1024 * 1024) return BadRequest(new ApiResponse<object>(false, "Resume must be 10 MB or smaller", null));
        if (!AllowedTypes.Contains(file.ContentType)) return BadRequest(new ApiResponse<object>(false, "Only PDF and DOCX files are supported", null));
        var extension = Path.GetExtension(file.FileName);
        if ((file.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) &&
             !extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) ||
            (file.ContentType.Equals("application/vnd.openxmlformats-officedocument.wordprocessingml.document", StringComparison.OrdinalIgnoreCase) &&
             !extension.Equals(".docx", StringComparison.OrdinalIgnoreCase)))
            return BadRequest(new ApiResponse<object>(false, "Resume extension does not match its MIME type", null));
        using var stream = file.OpenReadStream();
        var header = new byte[Math.Min(8, stream.Length)];
        await stream.ReadExactlyAsync(header);
        var isPdf = header.Length >= 5 && header[0] == '%' && header[1] == 'P' && header[2] == 'D' && header[3] == 'F' && header[4] == '-';
        var isDocx = header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04;
        if (!isPdf && !isDocx) return BadRequest(new ApiResponse<object>(false, "The uploaded file content is not a valid PDF or DOCX", null));
        return null;
    }

    private async Task<string> StoreFileAsync(IFormFile file)
    {
        var root = config["ResumeStorage:RootPath"] ?? "App_Data/resumes";
        var fullRoot = Path.IsPathRooted(root) ? root : Path.Combine(env.ContentRootPath, root);
        Directory.CreateDirectory(fullRoot);
        var storedName = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
        await using var stream = System.IO.File.Create(Path.Combine(fullRoot, storedName));
        await file.CopyToAsync(stream);
        return storedName;
    }

    private string GetFilePath(string storedName)
    {
        var root = config["ResumeStorage:RootPath"] ?? "App_Data/resumes";
        var fullRoot = Path.IsPathRooted(root) ? root : Path.Combine(env.ContentRootPath, root);
        return Path.Combine(fullRoot, storedName);
    }
}
