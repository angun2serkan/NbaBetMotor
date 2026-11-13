using System.Data.Common;
using Microsoft.AspNetCore.Mvc;

namespace NbaBetMotor.Api.Services;

/// <summary>Returns stable JSON errors without exposing connection strings or exception details.</summary>
public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // Preserve declared no-store policy for model-binding errors and middleware-generated problem responses too.
        context.Response.OnStarting(() =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<ResponseCacheAttribute>() is { NoStore: true })
                context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
        try { await next(context); }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            var (status, title, detail) = exception switch
            {
                NbaBetMotor.Application.Models.H2MinutesStudyValidationException validation => (400, "Invalid H2 test definition", validation.Message),
                NbaBetMotor.Application.Models.H2MinutesStudyConflictException conflict => (409, "H2 test definition or report conflict", conflict.Message),
                NbaBetMotor.Application.PlayerCards.Historical.HistoricalCleanupConflictException conflict => (409, "Historical cleanup changed", conflict.Message),
                NbaBetMotor.Application.PlayerCards.Historical.HistoricalReadConflictException conflict => (409, "Historical dataset is not ready for this read", conflict.Message),
                NbaBetMotor.Application.PlayerCards.Generation.DailyCardJobConflictException conflict => (409, "Player card job changed", conflict.Message),
                NbaBetMotor.Application.PlayerCards.Generation.DailyCardWorkerUnavailableException => (503, "Player card worker unavailable", "Oyuncu kartı işlemcisi henüz hazır değil. Biraz sonra yeniden deneyin."),
                NbaBetMotor.Application.DepthCharts.EspnIdentityConflictException conflict => (409, "ESPN depth identities changed", conflict.Message),
                NbaBetMotor.Application.DepthCharts.EspnIdentityValidationException validation => (400, "Invalid ESPN depth identities", validation.Message),
                NbaBetMotor.Application.Scraping.Nba.SourceImportConflictException conflict => (409, "Source import changed", conflict.Message),
                NbaBetMotor.Application.Scraping.Nba.SourceImportValidationException validation => (400, "Invalid source import", validation.Message),
                NbaBetMotor.Application.DepthCharts.DepthChartLayoutConflictException conflict => (409, "Depth chart layout changed", conflict.Message),
                NbaBetMotor.Application.DepthCharts.DepthChartReviewConflictException conflict => (409, "Depth chart review changed", conflict.Message),
                NbaBetMotor.Application.DepthCharts.DepthChartReviewValidationException validation => (400, "Invalid depth chart review", validation.Message),
                NbaBetMotor.Application.DepthCharts.DepthChartLayoutValidationException validation => (400, "Invalid depth chart layout", validation.Message),
                NbaBetMotor.Application.Reviews.ReviewConflictException conflict => (409, "Review changed", conflict.Message),
                NbaBetMotor.Application.Reviews.ReviewValidationException validation => (400, "Invalid correction", validation.Message),
                KeyNotFoundException => (404, "Record not found", "İstenen kayıt bulunamadı."),
                ScrapeAlreadyActiveException active => (409, "A scrape run is already active",
                    $"Wait for run {active.RunId} to finish, or cancel that run."),
                ScrapeWorkerUnavailableException => (503, "Scrape worker unavailable",
                    "The backend is initializing or stopping. Try again shortly."),
                DbException or TimeoutException => (503, "Database unavailable",
                    "The database operation could not be completed. Try again shortly."),
                ArgumentException => (400, "Invalid request", "İstek seçimleri geçersiz. Sezon, tarih ve referans bilgilerini kontrol edin."),
                _ => (500, "Unexpected backend error", "The operation could not be completed.")
            };
            if (status >= 500)
                logger.LogError("API request failed. Path={Path}; ErrorType={ErrorType}.",
                    context.Request.Path, exception.GetType().Name);
            context.Response.Clear();
            context.Response.StatusCode = status;
            var problem = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = detail,
                Instance = context.Request.Path
            };
            if (exception is ScrapeAlreadyActiveException activeRun)
            {
                problem.Extensions["runId"] = activeRun.RunId;
                problem.Extensions["jobType"] = activeRun.JobType;
            }
            if (exception is NbaBetMotor.Application.PlayerCards.Historical.HistoricalReadConflictException historicalRead)
                problem.Extensions["code"] = historicalRead.Code;
            await context.Response.WriteAsJsonAsync(problem, options: null,
                contentType: "application/problem+json", cancellationToken: context.RequestAborted);
        }
    }
}
