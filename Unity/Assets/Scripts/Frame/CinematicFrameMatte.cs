using System;
using System.Collections;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// DIRECTOR'S FRAME + FRAME EXPANSION (brief phases 03–04).
    ///
    /// Masks everything outside a world-space rectangular "screen" so the viewer first sees only
    /// the director's composition, then animates that boundary outward until the whole world is
    /// visible. OpenAmount 0 = original frame, 1 = fully expanded.
    ///
    /// Setup: put an empty "Frame Anchor" ~3 m in front of the Director's viewpoint, its blue (Z)
    /// axis pointing into the scene. Size/aspect of the opening are set here; the yellow gizmo
    /// shows the frame in the Scene view so you can compose against it.
    /// </summary>
    [DisallowMultipleComponent]
    public class CinematicFrameMatte : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Centre of the cinematic 'screen'. Its forward (blue) axis points into the scene.")]
        public Transform frameAnchor;
        [Tooltip("Camera the matte follows. Defaults to Camera.main (the XR Origin camera).")]
        public Camera targetCamera;
        [Tooltip("BeyondTheFrame/CinematicMatte. Assign it so the shader is included in builds.")]
        public Shader matteShader;

        [Header("Director's Frame")]
        [Tooltip("Width of the opening in metres, measured at the anchor.")]
        public float frameWidth = 3.4f;
        [Tooltip("Width / height. 2.39 = anamorphic scope, 1.85 = flat, 1.78 = 16:9.")]
        public float aspectRatio = 2.39f;
        public Color matteColor = Color.black;
        public Color borderColor = new Color(0.96f, 0.93f, 0.86f, 1f);
        [Range(0f, 1f)] public float borderAlpha = 0.35f;
        public float borderWidth = 0.006f;
        public float edgeSoftness = 0.004f;

        [Header("Expansion")]
        [Tooltip("How many times larger the opening becomes at full expansion.")]
        public float expandedScale = 20f;
        [Tooltip("Shapes how the opening grows over the reveal.")]
        public AnimationCurve expansionCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("Open amount at which the remaining matte starts fading away completely.")]
        [Range(0f, 1f)] public float fadeOutStart = 0.55f;

        [Header("Reference outline")]
        [Tooltip("Keep a faint outline of the original frame in the world while exploring.")]
        public bool showReferenceOutline = true;
        [Range(0f, 1f)] public float referenceOutlineAlpha = 0.25f;

        public float OpenAmount { get; private set; }
        /// <summary>1 = the cinema opening is visible (normal). 0 = covered (phone view, lights on).</summary>
        public float CinemaVisibility { get; private set; } = 1f;
        Color tint;
        bool tintOverride;
        public float FrameHalfWidth => frameWidth * 0.5f;
        public float FrameHalfHeight => FrameHalfWidth / Mathf.Max(0.01f, aspectRatio);
        public Transform Anchor => frameAnchor;

        /// <summary>Raised whenever OpenAmount changes (0..1).</summary>
        public event Action<float> OpenAmountChanged;

        GameObject matteObject;
        Material material;
        Renderer matteRenderer;

        void Awake()
        {
            if (!targetCamera) targetCamera = Camera.main;
            if (!frameAnchor || !targetCamera)
            {
                Debug.LogError("[BeyondTheFrame] CinematicFrameMatte needs a Frame Anchor and a camera.", this);
                enabled = false;
                return;
            }

            (matteObject, material) = MatteUtility.CreateSphere("BTF_FrameMatte", targetCamera, matteShader, MatteUtility.MatteQueue);
            if (!material) { enabled = false; return; }
            matteRenderer = matteObject.GetComponent<Renderer>();
            Apply();
        }

        void LateUpdate()
        {
            // The anchor may be animated or moved in the editor while playing.
            MatteUtility.SetFrameBasis(material, frameAnchor);
        }

        /// <summary>Instantly set the opening (0 = director's frame, 1 = fully open).</summary>
        public void SetOpen(float amount)
        {
            OpenAmount = Mathf.Clamp01(amount);
            Apply();
            OpenAmountChanged?.Invoke(OpenAmount);
        }

        /// <summary>Animate the opening. Yield on it from a coroutine.</summary>
        public IEnumerator AnimateTo(float target, float duration)
        {
            float start = OpenAmount;
            target = Mathf.Clamp01(target);
            if (duration <= 0f || Mathf.Approximately(start, target))
            {
                SetOpen(target);
                yield break;
            }
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                SetOpen(Mathf.Lerp(start, target, t / duration));
                yield return null;
            }
            SetOpen(target);
        }

        /// <summary>Fade the cinema opening in/out without changing its size (phones-down opening).</summary>
        public void SetCinemaVisibility(float visibility)
        {
            CinemaVisibility = Mathf.Clamp01(visibility);
            Apply();
        }

        /// <summary>Colour the surrounding matte, e.g. a dim grey "lights on" room.</summary>
        public void SetMatteTint(Color color)
        {
            tint = color;
            tintOverride = true;
            Apply();
        }

        /// <summary>Back to the normal black matte with a visible opening.</summary>
        public void ResetPresentation()
        {
            CinemaVisibility = 1f;
            tintOverride = false;
            Apply();
        }

        public void SetReferenceOutline(bool visible)
        {
            showReferenceOutline = visible;
            Apply();
        }

        void Apply()
        {
            if (!material) return;

            MatteUtility.SetFrameBasis(material, frameAnchor);

            float hw = FrameHalfWidth, hh = FrameHalfHeight;
            float scale = Mathf.Lerp(1f, expandedScale, expansionCurve.Evaluate(OpenAmount));
            float fade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fadeOutStart, 1f, OpenAmount));
            float opacity = 1f - fade;
            float outline = showReferenceOutline ? referenceOutlineAlpha * fade : 0f;

            material.SetVector(MatteUtility.HalfExtents, new Vector4(hw * scale, hh * scale, 0f, 0f));
            material.SetVector(MatteUtility.RefHalfExtents, new Vector4(hw, hh, 0f, 0f));
            material.SetColor(MatteUtility.MatteColor, tintOverride ? tint : matteColor);
            material.SetColor(MatteUtility.BorderColor, borderColor);
            material.SetFloat(MatteUtility.BorderAlpha, borderAlpha * CinemaVisibility);
            material.SetFloat(MatteUtility.InsideAlpha, 1f - CinemaVisibility);
            material.SetFloat(MatteUtility.BorderWidth, borderWidth);
            material.SetFloat(MatteUtility.EdgeSoftness, edgeSoftness);
            material.SetFloat(MatteUtility.Opacity, opacity);
            material.SetFloat(MatteUtility.RefOutlineAlpha, outline);

            // Skip the draw entirely when nothing is visible.
            matteRenderer.enabled = opacity > 0.001f || outline > 0.001f;
        }

        void OnValidate()
        {
            if (Application.isPlaying) Apply();
        }

        void OnDestroy()
        {
            if (matteObject) Destroy(matteObject);
            if (material) Destroy(material);
        }

        void OnDrawGizmos()
        {
            if (!frameAnchor) return;
            Gizmos.matrix = Matrix4x4.TRS(frameAnchor.position, frameAnchor.rotation, Vector3.one);
            Gizmos.color = new Color(1f, 0.85f, 0.4f, 1f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(frameWidth, frameWidth / Mathf.Max(0.01f, aspectRatio), 0f));
            Gizmos.DrawLine(Vector3.zero, Vector3.forward * 0.5f);
        }
    }
}
