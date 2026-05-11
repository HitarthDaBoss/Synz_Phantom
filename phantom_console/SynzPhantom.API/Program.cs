using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using SynzPhantom.API.Middleware;
using SynzPhantom.Core.Alerts;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Inference;
using SynzPhantom.Core.Persistence;
using SynzPhantom.Core.Persistence.Repositories;

var builder = WebApplication.CreateBuilder(args);

// ═══════════════════════════════════════════
// CONFIGURATION
// ═══════════════════════════════════════════
var config = new PhantomConfig();
builder.Services.AddSingleton(config);

// ═══════════════════════════════════════════
// DATABASE — EF Core with SQLite
// ═══════════════════════════════════════════
builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

builder.Services.AddDbContext<PhantomDbContext>((sp, options) =>
{
    options.UseSqlite(config.ConnectionString);
});

// ═══════════════════════════════════════════
// REPOSITORIES
// ═══════════════════════════════════════════
builder.Services.AddScoped<IThreatEventRepository, ThreatEventRepository>();
builder.Services.AddScoped<ISensorRepository, SensorRepository>();
builder.Services.AddScoped<IAlertRepository, AlertRepository>();
builder.Services.AddScoped<IIdentityRepository, IdentityRepository>();

// ═══════════════════════════════════════════
// INFERENCE ENGINE (Singleton — shared across requests)
// ═══════════════════════════════════════════
var inferenceEngine = new PhantomInferenceEngine(config);
try
{
    if (File.Exists(config.OnnxModelPath))
        inferenceEngine.LoadModel();
}
catch (Exception ex)
{
    Console.WriteLine($"⚠️  ONNX model not loaded: {ex.Message}. Running in demo mode.");
}
builder.Services.AddSingleton(inferenceEngine);

// ═══════════════════════════════════════════
// ALERT ENGINE + CHANNELS
// ═══════════════════════════════════════════
builder.Services.AddSingleton<IAlertChannel, DiscordAlertChannel>();
builder.Services.AddSingleton<IAlertChannel, WebhookAlertChannel>();
builder.Services.AddSingleton<IAlertChannel, SyslogAlertChannel>();
builder.Services.AddSingleton<IAlertChannel, EmailAlertChannel>();
builder.Services.AddScoped<AlertEngine>();

// ═══════════════════════════════════════════
// SWAGGER / OPENAPI
// ═══════════════════════════════════════════
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Synz Phantom API",
        Version = "v1",
        Description = "B2B Quantum Threat Detection Platform — REST API",
        Contact = new OpenApiContact { Name = "Synz Labs" },
    });

    // API Key auth
    c.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Name = "X-API-Key",
        Type = SecuritySchemeType.ApiKey,
        Description = "Sensor or integration API key",
    });

    // JWT Bearer auth
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "JWT token from /auth/login",
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" } },
            Array.Empty<string>()
        },
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        },
    });
});

// CORS
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

var app = builder.Build();

// ═══════════════════════════════════════════
// DATABASE INITIALIZATION
// ═══════════════════════════════════════════
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PhantomDbContext>();
    await db.Database.EnsureCreatedAsync();

    // Seed a default tenant + admin user if none exist
    if (!await db.Tenants.AnyAsync())
    {
        var identityRepo = scope.ServiceProvider.GetRequiredService<IIdentityRepository>();
        var tenant = await identityRepo.CreateTenantAsync("Synz Labs", "synz-labs", PlanTier.Enterprise);

        // Set tenant context for user creation
        var tenantCtx = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantCtx.TenantId = tenant.Id;
        tenantCtx.IsAuthenticated = true;

        await identityRepo.CreateUserAsync(tenant.Id, "admin@synzlabs.io", "Admin", "phantom2026!", UserRole.Admin);

        Console.WriteLine($"✅ Default tenant created: {tenant.Name} ({tenant.Slug})");
        Console.WriteLine($"✅ Default admin user: admin@synzlabs.io / phantom2026!");
    }
}

// ═══════════════════════════════════════════
// MIDDLEWARE PIPELINE
// ═══════════════════════════════════════════
app.UseCors();
app.UseSwagger();
app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "Synz Phantom API v1"));

app.UseMiddleware<ApiKeyAuthMiddleware>();
app.UseMiddleware<AuditLogMiddleware>();

app.MapControllers();

// Health check
app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    model_loaded = inferenceEngine.IsLoaded,
    timestamp = DateTime.UtcNow,
}));

Console.WriteLine("═══════════════════════════════════════════");
Console.WriteLine("  SYNZ PHANTOM — B2B API Server");
Console.WriteLine($"  ONNX Model: {(inferenceEngine.IsLoaded ? "✅ Loaded" : "⚠️ Demo Mode")}");
Console.WriteLine("  Swagger: https://localhost:5001/swagger");
Console.WriteLine("═══════════════════════════════════════════");

app.Run();
