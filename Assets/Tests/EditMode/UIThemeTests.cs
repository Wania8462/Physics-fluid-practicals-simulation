using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

/// <summary>UITheme: the palettes and their contrast. UIStyler: the colours it gives controls</summary>
public class UIThemeTests
{
    private Theme savedTheme;
    private GameObject host;

    [SetUp]
    public void SaveTheme() => savedTheme = AppSettings.theme;

    [TearDown]
    public void Restore()
    {
        AppSettings.theme = savedTheme;
        if (host)
            Object.DestroyImmediate(host);
    }

    private static void AssertColor(Color expected, Color actual)
    {
        Assert.Less(Vector4.Distance(expected, actual), 1e-4f, $"Expected {expected}, got {actual}");
    }

    #region Contrast
    /// <summary>Black on white is the most contrast there is, 21:1, either way round</summary>
    [Test]
    public void Contrast_BlackOnWhite_TwentyOne()
    {
        Assert.AreEqual(21, UITheme.Contrast(Color.black, Color.white), 1e-3f);
        Assert.AreEqual(21, UITheme.Contrast(Color.white, Color.black), 1e-3f);
    }

    /// <summary>A colour on itself has no contrast, 1:1</summary>
    [Test]
    public void Contrast_SameColour_One()
    {
        Assert.AreEqual(1, UITheme.Contrast(Color.grey, Color.grey), 1e-5f);
        Assert.AreEqual(1, UITheme.Contrast(Color.black, Color.black), 1e-5f);
    }

    /// <summary>Both built-in palettes are easy to read</summary>
    [Test]
    public void BuiltInPalettes_EasyToRead()
    {
        CollectionAssert.IsEmpty(UITheme.HardToRead(new Palette()), "Dark palette");
        CollectionAssert.IsEmpty(UITheme.HardToRead(Palette.Light()), "Light palette");
    }

    /// <summary>Text the same colour as what's behind it is reported by name</summary>
    [Test]
    public void TextSameAsPanel_Reported()
    {
        Palette colors = new();
        colors.textSecondary = colors.panel;

        var problems = UITheme.HardToRead(colors);
        Assert.AreEqual(1, problems.Count);
        StringAssert.StartsWith("textSecondary on panel has a contrast of 1", problems[0]);
    }

    /// <summary>Text with just under the minimum contrast is reported, just over it isn't</summary>
    [Test]
    public void ContrastAroundMinimum()
    {
        Palette colors = new() { panel = Color.black };

        colors.textSecondary = GreyWithContrast(UITheme.MinContrast - 0.05f);
        Assert.AreEqual(1, UITheme.HardToRead(colors).Count);

        colors.textSecondary = GreyWithContrast(UITheme.MinContrast + 0.05f);
        CollectionAssert.IsEmpty(UITheme.HardToRead(colors));
    }

    /// <summary>The grey that has this contrast against black</summary>
    private static Color GreyWithContrast(float contrast)
    {
        // Contrast against black is (brightness + 0.05) / 0.05, and a grey's brightness is its linear value
        float linear = contrast * 0.05f - 0.05f;
        return new Color(linear, linear, linear).gamma;
    }
    #endregion

    #region Theme colours
    /// <summary>Colors gives the palette of the theme picked in the settings</summary>
    [Test]
    public void Colors_FollowTheme()
    {
        AppSettings.theme = Theme.Light;
        Assert.AreSame(UITheme.Current.lightColors, UITheme.Colors);

        AppSettings.theme = Theme.Dark;
        Assert.AreSame(UITheme.Current.darkColors, UITheme.Colors);
    }

    /// <summary>Towards leaves a colour alone at 0, reaches the text colour at 1, and is always opaque</summary>
    [TestCase(Theme.Dark)]
    [TestCase(Theme.Light)]
    public void Towards_BlendsToTextColour(Theme theme)
    {
        AppSettings.theme = theme;
        Color halfSeeThrough = new(1, 0, 0, 0.5f);
        Color text = UITheme.Colors.textPrimary;

        AssertColor(new Color(1, 0, 0, 1), UIStyler.Towards(halfSeeThrough, 0));
        AssertColor(new Color(text.r, text.g, text.b, 1), UIStyler.Towards(halfSeeThrough, 1));
        AssertColor(new Color(Mathf.Lerp(1, text.r, 0.5f), Mathf.Lerp(0, text.g, 0.5f), Mathf.Lerp(0, text.b, 0.5f), 1), UIStyler.Towards(halfSeeThrough, 0.5f));
    }

    /// <summary>Tint gives a control its colour, a little towards the text colour under the mouse and more when pressed, and see-through when disabled</summary>
    [Test]
    public void Tint_SetsControlColours()
    {
        host = new GameObject("Tinted button", typeof(RectTransform));
        Image image = host.AddComponent<Image>();
        image.color = Color.blue;
        Button button = host.AddComponent<Button>();
        button.targetGraphic = image;

        UIStyler.Tint(button, Color.red);

        Assert.AreEqual(Selectable.Transition.ColorTint, button.transition);
        AssertColor(Color.white, image.color);
        AssertColor(Color.red, button.colors.normalColor);
        AssertColor(UIStyler.Towards(Color.red, UIStyler.HoverBlend), button.colors.highlightedColor);
        AssertColor(UIStyler.Towards(Color.red, UIStyler.PressBlend), button.colors.pressedColor);
        Assert.AreEqual(UIStyler.DisabledAlpha, button.colors.disabledColor.a, 1e-5f);
    }

    /// <summary>A control with no graphic still gets its colours</summary>
    [Test]
    public void Tint_NoGraphic_StillSetsColours()
    {
        host = new GameObject("Bare button", typeof(RectTransform));
        Button button = host.AddComponent<Button>();
        button.targetGraphic = null;

        Assert.DoesNotThrow(() => UIStyler.Tint(button, Color.green));
        AssertColor(Color.green, button.colors.normalColor);
    }
    #endregion
}
