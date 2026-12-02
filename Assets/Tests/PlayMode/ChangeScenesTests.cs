using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using static PlayModeHelpers;

/// <summary>ChangeScenes: each menu button opens its scene, so a renamed scene or one missing from the build is caught</summary>
public class ChangeScenesTests
{
    /// <summary>Clicks a button on a ChangeScenes and waits for the scene to open</summary>
    private static IEnumerator Opens(Action<ChangeScenes> click, string scene)
    {
        ChangeScenes buttons = new GameObject("Scene buttons").AddComponent<ChangeScenes>();
        click(buttons);
        yield return WaitUntil(() => SceneManager.GetActiveScene().name == scene, $"{scene} didn't open");
    }

    [UnityTest]
    public IEnumerator MainMenu_Opens() => Opens(buttons => buttons.MainMenu(), "MainMenu");

    [UnityTest]
    public IEnumerator BuoyancyPractical_Opens() => Opens(buttons => buttons.BuoyancyPractical(), "BuoyancyPractical");

    [UnityTest]
    public IEnumerator WavesPractical_Opens() => Opens(buttons => buttons.WavesPractical(), "WavesPractical");

    [UnityTest]
    public IEnumerator Settings_Opens() => Opens(buttons => buttons.Settings(), "SettingsScene");
}
