using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace BeyondTheFrame
{
    /// <summary>
    /// SCENE 04 — EXPLORE. Something in the environment worth noticing. Triggers when the viewer
    /// holds their gaze on it (dwell) or presses the trigger while looking at it.
    /// Wire onTriggered to a RevealSequence (or anything else) in the inspector.
    /// </summary>
    public class PointOfInterest : MonoBehaviour
    {
        internal static readonly List<PointOfInterest> All = new List<PointOfInterest>();

        [Tooltip("Sent to TouchDesigner as /btf/poi.")]
        public string id = "poi";
        [Tooltip("Where the viewer should look. Defaults to this transform.")]
        public Transform focusPoint;
        [Tooltip("How close to the centre of view (degrees) counts as looking at it.")]
        [Range(1f, 45f)] public float gazeAngle = 8f;
        [Tooltip("Seconds of steady gaze before it triggers by itself. 0 = controller only.")]
        public float dwellSeconds = 2f;
        public bool triggerOnce = true;
        public float cooldown = 3f;
        [Tooltip("Only active at this viewpoint index. -1 = any viewpoint.")]
        public int onlyAtViewpoint = -1;

        public UnityEvent onGazeEnter = new UnityEvent();
        public UnityEvent onGazeExit = new UnityEvent();
        public UnityEvent onTriggered = new UnityEvent();

        public float Dwell { get; internal set; }
        public float DwellProgress => dwellSeconds > 0f ? Mathf.Clamp01(Dwell / dwellSeconds) : 0f;
        public bool HasTriggered { get; private set; }
        public bool CanTrigger => !(triggerOnce && HasTriggered) && Time.time - lastTriggerTime >= cooldown;
        public Vector3 FocusPosition => focusPoint != null ? focusPoint.position : transform.position;

        float lastTriggerTime = -999f;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public bool IsAvailableAt(int viewpointIndex) =>
            isActiveAndEnabled && CanTrigger && (onlyAtViewpoint < 0 || onlyAtViewpoint == viewpointIndex);

        internal void SetGazed(bool gazed)
        {
            Dwell = 0f;
            if (gazed) onGazeEnter?.Invoke();
            else onGazeExit?.Invoke();
        }

        internal void Trigger()
        {
            HasTriggered = true;
            lastTriggerTime = Time.time;
            Dwell = 0f;
            onTriggered?.Invoke();
        }

        public void ResetPoi()
        {
            HasTriggered = false;
            Dwell = 0f;
            lastTriggerTime = -999f;
        }

        public static void ResetAll()
        {
            foreach (var p in All) p.ResetPoi();
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.5f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(FocusPosition, 1.5f);
        }
    }
}
