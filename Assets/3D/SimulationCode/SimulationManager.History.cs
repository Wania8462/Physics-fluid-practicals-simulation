using System;
using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// Rewinding: the last few seconds are recorded as they're simulated, and can be played back but not simulated from.
/// While an earlier frame is shown, the present is kept aside and put back when playback reaches it
/// </summary>
public partial class SimulationManager
{
    private readonly SimulationHistory history = new();

    /// <summary>The present, kept while earlier frames are shown</summary>
    private float liveTime;
    private RigidBodyState3D[] liveBodyStates;
    private float4[] liveBodyForces, liveScaleForces;

    /// <summary>Raised when an earlier frame, or the present again, is put in the buffers, so readings can be taken again</summary>
    public event Action HistoryFrameShown;

    /// <summary>Whether an earlier frame is shown. It can be watched and measured, but not changed</summary>
    public bool ViewingHistory => history.Viewing;

    /// <summary>Pauses or resumes. Resuming while rewound plays forward to the present, then carries on simulating</summary>
    internal void SetPaused(bool pause)
    {
        paused = pause;
        if (!history.Viewing) return;

        history.Direction = pause ? 0 : 1;
        history.ResetClock();
    }

    /// <summary>Plays backwards from the present or the frame shown. Pressing it again while rewinding holds the frame</summary>
    internal void ToggleRewind()
    {
        if (history.Viewing && history.Direction < 0)
        {
            history.Direction = 0;
            return;
        }

        if (!history.Viewing && !EnterHistory())
            return;

        paused = true;
        history.Direction = -1;
        history.ResetClock();
    }

    /// <summary>Moves this many recorded frames and holds there. Past the newest frame is the present, which stays paused</summary>
    /// <param name="frames">Negative goes back</param>
    internal void StepHistory(int frames)
    {
        if (!history.Viewing)
        {
            // Going back from the present shows the newest earlier frame, which is the first step
            if (frames < 0 && EnterHistory())
                paused = true;
            return;
        }

        paused = true;
        history.Direction = 0;
        GoToFrame(history.Move(history.ViewIndex, frames));
    }

    /// <summary>B rewinds, the arrows step one frame. Right in the present is left to step the simulation</summary>
    /// <returns>Whether a key was used</returns>
    private bool HistoryKeys()
    {
        if (Input.GetKeyDown(KeyCode.B))
        {
            ToggleRewind();
            return true;
        }

        if (Input.GetKeyDown(KeyCode.LeftArrow))
        {
            StepHistory(-1);
            return true;
        }

        if (Input.GetKeyDown(KeyCode.RightArrow) && history.Viewing)
        {
            StepHistory(1);
            return true;
        }

        return false;
    }

    /// <summary>Moves playback on by the frames due at SimulationHistory.FramesPerSecond</summary>
    /// <param name="deltaTime">Real seconds since the last frame</param>
    private void PlayHistory(float deltaTime)
    {
        if (history.Direction == 0) return;

        int frames = history.FramesDue(deltaTime);
        if (frames == 0) return;

        int target = history.Move(history.ViewIndex, frames * history.Direction);
        if (target < 0)
        {
            // Caught up, so the simulation carries on from the present
            ReturnToPresent();
            paused = false;
            return;
        }

        GoToFrame(target);

        // Holds at the oldest frame, as there's nothing further back
        if (history.Direction < 0 && history.IsOldest(target))
            history.Direction = 0;
    }

    /// <summary>Shows a recorded frame, or the present for -1</summary>
    private void GoToFrame(int index)
    {
        if (index < 0)
            ReturnToPresent();
        else if (index != history.ViewIndex)
            ShowFrame(index);
    }

    /// <summary>Keeps the present aside and shows the newest frame from before it</summary>
    /// <returns>False if nothing has been recorded yet</returns>
    private bool EnterHistory()
    {
        int first = history.LatestBefore(SimulationTime);
        if (first < 0 || numParticles == 0)
            return false;

        liveTime = SimulationTime;
        Dispatch("SaveLiveState", threadGroups);

        // Only a few bodies, so a stalling read once is fine
        if (numBodies > 0)
        {
            liveBodyStates = Buffers["BodyStates"].Read<RigidBodyState3D>();
            liveBodyForces = Buffers["SmoothedBodyForces"].Read<float4>();
            liveScaleForces = Buffers["BodyScaleForces"].Read<float4>();
        }

        ShowFrame(first);
        return true;
    }

