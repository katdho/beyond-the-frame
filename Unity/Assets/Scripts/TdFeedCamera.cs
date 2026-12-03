using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// A flat (non-XR) camera that renders the environment for the TouchDesigner Frame Reveal:
    ///  • Option A: record it with Unity Recorder → assets/env_main.mp4 / env_persp.mp4
    ///  • Option B: send it live with KlakSpout → TD's spout_in
    ///
    /// It hides the headset-only layers (frame matte, fader, title card), because TD draws its own
    /// frame and tagline. With matchTdFrame on, it sets its field of view so the rectangle TD masks
    /// (ctrl.py frame_width_frac / env_zoom_closed) shows exactly what the headset's Director's Frame shows.
    ///
    /// Add it to an empty GameObject (a Camera is added automatically). Assign a 1920x1080
    /// RenderTexture asset to the Camera's Target Texture so the Recorder / Spout Sender can use it.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class TdFeedCamera : MonoBehaviour
    {
        public enum Mode
        {
            [Tooltip("Always render from one viewpoint (use for recording env_main / env_persp).")]
            FixedViewpoint,
            [Tooltip("Jump to whichever viewpoint the visitor is at (live feed).")]
            CurrentViewpoint,
            [Tooltip("Follow the visitor's head, smoothed and roll-free (live 'visitor perspective').")]
            SmoothedHead
        }

        public Mode mode = Mode.CurrentViewpoint;
        [Tooltip("For FixedViewpoint: 0 = Director's Frame (env_main), 1 = first perspective (env_persp).")]
        public int fixedViewpointIndex = 0;
        public float headSmoothing = 3f;

        [Header("References (auto-found if empty)")]
        public ViewpointManager viewpoints;
        public CinematicFrameMatte frameMatte;
        public Camera xrCamera;

        [Header("Match the TouchDesigner frame")]
        public bool matchTdFrame = true;
        [Tooltip("ctrl.py CONFIG['frame_width_frac']")]
        public float tdFrameWidthFrac = 0.62f;
        [Tooltip("ctrl.py CONFIG['env_zoom_closed']")]
        public float tdEnvZoomClosed = 1.12f;
        [Tooltip("Must match TD's out_w/out_h (1280x720 on the free licence).")]
        public Vector2Int outputSize = new Vector2Int(1920, 1080);

        [Header("Hide headset-only visuals")]
        [Tooltip("An unused layer. The matte, fader, title card and in-headset phone live on it and are culled " +
                 "from this camera. Keep it the same as PhonesDownSequence.headsetOnlyLayer.")]
        [Range(8, 30)] public int headsetOnlyLayer = MatteUtility.DefaultHeadsetOnlyLayer;

        Camera cam;

        void Awake()
        {
            cam = GetComponent<Camera>();
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            if (!viewpoints) viewpoints = FindFirstObjectByType<ViewpointManager>();
            if (!frameMatte) frameMatte = FindFirstObjectByType<CinematicFrameMatte>();
            if (!xrCamera) xrCamera = Camera.main;
            if (xrCamera == cam) Debug.LogError("[BeyondTheFrame] TdFeedCamera must not be the XR (MainCamera) camera.", this);

            if (!cam.targetTexture)
            {
                Debug.LogWarning("[BeyondTheFrame] TdFeedCamera has no Target Texture; creating one at runtime. " +
                                 "Assign a RenderTexture asset so Recorder / Spout Sender can reference it.", this);
                cam.targetTexture = new RenderTexture(outputSize.x, outputSize.y, 24) { name = "TD_Feed_Runtime" };
            }
        }

        void Start()
        {
            // Runs after every Awake, so the matte/fader spheres already exist under the XR camera.
            // The in-headset phone (PhonesDownSequence) lives on the same layer, so TD never shows it.
            MatteUtility.MoveHeadsetOnlyVisuals(xrCamera, headsetOnlyLayer);
            cam.cullingMask &= ~(1 << headsetOnlyLayer);
            SnapToTarget();
        }

        void LateUpdate()
        {
            if (mode == Mode.SmoothedHead && xrCamera)
            {
                Transform h = xrCamera.transform;
                Vector3 fwd = h.forward;
                Quaternion target = Quaternion.LookRotation(fwd, Vector3.up); // removes roll
                float k = 1f - Mathf.Exp(-headSmoothing * Time.deltaTime);
                transform.SetPositionAndRotation(Vector3.Lerp(transform.position, h.position, k),
                                                 Quaternion.Slerp(transform.rotation, target, k));
            }
            else
            {
                SnapToTarget();
            }

            if (matchTdFrame) ApplyTdFieldOfView();
        }

        void SnapToTarget()
        {
            if (!viewpoints || viewpoints.Count == 0) return;
            int i = mode == Mode.FixedViewpoint ? fixedViewpointIndex : viewpoints.CurrentIndex;
            if (!viewpoints.IsValid(i)) return;
            Transform vp = viewpoints.viewpoints[i].transform;
            transform.SetPositionAndRotation(vp.position, vp.rotation);
        }

        /// <summary>
        /// TD shows the source scaled by env_zoom_closed, with the frame covering frame_width_frac of
        /// the output width. So the frame spans (frac / zoom) of the source width, which must equal
        /// the frame's angular width as seen from the Director's viewpoint.
        /// </summary>
        void ApplyTdFieldOfView()
        {
            if (!frameMatte || !frameMatte.Anchor || !viewpoints || !viewpoints.IsValid(0)) return;
            Transform anchor = frameMatte.Anchor;
            float dist = Vector3.Dot(anchor.position - viewpoints.viewpoints[0].transform.position, anchor.forward);
            if (dist <= 0.01f) return;

            float tanFrame = frameMatte.FrameHalfWidth / dist;
            float tanHalfH = tanFrame * tdEnvZoomClosed / Mathf.Max(0.01f, tdFrameWidthFrac);
            float tanHalfV = tanHalfH * outputSize.y / Mathf.Max(1f, outputSize.x);
            cam.fieldOfView = 2f * Mathf.Atan(tanHalfV) * Mathf.Rad2Deg;
        }
    }
}
