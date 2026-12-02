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
/// Regenerates mangrove shoreline, underwater obstacles and camera diffusion for the green lagoon.
/// </summary>
public static partial class MManateeShowcaseSetup
{
    [MenuItem("Manatee/Showcase/Update green lagoon scenery")]
    static void UpdateGreenHabitat()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetSceneByPath(ShowcaseScene);
        if (!scene.isLoaded) scene = EditorSceneManager.OpenScene(ShowcaseScene, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var roots = scene.GetRootGameObjects();
        var scenarios = roots.Select(root => root.GetComponent<MManateeShowcaseScenarios>()).Single(item => item);
        var green = ((GameObject)GetReference(scenarios, "greenLagoon")).transform;
        BuildGreenHabitat(green);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("Saved the green lagoon with mangroves, obstacles and underwater diffusion.");
    }

    static void BuildGreenHabitat(Transform green)
    {
        var landscape = green.Find("Laguna — fondo y lámina de agua");
        landscape.Find("Lecho arenoso").GetComponent<MeshFilter>().sharedMesh =
            SaveMesh(Grid(GreenArt + "Lecho del canal", 115f, 124, MangroveHeight));
        RemoveChild(landscape, "Orillas — caliza y vegetación");
        RemoveChild(green, "Manchones de pasto");
        RemoveChild(green, "Manglar — raíces y orillas");
        RemoveChild(green, "Obstáculos de la zona de nado");

        var bark = PigmentedLit("Corteza de mangle", new Color(0.30f, 0.22f, 0.13f));
        var driftwood = PigmentedLit("Troncos sumergidos", new Color(0.32f, 0.26f, 0.15f));
        var reeds = PigmentedLit("Juncos del canal", new Color(0.31f, 0.43f, 0.17f), true);
        var slate = PigmentedLit("Pizarra del canal", new Color(0.30f, 0.34f, 0.29f));
        var canopyLight = PigmentedLit("Copa de mangle - luz", new Color(0.28f, 0.42f, 0.15f));
        var canopyShadow = PigmentedLit("Copa de mangle - sombra", new Color(0.16f, 0.29f, 0.13f));
        var bank = Child("Manglar — raíces y orillas", green, Vector3.zero);
        var obstacles = Child("Obstáculos de la zona de nado", green, Vector3.zero);
        var rocks = AssetDatabase.LoadAssetAtPath<Mesh>(ExistingArt + "Roca de caliza.asset");
        var grasses = AssetDatabase.LoadAssetAtPath<Mesh>(ExistingArt + "Praderas de pastos marinos.asset");
        var canopy = SaveMesh(MakeCanopy());
        Mesh[] trees = { MakeMangrove(117), MakeMangrove(229), MakeMangrove(371) };
        var random = new System.Random(5221);

        for (int i = 0; i < 18; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            float z = -28f + (i / 2) * 6.5f + Range(random, -1.9f, 1.9f);
            float x = ChannelAxis(z) + side * Range(random, 13.2f, 20.4f);
            float size = Range(random, 0.83f, 1.40f);
            Vector3 ground = new Vector3(x, MangroveHeight(x, z), z);
            var tree = RenderMesh("Mangle de raíces aéreas", bank, trees[i % trees.Length], bark, ground);
            tree.rotation = Quaternion.Euler(0f, Range(random, 0f, 360f), 0f);
            tree.localScale = new Vector3(size, size, size);
            for (int j = 0; j < 5; j++)
            {
                float angle = j * 2.39996f + i;
                var crown = new Vector3(Mathf.Cos(angle) * 1.45f, 5.35f + Range(random, 0.1f, 0.9f),
                    Mathf.Sin(angle) * 1.45f);
                var leaves = RenderMesh("Copa", tree, canopy, j % 3 == 0 ? canopyShadow : canopyLight, tree.TransformPoint(crown));
                leaves.localScale = new Vector3(Range(random, 1.15f, 1.90f), Range(random, 0.62f, 0.94f), Range(random, 1.15f, 1.85f));
                leaves.localRotation = Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f);
            }
        }

        for (int i = 0; i < 46; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            float z = -22f + (i / 2) * 2.0f + Range(random, -0.8f, 0.9f);
            float x = ChannelAxis(z) + side * Range(random, 10.7f, 15.5f);
            float y = MangroveHeight(x, z);
            float width = Range(random, 1.7f, 3.5f);
            float length = Range(random, 0.95f, 2.3f);
            DressedMesh("Junco de orilla", bank, grasses, reeds, new Vector3(x, y, z),
                new Vector3(width, length, width * 0.73f), Range(random, 0f, 360f));
            if (i % 3 == 0)
                DressedMesh("Banco de pizarra", bank, rocks, slate, new Vector3(x, y - 0.12f, z),
                    new Vector3(width * 1.75f, width * 0.39f, width * 1.22f), Range(random, -22f, 28f));
        }

