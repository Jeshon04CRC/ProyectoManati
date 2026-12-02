using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Creates the green lagoon look from the showcase geometry while sharing the activity setup.
/// </summary>
public static partial class MManateeShowcaseSetup
{
    const string GreenLagoonFolder = "GreenLagoon";
    const string GreenArt = GreenLagoonFolder + "/";
    const string LooksMenu = "Manatee/Showcase/Add green lagoon to scene 02";

    [MenuItem(LooksMenu)]
    static void AddLooksToSavedScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetSceneByPath(ShowcaseScene);
        if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(ShowcaseScene, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var looks = scene.GetRootGameObjects()
            .Select(root => root.GetComponent<MManateeShowcaseScenarios>()).FirstOrDefault(component => component);
        if (looks)
        {
            Selection.activeGameObject = looks.gameObject;
            return;
        }
        AddLooks(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("Saved the clear and green lagoons in scene 02.");
    }

    static void AddLooks(Scene scene)
    {
        var roots = scene.GetRootGameObjects();
        var showcase = roots.Select(root => root.GetComponent<MManateeShowcase>()).Single(component => component);
        var swimmer = (MObstacleAvoidanceAgent)GetReference(showcase, "swimmer");
        var camera = roots.Select(root => root.GetComponent<MManateeShowcaseCamera>()).Single(component => component);
        var serving = (Transform)GetReference(showcase, "serving");
        var activities = (MManateeActivities)GetReference(showcase, "activities");
        var meadow = (BoxCollider)GetReference(activities, "grassArea");
        var surface = (Transform)GetReference(showcase, "surface");
        var landscape = surface.parent;
        var lights = RenderSettings.sun.transform.parent;
        var mainGrass = meadow.GetComponentInChildren<MeshRenderer>().transform;
        var extraGrass = showcase.transform.Find("Manchones de pasto");
        var feeding = swimmer.GetComponentInChildren<MLettuceFeedingVisual>(true);
        var grazing = swimmer.GetComponentInChildren<MGrazingVisual>(true);
        var originalFood = (ParticleSystem)GetReference(feeding, "foodFragments");
        var originalGrass = (ParticleSystem)GetReference(grazing, "grassFragments");
        if (!AssetDatabase.IsValidFolder(Art + GreenLagoonFolder))
            AssetDatabase.CreateFolder(Art.TrimEnd('/'), GreenLagoonFolder);

        var scenery = new GameObject("Escenarios de la laguna").transform;
        var shared = Child("Fondo — colisiones compartidas", scenery, Vector3.zero);
        var clear = Child("Laguna clara", scenery, Vector3.zero);
        landscape.SetParent(clear, true);
        lights.SetParent(clear, true);
        mainGrass.SetParent(clear, true);
        extraGrass.SetParent(clear, true);
        MoveCollisions(landscape, shared);

        var green = Object.Instantiate(clear, scenery);
        green.name = "Laguna verde";
        var greenSun = StyleLandscape(green, mainGrass.name);
        var chard = BuildServing(serving, out var lettuce);
        var fragmentMesh = MakeFragmentMesh();
        var foodFx = CloneFragments(originalFood, "Trozos de acelga — coral y limón", fragmentMesh,
            new Color(0.81f, 0.31f, 0.38f), new Color(0.90f, 0.79f, 0.34f), new Vector2(0.040f, 0.095f));
        var grassFx = CloneFragments(originalGrass, "Briznas altas — oliva y dorado", fragmentMesh,
            new Color(0.43f, 0.69f, 0.24f), new Color(0.78f, 0.72f, 0.32f), new Vector2(0.027f, 0.065f));
        MakeSuspendedParticles(green, originalGrass.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        green.gameObject.SetActive(false);
        chard.SetActive(false);

        var looks = scenery.gameObject.AddComponent<MManateeShowcaseLooks>();
        SetReference(looks, "clearLagoon", clear.gameObject);
        SetReference(looks, "greenLagoon", green.gameObject);
        SetReference(looks, "clearSun", RenderSettings.sun);
        SetReference(looks, "greenSun", greenSun);
        SetReference(looks, "lettuce", lettuce);
        SetReference(looks, "chard", chard);
        SetReference(looks, "feeding", feeding);
        SetReference(looks, "grazing", grazing);
        SetReference(looks, "clearFoodFragments", originalFood);
        SetReference(looks, "greenFoodFragments", foodFx);
        SetReference(looks, "clearGrassFragments", originalGrass);
        SetReference(looks, "greenGrassFragments", grassFx);
        MoveClearShoreColliders(scenery, clear);
        BuildGreenHabitat(green);
        SetReference(looks, "greenDiffusion", AddSubmergedDiffusion(camera));
        SeparateBiomes(looks);
        Selection.activeGameObject = scenery.gameObject;
    }

    static Object GetReference(Object component, string name) =>
        new SerializedObject(component).FindProperty(name).objectReferenceValue;

    static void MoveCollisions(Transform landscape, Transform shared)
    {
        foreach (MeshCollider source in landscape.GetComponentsInChildren<MeshCollider>(true))
        {
            var item = Child(source.name, shared, source.transform.position);
            item.rotation = source.transform.rotation;
            item.localScale = source.transform.lossyScale;
            item.gameObject.layer = source.gameObject.layer;
            item.gameObject.tag = source.gameObject.tag;
            EditorUtility.CopySerialized(source, item.gameObject.AddComponent<MeshCollider>());
            Object.DestroyImmediate(source);
        }
    }

    static Light StyleLandscape(Transform green, string meadowName)
    {
        var water = MaterialAsset(GreenArt + "Agua verde", "Manatee/Lagoon Surface");
        water.SetColor("_Shallow", new Color(0.22f, 0.49f, 0.30f));
        water.SetColor("_Deep", new Color(0.05f, 0.21f, 0.13f));
        water.SetColor("_ReflectionTint", new Color(0.81f, 0.95f, 0.76f));
        EditorUtility.SetDirty(water);
        var bed = MaterialAsset(GreenArt + "Sedimento verde", "Manatee/Lagoon Bed");
        bed.SetFloat("_WaterLevel", WaterLevel);
        bed.SetColor("_SedimentTint", new Color(0.73f, 0.90f, 0.61f));
        bed.SetColor("_CausticTint", new Color(0.86f, 0.92f, 0.64f));
        EditorUtility.SetDirty(bed);
        var shortLeaves = PigmentedLit("Hojas de orilla", new Color(0.22f, 0.34f, 0.14f), true);
        var longLeaves = PigmentedLit("Pastos altos", new Color(0.16f, 0.40f, 0.15f), true);
        var stone = PigmentedLit("Caliza con musgo", new Color(0.29f, 0.34f, 0.23f));
        var darkStone = PigmentedLit("Caliza de sombra", new Color(0.17f, 0.23f, 0.16f));
        var wood = PigmentedLit("Madera en agua verde", new Color(0.31f, 0.28f, 0.15f));

        foreach (var mesh in green.GetComponentsInChildren<MeshRenderer>(true))
        {
            switch (mesh.gameObject.name)
            {
                case "Superficie — ondas y refracción":
                    mesh.sharedMaterial = water;
                    break;
                case "Lecho arenoso":
                    mesh.sharedMaterial = bed;
                    break;
                case "Caliza":
                    mesh.sharedMaterial = mesh.sharedMaterial.name.StartsWith("Caliza oscura", StringComparison.Ordinal)
                        ? darkStone : stone;
                    break;
                case "Madera sumergida":
                    mesh.sharedMaterial = wood;
                    break;
                case "Vegetación de orilla":
                    TallGrass(mesh, shortLeaves, 1.42f);
                    break;
                case "Pasto disperso":
                    TallGrass(mesh, longLeaves, 1.65f);
                    break;
                default:
                    if (mesh.name == meadowName) TallGrass(mesh, longLeaves, 1.86f);
                    break;
            }
        }

        var sun = green.GetComponentsInChildren<Light>(true).Single(light => light.type == LightType.Directional);
        sun.color = new Color(0.93f, 0.96f, 0.77f);
        sun.intensity = 1.40f;
        var fill = green.GetComponentsInChildren<Light>(true).Single(light => light.type == LightType.Point);
        fill.name = "Luz verde filtrada";
        fill.color = new Color(0.58f, 0.83f, 0.49f);
        fill.intensity = 2.35f;
        return sun;
    }

    static void TallGrass(MeshRenderer renderer, Material material, float length)
    {
        renderer.sharedMaterial = material;
        var stemBase = Vector3.up * renderer.GetComponent<MeshFilter>().sharedMesh.bounds.min.y;
        var foliage = renderer.transform;
        var ground = foliage.TransformPoint(stemBase);
        foliage.localScale = Vector3.Scale(foliage.localScale, new Vector3(1f, length, 1f));
        foliage.position += ground - foliage.TransformPoint(stemBase);
    }

    static GameObject BuildServing(Transform serving, out GameObject lettuce)
    {
        var oldMesh = serving.GetComponent<MeshFilter>();
        var oldRenderer = serving.GetComponent<MeshRenderer>();
        lettuce = RenderMesh("Lechuga", serving, oldMesh.sharedMesh, null, serving.position).gameObject;
        EditorUtility.CopySerialized(oldRenderer, lettuce.GetComponent<MeshRenderer>());
        Object.DestroyImmediate(oldRenderer);
        Object.DestroyImmediate(oldMesh);
        serving.name = "Comida flotante";
        serving.parent.name = "Comida y puntos de aparición";
        foreach (Transform point in serving.parent)
            if (point.name.StartsWith("Lechuga —", StringComparison.Ordinal))
                point.name = point.name.Replace("Lechuga —", "Comida —");

        var chard = RenderMesh("Acelga roja", serving, MakeChard(), null, serving.position).gameObject;
        chard.GetComponent<MeshRenderer>().sharedMaterials = new[]
        {
            PigmentedLit("Acelga - hoja esmeralda", new Color(0.15f, 0.41f, 0.13f), true),
            PigmentedLit("Acelga - hoja oliva", new Color(0.29f, 0.48f, 0.14f), true),
            PigmentedLit("Acelga - nervadura frambuesa", new Color(0.68f, 0.12f, 0.24f), true),
        };
        return chard;
    }

    static Mesh MakeChard()
    {
        const int rows = 15, columns = 10;
        var vertices = new List<Vector3>();
        var triangles = new[] { new List<int>(), new List<int>(), new List<int>() };
        var random = new System.Random(708);
        for (int leaf = 0; leaf < 8; leaf++)
        {
            int start = vertices.Count;
            float angle = leaf * 2.39996f;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var side = Vector3.Cross(outward, Vector3.up);
            float length = Range(random, 0.23f, 0.38f);
            float width = Range(random, 0.07f, 0.114f);
            float lift = Range(random, 0.12f, 0.25f);
            for (int i = 0; i <= rows; i++)
            {
                float t = i / (float)rows;
                float fullness = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * t)), 0.95f);
                for (int j = 0; j <= columns; j++)
                {
                    // The central columns form a narrow, continuous rib.
                    float across = (j / (float)columns) * 2f - 1f;
                    float u = Mathf.Sign(across) * across * across;
                    float frill = (0.012f * Mathf.Sin(21f * t + leaf + across) +
                        0.008f * Mathf.Sin(36f * t - leaf)) * u * u * fullness;
                    float height = -0.11f + Mathf.Sin(t * 2.35f) * lift -
                        width * 0.22f * u * u * fullness + frill;
                    vertices.Add(outward * (0.014f + length * t) +
                        side * (u * (0.004f + width * fullness) + 0.025f * t * t) + Vector3.up * height);
                }
            }
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < columns; col++)
            {
                int index = start + row * (columns + 1) + col;
                int down = index + columns + 1;
                var color = triangles[(col is 4 or 5) && row < 12 ? 2 : leaf % 2];
                color.Add(index);
                color.Add(index + 1);
                color.Add(down);
                color.Add(index + 1);
                color.Add(down + 1);
                color.Add(down);
            }
        }
        var mesh = new Mesh { name = GreenArt + "Acelga roja", subMeshCount = 3 };
        mesh.SetVertices(vertices);
        for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return SaveMesh(mesh);
    }

    static Mesh MakeFragmentMesh()
    {
        var mesh = new Mesh
        {
            name = GreenArt + "Fragmento de hoja",
            vertices = new[]
            {
                new Vector3(-0.55f, -0.14f, 0f), new Vector3(0.05f, -0.32f, 0f),
                new Vector3(0.50f, 0.08f, 0f), new Vector3(-0.04f, 0.34f, 0f),
            },
            triangles = new[] { 0, 1, 2, 0, 2, 3, 2, 1, 0, 3, 2, 0 },
            normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward },
            uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
        };
        mesh.RecalculateBounds();
        return SaveMesh(mesh);
    }

    static ParticleSystem CloneFragments(ParticleSystem source, string name, Mesh mesh, Color a, Color b, Vector2 scale)
    {
        var particles = Object.Instantiate(source, source.transform.parent);
        particles.gameObject.name = name;
        var main = particles.main;
        main.startColor = new ParticleSystem.MinMaxGradient(a, b);
        main.startSize3D = false;
        main.startSize = new ParticleSystem.MinMaxCurve(scale.x, scale.y);
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.72f, 1.50f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.10f, 0.35f);
        main.gravityModifier = -0.012f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = mesh;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        return particles;
    }

    static void MakeSuspendedParticles(Transform parent, Material material)
    {
        var particles = Child("Partículas suspendidas", parent, new Vector3(0f, 2.4f, 0f))
            .gameObject.AddComponent<ParticleSystem>();
        var main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(6.0f, 12.0f);
        main.startSpeed = 0.028f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.036f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.72f, 0.78f, 0.46f, 0.33f),
            new Color(0.54f, 0.66f, 0.35f, 0.25f));
        main.maxParticles = 90;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.loop = true;
        main.prewarm = true;
        var emission = particles.emission;
        emission.rateOverTime = 7f;
        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(20f, 4.2f, 20f);
        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    static Material PigmentedLit(string name, Color color, bool twoSided = false, string artFolder = GreenArt)
    {
        var material = MaterialAsset(artFolder + name, "Universal Render Pipeline/Lit");
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", twoSided ? 0.24f : 0.18f);
        material.SetFloat("_Cull", (float)(twoSided ? CullMode.Off : CullMode.Back));
        material.doubleSidedGI = twoSided;
        EditorUtility.SetDirty(material);
        return material;
    }
}
