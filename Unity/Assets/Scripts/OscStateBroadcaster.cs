using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// UNITY → TOUCHDESIGNER (brief section 18, Option C). Sends experience state over OSC/UDP.
    /// Defaults target the Frame Reveal TD kit: 127.0.0.1:9000, no address prefix.
    ///
    ///   /state            s   "IDLE" | "DIRECTOR_FRAME" | "REVEAL" | ... | "END"
    ///   /state_index      i   0..6 (Unity enum order)
    ///   /reveal           f   0..1 frame open amount — TD kit uses it to drive the mask directly
    ///   /viewpoint        i   current viewpoint index
    ///   /viewpoint_name   s
    ///   /head             f f yaw, pitch (deg) relative to the frame's forward   (if enabled)
    ///   /gaze_uv          f f where the gaze hits the frame plane; original frame = -1..1
    ///   /poi              s   id of a point of interest that just triggered
    ///   /session          i   visitor session counter
    ///
    /// State is re-sent every heartbeatInterval so a restarted TouchDesigner resyncs.
    /// </summary>
    public class OscStateBroadcaster : MonoBehaviour
    {
        [Header("Sources (auto-found if empty)")]
        public ExperienceDirector director;
        public CinematicFrameMatte frameMatte;
        public GazeInterestSystem gaze;
        public Camera viewer;

        [Header("Network")]
        [Tooltip("IP of the TouchDesigner machine. 127.0.0.1 if it runs on this PC.")]
        public string host = "127.0.0.1";
        [Tooltip("9000 = the Frame Reveal TD kit's OSC In DAT.")]
        public int port = 9000;
        [Tooltip("Empty for the Frame Reveal TD kit (it listens for /state, /reveal, /session).")]
        public string addressPrefix = "";

        [Header("Streaming")]
        [Tooltip("Head pose at headPoseRate Hz. The TD kit doesn't use it yet, so leave off unless you add a visitor-perspective panel.")]
        public bool sendHeadPose = false;
        [Range(1f, 90f)] public float headPoseRate = 30f;
        public float heartbeatInterval = 1f;

        UdpClient client;
        IPEndPoint endpoint;
        float nextPose, nextHeartbeat;
        bool warned;

        void Awake()
        {
            if (!director) director = FindFirstObjectByType<ExperienceDirector>();
            if (!frameMatte) frameMatte = FindFirstObjectByType<CinematicFrameMatte>();
            if (!gaze) gaze = FindFirstObjectByType<GazeInterestSystem>();
            if (!viewer) viewer = Camera.main;
        }

        void OnEnable()
        {
            try
            {
                endpoint = new IPEndPoint(Resolve(host), port);
                client = new UdpClient();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[BeyondTheFrame] OSC disabled — {e.Message}", this);
                client = null;
            }

            if (director)
            {
                director.StateChanged += OnState;
                director.RevealProgressChanged += OnReveal;
                director.ViewpointChanged += OnViewpoint;
                director.SessionStarted += OnSession;
            }
            if (gaze) gaze.Triggered += OnPoi;
        }

        void OnDisable()
        {
            if (director)
            {
                director.StateChanged -= OnState;
                director.RevealProgressChanged -= OnReveal;
                director.ViewpointChanged -= OnViewpoint;
                director.SessionStarted -= OnSession;
            }
            if (gaze) gaze.Triggered -= OnPoi;
            client?.Close();
            client = null;
        }

        void Update()
        {
            if (client == null || !director) return;
            float now = Time.unscaledTime;

            if (heartbeatInterval > 0f && now >= nextHeartbeat)
            {
                nextHeartbeat = now + heartbeatInterval;
                OnState(director.State);
                if (frameMatte) Send("/reveal", frameMatte.OpenAmount);
            }

            if (sendHeadPose && viewer && frameMatte && frameMatte.Anchor && now >= nextPose)
            {
                nextPose = now + 1f / headPoseRate;
                SendHeadPose();
            }
        }

        void SendHeadPose()
        {
            Transform anchor = frameMatte.Anchor;
            Transform cam = viewer.transform;
            Vector3 d = anchor.InverseTransformDirection(cam.forward);

            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg;
            Send("/head", yaw, pitch);

            // Where the gaze ray crosses the frame plane, normalised to the original frame size.
            Vector3 o = anchor.InverseTransformPoint(cam.position);
            if (d.z > 1e-4f)
            {
                float t = -o.z / d.z;
                if (t > 0f)
                {
                    Vector3 hit = o + d * t;
                    Send("/gaze_uv", hit.x / frameMatte.FrameHalfWidth, hit.y / frameMatte.FrameHalfHeight);
                }
            }
        }

        void OnState(ExperienceState s)
        {
            Send("/state", s.ToWireName());
            Send("/state_index", (int)s);
        }

        void OnReveal(float v) => Send("/reveal", v);

        void OnViewpoint(int index, string vpName)
        {
            Send("/viewpoint", index);
            Send("/viewpoint_name", vpName ?? "");
        }

        void OnPoi(PointOfInterest p) => Send("/poi", p.id);
        void OnSession(int n) => Send("/session", n);

        /// <summary>Send any OSC message (address is appended to the prefix).</summary>
        public void Send(string address, params object[] args)
        {
            if (client == null) return;
            try
            {
                byte[] packet = OscEncoder.Encode(addressPrefix + address, args);
                client.Send(packet, packet.Length, endpoint);
            }
            catch (Exception e)
            {
                if (warned) return;
                warned = true;
                Debug.LogWarning($"[BeyondTheFrame] OSC send failed: {e.Message}", this);
            }
        }

        static IPAddress Resolve(string h)
        {
            if (IPAddress.TryParse(h, out var ip)) return ip;
            foreach (var a in Dns.GetHostAddresses(h))
                if (a.AddressFamily == AddressFamily.InterNetwork) return a;
            throw new Exception($"cannot resolve host '{h}'");
        }
    }

    /// <summary>Minimal OSC 1.0 message encoder (int32, float32, string, bool).</summary>
    public static class OscEncoder
    {
        public static byte[] Encode(string address, params object[] args)
        {
            var buf = new List<byte>(64);
            WriteString(buf, address);

            var tags = new StringBuilder(",");
            foreach (var a in args)
            {
                tags.Append(a switch
                {
                    int _ => 'i',
                    float _ => 'f',
                    string _ => 's',
                    bool b => b ? 'T' : 'F',
                    _ => throw new ArgumentException($"Unsupported OSC argument type: {a?.GetType()}")
                });
            }
            WriteString(buf, tags.ToString());

            foreach (var a in args)
            {
                switch (a)
                {
                    case int i: WriteInt(buf, i); break;
                    case float f: WriteInt(buf, BitConverter.ToInt32(BitConverter.GetBytes(f), 0)); break;
                    case string s: WriteString(buf, s); break;
                    // bools carry no payload
                }
            }
            return buf.ToArray();
        }

        static void WriteString(List<byte> buf, string s)
        {
            buf.AddRange(Encoding.ASCII.GetBytes(s));
            buf.Add(0);
            while (buf.Count % 4 != 0) buf.Add(0);
        }

        static void WriteInt(List<byte> buf, int v)
        {
            buf.Add((byte)(v >> 24));
            buf.Add((byte)(v >> 16));
            buf.Add((byte)(v >> 8));
            buf.Add((byte)v);
        }
    }
}
