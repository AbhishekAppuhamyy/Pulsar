using System.Text.Json;
using Pulsar.Core;

namespace Pulsar.Server;

public sealed record AuthenticatedSession(
    string DeviceId,
    string TokenHash,
    DateTimeOffset ExpiresAt);

public enum PairingClaimOutcomeKind
{
    Pending,
    InvalidCredential,
    InvalidRequest,
    DeviceIdInUse
}

public sealed record PairingClaimOutcome(
    PairingClaimOutcomeKind Kind,
    PairingPendingResponse? Response = null,
    string? ErrorDetail = null);

public enum SessionIssueOutcomeKind
{
    Issued,
    Pending,
    InvalidCredential
}

public sealed record SessionIssueOutcome(
    SessionIssueOutcomeKind Kind,
    SessionTokenResponse? TokenResponse = null,
    PairingPendingResponse? PendingResponse = null);

public sealed class InMemoryDeviceGrantStore : IDeviceGrantStore
{
    private readonly Lock _gate = new();
    private List<DeviceGrant> _grants = new();

    public IReadOnlyList<DeviceGrant> LoadAll()
    {
        lock (_gate) return _grants.ToList();
    }

    public void SaveAll(IReadOnlyList<DeviceGrant> grants)
    {
        lock (_gate) _grants = grants.ToList();
    }
}

public sealed class InMemoryHostIdentityStore : IHostIdentityStore
{
    private readonly Lock _gate = new();
    private string _hostId = Guid.NewGuid().ToString("D");

    public string GetOrCreateHostId()
    {
        lock (_gate) return _hostId;
    }

    public string ResetHostId()
    {
        lock (_gate)
        {
            _hostId = Guid.NewGuid().ToString("D");
            return _hostId;
        }
    }
}

public sealed class DeviceSecurityService
{
    private sealed record ActiveInviteRecord(
        string SecretHash,
        DateTimeOffset ExpiresAt,
        ActiveInviteView View);

    private sealed record PendingClaimRecord(
        string DeviceId,
        string DeviceName,
        string SecretHash,
        string ConfirmationCode,
        DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt);

    private sealed record AccessTicketRecord(
        string TokenHash,
        string DeviceId,
        DateTimeOffset ExpiresAt);

    private readonly Lock _gate = new();
    private readonly IDeviceGrantStore _grantStore;
    private readonly IHostIdentityStore _hostIdentityStore;
    private readonly ConnectionRegistry _connections;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, DeviceGrant> _grants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AccessTicketRecord> _tickets = new(StringComparer.Ordinal);

    private ActiveInviteRecord? _activeInvite;
    private PendingClaimRecord? _pendingClaim;

    public DeviceSecurityService(
        IDeviceGrantStore grantStore,
        IHostIdentityStore hostIdentityStore,
        ConnectionRegistry connections,
        TimeProvider? timeProvider = null)
    {
        _grantStore = grantStore ?? throw new ArgumentNullException(nameof(grantStore));
        _hostIdentityStore = hostIdentityStore ?? throw new ArgumentNullException(nameof(hostIdentityStore));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _timeProvider = timeProvider ?? TimeProvider.System;

        foreach (DeviceGrant grant in _grantStore.LoadAll())
        {
            _grants[grant.DeviceId] = grant;
        }
    }

    public event Action? StateChanged;

    public string HostId => _hostIdentityStore.GetOrCreateHostId();

