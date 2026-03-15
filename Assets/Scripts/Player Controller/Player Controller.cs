using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Scalable third-person player controller using Unity's New Input System.
/// Supports keyboard/mouse and Xbox gamepad out of the box.
///
/// Scene setup:
///   Player (this script + CharacterController)
///     └── GroundCheck  (empty child at the player's feet, Y = 0)
///   CameraPivot (ThirdPersonCamera script, sibling of Player)
///     └── Main Camera  (local position: 0, 1.5, -5 — adjust to taste)
///
/// Inspector wiring:
///   - inputActionsAsset → drag Assets/InputSystem_Actions.inputactions here
///   - cameraPivot       → drag the CameraPivot GameObject
///   - groundCheck       → drag the GroundCheck child
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    // -------------------------------------------------------------------------
    // Inspector-exposed settings
    // -------------------------------------------------------------------------

    [Header("Input")]
    [SerializeField] private InputActionAsset inputActionsAsset; // drag InputSystem_Actions.inputactions here

    [Header("Movement")]
    [SerializeField] private float walkSpeed   = 5f;
    [SerializeField] private float sprintSpeed = 10f;
    [SerializeField] private float crouchSpeed = 2.5f;

    [Header("Jump & Gravity")]
    [SerializeField] private float jumpHeight = 1.5f;
    [SerializeField] private float gravity    = -20f;   // units/s²

    [Header("Rotation")]
    [SerializeField] private float rotationSmoothTime = 0.10f;

    [Header("Crouch")]
    [SerializeField] private float standingHeight        = 2f;
    [SerializeField] private float crouchingHeight       = 1f;
    [SerializeField] private float crouchTransitionSpeed = 8f;

    [Header("Ground Detection")]
    [SerializeField] private Transform groundCheck;
    [SerializeField] private float     groundCheckRadius = 0.28f;
    [SerializeField] private LayerMask groundMask        = ~0;

    [Header("References")]
    [SerializeField] private Transform cameraPivot;

    // -------------------------------------------------------------------------
    // Public read-only state (consumed by ThirdPersonCamera and PlayerAnimatorController)
    // -------------------------------------------------------------------------

    public Vector2 LookInput     { get; private set; }
    public bool    IsGamepadLook { get; private set; }

    /// <summary>Raw WASD/stick input this frame, –1..1 on each axis.</summary>
    public Vector2 MoveInput   => moveInput;
    public bool    IsSprinting => isSprinting;
    public bool    IsCrouching => isCrouching;
    public bool    IsGrounded  => isGrounded;

    /// <summary>Zoom input this frame. Mouse scroll: –1..1 normalised. Gamepad D-pad Y: –1..1.</summary>
    public float ZoomInput { get; private set; }

    /// <summary>Fired the moment a jump is executed — more reliable than polling IsGrounded.</summary>
    public event System.Action OnJumped;

    // -------------------------------------------------------------------------
    // Private — input actions
    // -------------------------------------------------------------------------

    private InputAction moveAction;
    private InputAction lookAction;
    private InputAction jumpAction;
    private InputAction sprintAction;
    private InputAction crouchAction;
    private InputAction zoomAction;

    // -------------------------------------------------------------------------
    // Private — movement state
    // -------------------------------------------------------------------------

    private CharacterController cc;

    private Vector2 moveInput;
    private bool    jumpQueued;
    private bool    isSprinting;
    private bool    isCrouching;

    private Vector3 verticalVelocity;
    private bool    isGrounded;

    private float   targetYaw;
    private float   yawVelocity;

    // Prevents IsGrounded flipping back to true the same frame a jump fires
    private float groundedCooldown;
    private const float JumpGroundCooldown = 0.3f;

    // Cached from the CharacterController at startup so crouch math is always correct
    private float   originalHeight;
    private Vector3 originalCenter;

    // -------------------------------------------------------------------------
    // Unity lifecycle
    // -------------------------------------------------------------------------

    private void Awake()
    {
        cc = GetComponent<CharacterController>();

        // Cache the CharacterController's configured height/center so crouch math
        // stays correct regardless of what values are set in the Inspector.
        originalHeight = cc.height;
        originalCenter = cc.center;

        // Locate the "Player" action map inside the asset and cache each action
        var playerMap = inputActionsAsset.FindActionMap("Player", throwIfNotFound: true);
        moveAction   = playerMap.FindAction("Move",   throwIfNotFound: true);
        lookAction   = playerMap.FindAction("Look",   throwIfNotFound: true);
        jumpAction   = playerMap.FindAction("Jump",   throwIfNotFound: true);
        sprintAction = playerMap.FindAction("Sprint", throwIfNotFound: true);
        crouchAction = playerMap.FindAction("Crouch", throwIfNotFound: true);
        zoomAction   = playerMap.FindAction("Zoom",   throwIfNotFound: true);
    }

    private void OnEnable()
    {
        moveAction.Enable();
        lookAction.Enable();
        jumpAction.Enable();
        sprintAction.Enable();
        crouchAction.Enable();
        zoomAction.Enable();

        jumpAction.performed   += OnJump;
        sprintAction.performed += _ => { isSprinting = true; isCrouching = false; };
        sprintAction.canceled  += _ => isSprinting = false;
        crouchAction.performed += OnCrouch;

        lookAction.performed += lookCtx =>
            IsGamepadLook = lookCtx.control.device is Gamepad;
    }

    private void OnDisable()
    {
        jumpAction.performed   -= OnJump;
        sprintAction.performed -= _ => isSprinting = true;
        sprintAction.canceled  -= _ => isSprinting = false;
        crouchAction.performed -= OnCrouch;

        moveAction.Disable();
        lookAction.Disable();
        jumpAction.Disable();
        sprintAction.Disable();
        crouchAction.Disable();
        zoomAction.Disable();
    }

    private void Update()
    {
        moveInput = moveAction.ReadValue<Vector2>();
        LookInput = lookAction.ReadValue<Vector2>();
        ZoomInput = zoomAction.ReadValue<float>();

        GroundCheck();
        ApplyGravity();
        HandleCrouch();
        HandleMovement();
        HandleJump();
    }

    // -------------------------------------------------------------------------
    // Input callbacks
    // -------------------------------------------------------------------------

    private void OnJump(InputAction.CallbackContext _)
    {
        if (isGrounded && !isCrouching)
            jumpQueued = true;
    }

    private void OnCrouch(InputAction.CallbackContext _)
    {
        isCrouching = !isCrouching;
    }

    // -------------------------------------------------------------------------
    // Movement systems
    // -------------------------------------------------------------------------

    private void GroundCheck()
    {
        if (groundedCooldown > 0f)
        {
            groundedCooldown -= Time.deltaTime;
            isGrounded = false;
            return;
        }

        // Only consider grounded when CharacterController confirms it AND
        // the player is not still moving upward (prevents snap-back right after jump)
        isGrounded = cc.isGrounded && verticalVelocity.y <= 0f;

        if (isGrounded && verticalVelocity.y < 0f)
            verticalVelocity.y = -2f;
    }

    private void ApplyGravity()
    {
        verticalVelocity.y += gravity * Time.deltaTime;
    }

    private void HandleJump()
    {
        if (!jumpQueued) return;
        verticalVelocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
        jumpQueued         = false;
        groundedCooldown   = JumpGroundCooldown;
        OnJumped?.Invoke();
    }

    private void HandleCrouch()
    {
        float targetH = isCrouching ? crouchingHeight : originalHeight;

        // MoveTowards guarantees exact convergence — no asymptotic drift
        cc.height = Mathf.MoveTowards(cc.height, targetH, crouchTransitionSpeed * Time.deltaTime);

        // Pin the capsule bottom to the ground:
        //   when height shrinks by Δh, center must also drop by Δh/2 to keep the feet fixed.
        cc.center = new Vector3(
            originalCenter.x,
            originalCenter.y - (originalHeight - cc.height) / 2f,
            originalCenter.z);
    }

    private void HandleMovement()
    {
        float speed = isCrouching ? crouchSpeed
                    : isSprinting  ? sprintSpeed
                    :                walkSpeed;

        if (moveInput.sqrMagnitude > 0.01f)
        {
            targetYaw = Mathf.Atan2(moveInput.x, moveInput.y) * Mathf.Rad2Deg;

            if (cameraPivot != null)
                targetYaw += cameraPivot.eulerAngles.y;

            float smoothYaw = Mathf.SmoothDampAngle(
                transform.eulerAngles.y,
                targetYaw,
                ref yawVelocity,
                rotationSmoothTime);

            transform.rotation = Quaternion.Euler(0f, smoothYaw, 0f);
        }

        Vector3 moveDir   = Quaternion.Euler(0f, targetYaw, 0f) * Vector3.forward;
        Vector3 hVelocity = moveDir * (moveInput.magnitude * speed);

        cc.Move((hVelocity + verticalVelocity) * Time.deltaTime);
    }

    // -------------------------------------------------------------------------
    // Editor helpers
    // -------------------------------------------------------------------------

    private void OnDrawGizmosSelected()
    {
        if (groundCheck == null) return;
        Gizmos.color = Application.isPlaying && isGrounded ? Color.green : Color.red;
        Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius);
    }
}
