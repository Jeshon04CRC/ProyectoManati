using Unity.MLAgents;
using UnityEngine;

/// <summary>
/// Training-time activity scheduler for scene 01. Between target episodes it may place a lettuce or a grazing
/// patch as the next goal, or start a rule-driven break (breathing, rest), then hands the body over to
/// <see cref="MManateeActivities"/> for the eating animations.
/// </summary>
/// <remarks>Probabilities can be overridden from the trainer YAML (<c>rule_*_probability</c>,
/// <c>rule_activity_interval</c>, <c>lettuce_pickup_radius</c>).</remarks>
[DisallowMultipleComponent]
[RequireComponent(typeof(MManateeActivities))]
public sealed class MTrainingActivityBreaks : MonoBehaviour
{
    /// <summary>Kind of break scheduled after an episode.</summary>
    enum Activity { None, Lettuce, Grazing, Breathing, Rest }

    /// <summary>Target episodes between activity breaks (0 disables them).</summary>
    [Tooltip("Number of target episodes between activity breaks. Zero disables the breaks.")]
    [SerializeField, Min(0)] int episodesBetweenActivities = 1;
    /// <summary>Duration of a rule-driven rest in seconds.</summary>
    [SerializeField, Min(0.1f)] float restSeconds = 4.5f;
    /// <summary>Probabilities of each activity when a break is due.</summary>
    [SerializeField, Range(0f, 1f)] float lettuceProbability = 0.16f;
    [SerializeField, Range(0f, 1f)] float grassProbability = 0.14f;
    [SerializeField, Range(0f, 1f)] float breathProbability = 0.16f;
    [SerializeField, Range(0f, 1f)] float restProbability = 0.12f;
    /// <summary>Visual priority of the lettuce and grass interests.</summary>
    [SerializeField] int lettucePriority = 12, grassPriority = 10;
    /// <summary>Radius of the lettuce pickup sphere; the grip point between the flippers must enter it.</summary>
    [Tooltip("Radius of the lettuce pickup sphere in metres. The grip point between the flippers must enter it.")]
    [SerializeField, Min(0.2f)] float lettucePickupRadius = 0.9f;
    /// <summary>Random seed for food placement.</summary>
    [SerializeField] int placementSeed = 187;

    readonly MBreathTrainingTask breathPlan = new MBreathTrainingTask();
    MManateeActivities activities;
    Transform hiddenTarget, food, waterSurface, grass;
    MVisualInterest lettuceInterest, grassInterest;
    GameObject lettuceSensor;
    SphereCollider lettucePickup;
    float pickupRadius;
    BoxCollider grassArea;
    Vector3 foodPosition, foodScale, grassPosition;
    Quaternion foodRotation;
    System.Random random;
    int completedEpisodes;
    bool foodWasActive, grassWasActive;
    bool due;
    Activity currentActivity, queuedFood;
    bool reachedGrass;

    /// <summary>True while an activity animation owns the body.</summary>
    internal bool IsRunning { get; private set; }
    /// <summary>Food object that is the current goal (null when none).</summary>
    internal Transform FoodTarget { get; private set; }
    /// <summary>Position the policy must reach to start eating.</summary>
    internal Vector3 FoodGoal { get; private set; }
    /// <summary>True when a food goal is queued for the next episode.</summary>
    internal bool HasQueuedFood => queuedFood != Activity.None;
    /// <summary>True after the eating animation finished.</summary>
    internal bool FoodAnimationCompleted { get; private set; }

    /// <summary>0..1 score of how well the snout and flippers are aligned with the food.</summary>
    internal float FoodDockQuality(Rigidbody body)
    {
        if (!FoodTarget) return 0f;
        if (currentActivity == Activity.Lettuce)
        {
            float remaining = Mathf.Max(0f, activities.Lettuce.DistanceToGrip - pickupRadius);
            return 1f - Mathf.Clamp01(remaining / 2.5f);
        }
        Vector3 pivot = body.position;
        Vector3 floorReference = new Vector3(pivot.x, grassArea.bounds.center.y, pivot.z);
        float horizontal = Vector3.Distance(floorReference, grassArea.ClosestPoint(floorReference));
        float error = new Vector2(horizontal, pivot.y - FoodGoal.y).magnitude;
        return 1f - Mathf.Clamp01(error / 3f);
    }

