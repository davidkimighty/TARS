using TARS.Core;
using TARS.Limbs;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    [RequireComponent(typeof(PhysicsCharacter))]
    public class SampleKnockdown : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float _threshold = 2.5f;
        [SerializeField, Min(0f)] private float _downTime = 1.5f;
        [SerializeField, Min(0.01f)] private float _recoverTime = 0.75f;
        [SerializeField] private LimbHost _limbs;

        private PhysicsCharacter _body;
        private float _time = float.MaxValue;

        public bool IsDown => _time < _downTime;

        private void Awake()
        {
            _body = GetComponent<PhysicsCharacter>();
        }

        private void OnEnable()
        {
            _limbs.Hit += OnLimbHit;
        }

        private void FixedUpdate()
        {
            if (_time > _downTime + _recoverTime) return;
            _time += Time.fixedDeltaTime;
            _body.Strength = Mathf.Clamp01((_time - _downTime) / _recoverTime);
        }

        private void OnDisable()
        {
            _limbs.Hit -= OnLimbHit;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.rigidbody == null || IsDown) return;
            if (collision.impulse.magnitude / _body.Rigidbody.mass >= _threshold)
                _time = 0f;
        }

        private void OnLimbHit(float speed)
        {
            if (!IsDown && speed >= _threshold)
                _time = 0f;
        }
    }
}
