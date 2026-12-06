using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace BeyondTheFrame
{
    /// <summary>
    /// FREE ROAM: explore the scene in the headset, or from the PC keyboard and mouse.
    /// Head tracking always works. Touching any movement key switches free roam on
    /// (it also opens the frame fully). Controllers need the toggle, so visitors
    /// stay on the filmmaker's viewpoints unless you switch it on.
    ///
    ///   Keyboard / mouse (click the Game view first)       Quest controllers
    ///   W A S D            move (where you're looking)     left thumbstick (after toggle)
    ///   ↑ ↓                move forward / back
    ///   ← →                turn                            right thumbstick ← → (snap 30°)
    ///   Q / E              down / up (switches to fly)     right thumbstick ↑ ↓ (fly mode)
    ///   Shift              6× faster                       either grip
    ///   Right mouse drag   look around (pitch only without a headset)
    ///   G                  walk ↔ fly                      right thumbstick click
    ///   L                  free roam on / off              left thumbstick click
    /// </summary>
    public class FreeRoam : MonoBehaviour
    {
        public XROrigin xrOrigin;
        public CinematicFrameMatte frameMatte;
        public bool startActive = false;
        [Tooltip("Keyboard/mouse movement works without pressing L first (switches free roam on automatically).")]
        public bool keyboardAlwaysOn = true;

        [Header("Movement")]
        public float speed = 4f;
        [Tooltip("Speed multiplier while a grip (or Shift) is held. The valley is big.")]
        public float fastMultiplier = 6f;
        public float verticalSpeed = 4f;
        public float snapTurnDegrees = 30f;
        [Tooltip("Keyboard turn speed, degrees per second.")]
        public float keyTurnSpeed = 90f;
        public float mouseSensitivity = 0.12f;
        [Tooltip("Walk: feet follow the terrain. Off = fly freely.")]
        public bool followGround = true;

        public bool IsActive { get; private set; }

        InputAction xrMove, xrLook, fast, toggle, mode, keyMove, keyArrows, keyFly;
        bool turnReady = true;
        float pitch;

        void Awake()
        {
            if (!xrOrigin) xrOrigin = FindFirstObjectByType<XROrigin>();
            if (!frameMatte) frameMatte = FindFirstObjectByType<CinematicFrameMatte>();

            xrMove = new InputAction("XRMove", InputActionType.Value);
            xrMove.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
            xrLook = new InputAction("XRTurnFly", InputActionType.Value);
            xrLook.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");

            keyMove = new InputAction("KeyMove", InputActionType.Value);
            keyMove.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            keyArrows = new InputAction("KeyArrows", InputActionType.Value);
            keyArrows.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            keyFly = new InputAction("KeyFly", InputActionType.Value);
            keyFly.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/q").With("Positive", "<Keyboard>/e");

            fast = new InputAction("Fast", InputActionType.Button);
            fast.AddBinding("<XRController>{LeftHand}/{GripButton}");
            fast.AddBinding("<XRController>{RightHand}/{GripButton}");
            fast.AddBinding("<Keyboard>/leftShift");
            fast.AddBinding("<Keyboard>/rightShift");

            toggle = new InputAction("ToggleFreeRoam", InputActionType.Button);
            toggle.AddBinding("<XRController>{LeftHand}/{Primary2DAxisClick}");
            toggle.AddBinding("<Keyboard>/l");

            mode = new InputAction("WalkFly", InputActionType.Button);
            mode.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
            mode.AddBinding("<Keyboard>/g");
        }

        InputAction[] All => new[] { xrMove, xrLook, fast, toggle, mode, keyMove, keyArrows, keyFly };
        void OnEnable() { foreach (var a in All) a.Enable(); }
        void OnDisable() { foreach (var a in All) a.Disable(); }

        void Start() { if (startActive) SetActive(true); }

        public void SetActive(bool on)
        {
            IsActive = on;
            if (on && frameMatte && frameMatte.OpenAmount < 1f) frameMatte.SetOpen(1f);   // see the whole world
            Debug.Log($"[BeyondTheFrame] Free roam {(on ? "ON" : "OFF")} ({(followGround ? "walk" : "fly")})");
        }

        void Update()
        {
            if (toggle.WasPressedThisFrame()) SetActive(!IsActive);
            if (!xrOrigin || !xrOrigin.Camera) return;

            Vector2 km = keyMove.ReadValue<Vector2>(), ka = keyArrows.ReadValue<Vector2>();
            float kf = keyFly.ReadValue<float>();
            bool rmb = Mouse.current != null && Mouse.current.rightButton.isPressed;
            bool keyboardUsed = km.sqrMagnitude > 0.01f || ka.sqrMagnitude > 0.01f || Mathf.Abs(kf) > 0.01f || rmb;
            if (keyboardAlwaysOn && keyboardUsed && !IsActive) SetActive(true);
            if (!IsActive) return;

            if (mode.WasPressedThisFrame())
            {
                followGround = !followGround;
                Debug.Log($"[BeyondTheFrame] Free roam: {(followGround ? "walk" : "fly")}");
            }
            if (Mathf.Abs(kf) > 0.01f && followGround) followGround = false;   // Q/E means you want to fly

            Transform cam = xrOrigin.Camera.transform;
            Transform rig = xrOrigin.transform;
            float dt = Time.deltaTime;
            float mult = fast.IsPressed() ? fastMultiplier : 1f;

            // move in the direction you're looking (flattened when walking)
            Vector2 m = xrMove.ReadValue<Vector2>() + km + new Vector2(0f, ka.y);
            if (m.sqrMagnitude > 1f) m.Normalize();
            if (m.sqrMagnitude > 0.02f)
            {
                Vector3 fwd = followGround ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : cam.forward;
                Vector3 right = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
                rig.position += (fwd * m.y + right * m.x) * speed * mult * dt;
            }

            // turning: controller snap turn, keyboard smooth turn, mouse drag
            Vector2 l = xrLook.ReadValue<Vector2>();
            if (turnReady && Mathf.Abs(l.x) > 0.7f)
            {
                xrOrigin.RotateAroundCameraUsingOriginUp(Mathf.Sign(l.x) * snapTurnDegrees);
                turnReady = false;
            }
            else if (Mathf.Abs(l.x) < 0.3f) turnReady = true;
            if (Mathf.Abs(ka.x) > 0.01f) xrOrigin.RotateAroundCameraUsingOriginUp(ka.x * keyTurnSpeed * dt);
            if (rmb)
            {
                Vector2 d = Mouse.current.delta.ReadValue() * mouseSensitivity;
                xrOrigin.RotateAroundCameraUsingOriginUp(d.x);
                if (!XRSettings.isDeviceActive && xrOrigin.CameraFloorOffsetObject)   // no headset: mouse also tilts the view
                {
                    pitch = Mathf.Clamp(pitch - d.y, -80f, 80f);
                    xrOrigin.CameraFloorOffsetObject.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
                }
            }

            // up / down
            float up = kf + (!followGround && Mathf.Abs(l.y) > 0.2f ? l.y : 0f);
            if (!followGround && Mathf.Abs(up) > 0.01f) rig.position += Vector3.up * up * verticalSpeed * mult * dt;

            // walking: keep your feet on the terrain
            if (followGround &&
                Physics.Raycast(new Vector3(cam.position.x, cam.position.y + 300f, cam.position.z), Vector3.down, out var hit, 2000f))
            {
                Vector3 p = rig.position;
                p.y = Mathf.Lerp(p.y, hit.point.y, 1f - Mathf.Exp(-10f * dt));
                rig.position = p;
            }
        }
    }
}
