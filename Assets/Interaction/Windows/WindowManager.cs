using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Opens the simulation's windows and handles the side menu's buttons</summary>
public class WindowManager : MonoBehaviour
{
    [SerializeField] private Transform canvas;
    [SerializeField] private GameObject sideMenu;
    [SerializeField] private GameObject settingsCard;
    [SerializeField] private GameObject windowPrefab;
    [SerializeField] private SimulationAPI api;
    [SerializeField] private RenderAPI renderApi;
    [Tooltip("How far one scroll wheel notch moves a dragged scale or object, in sim units")]
    [SerializeField] private float dragScrollStep = 10f;
    [Tooltip("Width and height of the invisible box for grabbing a depth meter's ray, in sim units. Much thicker than the ray so it's easy to hit")]
    [SerializeField] private float depthRayGrabSize = 16f;
    [Tooltip("Width and height of the invisible box for grabbing a ruler, in sim units. Thicker than the ruler so it's easy to hit")]
    [SerializeField] private float rulerGrabSize = 16f;
    [Tooltip("How far in from each end of a ruler grabbing it moves that end, in sim units. At most a third of the ruler")]
    [SerializeField] private float rulerEndGrabLength = 25f;
    [Tooltip("Seconds of simulation time the depth meter graphs show")]
    [SerializeField, Range(5, DepthMeters.MaxHistory)] private float depthGraphSeconds = 30f;

    /// <summary>The wave generator's window, null when it's closed</summary>
    private Window waveWindow;

    /// <summary>Windows there's only ever one of, null when closed</summary>
    private Window fluidWindow, gravityWindow, visualisationWindow;

    /// <summary>The open warning and its message, null when there's none</summary>
    private Window warningWindow;
    private string warningMessage;
    /// <summary>How much bigger a warning is than other windows</summary>
    private const float WarningScale = 3f;

    /// <summary>How many windows have been opened, which sets where the next one goes</summary>
    private int windowsOpened;

    /// <summary>How see-through a spawn button is while there's no room for what it spawns</summary>
    internal const float GreyedAlpha = 0.4f;

    internal const string LowFrameRateMessage = "The frame rate is low.\nTry a lower performance level in Settings.";
    internal const string RewoundMessage = "Earlier frames can only be watched.\nPress Space to play on to the present.";
    private readonly FrameRateMonitor frameRate = new();

    private BodyWindows bodies;
    private DepthMeterWindows depthMeters;
    private RulerWindows rulers;
    private StopwatchWindows stopwatches;
    private MouseDragger dragger;

    /// <summary>Fields that change the simulation, locked while an earlier frame is shown</summary>
    private readonly List<(Window window, int[] fields)> simulationFields = new();
    /// <summary>Whether the fields are locked for rewinding right now</summary>
    private bool fieldsLocked;

    // Inspector settings the window classes read
    internal float DepthRayGrabSize => depthRayGrabSize;
    internal float RulerGrabSize => rulerGrabSize;
    internal float RulerEndGrabLength => rulerEndGrabLength;
    internal float DepthGraphSeconds => depthGraphSeconds;

    private void Awake()
    {
        // The settings card is laid out like the settings screen, so it's drawn at the same scale
        if (settingsCard)
            UIStyler.MarkPage(settingsCard.transform, UITheme.Current.pageScale);
        if (sideMenu)
            UIStyler.MarkPage(sideMenu.transform, UITheme.Current.sideMenuScale);

        bodies = new BodyWindows(this, api, renderApi, FadesOfButtonsCalling(nameof(CreateObjectWindow)), FadesOfButtonsCalling(nameof(CreateScaleWindow)));
        depthMeters = new DepthMeterWindows(this, api, renderApi);
        rulers = new RulerWindows(this, api, renderApi);
        stopwatches = new StopwatchWindows(this, api);
        dragger = new MouseDragger(renderApi, bodies, depthMeters, rulers);
    }

    /// <summary>A fade for each button under the canvas that calls this method of the manager when clicked</summary>
    private CanvasGroup[] FadesOfButtonsCalling(string method)
    {
        return canvas.GetComponentsInChildren<Button>(true)
            .Where(button => Enumerable.Range(0, button.onClick.GetPersistentEventCount())
                .Any(i => button.onClick.GetPersistentTarget(i) == this && button.onClick.GetPersistentMethodName(i) == method))
            .Select(button => button.TryGetComponent(out CanvasGroup fade) ? fade : button.gameObject.AddComponent<CanvasGroup>())
            .ToArray();
    }

    private void Update()
    {
        LockFieldsWhileRewound();
        CheckFrameRate(Time.unscaledDeltaTime);
        bodies.Update();
        depthMeters.Update();
        stopwatches.Update();
        dragger.Update(dragScrollStep);
        BringClickedWindowToFront();
    }

