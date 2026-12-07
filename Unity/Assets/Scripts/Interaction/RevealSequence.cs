using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace BeyondTheFrame
{
    /// <summary>
    /// A small "environmental reveal": enable objects, fire an Animator trigger, play a sound,
    /// bring up a light, start path movers. Call Play() from a PointOfInterest's onTriggered.
    /// Everything is restored by ResetSequence() at the start of each visitor session.
    /// </summary>
    public class RevealSequence : MonoBehaviour
    {
        static readonly List<RevealSequence> All = new List<RevealSequence>();

        public float delay = 0f;

        [Header("Objects")]
        public GameObject[] enableObjects = new GameObject[0];
        public GameObject[] disableObjects = new GameObject[0];

        [Header("Animation")]
        public Animator animator;
        public string animatorTrigger = "Reveal";
        public SimplePathMover[] pathMovers = new SimplePathMover[0];

        [Header("Audio")]
        public AudioSource audioSource;
        public AudioClip clip;

        [Header("Light")]
        public Light lightToRamp;
        public float lightTargetIntensity = 2f;
        public float lightRampSeconds = 2f;

        public UnityEvent onPlay = new UnityEvent();

        bool[] enableInitial, disableInitial;
        float lightInitial;
        Coroutine running;

        void Awake()
        {
            enableInitial = Capture(enableObjects);
            disableInitial = Capture(disableObjects);
            if (lightToRamp) lightInitial = lightToRamp.intensity;
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [ContextMenu("Play")]   // right-click the component in Play mode — handy when recording movies for TD
        public void Play()
        {
            if (running != null) StopCoroutine(running);
            running = StartCoroutine(PlayRoutine());
        }

        IEnumerator PlayRoutine()
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);

            foreach (var go in enableObjects) if (go) go.SetActive(true);
            foreach (var go in disableObjects) if (go) go.SetActive(false);
            if (animator && !string.IsNullOrEmpty(animatorTrigger)) animator.SetTrigger(animatorTrigger);
            foreach (var m in pathMovers) if (m) m.Play();
            if (audioSource) { if (clip) audioSource.PlayOneShot(clip); else audioSource.Play(); }
            onPlay?.Invoke();

            if (lightToRamp)
            {
                float start = lightToRamp.intensity;
                for (float t = 0f; t < lightRampSeconds; t += Time.deltaTime)
                {
                    lightToRamp.intensity = Mathf.Lerp(start, lightTargetIntensity, t / lightRampSeconds);
                    yield return null;
                }
                lightToRamp.intensity = lightTargetIntensity;
            }
            running = null;
        }

        public void ResetSequence()
        {
            if (running != null) { StopCoroutine(running); running = null; }
            Restore(enableObjects, enableInitial);
            Restore(disableObjects, disableInitial);
            foreach (var m in pathMovers) if (m) m.ResetMover();
            if (lightToRamp) lightToRamp.intensity = lightInitial;
            if (audioSource) audioSource.Stop();
        }

        public static void ResetAll()
        {
            foreach (var s in All) s.ResetSequence();
        }

        static bool[] Capture(GameObject[] objs)
        {
            var states = new bool[objs.Length];
            for (int i = 0; i < objs.Length; i++) states[i] = objs[i] && objs[i].activeSelf;
            return states;
        }

        static void Restore(GameObject[] objs, bool[] states)
        {
            if (states == null) return;
            for (int i = 0; i < objs.Length && i < states.Length; i++)
                if (objs[i]) objs[i].SetActive(states[i]);
        }
    }
}
