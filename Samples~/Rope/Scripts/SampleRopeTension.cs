using UnityEngine;

namespace TARS.Ropes.Samples
{
    public class SampleRopeTension : MonoBehaviour
    {
        [SerializeField] private Rope _rope;
        [SerializeField] private Transform _gauge;
        [SerializeField, Min(1f)] private float _fullForce = 1000f;
        [SerializeField, Min(0f)] private float _smoothTime = 0.1f;

        private float _level;
        private float _rate;
        private bool _broken;

        private void OnEnable()
        {
            _rope.Broken += OnBroken;
        }

        private void OnDisable()
        {
            _rope.Broken -= OnBroken;
        }

        private void Update()
        {
            float target = _broken ? 0f : Mathf.Clamp01(_rope.MaxTension / _fullForce);
            Vector3 scale = _gauge.localScale;
            _level = Mathf.SmoothDamp(_level, target, ref _rate, _smoothTime);
            scale.y = _level;
            _gauge.localScale = scale;
        }

        private void OnBroken(Rope rope, Rope piece)
        {
            _broken = true;
        }
    }
}
