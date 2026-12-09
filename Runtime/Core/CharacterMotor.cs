using System;
using UnityEngine;

namespace TARS.Core
{
    public class CharacterMotor : CharacterModule, ILocomotion
    {
        private const float MinLengthSqr = 1e-4f;
        private const float MinChangeSqr = 1e-10f;
        private const float MinJumpStrength = 0.9f;
        private const float StepProbeRadius = 0.05f;

        private static CharacterMotorSettings _defaultSettings;

        [SerializeField] private CharacterMotorSettings _settings;

        private readonly JumpState _jump = new JumpState();
        private readonly LeanFilter _lean = new LeanFilter();
        private Vector3 _target;
        private Vector3 _facing;
        private bool _wantsCrouch;
        private bool _heightBlocked;

        public event Action Jumped;

        public CharacterMotorSettings Settings => _settings;
        public Vector3 TargetVelocity => _target;
        public Vector3 Position => Character.Rigidbody.worldCenterOfMass;
        public Vector3 Velocity => Character.Rigidbody.linearVelocity;
        public Vector3 Up => Character.Up;
        public bool IsGrounded => Character.IsGrounded;
        public float MaxSpeed => _settings.MaxSpeed;
        public bool IsJumping => _jump.IsJumping;
        public bool IsCrouching => Character.HeightScale < 1f;
        protected internal override bool CanRest => _target.sqrMagnitude < MinLengthSqr && !_jump.IsJumping && !_jump.IsBuffered(_settings.JumpBuffer) && !_heightBlocked;

        protected override void Awake()
        {
            base.Awake();
            if (_settings == null)
                _settings = _defaultSettings != null ? _defaultSettings : _defaultSettings = ScriptableObject.CreateInstance<CharacterMotorSettings>();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            Restart();
        }

        public void Move(Vector3 velocity)
        {
            _target = velocity;
            if (velocity.sqrMagnitude >= MinLengthSqr)
                Character.Wake();
        }

        public void Jump()
        {
            _jump.Press();
            Character.Wake();
        }

        public void ReleaseJump()
        {
            _jump.Release();
        }

        public void Crouch(bool crouch)
        {
            if (crouch == _wantsCrouch) return;
            _wantsCrouch = crouch;
            Character.Wake();
        }

        protected internal override void Step(PhysicsCharacter character, float deltaTime)
        {
            Vector3 up = character.Up;
            UpdateCrouch(character);
            float speed = _settings.MaxSpeed * (character.HeightScale < 1f ? _settings.CrouchSpeed : 1f);
            Vector3 target = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(_target, up), speed);
            UpdateJump(character, up, deltaTime);
            StepUp(character, up, target);
            Drive(character, up, target, deltaTime);
            Turn(character, up, target, deltaTime);
        }

        protected internal override void Restart()
        {
            _lean.Reset();
            _jump.Reset();
            _facing = Vector3.zero;
        }

        private void UpdateCrouch(PhysicsCharacter character)
        {
            float scale = _wantsCrouch ? _settings.CrouchHeight : 1f;
            _heightBlocked = !Mathf.Approximately(character.HeightScale, scale) && !character.TrySetHeight(scale);
        }

        private void UpdateJump(PhysicsCharacter character, Vector3 up, float deltaTime)
        {
            GroundInfo ground = character.Ground;
            Rigidbody rigidbody = character.Rigidbody;
            float rise = Vector3.Dot(rigidbody.linearVelocity - ground.Velocity, up);
            JumpEvent jump = _jump.Step(ground.IsWalkable, character.Strength >= MinJumpStrength, rise, _settings.JumpBuffer, _settings.CoyoteTime, _settings.CrouchTime, deltaTime);
            if (jump == JumpEvent.Cut)
                rigidbody.AddForce(up * (-rise * (1f - _settings.JumpCut) * character.MassScale), ForceMode.VelocityChange);
            else if (jump == JumpEvent.Launch)
                Launch(character, up, rise);
            if (_jump.IsCrouching)
                character.LimitRide(Mathf.Lerp(1f, _settings.JumpCrouch, _jump.CrouchTime / _settings.CrouchTime));
            if (_jump.IsRising)
                character.Suspend();
        }

