using System.Collections.Generic;
using System.IO;
using System.Linq;
using NianticSpatial.NSDK.AR.Occlusion;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>
/// Adds the menu item "Tap To Place > Create Game Scene".
/// It copies Niantic's DepthDisplay scene (which is left unchanged) and turns the copy into the game.
/// </summary>
public static class TapToPlaceSceneBuilder
{
    private const string SourceScene = "Assets/Samples/Depth/Scenes/DepthDisplay.unity";
    private const string Root = "Assets/TapToPlace";
    private const string GameScene = Root + "/Scenes/TapToPlace.unity";

    [MenuItem("Tap To Place/Create Game Scene")]
    private static void CreateGameScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        // Never overwrite a game scene that may have been edited by hand.
        if (File.Exists(GameScene))
        {
            RepairPrefabLinks(EditorSceneManager.OpenScene(GameScene));
            return;
        }

        Directory.CreateDirectory(Root + "/Scenes");
        Directory.CreateDirectory(Root + "/Prefabs");
        Directory.CreateDirectory(Root + "/Materials");
        AssetDatabase.Refresh();

        CreateTargetPrefab();
        CreateBallPrefab();

        if (!AssetDatabase.CopyAsset(SourceScene, GameScene))
        {
            Debug.LogError("[TapToPlace] Could not copy " + SourceScene);
            return;
        }

        var scene = EditorSceneManager.OpenScene(GameScene);

        // Remove the sample's depth overlay and menus. The AR camera and depth setup stay.
        foreach (var rootObject in scene.GetRootGameObjects())
        {
            if (rootObject.name == "Canvas" || rootObject.name == "DepthDisplayDemo")
            {
                Object.DestroyImmediate(rootObject);
            }
        }

        var occlusion = Object.FindFirstObjectByType<NsdkOcclusionExtension>();
        if (occlusion == null)
        {
            Debug.LogError("[TapToPlace] NsdkOcclusionExtension was not found in the copied scene.");
            return;
        }

