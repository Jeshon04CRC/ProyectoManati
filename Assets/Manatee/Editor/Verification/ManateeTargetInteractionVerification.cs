using System;
using System.Linq;
using System.Reflection;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Runs the VR scene in Play mode and exercises grabbing, lettuce delivery, seeding, grazing, breathing and rest.
/// Does not save the scene. Menu: Manatee > Verify VR experiment.
/// </summary>
[InitializeOnLoad]
public static class MVRExperimentVerification
{
    /// <summary>Scene under test.</summary>
    const string ScenePath = "Assets/Manatee/Scenes/03_ManateeVR.unity";
    const string Pending = "VerifyManateeExperiment";
    const string PreviousPlayScene = "ManateePreviousPlayScene";
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static MVRManateeExperiment experiment;
    static MObstacleAvoidanceAgent swimmer;
    static SmoothWanderingTarget route;
    static MVRLettuce food, wakeFood;
    static MVRSeedPlot[] plots;
    static MVRSeedPlot meadow;
    static MBreathVisual breath;
    static XRGrabInteractable grab;
    static XRDirectInteractor seedHand;
    static Rigidbody body, serving;
    static Transform eyes;
    static Vector3 startPosition, startTarget, throwPoint;
    static float started, lastTick, lowest, highestNostrils, restTime, riseAt, leftLook, rightLook;
    static float offeredDistance, settledAt;
    static MManateeActivities activities;
    static MProneRestVisual prone;
    static MBellyUpRestVisual belly;
    static int step;
    static bool surfaced, breathedAfterLettuce;
    static double waitForStart;

