using UnityEngine;

/// <summary>
/// Physical locomotion of the manatee. Converts normalized commands (from the agent, the manual driver or
/// scripted activities) into Rigidbody forces and torques, and exposes the tail and flipper stroke phases that
/// the visual controllers animate.
/// </summary>
/// <remarks>
/// <para><b>Swimming:</b> discrete tail strokes with pauses (glides); flippers help steering, vertical motion and
/// low-speed thrust. Local drag differs per axis, and an upright torque keeps the body level.</para>
/// <para><b>Bottom:</b> when <see cref="MBottomContact"/> reports a walkable floor the motor blends into
/// bottom walking (flipper "steps"), with a soft landing and a two-flipper takeoff.</para>
/// <para>It also hosts the breathing breach (temporarily ignoring the surface collider) and the pirouette lift.</para>
/// </remarks>
[DefaultExecutionOrder(-100)]
[RequireComponent(typeof(Rigidbody))]
public class MSwimMotor : MonoBehaviour
{
    // ── Swim references and settings ──────────────────────────────
    /// <summary>The manatee uses a single Rigidbody for physical movement.</summary>
    public Rigidbody body;
    Rigidbody resolvedBody;
    /// <summary>The assigned or auto-resolved Rigidbody.</summary>
    public Rigidbody Body => body ? body : (resolvedBody ? resolvedBody : resolvedBody = GetComponent<Rigidbody>());
    /// <summary>Minimum and maximum tail cycle frequency in hertz.</summary>
    public float minFrequency = 0.55f, maxFrequency = 1.4f;
    /// <summary>Thrust acceleration and reference forward speed.</summary>
    public float thrust = 1.2f, maxForwardSpeed = 1.2f;
    /// <summary>Local drag along the lateral (X), vertical (Y) and forward (Z) axes.</summary>
    public Vector3 resistance = new Vector3(2f, 1.5f, 0.35f);
    /// <summary>Speed ratio below which a new tail stroke is requested, and the pause (s) before it at low demand.</summary>
    public float restartRatio = 0.8f, minGlide = 0.65f;
    /// <summary>Pause between strokes at full effort, and how fast thrust follows the command (1/s).</summary>
    public float fastGlide = 0f, thrustResponse = 5f;
    /// <summary>0 = discrete strokes with glides, 1 = continuous tail motion at high effort.</summary>
    [Range(0f, 1f)] public float continuousTailBlend = 0.75f;
    /// <summary>Bounded variation between tail strokes.</summary>
    public bool varyTailStrokes = true;
    /// <summary>Maximum random variation of stroke frequency, strength and pause.</summary>
    [Range(0f, 0.2f)] public float frequencyVariation = 0.06f;
    [Range(0f, 0.2f)] public float strengthVariation = 0.05f;
    [Range(0f, 0.3f)] public float pauseVariation = 0.12f;
    /// <summary>Seed of the stroke variation generator.</summary>
    public int tailVariationSeed = 12345;
    /// <summary>Filtered tail acceleration, visible in the Inspector during Play mode.</summary>
    [SerializeField] float tailAcceleration;
    // ── Steering, flippers and vertical control ──────────────────────────────────
    /// <summary>Physical turn rate in degrees per second, converted to radians for physics.</summary>
    public float maxYawRate = 45f, yawResponse = 4f;
    /// <summary>Yaw damping and the rate (1/s) at which commands are smoothed.</summary>
    public float yawDamping = 0.8f, commandRate = 2f;
    /// <summary>Duration of one flipper stroke and the interval between strokes.</summary>
    public float flipperDuration = 1.1f, flipperRest = 0.7f;
    /// <summary>Assisted thrust from both flippers at low speed.</summary>
    public float flipperThrust = 0.5f, assistSpeedLimit = 0.45f;
    /// <summary>Upward or downward force applied over the flipper stroke.</summary>
    public float verticalAcceleration = 4.5f;
    /// <summary>How fast (1/s) the vertical force follows the vertical command.</summary>
    [Min(0.01f)] public float verticalResponse = 3f;
    /// <summary>Extra multiplier applied to downward force.</summary>
    [Min(.1f)] public float descentForceMultiplier = 1f;
    float verticalForce;
    /// <summary>Allows the two-flipper forward assist (action 4).</summary>
    public bool enablePairedAssist = true;
    /// <summary>Allows walking on the bottom when a valid floor is touched.</summary>
    [Header("Bottom locomotion (main Rigidbody approximation)")]
    public bool enableBottomWalking = true;
    /// <summary>Floor contact tracker (resolved from this GameObject when empty).</summary>
    public MBottomContact bottomContact;
    MBottomGrazing grazing;
    MBottomContact resolvedBottomContact;
    MBottomContact Contact => bottomContact ? bottomContact : (resolvedBottomContact ? resolvedBottomContact : resolvedBottomContact = GetComponent<MBottomContact>());
    /// <summary>Bottom walking: maximum speed (m/s) and acceleration (m/s²).</summary>
    public float bottomMaxSpeed = 0.35f, bottomAcceleration = 1.2f;
    /// <summary>Bottom walking: how fast (1/s) the walking force follows the command.</summary>
    public float bottomForceResponse = 5f;
    /// <summary>Bottom walking: step frequency range in hertz.</summary>
    public float bottomMinFrequency = 0.4f, bottomMaxFrequency = 0.9f;
    /// <summary>Bottom walking: maximum turn rate in degrees per second.</summary>
    public float bottomYawRate = 20f;
    /// <summary>Maximum support damping; never applies constant downward pressure.</summary>
    [Tooltip("Maximum support damping; never applies constant downward pressure.")]
    public float bottomPressDown = 0.5f;
    /// <summary>Contact time before walking starts, and blend rate between swimming and walking.</summary>
    public float supportEnterTime = 0.08f, bottomTransitionResponse = 5f;
    /// <summary>Upward command above which the manatee leaves the bottom.</summary>
    [Range(0f, 1f)] public float swimUpThreshold = 0.15f;
    /// <summary>Distance between the capsule and the floor at which landing braking begins (0 disables it).</summary>
    [Header("Soft landing")]
    [Tooltip("Distance between the capsule and floor at which braking begins. Zero disables braking.")]
    [Min(0f)] public float landingDistance = 0.7f;
    /// <summary>Target vertical speed in m/s when reaching the floor.</summary>
    [Tooltip("Target vertical speed on arrival at the floor, in metres per second.")]
    [Min(0.02f)] public float landingTouchdownSpeed = 0.24f;
    /// <summary>Blend rate of the landing transition.</summary>
    [SerializeField, Min(0.1f)] float landingTransitionResponse = 8f;
    /// <summary>Fraction of forward drag applied during landing glide and takeoff.</summary>
    [Tooltip("Fraction of forward drag applied during glide and takeoff.")]
    [SerializeField, Range(0.1f, 1f)] float transitionForwardDrag = 0.45f;
    /// <summary>Duration in seconds of the two-flipper push off the bottom.</summary>
    [Header("Bottom takeoff")]
    [Tooltip("Duration of the two-flipper push in seconds.")]
    [Min(0.1f)] public float takeoffDuration = 0.42f;
    /// <summary>Upward acceleration of the takeoff push.</summary>
    [Min(0f)] public float takeoffAcceleration = 3.2f;
    /// <summary>Floor clearance in metres required before the first tail stroke after takeoff.</summary>
    [Tooltip("Floor clearance required before the first tail stroke, in metres.")]
    [Min(0f)] public float takeoffTailClearance = 0.22f;
    /// <summary>Time before regular flipper strokes resume after takeoff.</summary>
    [Tooltip("Time before regular flipper strokes resume after takeoff.")]
    [SerializeField, Min(0.1f)] float takeoffReturnSeconds = 0.46f;
    /// <summary>Blend rate into and out of training rest.</summary>
    [SerializeField, Min(0.1f)] float restTransitionRate = 3f;
    /// <summary>Cap on angular acceleration (rad/s²).</summary>
    [Header("Stability")]
    public float maxAngularAcceleration = 3f;
    /// <summary>Strength and damping of the torque that keeps the body upright.</summary>
    public float uprightResponse = 3f, uprightDamping = 2f;
    /// <summary>True when the body touches a walkable floor.</summary>
    public bool IsGrounded => Contact && Contact.IsGrounded;
    /// <summary>True while walking on the bottom.</summary>
    public bool IsBottomWalking { get; private set; }
    /// <summary>0..1 blend between swimming and bottom walking.</summary>
    public float BottomBlend { get; private set; }
    /// <summary>0..1 progress of the soft landing.</summary>
    public float LandingBlend { get; private set; }
    /// <summary>0..1 progress of the takeoff push.</summary>
    public float TakeoffBlend { get; private set; }
    /// <summary>Flipper stroke envelope during takeoff (for the visuals).</summary>
    public float TakeoffFlipperWave { get; private set; }
    /// <summary>Smoothed landing glide weight.</summary>
    internal float LandingGlide => Mathf.SmoothStep(0f, 1f, LandingBlend / 0.65f);
    /// <summary>Weight of normal swim strokes (reduced during landing and takeoff).</summary>
    internal float SwimStrokeBlend => (1f - LandingGlide) * (1f - TakeoffBlend);
    /// <summary>Breathing visual bound to this motor.</summary>
    internal MBreathVisual BreathVisual { get; private set; }
    /// <summary>Phase (radians) of the walking cycle.</summary>
    public float WalkPhase { get; private set; }
    /// <summary>0..1 strength of the walking strokes.</summary>
    public float WalkStrength { get; private set; }
    /// <summary>Support wave of the left flipper.</summary>
    public float LeftWalkWave => SupportWave(WalkPhase);
    /// <summary>Support wave of the right flipper (half a cycle later).</summary>
    public float RightWalkWave => SupportWave(WalkPhase + Mathf.PI);
    /// <summary>Tail wave used by the tail visual.</summary>
    public float VisualTailWave { get; private set; }
    /// <summary>Allowance for strong tail bursts (reduced by the tail effort cost).</summary>
    internal float TailBurstAllowance { get; private set; } = 1f;
    Collider breathHull, breathSurface;
    bool restoreBreathSurface;
    float supportTime;
    float takeoffRemaining, takeoffStrength;
    bool takeoffUsedOnSupport, holdTailForTakeoff;
    bool trainingRest;
    float restBlend;
    // ── State for agent observations and animation ──────────────
    /// <summary>Latest input with effort (X), cadence (Y), steering (Z) and vertical input (W).</summary>
    public Vector4 Request { get; private set; }
    /// <summary>Smoothed locomotion command used by the motor.</summary>
    public Vector4 Smooth { get; private set; }
    /// <summary>Smoothed paired-flipper command.</summary>
    public float SmoothFlipper { get; private set; }
    /// <summary>Tail stroke phase in radians.</summary>
    public float Phase { get; private set; }
    /// <summary>Strength of the current tail stroke.</summary>
    public float TailStrength { get; private set; }
    /// <summary>True while a tail stroke is in progress.</summary>
    public bool TailActive { get; private set; }
    /// <summary>Flipper stroke phase in radians.</summary>
    public float FlipperPhase { get; private set; }
    /// <summary>True while a flipper stroke is in progress.</summary>
    public bool FlipperActive { get; private set; }
    /// <summary>Paired (both flippers) component of the current stroke.</summary>
    public float FlipperPair { get; private set; }
    /// <summary>Steering component of the current flipper stroke.</summary>
    public float FlipperSteering { get; private set; }
    /// <summary>Vertical component of the current flipper stroke.</summary>
    public float FlipperVertical { get; private set; }
    /// <summary>Current tail stroke frequency in hertz.</summary>
    public float Frequency => Mathf.Lerp(minFrequency,
        maxFrequency, Mathf.Max(Smooth.y, Smooth.x * 0.85f));
    /// <summary>0..1 remaining pause before the next tail stroke.</summary>
    public float TailCooldown01 => Mathf.Clamp01(tailWait /
        Mathf.Max(0.01f, minGlide));
    /// <summary>0..1 remaining pause before the next flipper stroke.</summary>
    public float FlipperCooldown01 => Mathf.Clamp01(flipperWait /
        Mathf.Max(0.01f, flipperRest));
    /// <summary>Tail stroke envelope consumed by <see cref="MTailVisual"/>.</summary>
    public float TailWave => TailActive ?
        TailStrength * Mathf.Lerp(Envelope(Phase / (2f * Mathf.PI)),
            1f, strokeContinuity) : 0f;
    /// <summary>Flipper stroke envelope consumed by <see cref="MFlipperVisual"/>.</summary>
    public float FlipperWave => FlipperActive ?
        Envelope(FlipperPhase / (2f * Mathf.PI)) : 0f;
    // ── Timers and internal state ─────────────────────────────
    float requestedFlipper, tailTime, tailDuration, tailWait;
    float pirouetteAscentSpeed, pirouetteAscentBlend;
    float flipperTime, flipperWait, activeFlipperDuration;
    float strokeContinuity, waitDrive;
    System.Random tailRandom;
    // ── Initialization and public API ────────────────────────────────────
    /// <summary>Resolves components on load.</summary>
    void Awake() { EnsureReady(); }
    /// <summary>Resolves local components and initializes the variation generator.</summary>
    public void EnsureReady()
    {
        if (!resolvedBody) resolvedBody = GetComponent<Rigidbody>();
        if (!resolvedBottomContact) resolvedBottomContact = GetComponent<MBottomContact>();
        if (!grazing) grazing = GetComponent<MBottomGrazing>();
        if (tailRandom == null) tailRandom = new System.Random(tailVariationSeed);
    }

