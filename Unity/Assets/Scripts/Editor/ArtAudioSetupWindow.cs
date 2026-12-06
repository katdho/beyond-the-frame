using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace BeyondTheFrame.EditorTools
{
    /// <summary>
    /// Beyond the Frame ▸ 3. Art and Audio Setup...
    ///
    /// Finds the downloaded art and audio anywhere under Assets/ (Poly Haven sky + textures,
    /// Quaternius nature + dinosaur FBXs, Freesound clips by their download ID) and builds:
    ///   sky + ambient light, a sculpted terrain painted with three layers, vegetation and rocks,
    ///   a rock spire (the gaze landmark), foreground framing, animated dinosaurs (herd + grazers),
    ///   every audio slot wired up, a film-look post-processing volume, and CREDITS.md.
    /// Everything it makes goes under "BTF_Art" and Assets/BeyondTheFrame/Generated, so you can
    /// re-run it (Rebuild) after changing a setting. The blockout is hidden, not deleted.
    /// </summary>
    public class ArtAudioSetupWindow : EditorWindow
    {
        // ───────────────────────────── layout of the world (matches the blockout + rig) ─────────────────────────────
        const string Gen = "Assets/BeyondTheFrame/Generated";
        const float Floor = -39.6f;                          // valley floor, just above the lake surface (-39.9)
        static readonly Vector3 TerrainOrigin = new Vector3(-1200f, -60f, -1200f);
        static readonly Vector3 TerrainSize = new Vector3(2400f, 400f, 2400f);
        static readonly Vector2 ValleyCentre = new Vector2(0f, 350f);
        static readonly Vector2 LakeCentre = new Vector2(-30f, 250f);
        static readonly Vector2 LakeRadii = new Vector2(85f, 58f);
        static readonly Vector2 SpireXZ = new Vector2(40f, 420f);

        // ───────────────────────────── Freesound catalogue (your downloads) ─────────────────────────────
        enum Slot { Soundtrack, Wind, Water, Jungle, Roar, Footsteps, Rumble, Rustle, RevealStinger, ReturnStinger, Notification }

        class Sound
        {
            public int id; public string title, author, license, keys; public Slot slot; public int pref;
            public bool NonCommercial => license.Contains("NC");
            public string Url => $"https://freesound.org/s/{id}/";
        }

        static readonly Sound[] Catalog =
        {
            new Sound { id = 685002, title = "ABX_01_Ambient_Pad.wav", author = "nolit47", license = "CC BY 4.0", slot = Slot.Soundtrack, keys = "ambient_pad|abx_01" },
            new Sound { id = 156414, title = "Wind blowing into some cactus spine, Atacama", author = "felix.blume", license = "CC0", slot = Slot.Wind, keys = "cactus|atacama|wind blowing" },
            new Sound { id = 674672, title = "Waterfall distant in the forest, Aguas Frias, Amazon", author = "felix.blume", license = "CC0", slot = Slot.Water, keys = "waterfall|aguas" },
            new Sound { id = 493721, title = "ambience scary jungle.mp3", author = "marchon11", license = "CC BY 3.0", slot = Slot.Jungle, keys = "scary jungle|jungle" },
            new Sound { id = 641743, title = "Dinosaur Roars and Growls V2", author = "GojiS.O.S.", license = "CC0", slot = Slot.Roar, keys = "roars and growls|growls" },
            new Sound { id = 586545, title = "Dinosaur Roars Pack 2", author = "GreatNate98", license = "CC BY 4.0", slot = Slot.Roar, keys = "roars pack|roars_pack" },
            new Sound { id = 278229, title = "dinosaur.wav", author = "scorepion", license = "CC BY-NC 4.0", slot = Slot.Roar, keys = "scorepion" },
            new Sound { id = 385013, title = "Heavy Dinosaur Footsteps (Water)", author = "theguitarmanjp", license = "CC BY 4.0", slot = Slot.Footsteps, keys = "heavy dinosaur footsteps|dinosaur footsteps", pref = 0 },
            new Sound { id = 480677, title = "R27-46-Many Run By on Dirty Floor.wav", author = "craigsmith", license = "CC0", slot = Slot.Rumble, keys = "many run by|r27-46" },
            new Sound { id = 470641, title = "Footsteps in a mown field", author = "arnaud coutancier", license = "CC BY-NC 3.0", slot = Slot.Rustle, keys = "mown field" },
            new Sound { id = 218524, title = "Movie Swell 2", author = "jordivburgel", license = "CC0", slot = Slot.RevealStinger, keys = "movie swell|swell" },
            new Sound { id = 755318, title = "DSGNStngr_Freebie2_Cinematis_Vol3", author = "guidofm", license = "CC0", slot = Slot.ReturnStinger, keys = "dsgnstngr|stngr|stinger" },
            new Sound { id = 234563, title = "Notification Up II", author = "FoolBoyMedia", license = "CC BY-NC 4.0", slot = Slot.Notification, keys = "notification up|notification" },
        };

        // ───────────────────────────── what was found / chosen ─────────────────────────────
        class TexSet
        {
            public string baseName; public float tile; public Texture2D diffuse, normal; public bool normalIsDX;
            public TexSet(string n, float t) { baseName = n; tile = t; }
        }

        Texture2D sky;
        // roles, in this order: 0 ground, 1 rock, 2 mud, 3 grass (the grass one is found by name, e.g. Poly Haven "aerial_grass_rock")
        readonly TexSet[] layers = { new TexSet("forest_ground_06", 7f), new TexSet("rock_path", 10f), new TexSet("brown_mud_03", 6f), new TexSet("", 8f) };
        readonly List<GameObject> trees = new List<GameObject>(), plants = new List<GameObject>(), rocks = new List<GameObject>(), grass = new List<GameObject>();
        readonly List<GameObject> sauropods = new List<GameObject>(), herbivores = new List<GameObject>(), carnivores = new List<GameObject>();
        AudioClip soundtrack, wind, water, jungle, footsteps, rumble, rustle, revealStinger, returnStinger, notification;
        readonly List<AudioClip> roars = new List<AudioClip>();
        readonly Dictionary<AudioClip, Sound> info = new Dictionary<AudioClip, Sound>();
        readonly List<string> skippedNC = new List<string>();

        bool allowNonCommercial = true;   // class use: NonCommercial licences are fine (credit still required)
        bool hideBlockout = true;
        int seed = 1993, treeCount = 1100, plantCount = 2000, groundCount = 2800, rockCount = 160, dinoCount = 40;
        bool includePredators = true;
        readonly HashSet<GameObject> excluded = new HashSet<GameObject>();
        bool showModelList;
        float dinoYawOffset;
        Vector2 scroll;

        static readonly string[] TreeKeys = { "tree", "pine", "palm", "willow", "fir", "spruce", "conifer" };
        static readonly string[] PlantKeys = { "fern", "plant", "bush", "shrub", "reed", "cattail", "leaf", "leaves" };
        static readonly string[] RockKeys = { "rock", "boulder", "stone", "cliff" };
        static readonly string[] SkipKeys = { "birch", "cherry", "flower", "mushroom", "petal", "clover", "pebble", "dead", "stump", "rockpath", "path", "cactus", "lilypad", "log", "fence" };
        // found but off by default (tick them in the window to use them): colourful or non-prehistoric looks
        static readonly string[] DefaultOffKeys = { "autumn", "snow", "winter" };   // plus anything whose leaves aren't green (checked by colour)
        static readonly string[] FoliageTexKeys = { "leaf", "leaves", "grass", "fern", "flower", "petal" };
        static readonly string[] SauropodKeys = { "apatosaurus", "brachiosaurus", "diplodocus", "brontosaurus", "sauropod", "longneck" };
        static readonly string[] HerbivoreKeys = { "parasaurolophus", "stegosaurus", "triceratops", "ankylosaurus", "iguanodon" };
        static readonly string[] CarnivoreKeys = { "trex", "t-rex", "t_rex", "tyrannosaurus", "raptor", "allosaurus", "spinosaurus" };

        [MenuItem("Beyond the Frame/3. Art and Audio Setup...", priority = 3)]
        static void Open()
        {
            var w = GetWindow<ArtAudioSetupWindow>("BTF Art & Audio");
            w.minSize = new Vector2(440, 520);
            w.Scan();
        }

        // ───────────────────────────── UI ─────────────────────────────

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("1. Import your downloads anywhere under Assets/ (unzip first; for Quaternius keep the FBX folders).\n" +
                                    "2. Scan, check what was found (drag in anything it missed).\n3. Build. Re-run Build after changes.", MessageType.Info);
            if (GUILayout.Button("Scan project", GUILayout.Height(26))) Scan();

            Header("Sky");
            sky = (Texture2D)EditorGUILayout.ObjectField("Sky HDRI", sky, typeof(Texture2D), false);

            Header("Terrain layers (diffuse + normal)");
            foreach (var l in layers)
            {
                EditorGUILayout.LabelField(string.IsNullOrEmpty(l.baseName) ? "grass (optional: any texture with 'grass' + 'diff' in its name)" : l.baseName, EditorStyles.miniBoldLabel);
                l.diffuse = (Texture2D)EditorGUILayout.ObjectField("  Diffuse", l.diffuse, typeof(Texture2D), false);
                l.normal = (Texture2D)EditorGUILayout.ObjectField("  Normal", l.normal, typeof(Texture2D), false);
                l.tile = EditorGUILayout.FloatField("  Tile size (m)", l.tile);
            }

            Header("Models found");
            ListLine("Trees", trees);
            ListLine("Ferns / plants", plants);
            ListLine("Rocks", rocks);
            ListLine("Ground cover (grass)", grass);
            showModelList = EditorGUILayout.Foldout(showModelList, "Choose which trees, plants and rocks to use", true);
            if (showModelList)
            {
                foreach (var (label, list) in new[] { ("Trees", trees), ("Ferns / plants", plants), ("Ground cover", grass), ("Rocks", rocks) })
                {
                    EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel);
                    foreach (var m in list)
                    {
                        bool on = EditorGUILayout.ToggleLeft("  " + m.name, !excluded.Contains(m));
                        if (on) excluded.Remove(m); else excluded.Add(m);
                    }
                }
            }
            ListLine("Sauropods (herd)", sauropods);
            ListLine("Other herbivores", herbivores);
            ListLine("Carnivores (predators option)", carnivores);
            dinoYawOffset = EditorGUILayout.FloatField(new GUIContent("Dino yaw offset", "Set 180 if the dinosaurs walk backwards."), dinoYawOffset);

            Header("Audio");
            soundtrack = Clip("Soundtrack (frame bed)", soundtrack);
            wind = Clip("Wind (3D)", wind);
            water = Clip("Water (3D)", water);
            jungle = Clip("Jungle ambience (3D)", jungle);
            footsteps = Clip("Herd footsteps", footsteps);
            rumble = Clip("Herd ground rumble (layer)", rumble);
            rustle = Clip("Rustling in the ferns", rustle);
            revealStinger = Clip("Reveal stinger", revealStinger);
            returnStinger = Clip("Return stinger", returnStinger);
            notification = Clip("Phone notification", notification);
            EditorGUILayout.LabelField("Creature calls", string.Join(", ", roars.Select(r => r ? r.name : "-")), EditorStyles.wordWrappedMiniLabel);
            if (skippedNC.Count > 0)
                EditorGUILayout.HelpBox("Skipped (NonCommercial licence): " + string.Join(", ", skippedNC), MessageType.Info);
            bool nc = EditorGUILayout.ToggleLeft("Use NonCommercial sounds (fine for class use; credit required)", allowNonCommercial);
            if (nc != allowNonCommercial) { allowNonCommercial = nc; Scan(); }

            Header("Build settings");
            hideBlockout = EditorGUILayout.Toggle("Hide blockout shapes", hideBlockout);
            seed = EditorGUILayout.IntField("Random seed", seed);
            treeCount = EditorGUILayout.IntSlider("Trees (in groves)", treeCount, 0, 2000);
            plantCount = EditorGUILayout.IntSlider("Ferns / plants", plantCount, 0, 3000);
            groundCount = EditorGUILayout.IntSlider("Grass tufts", groundCount, 0, 5000);
            rockCount = EditorGUILayout.IntSlider("Boulders", rockCount, 0, 400);
            dinoCount = EditorGUILayout.IntSlider("Ambient dinosaurs", dinoCount, 0, 100);
            includePredators = EditorGUILayout.Toggle("Predators (far from herds)", includePredators);

            EditorGUILayout.Space(8);
            if (GUILayout.Button("Build art and audio into the scene", GUILayout.Height(34))) Build();
            EditorGUILayout.EndScrollView();
        }

        static void Header(string t) { EditorGUILayout.Space(6); EditorGUILayout.LabelField(t, EditorStyles.boldLabel); }

        static void ListLine(string label, List<GameObject> list) =>
            EditorGUILayout.LabelField($"{label}: {list.Count}", list.Count == 0 ? "-" : string.Join(", ", list.Take(6).Select(g => g.name)) + (list.Count > 6 ? " ..." : ""),
                EditorStyles.wordWrappedMiniLabel);

        AudioClip Clip(string label, AudioClip c)
        {
            EditorGUILayout.BeginHorizontal();
            c = (AudioClip)EditorGUILayout.ObjectField(label, c, typeof(AudioClip), false);
            if (c && info.TryGetValue(c, out var s)) GUILayout.Label(s.license, GUILayout.Width(80));
            EditorGUILayout.EndHorizontal();
            return c;
        }

        // ───────────────────────────── scanning ─────────────────────────────

        static IEnumerable<string> FindPaths(string filter) =>
            AssetDatabase.FindAssets(filter, new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.StartsWith(Gen) && !p.Contains("/Samples/XR Interaction Toolkit"))
                .Distinct();

        static string FileKey(string path) => Path.GetFileNameWithoutExtension(path).ToLowerInvariant();

        // ── leaf colour check: green-ish foliage in, red / orange / purple / snowy foliage out (by default) ──
        static readonly Dictionary<Texture, Color> texColour = new Dictionary<Texture, Color>();
        static readonly string[] FoliageMatKeys = { "leaf", "leaves", "foliage", "needle", "snow", "green", "grass", "fern" };

        static bool IsFoliage(Material m) => m && (NeedsCutout(m) || HasAny(m.name.ToLowerInvariant(), FoliageMatKeys));

        static Color AverageColour(Material m)
        {
            Color tint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
            var tex = m.mainTexture;
            if (!tex) return tint;
            if (!texColour.TryGetValue(tex, out var c))
            {
                c = Color.gray;
                string path = AssetDatabase.GetAssetPath(tex);
                if (Regex.IsMatch(path ?? "", @"\.(png|jpe?g)$", RegexOptions.IgnoreCase) && File.Exists(path))
                {
                    var t = new Texture2D(2, 2);
                    if (t.LoadImage(File.ReadAllBytes(path)))
                    {
                        var px = t.GetPixels32();
                        int step = Mathf.Max(1, px.Length / 4096), n = 0;
                        float r = 0f, g = 0f, b = 0f;
                        for (int i = 0; i < px.Length; i += step)
                        {
                            if (px[i].a < 128) continue;          // ignore the transparent parts of leaf cards
                            r += px[i].r; g += px[i].g; b += px[i].b; n++;
                        }
                        if (n > 0) c = new Color(r / n / 255f, g / n / 255f, b / n / 255f);
                    }
                    Object.DestroyImmediate(t);
                }
                texColour[tex] = c;
            }
            return c * tint;
        }

        static bool GreenEnough(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            if (v > 0.85f && s < 0.18f) return false;   // snow-covered
            if (s < 0.15f) return true;                  // neutral or unknown: allow
            return h >= 0.12f && h <= 0.55f;             // yellow-green to teal
        }

        static bool LooksPrehistoric(GameObject go) =>
            go.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(IsFoliage).All(m => GreenEnough(AverageColour(m)));

        static bool UsesTexture(GameObject go, params string[] keys) =>
            go.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
              .Where(m => m && m.mainTexture)
              .Any(m => keys.Any(k => m.mainTexture.name.ToLowerInvariant().Contains(k)));
        static bool HasAny(string s, string[] keys) => keys.Any(s.Contains);

        void Scan()
        {
            // sky
            sky = FindPaths("t:Texture2D").Where(p => FileKey(p).Contains("puresky") || FileKey(p).Contains("quarry_04"))
                .Select(AssetDatabase.LoadAssetAtPath<Texture2D>).FirstOrDefault() ?? sky;

            // terrain textures
            var tex = FindPaths("t:Texture2D").ToList();
            var grassDiff = tex.FirstOrDefault(p => FileKey(p).Contains("grass") && Regex.IsMatch(FileKey(p), "diff|_col|albedo|basecolor"));
            if (grassDiff != null) layers[3].baseName = Regex.Replace(FileKey(grassDiff), @"_(diff|col|albedo|basecolor).*$", "");
            foreach (var l in layers)
            {
                if (string.IsNullOrEmpty(l.baseName)) continue;
                var mine = tex.Where(p => FileKey(p).Contains(l.baseName)).ToList();
                string d = mine.FirstOrDefault(p => Regex.IsMatch(FileKey(p), "diff|_col|albedo|basecolor"));
                string n = mine.FirstOrDefault(p => FileKey(p).Contains("nor_gl")) ??
                           mine.FirstOrDefault(p => Regex.IsMatch(FileKey(p), "nor_dx|normal|_nor"));
                if (d != null) l.diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(d);
                if (n != null) { l.normal = AssetDatabase.LoadAssetAtPath<Texture2D>(n); l.normalIsDX = FileKey(n).Contains("nor_dx"); }
            }

            // models (FBX/OBJ); one per name, FBX preferred
            trees.Clear(); plants.Clear(); rocks.Clear(); grass.Clear(); sauropods.Clear(); herbivores.Clear(); carnivores.Clear();
            var models = FindPaths("t:Model")
                .GroupBy(p => Path.ChangeExtension(p, null).ToLowerInvariant())
                .Select(g => g.OrderBy(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) ? 0 : 1).First());
            foreach (var p in models)
            {
                string k = FileKey(p), full = p.ToLowerInvariant();
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (!go) continue;
                if (HasAny(k, SauropodKeys)) sauropods.Add(go);
                else if (HasAny(k, HerbivoreKeys)) herbivores.Add(go);
                else if (HasAny(k, CarnivoreKeys)) carnivores.Add(go);
                else if (full.Contains("dino")) herbivores.Add(go);           // unknown species in a dino pack
                else if (HasAny(k, SkipKeys)) continue;
                else if (k.Contains("grass")) grass.Add(go);
                else if (UsesTexture(go, "flower", "mushroom", "petal")) continue;     // flowering plants: not prehistoric
                else if (HasAny(k, TreeKeys)) trees.Add(go);
                else if (HasAny(k, PlantKeys)) plants.Add(go);
                else if (HasAny(k, RockKeys))
                {
                    var sz = SizeOf(go);                                                 // flat stepping stones scale into giant slabs
                    if (sz.y >= 0.3f * Mathf.Max(sz.x, sz.z)) rocks.Add(go);
                }
            }
            excluded.Clear();
            foreach (var m in trees.Concat(plants).Concat(rocks).Concat(grass))
                if (HasAny(m.name.ToLowerInvariant(), DefaultOffKeys) || !LooksPrehistoric(m)) excluded.Add(m);
            // never leave a group empty because of the defaults
            if (trees.Count > 0 && trees.All(excluded.Contains)) trees.ForEach(t => excluded.Remove(t));
            if (plants.Count > 0 && plants.All(excluded.Contains)) plants.ForEach(t => excluded.Remove(t));

            // audio: match Freesound downloads by "<id>__user__name", else by keywords
            info.Clear(); skippedNC.Clear(); roars.Clear();
            var found = new Dictionary<Sound, AudioClip>();
            foreach (var p in FindPaths("t:AudioClip"))
            {
                string k = FileKey(p);
                var m = Regex.Match(Path.GetFileName(p), @"^(\d+)__");
                Sound s = m.Success ? Catalog.FirstOrDefault(c => c.id.ToString() == m.Groups[1].Value) : null;
                s ??= Catalog.FirstOrDefault(c => c.keys.Split('|').Any(t => k.Contains(t.ToLowerInvariant())));
                if (s == null || found.ContainsKey(s)) continue;
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
                if (!clip) continue;
                info[clip] = s;
                if (s.NonCommercial && !allowNonCommercial) { skippedNC.Add($"{s.title} ({s.author})"); continue; }
                found[s] = clip;
            }
            AudioClip Pick(Slot slot) => found.Where(kv => kv.Key.slot == slot).OrderBy(kv => kv.Key.pref).Select(kv => kv.Value).FirstOrDefault();
            soundtrack = Pick(Slot.Soundtrack); wind = Pick(Slot.Wind); water = Pick(Slot.Water); jungle = Pick(Slot.Jungle);
            footsteps = Pick(Slot.Footsteps); rumble = Pick(Slot.Rumble); rustle = Pick(Slot.Rustle);
            if (!footsteps) { footsteps = rumble; rumble = null; }   // fall back to the CC0 crowd run as the herd's steps
            revealStinger = Pick(Slot.RevealStinger); returnStinger = Pick(Slot.ReturnStinger);
            notification = Pick(Slot.Notification);
            roars.AddRange(found.Where(kv => kv.Key.slot == Slot.Roar).Select(kv => kv.Value));
            Repaint();
        }

        // ───────────────────────────── build ─────────────────────────────

        Random rng;
        Terrain terrain;
        readonly Dictionary<GameObject, Vector3> sizeCache = new Dictionary<GameObject, Vector3>();
        readonly List<string> log = new List<string>();

        void Build()
        {
            log.Clear();
            rng = new Random(seed);
            matCache.Clear();
            Folder(Gen); Folder(Gen + "/Anim");

            var old = GameObject.Find("BTF_Art");
            if (old) Undo.DestroyObjectImmediate(old);
            if (AssetDatabase.IsValidFolder(Gen + "/Materials")) AssetDatabase.DeleteAsset(Gen + "/Materials");   // old art is gone, so its materials can go
            var root = new GameObject("BTF_Art");
            Undo.RegisterCreatedObjectUndo(root, "Build Beyond the Frame art");

            try
            {
                Step("Sky", 0.05f); BuildSky();
                Step("Terrain", 0.15f); BuildTerrain(root.transform);
                Step("Blockout", 0.35f); var blockout = GameObject.Find("BTF_Valley_Blockout");
                if (!blockout) log.Add("No BTF_Valley_Blockout in the scene: herd, spire and framing rocks skipped.");
                Step("Rocks and spire", 0.4f); BuildRocks(root.transform, blockout);
                Step("Viewpoints", 0.5f); FixViewpoints();
                Step("Vegetation", 0.55f); BuildVegetation(root.transform);
                Step("Dinosaurs", 0.7f); BuildDinosaurs(root.transform, blockout);
                Step("Audio", 0.85f); BuildAudio(root.transform);
                Step("Film look", 0.92f); BuildPostProcessing(root.transform);
                if (blockout && hideBlockout) HideBlockout(blockout);
                Step("Credits", 0.97f); Folder("Assets/BeyondTheFrame"); WriteCredits();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                log.Add("Stopped with an error: " + e.Message);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            Debug.Log("[BeyondTheFrame] Art and audio built.\n- " + string.Join("\n- ", log));
        }

        static void Step(string what, float p) => EditorUtility.DisplayProgressBar("Beyond the Frame", what + "...", p);

        static void Folder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) Folder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static T Replace<T>(T obj, string path) where T : Object
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        // ── sky ──
        void BuildSky()
        {
            if (!sky) { log.Add("No sky HDRI: skybox unchanged."); return; }
            string p = AssetDatabase.GetAssetPath(sky);
            if (AssetImporter.GetAtPath(p) is TextureImporter ti)
            {
                ti.textureShape = TextureImporterShape.Texture2D;
                ti.mipmapEnabled = false;                    // avoids a seam where the panorama wraps
                ti.wrapModeU = TextureWrapMode.Repeat;
                ti.wrapModeV = TextureWrapMode.Clamp;
                ti.maxTextureSize = 8192;
                ti.SaveAndReimport();
            }
            var mat = new Material(Shader.Find("Skybox/Panoramic")) { name = "BTF_Sky" };
            mat.SetTexture("_MainTex", sky);
            mat.SetFloat("_Mapping", 1f);       // latitude-longitude
            mat.SetFloat("_ImageType", 0f);     // 360 degrees
            mat.SetFloat("_Exposure", 1f);
            Replace(mat, Gen + "/BTF_Sky.mat");
            RenderSettings.skybox = mat;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.72f, 0.80f, 0.86f);   // pale sky haze instead of flat grey
            RenderSettings.fogStartDistance = 180f;
            RenderSettings.fogEndDistance = 2600f;
            DynamicGI.UpdateEnvironment();
            log.Add($"Sky: {sky.name}. Tune exposure/rotation on Generated/BTF_Sky.mat; match the sun light to the sky's sun.");
        }

        // ── terrain ──
        static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        static float Fbm(float x, float z, int octaves, float freq)
        {
            float amp = 0.5f, sum = 0f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Mathf.PerlinNoise(x * freq + 31.7f * i + 100f, z * freq + 17.3f * i + 100f);
                norm += amp; amp *= 0.5f; freq *= 2f;
            }
            return sum / norm;
        }

        static float LakeE(float x, float z)
        {
            float ex = (x - LakeCentre.x) / LakeRadii.x, ez = (z - LakeCentre.y) / LakeRadii.y;
            return ex * ex + ez * ez;
        }

        static float Corridor(float x, float z) => Smooth(60f, 25f, Mathf.Abs(z - 340f)) * Smooth(230f, 175f, Mathf.Abs(x - 10f));
        // The overlook's edge is ~5 m ahead, so the valley shows from ~120 m out (an edge further away hid the near valley).
        static float PlateauMask(float x, float z) => Smooth(9f, 4.5f, z + 2.5f * Mathf.Sin(x * 0.045f)) * Smooth(250f, 180f, Mathf.Abs(x));

        // mesas: x, z, radius, height above the valley floor (none in the centre of the shot)
        static readonly Vector4[] Mesas =
        {
            new Vector4(-330f, 520f, 70f, 55f), new Vector4(345f, 245f, 58f, 38f), new Vector4(-440f, 190f, 55f, 32f),
            new Vector4(265f, 690f, 85f, 62f), new Vector4(-130f, 770f, 52f, 44f),
        };

        /// <summary>Ridged noise (0..1): sharp crests instead of round bumps.</summary>
        static float Ridged(float x, float z, int octaves, float freq)
        {
            float amp = 0.5f, sum = 0f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                float n = Mathf.PerlinNoise(x * freq + 57.1f * i + 300f, z * freq + 23.9f * i + 300f);
                n = 1f - Mathf.Abs(2f * n - 1f);
                sum += amp * n * n; norm += amp; amp *= 0.5f; freq *= 2f;
            }
            return sum / norm;
        }

        /// <summary>1 where hills may rise; 0 at the lake, herd path, spire, VP1 and right under the overlook.</summary>
        static float FormationMask(float x, float z)
        {
            float m = Smooth(1.8f, 3.2f, LakeE(x, z));
            m *= 1f - Corridor(x, z);
            m *= Smooth(80f, 130f, Vector2.Distance(new Vector2(x, z), SpireXZ));
            m *= Smooth(40f, 70f, Vector2.Distance(new Vector2(x, z), new Vector2(-150f, 285f)));
            m *= Smooth(110f, 190f, Mathf.Sqrt(x * x + z * z));
            return m;
        }

        /// <summary>World height (m) of the sculpted valley. The viewer's overlook is at y = 0.</summary>
        public static float Height(float x, float z)
        {
            float corridor = Corridor(x, z);
            float valley = Floor + 3f * Fbm(x, z, 3, 0.006f) * (1f - corridor);   // flat where the herd walks
            valley -= 6f * Smooth(1.05f, 0.55f, LakeE(x, z));                     // lake bowl

            // rolling hills, with sharper ridgelines in some areas
            float fm = FormationMask(x, z);
            float ridgeZones = Smooth(0.45f, 0.7f, Mathf.PerlinNoise(x * 0.0021f + 7f, z * 0.0021f + 3f));
            valley += fm * (16f * Fbm(x, z, 4, 0.0032f) + 22f * Ridged(x, z, 3, 0.005f) * ridgeZones);

            // mesas: flat tops, steep sides
            foreach (var m in Mesas)
            {
                float d = Vector2.Distance(new Vector2(x, z), new Vector2(m.x, m.y));
                if (d > m.z + 25f) continue;
                float wob = 1f + 0.15f * (Mathf.PerlinNoise(x * 0.03f + m.x * 0.01f, z * 0.03f + m.y * 0.01f) - 0.5f);
                float k = Smooth(m.z * wob + 10f, m.z * wob - 3f, d);
                float top = Floor + m.w + 2.5f * Fbm(x, z, 2, 0.02f);
                valley = Mathf.Max(valley, Mathf.Lerp(valley, top, k));
            }

            // mountains: a ring whose inner edge and height wander, with sharp ridges
            float r = Vector2.Distance(new Vector2(x, z), ValleyCentre);
            float ang = Mathf.Atan2(z - ValleyCentre.y, x - ValleyCentre.x);
            float inner = 470f + 160f * Mathf.PerlinNoise(Mathf.Cos(ang) * 1.6f + 11f, Mathf.Sin(ang) * 1.6f + 11f);
            float ridge = 0.5f + 0.5f * Mathf.PerlinNoise(Mathf.Cos(ang) * 2.2f + 5f, Mathf.Sin(ang) * 2.2f + 5f);
            float mountains = Smooth(inner, inner + 340f, r) * 250f * ridge * (0.55f + 0.65f * Ridged(x, z, 4, 0.0032f));
            float h = valley + mountains;

            float plateau = PlateauMask(x, z);
            float dv = Mathf.Sqrt(x * x + z * z);
            float top2 = Smooth(10f, 40f, dv) * 2.5f * Fbm(x, z, 3, 0.03f) + Mathf.Max(0f, -z - 20f) * 0.12f;
            return Mathf.Lerp(h, Mathf.Max(top2, h), plateau);
        }

        void BuildTerrain(Transform root)
        {
            const int res = 1025;
            var td = new TerrainData { heightmapResolution = res, alphamapResolution = 512 };
            td.size = TerrainSize;

            var heights = new float[res, res];
            for (int zi = 0; zi < res; zi++)
            {
                float z = TerrainOrigin.z + zi / (float)(res - 1) * TerrainSize.z;
                for (int xi = 0; xi < res; xi++)
                {
                    float x = TerrainOrigin.x + xi / (float)(res - 1) * TerrainSize.x;
                    heights[zi, xi] = Mathf.Clamp01((Height(x, z) - TerrainOrigin.y) / TerrainSize.y);
                }
            }
            td.SetHeights(0, 0, heights);

            // layers
            var tl = new List<TerrainLayer>();
            var roleOf = new List<int>();
            for (int li = 0; li < layers.Length; li++)
            {
                var l = layers[li];
                if (!l.diffuse) { if (!string.IsNullOrEmpty(l.baseName)) log.Add($"Terrain layer {l.baseName}: no diffuse texture found, skipped."); continue; }
                if (l.normal && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(l.normal)) is TextureImporter ni &&
                    (ni.textureType != TextureImporterType.NormalMap || ni.flipGreenChannel != l.normalIsDX))
                {
                    ni.textureType = TextureImporterType.NormalMap;
                    ni.flipGreenChannel = l.normalIsDX;   // Poly Haven "nor_dx" maps need their green flipped for Unity
                    ni.SaveAndReimport();
                }
                var layer = new TerrainLayer { diffuseTexture = l.diffuse, normalMapTexture = l.normal, tileSize = new Vector2(l.tile, l.tile) };
                tl.Add(Replace(layer, $"{Gen}/{l.baseName}.terrainlayer"));
                roleOf.Add(li);
            }
            td.terrainLayers = tl.ToArray();
            Replace(td, Gen + "/BTF_TerrainData.asset");

            // paint: ground, rock on steep/high ground, mud on the lake shore and the herd's trail
            if (tl.Count > 0)
            {
                int ar = td.alphamapResolution, n = tl.Count;
                var maps = new float[ar, ar, n];
                for (int zi = 0; zi < ar; zi++)
                {
                    float nz = zi / (float)(ar - 1), z = TerrainOrigin.z + nz * TerrainSize.z;
                    for (int xi = 0; xi < ar; xi++)
                    {
                        float nx = xi / (float)(ar - 1), x = TerrainOrigin.x + nx * TerrainSize.x;
                        float h = Height(x, z), steep = td.GetSteepness(nx, nz);
                        float rock = Mathf.Max(Smooth(26f, 40f, steep), Smooth(110f, 190f, h));
                        float mud = Mathf.Max(Smooth(1.9f, 1.1f, LakeE(x, z)), 0.7f * Corridor(x, z) * Smooth(0.55f, 0.7f, Mathf.PerlinNoise(x * 0.02f, z * 0.02f)));
                        mud *= Smooth(-20f, -32f, h);
                        // grass on gentle valley ground, in patches (only if a grass texture was found)
                        float grassW = Smooth(20f, 8f, steep) * Smooth(140f, 40f, h) * Smooth(0.35f, 0.6f, Mathf.PerlinNoise(x * 0.008f + 40f, z * 0.008f + 40f));
                        float rest = (1f - rock) * (1f - mud);
                        float[] w = { rest * (1f - grassW), rock, mud * (1f - rock), rest * grassW };
                        // put each role's weight on its layer; a missing role's weight goes to the first layer
                        for (int k = 0; k < n; k++) maps[zi, xi, k] = 0f;
                        for (int role = 0; role < 4; role++)
                        {
                            int li = roleOf.IndexOf(role);
                            maps[zi, xi, li >= 0 ? li : 0] += w[role];
                        }
                    }
                }
                td.SetAlphamaps(0, 0, maps);
            }

            var go = Terrain.CreateTerrainGameObject(td);
            go.name = "BTF_Terrain";
            go.transform.SetParent(root, false);
            go.transform.position = TerrainOrigin;
            terrain = go.GetComponent<Terrain>();
            var tshader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
            if (tshader) terrain.materialTemplate = Replace(new Material(tshader) { name = "BTF_TerrainMat" }, Gen + "/BTF_TerrainMat.mat");
            terrain.heightmapPixelError = 4f;
            terrain.basemapDistance = 600f;
            terrain.drawInstanced = true;
            log.Add($"Terrain: 2.4 km, {tl.Count} painted layers.");
        }

        float Ground(float x, float z) => terrain
            ? terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y
            : Height(x, z);

        float Steepness(float x, float z) => terrain
            ? terrain.terrainData.GetSteepness((x - TerrainOrigin.x) / TerrainSize.x, (z - TerrainOrigin.z) / TerrainSize.z)
            : 0f;

        // ── model placement helpers ──
        static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        Vector3 SizeOf(GameObject prefab)
        {
            if (sizeCache.TryGetValue(prefab, out var s)) return s;
            var tmp = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            tmp.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            tmp.transform.localScale = Vector3.one;
            s = WorldBounds(tmp).size;
            Object.DestroyImmediate(tmp);
            return sizeCache[prefab] = s;
        }

        /// <summary>Place a model so its base sits at pos. width &gt; 0 stretches it to that footprint.</summary>
        GameObject Place(GameObject prefab, Transform parent, Vector3 pos, float height, float yaw, float width = 0f, bool isStatic = true)
        {
            var size = SizeOf(prefab);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            float sy = size.y > 1e-3f ? height / size.y : 1f;
            float sxz = width > 0f ? width / Mathf.Max(1e-3f, Mathf.Max(size.x, size.z)) : sy;
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = new Vector3(sxz, sy, sxz);
            var b = WorldBounds(go);
            go.transform.position += Vector3.up * (pos.y - b.min.y);
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            FixFoliage(go);
            return go;
        }

        // ── materials: leaves alpha-clipped + double-sided, and anything not URP converted to URP Lit ──
        // Keyed by name + texture so models that share a material name share ONE fixed copy
        // (saving copies by name alone made later models delete earlier ones' materials -> magenta).
        readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();

        static bool NeedsCutout(Material m)
        {
            if (!m) return false;
            var tex = m.mainTexture;
            if (!tex) return false;
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter ti && ti.DoesSourceTextureHaveAlpha()) return true;
            return HasAny(tex.name.ToLowerInvariant(), FoliageTexKeys);
        }

        static bool IsUrp(Material m) => m && m.shader && m.shader.isSupported && m.shader.name.StartsWith("Universal Render Pipeline");

        Material FixMaterial(Material src)
        {
            if (!src) return src;
            bool cut = NeedsCutout(src), urp = IsUrp(src);
            if (!cut && urp) return src;
            string key = $"{src.name}|{(src.mainTexture ? src.mainTexture.name : "none")}|{(cut ? "cut" : "opaque")}";
            if (matCache.TryGetValue(key, out var m)) return m;

            if (urp) m = new Material(src);
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                if (src.mainTexture) m.SetTexture("_BaseMap", src.mainTexture);
                if (src.HasProperty("_Color")) m.SetColor("_BaseColor", src.GetColor("_Color"));
                if (src.HasProperty("_BumpMap") && src.GetTexture("_BumpMap"))
                {
                    m.SetTexture("_BumpMap", src.GetTexture("_BumpMap"));
                    m.EnableKeyword("_NORMALMAP");
                }
                m.SetFloat("_Smoothness", 0.1f);
            }
            if (cut)
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.45f);
                m.SetFloat("_Cull", 0f);                         // leaves visible from both sides
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = (int)RenderQueue.AlphaTest;
            }
            m.name = Regex.Replace(key, @"[^A-Za-z0-9_\-]", "_");
            Folder(Gen + "/Materials");
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{Gen}/Materials/{m.name}.mat"));
            return matCache[key] = m;
        }

        void FixFoliage(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var f = FixMaterial(mats[i]);
                    if (f != mats[i]) { mats[i] = f; changed = true; }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        T Any<T>(List<T> list) => list[rng.Next(list.Count)];
        float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        // ── where things may go ──
        static readonly Vector2 VP1XZ = new Vector2(-150f, 285f);   // valley-floor viewpoint, on the lake shore

        /// <summary>Angle (deg) of a point from the Director's line of sight (straight down +Z from the overlook).</summary>
        static float ViewAngle(float x, float z) => Mathf.Abs(Mathf.Atan2(x, Mathf.Max(0.01f, z)) * Mathf.Rad2Deg);

        bool OpenGround(float x, float z, float clearSpire = 60f)
        {
            if (LakeE(x, z) < 1.35f || Corridor(x, z) > 0.35f) return false;                       // water and the herd's path
            if (Vector2.Distance(new Vector2(x, z), SpireXZ) < clearSpire) return false;            // the landmark stands alone
            if (Vector2.Distance(new Vector2(x, z), VP1XZ) < 25f) return false;                     // room to stand at VP1
            if (Steepness(x, z) > 26f) return false;
            return true;
        }

        /// <summary>Points inside a disc, kept at least minGap apart (cheap dart throwing).</summary>
        List<Vector2> Scatter(Vector2 centre, float radius, int count, float minGap)
        {
            var pts = new List<Vector2>();
            for (int i = 0; i < count * 12 && pts.Count < count; i++)
            {
                float a = Range(0f, Mathf.PI * 2f), r = radius * Mathf.Sqrt((float)rng.NextDouble());
                var p = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                if (pts.All(q => (q - p).sqrMagnitude >= minGap * minGap)) pts.Add(p);
            }
            return pts;
        }

        List<GameObject> Use(List<GameObject> list) => list.Where(m => !excluded.Contains(m)).ToList();

        // ── rocks, spire, foreground framing ──
        float spireTop = float.NaN;

        void BuildRocks(Transform root, GameObject blockout)
        {
            var useRocks = Use(rocks);
            if (useRocks.Count == 0) { log.Add("No rock models selected: spire and boulders skipped."); return; }
            var parent = new GameObject("Rocks").transform; parent.SetParent(root, false);
            var bySize = useRocks.OrderByDescending(r => { var s = SizeOf(r); return s.x * s.y * s.z; }).ToList();

            // the spire: a tall core rock with buttresses around its base and a flatter cap you can stand on (VP2)
            var spire = new GameObject("Spire").transform; spire.SetParent(root, false);
            float g = Ground(SpireXZ.x, SpireXZ.y) - 3f;
            var core = Place(bySize[0], spire, new Vector3(SpireXZ.x, g, SpireXZ.y), 118f, 15f, 30f);
            for (int i = 0; i < 4; i++)
            {
                float a = i * 90f + Range(-20f, 20f);
                var off = Quaternion.Euler(0f, a, 0f) * Vector3.forward * Range(14f, 18f);
                Place(Any(bySize), spire, new Vector3(SpireXZ.x + off.x, g, SpireXZ.y + off.z), Range(20f, 34f), Range(0, 360));
            }
            var coreTop = WorldBounds(core).max.y;
            var cap = Place(bySize[bySize.Count > 1 ? 1 : 0], spire, new Vector3(SpireXZ.x, coreTop - 4f, SpireXZ.y), 7f, 40f, 22f);
            spireTop = WorldBounds(cap).max.y;

            // framing rocks: just outside the 2.39 frame's left and right edges, at the cliff top
            foreach (float side in new[] { -1f, 1f })
            {
                float ang = 36f * Mathf.Deg2Rad, dist = 5.2f;
                float x = side * Mathf.Sin(ang) * dist, z = Mathf.Cos(ang) * dist;
                Place(Any(bySize.Take(Mathf.Max(1, bySize.Count / 2)).ToList()), parent,
                      new Vector3(x, Ground(x, z) - 0.4f, z), Range(1.5f, 1.9f), Range(0, 360));
                // a smaller companion stone, nearer, so the side reads as a group
                float x2 = side * Mathf.Sin(47f * Mathf.Deg2Rad) * 3.6f, z2 = Mathf.Cos(47f * Mathf.Deg2Rad) * 3.6f;
                Place(Any(bySize), parent, new Vector3(x2, Ground(x2, z2) - 0.2f, z2), Range(0.6f, 0.8f), Range(0, 360));
            }
            if (blockout)
                foreach (var n in new[] { "Foreground_Rock_L", "Foreground_Rock_R" })
                {
                    var t = blockout.transform.Find(n);
                    if (t) { Undo.RecordObject(t.gameObject, "Hide blockout"); t.gameObject.SetActive(false); }
                }

            // boulders come in clusters: along the cliff edge (sides only) and around the valley
            int clusters = Mathf.Max(1, rockCount / 4), placed = 0;
            for (int c = 0; c < clusters * 10 && placed < rockCount; c++)
            {
                bool edge = c % 3 == 0;
                Vector2 ctr;
                if (edge)
                {
                    float x = Range(25f, 170f) * (rng.Next(2) == 0 ? -1 : 1);
                    ctr = new Vector2(x, 5.2f - 2.5f * Mathf.Sin(x * 0.045f));
                }
                else
                {
                    ctr = new Vector2(Range(-650f, 650f), Range(80f, 850f));
                    if (!OpenGround(ctr.x, ctr.y) || Ground(ctr.x, ctr.y) > 100f) continue;
                    if (ViewAngle(ctr.x, ctr.y) < 6f) continue;                      // nothing big right in the middle of the shot
                }
                foreach (var p in Scatter(ctr, edge ? 6f : 14f, rng.Next(2, 5), 3f))
                {
                    float h = edge ? Range(1.2f, 3.5f) : Range(1.5f, 5f);
                    Place(Any(useRocks), parent, new Vector3(p.x, Ground(p.x, p.y) - h * 0.2f, p.y), h, Range(0, 360));
                    placed++;
                }
            }
            var forms = new GameObject("Formations").transform; forms.SetParent(root, false);
            int pillars = 0;
            for (int i = 0; i < 120 && pillars < 24; i++)
            {
                Vector2 c;
                float a = Range(0f, Mathf.PI * 2f);
                if (i % 2 == 0)
                {
                    var ms = Mesas[rng.Next(Mesas.Length)];
                    c = new Vector2(ms.x, ms.y) + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ms.z + Range(15f, 45f));
                }
                else c = ValleyCentre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(420f, 560f);
                if (LakeE(c.x, c.y) < 2f || Corridor(c.x, c.y) > 0.3f || Vector2.Distance(c, SpireXZ) < 120f) continue;
                if (Ground(c.x, c.y) > 120f || (ViewAngle(c.x, c.y) < 5f && c.y < 500f)) continue;
                foreach (var p in Scatter(c, 12f, rng.Next(1, 4), 7f))
                {
                    float h = Range(16f, 42f);
                    Place(Any(useRocks), forms, new Vector3(p.x, Ground(p.x, p.y) - 2f, p.y), h, Range(0, 360), h * Range(0.3f, 0.45f));
                    pillars++;
                }
            }
            log.Add($"Rocks: spire (summit at {spireTop:0.0} m), framing rocks at the frame edges, {placed} boulders in clusters, {pillars} rock pillars.");
        }

        // ── viewpoints that sit on the new ground ──
        void FixViewpoints()
        {
            foreach (var vp in Object.FindObjectsByType<Viewpoint>(FindObjectsSortMode.None))
            {
                Vector3 pos;
                if (vp.name.Contains("VP1"))
                    pos = new Vector3(VP1XZ.x, Ground(VP1XZ.x, VP1XZ.y) + 1.6f, VP1XZ.y);          // lake shore, not in the water
                else if (vp.name.Contains("VP2") && !float.IsNaN(spireTop))
                    pos = new Vector3(SpireXZ.x, spireTop + 1.6f, SpireXZ.y - 3f);                // standing on the spire's cap
                else continue;
                Undo.RecordObject(vp.transform, "Viewpoint");
                Vector3 look = vp.name.Contains("VP1") ? new Vector3(SpireXZ.x, 10f, SpireXZ.y) : new Vector3(0f, -25f, 0f);
                vp.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
            }
            log.Add("Viewpoints: VP1 moved to the lake shore, VP2 placed on the spire's summit.");
        }

        // ── vegetation: groves of one kind, fern undergrowth, clear sightlines ──
        void BuildVegetation(Transform root)
        {
            var parent = new GameObject("Vegetation").transform; parent.SetParent(root, false);
            var useTrees = Use(trees);
            var usePlants = Use(plants);
            int nt = 0, np = 0;

            // group tree models into families (Pine_1..5 -> "pine") so each grove is one kind
            var families = useTrees.GroupBy(t => Regex.Replace(t.name.ToLowerInvariant(), @"[_\s]*\d+$", "")).Select(f => f.ToList()).ToList();

            var groves = new List<(Vector2 c, float r)>();
            if (families.Count > 0)
            {
                int target = Mathf.Max(1, treeCount / 14);
                for (int i = 0; i < target * 40 && groves.Count < target; i++)
                {
                    // most groves on the valley floor, some on the lower slopes, a few behind the overlook
                    Vector2 c;
                    int zone = groves.Count % 5;
                    if (zone == 4) c = new Vector2(Range(-220f, 220f), Range(-260f, -60f));
                    else if (zone == 3) { float a = Range(0f, Mathf.PI * 2f); c = ValleyCentre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(480f, 640f); }
                    else c = new Vector2(Range(-480f, 480f), Range(90f, 740f));
                    float r = Range(32f, 85f);
                    if (!OpenGround(c.x, c.y, 80f) || Ground(c.x, c.y) > 140f) continue;
                    if (c.y > 0f && ViewAngle(c.x, c.y) < 8f && c.y < 480f) continue;   // keep the centre of the shot (lake, spire) open
                    if (groves.Any(o => Vector2.Distance(o.c, c) < o.r + r + 25f)) continue;  // clearings between groves
                    groves.Add((c, r));
                }

                foreach (var (c, r) in groves)
                {
                    var fam = Any(families);
                    var pts = Scatter(c, r, Mathf.Max(6, (int)(treeCount / (float)groves.Count * Range(0.7f, 1.3f))), 6f);
                    foreach (var p in pts)
                    {
                        if (!OpenGround(p.x, p.y, 70f)) continue;
                        float centreness = 1f - Vector2.Distance(p, c) / r;            // taller in the middle of a grove
                        float h = Mathf.Lerp(13f, 26f, centreness) * Range(0.85f, 1.15f);
                        Place(Any(fam), parent, new Vector3(p.x, Ground(p.x, p.y) - 0.3f, p.y), h, Range(0, 360));
                        nt++;
                    }
                }
                // a few lone trees in the meadows
                for (int i = 0; i < treeCount / 10 * 20 && nt < treeCount; i++)
                {
                    float x = Range(-500f, 500f), z = Range(120f, 800f);
                    if (!OpenGround(x, z, 80f) || ViewAngle(x, z) < 8f || groves.Any(o => Vector2.Distance(o.c, new Vector2(x, z)) < o.r + 30f)) continue;
                    Place(Any(useTrees), parent, new Vector3(x, Ground(x, z) - 0.3f, z), Range(11f, 17f), Range(0, 360));
                    nt++;
                }
            }

            if (usePlants.Count > 0)
            {
                // the frame's bottom corners: ferns just inside them, plus a few beside the viewer
                foreach (var p in new[] { new Vector2(-1.9f, 3.3f), new Vector2(2.0f, 3.4f), new Vector2(-2.9f, 3.9f), new Vector2(3.0f, 3.8f),
                                          new Vector2(-3.4f, -1.5f), new Vector2(3.6f, -2.0f), new Vector2(-6f, 1.5f), new Vector2(6.5f, 1.0f) })
                {
                    Place(Any(usePlants), parent, new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), p.y > 3f ? Range(0.9f, 1.2f) : Range(1.2f, 1.7f), Range(0, 360));
                    np++;
                }
                int budget = plantCount;
                // undergrowth ringing each grove
                foreach (var (c, r) in groves)
                {
                    if (np >= budget) break;
                    for (int i = 0; i < 34 && np < budget; i++)
                    {
                        float a = Range(0f, Mathf.PI * 2f), d = r * Range(0.7f, 1.35f);
                        var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
                        if (!OpenGround(p.x, p.y, 70f)) continue;
                        Place(Any(usePlants), parent, new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), Range(2.0f, 4.5f), Range(0, 360));
                        np++;
                    }
                }
                // clumps along the lake shore and on the overlook (sides and behind, not in the shot)
                for (int k = 0; k < 220 && np < budget; k++)
                {
                    Vector2 ctr;
                    if (k % 2 == 0)
                    {
                        float a = Range(0f, Mathf.PI * 2f), e = Range(1.45f, 1.9f);
                        ctr = LakeCentre + new Vector2(Mathf.Cos(a) * LakeRadii.x, Mathf.Sin(a) * LakeRadii.y) * Mathf.Sqrt(e);
                    }
                    else
                    {
                        ctr = new Vector2(Range(-140f, 140f), Range(-120f, 3f));
                        if (ctr.y > -4f && ViewAngle(ctr.x, ctr.y) < 45f) continue;     // nothing in front of the viewer except the corner ferns
                    }
                    foreach (var p in Scatter(ctr, 7f, rng.Next(4, 9), 1.6f))
                    {
                        if (np >= budget) break;
                        if (LakeE(p.x, p.y) < 1.3f || Steepness(p.x, p.y) > 30f || p.sqrMagnitude < 9f) continue;
                        Place(Any(usePlants), parent, new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), Range(1.0f, 2.4f), Range(0, 360));
                        np++;
                    }
                }
            }
            // grass tufts: patches on the overlook (beside/behind you), along grove edges, the lake shore and the meadows
            var useGrass = Use(grass);
            int ng = 0;
            if (useGrass.Count > 0)
                for (int k = 0; k < groundCount && ng < groundCount; k++)
                {
                    Vector2 ctr;
                    int zone = k % 4;
                    if (zone == 0)
                    {
                        ctr = new Vector2(Range(-120f, 120f), Range(-120f, 3f));
                        if (ctr.y > -3f && ViewAngle(ctr.x, ctr.y) < 35f) continue;   // the floor of the shot stays clean
                    }
                    else if (zone == 1 && groves.Count > 0)
                    {
                        var (gc, gr) = Any(groves);
                        float a = Range(0f, Mathf.PI * 2f);
                        ctr = gc + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * gr * Range(0.8f, 1.6f);
                    }
                    else if (zone == 2)
                    {
                        float a = Range(0f, Mathf.PI * 2f);
                        ctr = LakeCentre + new Vector2(Mathf.Cos(a) * LakeRadii.x, Mathf.Sin(a) * LakeRadii.y) * Mathf.Sqrt(Range(1.4f, 2.2f));
                    }
                    else ctr = new Vector2(Range(-460f, 460f), Range(90f, 720f));
                    foreach (var p in Scatter(ctr, Range(4f, 10f), rng.Next(6, 14), 1.1f))
                    {
                        if (ng >= groundCount) break;
                        if (LakeE(p.x, p.y) < 1.3f || Steepness(p.x, p.y) > 30f || p.sqrMagnitude < 4f) continue;
                        Place(Any(useGrass), parent, new Vector3(p.x, Ground(p.x, p.y) - 0.03f, p.y), Range(0.5f, 1.1f), Range(0, 360));
                        ng++;
                    }
                }

            if (useTrees.Count == 0) log.Add("No tree models selected (looked for: " + string.Join(", ", TreeKeys) + ").");
            log.Add($"Vegetation: {nt} trees in {groves.Count} groves, {np} ferns/plants, {ng} grass tufts.");
        }

        // ── dinosaurs ──
        RuntimeAnimatorController ControllerFor(GameObject model)
        {
            string path = AssetDatabase.GetAssetPath(model);
            if (AssetImporter.GetAtPath(path) is ModelImporter mi)
            {
                bool dirty = false;
                if (mi.animationType != ModelImporterAnimationType.Generic) { mi.animationType = ModelImporterAnimationType.Generic; dirty = true; }
                var clips = mi.clipAnimations;
                if (clips == null || clips.Length == 0) clips = mi.defaultClipAnimations;
                foreach (var c in clips)
                {
                    string n = c.name.ToLowerInvariant();
                    bool loop = n.Contains("walk") || n.Contains("idle") || n.Contains("run");
                    if (c.loopTime != loop) { c.loopTime = loop; dirty = true; }
                }
                if (dirty) { mi.clipAnimations = clips; mi.SaveAndReimport(); }
            }

            var all = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();
            if (all.Count == 0) { log.Add($"{model.name}: no animation clips."); return null; }
            var walk = all.FirstOrDefault(c => c.name.ToLowerInvariant().Contains("walk")) ?? all[0];
            var idle = all.FirstOrDefault(c => c.name.ToLowerInvariant().Contains("idle")) ?? walk;

            string cp = $"{Gen}/Anim/{model.name}.controller";
            if (AssetDatabase.LoadAssetAtPath<Object>(cp)) AssetDatabase.DeleteAsset(cp);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(cp);
            ctrl.AddParameter("Moving", AnimatorControllerParameterType.Bool);
            var sm = ctrl.layers[0].stateMachine;
            var sIdle = sm.AddState("Idle"); sIdle.motion = idle;
            var sWalk = sm.AddState("Walk"); sWalk.motion = walk;
            sm.defaultState = sIdle;
            var toWalk = sIdle.AddTransition(sWalk); toWalk.hasExitTime = false; toWalk.duration = 0.3f;
            toWalk.AddCondition(AnimatorConditionMode.If, 0f, "Moving");
            var toIdle = sWalk.AddTransition(sIdle); toIdle.hasExitTime = false; toIdle.duration = 0.4f;
            toIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "Moving");
            return ctrl;
        }

        GameObject Dino(GameObject model, Transform parent, float height, Dictionary<GameObject, RuntimeAnimatorController> ctrls)
        {
            if (!ctrls.ContainsKey(model)) ctrls[model] = ControllerFor(model);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            go.name = "BTF_Dino_" + model.name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.Euler(0f, dinoYawOffset, 0f);
            var b = WorldBounds(go);
            if (b.size.y > 1e-3f) go.transform.localScale *= height / b.size.y;
            b = WorldBounds(go);
            go.transform.position += Vector3.up * (parent.position.y - b.min.y);
            FixFoliage(go);   // converts non-URP materials (avoids magenta dinosaurs)
            var anim = go.GetComponentInChildren<Animator>();
            if (!anim) anim = go.AddComponent<Animator>();   // explicit check: Unity's fake-null breaks ??
            anim.runtimeAnimatorController = ctrls[model];
            anim.applyRootMotion = false;
            return go;
        }

        static readonly ExperienceState[] WorldOpen =
            { ExperienceState.Reveal, ExperienceState.Explore, ExperienceState.NewPerspective };

        static AudioSource Source3D(GameObject go, AudioClip clip, float minD, float maxD, float vol, bool loop)
        {
            var s = go.GetComponent<AudioSource>();
            if (!s) s = go.AddComponent<AudioSource>();
            s.clip = clip; s.loop = loop; s.playOnAwake = loop; s.volume = vol;
            s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Logarithmic; s.minDistance = minD; s.maxDistance = maxD;
            s.dopplerLevel = 0f;
            return s;
        }

        void BuildDinosaurs(Transform root, GameObject blockout)
        {
            var herdPool = sauropods.Count > 0 ? sauropods : herbivores;
            if (herdPool.Count == 0) { log.Add("No dinosaur models found: herd unchanged."); return; }
            var ctrls = new Dictionary<GameObject, RuntimeAnimatorController>();
            var others = herbivores.Count > 0 ? herbivores : herdPool;

            // the herd (revealed by looking at the spire)
            var herd = blockout ? blockout.transform.Find("Herd") : null;
            if (herd)
            {
                for (int i = 0; i < herd.childCount; i++)
                {
                    var c = herd.GetChild(i);
                    if (!c.name.StartsWith("Creature_")) continue;
                    int idx = int.TryParse(c.name.Substring(9), out var k) ? k : i;
                    foreach (Transform part in c) if (!part.name.StartsWith("BTF_Dino")) part.gameObject.SetActive(false);
                    for (int j = c.childCount - 1; j >= 0; j--) if (c.GetChild(j).name.StartsWith("BTF_Dino")) Object.DestroyImmediate(c.GetChild(j).gameObject);
                    c.localScale = Vector3.one;
                    c.localPosition = new Vector3((idx % 2 == 0 ? -1 : 1) * (6f + idx * 4f), 0f, -idx * 24f);
                    bool big = idx < 3 && sauropods.Count > 0;
                    Dino(big ? Any(sauropods) : Any(others), c, big ? Range(10f, 12.5f) : Range(4f, 5f), ctrls);
                }
                var mover = herd.GetComponent<SimplePathMover>();
                if (mover) { Undo.RecordObject(mover, "Herd"); mover.speed = 5f; mover.movingParameter = "Moving"; }

                if (footsteps) Source3D(herd.gameObject, footsteps, 60f, 900f, 0.8f, true).pitch = 0.8f;
                foreach (var n in new[] { "BTF_HerdCalls", "BTF_HerdRumble" })
                {
                    var o = herd.Find(n);
                    if (o) Object.DestroyImmediate(o.gameObject);
                }
                if (rumble)
                {
                    // a crowd running, pitched way down: the ground rumbling under the herd
                    var rgo = new GameObject("BTF_HerdRumble");
                    rgo.transform.SetParent(herd, false);
                    var rs = Source3D(rgo, rumble, 90f, 1100f, 0.5f, true);
                    rs.pitch = 0.5f;
                }
                if (roars.Count > 0)
                {
                    var calls = new GameObject("BTF_HerdCalls");
                    calls.transform.SetParent(herd, false);
                    Source3D(calls, null, 80f, 1200f, 1f, false);
                    var e = calls.AddComponent<CreatureCallEmitter>();
                    e.calls = roars.ToArray(); e.interval = new Vector2(8f, 16f); e.volume = 1f;
                }
                log.Add("Herd: dinosaurs placed (walk while moving, idle when stopped).");
            }

            // a few grazers by the lake, visible from the start
            var grazers = new GameObject("Grazing_Dinos").transform; grazers.SetParent(root, false);
            var spots = new[] { new Vector2(-118f, 214f), new Vector2(-70f, 318f), new Vector2(42f, 198f) };
            for (int i = 0; i < spots.Length; i++)
            {
                var spot = new GameObject("Grazer_" + i).transform;
                spot.SetParent(grazers, false);
                spot.position = new Vector3(spots[i].x, Ground(spots[i].x, spots[i].y), spots[i].y);
                spot.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
                Dino(Any(others), spot, Range(4f, 5.5f), ctrls);
                if (i == 1 && roars.Count > 0)
                {
                    Source3D(spot.gameObject, null, 60f, 1000f, 0.7f, false);
                    var e = spot.gameObject.AddComponent<CreatureCallEmitter>();
                    e.calls = roars.ToArray(); e.interval = new Vector2(18f, 40f); e.volume = 0.7f;
                    e.activeStates = WorldOpen;
                }
            }
            log.Add($"Grazers: {spots.Length} by the lake.");

            // ambient life: grazing groups, a few groups that wander slowly, and big sauropods in the distance
            var amb = new GameObject("Ambient_Dinos").transform; amb.SetParent(root, false);
            var species = sauropods.Concat(herbivores).Distinct().ToList();
            var groupCentres = new List<Vector2>();
            int made = 0, groups = 0, si = 0;
            for (int gi = 0; made < dinoCount && gi < dinoCount * 8; gi++)
            {
                bool far = gi % 4 == 3;
                Vector2 c;
                if (far)
                {
                    float a = Range(0f, Mathf.PI * 2f);
                    c = ValleyCentre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(380f, 540f);
                }
                else c = new Vector2(Range(-430f, 430f), Range(130f, 680f));
                if (!OpenGround(c.x, c.y, 90f) || Ground(c.x, c.y) > 110f) continue;
                var model = far && sauropods.Count > 0 ? Any(sauropods) : species[si++ % species.Count];   // every species gets a turn
                bool big = sauropods.Contains(model);
                bool wander = groups % 3 == 0;
                groupCentres.Add(c);
                var grp = new GameObject(wander ? "Wandering_Group" : "Grazing_Group").transform;
                grp.SetParent(amb, false);
                grp.position = new Vector3(c.x, Ground(c.x, c.y), c.y);
                grp.rotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
                int n = Mathf.Min(rng.Next(2, 6), dinoCount - made);
                foreach (var p in Scatter(Vector2.zero, big ? 26f : 14f, n, big ? 14f : 7f))
                {
                    var spot = new GameObject("Dino").transform;
                    spot.SetParent(grp, false);
                    spot.localPosition = new Vector3(p.x, 0f, p.y);
                    spot.localRotation = Quaternion.Euler(0f, wander ? Range(-12f, 12f) : Range(0f, 360f), 0f);
                    spot.position = new Vector3(spot.position.x, Ground(spot.position.x, spot.position.z), spot.position.z);
                    Dino(model, spot, big ? Range(10f, 13.5f) : Range(4f, 5.5f), ctrls);
                    made++;
                }
                if (wander)
                {
                    // a slow loop between three nearby points
                    var wps = new List<Transform>();
                    for (int w = 0; w < 3; w++)
                    {
                        float a = w * 2.1f + Range(-0.3f, 0.3f);
                        var q = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(40f, 70f);
                        if (!OpenGround(q.x, q.y, 70f)) q = c;
                        var wp = new GameObject("Waypoint").transform;
                        wp.SetParent(amb, false);
                        wp.position = new Vector3(q.x, Ground(q.x, q.y), q.y);
                        wps.Add(wp);
                    }
                    var mover = grp.gameObject.AddComponent<SimplePathMover>();
                    mover.waypoints = wps.ToArray();
                    mover.speed = big ? 1.8f : 2.4f;
                    mover.loop = true;
                    mover.playOnEnable = true;
                    mover.turnSpeed = 1.2f;
                }
                if (roars.Count > 0 && groups % 2 == 0)
                {
                    var callGo = new GameObject("Calls");
                    callGo.transform.SetParent(grp, false);
                    Source3D(callGo, null, big ? 200f : 90f, 1600f, 0.6f, false);
                    var e = callGo.AddComponent<CreatureCallEmitter>();
                    e.calls = roars.ToArray(); e.interval = new Vector2(25f, 55f); e.volume = 0.6f;
                    e.pitchRange = big ? new Vector2(0.55f, 0.7f) : new Vector2(0.8f, 1.05f);
                    e.activeStates = WorldOpen;
                }
                groups++;
            }
            log.Add($"Ambient dinosaurs: {made} in {groups} groups (every species, some wandering, some far away).");

            // predators, kept well away from the herds: a lone big hunter far out, small packs on the hills
            if (includePredators && carnivores.Count > 0)
            {
                int pm = 0;
                foreach (var carn in carnivores)
                {
                    bool big = SizeOf(carn).y > 0f && !carn.name.ToLowerInvariant().Contains("raptor");
                    for (int tries = 0; tries < 200; tries++)
                    {
                        float a = Range(0f, Mathf.PI * 2f);
                        var c = big ? ValleyCentre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(300f, 460f)
                                    : new Vector2(Range(-420f, 420f), Range(160f, 600f));
                        if (!OpenGround(c.x, c.y, 120f) || Ground(c.x, c.y) > 110f) continue;
                        if (groupCentres.Any(g => Vector2.Distance(g, c) < 140f)) continue;
                        var grp = new GameObject(big ? "Predator" : "Predator_Pack").transform;
                        grp.SetParent(amb, false);
                        grp.position = new Vector3(c.x, Ground(c.x, c.y), c.y);
                        int n = big ? 1 : rng.Next(3, 6);
                        foreach (var p in Scatter(Vector2.zero, big ? 1f : 6f, n, 2.5f))
                        {
                            var spot = new GameObject("Dino").transform;
                            spot.SetParent(grp, false);
                            spot.localPosition = new Vector3(p.x, 0f, p.y);
                            Dino(carn, spot, big ? Range(7f, 9f) : Range(1.7f, 2.2f), ctrls);
                            pm++;
                        }
                        var wps = new List<Transform>();
                        for (int w = 0; w < 4; w++)
                        {
                            float wa = w * 1.57f + Range(-0.3f, 0.3f);
                            var q = c + new Vector2(Mathf.Cos(wa), Mathf.Sin(wa)) * Range(50f, 90f);
                            if (!OpenGround(q.x, q.y, 80f)) q = c;
                            var wp = new GameObject("Waypoint").transform;
                            wp.SetParent(amb, false);
                            wp.position = new Vector3(q.x, Ground(q.x, q.y), q.y);
                            wps.Add(wp);
                        }
                        var mover = grp.gameObject.AddComponent<SimplePathMover>();
                        mover.waypoints = wps.ToArray(); mover.loop = true; mover.playOnEnable = true;
                        mover.speed = big ? 2.2f : 3.5f; mover.turnSpeed = 1.5f;
                        if (roars.Count > 0)
                        {
                            var callGo = new GameObject("Calls");
                            callGo.transform.SetParent(grp, false);
                            Source3D(callGo, null, big ? 220f : 80f, 1600f, 0.7f, false);
                            var e = callGo.AddComponent<CreatureCallEmitter>();
                            e.calls = roars.ToArray(); e.interval = big ? new Vector2(30f, 60f) : new Vector2(20f, 45f);
                            e.pitchRange = big ? new Vector2(0.5f, 0.62f) : new Vector2(1.1f, 1.35f);
                            e.volume = 0.7f; e.activeStates = WorldOpen;
                        }
                        break;
                    }
                }
                log.Add($"Predators: {pm}, far from the herds.");
            }

            // unseen callers far out in the valley: the world is bigger than the frame
            if (roars.Count > 0)
            {
                var far = new GameObject("Distant_Callers").transform; far.SetParent(root, false);
                foreach (var p in new[] { new Vector2(-420f, 720f), new Vector2(460f, 620f) })
                {
                    var go = new GameObject("Caller");
                    go.transform.SetParent(far, false);
                    go.transform.position = new Vector3(p.x, Ground(p.x, p.y) + 5f, p.y);
                    Source3D(go, null, 250f, 2000f, 0.55f, false);
                    var e = go.AddComponent<CreatureCallEmitter>();
                    e.calls = roars.ToArray(); e.interval = new Vector2(25f, 60f); e.volume = 0.55f;
                    e.pitchRange = new Vector2(0.55f, 0.75f);   // lower = bigger and further away
                    e.firstCallDelayMax = 20f;
                    e.activeStates = WorldOpen;
                }
                log.Add("Distant callers: 2, far out in the valley.");
            }
        }

        // ── audio ──
        void ImportAudio(AudioClip clip, bool mono)
        {
            if (!clip || !(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) is AudioImporter ai)) return;
            var s = ai.defaultSampleSettings;
            // Streaming many long loops at once stutters; keep them compressed in memory instead.
            s.loadType = clip.length > 20f ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.7f;
            ai.defaultSampleSettings = s;
            ai.forceToMono = mono;
            ai.SaveAndReimport();
        }

        void BuildAudio(Transform root)
        {
            var parent = new GameObject("Audio").transform; parent.SetParent(root, false);
            foreach (var c in new[] { wind, water, jungle, footsteps, rumble, rustle }.Concat(roars)) ImportAudio(c, true);
            foreach (var c in new[] { soundtrack, revealStinger, returnStinger, notification }) ImportAudio(c, false);

            AudioSource Make(string n, AudioClip clip, Vector3 pos, float minD, float maxD, float vol)
            {
                var go = new GameObject(n);
                go.transform.SetParent(parent, false);
                go.transform.position = pos;
                return Source3D(go, clip, minD, maxD, vol, true);
            }

            var world = new List<AudioSource>();
            if (wind)
            {
                world.Add(Make("Wind_Left", wind, new Vector3(-45f, 8f, -5f), 30f, 400f, 0.55f));
                world.Add(Make("Wind_Right", wind, new Vector3(60f, 14f, 35f), 30f, 400f, 0.45f));
            }
            if (water) world.Add(Make("Water_Lake", water, new Vector3(LakeCentre.x, Floor + 1f, LakeCentre.y), 160f, 1200f, 0.6f));
            if (jungle) world.Add(Make("Jungle_Valley", jungle, new Vector3(70f, Floor + 5f, 230f), 150f, 1200f, 0.4f));

            // something small moving through the ferns beside you (short random sections, pitched down)
            if (rustle)
                foreach (var p in new[] { new Vector3(-7f, 0.5f, 3f), new Vector3(8f, 0.5f, -4f) })
                {
                    var go = new GameObject("Fern_Rustle");
                    go.transform.SetParent(parent, false);
                    go.transform.position = new Vector3(p.x, Ground(p.x, p.z) + 0.5f, p.z);
                    Source3D(go, null, 2f, 25f, 0.6f, false);
                    var e = go.AddComponent<CreatureCallEmitter>();
                    e.calls = new[] { rustle }; e.interval = new Vector2(14f, 32f); e.volume = 0.6f;
                    e.pitchRange = new Vector2(0.7f, 0.9f); e.maxCallLength = 2.5f; e.firstCallDelayMax = 12f;
                    e.activeStates = WorldOpen;
                }

            AudioSource bed = null;
            if (soundtrack)
            {
                var go = new GameObject("Soundtrack");
                go.transform.SetParent(parent, false);
                bed = go.AddComponent<AudioSource>();
                bed.clip = soundtrack; bed.loop = true; bed.playOnAwake = true; bed.spatialBlend = 0f; bed.volume = 0.7f;
            }

            var sad = Object.FindFirstObjectByType<SpatialAudioDirector>();
            if (sad)
            {
                Undo.RecordObject(sad, "Audio slots");
                sad.frameBed = bed ? new[] { bed } : new AudioSource[0];
                sad.worldSources = world.ToArray();
                if (revealStinger) sad.revealStinger = revealStinger;
                if (returnStinger) sad.returnStinger = returnStinger;
                EditorUtility.SetDirty(sad);
            }
            else log.Add("No SpatialAudioDirector in the scene (run menu item 2 first): sources created but not wired.");

            var phone = Object.FindFirstObjectByType<PhonesDownSequence>();
            if (phone)
            {
                Undo.RecordObject(phone, "Phone audio");
                if (soundtrack) phone.phoneAudio = soundtrack;   // filtered to a phone speaker at runtime
                phone.notificationSound = notification;
                EditorUtility.SetDirty(phone);
            }
            log.Add($"Audio: soundtrack {(bed ? "on" : "missing")}, {world.Count} world sources, {roars.Count} creature calls, " +
                    $"stingers {(revealStinger ? "reveal " : "")}{(returnStinger ? "return" : "")}, notification {(notification ? "on" : "none")}.");
        }

        // ── film look ──
        void BuildPostProcessing(Transform root)
        {
            string path = Gen + "/BTF_FilmLook.asset";
            if (AssetDatabase.LoadAssetAtPath<Object>(path)) AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            var tm = profile.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.ACES);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0.2f); ca.contrast.Override(14f); ca.saturation.Override(6f);
            ca.colorFilter.Override(new Color(1f, 0.95f, 0.88f));
            var bl = profile.Add<Bloom>(true); bl.intensity.Override(0.35f); bl.threshold.Override(1.0f); bl.scatter.Override(0.6f);
            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);

            var go = new GameObject("FilmLook_Volume");
            go.transform.SetParent(root, false);
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;

            var origin = Object.FindFirstObjectByType<XROrigin>();
            if (origin && origin.Camera) origin.Camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            var feed = Object.FindFirstObjectByType<TdFeedCamera>();
            if (feed) feed.GetComponent<Camera>().GetUniversalAdditionalCameraData().renderPostProcessing = true;
            log.Add("Film look: ACES tonemapping, warm colour adjustments, subtle bloom (post-processing on for the XR and feed cameras).");
        }

        // ── blockout ──
        void HideBlockout(GameObject blockout)
        {
            foreach (var n in new[] { "ValleyFloor", "Overlook_Ledge", "Mountains", "Vegetation" })
            {
                var t = blockout.transform.Find(n);
                if (t) { Undo.RecordObject(t.gameObject, "Hide blockout"); t.gameObject.SetActive(false); }
            }
            foreach (var n in new[] { "FocalPoint_Spire", "Spire_Cap" })
            {
                var t = blockout.transform.Find(n);
                var r = t ? t.GetComponent<Renderer>() : null;
                if (r && rocks.Count > 0) { Undo.RecordObject(r, "Hide blockout"); r.enabled = false; }   // spire keeps its gaze trigger
            }
            var lake = blockout.transform.Find("Lake");
            if (lake) { Undo.RecordObject(lake, "Lake"); lake.localScale = new Vector3(184f, 0.05f, 126f); }
            log.Add("Blockout hidden (spire keeps its Point of Interest; lake resized to the new bowl).");
        }

        // ── credits ──
        void WriteCredits()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Beyond the Frame: asset credits\n");
            sb.AppendLine("## Sounds (Freesound)\n");
            var used = new[] { soundtrack, wind, water, jungle, footsteps, rumble, rustle, revealStinger, returnStinger, notification }.Concat(roars)
                .Where(c => c && info.ContainsKey(c)).Select(c => info[c]).Distinct();
            foreach (var s in used) sb.AppendLine($"- \"{s.title}\" by {s.author}, {s.Url}, licence {s.license}");
            sb.AppendLine("\n## Images and textures (Poly Haven, CC0)\n");
            if (sky) sb.AppendLine($"- {Regex.Replace(sky.name, "_\\d+k$", "")}, https://polyhaven.com/a/quarry_04_puresky");
            foreach (var l in layers.Where(l => l.diffuse)) sb.AppendLine($"- {l.baseName}, https://polyhaven.com/a/{l.baseName}");
            sb.AppendLine("\n## 3D models (Quaternius, CC0)\n");
            sb.AppendLine("- Stylized Nature MegaKit, https://quaternius.itch.io/stylized-nature-megakit");
            sb.AppendLine("- Animated LowPoly Dinosaurs, https://quaternius.itch.io/animated-lowpoly-dinosaurs");
            File.WriteAllText("Assets/BeyondTheFrame/CREDITS.md", sb.ToString());
            AssetDatabase.ImportAsset("Assets/BeyondTheFrame/CREDITS.md");
            log.Add("Credits written to Assets/BeyondTheFrame/CREDITS.md.");
        }
    }
}