    public ActiveInviteView? GetActiveInvite()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            PruneExpiredLocked(now);
            return _activeInvite?.View;
        }
    }

    public PendingPairingClaim? GetPendingClaim()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            PruneExpiredLocked(now);
            if (_pendingClaim is null)
                return null;

            return new PendingPairingClaim(
                _pendingClaim.DeviceId,
                _pendingClaim.DeviceName,
                _pendingClaim.ConfirmationCode,
                _pendingClaim.CreatedAt,
                _pendingClaim.ExpiresAt);
        }
    }

    public IReadOnlyList<ConnectedDeviceSummary> GetDevices()
    {
        lock (_gate)
        {
            return _grants.Values
                .OrderByDescending(g => g.PairedAt)
                .Select(g => new ConnectedDeviceSummary(
                    g.DeviceId,
                    g.DeviceName,
                    g.PairedAt,
                    g.LastSeenAt,
                    _connections.GetActiveConnectionCount(g.DeviceId),
                    g.Revoked))
                .ToList();
        }
    }

    public ActiveInviteView CreateInvitation(string address, int port, string certSha256Base64Url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(certSha256Base64Url);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset expiresAt = now.Add(ProtocolConstants.InviteLifetime);
        string inviteSecret = CryptoHelpers.GenerateRandomBase64Url(ProtocolConstants.SecretByteLength);
        string secretHash = CryptoHelpers.Sha256Base64Url(inviteSecret);
        string hostId = _hostIdentityStore.GetOrCreateHostId();

        var payload = new PairingQrPayload(
            ProtocolConstants.ProtocolVersion,
            hostId,
            address,
            port,
            certSha256Base64Url,
            inviteSecret,
            expiresAt);

        string qrJson = JsonSerializer.Serialize(payload, PulsarJson.Options);
        var view = new ActiveInviteView(hostId, address, port, certSha256Base64Url, qrJson, expiresAt);

        lock (_gate)
        {
            PruneExpiredLocked(now);
            _activeInvite = new ActiveInviteRecord(secretHash, expiresAt, view);
        }

        StateChanged?.Invoke();
        return view;
    }

    public void CancelInvitation()
    {
        lock (_gate)
        {
            _activeInvite = null;
        }

        StateChanged?.Invoke();
    }

    public PairingClaimOutcome ClaimPairing(string? inviteSecret, PairingClaimRequest? request)
    {
        if (string.IsNullOrWhiteSpace(inviteSecret))
            return new PairingClaimOutcome(PairingClaimOutcomeKind.InvalidCredential);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string presentedInviteHash = CryptoHelpers.Sha256Base64Url(inviteSecret);

        PairingPendingResponse? pendingResponse = null;

        lock (_gate)
        {
            PruneExpiredLocked(now);

            if (_activeInvite is null
                || !CryptoHelpers.FixedTimeEqualsUtf8(presentedInviteHash, _activeInvite.SecretHash))
            {
                return new PairingClaimOutcome(PairingClaimOutcomeKind.InvalidCredential);
            }

            if (request is null
                || !CryptoHelpers.IsValidUuid(request.DeviceId)
                || !CryptoHelpers.IsValidSecret(request.DeviceSecret)
                || !CryptoHelpers.TryNormalizeDeviceName(request.DeviceName, out string normalizedName))
            {
                return new PairingClaimOutcome(PairingClaimOutcomeKind.InvalidRequest, ErrorDetail: "Invalid pairing payload.");
            }

            string deviceId = request.DeviceId!;
            if (_grants.ContainsKey(deviceId)
                || (_pendingClaim is not null && string.Equals(_pendingClaim.DeviceId, deviceId, StringComparison.Ordinal)))
            {
                return new PairingClaimOutcome(PairingClaimOutcomeKind.DeviceIdInUse);
            }

            // Atomically consume the invite and replace any stale pending claim from another invite.
            _activeInvite = null;

            byte[] secretDigest = CryptoHelpers.Sha256Utf8(request.DeviceSecret!);
            string secretHash = CryptoHelpers.ToBase64Url(secretDigest);
            string confirmationCode = CryptoHelpers.ComputeConfirmationCode(secretDigest);
            DateTimeOffset pendingExpiresAt = now.Add(ProtocolConstants.PendingClaimLifetime);

            _pendingClaim = new PendingClaimRecord(
                deviceId,
                normalizedName,
                secretHash,
                confirmationCode,
                now,
                pendingExpiresAt);

            pendingResponse = new PairingPendingResponse(
                "pending",
                pendingExpiresAt,
                ProtocolConstants.PendingRetryAfterMs);
        }

        StateChanged?.Invoke();
        return new PairingClaimOutcome(PairingClaimOutcomeKind.Pending, pendingResponse);
    }

    public bool ApprovePendingClaim(string deviceId)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        lock (_gate)
        {
            PruneExpiredLocked(now);

            if (_pendingClaim is null
                || !string.Equals(_pendingClaim.DeviceId, deviceId, StringComparison.Ordinal))
            {
                return false;
            }

            var grant = new DeviceGrant(
                _pendingClaim.DeviceId,
                _pendingClaim.DeviceName,
                _pendingClaim.SecretHash,
                PairedAt: now,
                LastSeenAt: null,
                Revoked: false,
                RevokedAt: null);

            var updated = new Dictionary<string, DeviceGrant>(_grants, StringComparer.Ordinal)
            {
                [grant.DeviceId] = grant
            };

            // Atomically persist BEFORE the grant becomes usable in memory.
            _grantStore.SaveAll(updated.Values.ToList());
            _grants[grant.DeviceId] = grant;
            _pendingClaim = null;
        }

        StateChanged?.Invoke();
        return true;
    }

    public bool DenyPendingClaim(string deviceId)
    {
        bool removed;
        lock (_gate)
        {
            if (_pendingClaim is not null
                && string.Equals(_pendingClaim.DeviceId, deviceId, StringComparison.Ordinal))
            {
                _pendingClaim = null;
                removed = true;
            }
            else
            {
                removed = false;
            }
        }

        if (removed)
            StateChanged?.Invoke();
        return removed;
    }

    public SessionIssueOutcome IssueSession(string? deviceId, string? deviceSecret)
    {
        if (!CryptoHelpers.IsValidUuid(deviceId) || !CryptoHelpers.IsValidSecret(deviceSecret))
            return new SessionIssueOutcome(SessionIssueOutcomeKind.InvalidCredential);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string presentedHash = CryptoHelpers.Sha256Base64Url(deviceSecret!);

        lock (_gate)
        {
            PruneExpiredLocked(now);

            if (_pendingClaim is not null
                && string.Equals(_pendingClaim.DeviceId, deviceId, StringComparison.Ordinal)
                && CryptoHelpers.FixedTimeEqualsUtf8(presentedHash, _pendingClaim.SecretHash))
            {
                return new SessionIssueOutcome(
                    SessionIssueOutcomeKind.Pending,
                    PendingResponse: new PairingPendingResponse(
                        "pending",
                        _pendingClaim.ExpiresAt,
                        ProtocolConstants.PendingRetryAfterMs));
            }

            if (_grants.TryGetValue(deviceId!, out DeviceGrant? grant)
                && !grant.Revoked
                && CryptoHelpers.FixedTimeEqualsUtf8(presentedHash, grant.SecretHashBase64Url))
            {
                string accessToken = CryptoHelpers.GenerateRandomBase64Url(ProtocolConstants.SecretByteLength);
                string tokenHash = CryptoHelpers.Sha256Base64Url(accessToken);
                DateTimeOffset expiresAt = now.Add(ProtocolConstants.AccessTicketLifetime);

                _tickets[tokenHash] = new AccessTicketRecord(tokenHash, grant.DeviceId, expiresAt);
                _grants[grant.DeviceId] = grant with { LastSeenAt = now };

                return new SessionIssueOutcome(
                    SessionIssueOutcomeKind.Issued,
                    TokenResponse: new SessionTokenResponse("Bearer", accessToken, expiresAt, grant.DeviceId));
            }

            return new SessionIssueOutcome(SessionIssueOutcomeKind.InvalidCredential);
        }
    }

    public bool TryValidateAccessToken(string? accessToken, out AuthenticatedSession? session)
    {
        session = null;
        if (string.IsNullOrWhiteSpace(accessToken))
            return false;

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string tokenHash = CryptoHelpers.Sha256Base64Url(accessToken);

        lock (_gate)
        {
            PruneExpiredLocked(now);
            if (!_tickets.TryGetValue(tokenHash, out AccessTicketRecord? ticket))
                return false;

            if (ticket.ExpiresAt <= now)
            {
                _tickets.Remove(tokenHash);
                return false;
            }

            if (!_grants.TryGetValue(ticket.DeviceId, out DeviceGrant? grant) || grant.Revoked)
            {
                _tickets.Remove(tokenHash);
                return false;
            }

            session = new AuthenticatedSession(ticket.DeviceId, ticket.TokenHash, ticket.ExpiresAt);
            return true;
        }
    }

    public bool IsSessionActive(string tokenHash)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_tickets.TryGetValue(tokenHash, out AccessTicketRecord? ticket))
                return false;

            if (ticket.ExpiresAt <= now)
            {
                _tickets.Remove(tokenHash);
                return false;
            }

            return _grants.TryGetValue(ticket.DeviceId, out DeviceGrant? grant) && !grant.Revoked;
        }
    }

    public bool TryRegisterConnection(string connectionId, AuthenticatedSession session, Action abort)
    {
        lock (_gate)
        {
            return _connections.TryRegister(
                connectionId,
                session.DeviceId,
                session.TokenHash,
                session.ExpiresAt,
                abort,
                () => IsSessionActiveLocked(session.TokenHash, _timeProvider.GetUtcNow()));
        }
    }

    public bool RevokeDevice(string deviceId, Action<bool>? onSpectrumInterestChanged = null)
    {
        IReadOnlyList<Action> toAbort;
        bool hasSpectrum;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        lock (_gate)
        {
            if (!_grants.TryGetValue(deviceId, out DeviceGrant? existing) || existing.Revoked)
                return false;

            DeviceGrant revokedGrant = existing with { Revoked = true, RevokedAt = now };
            var updated = new Dictionary<string, DeviceGrant>(_grants, StringComparer.Ordinal)
            {
                [deviceId] = revokedGrant
            };

            _grantStore.SaveAll(updated.Values.ToList());
            _grants[deviceId] = revokedGrant;

            var expiredKeys = _tickets
                .Where(kvp => string.Equals(kvp.Value.DeviceId, deviceId, StringComparison.Ordinal))
                .Select(kvp => kvp.Key)
                .ToList();
            foreach (string key in expiredKeys)
                _tickets.Remove(key);

            toAbort = _connections.RemoveConnectionsForDevice(deviceId, out hasSpectrum);
        }

        onSpectrumInterestChanged?.Invoke(hasSpectrum);
        foreach (Action abort in toAbort)
        {
            try { abort(); }
            catch { /* Best-effort connection abort */ }
        }

        StateChanged?.Invoke();
        return true;
    }

    public bool RenameDevice(string deviceId, string? newName)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || !CryptoHelpers.TryNormalizeDeviceName(newName, out string normalized))
            return false;

        lock (_gate)
        {
            if (!_grants.TryGetValue(deviceId, out DeviceGrant? existing) || existing.Revoked)
                return false;

            if (string.Equals(existing.DeviceName, normalized, StringComparison.Ordinal))
                return true;

            DeviceGrant renamed = existing with { DeviceName = normalized };
            var updated = new Dictionary<string, DeviceGrant>(_grants, StringComparer.Ordinal)
            {
                [deviceId] = renamed
            };

            _grantStore.SaveAll(updated.Values.ToList());
            _grants[deviceId] = renamed;
        }

        StateChanged?.Invoke();
        return true;
    }

    public int DisconnectDevice(string deviceId, Action<bool>? onSpectrumInterestChanged = null)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return 0;

        IReadOnlyList<Action> toAbort;
        bool hasSpectrum;
        lock (_gate)
        {
            toAbort = _connections.RemoveConnectionsForDevice(deviceId, out hasSpectrum);
        }

        if (toAbort.Count == 0)
            return 0;

        onSpectrumInterestChanged?.Invoke(hasSpectrum);
        foreach (Action abort in toAbort)
        {
            try { abort(); }
            catch { /* Best-effort connection abort */ }
        }

        StateChanged?.Invoke();
        return toAbort.Count;
    }

    public int SweepExpiredSessions(Action<bool>? onSpectrumInterestChanged = null)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyList<Action> toAbort;
        bool hasSpectrum;

        lock (_gate)
        {
            PruneExpiredLocked(now);
            toAbort = _connections.RemoveExpiredConnections(now, out hasSpectrum);
        }

        if (toAbort.Count > 0)
        {
            onSpectrumInterestChanged?.Invoke(hasSpectrum);
            foreach (Action abort in toAbort)
            {
                try { abort(); }
                catch { /* Best-effort connection abort */ }
            }

            StateChanged?.Invoke();
        }

        return toAbort.Count;
    }

    public string ResetHostIdentity(Action<bool>? onSpectrumInterestChanged = null)
    {
        IReadOnlyList<Action> toAbort;
        string newHostId;

        lock (_gate)
        {
            _activeInvite = null;
            _pendingClaim = null;
            _tickets.Clear();
            _grants.Clear();
            _grantStore.SaveAll(Array.Empty<DeviceGrant>());
            newHostId = _hostIdentityStore.ResetHostId();
            toAbort = _connections.RemoveAllConnections();
        }

        onSpectrumInterestChanged?.Invoke(false);
        foreach (Action abort in toAbort)
        {
            try { abort(); }
            catch { /* Best-effort connection abort */ }
        }

        StateChanged?.Invoke();
        return newHostId;
    }

    public void NotifyConnectionChanged()
    {
        StateChanged?.Invoke();
    }

    private bool IsSessionActiveLocked(string tokenHash, DateTimeOffset now)
    {
        if (!_tickets.TryGetValue(tokenHash, out AccessTicketRecord? ticket))
            return false;

        if (ticket.ExpiresAt <= now)
        {
            _tickets.Remove(tokenHash);
            return false;
        }

        return _grants.TryGetValue(ticket.DeviceId, out DeviceGrant? grant) && !grant.Revoked;
    }

    private void PruneExpiredLocked(DateTimeOffset now)
    {
        if (_activeInvite is not null && _activeInvite.ExpiresAt <= now)
            _activeInvite = null;

        if (_pendingClaim is not null && _pendingClaim.ExpiresAt <= now)
            _pendingClaim = null;

        if (_tickets.Count > 0)
        {
            List<string>? expired = null;
            foreach (KeyValuePair<string, AccessTicketRecord> pair in _tickets)
            {
                if (pair.Value.ExpiresAt <= now)
                {
                    expired ??= new List<string>();
                    expired.Add(pair.Key);
                }
            }

            if (expired is not null)
            {
                foreach (string key in expired)
                    _tickets.Remove(key);
            }
        }
    }
}
