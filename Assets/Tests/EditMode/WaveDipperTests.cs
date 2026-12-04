using System;
using NUnit.Framework;
using Unity.Mathematics;

/// <summary>The wave dipper's stroke, set through SimulationAPI: cut to fit the bar's height and to keep its acceleration under half of gravity</summary>
public class WaveDipperTests
{
    /// <summary>The default bar: 15 half height less half its 6 clearance leaves a stroke of 12 sim units</summary>
    private const float HeightLimit = 12;
    /// <summary>Sim units per metre</summary>
    private const float LengthScale = 200;
    /// <summary>Earth's gravity is 20 sim units, and the bar may accelerate at half of it</summary>
    private const float MaxAcceleration = 0.5f * 20;

    private SimulationRig rig;
    private SimulationAPI api;
    private WaveDipper dipper;

    [SetUp]
    public void CreateDipper()
    {
        rig = new SimulationRig();
        api = rig.api;
        dipper = rig.manager.gameObject.AddComponent<WaveDipper>();
        api.SetGravity(9.81f);
    }

    [TearDown]
    public void DestroyRig() => rig.Dispose();

    /// <summary>The stroke the bar is easing towards, in sim units</summary>
    private float Target() => dipper.TargetAmplitude(rig.manager.settings.gravity);

    private static float Omega(float frequency) => 2 * math.PI * frequency;

    #region Normal
    /// <summary>Switched off, the bar eases to rest</summary>
    [Test]
    public void Off_NoStroke()
    {
        api.SetDipper(false, 0.15f, 0.03f);
        Assert.AreEqual(0, Target());
    }

    /// <summary>A small stroke at a low frequency is kept as asked, converted to sim units</summary>
    [Test]
    public void SmallSlowStroke_KeptAsAsked()
    {
        api.SetDipper(true, 0.05f, 0.03f);
        Assert.AreEqual(0.03f * LengthScale, Target(), 1e-4f);
    }
    #endregion

    #region Boundary
    /// <summary>A stroke exactly the bar's height is kept, a bigger one is cut to it</summary>
    [TestCase(0.06f)]
    [TestCase(0.1f)]
    [TestCase(10)]
    public void BigSlowStroke_CutToBarHeight(float amplitude)
    {
        api.SetDipper(true, 0.05f, amplitude);
        Assert.AreEqual(HeightLimit, Target(), 1e-4f);
    }

    /// <summary>At the UI's top frequency the stroke is cut so the bar's peak acceleration is exactly half of gravity</summary>
    [Test]
    public void FastStroke_CutToAccelerationLimit()
    {
        api.SetDipper(true, 0.25f, 0.06f);
        float stroke = Target();

        Assert.Less(stroke, HeightLimit, "The stroke was only cut to the bar's height");
        Assert.AreEqual(MaxAcceleration, stroke * Omega(0.25f) * Omega(0.25f), 1e-3f);
    }

    /// <summary>Gravity pointing up limits the bar the same as gravity pointing down</summary>
    [Test]
    public void UpwardGravity_SameLimit()
    {
        api.SetDipper(true, 0.25f, 0.06f);
        float down = dipper.TargetAmplitude(-20);
        Assert.AreEqual(down, dipper.TargetAmplitude(20));
    }

    /// <summary>At 0 Hz the bar doesn't accelerate, so only its height limits the stroke, even with no gravity</summary>
    [TestCase(9.81f)]
    [TestCase(0)]
    public void ZeroFrequency_OnlyHeightLimit(float gravity)
    {
        api.SetGravity(gravity);
        api.SetDipper(true, 0, 1);
        Assert.AreEqual(HeightLimit, Target(), 1e-4f);
    }

    /// <summary>With no gravity a moving bar may not accelerate at all, so it stays still</summary>
    [Test]
    public void NoGravity_Moving_NoStroke()
    {
        api.SetGravity(0);
        api.SetDipper(true, 0.15f, 0.03f);
        Assert.AreEqual(0, Target());
    }

    /// <summary>A stroke of 0 stays still</summary>
    [Test]
    public void ZeroAmplitude_NoStroke()
    {
        api.SetDipper(true, 0.15f, 0);
        Assert.AreEqual(0, Target());
    }
    #endregion

    #region Erroneous
    /// <summary>A negative or not a real number frequency or amplitude is rejected</summary>
    [TestCase(-0.1f, 0.03f, "frequency")]
    [TestCase(float.NaN, 0.03f, "frequency")]
    [TestCase(float.PositiveInfinity, 0.03f, "frequency")]
    [TestCase(0.15f, -0.01f, "amplitude")]
    [TestCase(0.15f, float.NaN, "amplitude")]
    [TestCase(0.15f, float.PositiveInfinity, "amplitude")]
    public void BadValues_Throw(float frequency, float amplitude, string param)
    {
        api.SetDipper(true, 0.05f, 0.03f);
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => api.SetDipper(true, frequency, amplitude));
        Assert.AreEqual(param, error.ParamName);
        Assert.AreEqual(0.03f * LengthScale, Target(), 1e-4f, "A rejected setting changed the stroke");
    }
    #endregion
}
