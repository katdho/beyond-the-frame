using System;
using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// ALTERNATIVE VIEWPOINTS (brief phase 06). Moves the XR Origin so the viewer's head lands
    /// exactly on a predefined Viewpoint, facing its direction, behind a fade. No free locomotion.
    /// Element 0 must be the Director's Frame viewpoint.
    /// </summary>
    public class ViewpointManager : MonoBehaviour
    {
        public enum HeightMode
        {
            [Tooltip("Viewpoint = eye position. Best for composed shots and seated demos.")]
            PlaceEyesAtViewpoint,
            [Tooltip("Viewpoint = floor position; the visitor's real head height is kept.")]
            KeepUserHeight
        }

        public XROrigin xrOrigin;
        public ScreenFader fader;
        [Tooltip("Element 0 = Director's Frame viewpoint. Others = new perspectives, in order.")]
        public List<Viewpoint> viewpoints = new List<Viewpoint>();
        public HeightMode heightMode = HeightMode.PlaceEyesAtViewpoint;

        [Header("Transition (seconds)")]
        public float fadeOutTime = 0.35f;
        public float holdTime = 0.15f;
        public float fadeInTime = 0.5f;

        public int CurrentIndex { get; private set; }
        public int Count => viewpoints.Count;
        public Viewpoint Current => IsValid(CurrentIndex) ? viewpoints[CurrentIndex] : null;

        public event Action<int, Viewpoint> ViewpointChanged;

        void Awake()
        {
            if (!xrOrigin) xrOrigin = FindFirstObjectByType<XROrigin>();
            if (!fader) fader = FindFirstObjectByType<ScreenFader>();
            if (!xrOrigin) Debug.LogError("[BeyondTheFrame] ViewpointManager needs an XR Origin in the scene.", this);
        }

        public bool IsValid(int index) => index >= 0 && index < viewpoints.Count && viewpoints[index];

        /// <summary>Cycles through the perspective viewpoints (1..n-1).</summary>
        public int NextPerspectiveIndex() => Count <= 1 ? 0 : (CurrentIndex % (Count - 1)) + 1;

        /// <summary>Fade out → move → fade in. Yield on it from a coroutine.</summary>
        public IEnumerator TransitionTo(int index)
        {
            if (!IsValid(index)) yield break;
            if (fader) yield return fader.FadeTo(1f, fadeOutTime);
            SnapTo(index);
            if (holdTime > 0f) yield return new WaitForSeconds(holdTime);
            if (fader) yield return fader.FadeTo(0f, fadeInTime);
        }

        /// <summary>Instantly place the viewer at a viewpoint (also used to recenter).</summary>
        public void SnapTo(int index)
        {
            if (!IsValid(index) || !xrOrigin || !xrOrigin.Camera) return;

            Viewpoint vp = viewpoints[index];
            Transform cam = xrOrigin.Camera.transform;
            Vector3 up = xrOrigin.transform.up;

            // 1) Yaw the rig around the head so the viewer faces the viewpoint's direction.
            Vector3 camFwd = Vector3.ProjectOnPlane(cam.forward, up);
            Vector3 targetFwd = Vector3.ProjectOnPlane(vp.transform.forward, up);
            if (camFwd.sqrMagnitude > 1e-4f && targetFwd.sqrMagnitude > 1e-4f)
                xrOrigin.RotateAroundCameraUsingOriginUp(Vector3.SignedAngle(camFwd, targetFwd, up));

            // 2) Translate the rig so the head lands on the viewpoint.
            Vector3 target = vp.transform.position;
            if (heightMode == HeightMode.KeepUserHeight)
                target += up * xrOrigin.CameraInOriginSpaceHeight;
            xrOrigin.MoveCameraToWorldLocation(target);

            CurrentIndex = index;
            ViewpointChanged?.Invoke(index, vp);
        }
    }
}
