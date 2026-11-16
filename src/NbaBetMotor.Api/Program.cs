using Microsoft.OpenApi;
using NbaBetMotor.Api.HealthChecks;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Application.DepthCharts;

var builder = WebApplication.CreateBuilder(args);
var halftimePilotOnly = builder.Configuration.GetValue<bool>("Halftime:PilotOnly");
var managedBilyoner = builder.Configuration.GetValue<bool>("Bilyoner:Managed")
    && builder.Configuration["BilyonerPilot:Key"] is { Length: >= 32 };

builder.Logging.AddConsole();
builder.Logging.AddDebug();

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddHostedService<DatabaseStartupCheckService>();
builder.Services.AddSingleton<ScrapeJobCoordinator>();
builder.Services.AddSingleton<IDepthChartJobRunner>(provider => provider.GetRequiredService<ScrapeJobCoordinator>());
if (!halftimePilotOnly)
{
    builder.Services.AddHostedService(provider => provider.GetRequiredService<ScrapeJobCoordinator>());
    builder.Services.AddSingleton<DailyCardJobWorker>();
    builder.Services.AddHostedService(provider => provider.GetRequiredService<DailyCardJobWorker>());
    builder.Services.Configure<NbaBetMotor.Application.PlayerCards.Historical.HistoricalCleanupWorkerOptions>(
        builder.Configuration.GetSection("HistoricalCleanup"));
    builder.Services.AddHostedService<HistoricalCleanupWorker>();
    builder.Services.AddHostedService<H2SnapshotWorker>();
    builder.Services.AddHostedService<H2RoleAnalysisWorker>();
    builder.Services.AddHostedService<H2TrendAnalysisWorker>();
    builder.Services.AddHostedService<H2DeviationAnalysisWorker>();
    builder.Services.AddHostedService<H2FoulAnalysisWorker>();
    builder.Services.AddHostedService<H2PerformanceAnalysisWorker>();
    builder.Services.AddHostedService<H2ComparisonWorker>();
}
if (halftimePilotOnly || managedBilyoner || builder.Configuration.GetValue<bool>("Halftime:Enabled"))
{
    builder.Services.AddHostedService<HalftimeObserverWorker>();
}
if (managedBilyoner)
{
    builder.Services.AddHostedService<NbaHalftimeScheduleWorker>();
}

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "NBA Bet Motor API",
        Version = "v1"
    });
});
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgresql");
var uiOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173", "http://127.0.0.1:5173", "http://localhost:3000", "http://127.0.0.1:3000"];
builder.Services.AddCors(options => options.AddPolicy("ReactUi", policy =>
    policy.WithOrigins(uiOrigins).WithMethods("GET", "POST", "PUT", "PATCH", "DELETE").AllowAnyHeader()));

var app = builder.Build();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseCors("ReactUi");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "NBA Bet Motor API v1"));
}

app.MapControllers();
app.Run();
