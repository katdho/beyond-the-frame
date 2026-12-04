using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// A filmmaker-approved viewing position. By default the transform marks the viewer's
    /// EYE position and facing (see ViewpointManager.heightMode).
    /// </summary>
    public class Viewpoint : MonoBehaviour
    {
        public string displayName = "Viewpoint";
        [TextArea] public string filmmakerNote;
        public Color gizmoColor = new Color(0.3f, 0.8f, 1f, 1f);

        void OnDrawGizmos()
        {
            Gizmos.color = gizmoColor;
            Gizmos.DrawSphere(transform.position, 0.15f);
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.DrawFrustum(Vector3.zero, 60f, 2f, 0.1f, 1.78f);
        }
    }
}
