using Microsoft.OpenApi;
using NbaBetMotor.Api.HealthChecks;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddConsole();
builder.Logging.AddDebug();

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddHostedService<DatabaseStartupCheckService>();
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

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "NBA Bet Motor API v1"));
}

app.MapControllers();

app.Run();
