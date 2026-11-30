using Microsoft.AspNetCore.SignalR;
using Pulsar.Core;

namespace Pulsar.Server;

public sealed class DashboardHub : Hub
{
    public const string SessionContextKey = "Pulsar.AuthenticatedSession";

    private readonly DeviceSecurityService _security;
    private readonly ConnectionRegistry _connections;
    private readonly IPulsarDataProvider _provider;
    private readonly MediaCommandCoordinator _commands;
    private readonly Lock _subscribeBoundary = new();

    public DashboardHub(
        DeviceSecurityService security,
        ConnectionRegistry connections,
        IPulsarDataProvider provider,
        MediaCommandCoordinator commands)
    {
        _security = security;
        _connections = connections;
        _provider = provider;
        _commands = commands;
    }

    public override Task OnConnectedAsync()
    {
        AuthenticatedSession? session = GetSession();
        if (session is null
            || !_security.TryRegisterConnection(Context.ConnectionId, session, Context.Abort))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        _security.NotifyConnectionChanged();
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (_connections.Unregister(Context.ConnectionId, out bool hasSpectrum))
        {
            _provider.SetSpectrumInterest(hasSpectrum);
            _security.NotifyConnectionChanged();
        }

        return base.OnDisconnectedAsync(exception);
    }

    public Snapshot Subscribe(SubscribeRequest? request)
    {
        AuthenticatedSession session = RequireActiveSession();
        bool wantsSpectrum = request?.Spectrum ?? false;

        Snapshot snapshot;
        bool hasSpectrum;
        lock (_subscribeBoundary)
        {
            if (!_security.IsSessionActive(session.TokenHash))
            {
                Context.Abort();
                throw new HubException(ApiErrorCode.InvalidCredential);
            }

            if (!_connections.TryUpdateSubscription(Context.ConnectionId, wantsSpectrum, out hasSpectrum))
            {
                Context.Abort();
                throw new HubException(ApiErrorCode.InvalidCredential);
            }

            snapshot = _provider.GetSnapshot();
        }

        _provider.SetSpectrumInterest(hasSpectrum);
        return snapshot;
    }

    public async Task<ControlMediaResult> ControlMedia(ControlMediaRequest? request)
    {
        AuthenticatedSession session = RequireActiveSession();

        ControlMediaResult result = await _commands.ExecuteAsync(
            session.DeviceId,
            request,
            () => _security.IsSessionActive(session.TokenHash),
            Context.ConnectionAborted).ConfigureAwait(false);

        if (!_security.IsSessionActive(session.TokenHash))
        {
            Context.Abort();
            throw new HubException(ApiErrorCode.InvalidCredential);
        }

        return result;
    }

    private AuthenticatedSession? GetSession()
    {
        return Context.GetHttpContext()?.Items[SessionContextKey] as AuthenticatedSession;
    }

    private AuthenticatedSession RequireActiveSession()
    {
        AuthenticatedSession? session = GetSession();
        if (session is null || !_security.IsSessionActive(session.TokenHash))
        {
            Context.Abort();
            throw new HubException(ApiErrorCode.InvalidCredential);
        }

        return session;
    }
}
