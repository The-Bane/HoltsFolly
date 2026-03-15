using UnityEngine;

/// <summary>
/// Drives the "Female Animation Controller" based on PlayerController state.
///
/// ── PARAMETERS ──────────────────────────────────────────────────────────────
///   Speed       (Float)   : 0 = idle, 0.5 = walk, 1 = run
///   StrafeX     (Float)   : -1 = strafe left, 0 = forward/idle, 1 = strafe right
///   TurnSpeed   (Float)   : -1 = turning left, 0 = no turn, 1 = turning right
///   IsCrouching (Bool)    : true while crouching
///   IsSprinting (Bool)    : true while sprinting
///   IsGrounded  (Bool)    : true while on the ground
///   Jump        (Trigger) : fired the moment the player leaves the ground
///
/// ── STANDING BLEND TREE (Locomotion) ────────────────────────────────────────
///   Idle         :  X =  0,   Y = 0
///   Walk         :  X =  0,   Y = 0.5
///   Run          :  X =  0,   Y = 1.0
///   Strafe Left  :  X = -1,   Y = 0.5
///   Strafe Right :  X =  1,   Y = 0.5
///   Turn Left    :  X = -1,   Y = 0
///   Turn Right   :  X =  1,   Y = 0
///
/// ── CROUCH BLEND TREE (CrouchLocomotion) ────────────────────────────────────
///   Crouching Idle         :  X =  0,   Y = 0
///   Crouched Walking       :  X =  0,   Y = 0.5
///   Crouched Sneaking Left :  X = -1,   Y = 0.5
///   Crouched Sneaking Right:  X =  1,   Y = 0.5
///
/// ── STATE MACHINE ───────────────────────────────────────────────────────────
///   Locomotion      → StandToCrouch    : IsCrouching = true
///   StandToCrouch   → CrouchLocomotion : Has Exit Time = on  (plays full clip)
///   CrouchLocomotion→ CrouchToStand    : IsCrouching = false, IsSprinting = false
///   CrouchLocomotion→ CrouchToSprint   : IsCrouching = false, IsSprinting = true
///   CrouchToStand   → Locomotion       : Has Exit Time = on  (plays full clip)
///   CrouchToSprint  → Locomotion       : Has Exit Time = on  (plays full clip)
///   Locomotion      → Jump             : Jump trigger
///   Jump            → Locomotion       : IsGrounded = true
/// </summary>
[RequireComponent(typeof(Animator))]
public class PlayerAnimatorController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerController playerController;

    [Header("Animator Parameter Names")]
    [SerializeField] private string speedParam       = "Speed";
    [SerializeField] private string strafeXParam     = "StrafeX";
    [SerializeField] private string turnSpeedParam   = "TurnSpeed";
    [SerializeField] private string isCrouchingParam = "IsCrouching";
    [SerializeField] private string isSprintingParam = "IsSprinting";
    [SerializeField] private string isGroundedParam  = "IsGrounded";
    [SerializeField] private string jumpParam        = "Jump";

    [Header("Smoothing")]
    [Tooltip("How quickly Speed, StrafeX, and TurnSpeed blend toward their target values.")]
    [SerializeField] private float dampTime = 0.1f;

    [Header("Turn Detection")]
    [Tooltip("Degrees per second of rotation considered a full turn (maps to TurnSpeed = 1).")]
    [SerializeField] private float maxTurnDegreesPerSecond = 120f;
    [Tooltip("Only play turn animations when movement speed is below this threshold.")]
    [SerializeField] private float turnSpeedMoveThreshold  = 0.1f;

    [Header("Playback")]
    [Tooltip("Global multiplier applied to all animation playback. 1 = normal, 2 = double speed.")]
    [SerializeField] private float animationSpeedMultiplier = 1f;

    // -------------------------------------------------------------------------
    // Private
    // -------------------------------------------------------------------------

    private Animator animator;

    private int speedHash;
    private int strafeXHash;
    private int turnSpeedHash;
    private int isCrouchingHash;
    private int isSprintingHash;
    private int isGroundedHash;
    private int jumpHash;

    private float currentSpeed;
    private float currentStrafeX;
    private float currentTurnSpeed;

    private float previousYaw;

    private const float WalkSpeed = 0.5f;
    private const float RunSpeed  = 1.0f;

    // -------------------------------------------------------------------------
    // Unity lifecycle
    // -------------------------------------------------------------------------

    private void Awake()
    {
        animator = GetComponent<Animator>();

        speedHash       = Animator.StringToHash(speedParam);
        strafeXHash     = Animator.StringToHash(strafeXParam);
        turnSpeedHash   = Animator.StringToHash(turnSpeedParam);
        isCrouchingHash = Animator.StringToHash(isCrouchingParam);
        isSprintingHash = Animator.StringToHash(isSprintingParam);
        isGroundedHash  = Animator.StringToHash(isGroundedParam);
        jumpHash        = Animator.StringToHash(jumpParam);
    }

    private void OnEnable()
    {
        if (playerController != null)
            playerController.OnJumped += OnJumped;
    }

    private void OnDisable()
    {
        if (playerController != null)
            playerController.OnJumped -= OnJumped;
    }

    private void Start()
    {
        previousYaw = playerController != null ? playerController.transform.eulerAngles.y : 0f;
    }

    private void OnJumped()
    {
        animator.SetTrigger(jumpHash);
    }

    private void Update()
    {
        if (playerController == null) return;

        Vector2 input    = playerController.MoveInput;
        bool    grounded = playerController.IsGrounded;

        float targetSpeed   = CalculateSpeed(input);
        float targetStrafeX = CalculateStrafeX(input);
        float targetTurn    = CalculateTurnSpeed(targetSpeed);

        currentSpeed     = Mathf.Lerp(currentSpeed,     targetSpeed,   Time.deltaTime / dampTime);
        currentStrafeX   = Mathf.Lerp(currentStrafeX,   targetStrafeX, Time.deltaTime / dampTime);
        currentTurnSpeed = Mathf.Lerp(currentTurnSpeed, targetTurn,    Time.deltaTime / dampTime);

        animator.SetFloat(speedHash,       currentSpeed);
        animator.SetFloat(strafeXHash,     currentStrafeX);
        animator.SetFloat(turnSpeedHash,   currentTurnSpeed);
        animator.SetBool(isCrouchingHash,  playerController.IsCrouching);
        animator.SetBool(isSprintingHash,  playerController.IsSprinting);
        animator.SetBool(isGroundedHash,   grounded);

        animator.speed = animationSpeedMultiplier;
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private float CalculateSpeed(Vector2 input)
    {
        if (input.sqrMagnitude < 0.01f) return 0f;
        return playerController.IsSprinting ? RunSpeed : WalkSpeed;
    }

    private static float CalculateStrafeX(Vector2 input)
    {
        if (input.sqrMagnitude < 0.01f) return 0f;
        return input.normalized.x;
    }

    private float CalculateTurnSpeed(float targetSpeed)
    {
        float currentYaw = playerController.transform.eulerAngles.y;
        float delta      = Mathf.DeltaAngle(previousYaw, currentYaw);
        previousYaw      = currentYaw;

        if (targetSpeed > turnSpeedMoveThreshold) return 0f;

        float degreesPerSecond = delta / Time.deltaTime;
        return Mathf.Clamp(degreesPerSecond / maxTurnDegreesPerSecond, -1f, 1f);
    }
}
