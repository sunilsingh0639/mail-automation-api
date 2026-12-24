using mail_automation.Data;
using mail_automation.Entities;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Services;

public static class CurrentUserExtensions
{
    public static async Task<User?> GetAuthenticatedUserAsync(this ICurrentUserService current, CareerMailerDbContext db)
    {
        var user = await db.Users.FindAsync(current.UserId);
        if (user == null || !string.Equals(user.Email, current.Email, StringComparison.OrdinalIgnoreCase))
            return null;
        return user;
    }
}
