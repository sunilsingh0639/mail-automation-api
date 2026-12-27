using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using mail_automation.Data;
using mail_automation.Entities.JobAutomation;
using mail_automation.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Controllers;

[ApiController]
[Authorize(Roles = "User")]
[Route("api/job-platforms/linkedin")]
public class LinkedInOAuthController(
    CareerMailerDbContext db,
    ICurrentUserService currentUser,
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<LinkedInOAuthController> logger) : ControllerBase
{
    private const string StateCookieName = "CareerMailer.LinkedIn.OAuth";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [HttpGet("start")]
    public IActionResult Start()
    {
        var clientId = config["LinkedInOAuth:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
            return BadRequest(new { message = "LinkedInOAuth:ClientId is not configured." });

        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var usePkce = config.GetValue<bool>("LinkedInOAuth:UsePkce", false);
        var verifier = usePkce ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) : "";
        var pkceParameters = "";
        if (usePkce)
        {
            var challenge = Convert.ToBase64String(
                SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            pkceParameters =
                $"&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256";
        }

        var correlation = JsonSerializer.Serialize(new OAuthCorrelation(
            state, verifier, currentUser.UserId));
        var protector = dataProtectionProvider.CreateProtector("CareerMailer.LinkedInOAuth.v1");
        Response.Cookies.Append(StateCookieName, protector.Protect(correlation), new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromMinutes(10),
            Path = "/"
        });

        var redirectUri = !string.IsNullOrWhiteSpace(config["LinkedInOAuth:CallbackUrl"])
            ? config["LinkedInOAuth:CallbackUrl"]!
            : $"{Request.Scheme}://{Request.Host}/api/job-platforms/linkedin/callback";
        var scopes = config["LinkedInOAuth:Scopes"] ?? "openid profile email";
        var authorizationUri =
            "https://www.linkedin.com/oauth/v2/authorization" +
            $"?response_type=code&client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&scope={Uri.EscapeDataString(scopes)}" + pkceParameters;
        return Redirect(authorizationUri);
    }

    [HttpGet("callback")]
    [AllowAnonymous]
    public async Task<IActionResult> Callback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        [FromQuery] string? error_description,
        CancellationToken ct)
    {
        if (!User.Identity?.IsAuthenticated == true)
            return Redirect(FrontendRedirect("linkedinauth", "error", "authentication_required"));
        if (!Request.Cookies.TryGetValue(StateCookieName, out var protectedCorrelation))
            return Redirect(FrontendRedirect("linkedinauth", "error", "missing_state"));

        OAuthCorrelation? correlation;
        try
        {
            var protector = dataProtectionProvider.CreateProtector("CareerMailer.LinkedInOAuth.v1");
            correlation = JsonSerializer.Deserialize<OAuthCorrelation>(
                protector.Unprotect(protectedCorrelation), JsonOptions);
        }
        catch
        {
            correlation = null;
        }
        finally
        {
            Response.Cookies.Delete(StateCookieName, new CookieOptions { Path = "/" });
        }

        if (correlation == null ||
            correlation.UserId != currentUser.UserId ||
            string.IsNullOrWhiteSpace(state) ||
            !FixedTimeEquals(state, correlation.State))
            return Redirect(FrontendRedirect("linkedinauth", "error", "invalid_state"));
        if (!string.IsNullOrWhiteSpace(error))
            return Redirect(FrontendRedirect("linkedinauth", "error",
                Uri.EscapeDataString(error_description ?? error)));
        if (string.IsNullOrWhiteSpace(code))
            return Redirect(FrontendRedirect("linkedinauth", "error", "missing_code"));

        var clientId = config["LinkedInOAuth:ClientId"];
        var clientSecret = config["LinkedInOAuth:ClientSecret"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return Redirect(FrontendRedirect("linkedinauth", "error", "configuration"));

        var redirectUri = !string.IsNullOrWhiteSpace(config["LinkedInOAuth:CallbackUrl"])
            ? config["LinkedInOAuth:CallbackUrl"]!
            : $"{Request.Scheme}://{Request.Host}/api/job-platforms/linkedin/callback";
        var client = httpClientFactory.CreateClient("LinkedInOAuth");
        var usePkce = config.GetValue<bool>("LinkedInOAuth:UsePkce", false);
        var tokenValues = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret
        };
        if (usePkce)
            tokenValues["code_verifier"] = correlation.CodeVerifier;
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post,
            "https://www.linkedin.com/oauth/v2/accessToken");
        tokenRequest.Content = new FormUrlEncodedContent(tokenValues);
        using var tokenResponse = await client.SendAsync(tokenRequest, ct);
        var tokenBody = await tokenResponse.Content.ReadAsStringAsync(ct);
        if (!tokenResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("LinkedIn token exchange failed with HTTP {StatusCode}.",
                (int)tokenResponse.StatusCode);
            return Redirect(FrontendRedirect("linkedinauth", "error", "token_exchange"));
        }

        using var tokenDocument = JsonDocument.Parse(tokenBody);
        var accessToken = GetString(tokenDocument.RootElement, "access_token");
        var refreshToken = GetString(tokenDocument.RootElement, "refresh_token");
        var expiresIn = GetInt(tokenDocument.RootElement, "expires_in");
        if (string.IsNullOrWhiteSpace(accessToken))
            return Redirect(FrontendRedirect("linkedinauth", "error", "missing_access_token"));

        using var profileRequest = new HttpRequestMessage(HttpMethod.Get,
            "https://api.linkedin.com/v2/userinfo");
        profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var profileResponse = await client.SendAsync(profileRequest, ct);
        var profileBody = await profileResponse.Content.ReadAsStringAsync(ct);
        if (!profileResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("LinkedIn profile request failed with HTTP {StatusCode}.",
                (int)profileResponse.StatusCode);
            return Redirect(FrontendRedirect("linkedinauth", "error", "profile"));
        }

        using var profileDocument = JsonDocument.Parse(profileBody);
        var subject = GetString(profileDocument.RootElement, "sub");
        var name = GetString(profileDocument.RootElement, "name");
        var email = GetString(profileDocument.RootElement, "email");
        var picture = GetString(profileDocument.RootElement, "picture");

        var connectionConfig = JsonSerializer.Serialize(new LinkedInStoredConfig(
            accessToken,
            refreshToken,
            expiresIn.HasValue ? DateTimeOffset.UtcNow.AddSeconds(expiresIn.Value) : null,
            subject,
            name,
            email,
            picture,
            true,
            false,
            false));
        var encrypted = dataProtectionProvider
            .CreateProtector("CareerMailer.JobPlatformTokens.v1")
            .Protect(connectionConfig);

        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(
            x => x.UserId == currentUser.UserId && x.ProviderKey == "LinkedIn", ct);
        if (connection == null)
        {
            connection = new JobSourceConnection
            {
                UserId = currentUser.UserId,
                ProviderKey = "LinkedIn"
            };
            db.JobSourceConnections.Add(connection);
        }
        connection.Status = "Connected";
        connection.AuthenticationMethod = "LinkedIn OAuth 2.0 / OIDC";
        connection.AccountLabel = name ?? subject ?? "LinkedIn account";
        connection.ErrorMessage = null;
        connection.EncryptedConfiguration = encrypted;
        connection.LastSyncDate = DateTime.UtcNow;
        connection.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        return Redirect(FrontendRedirect("linkedinauth", "success", null));
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(
            x => x.UserId == currentUser.UserId && x.ProviderKey == "LinkedIn", ct);
        if (connection?.EncryptedConfiguration == null)
            return NotFound(new { message = "LinkedIn connection not found." });

        LinkedInStoredConfig? stored;
        try
        {
            var plaintext = dataProtectionProvider
                .CreateProtector("CareerMailer.JobPlatformTokens.v1")
                .Unprotect(connection.EncryptedConfiguration);
            stored = JsonSerializer.Deserialize<LinkedInStoredConfig>(plaintext, JsonOptions);
        }
        catch
        {
            connection.Status = "Error";
            connection.ErrorMessage = "Stored LinkedIn credentials could not be decrypted.";
            await db.SaveChangesAsync(ct);
            return StatusCode(500, new { message = connection.ErrorMessage });
        }
        if (string.IsNullOrWhiteSpace(stored?.RefreshToken))
            return BadRequest(new { message = "LinkedIn did not issue a refresh token for this connection." });

        var clientId = config["LinkedInOAuth:ClientId"];
        var clientSecret = config["LinkedInOAuth:ClientSecret"];
        var client = httpClientFactory.CreateClient("LinkedInOAuth");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            "https://www.linkedin.com/oauth/v2/accessToken");
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = stored.RefreshToken,
            ["client_id"] = clientId ?? "",
            ["client_secret"] = clientSecret ?? ""
        });
        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            connection.Status = "Error";
            connection.ErrorMessage = "LinkedIn token refresh failed.";
            await db.SaveChangesAsync(ct);
            return StatusCode((int)response.StatusCode,
                new { message = "LinkedIn token refresh failed." });
        }

        using var document = JsonDocument.Parse(body);
        var accessToken = GetString(document.RootElement, "access_token");
        var refreshToken = GetString(document.RootElement, "refresh_token") ?? stored.RefreshToken;
        var expiresIn = GetInt(document.RootElement, "expires_in");
        if (string.IsNullOrWhiteSpace(accessToken))
            return BadRequest(new { message = "LinkedIn refresh response did not contain an access token." });

        var updated = stored with
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            AccessTokenExpiresAt = expiresIn.HasValue
                ? DateTimeOffset.UtcNow.AddSeconds(expiresIn.Value)
                : stored.AccessTokenExpiresAt
        };
        connection.EncryptedConfiguration = dataProtectionProvider
            .CreateProtector("CareerMailer.JobPlatformTokens.v1")
            .Protect(JsonSerializer.Serialize(updated));
        connection.ErrorMessage = null;
        connection.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(new { message = "LinkedIn token refreshed.", expiresAt = updated.AccessTokenExpiresAt });
    }

    [HttpPost("disconnect")]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        var connection = await db.JobSourceConnections.FirstOrDefaultAsync(
            x => x.UserId == currentUser.UserId && x.ProviderKey == "LinkedIn", ct);
        if (connection == null)
            return NotFound(new { message = "LinkedIn connection not found." });
        connection.Status = "Disconnected";
        connection.IsEnabled = false;
        connection.EncryptedConfiguration = null;
        connection.ErrorMessage = null;
        connection.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(new { message = "LinkedIn disconnected." });
    }

    private string FrontendRedirect(string action, string status, string? detail)
    {
        var origin = (config["Frontend:Origin"] ?? "http://localhost:5173").TrimEnd('/');
        var query = $"?provider=linkedin&action={action}&status={status}";
        if (!string.IsNullOrWhiteSpace(detail))
            query += $"&detail={Uri.EscapeDataString(detail)}";
        return origin + "/job-automation/connected-accounts" + query;
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? GetInt(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number)
            ? number
            : null;

    private sealed record OAuthCorrelation(string State, string CodeVerifier, int UserId);
    private sealed record LinkedInStoredConfig(
        string AccessToken,
        string? RefreshToken,
        DateTimeOffset? AccessTokenExpiresAt,
        string? Subject,
        string? Name,
        string? Email,
        string? Picture,
        bool ProfileAuthorized,
        bool JobDiscoveryEnabled,
        bool ApplicationSubmissionAuthorized);
}
