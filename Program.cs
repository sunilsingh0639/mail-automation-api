using mail_automation.Data;
using mail_automation.Entities;
using mail_automation.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IActivityLogService, ActivityLogService>();
builder.Services.AddDataProtection();
builder.Services.Configure<SmtpSettings>(builder.Configuration.GetSection("Smtp"));
builder.Services.Configure<ApplicationAuthSettings>(builder.Configuration.GetSection("ApplicationAuth"));
builder.Services.Configure<SuperAdminSettings>(builder.Configuration.GetSection("SuperAdmin"));
builder.Services.AddScoped<IEmailMessageSender, SmtpEmailSender>();
builder.Services.AddSingleton<MimeMessageFactory>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "__Host-CareerMailer";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.None;
        options.Cookie.Path = "/";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=(localdb)\\MSSQLLocalDB;Database=CareerMailerDB;Trusted_Connection=True;TrustServerCertificate=True";
builder.Services.AddDbContext<CareerMailerDbContext>(options =>
    options.UseSqlServer(connectionString));

var frontendOrigins = new[]
{
    "http://localhost:5173",
    "https://localhost:5173",
    builder.Configuration["Frontend:Origin"]
}.OfType<string>().Where(origin => !string.IsNullOrWhiteSpace(origin)).Distinct().ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(frontendOrigins)
              .AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("api", policy =>
    {
        policy.PermitLimit = 120;
        policy.Window = TimeSpan.FromMinutes(1);
        policy.QueueLimit = 0;
    });
    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("smtp", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

var app = builder.Build();

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { success = false, message = "An unexpected server error occurred", errors = Array.Empty<string>() });
    });
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    var method = context.Request.Method;
    if (context.User.Identity?.IsAuthenticated == true &&
        method is not ("GET" or "HEAD" or "OPTIONS") &&
        (!context.Request.Headers.TryGetValue("Origin", out var origin) ||
         !frontendOrigins.Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase)))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { success = false, message = "Request origin is not allowed", errors = Array.Empty<string>() });
        return;
    }
    await next();
});
app.UseAuthorization();

app.MapControllers().RequireAuthorization().RequireRateLimiting("api");

// Apply migrations and seed SuperAdmin
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CareerMailerDbContext>();
    var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    if (db.Database.IsRelational())
    {
        db.Database.Migrate();
    }

    // Seed SuperAdmin (idempotent - never overwrites existing password)
    var superAdminEmail = config["SuperAdmin:Email"]?.Trim().ToLowerInvariant();
    var superAdminPassword = config["SuperAdmin:Password"];
    var superAdminFullName = config["SuperAdmin:FullName"] ?? "Super Admin";

    if (!string.IsNullOrWhiteSpace(superAdminEmail) && !string.IsNullOrWhiteSpace(superAdminPassword))
    {
        var existing = await db.Users.FirstOrDefaultAsync(x => x.Email.ToLower() == superAdminEmail);
        if (existing == null)
        {
            db.Users.Add(new User
            {
                FullName = superAdminFullName,
                Email = superAdminEmail,
                PasswordHash = PasswordHelper.Hash(superAdminPassword),
                Role = "SuperAdmin",
                IsActive = true,
                MustChangePassword = false,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            logger.LogInformation("SuperAdmin account seeded for {Email}.", superAdminEmail);
        }
        else if (existing.Role != "SuperAdmin")
        {
            existing.Role = "SuperAdmin";
            existing.IsActive = true;
            await db.SaveChangesAsync();
            logger.LogInformation("Existing user {Email} promoted to SuperAdmin.", superAdminEmail);
        }
    }
    else
    {
        logger.LogWarning("SuperAdmin credentials not configured. Set SuperAdmin:Email and SuperAdmin:Password in user secrets.");
    }

    // Migrate existing users that have no PasswordHash (legacy single-user system)
    var legacyEmail = config["ApplicationAuth:Email"]?.Trim().ToLowerInvariant();
    var legacyPassword = config["ApplicationAuth:Password"];
    if (!string.IsNullOrWhiteSpace(legacyEmail) && !string.IsNullOrWhiteSpace(legacyPassword))
    {
        var legacyUsers = await db.Users.Where(x =>
            x.Email.ToLower() == legacyEmail &&
            (x.PasswordHash == null || x.PasswordHash == "") &&
            x.Role == "User").ToListAsync();
        foreach (var u in legacyUsers)
        {
            u.PasswordHash = PasswordHelper.Hash(legacyPassword);
            u.IsActive = true;
            if (string.IsNullOrWhiteSpace(u.FullName) || u.FullName == u.Email)
                u.FullName = u.Email.Split('@')[0];
            logger.LogInformation("Migrated legacy user {Email} with password hash.", u.Email);
        }
        if (legacyUsers.Count > 0) await db.SaveChangesAsync();
    }
}

app.Run();
