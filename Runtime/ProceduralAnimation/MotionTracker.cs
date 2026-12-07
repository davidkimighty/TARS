using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal sealed class MotionTracker
    {
        private const float RotationEpsilon = 1e-6f;

        private Vector3 _velocity;
        private Vector3 _acceleration;
        private Vector3 _angularVelocity;
        private Vector3 _targetVelocity;
        private Vector3 _groundVelocity;
        private Vector3 _groundAngularVelocity;
        private Vector3 _groundTravel;
        private Vector3 _groundSpin;
        private Vector3 _previousPosition;
        private Quaternion _previousRotation;
        private Vector3 _stepPosition;
        private Quaternion _stepRotation;
        private int _stepCount;
        private bool _frameDriven;
        private bool _supplied;

        public Vector3 Velocity => _velocity;
        public Vector3 Acceleration => _acceleration;
        public Vector3 AngularVelocity => _angularVelocity;
        public Vector3 GroundVelocity => _groundVelocity;
        public Vector3 GroundAngularVelocity => _groundAngularVelocity;

        public static Vector3 AngleVector(Quaternion delta)
        {
            if (delta.w < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            Vector3 imaginary = new Vector3(delta.x, delta.y, delta.z);
            float sinHalfAngle = imaginary.magnitude;
            return imaginary * (sinHalfAngle > RotationEpsilon ? 2f * Mathf.Atan2(sinHalfAngle, delta.w) / sinHalfAngle : 2f);
        }

        public void Reset(Vector3 position, Quaternion rotation)
        {
            _velocity = Vector3.zero;
            _acceleration = Vector3.zero;
            _angularVelocity = Vector3.zero;
            _targetVelocity = Vector3.zero;
            _groundVelocity = Vector3.zero;
            _groundAngularVelocity = Vector3.zero;
            _groundTravel = Vector3.zero;
            _groundSpin = Vector3.zero;
            _previousPosition = position;
            _previousRotation = rotation;
            _stepPosition = position;
            _stepRotation = rotation;
            _stepCount = 0;
            _frameDriven = false;
        }

        public void Step(Vector3 position, Quaternion rotation)
        {
            _stepPosition = position;
            _stepRotation = rotation;
            _stepCount++;
        }

        public void Carry(Vector3 travel, Vector3 spin)
        {
            _groundTravel += travel;
            _groundSpin += spin;
        }

        public void Supply(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 intendedVelocity, float lag, float deltaTime)
        {
            _supplied = true;
            _targetVelocity = intendedVelocity;
            _stepCount = 0;
            _frameDriven = true;
            Vector3 previousVelocity = _velocity;
            Filter(velocity, AngleVector(rotation * Quaternion.Inverse(_previousRotation)) / deltaTime, lag, deltaTime);
            _acceleration = Vector3.Lerp(_acceleration, (_velocity - previousVelocity) / deltaTime, Blend(lag, deltaTime));
            _previousPosition = position;
            _previousRotation = rotation;
        }

        public void Sample(Vector3 position, Quaternion rotation, float lag, float deltaTime)
        {
            _supplied = false;
            bool stepped = _stepCount > 0;
            bool movedInFrame = stepped ? !position.Equals(_stepPosition) || !rotation.Equals(_stepRotation) : !position.Equals(_previousPosition) || !rotation.Equals(_previousRotation);
            float sampleTime = deltaTime;
            if (!movedInFrame && !stepped && !_frameDriven) return;
            _frameDriven = movedInFrame || !stepped;
            if (!movedInFrame && stepped)
                sampleTime = _stepCount * Time.fixedDeltaTime;
            _stepCount = 0;
            Vector3 previousVelocity = _velocity;
            Filter((position - _previousPosition) / sampleTime, AngleVector(rotation * Quaternion.Inverse(_previousRotation)) / sampleTime, lag, sampleTime);
            _acceleration = Vector3.Lerp(_acceleration, (_velocity - previousVelocity) / sampleTime, Blend(lag, sampleTime));
            _previousPosition = position;
            _previousRotation = rotation;
        }

        public void Predict(Vector3 origin, Vector3 up, float time, out Vector3 position, out Vector3 velocity)
        {
            Vector3 planarVelocity = Vector3.ProjectOnPlane(_velocity, up);
            position = origin + planarVelocity * time;
            velocity = planarVelocity;
            float speed = planarVelocity.magnitude;
            if (speed <= RotationEpsilon) return;
            Vector3 heading = planarVelocity / speed;
            Vector3 acceleration = Vector3.ProjectOnPlane(_acceleration, up);
            float tangential = Vector3.Dot(acceleration, heading);
            Accelerate(heading * Mathf.Min(tangential, 0f), speed, time, ref position, ref velocity);
            Accelerate(acceleration - heading * tangential, speed, time, ref position, ref velocity);
        }

        private static float Blend(float lag, float sampleTime)
        {
            return 1f - Mathf.Exp(-sampleTime / lag);
        }

        private void Filter(Vector3 rawVelocity, Vector3 rawAngularVelocity, float lag, float sampleTime)
        {
            Vector3 groundVelocity = _groundTravel / sampleTime;
            Vector3 groundAngularVelocity = _groundSpin / sampleTime;
            _groundTravel = Vector3.zero;
            _groundSpin = Vector3.zero;
            float blend = Blend(lag, sampleTime);
            _velocity = Vector3.Lerp(_velocity, rawVelocity - groundVelocity, blend);
            _angularVelocity = Vector3.Lerp(_angularVelocity, rawAngularVelocity - groundAngularVelocity, blend);
            _groundVelocity = Vector3.Lerp(_groundVelocity, groundVelocity, blend);
            _groundAngularVelocity = Vector3.Lerp(_groundAngularVelocity, groundAngularVelocity, blend);
        }

        private void Accelerate(Vector3 acceleration, float speed, float time, ref Vector3 position, ref Vector3 velocity)
        {
            float magnitude = acceleration.magnitude;
            if (magnitude <= 0f) return;
            float change = _supplied ? Mathf.Max(Vector3.Dot(_targetVelocity - _velocity, acceleration) / magnitude, 0f) : speed;
            float duration = Mathf.Min(time, change / magnitude);
            velocity += acceleration * duration;
            position += acceleration * (duration * (time - 0.5f * duration));
        }
    }
}
