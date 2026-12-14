using UnityEngine;

namespace LastStand.Heroes
{
    /// <summary>Короткая вспышка света у святилища, затем объект удаляется.</summary>
    public sealed class SoulBlessingFlash : MonoBehaviour
    {
        private const float Duration = 1.2f;
        private Light flash;
        private float t;

        private void Awake() => flash = GetComponent<Light>();

        private void Update()
        {
            t += Time.deltaTime;
            float k = t / Duration;
            if (flash != null)
                flash.intensity = 9f * Mathf.Sin(Mathf.Clamp01(k) * Mathf.PI);
            if (k >= 1f)
                Destroy(gameObject);
        }
    }
}
