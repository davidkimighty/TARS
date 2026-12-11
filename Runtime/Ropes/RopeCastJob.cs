using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.Ropes
{
    [BurstCompile]
    internal struct RopeCastJob : IJob
    {
        public const int MaxHits = 4;
        public const float CastRadiusRatio = 0.5f;

        private const float MinTravel = 1e-5f;

        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Velocities;
        [ReadOnly] public NativeArray<RopeSurface> Surfaces;
        public NativeArray<RopeContact> Contacts;
        public NativeArray<SpherecastCommand> Commands;
        public NativeArray<int> Slots;
        public NativeArray<int> Total;
        public PhysicsScene Scene;
        public QueryParameters Query;
        public float3 Gravity;
        public int SurfaceCount;
        public int First;
        public int End;
        public float Radius;
        public float Margin;
        public float DeltaTime;

        public void Execute()
        {
            int casts = Total[0];
            float castRadius = Radius * CastRadiusRatio;
            float reach = Radius - castRadius + Margin;
            float3 fall = Gravity * DeltaTime;
            float3 down = math.normalizesafe(Gravity, math.down());
            for (int i = First; i < End; i++)
            {
                float3 position = Positions[i];
                float3 travel = (Velocities[i] + fall) * DeltaTime;
                float distance = math.length(travel);
                int slot = i * RopeState.ContactsPerParticle;
                RopeContact previous = Contacts[slot].Active ? Contacts[slot] : Contacts[slot + 1];
                Contacts[slot] = default;
                Contacts[slot + 1] = default;
                if (!IsNearSurface(position, reach + distance + Radius)) continue;
                Commands[casts] = new SpherecastCommand(Scene, position, castRadius, distance > MinTravel ? travel / distance : down, Query, distance + reach);
                Slots[casts++] = slot;
                float3 toward = previous.Active ? -previous.Normal : down;
                Commands[casts] = new SpherecastCommand(Scene, position - toward * Radius, castRadius, toward, Query, reach + Margin + Radius);
                Slots[casts++] = slot + 1;
            }
            Total[0] = casts;
        }

        private bool IsNearSurface(float3 position, float reach)
        {
            for (int i = 0; i < SurfaceCount; i++)
            {
                RopeSurface surface = Surfaces[i];
                if (math.distancesq(math.clamp(position, surface.Min, surface.Max), position) <= reach * reach)
                    return true;
            }
            return false;
        }
    }
}
