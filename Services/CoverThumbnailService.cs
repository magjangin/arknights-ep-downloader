using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;

namespace ArknightsEpDownloader.Services;

public sealed class CoverThumbnailService : IDisposable
{
    private readonly MsrApiClient _api;
    private readonly string _cacheDir;
    private readonly SemaphoreSlim _netGate = new(6, 6);
    private readonly ConcurrentDictionary<string, Bitmap> _memoryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inflight = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cacheLock = new();
    private bool _disposed;

    public CoverThumbnailService(MsrApiClient api)
    {
        _api = api;
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ArknightsEpDownloader",
            "thumb_cache");
    }

    public bool TryGetCached(string? url, out Bitmap? bitmap)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            bitmap = null;
            return false;
        }
        return _memoryCache.TryGetValue(url, out bitmap);
    }

    public Task<Bitmap?> GetThumbnailAsync(string? url, CancellationToken ct = default)
    {
        if (Volatile.Read(ref _disposed) || string.IsNullOrWhiteSpace(url))
            return Task.FromResult<Bitmap?>(null);

        if (_memoryCache.TryGetValue(url, out var cached))
            return Task.FromResult<Bitmap?>(cached);

        return _inflight.GetOrAdd(url, u => LoadOrDownloadAsync(u, ct));
    }

    private async Task<Bitmap?> LoadOrDownloadAsync(string url, CancellationToken ct)
    {
        try
        {
            var cacheFile = GetCacheFilePath(url);

            // 1. 로컬 디스크 캐시 우선
            if (File.Exists(cacheFile))
            {
                try
                {
                    var fromDisk = await Task.Run(() =>
                    {
                        using var fs = File.OpenRead(cacheFile);
                        return Bitmap.DecodeToWidth(fs, 96);
                    }, ct);

                    return StoreOrDisposeBitmap(url, fromDisk);
                }
                catch
                {
                    // 손상된 캐시 파일이면 재다운로드로 폴백
                    try { File.Delete(cacheFile); } catch { }
                }
            }

            // 2. 네트워크 다운로드 (동시 6개 제한)
            await _netGate.WaitAsync(ct);
            byte[]? bytes;
            try
            {
                if (Volatile.Read(ref _disposed)) return null;
                bytes = await _api.FetchBytesAsync(url, ct);
            }
            finally
            {
                try { _netGate.Release(); }
                catch (ObjectDisposedException) { }
            }

            if (bytes is null || bytes.Length == 0 || Volatile.Read(ref _disposed))
                return null;

            // 디스크 캐시에 비동기 저장 (실패해도 무시)
            try
            {
                Directory.CreateDirectory(_cacheDir);
                await File.WriteAllBytesAsync(cacheFile, bytes, ct);
            }
            catch { }

            var bmp = await Task.Run(() =>
            {
                using var ms = new MemoryStream(bytes);
                return Bitmap.DecodeToWidth(ms, 96);
            }, ct);

            return StoreOrDisposeBitmap(url, bmp);
        }
        catch
        {
            return null;
        }
        finally
        {
            _inflight.TryRemove(url, out _);
        }
    }

    private string GetCacheFilePath(string url)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        var name = Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
        return Path.Combine(_cacheDir, $"{name}.img");
    }

    private Bitmap? StoreOrDisposeBitmap(string url, Bitmap bmp)
    {
        lock (_cacheLock)
        {
            if (_disposed)
            {
                bmp.Dispose();
                return null;
            }

            var stored = _memoryCache.GetOrAdd(url, bmp);
            if (!ReferenceEquals(stored, bmp))
                bmp.Dispose();
            return stored;
        }
    }

    public void Dispose()
    {
        lock (_cacheLock)
        {
            if (_disposed) return;
            Volatile.Write(ref _disposed, true);
            foreach (var bmp in _memoryCache.Values)
                bmp.Dispose();
            _memoryCache.Clear();
        }
        _netGate.Dispose();
    }
}
