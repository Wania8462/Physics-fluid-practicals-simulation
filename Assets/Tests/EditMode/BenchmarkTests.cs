using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

/// <summary>Watcher and CallStats: the timers behind the benchmark logs. FrameStats and the CSV rows of the frame rate benchmarks</summary>
public class BenchmarkTests
{
    [SetUp]
    public void ClearTimings() => Watcher.Reset();

    [TearDown]
    public void ClearTimingsAfter() => Watcher.Reset();

    /// <summary>Each timed call is counted and the action runs</summary>
    [Test]
    public void ExecuteWithTimer_RecordsEveryCall()
    {
        int runs = 0;
        for (int i = 0; i < 3; i++)
            Watcher.ExecuteWithTimer("1. Step", () => runs++);

        Assert.AreEqual(3, runs);
        Assert.AreEqual(3, Watcher.Count);
        StringAssert.Contains("1. Step", Watcher.Log());
    }

    /// <summary>Blocks are logged in the order of the number their names start with</summary>
    [Test]
    public void Log_OrdersByLeadingNumber()
    {
        Watcher.ExecuteWithTimer("10. Late", () => { });
        Watcher.ExecuteWithTimer("2. Early", () => { });

        string log = Watcher.Log();
        Assert.Less(log.IndexOf("2. Early", StringComparison.Ordinal), log.IndexOf("10. Late", StringComparison.Ordinal));
    }

    /// <summary>An action that throws passes the exception on and isn't recorded</summary>
    [Test]
    public void ExecuteWithTimer_ActionThrows_PropagatesAndRecordsNothing()
    {
        Assert.Throws<InvalidOperationException>(() => Watcher.ExecuteWithTimer("1. Bad", () => throw new InvalidOperationException()));
        Assert.AreEqual("", Watcher.Log());
    }

    /// <summary>A null action is rejected</summary>
    [Test]
    public void ExecuteWithTimer_NullAction_Throws()
    {
        Assert.Catch(() => Watcher.ExecuteWithTimer("1. Null", null));
    }

    /// <summary>With nothing timed there's no first block to report</summary>
    [Test]
    public void Empty_CountAndTotal_Throw()
    {
        Assert.Throws<InvalidOperationException>(() => _ = Watcher.Count);
        Assert.Throws<InvalidOperationException>(() => Watcher.GetTotal());
        Assert.AreEqual("", Watcher.Log());
    }

    /// <summary>With two blocks, a name that doesn't start with a number can't be ordered</summary>
    [Test]
    public void Log_NameWithoutNumber_Throws()
    {
        Watcher.ExecuteWithTimer("1. Fine", () => { });
        Watcher.ExecuteWithTimer("No number", () => { });
        Assert.Throws<FormatException>(() => Watcher.Log());
    }

    /// <summary>The average is rounded down to whole ticks</summary>
    [Test]
    public void CallStats_Average_RoundsDown()
    {
        CallStats stats = new();
        stats.AddCall(1);
        stats.AddCall(2);

        Assert.AreEqual(1, stats.GetAverage());
        Assert.AreEqual(3, stats.GetSum());
        Assert.AreEqual(2, stats.Count);
    }

    /// <summary>Empty stats sum to 0 but have no average</summary>
    [Test]
    public void CallStats_Empty()
    {
        CallStats stats = new();
        Assert.AreEqual(0, stats.GetSum());
        Assert.Throws<InvalidOperationException>(() => stats.GetAverage());
    }

    #region Frame statistics
    /// <summary>Frame times of 1 to 30 ms, given in any order. The percentile of p is the value at index p × 30, rounded down</summary>
    [Test]
    public void FrameStats_OneToThirty()
    {
        FrameStats stats = FrameStats.Of(Enumerable.Range(1, 30).Reverse().Select(ms => (float)ms));

        Assert.AreEqual(30, stats.count);
        Assert.AreEqual(15.5f, stats.mean, 1e-4f);
        Assert.AreEqual(16, stats.median);
        Assert.AreEqual(29, stats.percentile95);
        Assert.AreEqual(30, stats.percentile99);
        Assert.AreEqual(30, stats.max);
    }

    /// <summary>A single frame is every statistic</summary>
    [Test]
    public void FrameStats_OneFrame()
    {
        FrameStats stats = FrameStats.Of(new[] { 7f });
        Assert.AreEqual(1, stats.count);
        foreach (float value in new[] { stats.mean, stats.median, stats.percentile95, stats.percentile99, stats.max })
            Assert.AreEqual(7, value);
    }

    /// <summary>No frames have no statistics, and null isn't a list of frames</summary>
    [Test]
    public void FrameStats_EmptyOrNull_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => FrameStats.Of(new float[0]));
        Assert.Catch(() => FrameStats.Of(null));
    }

    /// <summary>Particle counts are shortened to k and M, switching at a thousand and a million</summary>
    [TestCase(0, "0")]
    [TestCase(999, "999")]
    [TestCase(1_000, "1k")]
    [TestCase(1_500, "1.5k")]
    [TestCase(25_000, "25k")]
    [TestCase(999_999, "1M")]
    [TestCase(1_000_000, "1M")]
    [TestCase(2_500_000, "2.5M")]
    public void ShortCount(int count, string expected)
    {
        Assert.AreEqual(expected, ParticleCountBenchmark.ShortCount(count));
    }

    /// <summary>A CSV row always has dots for decimals, even where the machine's culture uses commas</summary>
    [Test]
    public void Row_UsesDotsWhateverTheCulture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            string row = ParticleCountBenchmark.Row("GPU", 25_000, FrameStats.Of(new[] { 10f, 20f }));
            Assert.AreEqual("GPU,25k,15,20,20,20,20,66.667\n", row);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
    #endregion
}
