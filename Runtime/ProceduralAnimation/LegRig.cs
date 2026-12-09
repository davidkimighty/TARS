using System;
using System.Collections.Generic;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    [ExecuteAlways]
    public class LegRig : MonoBehaviour
    {
        public event Action<Footstep> FootLanded;
        public event Action<Footstep> FootLifted;
        public event Action<float> BeforeSolve;

        private const float GizmoRadius = 0.04f;
        private const float RotationEpsilon = 1e-6f;
        private const float MinGravitySqr = 1e-6f;
        private const float MinUpSqr = 1e-6f;
        private const float TouchdownSettleShare = 0.25f;
        private const float MinSurfaceUp = 0.1f;
        private const float RestDelay = 3f;
        private const float RestDistance = 1e-4f;
        private const float RestAngle = 1e-4f;
        private const float RestSpeed = 0.01f;
        private const float RestSpin = 0.01f;

        [SerializeField] private GaitSettings _gait;
        [SerializeField] private StepStyle _style;
        [SerializeField] private Leg[] _legs;
        [SerializeField] private Animator _animator;
        [SerializeField] private string _weightParameter;
        [SerializeField] private UpSource _upSource;
        [SerializeField, Min(0f)] private float _surfaceLag = 0.5f;
        [SerializeField] private bool _climb;
        [SerializeField] private LayerMask _groundMask = ~0;
        [SerializeField, Min(0f)] private float _probeHeight = 1f;
        [SerializeField, Min(0f)] private float _probeDepth = 1f;
        [SerializeField, Min(0f)] private float _probeRadius = 0.05f;
        [SerializeField, Range(0f, 90f)] private float _maxSlope = 50f;
        [SerializeField, Range(0f, 1f)] private float _footholdSearch = 0.25f;
        [SerializeField] private GroundQuery _groundQuery;
        [SerializeField, Min(0f)] private float _velocityLag = 0.16f;
        [SerializeField] private bool _manualUpdate;
        [SerializeField, Min(1)] private int _planInterval = 1;
        [SerializeField] private bool _batchProbes = true;
        [SerializeField] private bool _limitStanceToReach;

        private readonly GroundProbe _probe = new GroundProbe();
        private readonly List<Collider> _ignored = new List<Collider>();
        private readonly MotionTracker _motion = new MotionTracker();
        private readonly GaitClock _clock = new GaitClock();
        private FootPlanner _planner;
        private bool _snap;
        private bool _playing;
        private Vector3 _suppliedVelocity;
        private Vector3 _intendedVelocity;
        private bool _motionSupplied;
        private Vector3 _gravity;
        private float _gravityStrength;
        private LegState[] _states;
        private int _plantedCount;
        private Vector3 _travelDirection = Vector3.forward;
        private float _planarSpeed;
        private BodyFrame _frame;
        private BlendWeight _blend = BlendWeight.On;
        private bool _replant;
        private BlendWeight _tuck;
        private LegAnimatorOutput _output;
        private int _weightHash;
        private int[] _legWeightHashes;
        private Vector3 _surfaceUp;
        private float _stanceSpan;
        private Vector3[] _restUppers;
        private Vector3 _restPosition;
        private Quaternion _restRotation;
        private float _restTime;
        private bool _resting;
        private bool _culled;
        private bool _hasWeightParameters;
        private bool _refreshTargets = true;
        private int _planFrame;
        private float _planTime;
        private bool _planning;
        private bool _deferred;
        private float _deferredDelta;

        public float Phase => _clock.Phase;
        public int GaitIndex => _clock.Gait;
        public float Weight => _blend.Value;
        public float CycleDuration => _clock.CycleDuration;
        public float DutyFactor => _clock.DutyFactor;
        public Vector3 Velocity => _motion.Velocity;
        public Vector3 Acceleration => _motion.Acceleration;
        public Vector3 AngularVelocity => _motion.AngularVelocity;
        public ReadOnlySpan<LegState> States => _states;
        public ReadOnlySpan<Leg> Legs => _legs;
        public GaitSettings Gait => _gait;
        public StepStyle Style => _style;
        public float FootfallInterval => _clock.FootfallInterval;
        public Quaternion BodyRotation => _frame.Rotation;
        public float LegLength => _clock.LegLength;
        public Vector3 GroundVelocity => _motion.GroundVelocity;
        public Vector3 GroundAngularVelocity => _motion.GroundAngularVelocity;
        public Vector3 BodyPosition => _frame.Position;
        public Vector3 Up => _frame.Up;
        public Vector3 SurfaceUp => _surfaceUp;
        public Animator Animator => _animator;
        public UpSource UpSource { get => _upSource; set => _upSource = value; }
        public Vector3 Gravity => _gravity;
        public float GravityStrength => _gravityStrength;
        public Vector3? GravityOverride { get; set; }
        public bool ManualUpdate { get => _manualUpdate; set => _manualUpdate = value; }
        public GroundQuery GroundQuery { get => _groundQuery; set => _groundQuery = value; }
        public int PlanInterval { get => _planInterval; set => _planInterval = Mathf.Max(1, value); }
        public bool BatchProbes { get => _batchProbes; set => _batchProbes = value; }
        public bool LimitStanceToReach { get => _limitStanceToReach; set => _limitStanceToReach = value; }
        public bool IsResting => _resting;
        internal int LoopIndex { get; set; } = -1;

        public bool Culled
        {
            get => _culled;
            set
            {
                if (value == _culled) return;
                _culled = value;
                if (value)
                    _output?.Clear();
                else
                    Teleport();
            }
        }

        private void OnEnable()
        {
            _playing = Application.isPlaying;
            Initialize();
            if (!_playing) return;
            LegRigLoop.Add(this);
            _planFrame = LoopIndex;
            BuildOutput();
        }

        private void OnDisable()
        {
            _deferred = false;
            LegRigLoop.Remove(this);
            ReleaseOutput();
        }

#if UNITY_EDITOR
        private void LateUpdate()
        {
            if (!_playing)
                SnapToGround();
        }

        private void OnValidate()
        {
            _probe.Configure(_groundMask, _probeHeight, _probeDepth, _probeRadius, _maxSlope, _climb);
            if (Application.isPlaying)
            {
                if (_states != null && _legs != null && _legs.Length != _states.Length)
                {
                    Initialize();
                    ReleaseOutput();
                    BuildOutput();
                }
                return;
            }
            _states = null;
            transform.hasChanged = true;
        }

        private void OnDrawGizmos()
        {
            if (_states == null) return;
            for (int i = 0; i < _states.Length; i++)
            {
                LegState state = _states[i];
                Gizmos.color = Color.white;
                Gizmos.DrawLine(state.ProbeOrigin, state.TargetPosition);
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(state.TargetPosition, GizmoRadius);
                Gizmos.color = state.IsSwinging ? Color.red : Color.green;
                Gizmos.DrawSphere(state.FootPosition, GizmoRadius);
                if (state.IsSwinging)
                    Gizmos.DrawLine(state.LiftOffPosition, state.TargetPosition);
            }
            Gizmos.color = Color.cyan;
            Gizmos.DrawRay(transform.position, _motion.Velocity);
        }
#endif

        public void SetActive(bool active, float blendTime)
        {
            if (active && _blend.IsOff)
                _replant = true;
            _blend.Set(active, blendTime);
            Wake();
        }

        public void SetTucked(bool tucked, float blendTime)
        {
            _tuck.Set(tucked, blendTime);
            Wake();
        }

        public void Teleport()
        {
            if (_states == null) return;
            CacheFrame();
            _motion.Reset(_frame.Position, _frame.Rotation);
            _replant = true;
            _snap = true;
            Wake();
        }

        public void IgnoreCollider(Collider collider)
        {
            _ignored.Add(collider);
            _probe.Ignore(collider);
        }

        public void SetMotion(Vector3 velocity, Vector3 intendedVelocity)
        {
            _suppliedVelocity = velocity;
            _intendedVelocity = intendedVelocity;
            _motionSupplied = true;
        }

        public void Tick(float deltaTime)
        {
            if (BeginTick(deltaTime))
                FinishTick(deltaTime);
        }

        public Vector3 SwingContact(int index, float anticipationStart, out float weight)
        {
            ref readonly LegState state = ref _states[index];
            Vector3 localVelocity = ToBodyDirection(_motion.Velocity);
            bool landing = state.SwingProgress >= anticipationStart;
            Vector3 bodyShift = landing ? localVelocity * ((1f - state.SwingProgress) * state.SwingDuration) : -localVelocity * (state.SwingProgress * state.SwingDuration);
            Vector3 contact = landing ? state.LandingAnklePosition : LiftOffSupportAnkle(_legs[index], state, bodyShift);
            float t = landing ? (state.SwingProgress - anticipationStart) / (1f - anticipationStart) : 1f - state.SwingProgress / anticipationStart;
            weight = t * t * (3f - 2f * t);
            return ToBodyPoint(contact) - bodyShift;
        }

        public Vector3 ToBodyPoint(Vector3 worldPoint)
        {
            return _frame.ToBodyPoint(worldPoint);
        }

        public Vector3 ToBodyDirection(Vector3 worldDirection)
        {
            return _frame.ToBodyDirection(worldDirection);
        }

        internal void Run(LegRigStage stage, float deltaTime, float unscaledDeltaTime)
        {
            if (stage == LegRigStage.PhysicsSample)
            {
                if (!_resting && !_culled)
                    _motion.Step(transform.position, transform.rotation);
            }
            else if (Ticks(stage, deltaTime, unscaledDeltaTime, out float tickDelta))
            {
                Tick(tickDelta);
            }
            else if (stage == LegRigStage.LateTick && _output != null && !_resting && !_culled && _animator.isActiveAndEnabled)
            {
                _output.ReadBack();
            }
        }

        internal void Begin(LegRigStage stage, float deltaTime, float unscaledDeltaTime)
        {
            _deferred = false;
            if (!_batchProbes || !Ticks(stage, deltaTime, unscaledDeltaTime, out _deferredDelta))
            {
                Run(stage, deltaTime, unscaledDeltaTime);
                return;
            }
            _deferred = BeginTick(_deferredDelta);
            if (_deferred && _planning && _probe.CanPrefetch)
                PrefetchProbes(_deferredDelta);
        }

        internal void Finish()
        {
            if (!_deferred) return;
            _deferred = false;
            FinishTick(_deferredDelta);
        }

        private static void CopyRest(in LegState from, ref LegState to)
        {
            to.RestHipLocal = from.RestHipLocal;
            to.RestUpperLocal = from.RestUpperLocal;
            to.RestFootLocal = from.RestFootLocal;
            to.RestForwardLocal = from.RestForwardLocal;
            to.RestAnkle = from.RestAnkle;
            to.ChainLength = from.ChainLength;
            to.MaxReach = from.MaxReach;
            to.HipHeight = from.HipHeight;
            to.TuckUpperLocal = from.TuckUpperLocal;
            to.TuckFootLocal = from.TuckFootLocal;
        }

        private static float SwingShare(float legPhase, float dutyFactor)
        {
            return (legPhase - dutyFactor) / (1f - dutyFactor);
        }

        private bool Ticks(LegRigStage stage, float deltaTime, float unscaledDeltaTime, out float tickDelta)
        {
            tickDelta = deltaTime;
            if (_manualUpdate) return false;
            if (stage == LegRigStage.LateTick)
                return _output == null;
            if (_output == null) return false;
            AnimatorUpdateMode mode = _animator.updateMode;
            if (stage == LegRigStage.FixedTick)
                return mode == AnimatorUpdateMode.Fixed;
            if (stage != LegRigStage.AnimationTick || mode == AnimatorUpdateMode.Fixed) return false;
            if (mode == AnimatorUpdateMode.UnscaledTime)
                tickDelta = unscaledDeltaTime;
            return true;
        }

        private bool BeginTick(float deltaTime)
        {
            _planning = false;
            if (deltaTime <= 0f || _states == null || _culled) return false;
            if (_resting)
            {
                if (IsCalm() && !HasGravityChanged() && IsStill()) return false;
                Wake();
            }
            _planning = BeginPlan(deltaTime);
            return true;
        }

        private void FinishTick(float deltaTime)
        {
            if (_planning)
            {
                FinishPlan(deltaTime);
                Pose(deltaTime);
            }
            TrackRest(deltaTime);
        }

        private void PrefetchProbes(float deltaTime)
        {
            _probe.ClearPrefetch();
            for (int i = 0; i < _legs.Length; i++)
            {
                ref readonly LegState state = ref _states[i];
                LegTiming(state, out float legPhase, out float dutyFactor, out float touchdownTime, out float landingTime);
                if (state.IsFree || state.IsSwinging && _plantedCount == 0 && !state.TargetInReach)
                {
                    if (!_refreshTargets) continue;
                    bool rejoin = WantsRejoin(legPhase, dutyFactor);
                    _planner.Prefetch(_legs[i], state, rejoin ? touchdownTime : 0f, rejoin ? landingTime : 0f, _planTime);
                }
                else if (state.IsSwinging)
                {
                    if (_refreshTargets && (legPhase >= dutyFactor || !state.WasInSwingWindow))
                        _planner.Prefetch(_legs[i], state, touchdownTime, landingTime, _planTime);
                }
                else if (WantsLiftOff(state, legPhase, dutyFactor, state.StanceTime + deltaTime))
                {
                    _planner.Prefetch(_legs[i], state, touchdownTime, landingTime, 0f);
                }
            }
        }

        private void LegTiming(in LegState state, out float legPhase, out float dutyFactor, out float touchdownTime, out float landingTime)
        {
            float cycleDuration = _clock.CycleDuration;
            legPhase = _clock.LegPhase(state.PhaseOffset);
            dutyFactor = !state.IsSwinging || legPhase < state.PreviousLegPhase ? _clock.DutyFactor : state.DutyFactor;
            touchdownTime = (1f - legPhase) * cycleDuration;
            landingTime = _clock.LandingLead(dutyFactor) * cycleDuration;
        }

        private bool WantsLiftOff(in LegState state, float legPhase, float dutyFactor, float stanceTime)
        {
            bool settled = stanceTime >= _gait.MinStance * dutyFactor * _clock.CycleDuration;
            bool canLiftOff = settled && (!state.WasInSwingWindow || SwingShare(legPhase, dutyFactor) <= _gait.LateLiftOff);
            bool pushOff = state.ReachExhausted && (state.Overstretched || settled && (_plantedCount > 1 || dutyFactor < _clock.FootfallInterval));
            return legPhase >= dutyFactor && canLiftOff || pushOff;
        }

        private bool WantsRejoin(float legPhase, float dutyFactor)
        {
            return _plantedCount > 0 && legPhase >= dutyFactor && SwingShare(legPhase, dutyFactor) <= _gait.LateLiftOff;
        }

        private bool BeginPlan(float deltaTime)
        {
            _output?.Clear();
            CacheFrame();
            GroundCarry.Carry(_states, _motion);
            SampleMotion(deltaTime);
            _blend.Advance(deltaTime);
            _tuck.Advance(deltaTime);
            if (_blend.IsOff)
            {
                if (!_tuck.IsOff)
                    PoseTucked();
                return false;
            }
            if (_replant)
            {
                _replant = false;
                Replant();
            }
            AdvanceClock(deltaTime);
            _planTime += deltaTime;
            _refreshTargets = _planInterval <= 1 || ++_planFrame % _planInterval == 0;
            _plantedCount = 0;
            for (int i = 0; i < _states.Length; i++)
            {
                if (!_states[i].IsSwinging && !_states[i].IsFree)
                    _plantedCount++;
            }
            return true;
        }

        private void FinishPlan(float deltaTime)
        {
            for (int i = 0; i < _legs.Length; i++)
                UpdateLeg(i, _legs[i], ref _states[i], deltaTime);
            if (_refreshTargets)
                _planTime = 0f;
            UpdateSupport();
            UpdateSurfaceUp(deltaTime);
        }

        private void Pose(float deltaTime)
        {
            PoseBody(_snap ? 0f : deltaTime);
            _snap = false;
        }

        private void Wake()
        {
            _resting = false;
            _restTime = 0f;
        }

        private void TrackRest(float deltaTime)
        {
            bool settled = _blend.IsOn && (_tuck.IsOff || _tuck.IsOn) && !_replant && !_hasWeightParameters;
            _restTime = settled && IsCalm() && IsStill() ? _restTime + deltaTime : 0f;
            _resting = _restTime >= RestDelay * _clock.PendulumTime;
        }

        private bool IsCalm()
        {
            float speed = RestSpeed * _clock.LegLength;
            float speedSqr = speed * speed;
            float spinSqr = RestSpin * RestSpin;
            return _motion.Velocity.sqrMagnitude < speedSqr && _motion.GroundVelocity.sqrMagnitude < speedSqr && _intendedVelocity.sqrMagnitude < speedSqr && _motion.AngularVelocity.sqrMagnitude < spinSqr && _motion.GroundAngularVelocity.sqrMagnitude < spinSqr;
        }

        private bool HasGravityChanged()
        {
            return (GravityOverride ?? Physics.gravity) != _gravity;
        }

        private bool IsStill()
        {
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            float distance = RestDistance * _clock.LegLength;
            float distanceSqr = distance * distance;
            bool still = (position - _restPosition).sqrMagnitude <= distanceSqr && MotionTracker.AngleVector(rotation * Quaternion.Inverse(_restRotation)).sqrMagnitude <= RestAngle * RestAngle;
            for (int i = 0; i < _legs.Length && still; i++)
            {
                ref readonly LegState state = ref _states[i];
                bool grounded = ReferenceEquals(state.Ground, null) || state.Ground != null && (state.Ground.TransformPoint(state.GroundPosition) - state.FootPosition).sqrMagnitude <= distanceSqr;
                still = !state.IsSwinging && !state.IsFree && grounded && (_legs[i].Upper.position - _restUppers[i]).sqrMagnitude <= distanceSqr;
            }
            if (still) return true;
            _restPosition = position;
            _restRotation = rotation;
            for (int i = 0; i < _legs.Length; i++)
                _restUppers[i] = _legs[i].Upper.position;
            return false;
        }

        private void Plant(Leg leg, ref LegState state, Vector3 position, Quaternion rotation, bool onGround, Collider surface)
        {
            state.IsSwinging = false;
            state.IsFree = !onGround;
            state.OnGround = onGround;
            state.FootPosition = position;
            state.FootRotation = rotation;
            state.ReachExhausted = false;
            state.Overstretched = false;
            state.StanceTime = 0f;
            state.AnklePosition = position;
            state.FreeLocal = ToBodyPoint(position);
            state.FreeVelocity = Vector3.zero;
            if (leg.HasFoot)
                leg.Foot.Plant(state.MaxReach);
            state.SupportAnkle = position;
            GroundCarry.Attach(ref state, onGround ? surface : null);
        }

        private void Initialize()
        {
            LegState[] previous = _states;
            _states = null;
            if (!Application.isPlaying && !HasEditModeSetup()) return;
            _surfaceUp = transform.up;
            CacheFrame();
            _probe.Configure(_groundMask, _probeHeight, _probeDepth, _probeRadius, _maxSlope, _climb);
            IgnoreOwnColliders();
            bool keepRest = _playing && previous != null && previous.Length == _legs.Length;
            _states = new LegState[_legs.Length];
            _restUppers = new Vector3[_legs.Length];
            Wake();
            _snap = false;
            _stanceSpan = 0f;
            _motion.Reset(_frame.Position, _frame.Rotation);
            _planarSpeed = 0f;
            _travelDirection = Vector3.forward;
            for (int i = 0; i < _legs.Length; i++)
            {
                if (keepRest)
                    CopyRest(previous[i], ref _states[i]);
                else
                    CaptureRest(_legs[i], ref _states[i]);
            }
            _clock.Initialize(_gait, _legs, _states, _gravityStrength);
            for (int i = 0; i < _legs.Length; i++)
                PlantAtRest(_legs[i], ref _states[i]);
            UpdateSupport();
            PoseBody(0f);
        }

        private void IgnoreOwnColliders()
        {
            _probe.Ignore(transform);
            for (int i = 0; i < _ignored.Count; i++)
            {
                if (_ignored[i] != null)
                    _probe.Ignore(_ignored[i]);
            }
        }

        private void CaptureRest(Leg leg, ref LegState state)
        {
            state.RestHipLocal = ToBodyPoint(leg.transform.position);
            state.RestUpperLocal = ToBodyPoint(leg.Upper.position);
            state.ChainLength = leg.ChainLength;
            state.MaxReach = leg.MaxReach;
            state.RestFootLocal = ToBodyPoint(leg.RestTipPosition);
            state.RestForwardLocal = ToBodyDirection(leg.transform.forward);
            state.RestAnkle = Quaternion.Inverse(leg.Lower.rotation) * leg.Tip.rotation;
            state.HipHeight = state.RestHipLocal.y - state.RestFootLocal.y + leg.TipHeight;
            state.TuckUpperLocal = transform.InverseTransformPoint(leg.Upper.position);
            state.TuckFootLocal = transform.InverseTransformPoint(leg.RestTipPosition);
        }

        private bool HasEditModeSetup()
        {
            if (_gait == null || _style == null || _legs == null) return false;
            for (int i = 0; i < _legs.Length; i++)
            {
                if (_legs[i] == null || !_legs[i].IsValid) return false;
            }
            return true;
        }

        private void SnapToGround()
        {
            if (!transform.hasChanged) return;
            transform.hasChanged = false;
            if (_states == null)
                Initialize();
            if (_states == null) return;
            CacheFrame();
            IgnoreOwnColliders();
            for (int i = 0; i < _legs.Length; i++)
                PlantAtRest(_legs[i], ref _states[i]);
            UpdateSupport();
            PoseBody(0f);
        }

        private void PlantAtRest(Leg leg, ref LegState state)
        {
            _planner.UpdateTarget(leg, ref state, 0f, 0f, 0f);
            Plant(leg, ref state, state.TargetPosition, state.TargetRotation, state.TargetOnGround, state.TargetSurface);
        }

        private void Replant()
        {
            Vector3 up = _frame.Up;
            for (int i = 0; i < _legs.Length; i++)
            {
                Leg leg = _legs[i];
                ref LegState state = ref _states[i];
                Vector3 foot = leg.Tip.position;
                bool onGround = _probe.Probe(foot, up, state.HipHeight, out Vector3 point, out Vector3 normal, out Collider surface, out _);
                if (onGround)
                    foot = point + normal * leg.TipHeight;
                Plant(leg, ref state, foot, Quaternion.LookRotation(Vector3.ProjectOnPlane(_frame.Rotation * state.RestForwardLocal, normal), normal), onGround, surface);
                state.FootholdOffset = Vector3.zero;
                _clock.Sync(ref state);
            }
        }

        private void UpdateSupport()
        {
            for (int i = 0; i < _legs.Length; i++)
            {
                ref LegState state = ref _states[i];
                if (state.IsSwinging || state.IsFree) continue;
                Leg leg = _legs[i];
                state.SupportAnkle = leg.HasFoot ? leg.Foot.Support(Context(leg, state, state.FootPosition, state.FootRotation, Vector3.zero), false) : state.AnklePosition;
            }
        }

        private Vector3 LiftOffSupportAnkle(Leg leg, in LegState state, Vector3 bodyShift)
        {
            if (!leg.HasFoot)
                return state.LiftOffPosition;
            return leg.Foot.Support(Context(leg, state, state.LiftOffPosition, state.LiftOffRotation, bodyShift), true);
        }

        private void PoseBody(float deltaTime)
        {
            BeforeSolve?.Invoke(deltaTime);
            float weight = Application.isPlaying ? _blend.Value : 1f;
            for (int i = 0; i < _legs.Length; i++)
            {
                if (_states[i].IsSwinging)
                {
                    KeepInReach(_legs[i], ref _states[i]);
                }
                else if (!_states[i].IsFree)
                {
                    GiveFoot(_legs[i], ref _states[i]);
                    CatchStep(_legs[i], ref _states[i]);
                }
                PoseLeg(i, _legs[i], ref _states[i], weight);
            }
        }

        private void CacheFrame()
        {
            Quaternion rotation = transform.rotation;
            _gravity = GravityOverride ?? Physics.gravity;
            _gravityStrength = _gravity.magnitude;
            Vector3 up = FrameUp(rotation);
            Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, up);
            if (forward.sqrMagnitude < RotationEpsilon)
                forward = Vector3.ProjectOnPlane(rotation * Vector3.down, up);
            _frame = new BodyFrame(transform.position, forward.sqrMagnitude > RotationEpsilon ? Quaternion.LookRotation(forward, up) : rotation, up);
            _probe.Source = _groundQuery != null && _groundQuery.isActiveAndEnabled ? _groundQuery : null;
            _planner ??= new FootPlanner(_probe, _motion, _clock);
            _planner.Begin(_frame, _gait, _style, _probeHeight, _probeRadius, _footholdSearch, _limitStanceToReach);
        }

        private void SampleMotion(float deltaTime)
        {
            float lag = _velocityLag * _clock.PendulumTime;
            if (!_motionSupplied)
            {
                _intendedVelocity = Vector3.zero;
                _motion.Sample(_frame.Position, _frame.Rotation, lag, deltaTime);
                return;
            }
            _motionSupplied = false;
            _motion.Supply(_frame.Position, _frame.Rotation, _suppliedVelocity, _intendedVelocity, lag, deltaTime);
        }

        private void AdvanceClock(float deltaTime)
        {
            _planarSpeed = Vector3.ProjectOnPlane(_motion.Velocity, _frame.Up).magnitude;
            if (_limitStanceToReach)
                MeasureStance(deltaTime);
            else
                _stanceSpan = 0f;
            _clock.UpdateTiming(_planarSpeed, _gravityStrength, _stanceSpan);
            UpdateTravelDirection();
            _clock.Advance(deltaTime, _legs, _states);
        }

        private void UpdateTravelDirection()
        {
            Vector3 velocity = ToBodyDirection(_motion.Velocity);
            velocity.y = 0f;
            float speed = velocity.magnitude;
            _travelDirection = speed > RotationEpsilon ? Vector3.Slerp(Vector3.forward, velocity / speed, _clock.RollWeight) : Vector3.forward;
        }

        private float Alignment(Quaternion footRotation)
        {
            Vector3 forward = ToBodyDirection(footRotation * Vector3.forward);
            forward.y = 0f;
            float length = forward.magnitude;
            return length > RotationEpsilon ? Vector3.Dot(forward, _travelDirection) / length : 0f;
        }

        private void UpdateLeg(int index, Leg leg, ref LegState state, float deltaTime)
        {
            LegTiming(state, out float legPhase, out float dutyFactor, out float touchdownTime, out float landingTime);
            state.DutyFactor = dutyFactor;
            state.PreviousLegPhase = legPhase;
            float cycleDuration = _clock.CycleDuration;
            bool inSwingWindow = legPhase >= dutyFactor;
            if (state.IsSwinging && _plantedCount == 0 && !state.TargetInReach)
                Release(ref state);
            if (state.IsFree)
            {
                state.WasInSwingWindow = inSwingWindow;
                Hang(index, leg, ref state, legPhase, touchdownTime, landingTime, deltaTime);
                return;
            }
            if (!state.IsSwinging)
                state.StanceTime += deltaTime;
            if (!state.IsSwinging && WantsLiftOff(state, legPhase, dutyFactor, state.StanceTime))
                TryLiftOff(index, leg, ref state, legPhase, touchdownTime, landingTime);
            else if (!inSwingWindow && state.WasInSwingWindow && state.IsSwinging)
                Land(index, leg, ref state);
            state.WasInSwingWindow = inSwingWindow;
            if (state.IsFree) return;
            state.SwingProgress = state.IsSwinging ? (legPhase - state.SwingStartPhase) / (1f - state.SwingStartPhase) : 0f;
            state.SwingDuration = (1f - state.SwingStartPhase) * cycleDuration;
            if (state.IsSwinging)
            {
                Swing(leg, ref state, touchdownTime, landingTime, state.SwingProgress, deltaTime);
            }
            else
            {
                state.AnklePosition = leg.HasFoot ? leg.Foot.Stance(Context(leg, state, state.FootPosition, state.FootRotation, Vector3.zero), legPhase / state.DutyFactor, inSwingWindow) : state.FootPosition;
            }
        }

        private void TryLiftOff(int index, Leg leg, ref LegState state, float legPhase, float touchdownTime, float landingTime)
        {
            _planner.UpdateTarget(leg, ref state, touchdownTime, landingTime, 0f);
            float settleDistance = _gait.SettleDistance * state.HipHeight;
            bool displaced = (state.TargetPosition - state.FootPosition).sqrMagnitude > settleDistance * settleDistance;
            bool twisted = leg.HasFoot && leg.Foot.Oriented && Quaternion.Angle(state.FootRotation, state.TargetRotation) > _gait.SettleAngle;
            if (!displaced && !twisted) return;
            _plantedCount--;
            BeginSwing(leg, ref state, legPhase);
            if (FootLifted != null)
                FootLifted(Step(index, leg, state));
        }

        private void BeginSwing(Leg leg, ref LegState state, float legPhase)
        {
            state.IsSwinging = true;
            state.IsFree = false;
            state.ReachExhausted = false;
            state.Overstretched = false;
            state.SwingStartPhase = legPhase;
            state.LiftOffPosition = state.FootPosition;
            state.LiftOffAnklePosition = state.AnklePosition;
            state.LiftOffRotation = state.FootRotation;
            if (leg.HasFoot)
                leg.Foot.LiftOff(Context(leg, state, state.FootPosition, state.FootRotation, Vector3.zero));
            state.LiftOffAnkleOffset = Quaternion.Inverse(state.FootRotation) * (state.AnklePosition - state.FootPosition);
            _planner.BeginSwing(leg, ref state);
        }

        private void Swing(Leg leg, ref LegState state, float touchdownTime, float landingTime, float t, float deltaTime)
        {
            if (_refreshTargets)
                _planner.UpdateTarget(leg, ref state, touchdownTime, landingTime, _planTime);
            float travel = _planner.SwingLift(leg, ref state, t, deltaTime, out Vector3 lift);
            Vector3 landingAnklePosition = state.TargetPosition;
            if (leg.HasFoot)
            {
                FootContext context = Context(leg, state, state.TargetPosition, state.TargetRotation, Vector3.zero);
                landingAnklePosition = leg.Foot.Landing(context);
                leg.Foot.Swing(context, travel);
            }
            state.LandingAnklePosition = landingAnklePosition;
            state.FootPosition = Vector3.LerpUnclamped(state.LiftOffPosition, state.TargetPosition, travel) + lift;
            state.AnklePosition = Vector3.LerpUnclamped(state.LiftOffAnklePosition, landingAnklePosition, travel) + lift;
            state.FootRotation = Quaternion.Slerp(state.LiftOffRotation, state.TargetRotation, travel);
        }

        private void Land(int index, Leg leg, ref LegState state)
        {
            if (!state.TargetInReach)
            {
                Release(ref state);
                return;
            }
            state.IsSwinging = false;
            state.IsFree = false;
            state.ReachExhausted = false;
            state.Overstretched = false;
            state.StanceTime = 0f;
            _plantedCount++;
            if (leg.HasFoot)
                leg.Foot.Plant(state.MaxReach);
            state.FootPosition = state.TargetPosition;
            state.FootRotation = state.TargetRotation;
            state.OnGround = true;
            GroundCarry.Attach(ref state, state.TargetSurface);
            if (FootLanded != null)
                FootLanded(Step(index, leg, state));
        }

        private void Release(ref LegState state)
        {
            state.IsSwinging = false;
            state.IsFree = true;
            state.OnGround = false;
            state.ReachExhausted = false;
            state.Overstretched = false;
            state.FreeLocal = ToBodyPoint(state.FootPosition);
            state.FreeVelocity = Vector3.zero;
            GroundCarry.Attach(ref state, null);
        }

        private void Hang(int index, Leg leg, ref LegState state, float legPhase, float touchdownTime, float landingTime, float deltaTime)
        {
            bool rejoin = WantsRejoin(legPhase, state.DutyFactor);
            if (_refreshTargets)
                _planner.UpdateTarget(leg, ref state, rejoin ? touchdownTime : 0f, rejoin ? landingTime : 0f, _planTime);
            state.SwingProgress = 0f;
            state.ReachExhausted = false;
            if (rejoin && state.TargetInReach)
            {
                BeginSwing(leg, ref state, legPhase);
                return;
            }
            Vector3 up = _frame.Up;
            state.FreeLocal = Vector3.SmoothDamp(state.FreeLocal, ToBodyPoint(HangGoal(leg, state)), ref state.FreeVelocity, _gait.FreeSmoothing * _clock.PendulumTime, Mathf.Infinity, deltaTime);
            state.FootPosition = _frame.ToWorldPoint(state.FreeLocal);
            state.FootRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(_frame.Rotation * state.RestForwardLocal, up), up);
            state.AnklePosition = state.FootPosition;
            state.SupportAnkle = state.FootPosition;
            if (rejoin || !state.TargetInReach || !Touches(leg, ref state)) return;
            bool first = OthersFree(index);
            Land(index, leg, ref state);
            if (!first) return;
            _clock.Align(state.PhaseOffset);
            for (int i = 0; i < _states.Length; i++)
                _clock.Sync(ref _states[i]);
        }

        private bool Touches(Leg leg, ref LegState state)
        {
            Vector3 up = _frame.Up;
            if (!_probe.Probe(state.FootPosition, up, state.HipHeight, out Vector3 point, out Vector3 normal, out Collider surface, out bool valid) || !valid) return false;
            Vector3 contact = point + normal * leg.TipHeight;
            if (Vector3.Dot(state.FootPosition - contact, normal) > _gait.SettleDistance * state.HipHeight * TouchdownSettleShare) return false;
            state.TargetPosition = contact;
            state.TargetRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(_frame.Rotation * state.RestForwardLocal, normal), normal);
            state.TargetSurface = surface;
            return true;
        }

        private Vector3 HangGoal(Leg leg, in LegState state)
        {
            Vector3 reachPoint = state.Placement;
            if (state.TargetOnGround)
            {
                Vector3 upper = leg.Upper.position;
                Vector3 toTarget = state.TargetPosition - upper;
                float reach = state.MaxReach * _gait.PlantReach;
                reachPoint = toTarget.sqrMagnitude > reach * reach ? upper + toTarget.normalized * reach : state.TargetPosition;
            }
            float fallSpeed = Mathf.Sqrt(_gravityStrength * _clock.LegLength);
            float rise = fallSpeed > 0f ? Mathf.Clamp01(Vector3.Dot(_motion.Velocity, _frame.Up) / fallSpeed) : 0f;
            return Vector3.Lerp(reachPoint, TuckPoint(state), _style.AirTuck * rise);
        }

        private bool OthersFree(int index)
        {
            for (int i = 0; i < _states.Length; i++)
            {
                if (i != index && !_states[i].IsFree) return false;
            }
            return true;
        }

        private void MeasureStance(float deltaTime)
        {
            Vector3 up = _frame.Up;
            Vector3 travel = _frame.Rotation * _travelDirection;
            float surfaceUp = Vector3.Dot(_surfaceUp, up);
            float grade = surfaceUp > MinSurfaceUp ? -Vector3.Dot(_surfaceUp, travel) / surfaceUp : 0f;
            float height = 0f;
            float reach = 0f;
            int count = 0;
            for (int i = 0; i < _states.Length; i++)
            {
                ref readonly LegState state = ref _states[i];
                if (state.IsFree || state.IsSwinging && !state.TargetInReach) continue;
                Vector3 toFoot = (state.IsSwinging ? state.TargetPosition : state.FootPosition) - _legs[i].Upper.position;
                height += grade * Vector3.Dot(toFoot, travel) - Vector3.Dot(toFoot, up);
                reach += state.MaxReach;
                count++;
            }
            if (count == 0) return;
            height /= count;
            reach /= count;
            float slope = 1f + grade * grade;
            float front = reach * _gait.PlantReach;
            float frontSpan = (grade * height + Mathf.Sqrt(Mathf.Max(front * front * slope - height * height, 0f))) / slope;
            float backSpan = (Mathf.Sqrt(Mathf.Max(reach * reach * slope - height * height, 0f)) - grade * height) / slope;
            float lead = _clock.LandingLead(_clock.DutyFactor) / _clock.DutyFactor;
            float span = frontSpan + backSpan;
            if (lead < 1f)
                span = Mathf.Min(span, backSpan / (1f - lead));
            span = Mathf.Max(span, 0f);
            _stanceSpan = _stanceSpan > 0f ? Mathf.Lerp(_stanceSpan, span, 1f - Mathf.Exp(-deltaTime / _clock.PendulumTime)) : span;
        }

        private void PoseLeg(int index, Leg leg, ref LegState state, float weight)
        {
            float tuck = _tuck.Value;
            bool oriented = leg.HasFoot && leg.Foot.Oriented;
            weight *= leg.PoseWeight * LegWeight(index);
            if (Drives(leg))
            {
                FlexFoot(leg, ref state, tuck);
                Vector3 target = PoseTarget(state, tuck);
                Quaternion foot = Quaternion.identity;
                bool hasFoot = leg.HasFoot && leg.Foot.TryRotate(leg, state.FootRotation, state.IsSwinging, state.SwingProgress, out foot);
                if (hasFoot && tuck > 0f)
                    foot = Quaternion.Slerp(foot, leg.PoseLower * state.RestAnkle, tuck);
                if (_output.Submit(index, target, leg.HintOffset(target, oriented, state.FootRotation), hasFoot, foot, weight)) return;
            }
            SolveLeg(leg, PoseTarget(state, tuck), oriented, state.FootRotation);
            if (FlexFoot(leg, ref state, tuck))
                SolveLeg(leg, state.AnklePosition, oriented, state.FootRotation);
            if (leg.HasFoot && leg.Foot.TryRotate(leg, state.FootRotation, state.IsSwinging, state.SwingProgress, out Quaternion rotated))
                leg.SetPoseTip(tuck > 0f ? Quaternion.Slerp(rotated, leg.PoseLower * state.RestAnkle, tuck) : rotated);
            if (weight < 1f)
                leg.BlendPose(weight);
            if (!leg.SolveOnly)
                leg.WritePose();
        }

        private void PoseTucked()
        {
            for (int i = 0; i < _legs.Length; i++)
            {
                Leg leg = _legs[i];
                Vector3 target = TuckPoint(_states[i]);
                bool oriented = leg.HasFoot && leg.Foot.Oriented;
                if (Drives(leg) && _output.Submit(i, target, leg.HintOffset(target, false, Quaternion.identity), oriented, leg.PoseLower * _states[i].RestAnkle, 1f)) continue;
                leg.Solve(target);
                if (oriented)
                    leg.SetPoseTip(leg.PoseLower * _states[i].RestAnkle);
                if (!leg.SolveOnly)
                    leg.WritePose();
            }
        }

        private Vector3 PoseTarget(in LegState state, float tuck)
        {
            return tuck > 0f ? Vector3.Lerp(state.AnklePosition, TuckPoint(state), tuck) : state.AnklePosition;
        }

        private static void SolveLeg(Leg leg, Vector3 target, bool oriented, Quaternion footRotation)
        {
            if (oriented)
                leg.Solve(target, footRotation);
            else
                leg.Solve(target);
        }

        private bool FlexFoot(Leg leg, ref LegState state, float tuck)
        {
            if (tuck > 0f || state.IsSwinging || state.IsFree || !leg.HasFoot) return false;
            if (!leg.Foot.Flex(Context(leg, state, state.FootPosition, state.FootRotation, Vector3.zero), out Vector3 ankle)) return false;
            state.AnklePosition = ankle;
            return true;
        }

        private Vector3 TuckPoint(in LegState state)
        {
            return transform.TransformPoint(Vector3.Lerp(state.TuckUpperLocal, state.TuckFootLocal, _style.TuckReach));
        }

        private void GiveFoot(Leg leg, ref LegState state)
        {
            state.ReachExhausted = false;
            if (!leg.HasFoot) return;
            float share = state.DutyFactor < _clock.FootfallInterval ? _gait.FlightPushOff : 1f;
            state.AnklePosition = leg.Foot.Give(Context(leg, state, state.FootPosition, state.FootRotation, Vector3.zero), leg.Upper.position, state.MaxReach, share, state.AnklePosition, out state.ReachExhausted);
        }

        private FootContext Context(Leg leg, in LegState state, Vector3 position, Quaternion rotation, Vector3 bodyShift)
        {
            Vector3 foot = ToBodyPoint(position) - bodyShift;
            FootContext context;
            context.Leg = leg;
            context.Style = _style;
            context.Position = position;
            context.Rotation = rotation;
            context.Alignment = Alignment(rotation);
            context.RollWeight = _clock.RollWeight;
            context.Trailing = Trailing(state, foot);
            return context;
        }

        private float Trailing(in LegState state, Vector3 bodyPoint)
        {
            return (state.RestUpperLocal.x - bodyPoint.x) * _travelDirection.x + (state.RestUpperLocal.z - bodyPoint.z) * _travelDirection.z;
        }

        private void KeepInReach(Leg leg, ref LegState state)
        {
            Vector3 toAnkle = state.AnklePosition - leg.Upper.position;
            float distanceSqr = toAnkle.sqrMagnitude;
            if (distanceSqr <= state.MaxReach * state.MaxReach) return;
            Vector3 shift = toAnkle * (state.MaxReach / Mathf.Sqrt(distanceSqr) - 1f);
            state.AnklePosition += shift;
            state.FootPosition += shift;
        }

        private void CatchStep(Leg leg, ref LegState state)
        {
            float distanceSqr = (state.AnklePosition - leg.Upper.position).sqrMagnitude;
            float reach = state.MaxReach * _gait.Overreach;
            float limit = state.MaxReach * _gait.MaxOverreach;
            state.Overstretched = distanceSqr > limit * limit;
            if (distanceSqr > reach * reach && (state.Overstretched || Trailing(state, ToBodyPoint(state.AnklePosition)) > 0f))
                state.ReachExhausted = true;
        }

        private bool Drives(Leg leg)
        {
            return _output != null && !leg.SolveOnly && _animator.isActiveAndEnabled;
        }

        private float LegWeight(int index)
        {
            if (_animator == null || !_animator.isActiveAndEnabled) return 1f;
            float weight = _weightHash != 0 ? Mathf.Clamp01(_animator.GetFloat(_weightHash)) : 1f;
            int legHash = _legWeightHashes != null ? _legWeightHashes[index] : 0;
            return legHash != 0 ? weight * Mathf.Clamp01(_animator.GetFloat(legHash)) : weight;
        }

        private Vector3 GravityUp(Quaternion rotation)
        {
            return _gravityStrength * _gravityStrength > MinGravitySqr ? -_gravity / _gravityStrength : rotation * Vector3.up;
        }

        private Vector3 FrameUp(Quaternion rotation)
        {
            if (_upSource == UpSource.Transform)
                return rotation * Vector3.up;
            if (_upSource == UpSource.Surface && _surfaceUp.sqrMagnitude > MinUpSqr)
                return _surfaceUp;
            return GravityUp(rotation);
        }

        private void UpdateSurfaceUp(float deltaTime)
        {
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < _states.Length; i++)
            {
                if (!_states[i].IsSwinging && !_states[i].IsFree && _states[i].OnGround)
                    sum += _states[i].FootRotation * Vector3.up;
            }
            if (sum.sqrMagnitude < MinUpSqr)
            {
                for (int i = 0; i < _states.Length; i++)
                {
                    if (_states[i].IsSwinging && _states[i].TargetOnGround)
                        sum += _states[i].TargetRotation * Vector3.up;
                }
            }
            Vector3 target = sum.sqrMagnitude > MinUpSqr ? sum.normalized : GravityUp(transform.rotation);
            float lag = _surfaceLag * _clock.PendulumTime;
            _surfaceUp = lag > 0f && _surfaceUp.sqrMagnitude > MinUpSqr ? Vector3.Slerp(_surfaceUp, target, 1f - Mathf.Exp(-deltaTime / lag)) : target;
        }

        private void BuildOutput()
        {
            ResolveParameters();
            if (_animator == null || _states == null) return;
            _output = new LegAnimatorOutput(_animator, _legs);
            if (_output.IsActive) return;
            _output.Dispose();
            _output = null;
        }

        private void ReleaseOutput()
        {
            _output?.Dispose();
            _output = null;
        }

        private void ResolveParameters()
        {
            _weightHash = 0;
            _legWeightHashes = null;
            _hasWeightParameters = false;
            if (_animator == null || _legs == null) return;
            AnimatorControllerParameter[] parameters = _animator.parameters;
            _weightHash = FloatParameter(parameters, _weightParameter);
            _legWeightHashes = new int[_legs.Length];
            _hasWeightParameters = _weightHash != 0;
            for (int i = 0; i < _legs.Length; i++)
            {
                _legWeightHashes[i] = _legs[i] != null ? FloatParameter(parameters, _legs[i].WeightParameter) : 0;
                _hasWeightParameters |= _legWeightHashes[i] != 0;
            }
        }

        private static int FloatParameter(AnimatorControllerParameter[] parameters, string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type == AnimatorControllerParameterType.Float && parameters[i].name == name)
                    return parameters[i].nameHash;
            }
            return 0;
        }

        private Footstep Step(int index, Leg leg, in LegState state)
        {
            Vector3 normal = state.FootRotation * Vector3.up;
            return new Footstep(index, state.FootPosition - normal * leg.TipHeight, normal, state.Surface, _planarSpeed);
        }
    }
}
