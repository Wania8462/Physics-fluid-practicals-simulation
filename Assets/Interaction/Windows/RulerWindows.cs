using System;
using UnityEngine;

/// <summary>The rulers and their windows. Rulers are only drawn, the simulation doesn't know about them</summary>
internal class RulerWindows : IDragSource
{
    /// <summary>Size of a new ruler and of its cross-section, and its shortest length, in sim units</summary>
    private const float RulerStartLength = 100, RulerWidth = 12, RulerThickness = 1.5f, RulerMinLength = 5;

    private const float CentimetresPerMetre = 100;

    private enum RulerPart
    {
        Start,
        End,
        Middle
    }

    /// <summary>A ruler between two points</summary>
    private class Ruler
    {
        public Window window;
        public int slot;
        public Vector3 start, end;

        public Vector3 Middle => (start + end) / 2;
        public float Length => Vector3.Distance(start, end);

        /// <summary>Along the ruler, with its flat side up unless it's nearly vertical</summary>
        public Quaternion Rotation
        {
            get
            {
                Vector3 along = (end - start).normalized;
                return Quaternion.LookRotation(along, Mathf.Abs(along.y) > 0.99f ? Vector3.forward : Vector3.up);
            }
        }
    }

    private readonly WindowManager windows;
    private readonly SimulationAPI api;
    private readonly RenderAPI renderApi;

    /// <summary>Each open ruler, null for a free slot</summary>
    private readonly Ruler[] rulers = new Ruler[Visualiser.MaxRulers];

    public RulerWindows(WindowManager windows, SimulationAPI api, RenderAPI renderApi)
    {
        this.windows = windows;
        this.api = api;
        this.renderApi = renderApi;
    }

    /// <summary>Puts a ruler in front of the camera, with a window showing its length</summary>
    public void Open()
    {
        int slot = Array.FindIndex(rulers, open => open == null);
        if (slot < 0)
            return;

        Vector3 middle = api.GetSpawnPosition();
        Vector3 halfLength = Camera.main.transform.right * (RulerStartLength / 2);

        Ruler ruler = new()
        {
            slot = slot,
            start = middle - halfLength,
            end = middle + halfLength,
            window = windows.CreateWindow($"Ruler {slot + 1}", new Field { name = "Length", fieldType = FieldType.Readout, unit = "cm", format = "0.0" })
        };
        rulers[slot] = ruler;
        Show(ruler);

        ruler.window.Closed += () =>
        {
            renderApi.HideRuler(slot);
            rulers[slot] = null;
        };
    }

    public void FindUnderMouse(Ray ray, ref float nearest, ref IDraggable found)
    {
        foreach (Ruler ruler in rulers)
        {
            if (ruler != null && TryHit(ruler, ray, out float distance, out RulerPart part) && distance < nearest)
            {
                nearest = distance;
                found = new RulerDrag(this, ruler, part);
            }
        }
    }

    /// <summary>Sends a ruler to be drawn and writes its length to its window</summary>
    private void Show(Ruler ruler)
    {
        renderApi.ShowRuler(ruler.slot, ruler.start, ruler.Rotation, new Vector3(RulerWidth, RulerThickness, ruler.Length), api.FromMetres(1 / CentimetresPerMetre));

        Field length = ruler.window.fields[0];
        length.value = api.ToMetres(ruler.Length) * CentimetresPerMetre;
        ruler.window.SetField(0, length);
    }

    /// <summary>Whether a mouse ray hits the ruler's grab box, and which part of the ruler is there</summary>
    private bool TryHit(Ruler ruler, Ray ray, out float distance, out RulerPart part)
    {
        part = RulerPart.Middle;

        // In the ruler's own space its grab box lines up with the axes
        Matrix4x4 toRuler = Matrix4x4.TRS(ruler.Middle, ruler.Rotation, Vector3.one).inverse;
        Ray localRay = new(toRuler.MultiplyPoint3x4(ray.origin), toRuler.MultiplyVector(ray.direction));

        float halfLength = ruler.Length / 2;
        float grabSize = windows.RulerGrabSize;
        Vector3 size = new(Mathf.Max(RulerWidth, grabSize), Mathf.Max(RulerThickness, grabSize), ruler.Length + grabSize);
        if (!new Bounds(Vector3.zero, size).IntersectRay(localRay, out distance))
            return false;

        float along = localRay.GetPoint(distance).z;
        float endZone = Mathf.Min(windows.RulerEndGrabLength, ruler.Length / 3);

        if (along <= -halfLength + endZone)
            part = RulerPart.Start;
        else if (along >= halfLength - endZone)
            part = RulerPart.End;

        return true;
    }

