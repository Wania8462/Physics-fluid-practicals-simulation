using System.Collections.Generic;

/// <summary>Stopwatch windows, which count simulation time</summary>
internal class StopwatchWindows
{
    /// <summary>Field indices of a stopwatch window, and the buttons in its row</summary>
    private const int StopwatchTime = 0, StopwatchButtons = 1;
    private const int StartStopButton = 0;

    /// <summary>One open stopwatch</summary>
    private class Stopwatch
    {
        public Window window;
        public bool running;
        /// <summary>Simulation time when it last started</summary>
        public float startedAt;
        /// <summary>Time counted before it last started</summary>
        public float counted;
    }

    private readonly WindowManager windows;
    private readonly SimulationAPI api;
    private readonly List<Stopwatch> stopwatches = new();

    public StopwatchWindows(WindowManager windows, SimulationAPI api)
    {
        this.windows = windows;
        this.api = api;
    }

    /// <summary>Opens a new stopwatch</summary>
    public void Open()
    {
        Stopwatch stopwatch = new()
        {
            window = windows.CreateWindow("Stopwatch",
                new Field { name = "Time", fieldType = FieldType.Readout, unit = "s", format = "0.00" },
                new Field { fieldType = FieldType.Buttons, options = new[] { "Start", "Reset" } })
        };
        stopwatches.Add(stopwatch);

        stopwatch.window.FieldChanged += _ => OnButton(stopwatch);
        stopwatch.window.Closed += () => stopwatches.Remove(stopwatch);
    }

    public void Update()
    {
        foreach (Stopwatch stopwatch in stopwatches)
        {
            if (stopwatch.running)
                Show(stopwatch);
        }
    }

    /// <summary>Start/Stop starts or holds the count. Reset stops it and clears it</summary>
    private void OnButton(Stopwatch stopwatch)
    {
        Field buttons = stopwatch.window.fields[StopwatchButtons];
        float now = api.GetSimulationTime();

        if (buttons.selected == StartStopButton)
        {
            if (stopwatch.running)
                stopwatch.counted += Elapsed(stopwatch, now);
            else
                stopwatch.startedAt = now;

            stopwatch.running = !stopwatch.running;
        }
        else
        {
            stopwatch.running = false;
            stopwatch.counted = 0;
        }

        buttons.options = new[] { stopwatch.running ? "Stop" : "Start", "Reset" };
        stopwatch.window.SetField(StopwatchButtons, buttons);
        Show(stopwatch);
    }

    /// <summary>Writes the stopwatch's time to its window. A hidden reading isn't written</summary>
    private void Show(Stopwatch stopwatch)
    {
        if (!stopwatch.window.IsFieldVisible(StopwatchTime))
            return;

        Field time = stopwatch.window.fields[StopwatchTime];
        time.value = stopwatch.counted + (stopwatch.running ? Elapsed(stopwatch, api.GetSimulationTime()) : 0);
        stopwatch.window.SetField(StopwatchTime, time);
    }

    /// <summary>Time since it last started. Rewinding to before then counts as none</summary>
    private static float Elapsed(Stopwatch stopwatch, float now) => System.Math.Max(0, now - stopwatch.startedAt);
}
