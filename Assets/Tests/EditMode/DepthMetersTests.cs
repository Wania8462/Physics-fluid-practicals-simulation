using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

/// <summary>DepthMeters on the CPU: the depth from the particles in a meter's column, and the history of readings. Particles are fed in as a GPU readback would</summary>
public class DepthMetersTests
{
    /// <summary>The rig's particle spacing is 2, so a column reaches 3 spacings = 6 either side of its meter</summary>
    private const float HalfWidth = 6;
    /// <summary>Height each particle at the middle of a column adds: its volume, 2³, over the column's 6² floor</summary>
    private const float HeightPerParticle = 8f / 36;

    private SimulationRig rig;
    private DepthMeters meters;

    [SetUp]
    public void CreateMeters()
    {
        rig = new SimulationRig();
        Assert.AreEqual(2, rig.manager.Spacing, "The constants above assume a spacing of 2");
        meters = new DepthMeters(rig.manager);
    }

    [TearDown]
    public void DestroyRig() => rig.Dispose();

    /// <summary>A particle's weight in a column, as ColumnWeight in FluidMath3D.hlsl gives it</summary>
    private static float ColumnWeight(float2 offset)
    {
        float2 weight = math.saturate(1 - math.abs(offset) / HalfWidth);
        return weight.x * weight.y;
    }

    /// <summary>Feeds the meters the column sums these particles give, recording the sample at this time when asked</summary>
    private void Sample(float time, bool record, params float3[] particles)
    {
        NativeArray<float> sums = new(DepthMeters.MaxMeters, Allocator.Temp);
        try
        {
            for (int m = 0; m < DepthMeters.MaxMeters; m++)
            {
                if (!meters.Has(m)) continue;

                float3 centre = meters.Position(m);
                foreach (float3 particle in particles)
                    sums[m] += ColumnWeight(particle.xz - centre.xz);
            }

            meters.FinishSample(sums, record, time);
        }
        finally
        {
            sums.Dispose();
        }
    }

    /// <summary>This many particles at the middle of the column of a meter at x, z</summary>
    private static float3[] AtMiddle(int count, float x = 0, float z = 0)
    {
        float3[] particles = new float3[count];
        for (int i = 0; i < count; i++)
            particles[i] = new float3(x, -50 + i, z);
        return particles;
    }

    #region Depth
    /// <summary>Particles at the middle of the column count fully, whatever their height</summary>
    [Test]
    public void Depth_ParticlesAtMiddle_CountFully()
    {
        meters.Add(0);
        Sample(0, false, AtMiddle(9));
        Assert.AreEqual(9 * HeightPerParticle, meters.Depth(0), 1e-5f);
    }

    /// <summary>A particle counts less the further it is from the middle: half way out along one axis counts half, along both a quarter</summary>
    [TestCase(3, 0, 0.5f)]
    [TestCase(0, -3, 0.5f)]
    [TestCase(3, 3, 0.25f)]
    public void Depth_ParticleOffMiddle_CountsLess(float x, float z, float weight)
    {
        meters.Add(0);
        Sample(0, false, new float3(x, 0, z));
        Assert.AreEqual(weight * HeightPerParticle, meters.Depth(0), 1e-5f);
    }

    /// <summary>Particles on the column's edge or past it don't count</summary>
    [Test]
    public void Depth_AtOrPastColumnEdge_Ignored()
    {
        meters.Add(0);
        Sample(0, false, new float3(HalfWidth, 0, 0), new float3(0, 0, -HalfWidth), new float3(50, 0, 0));
        Assert.AreEqual(0, meters.Depth(0));
    }

    /// <summary>With no particles at all the depth is 0</summary>
    [Test]
    public void Depth_NoParticles_Zero()
    {
        meters.Add(0);
        Sample(0, false);
        Assert.AreEqual(0, meters.Depth(0));
    }

    /// <summary>Each meter only counts the particles in its own column</summary>
    [Test]
    public void Depth_EachMeterCountsItsOwnColumn()
    {
        meters.Add(0);
        meters.Add(1);
        meters.Move(1, 30, 0);

        float3[] particles = new float3[3];
        AtMiddle(2).CopyTo(particles, 0);
        particles[2] = new float3(30, 0, 0);
        Sample(0, false, particles);

        Assert.AreEqual(2 * HeightPerParticle, meters.Depth(0), 1e-5f);
        Assert.AreEqual(1 * HeightPerParticle, meters.Depth(1), 1e-5f);
    }