    /// <summary>Registers the breathing visual that controls breaches.</summary>
    internal void BindBreathVisual(MBreathVisual visual)
    {
        if (!BreathVisual) BreathVisual = visual;
    }

    /// <summary>Unregisters the breathing visual.</summary>
    internal void ReleaseBreathVisual(MBreathVisual visual)
    {
        if (BreathVisual == visual) BreathVisual = null;
    }

    /// <summary>Lets the body pass through the water surface collider while breathing.</summary>
    internal void BeginBreathBreach(Transform waterSurface)
    {
        Collider surface = waterSurface ? waterSurface.GetComponent<Collider>() : null;
        if (!surface || surface.isTrigger || !surface.enabled) return;
        Collider hull = Body.GetComponent<Collider>();
        if (!hull || surface.attachedRigidbody == Body) return;
        if (breathHull == hull && breathSurface == surface)
        {
            restoreBreathSurface = false;
            return;
        }

        RestoreBreathCollision(true);
        if (Physics.GetIgnoreCollision(hull, surface)) return;
        Physics.IgnoreCollision(hull, surface, true);
        breathHull = hull;
        breathSurface = surface;
    }

    /// <summary>Safe dive height after a breath, limited by the floor.</summary>
    internal float GetBreathDiveHeight(float desiredHeight)
    {
        if (!breathHull || !breathSurface) return desiredHeight;
        float hullTop = breathHull.bounds.max.y - Body.transform.position.y;
        float margin = 0.05f + breathHull.contactOffset + breathSurface.contactOffset;
        return Mathf.Min(desiredHeight, breathSurface.bounds.min.y - hullTop - margin);
    }

