using UnityEngine;

namespace BlueTeamGames.CodeTogether
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class UserRobotTint : MonoBehaviour
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        [SerializeField] private Renderer _renderer;
        [SerializeField] private int _materialSlot;
        [SerializeField] private Renderer _outlineRenderer;
        [SerializeField] private Color _color = Color.white;

        private MaterialPropertyBlock _properties;
        public Color CurrentColor => _color;

        private void OnEnable() => SetColor(_color);

#if UNITY_EDITOR
        private void OnValidate()
        {
            // Validation can run off the main thread. Defer the renderer update.
            UnityEditor.EditorApplication.delayCall -= RefreshPreview;
            UnityEditor.EditorApplication.delayCall += RefreshPreview;
        }

        private void RefreshPreview()
        {
            if (this != null && isActiveAndEnabled) SetColor(_color);
        }
#endif

        public void SetColor(Color color)
        {
            _color = color;
            ApplyColor(_renderer, _materialSlot, color);
            ApplyColor(_outlineRenderer, 0, color);
        }

        private void ApplyColor(Renderer target, int materialSlot, Color color)
        {
            if (target == null) return;
            _properties ??= new MaterialPropertyBlock();
            target.GetPropertyBlock(_properties, materialSlot);
            _properties.SetColor(BaseColor, color);
            target.SetPropertyBlock(_properties, materialSlot);
        }
    }
}
