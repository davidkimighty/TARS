using System.Collections.Generic;
using TARS.Core;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace TARS.Ropes
{
    internal struct RopeStepInput
    {
        public NativeArray<SpherecastCommand> Casts;
        public NativeArray<RaycastHit> Hits;
        public NativeArray<int> Slots;
        public NativeArray<int> Total;
        public PhysicsScene Scene;
        public Vector3 Gravity;
        public float DeltaTime;
    }

    internal static class RopeSystem
    {
        private sealed class Stepper : IFixedStep
        {
            public void FixedStep(float deltaTime)
            {
                Step(deltaTime);
            }
        }

        private sealed class Presenter : IFrameStep
        {
            public void FrameStep(FramePhase phase, float deltaTime)
            {
                Present();
            }
        }

        private const int MinCapacity = 16;
        private const int MinOverlapsPerJob = 8;
        private const int MinCastsPerJob = 16;

        private static readonly List<Rope> Ropes = new List<Rope>();
        private static readonly List<Rope> Active = new List<Rope>();
        private static readonly List<Rope> Scheduled = new List<Rope>();
        private static readonly List<Rope> Shared = new List<Rope>();
        private static readonly Dictionary<EntityId, int> Uses = new Dictionary<EntityId, int>();
        private static readonly RopeColliderCache Cache = new RopeColliderCache();
        private static readonly List<RopeTubeRenderer> Tubes = new List<RopeTubeRenderer>();
        private static readonly List<RopeTubeRenderer> Built = new List<RopeTubeRenderer>();
        private static readonly List<RopeChainGroup> Groups = new List<RopeChainGroup>();
        private static readonly Stepper Loop = new Stepper();
        private static readonly Presenter View = new Presenter();
        private static NativeArray<OverlapBoxCommand> _overlaps;
        private static NativeArray<ColliderHit> _overlapHits;
        private static NativeArray<SpherecastCommand> _casts;
        private static NativeArray<RaycastHit> _castHits;
        private static NativeArray<int> _castSlots;
        private static NativeArray<int> _castTotal;
        private static NativeArray<JobHandle> _handles;
        private static NativeArray<JobHandle> _viewHandles;
        private static int _chainCount;

        public static void Add(Rope rope)
        {
            if (Ropes.Count == 0)
                SimulationLoop.Add(FixedPhase.Rope, Loop);
            Ropes.Add(rope);
        }

        public static void Remove(Rope rope)
        {
            Ropes.Remove(rope);
            if (Ropes.Count > 0) return;
            SimulationLoop.Remove(FixedPhase.Rope, Loop);
            Release();
        }

        public static void Add(RopeTubeRenderer tube)
        {
            if (Tubes.Count + _chainCount == 0)
                SimulationLoop.Add(FramePhase.Present, View);
            Tubes.Add(tube);
        }

        public static void Remove(RopeTubeRenderer tube)
        {
            if (Tubes.Remove(tube) && Tubes.Count + _chainCount == 0)
                Unwatch();
        }

        public static void Add(RopeChainRenderer chain)
        {
            RopeChainGroup group = null;
            for (int i = 0; i < Groups.Count && group == null; i++)
                group = Groups[i].Matches(chain) ? Groups[i] : null;
            if (group == null)
            {
                group = new RopeChainGroup(chain);
                Groups.Add(group);
            }
            if (Tubes.Count + _chainCount == 0)
                SimulationLoop.Add(FramePhase.Present, View);
            group.Add(chain);
            _chainCount++;
        }

        public static void Remove(RopeChainRenderer chain)
        {
            for (int i = 0; i < Groups.Count; i++)
            {
                RopeChainGroup group = Groups[i];
                if (!group.Remove(chain)) continue;
                _chainCount--;
                if (group.Count == 0)
                {
                    group.Dispose();
                    Groups.RemoveAt(i);
                }
                if (Tubes.Count + _chainCount == 0)
                    Unwatch();
                return;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            for (int i = 0; i < Groups.Count; i++)
                Groups[i].Dispose();
            Ropes.Clear();
            Tubes.Clear();
            Groups.Clear();
            _chainCount = 0;
            Release();
            if (_viewHandles.IsCreated)
                _viewHandles.Dispose();
        }

        private static void Step(float deltaTime)
        {
            int count = Ropes.Count;
            int capacity = 0;
            Reserve(ref _overlaps, count);
            Reserve(ref _overlapHits, count * RopeColliders.MaxOverlaps);
            Reserve(ref _handles, count);
            Reserve(ref _castTotal, 1);
            for (int i = 0; i < count; i++)
            {
                Rope rope = Ropes[i];
                Bounds reach = rope.Begin(deltaTime);
                capacity += rope.State.Capacity * RopeState.ContactsPerParticle;
                _overlaps[i] = new OverlapBoxCommand(reach.center, reach.extents, Quaternion.identity, new QueryParameters(rope.Settings.CollisionMask, false, QueryTriggerInteraction.Ignore, false));
            }
            OverlapBoxCommand.ScheduleBatch(_overlaps.GetSubArray(0, count), _overlapHits.GetSubArray(0, count * RopeColliders.MaxOverlaps), MinOverlapsPerJob, RopeColliders.MaxOverlaps).Complete();
            Reserve(ref _casts, capacity);
            Reserve(ref _castHits, capacity * RopeCastJob.MaxHits);
            Reserve(ref _castSlots, capacity);
            RopeStepInput input = new RopeStepInput { Casts = _casts, Hits = _castHits, Slots = _castSlots, Total = _castTotal, Scene = Physics.defaultPhysicsScene, Gravity = SimulationLoop.Gravity.Gravity, DeltaTime = deltaTime };
            RopeBodies.Begin((long)System.Math.Round(Time.fixedTimeAsDouble / deltaTime), deltaTime);
            Cache.Clear();
            Active.Clear();
            Scheduled.Clear();
            Shared.Clear();
            Uses.Clear();
            _castTotal[0] = 0;
            for (int i = 0; i < count; i++)
            {
                Rope rope = Ropes[i];
                if (!rope.Collect(Cache, _overlapHits.GetSubArray(i * RopeColliders.MaxOverlaps, RopeColliders.MaxOverlaps), input)) continue;
                Active.Add(rope);
                Claim(rope.StartBody);
                if (rope.EndBody != rope.StartBody)
                    Claim(rope.EndBody);
            }
            int casts = _castTotal[0];
            JobHandle cast = casts > 0 ? SpherecastCommand.ScheduleBatch(_casts.GetSubArray(0, casts), _castHits.GetSubArray(0, casts * RopeCastJob.MaxHits), MinCastsPerJob, RopeCastJob.MaxHits) : default;
            for (int i = 0; i < Active.Count; i++)
            {
                Rope rope = Active[i];
                if (IsShared(rope.StartBody) || IsShared(rope.EndBody))
                {
                    Shared.Add(rope);
                    continue;
                }
                _handles[Scheduled.Count] = rope.Solver(input).Schedule(cast);
                Scheduled.Add(rope);
            }
            JobHandle.ScheduleBatchedJobs();
            cast.Complete();
            for (int i = 0; i < Shared.Count; i++)
            {
                Shared[i].Solver(input).Run();
                Shared[i].WriteBodies();
            }
            JobHandle.CompleteAll(_handles.GetSubArray(0, Scheduled.Count));
            for (int i = 0; i < Scheduled.Count; i++)
                Scheduled[i].WriteBodies();
            for (int i = 0; i < Active.Count; i++)
                Active[i].Finish(deltaTime);
        }

        private static void Present()
        {
            float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
            int scheduled = 0;
            Reserve(ref _viewHandles, Tubes.Count + _chainCount);
            Built.Clear();
            for (int i = 0; i < Tubes.Count; i++)
            {
                if (!Tubes[i].Begin(alpha, out JobHandle handle)) continue;
                _viewHandles[scheduled++] = handle;
                Built.Add(Tubes[i]);
            }
            for (int i = 0; i < Groups.Count; i++)
                scheduled = Groups[i].Begin(alpha, _viewHandles, scheduled);
            JobHandle.CompleteAll(_viewHandles.GetSubArray(0, scheduled));
            for (int i = 0; i < Built.Count; i++)
                Built[i].Finish();
            for (int i = 0; i < Groups.Count; i++)
                Groups[i].Draw();
        }

        private static void Unwatch()
        {
            SimulationLoop.Remove(FramePhase.Present, View);
            if (_viewHandles.IsCreated)
                _viewHandles.Dispose();
        }

        private static void Claim(Rigidbody body)
        {
            if (body == null) return;
            EntityId id = body.GetEntityId();
            Uses.TryGetValue(id, out int uses);
            Uses[id] = uses + 1;
        }

        private static bool IsShared(Rigidbody body)
        {
            return body != null && Uses[body.GetEntityId()] > 1;
        }

        private static void Reserve<T>(ref NativeArray<T> buffer, int size) where T : struct
        {
            if (buffer.IsCreated && buffer.Length >= size) return;
            int length = Mathf.Max(size, buffer.IsCreated ? buffer.Length * 2 : MinCapacity);
            if (buffer.IsCreated)
                buffer.Dispose();
            buffer = new NativeArray<T>(length, Allocator.Persistent);
        }

        private static void Release()
        {
            if (!_overlaps.IsCreated) return;
            _overlaps.Dispose();
            _overlapHits.Dispose();
            _casts.Dispose();
            _castHits.Dispose();
            _castSlots.Dispose();
            _castTotal.Dispose();
            _handles.Dispose();
            Cache.Release();
        }
    }
}
