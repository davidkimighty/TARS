using TARS.Core;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    public class SampleSurge : MonoBehaviour
    {
        private const float MinPeriod = 0.1f;

        [SerializeField] private MoveToTarget _mover;
        [SerializeField, Min(0f)] private float _speed = 1.5f;
        [SerializeField, Range(0f, 1f)] private float _depth = 0.5f;
        [SerializeField, Min(MinPeriod)] private float _period = 1.2f;

        private float _time;

        private void FixedUpdate()
        {
            _time = Mathf.Repeat(_time + Time.fixedDeltaTime, _period);
            _mover.Speed = _speed * (1f + _depth * Mathf.Sin(2f * Mathf.PI * _time / _period));
        }
    }
}