    /// <summary>Caches the scene food, grass and surface objects and reads the probabilities from the trainer.</summary>
    internal void BeginSession(MSwimMotor motor, LayerMask obstacles, float now)
    {
        if (!isActiveAndEnabled || activities) return;
        activities = GetComponent<MManateeActivities>();
        var breath = motor.BreathVisual;
        waterSurface = breath ? breath.WaterSurface : null;
        activities.Initialize(waterSurface, obstacles, now);
        random = new System.Random(placementSeed);
        var feeding = activities.Lettuce;
        grassArea = activities.GrassArea;
        food = feeding ? feeding.Lettuce : null;
        if (food)
        {
            foodPosition = food.position;
            foodRotation = food.rotation;
            foodScale = food.localScale;
            foodWasActive = food.gameObject.activeSelf;
            lettuceSensor = new GameObject("Lettuce detection");
            lettuceSensor.transform.SetParent(food, false);
            lettuceSensor.layer = grassArea ? grassArea.gameObject.layer : 2;
            lettucePickup = lettuceSensor.AddComponent<SphereCollider>();
            lettucePickup.isTrigger = true;
            lettuceInterest = RegisterFoodInterest(food, lettucePickup, lettucePriority);
        }
        grass = grassArea ? grassArea.transform : null;
        if (grass)
        {
            grassPosition = grass.position;
            grassWasActive = grass.gameObject.activeSelf;
            grassInterest = RegisterFoodInterest(grass, grassArea, grassPriority);
        }
        HideFood();
    }

    /// <summary>Counts a finished episode and marks a break as due when the interval is reached.</summary>
    internal void QueueAfterEpisode()
    {
        if (!isActiveAndEnabled) return;
        int interval = Mathf.Max(0, Mathf.RoundToInt(Academy.Instance.EnvironmentParameters.GetWithDefault(
            "rule_activity_interval", episodesBetweenActivities)));
        due = interval > 0 && ++completedEpisodes >= interval;
    }

    /// <summary>Starts the due break (breathing or rest) or queues a food goal.</summary>
    internal bool TryBegin(Transform target, BoxCollider arena, float now)
    {
        if (!due || !isActiveAndEnabled || !activities) return false;
        due = false;
        completedEpisodes = 0;
        Activity choice = ChooseActivity();
        if (choice is Activity.Lettuce or Activity.Grazing)
        {
            queuedFood = choice;
            return false;
        }
        bool started = choice switch
        {
            Activity.Breathing => activities.TryBeginBreathing(breathPlan, target, arena, now),
            Activity.Rest => activities.BeginRest(now + restSeconds),
            _ => false
        };
        if (!started)
        {
            HideFood();
            return false;
        }
        HideTarget(target);
        currentActivity = choice;
        reachedGrass = false;
        RecordActivity("Started", true);
        IsRunning = true;
        return true;
    }

    /// <summary>Draws the next activity from the configured probabilities.</summary>
    Activity ChooseActivity()
    {
        var parameters = Academy.Instance.EnvironmentParameters;
        float lettuce = Mathf.Clamp01(parameters.GetWithDefault("rule_lettuce_probability", lettuceProbability));
        float pasto = Mathf.Clamp01(parameters.GetWithDefault("rule_grass_probability", grassProbability));
        float air = Mathf.Clamp01(parameters.GetWithDefault("rule_breath_probability", breathProbability));
        float rest = Mathf.Clamp01(parameters.GetWithDefault("rule_rest_probability", restProbability));
        float sample = (float)random.NextDouble() * Mathf.Max(1f, lettuce + pasto + air + rest);
        if ((sample -= lettuce) < 0f) return Activity.Lettuce;
        if ((sample -= pasto) < 0f) return Activity.Grazing;
        if ((sample -= air) < 0f) return Activity.Breathing;
        return sample < rest ? Activity.Rest : Activity.None;
    }

