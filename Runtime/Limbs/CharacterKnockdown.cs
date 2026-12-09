using System;
using TARS.Core;
using UnityEngine;

namespace TARS.Limbs
{
    [RequireComponent(typeof(PhysicsCharacter))]
    public class CharacterKnockdown : MonoBehaviour, IFixedStep
    {
        private enum State
        {
            Standing,
            Down,
            Rising
        }

        public event Action Fell;
        public event Action Recovered;

        [SerializeField, Min(0f)] private float _threshold = 2.5f;
        [SerializeField, Min(0f)] private float _downTime = 1.5f;
        [SerializeField, Min(0.01f)] private float _recoverTime = 0.75f;
        [SerializeField, Min(0f)] private float _calmSpeed = 1f;
        [SerializeField] private LimbHost _limbs;

        private PhysicsCharacter _body;
        private State _state;
        private float _time;
        private float _duration;

        public bool IsDown => _state == State.Down;
        public bool IsStanding => _state == State.Standing;

        private void Awake()
        {
            _body = GetComponent<PhysicsCharacter>();
        }

        private void OnEnable()
        {
            if (_limbs != null)
                _limbs.Hit += OnHit;
            SimulationLoop.Add(FixedPhase.Steer, this);
        }

        private void OnDisable()
        {
            if (_limbs != null)
                _limbs.Hit -= OnHit;
            SimulationLoop.Remove(FixedPhase.Steer, this);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.rigidbody != null)
                OnHit(collision.impulse.magnitude / _body.Rigidbody.mass);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            if (_state == State.Standing) return;
            _time += deltaTime;
            if (_state == State.Down)
            {
                _body.Strength = 0f;
                if (_time < _duration || (_calmSpeed > 0f && _body.Rigidbody.linearVelocity.sqrMagnitude > _calmSpeed * _calmSpeed)) return;
                _state = State.Rising;
                _time = 0f;
            }
            float strength = Mathf.Clamp01(_time / _recoverTime);
            _body.Strength = strength;
            if (strength < 1f) return;
            _state = State.Standing;
            Recovered?.Invoke();
        }

        public void Knock()
        {
            Knock(_downTime);
        }

        public void Knock(float duration)
        {
            bool fell = _state != State.Down;
            _duration = fell ? duration : Mathf.Max(_duration - _time, duration);
            _time = 0f;
            _state = State.Down;
            _body.Strength = 0f;
            if (fell)
                Fell?.Invoke();
        }

        private void OnHit(float speed)
        {
            if (_state != State.Down && speed >= _threshold)
                Knock(_downTime);
        }
    }
}
