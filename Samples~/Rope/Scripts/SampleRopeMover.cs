using UnityEngine;

namespace TARS.Ropes.Samples
{
    [RequireComponent(typeof(Rigidbody))]
    public class SampleRopeMover : MonoBehaviour
    {
        [SerializeField] private Rigidbody _rigidbody;
        [SerializeField] private Vector3 _travel = new Vector3(1.5f, 0f, 0f);
        [SerializeField, Min(0.01f)] private float _period = 5f;

        private Vector3 _origin;
        private float _time;

        private void Awake()
        {
            _rigidbody.isKinematic = true;
            _origin = _rigidbody.position;
        }

        private void FixedUpdate()
        {
            _time += Time.fixedDeltaTime;
            _rigidbody.MovePosition(_origin + _travel * Mathf.Sin(2f * Mathf.PI * _time / _period));
        }
    }
}
