using System;
using System.Collections.Generic;
using UnityEngine;

namespace TARS.Core
{
    [RequireComponent(typeof(Rigidbody))]
    public class PhysicsCharacter : MonoBehaviour, IFixedStep
    {
        private const float MinAngle = 1e-4f;
        private const float MinLengthSqr = 1e-8f;
        private const float MinHeightChange = 1e-4f;
        private const float FarAway = 1000f;
        private const float CeilingMargin = 0.95f;
        private const float RestHeightError = 0.005f;
        private const float RestAngle = 1f;
        private const int HitCapacity = 8;

        private static PhysicsCharacterSettings _defaultSettings;

        [SerializeField] private PhysicsCharacterSettings _settings;

        private readonly List<CharacterModule> _modules = new List<CharacterModule>();
        private readonly HashSet<EntityId> _ignored = new HashSet<EntityId>();
        private Rigidbody _rigidbody;
        private CapsuleCollider _capsule;
        private Collider[] _colliders;
        private RaycastHit[] _hits = new RaycastHit[HitCapacity];
        private GroundInfo _ground;
        private GravityFrame _gravity = GravityFrame.From(Vector3.zero, Vector3.up);
        private Vector3? _gravityOverride;
        private Vector3 _lean;
        private Vector3 _facing;
        private int _facingPriority;
        private float _footDepth;
        private float _halfWidth;
        private float _standingHeight;
        private float _heightScale = 1f;
        private float _strength = 1f;
        private float _support = 1f;
        private float _carriedMass;
        private Vector3 _carriedInertia;
        private bool _carriesInertia;
        private float _massScale = 1f;
        private float _rideScale = 1f;
        private float _rideRaise;
        private float _angleError;
        private float _restTime;
        private bool _isSuspended;
        private bool _isResting;
        private bool _wasGrounded;
        private bool _usedGravity;

        public event Action<float> Landed;
        public event Action LeftGround;
        public event Action<Relocation> Relocated;

        public PhysicsCharacterSettings Settings => _settings;
        public Rigidbody Rigidbody => _rigidbody;
        public GroundInfo Ground => _ground;
        public bool IsGrounded => _ground.IsWalkable && !_isSuspended;
        public bool IsSuspended => _isSuspended;
        public bool IsResting => _isResting;
        public GravityFrame Gravity => _gravity;
        public Vector3 Up => _gravity.Up;
        public Vector3 Lean => _lean;
        public Vector3 Facing => _facing;
        public float FootDepth => _footDepth;
        public float HalfWidth => _halfWidth;
        public float HeightScale => _heightScale;
        public float RideScale => _rideScale;
        public float RideTarget => _footDepth + Mathf.Max(_settings.RideHeight * _rideScale, _rideRaise);
        public float MassScale => _massScale;
        internal int RegistryIndex { get; set; } = -1;
        internal int ProbeBatch { get; set; }
        internal int ProbeSlot { get; set; }
        internal bool IsProbing => !_isResting || !_rigidbody.IsSleeping();

        public float Strength
        {
            get => _strength;
            set
            {
                value = Mathf.Clamp01(value);
                if (value == _strength) return;
                _strength = value;
                Wake();
            }
        }

        public float Support
        {
            get => _support;
            set
            {
                value = Mathf.Clamp01(value);
                if (value == _support) return;
                _support = value;
                Wake();
            }
        }

        public float CarriedMass
        {
            get => _carriedMass;
            set
            {
                value = Mathf.Max(0f, value);
                if (value == _carriedMass) return;
                _carriedMass = value;
                Wake();
            }
        }

        public Vector3 CarriedInertia
        {
            get => _carriedInertia;
            set
            {
                value = Vector3.Max(Vector3.zero, value);
                if (value == _carriedInertia) return;
                _carriedInertia = value;
                _carriesInertia = value != Vector3.zero;
                Wake();
            }
        }

