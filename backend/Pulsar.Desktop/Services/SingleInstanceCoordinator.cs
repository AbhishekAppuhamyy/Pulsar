using System.Threading;

namespace Pulsar.Desktop.Services;

/// <summary>
/// Standard-user per-session single-instance coordinator.
/// Uses a local Mutex + EventWaitHandle so launching Pulsar while already running
/// activates the existing main window instead of starting duplicate providers or servers.
/// </summary>
public sealed class SingleInstanceCoordinator : IDisposable
{
    private const string MutexName = @"Local\Pulsar.Desktop.SingleInstance.V1";
    private const string ActivateEventName = @"Local\Pulsar.Desktop.ActivateWindow.V1";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _listenerThread;
    private bool _disposed;

    public bool IsPrimaryInstance { get; }

    private SingleInstanceCoordinator(Mutex mutex, EventWaitHandle activateEvent, bool isPrimary)
    {
        _mutex = mutex;
        _activateEvent = activateEvent;
        IsPrimaryInstance = isPrimary;
    }

    public static SingleInstanceCoordinator Acquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        return new SingleInstanceCoordinator(mutex, activateEvent, createdNew);
    }

    public void SignalExistingInstance()
    {
        try
        {
            _activateEvent.Set();
        }
        catch
        {
            // Best-effort activation signal.
        }
    }

    public void StartListening(Action onActivateRequested)
    {
        ArgumentNullException.ThrowIfNull(onActivateRequested);
        if (!IsPrimaryInstance || _listenerThread is not null)
            return;

        _listenerThread = new Thread(() =>
        {
            WaitHandle[] handles = [_activateEvent, _cts.Token.WaitHandle];
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    int index = WaitHandle.WaitAny(handles);
                    if (index == 0)
                        onActivateRequested();
                    else
                        break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "Pulsar.SingleInstanceListener"
        };
        _listenerThread.Start();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try { _cts.Cancel(); } catch { }
        try { _listenerThread?.Join(TimeSpan.FromMilliseconds(400)); } catch { }
        if (IsPrimaryInstance)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }

        _mutex.Dispose();
        _activateEvent.Dispose();
        _cts.Dispose();
    }
}
