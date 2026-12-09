using Unity.Collections;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal static class LegProbes
    {
        internal const int MaxHits = 8;
        private const int MinCommandsPerJob = 8;
        private const int InitialCapacity = 64;

        private static NativeArray<SpherecastCommand> _commands;
        private static NativeArray<RaycastHit> _results;
        private static int _count;
        private static int _batch;
        private static bool _ready;

        internal static int Batch => _batch;

        internal static void Begin()
        {
            _batch++;
            _count = 0;
            _ready = false;
        }

        internal static int Submit(Vector3 origin, Vector3 direction, float radius, float distance, LayerMask mask)
        {
            if (!_commands.IsCreated || _count == _commands.Length)
                Grow();
            _commands[_count] = new SpherecastCommand(origin, radius, direction, new QueryParameters(mask, false, QueryTriggerInteraction.Ignore, Physics.queriesHitBackfaces), distance);
            return _count++;
        }

        internal static void Execute()
        {
            if (_count == 0) return;
            SpherecastCommand.ScheduleBatch(_commands.GetSubArray(0, _count), _results.GetSubArray(0, _count * MaxHits), MinCommandsPerJob, MaxHits).Complete();
            _ready = true;
        }

        internal static void End()
        {
            _ready = false;
        }

        internal static bool Has(int batch)
        {
            return _ready && batch == _batch;
        }

        internal static bool TryRead(int slot, RaycastHit[] hits, out int count)
        {
            int start = slot * MaxHits;
            count = 0;
            while (count < MaxHits)
            {
                RaycastHit hit = _results[start + count];
                if (hit.collider == null) return true;
                hits[count++] = hit;
            }
            return false;
        }

        internal static void Dispose()
        {
            if (_commands.IsCreated)
                _commands.Dispose();
            if (_results.IsCreated)
                _results.Dispose();
            _count = 0;
            _ready = false;
        }

        private static void Grow()
        {
            int capacity = _commands.IsCreated ? _commands.Length * 2 : InitialCapacity;
            NativeArray<SpherecastCommand> commands = new NativeArray<SpherecastCommand>(capacity, Allocator.Persistent);
            if (_commands.IsCreated)
            {
                NativeArray<SpherecastCommand>.Copy(_commands, commands, _count);
                _commands.Dispose();
            }
            if (_results.IsCreated)
                _results.Dispose();
            _commands = commands;
            _results = new NativeArray<RaycastHit>(capacity * MaxHits, Allocator.Persistent);
        }
    }
}
