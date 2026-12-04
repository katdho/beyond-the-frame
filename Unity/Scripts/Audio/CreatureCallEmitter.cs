using System;
using System.Collections;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BeyondTheFrame
{
    /// <summary>
    /// Plays a random creature call every so often from a 3D AudioSource on this object
    /// (the herd, or a grazing dinosaur). Long "roar pack" files are fine: when a clip is longer
    /// than maxCallLength, a random section of it is played and faded out, so you hear one call,
    /// not the whole pack. Only runs while the object is active (the herd stays silent until revealed).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class CreatureCallEmitter : MonoBehaviour
    {
        public AudioClip[] calls = new AudioClip[0];
        [Tooltip("Seconds between calls (random in this range).")]
        public Vector2 interval = new Vector2(9f, 20f);
        public Vector2 pitchRange = new Vector2(0.75f, 1.0f);
        [Range(0f, 1f)] public float volume = 0.9f;
        [Tooltip("Clips longer than this play a random section of this length (seconds).")]
        public float maxCallLength = 4f;
        public float firstCallDelayMax = 6f;
        [Tooltip("Only call in these states (e.g. once the world is revealed). Empty = always.")]
        public ExperienceState[] activeStates = new ExperienceState[0];

        ExperienceDirector director;

        AudioSource src;
        float next;
        Coroutine playing;

        void OnEnable()
        {
            src = GetComponent<AudioSource>();
            if (!director) director = FindFirstObjectByType<ExperienceDirector>();
            next = Time.time + Random.Range(1.5f, Mathf.Max(1.5f, firstCallDelayMax));
        }

        void OnDisable()
        {
            if (playing != null) StopCoroutine(playing);
            playing = null;
            if (src) src.Stop();
        }

        void Update()
        {
            if (calls == null || calls.Length == 0 || Time.time < next || playing != null) return;
            if (activeStates.Length > 0 && director && Array.IndexOf(activeStates, director.State) < 0)
            {
                next = Time.time + 1f;   // quiet during the phone opening / framed film; check again shortly
                return;
            }
            var clip = calls[Random.Range(0, calls.Length)];
            next = Time.time + Random.Range(interval.x, interval.y);
            if (clip) playing = StartCoroutine(Play(clip));
        }

        IEnumerator Play(AudioClip clip)
        {
            src.clip = clip;
            src.loop = false;
            src.pitch = Random.Range(pitchRange.x, pitchRange.y);
            src.volume = volume;
            float length = clip.length;
            if (length > maxCallLength + 0.5f)
            {
                src.time = Random.Range(0f, length - maxCallLength);
                length = maxCallLength;
            }
            else
            {
                src.time = 0f;
            }
            src.Play();

            float wall = length / Mathf.Max(0.1f, src.pitch);
            float fade = Mathf.Min(0.6f, wall * 0.3f);
            yield return new WaitForSeconds(wall - fade);
            for (float t = 0f; t < fade; t += Time.deltaTime)
            {
                src.volume = volume * (1f - t / fade);
                yield return null;
            }
            src.Stop();
            src.volume = volume;
            playing = null;
        }
    }
}
