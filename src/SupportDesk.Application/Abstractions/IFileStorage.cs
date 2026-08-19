namespace SupportDesk.Application.Abstractions;

/// <summary>Binary storage for attachments. Implementations: local disk, S3-compatible
/// (MinIO, AWS S3, Hetzner Object Storage). Attachment bytes never go into PostgreSQL.</summary>
public interface IFileStorage
{
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct);
    Task<Stream> OpenReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
    Task<bool> ExistsAsync(string key, CancellationToken ct);
    Task<bool> IsHealthyAsync(CancellationToken ct);
}

/// <summary>Malware scanning hook. The default implementation is a no-op that marks
/// files as not scanned; a real scanner (e.g. ClamAV) can be plugged in later.</summary>
public interface IMalwareScanner
{
    Task<MalwareScanResult> ScanAsync(Stream content, string fileName, CancellationToken ct);
}

public enum MalwareScanResult
{
    NotScanned = 0,
    Clean = 1,
    Infected = 2,
    Failed = 3,
}
