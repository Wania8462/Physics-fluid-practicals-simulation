using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

/// <summary>SimulationHistory on the CPU: when frames are recorded, how readbacks fill them, and moving between them</summary>
public class SimulationHistoryTests
{
    /// <summary>The default fake frame rate, 4 steps per recorded frame</summary>
    private const float Step = 1f / 120;

    private SimulationHistory history;

    [SetUp]
    public void CreateHistory() => history = new SimulationHistory();

    /// <summary>Records a frame with one readback and fills it straight away</summary>
    private SimulationHistory.Frame Record(float time)
    {
        SimulationHistory.Frame frame = history.BeginFrame(time, 1);
        Assert.IsTrue(history.FinishPart(frame, frame.id));
        return frame;
    }

    /// <summary>Records frames 1/30 s apart, from 0</summary>
    private void RecordFrames(int count)
    {
        for (int i = 0; i < count; i++)
            Record(i * SimulationHistory.Interval);
    }

    #region Recording
    /// <summary>Five seconds at 30 frames a second, counting both ends</summary>
    [Test]
    public void Capacity_FiveSecondsAtThirtyHertz()
    {
        Assert.AreEqual(151, SimulationHistory.Capacity);
    }

    /// <summary>At 120 steps a second every 4th step is recorded</summary>
    [Test]
    public void CaptureDue_EveryFourthStepAt120Hz()
    {
        int captured = 0;
        for (int step = 0; step < 120; step++)
        {
            float time = step * Step;
            if (history.CaptureDue(time))
            {
                Assert.AreEqual(0, step % 4, $"Recorded on step {step}");
                Record(time);
                captured++;
            }
        }

        Assert.AreEqual(30, captured);
    }

    /// <summary>Once enough readbacks are on their way, recording waits for them, then records on the next step</summary>
    [Test]
    public void CaptureDue_TooManyPending_WaitsThenRecords()
    {
        float time = 0;
        for (int i = 0; i < SimulationHistory.MaxPendingFrames; i++, time += SimulationHistory.Interval)
        {
            Assert.IsTrue(history.CaptureDue(time));
            history.BeginFrame(time, 1);
        }

        Assert.IsFalse(history.CaptureDue(time));

        SimulationHistory.Frame oldest = history[0];
        history.FinishPart(oldest, oldest.id);
        Assert.IsTrue(history.CaptureDue(time + Step));
    }

    /// <summary>A full history replaces its oldest frame</summary>
    [Test]
    public void BeginFrame_Full_ReplacesOldest()
    {
        RecordFrames(SimulationHistory.Capacity + 2);

        Assert.AreEqual(SimulationHistory.Capacity, history.Count);
        Assert.AreEqual(2 * SimulationHistory.Interval, history[0].time, 1e-5f);
        Assert.AreEqual((SimulationHistory.Capacity + 1) * SimulationHistory.Interval, history[history.Count - 1].time, 1e-4f);
    }

    /// <summary>A frame is only complete once all its readbacks arrive</summary>
    [Test]
    public void FinishPart_CompleteAfterEveryPart()
    {
        SimulationHistory.Frame frame = history.BeginFrame(0, 2);
        Assert.IsTrue(frame.Pending);

        history.FinishPart(frame, frame.id);
        Assert.IsFalse(frame.Complete);

        history.FinishPart(frame, frame.id);
        Assert.IsTrue(frame.Complete);
    }

    /// <summary>A readback for a frame whose slot has since been reused changes nothing</summary>
    [Test]
    public void FinishPart_StaleReadback_Ignored()
    {
        SimulationHistory.Frame frame = history.BeginFrame(0, 1);
        int staleId = frame.id;
        history.Clear();

        SimulationHistory.Frame reused = history.BeginFrame(1, 1);
        Assert.AreSame(frame, reused);
        Assert.IsFalse(history.FinishPart(reused, staleId));
        Assert.IsTrue(reused.Pending);
    }

    /// <summary>A failed readback leaves the frame out instead of waiting for it</summary>
    [Test]
    public void Fail_FrameSkipped()
    {
        Record(0);
        SimulationHistory.Frame failed = history.BeginFrame(SimulationHistory.Interval, 1);
        history.Fail(failed, failed.id);
        Record(2 * SimulationHistory.Interval);

        Assert.IsFalse(failed.Pending);
        Assert.AreEqual(0, history.Move(2, -1));
    }

