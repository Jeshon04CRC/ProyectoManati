using UnityEngine;

/// <summary>
/// Lettuce feeding sequence: approach, reach with the flippers, carry to the mouth, eat and recover.
/// Drives the motor during the sequence and tells <see cref="MLettuceFeedingVisual"/> which pose to show.
/// </summary>
[DisallowMultipleComponent]
public sealed class MLettuceFeeding : MonoBehaviour
{
    /// <summary>Step of the feeding sequence.</summary>
    internal enum Phase { Idle, Approaching, Reaching, Carrying, Eating, Recovering }

    /// <summary>The lettuce object that is picked up and eaten.</summary>
    [SerializeField] Transform lettuce;
    /// <summary>Visual controller that animates the flippers and snout.</summary>
    [SerializeField] MLettuceFeedingVisual feedingVisual;
    /// <summary>Duration in seconds of each phase.</summary>
    [SerializeField, Min(0.1f)] float reachSeconds = 0.8f;
    [SerializeField, Min(0.1f)] float carrySeconds = 1.0f;
    [SerializeField, Min(0.1f)] float eatingSeconds = 2.4f;
    [SerializeField, Min(0.1f)] float recoverySeconds = 0.75f;
    /// <summary>Maximum swim speed (m/s) at which the policy may grab the lettuce in training.</summary>
    [SerializeField, Min(0.1f)] float trainingGrabMaxSpeed = 0.65f;

    Vector3 foodOrigin, foodScale;
    Quaternion foodRotation;
    double started;
    bool consumed;
    bool learnedApproach, committedPickup;

    /// <summary>Current phase.</summary>
    internal Phase Current { get; private set; }
    /// <summary>True while the sequence runs.</summary>
    internal bool IsPlaying => Current != Phase.Idle;
    /// <summary>True once the lettuce has been eaten.</summary>
    internal bool Consumed => consumed;
    /// <summary>True when a lettuce and the visual controller are available.</summary>
    internal bool CanServe => isActiveAndEnabled && lettuce &&
        feedingVisual && feedingVisual.isActiveAndEnabled;
    /// <summary>True when an uneaten, active lettuce is available.</summary>
    internal bool FoodAvailable => CanServe && !consumed && lettuce.gameObject.activeInHierarchy;
    /// <summary>The lettuce transform.</summary>
    internal Transform Lettuce => lettuce;
    /// <summary>Original pose of the lettuce (restored after eating).</summary>
    internal Vector3 FoodOrigin => foodOrigin;
    internal Quaternion FoodRotation => foodRotation;
    internal Vector3 FoodScale => foodScale;
    /// <summary>Height of the grip point between the flippers relative to the body.</summary>
    internal float GrabHeightOffset => feedingVisual.GrabHeightPoint.y - transform.position.y;
    /// <summary>Distance from the body to the grip point.</summary>
    internal float GrabDistance => feedingVisual.GrabDistance;
    /// <summary>Current distance between the lettuce and the grip point.</summary>
    internal float DistanceToGrip => Vector3.Distance(lettuce.position, feedingVisual.GrabHeightPoint);

    /// <summary>Uses another lettuce object (e.g. one handed over in VR) for the next sequence.</summary>
    internal bool UseServing(Transform serving)
    {
        if (IsPlaying || !serving) return false;
        lettuce = serving;
        consumed = false;
        return CanServe;
    }

    /// <summary>Seconds since the current phase started.</summary>
    float Elapsed => (float)(Time.timeAsDouble - started);
    /// <summary>Duration of the current phase.</summary>
    float Duration => Current switch
    {
        Phase.Reaching => reachSeconds,
        Phase.Carrying => carrySeconds,
        Phase.Eating => eatingSeconds,
        Phase.Recovering => recoverySeconds,
        _ => 90f
    };
    /// <summary>0..1 progress of the current phase.</summary>
    internal float Progress => Mathf.Clamp01(Elapsed / Duration);

    /// <summary>Starts the full scripted sequence from the approach.</summary>
    internal void Play()
    {
        if (IsPlaying || !FoodAvailable) return;
        BeginServing(Phase.Approaching);
    }

    /// <summary>Starts the pickup when the policy arrives slowly enough at the lettuce.</summary>
    internal bool TryGrabAfterSwimming(float speed)
    {
        if (IsPlaying || !FoodAvailable || speed > trainingGrabMaxSpeed ||
            !feedingVisual.CanGrab(lettuce.position, 2.5f)) return false;
        BeginServing(Phase.Reaching);
        return true;
    }

    /// <summary>Starts the pickup when the lettuce is within <paramref name="radius"/> of the grip point.</summary>
    internal bool TryGrabWithinRadius(float radius)
    {
        if (IsPlaying || !FoodAvailable || DistanceToGrip > radius) return false;
        BeginServing(Phase.Reaching, commitPickup: true);
        return true;
    }

