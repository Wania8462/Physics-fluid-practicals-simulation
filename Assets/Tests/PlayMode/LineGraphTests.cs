using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>LineGraph: drawing lines of readings into its texture</summary>
public class LineGraphTests
{
    private const int Width = LineGraph.TextureWidth, Height = LineGraph.TextureHeight;
    private const int MiddleX = Width / 2, MiddleY = Height / 2;
    private static readonly Color32 Red = new(255, 0, 0, 255), Green = new(0, 255, 0, 255);

    private GameObject host;
    private LineGraph graph;

    [SetUp]
    public void CreateGraph()
    {
        host = new GameObject("Test graph", typeof(RectTransform));
        graph = host.AddComponent<LineGraph>();
    }

    [UnityTearDown]
    public IEnumerator DestroyGraph()
    {
        Object.Destroy(host);
        yield return null;
    }

    private Color32[] Pixels() => ((Texture2D)graph.texture).GetPixels32();

    /// <summary>Whether any texel in this column, between these rows, is this colour</summary>
    private bool ColumnHas(int x, Color32 colour, int fromY = 0, int toY = Height - 1)
    {
        Color32[] pixels = Pixels();
        for (int y = Mathf.Max(fromY, 0); y <= Mathf.Min(toY, Height - 1); y++)
        {
            Color32 pixel = pixels[y * Width + x];
            if (pixel.r == colour.r && pixel.g == colour.g && pixel.b == colour.b && pixel.a == colour.a)
                return true;
        }
        return false;
    }

    #region Normal
    /// <summary>A line from the bottom left to the top right passes through the middle</summary>
    [Test]
    public void Diagonal_ThroughMiddle()
    {
        graph.Show(new[] { new[] { new Vector2(-10, 0), new Vector2(0, 10) } }, 10, 0, 10);
        Assert.IsTrue(ColumnHas(MiddleX, Red, MiddleY - 3, MiddleY + 3));
        Assert.IsFalse(ColumnHas(MiddleX, Red, MiddleY + 20), "The line went somewhere it shouldn't");
    }

    /// <summary>The frame is drawn round the edge, and the inside is clear where there's no line</summary>
    [Test]
    public void Frame_AroundEdge()
    {
        graph.Show(new Vector2[0][], 10, 0, 10);
        Color32[] pixels = Pixels();

        Assert.AreEqual(255, pixels[MiddleY * Width].a, "Left edge");
        Assert.AreEqual(255, pixels[MiddleY * Width + Width - 1].a, "Right edge");
        Assert.AreEqual(255, pixels[MiddleX].a, "Bottom edge");
        Assert.AreEqual(255, pixels[(Height - 1) * Width + MiddleX].a, "Top edge");
        Assert.AreEqual(0, pixels[MiddleY * Width + MiddleX].a, "The middle isn't clear");
    }

    /// <summary>The second line is drawn in a different colour</summary>
    [Test]
    public void SecondLine_Green()
    {
        Vector2[] low = { new(-10, 2), new(0, 2) }, high = { new(-10, 8), new(0, 8) };
        graph.Show(new[] { low, high }, 10, 0, 10);

        Assert.IsTrue(ColumnHas(MiddleX, Red, 0, MiddleY));
        Assert.IsTrue(ColumnHas(MiddleX, Green, MiddleY));
    }

    /// <summary>Drawing again clears what was drawn before</summary>
    [Test]
    public void Redraw_ClearsOldLines()
    {
        graph.Show(new[] { new[] { new Vector2(-10, 2), new Vector2(0, 2) } }, 10, 0, 10);
        graph.Show(new[] { new[] { new Vector2(-10, 8), new Vector2(0, 8) } }, 10, 0, 10);
        Assert.IsFalse(ColumnHas(MiddleX, Red, 0, MiddleY), "The old line is still there");
    }
    #endregion

    #region Boundary
    /// <summary>When every value is the same, so the range is 0, the line goes across the middle</summary>
    [Test]
    public void NoRange_FlatLineAcrossMiddle()
    {
        graph.Show(new[] { new[] { new Vector2(-10, 5), new Vector2(0, 5) } }, 10, 5, 5);
        Assert.IsTrue(ColumnHas(MiddleX, Red, MiddleY - 3, MiddleY + 3));
    }

    /// <summary>Points older than the graph's span run off its left edge</summary>
    [Test]
    public void OlderThanSpan_ClippedAtLeftEdge()
    {
        graph.Show(new[] { new[] { new Vector2(-20, 5), new Vector2(0, 5) } }, 10, 0, 10);
        Assert.IsTrue(ColumnHas(1, Red) || ColumnHas(2, Red));
        Assert.IsTrue(ColumnHas(MiddleX, Red));
    }

    /// <summary>A line of a single point, or no lines at all, draws nothing</summary>
    [Test]
    public void TooFewPoints_NothingDrawn()
    {
        graph.Show(new[] { new[] { new Vector2(-5, 5) }, new Vector2[0] }, 10, 0, 10);
        Assert.IsFalse(ColumnHas(Width / 4, Red));
        Assert.IsFalse(ColumnHas(MiddleX, Red));
    }
    #endregion

    #region Erroneous
    /// <summary>Lines next to a point that isn't a number are left out, the rest is still drawn</summary>
    [Test]
    public void NotANumberPoint_Skipped()
    {
        Vector2[] line = { new(-10, 2), new(-8, 2), new(-5, float.NaN), new(-3, float.PositiveInfinity), new(0, 2) };
        graph.Show(new[] { line }, 10, 0, 10);

        Assert.IsTrue(ColumnHas(Width / 20, Red), "The good part wasn't drawn");
        Assert.IsFalse(ColumnHas(MiddleX, Red), "A line was drawn to a point that isn't a number");
    }

    /// <summary>A span of 0 or less, or not a real number, has no time axis</summary>
    [TestCase(0)]
    [TestCase(-10)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void BadSeconds_Throws(float seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.Show(new Vector2[0][], seconds, 0, 10));
    }

    /// <summary>Null lines are rejected</summary>
    [Test]
    public void NullLines_Throws()
    {
        Assert.Catch(() => graph.Show(null, 10, 0, 10));
    }
    #endregion
}