        // The sample scene has no light because it only shows depth.
        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        var game = new GameObject("TapToPlaceGame").AddComponent<TapToPlaceGame>();
        var serialized = new SerializedObject(game);
        serialized.FindProperty("_camera").objectReferenceValue = occlusion.GetComponent<Camera>();
        serialized.FindProperty("_occlusion").objectReferenceValue = occlusion;
        LinkPrefabs(serialized);
        CreateUI(game, serialized);
        serialized.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        PutFirstInBuild();
        AssetDatabase.SaveAssets();
        Selection.activeGameObject = game.gameObject;
        Debug.Log("[TapToPlace] Game scene created at " + GameScene);
    }

    /// <summary>Fills in missing prefab links in an existing game scene and leaves everything else alone.</summary>
    private static void RepairPrefabLinks(UnityEngine.SceneManagement.Scene scene)
    {
        var game = Object.FindFirstObjectByType<TapToPlaceGame>();
        if (game == null)
        {
            Debug.LogError("[TapToPlace] The game scene has no TapToPlaceGame object.");
            return;
        }

        var serialized = new SerializedObject(game);
        LinkPrefabs(serialized);
        if (serialized.ApplyModifiedPropertiesWithoutUndo())
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[TapToPlace] Opened the game scene and repaired its prefab links.");
        }
        else
        {
            Debug.Log("[TapToPlace] The game scene already exists, so it was opened instead.");
        }
    }

    /// <summary>
    /// Prefabs are loaded here, after the scene is open, because opening a scene
    /// can unload assets that were loaded before it and leave the links empty.
    /// </summary>
    private static void LinkPrefabs(SerializedObject game)
    {
        LinkIfMissing<TapTarget>(game.FindProperty("_targetPrefab"), "Target");
        LinkIfMissing<ThrownBall>(game.FindProperty("_ballPrefab"), "Ball");
    }

    private static void LinkIfMissing<T>(SerializedProperty property, string prefabName) where T : Component
    {
        if (property.objectReferenceValue != null)
        {
            return;
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Root}/Prefabs/{prefabName}.prefab");
        if (prefab == null)
        {
            Debug.LogError($"[TapToPlace] {prefabName}.prefab is missing.");
            return;
        }

        property.objectReferenceValue = prefab.GetComponent<T>();
    }

    /// <summary>Makes the app open the game instead of the samples' Home menu.</summary>
    private static void PutFirstInBuild()
    {
        var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(GameScene, true) };
        scenes.AddRange(EditorBuildSettings.scenes.Where(s => s.path != GameScene));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    // ---- Prefabs ----

    /// <summary>A 30 cm bullseye on a short stand. Its origin is at the base, so it sits on the surface.</summary>
    private static TapTarget CreateTargetPrefab()
    {
        var red = CreateMaterial("TargetRed", new Color(0.9f, 0.2f, 0.2f));
        var white = CreateMaterial("TargetWhite", Color.white);

        var root = new GameObject("Target");
        var model = new GameObject("Model");
        model.transform.SetParent(root.transform, false);

        const float centerHeight = 0.25f;
        AddPart(model.transform, "Stand", white, new Vector3(0, 0.05f, 0), Quaternion.identity, new Vector3(0.02f, 0.05f, 0.02f));

        // Cylinders turned to face the player. Each smaller ring sits slightly in front of the last.
        var facing = Quaternion.Euler(90f, 0f, 0f);
        AddPart(model.transform, "Outer Ring", red, new Vector3(0, centerHeight, 0), facing, new Vector3(0.3f, 0.01f, 0.3f));
        AddPart(model.transform, "Middle Ring", white, new Vector3(0, centerHeight, -0.004f), facing, new Vector3(0.2f, 0.01f, 0.2f));
        AddPart(model.transform, "Bullseye", red, new Vector3(0, centerHeight, -0.008f), facing, new Vector3(0.1f, 0.01f, 0.1f));

        var box = model.AddComponent<BoxCollider>();
        box.center = new Vector3(0, centerHeight, 0);
        box.size = new Vector3(0.28f, 0.28f, 0.05f);

        var target = root.AddComponent<TapTarget>();
        var serialized = new SerializedObject(target);
        serialized.FindProperty("_model").objectReferenceValue = model;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        return SavePrefab(root).GetComponent<TapTarget>();
    }

    private static ThrownBall CreateBallPrefab()
    {
        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "Ball";
        ball.transform.localScale = Vector3.one * 0.08f;
        ball.GetComponent<Renderer>().sharedMaterial = CreateMaterial("Ball", new Color(1f, 0.8f, 0.1f));

        var body = ball.AddComponent<Rigidbody>();
        body.mass = 0.2f;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        // The ball is fast and the targets are thin, so this stops it passing straight through.
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        ball.AddComponent<ThrownBall>();
        return SavePrefab(ball).GetComponent<ThrownBall>();
    }

    private static void AddPart(Transform parent, string name, Material material, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        part.name = name;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localRotation = rotation;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = material;
        Object.DestroyImmediate(part.GetComponent<Collider>());
    }

    private static Material CreateMaterial(string name, Color color)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetColor("_BaseColor", color);
        AssetDatabase.CreateAsset(material, $"{Root}/Materials/{name}.mat");
        return material;
    }

    private static GameObject SavePrefab(GameObject instance)
    {
        var prefab = PrefabUtility.SaveAsPrefabAsset(instance, $"{Root}/Prefabs/{instance.name}.prefab");
        Object.DestroyImmediate(instance);
        return prefab;
    }

    // ---- UI ----

    private static void CreateUI(TapToPlaceGame game, SerializedObject serialized)
    {
        var canvas = new GameObject("Game UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;

        var status = CreateText("Status", canvas.transform, 52, Color.white);
        status.gameObject.AddComponent<Outline>().effectDistance = new Vector2(2, -2);
        Place(status.rectTransform, new Vector2(0.5f, 1f), new Vector2(0, -130), new Vector2(980, 180));

        serialized.FindProperty("_statusText").objectReferenceValue = status;
        serialized.FindProperty("_undoButton").objectReferenceValue = CreateButton("Undo", canvas.transform, -340, game.Undo);
        serialized.FindProperty("_startButton").objectReferenceValue = CreateButton("Start", canvas.transform, 0, game.StartRound);
        serialized.FindProperty("_clearButton").objectReferenceValue = CreateButton("Clear", canvas.transform, 340, game.ClearAll);
    }

    private static Button CreateButton(string label, Transform parent, float x, UnityAction onClick)
    {
        var button = new GameObject(label, typeof(Image), typeof(Button)).GetComponent<Button>();
        button.transform.SetParent(parent, false);
        button.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.85f);
        Place((RectTransform)button.transform, new Vector2(0.5f, 0f), new Vector2(x, 120), new Vector2(310, 130));
        UnityEventTools.AddPersistentListener(button.onClick, onClick);

        var text = CreateText("Label", button.transform, 44, Color.black);
        text.text = label;
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.sizeDelta = Vector2.zero;
        return button;
    }

    private static Text CreateText(string name, Transform parent, int size, Color color)
    {
        var text = new GameObject(name, typeof(Text)).GetComponent<Text>();
        text.transform.SetParent(parent, false);
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = color;

        // Text must not block taps on the world behind it.
        text.raycastTarget = false;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
