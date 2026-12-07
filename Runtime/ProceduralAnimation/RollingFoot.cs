using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public class RollingFoot : Foot
    {
        private const float NeutralAnkle = 90f;
        private const float FullTurn = 360f;

        [SerializeField, Min(0f)] private float _toeLength;
        [SerializeField, Min(0f)] private float _heelLength;
        [SerializeField, Range(0f, 60f)] private float _heelStrike = 20f;
        [SerializeField, Range(0f, 80f)] private float _toeOff = 40f;
        [SerializeField, Range(0f, 0.5f)] private float _rollFraction = 0.2f;
        [SerializeField, Range(0f, 90f)] private float _dorsiflexion = 25f;
        [SerializeField, Range(0f, 90f)] private float _plantarflexion = 50f;

        private float _pitch;
        private float _heelPitch;
        private float _flexPitch;
        private float _stanceReach;
        private float _liftOffPitch;
        private Quaternion _liftOffAnkle = Quaternion.identity;

        public override float Length => _toeLength;
        public override float Dorsiflexion => _dorsiflexion;
        public override float Plantarflexion => _plantarflexion;

        public override void Plant(float reach)
        {
            _pitch = 0f;
            _heelPitch = 0f;
            _flexPitch = 0f;
            _stanceReach = reach;
        }

        public override Vector3 Stance(in FootContext context, float progress, bool waiting)
        {
            _pitch = waiting ? 0f : StancePitch(context.Style, progress) * context.RollWeight * context.Alignment;
            return Contact(context, _pitch);
        }

        public override Vector3 Support(in FootContext context, bool lifted)
        {
            float pitch = lifted ? _liftOffPitch : _pitch;
            return Contact(context, pitch > 0f ? pitch : Mathf.Min(pitch, -Allowance(context)));
        }

        public override Vector3 Give(in FootContext context, Vector3 hip, float reach, float share, Vector3 tip, out bool exhausted)
        {
            float limit = _heelPitch < 0f ? Mathf.Min(reach, _stanceReach) : reach;
            float pitch = Mathf.Min(HeelOffPitch(context, hip, limit, share, out exhausted), _heelPitch);
            _heelPitch = pitch;
            pitch = Mathf.Min(pitch, _flexPitch);
            if (pitch < 0f && pitch < _pitch)
            {
                _pitch = pitch;
                tip = Contact(context, pitch);
            }
            _stanceReach = _heelPitch < 0f ? Mathf.Min(_stanceReach, Vector3.Distance(hip, tip)) : reach;
            return tip;
        }

        public override bool Flex(in FootContext context, out Vector3 tip)
        {
            float angle = KneeAngle(context.Leg, Pitched(context.Rotation, _pitch));
            float limited = LimitedAngle(angle);
            if (limited == angle)
            {
                tip = context.Position;
                return false;
            }
            _pitch += angle - limited;
            _flexPitch = Mathf.Min(_flexPitch, _pitch);
            tip = Contact(context, _pitch);
            return true;
        }

        public override void LiftOff(in FootContext context)
        {
            Leg leg = context.Leg;
            _liftOffPitch = _pitch;
            _liftOffAnkle = Quaternion.Inverse(leg.PoseLower) * leg.PoseTip * Quaternion.Inverse(leg.RestTipRotation);
        }

        public override Vector3 Landing(in FootContext context)
        {
            return Contact(context, LandingPitch(context.Style) * context.RollWeight * context.Alignment);
        }

        public override void Swing(in FootContext context, float travel)
        {
            float roll = context.RollWeight * context.Alignment;
            float recovery = (1f - travel) * (1f - travel);
            _pitch = -_heelStrike * context.Style.ArcTilt(travel) * roll + (_liftOffPitch + _heelStrike * context.Style.ArcStartTilt * roll) * recovery;
        }

        public override bool TryRotate(Leg leg, Quaternion rotation, bool swinging, float progress, out Quaternion foot)
        {
            Quaternion pitched = Pitched(rotation, _pitch);
            if (swinging)
                pitched = Quaternion.Slerp(leg.PoseLower * _liftOffAnkle, pitched, Smootherstep(progress));
            foot = LimitAnkle(leg, pitched) * leg.RestTipRotation;
            return true;
        }

        private static Quaternion Pitched(Quaternion rotation, float pitch)
        {
            return rotation * Quaternion.AngleAxis(-pitch, Vector3.right);
        }

        private static float Smootherstep(float t)
        {
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private Vector3 Contact(in FootContext context, float pitch)
        {
            if (pitch == 0f)
                return context.Position;
            Vector3 pivot = new Vector3(0f, -context.Leg.TipHeight, pitch < 0f ? _toeLength : -_heelLength);
            return context.Position + context.Rotation * pivot - Pitched(context.Rotation, pitch) * pivot;
        }

        private float Allowance(in FootContext context)
        {
            if (_toeLength <= 0f || context.Alignment <= 0f)
                return 0f;
            return _toeOff * context.Alignment * Mathf.Clamp01(context.Trailing / _toeLength);
        }

        private float HeelOffPitch(in FootContext context, Vector3 hip, float reach, float share, out bool exhausted)
        {
            exhausted = false;
            float allowance = Allowance(context);
            if (allowance <= 0f)
                return 0f;
            float height = context.Leg.TipHeight;
            Vector3 toe = context.Position + context.Rotation * new Vector3(0f, -height, _toeLength);
            Vector3 toHip = Quaternion.Inverse(context.Rotation) * (hip - toe);
            float target = (height * height + _toeLength * _toeLength + toHip.sqrMagnitude - reach * reach) * 0.5f;
            float cosine = toHip.y * height - toHip.z * _toeLength;
            if (cosine >= target)
                return 0f;
            float sine = toHip.y * _toeLength + toHip.z * height;
            float best = Mathf.Atan2(sine, cosine);
            float angle = (best - Mathf.Acos(Mathf.Min(target / Mathf.Sqrt(cosine * cosine + sine * sine), 1f))) * Mathf.Rad2Deg;
            exhausted = allowance >= _toeOff && angle > allowance * share;
            return -Mathf.Clamp(angle, 0f, allowance);
        }

        private float LandingPitch(StepStyle style)
        {
            return -_heelStrike * style.ArcEndTilt;
        }

        private float StancePitch(StepStyle style, float progress)
        {
            if (progress < _rollFraction)
                return Mathf.Lerp(LandingPitch(style), 0f, Smootherstep(progress / _rollFraction));
            if (progress <= 1f - _rollFraction)
                return 0f;
            float toeOff = (progress - (1f - _rollFraction)) / _rollFraction;
            return -_toeOff * toeOff * toeOff;
        }

        private Quaternion LimitAnkle(Leg leg, Quaternion footRotation)
        {
            float angle = KneeAngle(leg, footRotation);
            float limited = LimitedAngle(angle);
            return limited == angle ? footRotation : footRotation * Quaternion.AngleAxis(limited - angle, Vector3.right);
        }

        private float LimitedAngle(float angle)
        {
            return Mathf.Clamp(angle, NeutralAnkle - _dorsiflexion, NeutralAnkle + _plantarflexion);
        }

        private static float KneeAngle(Leg leg, Quaternion footRotation)
        {
            ReadOnlySpan<Vector3> positions = leg.PosePositions;
            int tip = positions.Length - 1;
            Vector3 toKnee = Quaternion.Inverse(footRotation) * (positions[tip - 1] - positions[tip]);
            float angle = Mathf.Atan2(toKnee.y, toKnee.z) * Mathf.Rad2Deg;
            return angle < -NeutralAnkle ? angle + FullTurn : angle;
        }
    }
}
