using UnityEngine;
using UnityEngine.InputSystem;

namespace BeyondTheFrame
{
    /// <summary>
    /// Maps Quest controllers + keyboard (for desktop testing / staff) to director commands.
    /// Bindings are created in code so no Input Action asset is needed; assign the optional
    /// overrides to use actions from your own asset instead.
    ///
    ///   Begin / Phones down / Reveal /     Right or left trigger   Space
    ///   trigger what you look at
    ///   Toggle original ⇄ expanded          Right A                 F
    ///   Next viewpoint                      Right B                 V
    ///   Return to frame (ending)            Left X                  R
    ///   Recenter on current viewpoint       Left Y                  C
    ///   Reset to idle (staff)               Left menu               Backspace
    /// </summary>
    public class ExperienceInput : MonoBehaviour
    {
        public ExperienceDirector director;
        public bool keyboardShortcuts = true;

        [Header("Optional overrides")]
        public InputActionReference advanceOverride;
        public InputActionReference toggleFrameOverride;
        public InputActionReference nextViewpointOverride;
        public InputActionReference returnOverride;
        public InputActionReference recenterOverride;
        public InputActionReference resetOverride;

        InputAction advance, toggleFrame, nextViewpoint, returnToFrame, recenter, reset;

        void Awake()
        {
            if (!director) director = FindFirstObjectByType<ExperienceDirector>();

            advance = Make(advanceOverride, "Advance", "<Keyboard>/space",
                "<XRController>{RightHand}/{TriggerButton}", "<XRController>{LeftHand}/{TriggerButton}");
            toggleFrame = Make(toggleFrameOverride, "ToggleFrame", "<Keyboard>/f",
                "<XRController>{RightHand}/{PrimaryButton}");
            nextViewpoint = Make(nextViewpointOverride, "NextViewpoint", "<Keyboard>/v",
                "<XRController>{RightHand}/{SecondaryButton}");
            returnToFrame = Make(returnOverride, "ReturnToFrame", "<Keyboard>/r",
                "<XRController>{LeftHand}/{PrimaryButton}");
            recenter = Make(recenterOverride, "Recenter", "<Keyboard>/c",
                "<XRController>{LeftHand}/{SecondaryButton}");
            reset = Make(resetOverride, "Reset", "<Keyboard>/backspace",
                "<XRController>{LeftHand}/{MenuButton}");
        }

        InputAction Make(InputActionReference overrideRef, string actionName, string key, params string[] xrBindings)
        {
            if (overrideRef && overrideRef.action != null) return overrideRef.action;
            var a = new InputAction(actionName, InputActionType.Button);
            foreach (var b in xrBindings) a.AddBinding(b);
            if (keyboardShortcuts) a.AddBinding(key);
            return a;
        }

        void OnEnable()
        {
            advance.performed += OnAdvance;
            toggleFrame.performed += OnToggle;
            nextViewpoint.performed += OnNext;
            returnToFrame.performed += OnReturn;
            recenter.performed += OnRecenter;
            reset.performed += OnReset;
            advance.Enable(); toggleFrame.Enable(); nextViewpoint.Enable();
            returnToFrame.Enable(); recenter.Enable(); reset.Enable();
        }

        void OnDisable()
        {
            advance.performed -= OnAdvance;
            toggleFrame.performed -= OnToggle;
            nextViewpoint.performed -= OnNext;
            returnToFrame.performed -= OnReturn;
            recenter.performed -= OnRecenter;
            reset.performed -= OnReset;
        }

        void OnAdvance(InputAction.CallbackContext _) => director?.Advance();
        void OnToggle(InputAction.CallbackContext _) => director?.ToggleFrame();
        void OnNext(InputAction.CallbackContext _) => director?.NextPerspective();
        void OnReturn(InputAction.CallbackContext _) => director?.ReturnToFrame();
        void OnRecenter(InputAction.CallbackContext _) => director?.Recenter();
        void OnReset(InputAction.CallbackContext _) => director?.ResetToIdle();
    }
}
