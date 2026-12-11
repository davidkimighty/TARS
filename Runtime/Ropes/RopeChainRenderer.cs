using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace TARS.Ropes
{
    internal struct RopeChainResult
    {
        public float3 Normal;
        public float3 Min;
        public float3 Max;
    }

    [BurstCompile]
    internal struct RopeChainJob : IJob
    {
        private const float MinLengthSqr = 1e-12f;
        private const float MaxAlignment = 0.99f;

        [ReadOnly] public NativeArray<float3> StepStart;
        [ReadOnly] public NativeArray<float3> Positions;
        public NativeArray<float3> Points;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Matrix4x4> Matrices;
        public NativeArray<RopeChainResult> Result;
        public float3 StartPoint;
        public float3 EndPoint;
        public bool HasStart;
        public bool HasEnd;
        public bool HasPrevious;
        public int Stride;
        public float Alpha;
        public float Scale;

        public void Execute()
        {
            int last = Positions.Length - 1;
            int count = Matrices.Length / Stride;
            float length = 0f;
            for (int i = 0; i <= last; i++)
                Points[last - i] = math.lerp(StepStart[i], Positions[i], Alpha);
            if (HasEnd)
                Points[0] = EndPoint;
            if (HasStart)
                Points[last] = StartPoint;
            for (int i = 0; i < last; i++)
                length += math.distance(Points[i], Points[i + 1]);
            float pitch = length / count;
            float3 forward = math.normalizesafe(Points[1] - Points[0], math.up());
            float3 normal = Result[0].Normal;
            if (math.lengthsq(normal) < MinLengthSqr)
                normal = math.cross(forward, math.abs(forward.y) < MaxAlignment ? math.up() : math.right());
            RopeChainResult result = new RopeChainResult { Min = new float3(float.MaxValue), Max = new float3(float.MinValue) };
            int segment = 0;
            float travelled = 0f;
            float piece = math.distance(Points[0], Points[1]);
            float3 from = Points[0];
            for (int i = 0; i < count; i++)
            {
                float mark = math.min((i + 1) * pitch, length);
                while (travelled + piece < mark && segment < last - 1)
                {
                    travelled += piece;
                    segment++;
                    piece = math.distance(Points[segment], Points[segment + 1]);
                }
                float3 to = math.lerp(Points[segment], Points[segment + 1], math.saturate((mark - travelled) / math.max(piece, MinLengthSqr)));
                float3 center = 0.5f * (from + to);
                forward = math.normalizesafe(to - from, forward);
                normal = math.normalizesafe(normal - forward * math.dot(normal, forward), normal);
                if (i == 0)
                    result.Normal = normal;
                Matrix4x4 matrix = float4x4.TRS(center, quaternion.LookRotationSafe(forward, (i & 1) == 0 ? normal : math.cross(forward, normal)), Scale);
                int slot = i * Stride;
                if (Stride > 1)
                    Matrices[slot + 1] = HasPrevious ? Matrices[slot] : matrix;
                Matrices[slot] = matrix;
                result.Min = math.min(result.Min, center);
                result.Max = math.max(result.Max, center);
                from = to;
            }
            Result[0] = result;
        }
    }

    public class RopeChainRenderer : MonoBehaviour
    {
        private const int SpareLinks = 2;
        private const int NoOffset = -1;
        private const float MinPitch = 0.001f;

        [SerializeField] private Rope _rope;
        [SerializeField] private Mesh _mesh;
        [SerializeField] private Material _material;
        [SerializeField, Min(MinPitch)] private float _pitch = 0.08f;
        [SerializeField, Min(0f)] private float _scale = 1f;
        [SerializeField] private ShadowCastingMode _shadows = ShadowCastingMode.On;
        [SerializeField] private bool _receiveShadows = true;
        [SerializeField] private bool _motionVectors;

        private NativeArray<float3> _points;
        private NativeArray<RopeChainResult> _result;
        private Bounds _bounds;
        private int _offset = NoOffset;
        private int _count;
        private bool _building;
        private bool _settled;
        private bool _wasSleeping;

        internal Mesh Mesh => _mesh;
        internal Material Material => _material;
        internal ShadowCastingMode Shadows => _shadows;
        internal Bounds Bounds => _bounds;
        internal int Layer => gameObject.layer;
        internal int Capacity => Mathf.CeilToInt(_rope.MaxLength / _pitch) + SpareLinks;
        internal int Count => _count;
        internal bool ReceiveShadows => _receiveShadows;
        internal bool Moving => _motionVectors;

        private void OnEnable()
        {
            if (_points.IsCreated)
                RopeSystem.Add(this);
        }

        private void Start()
        {
            _points = new NativeArray<float3>(_rope.State.Capacity, Allocator.Persistent);
            _result = new NativeArray<RopeChainResult>(1, Allocator.Persistent);
            RopeSystem.Add(this);
        }

        private void OnDisable()
        {
            RopeSystem.Remove(this);
        }

        private void OnDestroy()
        {
            if (!_points.IsCreated) return;
            _points.Dispose();
            _result.Dispose();
        }

        internal void Invalidate()
        {
            _offset = NoOffset;
        }

        internal bool Begin(NativeArray<Matrix4x4> matrices, int offset, int stride, float alpha, out JobHandle handle)
        {
            int count = Mathf.Clamp(Mathf.RoundToInt(_rope.Length / _pitch), 1, Capacity);
            bool moved = offset != _offset || count != _count;
            bool sleeping = _rope.IsSleeping;
            handle = default;
            _building = moved || !sleeping || !_settled;
            _offset = offset;
            _count = count;
            if (!_building)
                return false;
            RopeState state = _rope.State;
            RopeChainJob job = new RopeChainJob
            {
                StepStart = state.StepStart.GetSubArray(state.Head, state.Count),
                Positions = state.Positions.GetSubArray(state.Head, state.Count),
                Points = _points,
                Matrices = matrices.GetSubArray(offset * stride, count * stride),
                Result = _result,
                HasStart = _rope.StartAnchor.TryGetViewPoint(out Vector3 startPoint),
                HasEnd = _rope.EndAnchor.TryGetViewPoint(out Vector3 endPoint),
                StartPoint = startPoint,
                EndPoint = endPoint,
                HasPrevious = !moved,
                Stride = stride,
                Alpha = alpha,
                Scale = _scale
            };
            handle = job.Schedule();
            _settled = sleeping && (stride == 1 || _wasSleeping);
            _wasSleeping = sleeping;
            return true;
        }

        internal void Finish()
        {
            if (!_building) return;
            RopeChainResult result = _result[0];
            _bounds.SetMinMax(result.Min, result.Max);
            _bounds.Expand(2f * _pitch * Mathf.Max(1f, _scale));
        }
    }
}
