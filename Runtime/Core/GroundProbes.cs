using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace TARS.Core
{
    internal static class GroundProbes
    {
        private const int BatchThreshold = 16;
        private const int MaxHits = 8;
        private const int MinCommandsPerJob = 8;

        private static readonly List<PhysicsCharacter> _bodies = new List<PhysicsCharacter>();
        private static NativeArray<SpherecastCommand> _commands;
        private static NativeArray<RaycastHit> _results;
        private static double _batchTime = double.MinValue;
        private static int _batchId;
        private static int _batchCount;

        internal static int BatchCount => _batchCount;

        internal static void Add(PhysicsCharacter body)
        {
            if (body.RegistryIndex >= 0) return;
            body.RegistryIndex = _bodies.Count;
            _bodies.Add(body);
        }

        internal static void Remove(PhysicsCharacter body)
        {
            int index = body.RegistryIndex;
            if (index < 0 || index >= _bodies.Count || _bodies[index] != body) return;
            int last = _bodies.Count - 1;
            _bodies[index] = _bodies[last];
            _bodies[index].RegistryIndex = index;
            _bodies.RemoveAt(last);
            body.RegistryIndex = -1;
            if (_bodies.Count == 0)
                Dispose();
        }

        internal static bool TryRead(PhysicsCharacter body, out bool found, out RaycastHit nearest)
        {
            found = false;
            nearest = default;
            if (_bodies.Count < BatchThreshold) return false;
            double time = Time.fixedTimeAsDouble;
            if (time != _batchTime)
                Schedule(time);
            if (body.ProbeBatch != _batchId) return false;
            int start = body.ProbeSlot * MaxHits;
            for (int i = start; i < start + MaxHits; i++)
            {
                RaycastHit hit = _results[i];
                if (hit.collider == null) break;
                if (!body.Accepts(hit) || found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Clear()
        {
            _bodies.Clear();
            Dispose();
            _batchTime = double.MinValue;
            _batchCount = 0;
        }

        private static void Schedule(double time)
        {
            _batchTime = time;
            _batchId++;
            if (!_commands.IsCreated || _commands.Length < _bodies.Count)
                Allocate(_bodies.Count);
            int count = 0;
            for (int i = 0; i < _bodies.Count; i++)
            {
                PhysicsCharacter body = _bodies[i];
                if (!body.IsProbing) continue;
                body.GetProbe(out Vector3 origin, out Vector3 down, out float radius, out float distance);
                _commands[count] = new SpherecastCommand(origin, radius, down, new QueryParameters(body.Settings.GroundMask, false, QueryTriggerInteraction.Ignore, false), distance);
                body.ProbeBatch = _batchId;
                body.ProbeSlot = count;
                count++;
            }
            _batchCount = count;
            if (count == 0) return;
            SpherecastCommand.ScheduleBatch(_commands.GetSubArray(0, count), _results.GetSubArray(0, count * MaxHits), MinCommandsPerJob, MaxHits).Complete();
        }

        private static void Allocate(int count)
        {
            Dispose();
            int capacity = Mathf.NextPowerOfTwo(count);
            _commands = new NativeArray<SpherecastCommand>(capacity, Allocator.Persistent);
            _results = new NativeArray<RaycastHit>(capacity * MaxHits, Allocator.Persistent);
        }

        private static void Dispose()
        {
            if (_commands.IsCreated)
                _commands.Dispose();
            if (_results.IsCreated)
                _results.Dispose();
        }
    }
}
