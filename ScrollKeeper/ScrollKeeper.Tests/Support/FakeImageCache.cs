using Avalonia.Media.Imaging;
using ScrollKeeper.Services.Images;

namespace ScrollKeeper.Tests.Support;

/// <summary>Records the requested pictures; each request stays pending until <see cref="Complete"/> is called.</summary>
internal sealed class FakeImageCache : IImageCache
{
    private readonly Lock _lock = new();
    private readonly List<string> _requests = [];
    private readonly Dictionary<string, TaskCompletionSource<Bitmap?>> _pending = new(StringComparer.Ordinal);

    /// <summary>Requested URLs, in order.</summary>
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_lock)
                return _requests.ToArray();
        }
    }

    public Task<Bitmap?> GetAsync(string url, int decodeSize)
    {
        lock (_lock)
        {
            _requests.Add(url);
            if (!_pending.TryGetValue(url, out var request))
                _pending[url] = request = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
            return request.Task;
        }
    }

    /// <summary>Finishes the request for <paramref name="url"/> without a picture (as if it could not be loaded).</summary>
    public void Complete(string url)
    {
        TaskCompletionSource<Bitmap?> request;
        lock (_lock)
            request = _pending[url];
        request.TrySetResult(null);
    }
}
