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
    ///   sky + ambient light, a sculpted terrain (cliff walls, three waterfalls, two rivers, sinkholes, mesas,
    ///   terraced hills, mountains) painted with up to four layers, water, jungle, tall grass, vegetation and rocks,
    ///   pterosaurs, mist,
    ///   a rock spire (the gaze landmark), foreground framing, animated dinosaurs (herd + grazers),
    ///   every audio slot wired up, a film-look post-processing volume, and CREDITS.md.
    /// Everything it makes goes under "BTF_Art" and Assets/BeyondTheFrame/Generated, so you can
    /// re-run it (Rebuild) after changing a setting. The blockout is hidden, not deleted.
    /// </summary>
    public class ArtAudioSetupWindow : EditorWindow
    {
        // ───────────────────────────── layout of the world (matches the blockout + rig) ─────────────────────────────
        const string Gen = "Assets/BeyondTheFrame/Generated";
        const string Version = "v19c";
        const float Floor = -39.6f;                          // valley floor, just above the lake surface (-39.9)
        static readonly Vector3 TerrainOrigin = new Vector3(-1200f, -80f, -1200f);
        static readonly Vector3 TerrainSize = new Vector3(2400f, 520f, 2400f);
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
        // roles, in this order: 0 ground (rocky_terrain_02), 1 rock, 2 mud on river banks / lake shore / trail, 3 grass (the grass one is found by name, e.g. Poly Haven "aerial_grass_rock")
        readonly TexSet[] layers = { new TexSet("rocky_terrain_02", 7f), new TexSet("rock_path", 10f), new TexSet("brown_mud_03", 6f), new TexSet("", 8f) };
        readonly List<GameObject> trees = new List<GameObject>(), plants = new List<GameObject>(), rocks = new List<GameObject>(), grass = new List<GameObject>();
        readonly List<GameObject> sauropods = new List<GameObject>(), herbivores = new List<GameObject>(), carnivores = new List<GameObject>(), flyers = new List<GameObject>();
        AudioClip soundtrack, wind, water, jungle, footsteps, rumble, rustle, revealStinger, returnStinger, notification;
        readonly List<AudioClip> roars = new List<AudioClip>();
        readonly Dictionary<AudioClip, Sound> info = new Dictionary<AudioClip, Sound>();
        readonly List<string> skippedNC = new List<string>();

        bool allowNonCommercial = true;   // class use: NonCommercial licences are fine (credit still required)
        bool hideBlockout = true;
        int seed = 1993, treeCount = 1100, plantCount = 2000, groundCount = 2800, rockCount = 160, dinoCount = 55;
        int jungleCount = 450, tallGrassCount = 7000, pteroCount = 12;
        float grassDistance = 180f;
        bool swayingGrass = false;   // Unity terrain detail grass (off: removed)
        bool includePredators = true;
        bool foregroundFraming = true;          // framing rocks + corner ferns at the frame's edges
        float clearViewDistance = 30f, clearViewAngle = 45f;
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
        static readonly string[] FlyerKeys = { "ptero", "pteranodon", "pterodactyl", "quetzalcoatlus", "dimorphodon" };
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
            EditorGUILayout.LabelField("Builder version " + Version, EditorStyles.miniBoldLabel);
            if (repairedTextures > 0)
                EditorGUILayout.HelpBox($"Fixed {repairedTextures} colour texture(s) that had been imported as normal maps (the pink/purple models). Build again.", MessageType.Warning);
            EditorGUILayout.HelpBox("1. Import your downloads anywhere under Assets/ (unzip first; for Quaternius keep the FBX folders).\n" +
                                    "2. Scan, check what was found (drag in anything it missed).\n3. Build. Re-run Build after changes.", MessageType.Info);
            if (GUILayout.Button("Scan project", GUILayout.Height(26))) Scan();

            Header("Sky");
            sky = (Texture2D)EditorGUILayout.ObjectField("Sky HDRI", sky, typeof(Texture2D), false);

            Header("Terrain layers (diffuse + normal)");
            foreach (var l in layers)
            {
                EditorGUILayout.LabelField(string.IsNullOrEmpty(l.baseName) ? "grass (optional: any texture with 'grass' + 'diff' in its name; a green one is generated if none)" : l.baseName, EditorStyles.miniBoldLabel);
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
            ListLine("Pterosaurs (optional; built-in silhouettes if none)", flyers);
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
            Header("View from the overlook");
            foregroundFraming = EditorGUILayout.Toggle(new GUIContent("Foreground framing", "Rocks just outside the frame's edges and ferns in its bottom corners. Off = a clear view."), foregroundFraming);
            clearViewDistance = EditorGUILayout.Slider(new GUIContent("Clear view distance (m)", "Nothing is placed in front of the viewer within this distance."), clearViewDistance, 0f, 120f);
            clearViewAngle = EditorGUILayout.Slider(new GUIContent("Clear view width (°)", "Half-width of the clear wedge, from straight ahead."), clearViewAngle, 10f, 90f);
            jungleCount = EditorGUILayout.IntSlider("Jungle trees (towering)", jungleCount, 0, 1200);
            tallGrassCount = EditorGUILayout.IntSlider("Tall grass (in fields)", tallGrassCount, 0, 15000);
            pteroCount = EditorGUILayout.IntSlider("Pterosaurs circling", pteroCount, 0, 30);
            swayingGrass = EditorGUILayout.Toggle("Swaying grass", swayingGrass);
            if (swayingGrass) grassDistance = EditorGUILayout.Slider("Swaying grass distance (m)", grassDistance, 60f, 250f);

            EditorGUILayout.Space(8);
            if (GUILayout.Button("Build art and audio into the scene", GUILayout.Height(34))) { Build(); GUIUtility.ExitGUI(); }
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

        static bool LooksLikeNormalMap(string name) => Regex.IsMatch(name.ToLowerInvariant(), @"nor(_gl|_dx|mal)?\b|_nor|normal|_nrm|_n$");

        /// <summary>
        /// A model's colour texture that got imported as a normal map (e.g. dragged into a terrain layer's Normal slot)
        /// makes every model using it look pink/purple. Put those back to ordinary colour textures.
        /// </summary>
        void RepairColourTextures(IEnumerable<GameObject> models)
        {
            var fixedNames = new List<string>();
            var seen = new HashSet<string>();
            foreach (var go in models)
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (!m || !m.shader) continue;
                        for (int i = 0; i < m.shader.GetPropertyCount(); i++)
                        {
                            if (m.shader.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                            string prop = m.shader.GetPropertyName(i), pl = prop.ToLowerInvariant();
                            if (pl.Contains("bump") || pl.Contains("normal")) continue;        // this slot really is a normal map
                            var tex = m.GetTexture(prop);
                            if (!tex) continue;
                            string path = AssetDatabase.GetAssetPath(tex);
                            if (!seen.Add(path) || LooksLikeNormalMap(tex.name)) continue;
                            if (AssetImporter.GetAtPath(path) is TextureImporter ti && ti.textureType == TextureImporterType.NormalMap)
                            {
                                ti.textureType = TextureImporterType.Default;
                                ti.flipGreenChannel = false;
                                ti.SaveAndReimport();
                                fixedNames.Add(tex.name);
                            }
                        }
                    }
            if (fixedNames.Count > 0)
                Debug.Log("[BeyondTheFrame] Put these colour textures back from 'Normal map' to 'Default' (they made models pink/purple): " + string.Join(", ", fixedNames));
            repairedTextures = fixedNames.Count;
        }
        int repairedTextures;

        static bool IsFoliage(Material m) => m && (NeedsCutout(m) || HasAny(m.name.ToLowerInvariant(), FoliageMatKeys));

        static Color AverageColour(Material m)
        {
            Color tint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
            var tex = MainTex(m);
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
              .Where(m => m && MainTex(m))
              .Any(m => keys.Any(k => MainTex(m).name.ToLowerInvariant().Contains(k)));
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
            trees.Clear(); plants.Clear(); rocks.Clear(); grass.Clear(); sauropods.Clear(); herbivores.Clear(); carnivores.Clear(); flyers.Clear();
            var models = FindPaths("t:Model")
                .GroupBy(p => Path.ChangeExtension(p, null).ToLowerInvariant())
                .Select(g => g.OrderBy(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) ? 0 : 1).First());
            foreach (var p in models)
            {
                string k = FileKey(p), full = p.ToLowerInvariant();
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (!go) continue;
                if (HasAny(k, FlyerKeys)) flyers.Add(go);
                else if (HasAny(k, SauropodKeys)) sauropods.Add(go);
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
            RepairColourTextures(trees.Concat(plants).Concat(rocks).Concat(grass).Concat(sauropods).Concat(herbivores).Concat(carnivores).Concat(flyers));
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
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Beyond the Frame", "Stop Play mode first.\n\nBuild changes the scene itself, and anything made during Play mode disappears when Play stops.", "OK");
                return;
            }
            log.Clear();
            rng = new Random(seed);
            matCache.Clear();
            Folder(Gen); Folder(Gen + "/Anim");

            var old = GameObject.Find("BTF_Art");
            if (old) Undo.DestroyObjectImmediate(old);
            foreach (var f in new[] { "/Materials", "/Meshes" })
                if (AssetDatabase.IsValidFolder(Gen + f)) AssetDatabase.DeleteAsset(Gen + f);   // old art is gone, so its materials and meshes can go
            stampInfo.Clear(); stampBuckets.Clear(); stampMeshes = 0; waterSounds.Clear();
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
                Step("Water: falls, rivers, pools", 0.45f); BuildWater(root.transform, blockout);
                Step("Vegetation", 0.5f); BuildVegetation(root.transform);
                Step("Jungle and tall grass", 0.6f); BuildJungle(root.transform);
                Step("Merging plants", 0.66f); FlushStamps(vegRoot);
                Step("Dinosaurs", 0.7f); BuildDinosaurs(root.transform, blockout);
                Step("Pterosaurs and mist", 0.8f); BuildSkyLife(root.transform);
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
            RenderSettings.fogColor = new Color(0.70f, 0.78f, 0.80f);   // humid haze instead of flat grey
            RenderSettings.fogStartDistance = 150f;
            RenderSettings.fogEndDistance = 2400f;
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
            new Vector4(-420f, 480f, 65f, 55f), new Vector4(345f, 245f, 58f, 38f), new Vector4(-440f, 190f, 55f, 32f),
            new Vector4(-130f, 770f, 52f, 44f),
        };

        // cliff walls: long flat-topped blocks with sheer sides (the first three carry the waterfalls)
        struct Escarp
        {
            public Vector2 a, b; public float r, h;
            public Escarp(float ax, float az, float bx, float bz, float r, float h) { a = new Vector2(ax, az); b = new Vector2(bx, bz); this.r = r; this.h = h; }
        }
        static readonly Escarp[] Escarps =
        {
            new Escarp(-330f, 600f, -200f, 640f, 45f, 115f),   // left falls (the hero, ~115 m)
            new Escarp(230f, 700f, 330f, 640f, 40f, 92f),      // right falls
            new Escarp(-120f, 880f, 150f, 900f, 40f, 120f),    // the back wall behind the spire, a thin ribbon fall
            new Escarp(-560f, 150f, -470f, 400f, 32f, 70f),
            new Escarp(480f, 330f, 560f, 540f, 30f, 80f),
        };

        // sinkholes: x, z, radius, depth (the two deepest hold water)
        static readonly Vector4[] Pits =
        {
            new Vector4(-275f, 385f, 18f, 24f), new Vector4(255f, 455f, 20f, 26f), new Vector4(-95f, 565f, 14f, 20f),
            new Vector4(175f, 190f, 13f, 16f), new Vector4(380f, 430f, 15f, 20f),
        };
        static bool PitHasWater(int i) => Pits[i].w >= 24f;

        class Falls
        {
            public Vector2 lip, pool, n, along;
            public float width, level, poolR, top;
            public int river = -1;
        }

        /// <summary>A waterfall pouring over cliff wall e at t (0..1 along it), towards the viewer, into a pool at level.</summary>
        static Falls FallsOn(int e, float t, float width, float level)
        {
            var E = Escarps[e];
            var along = (E.b - E.a).normalized;
            var P = Vector2.Lerp(E.a, E.b, t);
            var n = new Vector2(along.y, -along.x);
            if (Vector2.Dot(n, -P) < 0f) n = -n;                     // face the overlook
            float top = Floor + E.h, drop = top - level;
            float reach = 7f * Mathf.Sqrt(2f * drop / 9.81f);           // thrown out at 7 m/s, lands this far out
            return new Falls
            {
                lip = P + n * (E.r - 3f), pool = P + n * (E.r - 3f + reach), n = n, along = along,
                width = width, level = level, poolR = width + 6f, top = top,
            };
        }

        static readonly Falls[] AllFalls =
        {
            FallsOn(0, 0.6f, 16f, -38.4f),
            FallsOn(1, 0.35f, 11f, -38.2f),
            FallsOn(2, 0.25f, 7f, -37.4f),
        };

        class River
        {
            public Vector2[] p; public float[] cum; public float len, w, depth, y0, y1; public Vector2 min, max;
            public float Level(float t) => Mathf.Lerp(y0, y1, t);
        }

        /// <summary>A river through the control points, smoothed (Catmull-Rom), water level falling from y0 to y1.</summary>
        static River MakeRiver(Vector2[] ctrl, float w, float y0, float y1)
        {
            var pts = new List<Vector2>();
            for (int i = 0; i < ctrl.Length - 1; i++)
            {
                Vector2 p0 = ctrl[Mathf.Max(0, i - 1)], p1 = ctrl[i], p2 = ctrl[i + 1], p3 = ctrl[Mathf.Min(ctrl.Length - 1, i + 2)];
                for (int s = 0; s < 6; s++)
                {
                    float t = s / 6f, t2 = t * t, t3 = t2 * t;
                    pts.Add(0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3));
                }
            }
            pts.Add(ctrl[ctrl.Length - 1]);
            var r = new River { p = pts.ToArray(), w = w, depth = 2.4f, y0 = y0, y1 = y1, cum = new float[pts.Count] };
            for (int i = 1; i < pts.Count; i++) r.cum[i] = r.cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            r.len = r.cum[pts.Count - 1];
            r.min = new Vector2(pts.Min(q => q.x), pts.Min(q => q.y)) - Vector2.one * (3f * w);
            r.max = new Vector2(pts.Max(q => q.x), pts.Max(q => q.y)) + Vector2.one * (3f * w);
            return r;
        }

        static readonly River[] Rivers = MakeRivers();

        static River[] MakeRivers()
        {
            var a = MakeRiver(new[] { AllFalls[0].pool, new Vector2(-205f, 500f), new Vector2(-190f, 455f), new Vector2(-160f, 410f),
                                      new Vector2(-125f, 360f), new Vector2(-95f, 315f), new Vector2(-72f, 282f) }, 16f, AllFalls[0].level, -40.05f);
            var b = MakeRiver(new[] { AllFalls[1].pool, new Vector2(205f, 575f), new Vector2(180f, 530f), new Vector2(140f, 480f),
                                      new Vector2(110f, 430f), new Vector2(95f, 380f), new Vector2(70f, 330f), new Vector2(35f, 290f) }, 11f, AllFalls[1].level, -40.05f);
            AllFalls[0].river = 0; AllFalls[1].river = 1;
            return new[] { a, b };
        }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            var ab = b - a;
            float l2 = ab.sqrMagnitude;
            t = l2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>Distance to the nearest river (and which one, and how far along it, 0..1).</summary>
        static float RiverDist(float x, float z, out int which, out float along)
        {
            float best = 1e9f; which = -1; along = 0f;
            var p = new Vector2(x, z);
            for (int k = 0; k < Rivers.Length; k++)
            {
                var r = Rivers[k];
                if (x < r.min.x || x > r.max.x || z < r.min.y || z > r.max.y) continue;
                for (int i = 0; i < r.p.Length - 1; i++)
                {
                    float d = SegDist(p, r.p[i], r.p[i + 1], out float t);
                    if (d < best) { best = d; which = k; along = (r.cum[i] + t * (r.cum[i + 1] - r.cum[i])) / r.len; }
                }
            }
            return best;
        }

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

        /// <summary>1 where hills may rise; 0 at the lake, rivers, pools, herd path, spire, VP1, under the overlook
        /// and along the lines of sight to the waterfalls.</summary>
        static float FormationMask(float x, float z, float riverD)
        {
            float m = Smooth(1.8f, 3.2f, LakeE(x, z));
            m *= 1f - Corridor(x, z);
            var p = new Vector2(x, z);
            m *= Smooth(80f, 130f, Vector2.Distance(p, SpireXZ));
            m *= Smooth(40f, 70f, Vector2.Distance(p, new Vector2(-150f, 285f)));
            m *= Smooth(110f, 190f, p.magnitude);
            m *= Smooth(25f, 70f, riverD);
            foreach (var f in AllFalls)
            {
                m *= Smooth(f.poolR + 20f, f.poolR + 80f, Vector2.Distance(p, f.pool));
                m *= Smooth(25f, 75f, SegDist(p, Vector2.zero, f.pool, out _));
            }
            return m;
        }

        /// <summary>World height (m) of the sculpted valley. The viewer's overlook is at y = 0.</summary>
        public static float Height(float x, float z)
        {
            var p = new Vector2(x, z);
            float riverD = RiverDist(x, z, out int river, out float along);
            float corridor = Corridor(x, z);
            float valley = Floor + 3f * Fbm(x, z, 3, 0.006f) * (1f - corridor);   // flat where the herd walks
            valley -= 6f * Smooth(1.05f, 0.55f, LakeE(x, z));                     // lake bowl

            // hills: rolling, ridged in places, stepped into cliff bands in others
            float fm = FormationMask(x, z, riverD);
            if (fm > 0f)
            {
                float ridgeZones = Smooth(0.45f, 0.7f, Mathf.PerlinNoise(x * 0.0021f + 7f, z * 0.0021f + 3f));
                float hill = 18f * Fbm(x, z, 4, 0.0032f) + 26f * Ridged(x, z, 3, 0.005f) * ridgeZones;
                float step = 9f, q = hill / step, fl = Mathf.Floor(q);
                float terraced = step * (fl + Smooth(0.6f, 1f, q - fl));
                hill = Mathf.Lerp(hill, terraced, Smooth(0.5f, 0.62f, Mathf.PerlinNoise(x * 0.003f + 71f, z * 0.003f + 19f)));
                valley += fm * hill;
            }

            // mesas: flat tops, steep sides
            foreach (var m in Mesas)
            {
                float d = Vector2.Distance(p, new Vector2(m.x, m.y));
                if (d > m.z + 25f) continue;
                float wob = 1f + 0.15f * (Mathf.PerlinNoise(x * 0.03f + m.x * 0.01f, z * 0.03f + m.y * 0.01f) - 0.5f)
                               + 0.10f * (Mathf.PerlinNoise(x * 0.12f + 7f, z * 0.12f + 41f) - 0.5f);
                float k = Smooth(m.z * wob + 10f, m.z * wob - 3f, d);
                float top = Floor + m.w + 2.5f * Fbm(x, z, 2, 0.02f);
                valley = Mathf.Max(valley, Mathf.Lerp(valley, top, k));
            }

            // cliff walls: sheer faces, flat tops
            foreach (var e in Escarps)
            {
                float d = SegDist(p, e.a, e.b, out _);
                if (d > e.r + 30f) continue;
                float wob = 1f + 0.18f * (Mathf.PerlinNoise(x * 0.025f + e.a.x * 0.01f, z * 0.025f + e.a.y * 0.01f) - 0.5f)
                               + 0.10f * (Mathf.PerlinNoise(x * 0.11f + 13f, z * 0.11f + 29f) - 0.5f);      // buttresses and gullies down the faces
                float k = Smooth(e.r * wob + 12f, e.r * wob - 2f, d);
                float top = Floor + e.h + 3f * Fbm(x, z, 3, 0.02f) + 6f * Ridged(x, z, 2, 0.012f);
                valley = Mathf.Max(valley, Mathf.Lerp(valley, top, k));
            }

            // mountains: a ring whose inner edge and height wander, with sharp ridges and peaks
            float r = Vector2.Distance(p, ValleyCentre);
            float ang = Mathf.Atan2(z - ValleyCentre.y, x - ValleyCentre.x);
            float inner = 440f + 150f * Mathf.PerlinNoise(Mathf.Cos(ang) * 1.6f + 11f, Mathf.Sin(ang) * 1.6f + 11f);
            float ridge = 0.5f + 0.5f * Mathf.PerlinNoise(Mathf.Cos(ang) * 2.2f + 5f, Mathf.Sin(ang) * 2.2f + 5f);
            float rg = Ridged(x, z, 4, 0.0032f);
            float mountains = Smooth(inner, inner + 320f, r) * 300f * ridge * (0.5f + 0.5f * rg + 0.35f * rg * rg);
            float h = valley + mountains;

            // waterfalls: a notch the water runs through at the lip, and a plunge pool below
            foreach (var f in AllFalls)
            {
                float dn = SegDist(p, f.lip - f.n * 45f, f.lip + f.n * 6f, out _);
                if (dn < f.width) h -= 2.5f * Smooth(f.width * 0.6f, f.width * 0.25f, dn);
                float dp = Vector2.Distance(p, f.pool);
                if (dp < f.poolR + 10f) h = Mathf.Lerp(h, Mathf.Min(h, f.level - 4f), Smooth(f.poolR + 8f, f.poolR * 0.5f, dp));
            }

            // rivers: a bed below the water level, falling gently from the falls to the lake
            if (river >= 0)
            {
                var rv = Rivers[river];
                float carve = Smooth(rv.w * 1.6f, rv.w * 0.45f, riverD);
                if (carve > 0f) h = Mathf.Lerp(h, Mathf.Min(h, rv.Level(along) - rv.depth), carve);
            }

            // sinkholes: sheer walls, a rough floor
            foreach (var pit in Pits)
            {
                float d = Vector2.Distance(p, new Vector2(pit.x, pit.y));
                if (d > pit.z + 6f) continue;
                float wob = 1f + 0.2f * (Mathf.PerlinNoise(x * 0.08f + pit.x, z * 0.08f + pit.y) - 0.5f);
                h -= pit.w * Smooth(pit.z * wob + 3f, pit.z * wob * 0.7f, d) * (0.85f + 0.3f * Mathf.PerlinNoise(x * 0.2f, z * 0.2f));
            }

            float plateau = PlateauMask(x, z);
            float dv = p.magnitude;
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
            if (!layers[3].diffuse)
            {
                // no grass texture downloaded: make a green one, so the valley floor isn't all brown
                layers[3].diffuse = MakeTexture("BTF_GrassGround", 512, GrassGroundPixel, false);
                layers[3].baseName = "btf_grass_ground"; layers[3].tile = 6f; layers[3].normal = null;
                log.Add("Ground: no grass texture found, generated a green one (download a Poly Haven grass texture for a better one).");
            }
            for (int li = 0; li < layers.Length; li++)
            {
                var l = layers[li];
                if (!l.diffuse) { if (!string.IsNullOrEmpty(l.baseName)) log.Add($"Terrain layer {l.baseName}: no diffuse texture found, skipped."); continue; }
                if (l.normal && !LooksLikeNormalMap(l.normal.name))
                {
                    log.Add($"Terrain layer {l.baseName}: '{l.normal.name}' doesn't look like a normal map (no 'nor'/'normal' in its name), so it was left out.");
                    l.normal = null;
                }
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
                        float rd = RiverDist(x, z, out int rv, out _);
                        if (rv >= 0) mud = Mathf.Max(mud, Smooth(Rivers[rv].w * 2.2f, Rivers[rv].w * 1.1f, rd));
                        foreach (var f in AllFalls) mud = Mathf.Max(mud, Smooth(f.poolR + 12f, f.poolR + 2f, Vector2.Distance(new Vector2(x, z), f.pool)));
                        mud *= Smooth(-20f, -32f, h);
                        // grass on gentle valley ground, in patches (only if a grass texture was found)
                        // green almost everywhere it's gentle and low; the brown ground only shows through in patches
                        float grassW = Smooth(26f, 12f, steep) * Smooth(160f, 70f, h) * (0.72f + 0.28f * Mathf.PerlinNoise(x * 0.008f + 40f, z * 0.008f + 40f));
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
            if (swayingGrass) BuildDetailGrass(td);   // off: the terrain is rebuilt each time, so no grass is left over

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
            terrain.detailObjectDistance = grassDistance;   // swaying grass is drawn out to here
            terrain.detailObjectDensity = 1f;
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
            tmp.transform.SetPositionAndRotation(Vector3.zero, prefab.transform.localRotation);   // keep its up-axis fix
            tmp.transform.localScale = Vector3.one;
            s = WorldBounds(tmp).size;
            Object.DestroyImmediate(tmp);
            return sizeCache[prefab] = s;
        }

        /// <summary>Place a model so its base sits at pos. width &gt; 0 stretches it to that footprint.</summary>
        /// <summary>In the wedge straight ahead of the overlook that stays empty, so the valley and falls are in full view.</summary>
        bool InClearView(Vector3 pos, float radius = 0f)
        {
            float d = new Vector2(pos.x, pos.z).magnitude;
            if (pos.z < -2f - radius || d > clearViewDistance + radius) return false;
            return EdgeAngle(pos.x, pos.z, radius) < clearViewAngle;
        }

        /// <summary>Angle (deg) from straight ahead to the NEAREST edge of something of this radius (a tree's crown, not its trunk).</summary>
        static float EdgeAngle(float x, float z, float radius)
        {
            float d = Mathf.Max(0.01f, new Vector2(x, z).magnitude);
            float half = radius >= d ? 180f : Mathf.Asin(radius / d) * Mathf.Rad2Deg;
            float centre = Mathf.Abs(Mathf.Atan2(x, z) * Mathf.Rad2Deg);       // 0 ahead, 180 behind
            return centre - half;
        }

        GameObject Place(GameObject prefab, Transform parent, Vector3 pos, float height, float yaw, float width = 0f, bool isStatic = true, bool allowInView = false)
        {
            if (!allowInView && InClearView(pos, Mathf.Max(width, height * 0.5f) * 0.5f)) return null;   // keep the overlook's view open
            var size = SizeOf(prefab);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            float sy = size.y > 1e-3f ? height / size.y : 1f;
            float sxz = width > 0f ? width / Mathf.Max(1e-3f, Mathf.Max(size.x, size.z)) : sy;
            var own = prefab.transform.localRotation;          // e.g. -90° on X for models exported Z-up; overwriting it lays them on their side
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f) * own);
            go.transform.localScale = LocalScaleFor(own, sxz, sy);
            var b = WorldBounds(go);
            go.transform.position += Vector3.up * (pos.y - b.min.y);
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            FixFoliage(go);
            return go;
        }

        static Vector3 LocalScaleFor(Quaternion own, float sxz, float sy)
        {
            float Axis(Vector3 local) { var w = own * local; return Mathf.Abs(w.y) > 0.7f ? sy : sxz; }
            return new Vector3(Axis(Vector3.right), Axis(Vector3.up), Axis(Vector3.forward));
        }

        // ── materials: leaves alpha-clipped + double-sided, and anything not URP converted to URP Lit ──
        // Keyed by name + texture so models that share a material name share ONE fixed copy
        // (saving copies by name alone made later models delete earlier ones' materials -> magenta).
        readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();

        static bool NeedsCutout(Material m)
        {
            if (!m) return false;
            var tex = MainTex(m);
            if (!tex) return false;
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter ti && ti.DoesSourceTextureHaveAlpha()) return true;
            return HasAny(tex.name.ToLowerInvariant(), FoliageTexKeys);
        }

        /// <summary>The material's colour texture, whatever its shader calls it (no warning if it has none).</summary>
        static Texture MainTex(Material m)
        {
            if (!m) return null;
            foreach (var p in new[] { "_BaseMap", "_MainTex", "_BaseColorMap", "_base_color_texture", "_Albedo" })
                if (m.HasProperty(p) && m.GetTexture(p)) return m.GetTexture(p);
            if (!m.shader) return null;
            for (int i = 0; i < m.shader.GetPropertyCount(); i++)
            {
                string n = m.shader.GetPropertyName(i), l = n.ToLowerInvariant();
                if (m.shader.GetPropertyType(i) == ShaderPropertyType.Texture && !l.Contains("normal") && !l.Contains("bump") &&
                    (l.Contains("base") || l.Contains("color") || l.Contains("albedo") || l.Contains("diffuse") || l.Contains("main")) && m.GetTexture(n))
                    return m.GetTexture(n);
            }
            return null;
        }

        // Only URP's own shaders are trusted as-is. Shader graphs exported from other tools (e.g. Maya's
        // "ArnoldStandardSurface") report as supported but draw pink in URP, so they are converted too.
        static bool IsUrp(Material m) => m && m.shader && m.shader.isSupported && !ShaderUtil.ShaderHasError(m.shader) &&
            m.shader.name.StartsWith("Universal Render Pipeline");

        /// <summary>The material's main colour, whatever its shader calls it (_BaseColor, _Color, base_color...).</summary>
        static Color? MainColour(Material m)
        {
            if (!m || !m.shader) return null;
            foreach (var p in new[] { "_BaseColor", "_Color", "_base_color", "base_color", "_BaseColour", "_Albedo_Color" })
                if (m.HasProperty(p)) { try { return m.GetColor(p); } catch { } }
            for (int i = 0; i < m.shader.GetPropertyCount(); i++)
            {
                string n = m.shader.GetPropertyName(i), l = n.ToLowerInvariant();
                if (m.shader.GetPropertyType(i) == ShaderPropertyType.Color && (l.Contains("base") || l.Contains("color") || l.Contains("albedo") || l.Contains("diffuse")))
                    return m.GetColor(n);
            }
            return null;
        }

        Material FixMaterial(Material src)
        {
            if (!src) return src;
            bool cut = NeedsCutout(src), urp = IsUrp(src);
            if (!cut && urp) return src;
            var srcTex = MainTex(src);
            string key = $"{src.name}|{(srcTex ? srcTex.name : "none")}|{(cut ? "cut" : "opaque")}";
            if (matCache.TryGetValue(key, out var m)) return m;

            if (urp) m = new Material(src);
            else
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                if (srcTex) m.SetTexture("_BaseMap", srcTex);
                var col = MainColour(src);
                if (col.HasValue) m.SetColor("_BaseColor", col.Value);
                else if (!srcTex) m.SetColor("_BaseColor", new Color(0.45f, 0.43f, 0.40f));   // unknown shader, no texture: rock grey, not white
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

        static readonly string[] JungleKeys = { "palm", "big", "large", "tall", "jungle", "tropical", "giant", "twisted" };

        /// <summary>Random pick where some items are more likely (weight 3 = three times as likely).</summary>
        T Weighted<T>(List<T> list, Func<T, float> weight)
        {
            float sum = list.Sum(weight), r = Range(0f, sum);
            foreach (var x in list) { r -= weight(x); if (r <= 0f) return x; }
            return list[list.Count - 1];
        }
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
            if (InWater(x, z, 1f)) return false;
            return true;
        }

        /// <summary>True in a river (plus margin × width), a plunge pool, a sinkhole, or under a waterfall.</summary>
        static bool InWater(float x, float z, float margin)
        {
            var p = new Vector2(x, z);
            float rd = RiverDist(x, z, out int rv, out _);
            if (rv >= 0 && rd < Rivers[rv].w * (0.6f + margin * 0.7f)) return true;
            foreach (var f in AllFalls)
            {
                if (Vector2.Distance(p, f.pool) < f.poolR + 4f * margin) return true;
                if (SegDist(p, f.lip, f.pool, out _) < f.width * 0.7f + 3f) return true;
            }
            foreach (var pit in Pits)
                if (Vector2.Distance(p, new Vector2(pit.x, pit.y)) < pit.z + 5f) return true;
            return false;
        }

        // ── stamping: small plants and grass are merged into a few big meshes per 48 m cell ──
        // (thousands of separate objects are slow in VR; merged meshes draw in a handful of calls)
        class StampPart { public Mesh mesh; public int sub; public Material mat; public Matrix4x4 local; }
        class StampInfo { public List<StampPart> parts = new List<StampPart>(); public Vector3 size; public float minY; }
        readonly Dictionary<GameObject, StampInfo> stampInfo = new Dictionary<GameObject, StampInfo>();
        readonly Dictionary<(int, int, Material, bool), List<CombineInstance>> stampBuckets = new Dictionary<(int, int, Material, bool), List<CombineInstance>>();
        const float StampCell = 48f;

        StampInfo InfoFor(GameObject prefab)
        {
            if (stampInfo.TryGetValue(prefab, out var info)) return info;
            info = new StampInfo();
            // merging needs the mesh data readable (only this model's import setting changes)
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(prefab)) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
            var tmp = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            tmp.transform.SetPositionAndRotation(Vector3.zero, prefab.transform.localRotation);
            tmp.transform.localScale = Vector3.one;
            var b = WorldBounds(tmp);
            info.size = b.size; info.minY = b.min.y;
            var lod = tmp.GetComponentInChildren<LODGroup>();
            var allowed = lod != null && lod.GetLODs().Length > 0 ? new HashSet<Renderer>(lod.GetLODs()[0].renderers) : null;   // LOD0 only
            foreach (var mf in tmp.GetComponentsInChildren<MeshFilter>())
            {
                var mr = mf.GetComponent<MeshRenderer>();
                if (!mr || !mf.sharedMesh || (allowed != null && !allowed.Contains(mr))) continue;
                var mats = mr.sharedMaterials;
                for (int sub = 0; sub < mf.sharedMesh.subMeshCount; sub++)
                {
                    var mat = FixMaterial(mats.Length > 0 ? mats[Mathf.Min(sub, mats.Length - 1)] : null);
                    if (!mat) continue;
                    info.parts.Add(new StampPart { mesh = mf.sharedMesh, sub = sub, mat = mat, local = mf.transform.localToWorldMatrix });
                }
            }
            Object.DestroyImmediate(tmp);
            return stampInfo[prefab] = info;
        }

        /// <summary>Like Place, but merged into the cell's mesh instead of a separate object.</summary>
        void Stamp(GameObject prefab, Vector3 pos, float height, float yaw, float width = 0f, bool castShadows = true, bool allowInView = false)
        {
            if (!allowInView && InClearView(pos, Mathf.Max(width, height * 0.5f) * 0.5f)) return;
            var info = InfoFor(prefab);
            if (info.parts.Count == 0) { Place(prefab, stampFallback, pos, height, yaw, width, true, allowInView); return; }
            float sy = info.size.y > 1e-3f ? height / info.size.y : 1f;
            float sxz = width > 0f ? width / Mathf.Max(1e-3f, Mathf.Max(info.size.x, info.size.z)) : sy;
            var world = Matrix4x4.TRS(pos - Vector3.up * (info.minY * sy), Quaternion.Euler(0f, yaw, 0f), new Vector3(sxz, sy, sxz));
            int cx = Mathf.FloorToInt(pos.x / StampCell), cz = Mathf.FloorToInt(pos.z / StampCell);
            foreach (var part in info.parts)
            {
                var key = (cx, cz, part.mat, castShadows);
                if (!stampBuckets.TryGetValue(key, out var list)) stampBuckets[key] = list = new List<CombineInstance>();
                list.Add(new CombineInstance { mesh = part.mesh, subMeshIndex = part.sub, transform = world * part.local });
            }
        }

        Transform stampFallback, vegRoot;
        int stampMeshes;

        /// <summary>Build the merged meshes (saved under Generated/Meshes) and put them under parent.</summary>
        void FlushStamps(Transform parent)
        {
            Folder(Gen + "/Meshes");
            foreach (var kv in stampBuckets)
            {
                var all = kv.Value;
                int start = 0;
                while (start < all.Count)
                {
                    int verts = 0, end = start;
                    while (end < all.Count && (end == start || verts + all[end].mesh.vertexCount < 600000)) { verts += all[end].mesh.vertexCount; end++; }
                    var mesh = new Mesh { name = $"BTF_Stamp_{stampMeshes}", indexFormat = IndexFormat.UInt32 };
                    mesh.CombineMeshes(all.GetRange(start, end - start).ToArray(), true, true);
                    mesh.RecalculateBounds();
                    AssetDatabase.CreateAsset(mesh, $"{Gen}/Meshes/{mesh.name}.asset");
                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(parent, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = kv.Key.Item3;
                    mr.shadowCastingMode = kv.Key.Item4 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
                    stampMeshes++;
                    start = end;
                }
            }
            stampBuckets.Clear();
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

            // framing rocks: just outside the 2.39 frame's left and right edges, at the cliff top (optional)
            foreach (float side in foregroundFraming ? new[] { -1f, 1f } : new float[0])
            {
                float ang = 40f * Mathf.Deg2Rad, dist = 5.6f;
                float x = side * Mathf.Sin(ang) * dist, z = Mathf.Cos(ang) * dist;
                Place(Any(bySize.Take(Mathf.Max(1, bySize.Count / 2)).ToList()), parent,
                      new Vector3(x, Ground(x, z) - 0.4f, z), Range(0.9f, 1.2f), Range(0, 360), 0f, true, true);
                // a smaller companion stone, nearer, so the side reads as a group
                float x2 = side * Mathf.Sin(47f * Mathf.Deg2Rad) * 3.6f, z2 = Mathf.Cos(47f * Mathf.Deg2Rad) * 3.6f;
                Place(Any(bySize), parent, new Vector3(x2, Ground(x2, z2) - 0.2f, z2), Range(0.4f, 0.6f), Range(0, 360), 0f, true, true);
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
            // tumbled boulders around the plunge pools and the sinkhole rims
            foreach (var f in AllFalls)
                for (int i = 0; i < 12; i++)
                {
                    float a = Range(0f, Mathf.PI * 2f), d = f.poolR + Range(1f, 10f);
                    var q = f.pool + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
                    if (SegDist(q, f.lip, f.pool, out _) < f.width * 0.6f) continue;   // not in the falling water
                    float h = Range(2f, 6f);
                    Place(Any(useRocks), parent, new Vector3(q.x, Ground(q.x, q.y) - h * 0.3f, q.y), h, Range(0, 360));
                    placed++;
                }
            foreach (var pit in Pits)
                for (int i = 0; i < 7; i++)
                {
                    float a = Range(0f, Mathf.PI * 2f), d = pit.z + Range(4f, 9f);
                    float x = pit.x + Mathf.Cos(a) * d, z = pit.y + Mathf.Sin(a) * d;
                    float h = Range(1.2f, 3.5f);
                    Place(Any(useRocks), parent, new Vector3(x, Ground(x, z) - h * 0.3f, z), h, Range(0, 360));
                    placed++;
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
                if (LakeE(c.x, c.y) < 2f || Corridor(c.x, c.y) > 0.3f || Vector2.Distance(c, SpireXZ) < 120f || InWater(c.x, c.y, 2f) || BlocksView(c)) continue;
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
            vegRoot = parent; stampFallback = parent;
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
                    // groves on the valley floor (by the streams and the lake, and in front of the overlook), a few on the lower slopes
                    Vector2 c;
                    int zone = groves.Count % 6;
                    if (zone == 5) { float a = Range(0f, Mathf.PI * 2f); c = ValleyCentre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(460f, 600f); }
                    else if (zone >= 3) c = new Vector2(Range(-210f, 210f), Range(40f, 190f));      // between the overlook and the lake
                    else c = new Vector2(Range(-480f, 480f), Range(90f, 740f));
                    float r = Range(32f, 85f);
                    if (!OpenGround(c.x, c.y, 80f) || Ground(c.x, c.y) > 140f) continue;
                    if (zone != 5 && Ground(c.x, c.y) > Floor + 30f) continue;                 // valley floor only
                    if (c.y > 0f && ViewAngle(c.x, c.y) < 8f && c.y < 480f) continue;   // keep the centre of the shot (lake, spire) open
                    if (groves.Any(o => Vector2.Distance(o.c, c) < o.r + r + 25f)) continue;  // clearings between groves
                    if (AllFalls.Any(f => c.magnitude > 150f && SegDist(c, Vector2.zero, f.lip, out _) < r + 25f)) continue;   // keep the falls in view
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
                        float h = Mathf.Lerp(16f, 34f, centreness) * Range(0.85f, 1.15f);
                        h = Mathf.Min(h, MaxTop(p) - Ground(p.x, p.y) - 0.5f);                 // fit under the overlook's line of sight
                        if (h < 10f) continue;
                        Place(Any(fam), parent, new Vector3(p.x, Ground(p.x, p.y) - 0.3f, p.y), h, Range(0, 360));
                        nt++;
                    }
                }
                // a few lone trees in the meadows
                for (int i = 0; i < treeCount / 10 * 20 && nt < treeCount; i++)
                {
                    float x = Range(-500f, 500f), z = Range(120f, 800f);
                    if (!OpenGround(x, z, 80f) || ViewAngle(x, z) < 8f || Ground(x, z) > Floor + 25f || groves.Any(o => Vector2.Distance(o.c, new Vector2(x, z)) < o.r + 30f)) continue;
                    Place(Any(useTrees), parent, new Vector3(x, Ground(x, z) - 0.3f, z), Range(14f, 24f), Range(0, 360));
                    nt++;
                }
            }

            if (usePlants.Count > 0)
            {
                // the frame's bottom corners: ferns just inside them, plus a few beside the viewer
                foreach (var p in new[] { new Vector2(-1.9f, 3.3f), new Vector2(2.0f, 3.4f), new Vector2(-2.9f, 3.9f), new Vector2(3.0f, 3.8f),
                                          new Vector2(-3.4f, -1.5f), new Vector2(3.6f, -2.0f), new Vector2(-6f, 1.5f), new Vector2(6.5f, 1.0f) })
                {
                    bool corner = p.y > 3f;
                    if (corner && !foregroundFraming) continue;
                    Stamp(Any(usePlants), new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), corner ? Range(0.9f, 1.2f) : Range(1.2f, 1.7f), Range(0, 360), 0f, true, corner);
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
                        Stamp(Any(usePlants), new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), Range(2.0f, 4.5f), Range(0, 360));
                        np++;
                    }
                }
                // reeds and ferns along both river banks
                foreach (var rv in Rivers)
                    for (int k = 0; k < (int)(rv.len / 9f) && np < budget + 900; k++)
                    {
                        float t = Range(0f, 1f);
                        int i = Mathf.Min(rv.p.Length - 2, (int)(t * (rv.p.Length - 1)));
                        var dir = (rv.p[i + 1] - rv.p[i]).normalized;
                        var side = new Vector2(-dir.y, dir.x) * (rng.Next(2) == 0 ? -1f : 1f);
                        var c = Vector2.Lerp(rv.p[i], rv.p[i + 1], Range(0f, 1f)) + side * rv.w * Range(1.05f, 1.6f);
                        foreach (var q in Scatter(c, 4f, rng.Next(3, 7), 1.3f))
                        {
                            if (InWater(q.x, q.y, 0f) || Steepness(q.x, q.y) > 32f) continue;
                            Stamp(Any(usePlants), new Vector3(q.x, Ground(q.x, q.y) - 0.05f, q.y), Range(1.2f, 3.2f), Range(0, 360));
                            np++;
                        }
                    }
                // ferns hanging over the rims of the sinkholes
                foreach (var pit in Pits)
                    for (int k = 0; k < 26; k++)
                    {
                        float a = Range(0f, Mathf.PI * 2f), d = pit.z + Range(4.5f, 9f);
                        float x = pit.x + Mathf.Cos(a) * d, z = pit.y + Mathf.Sin(a) * d;
                        if (Steepness(x, z) > 34f) continue;
                        Stamp(Any(usePlants), new Vector3(x, Ground(x, z) - 0.05f, z), Range(1.5f, 3.5f), Range(0, 360));
                        np++;
                    }
                // clumps along the lake shore, around the valley-floor viewpoint, and a few beside you on the overlook
                var vpAxis = (SpireXZ - VP1XZ).normalized;
                for (int k = 0; k < 260 && np < budget; k++)
                {
                    Vector2 ctr;
                    if (k % 2 == 0)
                    {
                        float a = Range(0f, Mathf.PI * 2f), e = Range(1.45f, 1.9f);
                        ctr = LakeCentre + new Vector2(Mathf.Cos(a) * LakeRadii.x, Mathf.Sin(a) * LakeRadii.y) * Mathf.Sqrt(e);
                    }
                    else if (k % 4 == 1)
                    {
                        // ferns framing the valley-floor viewpoint: beside and behind it, not in front of the spire
                        float a = Range(35f, 160f) * (rng.Next(2) == 0 ? -1f : 1f) * Mathf.Deg2Rad, d = Range(6f, 28f);
                        var dir = new Vector2(vpAxis.x * Mathf.Cos(a) - vpAxis.y * Mathf.Sin(a), vpAxis.x * Mathf.Sin(a) + vpAxis.y * Mathf.Cos(a));
                        ctr = VP1XZ + dir * d;
                    }
                    else if (k % 8 == 3)
                    {
                        ctr = new Vector2(Range(-60f, 60f), Range(-40f, 3f));
                        if (ctr.y > -4f && ViewAngle(ctr.x, ctr.y) < 55f) continue;     // nothing in front of the viewer except the corner ferns
                    }
                    else continue;
                    foreach (var p in Scatter(ctr, 7f, rng.Next(4, 9), 1.6f))
                    {
                        if (np >= budget) break;
                        if (LakeE(p.x, p.y) < 1.3f || Steepness(p.x, p.y) > 30f || p.sqrMagnitude < 9f) continue;
                        Stamp(Any(usePlants), new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), Range(1.0f, 2.4f), Range(0, 360));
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
                        // a river bank
                        var rv = Rivers[rng.Next(Rivers.Length)];
                        int si = rng.Next(rv.p.Length - 1);
                        var dir = (rv.p[si + 1] - rv.p[si]).normalized;
                        ctr = rv.p[si] + new Vector2(-dir.y, dir.x) * (rng.Next(2) == 0 ? -1f : 1f) * rv.w * Range(1.4f, 2.4f);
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
                    else if (groves.Count > 0)
                    {
                        var (gc, gr) = Any(groves);                                    // clustered at grove edges, not scattered
                        float a = Range(0f, Mathf.PI * 2f);
                        ctr = gc + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * gr * Range(0.9f, 1.3f);
                    }
                    else continue;
                    foreach (var p in Scatter(ctr, Range(4f, 10f), rng.Next(6, 14), 1.1f))
                    {
                        if (ng >= groundCount) break;
                        if (LakeE(p.x, p.y) < 1.3f || Steepness(p.x, p.y) > 30f || p.sqrMagnitude < 4f) continue;
                        Stamp(Any(useGrass), new Vector3(p.x, Ground(p.x, p.y) - 0.03f, p.y), Range(0.5f, 1.1f), Range(0, 360), 0f, false);
                        ng++;
                    }
                }

            if (useTrees.Count == 0) log.Add("No tree models selected (looked for: " + string.Join(", ", TreeKeys) + ").");
            log.Add($"Vegetation: {nt} trees in {groves.Count} groves, {np} ferns/plants, {ng} grass tufts.");
        }

        // ── swaying grass: Unity terrain detail grass (real blades that wave in the wind; you walk straight through it) ──
        static float Hash(int i) { uint h = (uint)i * 2654435761u; h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; return (h & 0xFFFFFF) / 16777215f; }

        static Color BladesPixel(float u, float v)
        {
            Color c = new Color(0f, 0f, 0f, 0f);
            for (int i = 0; i < 46; i++)
            {
                float x0 = 0.04f + 0.92f * Hash(i * 7 + 1), h = 0.5f + 0.5f * Hash(i * 7 + 2), lean = (Hash(i * 7 + 3) - 0.5f) * 0.5f;
                float w0 = 0.018f + 0.022f * Hash(i * 7 + 4);
                if (v > h) continue;
                float t = v / h, cx = x0 + lean * t * t, hw = w0 * (1f - t * 0.95f);
                if (Mathf.Abs(u - cx) > hw) continue;
                float shade = 0.85f + 0.3f * Hash(i * 7 + 5);
                var dark = new Color(0.22f, 0.36f, 0.10f); var light = new Color(0.58f, 0.76f, 0.30f);
                c = Color.Lerp(dark, light, t) * shade;
                c.a = 1f;
            }
            return c;
        }

        // tileable value noise, for the generated grass ground
        static float PNoise(float u, float v, int freq, int seed)
        {
            float x = u * freq, y = v * freq;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            float H(int a, int b) => Hash(((a % freq + freq) % freq) * 7919 + ((b % freq + freq) % freq) * 104729 + seed * 1299709);
            float sx = fx * fx * (3f - 2f * fx), sy = fy * fy * (3f - 2f * fy);
            return Mathf.Lerp(Mathf.Lerp(H(x0, y0), H(x0 + 1, y0), sx), Mathf.Lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), sx), sy);
        }

        static Color GrassGroundPixel(float u, float v)
        {
            float n = 0.5f * PNoise(u, v, 4, 1) + 0.3f * PNoise(u, v, 16, 2) + 0.2f * PNoise(u, v, 64, 3);
            float speck = PNoise(u, v, 128, 4);
            var c = Color.Lerp(new Color(0.20f, 0.31f, 0.10f), new Color(0.36f, 0.46f, 0.17f), n);
            if (speck > 0.8f) c = Color.Lerp(c, new Color(0.42f, 0.38f, 0.22f), (speck - 0.8f) * 3f);   // a few dry bits
            c.a = 1f;
            return c;
        }

        void BuildDetailGrass(TerrainData td)
        {
            var blades = MakeTexture("BTF_GrassBlades", 256, BladesPixel, false, true);
            if (!blades) return;
            const int dr = 1024;
            td.SetDetailResolution(dr, 32);
            td.detailPrototypes = new[]
            {
                new DetailPrototype { prototypeTexture = blades, renderMode = DetailRenderMode.Grass, usePrototypeMesh = false,
                                      minWidth = 0.6f, maxWidth = 1.2f, minHeight = 0.45f, maxHeight = 1.1f, noiseSpread = 0.3f,
                                      healthyColor = new Color(0.92f, 1f, 0.85f), dryColor = new Color(0.95f, 0.9f, 0.68f) },
                new DetailPrototype { prototypeTexture = blades, renderMode = DetailRenderMode.Grass, usePrototypeMesh = false,
                                      minWidth = 0.8f, maxWidth = 1.5f, minHeight = 1.4f, maxHeight = 2.6f, noiseSpread = 0.4f,
                                      healthyColor = new Color(0.9f, 1f, 0.8f), dryColor = new Color(0.98f, 0.92f, 0.65f) },
            };
            td.wavingGrassStrength = 0.4f; td.wavingGrassAmount = 0.5f; td.wavingGrassSpeed = 0.45f;
            td.wavingGrassTint = new Color(0.85f, 0.9f, 0.75f);

            var low = new int[dr, dr]; var tall = new int[dr, dr];
            int total = 0;
            for (int zi = 0; zi < dr; zi++)
            {
                float nz = (zi + 0.5f) / dr, z = TerrainOrigin.z + nz * TerrainSize.z;
                for (int xi = 0; xi < dr; xi++)
                {
                    float nx = (xi + 0.5f) / dr, x = TerrainOrigin.x + nx * TerrainSize.x;
                    float h = Height(x, z);
                    if (h > 300f || LakeE(x, z) < 1.25f) continue;                       // everywhere but bare peaks and water
                    float steep = td.GetSteepness(nx, nz);
                    if (steep > 34f || InWater(x, z, 0.3f)) continue;
                    var p = new Vector2(x, z);
                    if (p.sqrMagnitude < 16f || (z > -3f && ViewAngle(x, z) < Mathf.Max(35f, clearViewAngle) && p.magnitude < Mathf.Min(12f, clearViewDistance))) continue;   // keep the frame's bottom edge clean
                    float cover = Smooth(34f, 18f, steep) * (0.55f + 0.45f * Mathf.PerlinNoise(x * 0.03f + 5f, z * 0.03f + 9f));
                    var field = GrassFields.FirstOrDefault(g => Vector2.Distance(p, new Vector2(g.x, g.y)) < g.z);
                    if (field.z > 0f)
                    {
                        float edge = Smooth(field.z, field.z * 0.6f, Vector2.Distance(p, new Vector2(field.x, field.y)));
                        tall[zi, xi] = Mathf.RoundToInt(10f * edge * cover + 2f);
                        low[zi, xi] = Mathf.RoundToInt(4f * cover);
                    }
                    else low[zi, xi] = Mathf.RoundToInt(10f * cover * Mathf.Lerp(1f, 0.35f, Smooth(80f, 300f, h)));   // thinner high up
                    total += low[zi, xi] + tall[zi, xi];
                }
            }
            td.SetDetailLayer(0, 0, 0, low);
            td.SetDetailLayer(0, 0, 1, tall);
            log.Add($"Swaying grass: about {total / 1000}k blades clumps (terrain detail grass, drawn within {grassDistance:0} m, waves in the wind).");
        }

        // ───────────────────────── water: falls, rivers, pools ─────────────────────────
        readonly List<(Vector3 pos, float minD, float maxD, float vol, float pitch, string name)> waterSounds =
            new List<(Vector3, float, float, float, float, string)>();
        Texture2D waterNormal, softDot, streaks;
        Material mistMat;

        Texture2D MakeTexture(string name, int size, Func<float, float, Color> f, bool normalMap, bool readable = false)
        {
            Folder(Gen + "/Textures");
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) px[y * size + x] = f(x / (float)size, y / (float)size);
            tex.SetPixels(px);
            tex.Apply();
            string path = $"{Gen}/Textures/{name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti)
            {
                ti.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.alphaIsTransparency = !normalMap;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.isReadable = readable;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // seamless ripples: a sum of waves that all repeat across the tile
        static readonly Vector4[] Waves =
        {
            new Vector4(3, 1, 1f, 0.3f), new Vector4(1, 4, 0.8f, 1.7f), new Vector4(-2, 3, 0.6f, 2.2f), new Vector4(5, -2, 0.4f, 0.9f),
            new Vector4(7, 5, 0.25f, 4.1f), new Vector4(-9, 4, 0.18f, 3.3f), new Vector4(11, -7, 0.12f, 5.0f),
        };

        static Color WaterNormalPixel(float u, float v)
        {
            float du = 0f, dv = 0f;
            foreach (var w in Waves)
            {
                float c = Mathf.Cos(2f * Mathf.PI * (w.x * u + w.y * v) + w.w) * w.z * 2f * Mathf.PI;
                du += c * w.x; dv += c * w.y;
            }
            var n = new Vector3(-0.022f * du, -0.022f * dv, 1f).normalized;
            return new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
        }

        static Color SoftDotPixel(float u, float v)
        {
            float d = Mathf.Clamp01(Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f);
            float a = (1f - d) * (1f - d);
            return new Color(1f, 1f, 1f, a);
        }

        static Color StreakPixel(float u, float v)
        {
            float s = 0f;
            foreach (var (k, ph, wgt) in new[] { (5, 0.4f, 0.35f), (11, 2.1f, 0.3f), (19, 4.4f, 0.2f), (37, 1.2f, 0.15f) })
                s += wgt * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * k * u + ph + 0.8f * Mathf.Sin(2f * Mathf.PI * v + k)));
            float along = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * (2f * v + 0.3f * Mathf.Sin(2f * Mathf.PI * 3f * u)));
            float a = Mathf.Clamp01(0.25f + 0.9f * s * along);
            float edge = Smooth(0f, 0.12f, u) * Smooth(1f, 0.88f, u);   // soft sides
            return new Color(1f, 1f, 1f, a * edge);
        }

        static void Transparent(Material m)
        {
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", 5f); m.SetFloat("_DstBlend", 10f);           // SrcAlpha, OneMinusSrcAlpha
            m.SetFloat("_SrcBlendAlpha", 1f); m.SetFloat("_DstBlendAlpha", 10f);
            m.SetFloat("_ZWrite", 0f); m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        Material SaveMat(Material m)
        {
            Folder(Gen + "/Materials");
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{Gen}/Materials/{m.name}.mat"));
            return m;
        }

        Material WaterMaterial(string name, Color c, Vector2 tiling, float bump)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            Transparent(m);
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", 0.94f); m.SetFloat("_Metallic", 0f);
            if (waterNormal) { m.SetTexture("_BumpMap", waterNormal); m.SetFloat("_BumpScale", bump); m.EnableKeyword("_NORMALMAP"); }
            m.SetTextureScale("_BaseMap", tiling);
            return SaveMat(m);
        }

        Material SpriteMaterial(string name, Texture2D tex, Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = name };
            Transparent(m);
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", c);
            return SaveMat(m);
        }

        GameObject MeshObject(string name, Transform parent, Vector3[] verts, Vector2[] uv, int[] tris, Vector3 normal, Material mat)
        {
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts; mesh.uv = uv; mesh.triangles = tris;
            mesh.normals = Enumerable.Repeat(normal, verts.Length).ToArray();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            Folder(Gen + "/Meshes");
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{Gen}/Meshes/{name}.asset"));
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        /// <summary>A strip between two rails of points (rivers, waterfall sheets). v runs along the strip.</summary>
        GameObject Strip(string name, Transform parent, List<Vector3> left, List<Vector3> right, List<float> v, Vector3 normal, Material mat)
        {
            int n = left.Count;
            var verts = new Vector3[n * 2]; var uv = new Vector2[n * 2]; var tris = new int[(n - 1) * 6];
            for (int i = 0; i < n; i++)
            {
                verts[2 * i] = left[i]; verts[2 * i + 1] = right[i];
                uv[2 * i] = new Vector2(0f, v[i]); uv[2 * i + 1] = new Vector2(1f, v[i]);
            }
            for (int i = 0; i < n - 1; i++)
            {
                int a = 2 * i, t = 6 * i;
                tris[t] = a; tris[t + 1] = a + 2; tris[t + 2] = a + 1;
                tris[t + 3] = a + 1; tris[t + 4] = a + 2; tris[t + 5] = a + 3;
            }
            return MeshObject(name, parent, verts, uv, tris, normal, mat);
        }

        /// <summary>A flat disc of water; UVs from world position so ripples keep their size.</summary>
        GameObject Disc(string name, Transform parent, Vector3 centre, float radius, Material mat)
        {
            const int seg = 40;
            var verts = new Vector3[seg + 1]; var uv = new Vector2[seg + 1]; var tris = new int[seg * 3];
            verts[0] = centre; uv[0] = new Vector2(centre.x, centre.z) / 14f;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                verts[i + 1] = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
                uv[i + 1] = new Vector2(verts[i + 1].x, verts[i + 1].z) / 14f;
                tris[3 * i] = 0; tris[3 * i + 1] = 1 + (i + 1) % seg; tris[3 * i + 2] = 1 + i;
            }
            return MeshObject(name, parent, verts, uv, tris, Vector3.up, mat);
        }

        static Gradient Fade(float peak)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peak, 0.2f), new GradientAlphaKey(peak, 0.65f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        /// <summary>A looping particle effect (spray, mist, pollen) with sensible defaults.</summary>
        ParticleSystem Particles(string name, Transform parent, Vector3 pos, Quaternion rot, Material mat,
                                 Vector2 life, Vector2 speed, Vector2 size, Color colour, float rate, int max,
                                 float gravity, ParticleSystemShapeType shape, Vector3 boxOrRadius, float coneAngle,
                                 float grow, float noise)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, rot);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.prewarm = true; main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(colour.r, colour.g, colour.b, 1f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.gravityModifier = gravity;
            var em = ps.emission; em.rateOverTime = rate;
            var sh = ps.shape;
            sh.shapeType = shape;
            if (shape == ParticleSystemShapeType.Box) sh.scale = boxOrRadius;
            else { sh.radius = boxOrRadius.x; sh.angle = coneAngle; }
            var col = ps.colorOverLifetime; col.enabled = true; col.color = new ParticleSystem.MinMaxGradient(Fade(colour.a));
            if (Mathf.Abs(grow - 1f) > 0.01f)
            {
                var sol = ps.sizeOverLifetime; sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f / Mathf.Sqrt(grow), 1f, Mathf.Sqrt(grow)));
            }
            if (noise > 0f) { var nz = ps.noise; nz.enabled = true; nz.strength = noise; nz.frequency = 0.15f; }
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.maxParticleSize = 3f;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        /// <summary>Where the cliff top actually ends along the fall's direction (the noise moves it a few metres).</summary>
        Vector3 FindLip(Falls f)
        {
            var back = f.lip - f.n * 12f;
            float top = Ground(back.x, back.y);
            var q = back;
            for (int i = 0; i < 80; i++)
            {
                var next = q + f.n * 0.5f;
                if (Ground(next.x, next.y) < top - 2.5f) break;
                q = next;
            }
            return new Vector3(q.x, Ground(q.x, q.y) + 0.6f, q.y);
        }

        void BuildWater(Transform root, GameObject blockout)
        {
            var parent = new GameObject("Water").transform; parent.SetParent(root, false);
            waterNormal = MakeTexture("BTF_WaterNormal", 256, WaterNormalPixel, true);
            softDot = MakeTexture("BTF_SoftDot", 64, SoftDotPixel, false);
            streaks = MakeTexture("BTF_FallStreaks", 128, StreakPixel, false);

            var riverMat = WaterMaterial("BTF_River", new Color(0.20f, 0.34f, 0.31f, 0.82f), Vector2.one, 0.7f);
            var poolMat = WaterMaterial("BTF_Pool", new Color(0.15f, 0.31f, 0.30f, 0.86f), Vector2.one, 0.5f);
            var fallMat = SpriteMaterial("BTF_FallSheet", streaks, new Color(0.86f, 0.93f, 0.97f, 0.9f));
            mistMat = SpriteMaterial("BTF_Mist", softDot, Color.white);

            // rivers: the surface sits a little under the lower bank and never runs uphill
            for (int k = 0; k < Rivers.Length; k++)
            {
                var rv = Rivers[k];
                var left = new List<Vector3>(); var right = new List<Vector3>(); var vs = new List<float>();
                float prevY = float.MaxValue, half = rv.w * 0.95f;
                for (float s = 0f; s <= rv.len; s += 3f)
                {
                    int i = 0;
                    while (i < rv.cum.Length - 2 && rv.cum[i + 1] < s) i++;
                    float seg = Mathf.Max(1e-3f, rv.cum[i + 1] - rv.cum[i]);
                    var c = Vector2.Lerp(rv.p[i], rv.p[i + 1], (s - rv.cum[i]) / seg);
                    var dir = (rv.p[i + 1] - rv.p[i]).normalized;
                    var side = new Vector2(-dir.y, dir.x);
                    var bl = c + side * rv.w * 1.8f; var br = c - side * rv.w * 1.8f;
                    float y = Mathf.Min(rv.Level(s / rv.len), Mathf.Min(Ground(bl.x, bl.y), Ground(br.x, br.y)) - 0.25f);
                    y = Mathf.Min(y, prevY); prevY = y;
                    left.Add(new Vector3(c.x + side.x * half, y, c.y + side.y * half));
                    right.Add(new Vector3(c.x - side.x * half, y, c.y - side.y * half));
                    vs.Add(s / (2f * half));
                    if (Mathf.Repeat(s, 120f) < 3f && s > 30f)
                        waterSounds.Add((new Vector3(c.x, y + 1f, c.y), 12f, 140f, 0.35f, 1.12f, $"Water_River{k}"));
                }
                var go = Strip($"River_{k}", parent, left, right, vs, Vector3.up, riverMat);
                go.AddComponent<TextureScroll>().speed = new Vector2(0f, -0.22f);
            }

            // plunge pools under the falls, and the two flooded sinkholes
            var poolY = new float[AllFalls.Length];
            for (int fi = 0; fi < AllFalls.Length; fi++)
            {
                var f = AllFalls[fi];
                // just under the lowest ground around the rim, so the water's edge never floats in the air
                float y = f.level;
                for (int i = 0; i < 24; i++)
                {
                    float a = i * Mathf.PI / 12f;
                    y = Mathf.Min(y, Ground(f.pool.x + Mathf.Cos(a) * (f.poolR + 5f), f.pool.y + Mathf.Sin(a) * (f.poolR + 5f)) - 0.2f);
                }
                poolY[fi] = y;
                Disc("Plunge_Pool", parent, new Vector3(f.pool.x, y, f.pool.y), f.poolR + 5f, poolMat).AddComponent<TextureScroll>().speed = new Vector2(0.03f, 0.05f);
            }
            for (int i = 0; i < Pits.Length; i++)
                if (PitHasWater(i))
                    Disc("Sinkhole_Water", parent, new Vector3(Pits[i].x, Ground(Pits[i].x, Pits[i].y) + 4f, Pits[i].y), Pits[i].z * 0.85f, poolMat);

            // the falls: two sheets of falling water, spray, rising mist, splash foam, and their roar
            for (int k = 0; k < AllFalls.Length; k++)
            {
                var f = AllFalls[k];
                var lip = FindLip(f);
                var n3 = new Vector3(f.n.x, 0f, f.n.y); var a3 = new Vector3(f.along.x, 0f, f.along.y);
                float drop = Mathf.Max(5f, lip.y - poolY[k]), T = Mathf.Sqrt(2f * drop / 9.81f);
                var fall = new GameObject($"Waterfall_{k}").transform; fall.SetParent(parent, false);
                for (int layer = 0; layer < 2; layer++)
                {
                    var left = new List<Vector3>(); var right = new List<Vector3>(); var vs = new List<float>();
                    float arc = 0f; Vector3 prev = lip;
                    const int rows = 32;
                    for (int i = 0; i < rows; i++)
                    {
                        float tt = T * i / (rows - 1), frac = i / (rows - 1f);
                        var c = lip + n3 * (7f * tt + layer * 0.9f) + Vector3.down * Mathf.Min(drop, 4.905f * tt * tt);
                        float w = f.width * (layer == 0 ? 1f : 0.75f) * (0.85f + 0.5f * frac);
                        arc += Vector3.Distance(prev, c); prev = c;
                        left.Add(c - a3 * w * 0.5f); right.Add(c + a3 * w * 0.5f);
                        vs.Add(arc / (f.width * 1.6f));
                    }
                    var sheet = Strip(layer == 0 ? "Sheet" : "Sheet_Front", fall, left, right, vs, n3, fallMat);
                    sheet.AddComponent<TextureScroll>().speed = new Vector2(layer * 0.37f, layer == 0 ? -0.9f : -1.35f);
                }
                var poolPos = new Vector3(f.pool.x, poolY[k], f.pool.y);
                Particles("Spray", fall, lip, Quaternion.LookRotation(n3), mistMat, new Vector2(T * 0.8f, T), new Vector2(6f, 8f),
                          new Vector2(1.5f, 4f), new Color(1f, 1f, 1f, 0.28f), 30f + f.width * 3f, 700, 1f,
                          ParticleSystemShapeType.Box, new Vector3(f.width, 0.5f, 0.5f), 0f, 1.6f, 0f);
                Particles("Mist", fall, poolPos, Quaternion.Euler(-90f, 0f, 0f), mistMat, new Vector2(5f, 9f), new Vector2(2f, 5f),
                          new Vector2(10f, 22f), new Color(0.95f, 0.97f, 1f, 0.2f), 8f + f.width, 220, -0.03f,
                          ParticleSystemShapeType.Cone, new Vector3(f.poolR * 0.5f, 0f, 0f), 60f, 2.2f, 0.6f);
                Particles("Splash", fall, poolPos, Quaternion.Euler(-90f, 0f, 0f), mistMat, new Vector2(1.5f, 3f), new Vector2(2f, 5f),
                          new Vector2(2f, 5f), new Color(1f, 1f, 1f, 0.45f), 25f, 200, 0.4f,
                          ParticleSystemShapeType.Cone, new Vector3(f.width * 0.4f, 0f, 0f), 70f, 1.5f, 0f);
                waterSounds.Add((poolPos + Vector3.up * 4f, 45f, 700f + drop * 3f, 0.9f, 1f + 0.05f * (k - 1), $"Water_Falls{k}"));
            }

            // the lake: real water instead of the blockout's flat colour
            var lake = blockout ? blockout.transform.Find("Lake") : null;
            var lr = lake ? lake.GetComponent<Renderer>() : null;
            if (lr)
            {
                Undo.RecordObject(lr, "Lake water");
                lr.sharedMaterial = WaterMaterial("BTF_Lake", new Color(0.16f, 0.29f, 0.30f, 0.9f), new Vector2(18f, 12f), 0.45f);
                if (!lake.GetComponent<TextureScroll>()) lake.gameObject.AddComponent<TextureScroll>().speed = new Vector2(0.004f, 0.006f);
            }
            log.Add($"Water: {AllFalls.Length} waterfalls (spray, mist, splash), {Rivers.Length} rivers to the lake, {AllFalls.Length} plunge pools, " +
                    $"{Enumerable.Range(0, Pits.Length).Count(PitHasWater)} flooded sinkholes{(lr ? ", lake surface" : "")}.");
        }

        // ───────────────────────── jungle and tall grass ─────────────────────────
        // tall-grass fields: x, z, radius ("don't go into the long grass")
        static readonly Vector3[] GrassFields =
        {
            new Vector3(175f, 265f, 48f), new Vector3(-235f, 215f, 40f), new Vector3(120f, 130f, 30f),
            new Vector3(-120f, 120f, 28f), new Vector3(380f, 560f, 45f), new Vector3(-60f, 470f, 35f),
        };

        static bool InField(Vector2 p, float pad) => GrassFields.Any(g => Vector2.Distance(p, new Vector2(g.x, g.y)) < g.z + pad);

        /// <summary>
        /// True if something whose top is at topY rises into the overlook's line of sight. The eye is at 1.7 m and the
        /// view drops about 4° to the far valley, so a tree on the valley floor (40 m below) is seen from above, not through.
        /// </summary>
        static bool AboveSightline(Vector2 p, float topY) => topY > 1.7f - 0.07f * p.magnitude - 3f;

        /// <summary>
        /// The highest a tree's top may reach here without blocking a composed view: the overlook's line of sight
        /// (the lake's near shore in the middle of the shot, the herd crossing, the far valley and falls), and VP1's view of the spire.
        /// float.NegativeInfinity = nothing tall may stand here.
        /// </summary>
        static float MaxTop(Vector2 p)
        {
            float d = p.magnitude, max = float.PositiveInfinity;
            if (p.y > -3f && ViewAngle(p.x, p.y) < 50f && d < 300f) max = Mathf.Min(max, 1.7f - 0.07f * d - 3f);
            if (p.y > 0f && ViewAngle(p.x, p.y) < 8f && p.y < 480f)
            {
                if (p.y < 190f) max = Mathf.Min(max, 1.7f - 0.22f * d - 2f);   // short enough to see the lake over it
                else return float.NegativeInfinity;                              // the lake and spire themselves stay open
            }
            foreach (var f in AllFalls)
                if (d > 150f && SegDist(p, Vector2.zero, f.lip, out _) < 30f) max = Mathf.Min(max, 1.7f - 0.07f * d - 3f);
            // the herd crossing below the spire (path about 310-365 m out, 20-25 deg either side): keep it in view, legs and all
            if (p.y > 0f && p.y < 330f && ViewAngle(p.x, p.y) < 30f)
                max = Mathf.Min(max, 1.7f - (1.7f - Floor) / 350f * d + 1f);
            var toSpire = SpireXZ - VP1XZ; var toP = p - VP1XZ;
            if (toP.magnitude < 28f) return float.NegativeInfinity;
            if (toP.magnitude < 260f && Vector2.Angle(toSpire, toP) < 20f) return float.NegativeInfinity;
            return max;
        }

        /// <summary>Would a tree here (top at topY) block the composed views (the Director's frame, VP1's view of the spire, the falls)?</summary>
        static bool BlocksView(Vector2 p, float topY = float.MaxValue) => topY > MaxTop(p);

        void BuildJungle(Transform root)
        {
            var parent = new GameObject("Jungle").transform; parent.SetParent(root, false);
            var useTrees = Use(trees);
            var usePlants = Use(plants);
            var useGrass = Use(grass);
            var broad = useTrees.Where(t => !HasAny(t.name.ToLowerInvariant(), new[] { "pine", "fir", "spruce", "conifer" })).ToList();
            if (broad.Count == 0) broad = useTrees;
            int nt = 0, nu = 0, ng = 0;

            if (broad.Count > 0 && jungleCount > 0)
            {
                var grid = new Dictionary<(int, int), List<Vector2>>();
                bool Free(Vector2 p, float gap)
                {
                    int cx = Mathf.FloorToInt(p.x / 16f), cz = Mathf.FloorToInt(p.y / 16f);
                    for (int i = -1; i <= 1; i++)
                        for (int j = -1; j <= 1; j++)
                            if (grid.TryGetValue((cx + i, cz + j), out var l) && l.Any(q => (q - p).sqrMagnitude < gap * gap)) return false;
                    return true;
                }
                void Tree(Vector2 p, float h, float gap, bool allowHigh = false)
                {
                    if (!Free(p, gap) || !OpenGround(p.x, p.y, 75f) || InField(p, 3f)) return;
                    float g = Ground(p.x, p.y), top = g + h;
                    if (!allowHigh && g > Floor + 35f) return;                            // on the valley floor, by the streams
                    if (g > 150f || BlocksView(p, top)) return;
                    float crown = h * 0.28f;                                              // crown radius (trees are 0.38-0.55 × height wide)
                    if (p.magnitude < 320f && EdgeAngle(p.x, p.y, crown) < Mathf.Max(clearViewAngle, 50f) && AboveSightline(p, top)) return;   // its crown would hang across the view
                    int cx = Mathf.FloorToInt(p.x / 16f), cz = Mathf.FloorToInt(p.y / 16f);
                    if (!grid.TryGetValue((cx, cz), out var l)) grid[(cx, cz)] = l = new List<Vector2>();
                    l.Add(p);
                    Place(Weighted(broad, m => HasAny(m.name.ToLowerInvariant(), JungleKeys) ? 3f : 1f), parent,
                          new Vector3(p.x, Ground(p.x, p.y) - 0.5f, p.y), h, Range(0, 360), h * Range(0.38f, 0.55f));
                    nt++;
                    // giant ferns around the trunk
                    if (usePlants.Count > 0)
                        for (int u = rng.Next(2, 5); u > 0; u--)
                        {
                            float a = Range(0f, Mathf.PI * 2f), r = Range(3f, 9f);
                            float x = p.x + Mathf.Cos(a) * r, z = p.y + Mathf.Sin(a) * r;
                            if (InWater(x, z, 0f) || Steepness(x, z) > 32f) continue;
                            Stamp(Any(usePlants), new Vector3(x, Ground(x, z) - 0.05f, z), Range(2.5f, 6f), Range(0, 360));
                            nu++;
                        }
                }
                float H(float lo, float hi) => rng.Next(4) == 0 ? Range(12f, 20f) : Range(lo, hi);   // a quarter are understory trees

                int budget(float share) => Mathf.RoundToInt(jungleCount * share);
                // 1. a few giants beside the overlook, for the moment you turn your head (not a forest behind you)
                for (int i = 0, want = budget(0.08f), start = nt; i < want * 30 && nt - start < want; i++)
                {
                    float a = Range(60f, 115f) * (rng.Next(2) == 0 ? -1f : 1f) * Mathf.Deg2Rad;
                    float d = 12f + 110f * Mathf.Pow((float)rng.NextDouble(), 1.3f);
                    Tree(new Vector2(Mathf.Sin(a) * d, Mathf.Cos(a) * d), Mathf.Lerp(52f, 34f, d / 120f) * Range(0.9f, 1.1f), 12f + d * 0.05f, true);
                }
                // 6. the valley floor between the overlook and the lake: a dense canopy you look down onto from the overlook,
                //    and the middle of the summit view. Each tree is sized to stay under the overlook's line of sight.
                for (int i = 0, want = budget(0.24f), start = nt; i < want * 60 && nt - start < want; i++)
                {
                    var q = rng.Next(5) == 0 ? new Vector2(Range(-300f, 300f), Range(30f, 330f))      // a fifth spread wider
                                             : new Vector2(Range(-210f, 210f), Range(25f, 195f));
                    float room = MaxTop(q) - Ground(q.x, q.y) - 0.5f;
                    float h = Mathf.Min(Range(18f, 34f), room);
                    if (h >= 12f) Tree(q, h, 8f);
                }
                // 7. the valley-floor viewpoint: trees flanking its view of the spire
                {
                    var axis = (SpireXZ - VP1XZ).normalized;
                    for (int i = 0, want = budget(0.06f), start = nt; i < want * 40 && nt - start < want; i++)
                    {
                        float a = Range(25f, 85f) * (rng.Next(2) == 0 ? -1f : 1f) * Mathf.Deg2Rad, d = Range(30f, 110f);
                        var dir = new Vector2(axis.x * Mathf.Cos(a) - axis.y * Mathf.Sin(a), axis.x * Mathf.Sin(a) + axis.y * Mathf.Cos(a));
                        Tree(VP1XZ + dir * d, H(20f, 36f), 9f);
                    }
                }
                // 2-3. jungles on the west and east sides of the valley
                foreach (var (c, r, share) in new[] { (new Vector2(-330f, 330f), 170f, 0.2f), (new Vector2(360f, 470f), 150f, 0.17f) })
                    for (int i = 0, want = budget(share), start = nt; i < want * 30 && nt - start < want; i++)
                    {
                        float a = Range(0f, Mathf.PI * 2f), d = r * Mathf.Sqrt((float)rng.NextDouble());
                        Tree(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d, H(30f, 52f), 11f);
                    }
                // 4. gallery forest along the rivers
                for (int i = 0, want = budget(0.15f), start = nt; i < want * 30 && nt - start < want; i++)
                {
                    var rv = Rivers[rng.Next(Rivers.Length)];
                    int s = rng.Next(rv.p.Length - 1);
                    var dir = (rv.p[s + 1] - rv.p[s]).normalized;
                    var side = new Vector2(-dir.y, dir.x) * (rng.Next(2) == 0 ? -1f : 1f);
                    Tree(rv.p[s] + side * (rv.w * 1.7f + Range(3f, 20f)), H(26f, 45f), 9f);
                }
                // 5. lush ground around the plunge pools
                for (int i = 0, want = budget(0.1f), start = nt; i < want * 30 && nt - start < want; i++)
                {
                    var f = AllFalls[rng.Next(AllFalls.Length)];
                    float a = Range(0f, Mathf.PI * 2f), d = Range(f.poolR + 8f, 70f);
                    Tree(f.pool + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d, H(28f, 46f), 9f);
                }
            }
            else if (jungleCount > 0) log.Add("Jungle skipped: no tree models selected.");

            // tall grass, head-high, in fields (a jittered grid, so it stays dense without piling up)
            var tallModels = useGrass.Where(m => HasAny(m.name.ToLowerInvariant(), new[] { "tall", "wispy", "long" })).ToList();
            var tall = tallModels.Count > 0 ? tallModels : useGrass.Count > 0 ? useGrass : usePlants;
            if (tall.Count > 0 && tallGrassCount > 0)
            {
                float area = GrassFields.Sum(g => Mathf.PI * g.z * g.z);
                float sp = Mathf.Sqrt(area / tallGrassCount);
                foreach (var g in GrassFields)
                    for (float gx = -g.z; gx <= g.z; gx += sp)
                        for (float gz = -g.z; gz <= g.z; gz += sp)
                        {
                            var p = new Vector2(g.x + gx + Range(-0.45f, 0.45f) * sp, g.y + gz + Range(-0.45f, 0.45f) * sp);
                            float d = Vector2.Distance(p, new Vector2(g.x, g.y));
                            float edge = g.z * (0.8f + 0.35f * Mathf.PerlinNoise(p.x * 0.05f, p.y * 0.05f));
                            if (d > edge || !OpenGround(p.x, p.y, 60f)) continue;
                            if (Vector2.Distance(p, VP1XZ) < 10f) continue;
                            if (p.y > -3f && ViewAngle(p.x, p.y) < 40f && p.magnitude < 40f) continue;
                            float h = Range(1.6f, 3.0f) * Mathf.Lerp(1f, 0.6f, Smooth(edge * 0.6f, edge, d));   // shorter at the field's edge
                            Stamp(Any(tall), new Vector3(p.x, Ground(p.x, p.y) - 0.05f, p.y), h, Range(0, 360), h * Range(0.45f, 0.75f), false);
                            ng++;
                        }
                if (useGrass.Count == 0) log.Add("Tall grass: no grass models found, used ferns/plants instead.");
            }
            log.Add($"Jungle: {nt} towering trees (12-58 m), {nu} giant ferns; tall grass: {ng} tufts in {GrassFields.Length} fields.");
        }

        // ───────────────────────── pterosaurs, mist, pollen ─────────────────────────
        Mesh SimpleMesh(string name, Vector3[] v, int[] t)
        {
            var m = new Mesh { name = name };
            m.vertices = v; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            Folder(Gen + "/Meshes");
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{Gen}/Meshes/{name}.asset"));
            return m;
        }

        void BuildSkyLife(Transform root)
        {
            var parent = new GameObject("Sky_Life").transform; parent.SetParent(root, false);
            if (!mistMat) mistMat = SpriteMaterial("BTF_Mist", softDot ? softDot : MakeTexture("BTF_SoftDot", 64, SoftDotPixel, false), Color.white);

            // pterosaurs circling: a downloaded model if there is one, else a simple silhouette with flapping wings
            int made = 0;
            if (pteroCount > 0)
            {
                Mesh body = null, wingL = null, wingR = null;
                Material skin = null;
                if (flyers.Count == 0)
                {
                    body = SimpleMesh("Ptero_Body", new[] {
                            new Vector3(0f, 0f, 2.1f), new Vector3(-0.22f, 0f, 0.2f), new Vector3(0.22f, 0f, 0.2f), new Vector3(0f, 0f, -1.5f),
                            new Vector3(0f, 0.22f, 0.3f), new Vector3(0f, -0.15f, 0.3f), new Vector3(0f, 0.55f, 1.3f), new Vector3(0f, 0.05f, 1.6f) },
                        new[] { 0, 4, 1, 0, 2, 4, 1, 4, 3, 2, 3, 4, 0, 1, 5, 0, 5, 2, 1, 3, 5, 2, 5, 3, 0, 6, 7 });
                    wingL = SimpleMesh("Ptero_WingL", new[] { new Vector3(0f, 0f, 0.5f), new Vector3(-1.4f, 0.05f, 0.55f), new Vector3(-3.6f, 0.1f, -0.1f), new Vector3(-1.2f, 0f, -0.6f), new Vector3(0f, 0f, -0.7f) },
                        new[] { 0, 1, 4, 1, 3, 4, 1, 2, 3 });
                    wingR = SimpleMesh("Ptero_WingR", new[] { new Vector3(0f, 0f, 0.5f), new Vector3(1.4f, 0.05f, 0.55f), new Vector3(3.6f, 0.1f, -0.1f), new Vector3(1.2f, 0f, -0.6f), new Vector3(0f, 0f, -0.7f) },
                        new[] { 0, 4, 1, 1, 4, 3, 1, 3, 2 });
                    skin = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "BTF_Pterosaur" };
                    skin.SetColor("_BaseColor", new Color(0.2f, 0.16f, 0.13f)); skin.SetFloat("_Smoothness", 0.15f); skin.SetFloat("_Cull", 0f);
                    SaveMat(skin);
                }
                var ctrls = new Dictionary<GameObject, RuntimeAnimatorController>();
                float spireY = float.IsNaN(spireTop) ? 80f : spireTop;
                var flocks = new (Vector3 c, Vector2 r)[]
                {
                    (new Vector3(SpireXZ.x, spireY + 30f, SpireXZ.y), new Vector2(60f, 110f)),
                    (new Vector3(AllFalls[0].pool.x, AllFalls[0].top + 35f, AllFalls[0].pool.y), new Vector2(50f, 90f)),
                    (new Vector3(LakeCentre.x, Floor + 70f, LakeCentre.y), new Vector2(110f, 160f)),
                    (new Vector3(-380f, 230f, 720f), new Vector2(140f, 200f)),
                    (new Vector3(420f, 210f, 650f), new Vector2(120f, 190f)),
                };
                for (int i = 0; i < pteroCount; i++)
                {
                    var (c, rr) = flocks[i % flocks.Length];
                    var holder = new GameObject("Pterosaur").transform;
                    holder.SetParent(parent, false);
                    holder.position = c;
                    var cf = holder.gameObject.AddComponent<CircleFlight>();
                    cf.centre = c + new Vector3(Range(-15f, 15f), Range(-10f, 10f), Range(-15f, 15f));
                    cf.radius = Range(rr.x, rr.y); cf.speed = Range(9f, 14f); cf.phase = Range(0f, 6.3f);
                    cf.clockwise = (i / flocks.Length) % 2 == 1; cf.bob = Range(4f, 10f); cf.flapsPerSecond = Range(1.0f, 1.5f);
                    if (flyers.Count > 0)
                    {
                        var model = Dino(Any(flyers), holder, Range(2.2f, 3f), ctrls);
                        model.transform.localRotation = Quaternion.Euler(0f, dinoYawOffset, 0f);
                    }
                    else
                    {
                        float s = Range(0.9f, 1.4f);
                        var bodyGo = new GameObject("Body");
                        bodyGo.transform.SetParent(holder, false);
                        bodyGo.transform.localScale = Vector3.one * s;
                        bodyGo.AddComponent<MeshFilter>().sharedMesh = body;
                        bodyGo.AddComponent<MeshRenderer>().sharedMaterial = skin;
                        foreach (var (nm, mesh, x) in new[] { ("Wing_L", wingL, -0.2f), ("Wing_R", wingR, 0.2f) })
                        {
                            var w = new GameObject(nm);
                            w.transform.SetParent(bodyGo.transform, false);
                            w.transform.localPosition = new Vector3(x, 0.05f, 0.2f);
                            w.AddComponent<MeshFilter>().sharedMesh = mesh;
                            w.AddComponent<MeshRenderer>().sharedMaterial = skin;
                            if (nm == "Wing_L") cf.leftWing = w.transform; else cf.rightWing = w.transform;
                        }
                    }
                    made++;
                }
            }

            // low mist over the lake and the jungles, and pollen drifting around the overlook
            Particles("Mist_Lake", parent, new Vector3(LakeCentre.x, Floor + 7f, LakeCentre.y), Quaternion.identity, mistMat,
                      new Vector2(40f, 60f), new Vector2(0.3f, 1f), new Vector2(50f, 100f), new Color(0.92f, 0.95f, 0.96f, 0.07f), 1.2f, 70, 0f,
                      ParticleSystemShapeType.Box, new Vector3(260f, 6f, 180f), 0f, 1.4f, 0f);
            foreach (var (c, box) in new[] { (new Vector3(-330f, Floor + 18f, 330f), new Vector3(300f, 10f, 260f)),
                                             (new Vector3(360f, Floor + 18f, 470f), new Vector3(260f, 10f, 240f)),
                                             (new Vector3(0f, Floor + 30f, 680f), new Vector3(700f, 20f, 180f)) })
                Particles("Mist_Valley", parent, c, Quaternion.identity, mistMat, new Vector2(40f, 60f), new Vector2(0.3f, 1f),
                          new Vector2(60f, 120f), new Color(0.9f, 0.94f, 0.95f, 0.05f), 0.8f, 50, 0f,
                          ParticleSystemShapeType.Box, box, 0f, 1.4f, 0f);
            Particles("Pollen", parent, new Vector3(0f, 2f, -5f), Quaternion.identity, mistMat, new Vector2(8f, 14f), new Vector2(0.05f, 0.2f),
                      new Vector2(0.04f, 0.09f), new Color(1f, 0.96f, 0.85f, 0.8f), 25f, 300, -0.002f,
                      ParticleSystemShapeType.Box, new Vector3(40f, 8f, 40f), 0f, 1f, 0.3f);
            log.Add($"Sky life: {made} pterosaurs circling ({(flyers.Count > 0 ? "your model" : "built-in silhouettes")}), mist over the lake and jungles, pollen.");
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
                    bool loop = n.Contains("walk") || n.Contains("idle") || n.Contains("run") || n.Contains("fly");
                    if (c.loopTime != loop) { c.loopTime = loop; dirty = true; }
                }
                if (dirty) { mi.clipAnimations = clips; mi.SaveAndReimport(); }
            }

            var all = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();
            if (all.Count == 0) { log.Add($"{model.name}: no animation clips."); return null; }
            var walk = all.FirstOrDefault(c => c.name.ToLowerInvariant().Contains("walk")) ?? all.FirstOrDefault(c => c.name.ToLowerInvariant().Contains("fly")) ?? all[0];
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
            go.transform.localRotation = Quaternion.Euler(0f, dinoYawOffset, 0f) * model.transform.localRotation;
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
            var spots = new[] { new Vector2(-118f, 214f), new Vector2(-55f, 335f), new Vector2(42f, 198f) };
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
                else if (gi % 4 == 1)
                {
                    // drinking at a river bank
                    var rv = Rivers[rng.Next(Rivers.Length)];
                    int s = rng.Next(rv.p.Length - 1);
                    var dir = (rv.p[s + 1] - rv.p[s]).normalized;
                    c = rv.p[s] + new Vector2(-dir.y, dir.x) * (rng.Next(2) == 0 ? -1f : 1f) * (rv.w * 2.2f + Range(6f, 14f));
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
            if (jungle)
            {
                world.Add(Make("Jungle_Valley", jungle, new Vector3(70f, Floor + 5f, 230f), 150f, 1200f, 0.4f));
                var jb = Make("Jungle_Behind", jungle, new Vector3(0f, 6f, -70f), 30f, 400f, 0.35f); jb.pitch = 0.97f; world.Add(jb);
                var jw = Make("Jungle_West", jungle, new Vector3(-330f, Floor + 12f, 330f), 100f, 900f, 0.35f); jw.pitch = 1.03f; world.Add(jw);
            }
            if (water)
                foreach (var w in waterSounds)
                {
                    var src = Make(w.name, water, w.pos, w.minD, w.maxD, w.vol);
                    src.pitch = w.pitch;
                    world.Add(src);
                }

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
