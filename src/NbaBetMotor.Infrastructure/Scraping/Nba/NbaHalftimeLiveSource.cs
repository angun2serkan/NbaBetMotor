using System.Text.Json;
using Microsoft.Playwright;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Infrastructure.Scraping.Nba;

public sealed class NbaHalftimeLiveSource : INbaHalftimeLiveSource, IAsyncDisposable
{
    private readonly SemaphoreSlim _browserGate = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task<NbaLiveGame> ReadAsync(string nbaGameId, CancellationToken cancellationToken)
    {
        if (nbaGameId.Length != 10 || !nbaGameId.All(char.IsAsciiDigit))
            throw new NbaLiveSourceException("identity", "NBA maç kimliği geçersiz.");

        var url = $"https://www.nba.com/game/{nbaGameId}/box-score";
        IPage? page = null;
        var failure = (Stage: "access", Message: "NBA.com okuyucusu Google Chrome’u başlatamadı.");
        try
        {
            var browser = await GetBrowserAsync(cancellationToken);
            failure = ("access", "Chrome, NBA.com maç sayfasını açamadı.");
            page = await browser.NewPageAsync(new() { Locale = "en-US", TimezoneId = "America/New_York" });
            var response = await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 14_000 })
                .WaitAsync(cancellationToken);
            if (response is null || !response.Ok)
                throw new NbaLiveSourceException("access", response is null
                    ? "NBA.com maç sayfası yanıt vermedi." : $"NBA.com maç sayfası HTTP {response.Status} döndürdü.");
            if (!NbaHalftimePageParser.IsGamePage(page.Url, nbaGameId))
                throw new NbaLiveSourceException("identity", "NBA.com farklı bir maç sayfasına yönlendirdi.");

            failure = ("box-score", "Chrome, NBA.com Box Score veri belgesini okuyamadı.");
            var document = await page.EvaluateAsync<JsonElement>("""
                () => {
                    const payload = document.querySelector('script#__NEXT_DATA__[type="application/json"]')?.textContent;
                    return {
                        json: payload?.length <= 10 * 1024 * 1024 ? payload : null,
                        status: document.querySelector('[class*="MatchupCardStatusText_gameStatus"]')?.innerText ?? null,
                        denied: document.title.trim().toLowerCase() === 'access denied'
                    };
                }
                """).WaitAsync(cancellationToken);
            if (document.GetProperty("denied").GetBoolean())
                throw new NbaLiveSourceException("access", "NBA.com maç sayfasına erişimi reddetti.");
            if (document.GetProperty("json").GetString() is not { } json)
                throw new NbaLiveSourceException("box-score", "NBA.com maç sayfasının veri belgesi eksik veya çok büyük.");

            return NbaHalftimePageParser.Parse(json, nbaGameId, page.Url, document.GetProperty("status").GetString());
        }
        catch (Exception error) when (error is PlaywrightException or TimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new NbaLiveSourceException(failure.Stage, failure.Message);
        }
        finally
        {
            if (page is not null)
            {
                try { await page.CloseAsync(); }
                catch (PlaywrightException) { /* The browser can already be closed. */ }
            }
        }
    }

    private async Task<IBrowser> GetBrowserAsync(CancellationToken ct)
    {
        await _browserGate.WaitAsync(ct);
        try
        {
            if (_browser is { IsConnected: true }) return _browser;
            _playwright ??= await Playwright.CreateAsync();
            // The target host's signed-out, headed Chrome reached NBA.com in the source pilot.
            _browser = await _playwright.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = false, Timeout = 15_000 });
            return _browser;
        }
        finally { _browserGate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_browser is { IsConnected: true }) await _browser.CloseAsync();
        }
        finally
        {
            _playwright?.Dispose();
            _browserGate.Dispose();
        }
    }
}
