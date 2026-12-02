using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;
using static PlayModeHelpers;

/// <summary>The warning to lower the performance level when the frame rate stays low, in the buoyancy practical</summary>
public class FrameRateWarningTests
{
    private WindowManager windows;
    private Performace savedPerformance;

    [UnitySetUp]
    public IEnumerator LoadPractical()
    {
        savedPerformance = AppSettings.performace;
        yield return LoadScene("BuoyancyPractical");
        windows = Find<WindowManager>();
    }

    [TearDown]
    public void Restore() => AppSettings.performace = savedPerformance;

    /// <summary>Feeds the warning check steady frames, all in one real frame so the real frame times don't mix in</summary>
    private void Run(float framesPerSecond, float seconds)
    {
        for (float time = 0; time < seconds; time += 1 / framesPerSecond)
            windows.CheckFrameRate(1 / framesPerSecond);
    }

    private static bool Warned() => WarningText() == WindowManager.LowFrameRateMessage;

    /// <summary>A frame rate that stays low warns at the medium and high levels, which can still be lowered</summary>
    [UnityTest]
    public IEnumerator SlowAtMedium_Warns()
    {
        AppSettings.performace = Performace.Medium;
        Run(20, FrameRateMonitor.SlowSeconds + 2);
        Assert.IsTrue(Warned(), "No warning at the medium level");
        yield return null;
    }

    [UnityTest]
    public IEnumerator SlowAtHigh_Warns()
    {
        AppSettings.performace = Performace.High;
        Run(20, FrameRateMonitor.SlowSeconds + 2);
        Assert.IsTrue(Warned(), "No warning at the high level");
        yield return null;
    }

    /// <summary>At the lowest level there's nothing lower to suggest, so there's no warning</summary>
    [UnityTest]
    public IEnumerator SlowAtLow_NoWarning()
    {
        AppSettings.performace = Performace.Low;
        Run(20, FrameRateMonitor.SlowSeconds + 2);
        Assert.IsFalse(Warned(), "Warned to lower the performance level when it can't go lower");
        yield return null;
    }

    /// <summary>A smooth frame rate never warns</summary>
    [UnityTest]
    public IEnumerator Smooth_NoWarning()
    {
        AppSettings.performace = Performace.High;
        Run(60, 60);
        Assert.IsFalse(Warned());
        yield return null;
    }

    /// <summary>Once closed, the warning doesn't come back while the frame rate stays low</summary>
    [UnityTest]
    public IEnumerator Closed_StaysClosed()
    {
        AppSettings.performace = Performace.Medium;
        Run(20, FrameRateMonitor.SlowSeconds + 2);
        Assert.IsTrue(Warned());

        yield return Close(Windows(Warning));
        Run(20, 30);
        Assert.IsFalse(Warned(), "The warning came back");
    }
}
