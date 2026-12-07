using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace TARS.Limbs
{
    internal static class LimbMeshBuilder
    {
        private const float FullTurn = Mathf.PI * 2f;
        private const float QuarterTurn = Mathf.PI * 0.5f;
        private const float MaxMiter = 2f;
        private const float MinBlend = 1e-4f;
        private const float MinRingGap = 0.25f;
        private const float MinLengthSqr = 1e-10f;
        private const float ParallelDot = 0.99f;

        private struct Ring
        {
            public Vector3 Center;
            public Vector3 Axis;
            public Vector3 Reference;
            public Vector3 Bend;
            public float Stretch;
            public float Radius;
            public Vector2 Facing;
            public float Distance;
            public int Bone;
            public float Blend;

            public Ring(Vector3 center, Vector3 axis, float radius, Vector2 facing, float distance)
            {
                this = default;
                Center = center;
                Axis = axis;
                Radius = radius;
                Facing = facing;
                Distance = distance;
            }
        }

        public static void Skin(SkinnedMeshRenderer renderer, Transform[] bones, LimbMeshShape shape, Mesh mesh)
        {
            Span<Vector3> points = stackalloc Vector3[bones.Length];
            Span<Matrix4x4> bindposes = stackalloc Matrix4x4[bones.Length];
            Matrix4x4 toWorld = renderer.transform.localToWorldMatrix;
            for (int i = 0; i < bones.Length; i++)
            {
                points[i] = bones[i].position;
                bindposes[i] = bones[i].worldToLocalMatrix * toWorld;
            }
            Build(points, bindposes, renderer.transform.worldToLocalMatrix, shape, mesh);
            renderer.sharedMesh = mesh;
            renderer.bones = bones;
            renderer.rootBone = bones[0];
            renderer.quality = SkinQuality.Bone2;
            renderer.localBounds = LocalBounds(points, shape, bones[0].lossyScale);
        }

        public static void Build(ReadOnlySpan<Vector3> points, ReadOnlySpan<Matrix4x4> bindposes, Matrix4x4 toLocal, LimbMeshShape shape, Mesh mesh)
        {
            List<Ring> rings = new List<Ring>();
            Sample(points, shape, rings);
            int sides = shape.Sides;
            int columns = sides + 1;
            int vertexCount = rings.Count * columns;
            int weightCount = 0;
            for (int i = 0; i < rings.Count; i++)
                weightCount += Influences(rings[i]) * columns;
            Vector3[] vertices = new Vector3[vertexCount];
            Vector3[] normals = new Vector3[vertexCount];
            Vector2[] uvs = new Vector2[vertexCount];
            NativeArray<byte> influences = new NativeArray<byte>(vertexCount, Allocator.Temp);
            NativeArray<BoneWeight1> weights = new NativeArray<BoneWeight1>(weightCount, Allocator.Temp);
            Matrix4x4 normalToLocal = toLocal.inverse.transpose;
            float start = rings[0].Distance;
            float span = rings[rings.Count - 1].Distance - start;
            int vertex = 0;
            int weight = 0;
            for (int i = 0; i < rings.Count; i++)
            {
                Ring ring = rings[i];
                int count = Influences(ring);
                BoneWeight1 lower = new BoneWeight1 { boneIndex = ring.Bone, weight = 1f - ring.Blend };
                BoneWeight1 upper = new BoneWeight1 { boneIndex = ring.Bone + 1, weight = ring.Blend };
                BoneWeight1 heavy = ring.Blend > 0.5f ? upper : lower;
                BoneWeight1 light = ring.Blend > 0.5f ? lower : upper;
                float v = (ring.Distance - start) / span;
                for (int j = 0; j < columns; j++)
                {
                    float u = (float)j / sides;
                    vertices[vertex] = toLocal.MultiplyPoint3x4(Point(ring, u * FullTurn, out Vector3 normal));
                    normals[vertex] = normalToLocal.MultiplyVector(normal).normalized;
                    uvs[vertex] = new Vector2(u, v);
                    influences[vertex] = (byte)count;
                    weights[weight++] = heavy;
                    if (count > 1)
                        weights[weight++] = light;
                    vertex++;
                }
            }
            int[] triangles = new int[(rings.Count - 2) * sides * 6];
            int index = 0;
            for (int i = 0; i < rings.Count - 1; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    int a = i * columns + j;
                    int c = a + columns;
                    if (i > 0)
                    {
                        triangles[index++] = a;
                        triangles[index++] = a + 1;
                        triangles[index++] = c;
                    }
                    if (i < rings.Count - 2)
                    {
                        triangles[index++] = a + 1;
                        triangles[index++] = c + 1;
                        triangles[index++] = c;
                    }
                }
            }
            NativeArray<Matrix4x4> poses = new NativeArray<Matrix4x4>(bindposes.Length, Allocator.Temp);
            for (int i = 0; i < bindposes.Length; i++)
                poses[i] = bindposes[i];
            mesh.Clear();
            mesh.indexFormat = vertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.SetBoneWeights(influences, weights);
            mesh.SetBindposes(poses);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            influences.Dispose();
            weights.Dispose();
            poses.Dispose();
        }

        private static void Sample(ReadOnlySpan<Vector3> points, LimbMeshShape shape, List<Ring> rings)
        {
            rings.Clear();
            int last = points.Length - 1;
            Span<Vector3> directions = stackalloc Vector3[last];
            Span<float> distances = stackalloc float[last + 1];
            for (int i = 0; i < last; i++)
            {
                Vector3 segment = points[i + 1] - points[i];
                float segmentLength = segment.magnitude;
                directions[i] = segment / segmentLength;
                distances[i + 1] = distances[i] + segmentLength;
            }
            float radius = shape.Radius;
            float tipRadius = Mathf.Max(shape.TipRadius, radius);
            float blend = Mathf.Clamp(shape.TipBlend, MinBlend, radius);
            float length = distances[last];
            float reach = Mathf.Sqrt((tipRadius + blend) * (tipRadius + blend) - (radius + blend) * (radius + blend));
            float tubeEnd = length - reach;
            float filletAngle = Mathf.Atan2(reach, radius + blend);
            float sphereAngle = Mathf.Atan2(radius + blend, -reach);
            Vector3 root = points[0];
            Vector3 tip = points[last];
            Vector3 first = directions[0];
            Vector3 end = directions[last - 1];
            Vector3 seam = Mathf.Abs(Vector3.Dot(first, Vector3.back)) < ParallelDot ? Vector3.back : Vector3.down;
            Vector3 reference = Vector3.ProjectOnPlane(seam, first).normalized;
            for (int i = 0; i < shape.CapRings; i++)
            {
                float angle = Mathf.PI - QuarterTurn * i / shape.CapRings;
                Vector2 facing = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Add(rings, ref reference, new Ring(root + first * (radius * facing.x), first, radius * facing.y, facing, radius * facing.x));
            }
            float gap = radius * MinRingGap;
            for (int i = 0; i < last; i++)
            {
                float start = distances[i];
                float span = distances[i + 1] - start;
                float startFold = i > 0 ? Fold(directions[i - 1], directions[i], radius, span) : 0f;
                float endFold = i + 1 < last ? Fold(directions[i], directions[i + 1], radius, span) : 0f;
                for (int j = 0; j < shape.RingsPerBone; j++)
                {
                    float along = span * j / shape.RingsPerBone;
                    if (start + along > tubeEnd - gap) break;
                    if (j > 0 && (along < startFold || span - along < endFold)) continue;
                    Ring ring = new Ring(points[i] + directions[i] * along, directions[i], radius, Vector2.up, start + along);
                    if (j == 0 && i > 0)
                        Miter(ref ring, directions[i - 1], directions[i]);
                    Add(rings, ref reference, ring);
                }
            }
            Add(rings, ref reference, new Ring(tip + end * (tubeEnd - length), end, radius, Vector2.up, tubeEnd));
            int filletRings = Mathf.CeilToInt(shape.CapRings * filletAngle / QuarterTurn);
            for (int i = 1; i <= filletRings; i++)
            {
                float angle = filletAngle * i / filletRings;
                float distance = tubeEnd + blend * Mathf.Sin(angle);
                Vector2 facing = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));
                Add(rings, ref reference, new Ring(tip + end * (distance - length), end, radius + blend - blend * facing.y, facing, distance));
            }
            int sphereRings = Mathf.Max(1, Mathf.CeilToInt(shape.CapRings * sphereAngle / QuarterTurn));
            for (int i = 1; i <= sphereRings; i++)
            {
                float angle = sphereAngle * (1f - (float)i / sphereRings);
                Vector2 facing = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Add(rings, ref reference, new Ring(tip + end * (tipRadius * facing.x), end, tipRadius * facing.y, facing, length + tipRadius * facing.x));
            }
            Span<float> transitions = stackalloc float[last + 1];
            for (int i = 1; i < last; i++)
                transitions[i] = distances[i];
            transitions[last] = Mathf.Max(tubeEnd, transitions[last - 1]);
            float half = shape.WeightBlend * 0.5f;
            for (int i = 0; i < rings.Count; i++)
            {
                Ring ring = rings[i];
                float position = Coordinate(transitions, ring.Distance);
                int joint = Mathf.Clamp(Mathf.RoundToInt(position), 1, last);
                float from = joint - half;
                float to = joint == last ? joint : joint + half;
                ring.Bone = joint - 1;
                ring.Blend = to > from ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, position)) : position >= joint ? 1f : 0f;
                rings[i] = ring;
            }
        }

        private static Vector3 Point(in Ring ring, float angle, out Vector3 normal)
        {
            Vector3 radial = ring.Reference * Mathf.Cos(angle) + Vector3.Cross(ring.Axis, ring.Reference) * Mathf.Sin(angle);
            normal = ring.Axis * ring.Facing.x + radial * ring.Facing.y;
            return ring.Center + (radial + ring.Bend * (ring.Stretch * Vector3.Dot(radial, ring.Bend))) * ring.Radius;
        }

        private static Bounds LocalBounds(ReadOnlySpan<Vector3> points, LimbMeshShape shape, Vector3 scale)
        {
            float length = 0f;
            for (int i = 1; i < points.Length; i++)
                length += Vector3.Distance(points[i - 1], points[i]);
            float reach = length + Mathf.Max(shape.TipRadius, shape.Radius * MaxMiter);
            return new Bounds(Vector3.zero, new Vector3(reach / Mathf.Abs(scale.x), reach / Mathf.Abs(scale.y), reach / Mathf.Abs(scale.z)) * 2f);
        }

        private static void Add(List<Ring> rings, ref Vector3 reference, Ring ring)
        {
            if (rings.Count > 0)
                reference = Quaternion.FromToRotation(rings[rings.Count - 1].Axis, ring.Axis) * reference;
            reference = Vector3.ProjectOnPlane(reference, ring.Axis).normalized;
            ring.Reference = reference;
            rings.Add(ring);
        }

        private static float Fold(Vector3 previous, Vector3 next, float radius, float span)
        {
            Vector3 sum = previous + next;
            if (sum.sqrMagnitude < MinLengthSqr)
                return span * 0.5f;
            float cos = Vector3.Dot(sum.normalized, next);
            return Mathf.Min(radius * Mathf.Sqrt(1f - cos * cos) / cos, span * 0.5f);
        }

        private static void Miter(ref Ring ring, Vector3 previous, Vector3 next)
        {
            Vector3 sum = previous + next;
            Vector3 bend = next - previous;
            if (sum.sqrMagnitude < MinLengthSqr || bend.sqrMagnitude < MinLengthSqr) return;
            ring.Axis = sum.normalized;
            ring.Bend = bend.normalized;
            ring.Stretch = Mathf.Min(1f / Vector3.Dot(ring.Axis, next), MaxMiter) - 1f;
        }

        private static float Coordinate(ReadOnlySpan<float> transitions, float distance)
        {
            int last = transitions.Length - 1;
            for (int i = 0; i < last; i++)
            {
                if (distance >= transitions[i + 1]) continue;
                float span = transitions[i + 1] - transitions[i];
                return span > 0f ? i + Mathf.Max(distance - transitions[i], 0f) / span : i;
            }
            return last;
        }

        private static int Influences(in Ring ring)
        {
            return ring.Blend > 0f && ring.Blend < 1f ? 2 : 1;
        }
    }
}
