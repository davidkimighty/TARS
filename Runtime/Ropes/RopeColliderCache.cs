using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.Ropes
{
    internal struct RopeSurface
    {
        public EntityId Id;
        public float3 Min;
        public float3 Max;
        public float3 Pivot;
        public float3 Velocity;
        public float3 AngularVelocity;
    }

    internal sealed class RopeColliderCache
    {
        public struct Entry
        {
            public Rigidbody Body;
            public RopeShape Shape;
            public RopeSurface Surface;
            public EntityId Id;
            public bool IsAttached;
            public bool IsAwake;
            public bool IsSurface;
        }

        private const int MinCapacity = 64;

        private readonly Dictionary<EntityId, int> _indices = new Dictionary<EntityId, int>();
        private Entry[] _entries = new Entry[MinCapacity];
        private int _count;

        public ref readonly Entry this[int index] => ref _entries[index];

        public void Clear()
        {
            _indices.Clear();
            _count = 0;
        }

        public void Release()
        {
            System.Array.Clear(_entries, 0, _entries.Length);
            Clear();
        }

        public int Find(in ColliderHit hit)
        {
            EntityId id = hit.entityId;
            return _indices.TryGetValue(id, out int index) ? index : Add(id, hit.collider);
        }

        public int Find(Collider collider)
        {
            EntityId id = collider.GetEntityId();
            return _indices.TryGetValue(id, out int index) ? index : Add(id, collider);
        }

        private static float Largest(Vector3 scale)
        {
            return Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        private int Add(EntityId id, Collider collider)
        {
            Rigidbody body = collider.attachedRigidbody;
            Transform frame = collider.transform;
            Vector3 scale = frame.lossyScale;
            Entry entry = new Entry { Id = id, IsAttached = body != null };
            float3 pivot = float3.zero;
            float3 velocity = float3.zero;
            float3 angularVelocity = float3.zero;
            if (entry.IsAttached)
            {
                entry.Body = body;
                entry.IsAwake = !body.IsSleeping();
                pivot = body.worldCenterOfMass;
                velocity = body.linearVelocity;
                angularVelocity = body.angularVelocity;
            }
            switch (collider)
            {
                case SphereCollider sphere:
                    entry.Shape.Type = RopeShapeType.Sphere;
                    entry.Shape.Position = frame.TransformPoint(sphere.center);
                    entry.Shape.Rotation = frame.rotation;
                    entry.Shape.Size = new float3(sphere.radius * Largest(scale), 0f, 0f);
                    entry.Shape.Reach = entry.Shape.Size.x;
                    break;
                case CapsuleCollider capsule:
                    int axis = capsule.direction;
                    float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale[(axis + 1) % 3]), Mathf.Abs(scale[(axis + 2) % 3]));
                    Vector3 direction = Vector3.zero;
                    direction[axis] = 1f;
                    entry.Shape.Type = RopeShapeType.Capsule;
                    entry.Shape.Position = frame.TransformPoint(capsule.center);
                    entry.Shape.Rotation = frame.rotation * Quaternion.FromToRotation(Vector3.up, direction);
                    entry.Shape.Size = new float3(radius, Mathf.Max(0f, 0.5f * capsule.height * Mathf.Abs(scale[axis]) - radius), 0f);
                    entry.Shape.Reach = entry.Shape.Size.x + entry.Shape.Size.y;
                    break;
                case BoxCollider box:
                    entry.Shape.Type = RopeShapeType.Box;
                    entry.Shape.Position = frame.TransformPoint(box.center);
                    entry.Shape.Rotation = frame.rotation;
                    entry.Shape.Size = math.abs((float3)Vector3.Scale(box.size, scale)) * 0.5f;
                    entry.Shape.Reach = math.length(entry.Shape.Size);
                    break;
                default:
                    Bounds bounds = collider.bounds;
                    entry.IsSurface = true;
                    entry.Surface = new RopeSurface { Id = id, Min = bounds.min, Max = bounds.max, Pivot = pivot, Velocity = velocity, AngularVelocity = angularVelocity };
                    break;
            }
            entry.Shape.Pivot = pivot;
            entry.Shape.Velocity = velocity;
            entry.Shape.AngularVelocity = angularVelocity;
            if (_count == _entries.Length)
                System.Array.Resize(ref _entries, _count * 2);
            _entries[_count] = entry;
            _indices.Add(id, _count);
            return _count++;
        }
    }
}
