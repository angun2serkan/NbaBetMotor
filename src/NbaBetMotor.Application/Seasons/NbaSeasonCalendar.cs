namespace NbaBetMotor.Application.Seasons;

/// <summary>Calendar-based default shared by team and future player pages; the new season starts in October.</summary>
public static class NbaSeasonCalendar
{
    public static short SeasonEndYear(DateTimeOffset date) =>
        checked((short)Math.Min(date.Year + (date.Month >= 10 ? 1 : 0), 9999));
}
