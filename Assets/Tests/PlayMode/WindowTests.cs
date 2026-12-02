using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static PlayModeHelpers;

/// <summary>Window: minimising, setting fields from code, closing and finding the window under a point. Uses the buoyancy practical's windows</summary>
public class WindowTests
{
    private WindowManager windows;

    [UnitySetUp]
    public IEnumerator LoadPractical()
    {
        yield return LoadScene("BuoyancyPractical");
        windows = Find<WindowManager>();
    }

    /// <summary>Waits until a new window has finished growing to its full size</summary>
    private static IEnumerator Opened()
    {
        yield return new WaitForSecondsRealtime(UITheme.Current.fadeTime + 0.1f);
    }

    private IEnumerator OpenGravityWindow()
    {
        windows.CreateGravityWindow();
        yield return Opened();
    }

    private static Window Gravity => Windows("Gravity properties").Last();

    #region Minimising
    /// <summary>Minimising hides the fields and leaves just the title bar, minimising again brings them back</summary>
    [UnityTest]
    public IEnumerator ToggleMinimize_HidesAndShowsFields()
    {
        yield return OpenGravityWindow();
        Window window = Gravity;
        float height = window.Bounds().height;
        Assert.IsTrue(window.IsFieldVisible(0));

        window.ToggleMinimize();
        Assert.IsFalse(window.IsFieldVisible(0), "The field still shows");
        Assert.Less(window.Bounds().height, height, "The window didn't shrink");

        window.ToggleMinimize();
        Assert.IsTrue(window.IsFieldVisible(0), "The field didn't come back");
        Assert.AreEqual(height, window.Bounds().height, 1e-3f);
    }
    #endregion

    #region Fields
    /// <summary>SetToggle changes a toggle without raising FieldChanged, so code setting a field doesn't loop back</summary>
    [UnityTest]
    public IEnumerator SetToggle_NoFieldChanged()
    {
        windows.CreateVisualisationWindow();
        yield return Opened();
        Window window = Windows("Visualisation").Last();

        int raised = 0;
        window.FieldChanged += _ => raised++;
        bool was = window.fields[0].isOn;

        window.SetToggle(0, !was);
        yield return Frames(3);

        Assert.AreEqual(!was, window.fields[0].isOn);
        Assert.AreEqual(0, raised, "SetToggle raised FieldChanged");
    }

    /// <summary>Typing into a field raises FieldChanged once, after the frame's edits</summary>
    [UnityTest]
    public IEnumerator TypedValue_FieldChangedOnce()
    {
        yield return OpenGravityWindow();
        Window window = Gravity;
        int raised = 0;
        window.FieldChanged += _ => raised++;

        Type(FieldOf(window, 0), "5");
        Type(FieldOf(window, 0), "6");
        yield return Frames(3);

        Assert.AreEqual(1, raised, "Two edits in one frame should raise FieldChanged once");
        Assert.AreEqual(6, window.fields[0].value, 1e-4f);
    }
    #endregion

    #region Closing
    /// <summary>Closing raises Closed once and destroys the window</summary>
    [UnityTest]
    public IEnumerator Close_RaisesClosedOnce()
    {
        yield return OpenGravityWindow();
        Window window = Gravity;
        int closed = 0;
        window.Closed += () => closed++;

        window.Close();
        window.Close();
        yield return Close(window);

        Assert.AreEqual(1, closed);
        Assert.AreEqual(0, Windows("Gravity properties").Length);
    }
    #endregion

    #region Finding windows
    /// <summary>The window under a point is the newest one there</summary>
    [UnityTest]
    public IEnumerator TopmostAt_NewestWindow()
    {
        yield return OpenGravityWindow();
        windows.CreateFluidWindow();
        yield return Opened();

        Window newest = Windows("Fluid properties").Last();
        Assert.AreSame(newest, Window.TopmostAt(newest.transform.parent, newest.Bounds().center));
    }

    /// <summary>A point away from every window has no window, and a skipped window isn't found</summary>
    [UnityTest]
    public IEnumerator TopmostAt_NothingThereOrSkipped()
    {
        yield return OpenGravityWindow();
        Window window = Gravity;
        Transform canvas = window.transform.parent;

        Assert.IsNull(Window.TopmostAt(canvas, new Vector2(-1e6f, -1e6f)));
        Assert.AreNotSame(window, Window.TopmostAt(canvas, window.Bounds().center, window));
    }
    #endregion
}
