using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace TARS.SoftBody
{
    internal static class SoftBodyContacts
    {
        private struct Entry
        {
            public SoftBodyState State;
            public int Index;
        }

        private static readonly Dictionary<EntityId, Entry> Colliders = new Dictionary<EntityId, Entry>();

        public static void Add(SoftBodyState state)
        {
            if (Colliders.Count == 0)
                Physics.ContactEvent += Receive;
            for (int i = 0; i < state.Colliders.Length; i++)
                Colliders[state.Colliders[i].GetEntityId()] = new Entry { State = state, Index = i };
        }

        public static void Remove(SoftBodyState state)
        {
            for (int i = 0; i < state.Colliders.Length; i++)
                Colliders.Remove(state.Colliders[i].GetEntityId());
            if (Colliders.Count == 0)
                Physics.ContactEvent -= Receive;
        }

        private static void Receive(PhysicsScene scene, NativeArray<ContactPairHeader>.ReadOnly headers)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                ContactPairHeader header = headers[i];
                for (int j = 0; j < header.pairCount; j++)
                {
                    ref readonly ContactPair pair = ref header.GetContactPair(j);
                    if (pair.isCollisionExit) continue;
                    if (Colliders.TryGetValue(pair.colliderEntityId, out Entry entry) && !entry.State.Owns(pair.otherColliderEntityId))
                        Record(entry, pair, header.otherBody as Rigidbody);
                    if (Colliders.TryGetValue(pair.otherColliderEntityId, out entry) && !entry.State.Owns(pair.colliderEntityId))
                        Record(entry, pair, header.body as Rigidbody);
                }
            }
        }

        private static void Record(in Entry entry, in ContactPair pair, Rigidbody other)
        {
            SoftBodyState state = entry.State;
            int index = entry.Index;
            Vector3 center = state.Bodies[index].position;
            for (int i = 0; i < pair.contactCount; i++)
            {
                ContactPairPoint point = pair.GetContactPoint(i);
                Vector3 normal = point.normal;
                if (Vector3.Dot(normal, center - point.position) < 0f)
                    normal = -normal;
                state.ContactNormals[index] += normal;
                state.ContactPoints[index] = point.position;
                state.ContactCounts[index]++;
            }
            if (other != null)
                state.ContactBodies[index] = other;
        }
    }
}
