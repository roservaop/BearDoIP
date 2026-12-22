using System.IO;
using BearDoIP.Core;

namespace BearDoIP.Modules;

/// <summary>Per-run stage log (testare / comanda / stergere) under Documents\BearDoIP\inregistrari.</summary>
public sealed class StageLog : IDisposable
{
    private readonly StreamWriter? _w;

    public string Path { get; }

    public StageLog(string stage)
    {
        var name = $"log_{stage}_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
        Path = System.IO.Path.Combine(DataFiles.Recordings, name);
        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            _w = new StreamWriter(Path, true) { AutoFlush = true };
            _w.WriteLine($"# {stage} {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        }
        catch { _w = null; }
    }

    public void Write(string line)
    {
        try { _w?.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}"); } catch { }
    }

    public void Dispose()
    {
        try { _w?.WriteLine($"# sfârșit {DateTime.Now:yyyy-MM-dd HH:mm:ss}"); _w?.Dispose(); } catch { }
    }
}