    /// <summary>No frames are recorded while an earlier one is shown</summary>
    [Test]
    public void BeginFrame_WhileViewing_Throws()
    {
        RecordFrames(2);
        history.ViewIndex = 0;
        Assert.Throws<InvalidOperationException>(() => history.BeginFrame(1, 1));
    }

    /// <summary>A readback's data is copied, reusing the frame's array when it fits</summary>
    [Test]
    public void CopyInto_ReusesArrayOfSameLength()
    {
        NativeArray<uint2> data = new(3, Allocator.Temp);
        try
        {
            data[2] = new uint2(7, 8);
            uint2[] array = new uint2[3];

            Assert.AreSame(array, SimulationHistory.CopyInto(data, array));
            Assert.AreEqual(new uint2(7, 8), array[2]);
            Assert.AreEqual(3, SimulationHistory.CopyInto(data, new uint2[5]).Length);
        }
        finally
        {
            data.Dispose();
        }
    }

    /// <summary>Clearing forgets the frames and stops showing one</summary>
    [Test]
    public void Clear_ForgetsEverything()
    {
        RecordFrames(5);
        history.ViewIndex = 2;
        history.Direction = -1;
        history.Clear();

        Assert.AreEqual(0, history.Count);
        Assert.IsFalse(history.Viewing);
        Assert.AreEqual(0, history.Direction);
        Assert.IsTrue(history.CaptureDue(0));
    }
    #endregion

    #region Moving between frames
    /// <summary>Rewinding starts on the newest complete frame from before now, not one recorded this instant</summary>
    [Test]
    public void LatestBefore_SkipsFrameAtSameTimeAndIncomplete()
    {
        RecordFrames(3);
        float now = 3 * SimulationHistory.Interval;
        history.BeginFrame(now - SimulationHistory.Interval / 2, 1);
        Record(now);

        Assert.AreEqual(2, history.LatestBefore(now));
    }

    /// <summary>There's nothing to rewind to before anything is recorded</summary>
    [Test]
    public void LatestBefore_Empty_None()
    {
        Assert.AreEqual(-1, history.LatestBefore(10));
    }

    /// <summary>Moving back stops at the oldest frame</summary>
    [Test]
    public void Move_Back_StopsAtOldest()
    {
        RecordFrames(5);

        Assert.AreEqual(2, history.Move(3, -1));
        Assert.AreEqual(0, history.Move(3, -10));
        Assert.IsTrue(history.IsOldest(0));
        Assert.IsFalse(history.IsOldest(1));
    }

    /// <summary>Moving forward past the newest frame reaches the present</summary>
    [Test]
    public void Move_PastNewest_IsPresent()
    {
        RecordFrames(5);

        Assert.AreEqual(4, history.Move(3, 1));
        Assert.AreEqual(-1, history.Move(4, 1));
        Assert.AreEqual(-1, history.Move(1, 10));
    }

    /// <summary>Frames still waiting for readbacks are stepped over</summary>
    [Test]
    public void Move_SkipsIncomplete()
    {
        RecordFrames(2);
        history.BeginFrame(2 * SimulationHistory.Interval, 1);

        Assert.AreEqual(-1, history.Move(1, 1));
    }
    #endregion

    #region Playback
    /// <summary>Playback moves 30 frames for each real second</summary>
    [Test]
    public void FramesDue_ThirtyPerSecond()
    {
        int frames = 0;
        for (int i = 0; i < 60; i++)
            frames += history.FramesDue(1f / 60);

        Assert.AreEqual(30, frames, 1);
    }

    /// <summary>A long hitch moves only a few frames, instead of skipping far</summary>
    [Test]
    public void FramesDue_LongFrame_Capped()
    {
        Assert.AreEqual(3, history.FramesDue(1));
    }

    /// <summary>Resetting the clock drops a part-built frame</summary>
    [Test]
    public void ResetClock_StartsOnAWholeFrame()
    {
        history.FramesDue(0.9f / 30);
        history.ResetClock();
        Assert.AreEqual(0, history.FramesDue(0.5f / 30));
    }
    #endregion
}
