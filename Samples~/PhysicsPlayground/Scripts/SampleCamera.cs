using TARS.Core;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    public class SampleCamera : MonoBehaviour
    {
        [SerializeField] private Vector3 _offset = new Vector3(0f, 7f, -10f);
        [SerializeField, Min(0f)] private float _smoothTime = 0.15f;

        private ILocomotion _target;
        private Vector3 _velocity;

        private void LateUpdate()
        {
            if (!(_target is Component component) || component == null) return;
            transform.position = Vector3.SmoothDamp(transform.position, _target.Position + _offset, ref _velocity, _smoothTime);
            transform.rotation = Quaternion.LookRotation(-_offset);
        }

        public void Follow(ILocomotion target)
        {
            _target = target;
        }
    }
}
