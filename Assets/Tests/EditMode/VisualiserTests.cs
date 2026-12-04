using NUnit.Framework;
using UnityEngine;

/// <summary>Visualiser's ruler maths: how many marks a ruler gets, how they're drawn and where its numbers go</summary>
public class VisualiserTests
{
    /// <summary>A ruler 12 wide, with marks every 2 sim units</summary>
    private static RulerDrawing Ruler(float length, float centimetre = 2) => new()
    {
        size = new Vector3(12, 1.5f, length),
        centimetre = centimetre
    };

    #region Centimetres
    /// <summary>A ruler gets a mark for each whole centimetre</summary>
    [TestCase(100, 2, 50)]
    [TestCase(101, 2, 50)]
    [TestCase(99.9f, 2, 49)]
    public void RulerCentimetres_WholeCentimetres(float length, float centimetre, int expected)
    {
        Assert.AreEqual(expected, Visualiser.RulerCentimetres(Ruler(length, centimetre)));
    }

    /// <summary>A ruler of exactly n cm counts n, even when float rounding makes its length a hair short</summary>
    [TestCase(0.1f)]
    [TestCase(1.1f)]
    [TestCase(2f / 3)]
    public void RulerCentimetres_ExactLength_NotRoundedDown(float centimetre)
    {
        for (int n = 1; n <= 100; n++)
            Assert.AreEqual(n, Visualiser.RulerCentimetres(Ruler(n * centimetre, centimetre)), $"A {n} cm ruler");
    }

    /// <summary>A ruler shorter than a centimetre, or of no length, has only its 0 mark</summary>
    [TestCase(1.9f)]
    [TestCase(0)]
    public void RulerCentimetres_UnderOneCentimetre_Zero(float length)
    {
        Assert.AreEqual(0, Visualiser.RulerCentimetres(Ruler(length)));
    }
    #endregion

    #region Marks
    /// <summary>A mark at every centimetre including 0, each a quad of 4 corners and 2 triangles</summary>
    [TestCase(0)]
    [TestCase(10)]
    [TestCase(37)]
    public void BuildRulerMarkMesh_OneQuadPerCentimetre(int centimetres)
    {
        Mesh mesh = new();
        try
        {
            Visualiser.BuildRulerMarkMesh(mesh, Ruler(centimetres * 2), centimetres);
            Assert.AreEqual(4 * (centimetres + 1), mesh.vertexCount);
            Assert.AreEqual(6 * (centimetres + 1), mesh.triangles.Length);
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }

    /// <summary>Marks reach half across the ruler every 10 cm, 0.35 of it every 5, and 0.2 otherwise, from its edge at x = 6</summary>
    [TestCase(0, 0.5f)]
    [TestCase(1, 0.2f)]
    [TestCase(5, 0.35f)]
    [TestCase(10, 0.5f)]
    [TestCase(15, 0.35f)]
    public void BuildRulerMarkMesh_MarkLengths(int mark, float reach)
    {
        Mesh mesh = new();
        try
        {
            Visualiser.BuildRulerMarkMesh(mesh, Ruler(40), 20);
            Vector3[] vertices = mesh.vertices;

            Assert.AreEqual(6, vertices[4 * mark].x, 1e-5f, "Marks start at the ruler's edge");
            Assert.AreEqual(6 - reach * 12, vertices[4 * mark + 1].x, 1e-5f);
            Assert.AreEqual(mark * 2, (vertices[4 * mark].z + vertices[4 * mark + 3].z) / 2, 1e-5f, "The mark is centred on its centimetre");
        }
        finally
        {
            Object.DestroyImmediate(mesh);
        }
    }
    #endregion

    #region Numbers
    /// <summary>A number in the middle of the ruler sits at its mark, every 5 cm</summary>
    [TestCase(1, 10)]
    [TestCase(4, 40)]
    public void RulerNumberPosition_AtItsMark(int index, float expected)
    {
        Assert.AreEqual(expected, Visualiser.RulerNumberPosition(Ruler(100), index, 2), 1e-5f);
    }

    /// <summary>Numbers at the ruler's ends are moved in so they don't hang off it</summary>
    [Test]
    public void RulerNumberPosition_AtEnds_MovedIn()
    {
        float inset = 2 + Visualiser.RulerNumberEndMargin;
        Assert.AreEqual(inset, Visualiser.RulerNumberPosition(Ruler(100), 0, 2), 1e-5f);
        Assert.AreEqual(100 - inset, Visualiser.RulerNumberPosition(Ruler(100), 10, 2), 1e-5f);
    }

    /// <summary>A mark exactly at the inset isn't moved</summary>
    [Test]
    public void RulerNumberPosition_MarkAtInset_Kept()
    {
        // The first number after 0 is at 5 cm = 10 sim units, the same as this inset
        Assert.AreEqual(10, Visualiser.RulerNumberPosition(Ruler(100), 1, 10 - Visualiser.RulerNumberEndMargin), 1e-5f);
    }

    /// <summary>On a ruler too short for a number the number still starts at the inset, past the far end, rather than before 0</summary>
    [Test]
    public void RulerNumberPosition_RulerShorterThanNumber_AtInset()
    {
        float inset = 2 + Visualiser.RulerNumberEndMargin;
        Assert.AreEqual(inset, Visualiser.RulerNumberPosition(Ruler(3), 0, 2), 1e-5f);
    }
    #endregion
}