    /// <summary>Restores surface collisions after breathing.</summary>
    internal void EndBreathBreach()
    {
        restoreBreathSurface = true;
        RestoreBreathCollision();
    }

    /// <summary>Re-enables the collision between the hull and the surface.</summary>
    void RestoreBreathCollision(bool force = false)
    {
        if (breathHull && breathSurface)
        {
            // Wait for the body to leave the collider even after cancellation.
            if (!force && breathHull.bounds.Intersects(breathSurface.bounds)) return;
            Physics.IgnoreCollision(breathHull, breathSurface, false);
        }
        breathHull = breathSurface = null;
        restoreBreathSurface = false;
    }

    /// <summary>Accepts a normalized command from the agent or the manual driver.</summary>
    /// <param name="effort">Forward effort in the range [0, 1].</param>
    /// <param name="cadence">Requested cadence in the range [0, 1].</param>
    /// <param name="steering">Signed steering in the range [-1, 1].</param>
    /// <param name="vertical">Signed vertical command in the range [-1, 1].</param>
    /// <param name="paired">Two-flipper forward assist in the range [0, 1].</param>
    public void SetCommand(float effort, float cadence,
        float steering, float vertical, float paired = 0f)
    {
        pirouetteAscentBlend = 0f;
        if (!Finite(effort) || !Finite(cadence) || !Finite(steering) ||
            !Finite(vertical) || !Finite(paired)) { Stop(); return; }
        Request = new Vector4(Mathf.Clamp01(effort),
            Mathf.Clamp01(cadence), Mathf.Clamp(steering, -1f, 1f),
            Mathf.Clamp(vertical, -1f, 1f));
        requestedFlipper = Mathf.Clamp01(paired);
    }