    /// <summary>Places lettuce or grass at a reachable position inside the arena.</summary>
    internal bool TryPlaceFoodGoal(MSwimMotor motor, Transform target, BoxCollider arena,
        System.Func<Vector3, bool> reachable)
    {
        Activity choice = queuedFood;
        queuedFood = Activity.None;
        if (choice == Activity.None || !arena || !arena.enabled) return false;
        bool onBottom = choice == Activity.Grazing;
        if (onBottom ? !grass || !motor.enableBottomWalking : !food || !activities.Lettuce.CanServe) return false;
        if (!onBottom)
            pickupRadius = Mathf.Clamp(Academy.Instance.EnvironmentParameters.GetWithDefault(
                "lettuce_pickup_radius", lettucePickupRadius), 0.2f, 1.25f);

        Bounds bounds = arena.bounds;
        Vector3 origin = motor.Body.position;
        // Keep the grass collider disabled while sampling its position.
        Vector3 margin = onBottom ? Vector3.Scale(grassArea.size * 0.5f, grass.lossyScale) : Vector3.one * 0.75f;
        Vector3 min = bounds.min + margin;
        Vector3 max = bounds.max - margin;
        if (min.x >= max.x || min.z >= max.z) return false;
        float top = Mathf.Min(bounds.max.y, waterSurface ? waterSurface.position.y : bounds.max.y);
        for (int attempt = 0; attempt < 64; attempt++)
        {
            Vector3 point = new Vector3(Sample(min.x, max.x), bounds.max.y + 0.5f, Sample(min.z, max.z));
            if (!activities.TryFindFloor(point, bounds.size.y + 3f, out RaycastHit floor)) continue;
            Vector3 goal;
            if (onBottom)
            {
                point = floor.point;
                goal = point + Vector3.up * Mathf.Max(0.25f, activities.BodyHeight - 0.04f);
            }
            else
            {
                float bottom = Mathf.Max(bounds.min.y, floor.point.y) + 0.65f;
                float upper = top - 0.65f;
                if (bottom >= upper) continue;
                point.y = Sample(bottom, upper);
                goal = point - Vector3.up * activities.Lettuce.GrabHeightOffset;
            }
            if ((goal - origin).sqrMagnitude < 12.25f || !reachable(goal)) continue;

            currentActivity = choice;
            FoodGoal = goal;
            FoodTarget = onBottom ? grass : food;
            if (onBottom)
            {
                grass.position = point + Vector3.up * 0.015f;
                grass.gameObject.SetActive(true);
            }
            else
            {
                activities.Lettuce.PlaceServing(point, foodRotation, foodScale);
                Vector3 scale = food.lossyScale;
                float largestAxis = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                lettucePickup.radius = pickupRadius / Mathf.Max(0.001f, largestAxis);
            }
            HideTarget(target);
            RecordActivity("Spawned", true);
            return true;
        }
        return false;
    }

    /// <summary>Starts the eating animation once the policy has reached the food.</summary>
    internal bool TryBeginEating(float now)
    {
        if (IsRunning || !FoodTarget || !FoodTarget.gameObject.activeInHierarchy ||
            !activities.TryEatAfterSwimming(currentActivity == Activity.Grazing, now, pickupRadius)) return false;
        reachedGrass = false;
        FoodAnimationCompleted = false;
        IsRunning = true;
        RecordActivity("ArrivedByPolicy", true);
        return true;
    }

    /// <summary>Records the capture statistic of a food episode.</summary>
    internal void RecordFoodEpisode(bool captured)
    {
        if (FoodTarget) RecordActivity("Capture", captured);
    }