        public Vector3? GravityOverride
        {
            get => _gravityOverride;
            set
            {
                bool changed = value.HasValue != _gravityOverride.HasValue;
                _gravityOverride = value;
                if (changed && _rigidbody != null)
                    OverrideGravity(value.HasValue);
                Wake();
            }
        }

        private void Awake()
        {
            if (_settings == null)
                _settings = _defaultSettings != null ? _defaultSettings : _defaultSettings = ScriptableObject.CreateInstance<PhysicsCharacterSettings>();
            _rigidbody = GetComponent<Rigidbody>();
            _capsule = GetComponent<CapsuleCollider>();
            _colliders = GetComponentsInChildren<Collider>();
            if (_capsule != null)
                _standingHeight = _capsule.height;
            if (_gravityOverride.HasValue)
                OverrideGravity(true);
            _gravity = ReadGravity(GravityFrame.World);
            Physics.SyncTransforms();
            MeasureFoot();
        }

        private void OnEnable()
        {
            GroundProbes.Add(this);
            SimulationLoop.Add(FixedPhase.Body, this);
            Wake();
        }

        private void OnDisable()
        {
            GroundProbes.Remove(this);
            SimulationLoop.Remove(FixedPhase.Body, this);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            if (_isResting)
            {
                if (_rigidbody.IsSleeping()) return;
                _isResting = false;
            }
            _gravity = ReadGravity(SimulationLoop.Gravity);
            if (_gravityOverride.HasValue)
                _rigidbody.AddForce(_gravity.Gravity, ForceMode.Acceleration);
            _massScale = _carriedMass > 0f ? 1f + _carriedMass / _rigidbody.mass : 1f;
            Probe();
            _lean = Vector3.zero;
            _facing = Vector3.zero;
            _facingPriority = int.MinValue;
            _rideScale = 1f;
            _rideRaise = 0f;
            _isSuspended = false;
            for (int i = 0; i < _modules.Count; i++)
                _modules[i].Step(this, deltaTime);
            bool grounded = IsGrounded;
            if (grounded)
                Ride(_gravity.Strength, deltaTime);
            Straighten(_strength * (grounded ? 1f : _settings.AirStrength), grounded, deltaTime);
            ReportGround(grounded);
            Rest(grounded, deltaTime);
        }

        public void AddLean(Vector3 lean)
        {
            _lean += lean;
        }

        public void SetFacing(Vector3 direction, int priority = 0)
        {
            if (priority < _facingPriority) return;
            _facing = direction;
            _facingPriority = priority;
        }

        public void LimitRide(float scale)
        {
            _rideScale = Mathf.Min(_rideScale, Mathf.Max(0f, scale));
        }

        public void RaiseRide(float height)
        {
            _rideRaise = Mathf.Max(_rideRaise, height);
        }

        public void Suspend()
        {
            _isSuspended = true;
        }

        public void IgnoreCollider(Collider collider)
        {
            _ignored.Add(collider.GetEntityId());
        }

        public void Wake()
        {
            _restTime = 0f;
            if (!_isResting) return;
            _isResting = false;
            if (_rigidbody != null)
                _rigidbody.WakeUp();
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            Relocation relocation = new Relocation(transform.position, transform.rotation, position, rotation);
            transform.SetPositionAndRotation(position, rotation);
            _rigidbody.position = position;
            _rigidbody.rotation = rotation;
            if (!_rigidbody.isKinematic)
            {
                _rigidbody.linearVelocity = Vector3.zero;
                _rigidbody.angularVelocity = Vector3.zero;
            }
            _ground = default;
            _wasGrounded = false;
            for (int i = 0; i < _modules.Count; i++)
                _modules[i].Restart();
            Wake();
            Relocated?.Invoke(relocation);
        }

        public bool TrySetHeight(float scale)
        {
            if (_capsule == null || _capsule.direction != 1) return false;
            float height = Mathf.Max(_standingHeight * scale, _capsule.radius * 2f);
            float grow = height - _capsule.height;
            if (Mathf.Abs(grow) < MinHeightChange) return true;
            if (grow > 0f && IsBlockedAbove(grow)) return false;
            _capsule.height = height;
            _capsule.center += Vector3.up * (grow * 0.5f);
            _heightScale = height / _standingHeight;
            if (_rigidbody.automaticCenterOfMass)
                _rigidbody.ResetCenterOfMass();
            if (_rigidbody.automaticInertiaTensor)
                _rigidbody.ResetInertiaTensor();
            MeasureFoot();
            Wake();
            return true;
        }

