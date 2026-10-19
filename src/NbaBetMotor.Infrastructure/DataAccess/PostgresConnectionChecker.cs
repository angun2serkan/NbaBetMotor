using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Abstractions.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class PostgresConnectionChecker : IDatabaseConnectionChecker
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly ILogger<PostgresConnectionChecker> _logger;
    private readonly string _database;
    private readonly string _host;
    private readonly int _port;

    public PostgresConnectionChecker(
        NpgsqlDataSource dataSource,
        ILogger<PostgresConnectionChecker> logger)
    {
        _dataSource = dataSource;
        _logger = logger;

        var settings = new NpgsqlConnectionStringBuilder(dataSource.ConnectionString);
        _database = settings.Database ?? settings.Username ?? "(belirtilmemiş)";
        _host = settings.Host ?? "(belirtilmemiş)";
        _port = settings.Port;
    }

    public async Task<DatabaseConnectionStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            // These read-only checks also work when the table and view contain no rows.
            await using var command = _dataSource.CreateCommand(
                """
                SELECT current_database(), current_schema(),
                       EXISTS (SELECT 1 FROM nba.seasons),
                       EXISTS (SELECT 1 FROM nba.v_game_summary),
                       EXISTS (SELECT 1 FROM nba.scrape_run_games),
                       EXISTS (SELECT 1 FROM nba.scrape_runs WHERE season_end_year IS NOT NULL),
                       EXISTS (SELECT 1 FROM nba.box_score_warnings),
                       EXISTS (SELECT 1 FROM nba.data_review_cases),
                       EXISTS (SELECT 1 FROM nba.data_review_changes);
                """);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                LogFailure("Kontrol sorgusu sonuç döndürmedi.");
                return new DatabaseConnectionStatus(false);
            }

            var database = reader.GetString(0);
            var schema = reader.IsDBNull(1) ? null : reader.GetString(1);

            _logger.LogInformation(
                "Veritabanı bağlantısı ve şema kontrolü başarılı. Database={Database}; Host={Host}; Port={Port}; Schema={Schema}.",
                database, _host, _port, schema);

            return new DatabaseConnectionStatus(true, database, schema);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested &&
            exception is NpgsqlException or TimeoutException)
        {
            // Only classified error information is logged, never credentials or a raw exception message.
            var reason = exception switch
            {
                PostgresException { SqlState: "28P01" or "28000" } =>
                    "Kimlik doğrulama başarısız.",
                PostgresException { SqlState: "3D000" } =>
                    "Hedef veritabanı bulunamadı.",
                PostgresException { SqlState: "42501" } =>
                    "Veritabanı veya şema erişim izni yok.",
                PostgresException { SqlState: "42P01" or "3F000" } =>
                    "Gerekli nba şeması, tablo veya view bulunamadı.",
                PostgresException { SqlState: "42703" } =>
                    "Gerekli scrape takip kolonları bulunamadı; database migration kontrol edilmeli.",
                PostgresException postgres =>
                    $"PostgreSQL hatası (SQLSTATE: {postgres.SqlState}).",
                TimeoutException =>
                    "Bağlantı veya sorgu zaman aşımına uğradı.",
                NpgsqlException { InnerException: TimeoutException } =>
                    "Bağlantı veya sorgu zaman aşımına uğradı.",
                _ => "PostgreSQL sunucusuna bağlantı kurulamadı."
            };

            LogFailure(reason);
            return new DatabaseConnectionStatus(false);
        }
    }

    private void LogFailure(string reason)
    {
        _logger.LogInformation(
            "Veritabanı bağlantısı veya şema kontrolü başarısız. Database={Database}; Host={Host}; Port={Port}; Neden={Reason}",
            _database, _host, _port, reason);
    }
}

