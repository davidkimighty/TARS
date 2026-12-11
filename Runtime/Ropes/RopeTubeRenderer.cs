using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TARS.Ropes
{
    internal struct RopePacked
    {
        public short X;
        public short Y;
        public short Z;
        public short W;
    }

    internal struct RopeVertex
    {
        public float3 Position;
        public RopePacked Normal;
        public RopePacked Tangent;
        public float2 Uv;
    }

    internal struct RopeTubeResult
    {
        public float3 Normal;
        public float3 Min;
        public float3 Max;
    }

    [BurstCompile]
    internal struct RopeTubeJob : IJob
    {
        private const float MinLengthSqr = 1e-12f;
        private const float MaxAlignment = 0.99f;
        private const float PackScale = short.MaxValue;

        [ReadOnly] public NativeArray<float3> StepStart;
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Circle;
        public NativeArray<float3> Points;
        public NativeArray<RopeVertex> Vertices;
        public NativeArray<float3> Offsets;
        public NativeArray<RopeTubeResult> Result;
        public float4x4 ToLocal;
        public float3 StartPoint;
        public float3 EndPoint;
        public bool HasStart;
        public bool HasEnd;
        public bool Moving;
        public bool HasPrevious;
        public float Alpha;
        public float Radius;
        public float Tiling;
        public int Subdivisions;

        public void Execute()
        {
            int last = Positions.Length - 1;
            int ring = Circle.Length;
            int rings = last * Subdivisions + 1;
            int body = 2 * ring;
            for (int i = 0; i <= last; i++)
                Points[last - i] = math.lerp(StepStart[i], Positions[i], Alpha);
            if (HasEnd)
                Points[0] = EndPoint;
            if (HasStart)
                Points[last] = StartPoint;
            float3x3 turn = (float3x3)ToLocal;
            float reach = Radius * math.sqrt(math.max(math.lengthsq(turn.c0), math.max(math.lengthsq(turn.c1), math.lengthsq(turn.c2))));
            float3 tangent = math.normalizesafe(Points[1] - Points[0], math.up());
            float3 normal = Result[0].Normal;
            if (math.lengthsq(normal) < MinLengthSqr)
                normal = math.cross(tangent, math.abs(tangent.y) < MaxAlignment ? math.up() : math.right());
            float3 previous = Points[0];
            float travelled = 0f;
            RopeTubeResult result = new RopeTubeResult { Min = new float3(float.MaxValue), Max = new float3(float.MinValue) };
            for (int i = 0; i < rings; i++)
            {
                int segment = math.min(i / Subdivisions, last - 1);
                float time = (float)(i - segment * Subdivisions) / Subdivisions;
                float3 before = Points[math.max(segment - 1, 0)];
                float3 from = Points[segment];
                float3 to = Points[segment + 1];
                float3 after = Points[math.min(segment + 2, last)];
                float3 linear = to - before;
                float3 square = 2f * before - 5f * from + 4f * to - after;
                float3 cubic = 3f * (from - to) + after - before;
                float3 center = 0.5f * (2f * from + time * (linear + time * (square + time * cubic)));
                tangent = math.normalizesafe(linear + time * (2f * square + 3f * time * cubic), tangent);
                normal = math.normalizesafe(normal - tangent * math.dot(normal, tangent), normal);
                float3 binormal = math.cross(tangent, normal);
                travelled += math.distance(center, previous);
                previous = center;
                if (i == 0)
                    result.Normal = normal;
                float3 localCenter = math.transform(ToLocal, center);
                float3 localNormal = math.mul(turn, normal);
                float3 localBinormal = math.mul(turn, binormal);
                float3 unitNormal = math.normalizesafe(localNormal);
                float3 unitBinormal = math.normalizesafe(localBinormal);
                float3 side = localNormal * Radius;
                float3 lift = localBinormal * Radius;
                float along = travelled * Tiling;
                int offset = body + i * ring;
                result.Min = math.min(result.Min, localCenter);
                result.Max = math.max(result.Max, localCenter);
                for (int j = 0; j < ring; j++)
                {
                    float3 circle = Circle[j];
                    Write(offset + j, new RopeVertex { Position = localCenter + side * circle.x + lift * circle.y, Normal = Pack(unitNormal * circle.x + unitBinormal * circle.y, 0f), Tangent = Pack(unitBinormal * circle.x - unitNormal * circle.y, 1f), Uv = new float2(circle.z, along) });
                }
                if (i == 0)
                    Cap(0, localCenter, -math.normalizesafe(math.mul(turn, tangent)), side, lift, unitNormal);
                if (i == rings - 1)
                    Cap(ring, localCenter, math.normalizesafe(math.mul(turn, tangent)), side, lift, unitNormal);
            }
            result.Min -= reach;
            result.Max += reach;
            Result[0] = result;
        }

        private static RopePacked Pack(float3 value, float sign)
        {
            int3 scaled = (int3)math.round(value * PackScale);
            return new RopePacked { X = (short)scaled.x, Y = (short)scaled.y, Z = (short)scaled.z, W = (short)(sign * PackScale) };
        }

        private void Write(int index, in RopeVertex vertex)
        {
            if (Moving)
                Offsets[index] = HasPrevious ? vertex.Position - Vertices[index].Position : float3.zero;
            Vertices[index] = vertex;
        }

        private void Cap(int start, float3 center, float3 facing, float3 side, float3 lift, float3 across)
        {
            int sides = Circle.Length - 1;
            RopePacked normal = Pack(facing, 0f);
            RopePacked tangent = Pack(across, 1f);
            Write(start, new RopeVertex { Position = center, Normal = normal, Tangent = tangent, Uv = 0.5f });
            for (int i = 0; i < sides; i++)
            {
                float3 circle = Circle[i];
                Write(start + 1 + i, new RopeVertex { Position = center + side * circle.x + lift * circle.y, Normal = normal, Tangent = tangent, Uv = 0.5f + 0.5f * circle.xy });
            }
        }
    }

    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class RopeTubeRenderer : MonoBehaviour
    {
        private const int MinSides = 3;
        private const int MaxSides = 32;
        private const int MaxSubdivisions = 8;
        private const int QuadIndices = 6;
        private const int TriangleIndices = 3;
        private const int NormalSize = 4;
        private const int OffsetStream = 1;
        private const float CullMargin = 1f;
        private const MeshUpdateFlags UpdateFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontResetBoneBounds;

        [SerializeField] private Rope _rope;
        [SerializeField] private MeshFilter _filter;
        [SerializeField] private MeshRenderer _renderer;
        [SerializeField, Range(MinSides, MaxSides)] private int _sides = 8;
        [SerializeField, Range(1, MaxSubdivisions)] private int _subdivisions = 2;
        [SerializeField, Min(0f)] private float _radiusScale = 1f;
        [SerializeField, Min(0f)] private float _tiling = 4f;
        [SerializeField] private bool _updateWhenHidden;
        [SerializeField] private bool _motionVectors;

        private Mesh _mesh;
        private NativeArray<RopeVertex> _vertices;
        private NativeArray<float3> _offsets;
        private NativeArray<float3> _points;
        private NativeArray<float3> _circle;
        private NativeArray<RopeTubeResult> _result;
        private int _builtCount;
        private int _pendingCount;
        private bool _settled;
        private bool _wasSleeping;
        private bool _hasPrevious;

        private void OnEnable()
        {
            _settled = false;
            _hasPrevious = false;
            if (_mesh != null)
                RopeSystem.Add(this);
        }

        private void Start()
        {
            int capacity = _rope.State.Capacity;
            int ring = _sides + 1;
            int rings = (capacity - 1) * _subdivisions + 1;
            int vertexCount = (rings + 2) * ring;
            int[] indices = new int[(2 * TriangleIndices + (rings - 1) * QuadIndices) * _sides];
            int index = 0;
            for (int i = 0; i < _sides; i++)
            {
                indices[index++] = 0;
                indices[index++] = 1 + (i + 1) % _sides;
                indices[index++] = 1 + i;
            }
            for (int i = 0; i < _sides; i++)
            {
                indices[index++] = ring;
                indices[index++] = ring + 1 + i;
                indices[index++] = ring + 1 + (i + 1) % _sides;
            }
            for (int i = 0; i < rings - 1; i++)
            {
                int near = (i + 2) * ring;
                int far = near + ring;
                for (int j = 0; j < _sides; j++)
                {
                    indices[index++] = near + j;
                    indices[index++] = near + j + 1;
                    indices[index++] = far + j;
                    indices[index++] = near + j + 1;
                    indices[index++] = far + j + 1;
                    indices[index++] = far + j;
                }
            }
            _vertices = new NativeArray<RopeVertex>(vertexCount, Allocator.Persistent);
            _offsets = new NativeArray<float3>(_motionVectors ? vertexCount : 0, Allocator.Persistent);
            _points = new NativeArray<float3>(capacity, Allocator.Persistent);
            _circle = new NativeArray<float3>(ring, Allocator.Persistent);
            _result = new NativeArray<RopeTubeResult>(1, Allocator.Persistent);
            for (int i = 0; i < ring; i++)
            {
                math.sincos(2f * math.PI * i / _sides, out float sine, out float cosine);
                _circle[i] = new float3(cosine, sine, (float)i / _sides);
            }
            VertexAttributeDescriptor position = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
            VertexAttributeDescriptor normal = new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm16, NormalSize);
            VertexAttributeDescriptor tangent = new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm16, NormalSize);
            VertexAttributeDescriptor uv = new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2);
            VertexAttributeDescriptor offset = new VertexAttributeDescriptor(VertexAttribute.TexCoord5, VertexAttributeFormat.Float32, 3, OffsetStream);
            _mesh = new Mesh { name = name, indexFormat = vertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            _mesh.MarkDynamic();
            if (_motionVectors)
            {
                _mesh.SetVertexBufferParams(vertexCount, position, normal, tangent, uv, offset);
                _renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            }
            else
            {
                _mesh.SetVertexBufferParams(vertexCount, position, normal, tangent, uv);
            }
            _mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);
            _mesh.bounds = HiddenBounds();
            _filter.sharedMesh = _mesh;
            RopeSystem.Add(this);
        }

        private void OnDisable()
        {
            RopeSystem.Remove(this);
        }

        private void OnDestroy()
        {
            if (_mesh == null) return;
            Destroy(_mesh);
            _vertices.Dispose();
            _offsets.Dispose();
            _points.Dispose();
            _circle.Dispose();
            _result.Dispose();
        }

        internal bool Begin(float alpha, out JobHandle handle)
        {
            bool sleeping = _rope.IsSleeping;
            handle = default;
            if (sleeping && _settled)
                return false;
            if (!_updateWhenHidden && !_renderer.isVisible)
            {
                _mesh.bounds = HiddenBounds();
                _hasPrevious = false;
                _settled = false;
                return false;
            }
            RopeState state = _rope.State;
            int count = state.Count;
            RopeTubeJob job = new RopeTubeJob
            {
                StepStart = state.StepStart.GetSubArray(state.Head, count),
                Positions = state.Positions.GetSubArray(state.Head, count),
                Circle = _circle,
                Points = _points,
                Vertices = _vertices,
                Offsets = _offsets,
                Result = _result,
                ToLocal = transform.worldToLocalMatrix,
                HasStart = _rope.StartAnchor.TryGetViewPoint(out Vector3 startPoint),
                HasEnd = _rope.EndAnchor.TryGetViewPoint(out Vector3 endPoint),
                StartPoint = startPoint,
                EndPoint = endPoint,
                Moving = _motionVectors,
                HasPrevious = _hasPrevious && count == _builtCount,
                Alpha = alpha,
                Radius = _rope.Radius * _radiusScale,
                Tiling = _tiling,
                Subdivisions = _subdivisions
            };
            handle = job.Schedule();
            _settled = sleeping && (!_motionVectors || _wasSleeping);
            _wasSleeping = sleeping;
            _pendingCount = count;
            return true;
        }

        internal void Finish()
        {
            int ring = _sides + 1;
            int rings = (_pendingCount - 1) * _subdivisions + 1;
            int vertexCount = (rings + 2) * ring;
            RopeTubeResult result = _result[0];
            Bounds bounds = default;
            bounds.SetMinMax(result.Min, result.Max);
            bounds.Expand(2f * CullMargin);
            _mesh.SetVertexBufferData(_vertices, 0, 0, vertexCount, 0, UpdateFlags);
            if (_motionVectors)
                _mesh.SetVertexBufferData(_offsets, 0, 0, vertexCount, OffsetStream, UpdateFlags);
            _mesh.SetSubMesh(0, new SubMeshDescriptor(0, (2 * TriangleIndices + (rings - 1) * QuadIndices) * _sides) { bounds = bounds, vertexCount = vertexCount }, UpdateFlags);
            _mesh.bounds = bounds;
            _hasPrevious = true;
            _builtCount = _pendingCount;
        }

        private Bounds HiddenBounds()
        {
            Bounds world = _rope.Bounds;
            float4x4 toLocal = transform.worldToLocalMatrix;
            float3x3 turn = (float3x3)toLocal;
            float3 extents = (float3)world.extents + _rope.Radius * _radiusScale + CullMargin;
            return new Bounds(math.transform(toLocal, world.center), 2f * (math.abs(turn.c0) * extents.x + math.abs(turn.c1) * extents.y + math.abs(turn.c2) * extents.z));
        }
    }
}
