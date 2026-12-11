using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.Ropes
{
    public class Rope : MonoBehaviour
    {
        private struct Step
        {
            public Rigidbody StartBody;
            public Rigidbody EndBody;
            public Bounds Reach;
            public Vector3 StartPoint;
            public Vector3 EndPoint;
            public RopeEnd StartMode;
            public RopeEnd EndMode;
            public float BodySpeed;
            public float Reeled;
            public int StartIndex;
            public int EndIndex;
            public int BodyCount;
            public int ShapeCount;
            public int SurfaceCount;
            public int CastStart;
            public int CastCount;
        }

        private const float DefaultLength = 1f;
        private const float MinRestRatio = 0.5f;
        private const float MaxRestRatio = 1.5f;
        private const float MinMoveSqr = 1e-8f;
        private const float MinBodyMoveSqr = 1e-6f;
        private const float LoadedAcceleration = 0.2f;
        private const float MinInertia = 1e-9f;
        private const float MinGravitySqr = 1e-6f;
        private const float GizmoStrain = 0.02f;
        private const int PreviewStackLimit = 256;

        private static readonly Color RestColor = new Color(0.35f, 0.85f, 0.45f);
        private static readonly Color StretchedColor = new Color(0.95f, 0.3f, 0.25f);
        private static readonly Color SquashedColor = new Color(0.25f, 0.5f, 1f);

        private static Rope _parent;
        private static int _adoptedFirst;
        private static int _adoptedCount;

        public event Action<Rope, Rope> Broken;

        [SerializeField] private RopeSettings _settings;
        [SerializeField] private RopeAnchor _start;
        [SerializeField] private RopeAnchor _end;
        [SerializeField, Min(0f)] private float _length;
        [SerializeField, Min(0f)] private float _maxLength;
        [SerializeField] private Collider[] _ignoredColliders = Array.Empty<Collider>();
        [SerializeField] private Rope _piecePrefab;

        private RopeState _state;
        private RopeColliders _colliders;
        private Step _step;
        private Bounds _bounds;
        private Vector3 _startPoint;
        private Vector3 _endPoint;
        private RopeEnd _startMode;
        private RopeEnd _endMode;
        private float _currentLength;
        private float _targetLength;
        private float _lengthLimit;
        private float _reelSpeed;
        private float _speed;
        private float _quietTime;
        private float _startTension;
        private float _endTension;
        private float _maxTension;
        private bool _sleeping;
        private bool _rebased;
        private bool _startLoaded;
        private bool _endLoaded;
        private bool _contacting;
        private bool _stepping;

        public RopeSettings Settings => _settings;
        public RopeAnchor StartAnchor => _start;
        public RopeAnchor EndAnchor => _end;
        public bool IsSleeping => _sleeping;
        public float Radius => _settings.Radius;
        public float MaxLength => _lengthLimit;
        public float StartTension => _startTension;
        public float EndTension => _endTension;
        public float MaxTension => _maxTension;
        public Bounds Bounds => _bounds;
        public int ParticleCount => _state != null ? _state.Count : 0;
        public ReadOnlySpan<Vector3> Positions => _state != null ? MemoryMarshal.Cast<float3, Vector3>(_state.Positions.AsReadOnlySpan().Slice(_state.Head, _state.Count)) : default;
        public ReadOnlySpan<Vector3> PreviousPositions => _state != null ? MemoryMarshal.Cast<float3, Vector3>(_state.StepStart.AsReadOnlySpan().Slice(_state.Head, _state.Count)) : default;

        public float Length
        {
            get => _currentLength;
            set
            {
                _targetLength = Mathf.Clamp(value, MinLength, _lengthLimit);
                _reelSpeed = 0f;
            }
        }

        internal RopeState State => _state;
        internal Rigidbody StartBody => _step.StartBody;
        internal Rigidbody EndBody => _step.EndBody;

        private float MinLength => _settings.Spacing * MinRestRatio;

        private void Awake()
        {
            if (_state != null) return;
            if (_parent != null)
            {
                Adopt(_parent, _adoptedFirst, _adoptedCount);
                return;
            }
            float length = InitialLength();
            int count = RopeLayout.CountFor(length, _settings.Spacing);
            _lengthLimit = Mathf.Max(length, _maxLength);
            _state = new RopeState(RopeLayout.CountFor(_lengthLimit, _settings.Spacing) + 1);
            _colliders = new RopeColliders();
            _state.Head = _state.Capacity - count;
            _state.Count = count;
            Layout(_state.Positions.AsSpan().Slice(_state.Head, count), _state.RestLengths.AsSpan().Slice(_state.Head, count - 1), length);
            _state.Rest();
            _currentLength = length;
            _targetLength = length;
            for (int i = 0; i < _ignoredColliders.Length; i++)
                _colliders.Ignore(_ignoredColliders[i]);
            Measure();
        }

        private void OnEnable()
        {
            _sleeping = false;
            _quietTime = 0f;
            RopeSystem.Add(this);
        }

        private void OnDisable()
        {
            RopeSystem.Remove(this);
            _stepping = false;
            if (_start.Body != null)
                RopeBodies.Forget(_start.Body);
            if (_end.Body != null)
                RopeBodies.Forget(_end.Body);
        }

        private void OnDestroy()
        {
            if (_state == null) return;
            _state.Dispose();
        }

        private void OnDrawGizmosSelected()
        {
            if (_settings == null) return;
            if (_state != null)
            {
                DrawParticles();
                return;
            }
            float length = InitialLength();
            int count = RopeLayout.CountFor(length, _settings.Spacing);
            Span<float3> positions = count <= PreviewStackLimit ? stackalloc float3[count] : new float3[count];
            Span<float> rests = count <= PreviewStackLimit ? stackalloc float[count - 1] : new float[count - 1];
            Layout(positions, rests, length);
            Gizmos.color = RestColor;
            for (int i = 1; i < count; i++)
                Gizmos.DrawLine(positions[i - 1], positions[i]);
        }

        public void Wake()
        {
            _sleeping = false;
            _quietTime = 0f;
        }

        public void Reel(float speed)
        {
            _reelSpeed = speed;
        }

        public void AttachStart(RopeAnchor anchor)
        {
            if (_start.Body != null && _start.Body != anchor.Body)
                RopeBodies.Forget(_start.Body);
            _start = anchor;
            Wake();
        }

        public void AttachEnd(RopeAnchor anchor)
        {
            if (_end.Body != null && _end.Body != anchor.Body)
                RopeBodies.Forget(_end.Body);
            _end = anchor;
            Wake();
        }

        public void DetachStart()
        {
            AttachStart(default);
        }

        public void DetachEnd()
        {
            AttachEnd(default);
        }

        public void IgnoreCollider(Collider collider)
        {
            _colliders.Ignore(collider);
        }

        public Rope Cut(float distance)
        {
            int segment = 0;
            float travelled = _state.RestLengths[_state.Head];
            while (travelled < distance && segment < _state.Count - 2)
            {
                segment++;
                travelled += _state.RestLengths[_state.Head + segment];
            }
            return Split(segment);
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            Quaternion turn = rotation * Quaternion.Inverse(transform.rotation);
            Vector3 pivot = transform.position;
            transform.SetPositionAndRotation(position, rotation);
            for (int i = _state.Head; i <= _state.Last; i++)
            {
                _state.Positions[i] = position + turn * ((Vector3)_state.Positions[i] - pivot);
                _state.Velocities[i] = turn * (Vector3)_state.Velocities[i];
            }
            _state.ClearContacts();
            _state.Rest();
            Measure();
            Wake();
        }

        internal Bounds Begin(float deltaTime)
        {
            _step.StartMode = _start.Resolve(out _step.StartPoint);
            _step.EndMode = _end.Resolve(out _step.EndPoint);
            _step.StartBody = _step.StartMode == RopeEnd.Body ? _start.Body : null;
            _step.EndBody = _step.EndMode == RopeEnd.Body ? _end.Body : null;
            _step.Reach = _bounds;
            _step.Reach.Expand(2f * (_settings.Radius + _settings.ContactMargin + _speed * deltaTime));
            _targetLength = _step.StartMode == RopeEnd.Free ? _currentLength : Mathf.Clamp(_targetLength + _reelSpeed * deltaTime, MinLength, _lengthLimit);
            return _step.Reach;
        }

        internal bool Collect(RopeColliderCache cache, NativeArray<ColliderHit> overlaps, in RopeStepInput input)
        {
            _stepping = false;
            _colliders.Load(cache, overlaps, _step.Reach, _settings.CollisionMask);
            if (_sleeping)
            {
                bool moved = _step.StartMode != _startMode || _step.EndMode != _endMode || _targetLength != _currentLength;
                if (!_rebased)
                {
                    _rebased = true;
                    _startPoint = _step.StartPoint;
                    _endPoint = _step.EndPoint;
                }
                moved |= (_step.StartPoint - _startPoint).sqrMagnitude > (_step.StartMode == RopeEnd.Body ? MinBodyMoveSqr : MinMoveSqr);
                moved |= (_step.EndPoint - _endPoint).sqrMagnitude > (_step.EndMode == RopeEnd.Body ? MinBodyMoveSqr : MinMoveSqr);
                moved |= _startLoaded && _step.StartBody != null && !_step.StartBody.IsSleeping();
                moved |= _endLoaded && _step.EndBody != null && !_step.EndBody.IsSleeping();
                if (!moved && !_colliders.AnyAwake(cache, _start.Body, _end.Body))
                    return false;
                Wake();
            }
            _step.Reeled = Resize();
            RopeState state = _state;
            int head = state.Head;
            int count = state.Count;
            NativeArray<float3>.Copy(state.Positions, head, state.StepStart, head, count);
            _colliders.Gather(cache, state, _start.Body, _end.Body, out _step.ShapeCount, out _step.SurfaceCount);
            _step.CastStart = input.Total[0];
            if (_step.SurfaceCount > 0)
            {
                RopeCastJob job = new RopeCastJob
                {
                    Positions = state.Positions.GetSubArray(head, count),
                    Velocities = state.Velocities.GetSubArray(head, count),
                    Surfaces = state.Surfaces,
                    Contacts = state.Contacts.GetSubArray(head * RopeState.ContactsPerParticle, count * RopeState.ContactsPerParticle),
                    Commands = input.Casts,
                    Slots = input.Slots,
                    Total = input.Total,
                    Scene = input.Scene,
                    Query = new QueryParameters(_settings.CollisionMask, false, QueryTriggerInteraction.Ignore, false),
                    Gravity = input.Gravity,
                    SurfaceCount = _step.SurfaceCount,
                    First = _step.StartMode == RopeEnd.Free ? 0 : 1,
                    End = _step.EndMode == RopeEnd.Free ? count : count - 1,
                    Radius = _settings.Radius,
                    Margin = _settings.ContactMargin,
                    DeltaTime = input.DeltaTime
                };
                job.Run();
                _contacting = true;
            }
            else if (_contacting)
            {
                state.ClearContacts();
                _contacting = false;
            }
            _step.CastCount = input.Total[0] - _step.CastStart;
            _stepping = true;
            return true;
        }

        internal RopeSolverJob Solver(in RopeStepInput input)
        {
            RopeState state = _state;
            Rigidbody startBody = _step.StartBody;
            Rigidbody endBody = _step.EndBody;
            int head = state.Head;
            int count = state.Count;
            int bodyCount = 0;
            _step.BodySpeed = 0f;
            _step.StartIndex = startBody != null ? AddBody(startBody, ref bodyCount) : -1;
            _step.EndIndex = endBody == null ? -1 : endBody == startBody ? _step.StartIndex : AddBody(endBody, ref bodyCount);
            _step.BodyCount = bodyCount;
            return new RopeSolverJob
            {
                Positions = state.Positions.GetSubArray(head, count),
                Velocities = state.Velocities.GetSubArray(head, count),
                Previous = state.Previous.GetSubArray(head, count),
                Normals = state.Normals.GetSubArray(head, count),
                Tensions = state.Tensions.GetSubArray(head, count),
                Upper = state.Upper.GetSubArray(head, count),
                Rhs = state.Rhs.GetSubArray(head, count),
                Bodies = state.Bodies,
                Shapes = state.Shapes,
                Surfaces = state.Surfaces,
                Casts = input.Casts,
                Hits = input.Hits,
                Slots = input.Slots,
                Contacts = state.Contacts.GetSubArray(head * RopeState.ContactsPerParticle, count * RopeState.ContactsPerParticle),
                Blocks = state.Blocks.GetSubArray(head, count),
                Output = state.Output,
                RestLengths = state.RestLengths.GetSubArray(head, count),
                Gravity = input.Gravity,
                StartFrom = state.Positions[head],
                StartTo = _step.StartPoint,
                EndFrom = state.Positions[state.Last],
                EndTo = _step.EndPoint,
                StartLocal = startBody != null ? Local(state.Bodies[_step.StartIndex], _step.StartPoint) : float3.zero,
                EndLocal = endBody != null ? Local(state.Bodies[_step.EndIndex], _step.EndPoint) : float3.zero,
                StartMode = _step.StartMode,
                EndMode = _step.EndMode,
                StartBody = _step.StartIndex,
                EndBody = _step.EndIndex,
                BodyCount = bodyCount,
                ShapeCount = _step.ShapeCount,
                SurfaceCount = _step.SurfaceCount,
                CastStart = _step.CastStart,
                CastCount = _step.CastCount,
                Substeps = _settings.Substeps,
                DeltaTime = input.DeltaTime,
                Reeled = _step.Reeled,
                Radius = _settings.Radius,
                Margin = _settings.ContactMargin,
                InverseMass = 1f / (_settings.LinearDensity * _settings.Spacing),
                StretchCompliance = _settings.StretchCompliance,
                BendStiffness = _settings.BendStiffness,
                BreakPoint = _settings.BreakPoint,
                Drag = _settings.Drag,
                Friction = _settings.Friction
            };
        }

        internal void WriteBodies()
        {
            if (!_stepping) return;
            for (int i = 0; i < _step.BodyCount; i++)
            {
                RopeBody solved = _state.Bodies[i];
                Rigidbody body = i == _step.StartIndex ? _step.StartBody : _step.EndBody;
                RopeBodies.Write(body, solved.Velocity - solved.Fall);
                if (math.any(solved.InverseInertia > 0f))
                    body.angularVelocity = solved.AngularVelocity;
            }
        }

        internal void Finish(float deltaTime)
        {
            if (!_stepping) return;
            _stepping = false;
            Rigidbody startBody = _step.StartBody;
            Rigidbody endBody = _step.EndBody;
            RopeOutput output = _state.Output[0];
            _bounds.SetMinMax(output.Min, output.Max);
            _speed = Mathf.Max(output.MaxSpeed, _step.BodySpeed);
            _startTension = output.StartTension;
            _endTension = output.EndTension;
            _maxTension = output.PeakTension;
            _startMode = _step.StartMode;
            _endMode = _step.EndMode;
            _startPoint = _step.StartPoint;
            _endPoint = _step.EndPoint;
            if (_settings.BreakForce > 0f && output.PeakTension > _settings.BreakForce)
            {
                Broken?.Invoke(this, Split(output.PeakSegment));
                return;
            }
            bool startLoaded = Loaded(startBody, output.StartTension);
            bool endLoaded = Loaded(endBody, output.EndTension);
            bool restful = _settings.SleepLoadedBodies || !(startLoaded || endLoaded);
            _quietTime = restful && _speed < _settings.SleepSpeed && _targetLength == _currentLength ? _quietTime + deltaTime : 0f;
            if (_quietTime <= _settings.SleepDelay) return;
            _sleeping = true;
            _rebased = false;
            _startLoaded = startLoaded;
            _endLoaded = endLoaded;
            _state.Rest();
            if (startLoaded)
                startBody.Sleep();
            if (endLoaded)
                endBody.Sleep();
        }

        private static float3 Local(in RopeBody body, float3 point)
        {
            return math.rotate(math.conjugate(body.Start), point - body.Origin);
        }

        private float InitialLength()
        {
            if (_length > 0f)
                return _length;
            if (!_end.TryGetViewPoint(out Vector3 end))
                return DefaultLength;
            Vector3 start = _start.TryGetViewPoint(out Vector3 point) ? point : transform.position;
            return Mathf.Max(Vector3.Distance(start, end), _settings.Spacing);
        }

        private void Layout(Span<float3> positions, Span<float> rests, float length)
        {
            Vector3 gravity = Physics.gravity;
            Vector3 start = _start.TryGetViewPoint(out Vector3 point) ? point : transform.position;
            RopeLayout.FillRests(rests, length, _settings.Spacing);
            if (_end.TryGetViewPoint(out Vector3 end))
                RopeLayout.FillSpan(positions, rests, start, end, gravity.sqrMagnitude > MinGravitySqr ? gravity.normalized : -transform.up);
            else
                RopeLayout.FillLine(positions, rests, start, -transform.up);
        }

        private void Measure()
        {
            Vector3 first = _state.Positions[_state.Head];
            _bounds = new Bounds(first, Vector3.zero);
            for (int i = _state.Head + 1; i <= _state.Last; i++)
                _bounds.Encapsulate(_state.Positions[i]);
        }

        private static bool Loaded(Rigidbody body, float tension)
        {
            return body != null && tension > LoadedAcceleration * body.mass;
        }

        private float Resize()
        {
            float change = _targetLength - _currentLength;
            if (change == 0f)
                return 0f;
            RopeState state = _state;
            float spacing = _settings.Spacing;
            float first = state.RestLengths[state.Head];
            int count = state.Count;
            while (first > spacing * MaxRestRatio && state.Head > 0)
            {
                int head = state.Head;
                float3 inserted = math.lerp(state.Positions[head + 1], state.Positions[head], spacing / first);
                state.Positions[head - 1] = state.Positions[head];
                state.Velocities[head - 1] = state.Velocities[head];
                state.Positions[head] = inserted;
                state.Velocities[head] = state.Velocities[head + 1];
                state.RestLengths[head] = spacing;
                state.Blocks[head - 1] = default;
                state.Blocks[head] = default;
                for (int i = (head - 1) * RopeState.ContactsPerParticle; i < (head + 1) * RopeState.ContactsPerParticle; i++)
                    state.Contacts[i] = default;
                first -= spacing;
                state.Head--;
                state.Count++;
            }
            while (first + change < spacing * MinRestRatio && state.Count > 2)
            {
                int head = state.Head;
                state.Positions[head + 1] = state.Positions[head];
                state.Velocities[head + 1] = state.Velocities[head];
                first += state.RestLengths[head + 1];
                state.Head++;
                state.Count--;
            }
            float rest = Mathf.Max(first + change, spacing * MinRestRatio);
            state.RestLengths[state.Head] = rest;
            _currentLength = state.Count != count ? state.Length : _currentLength + rest - first;
            _targetLength = _currentLength;
            return rest - first;
        }

        private int AddBody(Rigidbody body, ref int count)
        {
            Vector3 inertia = body.inertiaTensor;
            Vector3 position = body.worldCenterOfMass;
            Quaternion rotation = body.rotation;
            Vector3 velocity = body.linearVelocity;
            Vector3 angularVelocity = body.angularVelocity;
            RigidbodyConstraints constraints = body.constraints;
            bool movable = (constraints & RigidbodyConstraints.FreezePosition) != RigidbodyConstraints.FreezePosition;
            bool turnable = (constraints & RigidbodyConstraints.FreezeRotation) != RigidbodyConstraints.FreezeRotation;
            Vector3 fall = RopeBodies.Predict(body, velocity, movable);
            _step.BodySpeed = Mathf.Max(_step.BodySpeed, velocity.magnitude + angularVelocity.magnitude);
            _state.Bodies[count] = new RopeBody
            {
                Origin = position,
                Start = rotation,
                Position = position,
                Rotation = rotation,
                Velocity = velocity + fall,
                AngularVelocity = angularVelocity,
                Fall = fall,
                InverseInertia = turnable ? math.select(float3.zero, 1f / (float3)inertia, (float3)inertia > MinInertia) : float3.zero,
                InertiaRotation = body.inertiaTensorRotation,
                InverseMass = movable ? 1f / body.mass : 0f
            };
            return count++;
        }

        private Rope Split(int segment)
        {
            RopeState state = _state;
            if (segment <= 0)
            {
                DetachStart();
                return null;
            }
            if (segment >= state.Count - 2)
            {
                DetachEnd();
                return null;
            }
            int first = state.Head + segment + 1;
            int count = state.Count - segment - 1;
            _parent = this;
            _adoptedFirst = first;
            _adoptedCount = count;
            Rope piece = Instantiate(_piecePrefab != null ? _piecePrefab : this, transform.position, transform.rotation, transform.parent);
            _parent = null;
            if (piece._state == null)
                piece.Adopt(this, first, count);
            state.Count = segment + 1;
            _end = default;
            _currentLength = state.Length;
            _targetLength = _currentLength;
            Measure();
            Wake();
            return piece;
        }

        private void Adopt(Rope parent, int first, int count)
        {
            RopeState source = parent._state;
            RopeState state = new RopeState(count);
            _state = state;
            _settings = parent._settings;
            _colliders = new RopeColliders();
            _colliders.Ignore(parent._colliders);
            for (int i = 0; i < _ignoredColliders.Length; i++)
                _colliders.Ignore(_ignoredColliders[i]);
            state.Head = 0;
            state.Count = count;
            NativeArray<float3>.Copy(source.Positions, first, state.Positions, state.Head, count);
            NativeArray<float3>.Copy(source.StepStart, first, state.StepStart, state.Head, count);
            NativeArray<float3>.Copy(source.Velocities, first, state.Velocities, state.Head, count);
            NativeArray<float>.Copy(source.RestLengths, first, state.RestLengths, state.Head, count - 1);
            _start = default;
            _end = parent._end;
            _reelSpeed = 0f;
            _currentLength = state.Length;
            _targetLength = _currentLength;
            _lengthLimit = _currentLength;
            Measure();
            Wake();
        }

        private void DrawParticles()
        {
            for (int i = _state.Head; i < _state.Last; i++)
            {
                Vector3 from = _state.Positions[i];
                Vector3 to = _state.Positions[i + 1];
                float strain = Vector3.Distance(from, to) / _state.RestLengths[i] - 1f;
                Gizmos.color = Color.Lerp(RestColor, strain > 0f ? StretchedColor : SquashedColor, Mathf.Abs(strain) / GizmoStrain);
                Gizmos.DrawLine(from, to);
            }
        }
    }
}
