using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Infrastructure.Scraping.Nba;

internal sealed class NbaHalftimeScheduleSource : INbaHalftimeScheduleSource
{
    public async Task<NbaScheduleReadResult> ReadAsync(IReadOnlyList<DateOnly> easternDates, CancellationToken ct)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = false, Timeout = 15_000 });
        ct.ThrowIfCancellationRequested();
        var page = await browser.NewPageAsync(new() { Locale = "en-US", TimezoneId = "America/New_York" });
        var fixtures = new List<NbaScheduledFixture>();
        var issues = new List<string>();
        foreach (var date in easternDates)
        {
            var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            try
            {
                var url = $"https://www.nba.com/games?date={day}";
                var response = await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 16_000 }).WaitAsync(ct);
                if (response is null || !response.Ok)
                {
                    issues.Add(response is null ? $"{day} fikstür sayfası yanıt vermedi." : $"{day} fikstür sayfası HTTP {response.Status} döndürdü.");
                    continue;
                }
                if (page.Url != url)
                {
                    issues.Add($"{day} fikstür adresi doğrulanamadı.");
                    continue;
                }
                var json = await page.EvaluateAsync<string?>("""
                    () => {
                        const text = document.querySelector('script#__NEXT_DATA__[type="application/json"]')?.textContent;
                        return text?.length <= 4 * 1024 * 1024 ? text : null;
                    }
                    """).WaitAsync(ct);
                if (json is null)
                {
                    issues.Add($"{day} NBA fikstür belgesi eksik veya çok büyük.");
                    continue;
                }
                fixtures.AddRange(NbaHalftimeScheduleParser.Parse(json, date));
            }
            catch (Exception error) when (error is PlaywrightException or TimeoutException or JsonException or InvalidDataException)
            {
                ct.ThrowIfCancellationRequested();
                issues.Add($"{day} NBA fikstürü okunamadı ({error.GetType().Name}).");
            }
        }
        return new(fixtures, issues.Count == 0 ? null : string.Join(' ', issues));
    }
}