        BuildDriftwood(obstacles, "Tronco bajo del canal", driftwood, "ObstacleLow",
            new Vector3(4.0f, 0.36f, 1.15f), new Vector3(5.05f, 1.28f, 0.33f),
            new Vector3(7.08f, 0.95f, 1.05f), 0.23f, 0.12f, false);
        BuildDriftwood(obstacles, "Rama bifurcada del oeste", driftwood, "ObstacleHigh",
            new Vector3(-5.25f, 0.22f, 3.4f), new Vector3(-5.20f, 1.78f, 3.05f),
            new Vector3(-4.0f, 2.75f, 3.2f), 0.27f, 0.075f, true);
        BuildDriftwood(bank, "Raíz arqueada del banco norte", bark, null,
            new Vector3(-9.6f, 0.18f, 7.6f), new Vector3(-8.3f, 6.8f, 9.5f),
            new Vector3(-5.8f, 0.21f, 10.4f), 0.38f, 0.16f, true);

        Selection.activeGameObject = green.gameObject;
    }

    static void MoveClearShoreColliders(Transform scenery, Transform clear)
    {
        var shared = scenery.Find("Fondo — suelo compartido") ?? scenery.Find("Fondo — colisiones compartidas");
        var shore = clear.Find("Colisiones de orilla") ?? Child("Colisiones de orilla", clear, Vector3.zero);
        // Keep the existing floor shape and collider for the route and grazing area.
        foreach (var collider in shared.GetComponentsInChildren<MeshCollider>(true))
            if (collider.CompareTag("Obstacle")) collider.transform.SetParent(shore, true);
        shared.name = "Fondo — suelo compartido";
    }

    static void RemoveChild(Transform parent, string name)
    {
        var item = parent.Find(name);
        if (item) Object.DestroyImmediate(item.gameObject);
    }

    static float ChannelAxis(float z) => 2.9f * Mathf.Sin(z * 0.145f) - 0.75f;

    static float MangroveHeight(float x, float z)
    {
        float routeBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(9.1f, 14.8f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z))));
        float ripples = Mathf.PerlinNoise(x * 0.094f + 19f, z * 0.11f + 12f);
        float channelEdge = Mathf.Abs(x - ChannelAxis(z)) + (ripples - 0.5f) * 3.1f;
        float lateralBank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(11.0f, 23f, channelEdge));
        float distantBank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(29f, 44f, Mathf.Abs(z)));
        float height = 0.18f + 0.30f * ripples + Mathf.Max(lateralBank, distantBank * 0.86f) * (6.2f + 2.1f * ripples);
        return Mathf.Lerp(BedHeight(x, z), height, routeBlend);
    }

    static void BuildDriftwood(Transform parent, string name, Material bark, string layer,
        Vector3 start, Vector3 middle, Vector3 end, float baseRadius, float tipRadius, bool branching,
        string artFolder = GreenArt)
    {
        var vertices = new List<Vector3>();
        var faces = new List<int>();
        var bend = middle - start;
        var span = end - start;
        AddTube(vertices, faces, Vector3.zero, bend, span, baseRadius, tipRadius);
        if (branching)
        {
            Vector3 branch = Curve(Vector3.zero, bend, span, 0.56f);
            AddTube(vertices, faces, branch, branch + new Vector3(-0.28f, 0.32f, 0.56f),
                branch + new Vector3(-0.76f, 0.70f, 1.05f), baseRadius * 0.50f, 0.038f);
        }
        var mesh = SaveMesh(CreateMesh(artFolder + name, vertices, faces));
        var piece = RenderMesh(name, parent, mesh, bark, start).gameObject;
        if (layer == null) return;
        piece.layer = LayerMask.NameToLayer(layer);
        piece.tag = "Obstacle";
        piece.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    static Mesh MakeMangrove(int seed)
    {
        var vertices = new List<Vector3>();
        var faces = new List<int>();
        var random = new System.Random(seed);
        Vector3 top = new Vector3(Range(random, -0.72f, 0.72f), 5.6f, Range(random, -0.6f, 0.6f));
        AddTube(vertices, faces, Vector3.zero, new Vector3(-0.55f, 3f, 0.36f), top, 0.41f, 0.13f);
        for (int i = 0; i < 8; i++)
        {
            float angle = i * 2.39996f;
            Vector3 outwards = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 rootStart = new Vector3(-0.17f, Range(random, 1.7f, 3.0f), 0.12f);
            AddTube(vertices, faces, rootStart, outwards * 0.92f + Vector3.up * Range(random, 1.5f, 2.3f),
                outwards * Range(random, 1.65f, 3.25f) - Vector3.up * 0.35f, Range(random, 0.15f, 0.23f), 0.065f);
            if (i >= 5) continue;
            AddTube(vertices, faces, Vector3.up * Range(random, 3.25f, 4.65f),
                top * 0.74f + outwards * 0.87f, top + outwards * Range(random, 1.15f, 2.0f), 0.16f, 0.04f);
        }
        return SaveMesh(CreateMesh(GreenArt + $"Raíces de mangle {seed}", vertices, faces));
    }

    static void AddTube(List<Vector3> vertices, List<int> faces, Vector3 a, Vector3 b, Vector3 c, float radius, float tip)
    {
        const int rings = 12, sides = 9;
        int first = vertices.Count;
        Vector3 reference = Mathf.Abs(Vector3.Dot((c - a).normalized, Vector3.up)) < 0.78f ? Vector3.up : Vector3.right;
        for (int ring = 0; ring <= rings; ring++)
        {
            float t = ring / (float)rings;
            var point = Curve(a, b, c, t);
            var tangent = Vector3.Lerp(b - a, c - b, t).normalized;
            var x = Vector3.Cross(tangent, reference).normalized;
            var y = Vector3.Cross(tangent, x);
            for (int side = 0; side < sides; side++)
            {
                float angle = 2f * Mathf.PI * side / sides;
                float ripple = 1f + 0.10f * Mathf.Sin(angle * 3f + t * 4.5f);
                vertices.Add(point + (x * Mathf.Cos(angle) + y * Mathf.Sin(angle)) * (Mathf.Lerp(radius, tip, t) * ripple));
                if (ring == rings) continue;
                int p = first + ring * sides + side;
                int next = first + ring * sides + (side + 1) % sides;
                AddQuad(faces, p, next, p + sides, next + sides);
            }
        }
        int last = first + rings * sides;
        for (int side = 1; side < sides - 1; side++)
        {
            faces.Add(first); faces.Add(first + side + 1); faces.Add(first + side);
            faces.Add(last); faces.Add(last + side); faces.Add(last + side + 1);
        }
    }

    static Vector3 Curve(Vector3 a, Vector3 b, Vector3 c, float t) => Vector3.Lerp(Vector3.Lerp(a, b, t), Vector3.Lerp(b, c, t), t);

    static Mesh MakeCanopy()
    {
        const int rows = 12, sides = 24;
        var vertices = new List<Vector3>();
        var faces = new List<int>();
        for (int row = 0; row <= rows; row++)
        for (int side = 0; side < sides; side++)
        {
            float polar = Mathf.PI * row / rows;
            float azimuth = Mathf.PI * 2f * side / sides;
            float bulge = 1f + 0.12f * Mathf.Cos(azimuth * 5f + polar * 3f) * Mathf.Sin(polar) +
                0.08f * Mathf.Sin(azimuth * 3f - polar * 7f) * Mathf.Sin(polar);
            vertices.Add(new Vector3(Mathf.Sin(polar) * Mathf.Cos(azimuth), Mathf.Cos(polar),
                Mathf.Sin(polar) * Mathf.Sin(azimuth)) * bulge);
            if (row == rows) continue;
            int p = row * sides + side;
            int next = row * sides + (side + 1) % sides;
            AddQuad(faces, p, next, p + sides, next + sides);
        }
        return CreateMesh(GreenArt + "Copa orgánica de mangle", vertices, faces);
    }

    static void AddQuad(List<int> faces, int a, int b, int c, int d)
    {
        faces.Add(a); faces.Add(b); faces.Add(c);
        faces.Add(b); faces.Add(d); faces.Add(c);
    }

    static Mesh CreateMesh(string name, List<Vector3> vertices, List<int> faces)
    {
        var mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(faces, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static GameObject AddSubmergedDiffusion(MManateeShowcaseCamera camera)
    {
        var material = MaterialAsset(GreenArt + "Difusión bajo el agua", "Manatee/Underwater Diffusion");
        material.SetFloat("_WaterLevel", WaterLevel);
        EditorUtility.SetDirty(material);
        var veil = AddSubmergedDiffusion(camera, "Difusión submarina — solo Laguna verde", material);
        veil.SetActive(false);
        return veil;
    }

    static GameObject AddSubmergedDiffusion(MManateeShowcaseCamera camera, string name, Material material)
    {
        RemoveChild(camera.transform, name);
        const string meshName = GreenArt + "Plano de difusión";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Art + meshName + ".asset");
        if (!mesh)
        {
            mesh = new Mesh
            {
                name = meshName,
                vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) },
                triangles = new[] { 0, 1, 2, 1, 3, 2 },
            };
            mesh.RecalculateBounds();
            mesh = SaveMesh(mesh);
        }
        var veil = RenderMesh(name, camera.transform, mesh, material, camera.transform.TransformPoint(0f, 0f, 0.28f));
        veil.localRotation = Quaternion.identity;
        var renderer = veil.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.allowOcclusionWhenDynamic = false;
        return veil.gameObject;
    }
}
