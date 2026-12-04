using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Fly camera: WASD moves, Q and E go down and up, Shift is faster, Escape frees the cursor</summary>
[RequireComponent(typeof(Camera))]
public class CameraController : MonoBehaviour
{
    /// <summary>Furthest the camera tilts up or down, in degrees</summary>
    internal const float MaxPitch = 89;

    [SerializeField] private float moveSpeed = 5f;
    [SerializeField] private float mouseSensitivity = 2f;

    private float yaw;
    private float pitch;
    private bool cameraMode;

    void Start()
    {
        SetCameraMode(true);

        Vector3 angles = transform.eulerAngles;
        yaw = angles.y;
        pitch = angles.x;
    }

    /// <summary>Locks and hides the cursor while the mouse steers the camera</summary>
    void SetCameraMode(bool on)
    {
        cameraMode = on;
        Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !on;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
            SetCameraMode(!cameraMode);
        else if (!cameraMode && Input.GetMouseButtonDown(0) && !EventSystem.current.IsPointerOverGameObject())
            SetCameraMode(true);

        if (!cameraMode)
            return;

        (yaw, pitch) = Look(yaw, pitch, Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"), mouseSensitivity);
        transform.eulerAngles = new Vector3(pitch, yaw, 0f);

        float up = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
        transform.position += Velocity(transform, Input.GetAxisRaw("Vertical"), Input.GetAxisRaw("Horizontal"), up, moveSpeed, Input.GetKey(KeyCode.LeftShift)) * Time.deltaTime;
    }

    /// <summary>Turns the view by a mouse movement. The pitch stops short of straight up and down, where the view would flip</summary>
    internal static (float yaw, float pitch) Look(float yaw, float pitch, float mouseX, float mouseY, float sensitivity)
    {
        return (yaw + mouseX * sensitivity, Mathf.Clamp(pitch - mouseY * sensitivity, -MaxPitch, MaxPitch));
    }

    /// <summary>Velocity from the movement keys, along the camera's axes. Moving diagonally is no faster, holding Shift doubles it</summary>
    /// <param name="forward">-1 to 1, backwards to forwards</param>
    /// <param name="sideways">-1 to 1, left to right</param>
    /// <param name="up">-1 to 1, down to up</param>
    internal static Vector3 Velocity(Transform camera, float forward, float sideways, float up, float speed, bool fast)
    {
        Vector3 direction = camera.forward * forward + camera.right * sideways + camera.up * up;
        return direction.normalized * (fast ? 2 * speed : speed);
    }
}
