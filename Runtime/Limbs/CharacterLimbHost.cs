using System;
using TARS.Core;
using UnityEngine;

namespace TARS.Limbs
{
    public class CharacterLimbHost : LimbHost, IFixedStep
    {
        private const float MaxTilt = 180f;
        private const float MinAngle = 1e-3f;

        [SerializeField] private PhysicsCharacter _character;
        [SerializeField] private CharacterMotor _motor;
        [SerializeField] private Collider[] _colliders = Array.Empty<Collider>();
        [SerializeField, Range(0f, 1f)] private float _fallStrength = 0.5f;
        [SerializeField, Range(0f, 1f)] private float _riseStrength = 0.9f;
        [SerializeField, Range(0f, MaxTilt)] private float _fallTilt = 50f;
        [SerializeField, Range(0f, MaxTilt)] private float _riseTilt = 20f;

        private bool _balanced = true;
        private bool _limbsAsleep;

        public override Rigidbody Body => _character.Rigidbody;
        public override ReadOnlySpan<Collider> Colliders => _colliders;
        public override bool IsBalanced => _balanced;
        public override Vector3 Velocity => _character.Rigidbody.linearVelocity;
        public override Vector3 IntendedVelocity => _motor != null ? _motor.TargetVelocity : _character.Rigidbody.linearVelocity;
        public override float Mass => _character.Rigidbody.mass;
        public override Vector3? GravityOverride => _character.GravityOverride;

        private void OnEnable()
        {
            _character.Relocated += Relocate;
            SimulationLoop.Add(FixedPhase.Host, this);
        }

        private void OnDisable()
        {
            _character.Relocated -= Relocate;
            SimulationLoop.Remove(FixedPhase.Host, this);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            float strength = _character.Strength;
            float tilt = Vector3.Angle(_character.Rigidbody.rotation * Vector3.up, _character.Up);
            _balanced = _balanced ? strength >= _fallStrength && tilt <= _fallTilt : strength >= _riseStrength && tilt <= _riseTilt;
            bool calm = !(_limbsAsleep && AreLimbsAwake()) && AreLimbsCalm(_character.Settings.RestSpeed);
            bool sleep = calm && _character.IsResting;
            if (!calm)
                _character.Wake();
            if (sleep && !_limbsAsleep)
                SleepLimbs();
            else if (!sleep && _limbsAsleep)
                WakeLimbs();
            _limbsAsleep = sleep;
        }

        public override void Predict(float deltaTime, out Vector3 position, out Quaternion rotation)
        {
            Rigidbody body = _character.Rigidbody;
            position = body.position + body.linearVelocity * deltaTime;
            Vector3 turn = body.angularVelocity * deltaTime;
            float angle = turn.magnitude;
            rotation = angle > MinAngle * Mathf.Deg2Rad ? Quaternion.AngleAxis(angle * Mathf.Rad2Deg, turn / angle) * body.rotation : body.rotation;
        }

        public override void AddImpulse(Vector3 impulse, Vector3 point)
        {
            _character.Rigidbody.AddForceAtPosition(impulse, point, ForceMode.Impulse);
            _character.Wake();
        }

        protected override void Ignore(Collider collider, bool collideWithBody)
        {
            _character.IgnoreCollider(collider);
            if (collideWithBody) return;
            for (int i = 0; i < _colliders.Length; i++)
                Physics.IgnoreCollision(_colliders[i], collider);
        }

        protected override void OnCarriedMassChanged()
        {
            _character.CarriedMass = CarriedMass;
            _character.CarriedInertia = CarriedInertia;
        }
    }
}
