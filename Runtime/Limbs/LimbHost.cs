using System;
using System.Collections.Generic;
using TARS.Core;
using UnityEngine;

namespace TARS.Limbs
{
    public abstract class LimbHost : MonoBehaviour
    {
        private const float MaxHitSpeed = 3f;

        public event Action<float> Hit;
        public event Action<Relocation> Relocated;

        private readonly List<Collider> _limbColliders = new List<Collider>();
        private readonly List<Rigidbody> _limbBodies = new List<Rigidbody>();

        public abstract Rigidbody Body { get; }
        public abstract ReadOnlySpan<Collider> Colliders { get; }
        public abstract bool IsBalanced { get; }
        public abstract Vector3 Velocity { get; }
        public abstract Vector3 IntendedVelocity { get; }
        public abstract float Mass { get; }
        public abstract Vector3? GravityOverride { get; }

        public abstract void Predict(float deltaTime, out Vector3 position, out Quaternion rotation);

        public abstract void AddImpulse(Vector3 impulse, Vector3 point);

        public void Register(Collider collider, bool collideWithBody)
        {
            bool known = false;
            for (int i = 0; i < _limbColliders.Count; i++)
            {
                Collider other = _limbColliders[i];
                if (other == collider)
                    known = true;
                else if (other != null)
                    Physics.IgnoreCollision(collider, other);
            }
            if (!known)
            {
                _limbColliders.Add(collider);
                _limbBodies.Add(collider.attachedRigidbody);
            }
            Ignore(collider, collideWithBody);
        }

        public void ReportHit(Vector3 impulse, Vector3 point)
        {
            float mass = Mass;
            impulse = Vector3.ClampMagnitude(impulse, MaxHitSpeed * mass);
            AddImpulse(impulse, point);
            Hit?.Invoke(impulse.magnitude / mass);
        }

        protected abstract void Ignore(Collider collider, bool collideWithBody);

        protected void Relocate(Relocation relocation)
        {
            Relocated?.Invoke(relocation);
        }

        protected bool AreLimbsCalm(float speed)
        {
            float limit = speed * speed;
            for (int i = 0; i < _limbBodies.Count; i++)
            {
                Rigidbody body = _limbBodies[i];
                if (body == null || body.isKinematic || body.IsSleeping()) continue;
                if (body.linearVelocity.sqrMagnitude > limit || body.angularVelocity.sqrMagnitude > limit) return false;
            }
            return true;
        }

        protected bool AreLimbsAwake()
        {
            for (int i = 0; i < _limbBodies.Count; i++)
            {
                Rigidbody body = _limbBodies[i];
                if (body != null && !body.isKinematic && !body.IsSleeping()) return true;
            }
            return false;
        }

        protected void SleepLimbs()
        {
            for (int i = 0; i < _limbBodies.Count; i++)
            {
                Rigidbody body = _limbBodies[i];
                if (body != null && !body.isKinematic)
                    body.Sleep();
            }
        }

        protected void WakeLimbs()
        {
            for (int i = 0; i < _limbBodies.Count; i++)
            {
                Rigidbody body = _limbBodies[i];
                if (body != null && !body.isKinematic)
                    body.WakeUp();
            }
        }
    }
}