    /// <summary>Stores the lettuce pose and enters the first phase.</summary>
    void BeginServing(Phase initialPhase, bool commitPickup = false)
    {
        learnedApproach = initialPhase == Phase.Reaching;
        committedPickup = commitPickup;
        foodOrigin = lettuce.position;
        foodRotation = lettuce.rotation;
        foodScale = lettuce.localScale;
        Enter(initialPhase);
    }

    /// <summary>Drives the motor for the current phase; returns false when the sequence has finished.</summary>
    internal bool Drive(MSwimMotor motor, Vector4 swim, float paired)
    {
        if (!IsPlaying) return false;
        if (!feedingVisual || !feedingVisual.isActiveAndEnabled ||
            (!consumed && (!lettuce || !lettuce.gameObject.activeInHierarchy)))
        {
            Cancel();
            return false;
        }

        if (Current == Phase.Approaching)
        {
            if (Elapsed >= Duration)
            {
                Cancel();
                return false;
            }
            if (feedingVisual.CanGrab(lettuce.position))
            {
                foodOrigin = lettuce.position;
                foodRotation = lettuce.rotation;
                Enter(Phase.Reaching);
            }
            else
            {
                Approach(motor);
                return true;
            }
        }
        else if (Elapsed >= Duration)
        {
            switch (Current)
            {
                case Phase.Reaching:
                    if (!committedPickup && !feedingVisual.CanGrab(foodOrigin, learnedApproach ? 3f : 1f))
                    {
                        if (learnedApproach)
                        {
                            Cancel();
                            return false;
                        }
                        Enter(Phase.Approaching);
                        return true;
                    }
                    Enter(Phase.Carrying);
                    break;
                case Phase.Carrying:
                    Enter(Phase.Eating);
                    break;
                case Phase.Eating:
                    lettuce.gameObject.SetActive(false);
                    consumed = true;
                    Enter(Phase.Recovering);
                    break;
                case Phase.Recovering:
                    Enter(Phase.Idle);
                    return false;
            }
        }

        float resume = Current == Phase.Recovering ? MBodyRollPose.Ease(Progress) : 0f;
        if (committedPickup && Current == Phase.Reaching)
            motor.Body.AddForce(-motor.Body.linearVelocity * Mathf.SmoothStep(0f, 2.5f, Progress * 4f),
                ForceMode.Acceleration);
        motor.SetCommand(swim.x * resume, swim.y * resume, swim.z * resume, swim.w * resume, paired * resume);
        return true;
    }

    /// <summary>Steers towards the lettuce during the approach phase.</summary>
    void Approach(MSwimMotor motor)
    {
        Vector3 delta = lettuce.position - motor.Body.position;
        Vector3 local = Quaternion.Inverse(motor.Body.rotation) * delta;
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float distance = new Vector2(local.x, local.z).magnitude;
        Vector3 grip = feedingVisual.GrabHeightPoint;
        float verticalError = lettuce.position.y - grip.y;
        float depthBuffer = Mathf.Min(0.75f, Mathf.Abs(verticalError));
        float forwardRoom = Mathf.Max(0f, distance - feedingVisual.GrabDistance - depthBuffer);
        float aligned = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Abs(yaw) / 82f);
        float effort = Mathf.Lerp(0.075f, 0.68f, Mathf.Clamp01(forwardRoom / 2f)) * aligned;
        effort *= 1f - Mathf.SmoothStep(0f, 1f, (Mathf.Abs(verticalError) - 0.12f - forwardRoom) / 0.23f);
        motor.SetCommand(effort, 0.43f, Mathf.Clamp(yaw / 32f, -1f, 1f),
            Mathf.Clamp(verticalError * 2.7f, -1f, 1f), effort * 0.45f);
    }

    /// <summary>Switches phase and restarts its timer.</summary>
    void Enter(Phase phase)
    {
        Current = phase;
        started = Time.timeAsDouble;
    }

    /// <summary>Moves the lettuce to a new pose and makes it available again.</summary>
    internal void PlaceServing(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (IsPlaying || !lettuce) return;
        lettuce.SetPositionAndRotation(position, rotation);
        lettuce.localScale = scale;
        consumed = false;
        lettuce.gameObject.SetActive(true);
    }

    /// <summary>Aborts the sequence and restores the lettuce.</summary>
    internal void Cancel()
    {
        if (!IsPlaying) return;
        if (lettuce && !consumed && Current is Phase.Carrying or Phase.Eating)
        {
            lettuce.SetPositionAndRotation(foodOrigin, foodRotation);
            lettuce.localScale = foodScale;
        }
        Enter(Phase.Idle);
    }

    void OnDisable() => Cancel();
}
