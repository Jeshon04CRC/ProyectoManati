using System;
using UnityEngine;

/// <summary>
/// Rest and point-of-interest phases embedded in locomotion episodes. During rest the motor is limited to a
/// gentle hover; in interest episodes the goal switches to a visible marker after a delay.
/// </summary>
[Serializable]
public sealed class MLocomotionTrainingActivities
{
    /// <summary>Current phase of the activity.</summary>
    enum Phase { Normal, Resting, AwaitingInterest, RestingUntilInterest, PursuingInterest }
    /// <summary>Radius of the point-of-interest marker.</summary>
    internal const float InterestRadius = 0.6f;

    /// <summary>Fraction of episodes that begin with a rest.</summary>
    [SerializeField, Range(0f, 1f)] float restEpisodeProbability = 0.15f;
    /// <summary>Fraction of episodes that switch to a point of interest.</summary>
    [SerializeField, Range(0f, 1f)] float interestEpisodeProbability = 0.2f;
    /// <summary>Rest duration in seconds.</summary>
    [SerializeField, Min(0.1f)] float restSeconds = 3f;
    /// <summary>Seconds before the goal switches to the point of interest.</summary>
    [SerializeField, Min(0.1f)] float interestSwitchSeconds = 10f;
    /// <summary>Minimum effort and cadence kept while resting (keeps the body buoyant and the tail moving).</summary>
    [SerializeField, Range(0.07f, 0.2f)] float restMinimumEffort = 0.08f;
    [SerializeField, Range(0f, 0.2f)] float restMinimumCadence = 0.04f;
    /// <summary>Reward per second of calm resting.</summary>
    [SerializeField, Min(0f)] float restRewardPerSecond = 0.04f;
    /// <summary>Reward for reaching the original target before the interest switch.</summary>
    [SerializeField, Min(0f)] float initialTargetReward = 0.2f;

    Phase phase;
    MVisualInterest interest;
    GameObject hiddenTarget;
    MSwimMotor restingMotor;
    float restCommandQuality;

    internal float RestProbability => restEpisodeProbability;
    internal float InterestProbability => interestEpisodeProbability;
    internal float RestSeconds => Mathf.Max(0.1f, restSeconds);
    internal float InterestSwitchSeconds => Mathf.Max(0.1f, interestSwitchSeconds);
    internal float InitialTargetReward => Mathf.Max(0f, initialTargetReward);
    /// <summary>True while the motor is limited to rest.</summary>
    internal bool IsResting => phase == Phase.Resting || phase == Phase.RestingUntilInterest;
    /// <summary>True before the point of interest appears.</summary>
    internal bool AwaitingInterest => phase == Phase.AwaitingInterest || phase == Phase.RestingUntilInterest;
    /// <summary>True for the whole duration of an interest episode.</summary>
    internal bool IsInterestEpisode => AwaitingInterest || phase == Phase.PursuingInterest;
    /// <summary>The point of interest while it is the goal, otherwise null.</summary>
    internal MVisualInterest ActiveInterest => phase == Phase.PursuingInterest ? interest : null;

    /// <summary>Starts a rest phase and hides the target.</summary>
    internal void BeginRest(Transform target, MSwimMotor motor, bool untilInterest)
    {
        phase = untilInterest ? Phase.RestingUntilInterest : Phase.Resting;
        HideTarget(target);
        restCommandQuality = 0f;
        restingMotor = motor;
        motor.SetTrainingRest(true);
        motor.SetCommand(restMinimumEffort, restMinimumCadence, 0f, 0f);
    }

    /// <summary>Ends the rest once <see cref="RestSeconds"/> have elapsed.</summary>
    internal bool EndRestIfDue(float elapsed)
    {
        if (phase != Phase.Resting || elapsed < RestSeconds) return false;
        phase = Phase.Normal;
        ReleaseRest();
        RestoreTarget();
        return true;
    }

    /// <summary>Creates the point-of-interest marker at <paramref name="position"/>.</summary>
    internal void BeginInterest(Transform target, Vector3 position)
    {
        if (!interest)
            interest = MVisualInterest.CreateMarker(target, "Point of interest", InterestRadius, new Color(1f, 0.72f, 0.2f));
        interest.priority = 1;
        interest.transform.position = position;
        interest.gameObject.SetActive(true);
        phase = Phase.AwaitingInterest;
    }

    /// <summary>Makes the point of interest the goal once the switch delay has elapsed.</summary>
    internal bool SwitchTargetIfDue(Transform target, float elapsed)
    {
        if (!AwaitingInterest || elapsed < InterestSwitchSeconds - 0.0001f) return false;
        phase = Phase.PursuingInterest;
        interest.priority = 12;
        ReleaseRest();
        HideTarget(target);
        return true;
    }

    /// <summary>Cancels the interest phase when the marker became unavailable.</summary>
    internal bool CancelUnavailableInterest()
    {
        if (!IsInterestEpisode || (interest && interest.isActiveAndEnabled &&
            interest.visibilityCollider && interest.visibilityCollider.enabled))
            return false;
        Reset();
        Dispose();
        interest = null;
        return true;
    }

    /// <summary>Clamps the motor command to the rest envelope.</summary>
    internal void LimitRestCommand(ref float effort, ref float cadence, ref float steering,
        ref float vertical, ref float paired)
    {
        restCommandQuality = 1f - (effort + cadence + Mathf.Abs(steering) + Mathf.Abs(vertical) + paired) * 0.2f;
        effort = Mathf.Lerp(restMinimumEffort, 0.2f, effort);
        cadence = Mathf.Lerp(restMinimumCadence, 0.2f, cadence);
        steering *= 0.2f;
        vertical *= 0.2f;
        paired = 0f;
    }

    /// <summary>Reward for staying slow while resting.</summary>
    internal float RestReward(float speed, float dt) =>
        Mathf.Max(0f, restRewardPerSecond) * dt * Mathf.Clamp01(restCommandQuality) * (1f - Mathf.Clamp01(speed));

    /// <summary>Hides the normal target during the activity.</summary>
    void HideTarget(Transform target)
    {
        if (!target.gameObject.activeSelf) return;
        hiddenTarget = target.gameObject;
        hiddenTarget.SetActive(false);
    }

    /// <summary>Shows the normal target again.</summary>
    void RestoreTarget()
    {
        if (hiddenTarget) hiddenTarget.SetActive(true);
        hiddenTarget = null;
    }

    /// <summary>Gives the motor back from rest mode.</summary>
    void ReleaseRest()
    {
        if (restingMotor) restingMotor.SetTrainingRest(false);
        restingMotor = null;
    }

    /// <summary>Cancels every phase.</summary>
    internal void Reset()
    {
        phase = Phase.Normal;
        ReleaseRest();
        RestoreTarget();
        if (interest) interest.gameObject.SetActive(false);
    }

    /// <summary>Destroys the marker created by this task.</summary>
    internal void Dispose()
    {
        if (interest) UnityEngine.Object.Destroy(interest.gameObject);
    }
}
