using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Application.Scraping;

/// <summary>Validates a parsed final game before its facts are replaced atomically.</summary>
public sealed class GameImportService : IGameImportService
{
    private readonly IGameImportWriter _writer;
    private readonly ISourceSnapshotRepository _snapshots;
    private readonly IGameRepository _games;

    public GameImportService(
        IGameImportWriter writer,
        ISourceSnapshotRepository snapshots,
        IGameRepository games)
    {
        _writer = writer;
        _snapshots = snapshots;
        _games = games;
    }

    public async Task<GameImportResult> ImportAsync(
        ScrapeRunContext context,
        GameImportBatch batch,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(batch.Game);
        GameImportValidator.ValidateContext(context);

        var game = batch.Game;
        if (game.GameType != GameTypes.RegularSeason)
        {
            return new GameImportResult(false, game.GameId, "Only regular-season games are imported.");
        }
        if (!game.CountsTowardRegularSeason)
        {
            throw new InvalidDataException("A regular-season game must count toward the regular season.");
        }
        if ((context.FromDate is { } fromDate && game.GameDate < fromDate) ||
            (context.ToDate is { } toDate && game.GameDate > toDate))
        {
            return new GameImportResult(false, game.GameId, "Game date is outside the requested range.");
        }

        GameImportValidator.Validate(context, batch);
        var existingGame = await _games.GetByIdAsync(game.GameId, cancellationToken)
            ?? throw new KeyNotFoundException($"Scheduled game {game.GameId} was not found.");
        if (existingGame.SeasonId != context.SeasonId)
        {
            throw new InvalidDataException("The existing game belongs to a different season.");
        }
        if (existingGame.BrefGameId is not null && existingGame.BrefGameId != game.BrefGameId)
        {
            throw new InvalidDataException("A known source game identity cannot be reassigned.");
        }

        var snapshot = await _snapshots.GetByIdAsync(batch.SourceSnapshotId, cancellationToken)
            ?? throw new KeyNotFoundException($"Source snapshot {batch.SourceSnapshotId} was not found.");
        if (snapshot.RunId != context.RunId || snapshot.Provider != context.Provider || batch.Provider != context.Provider || snapshot.HttpStatus != 200 ||
            !string.IsNullOrWhiteSpace(snapshot.ErrorText) ||
            string.IsNullOrWhiteSpace(snapshot.BodySha256) || string.IsNullOrWhiteSpace(snapshot.RawHtmlPath))
        {
            throw new InvalidDataException("Game import requires a retained successful HTTP 200 snapshot from this scrape run.");
        }
        if (context.Provider == SourceProviders.Nba)
        {
            try
            {
                var source = NbaSourceAddress.Parse(snapshot.Url);
                if (NbaSourceAddress.GameId(source) != batch.SourceGameId ||
                    (context.SourceGameUrl is not null && NbaSourceAddress.GameId(NbaSourceAddress.Parse(context.SourceGameUrl)) != batch.SourceGameId))
                    throw new InvalidDataException("NBA snapshot must identify the requested source game.");
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException("Snapshot must come from this game's HTTPS NBA.com page.", exception);
            }
        }
        else if (!Uri.TryCreate(snapshot.Url, UriKind.Absolute, out var sourceUrl) ||
            !string.Equals(sourceUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            sourceUrl.Port != 443 || !string.IsNullOrEmpty(sourceUrl.UserInfo) ||
            !(string.Equals(sourceUrl.Host, "www.basketball-reference.com", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(sourceUrl.Host, "basketball-reference.com", StringComparison.OrdinalIgnoreCase)) ||
            !string.Equals(sourceUrl.AbsolutePath, $"/boxscores/{game.BrefGameId}.html", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Snapshot must come from this game's HTTPS Basketball Reference box-score page.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var storedGame = await _writer.SaveAsync(batch, cancellationToken);
        return new GameImportResult(true, storedGame.GameId, null);
    }
}
