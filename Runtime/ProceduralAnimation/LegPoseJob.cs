using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;

namespace TARS.ProceduralAnimation
{
    internal struct LegChainData
    {
        public int BoneStart;
        public int BoneCount;
        public int SegmentStart;
        public int BendStart;
        public bool HasParent;
        public bool RootLimited;
        public bool KeepTwist;
        public float Softness;
        public ChainReach Reach;
        public Vector3 RestAim;
        public Vector3 RestBendNormal;
        public Vector2 RootSwing;
        public Vector2 RootSide;
    }

    internal struct LegPoseInput
    {
        public Vector3 Target;
        public Vector3 HintOffset;
        public Quaternion Foot;
        public bool HasFoot;
        public float Weight;
    }

    [BurstCompile]
    internal struct LegPoseJob : IAnimationJob
    {
        [ReadOnly] public NativeArray<TransformStreamHandle> Bones;
        [ReadOnly] public NativeArray<TransformStreamHandle> Parents;
        [NativeDisableContainerSafetyRestriction] public NativeArray<LegChainData> Chains;
        [NativeDisableContainerSafetyRestriction] public NativeArray<LegPoseInput> Inputs;
        [NativeDisableContainerSafetyRestriction] public NativeArray<float> Lengths;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Quaternion> Frames;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Vector2> Bends;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Vector3> Axes;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Vector3> Normals;
        [NativeDisableContainerSafetyRestriction] public NativeArray<float> Twists;
        [NativeDisableContainerSafetyRestriction] public NativeArray<float> Curls;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Quaternion> Animated;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Quaternion> Rotations;
        [NativeDisableContainerSafetyRestriction] public NativeArray<Vector3> Positions;

        public void ProcessRootMotion(AnimationStream stream)
        {
        }

        public void ProcessAnimation(AnimationStream stream)
        {
            for (int i = 0; i < Chains.Length; i++)
                SolveLeg(stream, i);
        }

        private void SolveLeg(AnimationStream stream, int leg)
        {
            LegChainData chain = Chains[leg];
            LegPoseInput input = Inputs[leg];
            int segments = chain.BoneCount - 1;
            int tip = segments;
            Span<Quaternion> animated = Animated.GetSubArray(chain.BoneStart, chain.BoneCount).AsSpan();
            Span<Quaternion> rotations = Rotations.GetSubArray(chain.BoneStart, chain.BoneCount).AsSpan();
            Span<Vector3> positions = Positions.GetSubArray(chain.BoneStart, chain.BoneCount).AsSpan();
            for (int i = 0; i < chain.BoneCount; i++)
            {
                TransformStreamHandle bone = Bones[chain.BoneStart + i];
                animated[i] = bone.GetRotation(stream);
                rotations[i] = animated[i];
                positions[i] = bone.GetPosition(stream);
            }
            if (input.Weight <= 0f) return;
            Vector3 root = positions[0];
            Vector3 target = input.Target;
            if (chain.RootLimited)
            {
                Quaternion frame = chain.HasParent ? Parents[leg].GetRotation(stream) : Quaternion.identity;
                target = LegIK.LimitAim(root, target, frame, chain.RestAim, chain.RestBendNormal, chain.RootSwing, chain.RootSide);
            }
            Span<float> twists = Twists.GetSubArray(chain.SegmentStart, segments).AsSpan();
            if (chain.KeepTwist)
                LegIK.MeasureTwists(animated.Slice(0, segments), Axes.GetSubArray(chain.SegmentStart, segments).AsReadOnlySpan(), Normals.GetSubArray(chain.SegmentStart, segments).AsReadOnlySpan(), twists);
            else
                twists.Clear();
            ReadOnlySpan<float> lengths = Lengths.GetSubArray(chain.SegmentStart, segments).AsReadOnlySpan();
            ReadOnlySpan<Quaternion> frames = Frames.GetSubArray(chain.SegmentStart, segments).AsReadOnlySpan();
            ReadOnlySpan<Vector2> bends = Bends.GetSubArray(chain.BendStart, segments - 1).AsReadOnlySpan();
            Curls[leg] = LegIK.Solve(root, lengths, frames, bends, twists, chain.Reach, chain.Softness, Curls[leg], target, root + input.HintOffset, rotations, positions);
            rotations[tip] = input.HasFoot ? input.Foot : rotations[tip - 1] * Bones[chain.BoneStart + tip].GetLocalRotation(stream);
            float weight = Mathf.Min(input.Weight, 1f);
            for (int i = 0; i < chain.BoneCount; i++)
            {
                if (weight < 1f)
                    rotations[i] = Quaternion.Slerp(animated[i], rotations[i], weight);
                Bones[chain.BoneStart + i].SetRotation(stream, rotations[i]);
            }
        }
    }
}
