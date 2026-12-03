using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>Moves an object along waypoints — e.g. a herd crossing the valley after a reveal.</summary>
    public class SimplePathMover : MonoBehaviour
    {
        public Transform[] waypoints = new Transform[0];
        public float speed = 9f;
        public bool loop = false;
        public bool faceDirection = true;
        public float turnSpeed = 2f;
        public bool playOnEnable = false;

        int index;
        bool playing;
        bool initialized;
        Vector3 startPos;
        Quaternion startRot;

        void Awake() => CaptureStart();
        void OnEnable() { if (playOnEnable) Play(); }

        void CaptureStart()
        {
            if (initialized) return;
            initialized = true;
            startPos = transform.position;
            startRot = transform.rotation;
        }

        public void Play()
        {
            CaptureStart();
            index = 0;
            playing = waypoints.Length > 0;
        }

        public void Stop() => playing = false;

        public void ResetMover()
        {
            playing = false;
            if (initialized) transform.SetPositionAndRotation(startPos, startRot);
        }

        void Update()
        {
            if (!playing) return;
            Transform wp = waypoints[index];
            if (!wp) { Advance(); return; }

            Vector3 to = wp.position - transform.position;
            float step = speed * Time.deltaTime;

            if (faceDirection)
            {
                Vector3 flat = Vector3.ProjectOnPlane(to, Vector3.up);
                if (flat.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(flat),
                        1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
            }

            if (to.magnitude <= step) { transform.position = wp.position; Advance(); }
            else transform.position += to.normalized * step;
        }

        void Advance()
        {
            index++;
            if (index < waypoints.Length) return;
            if (loop) index = 0;
            else playing = false;
        }
    }
}
