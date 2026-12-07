using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TARS.SoftBody
{
    internal struct SoftBodyFrame
    {
        public float3 Center;
        public float3 Velocity;
        public quaternion Rotation;
        public float Error;
        public float Height;
        public float Speed;
    }

    [BurstCompile]
    internal struct SoftBodyPostureJob : IJob
    {
        private const float MinStrength = 1e-3f;

        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Slots;
        [ReadOnly] public NativeArray<int> Bodies;
        public NativeArray<float3> Velocities;
        public NativeArray<SoftBodyFrame> Frame;
        public quaternion Up;
        public float3x3 Shape;
        public float Frequency;
        public float DampingRatio;
        public float MaxAcceleration;
        public float Strength;
        public float DeltaTime;

        public void Execute()
        {
            SoftBodyFrame frame = Measure();
            Frame[0] = frame;
            if (Strength >= MinStrength)
                Pull(frame);
        }

        private SoftBodyFrame Measure()
        {
            int count = Slots.Length;
            SoftBodyFrame frame = default;
            for (int i = 0; i < count; i++)
            {
                frame.Center += Positions[i];
                frame.Velocity += Velocities[i];
            }
            frame.Center /= count;
            frame.Velocity /= count;
            quaternion toLocal = math.conjugate(Up);
            float dot = 0f;
            float cross = 0f;
            float spread = 0f;
            float slotSpread = 0f;
            float speedSqr = 0f;
            for (int i = 0; i < count; i++)
            {
                float3 slot = Slots[i];
                float3 offset = math.rotate(toLocal, Positions[Bodies[i]] - frame.Center);
                dot += slot.x * offset.x + slot.z * offset.z;
                cross += slot.z * offset.x - slot.x * offset.z;
                spread += offset.y * offset.y;
                slotSpread += slot.y * slot.y;
                speedSqr += math.lengthsq(Velocities[i] - frame.Velocity);
            }
            frame.Rotation = math.mul(Up, quaternion.RotateY(math.atan2(cross, dot)));
            frame.Height = math.sqrt(spread / slotSpread);
            frame.Speed = math.sqrt(speedSqr / count);
            float errorSqr = 0f;
            for (int i = 0; i < count; i++)
                errorSqr += math.distancesq(Positions[Bodies[i]], Target(frame, i));
            frame.Error = math.sqrt(errorSqr / count);
            return frame;
        }

        private void Pull(in SoftBodyFrame frame)
        {
            int count = Slots.Length;
            float omega = 2f * math.PI * Frequency * math.sqrt(Strength);
            float damping = 1f / (1f + 2f * DampingRatio * omega * math.sqrt(Strength) * DeltaTime);
            float stiffness = omega * omega * DeltaTime;
            float response = 1f / (1f + stiffness * DeltaTime);
            float maxChange = MaxAcceleration * DeltaTime;
            NativeArray<float3> changes = new NativeArray<float3>(count, Allocator.Temp);
            float3 mean = float3.zero;
            for (int i = 0; i < count; i++)
            {
                int body = Bodies[i];
                float3 velocity = Velocities[body] - frame.Velocity;
                float3 goal = (velocity * damping + (Target(frame, i) - Positions[body]) * stiffness) * response;
                float3 change = goal - velocity;
                float size = math.length(change);
                if (size > maxChange)
                    change *= maxChange / size;
                changes[body] = change;
                mean += change;
            }
            mean /= count;
            for (int i = 0; i < count; i++)
                Velocities[i] += changes[i] - mean;
        }

        private float3 Target(in SoftBodyFrame frame, int slot)
        {
            return frame.Center + math.rotate(frame.Rotation, math.mul(Shape, Slots[slot]));
        }
    }
}
