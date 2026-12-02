using UnityEngine;

/// <summary>
/// Debug helper: drives <see cref="MSwimMotor"/> from Inspector sliders whenever no ML-Agents agent owns the
/// motor, and lets you trigger the special moves (pirouette, rests, lettuce) in Play mode.
/// </summary>
[DefaultExecutionOrder(-150)]
public class MManualDriver : MonoBehaviour
{
    /// <summary>Swim motor of the PhysicsRoot (resolved automatically when empty).</summary>
    public MSwimMotor motor;

    /// <summary>Forward effort (0..1).</summary>
    [Range(0f, 1f)]
    public float effort = 0.6f;
    /// <summary>Tail cadence (0..1).</summary>
    [Range(0f, 1f)]
    public float frequency = 0.45f;
    /// <summary>Steering (-1 left .. 1 right).</summary>
    [Range(-1f, 1f)]
    public float steering;
    /// <summary>Vertical command (-1 down .. 1 up).</summary>
    [Range(-1f, 1f)]
    public float vertical;
    /// <summary>Two-flipper forward assist (0..1).</summary>
    [Range(0f, 1f)]
    public float pairedFlippers;
    /// <summary>Tick in Play mode to swim up and perform one full turn.</summary>
    [Header("Upward pirouette")]
    [Tooltip("Enable during Play mode to swim up and perform one full turn.")]
    public bool pirouetteOnce;
    /// <summary>Pirouette animation controller.</summary>
    public MUpwardPirouetteVisual upwardPirouette;
    /// <summary>Holds the belly-up rest pose while ticked.</summary>
    [Header("Belly-up rest")]
    public bool restBellyUp;
    /// <summary>Belly-up rest controller.</summary>
    public MBellyUpRestVisual bellyUpRest;
    /// <summary>Prone rest pose to show (Swimming exits the rest).</summary>
    [Header("Prone rest")]
    [Tooltip("Select a pose during Play mode. Select Swimming to exit the rest pose.")]
    public MProneRestVisual.Mode restPose;
    /// <summary>Prone rest controller.</summary>
    public MProneRestVisual proneRest;
    /// <summary>Tick in Play mode to approach, pick up and eat the lettuce.</summary>
    [Header("Eat lettuce")]
    [Tooltip("Makes the manatee approach, pick up and eat the lettuce in the scene.")]
    public bool eatLettuceOnce;
    /// <summary>Lettuce feeding controller.</summary>
    public MLettuceFeeding lettuceFeeding;

    MSwimMotor resolvedMotor;
    MSwimMotor Motor => motor ? motor : resolvedMotor;
    Unity.MLAgents.Agent agent;
    /// <summary>True while this driver is sending commands.</summary>
    bool ownsCommand;
    /// <summary>Resolves the motor.</summary>
    void Awake()
    {
        resolvedMotor = GetComponent<MSwimMotor>();
        if (Motor) agent = Motor.GetComponent<Unity.MLAgents.Agent>();
    }
    /// <summary>Sends the current manual command once per physics step.</summary>
    void FixedUpdate()
    {
        var swim = Motor;
        if ((agent && agent.isActiveAndEnabled) || !swim || !swim.isActiveAndEnabled)
        {
            if (ownsCommand) CancelSpecialMoves();
            ownsCommand = false;
            return;
        }
        ownsCommand = true;
        if (swim.BreathVisual && swim.BreathVisual.IsRunning)
            CancelSpecialMoves();
        else if (TryDriveSpecialMove(swim))
            return;

        swim.SetCommand(effort, frequency, steering, vertical, pairedFlippers);
    }

    /// <summary>Runs the requested special move; returns true while it owns the motor.</summary>
    bool TryDriveSpecialMove(MSwimMotor swim)
    {
        Vector4 command = new Vector4(effort, frequency, steering, vertical);
        if (lettuceFeeding && lettuceFeeding.Drive(swim, command, pairedFlippers)) return true;
        if (!upwardPirouette || !upwardPirouette.IsPlaying)
        {
            if (proneRest && (proneRest.IsPlaying || (!restBellyUp && (!bellyUpRest || !bellyUpRest.IsPlaying))))
            {
                proneRest.SetMode(restBellyUp ? MProneRestVisual.Mode.Swimming : restPose);
                if (proneRest.IsPlaying) return DriveRest(swim, proneRest.SwimWeight);
            }
            if (bellyUpRest)
            {
                bellyUpRest.SetResting(restBellyUp);
                if (bellyUpRest.IsPlaying) return DriveRest(swim, bellyUpRest.SwimWeight);
            }
            if (pirouetteOnce)
            {
                pirouetteOnce = false;
                if (upwardPirouette) upwardPirouette.Play();
            }
            else if (eatLettuceOnce)
            {
                eatLettuceOnce = false;
                if (lettuceFeeding)
                {
                    lettuceFeeding.Play();
                    if (lettuceFeeding.Drive(swim, command, pairedFlippers)) return true;
                }
            }
        }
        if (upwardPirouette && upwardPirouette.IsPlaying)
        {
            swim.SetPirouetteCommand(upwardPirouette.AscentWeight, upwardPirouette.SwimReturnBlend,
                command, pairedFlippers);
            return true;
        }
        return false;
    }

    /// <summary>Drives a rest pose with the given blend weight.</summary>
    bool DriveRest(MSwimMotor swim, float weight)
    {
        swim.SetCommand(effort * weight, frequency * weight, steering * weight, vertical * weight, pairedFlippers * weight);
        return true;
    }

    /// <summary>Stops every special move.</summary>
    void CancelSpecialMoves()
    {
        if (upwardPirouette) upwardPirouette.Cancel();
        if (bellyUpRest) bellyUpRest.Cancel();
        if (proneRest) proneRest.Cancel();
        if (lettuceFeeding) lettuceFeeding.Cancel();
    }

    /// <summary>Releases manual control when this component is disabled.</summary>
    void OnDisable()
    {
        if (ownsCommand) CancelSpecialMoves();
        if (Motor && ownsCommand && !(agent && agent.isActiveAndEnabled))
        {
            Motor.Stop();
        }
        ownsCommand = false;
    }
}
