using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>The windows of the objects and scales in the tank, which share the body limit</summary>
internal class BodyWindows : IDragSource
{
    /// <summary>Field indices of a scale window</summary>
    private const int ScaleWeight = 0, ScaleShownInWorld = 1;

    /// <summary>Field indices of an object window</summary>
    private const int ObjectVolume = 1, ObjectSubmerged = 5, ObjectDisplaced = 6;

    /// <summary>New object densities, in kg/m³</summary>
    private static readonly (string name, float density)[] Materials =
    {
        ("Cork", 240),
        ("Wood", 600),
        ("Ice", 917),
        ("Aluminium", 2700),
        ("Steel", 7850)
    };

    private readonly WindowManager windows;
    private readonly SimulationAPI api;
    private readonly RenderAPI renderApi;
    /// <summary>The side menu buttons that spawn objects and scales</summary>
    private readonly CanvasGroup[] objectButtons, scaleButtons;

    /// <summary>Each scale's window, null for a scale that isn't out</summary>
    private readonly Window[] scaleWindows = new Window[RigidBodies3D.MaxScales];

    /// <summary>Each open object window and the id of its body</summary>
    private readonly List<(Window window, int body)> objectWindows = new();

    public BodyWindows(WindowManager windows, SimulationAPI api, RenderAPI renderApi, CanvasGroup[] objectButtons, CanvasGroup[] scaleButtons)
    {
        this.windows = windows;
        this.api = api;
        this.renderApi = renderApi;
        this.objectButtons = objectButtons;
        this.scaleButtons = scaleButtons;
    }

    public void Update()
    {
        UpdateSpawnButtons();
        UpdateScales();
        UpdateSubmerged();
    }

    /// <summary>Spawns a body with a window to edit its mass, volume, material and shape</summary>
    public void OpenObject()
    {
        if (windows.WarnIfRewound())
            return;

        if (!api.CanAddBody())
        {
            WarnBodyLimit();
            return;
        }

        const int Mass = 0, Volume = ObjectVolume, Density = 2, Shape = 3;
        const int Wood = 1;
        const float Litres = 2;

        Field[] fields =
        {
            new() { name = "Mass", fieldType = FieldType.Numeric, value = Materials[Wood].density * Litres / 1000, min = 0.1f, max = 80, unit = "kg" },
            new() { name = "Volume", fieldType = FieldType.Numeric, value = Litres, min = 0.5f, max = 10, unit = "L" },
            new() { name = "Density", fieldType = FieldType.Dropdown, options = Materials.Select(m => $"{m.name} ({m.density} kg/m³)").ToArray(), selected = Wood },
            new() { name = "Shape", fieldType = FieldType.Dropdown, options = Enum.GetNames(typeof(BodyShape3D)).Where(name => name != nameof(BodyShape3D.Scale)).ToArray() },
            new() { name = "Measurements", fieldType = FieldType.Foldout, foldedFields = 2 },
            new() { name = "Submerged percent", fieldType = FieldType.Readout, unit = "%" },
            new() { name = "Displaced", fieldType = FieldType.Readout, unit = "L" }
        };

        int id = api.AddBody((BodyShape3D)fields[Shape].selected, fields[Volume].value / 1000, fields[Mass].value);
        Window window = windows.CreateWindow("New object", fields);
        window.Renamable = true;
        window.Groupable = true;
        windows.LockWhileRewound(window, Mass, Volume, Density, Shape);

        window.FieldChanged += index =>
        {
            Field mass = window.fields[Mass];
            Field volume = window.fields[Volume];
            float density = Materials[window.fields[Density].selected].density;
            float oldVolume = volume.value;

            if (index == Mass)
                volume.value = Mathf.Clamp(mass.value / density * 1000, volume.min, volume.max);
            mass.value = density * volume.value / 1000;

            window.SetField(Mass, mass);
            window.SetField(Volume, volume);

            api.SetBodyMass(id, mass.value);
            if (index == Volume || index == Shape || volume.value != oldVolume)
                api.SetBodyShape(id, (BodyShape3D)window.fields[Shape].selected, volume.value / 1000);
        };

        objectWindows.Add((window, id));

        window.Closed += () =>
        {
            api.RemoveBody(id);
            objectWindows.Remove((window, id));
        };
    }