        public void MeasureFoot()
        {
            Vector3 down = -transform.up;
            Vector3 right = transform.right;
            Vector3 center = _rigidbody.worldCenterOfMass;
            _footDepth = 0f;
            _halfWidth = 0f;
            for (int i = 0; i < _colliders.Length; i++)
            {
                Collider collider = _colliders[i];
                if (collider == null || !collider.enabled || collider.isTrigger || collider.attachedRigidbody != _rigidbody) continue;
                _footDepth = Mathf.Max(_footDepth, Vector3.Dot(collider.ClosestPoint(center + down * FarAway) - center, down));
                _halfWidth = Mathf.Max(_halfWidth, Vector3.Dot(collider.ClosestPoint(center + right * FarAway) - center, right));
            }
        }

        public bool Cast(Vector3 origin, Vector3 direction, float radius, float distance, out RaycastHit nearest)
        {
            int count = Physics.SphereCastNonAlloc(origin, radius, direction, _hits, distance, _settings.GroundMask, QueryTriggerInteraction.Ignore);
            while (count == _hits.Length)
            {
                _hits = new RaycastHit[_hits.Length * 2];
                count = Physics.SphereCastNonAlloc(origin, radius, direction, _hits, distance, _settings.GroundMask, QueryTriggerInteraction.Ignore);
            }
            nearest = default;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                if (!Accepts(hit) || found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return found;
        }

        internal bool Accepts(in RaycastHit hit)
        {
            return hit.distance > 0f && hit.collider.attachedRigidbody != _rigidbody && (_ignored.Count == 0 || !_ignored.Contains(hit.colliderEntityId));
        }

        internal void GetProbe(out Vector3 origin, out Vector3 direction, out float radius, out float distance)
        {
            origin = _rigidbody.worldCenterOfMass;
            direction = -ReadGravity(SimulationLoop.Gravity).Up;
            radius = Mathf.Min(_settings.ProbeRadius, _footDepth);
            distance = _footDepth + Mathf.Max(_settings.RideHeight, _rideRaise) + _settings.ProbeReach - radius;
        }

        private void Probe()
        {
            _ground = default;
            GetProbe(out Vector3 origin, out Vector3 direction, out float radius, out float distance);
            if (!GroundProbes.TryRead(this, out bool found, out RaycastHit hit))
                found = Cast(origin, direction, radius, distance, out hit);
            if (!found) return;
            Rigidbody body = hit.rigidbody;
            _ground.Distance = hit.distance + radius;
            _ground.Point = hit.point;
            _ground.Normal = hit.normal;
            _ground.Collider = hit.collider;
            _ground.Body = body;
            _ground.Velocity = body != null ? body.GetPointVelocity(hit.point) : Vector3.zero;
            _ground.AngularVelocity = body != null ? body.angularVelocity : Vector3.zero;
            _ground.IsWalkable = Vector3.Dot(hit.normal, _gravity.Up) >= Mathf.Cos(_settings.MaxSlope * Mathf.Deg2Rad);
        }

        private GravityFrame ReadGravity(in GravityFrame world)
        {
            return _gravityOverride.HasValue ? GravityFrame.From(_gravityOverride.Value, _gravity.Up) : world;
        }

        private void OverrideGravity(bool overridden)
        {
            if (overridden)
                _usedGravity = _rigidbody.useGravity;
            _rigidbody.useGravity = !overridden && _usedGravity;
        }

        private void Ride(float weight, float deltaTime)
        {
            float speed = Vector3.Dot(_rigidbody.linearVelocity - _ground.Velocity, _ground.Normal) / Vector3.Dot(_ground.Normal, _gravity.Up);
            float spring = PhysicsSpring.Acceleration(RideTarget - _ground.Distance, speed, _settings.RideFrequency, _settings.RideDampingRatio, deltaTime);
            float acceleration = Mathf.Clamp(spring + weight, 0f, _settings.MaxSupport * weight) * _strength * _support * _massScale;
            if (acceleration <= 0f) return;
            _rigidbody.AddForce(_gravity.Up * acceleration, ForceMode.Acceleration);
            Rigidbody ground = _ground.Body;
            if (ground != null && !ground.isKinematic)
                ground.AddForceAtPosition(_gravity.Up * (-acceleration * _rigidbody.mass), _ground.Point);
        }

        private void Straighten(float strength, bool grounded, float deltaTime)
        {
            Quaternion rotation = _rigidbody.rotation;
            Vector3 up = (_gravity.Up + _lean).normalized;
            Vector3 facing = Vector3.ProjectOnPlane(_facing, up);
            Quaternion target = facing.sqrMagnitude >= MinLengthSqr ? Quaternion.LookRotation(facing, up) : Quaternion.FromToRotation(rotation * Vector3.up, up) * rotation;
            Quaternion delta = target * Quaternion.Inverse(rotation);
            if (delta.w < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            _angleError = angle;
            if (strength <= 0f) return;
            Vector3 error = angle >= MinAngle ? axis * (angle * Mathf.Deg2Rad) : Vector3.zero;
            Vector3 angularVelocity = _rigidbody.angularVelocity;
            if (grounded)
                angularVelocity -= _gravity.Up * Vector3.Dot(_ground.AngularVelocity, _gravity.Up);
            Vector3 acceleration = PhysicsSpring.Acceleration(error, angularVelocity, _settings.Frequency, _settings.DampingRatio, deltaTime);
            Vector3 turn = Vector3.ClampMagnitude(acceleration, _settings.MaxAngularAcceleration) * strength;
            _rigidbody.AddTorque(turn, ForceMode.Acceleration);
            if (_carriesInertia)
                _rigidbody.AddTorque(rotation * Vector3.Scale(_carriedInertia, Quaternion.Inverse(rotation) * turn));
        }

        private void ReportGround(bool grounded)
        {
            if (grounded == _wasGrounded) return;
            _wasGrounded = grounded;
            if (grounded)
                Landed?.Invoke(Mathf.Max(0f, -Vector3.Dot(_rigidbody.linearVelocity - _ground.Velocity, _gravity.Up)));
            else
                LeftGround?.Invoke();
        }

        private void Rest(bool grounded, float deltaTime)
        {
            if (!_settings.AllowRest || !grounded || _ground.Body != null || _strength < 1f || !IsSettled() || !CanModulesRest())
            {
                _restTime = 0f;
                return;
            }
            _restTime += deltaTime;
            if (_restTime < _settings.RestDelay) return;
            _isResting = true;
            _rigidbody.Sleep();
        }

        private bool IsSettled()
        {
            float speed = _settings.RestSpeed * _settings.RestSpeed;
            return _rigidbody.linearVelocity.sqrMagnitude < speed && _rigidbody.angularVelocity.sqrMagnitude < speed && Mathf.Abs(RideTarget - _ground.Distance) < RestHeightError && _angleError < RestAngle;
        }

        private bool CanModulesRest()
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                if (!_modules[i].CanRest) return false;
            }
            return true;
        }

        private bool IsBlockedAbove(float grow)
        {
            float scale = transform.lossyScale.y;
            Vector3 top = transform.TransformPoint(_capsule.center + Vector3.up * (_capsule.height * 0.5f - _capsule.radius));
            return Cast(top, transform.up, _capsule.radius * scale * CeilingMargin, grow * scale, out _);
        }

        internal void Add(CharacterModule module)
        {
            if (!_modules.Contains(module))
                _modules.Add(module);
            Wake();
        }

        internal void Remove(CharacterModule module)
        {
            _modules.Remove(module);
            Wake();
        }
    }
}
