using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds and saves the clear lagoon shore artwork without changing the swim route or grazing areas.
/// </summary>
public static partial class MManateeShowcaseSetup
{
    const string ClearLagoonFolder = "ClearLagoon";
    const string ClearShoreArt = ClearLagoonFolder + "/";

    [MenuItem("Manatee/Showcase/Decorate clear lagoon shores")]
    static void DecorateClearShore()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetSceneByPath(ShowcaseScene);
        if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(ShowcaseScene, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var selector = scene.GetRootGameObjects().Select(obj => obj.GetComponent<MManateeShowcaseScenarios>())
            .Single(component => component);
        var lagoon = (GameObject)GetReference(selector, "clearLagoon");
        BuildClearShore(lagoon.transform);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("Could not save the clear lagoon shores.");
        AssetDatabase.SaveAssets();
        Selection.activeGameObject = lagoon;
        Debug.Log("Saved the clear lagoon with shoreline palms and two submerged obstacles.");
    }

    static void BuildClearShore(Transform lagoon)
    {
        if (!AssetDatabase.IsValidFolder(Art + ClearLagoonFolder))
            AssetDatabase.CreateFolder(Art.TrimEnd('/'), ClearLagoonFolder);

        RemoveChild(lagoon, "Palmeras de la ribera");
        RemoveChild(lagoon, "Troncos y ramas sumergidos");
        var palms = Child("Palmeras de la ribera", lagoon, Vector3.zero);
        var driftwood = Child("Troncos y ramas sumergidos", lagoon, Vector3.zero);

        var trunk = PigmentedLit("Corteza de palmera", new Color(0.46f, 0.40f, 0.31f), artFolder: ClearShoreArt);
        var sunnyLeaf = PigmentedLit("Frondas a la luz", new Color(0.38f, 0.52f, 0.24f), true, ClearShoreArt);
        var shadedLeaf = PigmentedLit("Frondas en sombra", new Color(0.24f, 0.39f, 0.19f), true, ClearShoreArt);
        var washedWood = PigmentedLit("Madera lavada", new Color(0.37f, 0.32f, 0.24f), artFolder: ClearShoreArt);
        var palm = SaveMesh(CreatePalm());
        var random = new System.Random(1613);
        var materials = new[] { trunk, sunnyLeaf, shadedLeaf };

        // Start the palms on dry land and leave gaps between groups to keep views of the water.
        for (int i = 0; i < 16; i++)
        {
            float angle = (i / 2) * 0.7854f + Range(random, -0.15f, 0.16f);
            float radius = Range(random, 24.5f, 33f);
            float x, y, z;
            do
            {
                x = Mathf.Cos(angle) * radius / 0.83f;
                z = Mathf.Sin(angle) * radius;
                y = BedHeight(x, z);
                radius += 1.25f;
            }
            while (y < WaterLevel + 0.22f);

            var tree = RenderMesh("Palmera", palms, palm, null, new Vector3(x, y - 0.12f, z));
            tree.rotation = Quaternion.Euler(0f, Range(random, 0f, 360f), 0f);
            float scale = Range(random, 0.82f, 1.28f);
            tree.localScale = new Vector3(scale, scale * Range(random, 0.94f, 1.17f), scale);
            tree.GetComponent<MeshRenderer>().sharedMaterials = materials;
        }

        BuildDriftwood(driftwood, "Tronco caído del este", washedWood, "ObstacleLow",
            new Vector3(2.25f, 0.20f, 4.25f), new Vector3(3.95f, 2.75f, 2.60f),
            new Vector3(6.70f, 1.36f, 2.82f), 0.29f, 0.17f, false, ClearShoreArt);
        BuildDriftwood(driftwood, "Rama bifurcada del oeste", washedWood, "ObstacleHigh",
            new Vector3(-6.05f, 0.18f, 2.8f), new Vector3(-5.25f, 1.84f, 2.45f),
            new Vector3(-4.32f, 2.20f, 3.4f), 0.22f, 0.068f, true, ClearShoreArt);
    }

    static Mesh CreatePalm()
    {
        var vertices = new List<Vector3>();
        var bark = new List<int>();
        var bright = new List<int>();
        var shaded = new List<int>();
        var crown = new Vector3(0.7f, 6.75f, 0.29f);
        AddTube(vertices, bark, Vector3.zero, new Vector3(-0.36f, 3.76f, 0.07f), crown, 0.28f, 0.115f);

        for (int i = 0; i < 10; i++)
        {
            float angle = i * 2.39996f;
            var outwards = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var side = Vector3.Cross(Vector3.up, outwards);
            float length = 2.5f + 0.8f * Mathf.Sin(i * 1.81f + 0.5f);
            float lift = i % 3 == 0 ? 1.12f : 0.62f;
            var elbow = crown + 0.42f * length * outwards + Vector3.up * lift;
            var tip = crown + length * outwards + Vector3.down * (0.5f + 0.25f * Mathf.Cos(i));
            var faces = i % 3 == 0 ? shaded : bright;
            AddTube(vertices, faces, crown, elbow, tip, 0.052f, 0.019f);
            for (int j = 0; j < 12; j++)
            {
                float t = 0.15f + j * 0.061f;
                var start = Curve(crown, elbow, tip, t);
                float width = (0.25f + 0.60f * Mathf.Sin(Mathf.PI * t)) * (1f - 0.40f * t);
                AddPalmLeaflet(vertices, faces, start, outwards, side, width);
                AddPalmLeaflet(vertices, faces, start, outwards, -side, width * 0.93f);
            }
        }
        var mesh = new Mesh { name = ClearShoreArt + "Palmera de ribera", subMeshCount = 3 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(bark, 0);
        mesh.SetTriangles(bright, 1);
        mesh.SetTriangles(shaded, 2);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddPalmLeaflet(List<Vector3> vertices, List<int> faces, Vector3 start,
        Vector3 outwards, Vector3 side, float width)
    {
        int first = vertices.Count;
        var mid = start + side * (0.49f * width) + outwards * (0.19f * width) + Vector3.up * 0.04f;
        vertices.Add(start - outwards * (0.055f * width));
        vertices.Add(start + outwards * (0.068f * width));
        vertices.Add(mid - outwards * (0.13f * width));
        vertices.Add(mid + outwards * (0.16f * width));
        vertices.Add(start + side * width + outwards * (0.49f * width) - Vector3.up * (0.23f * width));
        AddQuad(faces, first, first + 1, first + 2, first + 3);
        faces.Add(first + 2);
        faces.Add(first + 3);
        faces.Add(first + 4);
    }
}
