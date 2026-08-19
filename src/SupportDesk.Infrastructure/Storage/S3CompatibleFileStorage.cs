using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;

namespace SupportDesk.Infrastructure.Storage;

/// <summary>S3-compatible object storage (MinIO, AWS S3, Hetzner Object Storage, ...).
/// Uses the S3 wire protocol only — no cloud-vendor-specific behavior.</summary>
public sealed class S3CompatibleFileStorage : IFileStorage, IDisposable
{
    private readonly IAmazonS3 _client;
    private readonly string _bucket;
    private readonly ILogger<S3CompatibleFileStorage> _logger;

    public S3CompatibleFileStorage(IOptions<StorageOptions> options, ILogger<S3CompatibleFileStorage> logger)
    {
        var o = options.Value;
        _logger = logger;
        _bucket = o.S3Bucket ?? throw new InvalidOperationException("Storage:S3Bucket is not configured.");
        var config = new AmazonS3Config
        {
            ServiceURL = o.S3ServiceUrl ?? throw new InvalidOperationException("Storage:S3ServiceUrl is not configured."),
            ForcePathStyle = o.S3ForcePathStyle,
        };
        _client = new AmazonS3Client(
            new BasicAWSCredentials(
                o.S3AccessKey ?? throw new InvalidOperationException("Storage:S3AccessKey is not configured."),
                o.S3SecretKey ?? throw new InvalidOperationException("Storage:S3SecretKey is not configured.")),
            config);
    }

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false,
        }, ct);
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken ct)
    {
        var response = await _client.GetObjectAsync(_bucket, key, ct);
        // Buffer to memory so the HTTP response can be disposed deterministically.
        var buffer = new MemoryStream();
        await using (response.ResponseStream)
        {
            await response.ResponseStream.CopyToAsync(buffer, ct);
        }

        buffer.Position = 0;
        return buffer;
    }

    public Task DeleteAsync(string key, CancellationToken ct)
        => _client.DeleteObjectAsync(_bucket, key, ct);

    public async Task<bool> ExistsAsync(string key, CancellationToken ct)
    {
        try
        {
            await _client.GetObjectMetadataAsync(_bucket, key, ct);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<bool> IsHealthyAsync(CancellationToken ct)
    {
        try
        {
            await _client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = _bucket, MaxKeys = 1 }, ct);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "S3 storage health check failed for bucket {Bucket}", _bucket);
            return false;
        }
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>Placeholder scanner: records that no scanning is performed. Replace with a
/// real engine (e.g. ClamAV) by implementing IMalwareScanner.</summary>
public sealed class NoOpMalwareScanner : IMalwareScanner
{
    public Task<MalwareScanResult> ScanAsync(Stream content, string fileName, CancellationToken ct)
        => Task.FromResult(MalwareScanResult.NotScanned);
}
