using BearDoIP.Transport;
using BearDoIP.Uds;

namespace BearDoIP.Core;

public enum TransportKind { DoIP, J2534, Stm32Cdc }

/// <summary>
/// One open connection to the vehicle. All bus traffic goes through <see cref="RunAsync{T}"/>,
/// which serialises access (scan, live data, procedures and the console never collide) and
/// runs the blocking transport work off the UI thread.
/// </summary>
public sealed class DiagSession : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _disposed;

    public IUdsTransport Transport { get; }
    public UdsClient Uds { get; }
    public TransportKind Kind { get; }
    public bool Is29 { get; }
    public TraceBuffer Traffic { get; } = new();

    public DiagSession(IUdsTransport transport, TransportKind kind, bool is29)
    {
        Transport = transport;
        Kind = kind;
        Is29 = is29;
        Uds = new UdsClient(transport) { Is29Default = is29 };
        Uds.Traffic += (tx, target, data) => Traffic.Add(tx, target, data);
    }

    public bool IsBusy => _lock.CurrentCount == 0;

    public async Task<T> RunAsync<T>(Func<UdsClient, T> work, CancellationToken ct = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DiagSession), "Sesiunea a fost închisă.");
        await _lock.WaitAsync(ct);
        try
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DiagSession), "Sesiunea a fost închisă.");
            return await Task.Run(() => work(Uds));
        }
        finally { _lock.Release(); }
    }

    public Task RunAsync(Action<UdsClient> work, CancellationToken ct = default) =>
        RunAsync<bool>(u => { work(u); return true; }, ct);

    /// <summary>Runs only if the bus is free right now (used for background polling like battery voltage).</summary>
    public async Task<(bool Ran, T? Value)> TryRunAsync<T>(Func<UdsClient, T> work)
    {
        if (_disposed || !await _lock.WaitAsync(0)) return (false, default);
        try { return (true, await Task.Run(() => work(Uds))); }
        finally { _lock.Release(); }
    }

    /// <summary>Waits for the running operation (max 5 s), then closes the adapter.</summary>
    public async Task CloseAsync()
    {
        if (_disposed) return;
        var got = await _lock.WaitAsync(5000);
        _disposed = true;
        try { Transport.Dispose(); } catch { }
        if (got) _lock.Release();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { Transport.Dispose(); } catch { }
    }
}

/// <summary>Ring buffer of every UDS frame sent/received (consola expert + export).</summary>
public sealed class TraceBuffer
{
    private readonly object _gate = new();
    private readonly LinkedList<string> _lines = new();
    public int Max { get; set; } = 20000;
    public event Action<string>? LineAdded;

    public void Add(bool tx, int target, byte[] data)
    {
        var body = data.Length == 0 ? (tx ? "(gol)" : "(fără răspuns)") : HexUtil.Of(data);
        var line = $"{DateTime.Now:HH:mm:ss.fff}  {(tx ? "TX" : "RX")}  [{target:X}]  {body}";
        lock (_gate)
        {
            _lines.AddLast(line);
            while (_lines.Count > Max) _lines.RemoveFirst();
        }
        LineAdded?.Invoke(line);
    }

    public string[] Snapshot()
    {
        lock (_gate) return _lines.ToArray();
    }
}
