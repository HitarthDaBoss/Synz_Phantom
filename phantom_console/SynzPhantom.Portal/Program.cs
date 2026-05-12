using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence;
using SynzPhantom.Core.Persistence.Repositories;
using SynzPhantom.Portal.Components;

var builder = WebApplication.CreateBuilder(args);

var config = new PhantomConfig();
builder.Services.AddSingleton(config);

// Database + Repos
builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

builder.Services.AddDbContext<PhantomDbContext>((sp, options) =>
{
    options.UseSqlite(config.ConnectionString); // Must point to the same DB as API
});

builder.Services.AddScoped<IIdentityRepository, IdentityRepository>();
builder.Services.AddScoped<IThreatEventRepository, ThreatEventRepository>();
builder.Services.AddScoped<ISensorRepository, SensorRepository>();
builder.Services.AddScoped<IAlertRepository, AlertRepository>();

builder.Services.AddHttpContextAccessor();

// Authentication
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });

builder.Services.AddCascadingAuthenticationState();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAntiforgery();

app.UseAuthentication();
app.UseAuthorization();

// Middleware to sync Cookie Auth into ITenantContext for repository queries
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        var tenantCtx = context.RequestServices.GetRequiredService<TenantContext>();
        if (Guid.TryParse(context.User.FindFirst("tenant_id")?.Value, out var tId) &&
            Guid.TryParse(context.User.FindFirst("user_id")?.Value, out var uId))
        {
            tenantCtx.TenantId = tId;
            tenantCtx.UserId = uId;
            tenantCtx.IsAuthenticated = true;
            
            if (Enum.TryParse<UserRole>(context.User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value, out var role))
                tenantCtx.UserRole = role;
        }
    }
    await next();
});

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