    /// <summary>Warns once if the frame rate stays low. Internal so tests can feed it frame times</summary>
    internal void CheckFrameRate(float frameSeconds)
    {
        // Still ticked at the lowest level so the monitor stays current, but there's nothing lower to suggest
        if (frameRate.Tick(frameSeconds) && AppSettings.performace != Performace.Low)
            CreateWarningWindow(LowFrameRateMessage);
    }

    /// <summary>Locks fields that change the simulation while an earlier frame is shown, and unlocks them back in the present</summary>
    private void LockFieldsWhileRewound()
    {
        bool viewing = api.IsViewingHistory();
        if (viewing == fieldsLocked)
            return;

        fieldsLocked = viewing;
        foreach ((Window window, int[] fields) in simulationFields)
            window.SetFieldsInteractable(!viewing, fields);
    }

    /// <summary>These fields change the simulation, so they're locked while an earlier frame is shown</summary>
    internal void LockWhileRewound(Window window, params int[] fields)
    {
        simulationFields.Add((window, fields));
        window.SetFieldsInteractable(!fieldsLocked, fields);
        window.Closed += () => simulationFields.RemoveAll(entry => entry.window == window);
    }

    /// <summary>Warns that nothing can be added while an earlier frame is shown</summary>
    /// <returns>Whether an earlier frame is shown</returns>
    internal bool WarnIfRewound()
    {
        if (!api.IsViewingHistory())
            return false;

        CreateWarningWindow(RewoundMessage);
        return true;
    }

    /// <summary>A clicked window comes to the front</summary>
    private void BringClickedWindowToFront()
    {
        if (!Input.GetMouseButtonDown(0))
            return;

        Window window = Window.TopmostAt(canvas, Input.mousePosition);
        if (window)
            window.transform.SetAsLastSibling();
    }

    /// <summary>Opens or closes the side menu</summary>
    public void OnSideMenuClick()
    {
        sideMenu.SetActive(!sideMenu.activeSelf);
    }

    /// <summary>Swaps the scene for the ripple tank view, or back</summary>
    public void ToggleWaveProjection()
    {
        renderApi.SetWaveProjection(!renderApi.IsWaveProjectionOn());
    }

    /// <summary>Opens or closes the settings card, pausing the simulation while it's open</summary>
    public void OnSettingsClick()
    {
        settingsCard.SetActive(!settingsCard.activeSelf);
        api.SetPaused(settingsCard.activeSelf);
    }

    /// <summary>Spawns a body with a window to edit its mass, volume, material and shape</summary>
    public void CreateObjectWindow() => bodies.OpenObject();

    /// <summary>Spawns the next scale with a window showing its reading</summary>
    public void CreateScaleWindow() => bodies.OpenScale();

    /// <summary>Adds a depth meter's ray to the tank, with a window showing the fluid's height there over time</summary>
    public void CreateDepthMeterWindow() => depthMeters.Open();

    /// <summary>Puts a ruler in front of the camera, with a window showing its length</summary>
    public void CreateRulerWindow() => rulers.Open();

    /// <summary>Opens a window with a stopwatch that counts simulation time</summary>
    public void CreateStopwatchWindow() => stopwatches.Open();

    /// <summary>A warning in the middle of the screen that stays until closed. Each line of the message is a row, only one warning shows at a time</summary>
    public void CreateWarningWindow(string message)
    {
        if (warningWindow)
        {
            if (warningMessage == message)
            {
                warningWindow.transform.SetAsLastSibling();
                return;
            }
            warningWindow.Close();
        }

        Window window = CreateWindow("Warning", message.Split('\n')
            .Select(line => new Field { name = line, fieldType = FieldType.Text })
            .Append(new Field { fieldType = FieldType.Buttons, options = new[] { "Close" } })
            .ToArray());
        // Bigger than other windows so it stands out. It grows from this size in Start, so the open animation still plays
        window.transform.localScale *= WarningScale;
        Vector2 offset = new Vector2(Screen.width, Screen.height) / 2 - window.Bounds().center;
        window.transform.position += (Vector3)offset;
        window.FieldChanged += _ => window.Close();

        warningWindow = window;
        warningMessage = message;
        window.Closed += () =>
        {
            if (warningWindow == window)
                warningWindow = null;
        };
    }

    /// <summary>Brings a window to the front if it's open</summary>
    /// <returns>Whether it was open</returns>
    private static bool BringToFront(Window window)
    {
        if (!window || window.IsClosing)
            return false;

        window.transform.SetAsLastSibling();
        return true;
    }

    /// <summary>Window to edit the fluid's density and viscosity</summary>
    public void CreateFluidWindow()
    {
        if (BringToFront(fluidWindow))
            return;

        Window window = fluidWindow = CreateWindow("Fluid properties",
            new Field { 
                name = "Density", 
                fieldType = FieldType.Numeric, 
                value = api.GetDensity(), 
                min = 500, 
                max = 1500, 
                unit = "kg/m³" 
            },
            new Field { 
                name = "Viscosity", 
                fieldType = FieldType.Numeric, 
                value = api.GetViscosity(), 
                min = 0, 
                max = 5, 
                unit = "mPa·s" 
            });

        window.FieldChanged += _ =>
        {
            api.SetDensity(window.fields[0].value);
            api.SetViscosity(window.fields[1].value);
        };
        LockWhileRewound(window, 0, 1);
    }

