using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BeyondTheFrame.EditorTools
{
    /// <summary>
    /// Menu: Beyond the Frame ▸ 1. Create Valley Blockout   (brief phase 02)
    ///       Beyond the Frame ▸ 2. Create Experience Rig    (wires phases 03–07 + OSC)
    /// Run 1 then 2 in a scene that already has an XR Origin (GameObject ▸ XR ▸ XR Origin (VR)).
    /// </summary>
    public static class BeyondTheFrameMenu
    {
        const string RootFolder = "Assets/BeyondTheFrame";
        const string MatFolder = RootFolder + "/Materials";
        const float Floor = -40f; // valley floor height; the viewer stands on an overlook at y = 0

        // ───────────────────────────── 1. Valley blockout ─────────────────────────────

        [MenuItem("Beyond the Frame/1. Create Valley Blockout", priority = 1)]
        public static void CreateValleyBlockout()
        {
            var previous = GameObject.Find("BTF_Valley_Blockout");
            if (previous) Undo.DestroyObjectImmediate(previous);   // re-running replaces it
            var root = new GameObject("BTF_Valley_Blockout");
            Undo.RegisterCreatedObjectUndo(root, "Create Valley Blockout");

            var cliff = Mat("BTF_Cliff", new Color(0.30f, 0.27f, 0.24f));
            var rock = Mat("BTF_Rock", new Color(0.36f, 0.33f, 0.30f));
            var floor = Mat("BTF_ValleyFloor", new Color(0.27f, 0.35f, 0.20f));
            var foliage = Mat("BTF_Foliage", new Color(0.16f, 0.28f, 0.14f));
            var water = Mat("BTF_Water", new Color(0.18f, 0.27f, 0.30f), 0.92f);
            var mountain = Mat("BTF_Mountain", new Color(0.40f, 0.43f, 0.47f));
            var creature = Mat("BTF_Creature", new Color(0.45f, 0.38f, 0.30f));

            // Ground + overlook the viewer stands on
            Prim(PrimitiveType.Plane, "ValleyFloor", root.transform, new Vector3(0, Floor, 0), Vector3.zero, new Vector3(240, 1, 240), floor);
            Prim(PrimitiveType.Cube, "Overlook_Ledge", root.transform, new Vector3(0, -20, -2.5f), Vector3.zero, new Vector3(60, 40, 35), cliff);

            // Foreground framing elements (sit inside the left/right edges of the 2.39 frame)
            Prim(PrimitiveType.Cube, "Foreground_Rock_L", root.transform, new Vector3(-5.5f, 2.5f, 13f), new Vector3(8, 20, -6), new Vector3(3.5f, 7, 3), rock);
            Prim(PrimitiveType.Cube, "Foreground_Rock_R", root.transform, new Vector3(6.5f, 1.2f, 12f), new Vector3(-5, -15, 10), new Vector3(4, 4, 3), rock);

            // Focal point: a distant rock spire, slightly right of centre
            var spire = Prim(PrimitiveType.Cylinder, "FocalPoint_Spire", root.transform, new Vector3(40, 20, 420), Vector3.zero, new Vector3(28, 60, 28), cliff);
            Prim(PrimitiveType.Cylinder, "Spire_Cap", root.transform, new Vector3(40, 82, 420), new Vector3(0, 0, 4), new Vector3(34, 3, 34), foliage);

            // Lake (reflective surface)
            Prim(PrimitiveType.Cylinder, "Lake", root.transform, new Vector3(-30, Floor + 0.1f, 250), Vector3.zero, new Vector3(160, 0.05f, 110), water);

            // Mountain ring — full 360° so there is something to discover behind the viewer
            var rng = new System.Random(1993);
            var mountains = new GameObject("Mountains").transform;
            mountains.SetParent(root.transform, false);
            for (int a = 0; a < 360; a += 20)
            {
                float rad = (a + (float)rng.NextDouble() * 10f) * Mathf.Deg2Rad;
                float dist = 700f + (float)rng.NextDouble() * 250f;
                float h = 180f + (float)rng.NextDouble() * 160f;
                float w = 260f + (float)rng.NextDouble() * 180f;
                Prim(PrimitiveType.Sphere, $"Mountain_{a:000}", mountains,
                    new Vector3(Mathf.Sin(rad) * dist, Floor, Mathf.Cos(rad) * dist), Vector3.zero, new Vector3(w, h * 2f, w), mountain);
            }

            // Vegetation clusters on the valley floor
            var trees = new GameObject("Vegetation").transform;
            trees.SetParent(root.transform, false);
            int placed = 0;
            for (int tries = 0; placed < 160 && tries < 2000; tries++)
            {
                float rad = (float)rng.NextDouble() * Mathf.PI * 2f;
                float dist = 60f + (float)rng.NextDouble() * 540f;
                var p = new Vector3(Mathf.Sin(rad) * dist, 0f, Mathf.Cos(rad) * dist);
                if (new Vector2((p.x + 30f) / 80f, (p.z - 250f) / 55f).sqrMagnitude < 1.2f) continue; // keep out of the lake
                float w = 6f + (float)rng.NextDouble() * 4f, h = 10f + (float)rng.NextDouble() * 8f;
                p.y = Floor + h * 0.5f;
                Prim(PrimitiveType.Sphere, $"Tree_{placed:000}", trees, p, Vector3.zero, new Vector3(w, h, w), foliage);
                placed++;
            }

            // An original placeholder herd that crosses the valley when the spire is noticed
            var herd = new GameObject("Herd");
            herd.transform.SetParent(root.transform, false);
            herd.transform.position = new Vector3(-120, Floor, 330);
            herd.transform.rotation = Quaternion.LookRotation(Vector3.right);
            for (int i = 0; i < 5; i++)
            {
                var animal = new GameObject($"Creature_{i}").transform;
                animal.SetParent(herd.transform, false);
                animal.localPosition = new Vector3((i % 2 == 0 ? -1 : 1) * (4f + i * 3f), 0f, -i * 14f);
                float s = 0.8f + 0.1f * i;
                animal.localScale = Vector3.one * s;
                Prim(PrimitiveType.Capsule, "Body", animal, Vector3.zero, new Vector3(90, 0, 0), new Vector3(4, 6, 4), creature, local: true, localPos: new Vector3(0, 4, 0));
                Prim(PrimitiveType.Capsule, "Neck", animal, Vector3.zero, new Vector3(45, 0, 0), new Vector3(1.2f, 5, 1.2f), creature, local: true, localPos: new Vector3(0, 7, 7.5f));
                Prim(PrimitiveType.Sphere, "Head", animal, Vector3.zero, Vector3.zero, new Vector3(2, 1.6f, 2.6f), creature, local: true, localPos: new Vector3(0, 10.5f, 11f));
            }

            var wps = new List<Transform>();
            foreach (var pos in new[] { new Vector3(-120, Floor, 330), new Vector3(0, Floor, 365), new Vector3(140, Floor, 310) })
            {
                var wp = new GameObject($"Herd_Waypoint_{wps.Count}").transform;
                wp.SetParent(root.transform, false);
                wp.position = pos;
                wps.Add(wp);
            }
            var mover = herd.AddComponent<SimplePathMover>();
            mover.waypoints = wps.ToArray();
            mover.speed = 9f;
            herd.SetActive(false);

            // Point of interest on the spire → reveal the herd
            var reveal = spire.AddComponent<RevealSequence>();
            reveal.enableObjects = new[] { herd };
            reveal.pathMovers = new[] { mover };
            var poi = spire.AddComponent<PointOfInterest>();
            poi.id = "spire_herd";
            poi.dwellSeconds = 2.5f;
            if (poi.onTriggered == null) poi.onTriggered = new UnityEngine.Events.UnityEvent();
            UnityEventTools.AddPersistentListener(poi.onTriggered, reveal.Play);
            EditorUtility.SetDirty(poi);

            // Sun + atmospheric fog
            Light sun = RenderSettings.sun;
            if (!sun)
            {
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional) { sun = l; break; }
            }
            if (!sun)
            {
                var go = new GameObject("BTF_Sun");
                Undo.RegisterCreatedObjectUndo(go, "Create Sun");
                sun = go.AddComponent<Light>();
                sun.type = LightType.Directional;
            }
            Undo.RecordObject(sun.transform, "Sun");
            Undo.RecordObject(sun, "Sun");
            sun.transform.rotation = Quaternion.Euler(18f, -35f, 0f);
            sun.color = new Color(1f, 0.86f, 0.7f);
            sun.intensity = 1.6f;
            sun.shadows = LightShadows.Soft;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 60f;
            RenderSettings.fogEndDistance = 1400f;
            RenderSettings.fogColor = new Color(0.66f, 0.70f, 0.74f);

            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            Debug.Log("[BeyondTheFrame] Valley blockout created. Now run 'Beyond the Frame ▸ 2. Create Experience Rig'.");
        }

        // ───────────────────────────── 2. Experience rig ─────────────────────────────

        [MenuItem("Beyond the Frame/2. Create Experience Rig", priority = 2)]
        public static void CreateExperienceRig()
        {
            var origin = Object.FindFirstObjectByType<XROrigin>();
            if (!origin || !origin.Camera)
            {
                EditorUtility.DisplayDialog("Beyond the Frame",
                    "No XR Origin found.\n\nAdd one first: GameObject ▸ XR ▸ XR Origin (VR), then run this again.", "OK");
                return;
            }

            var cam = origin.Camera;
            Undo.RecordObject(cam, "Camera clip planes");
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 3000f);
            cam.nearClipPlane = Mathf.Min(cam.nearClipPlane, 0.05f);

            var shader = Shader.Find("BeyondTheFrame/CinematicMatte");
            if (!shader) Debug.LogWarning("[BeyondTheFrame] CinematicMatte shader not found — import Shaders/CinematicMatte.shader.");

            var previous = GameObject.Find("BTF_Experience");
            if (previous) Undo.DestroyObjectImmediate(previous);   // re-running replaces it (and any broken copy)
            var root = new GameObject("BTF_Experience");
            Undo.RegisterCreatedObjectUndo(root, "Create Experience Rig");

            // Viewpoints (element 0 = Director's Frame)
            var vpRoot = new GameObject("BTF_Viewpoints").transform;
            vpRoot.SetParent(root.transform, false);
            var vp0 = MakeViewpoint(vpRoot, "VP0_DirectorsFrame", "Director's Frame", new Vector3(0, 1.6f, 0), new Vector3(0, 1.6f, 100));
            var vp1 = MakeViewpoint(vpRoot, "VP1_ValleyFloor", "Valley floor", new Vector3(-60, Floor + 1.6f, 260), new Vector3(40, 20, 420));
            var vp2 = MakeViewpoint(vpRoot, "VP2_SpireSummit", "Spire summit", new Vector3(40, 86.6f, 410), new Vector3(0, -20, 0));

            // Frame anchor: 3 m in front of the Director's viewpoint, moves with it
            var anchor = new GameObject("BTF_FrameAnchor").transform;
            anchor.SetParent(vp0.transform, false);
            anchor.localPosition = new Vector3(0, 0, 3f);
            anchor.localRotation = Quaternion.identity;

            var matte = root.AddComponent<CinematicFrameMatte>();
            matte.frameAnchor = anchor;
            matte.targetCamera = cam;
            matte.matteShader = shader;

            var fader = root.AddComponent<ScreenFader>();
            fader.targetCamera = cam;
            fader.matteShader = shader;

            var vpm = root.AddComponent<ViewpointManager>();
            vpm.xrOrigin = origin;
            vpm.fader = fader;
            vpm.viewpoints = new List<Viewpoint> { vp0, vp1, vp2 };

            var gaze = root.AddComponent<GazeInterestSystem>();
            gaze.viewer = cam;
            gaze.viewpointManager = vpm;

            var audio = root.AddComponent<SpatialAudioDirector>();
            var title = CreateTitleCard(root.transform, cam);

            var phone = root.AddComponent<PhonesDownSequence>();
            phone.viewer = cam;
            phone.viewpoints = vpm;
            phone.frameMatte = matte;
            phone.unlitShader = Shader.Find("Universal Render Pipeline/Unlit");

            var director = root.AddComponent<ExperienceDirector>();
            director.frameMatte = matte;
            director.viewpoints = vpm;
            director.fader = fader;
            director.audioDirector = audio;
            director.gaze = gaze;
            director.titleCard = title;
            director.phoneSequence = phone;

            var input = root.AddComponent<ExperienceInput>();
            input.director = director;

            var roam = root.AddComponent<FreeRoam>();   // off by default: L / left stick click to explore freely
            roam.xrOrigin = origin;
            roam.frameMatte = matte;

            var osc = root.AddComponent<OscStateBroadcaster>();
            osc.director = director;
            osc.frameMatte = matte;
            osc.gaze = gaze;
            osc.viewer = cam;

            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            Debug.Log("[BeyondTheFrame] Experience rig created. Remove or disable the XR Origin's locomotion " +
                      "(teleport / move / turn providers) so the controller buttons only drive the experience.");
        }

        // ───────────────────────────── helpers ─────────────────────────────

        static Viewpoint MakeViewpoint(Transform parent, string objName, string displayName, Vector3 pos, Vector3 lookAt)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.LookRotation(lookAt - pos, Vector3.up);
            var vp = go.AddComponent<Viewpoint>();
            vp.displayName = displayName;
            return vp;
        }

        static TitleCard CreateTitleCard(Transform parent, Camera cam)
        {
            var go = new GameObject("BTF_TitleCard");
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = "The movie doesn't end at the frame.";
            tmp.fontSize = 0.9f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(0.96f, 0.93f, 0.86f);
            tmp.rectTransform.sizeDelta = new Vector2(1.8f, 0.5f);
            var card = go.AddComponent<TitleCard>();
            card.text = tmp;
            card.viewer = cam;
            return card;
        }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 worldPos, Vector3 euler, Vector3 scale,
                               Material mat, bool local = false, Vector3 localPos = default)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            if (local) go.transform.localPosition = localPos;
            else go.transform.position = worldPos;
            if (local) go.transform.localRotation = Quaternion.Euler(euler);
            else go.transform.rotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        static Material Mat(string name, Color color, float smoothness = 0.1f)
        {
            if (!AssetDatabase.IsValidFolder(RootFolder)) AssetDatabase.CreateFolder("Assets", "BeyondTheFrame");
            if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder(RootFolder, "Materials");

            string path = $"{MatFolder}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing) return existing;

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader)
            {
                Debug.LogError("[BeyondTheFrame] URP Lit shader not found — is this a URP project?");
                shader = Shader.Find("Standard");
            }
            var m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
