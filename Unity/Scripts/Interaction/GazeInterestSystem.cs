using System;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// Finds the PointOfInterest closest to the centre of view, accumulates dwell time and
    /// triggers it. Only runs while the director has it active (EXPLORE / NEW_PERSPECTIVE).
    /// </summary>
    public class GazeInterestSystem : MonoBehaviour
    {
        public Camera viewer;
        public ViewpointManager viewpointManager;

        public bool IsActive { get; private set; }
        public PointOfInterest Focused { get; private set; }

        /// <summary>Raised when any point of interest triggers.</summary>
        public event Action<PointOfInterest> Triggered;

        void Awake()
        {
            if (!viewer) viewer = Camera.main;
            if (!viewpointManager) viewpointManager = FindFirstObjectByType<ViewpointManager>();
        }

        public void SetActive(bool active)
        {
            IsActive = active;
            if (!active) SetFocus(null);
        }

        void Update()
        {
            if (!IsActive || !viewer) return;

            Transform cam = viewer.transform;
            int vp = viewpointManager ? viewpointManager.CurrentIndex : 0;
            PointOfInterest best = null;
            float bestAngle = float.MaxValue;

            for (int i = PointOfInterest.All.Count - 1; i >= 0; i--)
            {
                var p = PointOfInterest.All[i];
                if (!p.IsAvailableAt(vp)) continue;
                float angle = Vector3.Angle(cam.forward, p.FocusPosition - cam.position);
                if (angle <= p.gazeAngle && angle < bestAngle)
                {
                    best = p;
                    bestAngle = angle;
                }
            }

            SetFocus(best);

            if (Focused && Focused.dwellSeconds > 0f)
            {
                Focused.Dwell += Time.deltaTime;
                if (Focused.Dwell >= Focused.dwellSeconds) Fire(Focused);
            }
        }

        /// <summary>Trigger whatever the viewer is looking at (controller "reveal detail").</summary>
        public bool TriggerFocused()
        {
            if (!IsActive || !Focused || !Focused.CanTrigger) return false;
            Fire(Focused);
            return true;
        }

        void SetFocus(PointOfInterest p)
        {
            if (p == Focused) return;
            if (Focused) Focused.SetGazed(false);
            Focused = p;
            if (Focused) Focused.SetGazed(true);
        }

        void Fire(PointOfInterest p)
        {
            p.Trigger();
            Triggered?.Invoke(p);
            if (!p.CanTrigger) SetFocus(null);
        }
    }
}