        private void Launch(PhysicsCharacter character, Vector3 up, float rise)
        {
            Rigidbody rigidbody = character.Rigidbody;
            GroundInfo ground = character.Ground;
            Vector3 change = up * (Mathf.Max(0f, _settings.JumpSpeed - rise) * character.MassScale);
            rigidbody.AddForce(change, ForceMode.VelocityChange);
            if (ground.Body != null && !ground.Body.isKinematic)
                ground.Body.AddForceAtPosition(change * -rigidbody.mass, ground.Point, ForceMode.Impulse);
            Jumped?.Invoke();
        }

        private void StepUp(PhysicsCharacter character, Vector3 up, Vector3 target)
        {
            if (!character.IsGrounded || target.sqrMagnitude < MinLengthSqr || _settings.StepHeight <= character.Settings.RideHeight) return;
            Vector3 direction = target.normalized;
            float gap = character.Ground.Distance - character.FootDepth;
            Vector3 floor = character.Rigidbody.worldCenterOfMass - up * character.Ground.Distance;
            Vector3 high = floor + up * (_settings.StepHeight + StepProbeRadius);
            float reach = character.HalfWidth + _settings.StepReach;
            if (character.Cast(high, direction, StepProbeRadius, reach, out _)) return;
            if (!character.Cast(high + direction * reach, -up, StepProbeRadius, _settings.StepHeight, out RaycastHit hit)) return;
            float rise = Vector3.Dot(hit.point - floor, up);
            if (rise + _settings.StepClearance <= gap || Vector3.Dot(hit.normal, up) < Mathf.Cos(character.Settings.MaxSlope * Mathf.Deg2Rad)) return;
            character.RaiseRide(rise + _settings.StepClearance);
        }

        private void Drive(PhysicsCharacter character, Vector3 up, Vector3 target, float deltaTime)
        {
            Rigidbody rigidbody = character.Rigidbody;
            GroundInfo ground = character.Ground;
            bool grounded = character.IsGrounded;
            Vector3 normal = grounded ? ground.Normal : up;
            Vector3 groundVelocity = grounded ? ground.Velocity : Vector3.zero;
            Vector3 velocity = Vector3.ProjectOnPlane(rigidbody.linearVelocity - groundVelocity, normal);
            Vector3 desired = Vector3.ProjectOnPlane(target, normal);
            float limit = _settings.Acceleration * (grounded ? 1f : _settings.AirControl) * character.Strength * deltaTime;
            Vector3 steep = ground.HasHit && !ground.IsWalkable ? ground.Normal : Vector3.zero;
            Vector3 change = grounded ? LocomotionDrive.Ground(velocity, desired, limit) : LocomotionDrive.Air(velocity, desired, limit, steep, up);
            if (grounded)
                character.LimitRide(Mathf.Lerp(1f, _settings.RunRide, Mathf.Sqrt(Mathf.InverseLerp(0f, _settings.MaxSpeed, velocity.magnitude))));
            if (change.sqrMagnitude >= MinChangeSqr)
            {
                Vector3 push = change * character.MassScale;
                rigidbody.AddForce(push, ForceMode.VelocityChange);
                if (grounded && ground.Body != null && !ground.Body.isKinematic)
                    ground.Body.AddForceAtPosition(push * -rigidbody.mass, ground.Point, ForceMode.Impulse);
            }
            _lean.Update(grounded ? change / deltaTime : Vector3.zero, up, character.Gravity.Strength, _settings.Lean, _settings.MaxLean, _settings.LeanTime, deltaTime);
            character.AddLean(_lean.Value);
        }

        private void Turn(PhysicsCharacter character, Vector3 up, Vector3 target, float deltaTime)
        {
            if (!_settings.FaceMovement) return;
            if (Vector3.ProjectOnPlane(_facing, up).sqrMagnitude < MinLengthSqr)
                _facing = Vector3.ProjectOnPlane(character.Rigidbody.rotation * Vector3.forward, up).normalized;
            if (character.IsGrounded)
                _facing = Quaternion.AngleAxis(Vector3.Dot(character.Ground.AngularVelocity, up) * Mathf.Rad2Deg * deltaTime, up) * _facing;
            if (target.sqrMagnitude >= MinLengthSqr && _facing.sqrMagnitude >= MinLengthSqr)
                _facing = Vector3.RotateTowards(_facing, target.normalized, _settings.TurnSpeed * Mathf.Deg2Rad * deltaTime, 0f);
            else if (target.sqrMagnitude >= MinLengthSqr)
                _facing = target.normalized;
            character.SetFacing(_facing);
        }
    }
}
