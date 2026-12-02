using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>Waits for the fluid to settle, then times frames for a while and logs the result, to compare optimisations</summary>
public class PerformanceBenchmark : MonoBehaviour
{
    [SerializeField] private SimulationManager manager;
    [Tooltip("Seconds to wait before recording, so setup and the first splash don't count")]
    [SerializeField] private float warmupSeconds = 10;
    [Tooltip("Seconds of frames to record")]
    [SerializeField] private float recordSeconds = 30;

    private readonly List<float> frameTimes = new();
    private float startTime;
    private bool done;

    private void Start()
    {
        // Frames run as fast as they can, so frame time is the real cost
        QualitySettings.vSyncCount = 0;
        startTime = Time.unscaledTime;
        Debug.Log($"Benchmark: warming up for {warmupSeconds} s, then recording for {recordSeconds} s");
    }

    private void Update()
    {
        if (done) return;

        // SimulationManager caps the frame rate on setup and on inspector changes
        Application.targetFrameRate = -1;

        float elapsed = Time.unscaledTime - startTime;
        if (elapsed < warmupSeconds || manager.paused) return;

        frameTimes.Add(Time.unscaledDeltaTime * 1000);
        if (elapsed < warmupSeconds + recordSeconds) return;

        done = true;
        Debug.Log(Report());
    }

    /// <summary>Frame time statistics of the recorded frames</summary>
    private string Report()
    {
        FrameStats stats = FrameStats.Of(frameTimes);

        return $"Benchmark: {manager.numParticles} particles, {stats.count} frames over {recordSeconds} s on {SystemInfo.graphicsDeviceName}\n" +
               $"Frame time ms: mean {stats.mean:F2}, median {stats.median:F2}, 95th {stats.percentile95:F2}, 99th {stats.percentile99:F2}, max {stats.max:F2}\n" +
               $"FPS: mean {1000 / stats.mean:F1}, 99th percentile {1000 / stats.percentile99:F1}";
    }
}

/// <summary>Statistics of a set of frame times, for the benchmarks</summary>
internal readonly struct FrameStats
{
    public readonly int count;
    public readonly float mean, median, percentile95, percentile99, max;

    private FrameStats(float[] sorted)
    {
        count = sorted.Length;
        mean = sorted.Average();
        median = Percentile(sorted, 0.5f);
        percentile95 = Percentile(sorted, 0.95f);
        percentile99 = Percentile(sorted, 0.99f);
        max = sorted[^1];
    }

    /// <summary>Statistics of the frame times, in any order</summary>
    public static FrameStats Of(IEnumerable<float> frameTimes)
    {
        float[] sorted = frameTimes.OrderBy(time => time).ToArray();
        if (sorted.Length == 0)
            throw new System.InvalidOperationException("No frames were timed.");
        return new FrameStats(sorted);
    }

    /// <summary>The value that this fraction of the sorted values are below</summary>
    private static float Percentile(float[] sorted, float fraction) => sorted[Mathf.Min((int)(fraction * sorted.Length), sorted.Length - 1)];
}
