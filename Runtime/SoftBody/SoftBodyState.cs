using System;
using System.Collections.Generic;
using TARS.Core;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.SoftBody
{
    internal sealed class SoftBodyState : IDisposable
    {
        private const int HitCapacity = 32;

        public readonly Rigidbody[] Bodies;
        public readonly SphereCollider[] Colliders;
        public readonly SoftBodyRoles Roles;
        public readonly float Radius;
        public readonly float Spacing;
        public readonly int[] ContactCounts;
        public readonly Vector3[] ContactNormals;
        public readonly Vector3[] ContactPoints;
        public readonly Rigidbody[] ContactBodies;
        public readonly List<Rigidbody> SupportBodies = new List<Rigidbody>();
        public readonly List<Vector3> SupportPoints = new List<Vector3>();
        public NativeArray<float3> Positions;
        public NativeArray<float3> Velocities;
        public GravityFrame Gravity = GravityFrame.From(Vector3.zero, Vector3.up);
        public Vector3 Lean;
        public float HeightLimit = 1f;
        public float RideLimit = float.MaxValue;

        private readonly HashSet<EntityId> _ownColliders = new HashSet<EntityId>();
        private RaycastHit[] _hits = new RaycastHit[HitCapacity];

        public SoftBodyState(SoftBodyShape shape, float scale)
        {
            int count = shape.Slots.Length;
            Bodies = new Rigidbody[count];
            Colliders = new SphereCollider[count];
            ContactCounts = new int[count];
            ContactNormals = new Vector3[count];
            ContactPoints = new Vector3[count];
            ContactBodies = new Rigidbody[count];
            Roles = new SoftBodyRoles(shape, scale);
            Radius = shape.Radius * scale;
            Spacing = shape.Spacing * scale;
            Positions = new NativeArray<float3>(count, Allocator.Persistent);
            Velocities = new NativeArray<float3>(count, Allocator.Persistent);
        }

        public void Dispose()
        {
            Roles.Dispose();
            Positions.Dispose();
            Velocities.Dispose();
        }

        public void IdentifyColliders()
        {
            _ownColliders.Clear();
            for (int i = 0; i < Colliders.Length; i++)
                _ownColliders.Add(Colliders[i].GetEntityId());
        }

        public void Ignore(Collider collider)
        {
            _ownColliders.Add(collider.GetEntityId());
        }

        public bool Owns(EntityId collider)
        {
            return _ownColliders.Contains(collider);
        }

        public int CountTouching()
        {
            int count = 0;
            for (int i = 0; i < ContactCounts.Length; i++)
            {
                if (ContactCounts[i] > 0)
                    count++;
            }
            return count;
        }

        public void ClearContacts()
        {
            Array.Clear(ContactCounts, 0, ContactCounts.Length);
            Array.Clear(ContactNormals, 0, ContactNormals.Length);
            Array.Clear(ContactBodies, 0, ContactBodies.Length);
        }

        public bool Cast(Vector3 origin, Vector3 direction, float radius, float distance, LayerMask mask, out RaycastHit nearest)
        {
            int count = Physics.SphereCastNonAlloc(origin, radius, direction, _hits, distance, mask, QueryTriggerInteraction.Ignore);
            while (count == _hits.Length)
            {
                _hits = new RaycastHit[_hits.Length * 2];
                count = Physics.SphereCastNonAlloc(origin, radius, direction, _hits, distance, mask, QueryTriggerInteraction.Ignore);
            }
            nearest = default;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                if (_ownColliders.Contains(_hits[i].colliderEntityId) || found && _hits[i].distance >= nearest.distance) continue;
                nearest = _hits[i];
                found = true;
            }
            return found;
        }
    }
}
