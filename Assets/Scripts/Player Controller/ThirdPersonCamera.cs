using UnityEngine;

/// <summary>
/// Third-person camera pivot controller.
/// Attach to the CameraPivot (empty GameObject).
/// Place the Main Camera as a child of CameraPivot with a negative local Z offset
/// (e.g. local position 0, 1.5, -5).
///
/// Inspector wiring:
///   - playerController → drag the Player GameObject
///   - cameraTransform  → drag the Main Camera (child of this pivot)
/// </summary>
public class ThirdPersonCamera : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerController playerController;
    [SerializeField] private Transform        cameraTransform;   // the actual Camera child

    [Header("Sensitivity")]
    [SerializeField] private float mouseSensitivity   = 0.15f;
    [SerializeField] private float gamepadSensitivity = 120f;

    [Header("Pitch Limits (degrees)")]
    [SerializeField] private float pitchMin = -35f;
    [SerializeField] private float pitchMax =  60f;

    [Header("Follow")]
    [SerializeField] private Vector3 pivotOffset     = new Vector3(0f, 1.6f, 0f);
    [SerializeField] private float   followSmoothTime = 0.05f;

    [Header("Zoom")]
    [SerializeField] private float zoomMin             = 1f;
    [SerializeField] private float zoomMax             = 15f;
    [SerializeField] private float zoomDefault         = 5f;
    [SerializeField] private float mouseZoomSpeed      = 3f;   // distance units per scroll notch
    [SerializeField] private float gamepadZoomSpeed    = 5f;   // distance units per second
    [SerializeField] private float zoomSmoothTime      = 0.15f;

    [Header("Cursor")]
    [SerializeField] private bool lockCursor = true;

    // -------------------------------------------------------------------------
    // Private state
    // -------------------------------------------------------------------------

    private float   yaw;
    private float   pitch;
    private Vector3 followVelocity;

    private float   targetZoom;
    private float   currentZoom;
    private float   zoomVelocity;

    // -------------------------------------------------------------------------
    // Unity lifecycle
    // -------------------------------------------------------------------------

    private void Start()
    {
        SetCursorState(lockCursor);

        yaw   = transform.eulerAngles.y;
        pitch = transform.eulerAngles.x;

        targetZoom  = zoomDefault;
        currentZoom = zoomDefault;

        ApplyZoom();
    }

    private void LateUpdate()
    {
        if (playerController == null) return;

        Rotate();
        Follow();
        Zoom();
    }

    // -------------------------------------------------------------------------
    // Systems
    // -------------------------------------------------------------------------

    private void Rotate()
    {
        Vector2 look = playerController.LookInput;

        if (look.sqrMagnitude < 0.001f) return;

        if (playerController.IsGamepadLook)
        {
            yaw   += look.x * gamepadSensitivity * Time.deltaTime;
            pitch -= look.y * gamepadSensitivity * Time.deltaTime;
        }
        else
        {
            yaw   += look.x * mouseSensitivity;
            pitch -= look.y * mouseSensitivity;
        }

        pitch = Mathf.Clamp(pitch, pitchMin, pitchMax);
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    private void Follow()
    {
        Vector3 target = playerController.transform.position + pivotOffset;

        transform.position = Vector3.SmoothDamp(
            transform.position,
            target,
            ref followVelocity,
            followSmoothTime);
    }

    private void Zoom()
    {
        float zoomInput = playerController.ZoomInput;

        if (Mathf.Abs(zoomInput) > 0.001f)
        {
            if (playerController.IsGamepadLook)
            {
                // D-pad Y: -1..1, continuous — scale by time
                targetZoom -= zoomInput * gamepadZoomSpeed * Time.deltaTime;
            }
            else
            {
                // Mouse scroll: normalised -1..1 per notch — no deltaTime needed
                targetZoom -= zoomInput * mouseZoomSpeed;
            }

            targetZoom = Mathf.Clamp(targetZoom, zoomMin, zoomMax);
        }

        // Smooth the actual zoom toward the target
        currentZoom = Mathf.SmoothDamp(currentZoom, targetZoom, ref zoomVelocity, zoomSmoothTime);
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        if (cameraTransform == null) return;

        Vector3 localPos = cameraTransform.localPosition;
        localPos.z = -currentZoom;
        cameraTransform.localPosition = localPos;
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static void SetCursorState(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible   = !locked;
    }

    private void Update()
    {
        if (UnityEngine.InputSystem.Keyboard.current != null &&
            UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            lockCursor = !lockCursor;
            SetCursorState(lockCursor);
        }
    }
}
