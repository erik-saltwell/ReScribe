using System.Globalization;

namespace Spike17.WorkspaceLoading;

/// <summary>
/// Samples Linux /proc memory usage for the current process and all descendant processes
/// (such as Roslyn's out-of-process BuildHost) so peak RSS reflects real memory footprint.
/// </summary>
public sealed class ProcessMemorySampler : IDisposable
{
    private readonly int _rootPid = Environment.ProcessId;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _samplerThread;
    private long _maxMainRssKb;
    private long _maxChildRssKb;
    private long _maxCombinedRssKb;
    private int _maxChildCount;

    public ProcessMemorySampler()
    {
        _samplerThread = new Thread(SampleLoop)
        {
            IsBackground = true,
            Name = "ProcRssSampler"
        };
        _samplerThread.Start();
    }

    private void SampleLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            SampleOnce();
            try
            {
                Thread.Sleep(20);
            }
            catch (ThreadInterruptedException)
            {
                break;
            }
        }
        SampleOnce();
    }

    public void SampleOnce()
    {
        try
        {
            var selfHwm = ReadProcStatusKb(_rootPid, "VmHWM:");
            var selfRss = ReadProcStatusKb(_rootPid, "VmRSS:");
            var mainNow = Math.Max(selfHwm, selfRss);

            var children = FindDescendantPids(_rootPid);
            long childSum = 0;
            foreach (var childPid in children)
            {
                var cHwm = ReadProcStatusKb(childPid, "VmHWM:");
                var cRss = ReadProcStatusKb(childPid, "VmRSS:");
                childSum += Math.Max(cHwm, cRss);
            }

            long combined = selfRss + childSum;

            InterlockedMax(ref _maxMainRssKb, mainNow);
            InterlockedMax(ref _maxChildRssKb, childSum);
            InterlockedMax(ref _maxCombinedRssKb, Math.Max(combined, mainNow + childSum));
            InterlockedMax(ref _maxChildCount, children.Count);
        }
        catch
        {
            // Transient /proc races as child processes exit are expected.
        }
    }

    public MemoryStats StopAndCollect()
    {
        SampleOnce();
        _cts.Cancel();
        _samplerThread.Join(500);
        var finalHwm = ReadProcStatusKb(_rootPid, "VmHWM:");
        InterlockedMax(ref _maxMainRssKb, finalHwm);
        InterlockedMax(ref _maxCombinedRssKb, Math.Max(_maxMainRssKb, _maxCombinedRssKb));

        return new MemoryStats(
            MainPeakRssMb: Math.Round(_maxMainRssKb / 1024.0, 2),
            ChildPeakRssMb: Math.Round(_maxChildRssKb / 1024.0, 2),
            CombinedPeakRssMb: Math.Round(_maxCombinedRssKb / 1024.0, 2),
            MaxChildProcessCount: _maxChildCount);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private static List<int> FindDescendantPids(int rootPid)
    {
        var ppidMap = new Dictionary<int, List<int>>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            var name = Path.GetFileName(dir);
            if (!int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid))
                continue;

            var statPath = Path.Combine(dir, "stat");
            try
            {
                var text = File.ReadAllText(statPath);
                var rparen = text.LastIndexOf(')');
                if (rparen < 0 || rparen + 2 >= text.Length)
                    continue;
                var rest = text[(rparen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (rest.Length >= 2 && int.TryParse(rest[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ppid))
                {
                    if (!ppidMap.TryGetValue(ppid, out var list))
                    {
                        list = [];
                        ppidMap[ppid] = list;
                    }
                    list.Add(pid);
                }
            }
            catch
            {
                // Process exited
            }
        }

        var result = new List<int>();
        var queue = new Queue<int>();
        queue.Enqueue(rootPid);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (!ppidMap.TryGetValue(cur, out var kids))
                continue;
            foreach (var kid in kids)
            {
                result.Add(kid);
                queue.Enqueue(kid);
            }
        }
        return result;
    }

    private static long ReadProcStatusKb(int pid, string prefix)
    {
        try
        {
            foreach (var line in File.ReadLines($"/proc/{pid}/status"))
            {
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                {
                    var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb))
                        return kb;
                }
            }
        }
        catch
        {
            // Process exited
        }
        return 0;
    }

    private static void InterlockedMax(ref long location, long value)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref location);
            if (value <= current) return;
        } while (Interlocked.CompareExchange(ref location, value, current) != current);
    }

    private static void InterlockedMax(ref int location, int value)
    {
        int current;
        do
        {
            current = Volatile.Read(ref location);
            if (value <= current) return;
        } while (Interlocked.CompareExchange(ref location, value, current) != current);
    }
}
