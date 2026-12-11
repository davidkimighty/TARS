using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace TARS.Ropes
{
    internal sealed class RopeColliders
    {
        public const int MaxOverlaps = 32;

        private readonly HashSet<EntityId> _ignored = new HashSet<EntityId>();
        private Collider[] _buffer;
        private int[] _found = new int[MaxOverlaps];
        private int _count;

        public void Ignore(Collider collider)
        {
            _ignored.Add(collider.GetEntityId());
        }

        public void Ignore(RopeColliders other)
        {
            _ignored.UnionWith(other._ignored);
        }

        public void Load(RopeColliderCache cache, NativeArray<ColliderHit> hits, in Bounds bounds, LayerMask mask)
        {
            _count = 0;
            for (int i = 0; i < hits.Length; i++)
            {
                ColliderHit hit = hits[i];
                if (hit.entityId == EntityId.None) return;
                _found[_count++] = cache.Find(hit);
            }
            _buffer ??= new Collider[2 * MaxOverlaps];
            _count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents, _buffer, Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
            while (_count == _buffer.Length)
            {
                _buffer = new Collider[_buffer.Length * 2];
                _count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents, _buffer, Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
            }
            if (_found.Length < _count)
                _found = new int[_buffer.Length];
            for (int i = 0; i < _count; i++)
                _found[i] = cache.Find(_buffer[i]);
        }

        public bool AnyAwake(RopeColliderCache cache, Rigidbody startBody, Rigidbody endBody)
        {
            for (int i = 0; i < _count; i++)
            {
                ref readonly RopeColliderCache.Entry entry = ref cache[_found[i]];
                if (entry.IsAwake && !IsExcluded(entry, startBody, endBody))
                    return true;
            }
            return false;
        }

        public void Gather(RopeColliderCache cache, RopeState state, Rigidbody startBody, Rigidbody endBody, out int shapes, out int surfaces)
        {
            shapes = 0;
            surfaces = 0;
            for (int i = 0; i < _count; i++)
            {
                ref readonly RopeColliderCache.Entry entry = ref cache[_found[i]];
                if (IsExcluded(entry, startBody, endBody)) continue;
                if (entry.IsSurface)
                    state.AddSurface(surfaces++, entry.Surface);
                else
                    state.AddShape(shapes++, entry.Shape);
            }
        }

        private bool IsExcluded(in RopeColliderCache.Entry entry, Rigidbody startBody, Rigidbody endBody)
        {
            return entry.IsAttached && (ReferenceEquals(entry.Body, startBody) || ReferenceEquals(entry.Body, endBody)) || _ignored.Contains(entry.Id);
        }
    }
}
