using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// A pterosaur (or bird) circling a point: a slow, slightly wobbly loop with banking,
    /// flapping in bursts and gliding in between. Works with the simple built-in flyer
    /// (two wing transforms) or with an animated model (its "Moving" bool is set on).
    /// </summary>
    public class CircleFlight : MonoBehaviour
    {
        public Vector3 centre;
        public float radius = 90f;
        [Tooltip("Metres per second along the loop.")]
        public float speed = 11f;
        [Tooltip("Up/down drift in metres.")]
        public float bob = 6f;
        public float phase;
        public bool clockwise;
        [Tooltip("The loop is an ellipse: depth radius = radius × this.")]
        public float squash = 0.8f;

        [Header("Wings (built-in flyer only)")]
        public Transform leftWing;
        public Transform rightWing;
        public float flapsPerSecond = 1.3f;
        public float flapAngle = 30f;
        [Tooltip("0 = always flapping, 1 = always gliding.")]
        [Range(0f, 1f)] public float glide = 0.55f;

        float wingAngle;

        void Start()
        {
            var anim = GetComponentInChildren<Animator>();
            if (anim) anim.SetBool("Moving", true);
        }

        void Update()
        {
            float dir = clockwise ? -1f : 1f;
            float t = Time.time;
            float a = phase + dir * t * speed / Mathf.Max(1f, radius);
            float y = Mathf.Sin(t * 0.23f + phase) * bob;
            var pos = centre + new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius * squash);
            var tangent = new Vector3(-Mathf.Sin(a) * radius, 0f, Mathf.Cos(a) * radius * squash) * dir;
            transform.position = pos;
            if (tangent.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.LookRotation(tangent.normalized, Vector3.up) * Quaternion.Euler(0f, 0f, 18f * dir);   // bank into the turn

            if (leftWing && rightWing)
            {
                bool flapping = Mathf.PerlinNoise(t * 0.25f, phase * 3.1f) > glide;
                float target = flapping ? Mathf.Sin(t * flapsPerSecond * 2f * Mathf.PI + phase) * flapAngle : 6f;
                wingAngle = Mathf.Lerp(wingAngle, target, 1f - Mathf.Exp(-Time.deltaTime * 10f));
                leftWing.localRotation = Quaternion.Euler(0f, 0f, -wingAngle);
                rightWing.localRotation = Quaternion.Euler(0f, 0f, wingAngle);
            }
        }
    }
}
