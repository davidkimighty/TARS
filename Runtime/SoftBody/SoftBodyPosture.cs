using System;
using Unity.Collections;
using Unity.Jobs;
using TARS.Core;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.SoftBody
{
    [RequireComponent(typeof(SoftBodyCluster))]
    public class SoftBodyPosture : SoftBodyController
    {
        private enum Phase { Standing, Fallen, Rising }

        private const float SupportTime = 0.1f;
        private const float FullSupport = 0.5f;
        private const float RiseGrace = 2f;
        private const float ProbeReach = 2f;

        [SerializeField] private SoftBodyPostureSettings _settings;
        [SerializeField] private bool _active = true;

        private SoftBodyCluster _cluster;
        private NativeArray<SoftBodyFrame> _frame;
        private NativeArray<int> _candidate;
        private NativeArray<SlotAssignmentResult> _result;
        private int[] _probes;
        private Phase _phase;
        private float _phaseTime;
        private float _sinceRoleChange = float.MaxValue;
        private float _strength;
        private float _height = 1f;
        private float _support;
        private float _lift;
        private float3 _expectedVelocity;
        private bool _atRest = true;

        public bool IsActive => _active;
        public bool IsStanding => _active && _phase == Phase.Standing && _strength >= 1f;
        public float Strength => _strength;
        public bool HasFrame => _frame.IsCreated;
        public Quaternion Rotation => Frame.Rotation;
        public int RoleChanges { get; private set; }
        internal override bool CanSleep => _atRest;
        internal SoftBodyFrame Frame => _frame.IsCreated ? _frame[0] : default;
        internal float Support => _support;
        internal float RideHeight => _settings.RideHeight;

        private void Awake()
        {
            _cluster = GetComponent<SoftBodyCluster>();
        }

        private void OnEnable()
        {
            _phase = Phase.Standing;
            _phaseTime = 0f;
            _strength = 0f;
            _support = 0f;
            _atRest = false;
        }

        private void OnDestroy()
        {
            if (!_frame.IsCreated) return;
            _frame.Dispose();
            _candidate.Dispose();
            _result.Dispose();
        }

        internal override void Step(SoftBodyState state, float deltaTime)
        {
            Vector3 gravity = state.Gravity.Gravity;
            float weight = state.Gravity.Strength;
            _atRest = state.Gravity.IsWeightless;
            if (_atRest) return;
            bool first = !_frame.IsCreated;
            if (first)
                Prepare(state);
            Vector3 up = state.Gravity.Up;
            quaternion upRotation = Quaternion.FromToRotation(Vector3.up, up);
            Advance(state, upRotation, deltaTime);
            quaternion leaned = Quaternion.FromToRotation(Vector3.up, (up + state.Lean).normalized);
            SoftBodyPostureJob job = new SoftBodyPostureJob
            {
                Positions = state.Positions,
                Slots = state.Roles.Slots,
                Bodies = state.Roles.Bodies,
                Velocities = state.Velocities,
                Frame = _frame,
                Up = leaned,
                Shape = state.Roles.Shape,
                Frequency = _settings.Frequency,
                DampingRatio = _settings.DampingRatio,
                MaxAcceleration = _settings.MaxAcceleration,
                Strength = _strength * Mathf.Clamp01(_support / FullSupport),
                DeltaTime = deltaTime
            };
            job.Run();
            float3 velocity = _frame[0].Velocity;
            if (!first)
                MeasureSupport(velocity, gravity, weight, deltaTime);
            _lift = Lift(state, velocity, up, weight, deltaTime);
            _expectedVelocity = velocity + (float3)up * (_lift * deltaTime);
        }

        public void SetActive(bool active)
        {
            if (_active == active) return;
            _active = active;
            _atRest = false;
            Enter(Phase.Standing);
            _cluster.Wake();
        }

        internal override void Restart()
        {
            _support = 0f;
            _lift = 0f;
            _expectedVelocity = float3.zero;
            _phaseTime = 0f;
        }

        private void Prepare(SoftBodyState state)
        {
            int count = state.Bodies.Length;
            _frame = new NativeArray<SoftBodyFrame>(1, Allocator.Persistent);
            _candidate = new NativeArray<int>(count, Allocator.Persistent);
            _result = new NativeArray<SlotAssignmentResult>(1, Allocator.Persistent);
            float[] heights = new float[count];
            int[] order = new int[count];
            for (int i = 0; i < count; i++)
            {
                heights[i] = state.Roles.Slots[i].y;
                order[i] = i;
            }
            Array.Sort(heights, order);
            _probes = new int[Mathf.Min(_settings.SupportProbes, count)];
            Array.Copy(order, _probes, _probes.Length);
        }

        private void Enter(Phase phase)
        {
            _phase = phase;
            _phaseTime = 0f;
        }

        private void Advance(SoftBodyState state, quaternion up, float deltaTime)
        {
            SoftBodyFrame frame = _frame[0];
            bool misfit = frame.Error > _settings.FallError * state.Spacing;
            _phaseTime += deltaTime;
            _sinceRoleChange += deltaTime;
            if (_active && _phase == Phase.Standing && misfit)
            {
                Enter(Phase.Fallen);
            }
            else if (_active && _phase == Phase.Fallen && CanRise(frame))
            {
                if (_settings.Reorganize)
                    Reorganize(state, frame, up);
                Enter(Phase.Rising);
            }
            else if (_phase == Phase.Rising && _phaseTime >= _settings.RiseTime * RiseGrace)
            {
                Enter(Phase.Standing);
            }
            else if (_active && _phase == Phase.Standing && _settings.ReseatError > 0f && frame.Error > _settings.ReseatError * state.Spacing && _sinceRoleChange >= _settings.RoleCooldown)
            {
                Reorganize(state, frame, up);
            }
            bool limp = !_active || _phase == Phase.Fallen;
            float height = _active && limp ? _settings.CrouchHeight : 1f;
            float rate = deltaTime / (limp ? _settings.FallTime : _settings.RiseTime);
            _strength = Mathf.MoveTowards(_strength, limp ? 0f : 1f, rate);
            _height = Mathf.MoveTowards(_height, height, rate * (1f - _settings.CrouchHeight));
            state.Roles.Height = Mathf.Min(_height, state.HeightLimit);
            bool settled = _height == 1f && !state.Roles.IsBlending;
            _atRest = settled && (_active ? IsStanding && _settings.RideHeight <= 0f : _strength <= 0f);
        }

        private bool CanRise(in SoftBodyFrame frame)
        {
            return _phaseTime >= _settings.FallTime && _sinceRoleChange >= _settings.RoleCooldown && _support >= FullSupport && frame.Speed < _settings.CalmSpeed;
        }

        private void Reorganize(SoftBodyState state, in SoftBodyFrame frame, quaternion up)
        {
            float height = Mathf.Clamp(frame.Height, _settings.CrouchHeight, Mathf.Max(_settings.CrouchHeight, state.HeightLimit));
            SlotAssignmentJob job = new SlotAssignmentJob
            {
                Positions = state.Positions,
                Slots = state.Roles.Slots,
                Current = state.Roles.Bodies,
                Best = _candidate,
                Result = _result,
                Up = up,
                Shape = SoftBodyRoles.CreateShape(height, state.Roles.Squeeze, state.Roles.SqueezeAngle)
            };
            job.Run();
            if (_result[0].BestCost > _result[0].CurrentCost * (1f - _settings.MinRoleGain)) return;
            state.Roles.Assign(_candidate, state.Positions, height, _settings.RoleBlendTime);
            _sinceRoleChange = 0f;
            RoleChanges++;
        }

        private void MeasureSupport(Vector3 velocity, Vector3 gravity, float weight, float deltaTime)
        {
            float fall = Vector3.Dot(velocity - (Vector3)_expectedVelocity, gravity) / (weight * weight * deltaTime);
            float support = Mathf.Clamp01(1f - fall + _lift / weight);
            _support = Mathf.Lerp(_support, support, 1f - Mathf.Exp(-deltaTime / SupportTime));
        }

        private float Lift(SoftBodyState state, Vector3 velocity, Vector3 up, float weight, float deltaTime)
        {
            state.SupportBodies.Clear();
            state.SupportPoints.Clear();
            float rideHeight = Mathf.Min(_settings.RideHeight, state.RideLimit);
            if (rideHeight <= 0f || _strength <= 0f)
                return 0f;
            float share = (float)state.Bodies.Length / _probes.Length;
            float total = 0f;
            float lowest = state.Roles.Slots[_probes[0]].y;
            for (int i = 0; i < _probes.Length; i++)
            {
                int body = state.Roles.Bodies[_probes[i]];
                float clearance = rideHeight + (state.Roles.Slots[_probes[i]].y - lowest) * state.Roles.Height;
                Vector3 position = state.Positions[body];
                if (!state.Cast(position, -up, state.Radius, clearance * ProbeReach + state.Radius, _settings.GroundMask, out RaycastHit hit)) continue;
                Rigidbody ground = hit.rigidbody;
                Vector3 point = hit.distance > 0f ? hit.point : position - up * state.Radius;
                Vector3 groundVelocity = ground != null ? ground.GetPointVelocity(point) : Vector3.zero;
                float speed = Vector3.Dot(velocity - groundVelocity, up);
                float acceleration = PhysicsSpring.Acceleration(clearance - hit.distance, speed, _settings.SupportFrequency, _settings.SupportDampingRatio, deltaTime) + weight;
                acceleration = Mathf.Clamp(acceleration, 0f, _settings.MaxSupport * weight) * _strength;
                state.Velocities[body] += (float3)up * (acceleration * share * deltaTime);
                total += acceleration;
                if (ground == null || ground.isKinematic) continue;
                ground.AddForceAtPosition(up * (-acceleration * share * state.Bodies[body].mass), point);
                state.SupportBodies.Add(ground);
                state.SupportPoints.Add(point);
            }
            return total / _probes.Length;
        }
    }
}
