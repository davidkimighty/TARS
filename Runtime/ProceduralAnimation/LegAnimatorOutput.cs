using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Animations;
using UnityEngine.Playables;

namespace TARS.ProceduralAnimation
{
    internal sealed class LegAnimatorOutput : IDisposable
    {
        private const int SortingOrder = 1000;

        private readonly Leg[] _legs;
        private readonly int[] _slots;
        private readonly int[] _revisions;
        private PlayableGraph _graph;
        private NativeArray<TransformStreamHandle> _bones;
        private NativeArray<TransformStreamHandle> _parents;
        private NativeArray<LegChainData> _chains;
        private NativeArray<LegPoseInput> _inputs;
        private NativeArray<float> _lengths;
        private NativeArray<Quaternion> _frames;
        private NativeArray<Vector2> _bends;
        private NativeArray<Vector3> _axes;
        private NativeArray<Vector3> _normals;
        private NativeArray<float> _twists;
        private NativeArray<float> _curls;
        private NativeArray<Quaternion> _animated;
        private NativeArray<Quaternion> _rotations;
        private NativeArray<Vector3> _positions;

        public bool IsActive => _inputs.IsCreated;

        public LegAnimatorOutput(Animator animator, Leg[] legs)
        {
            _legs = legs;
            _slots = new int[legs.Length];
            _revisions = new int[legs.Length];
            int chains = 0;
            int bones = 0;
            int segments = 0;
            for (int i = 0; i < legs.Length; i++)
            {
                _slots[i] = -1;
                if (!CanDrive(animator.transform, legs[i])) continue;
                _slots[i] = chains++;
                bones += legs[i].Bones.Length;
                segments += legs[i].Bones.Length - 1;
            }
            if (chains == 0) return;
            _bones = new NativeArray<TransformStreamHandle>(bones, Allocator.Persistent);
            _parents = new NativeArray<TransformStreamHandle>(chains, Allocator.Persistent);
            _chains = new NativeArray<LegChainData>(chains, Allocator.Persistent);
            _inputs = new NativeArray<LegPoseInput>(chains, Allocator.Persistent);
            _lengths = new NativeArray<float>(segments, Allocator.Persistent);
            _frames = new NativeArray<Quaternion>(segments, Allocator.Persistent);
            _bends = new NativeArray<Vector2>(segments - chains, Allocator.Persistent);
            _axes = new NativeArray<Vector3>(segments, Allocator.Persistent);
            _normals = new NativeArray<Vector3>(segments, Allocator.Persistent);
            _twists = new NativeArray<float>(segments, Allocator.Persistent);
            _curls = new NativeArray<float>(chains, Allocator.Persistent);
            _animated = new NativeArray<Quaternion>(bones, Allocator.Persistent);
            _rotations = new NativeArray<Quaternion>(bones, Allocator.Persistent);
            _positions = new NativeArray<Vector3>(bones, Allocator.Persistent);
            int boneStart = 0;
            int segmentStart = 0;
            for (int i = 0; i < legs.Length; i++)
            {
                int slot = _slots[i];
                if (slot < 0) continue;
                ReadOnlySpan<Transform> chain = legs[i].Bones;
                for (int b = 0; b < chain.Length; b++)
                    _bones[boneStart + b] = animator.BindStreamTransform(chain[b]);
                Transform parent = chain[0].parent;
                bool hasParent = parent != null;
                if (hasParent)
                    _parents[slot] = animator.BindStreamTransform(parent);
                LegChainData data = default;
                data.BoneStart = boneStart;
                data.BoneCount = chain.Length;
                data.SegmentStart = segmentStart;
                data.BendStart = segmentStart - slot;
                data.HasParent = hasParent;
                _chains[slot] = data;
                Upload(i);
                boneStart += chain.Length;
                segmentStart += chain.Length - 1;
            }
            LegPoseJob job = new LegPoseJob
            {
                Bones = _bones,
                Parents = _parents,
                Chains = _chains,
                Inputs = _inputs,
                Lengths = _lengths,
                Frames = _frames,
                Bends = _bends,
                Axes = _axes,
                Normals = _normals,
                Twists = _twists,
                Curls = _curls,
                Animated = _animated,
                Rotations = _rotations,
                Positions = _positions
            };
            _graph = PlayableGraph.Create($"{animator.name} Legs");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(_graph, "Legs", animator);
            AnimationScriptPlayable playable = AnimationScriptPlayable.Create(_graph, job);
            playable.SetProcessInputs(false);
            output.SetSourcePlayable(playable);
            output.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
            output.SetSortingOrder(SortingOrder);
            _graph.Play();
        }

