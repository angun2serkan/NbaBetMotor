using System.Security.Cryptography;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Infrastructure.Scraping;

public sealed class FileRawHtmlStore : IRawHtmlStore
{
    private readonly string _root;

    public FileRawHtmlStore(ScrapingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.RawHtmlDirectory);
        _root = Path.GetFullPath(options.RawHtmlDirectory);
    }

    public async Task<StoredHtml> SaveAsync(byte[] body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        cancellationToken.ThrowIfCancellationRequested();
        var hash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        var directory = Path.Combine(_root, hash[..2]);
        var destination = Path.Combine(directory, hash + ".html");
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(destination))
        {
            return new StoredHtml(hash, destination);
        }

        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{hash}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporaryPath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan
            }))
            {
                await stream.WriteAsync(body, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporaryPath, destination, overwrite: false);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Another writer completed the same content-addressed file first.
            }
            return new StoredHtml(hash, destination);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