    /// <summary>Puts a recorded frame in the buffers the renderers and the readings use</summary>
    private void ShowFrame(int index)
    {
        SimulationHistory.Frame frame = history[index];
        history.ViewIndex = index;
        SimulationTime = frame.time;

        Buffers["PackedPositions"].SetData(frame.positions);
        Dispatch("UnpackPositions", threadGroups);

        if (numBodies > 0 && frame.bodyStates != null)
            ShowBodies(frame.bodyStates, frame.bodyForces, frame.scaleForces);

        // The submerged reading finds fluid through the grid
        BuildGrid();
        HistoryFrameShown?.Invoke();
    }

    /// <summary>Puts back the present, which was kept aside when the first earlier frame was shown</summary>
    private void ReturnToPresent()
    {
        if (!history.Viewing) return;

        history.ViewIndex = -1;
        history.Direction = 0;
        SimulationTime = liveTime;

        Dispatch("RestoreLiveState", threadGroups);

        if (numBodies > 0 && liveBodyStates != null)
            ShowBodies(liveBodyStates, liveBodyForces, liveScaleForces);

        liveBodyStates = null;
        liveBodyForces = liveScaleForces = null;

        BuildGrid();
        HistoryFrameShown?.Invoke();
    }

    /// <summary>Puts the bodies where they were, with the forces drawn and read on them then</summary>
    private void ShowBodies(RigidBodyState3D[] states, float4[] forces, float4[] scaleForces)
    {
        Buffers["BodyStates"].SetData(states);
        Buffers["SmoothedBodyForces"].SetData(forces);
        Buffers["BodyScaleForces"].SetData(scaleForces);
        Dispatch("PlaceBoundaryParticles", boundaryThreadGroups);
    }

    /// <summary>Records a frame after a step when one is due. Its readbacks fill it in a few frames later</summary>
    private void RecordHistory()
    {
        if (numParticles == 0 || !history.CaptureDue(SimulationTime))
            return;

        bool withBodies = numBodies > 0;
        SimulationHistory.Frame frame = history.BeginFrame(SimulationTime, withBodies ? 4 : 1);
        int id = frame.id;
        void Failed() => history.Fail(frame, id);

        Dispatch("PackPositions", threadGroups);
        Buffers["PackedPositions"].ReadAsync<uint2>(data =>
        {
            if (history.FinishPart(frame, id))
                frame.positions = SimulationHistory.CopyInto(data, frame.positions);
        }, Failed);

        if (!withBodies)
        {
            frame.bodyStates = null;
            return;
        }

        Buffers["BodyStates"].ReadAsync<RigidBodyState3D>(data =>
        {
            if (history.FinishPart(frame, id))
                frame.bodyStates = SimulationHistory.CopyInto(data, frame.bodyStates);
        }, Failed);
        Buffers["SmoothedBodyForces"].ReadAsync<float4>(data =>
        {
            if (history.FinishPart(frame, id))
                frame.bodyForces = SimulationHistory.CopyInto(data, frame.bodyForces);
        }, Failed);
        Buffers["BodyScaleForces"].ReadAsync<float4>(data =>
        {
            if (history.FinishPart(frame, id))
                frame.scaleForces = SimulationHistory.CopyInto(data, frame.scaleForces);
        }, Failed);
    }

    /// <summary>Goes back to the present before bodies are added, removed or reshaped. The frames are of the old bodies, so they're forgotten</summary>
    private void BodiesChanging()
    {
        ReturnToPresent();
        history.Clear();
    }

    /// <summary>Forgets the frames and the kept present, for a reset that replaces the buffers</summary>
    private void ForgetHistory()
    {
        if (history.Viewing)
            SimulationTime = liveTime;

        history.Clear();
        liveBodyStates = null;
        liveBodyForces = liveScaleForces = null;
    }
}
