using System.Collections;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using static PlayModeHelpers;

/// <summary>Rewinding in the buoyancy practical, run for real: earlier frames are shown, nothing in the tank can be changed, and playing on puts the present back</summary>
public class RewindTests
{
    private WindowManager windows;
    private SimulationAPI api;
    private SimulationManager manager;

    [UnitySetUp]
    public IEnumerator LoadPractical()
    {
        yield return LoadScene("BuoyancyPractical");
        windows = Find<WindowManager>();
        api = Find<SimulationAPI>();
        manager = Find<SimulationManager>();
    }

    /// <summary>Runs for this many sim seconds, then pauses and waits for the last readbacks</summary>
    private IEnumerator RecordAndPause(float seconds)
    {
        float until = api.GetSimulationTime() + seconds;
        yield return WaitUntil(() => api.GetSimulationTime() >= until, "The simulation didn't run");
        api.SetPaused(true);
        yield return Frames(10);
    }

    /// <summary>Sum of the particle positions, which doesn't change when the grid reorders them</summary>
    private double3 PositionSum()
    {
        double3 sum = 0;
        foreach (float4 position in manager.Buffers["Positions"].Read<float4>())
            sum += (double3)position.xyz;
        return sum;
    }

    /// <summary>Left steps back a frame at a time, and stepping forward past the newest puts the present back exactly</summary>
    [UnityTest]
    public IEnumerator StepBack_ThenForward_PresentPutBack()
    {
        yield return RecordAndPause(1);
        float present = api.GetSimulationTime();
        double3 sum = PositionSum();

        manager.StepHistory(-1);
        Assert.IsTrue(api.IsViewingHistory());
        float first = api.GetSimulationTime();
        Assert.Less(first, present);
        Assert.LessOrEqual(present - first, 2 * SimulationHistory.Interval, "Didn't start on the newest earlier frame");

        manager.StepHistory(-1);
        Assert.Less(api.GetSimulationTime(), first);
        Assert.AreNotEqual(sum, PositionSum(), "The particles didn't move back");

        manager.StepHistory(1000);
        Assert.IsFalse(api.IsViewingHistory());
        Assert.IsTrue(manager.paused, "Stepping to the present should stay paused");
        Assert.AreEqual(present, api.GetSimulationTime());

        double3 restored = PositionSum();
        Assert.AreEqual(sum.x, restored.x, 1e-2);
        Assert.AreEqual(sum.y, restored.y, 1e-2);
        Assert.AreEqual(sum.z, restored.z, 1e-2);
    }

    /// <summary>B plays backwards, and resuming plays forward to the present, then carries on simulating</summary>
    [UnityTest]
    public IEnumerator Rewind_ThenResume_CarriesOn()
    {
        yield return RecordAndPause(1);
        float present = api.GetSimulationTime();

        manager.ToggleRewind();
        yield return new WaitForSecondsRealtime(0.3f);
        Assert.IsTrue(api.IsViewingHistory());
        Assert.Less(api.GetSimulationTime(), present - 3 * SimulationHistory.Interval, "Didn't play backwards");

        api.SetPaused(false);
        yield return WaitUntil(() => !api.IsViewingHistory(), "Playback never reached the present");
        Assert.IsFalse(manager.paused);

        yield return Frames(5);
        Assert.Greater(api.GetSimulationTime(), present, "The simulation didn't carry on");
    }

    /// <summary>Rewinding holds on the oldest frame instead of going round</summary>
    [UnityTest]
    public IEnumerator Rewind_HoldsOnOldest()
    {
        yield return RecordAndPause(0.3f);

        manager.ToggleRewind();
        yield return new WaitForSecondsRealtime(1);
        float oldest = api.GetSimulationTime();
        yield return Frames(10);

        Assert.IsTrue(api.IsViewingHistory());
        Assert.AreEqual(oldest, api.GetSimulationTime());
    }

    /// <summary>Nothing can be spawned while rewound, and fields that change the simulation are locked until the present</summary>
    [UnityTest]
    public IEnumerator Rewound_SpawningBlocked_FieldsLocked()
    {
        windows.CreateGravityWindow();
        yield return RecordAndPause(0.5f);
        Window gravity = Windows("Gravity properties")[0];
        int bodies = BodyCount(api);

        manager.StepHistory(-1);
        yield return null;

        windows.CreateObjectWindow();
        windows.CreateScaleWindow();
        Assert.AreEqual(bodies, BodyCount(api), "A body was added while rewound");
        Assert.AreEqual(WindowManager.RewoundMessage, WarningText());
        Assert.IsFalse(gravity.IsFieldInteractable(0), "Gravity can still be edited");
        Assert.IsFalse(FieldOf(gravity, 0).GetComponent<CanvasGroup>().interactable);

        manager.StepHistory(1000);
        yield return null;
        Assert.IsTrue(gravity.IsFieldInteractable(0), "Gravity stayed locked in the present");
    }

    /// <summary>Removing a body while rewound goes back to the present first, as the frames are of the old bodies</summary>
    [UnityTest]
    public IEnumerator Rewound_BodyRemoved_BackToPresent()
    {
        windows.CreateObjectWindow();
        yield return RecordAndPause(0.5f);
        float present = api.GetSimulationTime();

        manager.StepHistory(-1);
        yield return Close(Windows("New object")[0]);

        Assert.IsFalse(api.IsViewingHistory());
        Assert.AreEqual(present, api.GetSimulationTime());

        manager.StepHistory(-1);
        Assert.IsFalse(api.IsViewingHistory(), "Frames of the removed body were kept");
    }
}
