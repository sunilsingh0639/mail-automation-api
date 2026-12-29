using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.DTOs.JobAutomation;
using mail_automation.Entities.JobAutomation;
using mail_automation.Services;
using mail_automation.Services.JobAutomation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers.JobAutomation;

[ApiController]
[Authorize(Roles = "User")]
[ServiceFilter(typeof(SmartJobAutomationAccessFilter))]
[Route("api/job-automation")]
public class JobAutomationController(
    CareerMailerDbContext db,
    ICurrentUserService current,
    IJobMatchingService matchingService,
    IEmailMessageSender emailSender,
    MimeMessageFactory mimeFactory,
    IDataProtectionProvider dataProtectionProvider,
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IProviderJobDiscoveryService providerDiscovery,
    ILogger<JobAutomationController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };
    private const string JSearchProtectorPurpose = "CareerMailer.JobProviders.JSearch.v1";

    private bool FeatureEnabled => config.GetValue<bool>("JobAutomation:Enabled", true);

    private IActionResult FeatureDisabled() =>
        StatusCode(503, new ApiResponse<object>(false, "Smart Job Automation is currently disabled.", null));

    // ── Feature Status (AllowAnonymous — frontend reads this before login) ────
    [HttpGet("feature-status")]
    [AllowAnonymous]
    public IActionResult FeatureStatus() => Ok(new { enabled = FeatureEnabled });

    // ── Dashboard ─────────────────────────────────────────────────────────────
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var settings = await db.AutomationSettings.FirstOrDefaultAsync(x => x.UserId == uid);
        var today = DateTime.UtcNow.Date;

        var dto = new AutomationDashboardDto(
            IsEnabled: settings?.IsEnabled ?? false,
            SetupCompleted: settings?.SetupCompleted ?? false,
            TotalHiringPosts: await db.HiringPosts.CountAsync(x => x.UserId == uid && x.IsActive),
            TotalDiscoveredJobs: await db.DiscoveredJobs.CountAsync(x => x.UserId == uid && x.MatchScore >= 20),
            PendingApprovals: await db.DiscoveredJobs.CountAsync(x => x.UserId == uid && x.MatchScore >= 20 && x.Status == "Pending"),
            TotalApplications: await db.JobApplications.CountAsync(x => x.UserId == uid),
            SentApplications: await db.JobApplications.CountAsync(x => x.UserId == uid && x.Status == "Sent"),
            FailedApplications: await db.JobApplications.CountAsync(x => x.UserId == uid && x.Status == "Failed"),
            TodayApplications: await db.JobApplications.CountAsync(x => x.UserId == uid && x.CreatedDate >= today),
            RecentHiringPosts: await db.HiringPosts
                .Where(x => x.UserId == uid && x.IsActive)
                .OrderByDescending(x => x.CreatedDate).Take(5)
                .Select(x => MapHiringPost(x)).ToListAsync(),
            RecentDiscoveredJobs: await db.DiscoveredJobs
                .Where(x => x.UserId == uid && x.MatchScore >= 20)
                .OrderByDescending(x => x.CreatedDate).Take(5)
                .Select(x => MapDiscoveredJob(x)).ToListAsync(),
            RecentApplications: await db.JobApplications
                .Where(x => x.UserId == uid)
                .OrderByDescending(x => x.CreatedDate).Take(5)
                .Select(x => MapApplication(x)).ToListAsync()
        );
        return Ok(new ApiResponse<AutomationDashboardDto>(true, "Dashboard loaded", dto));
    }

    // ── Providers ─────────────────────────────────────────────────────────────
    [HttpGet("providers")]
    public async Task<IActionResult> GetProviders()
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var connections = await db.JobSourceConnections
            .Where(x => x.UserId == uid)
            .ToDictionaryAsync(x => x.ProviderKey, StringComparer.OrdinalIgnoreCase);

        var catalog = new[]
        {
            new ProviderCapabilityDto("JSearch", "JSearch", "Requires API credentials", "RapidAPI key", true, true, false, true, connections.TryGetValue("JSearch", out var js) && js.Status == "Connected", js?.AccountLabel, js?.ErrorMessage, js?.LastSyncDate),
            new ProviderCapabilityDto("LinkedIn", "LinkedIn", "Official OIDC profile authorization", "LinkedIn OAuth 2.0 / OIDC", false, false, false, false,
                connections.TryGetValue("LinkedIn", out var li) && li.Status == "Connected", li?.AccountLabel, li?.ErrorMessage, li?.LastSyncDate,
                ProfileAuthorized: li != null && li.Status == "Connected" && li.EncryptedConfiguration != null,
                JobDiscoveryEnabled: false,
                ApplicationSubmissionAuthorized: false,
                AccountConnected: li != null && li.Status == "Connected"),
            new ProviderCapabilityDto("Naukri", "Naukri", "No supported public account/application integration confirmed", "Unavailable", false, false, false, false, false, null, "No authorized official integration is configured.", null),
            new ProviderCapabilityDto("Indeed", "Indeed", "Official account/application APIs not configured", "Unavailable", false, false, false, false, false, null, "Official authorized integration is not configured.", null),
            new ProviderCapabilityDto("Foundit", "Foundit", "Official account/application APIs not configured", "Unavailable", false, false, false, false, false, null, "Official authorized integration is not configured.", null),
            new ProviderCapabilityDto("Greenhouse", "Greenhouse", "Public job-board discovery", "Public board identifier", true, true, false, true, connections.TryGetValue("Greenhouse", out var gh) && gh.Status == "Connected", gh?.AccountLabel, gh?.ErrorMessage, gh?.LastSyncDate),
            new ProviderCapabilityDto("Lever", "Lever", "Public job-board discovery", "Public board identifier", true, true, false, true, connections.TryGetValue("Lever", out var lv) && lv.Status == "Connected", lv?.AccountLabel, lv?.ErrorMessage, lv?.LastSyncDate)
        };
        return Ok(new ApiResponse<ProviderCapabilityDto[]>(true, "Provider catalog loaded", catalog));
    }

    [HttpGet("providers/JSearch/configuration")]
    public async Task<IActionResult> GetJSearchConfiguration()
    {
        var uid = current.UserId;
        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(x =>
            x.UserId == uid && x.ProviderKey == "JSearch");
        if (connection?.EncryptedConfiguration == null)
            return Ok(new ApiResponse<object>(true, "JSearch configuration not found.",
                new { configured = false, host = "jsearch.p.rapidapi.com", apiKeyMasked = "", connected = false }));

        try
        {
            var json = dataProtectionProvider.CreateProtector(JSearchProtectorPurpose).Unprotect(connection.EncryptedConfiguration);
            var stored = JsonSerializer.Deserialize<JSearchStoredConfiguration>(json, _json);
            var key = stored?.ApiKey ?? "";
            return Ok(new ApiResponse<object>(true, "JSearch configuration loaded",
                new
                {
                    configured = true,
                    host = stored?.Host ?? "jsearch.p.rapidapi.com",
                    apiKeyMasked = key.Length <= 4 ? "****" : $"{new string('*', Math.Max(4, key.Length - 4))}{key[^4..]}",
                    connected = connection.Status == "Connected",
                    lastVerifiedAt = connection.LastSyncDate
                }));
        }
        catch (CryptographicException)
        {
            return Ok(new ApiResponse<object>(false, "JSearch configuration could not be decrypted.",
                new { configured = false, host = "jsearch.p.rapidapi.com", apiKeyMasked = "", connected = false }));
        }
    }

    [HttpPost("providers/JSearch/test")]
    public async Task<IActionResult> TestJSearchConfiguration([FromBody] JSearchProviderConfigurationRequest request)
    {
        var result = await VerifyJSearchAsync(request.RapidApiKey, request.RapidApiHost, HttpContext.RequestAborted);
        return result.Success
            ? Ok(new ApiResponse<object>(true, "JSearch connection verified.", result))
            : StatusCode(result.HttpStatusCode ?? 400, new ApiResponse<object>(false, result.ErrorMessage ?? "JSearch verification failed.", result));
    }

    [HttpPost("providers/JSearch/configuration")]
    public async Task<IActionResult> SaveJSearchConfiguration([FromBody] JSearchProviderConfigurationRequest request)
    {
        var uid = current.UserId;
        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(x =>
            x.UserId == uid && x.ProviderKey == "JSearch");
        var apiKey = request.RapidApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey) && connection?.EncryptedConfiguration != null)
        {
            try
            {
                var json = dataProtectionProvider.CreateProtector(JSearchProtectorPurpose)
                    .Unprotect(connection.EncryptedConfiguration);
                apiKey = JsonSerializer.Deserialize<JSearchStoredConfiguration>(json, _json)?.ApiKey;
            }
            catch (CryptographicException) { apiKey = null; }
        }
        if (string.IsNullOrWhiteSpace(apiKey))
            return BadRequest(new ApiResponse<object>(false, "RapidAPI key is required.", null));

        var verification = await VerifyJSearchAsync(apiKey, request.RapidApiHost, HttpContext.RequestAborted);
        if (!verification.Success)
            return StatusCode(verification.HttpStatusCode ?? 400,
                new ApiResponse<object>(false, verification.ErrorMessage ?? "JSearch verification failed.", verification));

        var host = NormalizeJSearchHost(request.RapidApiHost);
        var encrypted = dataProtectionProvider.CreateProtector(JSearchProtectorPurpose)
            .Protect(JsonSerializer.Serialize(new JSearchStoredConfiguration(apiKey, host)));
        if (connection == null)
        {
            connection = new JobSourceConnection { UserId = uid, ProviderKey = "JSearch" };
            db.JobSourceConnections.Add(connection);
        }
        connection.EncryptedConfiguration = encrypted;
        connection.Status = "Connected";
        connection.AuthenticationMethod = "RapidAPI key";
        connection.AccountLabel = host;
        connection.ErrorMessage = null;
        connection.LastSyncDate = DateTime.UtcNow;
        connection.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync(HttpContext.RequestAborted);
        return Ok(new ApiResponse<object>(true, "JSearch configuration saved.", verification));
    }

    private async Task<(bool Success, string? ErrorMessage, int? HttpStatusCode)> VerifyJSearchAsync(
        string? apiKey, string? host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return (false, "RapidAPI key is required.", 400);
        host = NormalizeJSearchHost(host);
        if (!host.Equals("jsearch.p.rapidapi.com", StringComparison.OrdinalIgnoreCase))
            return (false, "RapidAPI host must be jsearch.p.rapidapi.com.", 400);

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://{host}/search-v2?query={Uri.EscapeDataString("software engineer")}&num_pages=1&country=us&date_posted=all");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Add("X-RapidAPI-Key", apiKey.Trim());
        request.Headers.Add("X-RapidAPI-Host", host);
        try
        {
            var client = httpClientFactory.CreateClient("JSearch");
            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return (true, null, null);
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => (false, "JSearch rejected the API key.", 401),
                HttpStatusCode.Forbidden => (false, "JSearch access is forbidden; verify the RapidAPI subscription.", 403),
                HttpStatusCode.TooManyRequests => (false, "JSearch rate or quota limit was reached.", 429),
                _ => (false, $"JSearch verification failed (HTTP {(int)response.StatusCode}).", (int)response.StatusCode)
            };
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, "JSearch verification timed out.", 504);
        }
        catch (HttpRequestException)
        {
            return (false, "JSearch could not be reached.", 502);
        }
    }

    private static string NormalizeJSearchHost(string? host) =>
        string.IsNullOrWhiteSpace(host) ? "jsearch.p.rapidapi.com" : host.Trim().TrimEnd('/');

    private sealed record JSearchStoredConfiguration(string ApiKey, string Host);

    [HttpPost("providers/{providerKey}/connect")]
    public async Task<IActionResult> ConnectProvider(string providerKey, [FromBody] ProviderConnectionRequest? req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var key = providerKey.Trim();
        var isJSearch = key.Equals("JSearch", StringComparison.OrdinalIgnoreCase);
        if (!isJSearch && !key.Equals("Indeed", StringComparison.OrdinalIgnoreCase) &&
            !key.Equals("Greenhouse", StringComparison.OrdinalIgnoreCase) &&
            !key.Equals("Lever", StringComparison.OrdinalIgnoreCase) &&
            !key.Equals("LinkedIn", StringComparison.OrdinalIgnoreCase) &&
            !key.Equals("Naukri", StringComparison.OrdinalIgnoreCase) &&
            !key.Equals("Foundit", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ApiResponse<object>(false, "Unsupported provider.", null));

        if (key.Equals("LinkedIn", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new ApiResponse<object>(false,
                "Use the LinkedIn OAuth button to authorize the account.", null));
        }
        if (key.Equals("Naukri", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Indeed", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Foundit", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(501, new ApiResponse<object>(false,
                $"{key} does not have a configured authorized integration. Account linking or application submission was not enabled.",
                null));
        }

        if (isJSearch)
        {
            var jsearchConnection = await db.JobSourceConnections.FirstOrDefaultAsync(x =>
                x.UserId == uid && x.ProviderKey == "JSearch");
            if (jsearchConnection == null || jsearchConnection.Status != "Connected" || jsearchConnection.EncryptedConfiguration == null)
                return BadRequest(new ApiResponse<object>(false,
                    "Configure and save JSearch credentials before connecting.", null));
            return Ok(new ApiResponse<object>(true, "JSearch is connected.", null));
        }

        var isPublicBoard = key.Equals("Greenhouse", StringComparison.OrdinalIgnoreCase) ||
                            key.Equals("Lever", StringComparison.OrdinalIgnoreCase);
        if (isPublicBoard && string.IsNullOrWhiteSpace(req?.AccountLabel))
            return BadRequest(new ApiResponse<object>(false,
                $"Enter one or more {key} company board identifiers, separated by commas.", null));

        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(x =>
            x.UserId == uid && x.ProviderKey == key);
        if (connection == null)
        {
            connection = new JobSourceConnection { UserId = uid, ProviderKey = key };
            db.JobSourceConnections.Add(connection);
        }
        connection.AccountLabel = req?.AccountLabel?.Trim();
        if (isPublicBoard)
        {
            await db.SaveChangesAsync();
            var validation = await providerDiscovery.ValidateAndDiscoverAsync(uid, key,
                HttpContext.RequestAborted);
            if (!validation.Success)
                return StatusCode(validation.HttpStatusCode ?? 502,
                    new ApiResponse<ProviderDiscoveryResult>(false,
                        validation.ErrorMessage ?? $"{key} board validation failed.", validation));
            return Ok(new ApiResponse<ProviderDiscoveryResult>(true,
                $"{key} public boards connected and synchronized.", validation));
        }
        connection.Status = "Connected";
        connection.AuthenticationMethod = "Manual account linking";
        connection.ErrorMessage = null;
        connection.UpdatedDate = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Provider connection saved.", null));
    }

    [HttpPost("providers/{providerKey}/disconnect")]
    public async Task<IActionResult> DisconnectProvider(string providerKey)
    {
        var uid = current.UserId;
        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(x =>
            x.UserId == uid && x.ProviderKey == providerKey);
        if (connection == null)
            return NotFound(new ApiResponse<object>(false, "Provider connection not found.", null));
        connection.Status = "Disconnected";
        connection.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Provider disconnected.", null));
    }

    [HttpPost("discover")]
    public async Task<IActionResult> DiscoverJobs()
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var prefs = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == uid);
        if (prefs == null)
            return BadRequest(new ApiResponse<object>(false, "Configure job preferences before discovery.", null));

        var result = await providerDiscovery.DiscoverConnectedAsync(uid, HttpContext.RequestAborted);
        var success = result.Success || result.JobsAdded > 0;
        var message = result.JobsAdded == 0 && result.DuplicatesSkipped > 0
            ? $"Discovery complete. {result.DuplicatesSkipped} duplicates skipped for the current user."
            : result.Success
                ? $"Job discovery complete. {result.JobsAdded} jobs added."
                : "Job discovery completed with provider errors.";
        return Ok(new ApiResponse<ProviderDiscoveryResult>(success,
            message,
            result));
    }

    // ── Preferences ───────────────────────────────────────────────────────────
    [HttpGet("preferences")]
    public async Task<IActionResult> GetPreferences()
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var pref = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (pref == null) return Ok(new ApiResponse<JobPreferenceDto>(true, "No preferences set", null));
        return Ok(new ApiResponse<JobPreferenceDto>(true, "Preferences loaded", ToPreferenceDto(pref)));
    }

    [HttpPut("preferences")]
    public async Task<IActionResult> SavePreferences([FromBody] SaveJobPreferenceRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var pref = await db.JobPreferences.FirstOrDefaultAsync(x => x.UserId == uid);
        if (pref == null) { pref = new JobPreference { UserId = uid }; db.JobPreferences.Add(pref); }

        pref.JobTitles = JsonSerializer.Serialize(NormalizePreferenceValues(req.JobTitles));
        pref.Locations = JsonSerializer.Serialize(NormalizePreferenceValues(req.Locations));
        pref.Keywords = JsonSerializer.Serialize(NormalizePreferenceValues(req.Keywords));
        pref.ExcludeKeywords = JsonSerializer.Serialize(NormalizePreferenceValues(req.ExcludeKeywords));
        pref.JobTypes = JsonSerializer.Serialize(NormalizePreferenceValues(req.JobTypes));
        if (string.IsNullOrWhiteSpace(req.CountryCode))
            return BadRequest(new ApiResponse<object>(false, "Country is required.", null));
        var countryCode = req.CountryCode.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(countryCode, "^[a-z]{2}$", RegexOptions.CultureInvariant))
            return BadRequest(new ApiResponse<object>(false, "Country must be a two-letter ISO country code.", null));
        pref.CountryCode = countryCode;
        pref.MinExperienceYears = req.MinExperienceYears;
        pref.MaxExperienceYears = req.MaxExperienceYears;
        pref.AutoApplyEnabled = req.AutoApplyEnabled;
        pref.DailyApplicationLimit = Math.Clamp(req.DailyApplicationLimit, 1, 50);
        pref.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await matchingService.RescoreUserJobsAsync(uid, HttpContext.RequestAborted);
        return Ok(new ApiResponse<JobPreferenceDto>(true, "Preferences saved", ToPreferenceDto(pref)));
    }

    // ── Automation Settings ───────────────────────────────────────────────────
    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var s = await db.AutomationSettings.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (s == null) return Ok(new ApiResponse<AutomationSettingsDto>(true, "Not configured", null));
        return Ok(new ApiResponse<AutomationSettingsDto>(true, "Settings loaded", ToSettingsDto(s)));
    }

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings([FromBody] SaveAutomationSettingsRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var s = await db.AutomationSettings.FirstOrDefaultAsync(x => x.UserId == uid);
        if (s == null) { s = new AutomationSettings { UserId = uid }; db.AutomationSettings.Add(s); }

        s.IsEnabled = req.IsEnabled;
        s.ScheduleCron = req.ScheduleCron;
        s.MaxDailyApplications = Math.Clamp(req.MaxDailyApplications, 1, 50);
        s.RequireApprovalBeforeSend = req.RequireApprovalBeforeSend;
        s.NotificationEmail = req.NotificationEmail;
        s.SetupCompleted = true;
        s.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<AutomationSettingsDto>(true, "Settings saved", ToSettingsDto(s)));
    }

    // ── URL Fetch ─────────────────────────────────────────────────────────────
    [HttpPost("hiring-posts/fetch-url")]
    public async Task<IActionResult> FetchFromUrl([FromBody] FetchUrlRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        if (string.IsNullOrWhiteSpace(req.Url) ||
            !Uri.TryCreate(req.Url, UriKind.Absolute, out var uri) ||
            !IsAllowedHttpUri(uri))
            return BadRequest(new ApiResponse<object>(false, "A valid HTTP/HTTPS URL is required.", null));

        if (IsRestrictedJobPlatform(uri.Host))
            return BadRequest(new ApiResponse<object>(false,
                "Automated retrieval is not supported for LinkedIn or Naukri. Paste the job details or use screenshot OCR in Hiring Posts.", null));

        try
        {
            var html = await FetchPublicHtmlAsync(uri, HttpContext.RequestAborted);
            var plainText = HtmlToText(html);
            var job = ExtractJobPosting(html);

            return Ok(new ApiResponse<object>(true, "URL fetched", new
            {
                sourceUrl = req.Url,
                title = job.Title,
                companyName = job.CompanyName,
                location = job.Location,
                jobType = job.JobType,
                description = job.Description ?? (plainText.Length > 4000 ? plainText[..4000] : plainText),
                extractedEmails = ExtractApplicationEmails(html, plainText),
                textSnippet = plainText.Length > 1000 ? plainText[..1000] : plainText,
                source = "URL"
            }));
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Unable to fetch an authorized job page from {Host}.", uri.Host);
            return BadRequest(new ApiResponse<object>(false,
                "Could not retrieve this page. It may be unavailable, unsupported, or blocking automated requests.", null));
        }
        catch (TaskCanceledException)
        {
            return BadRequest(new ApiResponse<object>(false, "URL fetch timed out after 15 seconds.", null));
        }
        catch (InvalidDataException ex)
        {
            return BadRequest(new ApiResponse<object>(false, ex.Message, null));
        }
    }

    // ── Hiring Posts ──────────────────────────────────────────────────────────
    [HttpGet("hiring-posts")]
    public async Task<IActionResult> GetHiringPosts([FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? status = null)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var q = db.HiringPosts.Where(x => x.UserId == uid && x.IsActive);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var total = await q.CountAsync();
        var items = await q.OrderByDescending(x => x.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => MapHiringPost(x)).ToListAsync();
        return Ok(new ApiResponse<PagedResult<HiringPostDto>>(true, "Hiring posts loaded",
            new PagedResult<HiringPostDto>(items, total, page, pageSize)));
    }

    [HttpPost("hiring-posts")]
    public async Task<IActionResult> CreateHiringPost([FromBody] CreateHiringPostRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        if (string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.CompanyName))
            return BadRequest(new ApiResponse<object>(false, "Title and company name are required.", null));

        var sourceUrl = NormalizeSourceUrl(req.SourceUrl);
        if (!string.IsNullOrWhiteSpace(req.SourceUrl) && sourceUrl is null)
            return BadRequest(new ApiResponse<object>(false, "Source URL must be a valid HTTP/HTTPS URL.", null));
        if (sourceUrl is not null && await db.HiringPosts.AnyAsync(x =>
                x.UserId == current.UserId && x.IsActive && x.SourceUrl == sourceUrl))
            return Conflict(new ApiResponse<object>(false, "This job URL has already been imported.", null));

        var post = new HiringPost
        {
            UserId = current.UserId,
            Title = req.Title.Trim(),
            CompanyName = req.CompanyName.Trim(),
            Location = req.Location?.Trim(),
            JobType = req.JobType?.Trim(),
            Description = req.Description?.Trim(),
            ContactEmail = req.ContactEmail?.Trim().ToLowerInvariant(),
            SourceUrl = sourceUrl,
            Source = req.Source
        };
        db.HiringPosts.Add(post);
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<HiringPostDto>(true, "Hiring post created", MapHiringPost(post)));
    }

    [HttpPatch("hiring-posts/{id}/status")]
    public async Task<IActionResult> UpdateHiringPostStatus(int id, [FromBody] UpdateHiringPostStatusRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var post = await db.HiringPosts.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (post == null) return NotFound(new ApiResponse<object>(false, "Hiring post not found.", null));
        post.Status = req.Status;
        post.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<HiringPostDto>(true, "Status updated", MapHiringPost(post)));
    }

    [HttpDelete("hiring-posts/{id}")]
    public async Task<IActionResult> DeleteHiringPost(int id)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var post = await db.HiringPosts.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (post == null) return NotFound(new ApiResponse<object>(false, "Hiring post not found.", null));
        post.IsActive = false;
        post.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<object>(true, "Hiring post removed.", null));
    }

    // ── Discovered Jobs ───────────────────────────────────────────────────────
    [HttpGet("discovered-jobs")]
    public async Task<IActionResult> GetDiscoveredJobs([FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? status = null)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var q = db.DiscoveredJobs.Where(x => x.UserId == uid && x.MatchScore >= 20);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var total = await q.CountAsync();
        var items = await q.OrderByDescending(x => x.MatchScore).ThenByDescending(x => x.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => MapDiscoveredJob(x)).ToListAsync();
        return Ok(new ApiResponse<PagedResult<DiscoveredJobDto>>(true, "Discovered jobs loaded",
            new PagedResult<DiscoveredJobDto>(items, total, page, pageSize)));
    }

    [HttpPatch("discovered-jobs/{id}/status")]
    public async Task<IActionResult> UpdateDiscoveredJobStatus(int id, [FromBody] UpdateDiscoveredJobStatusRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var job = await db.DiscoveredJobs.FirstOrDefaultAsync(x => x.Id == id && x.UserId == current.UserId);
        if (job == null) return NotFound(new ApiResponse<object>(false, "Discovered job not found.", null));
        job.Status = req.Status;
        job.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<DiscoveredJobDto>(true, "Status updated", MapDiscoveredJob(job)));
    }

    // ── Run Matching ──────────────────────────────────────────────────────────
    [HttpPost("run-matching")]
    public async Task<IActionResult> RunMatching([FromBody] RunMatchingRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();

        // Manual run also respects the 5-per-day limit
        var uid = current.UserId;
        var ist = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        var todayIst = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ist).Date;
        var todayUtcStart = TimeZoneInfo.ConvertTimeToUtc(todayIst, ist);
        var todayUtcEnd = todayUtcStart.AddDays(1);
        var todayRuns = await db.AutomationLogs.CountAsync(x =>
            x.UserId == uid && x.Event == "MatchRun" &&
            x.CreatedDate >= todayUtcStart && x.CreatedDate < todayUtcEnd);

        if (todayRuns >= 5)
            return BadRequest(new ApiResponse<object>(false, "Daily matching limit of 5 executions reached.", null));

        var (matched, newDiscoveries) = await matchingService.RunMatchingAsync(uid, req.HiringPostId, HttpContext.RequestAborted);
        return Ok(new ApiResponse<RunMatchingResult>(true, "Matching complete",
            new RunMatchingResult(matched, newDiscoveries)));
    }

    [HttpPost("run-now")]
    public async Task<IActionResult> RunNow()
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var settings = await db.AutomationSettings.FirstOrDefaultAsync(x => x.UserId == uid);
        if (settings is null)
            return BadRequest(new ApiResponse<object>(false, "Automation settings are not configured.", null));

        var (matched, newDiscoveries) = await matchingService.RunMatchingAsync(
            uid, null, HttpContext.RequestAborted);
        db.AutomationLogs.Add(new AutomationLog
        {
            UserId = uid,
            Event = "RunNow",
            Level = "Info",
            Message = $"Manual automation run completed. {matched} matched, {newDiscoveries} new discoveries."
        });
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<RunMatchingResult>(true, "Automation run started.",
            new RunMatchingResult(matched, newDiscoveries)));
    }

    // ── Applications ──────────────────────────────────────────────────────────
    [HttpGet("applications")]
    public async Task<IActionResult> GetApplications([FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? status = null)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var q = db.JobApplications.Where(x => x.UserId == uid);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var total = await q.CountAsync();
        var items = await q.OrderByDescending(x => x.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => MapApplication(x)).ToListAsync();
        return Ok(new ApiResponse<PagedResult<JobApplicationDto>>(true, "Applications loaded",
            new PagedResult<JobApplicationDto>(items, total, page, pageSize)));
    }

    [HttpGet("applications/{discoveredJobId}/preview")]
    public async Task<IActionResult> PreviewApplication(int discoveredJobId)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var job = await db.DiscoveredJobs.FirstOrDefaultAsync(x =>
            x.Id == discoveredJobId && x.UserId == uid);
        if (job == null)
            return NotFound(new ApiResponse<object>(false, "Discovered job not found.", null));

        var template = await db.MailTemplates.FirstOrDefaultAsync(x =>
            x.UserId == uid && x.IsDefault && x.IsActive);
        var resume = await db.Resumes.Where(x => x.UserId == uid && x.IsActive)
            .OrderByDescending(x => x.UploadedAt)
            .FirstOrDefaultAsync();

        var subject = $"Application for {job.Title} - {job.CompanyName}";
        var body = template?.EmailBodyPlainText ??
            $"Dear Hiring Team,\n\nI am interested in the {job.Title} position at {job.CompanyName}. Please find my resume attached.\n\nRegards";

        return Ok(new ApiResponse<object>(true, "Application preview prepared.", new
        {
            recipientEmail = job.ContactEmail,
            sourceUrl = job.SourceUrl,
            companyName = job.CompanyName,
            jobTitle = job.Title,
            subject,
            body,
            resumeId = resume?.Id,
            templateId = template?.Id
        }));
    }

    [HttpPost("applications/{discoveredJobId}/approve")]
    public async Task<IActionResult> ApproveApplication(int discoveredJobId)
    {
        var uid = current.UserId;
        var job = await db.DiscoveredJobs.FirstOrDefaultAsync(x =>
            x.Id == discoveredJobId && x.UserId == uid);
        if (job == null)
            return NotFound(new ApiResponse<object>(false, "Discovered job not found.", null));
        job.Status = "Approved";
        job.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<DiscoveredJobDto>(true, "Application approved.", MapDiscoveredJob(job)));
    }

    [HttpPost("applications/{discoveredJobId}/reject")]
    public async Task<IActionResult> RejectApplication(int discoveredJobId)
    {
        var uid = current.UserId;
        var job = await db.DiscoveredJobs.FirstOrDefaultAsync(x =>
            x.Id == discoveredJobId && x.UserId == uid);
        if (job == null)
            return NotFound(new ApiResponse<object>(false, "Discovered job not found.", null));
        job.Status = "Rejected";
        job.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<DiscoveredJobDto>(true, "Application rejected.", MapDiscoveredJob(job)));
    }

    [HttpPost("applications/{applicationId}/cancel")]
    public async Task<IActionResult> CancelApplication(int applicationId)
    {
        var uid = current.UserId;
        var application = await db.JobApplications.FirstOrDefaultAsync(x =>
            x.Id == applicationId && x.UserId == uid);
        if (application == null)
            return NotFound(new ApiResponse<object>(false, "Application not found.", null));
        if (application.Status == "Sent")
            return BadRequest(new ApiResponse<object>(false, "A sent application cannot be cancelled.", null));
        application.Status = "Cancelled";
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<JobApplicationDto>(true, "Application cancelled.", MapApplication(application)));
    }

    [HttpPost("applications/send")]
    public async Task<IActionResult> SendApplication([FromBody] SendJobApplicationRequest req)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;

        // Ownership check — UserId from authenticated claim, never from request body
        var job = await db.DiscoveredJobs.FirstOrDefaultAsync(x => x.Id == req.DiscoveredJobId && x.UserId == uid);
        if (job == null) return NotFound(new ApiResponse<object>(false, "Discovered job not found.", null));
        var settings = await db.AutomationSettings.FirstOrDefaultAsync(x => x.UserId == uid);
        if (settings?.RequireApprovalBeforeSend != false && job.Status != "Approved")
            return BadRequest(new ApiResponse<object>(false, "Approve this job before sending an application.", null));
        if (string.IsNullOrWhiteSpace(job.ContactEmail) || !MailAddress.TryCreate(job.ContactEmail, out _))
            return BadRequest(new ApiResponse<object>(false, "This job has no valid contact email.", null));

        // A non-cancelled application already exists for this job.
        var alreadySent = await db.JobApplications.AnyAsync(x =>
            x.UserId == uid && x.DiscoveredJobId == job.Id && x.Status != "Cancelled");
        if (alreadySent)
            return Conflict(new ApiResponse<object>(false, "An application already exists for this job.", null));

        // Daily limit (IST)
        var ist = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        var todayIst = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ist).Date;
        var todayUtcStart = TimeZoneInfo.ConvertTimeToUtc(todayIst, ist);
        var todayCount = await db.JobApplications.CountAsync(x =>
            x.UserId == uid && x.CreatedDate >= todayUtcStart && x.Status == "Sent");
        var limit = settings?.MaxDailyApplications ?? 10;
        if (todayCount >= limit)
            return BadRequest(new ApiResponse<object>(false, $"Daily application limit of {limit} reached.", null));

        // Resolve user's own SMTP — never uses SuperAdmin or global SMTP
        var smtpConfig = await db.UserSmtpConfigurations.FirstOrDefaultAsync(x => x.UserId == uid);
        if (smtpConfig == null || !smtpConfig.IsConfigured || !smtpConfig.IsEnabled || smtpConfig.RequiresReauthentication)
            return StatusCode(503, new ApiResponse<object>(false, "SMTP_NOT_CONFIGURED", null));

        string appPassword;
        try
        {
            appPassword = dataProtectionProvider
                .CreateProtector("CareerMailer.UserSmtp.AppPassword.v1")
                .Unprotect(smtpConfig.AppPasswordEncrypted);
        }
        catch
        {
            return StatusCode(503, new ApiResponse<object>(false, "SMTP_REAUTHENTICATION_REQUIRED", null));
        }

        // Resolve user's own template and resume
        var template = req.TemplateId.HasValue
            ? await db.MailTemplates.FirstOrDefaultAsync(x => x.Id == req.TemplateId && x.UserId == uid)
            : await db.MailTemplates.FirstOrDefaultAsync(x => x.UserId == uid && x.IsDefault && x.IsActive);
        var resume = req.ResumeId.HasValue
            ? await db.Resumes.FirstOrDefaultAsync(x => x.Id == req.ResumeId && x.UserId == uid && x.IsActive)
            : await db.Resumes.Where(x => x.UserId == uid && x.IsActive)
                .OrderByDescending(x => x.UploadedAt).FirstOrDefaultAsync();

        if (template == null) return BadRequest(new ApiResponse<object>(false, "No mail template found.", null));
        if (resume == null) return BadRequest(new ApiResponse<object>(false, "No resume found.", null));

        var user = await current.GetAuthenticatedUserAsync(db);
        if (user == null) return Unauthorized();

        var subject = req.CustomSubject ?? template.EmailSubject;
        var smtpSettings = new Services.SmtpSettings
        {
            Host = smtpConfig.Host,
            Port = smtpConfig.Port,
            SenderEmail = smtpConfig.SenderEmail,
            AppPassword = appPassword,
            Timeout = 60000
        };

        var application = new JobApplication
        {
            UserId = uid,
            DiscoveredJobId = job.Id,
            RecipientEmail = job.ContactEmail,
            CompanyName = job.CompanyName,
            JobTitle = job.Title,
            Subject = subject,
            TemplateId = template.Id,
            ResumeId = resume.Id,
            Status = "Pending",
            TriggerType = "Manual"
        };
        db.JobApplications.Add(application);

        try
        {
            await db.SaveChangesAsync(HttpContext.RequestAborted);
        }
        catch (DbUpdateException)
        {
            // Unique constraint violation — concurrent duplicate send
            return Conflict(new ApiResponse<object>(false, "An application already exists for this job.", null));
        }

        try
        {
            var mime = await mimeFactory.CreateAsync(
                smtpConfig.SenderEmail, user.DisplayName,
                job.ContactEmail, subject,
                template.EmailBodyPlainText, template.EmailBodyHtml,
                resume, HttpContext.RequestAborted);

            application.MessageId = await emailSender.SendAsync(mime, smtpSettings, HttpContext.RequestAborted);
            application.Status = "Sent";
            application.SentDate = DateTime.UtcNow;
            job.Status = "Applied";
            job.UpdatedDate = DateTime.UtcNow;

            db.AutomationLogs.Add(new AutomationLog
            {
                UserId = uid, Event = "ApplicationSent", Level = "Info",
                Message = $"Application sent to {job.ContactEmail} for {job.Title} at {job.CompanyName}.",
                JobTitle = job.Title, CompanyName = job.CompanyName
            });
        }
        catch (Exception ex)
        {
            application.Status = "Failed";
            application.ErrorMessage = ex.Message;
            db.AutomationLogs.Add(new AutomationLog
            {
                UserId = uid, Event = "Error", Level = "Error",
                Message = $"Application failed for {job.Title} at {job.CompanyName}.",
                Details = ex.Message, JobTitle = job.Title, CompanyName = job.CompanyName
            });
            logger.LogError(ex, "Job application send failed for user {UserId}.", uid);
        }

        await db.SaveChangesAsync(CancellationToken.None);
        return Ok(new ApiResponse<JobApplicationDto>(true,
            application.Status == "Sent" ? "Application sent successfully." : "Application failed.",
            MapApplication(application)));
    }

    // ── Logs ──────────────────────────────────────────────────────────────────
    [HttpGet("logs")]
    public async Task<IActionResult> GetLogs([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        if (!FeatureEnabled) return FeatureDisabled();
        var uid = current.UserId;
        var total = await db.AutomationLogs.CountAsync(x => x.UserId == uid);
        var items = await db.AutomationLogs.Where(x => x.UserId == uid)
            .OrderByDescending(x => x.CreatedDate)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AutomationLogDto(x.Id, x.Event, x.Level, x.Message, x.Details, x.JobTitle, x.CompanyName, x.HangfireJobId, x.CreatedDate))
            .ToListAsync();
        return Ok(new ApiResponse<PagedResult<AutomationLogDto>>(true, "Logs loaded",
            new PagedResult<AutomationLogDto>(items, total, page, pageSize)));
    }

    // ── Mappers ───────────────────────────────────────────────────────────────
    private static HiringPostDto MapHiringPost(HiringPost x) =>
        new(x.Id, x.Title, x.CompanyName, x.Location, x.JobType, x.Description, x.ContactEmail, x.SourceUrl, x.Source, x.Status, x.CreatedDate);

    private static DiscoveredJobDto MapDiscoveredJob(DiscoveredJob x)
    {
        List<string> reasons = [];
        try { reasons = JsonSerializer.Deserialize<List<string>>(x.MatchReasons) ?? []; } catch { }
        return new(x.Id, x.HiringPostId, x.Title, x.CompanyName, x.Location, x.JobType, x.Description,
            x.ContactEmail, x.SourceUrl, x.SourceProvider, x.ExternalJobId, x.CompanyLogo, x.City,
            x.Country, x.Publisher, x.IsRemote, x.PublishedDate, x.MatchScore, reasons, x.Status, x.CreatedDate);
    }

    private static JobApplicationDto MapApplication(JobApplication x) =>
        new(x.Id, x.DiscoveredJobId, x.RecipientEmail, x.CompanyName, x.JobTitle, x.Subject, x.Status, x.MessageId, x.ErrorMessage, x.TriggerType, x.CreatedDate, x.SentDate);

    private static JobPreferenceDto ToPreferenceDto(JobPreference p) => new(
        p.Id,
        Deserialize(p.JobTitles), Deserialize(p.Locations), Deserialize(p.Keywords),
        Deserialize(p.ExcludeKeywords), Deserialize(p.JobTypes),
        p.MinExperienceYears, p.MaxExperienceYears, p.CountryCode, p.AutoApplyEnabled, p.DailyApplicationLimit);

    private static AutomationSettingsDto ToSettingsDto(AutomationSettings s) =>
        new(s.IsEnabled, s.SetupCompleted, s.ScheduleCron, s.MaxDailyApplications, s.RequireApprovalBeforeSend, s.NotificationEmail);

    private static List<string> Deserialize(string json)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(json) ?? [])
                .SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch { return []; }
    }

    private static List<string> NormalizePreferenceValues(IEnumerable<string> values) =>
        values
            .SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // Compute SHA256 fingerprint for dedup: CompanyName + Title + Location (normalized)
    public static string ComputeFingerprint(string company, string title, string? location)
    {
        var raw = $"{company.Trim().ToLowerInvariant()}|{title.Trim().ToLowerInvariant()}|{(location ?? "").Trim().ToLowerInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private static bool IsAllowedHttpUri(Uri uri)
    {
        if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host))
            return false;

        return uri.IsDefaultPort ||
               (uri.Scheme == Uri.UriSchemeHttp && uri.Port == 80) ||
               (uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443);
    }

    private static bool IsRestrictedJobPlatform(string host) =>
        host.Equals("linkedin.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".linkedin.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("naukri.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".naukri.com", StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeSourceUrl(string? sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(sourceUrl)) return null;
        if (!Uri.TryCreate(sourceUrl.Trim(), UriKind.Absolute, out var uri) || !IsAllowedHttpUri(uri))
            return null;
        var builder = new UriBuilder(uri) { Fragment = "" };
        return builder.Uri.AbsoluteUri.TrimEnd('/');
    }

    private static async Task<string> FetchPublicHtmlAsync(Uri startUri, CancellationToken cancellationToken)
    {
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectCallback = async (context, ct) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                var address = addresses.FirstOrDefault(IsPublicAddress)
                    ?? throw new HttpRequestException("The destination host does not resolve to a public address.");
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; CareerMailer/1.0)");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        var currentUri = startUri;
        for (var redirectCount = 0; redirectCount <= 3; redirectCount++)
        {
            await ValidatePublicDestinationAsync(currentUri, timeout.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (redirectCount == 3 || response.Headers.Location is null)
                    throw new InvalidDataException("This URL redirects too many times or has an invalid redirect.");
                var nextUri = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(currentUri, response.Headers.Location);
                if (!IsAllowedHttpUri(nextUri) ||
                    (currentUri.Scheme == Uri.UriSchemeHttps && nextUri.Scheme != Uri.UriSchemeHttps) ||
                    IsRestrictedJobPlatform(nextUri.Host))
                    throw new InvalidDataException("This URL redirects to an unsupported or unsafe destination.");
                currentUri = nextUri;
                continue;
            }

            response.EnsureSuccessStatusCode();
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not ("text/html" or "application/xhtml+xml"))
                throw new InvalidDataException("The URL does not return an HTML job page.");
            if (response.Content.Headers.ContentLength is > 2 * 1024 * 1024)
                throw new InvalidDataException("The job page is larger than the 2 MB import limit.");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                if (buffer.Length + read > 2 * 1024 * 1024)
                    throw new InvalidDataException("The job page is larger than the 2 MB import limit.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), timeout.Token);
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        throw new InvalidDataException("The URL could not be retrieved safely.");
    }

    private static async Task ValidatePublicDestinationAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!IsAllowedHttpUri(uri) || IsRestrictedJobPlatform(uri.Host))
            throw new InvalidDataException("This URL is not supported.");
        if (IPAddress.TryParse(uri.Host, out var literalAddress))
        {
            if (!IsPublicAddress(literalAddress))
                throw new InvalidDataException("Private and local network addresses cannot be fetched.");
            return;
        }

        var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken);
        if (!addresses.Any(IsPublicAddress))
            throw new InvalidDataException("Private and local network addresses cannot be fetched.");
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) ||
            address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.IPv6None))
            return false;

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(bytes[0] == 0 || bytes[0] == 10 || bytes[0] == 127 ||
                (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) ||
                (bytes[0] == 169 && bytes[1] == 254) ||
                (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                (bytes[0] == 192 && (bytes[1] == 0 || bytes[1] == 168)) ||
                (bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19 || bytes[1] == 51)) ||
                (bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113) ||
                bytes[0] >= 224);
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 ||
            (bytes[0] & 0xE0) != 0x20)
            return false;
        return !(bytes[0] == 0x20 && bytes[1] == 0x01 &&
                 (bytes[2] == 0x0D && bytes[3] == 0xB8 || bytes[2] == 0 && bytes[3] == 0));
    }

    private static (string? Title, string? CompanyName, string? Location, string? JobType, string? Description)
        ExtractJobPosting(string html)
    {
        using var document = FindJobPostingJsonLd(html);
        var posting = document?.RootElement;
        var title = ReadJsonString(posting, "title") ?? ReadMetaContent(html, "og:title") ??
                    MatchGroup(html, @"<title\b[^>]*>(.*?)</title\s*>");
        var company = ReadJsonString(posting, "hiringOrganization") ?? ReadMetaContent(html, "og:site_name");
        var location = ReadJsonString(posting, "jobLocation");
        var jobType = ReadJsonString(posting, "employmentType");
        var description = ReadJsonString(posting, "description");
        return (
            CleanHtmlToText(title),
            CleanHtmlToText(company),
            CleanHtmlToText(location),
            CleanHtmlToText(jobType),
            CleanHtmlToText(description));
    }

    private static JsonDocument? FindJobPostingJsonLd(string html)
    {
        foreach (Match script in Regex.Matches(html,
                     @"<script\b[^>]*type\s*=\s*['""]application/ld\+json['""][^>]*>(.*?)</script\s*>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            try
            {
                var document = JsonDocument.Parse(WebUtility.HtmlDecode(script.Groups[1].Value));
                if (FindJobPosting(document.RootElement) is { } posting)
                {
                    var result = JsonDocument.Parse(posting.GetRawText());
                    document.Dispose();
                    return result;
                }
                document.Dispose();
            }
            catch (JsonException) { }
        }
        return null;
    }

    private static JsonElement? FindJobPosting(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                if (FindJobPosting(child) is { } result) return result;
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("@type", out var type))
            {
                var isJobPosting = type.ValueKind == JsonValueKind.String
                    ? IsJobPostingType(type.GetString())
                    : type.ValueKind == JsonValueKind.Array && type.EnumerateArray()
                        .Any(x => x.ValueKind == JsonValueKind.String && IsJobPostingType(x.GetString()));
                if (isJobPosting) return element;
            }
            foreach (var property in element.EnumerateObject())
                if (FindJobPosting(property.Value) is { } result) return result;
        }
        return null;
    }

    private static bool IsJobPostingType(string? type) =>
        type?.TrimEnd('/').EndsWith("JobPosting", StringComparison.OrdinalIgnoreCase) == true;

    private static string? ReadJsonString(JsonElement? element, string propertyName)
    {
        if (!element.HasValue || element.Value.ValueKind != JsonValueKind.Object ||
            !element.Value.TryGetProperty(propertyName, out var property))
            return null;
        if (property.ValueKind == JsonValueKind.String) return property.GetString();
        if (property.ValueKind == JsonValueKind.Array)
            return string.Join(", ", property.EnumerateArray().Select(x => ReadJsonValue(x, propertyName)));
        return ReadJsonValue(property, propertyName);
    }

    private static string? ReadJsonValue(JsonElement value, string propertyName)
    {
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind != JsonValueKind.Object) return null;
        if (propertyName == "hiringOrganization")
            return value.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
        if (propertyName == "jobLocation")
        {
            var address = value.TryGetProperty("address", out var nested) ? nested : value;
            if (address.ValueKind != JsonValueKind.Object) return null;
            var parts = new[] { "addressLocality", "addressRegion", "addressCountry" }
                .Select(key => address.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String
                    ? item.GetString()
                    : null)
                .Where(x => !string.IsNullOrWhiteSpace(x));
            return string.Join(", ", parts);
        }
        return null;
    }

    private static string? ReadMetaContent(string html, string key)
    {
        var match = Regex.Match(html,
            $@"<meta\b(?=[^>]*(?:property|name)\s*=\s*['""]{Regex.Escape(key)}['""])[^>]*content\s*=\s*['""](.*?)['""]",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? MatchGroup(string html, string pattern)
    {
        var match = Regex.Match(html, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string HtmlToText(string html) =>
        CleanHtmlToText(Regex.Replace(html, @"<(script|style)\b[^>]*>.*?</\1\s*>", " ",
            RegexOptions.IgnoreCase | RegexOptions.Singleline)) ?? "";

    private static string? CleanHtmlToText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var text = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " "));
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static List<string> ExtractApplicationEmails(string html, string plainText)
    {
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(html,
                     @"<a\b[^>]*href\s*=\s*['""]mailto:([^'""?#]+)[^>]*>(.*?)</a\s*>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var context = CleanHtmlToText(match.Groups[2].Value) ?? "";
            if (Regex.IsMatch(context, @"apply|application|resume|cv|career",
                    RegexOptions.IgnoreCase))
                AddEmails(match.Groups[1].Value, emails);
        }

        foreach (Match match in Regex.Matches(plainText,
                     @"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}"))
        {
            var start = Math.Max(0, match.Index - 100);
            var length = Math.Min(plainText.Length - start, match.Length + 100);
            var context = plainText.Substring(start, length);
            if (Regex.IsMatch(context, @"apply|application|submit|resume|cv|career|send.{0,30}(?:resume|cv|application)",
                    RegexOptions.IgnoreCase))
                emails.Add(match.Value.ToLowerInvariant());
        }

        return emails.Take(5).ToList();
    }

    private static void AddEmails(string text, HashSet<string> emails)
    {
        foreach (Match match in Regex.Matches(WebUtility.HtmlDecode(text),
                     @"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}"))
            emails.Add(match.Value.ToLowerInvariant());
    }
}
