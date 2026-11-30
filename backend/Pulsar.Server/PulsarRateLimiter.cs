using Pulsar.Core;

namespace Pulsar.Server;

public sealed class PulsarRateLimiter
{
    private static readonly TimeSpan AuthWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CommandWindow = TimeSpan.FromSeconds(1);

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly Queue<DateTimeOffset> _globalAuthFailures = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _sourceAuthFailures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _deviceCommands = new(StringComparer.Ordinal);

    public PulsarRateLimiter(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool IsAuthRateLimited(string sourceKey, out int retryAfterSeconds)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - AuthWindow;

        lock (_gate)
        {
            Prune(_globalAuthFailures, cutoff);
            if (_globalAuthFailures.Count >= ProtocolConstants.AuthFailureLimitGlobalPerMinute)
            {
                retryAfterSeconds = ComputeRetryAfterSeconds(_globalAuthFailures.Peek(), AuthWindow, now);
                return true;
            }

            if (_sourceAuthFailures.TryGetValue(sourceKey, out Queue<DateTimeOffset>? perSource))
            {
                Prune(perSource, cutoff);
                if (perSource.Count == 0)
                {
                    _sourceAuthFailures.Remove(sourceKey);
                }
                else if (perSource.Count >= ProtocolConstants.AuthFailureLimitPerSourcePerMinute)
                {
                    retryAfterSeconds = ComputeRetryAfterSeconds(perSource.Peek(), AuthWindow, now);
                    return true;
                }
            }

            retryAfterSeconds = 0;
            return false;
        }
    }

    public void RecordAuthFailure(string sourceKey)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - AuthWindow;

        lock (_gate)
        {
            Prune(_globalAuthFailures, cutoff);
            _globalAuthFailures.Enqueue(now);

            if (!_sourceAuthFailures.TryGetValue(sourceKey, out Queue<DateTimeOffset>? perSource))
            {
                perSource = new Queue<DateTimeOffset>();
                _sourceAuthFailures[sourceKey] = perSource;
            }

            Prune(perSource, cutoff);
            perSource.Enqueue(now);
        }
    }

    public bool TryAcquireMediaCommand(string deviceId)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - CommandWindow;

        lock (_gate)
        {
            if (!_deviceCommands.TryGetValue(deviceId, out Queue<DateTimeOffset>? queue))
            {
                queue = new Queue<DateTimeOffset>();
                _deviceCommands[deviceId] = queue;
            }

            Prune(queue, cutoff);
            if (queue.Count >= ProtocolConstants.MediaCommandLimitPerDevicePerSecond)
                return false;

            queue.Enqueue(now);
            return true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _globalAuthFailures.Clear();
            _sourceAuthFailures.Clear();
            _deviceCommands.Clear();
        }
    }

    private static void Prune(Queue<DateTimeOffset> queue, DateTimeOffset cutoff)
    {
        while (queue.Count > 0 && queue.Peek() <= cutoff)
        {
            queue.Dequeue();
        }
    }

    private static int ComputeRetryAfterSeconds(DateTimeOffset oldest, TimeSpan window, DateTimeOffset now)
    {
        TimeSpan remaining = (oldest + window) - now;
        int seconds = (int)Math.Ceiling(remaining.TotalSeconds);
        return Math.Max(1, seconds);
    }
}
