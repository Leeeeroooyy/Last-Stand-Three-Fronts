using LastStand.Core;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>Масштаб интерфейса из настроек: меняет опорное разрешение CanvasScaler.</summary>
    [RequireComponent(typeof(CanvasScaler))]
    public sealed class UiScaleApplier : MonoBehaviour
    {
        private CanvasScaler scaler;
        private Vector2 baseResolution;

        private void Awake()
        {
            scaler = GetComponent<CanvasScaler>();
            baseResolution = scaler.referenceResolution;
        }

        private void OnEnable()
        {
            GameSettings.Changed += Apply;
            Apply();
        }

        private void OnDisable() => GameSettings.Changed -= Apply;

        private void Apply() => scaler.referenceResolution = baseResolution / GameSettings.UiScale;
    }
}