    /// <summary>Command used by the upward pirouette animation (lift plus a blended swim command).</summary>
    internal void SetPirouetteCommand(float lift, float swimBlend, Vector4 swim, float paired)
    {
        Vector4 command = Vector4.Lerp(new Vector4(0.25f, 0.45f, 0f, lift), swim, swimBlend);
        SetCommand(command.x, command.y, command.z, command.w, Mathf.Lerp(0.55f, paired, swimBlend));
        pirouetteAscentSpeed = 0.72f * lift;
        pirouetteAscentBlend = 1f - swimBlend;
    }

    /// <summary>Clears the commanded input while the body retains momentum.</summary>
    public void Stop() { SetCommand(0f, 0f, 0f, 0f, 0f); }

    /// <summary>Enters or leaves the low-drift training rest mode.</summary>
    internal void SetTrainingRest(bool resting) => trainingRest = resting;

    /// <summary>Resets movement phases, commands and filters for a new episode.</summary>
    public void ResetMotor()
    {
        if (grazing) grazing.ResetGrazing();
        pirouetteAscentBlend = 0f;
        Request = Smooth = Vector4.zero;
        requestedFlipper = SmoothFlipper = 0f;
        Phase = FlipperPhase = 0f;
        TailStrength = FlipperPair = 0f;
        FlipperSteering = FlipperVertical = 0f;
        tailTime = tailWait = flipperTime = flipperWait = 0f;
        TailActive = FlipperActive = false;
        strokeContinuity = tailAcceleration = waitDrive = verticalForce = 0f;
        BottomBlend = LandingBlend = WalkPhase = WalkStrength = supportTime = VisualTailWave = 0f;
        TakeoffBlend = TakeoffFlipperWave = takeoffRemaining = takeoffStrength = 0f;
        takeoffUsedOnSupport = holdTailForTakeoff = false;
        IsBottomWalking = false;
        trainingRest = false;
        restBlend = 0f;
        TailBurstAllowance = 1f;
        if (BreathVisual) BreathVisual.ResetBreath();
        if (Contact) Contact.ResetContacts();
    }

    /// <summary>True when the value is neither NaN nor infinite.</summary>
    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    /// <summary>Restores collisions and clears commands when disabled.</summary>
    void OnDisable()
    {
        ResetMotor();
        RestoreBreathCollision(true);
    }

    /// <summary>Flipper support wave for walking: plant/push in the middle of the cycle, recovery in the other half.</summary>
    public static float SupportWave(float phase)
    {
        float u = Mathf.Repeat(phase / (2f * Mathf.PI), 1f);
        return u > 0.2f && u < 0.7f ? Envelope((u - 0.2f) / 0.5f) : 0f;
    }

