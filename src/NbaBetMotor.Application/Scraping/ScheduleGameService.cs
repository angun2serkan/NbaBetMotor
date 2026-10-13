using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

public sealed class ScheduleGameService : IScheduleGameService
{
    private readonly IGameRepository _games;

    public ScheduleGameService(IGameRepository games)
    {
        _games = games;
    }

    public async Task<Game?> SaveAsync(ScrapeRunContext context, Game game,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GameImportValidator.ValidateContext(context);
        ArgumentNullException.ThrowIfNull(game);
        if (game.GameType != GameTypes.RegularSeason) return null;
        if (!game.CountsTowardRegularSeason) throw new InvalidDataException("Regular-season classification is inconsistent.");
        if ((context.FromDate is { } from && game.GameDate < from) ||
            (context.ToDate is { } to && game.GameDate > to)) return null;
        if (game.SeasonId != 0 && game.SeasonId != context.SeasonId)
            throw new InvalidDataException("The schedule row belongs to another season.");

        Game? existing = null;
        if (game.GameId > 0)
        {
            existing = await _games.GetByIdAsync(game.GameId, cancellationToken)
                ?? throw new KeyNotFoundException("The scheduled game identity was not found.");
        }
        if (game.BrefGameId is not null)
        {
            var bySource = await _games.GetByBrefIdAsync(game.BrefGameId, cancellationToken);
            if (existing is not null && bySource is not null && existing.GameId != bySource.GameId)
                throw new InvalidDataException("Internal and source game identities refer to different games.");
            existing ??= bySource;
        }
        if (existing is not null && existing.SeasonId != context.SeasonId)
            throw new InvalidDataException("The existing fixture belongs to another season.");
        if (existing?.BrefGameId is { } existingSource && game.BrefGameId is { } incomingSource
            && existingSource != incomingSource)
            throw new InvalidDataException("A known source game identity cannot be reassigned.");
        if (existing?.Status == GameStatuses.Final)
            return existing;

        // Preserve final results until the complete box-score import has validated and committed.
        var storedInput = new Game
        {
            GameId = existing?.GameId ?? 0, SeasonId = context.SeasonId,
            BrefGameId = game.BrefGameId, SourceUrl = game.SourceUrl, GameDate = game.GameDate,
            ScheduledStartAt = game.ScheduledStartAt, SourceStartTimeText = game.SourceStartTimeText,
            SourceStartTimezone = game.SourceStartTimezone,
            Status = game.Status == GameStatuses.Final ? GameStatuses.Scheduled : game.Status,
            GameType = game.GameType, CountsTowardRegularSeason = true, NeutralSite = game.NeutralSite,
            VenueId = game.VenueId, Attendance = game.Attendance, ElapsedSeconds = game.ElapsedSeconds,
            OvertimeCount = game.OvertimeCount, Notes = game.Notes
        };
        return existing is null ? await _games.AddAsync(storedInput, cancellationToken)
            : await _games.UpdateAsync(storedInput, cancellationToken);
    }
}
