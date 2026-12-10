using System;
using UnityEngine;

public enum Performace
{
    Low,
    Medium,
    High
}

public enum Theme
{
    Dark,
    Light
}

public enum Units
{
    UK,
    Metric,
    Imperial
}

public enum ColorblindFilter
{
    None,
    FilterA,
    FilterB
}

/// <summary>App-wide settings chosen on the settings screen, saved between runs by name</summary>
public static class AppSettings
{
    internal const string PerformanceKey = "Settings.Performance";
    internal const string ThemeKey = "Settings.Theme";
    internal const string UnitsKey = "Settings.Units";
    internal const string ColorblindFilterKey = "Settings.ColorblindFilter";

    internal const Performace DefaultPerformance = Performace.Medium;
    internal const Theme DefaultTheme = Theme.Dark;
    internal const Units DefaultUnits = Units.UK;
    internal const ColorblindFilter DefaultColorblindFilter = ColorblindFilter.None;

    // TEMPORARY: the property is only here to put breakpoints on. Turn it back into a plain field afterwards
    private static Performace _performace = DefaultPerformance;
    public static Performace performace
    {
        get => _performace;
        set => _performace = value;
    }
    public static Theme theme = DefaultTheme;
    public static Units units = DefaultUnits;
    public static ColorblindFilter colorblindFilter = DefaultColorblindFilter;

    /// <summary>Loads the saved settings when the app starts. The editor starts from the defaults instead</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void LoadOnStart()
    {
#if UNITY_EDITOR
        performace = DefaultPerformance;
        theme = DefaultTheme;
        units = DefaultUnits;
        colorblindFilter = DefaultColorblindFilter;
#else
        Load();
#endif
    }

    /// <summary>Reads the saved settings. A missing or unreadable one goes back to its default</summary>
    public static void Load()
    {
        performace = Read(PerformanceKey, DefaultPerformance);
        theme = Read(ThemeKey, DefaultTheme);
        units = Read(UnitsKey, DefaultUnits);
        colorblindFilter = Read(ColorblindFilterKey, DefaultColorblindFilter);
    }

    /// <summary>Saves every setting</summary>
    public static void Save()
    {
        PlayerPrefs.SetString(PerformanceKey, performace.ToString());
        PlayerPrefs.SetString(ThemeKey, theme.ToString());
        PlayerPrefs.SetString(UnitsKey, units.ToString());
        PlayerPrefs.SetString(ColorblindFilterKey, colorblindFilter.ToString());
        PlayerPrefs.Save();
    }

    /// <summary>The saved enum value's name, or fallback if it's missing or names no value</summary>
    private static T Read<T>(string key, T fallback) where T : struct, Enum
    {
        // TryParse also takes numbers such as "99", so IsDefined rules out values the enum doesn't have
        return Enum.TryParse(PlayerPrefs.GetString(key, ""), out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
    }
}