    /// <summary>Updates the blend between swimming and bottom walking.</summary>
    void UpdateBottom(float dt, bool grounded, float verticalRequest)
    {
        bool supported = enableBottomWalking && grounded &&
            verticalRequest <= swimUpThreshold && Smooth.w <= swimUpThreshold;
        supportTime = supported ? supportTime + dt : 0f;
        IsBottomWalking = supported && supportTime >= Mathf.Max(0f, supportEnterTime);
        BottomBlend = Mathf.Lerp(BottomBlend, IsBottomWalking ? 1f : 0f,
            1f - Mathf.Exp(-Mathf.Max(0.1f, bottomTransitionResponse) * dt));
        if (grazing) grazing.Tick(this, dt);
        float speedScale = grazing ? grazing.SpeedScale : 1f;
        float drive = Mathf.Max(Smooth.x * speedScale, Mathf.Abs(Smooth.z) * 0.5f);
        float speed = Mathf.Clamp01(Vector3.ProjectOnPlane(Body.linearVelocity,
            grounded ? Contact.GroundNormal : Vector3.up).magnitude /
            Mathf.Max(0.01f, bottomMaxSpeed));
        WalkStrength = Mathf.Lerp(WalkStrength, IsBottomWalking ? drive : 0f,
            1f - Mathf.Exp(-Mathf.Max(0.1f, bottomForceResponse) * dt));
        // Keep phase across contact changes. No impulses are allowed without support.
        if (WalkStrength > 0.001f)
            WalkPhase = Mathf.Repeat(WalkPhase + 2f * Mathf.PI * dt *
                Mathf.Max(0.05f, Mathf.Lerp(bottomMinFrequency, bottomMaxFrequency,
                    Mathf.Lerp(drive, speed, 0.3f))),
                2f * Mathf.PI);
    }

    /// <summary>Brakes the descent near the floor for a soft landing; returns the braking acceleration.</summary>
    float UpdateLanding(float dt, bool grounded, float verticalSpeed, float verticalRequest, out float clearance)
    {
        float blend = 0f;
        clearance = 0f;
        if (enableBottomWalking && landingDistance > 0f && verticalRequest <= 0f)
        {
            if (grounded)
                blend = 1f;
            else if ((verticalRequest < -0.01f || verticalSpeed < -0.04f ||
                (LandingBlend > 0.01f && verticalSpeed <= 0f)) && Contact &&
                Contact.TryGetFloorDistance(landingDistance, out clearance))
            {
                // Replace the nose-dive with a descent that slows down as it gets closer.
                blend = Mathf.SmoothStep(0f, 1f, 1.35f * (1f - clearance / landingDistance));
            }
        }
        LandingBlend = Mathf.Lerp(LandingBlend, blend, 1f - Mathf.Exp(-landingTransitionResponse * dt));
        return blend;
    }

    /// <summary>Runs the two-flipper push off the bottom; returns true while it is active.</summary>
    bool UpdateTakeoff(float dt, bool grounded, float verticalRequest)
    {
        if (!enableBottomWalking || verticalRequest < 0f)
        {
            takeoffRemaining = 0f;
            holdTailForTakeoff = false;
        }

        bool wantsUp = verticalRequest > swimUpThreshold;
        if (grounded && !wantsUp && takeoffRemaining <= 0f)
            takeoffUsedOnSupport = false;

        float duration = Mathf.Max(0.1f, takeoffDuration);
        if (enableBottomWalking && grounded && wantsUp && !takeoffUsedOnSupport)
        {
            takeoffUsedOnSupport = holdTailForTakeoff = true;
            takeoffRemaining = duration;
            takeoffStrength = Mathf.Lerp(0.65f, 1f, verticalRequest);
            // Bottom takeoff starts its dedicated stroke from the beginning of the cycle.
            TailActive = FlipperActive = false;
            Phase = TailStrength = tailTime = tailWait = strokeContinuity = waitDrive = 0f;
            VisualTailWave = 0f;
            FlipperPhase = FlipperPair = FlipperSteering = flipperTime = flipperWait = 0f;
        }

        bool pushingOff = takeoffRemaining > 0f;
        TakeoffFlipperWave = 0f;
        if (pushingOff)
        {
            TakeoffFlipperWave = Envelope(1f - takeoffRemaining / duration) * takeoffStrength;
            takeoffRemaining = Mathf.Max(0f, takeoffRemaining - dt);
        }
        else if (holdTailForTakeoff)
        {
            // Delay tail drive until the flipper stroke ends and the body clears the floor.
            bool clearOfFloor = !grounded &&
                (takeoffTailClearance <= 0f || !Contact || !Contact.TryGetFloorDistance(takeoffTailClearance, out _));
            if (clearOfFloor || IsBottomWalking)
                holdTailForTakeoff = false;
            if (clearOfFloor) takeoffUsedOnSupport = false;
        }

        float response = holdTailForTakeoff ? 10f : 3f / Mathf.Max(0.1f, takeoffReturnSeconds);
        TakeoffBlend = Mathf.Lerp(TakeoffBlend, holdTailForTakeoff ? 1f : 0f, 1f - Mathf.Exp(-response * dt));
        return pushingOff;
    }

