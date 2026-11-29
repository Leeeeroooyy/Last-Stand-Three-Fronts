using LastStand.Core;
using TMPro;
using UnityEngine;

namespace LastStand.UI
{
    /// <summary>Счётчик кадров в углу экрана (включается в настройках интерфейса).</summary>
    public sealed class FpsCounterView : MonoBehaviour
    {
        [SerializeField] private TMP_Text label;

        private float timer;
        private int frames;

        private void OnEnable()
        {
            GameSettings.Changed += Apply;
            Apply();
        }

        private void OnDisable() => GameSettings.Changed -= Apply;

        private void Apply() => label.enabled = GameSettings.ShowFps;

        private void Update()
        {
            if (!label.enabled)
                return;
            frames++;
            timer += Time.unscaledDeltaTime;
            if (timer >= 0.5f)
            {
                label.SetText("{0:0} FPS", frames / timer);
                frames = 0;
                timer = 0f;
            }
        }
    }
}
