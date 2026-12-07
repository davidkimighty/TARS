using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    [RequireComponent(typeof(Rigidbody))]
    public class SampleMover : MonoBehaviour
    {
        [SerializeField] private Vector3 _travel = new Vector3(4f, 0f, 0f);
        [SerializeField, Min(0.01f)] private float _period = 6f;
        [SerializeField] private float _spinSpeed;

        private Rigidbody _rigidbody;
        private Vector3 _start;
        private Quaternion _startRotation;
        private float _time;

        private void Awake()
        {
            _rigidbody = GetComponent<Rigidbody>();
            _rigidbody.isKinematic = true;
            _start = _rigidbody.position;
            _startRotation = _rigidbody.rotation;
        }

        private void FixedUpdate()
        {
            _time += Time.fixedDeltaTime;
            _rigidbody.MovePosition(_start + _travel * Mathf.Sin(2f * Mathf.PI * _time / _period));
            _rigidbody.MoveRotation(Quaternion.AngleAxis(_spinSpeed * _time, Vector3.up) * _startRotation);
        }
    }
}
