using System;
using TARS.Core;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.SoftBody
{
    public class SoftBodyCluster : MonoBehaviour, IFixedStep
    {
        private const float GizmoStrain = 0.25f;
        private const float GroundedBodies = 3f;

        private static readonly Color RestColor = new Color(0.35f, 0.85f, 0.45f);
        private static readonly Color StretchedColor = new Color(0.95f, 0.3f, 0.25f);
        private static readonly Color SquashedColor = new Color(0.25f, 0.5f, 1f);
        private static readonly Color BodyColor = new Color(1f, 1f, 1f, 0.25f);

        public event Action<Relocation> Relocated;

        [SerializeField] private SoftBodyShape _shape;
        [SerializeField] private SoftBodySettings _settings;

        private SoftBodyState _state;
        private SoftBodyController[] _controllers;
        private NativeArray<SoftBodySpring> _springs;
        private NativeArray<SoftBodyCellLimit> _cellLimits;
        private Vector3? _gravityOverride;
        private float _quietTime;
        private bool _collisionsIgnored;
        private bool _sleeping;

        public SoftBodyShape Shape => _shape;
        public ReadOnlySpan<Rigidbody> Bodies => _state?.Bodies;
        public ReadOnlySpan<Collider> Colliders => _state != null ? new ReadOnlySpan<Collider>(_state.Colliders) : default;
        public bool IsSleeping => _sleeping;
        public float Radius => _state != null ? _state.Radius : _shape.Radius;
        public GravityFrame Gravity => _state != null ? _state.Gravity : GravityFrame.World;

        public Vector3 Center
        {
            get
            {
                if (_state == null) return transform.position;
                Vector3 sum = Vector3.zero;
                for (int i = 0; i < _state.Bodies.Length; i++)
                    sum += _state.Bodies[i].position;
                return sum / _state.Bodies.Length;
            }
        }

        public Vector3 Velocity
        {
            get
            {
                if (_state == null) return Vector3.zero;
                Vector3 sum = Vector3.zero;
                for (int i = 0; i < _state.Bodies.Length; i++)
                    sum += _state.Bodies[i].linearVelocity;
                return sum / _state.Bodies.Length;
            }
        }

        public Vector3? GravityOverride
        {
            get => _gravityOverride;
            set
            {
                bool changed = value.HasValue != _gravityOverride.HasValue;
                _gravityOverride = value;
                if (_state == null) return;
                if (changed)
                    OverrideGravity(value.HasValue);
                Wake();
            }
        }

        internal SoftBodyRoles Roles => _state.Roles;

        private void Awake()
        {
            ReadOnlySpan<Vector3> slots = _shape.Slots;
            _state = new SoftBodyState(_shape, LargestScale(transform));
            _controllers = GetComponents<SoftBodyController>();
            _springs = new NativeArray<SoftBodySpring>(_state.Roles.Links.Length * 2, Allocator.Persistent);
            _cellLimits = new NativeArray<SoftBodyCellLimit>(_state.Roles.Cells.Length * 2, Allocator.Persistent);
            for (int i = 0; i < slots.Length; i++)
                CreateBody(i, _state.Roles.Slots[i], _settings.Mass / slots.Length);
            _state.IdentifyColliders();
            if (_gravityOverride.HasValue)
                OverrideGravity(true);
            _state.Gravity = ReadGravity(GravityFrame.World);
        }

        private void OnEnable()
        {
            _collisionsIgnored = false;
            _sleeping = false;
            _quietTime = 0f;
            _state.ClearContacts();
            SoftBodyContacts.Add(_state);
            SetFrozen(false);
            SimulationLoop.Add(FixedPhase.Body, this);
        }

        private void OnDisable()
        {
            SimulationLoop.Remove(FixedPhase.Body, this);
            SoftBodyContacts.Remove(_state);
            SetFrozen(true);
        }

        private void OnDestroy()
        {
            if (_state == null) return;
            _state.Dispose();
            _springs.Dispose();
            _cellLimits.Dispose();
        }

        private void OnDrawGizmosSelected()
        {
            if (_shape == null) return;
            if (_state != null)
            {
                DrawBodies();
                return;
            }
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one * LargestScale(transform));
            DrawShape();
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            if (!_collisionsIgnored)
                IgnoreCollisions();
            if (_sleeping)
            {
                if (AreBodiesSleeping())
                {
                    _state.ClearContacts();
                    return;
                }
                Wake();
            }
            _state.Gravity = ReadGravity(SimulationLoop.Gravity);
            float speed = ReadBodies(_gravityOverride.HasValue ? _state.Gravity.Gravity * deltaTime : Vector3.zero);
            _quietTime = speed < _settings.SleepSpeed && CanSleep() ? _quietTime + deltaTime : 0f;
            if (_quietTime > _settings.SleepDelay)
            {
                Sleep();
                _state.ClearContacts();
                return;
            }
            SoftBodyRoles roles = _state.Roles;
            for (int i = 0; i < _controllers.Length; i++)
            {
                if (_controllers[i].isActiveAndEnabled)
                    _controllers[i].Step(_state, deltaTime);
            }
            SoftBodySolverJob job = new SoftBodySolverJob
            {
                Positions = _state.Positions,
                Slots = roles.Slots,
                Links = roles.Links,
                Cells = roles.Cells,
                Bodies = roles.Bodies,
                PreviousBodies = roles.PreviousBodies,
                StartLengths = roles.StartLengths,
                Velocities = _state.Velocities,
                Springs = _springs,
                CellLimits = _cellLimits,
                Shape = roles.Shape,
                PreviousShape = roles.PreviousShape,
                Blend = roles.Blend,
                DeltaTime = deltaTime,
                Frequency = _settings.Frequency,
                DampingRatio = _settings.DampingRatio,
                Stiffening = _settings.Stiffening,
                MinVolume = _settings.MinVolume,
                AngularDamping = Mathf.Lerp(_settings.AirAngularDamping, _settings.AngularDamping, _state.CountTouching() / GroundedBodies),
                Iterations = _settings.Iterations
            };
            job.Run();
            roles.Advance(deltaTime);
            for (int i = 0; i < _state.Bodies.Length; i++)
                _state.Bodies[i].linearVelocity = _state.Velocities[i];
            _state.ClearContacts();
        }

        public void Wake()
        {
            _sleeping = false;
            _quietTime = 0f;
            for (int i = 0; i < _state.Bodies.Length; i++)
                _state.Bodies[i].WakeUp();
        }

        public void IgnoreCollider(Collider collider, bool collide = false)
        {
            _state.Ignore(collider);
            if (collide) return;
            SphereCollider[] colliders = _state.Colliders;
            for (int i = 0; i < colliders.Length; i++)
                Physics.IgnoreCollision(colliders[i], collider);
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            Relocation relocation = new Relocation(transform.position, transform.rotation, position, rotation);
            transform.SetPositionAndRotation(position, rotation);
            SoftBodyRoles roles = _state.Roles;
            float3x3 shape = roles.Shape;
            for (int i = 0; i < roles.Slots.Length; i++)
            {
                Rigidbody body = _state.Bodies[roles.Bodies[i]];
                Vector3 target = position + rotation * (Vector3)math.mul(shape, roles.Slots[i]);
                body.transform.position = target;
                body.position = target;
                if (body.isKinematic) continue;
                body.linearVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
            _state.ClearContacts();
            for (int i = 0; i < _controllers.Length; i++)
                _controllers[i].Restart();
            Wake();
            Relocated?.Invoke(relocation);
        }

        private static float LargestScale(Transform target)
        {
            Vector3 scale = target.lossyScale;
            return Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        private void SetFrozen(bool frozen)
        {
            for (int i = 0; i < _state.Bodies.Length; i++)
            {
                Rigidbody body = _state.Bodies[i];
                if (body == null || body.isKinematic == frozen) continue;
                body.isKinematic = frozen;
                if (!frozen)
                    body.WakeUp();
            }
        }

        private GravityFrame ReadGravity(in GravityFrame world)
        {
            return _gravityOverride.HasValue ? GravityFrame.From(_gravityOverride.Value, _state.Gravity.Up) : world;
        }

        private void OverrideGravity(bool overridden)
        {
            for (int i = 0; i < _state.Bodies.Length; i++)
                _state.Bodies[i].useGravity = !overridden;
        }

        private float ReadBodies(Vector3 fall)
        {
            float highestSqr = 0f;
            for (int i = 0; i < _state.Bodies.Length; i++)
            {
                Vector3 velocity = _state.Bodies[i].linearVelocity;
                highestSqr = Mathf.Max(highestSqr, velocity.sqrMagnitude);
                _state.Positions[i] = _state.Bodies[i].position;
                _state.Velocities[i] = velocity + fall;
            }
            return Mathf.Sqrt(highestSqr);
        }

        private bool CanSleep()
        {
            for (int i = 0; i < _controllers.Length; i++)
            {
                if (_controllers[i].isActiveAndEnabled && !_controllers[i].CanSleep)
                    return false;
            }
            return true;
        }

        private void Sleep()
        {
            _sleeping = true;
            for (int i = 0; i < _state.Bodies.Length; i++)
            {
                _state.Bodies[i].linearVelocity = Vector3.zero;
                _state.Bodies[i].Sleep();
            }
        }

        private bool AreBodiesSleeping()
        {
            for (int i = 0; i < _state.Bodies.Length; i++)
            {
                if (!_state.Bodies[i].IsSleeping())
                    return false;
            }
            return true;
        }

        private void CreateBody(int index, float3 slot, float mass)
        {
            GameObject bodyObject = new GameObject($"Body {index}") { layer = gameObject.layer };
            bodyObject.transform.SetParent(transform, false);
            bodyObject.transform.position = transform.position + transform.rotation * (Vector3)slot;
            SphereCollider sphere = bodyObject.AddComponent<SphereCollider>();
            sphere.radius = _state.Radius / LargestScale(bodyObject.transform);
            sphere.sharedMaterial = _settings.Surface;
            sphere.providesContacts = true;
            Rigidbody body = bodyObject.AddComponent<Rigidbody>();
            body.mass = mass;
            body.freezeRotation = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.solverIterations = _settings.ContactIterations;
            body.solverVelocityIterations = _settings.ContactVelocityIterations;
            _state.Colliders[index] = sphere;
            _state.Bodies[index] = body;
        }

        private void IgnoreCollisions()
        {
            SphereCollider[] colliders = _state.Colliders;
            for (int i = 0; i < colliders.Length; i++)
            {
                for (int j = i + 1; j < colliders.Length; j++)
                    Physics.IgnoreCollision(colliders[i], colliders[j]);
            }
            _collisionsIgnored = true;
        }

        private void DrawBodies()
        {
            SoftBodyRoles roles = _state.Roles;
            for (int i = 0; i < roles.Links.Length; i++)
            {
                SoftBodyLink link = roles.Links[i];
                Vector3 from = _state.Bodies[roles.Bodies[link.A]].position;
                Vector3 to = _state.Bodies[roles.Bodies[link.B]].position;
                float length = math.length(math.mul(roles.Shape, roles.Slots[link.B] - roles.Slots[link.A]));
                float strain = Vector3.Distance(from, to) / length - 1f;
                Gizmos.color = Color.Lerp(RestColor, strain > 0f ? StretchedColor : SquashedColor, Mathf.Abs(strain) / GizmoStrain);
                Gizmos.DrawLine(from, to);
            }
            Gizmos.color = BodyColor;
            for (int i = 0; i < _state.Bodies.Length; i++)
                Gizmos.DrawWireSphere(_state.Bodies[i].position, _state.Radius);
        }

        private void DrawShape()
        {
            ReadOnlySpan<Vector3> slots = _shape.Slots;
            ReadOnlySpan<SoftBodyLink> links = _shape.Links;
            Gizmos.color = RestColor;
            for (int i = 0; i < links.Length; i++)
                Gizmos.DrawLine(slots[links[i].A], slots[links[i].B]);
            Gizmos.color = BodyColor;
            for (int i = 0; i < slots.Length; i++)
                Gizmos.DrawWireSphere(slots[i], _shape.Radius);
        }
    }
}
