using TARS.Core;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    public class SampleHop : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float _interval = 3f;

        private ILocomotion _locomotion;
        private float _time;

        private void Awake()
        {
            _locomotion = GetComponent<ILocomotion>();
        }

        private void FixedUpdate()
        {
            _time += Time.fixedDeltaTime;
            if (_time < _interval || _locomotion == null) return;
            _time = 0f;
            _locomotion.Jump();
        }
    }
}
