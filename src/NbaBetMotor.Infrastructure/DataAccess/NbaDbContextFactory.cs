using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace NbaBetMotor.Infrastructure.DataAccess;

public sealed class NbaDbContextFactory : IDesignTimeDbContextFactory<NbaDbContext>
{
    public NbaDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__NbaBetMotor");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (directory is not null)
            {
                var path = Path.Combine(directory.FullName, "src", "NbaBetMotor.Api", "appsettings.json");
                if (!File.Exists(path) && directory.Name == "NbaBetMotor.Api") path = Path.Combine(directory.FullName, "appsettings.json");
                if (File.Exists(path))
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
                    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    connectionString = json.RootElement.GetProperty("ConnectionStrings").GetProperty("NbaBetMotor").GetString();
                    break;
                }
                directory = directory.Parent;
            }
        }
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Configure ConnectionStrings:NbaBetMotor in API appsettings.json or ConnectionStrings__NbaBetMotor.");
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(settings.SearchPath)) settings.SearchPath = "nba, public";
        var options = new DbContextOptionsBuilder<NbaDbContext>();
        // Use a connection string at design time; no API host or scrape job is started.
        options.UseNpgsql(settings.ConnectionString, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options);
        return new NbaDbContext(options.Options);
    }
}
