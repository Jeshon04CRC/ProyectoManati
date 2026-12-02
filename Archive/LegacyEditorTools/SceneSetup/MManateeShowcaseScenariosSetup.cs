using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Splits the two lagoon views into independently controlled copies of the showcase and their cameras.
/// </summary>
public static partial class MManateeShowcaseSetup
{
    [MenuItem("Manatee/Showcase/Split clear and green lagoons")]
    static void SeparateSavedBiomes()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetSceneByPath(ShowcaseScene);
        if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(ShowcaseScene, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var looks = scene.GetRootGameObjects().Select(root => root.GetComponent<MManateeShowcaseLooks>())
            .FirstOrDefault(item => item);
        if (!looks) return;
        SeparateBiomes(looks);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("Could not save the separate lagoons in scene 02.");
        Debug.Log("Saved scene 02 with independent clear and green lagoons, each with its own camera.");
    }

    static void SeparateBiomes(MManateeShowcaseLooks looks)
    {
        var scene = looks.gameObject.scene;
        var roots = scene.GetRootGameObjects();
        var showcase = roots.Select(root => root.GetComponent<MManateeShowcase>()).Single(item => item);
        var camera = roots.Select(root => root.GetComponent<MManateeShowcaseCamera>()).Single(item => item);
        var swimmer = (MObstacleAvoidanceAgent)GetReference(showcase, "swimmer");
        var clear = ((GameObject)GetReference(looks, "clearLagoon")).transform;
        var green = ((GameObject)GetReference(looks, "greenLagoon")).transform;
        var clearSun = (Light)GetReference(looks, "clearSun");
        var greenSun = (Light)GetReference(looks, "greenSun");
        var floor = looks.transform.Find("Fondo — suelo compartido");
        var clearSurface = (Transform)GetReference(showcase, "surface");
        var greenSurface = green.GetComponentsInChildren<MeshRenderer>(true)
            .Single(renderer => renderer.name == clearSurface.name).transform;
        var greenFog = new SerializedObject(looks);
        var waterFog = greenFog.FindProperty("greenWaterFog").colorValue;
        var airFog = greenFog.FindProperty("greenAirFog").colorValue;
        var density = greenFog.FindProperty("greenWaterFogDensity").floatValue;
        var clearFood = GetReference(looks, "clearFoodFragments").name;
        var greenFood = GetReference(looks, "greenFoodFragments").name;
        var clearGrass = GetReference(looks, "clearGrassFragments").name;
        var greenGrass = GetReference(looks, "greenGrassFragments").name;
        var diffusionName = GetReference(looks, "greenDiffusion").name;

        // Clone the group together so Unity remaps references to the rig, route and camera.
        var bundle = Child("Contenido de la exhibición", looks.transform, Vector3.zero);
        swimmer.transform.root.SetParent(bundle, true);
        showcase.transform.SetParent(bundle, true);
        camera.transform.SetParent(bundle, true);
        floor.SetParent(bundle, true);
        floor.name = "Suelo físico de la laguna";
        var greenBundle = Object.Instantiate(bundle, looks.transform);
        MoveContents(bundle, clear);
        MoveContents(greenBundle, green);

        ConfigureBiome(clear, clear.name, clearSun, clearSurface, "Acelga roja",
            clearFood, clearGrass, greenFood, greenGrass, diffusionName, false);
        var greenCamera = ConfigureBiome(green, green.name, greenSun, greenSurface, "Lechuga",
            greenFood, greenGrass, clearFood, clearGrass, diffusionName, true);
        var cameraSettings = new SerializedObject(greenCamera);
        cameraSettings.FindProperty("underwaterFog").colorValue = waterFog;
        cameraSettings.FindProperty("airFog").colorValue = airFog;
        cameraSettings.FindProperty("underwaterFogDensity").floatValue = density;
        cameraSettings.ApplyModifiedPropertiesWithoutUndo();

        var selector = looks.gameObject.AddComponent<MManateeShowcaseScenarios>();
        SetReference(selector, "clearLagoon", clear.gameObject);
        SetReference(selector, "greenLagoon", green.gameObject);
        Object.DestroyImmediate(looks);
        Selection.activeGameObject = selector.gameObject;
    }

