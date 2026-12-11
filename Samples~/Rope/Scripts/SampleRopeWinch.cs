using UnityEngine;

namespace TARS.Ropes.Samples
{
    public class SampleRopeWinch : MonoBehaviour
    {
        [SerializeField] private Rope _rope;
        [SerializeField, Min(0f)] private float _shortLength = 1f;
        [SerializeField, Min(0f)] private float _longLength = 3f;
        [SerializeField, Min(0f)] private float _speed = 0.5f;
        [SerializeField, Min(0f)] private float _pause = 1f;

        private float _wait;
        private bool _reelingIn = true;

        private void FixedUpdate()
        {
            bool arrived = _reelingIn ? _rope.Length <= _shortLength : _rope.Length >= _longLength;
            if (!arrived)
            {
                _rope.Reel(_reelingIn ? -_speed : _speed);
                return;
            }
            _rope.Reel(0f);
            _wait += Time.fixedDeltaTime;
            if (_wait < _pause) return;
            _wait = 0f;
            _reelingIn = !_reelingIn;
        }
    }
}
