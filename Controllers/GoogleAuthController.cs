using System.Text.Json;
using System.Text;
using System.Security.Claims;
using mail_automation.Data;
using mail_automation.DTOs;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace mail_automation.Controllers;

[ApiController]
[Authorize]
[Route("api/google")]
public class GoogleAuthController(CareerMailerDbContext db, ICurrentUserService current, IConfiguration config, IDataProtectionProvider protection, IHttpClientFactory httpFactory) : ControllerBase
{
    [HttpGet("auth-url")]
    [AllowAnonymous]
    public IActionResult AuthUrl()
    {
        var redirectUri = config["GoogleOAuth:RedirectUri"];
        if (string.IsNullOrWhiteSpace(redirectUri) ||
            !Uri.TryCreate(redirectUri, UriKind.Absolute, out var callbackUri) ||
            !callbackUri.AbsolutePath.EndsWith("/callback", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ApiResponse<object>(false, "Google OAuth callback URL is not configured correctly", null));

        var connectUri = new UriBuilder(callbackUri)
        {
            Path = callbackUri.AbsolutePath[..^"/callback".Length] + "/connect",
            Query = "",
            Fragment = ""
        };
        return Ok(new ApiResponse<object>(true, "Google connection URL created", new { url = connectUri.Uri.ToString() }));
    }

    [HttpGet("connect")]
    [AllowAnonymous]
    public IActionResult Connect()
    {
        var clientId = config["GoogleOAuth:ClientId"];
        var redirectUri = config["GoogleOAuth:RedirectUri"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(redirectUri))
            return BadRequest(new ApiResponse<object>(false, "Google OAuth is not configured", null));
        var verifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var nonce = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var state = protection.CreateProtector("CareerMailer.GoogleOAuth.State").Protect(JsonSerializer.Serialize(new OAuthState(verifier, nonce)));
        Response.Cookies.Append("CareerMailer.OAuthState", nonce, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/api/google/callback",
            MaxAge = TimeSpan.FromMinutes(5)
        });
        var scopes = GetRequestedScopes();
        var query = $"client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}&response_type=code&scope={Uri.EscapeDataString(string.Join(" ", scopes))}&access_type=offline&prompt=consent&include_granted_scopes=true&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256&state={Uri.EscapeDataString(state)}";
        return Redirect($"https://accounts.google.com/o/oauth2/v2/auth?{query}");
    }

