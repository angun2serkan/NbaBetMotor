using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2Allocation;

public sealed record AllocationPlayerFilter(int Season = 0, string Group = "all", long? GameId = null,
    long? TeamId = null, string? Search = null);

public sealed partial class H2AllocationStore
{
    private const string PlayerColumns = """
        season,day AS "gameDate",game_id AS "gameId",team_id AS "teamId",team_name AS "teamName",
        player_id AS "playerId",player_name AS "playerName",player_group AS "group",h1 AS "h1Seconds",
        actual AS "actualSeconds",jsonb_build_object('raw',raw,'allocated',allocated,'historyGames',history_games,
          'sources',jsonb_build_object('b0',b0_source,'b1',b1_source,'b2',b2_source),'teamStatus',team_status,
          'commonTeam',is_common,'referenceTeam',reference_team) AS forecast
        """;
    private const string Order = " ORDER BY day,game_id,team_id,player_id";
    private static readonly string[] Methods = ["b0","b1","b2","ridge","random_forest","catboost","ebm"];

    public async Task<JsonObject> PlayersAsync(Guid id, AllocationPlayerFilter filter, int page, int size, CancellationToken token)
    {
        ValidatePage(page, size);
        await using var cmd = source.CreateCommand();
        var where = PlayerConditions(cmd, id, filter);
        cmd.CommandText = $"""
            SELECT jsonb_build_object('reportId',r.id,'page',@page,'pageSize',@size,
                'total',(SELECT count(*) FROM ml.h2_allocation_rows {where}),
                'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."gameDate",p."gameId",p."teamId",p."playerId")
                    FROM (SELECT {PlayerColumns} FROM ml.h2_allocation_rows {where}
                        {Order} LIMIT @size OFFSET @offset) p),'[]'))::text
            FROM ml.h2_allocation_reports r WHERE r.id=@id AND r.document IS NOT NULL
            """;
        AddPage(cmd, page, size);
        return await ReadObject(cmd, token) ?? throw new KeyNotFoundException();
    }

    // Emit one numeric column per method and stage, reading the archive without buffering the full export.
    public async Task WriteCsvAsync(Guid id, AllocationPlayerFilter filter, Stream destination, CancellationToken token)
    {
        await using var cmd = source.CreateCommand();
        var where = PlayerConditions(cmd, id, filter);
        await using var check = source.CreateCommand("SELECT 1 FROM ml.h2_allocation_reports WHERE id=@id AND document IS NOT NULL");
        check.Parameters.AddWithValue("id", id);
        if (await check.ExecuteScalarAsync(token) == null) throw new KeyNotFoundException();
        var seconds = string.Join(",", Methods.SelectMany(method => new[] { $"raw->>'{method}'", $"allocated->>'{method}'" }));
        cmd.CommandText = $"""
            SELECT season,day,game_id,team_id,team_name,player_id,player_name,player_group,h1,actual,
                   history_games,b0_source,b1_source,b2_source,is_common,reference_team,team_status,{seconds}
            FROM ml.h2_allocation_rows {where} {Order}
            """;
        await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, token);
        await using var writer = new StreamWriter(destination, new UTF8Encoding(false), 32_768, leaveOpen: true);
        var header = "season,gameDate,gameId,teamId,teamName,playerId,playerName,group,h1Seconds,actualSeconds," +
            "historyGames,b0Source,b1Source,b2Source,commonTeam,referenceTeam,teamStatus," +
            string.Join(",", Methods.SelectMany(m => new[] { m+"RawSeconds", m+"AllocatedSeconds" }));
        await writer.WriteLineAsync(header.AsMemory(), token);
        var fields = new string[reader.FieldCount];
        while (await reader.ReadAsync(token))
        {
            for (int i = 0; i < fields.Length; i++)
            {
                object value = reader.GetValue(i);
                fields[i] = value switch
                {
                    DBNull => "",
                    DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DateTime day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    string text => QuoteCsv(text),
                    IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString() ?? ""
                };
            }
            await writer.WriteLineAsync(string.Join(",", fields).AsMemory(), token);
        }
        await writer.FlushAsync(token);
    }

    // Return SQL composed only from fixed clauses; all caller values remain parameters.
    private static string PlayerConditions(NpgsqlCommand cmd, Guid id, AllocationPlayerFilter filter)
    {
        ValidateSelection(filter.Season, filter.Group);
        if (filter.GameId is <= 0 || filter.TeamId is <= 0 || filter.Search?.Length > 100)
            throw new H2MinutesStudyValidationException("Geçerli maç/takım kimliği ve en fazla 100 karakterlik oyuncu araması gönderin.");
        var clauses = new List<string> { "report_id=@id" };
        cmd.Parameters.AddWithValue("id", id);
        if (filter.Season != 0) { clauses.Add("season=@season"); cmd.Parameters.AddWithValue("season", filter.Season); }
        if (filter.Group != "all") { clauses.Add("player_group=@grp"); cmd.Parameters.AddWithValue("grp", filter.Group); }
        if (filter.GameId is long game) { clauses.Add("game_id=@game"); cmd.Parameters.AddWithValue("game", game); }
        if (filter.TeamId is long team) { clauses.Add("team_id=@team"); cmd.Parameters.AddWithValue("team", team); }
        if (filter.Search?.Trim() is { Length: > 0 } search)
        {
            clauses.Add("(strpos(lower(player_name),lower(@search)) > 0 OR player_id::text=@search)");
            cmd.Parameters.AddWithValue("search", search);
        }
        return "WHERE " + string.Join(" AND ", clauses);
    }

    private static string QuoteCsv(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
}
