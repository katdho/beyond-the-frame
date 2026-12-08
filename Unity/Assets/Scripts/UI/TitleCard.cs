using System.Collections;
using TMPro;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// World-space text card (idle prompt, opening captions, closing tagline). Uses a 3D TextMeshPro
    /// object whose render queue is raised so it draws over the frame matte and the fade.
    ///
    /// Style (jungle-night look, matching the website and deck):
    ///  - Show():         bone-white, spaced capitals. For quiet lines.
    ///  - ShowEmphasis(): amber, larger, with hazard-stripe rules that wipe in above and below.
    ///                    For "Phones down." and the closing tagline.
    /// Optional: assign a TMP font asset made from Cinzel (see the Font field tooltip).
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

        [Header("Style")]
        [Tooltip("Restyle the text at startup (colour, spacing, capitals).")]
        public bool applyStyle = true;
        [Tooltip("Optional. Download Cinzel from Google Fonts, then Window > TextMeshPro > Font Asset Creator, " +
                 "generate an asset from Cinzel-Black.ttf and drop it here. Empty = keep the current font.")]
        public TMP_FontAsset font;
        public Color textColor = new Color(0.94f, 0.90f, 0.81f);      // bone
        public Color accentColor = new Color(0.91f, 0.64f, 0.24f);    // amber
        public Color stripeDark = new Color(0.04f, 0.05f, 0.03f);
        [Tooltip("Letter spacing for all captions (TMP units).")]
        public float letterSpacing = 10f;
        [Tooltip("Size multiplier for emphasised captions.")]
        public float emphasisScale = 1.3f;
        [Tooltip("Hazard-stripe rules above and below emphasised captions.")]
        public bool hazardRules = true;
        public float ruleWidth = 1.3f;
        public float ruleHeight = 0.035f;
        public float ruleGap = 0.18f;

        float alpha;
        float baseSize;
        Transform ruleTop, ruleBottom;
        Material ruleMat;
        bool rulesShown;

        void Awake()
        {
            if (!viewer) viewer = Camera.main;
            if (!text) text = GetComponentInChildren<TMP_Text>();
            if (text)
            {
                if (applyStyle)
                {
                    if (font) text.font = font;
                    text.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
                    text.characterSpacing = letterSpacing;
                    text.color = textColor;
                    text.textWrappingMode = TextWrappingModes.Normal;
                }
                baseSize = text.fontSize;
                if (drawOnTop) text.fontMaterial.renderQueue = MatteUtility.TitleQueue;
            }
            if (hazardRules) BuildRules();
            SetAlpha(0f);
        }

        // ───────────────────────────── API ─────────────────────────────

        /// <summary>Quiet caption: bone-white spaced capitals.</summary>
        public IEnumerator Show(string message, float fadeSeconds = 1f) => ShowStyled(message, fadeSeconds, false);

        /// <summary>Loud caption: amber, larger, hazard rules wipe in.</summary>
        public IEnumerator ShowEmphasis(string message, float fadeSeconds = 1f) => ShowStyled(message, fadeSeconds, true);

        public IEnumerator Hide(float fadeSeconds = 0.5f) => Fade(0f, fadeSeconds);

        IEnumerator ShowStyled(string message, float fadeSeconds, bool emphasis)
        {
            if (!text) yield break;
            text.text = message;
            if (applyStyle)
            {
                text.color = emphasis ? accentColor : textColor;
                text.fontSize = baseSize * (emphasis ? emphasisScale : 1f);
            }
            rulesShown = emphasis && ruleTop;
            PlaceInFront();
            yield return Fade(1f, fadeSeconds);
        }

        // ───────────────────────────── internals ─────────────────────────────

        void BuildRules()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader) return;

            // 64x16 tile = 4 rule-heights wide x 1 tall, with 45-degree stripes one rule-height apart.
            var tex = new Texture2D(64, 16, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            for (int x = 0; x < 64; x++)
                for (int y = 0; y < 16; y++)
                    tex.SetPixel(x, y, ((x + y) % 16) < 8 ? accentColor : stripeDark);
            tex.Apply();

            ruleMat = new Material(shader) { renderQueue = MatteUtility.TitleQueue };
            ruleMat.SetTexture("_BaseMap", tex);
            ruleMat.SetColor("_BaseColor", Color.white);

            ruleTop = MakeRule("HazardRuleTop", ruleMat, ruleGap);
            ruleBottom = MakeRule("HazardRuleBottom", ruleMat, -ruleGap);
        }

        Transform MakeRule(string objName, Material mat, float y)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = objName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, y, 0.01f);
            // TMP text faces -Z toward the viewer; the quad's visible face is -Z too.
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(0f, ruleHeight, 1f);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
            return go.transform;
        }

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
            if (text)
            {
                text.alpha = a;
                text.enabled = a > 0.001f;
            }
            // Rules can't fade (opaque), so they wipe out from the centre instead.
            float k = rulesShown ? Mathf.SmoothStep(0f, 1f, a) : 0f;
            if (ruleMat) ruleMat.SetTextureScale("_BaseMap", new Vector2(Mathf.Max(0.01f, ruleWidth * k / (4f * ruleHeight)), 1f));
            foreach (var r in new[] { ruleTop, ruleBottom })
            {
                if (!r) continue;
                r.localScale = new Vector3(ruleWidth * k, ruleHeight, 1f);
                r.gameObject.SetActive(k > 0.001f);
            }
            if (a <= 0.001f) rulesShown = false;
        }
    }
}