    [HttpGet("callback")]
    [AllowAnonymous]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
    {
        if (!string.IsNullOrWhiteSpace(error)) return OAuthPopupResponse(false, $"Google authorization failed: {error}");
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            return BadRequest(new ApiResponse<object>(false, "This callback is only for Google OAuth redirects. Start the connection from CareerMailer.", null));
        var protector = protection.CreateProtector("CareerMailer.GoogleOAuth.State");
        OAuthState stateValue;
        try { stateValue = JsonSerializer.Deserialize<OAuthState>(protector.Unprotect(state))!; }
        catch { return OAuthPopupResponse(false, "Invalid OAuth state"); }
        if (stateValue == null ||
            string.IsNullOrWhiteSpace(stateValue.CodeVerifier) ||
            string.IsNullOrWhiteSpace(stateValue.Nonce) ||
            !Request.Cookies.TryGetValue("CareerMailer.OAuthState", out var stateCookie) ||
            !string.Equals(stateValue.Nonce, stateCookie, StringComparison.Ordinal))
            return OAuthPopupResponse(false, "Invalid OAuth state");
        Response.Cookies.Delete("CareerMailer.OAuthState", new CookieOptions
        {
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/api/google/callback"
        });

        var client = httpFactory.CreateClient();
        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = config["GoogleOAuth:ClientId"] ?? "",
            ["client_secret"] = config["GoogleOAuth:ClientSecret"] ?? "",
            ["redirect_uri"] = config["GoogleOAuth:RedirectUri"] ?? "",
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = stateValue.CodeVerifier
        };
        var tokenResponse = await client.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form));
        if (!tokenResponse.IsSuccessStatusCode) return OAuthPopupResponse(false, "Google token exchange failed. Verify the OAuth client ID and client secret.");
        var tokenJson = await tokenResponse.Content.ReadAsStringAsync();
        using var tokenDoc = JsonDocument.Parse(tokenJson);
        var accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString() ?? "";
        var refreshToken = tokenDoc.RootElement.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null;
        var expiresIn = tokenDoc.RootElement.TryGetProperty("expires_in", out var expiry) ? expiry.GetInt32() : 3600;
        var grantedScopes = tokenDoc.RootElement.TryGetProperty("scope", out var scopeElement)
            ? scopeElement.GetString()
            : null;

        var userInfoRequest = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
        userInfoRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        var userInfoResponse = await client.SendAsync(userInfoRequest);
        if (!userInfoResponse.IsSuccessStatusCode) return OAuthPopupResponse(false, "Unable to validate the Gmail account.");
        var userInfoJson = await userInfoResponse.Content.ReadAsStringAsync();
        using var userDoc = JsonDocument.Parse(userInfoJson);
        var email = userDoc.RootElement.GetProperty("email").GetString() ?? "";
        var googleSubject = userDoc.RootElement.TryGetProperty("sub", out var subElement) ? subElement.GetString() : null;
        var emailVerified = userDoc.RootElement.TryGetProperty("email_verified", out var verified) && verified.GetBoolean();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(googleSubject) || !emailVerified)
            return OAuthPopupResponse(false, "Google did not verify the account email.");
        var displayName = userDoc.RootElement.TryGetProperty("name", out var nameElement)
            ? nameElement.GetString() ?? email
            : email;

        var user = await db.Users.FirstOrDefaultAsync(x => x.GoogleSubject == googleSubject);
        if (user == null)
        {
            var matchingEmail = await db.Users.FirstOrDefaultAsync(x => x.Email == email);
            if (matchingEmail?.GoogleSubject != null && matchingEmail.GoogleSubject != googleSubject)
                return OAuthPopupResponse(false, "This email is already linked to a different Google account.");
            user = matchingEmail;
        }
        if (user == null)
        {
            user = new User { Email = email, GoogleSubject = googleSubject, DisplayName = displayName };
            db.Users.Add(user);
        }
        else
        {
            user.GoogleSubject = googleSubject;
            user.Email = email;
            user.DisplayName = displayName;
            user.UpdatedDate = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        var dataProtector = protection.CreateProtector("CareerMailer.GoogleOAuth.Tokens");
        var account = await db.GoogleAccounts.FirstOrDefaultAsync(x => x.UserId == user.Id);
        if (account == null)
        {
            account = new GoogleAccount { UserId = user.Id };
            db.GoogleAccounts.Add(account);
        }
        account.Email = email;
        account.AccessTokenEncrypted = dataProtector.Protect(accessToken);
        if (!string.IsNullOrWhiteSpace(refreshToken)) account.RefreshTokenEncrypted = dataProtector.Protect(refreshToken);
        account.AccessTokenExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn - 60);
        account.Scope = grantedScopes ?? "";
        account.IsConnected = true;
        account.UpdatedDate = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName)
        };
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) });
        return OAuthPopupResponse(true);
    }

    [HttpGet("account")]
    public async Task<IActionResult> Account()
    {
        var account = await db.GoogleAccounts.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        var connected = account?.IsConnected == true;
        return Ok(new ApiResponse<object>(true, "Account loaded", new
        {
            email = connected ? account!.Email : null,
            connected
        }));
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status() => await Account();

    [HttpPost("disconnect")]
    public async Task<IActionResult> Disconnect()
    {
        var account = await db.GoogleAccounts.FirstOrDefaultAsync(x => x.UserId == current.UserId);
        if (account != null)
        {
            account.IsConnected = false;
            account.AccessTokenEncrypted = null;
            account.RefreshTokenEncrypted = null;
            account.AccessTokenExpiresAt = null;
            await db.SaveChangesAsync();
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok(new ApiResponse<object>(true, "Gmail account disconnected", null));
    }

    private static string Base64UrlEncode(byte[] input) =>
        Convert.ToBase64String(input).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private string[] GetRequestedScopes()
    {
        var configuredScopes = config.GetSection("GoogleOAuth:Scopes").Get<string[]>() ?? [];
        return configuredScopes
            .Where(scope => scope != "https://www.googleapis.com/auth/gmail.send")
            .Concat(["openid", "email", "profile", "https://mail.google.com/"])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private sealed record OAuthState(string CodeVerifier, string Nonce);

    private IActionResult OAuthPopupResponse(bool success, string? message = null)
    {
        var frontendOrigin = config["Frontend:Origin"] ?? "http://localhost:5173";
        var targetOrigin = JsonSerializer.Serialize(frontendOrigin).Replace("<", "\\u003C");
        var payload = JsonSerializer.Serialize(new
        {
            type = "careermailer-google-oauth",
            success,
            message
        }).Replace("<", "\\u003C");
        var html = "<!doctype html><html><head><meta charset=\"utf-8\"><title>CareerMailer Google sign-in</title></head><body>" +
            "<p>" + (success ? "Gmail connected. This window will close." : "Google sign-in failed. This window will close.") + "</p>" +
            "<script>const targetOrigin=" + targetOrigin + ";const payload=" + payload + ";" +
            "if(window.opener){window.opener.postMessage(payload,targetOrigin);window.close();}" +
            "else{window.location.replace(targetOrigin+'/settings?googleConnected='+payload.success);}" +
            "</script></body></html>";
        return Content(html, "text/html", Encoding.UTF8);
    }
}
