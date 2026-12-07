using System;
using TARS.Core;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.SoftBody
{
    [RequireComponent(typeof(SoftBodyCluster), typeof(SoftBodyPosture))]
    public class SoftBodyMotor : SoftBodyController, ILocomotion
    {
        private const float MinSpeedSqr = 1e-4f;
        private const float MinLengthSqr = 1e-8f;
        private const float GroundCosine = 0.5f;
        private const float WallCosine = 0.7f;
        private const float FullGrip = 3f;
        private const float JumpGrip = 0.5f;
        private const float BlockCosine = 0.5f;
        private const float PassMargin = 0.5f;
        private const float ObstacleSqr = 0.25f;
        private const float HoldTime = 0.5f;

        [SerializeField] private SoftBodyMotorSettings _settings;

        private readonly JumpState _jump = new JumpState();
        private readonly LeanFilter _lean = new LeanFilter();
        private SoftBodyCluster _cluster;
        private SoftBodyPosture _posture;
        private Vector3 _target;
        private float _grip;
        private float _restHeight;
        private float _restWidth;
        private float _heightLimit = 1f;
        private float _rideLimit = float.MaxValue;
        private float _squeeze = 1f;
        private float _squeezeAngle;
        private float _freeHeight = float.MaxValue;
        private float _freeWidth = float.MaxValue;
        private Vector3 _side;
        private float _widthHold;
        private float _heightHold;
        private bool[] _blocked;
        private float _crouch = 1f;
        private float _crouchHeight = 1f;
        private bool _wantsCrouch;
        private Vector3 _lastVelocity;
        private bool _hasVelocity;

        public event Action Jumped;

        public Vector3 TargetVelocity => _target;
        public Vector3 Position => _cluster.Center;
        public Vector3 Velocity => _cluster.Velocity;
        public Vector3 Up => _cluster.Gravity.Up;
        public bool IsGrounded => _grip > 0f;
        public float MaxSpeed => _settings.MaxSpeed;
        public bool IsJumping => _jump.IsJumping;
        public bool IsCrouching => _crouchHeight < 1f;
        internal override bool CanSleep => _target.sqrMagnitude < MinSpeedSqr && !_jump.IsJumping && !_jump.IsBuffered(_settings.JumpBuffer) && _crouch >= 1f && _crouchHeight == CrouchTarget && _heightLimit >= 1f && _squeeze >= 1f;
        private float CrouchTarget => _wantsCrouch ? _settings.CrouchHeight : 1f;

        private void Awake()
        {
            _cluster = GetComponent<SoftBodyCluster>();
            _posture = GetComponent<SoftBodyPosture>();
        }

        internal override void Step(SoftBodyState state, float deltaTime)
        {
            GravityFrame gravity = state.Gravity;
            if (gravity.IsWeightless) return;
            Vector3 up = gravity.Up;
            float weight = gravity.Strength;
            if (_restHeight <= 0f)
                MeasureRest(state);
            SoftBodyFrame frame = _posture.Frame;
            Vector3 target = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(_target, up), _settings.MaxSpeed * (_wantsCrouch ? _settings.CrouchSpeed : 1f));
            ReadGround(state, up, out Vector3 normal, out Vector3 groundVelocity);
            Vector3 centering = Feel(state, frame, up, normal, target, deltaTime);
            UpdateJump(state, frame, up, groundVelocity, deltaTime);
            _crouchHeight = Mathf.MoveTowards(_crouchHeight, CrouchTarget, _settings.ShapeRate * deltaTime);
            Drive(state, frame, up, normal, groundVelocity, target + centering, weight, deltaTime);
            state.HeightLimit = Mathf.Min(_heightLimit, Mathf.Min(_crouch, _crouchHeight));
            state.RideLimit = _rideLimit;
            state.Roles.Squeeze = _squeeze;
            state.Roles.SqueezeAngle = _squeezeAngle;
            state.Lean = _lean.Value;
        }

        public void Move(Vector3 velocity)
        {
            _target = velocity;
            if (velocity.sqrMagnitude >= MinSpeedSqr && _cluster.IsSleeping)
                _cluster.Wake();
        }

        public void Jump()
        {
            _jump.Press();
            if (_cluster.IsSleeping)
                _cluster.Wake();
        }

        public void ReleaseJump()
        {
            _jump.Release();
        }

        public void Crouch(bool crouch)
        {
            if (crouch == _wantsCrouch) return;
            _wantsCrouch = crouch;
            if (_cluster.IsSleeping)
                _cluster.Wake();
        }

        internal override void Restart()
        {
            _lean.Reset();
            _crouch = 1f;
            _jump.Reset();
        }

        private void MeasureRest(SoftBodyState state)
        {
            float top = float.MinValue;
            float bottom = float.MaxValue;
            float widest = 0f;
            for (int i = 0; i < state.Roles.Slots.Length; i++)
            {
                float3 slot = state.Roles.Slots[i];
                top = Mathf.Max(top, slot.y);
                bottom = Mathf.Min(bottom, slot.y);
                widest = Mathf.Max(widest, math.length(slot.xz));
            }
            _restHeight = top - bottom + 2f * state.Radius;
            _restWidth = 2f * (widest + state.Radius);
            _blocked = new bool[state.Bodies.Length];
        }

        private void ReadGround(SoftBodyState state, Vector3 up, out Vector3 normal, out Vector3 groundVelocity)
        {
            normal = Vector3.zero;
            groundVelocity = Vector3.zero;
            int grounded = 0;
            int moving = 0;
            for (int i = 0; i < state.ContactCounts.Length; i++)
            {
                if (state.ContactCounts[i] == 0) continue;
                Vector3 contact = state.ContactNormals[i].normalized;
                if (Vector3.Dot(contact, up) < GroundCosine) continue;
                normal += contact;
                grounded++;
                Rigidbody ground = state.ContactBodies[i];
                if (ground == null) continue;
                groundVelocity += ground.GetPointVelocity(state.ContactPoints[i]);
                moving++;
            }
            _grip = Mathf.Max(Mathf.Clamp01(grounded / FullGrip), _posture.Support);
            normal = grounded > 0 ? normal.normalized : up;
            if (moving > 0)
                groundVelocity /= moving;
        }

        private Vector3 Feel(SoftBodyState state, in SoftBodyFrame frame, Vector3 up, Vector3 ground, Vector3 target, float deltaTime)
        {
            float rideHeight = _posture.RideHeight;
            float core = 2f * state.Radius;
            float margin = state.Radius * PassMargin;
            Vector3 center = frame.Center;
            Vector3 direction = Vector3.zero;
            if (target.sqrMagnitude >= MinSpeedSqr)
            {
                direction = target.normalized;
                _side = Vector3.Cross(up, direction);
            }
            float lowest = float.MaxValue;
            float highest = float.MinValue;
            float leftmost = float.MaxValue;
            float rightmost = float.MinValue;
            float ahead = 0f;
            int blocked = 0;
            bool pressedLeft = false;
            bool pressedRight = false;
            bool pressedTop = false;
            for (int i = 0; i < _blocked.Length; i++)
            {
                Vector3 offset = (Vector3)state.Positions[i] - center;
                float height = Vector3.Dot(offset, up);
                float across = Vector3.Dot(offset, _side);
                lowest = Mathf.Min(lowest, height);
                highest = Mathf.Max(highest, height);
                leftmost = Mathf.Min(leftmost, across);
                rightmost = Mathf.Max(rightmost, across);
                _blocked[i] = false;
                if (!IsObstructed(state, i, ground, out Vector3 normal)) continue;
                float push = Vector3.Dot(normal, _side);
                pressedLeft |= push >= WallCosine;
                pressedRight |= push <= -WallCosine;
                pressedTop |= Vector3.Dot(normal, up) <= -GroundCosine;
                if (Vector3.Dot(normal, direction) > -BlockCosine) continue;
                _blocked[i] = true;
                ahead += Vector3.Dot(offset, direction);
                blocked++;
            }
            float left = float.MaxValue;
            float right = float.MinValue;
            float top = float.MinValue;
            bool narrow = false;
            bool low = false;
            if (blocked > 0)
            {
                ahead = ahead / blocked - margin;
                for (int i = 0; i < _blocked.Length; i++)
                {
                    Vector3 offset = (Vector3)state.Positions[i] - center;
                    if (_blocked[i] || Vector3.Dot(offset, direction) < ahead) continue;
                    float across = Vector3.Dot(offset, _side);
                    left = Mathf.Min(left, across);
                    right = Mathf.Max(right, across);
                    top = Mathf.Max(top, Vector3.Dot(offset, up));
                }
                for (int i = 0; i < _blocked.Length && right >= left; i++)
                {
                    if (!_blocked[i]) continue;
                    Vector3 offset = (Vector3)state.Positions[i] - center;
                    float across = Vector3.Dot(offset, _side);
                    if (across < left - margin || across > right + margin)
                        narrow = true;
                    else if (Vector3.Dot(offset, up) > top + margin)
                        low = true;
                }
            }
            float yielding = _settings.ShapeRate * deltaTime;
            float recovery = _settings.Recovery * deltaTime;
            float width = rightmost - leftmost + core;
            float riding = Mathf.Min(rideHeight, _rideLimit);
            float tall = highest - lowest + core + riding;
            bool pinched = pressedLeft && pressedRight;
            _widthHold = narrow || pinched ? HoldTime : _widthHold - deltaTime;
            _heightHold = low || pressedTop ? HoldTime : _heightHold - deltaTime;
            if (narrow)
                _freeWidth = Mathf.Max(right - left + core, Mathf.Min(_freeWidth, width) - yielding * (_restWidth - core));
            else if (pinched)
                _freeWidth = Mathf.Min(_freeWidth, width) - recovery * (_restWidth - core);
            else if (_widthHold <= 0f)
                _freeWidth += recovery * (_restWidth - core);
            if (low)
                _freeHeight = Mathf.Max(top - lowest + core + riding, Mathf.Min(_freeHeight, tall) - yielding * (_restHeight - core));
            else if (pressedTop)
                _freeHeight = Mathf.Min(_freeHeight, tall) - recovery * (_restHeight - core);
            else if (_heightHold <= 0f)
                _freeHeight += recovery * (_restHeight - core);
            float minBody = core + (_restHeight - core) * _settings.MinHeight;
            float ride = Mathf.Clamp(_freeHeight - minBody, 0f, rideHeight);
            float heightLimit = Mathf.Clamp((_freeHeight - ride - core) / (_restHeight - core), _settings.MinHeight, 1f);
            float squeeze = Mathf.Clamp((_freeWidth - core) / (_restWidth - core) * Mathf.Sqrt(_heightLimit), _settings.MinSqueeze, 1f);
            if (heightLimit >= 1f && ride >= rideHeight)
                _freeHeight = float.MaxValue;
            float rate = _settings.ShapeRate * deltaTime;
            _heightLimit = Mathf.MoveTowards(_heightLimit, heightLimit, rate);
            _rideLimit = ride >= rideHeight ? float.MaxValue : Mathf.MoveTowards(Mathf.Min(_rideLimit, rideHeight), ride, rate * _restHeight);
            _squeeze = Mathf.MoveTowards(_squeeze, squeeze, rate);
            if (squeeze >= 1f)
            {
                _freeWidth = float.MaxValue;
                return Vector3.zero;
            }
            Vector3 local = Quaternion.Inverse(frame.Rotation) * _side;
            _squeezeAngle = Mathf.Atan2(-local.z, local.x);
            return narrow ? _side * ((left + right) * 0.5f * _settings.Centering) : Vector3.zero;
        }

        private static bool IsObstructed(SoftBodyState state, int body, Vector3 ground, out Vector3 normal)
        {
            normal = Vector3.zero;
            if (state.ContactCounts[body] == 0) return false;
            Rigidbody other = state.ContactBodies[body];
            if (other != null && !other.isKinematic) return false;
            Vector3 contact = state.ContactNormals[body];
            normal = contact - ground * Mathf.Max(0f, Vector3.Dot(contact, ground));
            if (normal.sqrMagnitude < ObstacleSqr) return false;
            normal.Normalize();
            return true;
        }

        private void UpdateJump(SoftBodyState state, in SoftBodyFrame frame, Vector3 up, Vector3 groundVelocity, float deltaTime)
        {
            float rise = Vector3.Dot((Vector3)frame.Velocity - groundVelocity, up);
            JumpEvent jump = _jump.Step(_grip >= JumpGrip, _posture.IsStanding, rise, _settings.JumpBuffer, _settings.CoyoteTime, _settings.CrouchTime, deltaTime);
            if (jump == JumpEvent.Launch)
            {
                Vector3 change = up * Mathf.Max(0f, _settings.JumpSpeed - rise);
                AddVelocity(state, change);
                Push(state, -change / deltaTime, up);
                Jumped?.Invoke();
            }
            else if (jump == JumpEvent.Cut)
            {
                AddVelocity(state, up * (-rise * (1f - _settings.JumpCut)));
            }
            float rate = (1f - _settings.JumpCrouch) / _settings.CrouchTime * deltaTime;
            _crouch = Mathf.MoveTowards(_crouch, _jump.IsCrouching ? _settings.JumpCrouch : 1f, rate);
        }

        private static void AddVelocity(SoftBodyState state, Vector3 change)
        {
            for (int i = 0; i < state.Velocities.Length; i++)
                state.Velocities[i] += (float3)change;
        }

        private void Drive(SoftBodyState state, in SoftBodyFrame frame, Vector3 up, Vector3 normal, Vector3 groundVelocity, Vector3 target, float weight, float deltaTime)
        {
            Vector3 velocity = Vector3.ProjectOnPlane((Vector3)frame.Velocity - groundVelocity, normal);
            Vector3 desired = Vector3.ProjectOnPlane(target, normal);
            bool grounded = _grip > 0f;
            float control = (grounded ? Mathf.Lerp(_settings.AirControl, 1f, _grip) : _settings.AirControl) * _posture.Strength;
            float limit = _settings.Acceleration * control * deltaTime;
            Vector3 change = grounded ? LocomotionDrive.Ground(velocity, desired, limit) : LocomotionDrive.Air(velocity, desired, limit, Vector3.zero, up);
            Vector3 acceleration = _hasVelocity ? ((Vector3)frame.Velocity - _lastVelocity) / deltaTime : Vector3.zero;
            _lastVelocity = frame.Velocity;
            _hasVelocity = true;
            _lean.Update(acceleration, up, weight, _settings.Lean, _settings.MaxLean, _settings.LeanTime, deltaTime);
            if (change.sqrMagnitude < MinLengthSqr) return;
            Push(state, -change / deltaTime, up);
            change = Shove(state, change, up, deltaTime);
            Distribute(state, change, up, Lowest(state, up));
        }

        private void Distribute(SoftBodyState state, Vector3 change, Vector3 up, float lowest)
        {
            SoftBodyRoles roles = state.Roles;
            float top = 0f;
            for (int i = 0; i < roles.Slots.Length; i++)
                top = Mathf.Max(top, Mathf.Abs(roles.Slots[i].y));
            float total = 0f;
            for (int i = 0; i < roles.Slots.Length; i++)
                total += Weight(roles.Slots[i].y, top);
            for (int i = 0; i < roles.Slots.Length; i++)
            {
                int body = roles.Bodies[i];
                Vector3 push = change * (Weight(roles.Slots[i].y, top) * roles.Slots.Length / total);
                if (state.ContactCounts[body] > 0)
                {
                    Vector3 contact = state.ContactNormals[body].normalized;
                    float into = Vector3.Dot(push, contact);
                    Rigidbody other = state.ContactBodies[body];
                    if (into < 0f && (other == null || other.isKinematic))
                    {
                        push -= contact * into;
                        float rise = Vector3.Dot(state.Velocities[body], up);
                        bool step = Vector3.Dot(state.ContactPoints[body], up) - lowest + state.Radius <= _settings.StepHeight;
                        if (step && Vector3.Dot(contact, up) < WallCosine)
                            push += up * Mathf.Clamp(_settings.ClimbSpeed - rise, 0f, -into * _settings.Climb);
                    }
                }
                state.Velocities[body] += (float3)push;
            }
        }

        private float Weight(float height, float top)
        {
            return Mathf.Max(0f, 1f + _settings.TopBias * height / top);
        }

        private static float Lowest(SoftBodyState state, Vector3 up)
        {
            float lowest = float.MaxValue;
            for (int i = 0; i < state.Positions.Length; i++)
                lowest = Mathf.Min(lowest, Vector3.Dot(state.Positions[i], up));
            return lowest;
        }

        private static void Push(SoftBodyState state, Vector3 acceleration, Vector3 up)
        {
            int touching = 0;
            float mass = 0f;
            for (int i = 0; i < state.Bodies.Length; i++)
            {
                mass += state.Bodies[i].mass;
                if (IsPushedOff(state, i, up))
                    touching++;
            }
            if (touching > 0)
            {
                Vector3 force = acceleration * (mass / touching);
                for (int i = 0; i < state.Bodies.Length; i++)
                {
                    if (IsPushedOff(state, i, up))
                        state.ContactBodies[i].AddForceAtPosition(force, state.ContactPoints[i]);
                }
                return;
            }
            int supports = state.SupportBodies.Count;
            for (int i = 0; i < supports; i++)
                state.SupportBodies[i].AddForceAtPosition(acceleration * (mass / supports), state.SupportPoints[i]);
        }

        private static Vector3 Shove(SoftBodyState state, Vector3 change, Vector3 up, float deltaTime)
        {
            Rigidbody obstacle = null;
            Vector3 normal = Vector3.zero;
            Vector3 point = Vector3.zero;
            int count = 0;
            for (int i = 0; i < state.Bodies.Length; i++)
            {
                if (!IsBlockedBy(state, i, change)) continue;
                Rigidbody other = state.ContactBodies[i];
                if (obstacle == null)
                    obstacle = other;
                if (other != obstacle) continue;
                normal += state.ContactNormals[i].normalized;
                point += state.ContactPoints[i];
                count++;
            }
            normal = Vector3.ProjectOnPlane(normal, up);
            if (count == 0 || normal.sqrMagnitude < MinLengthSqr)
                return change;
            normal.Normalize();
            point /= count;
            point += up * Mathf.Min(0f, Vector3.Dot(obstacle.worldCenterOfMass - point, up));
            float mass = 0f;
            Vector3 velocity = Vector3.zero;
            for (int i = 0; i < state.Bodies.Length; i++)
            {
                mass += state.Bodies[i].mass;
                velocity += (Vector3)state.Velocities[i];
            }
            velocity /= state.Bodies.Length;
            float closing = Vector3.Dot(obstacle.GetPointVelocity(point) - velocity, normal);
            if (closing > 0f)
            {
                float impulse = closing * mass * obstacle.mass / (mass + obstacle.mass);
                obstacle.AddForceAtPosition(normal * -impulse, point, ForceMode.Impulse);
                Vector3 slowdown = normal * (impulse / mass);
                for (int i = 0; i < state.Velocities.Length; i++)
                    state.Velocities[i] += (float3)slowdown;
            }
            float into = Vector3.Dot(change, normal);
            if (into >= 0f)
                return change;
            obstacle.AddForceAtPosition(normal * (into * mass / deltaTime), point);
            return change - normal * into;
        }

        private static bool IsBlockedBy(SoftBodyState state, int body, Vector3 change)
        {
            Rigidbody other = state.ContactBodies[body];
            return other != null && !other.isKinematic && Vector3.Dot(state.ContactNormals[body], change) < 0f;
        }

        private static bool IsPushedOff(SoftBodyState state, int body, Vector3 up)
        {
            Rigidbody ground = state.ContactBodies[body];
            return ground != null && !ground.isKinematic && Vector3.Dot(state.ContactNormals[body].normalized, up) >= GroundCosine;
        }
    }
}
