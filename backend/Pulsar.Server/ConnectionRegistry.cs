namespace Pulsar.Server;

public sealed record RegisteredConnection(
    string ConnectionId,
    string DeviceId,
    string TokenHash,
    DateTimeOffset ExpiresAt,
    bool IsSubscribed,
    bool WantsSpectrum,
    Action Abort);

public sealed class ConnectionRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, RegisteredConnection> _connections = new(StringComparer.Ordinal);

    public int TotalActiveConnections
    {
        get
        {
            lock (_gate)
            {
                return _connections.Count;
            }
        }
    }

    public bool HasSpectrumSubscribers
    {
        get
        {
            lock (_gate)
            {
                return _connections.Values.Any(c => c.IsSubscribed && c.WantsSpectrum);
            }
        }
    }

    public bool TryRegister(
        string connectionId,
        string deviceId,
        string tokenHash,
        DateTimeOffset expiresAt,
        Action abort,
        Func<bool> isAuthorized)
    {
        lock (_gate)
        {
            if (!isAuthorized())
                return false;

            _connections[connectionId] = new RegisteredConnection(
                connectionId,
                deviceId,
                tokenHash,
                expiresAt,
                IsSubscribed: false,
                WantsSpectrum: false,
                abort);
            return true;
        }
    }

    public bool Unregister(string connectionId, out bool hasSpectrumSubscribers)
    {
        lock (_gate)
        {
            bool removed = _connections.Remove(connectionId);
            hasSpectrumSubscribers = _connections.Values.Any(c => c.IsSubscribed && c.WantsSpectrum);
            return removed;
        }
    }

    public bool TryUpdateSubscription(
        string connectionId,
        bool wantsSpectrum,
        out bool hasSpectrumSubscribers)
    {
        lock (_gate)
        {
            if (!_connections.TryGetValue(connectionId, out RegisteredConnection? existing))
            {
                hasSpectrumSubscribers = _connections.Values.Any(c => c.IsSubscribed && c.WantsSpectrum);
                return false;
            }

            _connections[connectionId] = existing with
            {
                IsSubscribed = true,
                WantsSpectrum = wantsSpectrum
            };
            hasSpectrumSubscribers = _connections.Values.Any(c => c.IsSubscribed && c.WantsSpectrum);
            return true;
        }
    }

    public int GetActiveConnectionCount(string deviceId)
    {
        lock (_gate)
        {
            int count = 0;
            foreach (RegisteredConnection connection in _connections.Values)
            {
                if (string.Equals(connection.DeviceId, deviceId, StringComparison.Ordinal))
                    count++;
            }

            return count;
        }
    }

    public IReadOnlyList<string> GetSubscribedConnectionIds(bool spectrumOnly)
    {
        lock (_gate)
        {
            var result = new List<string>(_connections.Count);
            foreach (RegisteredConnection connection in _connections.Values)
            {
                if (!connection.IsSubscribed)
                    continue;
                if (spectrumOnly && !connection.WantsSpectrum)
                    continue;
                result.Add(connection.ConnectionId);
            }

            return result;
        }
    }

    public IReadOnlyList<Action> RemoveConnectionsForDevice(string deviceId, out bool hasSpectrumSubscribers)
    {
        lock (_gate)
        {
            var toAbort = new List<Action>();
            var toRemove = new List<string>();
            foreach (RegisteredConnection connection in _connections.Values)
            {
                if (string.Equals(connection.DeviceId, deviceId, StringComparison.Ordinal))
                {
                    toRemove.Add(connection.ConnectionId);
                    toAbort.Add(connection.Abort);
                }
            }

            foreach (string id in toRemove)
                _connections.Remove(id);

            hasSpectrumSubscribers = _connections.Values.Any(c => c.IsSubscribed && c.WantsSpectrum);
            return toAbort;
        }
    }

    public IReadOnlyList<Action> RemoveAllConnections()
    {
        lock (_gate)
        {
            var toAbort = _connections.Values.Select(c => c.Abort).ToList();
            _connections.Clear();
            return toAbort;
        }
    }

    public IReadOnlyList<Action> RemoveExpiredConnections(DateTimeOffset utcNow, out bool hasSpectrumSubscribers)
    {
        lock (_gate)
        {
            var toAbort = new List<Action>();
            var toRemove = new List<string>();
            foreach (RegisteredConnection connection in _connections.Values)
            {
                if (connection.ExpiresAt <= utcNow)
                {
                    toRemove.Add(connection.ConnectionId);
                    toAbort.Add(connection.Abort);
                }
            }

            foreach (string id in toRemove)
                _connections.Remove(id);

            hasSpectrumSubscribers = _connections.Values.Any(c => c.IsSubscribed && c.WantsSpectrum);
            return toAbort;
        }
    }
}
