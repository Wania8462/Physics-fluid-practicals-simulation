using System;
using UnityEngine;

/// <summary>The depth meters' windows and their rays in the tank</summary>
internal class DepthMeterWindows : IDragSource
{
    /// <summary>Field indices of a depth meter window</summary>
    private const int DepthReading = 0, DepthGraph = 1, DepthSecondRay = 2;

    /// <summary>How far a new second ray starts from the first, in sim units</summary>
    private const float SecondRaySpacing = 40;

    private readonly WindowManager windows;
    private readonly SimulationAPI api;
    private readonly RenderAPI renderApi;

    /// <summary>Each depth meter's window, null for one that isn't out. Window w owns rays 2w and 2w + 1</summary>
    private readonly Window[] depthWindows = new Window[DepthMeters.MaxMeters / 2];
    /// <summary>The depth readings last shown in the windows</summary>
    private int shownDepthRevision = -1;

    public DepthMeterWindows(WindowManager windows, SimulationAPI api, RenderAPI renderApi)
    {
        this.windows = windows;
        this.api = api;
        this.renderApi = renderApi;
    }

    /// <summary>Adds a depth meter's ray to the tank, with a window showing the fluid's height there over time</summary>
    public void Open()
    {
        int meter = Array.FindIndex(depthWindows, open => !open);
        if (meter < 0)
            return;

        int firstRay = 2 * meter, secondRay = firstRay + 1;

        api.AddDepthMeter(firstRay);
        Window window = windows.CreateWindow($"Depth meter {meter + 1}",
            new Field { name = "Height", fieldType = FieldType.Readout, unit = "cm" },
            new Field { name = "Height over time", fieldType = FieldType.Graph, unit = "cm", graphSeconds = windows.DepthGraphSeconds, graphMinRange = 2 },
            new Field { name = "Second ray", fieldType = FieldType.Toggle, isOn = false });
        depthWindows[meter] = window;

        ShowReading(meter);
        window.FieldChanged += _ => SetSecondRay(meter, window.fields[DepthSecondRay].isOn);

        window.Closed += () =>
        {
            api.RemoveDepthMeter(firstRay);
            api.RemoveDepthMeter(secondRay);
            renderApi.HideDepthRay(firstRay);
            renderApi.HideDepthRay(secondRay);
            depthWindows[meter] = null;
        };
    }

    /// <summary>Keeps each depth meter's ray and window up to date</summary>
    public void Update()
    {
        bool newReadings = false;

        for (int meter = 0; meter < depthWindows.Length; meter++)
        {
            if (!depthWindows[meter])
                continue;

            for (int ray = 2 * meter; ray <= 2 * meter + 1; ray++)
            {
                if (api.HasDepthMeter(ray))
                    renderApi.ShowDepthRay(ray, api.GetDepthMeterPosition(ray), api.GetDepthRayLength());
            }

            if (api.DepthMeterRevision != shownDepthRevision)
            {
                ShowReading(meter);
                newReadings = true;
            }
        }

        if (newReadings)
            shownDepthRevision = api.DepthMeterRevision;
    }

    public void FindUnderMouse(Ray ray, ref float nearest, ref IDraggable found)
    {
        for (int depthRay = 0; depthRay < DepthMeters.MaxMeters; depthRay++)
        {
            if (depthWindows[depthRay / 2] && api.HasDepthMeter(depthRay) && api.GetDepthMeterBounds(depthRay, windows.DepthRayGrabSize).IntersectRay(ray, out float distance) && distance < nearest)
            {
                nearest = distance;
                found = new DepthRayDrag(api, depthRay);
            }
        }
    }

    /// <summary>Adds a depth meter's second ray beside the first, towards the middle of the tank so it starts inside, or removes it</summary>
    private void SetSecondRay(int meter, bool on)
    {
        int secondRay = 2 * meter + 1;

        if (on)
        {
            Vector3 first = api.GetDepthMeterPosition(2 * meter);
            api.AddDepthMeter(secondRay);
            api.MoveDepthMeter(secondRay, first.x - Mathf.Sign(first.x) * SecondRaySpacing, first.z);
        }
        else
        {
            api.RemoveDepthMeter(secondRay);
            renderApi.HideDepthRay(secondRay);
        }

        ShowReading(meter);
    }

    /// <summary>Writes a depth meter's reading and history to its window. A hidden reading isn't calculated</summary>
    private void ShowReading(int meter)
    {
        const float CentimetresPerMetre = 100;
        Window window = depthWindows[meter];

        if (window.IsFieldVisible(DepthReading))
        {
            Field reading = window.fields[DepthReading];
            reading.value = api.GetDepthMeterReading(2 * meter) * CentimetresPerMetre;
            window.SetField(DepthReading, reading);
        }

        if (window.IsFieldVisible(DepthGraph))
        {
            float seconds = windows.DepthGraphSeconds;
            Field graph = window.fields[DepthGraph];
            graph.graphSeconds = seconds;

            Vector2[] Line(int ray)
            {
                Vector2[] points = api.GetDepthMeterHistory(ray, seconds);
                for (int i = 0; i < points.Length; i++)
                    points[i].y *= CentimetresPerMetre;
                return points;
            }

            int secondRay = 2 * meter + 1;
            graph.graphLines = api.HasDepthMeter(secondRay) ? new[] { Line(2 * meter), Line(secondRay) } : new[] { Line(2 * meter) };
            window.SetField(DepthGraph, graph);
        }
    }

    /// <summary>A depth meter's ray being dragged</summary>
    private class DepthRayDrag : IDraggable
    {
        private readonly SimulationAPI api;
        private readonly int meter;

        public DepthRayDrag(SimulationAPI api, int meter)
        {
            this.api = api;
            this.meter = meter;
        }

        public Vector3 Position => api.GetDepthMeterPosition(meter);
        public bool Removed => !api.HasDepthMeter(meter);
        public Vector3 Hold(Ray ray, float distance) => ray.GetPoint(distance);
        public void MoveTo(Vector3 target) => api.MoveDepthMeter(meter, target.x, target.z);
        public void Release() { }
    }
}
