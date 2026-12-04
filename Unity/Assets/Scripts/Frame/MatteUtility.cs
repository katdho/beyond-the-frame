using UnityEngine;
using UnityEngine.Rendering;

namespace BeyondTheFrame
{
    /// <summary>Shared helpers for the camera-centred matte spheres (frame matte + fader).</summary>
    internal static class MatteUtility
    {
        public const string ShaderName = "BeyondTheFrame/CinematicMatte";
        public const int MatteQueue = 3100;   // after normal transparents
        public const int FaderQueue = 3200;   // over the matte
        public const int TitleQueue = 3300;   // title text over the fader

        public static readonly int MatteColor = Shader.PropertyToID("_MatteColor");
        public static readonly int BorderColor = Shader.PropertyToID("_BorderColor");
        public static readonly int HalfExtents = Shader.PropertyToID("_HalfExtents");
        public static readonly int RefHalfExtents = Shader.PropertyToID("_RefHalfExtents");
        public static readonly int FrameOrigin = Shader.PropertyToID("_FrameOrigin");
        public static readonly int FrameRight = Shader.PropertyToID("_FrameRight");
        public static readonly int FrameUp = Shader.PropertyToID("_FrameUp");
        public static readonly int FrameForward = Shader.PropertyToID("_FrameForward");
        public static readonly int EdgeSoftness = Shader.PropertyToID("_EdgeSoftness");
        public static readonly int BorderWidth = Shader.PropertyToID("_BorderWidth");
        public static readonly int BorderAlpha = Shader.PropertyToID("_BorderAlpha");
        public static readonly int RefOutlineAlpha = Shader.PropertyToID("_RefOutlineAlpha");
        public static readonly int Opacity = Shader.PropertyToID("_Opacity");
        public static readonly int InsideAlpha = Shader.PropertyToID("_InsideAlpha");

        public const int PhoneQueue = 3150;   // phone draws over the matte, under the fader
        public const int DefaultHeadsetOnlyLayer = 30;

        /// <summary>
        /// Moves the headset-only visuals (frame matte, fader, title cards) onto a layer that other
        /// cameras (phone camera, TD feed camera) can cull, and makes sure the XR camera still sees it.
        /// Call from Start(), after the matte and fader have created their spheres in Awake().
        /// </summary>
        public static void MoveHeadsetOnlyVisuals(Camera xrCamera, int layer)
        {
            if (xrCamera)
            {
                foreach (var n in new[] { "BTF_FrameMatte", "BTF_ScreenFader" })
                {
                    var t = xrCamera.transform.Find(n);
                    if (t) t.gameObject.layer = layer;
                }
                xrCamera.cullingMask |= 1 << layer;
            }
            foreach (var card in Object.FindObjectsByType<TitleCard>(FindObjectsSortMode.None))
                SetLayerRecursive(card.transform, layer);
        }

        public static void SetLayerRecursive(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            foreach (Transform c in t) SetLayerRecursive(c, layer);
        }

        /// <summary>
        /// Creates an inverted-sphere renderer parented to the camera (radius 0.5 m — keep the
        /// camera's near clip below that). Returns nulls if the shader can't be found.
        /// </summary>
        public static (GameObject go, Material mat) CreateSphere(string name, Camera cam, Shader shader, int queue)
        {
            if (!shader) shader = Shader.Find(ShaderName);
            if (!shader)
            {
                Debug.LogError($"[BeyondTheFrame] Shader '{ShaderName}' not found. Assign it in the inspector " +
                               "(this also guarantees it is included in builds).");
                return (null, null);
            }

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(cam.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;

            var mat = new Material(shader) { name = name + "_Mat", renderQueue = queue };
            r.sharedMaterial = mat;
            return (go, mat);
        }

        /// <summary>Pushes the frame anchor's basis to the material. Null anchor = "no opening".</summary>
        public static void SetFrameBasis(Material mat, Transform anchor)
        {
            if (!mat) return;
            if (!anchor)
            {
                mat.SetVector(FrameForward, Vector4.zero); // shader treats every ray as "behind" → full matte
                return;
            }
            mat.SetVector(FrameOrigin, anchor.position);
            mat.SetVector(FrameRight, anchor.right);
            mat.SetVector(FrameUp, anchor.up);
            mat.SetVector(FrameForward, anchor.forward);
        }
    }
}
