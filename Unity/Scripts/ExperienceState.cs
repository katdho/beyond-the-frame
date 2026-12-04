namespace BeyondTheFrame
{
    /// <summary>
    /// The stages of the experience. The integer values are sent to TouchDesigner as
    /// /btf/state_index, so they can drive a Switch TOP index directly — keep them stable.
    /// </summary>
    public enum ExperienceState
    {
        Idle = 0,            // waiting for a visitor (frame shown with a prompt)
        DirectorFrame = 1,   // Scene 01 — the original composition only
        Reveal = 2,          // Scene 02 — the frame expands
        Explore = 3,         // Scene 03/04 — free look + interactions
        NewPerspective = 4,  // Scene 05 — a filmmaker-selected viewpoint
        ReturnFrame = 5,     // Scene 06 — the world closes back into the frame
        End = 6,             // tagline card
        // Added after 0–6 so existing /state_index values stay stable.
        PhoneView = 7,       // Scene 00 — the film on a bright phone, notifications, lights on
        PhonesDown = 8       // the ritual: phone goes down, lights go down, silence
    }

    public static class ExperienceStateExtensions
    {
        /// <summary>Upper-snake names used in the brief and on the OSC wire.</summary>
        public static string ToWireName(this ExperienceState state) => state switch
        {
            ExperienceState.Idle => "IDLE",
            ExperienceState.DirectorFrame => "DIRECTOR_FRAME",
            ExperienceState.Reveal => "REVEAL",
            ExperienceState.Explore => "EXPLORE",
            ExperienceState.NewPerspective => "NEW_PERSPECTIVE",
            ExperienceState.ReturnFrame => "RETURN_FRAME",
            ExperienceState.End => "END",
            ExperienceState.PhoneView => "PHONE_VIEW",
            ExperienceState.PhonesDown => "PHONES_DOWN",
            _ => state.ToString().ToUpperInvariant()
        };
    }
}
