using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace TARS.Ropes
{
    internal struct RopeLink
    {
        public Matrix4x4 objectToWorld;
        public Matrix4x4 prevObjectToWorld;
    }

    internal sealed class RopeChainGroup
    {
        private const int MaxBatch = 511;

        private readonly List<RopeChainRenderer> _chains = new List<RopeChainRenderer>();
        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly ShadowCastingMode _shadows;
        private readonly int _layer;
        private readonly bool _receiveShadows;
        private readonly bool _moving;
        private NativeArray<Matrix4x4> _matrices;
        private int _total;
        private bool _dirty;

        public int Count => _chains.Count;

        private int Stride => _moving ? 2 : 1;

        public RopeChainGroup(RopeChainRenderer chain)
        {
            _mesh = chain.Mesh;
            _material = chain.Material;
            _shadows = chain.Shadows;
            _layer = chain.Layer;
            _receiveShadows = chain.ReceiveShadows;
            _moving = chain.Moving;
        }

        public bool Matches(RopeChainRenderer chain)
        {
            return ReferenceEquals(chain.Mesh, _mesh) && ReferenceEquals(chain.Material, _material) && chain.Shadows == _shadows && chain.Layer == _layer && chain.ReceiveShadows == _receiveShadows && chain.Moving == _moving;
        }

        public void Add(RopeChainRenderer chain)
        {
            _chains.Add(chain);
            _dirty = true;
        }

        public bool Remove(RopeChainRenderer chain)
        {
            if (!_chains.Remove(chain))
                return false;
            _dirty = true;
            return true;
        }

        public void Dispose()
        {
            if (_matrices.IsCreated)
                _matrices.Dispose();
        }

        public int Begin(float alpha, NativeArray<JobHandle> handles, int scheduled)
        {
            int stride = Stride;
            if (_dirty)
                Reserve(stride);
            int offset = 0;
            for (int i = 0; i < _chains.Count; i++)
            {
                if (_chains[i].Begin(_matrices, offset, stride, alpha, out JobHandle handle))
                    handles[scheduled++] = handle;
                offset += _chains[i].Count;
            }
            _total = offset;
            return scheduled;
        }

        public void Draw()
        {
            RenderParams parameters = new RenderParams(_material) { layer = _layer, shadowCastingMode = _shadows, receiveShadows = _receiveShadows, motionVectorMode = _moving ? MotionVectorGenerationMode.Object : MotionVectorGenerationMode.Camera };
            int index = 0;
            int offset = 0;
            for (int i = 0; i < _chains.Count; i++)
                _chains[i].Finish();
            for (int start = 0; start < _total; start += MaxBatch)
            {
                int end = Mathf.Min(start + MaxBatch, _total);
                while (offset + _chains[index].Count <= start)
                    offset += _chains[index++].Count;
                Bounds bounds = _chains[index].Bounds;
                int reach = offset + _chains[index].Count;
                for (int i = index + 1; reach < end; i++)
                {
                    bounds.Encapsulate(_chains[i].Bounds);
                    reach += _chains[i].Count;
                }
                parameters.worldBounds = bounds;
                if (_moving)
                    Graphics.RenderMeshInstanced(parameters, _mesh, 0, _matrices.Reinterpret<RopeLink>(UnsafeUtility.SizeOf<Matrix4x4>()), end - start, start);
                else
                    Graphics.RenderMeshInstanced(parameters, _mesh, 0, _matrices, end - start, start);
            }
        }

        private void Reserve(int stride)
        {
            int capacity = 0;
            for (int i = 0; i < _chains.Count; i++)
            {
                capacity += _chains[i].Capacity * stride;
                _chains[i].Invalidate();
            }
            _dirty = false;
            if (_matrices.IsCreated && _matrices.Length >= capacity) return;
            Dispose();
            _matrices = new NativeArray<Matrix4x4>(capacity, Allocator.Persistent);
        }
    }
}