    /// <summary>Walking acceleration along the floor from the current command.</summary>
    Vector3 BottomAcceleration()
    {
        Vector3 normal = Contact.GroundNormal;
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, normal).normalized;
        Vector3 velocity = Vector3.ProjectOnPlane(Body.linearVelocity, normal);
        float cycle = LeftWalkWave + RightWalkWave;
        float speedScale = grazing ? grazing.SpeedScale : 1f;
        Vector3 target = forward * (Smooth.x * Mathf.Max(0f, bottomMaxSpeed) * speedScale);
        Vector3 correction = (target - velocity) * Mathf.Max(0f, bottomForceResponse);
        // Propulsive corrections follow the visible push; braking remains continuous.
        float along = Vector3.Dot(correction, forward);
        if (along > 0f) correction -= forward * along * (1f - cycle);
        correction = Vector3.ClampMagnitude(correction, Mathf.Max(0f, bottomAcceleration));
        float separating = Mathf.Max(0f, Vector3.Dot(Body.linearVelocity, normal));
        return correction - normal * Mathf.Min(Mathf.Max(0f, bottomPressDown), separating * 2f);
    }

    /// <summary>Squared-sine envelope that eases the force in and out.</summary>
    static float Envelope(float u)
    {
        float s = Mathf.Sin(Mathf.PI * Mathf.Clamp01(u));
        return s * s;
    }

    // ── Swimming physics ───────────────────────────────────
    /// <summary>Applies locomotion forces at each physics step.</summary>
    private void FixedUpdate()
    {
        if (restoreBreathSurface) RestoreBreathCollision();
        if (!Body) EnsureReady();
        if (!Body || Body.isKinematic) return;

        float dt = Time.fixedDeltaTime;
        float breathSpeed = 0f;
        bool breathing = BreathVisual && BreathVisual.UpdateMotion(dt, out breathSpeed);
        restBlend = Mathf.MoveTowards(restBlend, trainingRest && !breathing ? 1f : 0f, restTransitionRate * dt);
        bool swimmingUp = breathing && BreathVisual.IsSwimmingUp;
        float swimReturn = breathing ? BreathVisual.SwimReturnBlend : 1f;
        Vector4 command = breathing ? Vector4.Lerp(new Vector4(swimmingUp ? 0.8f : 0f, 0f, 0f,
            Mathf.Clamp(breathSpeed / MBreathVisual.SwimUpSpeed, -1f, 1f)), Request, swimReturn) : Request;
        // Independent limits: changing effort must not slow the vertical/turn command.
        float commandStep = Mathf.Max(0f, commandRate) * dt;
        Smooth = new Vector4(Mathf.MoveTowards(Smooth.x, command.x, commandStep),
            Mathf.MoveTowards(Smooth.y, command.y, commandStep),
            Mathf.MoveTowards(Smooth.z, command.z, commandStep),
            Mathf.MoveTowards(Smooth.w, command.w, commandStep));
        SmoothFlipper = Mathf.MoveTowards(SmoothFlipper, requestedFlipper * swimReturn,
            Mathf.Max(0f, commandRate) * dt);
        Vector3 velocity = Body.linearVelocity;
        Vector3 localVelocity = transform.InverseTransformDirection(velocity);
        float forwardSpeedFraction = localVelocity.z / Mathf.Max(0.1f, maxForwardSpeed);
        TailBurstAllowance = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.6f, forwardSpeedFraction));

        bool grounded = IsGrounded;
        UpdateBottom(dt, grounded, command.w);
        bool pushingOff = UpdateTakeoff(dt, grounded, command.w);
        float landing = UpdateLanding(dt, grounded, velocity.y, command.w, out float floorClearance);
        if (!holdTailForTakeoff) UpdateTail(dt, localVelocity.z, command.x);
        if (!pushingOff) UpdateFlippers(dt, localVelocity.z);
        float tailBlend = (1f - BottomBlend) * (swimmingUp ? 1f : swimReturn) * Mathf.Lerp(1f, 0.45f, restBlend);
        float swimStroke = SwimStrokeBlend;
        VisualTailWave = Mathf.Lerp(VisualTailWave,
            TailWave * tailBlend * swimStroke, 1f - Mathf.Exp(-6f * dt));

        // Gentle tail push with flipper assistance.
        float tailPower = TailActive ? TailStrength * Mathf.Lerp(
            Envelope(Phase / (2f * Mathf.PI)), 1f,
            strokeContinuity * 0.35f) : 0f;
        float smoothing = 1f - Mathf.Exp(-Mathf.Max(0.1f, thrustResponse) * dt);
        tailAcceleration = Mathf.Lerp(tailAcceleration,
            tailPower * Mathf.Max(0f, thrust) * tailBlend * (swimmingUp ? 0.25f : 1f), smoothing);

        float u = FlipperPhase / (2f * Mathf.PI);
        float flipperPower = FlipperActive && u > 0.25f && u < 0.65f ?
            Envelope((u - 0.25f) / 0.4f) : 0f;
        float verticalTarget = FlipperWave * 0.4f *
            FlipperVertical * verticalAcceleration;
        if (verticalTarget < 0f) verticalTarget *= descentForceMultiplier * (1f - landing);
        float verticalBlend = 1f - Mathf.Exp(-Mathf.Max(0.01f,
            verticalResponse) * dt);
        verticalForce = Mathf.Lerp(verticalForce, verticalTarget, verticalBlend);

        // Coast through the final part of the descent using the body's momentum.
        float swimThrust = (tailAcceleration + flipperPower * FlipperPair * flipperThrust * (1f - BottomBlend)) * swimStroke;
        float forwardDrag = Mathf.Max(0f, resistance.z) * Mathf.Lerp(transitionForwardDrag, 1f, swimStroke);
        Vector3 accelerationLocal = new Vector3(
            -localVelocity.x * Mathf.Max(0f, resistance.x),
            -localVelocity.y * Mathf.Max(0f, resistance.y) + verticalForce,
            -localVelocity.z * forwardDrag + swimThrust);
        Vector3 acceleration = transform.TransformDirection(accelerationLocal);
        if (breathing && !pushingOff)
        {
            if (BreathVisual.IsTrainingBreath)
            {
                // Bleed off approach momentum as the animal relaxes at the lower surface.
                Vector3 drift = Vector3.ProjectOnPlane(velocity, Vector3.up);
                acceleration = Vector3.Lerp(-3f * drift, acceleration, swimReturn);
            }
            if (swimmingUp) breathSpeed *= Mathf.Lerp(0.65f, 1.2f, tailPower);
            float breathAcceleration = Mathf.Clamp((breathSpeed - velocity.y) * 4f, -2.5f, 2.5f);
            if (Body.useGravity) breathAcceleration -= Physics.gravity.y;
            acceleration.y = Mathf.Lerp(breathAcceleration, acceleration.y, swimReturn);
        }
        if (landing > 0f && !grounded)
        {
            float descentSpeed = -velocity.y;
            float touchdownSpeed = Mathf.Max(0.02f, landingTouchdownSpeed);
            // Brake according to remaining clearance and preserve the approach speed within the margin.
            const float brakingAcceleration = 0.85f;
            float speedLimit = Mathf.Sqrt(touchdownSpeed * touchdownSpeed + 2f * brakingAcceleration * floorClearance);
            float safeDescent = Mathf.Clamp(descentSpeed, touchdownSpeed, speedLimit);
            float correction = Mathf.Clamp((descentSpeed - safeDescent) * 7f, -2f, 3f);
            if (Body.useGravity) correction -= Physics.gravity.y;
            acceleration.y = Mathf.Lerp(acceleration.y, correction, landing);
        }
        if (IsBottomWalking)
        {
            // Replace tangential swim forces, rather than adding a second motor.
            Vector3 n = Contact.GroundNormal;
            acceleration = Vector3.Lerp(acceleration,
                BottomAcceleration(), BottomBlend);
        }
        if (!breathing && !IsBottomWalking && pirouetteAscentBlend > 0f)
        {
            float ascentAcceleration = Mathf.Clamp((pirouetteAscentSpeed - velocity.y) * 4f, -2f, 2f);
            if (Body.useGravity) ascentAcceleration -= Physics.gravity.y;
            acceleration.y = Mathf.Lerp(acceleration.y, ascentAcceleration, pirouetteAscentBlend);
        }
        acceleration.y += TakeoffFlipperWave * Mathf.Max(0f, takeoffAcceleration);
        Body.AddForce(acceleration, ForceMode.Acceleration);

        // Flipper strokes drive yaw in open water. Bottom locomotion handles its own yaw.
        float wantedYaw = FlipperSteering * maxYawRate * Mathf.Deg2Rad;
        float currentYaw = Vector3.Dot(Body.angularVelocity, Vector3.up);
        // Steering uses the full smooth stroke; paired forward assistance still
        // uses the short power window. No target information enters this motor.
        float yawAcceleration = FlipperWave * yawResponse *
            (wantedYaw - currentYaw) - yawDamping * currentYaw;
        if (IsBottomWalking)
            yawAcceleration = Mathf.Lerp(yawAcceleration,
                (Smooth.z * bottomYawRate * Mathf.Deg2Rad - currentYaw) * yawResponse *
                (LeftWalkWave + RightWalkWave) - yawDamping * currentYaw, BottomBlend);
        Vector3 targetUp = IsBottomWalking ? Contact.GroundNormal : Vector3.up;
        Vector3 tilt = Vector3.Cross(transform.up, targetUp) * Mathf.Max(0f, uprightResponse);
        tilt -= Vector3.ProjectOnPlane(Body.angularVelocity, Vector3.up) * Mathf.Max(0f, uprightDamping);
        Body.AddTorque(Vector3.ClampMagnitude(tilt + Vector3.up * yawAcceleration,
            Mathf.Max(0f, maxAngularAcceleration)), ForceMode.Acceleration);
    }

    /// <summary>Calculates tail demand from effort and the forward-speed deficit.</summary>
    float TailDrive(float forwardSpeed)
    {
        float wanted = Smooth.x * Mathf.Max(0.1f, maxForwardSpeed);
        float deficit = Mathf.Clamp01((wanted - forwardSpeed) /
            Mathf.Max(0.2f, wanted));
        return Mathf.Clamp01(Smooth.x + deficit * 0.25f);
    }

    /// <summary>Determines whether a new tail stroke should begin.</summary>
    bool NeedsTailStroke(float forwardSpeed, float drive, float requestedEffort)
    {
        if (Smooth.x <= 0.06f || requestedEffort <= 0.01f) return false;
        float wanted = Smooth.x * Mathf.Max(0.1f, maxForwardSpeed);
        float threshold = Mathf.Lerp(Mathf.Clamp01(restartRatio), 1.04f,
            Mathf.SmoothStep(0f, 1f, drive));
        return forwardSpeed < wanted * threshold;
    }

    /// <summary>Applies bounded pseudorandom variation to the value.</summary>
    float Variation(float amount)
    {
        if (!varyTailStrokes) return 1f;
        return 1f + ((float)tailRandom.NextDouble() * 2f - 1f) * amount;
    }

    /// <summary>Starts a tail stroke and sets its duration, strength and carry-through.</summary>
    void StartTailStroke(float drive, float carriedTime = 0f)
    {
        TailActive = true;
        float frequency = Mathf.Max(0.1f, Frequency * Variation(frequencyVariation));
        tailDuration = 1f / frequency;
        tailTime = Mathf.Clamp(carriedTime, 0f, tailDuration);
        Phase = 2f * Mathf.PI * tailTime / tailDuration;
        TailStrength = Mathf.Clamp01(Mathf.Lerp(0.25f, 1f, Smooth.x) *
            Variation(strengthVariation));
        strokeContinuity = Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(0.55f, 0.9f, drive)) * continuousTailBlend;
    }

    /// <summary>Advances the tail phase and manages pauses between strokes.</summary>
    void UpdateTail(float dt, float forwardSpeed, float requestedEffort)
    {
        float drive = TailDrive(forwardSpeed);
        float pause = Mathf.Lerp(Mathf.Max(0f, minGlide),
            Mathf.Max(0f, fastGlide), Mathf.SmoothStep(0f, 1f, drive));
        // A new acceleration request can shorten a previously long pause.
        tailWait = Mathf.Max(0f, tailWait - dt);
        if (drive > waitDrive + 0.01f)
        {
            tailWait = Mathf.Min(tailWait, pause);
            waitDrive = drive;
        }
        if (TailActive)
        {
            // Adjust the current stroke rate while keeping its phase continuous.
            float strokeRate = Mathf.Lerp(1f, Mathf.Min(1f, Mathf.Max(0.1f, Frequency) * tailDuration), restBlend);
            tailTime += dt * strokeRate;
            Phase = 2f * Mathf.PI * Mathf.Clamp01(tailTime / tailDuration);
            if (tailTime < tailDuration) return;
            float carry = tailTime - tailDuration;
            TailActive = false;
            tailWait = pause * Variation(pauseVariation);
            waitDrive = drive;
            if (tailWait <= dt && NeedsTailStroke(forwardSpeed, drive, requestedEffort))
            {
                tailWait = 0f;
                StartTailStroke(drive, carry);
                return;
            }
            Phase = TailStrength = strokeContinuity = 0f;
            return;
        }
        if (tailWait <= 0f && NeedsTailStroke(forwardSpeed, drive, requestedEffort))
            StartTailStroke(drive);
    }

    /// <summary>Starts and advances flipper strokes for steering, vertical movement and assisted thrust.</summary>
    void UpdateFlippers(float dt, float forwardSpeed)
    {
        // Track changes during a stroke rather than latching its initial input.
        float verticalBlend = 1f - Mathf.Exp(-Mathf.Max(0.01f,
            verticalResponse) * dt);
        FlipperVertical = Mathf.Lerp(FlipperVertical, Smooth.w, verticalBlend);
        flipperWait = Mathf.Max(0f, flipperWait - dt);
        if (FlipperActive)
        {
            FlipperSteering = Smooth.z;
            FlipperPair = enablePairedAssist && Mathf.Abs(forwardSpeed) < assistSpeedLimit ? SmoothFlipper : 0f;
            flipperTime += dt;
            FlipperPhase = 2f * Mathf.PI *
                Mathf.Clamp01(flipperTime / activeFlipperDuration);
            if (flipperTime >= activeFlipperDuration)
            {
                FlipperActive = false; FlipperPhase = 0f;
                FlipperPair = FlipperSteering = 0f;
                flipperWait = flipperRest;
            }
            return;
        }
        float pair = enablePairedAssist &&
            Mathf.Abs(forwardSpeed) < assistSpeedLimit ? SmoothFlipper : 0f;
        if (flipperWait > 0f || (pair < 0.08f &&
            Mathf.Abs(Smooth.z) < 0.06f && Mathf.Abs(Smooth.w) < 0.06f)) return;
        FlipperActive = true; flipperTime = FlipperPhase = 0f;
        activeFlipperDuration = Mathf.Max(0.1f, flipperDuration);
        FlipperPair = pair;
        FlipperSteering = Smooth.z;
    }
}