    /// <summary>Window to edit gravity</summary>
    public void CreateGravityWindow()
    {
        if (BringToFront(gravityWindow))
            return;

        Window window = gravityWindow = CreateWindow("Gravity properties",
            new Field { 
                name = "Gravity", 
                fieldType = FieldType.Numeric, 
                value = api.GetGravity(),
                min = 0, 
                max = 25, 
                unit = "m/s²" 
            });

        window.FieldChanged += _ => api.SetGravity(window.fields[0].value);
        LockWhileRewound(window, 0);
    }

    /// <summary>Toggles for which force arrows and values are drawn, and the depth lines</summary>
    public void CreateVisualisationWindow()
    {
        if (BringToFront(visualisationWindow))
            return;

        const int Resultant = (int)BodyForce.Resultant;
        BodyForce[] forces = (BodyForce[])Enum.GetValues(typeof(BodyForce));
        int values = forces.Length;
        int depthLines = values + 2;  // After the separator

        renderApi.SetNewtonScale(api.ForceScale);

        Window window = visualisationWindow = CreateWindow("Visualisation", forces
            .Select(force => new Field { name = force.ToString(), fieldType = FieldType.Toggle, isOn = renderApi.IsForceDrawn(force) })
            .Append(new Field { name = "Values", fieldType = FieldType.Toggle, isOn = renderApi.AreForceValuesDrawn() })
            .Append(new Field { fieldType = FieldType.Separator })
            .Append(new Field { name = "Depth lines", fieldType = FieldType.Toggle, isOn = renderApi.AreDepthLinesDrawn() })
            .ToArray());

        window.FieldChanged += index =>
        {
            if (index == values)
            {
                renderApi.DrawForceValues(window.fields[values].isOn);
                return;
            }

            if (index == depthLines)
            {
                renderApi.DrawDepthLines(window.fields[depthLines].isOn);
                return;
            }

            bool turnedOn = window.fields[index].isOn;

            if (turnedOn && index == Resultant)
            {
                for (int i = 0; i < Resultant; i++)
                    window.SetToggle(i, false);
            }
            else if (turnedOn)
            {
                window.SetToggle(Resultant, false);
            }

            foreach (BodyForce force in forces)
                renderApi.DrawForce(force, window.fields[(int)force].isOn);
        };
    }

    /// <summary>Puts the dipper in the tank, with a window to switch it on and set its frequency and amplitude</summary>
    public void CreateWaveWindow()
    {
        if (waveWindow || WarnIfRewound())
            return;

        const int On = 0, Frequency = 1, Amplitude = 2;

        api.AddDipper();
        Window window = CreateWindow("Wave generator",
            new Field { name = "On", fieldType = FieldType.Toggle, isOn = false },
            new Field { name = "Frequency", fieldType = FieldType.Numeric, value = 0.15f, min = 0.05f, max = 0.25f, unit = "Hz" },
            new Field { name = "Amplitude", fieldType = FieldType.Numeric, value = 3, min = 0, max = 6, unit = "cm" });
        waveWindow = window;

        void Apply() => api.SetDipper(window.fields[On].isOn, window.fields[Frequency].value, window.fields[Amplitude].value / 100);

        Apply();
        window.FieldChanged += _ => Apply();
        LockWhileRewound(window, On, Frequency, Amplitude);

        window.Closed += () =>
        {
            api.RemoveDipper();
            waveWindow = null;
        };
    }

    /// <summary>Where the next window opens: each one a step right and down from the last, starting over after a few</summary>
    // ponytail: doesn't look at where windows are now, so a new one can cover an old one that was left in place
    private Vector3 NextWindowPosition()
    {
        // As parts of the screen's width and height, for the middle of the title bar
        Vector2 first = new(0.4f, 0.9f), step = new(0.035f, -0.05f);
        const int Steps = 8;

        int slot = windowsOpened++ % Steps;
        return new Vector3((first.x + slot * step.x) * Screen.width, (first.y + slot * step.y) * Screen.height, 0);
    }

    /// <summary>Opens a window with these fields</summary>
    internal Window CreateWindow(string title, params Field[] fields)
    {
        Window window = Instantiate(windowPrefab, NextWindowPosition(), Quaternion.identity, canvas).GetComponent<Window>();
        window.Title = title;
        window.fields.AddRange(fields);
        window.UpdateFields();
        window.DroppedOn += target => Combine(window, target);
        return window;
    }

    /// <summary>Dropping a window onto another groups them</summary>
    private void Combine(Window dragged, Window target)
    {
        if (!target.IsGroup)
        {
            Window group = CreateWindow("Objects");
            group.Groupable = true;
            group.transform.position = target.transform.position;
            group.Add(target);
            target = group;
        }

        target.Add(dragged);
    }
}
