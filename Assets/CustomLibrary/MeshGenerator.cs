using System;
using Unity.Mathematics;
using UnityEngine;

/// <summary>Builds simple meshes in code</summary>
public static class MeshGenerator
{
    /// <summary>Rectangle centred on the origin</summary>
    public static Mesh Rectangle(float width, float height)
    {
        Vector3[] verticies = new Vector3[]
        {
                new(-0.5f * width, 0.5f * height),
                new(0.5f * width, 0.5f * height),
                new(-0.5f * width, -0.5f * height),
                new(0.5f * width, -0.5f * height)
        };

        int[] triangles = new int[] { 2, 0, 1, 3, 2, 1 };
        Mesh mesh = new()
        {
            vertices = verticies,
            triangles = triangles
        };

        return mesh;
    }

    /// <summary>The 12 edges of a box centred on the origin, as lines</summary>
    public static Mesh WireBox(float3 size)
    {
        float3 h = size / 2;

        Vector3[] verticies = new Vector3[]
        {
                new(-h.x, -h.y, -h.z), new(h.x, -h.y, -h.z), new(h.x, -h.y, h.z), new(-h.x, -h.y, h.z),
                new(-h.x, h.y, -h.z), new(h.x, h.y, -h.z), new(h.x, h.y, h.z), new(-h.x, h.y, h.z)
        };

        int[] lines = new int[]
        {
            0, 1, 1, 2, 2, 3, 3, 0,
            4, 5, 5, 6, 6, 7, 7, 4,
            0, 4, 1, 5, 2, 6, 3, 7
        };

        Mesh mesh = new() { vertices = verticies };
        mesh.SetIndices(lines, MeshTopology.Lines, 0);

        return mesh;
    }

    /// <summary>Flat disc in the XY plane, null for a bad radius or resolution</summary>
    public static Mesh Circle(float radius, int resolution)
    {
        if (radius <= 0)
        {
            Debug.LogError($"Mesh generator: Mesh can't have radius of {radius}");
            return null;
        }

        if (resolution <= 0)
        {
            Debug.LogError($"Mesh generator: Mesh can't have resolution of {resolution}");
            return null;
        }

        Vector3[] verticies = new Vector3[4 * resolution + 1];
        int[] triangles = new int[resolution * 12];

        verticies[0] = new(0, 0);

        for (int i = 1; i < verticies.Length; i++)
        {
            verticies[i] = new((float)(radius * Math.Cos(Math.PI * (i - 1) / resolution / 2)),
                               (float)(radius * Math.Sin(Math.PI * (i - 1) / resolution / 2)),
                               0);
        }

        int v = 1;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            triangles[i] = 0;
            triangles[i + 1] = v + 1;
            triangles[i + 2] = v;
            v += 1;
        }

        triangles[^2] = 1;

        Mesh mesh = new()
        {
            vertices = verticies,
            triangles = triangles
        };

        return mesh;
    }
}