    /// <summary>Resumes a pending run after the domain reload of entering Play mode.</summary>
    static MVRExperimentVerification()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (!SessionState.GetBool(Pending, false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                step = 0;
                started = lastTick = 0f;
                breathedAfterLettuce = false;
                settledAt = -1f;
                waitForStart = EditorApplication.timeSinceStartup + 20;
                EditorApplication.update += Tick;
            }
            if (state != PlayModeStateChange.EnteredEditMode) return;
            EditorApplication.update -= Tick;
            EditorSceneManager.playModeStartScene =
                AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(PreviousPlayScene, ""));
            SessionState.SetBool(Pending, false);
        };
    }

    /// <summary>Menu entry: opens scene 03, enters Play mode and runs the scripted checks.</summary>
    [MenuItem("Manatee/Verify VR experiment")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        SessionState.SetString(PreviousPlayScene, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        SessionState.SetBool(Pending, true);
        EditorApplication.EnterPlaymode();
    }

    /// <summary>Reads a private field by reflection.</summary>
    static T Read<T>(object owner, string member) => (T)(owner.GetType().GetField(member, Instance)?.GetValue(owner) ??
        owner.GetType().GetProperty(member, Instance).GetValue(owner));
    /// <summary>Overrides a private timer of the experiment to speed up the test.</summary>
    static void Timer(string name, float value) => typeof(MVRManateeExperiment).GetField(name, Instance).SetValue(experiment, value);
    /// <summary>Current phase of the experiment.</summary>
    static string Phase => Read<object>(experiment, "CurrentPhase").ToString();

    /// <summary>Fails the run when a condition is false.</summary>
    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Debug.Log("VR EXPERIMENT PASS: " + message);
    }

    /// <summary>Advances to the next scripted step.</summary>
    static void Next()
    {
        step++;
        started = Time.fixedTime;
    }

    /// <summary>Executes the current step each editor update (grab, offer, throw, sow, graze, breathe, rest).</summary>
    static void Tick()
    {
        try
        {
            if (Time.fixedTime <= lastTick)
            {
                if (step == 0 && EditorApplication.timeSinceStartup > waitForStart)
                    throw new TimeoutException("The scene did not start its physics simulation.");
                return;
            }
            lastTick = Time.fixedTime;
            float now = Time.time;
            float age = Time.fixedTime - started;
            if (step == 0)
            {
                experiment = UnityEngine.Object.FindFirstObjectByType<MVRManateeExperiment>();
                Check(experiment && experiment.isActiveAndEnabled, "The scene initializes its references.");
                swimmer = Read<MObstacleAvoidanceAgent>(experiment, "swimmer");
                activities = Read<MManateeActivities>(experiment, "activities");
                prone = swimmer.GetComponentInChildren<MProneRestVisual>();
                belly = swimmer.GetComponentInChildren<MBellyUpRestVisual>();
                route = Read<SmoothWanderingTarget>(experiment, "wanderingTarget");
                plots = Read<MVRSeedPlot[]>(experiment, "plots");
                breath = Read<MBreathVisual>(experiment, "breath");
                eyes = Read<Transform>(experiment, "eyes");
                body = swimmer.Motor.Body;
                var lettuces = Read<MVRLettuce[]>(experiment, "lettuces");
                food = lettuces[0];
                wakeFood = lettuces[1];
                grab = food.GetComponent<XRGrabInteractable>();
                serving = food.GetComponent<Rigidbody>();
                Check(eyes.position.y > 0.65f && eyes.position.y < Read<Transform>(breath, "WaterSurface").position.y &&
                    Vector3.Distance(food.transform.position, eyes.position) < 1.5f,
                    "The participant camera starts underwater.");
                var policy = swimmer.GetComponent<BehaviorParameters>();
                Check(policy.Model && policy.Model.name == "ManateeActivitiesMixed01" &&
                    policy.BehaviorType == BehaviorType.InferenceOnly &&
                    swimmer.ObservationCount == policy.BrainParameters.VectorObservationSize,
                    "The clear lagoon policy retains its inference contract.");
                float delay = Read<float>(experiment, "breathAt") - now;
                Check(delay >= 39.8f && delay <= 60f && plots.Length == 3 &&
                    plots.All(plot => !plot.GetComponent<BoxCollider>().enabled),
                    "Breathing is scheduled at 40–60 seconds and all three plots start unseeded.");
                Check(route.route.Length >= 6 && !route.GetComponent<Renderer>() &&
                    experiment.gameObject.scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<MeshCollider>())
                        .Count(collider => collider.CompareTag("Obstacle")) >= 6,
                    "The policy uses a hidden route and physical obstacles.");
                startPosition = body.position;
                startTarget = route.transform.position;
                Timer("breathAt", now + 150f);
                Time.timeScale = 2f;
                Next();
            }
            else if (step == 1 && age >= 2.2f)
            {
                Check(Vector3.Distance(startTarget, route.transform.position) > 0.06f &&
                    Vector3.Distance(startPosition, body.position) > 0.08f, "The target and the manatee both advance.");
                grab.selectEntered.Invoke(null);
                throwPoint = eyes.position + eyes.forward * 0.80f - eyes.up * 0.27f - eyes.right * 0.35f;
                serving.position = throwPoint;
                food.transform.position = throwPoint;
                offeredDistance = Vector3.Distance(body.position, throwPoint);
                Timer("breathAt", now);
                Next();
            }
            else if (step == 2 && age >= 1f && Vector3.Distance(body.position, throwPoint) < offeredDistance - 0.32f)
            {
                Check(Read<object>(food, "Current").ToString() == "Held" && Phase == "ApproachingOffer",
                    "The manatee swims toward the offered lettuce and waits for release even when breathing is due.");
                grab.selectExited.Invoke(null);
                serving.linearVelocity = eyes.forward * 1.45f + Vector3.up * 0.10f;
                Next();
            }
            else if (step == 3 && age >= 0.24f)
            {
                Check(Phase == "SeekingLettuce" && Vector3.Distance(throwPoint, serving.position) > 0.14f,
                    "Release preserves momentum and starts lettuce pursuit.");
                Next();
            }
            else if (step == 4 && Phase == "Eating")
            {
                Check(serving.isKinematic && !grab.enabled, "The manatee takes the lettuce with its flippers.");
                Next();
            }
            else if (step == 5 && Phase == "Breathing")
            {
                breathedAfterLettuce = true;
            }
            else if (step == 5 && breathedAfterLettuce && Phase == "Pursuit")
            {
                Check(Read<bool>(swimmer.GetComponent<MLettuceFeeding>(), "Consumed"),
                    "The manatee finishes the lettuce before surfacing to breathe.");
                meadow = plots[0];
                Vector3 floor = Read<Vector3>(meadow, "FloorCenter");
                var sow = typeof(MVRSeedPlot).GetMethod("TrySow", Instance);
                Check(!(bool)sow.Invoke(meadow, new object[] { floor + Vector3.up * 5f }),
                    "Seeds dropped beyond the plot do not start growth.");
                var bag = UnityEngine.Object.FindFirstObjectByType<MVRSeedBag>();
                var bagGrab = bag.GetComponent<XRGrabInteractable>();
                var hand = new GameObject("Simulated hand for seed bag verification");
                hand.transform.position = bag.transform.position;
                var handCollider = hand.AddComponent<SphereCollider>();
                handCollider.radius = 0.025f;
                handCollider.isTrigger = true;
                seedHand = hand.AddComponent<XRDirectInteractor>();
                bagGrab.trackPosition = false;
                bagGrab.trackRotation = false;
                seedHand.StartManualInteraction((IXRSelectInteractable)bagGrab);
                Check(bagGrab.isSelected, "XR Interaction Toolkit can grab the seed bag.");
                var opening = Read<Transform>(bag, "opening");
                bag.transform.rotation = Quaternion.FromToRotation(opening.up, Vector3.down) * bag.transform.rotation;
                bag.transform.position += floor + Vector3.up * 1.2f - opening.position;
                var bagBody = bag.GetComponent<Rigidbody>();
                bagBody.position = bag.transform.position;
                bagBody.rotation = bag.transform.rotation;
                Physics.SyncTransforms();
                Timer("phaseUntil", now + 100f);
                Next();
            }
            else if (step == 6 && seedHand && Read<ParticleSystem>(meadow, "scatteredSeeds").particleCount > 0)
            {
                Check(!meadow.GetComponent<BoxCollider>().enabled,
                    "Tilting the bag scatters seeds and grass grows after a delay.");
                seedHand.EndManualInteraction();
                UnityEngine.Object.Destroy(seedHand.gameObject);
                seedHand = null;
            }
            else if (step == 6 && meadow.GetComponent<BoxCollider>().enabled)
            {
                Check(!seedHand && plots.Skip(1).All(plot => !plot.GetComponent<BoxCollider>().enabled) &&
                    Read<Transform>(meadow, "shoots").gameObject.activeSelf, "Growth is confined to the seeded plot.");
                Vector3 floor = Read<Vector3>(meadow, "FloorCenter");
                body.position = floor + new Vector3(0.1f, 0.9f, -2.45f);
                body.rotation = Quaternion.identity;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                body.transform.SetPositionAndRotation(body.position, body.rotation);
                Physics.SyncTransforms();
                Next();
            }
            else if (step == 7 && Phase == "SettlingGrass" && settledAt < 0f)
            {
                var grazing = swimmer.GetComponent<MBottomGrazing>();
                Check(!grazing.IsGrazing && meadow.GetComponent<BoxCollider>().enabled,
                    "The manatee rests its flippers on the ground before grazing.");
                settledAt = now;
                Timer("breathAt", now);
                var second = plots[1];
                Vector3 secondFloor = Read<Vector3>(second, "FloorCenter");
                var sow = typeof(MVRSeedPlot).GetMethod("TrySow", Instance);
                Check((bool)sow.Invoke(second, new object[] { secondFloor + Vector3.up * 1.0f }),
                    "A second plot can be seeded while the manatee settles at the first plot.");
            }
            else if (step == 7 && Phase == "Grazing")
            {
                Check(settledAt >= 0f && now - settledAt >= 0.9f && meadow.GetComponent<BoxCollider>().enabled,
                    "The manatee starts grazing after it settles.");
                Next();
            }
            else if (step is 7 or 8 && Phase is ("SeekingAir" or "Breathing"))
            {
                Check(step == 8 && plots.All(plot => !Read<bool>(plot, "IsPlanted")),
                    "The manatee grazes both plots before starting the pending breathing sequence.");
                lowest = body.position.y;
                highestNostrils = 0f;
                surfaced = false;
                Next();
            }
            else if (step == 9)
            {
                if (Phase == "Breathing")
                {
                    surfaced = true;
                    Vector3 nostrils = Read<Vector3>(breath, "NostrilPosition");
                    highestNostrils = Mathf.Max(highestNostrils, nostrils.y);
                }
                else if (surfaced && Phase == "Pursuit")
                {
                    float surface = Read<Transform>(breath, "WaterSurface").position.y;
                    Check(lowest < surface - 0.6f && highestNostrils > surface && eyes.position.y < surface,
                        "The snout breaks the surface while the camera remains submerged.");
                    float nextBreath = Read<float>(experiment, "breathAt") - now;
                    Check(nextBreath >= 39.8f && nextBreath <= 60f, "The breathing timer restarts after surfacing.");
                    Timer("phaseUntil", now);
                    Next();
                }
            }
            else if (step == 10 && Phase == "Rest")
            {
                restTime = now;
                leftLook = rightLook = riseAt = 0f;
                Next();
            }
            else if (step == 11 && Phase == "Rest")
            {
                Vector2 look = Read<Vector2>(experiment, "restLook");
                leftLook = Mathf.Min(leftLook, look.x);
                rightLook = Mathf.Max(rightLook, look.x);
                if (riseAt == 0f && Read<object>(activities, "Current").ToString() == "LeavingRest")
                    riseAt = now;
            }
            else if (step == 11 && Phase == "Pursuit")
            {
                Check(riseAt - restTime >= 14.8f && riseAt - restTime <= 20.2f &&
                    now - riseAt >= 1.7f, "The manatee rests for about 15–20 seconds and gradually returns to swimming.");
                Check(leftLook is <= -2f and >= -6.05f && rightLook is >= 2f and <= 6.05f,
                    "The resting manatee alternates small forward glances.");
                Timer("phaseUntil", now);
                Next();
            }
            else if (step == 12 && Phase == "Rest" &&
                Read<float>(prone.IsPlaying ? (object)prone : belly, "SwimWeight") <= 0.8f)
            {
                wakeFood.GetComponent<XRGrabInteractable>().selectEntered.Invoke(null);
                Vector3 nearSnout = swimmer.gaze.vision.eyes.position + swimmer.transform.forward * 0.8f;
                wakeFood.GetComponent<Rigidbody>().position = nearSnout;
                wakeFood.transform.position = nearSnout;
                Next();
            }
            else if (step == 13 && Phase == "ApproachingOffer")
            {
                Check(age < 2f && (prone.IsPlaying || belly.IsPlaying),
                    "The manatee detects lettuce and blends smoothly out of rest.");
                Finish(true, "All VR interaction checks passed.");
                return;
            }

            float timeout = step switch { 4 => 35f, 5 => 52f, 7 => 46f, 8 => 120f, 9 => 45f, 11 => 25f, _ => 9f };
            if (Time.fixedTime - started > timeout)
                throw new TimeoutException($"Step {step}, phase {Phase}, manatee {body.position:F2}, food " +
                    $"{serving.position:F2}, destination {Read<Transform>(experiment, "visitGoal").position:F2}.");
        }
        catch (Exception error)
        {
            Finish(false, error.ToString());
        }
    }

    /// <summary>Leaves Play mode, restores the previous scene and logs the result.</summary>
    static void Finish(bool passed, string message)
    {
        EditorApplication.update -= Tick;
        Time.timeScale = 1f;
        if (passed) Debug.Log("VR EXPERIMENT VERIFIED: " + message);
        else Debug.LogError("VR EXPERIMENT FAIL: " + message);
        if (Application.isBatchMode) EditorApplication.Exit(passed ? 0 : 1);
        else EditorApplication.ExitPlaymode();
    }
}