    static void MoveContents(Transform bundle, Transform biome)
    {
        while (bundle.childCount != 0) bundle.GetChild(0).SetParent(biome, true);
        Object.DestroyImmediate(bundle.gameObject);
    }

    static MManateeShowcaseCamera ConfigureBiome(Transform biome, string name, Light sunlight, Transform surface,
        string unusedServing, string feedingParticles, string grazingParticles, string unusedFeedingParticles,
        string unusedGrazingParticles, string diffusion, bool useDiffusion)
    {
        var showcase = biome.GetComponentInChildren<MManateeShowcase>(true);
        var camera = biome.GetComponentInChildren<MManateeShowcaseCamera>(true);
        var breath = biome.GetComponentInChildren<MBreathVisual>(true);
        var feeding = biome.GetComponentInChildren<MLettuceFeedingVisual>(true);
        var grazing = biome.GetComponentInChildren<MGrazingVisual>(true);
        var serving = (Transform)GetReference(showcase, "serving");
        SetReference(showcase, "surface", surface);
        SetReference(breath, "waterSurface", surface);
        SetReference(camera, "surface", surface);
        SetReference(camera, "sun", sunlight);
        camera.name = "Cámara " + name.ToLowerInvariant();

        RemoveChild(serving, unusedServing);
        serving.GetChild(0).gameObject.SetActive(true);
        var effects = biome.GetComponentsInChildren<ParticleSystem>(true);
        SetReference(feeding, "foodFragments", effects.Single(item => item.name == feedingParticles));
        SetReference(grazing, "grassFragments", effects.Single(item => item.name == grazingParticles));
        var unusedFood = effects.Single(item => item.name == unusedFeedingParticles);
        var unusedGrass = effects.Single(item => item.name == unusedGrazingParticles);
        Object.DestroyImmediate(unusedFood.gameObject);
        Object.DestroyImmediate(unusedGrass.gameObject);
        if (useDiffusion) camera.transform.Find(diffusion).gameObject.SetActive(true);
        else
        {
            RemoveChild(camera.transform, diffusion);
            AddClearWaterDiffusion(camera);
            BuildClearShore(biome);
        }
        return camera;
    }

    static void AddClearWaterDiffusion(MManateeShowcaseCamera camera)
    {
        const string name = "Difusión de laguna clara";
        var material = AssetDatabase.LoadAssetAtPath<Material>(Art + name + ".mat");
        if (!material)
        {
            material = MaterialAsset(name, "Manatee/Underwater Diffusion");
            material.SetFloat("_WaterLevel", WaterLevel);
            material.SetFloat("_Softness", 4.6f);
            material.SetFloat("_Distortion", 3.2f);
            material.SetFloat("_Veil", 0.08f);
            material.SetColor("_HazeTint", new Color(0.42f, 0.58f, 0.58f));
            EditorUtility.SetDirty(material);
        }
        AddSubmergedDiffusion(camera, "Difusión suave — Laguna clara", material);
    }

    [MenuItem("Manatee/Showcase/Add soft diffusion to the clear lagoon")]
    static void AddClearWaterDiffusionToScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetSceneByPath(ShowcaseScene);
        if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(ShowcaseScene, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var scenarios = scene.GetRootGameObjects().Select(root => root.GetComponent<MManateeShowcaseScenarios>())
            .Single(item => item);
        var clear = (GameObject)GetReference(scenarios, "clearLagoon");
        AddClearWaterDiffusion(clear.GetComponentInChildren<MManateeShowcaseCamera>(true));
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("Could not save diffusion for the clear lagoon.");
        AssetDatabase.SaveAssets();
        Debug.Log("Saved soft diffusion for the clear lagoon.");
    }
}
