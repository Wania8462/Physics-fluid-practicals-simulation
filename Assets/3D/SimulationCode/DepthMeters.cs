using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

/// <summary>Measures how deep the fluid is under each depth meter, and remembers it. Everything is in sim units</summary>
public class DepthMeters
{
    public const int MaxMeters = 8;
    /// <summary>Sim seconds of history kept</summary>
    public const float MaxHistory = 60;

    private const float SampleInterval = 0.1f;
    /// <summary>Half the width of the column of fluid each meter measures, in particle spacings</summary>
    private const float ColumnRadius = 3;

    private class Meter
    {
        public float x, z;
        public float depth;
        /// <summary>Sim time and depth of each sample, oldest first</summary>
        public readonly List<Vector2> history = new();
    }

    private readonly SimulationManager manager;
    private readonly Meter[] meters = new Meter[MaxMeters];
    /// <summary>Each meter's column centre as (x, z), sent to the GPU</summary>
    private readonly Vector4[] columnCentres = new Vector4[MaxMeters];

    private float time;
    private float nextSample;
    private bool readbackPending;
    /// <summary>A meter moved or another frame was shown, so the readings are out of date</summary>
    private bool stale;

    /// <summary>Goes up whenever a reading changes</summary>
    public int Revision { get; private set; }

    private float ColumnHalfWidth => ColumnRadius * manager.Spacing;

    public DepthMeters(SimulationManager manager)
    {
        this.manager = manager;
        manager.StepStarting += dt => time += dt;
        manager.StepFinished += RequestSample;
        // Earlier frames are measured but not recorded, their time is already in the history
        manager.HistoryFrameShown += () => stale = true;
    }

    /// <summary>Puts a meter in the middle of the tank</summary>
    public void Add(int meter)
    {
        CheckRange(meter);
        meters[meter] = new Meter { depth = manager.SurfaceHeight + manager.Tank.halfSize.y };
        stale = true;
    }

    /// <summary>Removes a meter. Removing one that isn't out does nothing</summary>
    public void Remove(int meter)
    {
        CheckRange(meter);
        meters[meter] = null;
    }

    public bool Has(int meter)
    {
        CheckRange(meter);
        return meters[meter] != null;
    }

    /// <summary>Moves a meter across the tank floor, keeping its whole column inside</summary>
    public void Move(int meter, float x, float z)
    {
        Meter moving = Get(meter);
        float3 limit = manager.Tank.halfSize - ColumnHalfWidth;
        moving.x = Mathf.Clamp(x, -limit.x, limit.x);
        moving.z = Mathf.Clamp(z, -limit.z, limit.z);
        stale = true;
    }

    /// <summary>The middle of the meter's ray, halfway up the tank</summary>
    public Vector3 Position(int meter)
    {
        Meter at = Get(meter);
        return new Vector3(at.x, 0, at.z);
    }

    public float Depth(int meter) => Get(meter).depth;

    /// <summary>Samples from the last seconds, as seconds before the newest one (at most 0) and depth</summary>
    public Vector2[] History(int meter, float seconds)
    {
        if (!(seconds >= 0))
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "The seconds of history have to be 0 or more.");

        List<Vector2> history = Get(meter).history;
        if (history.Count == 0)
            return new Vector2[0];

        float newest = history[^1].x;
        int first = Mathf.Max(0, history.FindIndex(sample => sample.x >= newest - seconds));

        Vector2[] result = new Vector2[history.Count - first];
        for (int i = 0; i < result.Length; i++)
            result[i] = new Vector2(history[first + i].x - newest, history[first + i].y);
        return result;
    }

    /// <summary>Asks for the particles when a sample is due, or to update the readings while paused after a meter moved or another frame was shown</summary>
    private void RequestSample()
    {
        if (readbackPending || System.Array.TrueForAll(meters, meter => meter == null))
            return;

        bool due = time >= nextSample;
        if (!due && !stale)
            return;

        if (due)
            nextSample = time + SampleInterval;

        stale = false;
        readbackPending = true;
        float sampleTime = time;

        // Empty slots are measured too and ignored, which is cheaper than skipping them on the GPU
        for (int m = 0; m < MaxMeters; m++)
            if (meters[m] != null)
                columnCentres[m] = new Vector4(meters[m].x, meters[m].z);

        manager.MeasureDepthColumns(columnCentres, ColumnHalfWidth);
        manager.Buffers["DepthColumnSums"].ReadAsync<float>(sums => FinishSample(sums, due, sampleTime), () => readbackPending = false);
    }

    /// <summary>Throws unless the meter is numbered 0 to MaxMeters - 1</summary>
    private static void CheckRange(int meter)
    {
        if (meter < 0 || meter >= MaxMeters)
            throw new ArgumentOutOfRangeException(nameof(meter), meter, $"Depth meters are numbered 0 to {MaxMeters - 1}.");
    }

    /// <summary>The meter, throwing if it isn't out</summary>
    private Meter Get(int meter)
    {
        CheckRange(meter);
        return meters[meter] ?? throw new ArgumentException($"There is no depth meter {meter}.", nameof(meter));
    }

    /// <summary>Works out each meter's depth from how much fluid is in its column. Internal so tests can feed it sums without a GPU</summary>
    /// <param name="sums">Weighted particle count in each meter's column</param>
    internal void FinishSample(NativeArray<float> sums, bool record, float sampleTime)
    {
        // The scene may have closed since the request
        if (!manager) return;

        readbackPending = false;
        float radius = ColumnHalfWidth;
        float heightPerWeight = FluidMath3D.HeightPerParticle(manager.Spacing, radius * radius);
        for (int m = 0; m < MaxMeters; m++)
        {
            if (meters[m] == null) continue;

            meters[m].depth = sums[m] * heightPerWeight;
            if (record)
                AddToHistory(meters[m], sampleTime);
        }

        Revision++;
    }

    private static void AddToHistory(Meter meter, float sampleTime)
    {
        meter.history.Add(new Vector2(sampleTime, meter.depth));

        int kept = meter.history.FindIndex(sample => sample.x >= sampleTime - MaxHistory);
        if (kept > 0)
            meter.history.RemoveRange(0, kept);
    }
}