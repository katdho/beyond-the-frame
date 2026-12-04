using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// AUDIO (brief phase 07). While framed, the viewer hears a 2D "cinema" bed. As the frame
    /// opens, the bed ducks and 3D world sources (wind, water, distant wildlife) fade in so
    /// sound becomes spatial along with the image. Use original or properly licensed clips only.
    /// </summary>
    public class SpatialAudioDirector : MonoBehaviour
    {
        [Header("Frame bed (the 'cinema' mix)")]
        [Tooltip("2D sources heard like a film soundtrack in the Director's Frame (spatialBlend forced to 0).")]
        public AudioSource[] frameBed = new AudioSource[0];
        [Range(0f, 1f)] public float bedLevelWhenOpen = 0.3f;

        [Header("World (spatial) sources")]
        [Tooltip("3D sources placed in the environment (spatialBlend forced to 1). Faded in by the reveal.")]
        public AudioSource[] worldSources = new AudioSource[0];
        [Range(0f, 1f)] public float worldLevelWhenFramed = 0f;

        [Header("Transition one-shots")]
        public AudioSource oneShotSource;
        public AudioClip revealStinger;
        public AudioClip viewpointTransition;
        public AudioClip returnStinger;
        [Range(0f, 1f)] public float oneShotVolume = 0.8f;

        [Tooltip("Smoothing time for level changes (seconds).")]
        public float smoothing = 0.15f;

        float[] bedBase, worldBase;
        float target, current, velocity;
        float bedGain = 1f;

        /// <summary>Extra gain on the frame bed: 0 while the film plays on the phone, 1 once phones are down.</summary>
        public void SetBedGain(float gain) => bedGain = Mathf.Clamp01(gain);

        void Awake()
        {
            bedBase = Prepare(frameBed, 0f);
            worldBase = Prepare(worldSources, 1f);
            if (!oneShotSource)
            {
                oneShotSource = gameObject.AddComponent<AudioSource>();
                oneShotSource.playOnAwake = false;
                oneShotSource.spatialBlend = 0f;
            }
            ApplyLevels(0f);
        }

        static float[] Prepare(AudioSource[] sources, float spatialBlend)
        {
            var baseVolumes = new float[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                var s = sources[i];
                if (!s) continue;
                baseVolumes[i] = s.volume;
                s.spatialBlend = spatialBlend;
                if (s.clip && !s.isPlaying) s.Play();
            }
            return baseVolumes;
        }

        void Update()
        {
            current = Mathf.SmoothDamp(current, target, ref velocity, smoothing);
            ApplyLevels(current);
        }

        /// <summary>0 = framed, 1 = fully open. Called by the ExperienceDirector.</summary>
        public void SetRevealProgress(float progress) => target = Mathf.Clamp01(progress);

        void ApplyLevels(float p)
        {
            float bed = Mathf.Lerp(1f, bedLevelWhenOpen, p) * bedGain;
            float world = Mathf.Lerp(worldLevelWhenFramed, 1f, p);
            for (int i = 0; i < frameBed.Length; i++) if (frameBed[i]) frameBed[i].volume = bedBase[i] * bed;
            for (int i = 0; i < worldSources.Length; i++) if (worldSources[i]) worldSources[i].volume = worldBase[i] * world;
        }

        public void PlayRevealStinger() => PlayOneShot(revealStinger);
        public void PlayViewpointTransition() => PlayOneShot(viewpointTransition);
        public void PlayReturnStinger() => PlayOneShot(returnStinger);

        void PlayOneShot(AudioClip clip)
        {
            if (clip && oneShotSource) oneShotSource.PlayOneShot(clip, oneShotVolume);
        }
    }
}
