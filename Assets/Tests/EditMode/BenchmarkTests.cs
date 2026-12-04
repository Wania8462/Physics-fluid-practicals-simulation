using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

/// <summary>FrameStats and the CSV rows of the frame rate benchmarks</summary>
public class BenchmarkTests
{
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
