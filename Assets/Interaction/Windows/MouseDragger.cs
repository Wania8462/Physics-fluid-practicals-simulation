using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Something held with the mouse</summary>
internal interface IDraggable
{
    /// <summary>Where it is now</summary>
    Vector3 Position { get; }

    /// <summary>Whether it was taken away mid-drag</summary>
    bool Removed { get; }

    /// <summary>Remembers which spot is being held</summary>
    /// <param name="distance">How far along the ray it was hit</param>
    /// <returns>The point on the mouse ray level with that spot</returns>
    Vector3 Hold(Ray ray, float distance);

    void MoveTo(Vector3 target);

    void Release();
}

/// <summary>Has things that can be picked up with the mouse</summary>
internal interface IDragSource
{
    /// <summary>Replaces found with anything of its own the ray hits closer than nearest</summary>
    void FindUnderMouse(Ray ray, ref float nearest, ref IDraggable found);
}

/// <summary>Right mouse drags things around, the scroll wheel moves them nearer or further</summary>
internal class MouseDragger
{
    private readonly RenderAPI renderApi;
    private readonly IDragSource[] sources;

    /// <summary>What's being dragged, null when there's nothing</summary>
    private IDraggable held;
    private Plane dragPlane;
    private Vector3 dragOffset;

    public MouseDragger(RenderAPI renderApi, params IDragSource[] sources)
    {
        this.renderApi = renderApi;
        this.sources = sources;
    }

    /// <param name="scrollStep">How far one scroll wheel notch moves what's held, in sim units</param>
    public void Update(float scrollStep)
    {
        Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);

        // The bodies can't be seen in the ripple tank view
        if (Input.GetMouseButtonDown(1) && !renderApi.IsWaveProjectionOn() && !EventSystem.current.IsPointerOverGameObject())
            PickUp(ray);

        if (held == null)
            return;

        // Closing its window removes it mid-drag
        if (!Input.GetMouseButton(1) || held.Removed)
        {
            held.Release();
            held = null;
            return;
        }

        // Scrolling up moves it away. Measured from where it is, so scrolling into a wall doesn't build up
        float scroll = Input.mouseScrollDelta.y;
        if (scroll != 0)
            dragPlane = new Plane(dragPlane.normal, held.Position - dragOffset - scroll * scrollStep * dragPlane.normal);

        if (dragPlane.Raycast(ray, out float enter))
            held.MoveTo(ray.GetPoint(enter) + dragOffset);
    }

    /// <summary>Starts dragging the nearest thing under the mouse</summary>
    private void PickUp(Ray ray)
    {
        float nearest = float.PositiveInfinity;
        IDraggable found = null;

        foreach (IDragSource source in sources)
            source.FindUnderMouse(ray, ref nearest, ref found);

        if (found == null)
            return;

        held = found;
        Vector3 grabbed = held.Hold(ray, nearest);
        dragPlane = new Plane(-Camera.main.transform.forward, grabbed);
        dragOffset = held.Position - grabbed;
    }
}
