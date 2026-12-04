using System.Collections;
using TMPro;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// World-space text card (idle prompt, closing tagline). Uses a 3D TextMeshPro object whose
    /// render queue is raised so it draws over the frame matte and the fade.
    /// </summary>
    public class TitleCard : MonoBehaviour
    {
        public TMP_Text text;
        public Camera viewer;
        [Tooltip("Metres in front of the viewer.")]
        public float distance = 2f;
        public float heightOffset = 0f;
        [Tooltip("Draw over the frame matte and screen fade.")]
        public bool drawOnTop = true;

        float alpha;

        void Awake()
        {
            if (!viewer) viewer = Camera.main;
            if (!text) text = GetComponentInChildren<TMP_Text>();
            if (text && drawOnTop) text.fontMaterial.renderQueue = MatteUtility.TitleQueue;
            SetAlpha(0f);
        }

        public IEnumerator Show(string message, float fadeSeconds = 1f)
        {
            if (!text) yield break;
            text.text = message;
            PlaceInFront();
            yield return Fade(1f, fadeSeconds);
        }

        public IEnumerator Hide(float fadeSeconds = 0.5f) => Fade(0f, fadeSeconds);

        void PlaceInFront()
        {
            if (!viewer) return;
            Transform cam = viewer.transform;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(cam.up, Vector3.up);
            fwd.Normalize();
            transform.position = cam.position + fwd * distance + Vector3.up * heightOffset;
            transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        }

        IEnumerator Fade(float target, float duration)
        {
            float start = alpha;
            if (Mathf.Approximately(start, target)) yield break;
            if (duration <= 0f) { SetAlpha(target); yield break; }
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                SetAlpha(Mathf.Lerp(start, target, t / duration));
                yield return null;
            }
            SetAlpha(target);
        }

        void SetAlpha(float a)
        {
            alpha = a;
            if (!text) return;
            text.alpha = a;
            text.enabled = a > 0.001f;
        }
    }
}