    /// <summary>The point on the ruler's centre line nearest to a ray</summary>
    private static Vector3 ClosestPoint(Ruler ruler, Ray ray)
    {
        Vector3 along = ruler.end - ruler.start;
        Vector3 fromRay = ruler.start - ray.origin;

        float lengthSquared = along.sqrMagnitude;
        float facing = Vector3.Dot(along, ray.direction);
        float denominator = lengthSquared - facing * facing;

        // A ruler pointing straight along the ray has no nearest point, so use its middle
        float t = denominator < 1e-4f ? 0.5f : (facing * Vector3.Dot(ray.direction, fromRay) - Vector3.Dot(along, fromRay)) / denominator;
        return ruler.start + Mathf.Clamp01(t) * along;
    }

    /// <summary>A ruler being dragged by an end or by its middle</summary>
    private class RulerDrag : IDraggable
    {
        private readonly RulerWindows owner;
        private readonly Ruler ruler;
        private readonly RulerPart part;
        /// <summary>Where the spot held on a ruler dragged by its middle is, from the ruler's middle</summary>
        private Vector3 heldFromMiddle;
        /// <summary>How far the spot held on a ruler dragged by an end is from that end</summary>
        private float heldFromEnd;

        public RulerDrag(RulerWindows owner, Ruler ruler, RulerPart part)
        {
            this.owner = owner;
            this.ruler = ruler;
            this.part = part;
        }

        public bool Removed => owner.rulers[ruler.slot] != ruler;

        /// <summary>Where the held spot is now</summary>
        public Vector3 Position
        {
            get
            {
                if (part == RulerPart.Middle)
                    return ruler.Middle + heldFromMiddle;

                bool start = part == RulerPart.Start;
                Vector3 moving = start ? ruler.start : ruler.end;
                Vector3 anchored = start ? ruler.end : ruler.start;
                return moving + (anchored - moving).normalized * heldFromEnd;
            }
        }

        public Vector3 Hold(Ray ray, float distance)
        {
            Vector3 held = ClosestPoint(ruler, ray);

            heldFromMiddle = held - ruler.Middle;
            heldFromEnd = Vector3.Distance(held, part == RulerPart.Start ? ruler.start : ruler.end);

            return ray.GetPoint(Vector3.Dot(held - ray.origin, ray.direction));
        }

        /// <summary>Puts the held spot at the target. An end turns and stretches about the fixed end, a middle moves the whole ruler</summary>
        public void MoveTo(Vector3 target)
        {
            switch (part)
            {
                case RulerPart.Start:
                    ruler.start = EndThrough(target, ruler.end);
                    break;

                case RulerPart.End:
                    ruler.end = EndThrough(target, ruler.start);
                    break;

                default:
                    Vector3 halfLength = (ruler.end - ruler.start) / 2;
                    Vector3 middle = target - heldFromMiddle;
                    ruler.start = middle - halfLength;
                    ruler.end = middle + halfLength;
                    break;
            }

            owner.Show(ruler);
        }

        public void Release() { }

        /// <summary>Where the dragged end goes so the ruler runs from the fixed end through the held spot</summary>
        private Vector3 EndThrough(Vector3 held, Vector3 fixedEnd)
        {
            Vector3 offset = held - fixedEnd;
            Vector3 direction = offset == Vector3.zero ? Vector3.right : offset.normalized;
            return fixedEnd + direction * Mathf.Max(offset.magnitude + heldFromEnd, RulerMinLength);
        }
    }
}
