using System.Diagnostics;

namespace Axentra.Core;

public sealed record ProcessSample(int Id, string Name, long MemoryBytes, double? CpuPercent, bool IsProtected);

public sealed class ProcessService
{
    // Cerrar cualquiera de estos apaga la sesión, el equipo o la protección antivirus.
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost", "explorer", "sihost", "conhost", "MsMpEng", "Axentra",
    };

    private Dictionary<int, TimeSpan> _previous = [];
    private long _stamp;

    public static bool IsCritical(string name) => Critical.Contains(name);

    public IReadOnlyList<ProcessSample> Sample()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = _stamp == 0 ? 0 : Stopwatch.GetElapsedTime(_stamp, now).TotalMilliseconds * Environment.ProcessorCount;
        _stamp = now;
        var times = new Dictionary<int, TimeSpan>();
        var samples = new List<ProcessSample>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id is 0) continue;
                    double? cpu = null;
                    try
                    {
                        var time = process.TotalProcessorTime;
                        times[process.Id] = time;
                        if (elapsed > 0 && _previous.TryGetValue(process.Id, out var before))
                            cpu = Math.Clamp(100 * (time - before).TotalMilliseconds / elapsed, 0, 100);
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or NotSupportedException) { }
                    samples.Add(new(process.Id, process.ProcessName, process.WorkingSet64, cpu, IsCritical(process.ProcessName)));
                }
                catch (InvalidOperationException) { } // terminó mientras se leía
            }
        }
        _previous = times;
        return samples;
    }

    public static void End(ProcessSample sample)
    {
        using var process = Process.GetProcessById(sample.Id);
        // El número puede haber pasado a otro programa desde que se pintó la lista.
        if (process.ProcessName != sample.Name || IsCritical(process.ProcessName))
            throw new InvalidOperationException("Ese proceso ya no existe o está protegido.");
        process.Kill();
        process.WaitForExit(3000);
    }
}
