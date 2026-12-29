using mail_automation.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Services;

public class SmartJobAutomationAccessFilter(
    CareerMailerDbContext db,
    ICurrentUserService current,
    IConfiguration configuration) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var allowAnonymous = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() != null;
        if (allowAnonymous)
            return;

        if (!configuration.GetValue("JobAutomation:Enabled", true))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status503ServiceUnavailable);
            return;
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == current.UserId && !x.IsDeleted);
        if (user == null || !user.IsActive || !user.SmartJobAutomationEnabled)
        {
            context.Result = new ForbidResult();
        }
    }
}
