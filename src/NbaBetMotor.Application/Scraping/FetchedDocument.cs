using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

public sealed record FetchedDocument(Uri Url, int? HttpStatus, byte[] Body, string? ErrorText = null,
    string? ContentType = null);

public sealed record StoredHtml(string Sha256, string Path);

public sealed record CapturedDocument(SourceSnapshot Snapshot, byte[] Body)
{
    public bool IsSuccessful => Snapshot.HttpStatus == 200 && Snapshot.ErrorText is null
        && Body.Length > 0 && !string.IsNullOrWhiteSpace(Snapshot.BodySha256)
        && !string.IsNullOrWhiteSpace(Snapshot.RawHtmlPath);
}
