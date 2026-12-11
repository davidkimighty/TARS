using System.Collections.Generic;
using UnityEngine;

namespace TARS.Ropes
{
    internal static class RopeBodies
    {
        private struct Record
        {
            public Vector3 Written;
            public Vector3 Drift;
            public long Step;
        }

        private static readonly Dictionary<EntityId, Record> Records = new Dictionary<EntityId, Record>();
        private static Vector3 _fall;
        private static float _limit;
        private static long _step;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Records.Clear();
        }

        public static void Begin(long step, float deltaTime)
        {
            Vector3 gravity = Physics.gravity;
            _fall = gravity * deltaTime;
            _limit = gravity.magnitude * deltaTime;
            _step = step;
        }

        public static Vector3 Predict(Rigidbody body, Vector3 velocity, bool movable)
        {
            EntityId id = body.GetEntityId();
            bool known = Records.TryGetValue(id, out Record record);
            if (known && record.Step == _step)
                return record.Drift;
            Vector3 fall = movable && body.useGravity ? _fall : Vector3.zero;
            if (known && _step - record.Step == 1)
                record.Drift = fall + Vector3.ClampMagnitude(velocity - record.Written - fall, _limit);
            else
                record.Drift = body.IsSleeping() ? Vector3.zero : fall;
            record.Written = velocity;
            record.Step = _step;
            Records[id] = record;
            return record.Drift;
        }

        public static void Write(Rigidbody body, Vector3 velocity)
        {
            EntityId id = body.GetEntityId();
            Record record = Records[id];
            record.Written = velocity;
            Records[id] = record;
            body.linearVelocity = velocity;
        }

        public static void Forget(Rigidbody body)
        {
            Records.Remove(body.GetEntityId());
        }
    }
}
