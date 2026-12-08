using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace BeyondTheFrame
{
    /// <summary>
    /// The experience state machine (brief section 5, Scenes 01–06):
    ///
    ///   IDLE → PHONE_VIEW → PHONES_DOWN → DIRECTOR_FRAME → REVEAL → EXPLORE ⇄ NEW_PERSPECTIVE
    ///        → RETURN_FRAME → END → (IDLE)
    ///
    /// PHONE_VIEW / PHONES_DOWN (Scene 00) only run when a PhonesDownSequence is present and
    /// includePhoneOpening is on; otherwise a visit starts at DIRECTOR_FRAME as before.
    ///
    /// Coordinates the frame matte, viewpoints, fade, audio, gaze and title card, and raises
    /// events that the OSC broadcaster forwards to TouchDesigner.
    /// Manual mode: the visitor drives it with the controller.
    /// Guided mode: it auto-advances on timers (exhibition), controller input still works.
    /// </summary>
    public class ExperienceDirector : MonoBehaviour
    {
        [Header("Systems (auto-found if empty)")]
        public CinematicFrameMatte frameMatte;
        public ViewpointManager viewpoints;
        public ScreenFader fader;
        public SpatialAudioDirector audioDirector;
        public GazeInterestSystem gaze;
        public TitleCard titleCard;
        public PhonesDownSequence phoneSequence;

        [Header("Session")]
        [Tooltip("Go straight into the Director's Frame on Play. Off = wait in IDLE with a prompt.")]
        public bool autoBeginOnStart = true;
        [Tooltip("Auto-advance through the story on timers (exhibition mode).")]
        public bool guidedMode = false;
        [Tooltip("After the end card, return to IDLE for the next visitor.")]
        public bool loopAfterEnd = true;
        [Tooltip("Wait this long at launch so headset tracking settles before placing the viewer.")]
        public float trackingSettleTime = 0.75f;
        public bool logStateChanges = true;
        [Tooltip("Open each visit with the phone vs. 'as intended' comparison (needs a PhonesDownSequence).")]
        public bool includePhoneOpening = true;

        [Header("Timing (seconds)")]
        public float revealDuration = 5f;
        public float closeDuration = 3.5f;
        public float holdOnFrameBeforeEnd = 2f;
        public float endCardDuration = 6f;

        [Header("Guided mode timing (seconds)")]
        public float guidedPhoneViewTime = 8f;
        public float guidedDirectorFrameHold = 6f;
        public float guidedExploreTime = 25f;
        public float guidedPerspectiveTime = 15f;

        [Header("Copy")]
        public string idlePrompt = "Pull the trigger to begin";
        [TextArea] public string endMessage = "The movie doesn't end at the frame.";

        [Header("Events")]
        public UnityEvent<ExperienceState> onStateChanged = new UnityEvent<ExperienceState>();
        public UnityEvent onSessionStarted = new UnityEvent();

        public ExperienceState State { get; private set; } = ExperienceState.Idle;
        public bool IsTransitioning => busy;
        public float StateTime => Time.time - stateEnteredAt;
        public int SessionCount { get; private set; }

        public event Action<ExperienceState> StateChanged;
        public event Action<float> RevealProgressChanged;
        public event Action<int, string> ViewpointChanged;
        public event Action<int> SessionStarted;

        Coroutine routine;
        bool busy;
        bool hasSettled;
        float stateEnteredAt;

        // ───────────────────────────── lifecycle ─────────────────────────────

        void Awake()
        {
            if (!frameMatte) frameMatte = FindFirstObjectByType<CinematicFrameMatte>();
            if (!viewpoints) viewpoints = FindFirstObjectByType<ViewpointManager>();
            if (!fader) fader = FindFirstObjectByType<ScreenFader>();
            if (!audioDirector) audioDirector = FindFirstObjectByType<SpatialAudioDirector>();
            if (!gaze) gaze = FindFirstObjectByType<GazeInterestSystem>();
            if (!titleCard) titleCard = FindFirstObjectByType<TitleCard>();
            if (!phoneSequence) phoneSequence = FindFirstObjectByType<PhonesDownSequence>();
        }

        void OnEnable()
        {
            if (frameMatte) frameMatte.OpenAmountChanged += HandleOpenAmount;
            if (viewpoints) viewpoints.ViewpointChanged += HandleViewpoint;
        }

        void OnDisable()
        {
            if (frameMatte) frameMatte.OpenAmountChanged -= HandleOpenAmount;
            if (viewpoints) viewpoints.ViewpointChanged -= HandleViewpoint;
        }

        void Start()
        {
            if (!frameMatte || !viewpoints || !fader || viewpoints.Count == 0)
            {
                Debug.LogError("[BeyondTheFrame] Director needs a CinematicFrameMatte, ViewpointManager " +
                               "(with at least the Director's viewpoint) and ScreenFader.", this);
                enabled = false;
                return;
            }
            if (gaze) gaze.SetActive(false);
            frameMatte.SetOpen(0f);
            Run(autoBeginOnStart ? BeginRoutine() : IdleRoutine(), force: true);
        }

        void Update()
        {
            if (!guidedMode || busy) return;

            switch (State)
            {
                case ExperienceState.PhoneView when StateTime >= guidedPhoneViewTime:
                    PhonesDown();
                    break;
                case ExperienceState.DirectorFrame when StateTime >= guidedDirectorFrameHold:
                    Reveal();
                    break;
                case ExperienceState.Explore when StateTime >= guidedExploreTime:
                    if (viewpoints.Count > 1) NextPerspective(); else ReturnToFrame();
                    break;
                case ExperienceState.NewPerspective when StateTime >= guidedPerspectiveTime:
                    if (viewpoints.CurrentIndex < viewpoints.Count - 1) NextPerspective(); else ReturnToFrame();
                    break;
            }
        }

        // ───────────────────────────── commands ─────────────────────────────

        /// <summary>Main button: begin → phones down → reveal → trigger what you're looking at → restart.</summary>
        public void Advance()
        {
            if (busy) return;
            switch (State)
            {
                case ExperienceState.Idle:
                case ExperienceState.End:
                    BeginSession();
                    break;
                case ExperienceState.PhoneView:
                    PhonesDown();
                    break;
                case ExperienceState.DirectorFrame:
                    Reveal();
                    break;
                case ExperienceState.Explore:
                case ExperienceState.NewPerspective:
                    if (gaze) gaze.TriggerFocused();
                    break;
            }
        }

        public void BeginSession() => Run(BeginRoutine());

        /// <summary>Scene 00 → 01: put the phone down, lights down, the frame fades in.</summary>
        public void PhonesDown()
        {
            if (State == ExperienceState.PhoneView && phoneSequence) Run(PhonesDownRoutine());
        }

        public void Reveal()
        {
            if (State == ExperienceState.DirectorFrame) Run(RevealRoutine());
        }

        /// <summary>Toggle between the original composition and the expanded world.</summary>
        public void ToggleFrame()
        {
            if (State == ExperienceState.PhoneView) PhonesDown();
            else if (State == ExperienceState.DirectorFrame) Reveal();
            else if (State is ExperienceState.Explore or ExperienceState.NewPerspective) Run(CloseToFrameRoutine(false));
        }

        public void NextPerspective()
        {
            if (State is not (ExperienceState.Explore or ExperienceState.NewPerspective)) return;
            if (viewpoints.Count < 2)
            {
                Debug.Log("[BeyondTheFrame] No additional viewpoints configured.");
                return;
            }
            Run(PerspectiveRoutine());
        }

        /// <summary>Scene 06: return to the original composition, then the end card.</summary>
        public void ReturnToFrame()
        {
            if (State is ExperienceState.DirectorFrame or ExperienceState.Explore or ExperienceState.NewPerspective)
                Run(CloseToFrameRoutine(true));
        }

        /// <summary>Re-place the viewer on the current viewpoint (e.g. after the headset was re-worn).</summary>
        public void Recenter()
        {
            if (!busy) viewpoints.SnapTo(viewpoints.CurrentIndex);
        }

        /// <summary>Staff reset — interrupts anything.</summary>
        public void ResetToIdle() => Run(IdleRoutine(), force: true);

        // ───────────────────────────── routines ─────────────────────────────

        IEnumerator SettleOnce()
        {
            if (hasSettled) yield break;
            hasSettled = true;
            yield return new WaitForSeconds(trackingSettleTime);
        }

        IEnumerator IdleRoutine()
        {
            yield return SettleOnce();
            if (titleCard) yield return titleCard.Hide(0.3f);
            yield return fader.FadeTo(1f, 0.4f);
            if (phoneSequence) phoneSequence.HideImmediate();
            frameMatte.ResetPresentation();
            if (audioDirector) audioDirector.SetBedGain(1f);
            viewpoints.SnapTo(0);
            frameMatte.SetOpen(0f);
            SetState(ExperienceState.Idle);
            yield return fader.FadeTo(0f, 0.8f);
            if (titleCard && !string.IsNullOrEmpty(idlePrompt))
                yield return titleCard.Show(idlePrompt, 0.6f);
        }

        // Scene 01 — THE FRAME
        IEnumerator BeginRoutine()
        {
            yield return SettleOnce();
            if (titleCard) yield return titleCard.Hide(0.3f);
            yield return fader.FadeTo(1f, 0.3f);

            PointOfInterest.ResetAll();
            RevealSequence.ResetAll();
            if (phoneSequence) phoneSequence.HideImmediate();
            viewpoints.SnapTo(0);
            frameMatte.SetOpen(0f);

            bool phoneOpening = includePhoneOpening && phoneSequence && phoneSequence.isActiveAndEnabled;
            if (phoneOpening) phoneSequence.Show();
            else frameMatte.ResetPresentation();
            if (audioDirector) audioDirector.SetBedGain(phoneOpening ? 0f : 1f);

            SessionCount++;
            SessionStarted?.Invoke(SessionCount);
            onSessionStarted?.Invoke();
            SetState(phoneOpening ? ExperienceState.PhoneView : ExperienceState.DirectorFrame);

            yield return fader.FadeTo(0f, 1.2f);
            if (phoneOpening && titleCard && !string.IsNullOrEmpty(phoneSequence.introCaption))
                yield return titleCard.Show(phoneSequence.introCaption, 0.8f);
        }

        // Scene 00 → 01 — PHONES DOWN: phone drops, lights down, silence, the frame fades in
        IEnumerator PhonesDownRoutine()
        {
            if (titleCard) yield return titleCard.Hide(0.4f);
            SetState(ExperienceState.PhonesDown);
            yield return phoneSequence.PhonesDown(titleCard);

            SetState(ExperienceState.DirectorFrame);
            float d = Mathf.Max(0.01f, phoneSequence.frameFadeInDuration);
            for (float t = 0f; t < d; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / d);
                frameMatte.SetCinemaVisibility(k);
                if (audioDirector) audioDirector.SetBedGain(k);
                yield return null;
            }
            frameMatte.ResetPresentation();
            if (audioDirector) audioDirector.SetBedGain(1f);
        }

        // Scene 02 — THE REVEAL → Scene 03 — BEYOND THE FRAME
        IEnumerator RevealRoutine()
        {
            SetState(ExperienceState.Reveal);
            if (audioDirector) audioDirector.PlayRevealStinger();
            yield return frameMatte.AnimateTo(1f, revealDuration);
            SetState(ExperienceState.Explore);
        }

        // Scene 05 — NEW PERSPECTIVE
        IEnumerator PerspectiveRoutine()
        {
            int next = viewpoints.NextPerspectiveIndex();
            if (audioDirector) audioDirector.PlayViewpointTransition();
            yield return viewpoints.TransitionTo(next);
            SetState(ExperienceState.NewPerspective);
        }

        // Scene 06 — RETURN TO FRAME (+ end card if thenEnd)
        IEnumerator CloseToFrameRoutine(bool thenEnd)
        {
            if (viewpoints.CurrentIndex != 0)
            {
                if (audioDirector) audioDirector.PlayViewpointTransition();
                yield return viewpoints.TransitionTo(0);
            }

            // A mid-visit toggle is just "back to the Director's Frame". RETURN_FRAME is reserved for the
            // ending, so the projection only shows the tagline + QR when the visit is really over.
            SetState(thenEnd ? ExperienceState.ReturnFrame : ExperienceState.DirectorFrame);
            if (audioDirector) audioDirector.PlayReturnStinger();
            yield return frameMatte.AnimateTo(0f, closeDuration * frameMatte.OpenAmount);

            if (!thenEnd) yield break;

            yield return new WaitForSeconds(holdOnFrameBeforeEnd);
            SetState(ExperienceState.End);
            yield return fader.FadeTo(1f, 1.5f);
            if (titleCard) yield return titleCard.ShowEmphasis(endMessage, 1.2f);
            yield return new WaitForSeconds(endCardDuration);

            if (loopAfterEnd) yield return IdleRoutine();
        }

        // ───────────────────────────── plumbing ─────────────────────────────

        bool Run(IEnumerator body, bool force = false)
        {
            if (busy && !force) return false;
            if (routine != null) StopCoroutine(routine);
            busy = true;
            routine = StartCoroutine(RunWrapper(body));
            return true;
        }

        IEnumerator RunWrapper(IEnumerator body)
        {
            yield return body;
            busy = false;
            routine = null;
        }

        void SetState(ExperienceState s)
        {
            State = s;
            stateEnteredAt = Time.time;
            if (gaze) gaze.SetActive(s is ExperienceState.Explore or ExperienceState.NewPerspective);
            if (logStateChanges) Debug.Log($"[BeyondTheFrame] State → {s.ToWireName()}");
            StateChanged?.Invoke(s);
            onStateChanged?.Invoke(s);
        }

        void HandleOpenAmount(float v)
        {
            if (audioDirector) audioDirector.SetRevealProgress(v);
            RevealProgressChanged?.Invoke(v);
        }

        void HandleViewpoint(int index, Viewpoint vp) =>
            ViewpointChanged?.Invoke(index, vp ? vp.displayName : string.Empty);
    }
}
