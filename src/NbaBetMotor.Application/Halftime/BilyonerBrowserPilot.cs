namespace NbaBetMotor.Application.Halftime;

public sealed record BilyonerBrowserSelection(decimal? Odds, string? Status);
public sealed record BilyonerBrowserTotal(decimal? Line, BilyonerBrowserSelection? Under, BilyonerBrowserSelection? Over);
public sealed record BilyonerBrowserHandicap(decimal? Line, string? Side, BilyonerBrowserSelection? Hms1, BilyonerBrowserSelection? Hms2);
public sealed record BilyonerBrowserMarkets(IReadOnlyList<BilyonerBrowserTotal?>? Totals, IReadOnlyList<BilyonerBrowserHandicap?>? Handicaps);
public sealed record BilyonerBrowserObservation(
    string EventId, string SourceUrl, IReadOnlyList<string> Teams, string? Clock,
    DateTimeOffset ObservedAtUtc, BilyonerBrowserMarkets Markets);
public sealed record BilyonerBrowserObservationResult(DateTimeOffset ObservedAtUtc, string Status, string? Message = null);
public sealed record BilyonerBrowserCaptureResponse(
    string EventId, string SourceUrl, DateTimeOffset ObservedAtUtc, DateTimeOffset RecordedAtUtc,
    bool Team1IsHome, BilyonerBrowserMarkets Markets, string Team1, string Team2, string? BrowserClock);

public interface IBilyonerBrowserCaptureStore
{
    Task<IReadOnlyList<BilyonerBrowserObservationResult>> RecordAsync(
        string nbaGameId, IReadOnlyList<BilyonerBrowserObservation> observations, CancellationToken ct);
    Task<IReadOnlyList<BilyonerBrowserCaptureResponse>?> GetAsync(string nbaGameId, CancellationToken ct);
}

public static class BilyonerBrowserPilot
{
    private static readonly IReadOnlyDictionary<string, string> TeamAliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["atl"] = "atlantahawks", ["atlanta"] = "atlantahawks",
        ["bos"] = "bostonceltics", ["boston"] = "bostonceltics",
        ["bkn"] = "brooklynnets", ["brooklyn"] = "brooklynnets",
        ["cha"] = "charlottehornets", ["charlotte"] = "charlottehornets", ["hornets"] = "charlottehornets",
        ["chi"] = "chicagobulls", ["chicago"] = "chicagobulls",
        ["cle"] = "clevelandcavaliers", ["cleveland"] = "clevelandcavaliers", ["cavaliers"] = "clevelandcavaliers",
        ["dal"] = "dallasmavericks", ["dallas"] = "dallasmavericks",
        ["den"] = "denvernuggets", ["denver"] = "denvernuggets",
        ["det"] = "detroitpistons", ["detroit"] = "detroitpistons", ["pistons"] = "detroitpistons",
        ["gsw"] = "goldenstatewarriors", ["goldenstate"] = "goldenstatewarriors", ["goldenst"] = "goldenstatewarriors", ["gswarriors"] = "goldenstatewarriors",
        ["hou"] = "houstonrockets", ["houston"] = "houstonrockets",
        ["ind"] = "indianapacers", ["indiana"] = "indianapacers",
        ["lac"] = "losangelesclippers", ["laclippers"] = "losangelesclippers", ["lacl"] = "losangelesclippers",
        ["lal"] = "losangeleslakers", ["lalakers"] = "losangeleslakers", ["lalk"] = "losangeleslakers",
        ["mem"] = "memphisgrizzlies", ["memphis"] = "memphisgrizzlies",
        ["mia"] = "miamiheat", ["miami"] = "miamiheat",
        ["mil"] = "milwaukeebucks", ["milwaukee"] = "milwaukeebucks",
        ["min"] = "minnesotatimberwolves", ["minnesota"] = "minnesotatimberwolves",
        ["nop"] = "neworleanspelicans", ["neworleans"] = "neworleanspelicans", ["nopelicans"] = "neworleanspelicans",
        ["nyk"] = "newyorkknicks", ["newyork"] = "newyorkknicks", ["nyknicks"] = "newyorkknicks",
        ["okc"] = "oklahomacitythunder", ["oklahoma"] = "oklahomacitythunder", ["oklahomacity"] = "oklahomacitythunder", ["okcthunder"] = "oklahomacitythunder",
        ["orl"] = "orlandomagic", ["orlando"] = "orlandomagic",
        ["phi"] = "philadelphia76ers", ["philadelphia"] = "philadelphia76ers",
        ["phx"] = "phoenixsuns", ["phoenix"] = "phoenixsuns",
        ["por"] = "portlandtrailblazers", ["portland"] = "portlandtrailblazers",
        ["sac"] = "sacramentokings", ["sacramento"] = "sacramentokings",
        ["sas"] = "sanantoniospurs", ["sanantonio"] = "sanantoniospurs",
        ["tor"] = "torontoraptors", ["toronto"] = "torontoraptors",
        ["uta"] = "utahjazz", ["utah"] = "utahjazz",
        ["was"] = "washingtonwizards", ["washington"] = "washingtonwizards", ["wizards"] = "washingtonwizards"
    };

    public static IReadOnlySet<string> GetGameIds(string? configuredIds) =>
        (configuredIds ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(id => id.Length == 10 && id.All(char.IsAsciiDigit)).ToHashSet(StringComparer.Ordinal);

    public static bool TeamsMatch(IReadOnlyList<string> teams, string homeTeam, string awayTeam)
    {
        if (teams.Count != 2) return false;
        var first = NormalizeTeam(teams[0]);
        var second = NormalizeTeam(teams[1]);
        var home = NormalizeTeam(homeTeam);
        var away = NormalizeTeam(awayTeam);
        return home != away && ((first == home && second == away) || (first == away && second == home));
    }

    private static string NormalizeTeam(string team)
    {
        var value = string.Concat(team.ToLowerInvariant().Replace('ı', 'i')
            .Normalize(System.Text.NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit));
        return TeamAliases.GetValueOrDefault(value, value);
    }
}
