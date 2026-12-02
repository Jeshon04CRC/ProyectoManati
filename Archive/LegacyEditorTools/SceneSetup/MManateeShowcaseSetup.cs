using System;
using System.Linq;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Rebuilds the showcase scene from the training rig, saved mixed policy, procedural lagoon assets and activity targets.
/// </summary>
public static partial class MManateeShowcaseSetup
{
    const string TrainingScene = "Assets/Manatee/Scenes/01_LocomotionTraining.unity";
    const string ShowcaseScene = "Assets/Manatee/Scenes/02_LocomotionTesting.unity";
    const string Art = "Assets/Manatee/Art/Showcase/";
    const string ExistingArt = "Assets/Manatee/Art/ManateeVR/";
    const string Model = "Assets/Manatee/MLAgents/Models/ManatiMixedShowcase.onnx";
    const float WaterLevel = 5.2f;

    [MenuItem("Manatee/Showcase/Rebuild scene 02")]
    public static void Rebuild()
    {
        var previous = SceneManager.GetSceneByPath(ShowcaseScene);
        if (previous.isLoaded && previous.isDirty)
            throw new InvalidOperationException("Save pending scene 02 changes before rebuilding.");
        var source = SceneManager.GetSceneByPath(TrainingScene);
        bool closeSource = !source.isLoaded;
        if (closeSource) source = EditorSceneManager.OpenScene(TrainingScene, OpenSceneMode.Additive);
        if (previous.isLoaded) EditorSceneManager.CloseScene(previous, true);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var locomotion = source.GetRootGameObjects().Single(obj => obj.name == "Locomotion").transform;
        var animal = Object.Instantiate(locomotion.Find("ManateeRealistic").gameObject);
        SceneManager.MoveGameObjectToScene(animal, scene);
        animal.name = "Manatí — rig de la escena 01";
        animal.transform.SetPositionAndRotation(new Vector3(-3.5f, 2.6f, -3.8f), Quaternion.Euler(0f, 27f, 0f));
        var swimmer = animal.GetComponentInChildren<MObstacleAvoidanceAgent>(true);
        var activities = animal.GetComponentInChildren<MManateeActivities>(true);
        var breath = animal.GetComponentInChildren<MBreathVisual>(true);
        var foodSource = locomotion.Find("Lechuga");
        var serving = Object.Instantiate(foodSource.gameObject);
        SceneManager.MoveGameObjectToScene(serving, scene);
        serving.name = "Lechuga";

        var lagoon = new GameObject("Laguna — fondo y lámina de agua").transform;
        var surface = CreateWater(lagoon);
        var soil = CreateBed(lagoon);
        BuildBanks(lagoon);
        MakeLighting();

        var staging = new GameObject("Actividades — ruta y zonas de alimentación").transform;
        var bounds = CreateVolume("Volumen de nado", staging, new Vector3(0, 2.5f, 0f), new Vector3(19.5f, 4.7f, 19.5f));
        var route = CreateRoute(staging, bounds);
        var destination = Child("Destino de actividad", staging, route.transform.position);
        var meadow = CreateMeadow(staging);
        var food = Child("Lechuga y puntos de aparición", staging, Vector3.zero);
        serving.transform.SetParent(food, false);
        var spots = new[]
        {
            Child("Lechuga — claro norte", food, new Vector3(1.5f, 3.05f, 3.8f)),
            Child("Lechuga — claro oeste", food, new Vector3(-4f, 2.65f, 0.15f)),
            Child("Lechuga — claro este", food, new Vector3(4.8f, 2.4f, -1.6f)),
        };
        serving.transform.position = spots[0].position;
        serving.SetActive(false);

        swimmer.trainingTarget = route.transform;
        swimmer.targetContactCollider = null;
        swimmer.targetSpawnBox = bounds;
        swimmer.spawnWaterVolume = null;
        swimmer.trainFloorApproach = false;
        swimmer.jointAuditoryPolicy = true;
        swimmer.separateHeadPolicy = false;
        var serialized = new SerializedObject(swimmer);
        serialized.FindProperty("breathingTraining.lowerSurface").objectReferenceValue = null;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        var behavior = swimmer.GetComponent<BehaviorParameters>();
        behavior.Model = AssetDatabase.LoadAssetAtPath<Unity.InferenceEngine.ModelAsset>(Model);
        behavior.BehaviorType = BehaviorType.InferenceOnly;
        if (!behavior.Model)
            Debug.LogWarning("Assign the final mixed-policy ONNX in Behavior Parameters. Until then, the scene uses rule-based motion.");

        var audio = swimmer.gameObject.AddComponent<MAuditorySensor>();
        audio.animalRoot = swimmer.transform;
        audio.ears = swimmer.gaze.vision.eyes;
        var attention = swimmer.gameObject.AddComponent<MAuditoryAttentionController>();
        attention.swimmer = swimmer;
        attention.gaze = swimmer.gaze;
        attention.hearing = audio;
        Object.DestroyImmediate(swimmer.GetComponent<MTrainingActivityBreaks>());
        Object.DestroyImmediate(swimmer.gaze.GetComponent<MAttentionScenarios>());
        swimmer.GetComponent<ObstacleTrainingManager>().showRayGizmos = false;
        swimmer.showSpawnGizmos = false;
        swimmer.showSpawnHistory = false;
        SetReference(breath, "waterSurface", surface);
        SetReference(activities, "grassArea", meadow);
        SetReference(swimmer.GetComponent<MLettuceFeeding>(), "lettuce", serving.transform);
        swimmer.Motor.bottomContact.floorLayers = 1 << soil.layer;

        var showcase = staging.gameObject.AddComponent<MManateeShowcase>();
        SetReference(showcase, "swimmer", swimmer);
        SetReference(showcase, "activities", activities);
        SetReference(showcase, "route", route);
        SetReference(showcase, "destination", destination);
        SetReference(showcase, "surface", surface);
        SetReference(showcase, "serving", serving.transform);
        var director = new SerializedObject(showcase);
        var serializedSpots = director.FindProperty("servingSpots");
        serializedSpots.arraySize = spots.Length;
        for (int i = 0; i < spots.Length; i++)
            serializedSpots.GetArrayElementAtIndex(i).objectReferenceValue = spots[i];
        director.ApplyModifiedPropertiesWithoutUndo();

        // Disable the training cameras so the showcase uses its own camera.
        foreach (var oldCamera in animal.GetComponentsInChildren<Camera>(true))
            oldCamera.gameObject.SetActive(false);
        var camera = ComposeCamera(swimmer.transform, surface, showcase);
        AddLooks(scene);
        if (closeSource) EditorSceneManager.CloseScene(source, true);
        if (!EditorSceneManager.SaveScene(scene, ShowcaseScene))
            throw new InvalidOperationException("Could not save " + ShowcaseScene);
        AssetDatabase.SaveAssets();
        Selection.activeGameObject = camera.gameObject;
        Debug.Log("Saved the showcase to " + ShowcaseScene);
    }

