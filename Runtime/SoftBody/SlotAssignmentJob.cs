using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TARS.SoftBody
{
    internal struct SlotAssignmentResult
    {
        public float CurrentCost;
        public float BestCost;
    }

    [BurstCompile]
    internal struct SlotAssignmentJob : IJob
    {
        private const int YawStarts = 4;
        private const int MaxRounds = 8;

        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Slots;
        [ReadOnly] public NativeArray<int> Current;
        public NativeArray<int> Best;
        public NativeArray<SlotAssignmentResult> Result;
        public quaternion Up;
        public float3x3 Shape;

        public void Execute()
        {
            int count = Slots.Length;
            NativeArray<float3> offsets = new NativeArray<float3>(count, Allocator.Temp);
            NativeArray<float3> targets = new NativeArray<float3>(count, Allocator.Temp);
            NativeArray<int> candidate = new NativeArray<int>(count, Allocator.Temp);
            NativeArray<float> costs = new NativeArray<float>(count * count, Allocator.Temp);
            float3 center = float3.zero;
            for (int i = 0; i < count; i++)
                center += Positions[i];
            center /= count;
            quaternion toLocal = math.conjugate(Up);
            for (int i = 0; i < count; i++)
            {
                offsets[i] = math.rotate(toLocal, Positions[i] - center);
                targets[i] = math.mul(Shape, Slots[i]);
            }
            Best.CopyFrom(Current);
            float startYaw = FitYaw(offsets, targets, Current);
            float bestCost = MeasureCost(offsets, targets, Current, startYaw);
            float currentCost = bestCost;
            for (int start = 0; start < YawStarts; start++)
            {
                float yaw = startYaw + 2f * math.PI * start / YawStarts;
                float previousCost = float.MaxValue;
                for (int round = 0; round < MaxRounds; round++)
                {
                    FillCosts(offsets, targets, yaw, costs);
                    Match(costs, candidate);
                    yaw = FitYaw(offsets, targets, candidate);
                    float cost = MeasureCost(offsets, targets, candidate, yaw);
                    if (cost >= previousCost) break;
                    previousCost = cost;
                    if (cost >= bestCost) continue;
                    bestCost = cost;
                    Best.CopyFrom(candidate);
                }
            }
            Result[0] = new SlotAssignmentResult { CurrentCost = currentCost, BestCost = bestCost };
        }

        internal static void Match(NativeArray<float> costs, NativeArray<int> bodies)
        {
            int count = bodies.Length;
            NativeArray<float> slotPotentials = new NativeArray<float>(count + 1, Allocator.Temp);
            NativeArray<float> bodyPotentials = new NativeArray<float>(count + 1, Allocator.Temp);
            NativeArray<float> slack = new NativeArray<float>(count + 1, Allocator.Temp);
            NativeArray<int> slots = new NativeArray<int>(count + 1, Allocator.Temp);
            NativeArray<int> parents = new NativeArray<int>(count + 1, Allocator.Temp);
            NativeArray<bool> visited = new NativeArray<bool>(count + 1, Allocator.Temp);
            for (int slot = 1; slot <= count; slot++)
            {
                for (int i = 0; i <= count; i++)
                {
                    slack[i] = float.MaxValue;
                    visited[i] = false;
                }
                slots[0] = slot;
                int column = 0;
                while (slots[column] != 0)
                {
                    visited[column] = true;
                    int row = slots[column];
                    int next = 0;
                    float delta = float.MaxValue;
                    for (int i = 1; i <= count; i++)
                    {
                        if (visited[i]) continue;
                        float reduced = costs[(row - 1) * count + i - 1] - slotPotentials[row] - bodyPotentials[i];
                        if (reduced < slack[i])
                        {
                            slack[i] = reduced;
                            parents[i] = column;
                        }
                        if (slack[i] >= delta) continue;
                        delta = slack[i];
                        next = i;
                    }
                    for (int i = 0; i <= count; i++)
                    {
                        if (visited[i])
                        {
                            slotPotentials[slots[i]] += delta;
                            bodyPotentials[i] -= delta;
                        }
                        else
                        {
                            slack[i] -= delta;
                        }
                    }
                    column = next;
                }
                while (column != 0)
                {
                    int parent = parents[column];
                    slots[column] = slots[parent];
                    column = parent;
                }
            }
            for (int i = 1; i <= count; i++)
                bodies[slots[i] - 1] = i - 1;
        }

        private static float FitYaw(NativeArray<float3> offsets, NativeArray<float3> targets, NativeArray<int> bodies)
        {
            float dot = 0f;
            float cross = 0f;
            for (int i = 0; i < targets.Length; i++)
            {
                float3 target = targets[i];
                float3 offset = offsets[bodies[i]];
                dot += target.x * offset.x + target.z * offset.z;
                cross += target.z * offset.x - target.x * offset.z;
            }
            return math.atan2(cross, dot);
        }

        private static float MeasureCost(NativeArray<float3> offsets, NativeArray<float3> targets, NativeArray<int> bodies, float yaw)
        {
            quaternion rotation = quaternion.RotateY(yaw);
            float cost = 0f;
            for (int i = 0; i < targets.Length; i++)
                cost += math.distancesq(math.rotate(rotation, targets[i]), offsets[bodies[i]]);
            return cost;
        }

        private static void FillCosts(NativeArray<float3> offsets, NativeArray<float3> targets, float yaw, NativeArray<float> costs)
        {
            quaternion rotation = quaternion.RotateY(yaw);
            int count = targets.Length;
            for (int i = 0; i < count; i++)
            {
                float3 target = math.rotate(rotation, targets[i]);
                for (int j = 0; j < count; j++)
                    costs[i * count + j] = math.distancesq(target, offsets[j]);
            }
        }
    }
}
