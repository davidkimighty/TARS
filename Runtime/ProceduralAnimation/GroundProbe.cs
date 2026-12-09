using System;
using System.Collections.Generic;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal struct FootholdQuery
    {
        public Vector3 Home;
        public Vector3 Rest;
        public Vector3 Up;
        public Vector3 Forward;
        public float FootLength;
        public float Lift;
        public Vector3 Hip;
        public float Reach;
        public float Search;
        public float Scale;
    }

    internal sealed class GroundProbe
    {
        private struct Prefetched
        {
            public Vector3 Origin;
            public Vector3 Direction;
            public float Radius;
            public float Distance;
            public int Slot;
        }

        private const int HitCapacity = 8;
        private const int PrefetchCapacity = 16;
        private const int SearchRings = 2;
        private const int SearchDirections = 6;
        private const float MinRetreatSqr = 1e-6f;
        private const float MinDirectionSqr = 1e-8f;

        private readonly HashSet<EntityId> _ownColliders = new HashSet<EntityId>();
        private RaycastHit[] _hits = new RaycastHit[HitCapacity];
        private Prefetched[] _prefetched = new Prefetched[PrefetchCapacity];
        private int _prefetchCount;
        private int _prefetchBatch;
        private LayerMask _mask;
        private float _height;
        private float _depth;
        private float _radius;
        private float _maxSlope;
        private bool _climb;

        public GroundQuery Source { get; set; }
        public bool CanPrefetch => Source == null && _radius > 0f;

        public void Configure(LayerMask mask, float height, float depth, float radius, float maxSlope, bool climb)
        {
            _climb = climb;
            _mask = mask;
            _height = height;
            _depth = depth;
            _radius = radius;
            _maxSlope = maxSlope;
        }

        public void Ignore(Transform owner)
        {
            _ownColliders.Clear();
            Collider[] colliders = owner.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
                _ownColliders.Add(colliders[i].GetEntityId());
        }

        public void Ignore(Collider collider)
        {
            _ownColliders.Add(collider.GetEntityId());
        }

        public bool Place(in FootholdQuery query, ref Vector3 offset, out Vector3 point, out Vector3 normal, out Collider surface)
        {
            bool found = Footprint(query, query.Home, false, out point, out normal, out surface, out bool valid);
            if (valid)
            {
                offset = Vector3.zero;
                return true;
            }
            if (offset != Vector3.zero && TryCandidate(query, query.Home + offset, true, ref point, ref normal, ref surface))
                return true;
            offset = Vector3.zero;
            if (found && query.Search > 0f && Search(query, ref offset, ref point, ref normal, ref surface))
                return true;
            Vector3 retreat = query.Rest - query.Home;
            if (retreat.sqrMagnitude >= MinRetreatSqr && TryCandidate(query, query.Rest, false, ref point, ref normal, ref surface))
            {
                offset = retreat;
                return true;
            }
            return found;
        }

        public void ClearPrefetch()
        {
            _prefetchCount = 0;
        }

        public void Prefetch(in FootholdQuery query)
        {
            if (_climb && Aim(query.Hip, query.Home, out Vector3 direction, out float length))
                Submit(query.Hip, direction, _radius * query.Scale, length);
            ProbeCast(query.Home, query.Up, query.Scale, out Vector3 origin, out float radius, out float distance);
            Submit(origin, -query.Up, radius, distance);
        }

        public bool Probe(Vector3 position, Vector3 up, float scale, out Vector3 point, out Vector3 normal, out Collider surface, out bool valid)
        {
            ProbeCast(position, up, scale, out Vector3 origin, out float radius, out float distance);
            GroundHit hit;
            bool found;
            if (Source != null)
            {
                found = Source.Cast(origin, -up, radius, distance, out hit);
            }
            else
            {
                int ground = CastNearest(origin, -up, radius, distance, out bool blocked);
                found = Refine(_hits, ground, blocked, origin, up, radius, out hit);
            }
            return Settle(found, hit, position, up, out point, out normal, out surface, out valid);
        }

        public bool Sweep(Vector3 origin, Vector3 direction, float radius, float distance, out GroundHit hit)
        {
            if (Source != null)
                return Source.Cast(origin, direction, radius, distance, out hit);
            int index = CastNearest(origin, direction, radius, distance, out _);
            hit = default;
            if (index < 0)
                return false;
            hit.Point = _hits[index].point;
            hit.Normal = _hits[index].normal;
            hit.Distance = _hits[index].distance;
            hit.Surface = _hits[index].collider;
            return true;
        }

        private bool Search(in FootholdQuery query, ref Vector3 offset, ref Vector3 point, ref Vector3 normal, ref Collider surface)
        {
            Vector3 toward = Vector3.ProjectOnPlane(query.Rest - query.Home, query.Up);
            if (toward.sqrMagnitude < MinDirectionSqr)
                toward = Vector3.ProjectOnPlane(-query.Forward, query.Up);
            if (toward.sqrMagnitude < MinDirectionSqr)
                return false;
            toward.Normalize();
            float turn = 360f / SearchDirections;
            for (int ring = 1; ring <= SearchRings; ring++)
            {
                float radius = query.Search * ring / SearchRings;
                for (int i = 0; i < SearchDirections; i++)
                {
                    int side = (i + 1) / 2;
                    float angle = (i % 2 == 0 ? -side : side) * turn;
                    Vector3 candidate = Quaternion.AngleAxis(angle, query.Up) * toward * radius;
                    if (!TryCandidate(query, query.Home + candidate, true, ref point, ref normal, ref surface)) continue;
                    offset = candidate;
                    return true;
                }
            }
            return false;
        }

        private bool TryCandidate(in FootholdQuery query, Vector3 position, bool needReach, ref Vector3 point, ref Vector3 normal, ref Collider surface)
        {
            if (!Footprint(query, position, needReach, out Vector3 candidatePoint, out Vector3 candidateNormal, out Collider candidateSurface, out bool valid) || !valid)
                return false;
            point = candidatePoint;
            normal = candidateNormal;
            surface = candidateSurface;
            return true;
        }

        private bool Footprint(in FootholdQuery query, Vector3 position, bool needReach, out Vector3 point, out Vector3 normal, out Collider surface, out bool valid)
        {
            float radius = _radius * query.Scale;
            if (_climb && Contact(CastBetween(query.Hip, position, radius, out GroundHit hit), hit, out point, out normal, out surface))
            {
                valid = true;
            }
            else if (Probe(position, query.Up, query.Scale, out point, out normal, out surface, out valid))
            {
                if (query.FootLength > 0f)
                    FitFootPlane(query, point, ref normal, ref valid);
            }
            else
            {
                Vector3 sink = query.Up * (_depth * query.Scale);
                if (!_climb || !Contact(CastBetween(position - sink, query.Hip - sink, radius, out hit), hit, out point, out normal, out surface))
                    return false;
                valid = true;
            }
            if (needReach && valid && (point + normal * query.Lift - query.Hip).sqrMagnitude > query.Reach * query.Reach)
                valid = false;
            return true;
        }

        private static bool Contact(bool found, in GroundHit hit, out Vector3 point, out Vector3 normal, out Collider surface)
        {
            point = hit.Point;
            normal = hit.Normal;
            surface = hit.Surface;
            return found;
        }

        private static bool Aim(Vector3 from, Vector3 to, out Vector3 direction, out float distance)
        {
            direction = to - from;
            distance = direction.magnitude;
            if (distance * distance < MinDirectionSqr)
                return false;
            direction /= distance;
            return true;
        }

        private void ProbeCast(Vector3 position, Vector3 up, float scale, out Vector3 origin, out float radius, out float distance)
        {
            float lift = _height * scale;
            radius = _radius * scale;
            distance = lift + _depth * scale;
            origin = position + up * lift;
        }

        private void Submit(Vector3 origin, Vector3 direction, float radius, float distance)
        {
            if (_prefetchCount == _prefetched.Length)
                Array.Resize(ref _prefetched, _prefetchCount * 2);
            _prefetchBatch = LegProbes.Batch;
            ref Prefetched entry = ref _prefetched[_prefetchCount++];
            entry.Origin = origin;
            entry.Direction = direction;
            entry.Radius = radius;
            entry.Distance = distance;
            entry.Slot = LegProbes.Submit(origin, direction, radius, distance, _mask);
        }

        private bool TryReadPrefetch(Vector3 origin, Vector3 direction, float radius, float distance, out int count)
        {
            count = 0;
            if (_prefetchCount == 0 || !LegProbes.Has(_prefetchBatch)) return false;
            for (int i = 0; i < _prefetchCount; i++)
            {
                ref readonly Prefetched entry = ref _prefetched[i];
                if (entry.Radius == radius && entry.Distance == distance && entry.Origin == origin && entry.Direction == direction)
                    return LegProbes.TryRead(entry.Slot, _hits, out count);
            }
            return false;
        }

        private bool CastBetween(Vector3 from, Vector3 to, float radius, out GroundHit hit)
        {
            hit = default;
            return Aim(from, to, out Vector3 direction, out float distance) && Sweep(from, direction, radius, distance, out hit);
        }

        private void FitFootPlane(in FootholdQuery query, Vector3 heel, ref Vector3 normal, ref bool valid)
        {
            Vector3 ahead = Vector3.ProjectOnPlane(query.Forward, normal);
            if (ahead.sqrMagnitude < MinDirectionSqr)
                return;
            ahead.Normalize();
            if (!Probe(heel + ahead * query.FootLength, query.Up, query.Scale, out Vector3 toe, out _, out _, out bool toeValid))
            {
                valid = false;
                return;
            }
            Vector3 fitted = Vector3.ProjectOnPlane(normal, toe - heel);
            if (fitted.sqrMagnitude < MinDirectionSqr || !_climb && Vector3.Angle(fitted, query.Up) > _maxSlope)
            {
                valid = false;
                return;
            }
            normal = fitted.normalized;
            valid &= toeValid;
        }

        private static bool Refine(ReadOnlySpan<RaycastHit> hits, int ground, bool blocked, Vector3 origin, Vector3 up, float radius, out GroundHit hit)
        {
            hit = default;
            hit.Blocked = blocked;
            if (ground < 0)
                return false;
            hit.Surface = hits[ground].collider;
            hit.Point = hits[ground].point;
            hit.Normal = hits[ground].normal;
            hit.Distance = hits[ground].distance;
            if (radius <= 0f)
                return true;
            hit.Point = origin - up * Vector3.Dot(origin - hit.Point, up);
            hit.Normal = up;
            if (!hit.Surface.Raycast(new Ray(hit.Point + up * radius, -up), out RaycastHit face, radius * 2f))
                return true;
            hit.Point = face.point;
            hit.Normal = face.normal;
            return true;
        }

        private bool Settle(bool found, in GroundHit hit, Vector3 position, Vector3 up, out Vector3 point, out Vector3 normal, out Collider surface, out bool valid)
        {
            point = position;
            normal = up;
            surface = null;
            valid = false;
            if (!found)
                return false;
            point = hit.Point;
            normal = hit.Normal;
            surface = hit.Surface;
            bool steep = !_climb && Vector3.Angle(normal, up) > _maxSlope;
            if (steep)
                normal = Vector3.RotateTowards(up, normal, _maxSlope * Mathf.Deg2Rad, 0f);
            valid = !hit.Blocked && !steep;
            return true;
        }

        private int CastNearest(Vector3 origin, Vector3 direction, float radius, float distance, out bool blocked)
        {
            if (!TryReadPrefetch(origin, direction, radius, distance, out int count))
            {
                count = Cast(origin, direction, radius, distance);
                while (count == _hits.Length)
                {
                    _hits = new RaycastHit[_hits.Length * 2];
                    count = Cast(origin, direction, radius, distance);
                }
            }
            return Nearest(_hits.AsSpan(0, count), radius, out blocked);
        }

        private int Nearest(ReadOnlySpan<RaycastHit> hits, float radius, out bool blocked)
        {
            blocked = false;
            int index = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                ref readonly RaycastHit hit = ref hits[i];
                if (hit.distance >= nearest || _ownColliders.Contains(hit.colliderEntityId)) continue;
                if (radius > 0f && hit.distance <= 0f)
                {
                    blocked = true;
                    continue;
                }
                nearest = hit.distance;
                index = i;
            }
            return index;
        }

        private int Cast(Vector3 origin, Vector3 direction, float radius, float distance)
        {
            if (radius > 0f)
                return Physics.SphereCastNonAlloc(origin, radius, direction, _hits, distance, _mask, QueryTriggerInteraction.Ignore);
            return Physics.RaycastNonAlloc(origin, direction, _hits, distance, _mask, QueryTriggerInteraction.Ignore);
        }
    }
}
