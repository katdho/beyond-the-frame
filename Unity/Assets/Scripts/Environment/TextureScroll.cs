using UnityEngine;

namespace BeyondTheFrame
{
    /// <summary>
    /// Scrolls a material's texture so water flows: rivers downstream, waterfalls downward,
    /// still water slowly. Uses its own copy of the material, so each object can flow differently.
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class TextureScroll : MonoBehaviour
    {
        [Tooltip("UV units per second. Rivers and falls run along V.")]
        public Vector2 speed = new Vector2(0f, -0.4f);
        public string textureProperty = "_BaseMap";

        Material mat;
        Vector2 baseOffset;

        void Start()
        {
            mat = GetComponent<Renderer>().material;
            if (mat && mat.HasProperty(textureProperty)) baseOffset = mat.GetTextureOffset(textureProperty);
            else enabled = false;
        }

        void Update()
        {
            var o = baseOffset + speed * Time.time;
            mat.SetTextureOffset(textureProperty, new Vector2(o.x % 1f, o.y % 1f));
        }
    }
}
