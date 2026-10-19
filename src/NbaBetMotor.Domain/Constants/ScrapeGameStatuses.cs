namespace NbaBetMotor.Domain.Constants;
public static class ScrapeGameStatuses
{
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Succeeded = "succeeded";
    public const string AlreadySaved = "already_saved";
    public const string NeedsReview = "needs_review";
    public const string Failed = "failed";
    public const string Interrupted = "interrupted";
    public const string NotReady = "not_ready";
    public const string Excluded = "excluded";
}
