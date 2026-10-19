using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application.Reviews;

public sealed record ReviewIssue(string Code, long TeamSeasonId, long? PlayerId, short ScopeNo, string Field, long? Expected, long? Actual, string? Rule = null);
public sealed record ReviewEdit(long TeamSeasonId, long? PlayerId, short ScopeNo, string Field, int? Value);
public sealed record ReviewRequest(int Version, IReadOnlyList<ReviewEdit> Edits, string Reason, string Reviewer, IReadOnlyList<ReviewCheck>? Checks = null);
public sealed record ReviewFilter(int? SeasonEndYear = null, string? Team = null, DateOnly? FromDate = null,
    DateOnly? ToDate = null, string? Status = null, int Page = 1, int PageSize = 20);
public sealed record ReviewSummary(long ReviewId, long GameId, string? BrefGameId, DateOnly GameDate,
    string AwayTeam, string HomeTeam, int? AwayScore, int? HomeScore, string Status, int Version, bool IsCurrent);
public sealed record ReviewPage(IReadOnlyList<ReviewSummary> Items, int Total, int Page, int PageSize);
public sealed record ReviewDetail(ReviewSummary Summary, long SourceSnapshotId, GameImportBatch Source,
    GameImportBatch Draft, IReadOnlyList<ReviewEdit> Edits, IReadOnlyList<ReviewIssue> Issues,
    IReadOnlyList<ReviewIssue> RemainingIssues, IReadOnlyDictionary<long, string> TeamNames,
    IReadOnlyDictionary<long, string> PlayerNames, string Reason, string Reviewer,
    IReadOnlyList<DataReviewChange> History, IReadOnlyList<ReviewChecklistItem> Checklist);
public sealed record ReviewCheck(string Key, string Evidence);
public sealed record ReviewChecklistItem(string Key, ReviewIssue Issue, bool Resolved, bool Checked, string Evidence);
public sealed class ReviewConflictException(string message) : Exception(message);
public sealed class ReviewValidationException(string message) : Exception(message);
public enum ReviewImportDecision { Save, Quarantine, KeepExisting }
public sealed record ReviewApproval(long ReviewId, ReviewRequest Request);
