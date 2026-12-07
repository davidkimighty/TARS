using System;
using TARS.Core;
using TARS.SoftBody;
using UnityEngine;

namespace TARS.Limbs
{
    public class SoftBodyLimbHost : LimbHost, IFixedStep
    {
        private const float MinLengthSqr = 1e-6f;
        private const float MinHeight = 0.3f;
        private const float MinWidth = 0.3f;
        private const float MaxWidth = 2f;

        [SerializeField] private Rigidbody _body;
        [SerializeField] private SoftBodyCluster _cluster;
        [SerializeField] private SoftBodyPosture _posture;
        [SerializeField] private SoftBodyMotor _motor;
        [SerializeField] private Transform[] _mounts = Array.Empty<Transform>();
        [SerializeField, Range(0f, 1f)] private float _fallStrength = 0.5f;
        [SerializeField, Range(0f, 1f)] private float _riseStrength = 0.9f;
        [SerializeField, Min(0f)] private float _turnSpeed = 360f;
        [SerializeField, Min(0f)] private float _turnThreshold = 0.3f;

        private Vector3[] _mountRest;
        private Vector3 _heading;
        private Vector3 _velocity;
        private Vector3 _targetPosition;
        private Quaternion _targetRotation;
        private float _mass;
        private float _restDepth;
        private float _restWidth;
        private bool _balanced;
        private bool _wasSleeping;
        private bool _started;

        public override Rigidbody Body => _body;
        public override ReadOnlySpan<Collider> Colliders => _cluster.Colliders;
        public override bool IsBalanced => _balanced;
        public override Vector3 Velocity => _velocity;
        public override Vector3 IntendedVelocity => _motor != null ? _motor.TargetVelocity : _velocity;
        public override float Mass => _mass;
        public override Vector3? GravityOverride => _cluster.GravityOverride;

        private void Awake()
        {
            _heading = transform.forward;
            _targetPosition = transform.position;
            _targetRotation = transform.rotation;
            _mountRest = new Vector3[_mounts.Length];
            for (int i = 0; i < _mounts.Length; i++)
                _mountRest[i] = _mounts[i].localPosition;
        }

        private void OnEnable()
        {
            _cluster.Relocated += FollowRelocation;
            if (_started)
                SimulationLoop.Add(FixedPhase.Host, this);
        }

        private void Start()
        {
            ReadOnlySpan<Rigidbody> bodies = _cluster.Bodies;
            for (int i = 0; i < bodies.Length; i++)
                _mass += bodies[i].mass;
            Measure(_cluster.Gravity.Up, out Vector3 center, out _, out _restDepth);
            _restWidth = Width(center, transform.right);
            _started = true;
            SimulationLoop.Add(FixedPhase.Host, this);
        }

        private void OnDisable()
        {
            _cluster.Relocated -= FollowRelocation;
            SimulationLoop.Remove(FixedPhase.Host, this);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            if (_cluster.IsSleeping)
            {
                _wasSleeping = true;
                return;
            }
            if (_wasSleeping)
            {
                _wasSleeping = false;
                WakeLimbs();
            }
            Vector3 up = _cluster.Gravity.Up;
            bool framed = _posture != null && _posture.isActiveAndEnabled && _posture.HasFrame;
            Vector3 frameUp = framed ? _posture.Rotation * Vector3.up : up;
            float strength = framed ? _posture.Strength : 0f;
            Measure(up, out Vector3 center, out _velocity, out float depth);
            _balanced = strength >= (_balanced ? _fallStrength : _riseStrength);
            Vector3 travel = Vector3.ProjectOnPlane(_velocity, up);
            if (travel.sqrMagnitude > _turnThreshold * _turnThreshold)
                _heading = Vector3.RotateTowards(_heading, travel.normalized, _turnSpeed * Mathf.Deg2Rad * deltaTime, 0f);
            Vector3 forward = Vector3.ProjectOnPlane(_heading, frameUp);
            _targetPosition = center + _velocity * deltaTime;
            _targetRotation = forward.sqrMagnitude > MinLengthSqr ? Quaternion.LookRotation(forward, frameUp) : Quaternion.FromToRotation(Vector3.up, frameUp);
            _body.MovePosition(_targetPosition);
            _body.MoveRotation(_targetRotation);
            float height = Mathf.Clamp(depth / _restDepth, MinHeight, 1f);
            float width = Mathf.Clamp(Width(center, _targetRotation * Vector3.right) / _restWidth, MinWidth, MaxWidth);
            for (int i = 0; i < _mounts.Length; i++)
            {
                Vector3 rest = _mountRest[i];
                _mounts[i].localPosition = new Vector3(rest.x * width, rest.y * height, rest.z);
            }
        }

        public override void Predict(float deltaTime, out Vector3 position, out Quaternion rotation)
        {
            position = _targetPosition;
            rotation = _targetRotation;
        }

        public override void AddImpulse(Vector3 impulse, Vector3 point)
        {
            ReadOnlySpan<Rigidbody> bodies = _cluster.Bodies;
            Vector3 share = impulse / bodies.Length;
            for (int i = 0; i < bodies.Length; i++)
                bodies[i].AddForce(share, ForceMode.Impulse);
            if (_cluster.IsSleeping)
                _cluster.Wake();
        }

        protected override void Ignore(Collider collider, bool collideWithBody)
        {
            _cluster.IgnoreCollider(collider, collideWithBody);
        }

        private void FollowRelocation(Relocation relocation)
        {
            Vector3 up = _cluster.Gravity.Up;
            Vector3 fromPosition = _body.position;
            Quaternion fromRotation = _body.rotation;
            Measure(up, out _targetPosition, out _velocity, out _);
            Vector3 forward = Vector3.ProjectOnPlane(relocation.ToRotation * Vector3.forward, up);
            if (forward.sqrMagnitude > MinLengthSqr)
            {
                _heading = forward.normalized;
                _targetRotation = Quaternion.LookRotation(forward, up);
            }
            _body.transform.SetPositionAndRotation(_targetPosition, _targetRotation);
            _body.position = _targetPosition;
            _body.rotation = _targetRotation;
            Relocate(new Relocation(fromPosition, fromRotation, _targetPosition, _targetRotation));
        }

        private void Measure(Vector3 up, out Vector3 center, out Vector3 velocity, out float depth)
        {
            ReadOnlySpan<Rigidbody> bodies = _cluster.Bodies;
            center = Vector3.zero;
            velocity = Vector3.zero;
            float lowest = float.MaxValue;
            for (int i = 0; i < bodies.Length; i++)
            {
                Vector3 position = bodies[i].position;
                center += position;
                velocity += bodies[i].linearVelocity;
                lowest = Mathf.Min(lowest, Vector3.Dot(position, up));
            }
            center /= bodies.Length;
            velocity /= bodies.Length;
            depth = Vector3.Dot(center, up) - lowest;
        }

        private float Width(Vector3 center, Vector3 axis)
        {
            ReadOnlySpan<Rigidbody> bodies = _cluster.Bodies;
            float widest = 0f;
            for (int i = 0; i < bodies.Length; i++)
                widest = Mathf.Max(widest, Mathf.Abs(Vector3.Dot(bodies[i].position - center, axis)));
            return widest + _cluster.Radius;
        }
    }
}
