using System.Security.Claims;

namespace mail_automation.Services;

public interface ICurrentUserService
{
    int UserId { get; }
    string Email { get; }
    string Role { get; }
}

public class CurrentUserService(IHttpContextAccessor accessor) : ICurrentUserService
{
    public int UserId
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(value, out var id))
                throw new InvalidOperationException("Authenticated user is missing a valid identifier claim.");
            return id;
        }
    }

    public string Email
    {
        get
        {
            var value = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException("Authenticated user is missing an email claim.");
            return value;
        }
    }

    public string Role =>
        accessor.HttpContext?.User.FindFirstValue(ClaimTypes.Role) ?? "User";
}
