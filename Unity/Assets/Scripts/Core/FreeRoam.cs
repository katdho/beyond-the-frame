using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BeyondTheFrame
{
    /// <summary>
    /// FREE ROAM: for exploring and checking the scene in the headset (or with the keyboard).
    /// Head tracking always works; this adds thumbstick movement. It's OFF by default so visitors
    /// stay on the filmmaker's viewpoints. Turning it on also opens the frame fully.
    ///
    ///   Toggle free roam       Left thumbstick click     L
    ///   Move                   Left thumbstick           W A S D (direction you're looking)
    ///   Turn (snap 30°)        Right thumbstick ←/→      ← / →
    ///   Up / down (fly mode)   Right thumbstick ↑/↓      ↑ / ↓
    ///   Move faster            Either grip               Left Shift
    ///   Walk ↔ fly             Right thumbstick click    G
    /// </summary>
    public class FreeRoam : MonoBehaviour
    {
        public XROrigin xrOrigin;
        public CinematicFrameMatte frameMatte;
        public bool startActive = false;

        [Header("Movement")]
        public float speed = 4f;
        [Tooltip("Speed multiplier while a grip (or Shift) is held. The valley is big.")]
        public float fastMultiplier = 6f;
        public float verticalSpeed = 4f;
        public float snapTurnDegrees = 30f;
        [Tooltip("Walk: feet follow the terrain. Off = fly freely.")]
        public bool followGround = true;

        public bool IsActive { get; private set; }

        InputAction move, look, fast, toggle, mode;
        bool turnReady = true;

        void Awake()
        {
            if (!xrOrigin) xrOrigin = FindFirstObjectByType<XROrigin>();
            if (!frameMatte) frameMatte = FindFirstObjectByType<CinematicFrameMatte>();

            move = new InputAction("Move", InputActionType.Value);
            move.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
            move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");

            look = new InputAction("TurnFly", InputActionType.Value);
            look.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
            look.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");

            fast = new InputAction("Fast", InputActionType.Button);
            fast.AddBinding("<XRController>{LeftHand}/{GripButton}");
            fast.AddBinding("<XRController>{RightHand}/{GripButton}");
            fast.AddBinding("<Keyboard>/leftShift");

            toggle = new InputAction("ToggleFreeRoam", InputActionType.Button);
            toggle.AddBinding("<XRController>{LeftHand}/{Primary2DAxisClick}");
            toggle.AddBinding("<Keyboard>/l");

            mode = new InputAction("WalkFly", InputActionType.Button);
            mode.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
            mode.AddBinding("<Keyboard>/g");
        }

        void OnEnable() { move.Enable(); look.Enable(); fast.Enable(); toggle.Enable(); mode.Enable(); }
        void OnDisable() { move.Disable(); look.Disable(); fast.Disable(); toggle.Disable(); mode.Disable(); }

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
            if (!IsActive || !xrOrigin || !xrOrigin.Camera) return;
            if (mode.WasPressedThisFrame())
            {
                followGround = !followGround;
                Debug.Log($"[BeyondTheFrame] Free roam: {(followGround ? "walk" : "fly")}");
            }

            Transform cam = xrOrigin.Camera.transform;
            Transform rig = xrOrigin.transform;
            float dt = Time.deltaTime;
            float mult = fast.IsPressed() ? fastMultiplier : 1f;

            // move in the direction you're looking (flattened when walking)
            Vector2 m = move.ReadValue<Vector2>();
            if (m.sqrMagnitude > 0.02f)
            {
                Vector3 fwd = followGround ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : cam.forward;
                Vector3 right = Vector3.ProjectOnPlane(cam.right, Vector3.up).normalized;
                rig.position += (fwd * m.y + right * m.x) * speed * mult * dt;
            }

            // right stick: snap turn left/right, fly up/down
            Vector2 l = look.ReadValue<Vector2>();
            if (turnReady && Mathf.Abs(l.x) > 0.7f)
            {
                xrOrigin.RotateAroundCameraUsingOriginUp(Mathf.Sign(l.x) * snapTurnDegrees);
                turnReady = false;
            }
            else if (Mathf.Abs(l.x) < 0.3f) turnReady = true;
            if (!followGround && Mathf.Abs(l.y) > 0.2f) rig.position += Vector3.up * l.y * verticalSpeed * mult * dt;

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
