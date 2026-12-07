using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    [CreateAssetMenu(menuName = "TARS/Procedural Animation/Gait Settings", fileName = "GaitSettings")]
    public class GaitSettings : ScriptableObject
    {
        [Serializable]
        public struct LegPattern
        {
            [Range(0f, 1f)] public float SideLag;
            [Range(0f, 1f)] public float SegmentLag;
        }

        [Serializable]
        public struct GaitPoint
        {
            [Range(MinFroude, MaxFroude)] public float Speed;
            [Min(MinStride)] public float Stride;
            [Range(MinDutyFactor, MaxDutyFactor)] public float Duty;
            public LegPattern Pattern;
        }

        private const float MinFroude = 0.001f;
        private const float MaxFroude = 3f;
        private const float MinStride = 0.05f;
        private const float MinDutyFactor = 0.1f;
        private const float MaxDutyFactor = 0.95f;
        private const float MaxStrideExponent = 1f;
        private const float MinPlantReach = 0.5f;

        public GaitPoint[] Gaits =
        {
            new GaitPoint { Speed = 0.01f, Stride = 0.6f, Duty = 0.7f, Pattern = new LegPattern { SideLag = 0.5f, SegmentLag = 0.5f } },
            new GaitPoint { Speed = 0.5f, Stride = 1.55f, Duty = 0.55f, Pattern = new LegPattern { SideLag = 0.5f, SegmentLag = 0.5f } }
        };
        public bool ShiftPattern;
        [Range(0f, 0.5f)] public float GaitHysteresis = 0.1f;
        [Range(0f, 0.5f)] public float SettleDistance = 0.07f;
        [Min(0f)] public float SwingSmoothing = 0.3f;
        [Range(0f, 90f)] public float SettleAngle = 10f;
        [Range(0f, 1f)] public float WaitPoint = 0.4f;
        [Range(0f, 1f)] public float LateLiftOff = 0.5f;
        [Range(0f, 1f)] public float LandingShare = 0.4f;
        [Range(0f, 1f)] public float MaxLandingLead = 0.25f;
        [Min(0)] public int MinSupport = 3;
        [Range(0f, 0.5f)] public float SupportMargin = 0.02f;
        [Range(0f, 1f)] public float MaxSupportDuty = 0.95f;
        [Range(0f, 1f)] public float FlightPushOff = 0.8f;
        [Min(1f)] public float Overreach = 1.05f;
        [Min(1f)] public float MaxOverreach = 1.2f;
        [Range(MinPlantReach, 1f)] public float PlantReach = 0.98f;
        [Range(0f, 1f)] public float MinStance = 0.5f;
        [Min(0f)] public float MinCycle = 1.2f;
        [Min(0f)] public float FreeSmoothing = 0.3f;
        [Range(0f, 1f)] public float PatternShiftRate = 0.5f;

        [NonSerialized] private bool _fitted;
        [NonSerialized] private float[] _strideExponents;

        private void OnValidate()
        {
            _fitted = false;
            if (Gaits == null || Gaits.Length == 0)
                Gaits = new[] { new GaitPoint { Speed = 0.01f, Stride = 0.6f, Duty = 0.7f, Pattern = new LegPattern { SideLag = 0.5f, SegmentLag = 0.5f } } };
            for (int i = 1; i < Gaits.Length; i++)
            {
                GaitPoint previous = Gaits[i - 1];
                Gaits[i].Speed = Mathf.Max(Gaits[i].Speed, previous.Speed);
                Gaits[i].Stride = Mathf.Clamp(Gaits[i].Stride, previous.Stride, previous.Stride * Mathf.Sqrt(Gaits[i].Speed / previous.Speed));
            }
        }

        public GaitTiming Evaluate(float speed, float legLength, float maxStance, float supportDuty, float gravity)
        {
            if (!_fitted)
                FitStride();
            float gravityLength = gravity * legLength;
            int last = Gaits.Length - 1;
            float firstSpeed = GaitSpeed(0, gravityLength);
            float lastSpeed = GaitSpeed(last, gravityLength);
            float timingSpeed = Mathf.Clamp(speed, firstSpeed, lastSpeed);
            float stanceSpeed = Mathf.Max(speed, firstSpeed);
            int segment = 0;
            float lower = firstSpeed;
            float upper = firstSpeed;
            for (int i = 0; i < last; i++)
            {
                segment = i;
                lower = GaitSpeed(i, gravityLength);
                upper = GaitSpeed(i + 1, gravityLength);
                if (timingSpeed <= upper) break;
            }
            float local = upper > lower ? Mathf.InverseLerp(lower, upper, timingSpeed) : 0f;
            float duty = segment < last ? Mathf.Lerp(Gaits[segment].Duty, Gaits[segment + 1].Duty, local) : Gaits[last].Duty;
            GaitTiming timing;
            timing.PendulumTime = Mathf.Sqrt(legLength / gravity);
            timing.CycleDuration = Gaits[segment].Stride * legLength * Mathf.Pow(timingSpeed / lower, _strideExponents[segment]) / timingSpeed;
            timing.SpeedBlend = Mathf.InverseLerp(firstSpeed, lastSpeed, speed);
            timing.RollWeight = Mathf.Clamp01(speed / firstSpeed);
            float support = supportDuty * (1f - timing.SpeedBlend * timing.SpeedBlend);
            float stanceDuty = Mathf.Max(duty, support);
            if (stanceSpeed * timing.CycleDuration * stanceDuty > maxStance)
                timing.CycleDuration = Mathf.Max(maxStance / (stanceSpeed * stanceDuty), Mathf.Min(MinCycle * timing.PendulumTime, timing.CycleDuration));
            float stanceLimit = maxStance / (stanceSpeed * timing.CycleDuration);
            timing.DutyFactor = Mathf.Max(Mathf.Min(duty, stanceLimit), support, MinDutyFactor);
            return timing;
        }

        public int SelectGait(int current, float speed, float legLength, float gravity)
        {
            float gravityLength = gravity * legLength;
            int last = Gaits.Length - 1;
            current = Mathf.Clamp(current, 0, last);
            while (current < last && speed >= SwitchSpeed(current, gravityLength))
                current++;
            while (current > 0 && speed < SwitchSpeed(current - 1, gravityLength) * (1f - GaitHysteresis))
                current--;
            return current;
        }

        public float LandingLead(float dutyFactor)
        {
            return Mathf.Min(dutyFactor * LandingShare, MaxLandingLead);
        }

        public float PhaseOffset(Leg leg, int gait)
        {
            if (leg.OverridePhase) return leg.PhaseOffset;
            float side = leg.Side == LegSide.Right ? 1f : 0f;
            LegPattern pattern = Gaits[ShiftPattern ? Mathf.Clamp(gait, 0, Gaits.Length - 1) : 0].Pattern;
            return Mathf.Repeat(pattern.SideLag * side + pattern.SegmentLag * leg.Segment, 1f);
        }

        private float GaitSpeed(int gait, float gravityLength)
        {
            return Mathf.Sqrt(Gaits[gait].Speed * gravityLength);
        }

        private float SwitchSpeed(int gait, float gravityLength)
        {
            return 0.5f * (GaitSpeed(gait, gravityLength) + GaitSpeed(gait + 1, gravityLength));
        }

        private void FitStride()
        {
            _fitted = true;
            int segments = Mathf.Max(Gaits.Length - 1, 1);
            if (_strideExponents == null || _strideExponents.Length != segments)
                _strideExponents = new float[segments];
            for (int i = 0; i < segments; i++)
            {
                if (i + 1 >= Gaits.Length)
                {
                    _strideExponents[i] = 0f;
                    continue;
                }
                float speedRatio = Mathf.Sqrt(Gaits[i + 1].Speed / Gaits[i].Speed);
                _strideExponents[i] = speedRatio > 1f ? Mathf.Clamp(Mathf.Log(Gaits[i + 1].Stride / Gaits[i].Stride) / Mathf.Log(speedRatio), 0f, MaxStrideExponent) : 0f;
            }
        }
    }
}