        public void Clear()
        {
            for (int i = 0; i < _inputs.Length; i++)
            {
                LegPoseInput input = _inputs[i];
                input.Weight = 0f;
                _inputs[i] = input;
            }
        }

        public bool Submit(int leg, Vector3 target, Vector3 hintOffset, bool hasFoot, Quaternion foot, float weight)
        {
            if (_slots[leg] < 0) return false;
            Leg source = _legs[leg];
            source.Prepare();
            if (source.Revision != _revisions[leg])
                Upload(leg);
            int slot = _slots[leg];
            if (slot < 0) return false;
            LegPoseInput input;
            input.Target = target;
            input.HintOffset = hintOffset;
            input.Foot = foot;
            input.HasFoot = hasFoot;
            input.Weight = weight;
            _inputs[slot] = input;
            return true;
        }

        public void ReadBack()
        {
            for (int i = 0; i < _legs.Length; i++)
            {
                int slot = _slots[i];
                if (slot < 0) continue;
                LegChainData chain = _chains[slot];
                _legs[i].ReceivePose(_rotations.GetSubArray(chain.BoneStart, chain.BoneCount).AsReadOnlySpan(), _positions.GetSubArray(chain.BoneStart, chain.BoneCount).AsReadOnlySpan());
            }
        }

        public void Dispose()
        {
            if (_graph.IsValid())
                _graph.Destroy();
            Release(ref _bones);
            Release(ref _parents);
            Release(ref _chains);
            Release(ref _inputs);
            Release(ref _lengths);
            Release(ref _frames);
            Release(ref _bends);
            Release(ref _axes);
            Release(ref _normals);
            Release(ref _twists);
            Release(ref _curls);
            Release(ref _animated);
            Release(ref _rotations);
            Release(ref _positions);
        }

        private static bool CanDrive(Transform root, Leg leg)
        {
            if (leg == null || !leg.IsValid) return false;
            ReadOnlySpan<Transform> bones = leg.Bones;
            for (int i = 0; i < bones.Length; i++)
            {
                if (!bones[i].IsChildOf(root) || bones[i] == root) return false;
            }
            return true;
        }

        private static void Release<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated)
                array.Dispose();
        }

        private void Upload(int leg)
        {
            Leg source = _legs[leg];
            source.Prepare();
            _revisions[leg] = source.Revision;
            int slot = _slots[leg];
            LegChainData chain = _chains[slot];
            if (source.Bones.Length != chain.BoneCount)
            {
                _slots[leg] = -1;
                return;
            }
            ReadOnlySpan<float> lengths = source.Lengths;
            ReadOnlySpan<Quaternion> frames = source.SegmentFrames;
            ReadOnlySpan<Vector2> bends = source.Bends;
            ReadOnlySpan<Vector3> axes = source.SegmentAxes;
            ReadOnlySpan<Vector3> normals = source.SegmentNormals;
            for (int s = 0; s < lengths.Length; s++)
            {
                _lengths[chain.SegmentStart + s] = lengths[s];
                _frames[chain.SegmentStart + s] = frames[s];
                _axes[chain.SegmentStart + s] = axes[s];
                _normals[chain.SegmentStart + s] = normals[s];
            }
            for (int s = 0; s < bends.Length; s++)
                _bends[chain.BendStart + s] = bends[s];
            chain.RootLimited = source.RootLimited;
            chain.KeepTwist = source.KeepAnimatedTwist;
            chain.Softness = source.Softness;
            chain.Reach = source.Reach;
            chain.RestAim = source.RestAim;
            chain.RestBendNormal = source.RestBendNormal;
            chain.RootSwing = source.RootSwing;
            chain.RootSide = source.RootSide;
            _chains[slot] = chain;
            _curls[slot] = 0f;
        }
    }
}
