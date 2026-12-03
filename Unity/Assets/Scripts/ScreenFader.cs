using System.Collections;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// Full-view fade for comfortable viewpoint changes and the end card.
    /// Reuses the CinematicMatte shader with "no opening" so there is only one custom shader.
    /// </summary>
    [DisallowMultipleComponent]
    public class ScreenFader : MonoBehaviour
    {
        public Camera targetCamera;
        [Tooltip("BeyondTheFrame/CinematicMatte")]
        public Shader matteShader;
        public Color fadeColor = Color.black;
        [Tooltip("Start fully black (hides tracking settling at launch).")]
        public bool startOpaque = true;

        public float Alpha { get; private set; }

        GameObject faderObject;
        Material material;
        Renderer faderRenderer;

        void Awake()
        {
            if (!targetCamera) targetCamera = Camera.main;
            if (!targetCamera) { Debug.LogError("[BeyondTheFrame] ScreenFader has no camera.", this); enabled = false; return; }

            (faderObject, material) = MatteUtility.CreateSphere("BTF_ScreenFader", targetCamera, matteShader, MatteUtility.FaderQueue);
            if (!material) { enabled = false; return; }
            faderRenderer = faderObject.GetComponent<Renderer>();

            MatteUtility.SetFrameBasis(material, null);
            material.SetVector(MatteUtility.HalfExtents, new Vector4(-1f, -1f, 0f, 0f));
            material.SetVector(MatteUtility.RefHalfExtents, new Vector4(-1f, -1f, 0f, 0f));
            material.SetFloat(MatteUtility.BorderAlpha, 0f);
            material.SetFloat(MatteUtility.RefOutlineAlpha, 0f);
            material.SetFloat(MatteUtility.EdgeSoftness, 0.004f);
            material.SetColor(MatteUtility.MatteColor, fadeColor);

            SetAlpha(startOpaque ? 1f : 0f);
        }

        public void SetAlpha(float alpha)
        {
            Alpha = Mathf.Clamp01(alpha);
            if (!material) return;
            material.SetFloat(MatteUtility.Opacity, Alpha);
            faderRenderer.enabled = Alpha > 0.001f;
        }

        /// <summary>Fade to a target alpha. Yield on it from a coroutine.</summary>
        public IEnumerator FadeTo(float target, float duration)
        {
            float start = Alpha;
            if (duration <= 0f || Mathf.Approximately(start, target)) { SetAlpha(target); yield break; }
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                SetAlpha(Mathf.Lerp(start, target, t / duration));
                yield return null;
            }
            SetAlpha(target);
        }

        void OnDestroy()
        {
            if (faderObject) Destroy(faderObject);
            if (material) Destroy(material);
        }
    }
}