    static Transform CreateWater(Transform lagoon)
    {
        var material = MaterialAsset("Agua de la laguna", "Manatee/Lagoon Surface");
        var mesh = Grid("Lámina de agua", 135f, 170, (x, z) => 0f);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(135f, 0.3f, 135f));
        mesh = SaveMesh(mesh);
        var water = RenderMesh("Superficie — ondas y refracción", lagoon, mesh, material,
            Vector3.up * WaterLevel);
        var renderer = water.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return water;
    }

    static GameObject CreateBed(Transform lagoon)
    {
        var material = MaterialAsset("Arena y causticas", "Manatee/Lagoon Bed");
        material.SetFloat("_WaterLevel", WaterLevel);
        EditorUtility.SetDirty(material);
        var mesh = Grid("Lecho y orillas", 115f, 105, BedHeight);
        mesh = SaveMesh(mesh);
        var bed = RenderMesh("Lecho arenoso", lagoon, mesh, material, Vector3.zero).gameObject;
        bed.layer = LayerMask.NameToLayer("Floor");
        bed.AddComponent<MeshCollider>().sharedMesh = mesh;
        return bed;
    }

    static float BedHeight(float x, float z)
    {
        float ellipse = new Vector2(x * 0.83f, z).magnitude;
        float roughness = Mathf.PerlinNoise(x * 0.065f + 13f, z * 0.06f + 11f);
        float edge = ellipse + 4.5f * (roughness - 0.5f);
        float bank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(11f, 30f, edge));
        return (roughness - 0.5f) * 0.28f + bank * (6.6f + 4.5f * roughness);
    }

    static void BuildBanks(Transform lagoon)
    {
        var rim = Child("Orillas — caliza y vegetación", lagoon, Vector3.zero);
        var rock = AssetDatabase.LoadAssetAtPath<Mesh>(ExistingArt + "Roca de caliza.asset");
        var lightStone = AssetDatabase.LoadAssetAtPath<Material>(ExistingArt + "Caliza clara.mat");
        var darkStone = AssetDatabase.LoadAssetAtPath<Material>(ExistingArt + "Caliza oscura.mat");
        var drift = AssetDatabase.LoadAssetAtPath<Mesh>(ExistingArt + "Interactions/Rama erosionada.asset");
        var driftMaterial = AssetDatabase.LoadAssetAtPath<Material>(ExistingArt + "Interactions/Madera de deriva.mat");
        var grass = AssetDatabase.LoadAssetAtPath<Mesh>(ExistingArt + "Praderas de pastos marinos.asset");
        var leaves = AssetDatabase.LoadAssetAtPath<Material>(ExistingArt + "Pastos marinos.mat");
        var rng = new System.Random(6187);
        for (int i = 0; i < 68; i++)
        {
            float angle = (i * 2.39996f) % (Mathf.PI * 2f);
            float radius = i < 30 ? Range(rng, 13f, 21f) : Range(rng, 23f, 36f);
            float x = Mathf.Cos(angle) * radius * 1.10f;
            float z = Mathf.Sin(angle) * radius;
            float y = BedHeight(x, z);
            float size = Range(rng, 0.9f, i < 30 ? 2.9f : 7.0f);
            var stone = DressedMesh("Caliza", rim, rock, i % 3 == 0 ? darkStone : lightStone,
                new Vector3(x, y - size * 0.12f, z), new Vector3(size, size * Range(rng, 0.43f, 0.82f), size),
                Range(rng, 0f, 360f)).gameObject;
            if (y < WaterLevel)
            {
                stone.layer = LayerMask.NameToLayer("ObstacleLow");
                stone.tag = "Obstacle";
                stone.AddComponent<MeshCollider>().sharedMesh = rock;
            }
            if (grass && i % 2 == 0)
                DressedMesh("Vegetación de orilla", rim, grass, leaves, new Vector3(x + size * 0.62f, y, z - 0.2f),
                    new Vector3(size * 1.8f, size * 0.39f, size * 1.3f), Range(rng, 0f, 360f));
        }
        if (drift && driftMaterial)
        {
            float x = -17f, z = 13f;
            DressedMesh("Madera sumergida", rim, drift, driftMaterial, new Vector3(x, BedHeight(x, z), z),
                new Vector3(6.2f, 0.85f, 3.0f), 46f);
        }
    }

    static BoxCollider CreateMeadow(Transform staging)
    {
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(
            "Assets/Manatee/Art/Models/Environment/Pradera de pastoreo.asset");
        var leaves = AssetDatabase.LoadAssetAtPath<Material>(ExistingArt + "Pastos marinos.mat");
        var center = new Vector3(2.7f, BedHeight(2.7f, 0.8f), 0.8f);
        var patch = CreateVolume("Pradera de pastoreo", staging, center, new Vector3(8.5f, 0.75f, 7.0f));
        patch.gameObject.AddComponent<MGrassPatch>();
        DressedMesh("Pasto comestible", patch.transform, mesh, leaves, center, new Vector3(8.3f, 0.48f, 6.7f), 0f);
        var extra = Child("Manchones de pasto", staging, Vector3.zero);
        var growth = AssetDatabase.LoadAssetAtPath<Mesh>(ExistingArt + "Praderas de pastos marinos.asset");
        var rng = new System.Random(457);
        for (int i = 0; i < 24; i++)
        {
            float angle = (i * 2.39996f) % (2f * Mathf.PI);
            float radius = Range(rng, 7.7f, 16.6f);
            float x = Mathf.Cos(angle) * radius, z = Mathf.Sin(angle) * radius;
            float width = Range(rng, 1.2f, 3.0f);
            DressedMesh("Pasto disperso", extra, growth, leaves, new Vector3(x, BedHeight(x, z) + 0.02f, z),
                new Vector3(width, Range(rng, 0.3f, 0.8f), width * 0.72f), Range(rng, 0f, 360f));
        }
        return patch;
    }

    static SmoothWanderingTarget CreateRoute(Transform staging, BoxCollider bounds)
    {
        var nodes = Child("Puntos de nado invisibles", staging, Vector3.zero);
        var positions = new[]
        {
            new Vector3(-1.7f, 2.65f, -1f), new Vector3(2.4f, 3.1f, 3f), new Vector3(5.8f, 2.3f, 2.5f),
            new Vector3(5.5f, 1.8f, -3.3f), new Vector3(0.5f, 2.55f, -5.1f), new Vector3(-5.6f, 2.7f, -3.7f),
            new Vector3(-6.2f, 3.3f, 2.8f), new Vector3(-2.0f, 2.45f, 5.8f),
        };
        var target = Child("Objetivo invisible", staging, positions[0]).gameObject.AddComponent<SmoothWanderingTarget>();
        target.movementBounds = bounds;
        target.speed = 0.45f;
        target.smoothTime = 1.9f;
        target.waypointRadius = 0.52f;
        target.route = positions.Select((position, index) => Child($"Punto {index + 1:00}", nodes, position)).ToArray();
        return target;
    }

    static void MakeLighting()
    {
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.56f, 0.73f, 0.79f);
        RenderSettings.ambientEquatorColor = new Color(0.29f, 0.40f, 0.43f);
        RenderSettings.ambientGroundColor = new Color(0.21f, 0.25f, 0.22f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogColor = new Color(0.116f, 0.42f, 0.47f);
        RenderSettings.fogDensity = 0.053f;
        var sky = MaterialAsset("Cielo de la laguna", "Skybox/Procedural");
        sky.SetColor("_SkyTint", new Color(0.62f, 0.73f, 0.82f));
        sky.SetColor("_GroundColor", new Color(0.52f, 0.61f, 0.54f));
        sky.SetFloat("_AtmosphereThickness", 0.85f);
        sky.SetFloat("_Exposure", 1.17f);
        EditorUtility.SetDirty(sky);
        RenderSettings.skybox = sky;

        var lights = new GameObject("Luz de la laguna").transform;
        var sun = Child("Sol", lights, Vector3.zero).gameObject.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.93f, 0.79f);
        sun.intensity = 1.75f;
        sun.transform.rotation = Quaternion.Euler(44f, -32f, 0f);
        sun.shadows = LightShadows.Soft;
        RenderSettings.sun = sun;
        var fill = Child("Reflejo turquesa", lights, new Vector3(1.6f, 3.4f, -4.6f)).gameObject.AddComponent<Light>();
        fill.type = LightType.Point;
        fill.range = 20f;
        fill.color = new Color(0.42f, 0.83f, 0.89f);
        fill.intensity = 2.8f;
    }

    static Camera ComposeCamera(Transform animal, Transform surface, MManateeShowcase showcase)
    {
        var camera = new GameObject("Cámara de grabación").AddComponent<Camera>();
        camera.tag = "MainCamera";
        camera.gameObject.AddComponent<AudioListener>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.depth = 10f;
        camera.fieldOfView = 43f;
        camera.nearClipPlane = 0.045f;
        camera.farClipPlane = 120f;
        camera.transform.position = animal.position + new Vector3(5.7f, 0.65f, -2.9f);
        camera.transform.LookAt(animal.position + Vector3.up * 0.30f);
        var data = camera.GetUniversalAdditionalCameraData();
        data.requiresDepthOption = CameraOverrideOption.On;
        data.requiresColorOption = CameraOverrideOption.On;
        var framing = camera.gameObject.AddComponent<MManateeShowcaseCamera>();
        SetReference(framing, "showcase", showcase);
        SetReference(framing, "subject", animal);
        SetReference(framing, "surface", surface);
        return camera;
    }

    static Mesh Grid(string name, float width, int divisions, Func<float, float, float> height)
    {
        int row = divisions + 1;
        var vertices = new Vector3[row * row];
        var triangles = new int[divisions * divisions * 6];
        for (int z = 0; z < row; z++)
        for (int x = 0; x < row; x++)
        {
            float px = width * (x / (float)divisions - 0.5f);
            float pz = width * (z / (float)divisions - 0.5f);
            int i = z * row + x;
            vertices[i] = new Vector3(px, height(px, pz), pz);
            if (x == divisions || z == divisions) continue;
            int index = (z * divisions + x) * 6;
            triangles[index] = triangles[index + 3] = i + row;
            triangles[index + 1] = triangles[index + 5] = i + 1;
            triangles[index + 2] = i;
            triangles[index + 4] = i + row + 1;
        }
        var mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
        mesh.RecalculateNormals();
        return mesh;
    }

    static Transform DressedMesh(string name, Transform parent, Mesh mesh, Material material,
        Vector3 root, Vector3 size, float angle)
    {
        var rotation = Quaternion.Euler(0f, angle, 0f);
        var dimensions = mesh.bounds.size;
        var scale = new Vector3(size.x / dimensions.x, size.y / dimensions.y, size.z / dimensions.z);
        var anchor = new Vector3(mesh.bounds.center.x, mesh.bounds.min.y, mesh.bounds.center.z);
        var item = RenderMesh(name, parent, mesh, material, root - rotation * Vector3.Scale(anchor, scale));
        item.SetPositionAndRotation(item.position, rotation);
        item.localScale = scale;
        return item;
    }

    static Transform RenderMesh(string name, Transform parent, Mesh mesh, Material material, Vector3 position)
    {
        var root = Child(name, parent, position);
        root.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        root.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
        return root;
    }

    static Transform Child(string name, Transform parent, Vector3 position)
    {
        var item = new GameObject(name).transform;
        item.SetParent(parent, false);
        item.position = position;
        return item;
    }

    static BoxCollider CreateVolume(string name, Transform parent, Vector3 center, Vector3 size)
    {
        var volume = Child(name, parent, center).gameObject;
        volume.layer = LayerMask.NameToLayer("Ignore Raycast");
        var box = volume.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        return box;
    }

    static Material MaterialAsset(string name, string shaderName)
    {
        string path = Art + name + ".mat";
        var shader = Shader.Find(shaderName) ?? throw new InvalidOperationException("Missing shader " + shaderName);
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material) return material;
        material = new Material(shader);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static Mesh SaveMesh(Mesh mesh)
    {
        string path = Art + mesh.name + ".asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing)
        {
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static void SetReference(Object component, string field, Object value)
    {
        var serialized = new SerializedObject(component);
        serialized.FindProperty(field).objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    static float Range(System.Random random, float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
}
