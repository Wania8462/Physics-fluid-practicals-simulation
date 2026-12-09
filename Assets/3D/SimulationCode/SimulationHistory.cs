using System;
using Unity.Collections;
using Unity.Mathematics;

/// <summary>
/// The last few seconds of the simulation, for rewinding. Each frame keeps only what's drawn: packed particle
/// positions and the bodies, so it can be watched but not simulated from. Kept in RAM, filled by GPU readbacks
/// that arrive a few frames late and in order. Frames are numbered 0 for the oldest to Count - 1 for the newest
/// </summary>
public class SimulationHistory
{
    /// <summary>Sim seconds kept</summary>
    public const float Seconds = 5;
    /// <summary>Frames kept per sim second, and shown per real second when played</summary>
    public const float FramesPerSecond = 30;
    public const float Interval = 1 / FramesPerSecond;
    /// <summary>Enough frames to reach Seconds back from the newest</summary>
    public static readonly int Capacity = (int)math.round(Seconds * FramesPerSecond) + 1;

    /// <summary>Readbacks still on their way before a frame is skipped, so slow readbacks drop frames instead of piling up</summary>
    internal const int MaxPendingFrames = 6;
    /// <summary>Most frames played in one update, so a slow frame doesn't jump far</summary>
    private const int MaxFramesPerUpdate = 3;
    /// <summary>Lets a step that lands a rounding error short of the next frame's time still record it</summary>
    private const float TimeTolerance = 1e-4f;

    internal class Frame
    {
        /// <summary>Changes whenever the slot is reused, so late readbacks for its old frame are ignored</summary>
        public int id;
        public float time;
        /// <summary>Readbacks still to arrive</summary>
        public int pendingParts;
        public bool failed;

        public uint2[] positions;
        public RigidBodyState3D[] bodyStates;
        public float4[] bodyForces;
        public float4[] scaleForces;

        public bool Complete => !failed && pendingParts == 0;
        public bool Pending => !failed && pendingParts > 0;
    }

    private readonly Frame[] slots = new Frame[Capacity];
    /// <summary>Slot of the oldest frame</summary>
    private int start;
    private int nextId;
    private float nextCapture = float.NegativeInfinity;
    /// <summary>Frames of playback built up but not yet shown</summary>
    private float playbackClock;

    public SimulationHistory()
    {
        for (int i = 0; i < Capacity; i++)
            slots[i] = new Frame { id = -1 };
    }

    /// <summary>Frames kept, complete or not</summary>
    public int Count { get; private set; }

    /// <summary>The frame being shown, -1 while the present is</summary>
    public int ViewIndex { get; internal set; } = -1;
    public bool Viewing => ViewIndex >= 0;

    /// <summary>1 plays towards the present, -1 towards the past, 0 holds the frame</summary>
    public int Direction { get; internal set; }

    internal Frame this[int index]
    {
        get
        {
            if (index < 0 || index >= Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"There are {Count} frames.");
            return slots[(start + index) % Capacity];
        }
    }

    /// <summary>Frames whose readbacks haven't all arrived</summary>
    internal int PendingFrames
    {
        get
        {
            int pending = 0;
            for (int i = 0; i < Count; i++)
                if (this[i].Pending) pending++;
            return pending;
        }
    }

    /// <summary>Forgets every frame, and stops showing one</summary>
    public void Clear()
    {
        Count = 0;
        start = 0;
        ViewIndex = -1;
        Direction = 0;
        playbackClock = 0;
        nextCapture = float.NegativeInfinity;
    }

    /// <summary>Whether a frame should be recorded at this sim time. Holds off while too many readbacks are on their way</summary>
    public bool CaptureDue(float time)
    {
        if (time < nextCapture || PendingFrames >= MaxPendingFrames)
            return false;

        nextCapture = time + Interval - TimeTolerance;
        return true;
    }

    /// <summary>Adds a frame waiting for this many readbacks, replacing the oldest once full</summary>
    internal Frame BeginFrame(float time, int parts)
    {
        if (Viewing)
            throw new InvalidOperationException("Frames can't be recorded while an earlier one is shown.");

        if (Count == Capacity)
        {
            start = (start + 1) % Capacity;
            Count--;
        }

        Frame frame = slots[(start + Count) % Capacity];
        Count++;

        frame.id = nextId++;
        frame.time = time;
        frame.pendingParts = parts;
        frame.failed = false;
        return frame;
    }

    /// <summary>One of the frame's readbacks arrived</summary>
    /// <returns>Whether it's still the frame the readback was for</returns>
    internal bool FinishPart(Frame frame, int id)
    {
        if (frame.id != id || frame.failed) return false;

        frame.pendingParts--;
        return true;
    }

    /// <summary>A readback failed, so the frame is skipped</summary>
    internal void Fail(Frame frame, int id)
    {
        if (frame.id == id)
            frame.failed = true;
    }

    /// <summary>Copies a readback into a frame's array, reusing it if it's the right length</summary>
    internal static T[] CopyInto<T>(NativeArray<T> data, T[] array) where T : struct
    {
        if (array == null || array.Length != data.Length)
            array = new T[data.Length];
        data.CopyTo(array);
        return array;
    }

    /// <summary>The newest complete frame from before this time, -1 if there's none</summary>
    public int LatestBefore(float time)
    {
        for (int i = Count - 1; i >= 0; i--)
            if (this[i].Complete && this[i].time < time - TimeTolerance)
                return i;
        return -1;
    }

    /// <summary>The frame this many complete frames on from index, stopping at the oldest</summary>
    /// <param name="frames">Negative goes back</param>
    /// <returns>-1 past the newest, which is the present</returns>
    public int Move(int index, int frames)
    {
        int step = frames < 0 ? -1 : 1;
        for (int moved = 0; moved < math.abs(frames); moved++)
        {
            int next = index + step;
            while (next >= 0 && next < Count && !this[next].Complete)
                next += step;

            if (next < 0)
                return index;
            if (next >= Count)
                return -1;
            index = next;
        }
        return index;
    }

    /// <summary>Whether the frame is the oldest complete one, so there's nothing further back</summary>
    public bool IsOldest(int index) => Move(index, -1) == index;

    /// <summary>How many frames playback moves this update, at FramesPerSecond</summary>
    /// <param name="deltaTime">Real seconds since the last update</param>
    public int FramesDue(float deltaTime)
    {
        playbackClock += deltaTime * FramesPerSecond;
        int frames = (int)playbackClock;
        playbackClock -= frames;
        return math.min(frames, MaxFramesPerUpdate);
    }

    /// <summary>Starts playback on a whole frame, so the first move comes a full frame later</summary>
    public void ResetClock() => playbackClock = 0;
}
