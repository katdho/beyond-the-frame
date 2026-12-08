using System.Collections;
using TMPro;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// SCENE 00: "HOW FILMS ARE WATCHED TODAY" → PHONES DOWN.
    ///
    /// Opens each visit on the brief's core promise ("seen as intended, phones down"):
    ///  1. PHONE_VIEW: lights on (dim grey surround). The same scene plays flat and letterboxed
    ///     on a small phone held at arm's length while notification banners keep popping up.
    ///  2. PHONES_DOWN: the phone drops face-down, the lights go down, and there's a moment of
    ///     silence with "Phones down."
    ///  3. The director's 2.39:1 frame fades in out of the dark: the film as intended.
    ///
    /// Everything is built at runtime, so no prefab is needed. The ExperienceDirector drives it.
    /// The phone lives on the headset-only layer, so the TD feed camera never shows it.
    /// </summary>
    public class PhonesDownSequence : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public Camera viewer;
        public ViewpointManager viewpoints;
        public CinematicFrameMatte frameMatte;
        [Tooltip("Universal Render Pipeline/Unlit. Assign it so it's included in builds.")]
        public Shader unlitShader;

        [Header("Room (lights on)")]
        [Tooltip("Edge colour of the lit room (also the colour of everything outside the backdrop).")]
        public Color roomEdge = new Color(0.11f, 0.10f, 0.08f);
        [Tooltip("Lamp-lit centre of the room behind the phone.")]
        public Color roomGlow = new Color(0.42f, 0.36f, 0.26f);
        [Tooltip("A warm, vignetted 'living room' wall behind the phone instead of a flat colour.")]
        public bool roomBackdrop = true;
        public float backdropDistance = 2.8f;
        Color roomTint => roomBackdrop ? roomEdge : Color.Lerp(roomEdge, roomGlow, 0.5f);

        [Header("Phone")]
        [Tooltip("Metres in front of the eyes.")]
        public float phoneDistance = 0.36f;
        [Tooltip("Metres below eye level.")]
        public float phoneDrop = 0.10f;
        [Tooltip("Screen width in metres (a large phone held landscape is ~0.15 m).")]
        public float phoneWidth = 0.155f;
        public Vector2Int screenResolution = new Vector2Int(1280, 720);
        [Tooltip(">1 = over-bright, 'washed-out phone in a lit room' look.")]
        public float screenBrightness = 1.2f;
        [Tooltip("The film's sound as heard from the phone. It's filtered to sound like a small speaker automatically.")]
        public AudioClip phoneAudio;
        [Range(0f, 1f)] public float phoneAudioVolume = 0.5f;

        [Header("Notifications")]
        public bool showNotifications = true;
        public float notificationInterval = 1.6f;
        [Tooltip("App name | message. The app name shows small above the message.")]
        public string[] alerts =
        {
            "MESSAGES|Group chat · 14 new messages",
            "DELIVERY|Your order is out for delivery",
            "CALENDAR|Reminder: reply to Sam",
            "BATTERY|20% remaining · Low Power Mode?",
            "SOCIAL|You were mentioned in a comment",
            "NEWS|Breaking news alert",
        };
        [Tooltip("Icon colour per alert (cycles).")]
        public Color[] alertColors =
        {
            new Color(0.30f, 0.78f, 0.38f), new Color(0.91f, 0.64f, 0.24f), new Color(0.35f, 0.55f, 0.92f),
            new Color(0.95f, 0.80f, 0.25f), new Color(0.55f, 0.60f, 0.65f), new Color(0.85f, 0.25f, 0.18f),
        };
        public AudioClip notificationSound;
        [Range(0f, 1f)] public float notificationVolume = 0.6f;

        [Header("Phones down")]
        public float dropDuration = 0.9f;
        public float lightsDownDuration = 2.0f;
        [Tooltip("Silence in the dark before the frame appears.")]
        public float darkHold = 1.2f;
        public float frameFadeInDuration = 2.0f;
        [Tooltip("Quiet caption over the phone.")]
        public string introLine = "This is how most films are watched.";
        [Tooltip("Loud caption in the dark (amber, hazard rules).")]
        public string phonesDownLine = "Phones down.";
        public string introCaption => introLine;

        [Header("Layers")]
        [Tooltip("Same layer as TdFeedCamera.headsetOnlyLayer.")]
        [Range(8, 30)] public int headsetOnlyLayer = MatteUtility.DefaultHeadsetOnlyLayer;

        public bool IsShowing => phone && phone.activeSelf;

        GameObject phone;
        GameObject backdrop;
        Material backdropMat;
        Transform banner;
        TextMeshPro bannerText, bannerApp;
        Material bannerIcon;
        Vector3 bannerRest;
        Camera phoneCam;
        RenderTexture rt;
        AudioSource phoneSource;
        Coroutine notificationLoop;
        float ScreenHeight => phoneWidth * 9f / 16f;

        // ───────────────────────────── setup ─────────────────────────────

        void Awake()
        {
            if (!viewer) viewer = Camera.main;
            if (!viewpoints) viewpoints = FindFirstObjectByType<ViewpointManager>();
            if (!frameMatte) frameMatte = FindFirstObjectByType<CinematicFrameMatte>();
            if (!unlitShader) unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (!unlitShader)
            {
                Debug.LogError("[BeyondTheFrame] PhonesDownSequence needs the URP Unlit shader.", this);
                enabled = false;
                return;
            }
            BuildPhone();
            BuildPhoneCamera();
            BuildBackdrop();
            phone.SetActive(false);
        }

        void Start()
        {
            // The phone camera sits at the Director's viewpoint, i.e. inside the matte sphere: hide it.
            MatteUtility.MoveHeadsetOnlyVisuals(viewer, headsetOnlyLayer);
            if (phoneCam) phoneCam.cullingMask &= ~(1 << headsetOnlyLayer);
        }

        void BuildPhone()
        {
            phone = new GameObject("BTF_Phone");
            float w = phoneWidth, h = ScreenHeight;

            var rim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Strip(rim, "Rim", new Vector3(0f, 0f, 0.005f), new Vector3(w * 1.125f, h * 1.17f, 0.007f),
                  Unlit(new Color(0.16f, 0.16f, 0.15f), MatteUtility.PhoneQueue));
            var bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Strip(bezel, "Bezel", new Vector3(0f, 0f, 0.0045f), new Vector3(w * 1.1f, h * 1.12f, 0.008f),
                  Unlit(new Color(0.02f, 0.02f, 0.02f), MatteUtility.PhoneQueue));
            var lens = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Strip(lens, "Camera", new Vector3(-w * 0.525f, 0f, 0.0004f), new Vector3(0.004f, 0.004f, 1f),
                  Unlit(new Color(0.12f, 0.13f, 0.16f), MatteUtility.PhoneQueue + 1));

            rt = new RenderTexture(screenResolution.x, screenResolution.y, 24) { name = "BTF_PhoneScreen" };
            var screenMat = Unlit(Color.white * screenBrightness, MatteUtility.PhoneQueue + 1);
            screenMat.SetTexture("_BaseMap", rt);
            var screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Strip(screen, "Screen", Vector3.zero, new Vector3(w, h, 1f), screenMat);

            // Notification banner: a uniformly scaled root holding a background quad + text,
            // so the text is sized in metres and the whole banner can "pop" by scaling the root.
            banner = new GameObject("Notification").transform;
            banner.SetParent(phone.transform, false);
            banner.localPosition = bannerRest = new Vector3(0f, h * 0.30f, -0.001f);

            float bw = w * 0.92f, bh = h * 0.26f;
            var bannerBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Strip(bannerBg, "Background", Vector3.zero, new Vector3(bw, bh, 1f),
                  Unlit(new Color(0.11f, 0.12f, 0.10f), MatteUtility.PhoneQueue + 2));
            bannerBg.transform.SetParent(banner, false);
            bannerBg.transform.localPosition = Vector3.zero;

            float icon = bh * 0.56f;
            var iconGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bannerIcon = Unlit(Color.white, MatteUtility.PhoneQueue + 3);
            Strip(iconGo, "Icon", Vector3.zero, new Vector3(icon, icon, 1f), bannerIcon);
            iconGo.transform.SetParent(banner, false);
            iconGo.transform.localPosition = new Vector3(-bw * 0.5f + bh * 0.5f, 0f, -0.0004f);

            float textLeft = -bw * 0.5f + bh, textW = bw - bh * 1.2f;
            bannerApp = BannerText("App", new Vector2(textW, bh * 0.3f), new Vector3(textLeft + textW * 0.5f, bh * 0.2f, -0.0005f),
                                   new Color(0.60f, 0.58f, 0.52f), 0.05f);
            bannerApp.characterSpacing = 6f;
            bannerText = BannerText("Text", new Vector2(textW, bh * 0.42f), new Vector3(textLeft + textW * 0.5f, -bh * 0.12f, -0.0005f),
                                    new Color(0.94f, 0.91f, 0.84f), 0.15f);
            banner.gameObject.SetActive(false);

            phoneSource = phone.AddComponent<AudioSource>();
            phoneSource.playOnAwake = false;
            phoneSource.spatialBlend = 1f;
            phoneSource.minDistance = 0.2f;
            // A small phone speaker: no bass, no air. Applies to the film audio and the pings.
            phone.AddComponent<AudioHighPassFilter>().cutoffFrequency = 600f;
            phone.AddComponent<AudioLowPassFilter>().cutoffFrequency = 3800f;

            MatteUtility.SetLayerRecursive(phone.transform, headsetOnlyLayer);
        }

        TextMeshPro BannerText(string objName, Vector2 size, Vector3 pos, Color color, float maxSize)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(banner, false);
            go.transform.localPosition = pos;
            var t = go.AddComponent<TextMeshPro>();
            t.rectTransform.sizeDelta = size;   // metres
            t.enableAutoSizing = true;
            t.fontSizeMin = 0.005f;
            t.fontSizeMax = maxSize;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.color = color;
            t.fontMaterial.renderQueue = MatteUtility.PhoneQueue + 4;
            return t;
        }

        void BuildBackdrop()
        {
            if (!roomBackdrop) return;
            // Off-centre radial glow: a lamp-lit wall that falls off into the room's dark edges.
            const int TW = 256, TH = 160;
            var tex = new Texture2D(TW, TH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < TH; y++)
                for (int x = 0; x < TW; x++)
                {
                    float u = (x + 0.5f) / TW - 0.46f, v = (y + 0.5f) / TH - 0.56f;
                    float r = Mathf.Sqrt(u * u * 1.0f + v * v * 2.2f) / 0.62f;
                    float k = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(r));
                    float floor = Mathf.SmoothStep(0.30f, 0.0f, (y + 0.5f) / TH) * 0.25f;   // darker toward the floor
                    tex.SetPixel(x, y, Color.Lerp(roomEdge, roomGlow, k * k * (1f - floor)));
                }
            tex.Apply();

            backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backdrop.name = "BTF_RoomBackdrop";
            Destroy(backdrop.GetComponent<Collider>());
            backdropMat = Unlit(Color.white, MatteUtility.PhoneQueue - 1);
            backdropMat.SetTexture("_BaseMap", tex);
            var r0 = backdrop.GetComponent<Renderer>();
            r0.sharedMaterial = backdropMat;
            r0.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r0.receiveShadows = false;
            // ~110 x 80 degrees at the given distance: wider than the headset's view.
            backdrop.transform.localScale = new Vector3(backdropDistance * 3.0f, backdropDistance * 1.9f, 1f);
            MatteUtility.SetLayerRecursive(backdrop.transform, headsetOnlyLayer);
            backdrop.SetActive(false);
        }

        void PlaceBackdrop()
        {
            if (!backdrop) return;
            Transform eye = viewer ? viewer.transform : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = eye.position + fwd * backdropDistance;
            backdrop.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
            backdropMat.SetColor("_BaseColor", Color.white);
            backdrop.SetActive(true);
        }

        void BuildPhoneCamera()
        {
            var go = new GameObject("BTF_PhoneCamera");
            go.transform.SetParent(transform, false);
            phoneCam = go.AddComponent<Camera>();
            phoneCam.stereoTargetEye = StereoTargetEyeMask.None;
            phoneCam.targetTexture = rt;
            phoneCam.nearClipPlane = 0.05f;
            phoneCam.farClipPlane = viewer ? viewer.farClipPlane : 3000f;
            phoneCam.enabled = false;
        }

        void Strip(GameObject go, string objName, Vector3 localPos, Vector3 localScale, Material mat)
        {
            go.name = objName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(phone.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        Material Unlit(Color c, int queue)
        {
            var m = new Material(unlitShader) { renderQueue = queue };
            m.SetColor("_BaseColor", c);
            return m;
        }

        // ───────────────────────────── API (called by the director) ─────────────────────────────

        /// <summary>Lights on, phone in hand, film playing small with notifications.</summary>
        public void Show()
        {
            if (!phone) return;
            PlacePhone();
            PlaceBackdrop();
            ConfigurePhoneCamera();
            phone.SetActive(true);
            phoneCam.enabled = true;

            if (frameMatte)
            {
                frameMatte.SetMatteTint(roomTint);
                frameMatte.SetCinemaVisibility(0f);
            }

            if (phoneAudio)
            {
                phoneSource.clip = phoneAudio;
                phoneSource.loop = true;
                phoneSource.volume = phoneAudioVolume;
                phoneSource.Play();
            }

            if (notificationLoop != null) StopCoroutine(notificationLoop);
            if (showNotifications && alerts.Length > 0) notificationLoop = StartCoroutine(NotificationLoop());
        }

        /// <summary>Phone drops face-down while the lights go down; then a dark, silent beat.</summary>
        public IEnumerator PhonesDown(TitleCard caption)
        {
            if (!phone) yield break;
            StopNotifications();

            Vector3 p0 = phone.transform.position;
            Quaternion r0 = phone.transform.rotation;
            Vector3 p1 = p0 + Vector3.down * 0.35f;
            Quaternion r1 = r0 * Quaternion.Euler(-80f, 0f, 0f); // screen turns to face the floor
            float startVol = phoneSource.volume;
            float total = Mathf.Max(dropDuration, lightsDownDuration);

            for (float t = 0f; t < total; t += Time.deltaTime)
            {
                float kd = Mathf.SmoothStep(0f, 1f, t / dropDuration);
                float kl = Mathf.SmoothStep(0f, 1f, t / lightsDownDuration);
                phone.transform.SetPositionAndRotation(Vector3.Lerp(p0, p1, kd), Quaternion.Slerp(r0, r1, kd));
                phoneSource.volume = startVol * (1f - kd);
                if (frameMatte) frameMatte.SetMatteTint(Color.Lerp(roomTint, Color.black, kl));
                if (backdropMat) backdropMat.SetColor("_BaseColor", Color.Lerp(Color.white, Color.black, kl));
                yield return null;
            }

            HidePhone();
            if (frameMatte) frameMatte.SetMatteTint(Color.black);

            if (caption && !string.IsNullOrEmpty(phonesDownLine))
            {
                yield return caption.ShowEmphasis(phonesDownLine, 0.6f);
                yield return new WaitForSeconds(darkHold);
                yield return caption.Hide(0.6f);
            }
            else
            {
                yield return new WaitForSeconds(darkHold);
            }
        }

        /// <summary>Instantly remove the phone and restore the normal black frame (resets).</summary>
        public void HideImmediate()
        {
            StopNotifications();
            HidePhone();
            if (frameMatte) frameMatte.ResetPresentation();
        }

        // ───────────────────────────── internals ─────────────────────────────

        void PlacePhone()
        {
            Transform eye = viewer ? viewer.transform : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos = eye.position + fwd * phoneDistance + Vector3.down * phoneDrop;
            // Quads face -Z, so pointing +Z from the eye to the phone turns the screen toward the eye.
            phone.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - eye.position, Vector3.up));
        }

        void ConfigurePhoneCamera()
        {
            // The phone plays the same film shot: from the Director's viewpoint, letterboxed 2.39 in 16:9.
            if (viewpoints && viewpoints.IsValid(0))
            {
                Transform vp = viewpoints.viewpoints[0].transform;
                phoneCam.transform.SetPositionAndRotation(vp.position, vp.rotation);
            }

            float aspect = frameMatte ? frameMatte.aspectRatio : 2.39f;
            float frac = Mathf.Clamp01((16f / 9f) / aspect);
            phoneCam.rect = new Rect(0f, (1f - frac) * 0.5f, 1f, frac);

            float tanH = 0.55f;
            if (frameMatte && frameMatte.Anchor && viewpoints && viewpoints.IsValid(0))
            {
                float dist = Vector3.Dot(frameMatte.Anchor.position - viewpoints.viewpoints[0].transform.position,
                                         frameMatte.Anchor.forward);
                if (dist > 0.01f) tanH = frameMatte.FrameHalfWidth / dist;
            }
            phoneCam.fieldOfView = 2f * Mathf.Atan(tanH / aspect) * Mathf.Rad2Deg;

            // Clear the whole texture once so the letterbox bars are black.
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = prev;
        }

        IEnumerator NotificationLoop()
        {
            int i = 0;
            yield return new WaitForSeconds(0.8f);
            while (true)
            {
                string entry = alerts[i % alerts.Length];
                int bar = entry.IndexOf('|');
                bannerApp.text = bar >= 0 ? entry.Substring(0, bar) : "";
                bannerText.text = bar >= 0 ? entry.Substring(bar + 1) : entry;
                if (alertColors != null && alertColors.Length > 0)
                    bannerIcon.SetColor("_BaseColor", alertColors[i % alertColors.Length]);
                i++;
                banner.gameObject.SetActive(true);
                if (notificationSound) phoneSource.PlayOneShot(notificationSound, notificationVolume);

                // Drops in from the top edge with a little overshoot, like a real banner.
                Vector3 rest = bannerRest, from = bannerRest + Vector3.up * ScreenHeight * 0.18f;
                for (float t = 0f; t < 0.22f; t += Time.deltaTime)
                {
                    float k = t / 0.22f;
                    float back = 1f + 2.2f * Mathf.Pow(k - 1f, 3f) + 1.2f * Mathf.Pow(k - 1f, 2f);   // ease-out-back
                    banner.localPosition = Vector3.LerpUnclamped(from, rest, back);
                    banner.localScale = new Vector3(1f, Mathf.Clamp01(k * 1.6f), 1f);
                    yield return null;
                }
                banner.localPosition = rest;
                banner.localScale = Vector3.one;

                yield return new WaitForSeconds(Mathf.Max(0.2f, notificationInterval - 0.5f));
                banner.gameObject.SetActive(false);
                yield return new WaitForSeconds(0.35f);
            }
        }

        void StopNotifications()
        {
            if (notificationLoop != null) StopCoroutine(notificationLoop);
            notificationLoop = null;
            if (banner)
            {
                banner.gameObject.SetActive(false);
                banner.localScale = Vector3.one;
                banner.localPosition = bannerRest;
            }
        }

        void HidePhone()
        {
            if (phoneSource) phoneSource.Stop();
            if (phoneCam) phoneCam.enabled = false;
            if (phone) phone.SetActive(false);
            if (backdrop) backdrop.SetActive(false);
        }

        void OnDestroy()
        {
            if (phone) Destroy(phone);
            if (backdrop) Destroy(backdrop);
            if (rt) rt.Release();
        }
    }
}
