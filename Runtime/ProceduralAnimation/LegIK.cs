using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public struct ChainReach
    {
        public float Min;
        public float Max;
        public float CurlLimit;
    }

    public static class LegIK
    {
        public const float MaxBend = 171f;
        private const float SqrEpsilon = 1e-8f;
        private const float MaxJointBend = MaxBend * Mathf.Deg2Rad;
        private const int CurlSamples = 64;
        private const int MaxCurlIterations = 12;
        private const float CurlTolerance = 1e-5f;

        public static void Capture(ReadOnlySpan<Transform> bones, Vector3 hint, Span<Vector3> axes, Span<Vector3> normals, Span<float> restBends)
        {
            Vector3 root = bones[0].position;
            Vector3 direction = (bones[bones.Length - 1].position - root).normalized;
            Vector3 bendDirection = Vector3.ProjectOnPlane(hint - root, direction);
            if (bendDirection.sqrMagnitude < SqrEpsilon)
                bendDirection = Vector3.ProjectOnPlane(bones[1].position - root, direction);
            Vector3 bendNormal = Vector3.Cross(bendDirection, direction).normalized;
            for (int i = 0; i < axes.Length; i++)
            {
                Vector3 segment = bones[i + 1].position - bones[i].position;
                Quaternion inverse = Quaternion.Inverse(bones[i].rotation);
                axes[i] = inverse * segment.normalized;
                normals[i] = inverse * bendNormal;
                if (i < restBends.Length)
                    restBends[i] = Vector3.SignedAngle(segment, bones[i + 2].position - bones[i + 1].position, bendNormal) * Mathf.Deg2Rad;
            }
        }

        public static Quaternion SegmentFrame(Vector3 localAxis, Vector3 localBendNormal)
        {
            return Quaternion.Inverse(Quaternion.LookRotation(localAxis, localBendNormal));
        }

        public static float FoldEnd(Vector2 range)
        {
            return Mathf.Abs(range.y) >= Mathf.Abs(range.x) ? range.y : range.x;
        }

        public static ChainReach MeasureReach(ReadOnlySpan<float> lengths, ReadOnlySpan<Vector2> bends)
        {
            ChainReach reach = default;
            if (lengths.Length == 2)
            {
                Vector2 hinge = HingeRange(bends.Length > 0 ? bends[0] : new Vector2(0f, MaxJointBend));
                reach.Min = BentReach(lengths[0], lengths[1], hinge.y);
                reach.Max = BentReach(lengths[0], lengths[1], hinge.x);
                return reach;
            }
            reach.Max = ChainEnd(lengths, bends, 0f, out _).magnitude;
            reach.Min = reach.Max;
            for (int i = 1; i <= CurlSamples; i++)
            {
                float curl = (float)i / CurlSamples;
                float distance = ChainEnd(lengths, bends, curl, out _).magnitude;
                if (distance >= reach.Min) break;
                reach.Min = distance;
                reach.CurlLimit = curl;
            }
            return reach;
        }

        public static Vector3 LimitAim(Vector3 root, Vector3 target, Quaternion frame, Vector3 restAim, Vector3 restBendNormal, Vector2 swingRange, Vector2 sideRange)
        {
            Vector3 toTarget = target - root;
            float distance = toTarget.magnitude;
            if (distance * distance < SqrEpsilon)
                return target;
            Vector3 aim = frame * restAim;
            Vector3 normal = frame * restBendNormal;
            Vector3 across = Vector3.Cross(normal, aim);
            Vector3 direction = toTarget / distance;
            float side = Mathf.Asin(Mathf.Clamp(Vector3.Dot(direction, normal), -1f, 1f)) * Mathf.Rad2Deg;
            float swing = Mathf.Atan2(Vector3.Dot(direction, across), Vector3.Dot(direction, aim)) * Mathf.Rad2Deg;
            float limitedSwing = Mathf.Clamp(swing, swingRange.x, swingRange.y);
            float limitedSide = Mathf.Clamp(side, sideRange.x, sideRange.y);
            if (limitedSwing == swing && limitedSide == side)
                return target;
            float swingAngle = limitedSwing * Mathf.Deg2Rad;
            float sideAngle = limitedSide * Mathf.Deg2Rad;
            Vector3 planar = aim * Mathf.Cos(swingAngle) + across * Mathf.Sin(swingAngle);
            return root + (planar * Mathf.Cos(sideAngle) + normal * Mathf.Sin(sideAngle)) * distance;
        }

        public static void MeasureTwists(ReadOnlySpan<Quaternion> rotations, ReadOnlySpan<Vector3> axes, ReadOnlySpan<Vector3> normals, Span<float> twists)
        {
            twists.Clear();
            if (twists.Length == 0) return;
            Vector3 previous = rotations[0] * normals[0];
            for (int i = 1; i < twists.Length; i++)
            {
                Vector3 axis = rotations[i] * axes[i];
                Vector3 normal = rotations[i] * normals[i];
                Vector3 from = Vector3.ProjectOnPlane(previous, axis);
                Vector3 to = Vector3.ProjectOnPlane(normal, axis);
                twists[i] = from.sqrMagnitude > SqrEpsilon && to.sqrMagnitude > SqrEpsilon ? Vector3.SignedAngle(from, to, axis) : 0f;
                previous = normal;
            }
        }

        public static float SoftReach(float distance, float maxReach, float softness)
        {
            float start = maxReach - softness;
            if (softness <= 0f || distance <= start)
                return distance;
            return start + softness * (1f - Mathf.Exp((start - distance) / softness));
        }

        public static float Solve(Vector3 root, ReadOnlySpan<float> lengths, ReadOnlySpan<Quaternion> frames, ReadOnlySpan<Vector2> bends, ReadOnlySpan<float> twists, in ChainReach chain, float softness, float curl, Vector3 target, Vector3 hint, Span<Quaternion> rotations, Span<Vector3> positions)
        {
            Vector3 toTarget = target - root;
            float targetDistance = toTarget.magnitude;
            if (targetDistance * targetDistance < SqrEpsilon)
                return curl;
            Vector3 direction = toTarget / targetDistance;
            Vector3 bendDirection = Vector3.ProjectOnPlane(hint - root, direction);
            if (bendDirection.sqrMagnitude < SqrEpsilon)
                bendDirection = Vector3.ProjectOnPlane(positions[1] - root, direction);
            if (bendDirection.sqrMagnitude < SqrEpsilon)
                return curl;
            bendDirection.Normalize();
            Vector3 bendNormal = Vector3.Cross(bendDirection, direction);
            float reach = Mathf.Clamp(SoftReach(targetDistance, chain.Max, softness), chain.Min, chain.Max);
            if (lengths.Length == 2)
            {
                float upperLength = lengths[0];
                float lowerLength = lengths[1];
                float cosine = Mathf.Clamp((upperLength * upperLength + reach * reach - lowerLength * lowerLength) / (2f * upperLength * reach), -1f, 1f);
                positions[0] = root;
                positions[1] = root + (direction * cosine + bendDirection * Mathf.Sqrt(1f - cosine * cosine)) * upperLength;
                positions[2] = root + direction * reach;
                curl = 0f;
            }
            else
            {
                curl = SolveCurl(lengths, bends, chain, curl, reach);
                Vector2 chainEnd = ChainEnd(lengths, bends, curl, out _);
                float angle = -Mathf.Atan2(chainEnd.y, chainEnd.x);
                Vector3 position = root;
                for (int i = 0; i < lengths.Length; i++)
                {
                    if (i > 0)
                        angle -= JointBend(bends, i - 1, curl, out _);
                    positions[i] = position;
                    position += (direction * Mathf.Cos(angle) + bendDirection * Mathf.Sin(angle)) * lengths[i];
                }
                positions[lengths.Length] = position;
            }
            Orient(positions, frames, twists, bendNormal, rotations);
            return curl;
        }

        private static void Orient(ReadOnlySpan<Vector3> positions, ReadOnlySpan<Quaternion> frames, ReadOnlySpan<float> twists, Vector3 bendNormal, Span<Quaternion> rotations)
        {
            Vector3 normal = bendNormal;
            for (int i = 0; i < frames.Length; i++)
            {
                Vector3 segment = positions[i + 1] - positions[i];
                if (i > 0)
                {
                    Vector3 carried = Vector3.ProjectOnPlane(normal, segment);
                    if (carried.sqrMagnitude > SqrEpsilon)
                        normal = carried;
                    if (i < twists.Length && twists[i] != 0f)
                        normal = Quaternion.AngleAxis(twists[i], segment) * normal;
                }
                rotations[i] = Quaternion.LookRotation(segment, normal) * frames[i];
            }
        }

        private static Vector2 HingeRange(Vector2 range)
        {
            if (FoldEnd(range) >= 0f)
                return new Vector2(Mathf.Max(range.x, 0f), Mathf.Max(range.y, 0f));
            return new Vector2(Mathf.Max(-range.y, 0f), -range.x);
        }

        private static float BentReach(float upperLength, float lowerLength, float bend)
        {
            float bendCosine = Mathf.Cos(Mathf.Min(Mathf.Abs(bend), MaxJointBend));
            return Mathf.Sqrt(Mathf.Max(upperLength * upperLength + lowerLength * lowerLength + 2f * upperLength * lowerLength * bendCosine, 0f));
        }

        private static float SolveCurl(ReadOnlySpan<float> lengths, ReadOnlySpan<Vector2> bends, in ChainReach chain, float guess, float reach)
        {
            if (reach >= chain.Max)
                return 0f;
            if (reach <= chain.Min)
                return chain.CurlLimit;
            float low = 0f;
            float high = chain.CurlLimit;
            float curl = Mathf.Clamp(guess, low, high);
            float tolerance = CurlTolerance * chain.Max;
            for (int i = 0; i < MaxCurlIterations; i++)
            {
                Vector2 end = ChainEnd(lengths, bends, curl, out Vector2 slope);
                float distance = end.magnitude;
                float error = distance - reach;
                if (Mathf.Abs(error) < tolerance) break;
                if (error > 0f)
                    low = curl;
                else
                    high = curl;
                float derivative = Vector2.Dot(end, slope) / distance;
                float next = derivative < 0f ? curl - error / derivative : low;
                curl = next > low && next < high ? next : 0.5f * (low + high);
            }
            return curl;
        }

        private static Vector2 ChainEnd(ReadOnlySpan<float> lengths, ReadOnlySpan<Vector2> bends, float curl, out Vector2 slope)
        {
            float angle = 0f;
            float rate = 0f;
            Vector2 end = Vector2.zero;
            slope = Vector2.zero;
            for (int i = 0; i < lengths.Length; i++)
            {
                if (i > 0)
                {
                    angle -= JointBend(bends, i - 1, curl, out float bendRate);
                    rate -= bendRate;
                }
                float cosine = Mathf.Cos(angle);
                float sine = Mathf.Sin(angle);
                end += new Vector2(cosine, sine) * lengths[i];
                slope += new Vector2(-sine, cosine) * (lengths[i] * rate);
            }
            return end;
        }

        private static float JointBend(ReadOnlySpan<Vector2> bends, int joint, float curl, out float rate)
        {
            Vector2 range = joint < bends.Length ? bends[joint] : new Vector2(0f, MaxJointBend);
            rate = FoldEnd(range);
            float bend = rate * curl;
            if (bend >= range.x && bend <= range.y)
                return bend;
            rate = 0f;
            return Mathf.Clamp(bend, range.x, range.y);
        }
    }
}
