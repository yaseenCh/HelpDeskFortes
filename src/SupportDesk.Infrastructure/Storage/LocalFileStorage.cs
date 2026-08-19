using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;

namespace SupportDesk.Infrastructure.Storage;

/// <summary>Stores attachment binaries on the local filesystem (or a mounted volume).
/// Keys are validated to prevent path traversal outside the configured root.</summary>
public class LocalFileStorage : IFileStorage
{
    private readonly string _root;
    private readonly ILogger<LocalFileStorage> _logger;

    public LocalFileStorage(IOptions<StorageOptions> options, ILogger<LocalFileStorage> logger)
    {
        _root = Path.GetFullPath(options.Value.LocalRootPath);
        _logger = logger;
        Directory.CreateDirectory(_root);
    }

    private string ResolvePath(string key)
    {
        var fullPath = Path.GetFullPath(Path.Combine(_root, key));
        if (!fullPath.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) && fullPath != _root)
        {
            throw new InvalidOperationException("Invalid storage key (path traversal).");
        }

        return fullPath;
    }

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        var path = ResolvePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = File.Create(path);
        await content.CopyToAsync(file, ct);
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct)
    {
        var path = ResolvePath(key);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Stored file not found for key '{key}'.");
        }

        return Task.FromResult<Stream>(File.OpenRead(path));
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = ResolvePath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct)
        => Task.FromResult(File.Exists(ResolvePath(key)));

    public Task<bool> IsHealthyAsync(CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(_root);
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Local file storage root {Root} is not writable", _root);
            return Task.FromResult(false);
        }
    }
}