    /// <summary>Adds (or reuses) a visual interest on a food object.</summary>
    static MVisualInterest RegisterFoodInterest(Transform target, Collider collider, int priority)
    {
        var interest = target.GetComponent<MVisualInterest>();
        if (!interest) interest = target.gameObject.AddComponent<MVisualInterest>();
        interest.visualPoint = target;
        interest.visibilityCollider = collider;
        interest.priority = priority;
        interest.available = true;
        return interest;
    }

    /// <summary>Hides the normal target while an activity runs.</summary>
    void HideTarget(Transform target)
    {
        if (!target || !target.gameObject.activeSelf) return;
        hiddenTarget = target;
        target.gameObject.SetActive(false);
    }

    /// <summary>Uniform random value in [min, max].</summary>
    float Sample(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

    /// <summary>Advances the running activity; returns true while it still owns the body.</summary>
    internal bool Tick(float now)
    {
        bool completed = false;
        if (IsRunning && isActiveAndEnabled && activities)
        {
            bool completedBreathing = currentActivity == Activity.Breathing && breathPlan.CycleCompleted;
            if (activities.Tick(now))
            {
                reachedGrass |= activities.Current == MManateeActivities.Phase.Grazing && activities.IsGrazing;
                return true;
            }

            completed = currentActivity switch
            {
                Activity.Lettuce => activities.Lettuce && activities.Lettuce.Consumed,
                Activity.Grazing => reachedGrass,
                Activity.Breathing => completedBreathing,
                Activity.Rest => true,
                _ => false
            };
            RecordActivity("Completed", completed);
        }
        if (FoodTarget)
        {
            FoodAnimationCompleted = completed;
            IsRunning = false;
            return false;
        }
        Cancel();
        return false;
    }

    /// <summary>Writes an activity statistic to TensorBoard.</summary>
    void RecordActivity(string metric, bool value)
    {
        if (Academy.Instance.IsCommunicatorOn)
        {
            string category = currentActivity is Activity.Lettuce or Activity.Grazing ? "FoodTargets" : "RuleActivities";
            Academy.Instance.StatsRecorder.Add($"{category}/{currentActivity}/{metric}", value ? 1f : 0f);
        }
    }

    /// <summary>Stops the running activity and restores the target.</summary>
    internal void Cancel()
    {
        if (IsRunning && activities) activities.Cancel();
        if (hiddenTarget) hiddenTarget.gameObject.SetActive(true);
        hiddenTarget = null;
        if (IsRunning || FoodTarget) HideFood();
        FoodTarget = null;
        FoodAnimationCompleted = false;
        queuedFood = Activity.None;
        IsRunning = false;
    }

    /// <summary>Hides the food objects.</summary>
    void HideFood()
    {
        if (food) food.gameObject.SetActive(false);
        if (grass) grass.gameObject.SetActive(false);
    }

    /// <summary>Restores every object the scheduler moved or hid.</summary>
    internal void EndSession()
    {
        Cancel();
        if (!activities) return;
        if (food)
        {
            activities.Lettuce.PlaceServing(foodPosition, foodRotation, foodScale);
            food.gameObject.SetActive(foodWasActive);
        }
        if (grass)
        {
            grass.position = grassPosition;
            grass.gameObject.SetActive(grassWasActive);
        }
        if (lettuceInterest) lettuceInterest.available = false;
        if (grassInterest) grassInterest.available = false;
        if (lettuceSensor) Destroy(lettuceSensor);
        activities = null;
        completedEpisodes = 0;
        due = false;
    }

    /// <summary>Draws the lettuce pickup sphere.</summary>
    void OnDrawGizmosSelected()
    {
        var feeding = GetComponent<MLettuceFeeding>();
        Transform serving = feeding ? feeding.Lettuce : null;
        if (!serving || (Application.isPlaying && (!FoodTarget || currentActivity != Activity.Lettuce))) return;
        Gizmos.color = new Color(0.42f, 0.9f, 0.29f);
        float radius = Application.isPlaying ? pickupRadius : lettucePickupRadius;
        Gizmos.DrawWireSphere(serving.position, radius);
    }

    void OnDisable() => EndSession();
    void OnDestroy() => breathPlan.Dispose();
}
