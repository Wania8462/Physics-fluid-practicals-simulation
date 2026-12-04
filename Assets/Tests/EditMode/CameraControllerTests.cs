using NUnit.Framework;
using UnityEngine;

/// <summary>CameraController's maths: turning with the mouse and moving with the keys</summary>
public class CameraControllerTests
{
    private const float Speed = 5;

    private GameObject cameraObject;

    [SetUp]
    public void CreateCamera() => cameraObject = new GameObject("Test camera");

    [TearDown]
    public void DestroyCamera() => Object.DestroyImmediate(cameraObject);

    private static void AssertNear(Vector3 expected, Vector3 actual)
    {
        Assert.Less(Vector3.Distance(expected, actual), 1e-4f, $"Expected {expected}, got {actual}");
    }

    #region Looking
    /// <summary>Moving the mouse right turns right, moving it up looks up, scaled by the sensitivity</summary>
    [Test]
    public void Look_FollowsMouse()
    {
        Assert.AreEqual((2f, 0f), CameraController.Look(0, 0, 1, 0, 2));
        Assert.AreEqual((0f, -2f), CameraController.Look(0, 0, 0, 1, 2));
        Assert.AreEqual((10f, 20f), CameraController.Look(10, 20, 0, 0, 2));
    }

    /// <summary>The pitch stops at the limit looking up or down, and a pitch exactly at it is kept</summary>
    [TestCase(80, -10, CameraController.MaxPitch)]
    [TestCase(-80, 10, -CameraController.MaxPitch)]
    [TestCase(0, -1000, CameraController.MaxPitch)]
    [TestCase(CameraController.MaxPitch, 0, CameraController.MaxPitch)]
    public void Look_PitchStopsAtLimit(float pitch, float mouseY, float expected)
    {
        Assert.AreEqual(expected, CameraController.Look(0, pitch, 0, mouseY, 1).pitch);
    }

    /// <summary>Turning sideways has no limit, so the camera can spin all the way round</summary>
    [Test]
    public void Look_YawUnlimited()
    {
        Assert.AreEqual(720, CameraController.Look(0, 0, 720, 0, 1).yaw);
    }
    #endregion

    #region Moving
    /// <summary>Each key moves along the camera's own axis at the set speed</summary>
    [Test]
    public void Velocity_AlongCameraAxes()
    {
        Transform camera = cameraObject.transform;
        AssertNear(new Vector3(0, 0, Speed), CameraController.Velocity(camera, 1, 0, 0, Speed, false));
        AssertNear(new Vector3(-Speed, 0, 0), CameraController.Velocity(camera, 0, -1, 0, Speed, false));
        AssertNear(new Vector3(0, Speed, 0), CameraController.Velocity(camera, 0, 0, 1, Speed, false));
    }

    /// <summary>A turned camera moves the way it faces</summary>
    [Test]
    public void Velocity_TurnedCamera_MovesWhereItFaces()
    {
        cameraObject.transform.rotation = Quaternion.Euler(0, 90, 0);
        AssertNear(new Vector3(Speed, 0, 0), CameraController.Velocity(cameraObject.transform, 1, 0, 0, Speed, false));
    }

    /// <summary>Moving diagonally, or on all three axes at once, is no faster</summary>
    [TestCase(1, 1, 0)]
    [TestCase(1, -1, 1)]
    public void Velocity_SeveralKeys_SameSpeed(float forward, float sideways, float up)
    {
        Assert.AreEqual(Speed, CameraController.Velocity(cameraObject.transform, forward, sideways, up, Speed, false).magnitude, 1e-4f);
    }

    /// <summary>Holding Shift doubles the speed</summary>
    [Test]
    public void Velocity_Fast_Doubles()
    {
        Assert.AreEqual(2 * Speed, CameraController.Velocity(cameraObject.transform, 1, 0, 0, Speed, true).magnitude, 1e-4f);
    }

    /// <summary>With no keys held the camera stays still, even with Shift held</summary>
    [Test]
    public void Velocity_NoKeys_Still()
    {
        AssertNear(Vector3.zero, CameraController.Velocity(cameraObject.transform, 0, 0, 0, Speed, true));
    }
    #endregion
}