    /// <summary>Every sample counts as a new reading</summary>
    [Test]
    public void Revision_GoesUpEachSample()
    {
        meters.Add(0);
        int before = meters.Revision;
        Sample(0, false);
        Sample(0.1f, true);
        Assert.AreEqual(before + 2, meters.Revision);
    }

    /// <summary>A meter that isn't out, or is out of range, can't be read</summary>
    [Test]
    public void Depth_MissingOrOutOfRange_Throws()
    {
        Assert.Throws<ArgumentException>(() => meters.Depth(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => meters.Depth(DepthMeters.MaxMeters));
    }
    #endregion

    #region History
    /// <summary>Records a sample each second from 0 to last, with the depth equal to the time in particles</summary>
    private void RecordEachSecond(int last)
    {
        for (int time = 0; time <= last; time++)
            Sample(time, true, AtMiddle(time));
    }

    /// <summary>A sample that isn't recorded changes the depth but not the history</summary>
    [Test]
    public void History_SampleNotRecorded_Empty()
    {
        meters.Add(0);
        Sample(0, false, AtMiddle(3));
        Assert.AreEqual(0, meters.History(0, 10).Length);
        Assert.AreEqual(3 * HeightPerParticle, meters.Depth(0), 1e-5f);
    }

    /// <summary>The last 2 seconds hold the samples from 2 s before the newest, which counts, up to the newest</summary>
    [Test]
    public void History_LastTwoSeconds()
    {
        meters.Add(0);
        RecordEachSecond(4);

        Vector2[] history = meters.History(0, 2);
        Assert.AreEqual(3, history.Length);
        for (int i = 0; i < 3; i++)
        {
            Assert.AreEqual(i - 2, history[i].x, 1e-5f, "Times are seconds before the newest sample");
            Assert.AreEqual((i + 2) * HeightPerParticle, history[i].y, 1e-5f);
        }
    }

    /// <summary>A span of 0 is just the newest sample</summary>
    [Test]
    public void History_ZeroSeconds_OnlyNewest()
    {
        meters.Add(0);
        RecordEachSecond(4);

        Vector2[] history = meters.History(0, 0);
        Assert.AreEqual(1, history.Length);
        Assert.AreEqual(0, history[0].x);
        Assert.AreEqual(4 * HeightPerParticle, history[0].y, 1e-5f);
    }

    /// <summary>A span longer than the history gives all of it</summary>
    [Test]
    public void History_LongerThanRecorded_All()
    {
        meters.Add(0);
        RecordEachSecond(4);
        Assert.AreEqual(5, meters.History(0, 1000).Length);
    }

    /// <summary>A negative or not a number span is rejected</summary>
    [TestCase(-0.001f)]
    [TestCase(float.NaN)]
    public void History_BadSeconds_Throws(float seconds)
    {
        meters.Add(0);
        RecordEachSecond(1);
        Assert.Throws<ArgumentOutOfRangeException>(() => meters.History(0, seconds));
    }

    /// <summary>Samples more than MaxHistory seconds older than the newest are dropped</summary>
    [Test]
    public void History_OlderThanMaxHistory_Dropped()
    {
        meters.Add(0);
        Sample(0, true);
        Sample(30, true);
        Sample(DepthMeters.MaxHistory + 1, true);

        Vector2[] history = meters.History(0, 1000);
        Assert.AreEqual(2, history.Length);
        Assert.AreEqual(-(DepthMeters.MaxHistory + 1 - 30), history[0].x, 1e-4f);
    }

    /// <summary>A sample exactly MaxHistory seconds old is still kept</summary>
    [Test]
    public void History_ExactlyMaxHistoryOld_Kept()
    {
        meters.Add(0);
        Sample(0, true);
        Sample(DepthMeters.MaxHistory, true);
        Assert.AreEqual(2, meters.History(0, 1000).Length);
    }

    /// <summary>Adding a meter again starts its history afresh</summary>
    [Test]
    public void History_AddedAgain_Cleared()
    {
        meters.Add(0);
        RecordEachSecond(2);
        meters.Add(0);
        Assert.AreEqual(0, meters.History(0, 1000).Length);
    }
    #endregion
}
