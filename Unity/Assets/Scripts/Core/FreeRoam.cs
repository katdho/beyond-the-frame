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
    ///
    /// Solid ground: you never go below the terrain (walking or flying), slopes steeper than
    /// Max Walk Slope stop you and you slide along them instead of through the hill, and you
    /// can't leave the edge of the terrain.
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

        [Header("Eye height without a headset")]
        [Tooltip("With no headset connected, the camera sits this high above your feet (a standing adult's eyes). " +
                 "With a headset, your real head height is used.")]
        public float desktopEyeHeight = 1.7f;

        [Header("Solid ground")]
        [Tooltip("Steeper slopes than this (degrees) block you when walking; you slide along them instead.")]
        public float maxWalkSlope = 42f;
        [Tooltip("When flying, keep your eyes at least this far above the ground.")]
        public float flyClearance = 1.0f;
        [Tooltip("Stay this far inside the terrain's edges.")]
        public float edgeMargin = 10f;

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

        // Without a headset the XR camera sits at floor level, so a knee-high rock fills the view.
        // Lift it to standing eye height (runs every frame, because the rig can reset it).
        void LateUpdate()
        {
            if (XRSettings.isDeviceActive || !xrOrigin || !xrOrigin.CameraFloorOffsetObject) return;
            var t = xrOrigin.CameraFloorOffsetObject.transform;
            var lp = t.localPosition;
            if (Mathf.Abs(lp.y - desktopEyeHeight) > 0.001f) t.localPosition = new Vector3(lp.x, desktopEyeHeight, lp.z);
        }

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
                Vector3 step = (fwd * m.y + right * m.x) * speed * mult * dt;
                rig.position += BlockSteep(cam.position, step);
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

            KeepInsideWorld(rig, cam);

            float ground;
            if (followGround && GroundAt(cam.position, out ground))
            {
                // walking: feet on the terrain; step up at once (never sink in), ease down slopes
                Vector3 p = rig.position;
                p.y = ground > p.y ? ground : Mathf.Lerp(p.y, ground, 1f - Mathf.Exp(-10f * dt));
                rig.position = p;
            }
            else if (!followGround && GroundAt(cam.position, out ground) && cam.position.y < ground + flyClearance)
            {
                // flying: you can skim a hill, but not dive into it
                rig.position += Vector3.up * (ground + flyClearance - cam.position.y);
            }
        }

        // ── solid ground ──

        /// <summary>Ground height under a point: the terrain if there is one, else whatever a ray hits.</summary>
        bool GroundAt(Vector3 pos, out float y)
        {
            var t = TerrainUnder(pos);
            if (t)
            {
                y = t.SampleHeight(pos) + t.transform.position.y;
                return true;
            }
            if (Physics.Raycast(new Vector3(pos.x, pos.y + 300f, pos.z), Vector3.down, out var hit, 2000f))
            {
                y = hit.point.y;
                return true;
            }
            y = 0f;
            return false;
        }

        static Terrain TerrainUnder(Vector3 pos)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var o = t.transform.position; var size = t.terrainData.size;
                if (pos.x >= o.x && pos.x <= o.x + size.x && pos.z >= o.z && pos.z <= o.z + size.z) return t;
            }
            return null;
        }

        /// <summary>
        /// Removes the part of a move that goes up a slope that's too steep (a cliff, a mountainside),
        /// so you slide along it. When flying high above the ground nothing is blocked.
        /// </summary>
        Vector3 BlockSteep(Vector3 from, Vector3 step)
        {
            Vector3 flat = new Vector3(step.x, 0f, step.z);
            if (flat.sqrMagnitude < 1e-8f) return step;
            Vector3 probe = from + flat.normalized * Mathf.Max(0.6f, flat.magnitude);
            var t = TerrainUnder(probe);
            if (!t || !GroundAt(from, out float here) || !GroundAt(probe, out float there)) return step;
            if (!followGround && there < from.y - flyClearance) return step;      // flying over it

            var size = t.terrainData.size; var o = t.transform.position;
            Vector3 n = t.terrainData.GetInterpolatedNormal((probe.x - o.x) / size.x, (probe.z - o.z) / size.z);
            float slope = Vector3.Angle(n, Vector3.up);
            if (slope <= maxWalkSlope || there <= here) return step;               // gentle, or going downhill

            Vector3 uphill = -new Vector3(n.x, 0f, n.z).normalized;               // the normal leans downhill
            float into = Vector3.Dot(flat, uphill);
            if (into <= 0f) return step;
            Vector3 slide = flat - uphill * into;                                  // keep only the sideways part
            return new Vector3(slide.x, followGround ? 0f : Mathf.Min(step.y, 0f), slide.z);
        }

        /// <summary>Don't walk or fly off the edge of the terrain.</summary>
        void KeepInsideWorld(Transform rig, Transform cam)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains.Length == 0) return;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var t in terrains)
            {
                var o = t.transform.position; var size = t.terrainData.size;
                minX = Mathf.Min(minX, o.x); minZ = Mathf.Min(minZ, o.z);
                maxX = Mathf.Max(maxX, o.x + size.x); maxZ = Mathf.Max(maxZ, o.z + size.z);
            }
            Vector3 c = cam.position;
            float dx = Mathf.Clamp(c.x, minX + edgeMargin, maxX - edgeMargin) - c.x;
            float dz = Mathf.Clamp(c.z, minZ + edgeMargin, maxZ - edgeMargin) - c.z;
            if (dx != 0f || dz != 0f) rig.position += new Vector3(dx, 0f, dz);
        }
    }
}
