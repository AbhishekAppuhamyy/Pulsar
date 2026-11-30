using Pulsar.Core;

namespace Pulsar.Server;

public sealed class MediaCommandCoordinator : IDisposable
{
    private sealed record ReceiptEntry(
        string Epoch,
        string SessionId,
        string Action,
        DateTimeOffset CreatedAt,
        Task<ControlMediaResult> ResultTask);

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _dispatchLock = new(1, 1);
    private readonly IPulsarDataProvider _provider;
    private readonly PulsarRateLimiter _rateLimiter;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<(string DeviceId, string RequestId), ReceiptEntry> _receipts = new();

    public MediaCommandCoordinator(
        IPulsarDataProvider provider,
        PulsarRateLimiter rateLimiter,
        TimeProvider? timeProvider = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _rateLimiter = rateLimiter ?? throw new ArgumentNullException(nameof(rateLimiter));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<ControlMediaResult> ExecuteAsync(
        string deviceId,
        ControlMediaRequest? request,
        Func<bool> isAuthorized,
        CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.RequestId)
            || request.RequestId.Length > 64
            || string.IsNullOrWhiteSpace(request.Epoch)
            || string.IsNullOrWhiteSpace(request.SessionId)
            || !MediaAction.IsValid(request.Action))
        {
            return Task.FromResult(new ControlMediaResult(
                request?.RequestId ?? string.Empty,
                MediaCommandStatus.InvalidRequest));
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        var key = (deviceId, request.RequestId);
        TaskCompletionSource<ControlMediaResult>? ownedTcs = null;

        lock (_gate)
        {
            PruneReceiptsLocked(now);

            if (_receipts.TryGetValue(key, out ReceiptEntry? existing))
            {
                bool sameArgs = string.Equals(existing.Epoch, request.Epoch, StringComparison.Ordinal)
                    && string.Equals(existing.SessionId, request.SessionId, StringComparison.Ordinal)
                    && string.Equals(existing.Action, request.Action, StringComparison.Ordinal);

                if (!sameArgs)
                {
                    return Task.FromResult(new ControlMediaResult(request.RequestId, MediaCommandStatus.Conflict));
                }

                return existing.ResultTask;
            }

            if (!_rateLimiter.TryAcquireMediaCommand(deviceId))
            {
                return Task.FromResult(new ControlMediaResult(request.RequestId, MediaCommandStatus.RateLimited));
            }

            ownedTcs = new TaskCompletionSource<ControlMediaResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _receipts[key] = new ReceiptEntry(
                request.Epoch,
                request.SessionId,
                request.Action,
                now,
                ownedTcs.Task);
        }

        return RunSerializedAsync(request, isAuthorized, ownedTcs, cancellationToken);
    }

    private async Task<ControlMediaResult> RunSerializedAsync(
        ControlMediaRequest request,
        Func<bool> isAuthorized,
        TaskCompletionSource<ControlMediaResult> tcs,
        CancellationToken cancellationToken)
    {
        await _dispatchLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!isAuthorized())
            {
                var denied = new ControlMediaResult(request.RequestId, MediaCommandStatus.Unavailable);
                tcs.TrySetResult(denied);
                return denied;
            }

            string status;
            try
            {
                status = await _provider.ExecuteMediaCommandAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                status = MediaCommandStatus.Unavailable;
            }
            catch
            {
                status = MediaCommandStatus.Unavailable;
            }

            var result = new ControlMediaResult(request.RequestId, status);
            tcs.TrySetResult(result);
            return result;
        }
        finally
        {
            _dispatchLock.Release();
        }
    }

    private void PruneReceiptsLocked(DateTimeOffset now)
    {
        if (_receipts.Count == 0)
            return;

        DateTimeOffset cutoff = now - ProtocolConstants.CommandReceiptRetention;
        List<(string, string)>? expired = null;
        foreach (KeyValuePair<(string, string), ReceiptEntry> pair in _receipts)
        {
            if (pair.Value.CreatedAt <= cutoff && pair.Value.ResultTask.IsCompleted)
            {
                expired ??= new List<(string, string)>();
                expired.Add(pair.Key);
            }
        }

        if (expired is not null)
        {
            foreach ((string, string) key in expired)
                _receipts.Remove(key);
        }
    }

    public void Dispose()
    {
        _dispatchLock.Dispose();
    }
}
