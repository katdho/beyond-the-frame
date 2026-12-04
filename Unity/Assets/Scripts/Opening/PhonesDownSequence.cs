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
        public Color roomColor = new Color(0.30f, 0.29f, 0.27f);

        [Header("Phone")]
        [Tooltip("Metres in front of the eyes.")]
        public float holdDistance = 0.42f;
        [Tooltip("Metres below eye level.")]
        public float holdDrop = 0.13f;
        [Tooltip("Screen width in metres (a large phone held landscape is ~0.15 m).")]
        public float screenWidth = 0.15f;
        public Vector2Int screenResolution = new Vector2Int(1280, 720);
        [Tooltip(">1 = over-bright, 'washed-out phone in a lit room' look.")]
        public float screenBrightness = 1.2f;
        [Tooltip("The film's sound as heard from the phone. It's filtered to sound like a small speaker automatically.")]
        public AudioClip phoneAudio;
        [Range(0f, 1f)] public float phoneAudioVolume = 0.5f;

        [Header("Notifications")]
        public bool showNotifications = true;
        public float notificationInterval = 1.8f;
        public string[] notifications =
        {
            "Group chat · 14 new messages",
            "Your order is out for delivery",
            "Reminder: reply to Sam",
            "Battery 20% · Low Power Mode?",
            "You were mentioned in a comment",
            "Breaking news alert",
        };
        public AudioClip notificationSound;
        [Range(0f, 1f)] public float notificationVolume = 0.6f;

        [Header("Phones down")]
        public float dropDuration = 0.9f;
        public float lightsDownDuration = 2.0f;
        [Tooltip("Silence in the dark before the frame appears.")]
        public float darkHold = 1.2f;
        public float frameFadeInDuration = 2.0f;
        public string introCaption = "This is how most films are watched.";
        public string phonesDownCaption = "Phones down.";

        [Header("Layers")]
        [Tooltip("Same layer as TdFeedCamera.headsetOnlyLayer.")]
        [Range(8, 30)] public int headsetOnlyLayer = MatteUtility.DefaultHeadsetOnlyLayer;

        public bool IsShowing => phone && phone.activeSelf;

        GameObject phone;
        Transform banner;
        TextMeshPro bannerText;
        Camera phoneCam;
        RenderTexture rt;
        AudioSource phoneSource;
        Coroutine notificationLoop;
        float ScreenHeight => screenWidth * 9f / 16f;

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
            float w = screenWidth, h = ScreenHeight;

            var bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Strip(bezel, "Bezel", new Vector3(0f, 0f, 0.0045f), new Vector3(w * 1.1f, h * 1.12f, 0.008f),
                  Unlit(new Color(0.04f, 0.04f, 0.05f), MatteUtility.PhoneQueue));

            rt = new RenderTexture(screenResolution.x, screenResolution.y, 24) { name = "BTF_PhoneScreen" };
            var screenMat = Unlit(Color.white * screenBrightness, MatteUtility.PhoneQueue + 1);
            screenMat.SetTexture("_BaseMap", rt);
            var screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Strip(screen, "Screen", Vector3.zero, new Vector3(w, h, 1f), screenMat);

            // Notification banner: a uniformly scaled root holding a background quad + text,
            // so the text is sized in metres and the whole banner can "pop" by scaling the root.
            banner = new GameObject("Notification").transform;
            banner.SetParent(phone.transform, false);
            banner.localPosition = new Vector3(0f, h * 0.33f, -0.001f);

            var bannerBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Strip(bannerBg, "Background", Vector3.zero, new Vector3(w * 0.92f, h * 0.2f, 1f),
                  Unlit(new Color(0.93f, 0.93f, 0.95f), MatteUtility.PhoneQueue + 2));
            bannerBg.transform.SetParent(banner, false);
            bannerBg.transform.localPosition = Vector3.zero;

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(banner, false);
            textGo.transform.localPosition = new Vector3(0f, 0f, -0.0005f);
            bannerText = textGo.AddComponent<TextMeshPro>();
            bannerText.rectTransform.sizeDelta = new Vector2(w * 0.86f, h * 0.17f);   // metres
            bannerText.enableAutoSizing = true;
            bannerText.fontSizeMin = 0.01f;
            bannerText.fontSizeMax = 0.15f;
            bannerText.alignment = TextAlignmentOptions.Center;
            bannerText.color = new Color(0.1f, 0.1f, 0.12f);
            bannerText.fontMaterial.renderQueue = MatteUtility.PhoneQueue + 3;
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
            ConfigurePhoneCamera();
            phone.SetActive(true);
            phoneCam.enabled = true;

            if (frameMatte)
            {
                frameMatte.SetMatteTint(roomColor);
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
            if (showNotifications && notifications.Length > 0) notificationLoop = StartCoroutine(NotificationLoop());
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
                if (frameMatte) frameMatte.SetMatteTint(Color.Lerp(roomColor, Color.black, kl));
                yield return null;
            }

            HidePhone();
            if (frameMatte) frameMatte.SetMatteTint(Color.black);

            if (caption && !string.IsNullOrEmpty(phonesDownCaption))
            {
                yield return caption.Show(phonesDownCaption, 0.6f);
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
            Vector3 pos = eye.position + fwd * holdDistance + Vector3.down * holdDrop;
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
                bannerText.text = notifications[i++ % notifications.Length];
                banner.gameObject.SetActive(true);
                if (notificationSound) phoneSource.PlayOneShot(notificationSound, notificationVolume);

                for (float t = 0f; t < 0.15f; t += Time.deltaTime)
                {
                    banner.localScale = new Vector3(1f, t / 0.15f, 1f);
                    yield return null;
                }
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
            }
        }

        void HidePhone()
        {
            if (phoneSource) phoneSource.Stop();
            if (phoneCam) phoneCam.enabled = false;
            if (phone) phone.SetActive(false);
        }

        void OnDestroy()
        {
            if (phone) Destroy(phone);
            if (rt) rt.Release();
        }
    }
}
