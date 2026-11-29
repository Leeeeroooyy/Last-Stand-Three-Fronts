using UnityEngine;

namespace LastStand.UI
{
    /// <summary>Медленное «дыхание» камеры в меню: лёгкий сдвиг по кругу вокруг точки взгляда.</summary>
    public sealed class MenuCameraDrift : MonoBehaviour
    {
        [SerializeField] private Vector3 lookAt = new Vector3(-1.6f, 1.5f, 0f);
        [SerializeField] private float amplitude = 0.55f;
        [SerializeField] private float period = 18f;

        private Vector3 basePosition;

        private void Awake() => basePosition = transform.position;

        private void LateUpdate()
        {
            float a = Time.unscaledTime * Mathf.PI * 2f / period;
            transform.position = basePosition + new Vector3(Mathf.Sin(a), Mathf.Sin(a * 0.5f) * 0.25f, Mathf.Cos(a) * 0.4f) * amplitude;
            transform.LookAt(lookAt);
        }
    }
}