    /// <summary>Spawns the next scale with a window showing its reading</summary>
    public void OpenScale()
    {
        if (windows.WarnIfRewound())
            return;

        int scale = Array.FindIndex(scaleWindows, window => !window);
        if (scale < 0)
        {
            windows.CreateWarningWindow($"Can't place more than {RigidBodies3D.MaxScales} scales.\nRemove one before placing another.");
            return;
        }

        if (!api.CanAddBody())
        {
            WarnBodyLimit();
            return;
        }

        api.AddScale(scale);
        Window window = windows.CreateWindow($"Scale {scale + 1}",
            new Field { name = "Weight", fieldType = FieldType.Readout, unit = "N" },
            new Field { name = "Show in world", fieldType = FieldType.Toggle, isOn = true });
        scaleWindows[scale] = window;
        renderApi.ShowScaleLabel(scale, true);

        window.FieldChanged += index =>
        {
            if (index == ScaleShownInWorld)
                renderApi.ShowScaleLabel(scale, window.fields[ScaleShownInWorld].isOn);
        };

        window.Closed += () =>
        {
            api.RemoveScale(scale);
            renderApi.SetScaleText(scale, null);
            scaleWindows[scale] = null;
        };
    }

    public void FindUnderMouse(Ray ray, ref float nearest, ref IDraggable found)
    {
        // Bodies in earlier frames can't be moved
        if (api.IsViewingHistory())
            return;

        IEnumerable<int> scales = Enumerable.Range(0, scaleWindows.Length).Where(scale => scaleWindows[scale]).Select(scale => api.GetScaleBodyId(scale));

        foreach (int body in scales.Concat(objectWindows.Select(open => open.body)))
        {
            if (api.GetBodyBounds(body).IntersectRay(ray, out float distance) && distance < nearest)
            {
                nearest = distance;
                found = new BodyDrag(api, body);
            }
        }
    }

    /// <summary>Tells the user every body slot is taken</summary>
    private void WarnBodyLimit()
    {
        windows.CreateWarningWindow($"Can't spawn more than {RigidBodies3D.MaxBodies} objects.\nRemove something before spawning more.");
    }

    /// <summary>Greys out the spawn buttons while there's no room for another object or scale, or an earlier frame is shown. Clicking one still opens a warning saying why</summary>
    private void UpdateSpawnButtons()
    {
        bool bodyRoom = api.CanAddBody() && !api.IsViewingHistory();
        bool scaleRoom = bodyRoom && Array.Exists(scaleWindows, window => !window);

        foreach (CanvasGroup fade in objectButtons)
            fade.alpha = bodyRoom ? 1 : WindowManager.GreyedAlpha;
        foreach (CanvasGroup fade in scaleButtons)
            fade.alpha = scaleRoom ? 1 : WindowManager.GreyedAlpha;
    }

    /// <summary>Shows each scale's reading in its window and on the scale. A hidden reading isn't calculated</summary>
    private void UpdateScales()
    {
        for (int scale = 0; scale < scaleWindows.Length; scale++)
        {
            Window window = scaleWindows[scale];
            if (!window || !window.IsFieldVisible(ScaleWeight))
                continue;

            Field weight = window.fields[ScaleWeight];
            weight.value = api.GetScaleReading(scale);
            window.SetField(ScaleWeight, weight);
            renderApi.SetScaleText(scale, $"{weight.value:0.0} N");
        }
    }

    /// <summary>Shows how submerged each object is and how much fluid it displaces. A hidden reading isn't calculated</summary>
    private void UpdateSubmerged()
    {
        foreach ((Window window, int body) in objectWindows)
        {
            if (!window.IsFieldVisible(ObjectSubmerged))
                continue;

            Field submerged = window.fields[ObjectSubmerged];
            submerged.value = api.GetSubmergedPercent(body);
            window.SetField(ObjectSubmerged, submerged);

            Field displaced = window.fields[ObjectDisplaced];
            displaced.value = submerged.value / 100 * window.fields[ObjectVolume].value;
            window.SetField(ObjectDisplaced, displaced);
        }
    }

    /// <summary>A scale or object being dragged</summary>
    private class BodyDrag : IDraggable
    {
        private readonly SimulationAPI api;
        private readonly int id;

        public BodyDrag(SimulationAPI api, int id)
        {
            this.api = api;
            this.id = id;
        }

        public Vector3 Position => api.GetBodyPosition(id);
        /// <summary>Rewinding lets go of it too</summary>
        public bool Removed => !api.HasBody(id) || api.IsViewingHistory();
        public Vector3 Hold(Ray ray, float distance) => ray.GetPoint(distance);
        public void MoveTo(Vector3 target) => api.MoveBody(id, target);
        public void Release() => api.ReleaseBody(id);
    }
}
