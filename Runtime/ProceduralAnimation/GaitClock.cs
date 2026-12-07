using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal sealed class GaitClock
    {
        private const float PhaseTolerance = 1e-3f;
        private const float MaxStanceLength = 1f;

        private GaitSettings _settings;
        private float _phase;
        private int _gait;
        private float _cycleDuration;
        private float _dutyFactor;
        private float _speedBlend;
        private float _rollWeight;
        private float _pendulumTime;
        private float _footfallInterval;
        private float _supportDuty;
        private float _legLength;
        private float _stanceReach;

        public float Phase => _phase;
        public int Gait => _gait;
        public float CycleDuration => _cycleDuration;
        public float DutyFactor => _dutyFactor;
        public float SpeedBlend => _speedBlend;
        public float RollWeight => _rollWeight;
        public float PendulumTime => _pendulumTime;
        public float FootfallInterval => _footfallInterval;
        public float LegLength => _legLength;

        public void Initialize(GaitSettings settings, ReadOnlySpan<Leg> legs, Span<LegState> states, float gravity)
        {
            _settings = settings;
            _phase = 0f;
            _gait = 0;
            _legLength = 0f;
            _stanceReach = 0f;
            for (int i = 0; i < states.Length; i++)
            {
                ref LegState state = ref states[i];
                state.PhaseOffset = settings.PhaseOffset(legs[i], 0);
                _legLength += state.HipHeight / states.Length;
                _stanceReach += Mathf.Max(state.HipHeight, state.ChainLength) / states.Length;
            }
            _footfallInterval = FootfallGap(states);
            _supportDuty = SupportDuty(states.Length);
            UpdateTiming(0f, gravity, 0f);
            for (int i = 0; i < states.Length; i++)
                Sync(ref states[i]);
        }

        public void UpdateTiming(float planarSpeed, float gravity, float stanceSpan)
        {
            _gait = _settings.SelectGait(_gait, planarSpeed, _legLength, gravity);
            float maxStance = MaxStanceLength * _stanceReach;
            if (stanceSpan > 0f)
                maxStance = Mathf.Min(maxStance, stanceSpan);
            GaitTiming timing = _settings.Evaluate(planarSpeed, _legLength, maxStance, _supportDuty, gravity);
            _pendulumTime = timing.PendulumTime;
            _cycleDuration = timing.CycleDuration;
            _speedBlend = timing.SpeedBlend;
            _dutyFactor = timing.DutyFactor;
            _rollWeight = timing.RollWeight;
        }

        public void Advance(float deltaTime, ReadOnlySpan<Leg> legs, Span<LegState> states)
        {
            if (HoldForStep(states)) return;
            _phase = Mathf.Repeat(_phase + deltaTime / _cycleDuration, 1f);
            if (_settings.ShiftPattern)
                ShiftPattern(deltaTime, legs, states);
        }

        public void Align(float phaseOffset)
        {
            _phase = Mathf.Repeat(-phaseOffset, 1f);
        }

        public void Sync(ref LegState state)
        {
            state.DutyFactor = _dutyFactor;
            state.PreviousLegPhase = LegPhase(state.PhaseOffset);
            state.WasInSwingWindow = state.PreviousLegPhase >= state.DutyFactor;
        }

        public float LegPhase(float phaseOffset)
        {
            return Mathf.Repeat(_phase + phaseOffset, 1f);
        }

        public float LandingLead(float dutyFactor)
        {
            return _settings.LandingLead(dutyFactor);
        }

        private float SupportDuty(int legCount)
        {
            int support = _settings.MinSupport;
            if (support <= 0 || legCount <= support) return 0f;
            float legsPerFootfall = legCount * _footfallInterval;
            return Mathf.Min(Mathf.Ceil(support / legsPerFootfall) * _footfallInterval + _settings.SupportMargin, _settings.MaxSupportDuty);
        }

        private static float FootfallGap(ReadOnlySpan<LegState> states)
        {
            float widest = 0f;
            for (int i = 0; i < states.Length; i++)
            {
                float next = 1f;
                for (int j = 0; j < states.Length; j++)
                {
                    float gap = Mathf.Repeat(states[j].PhaseOffset - states[i].PhaseOffset, 1f);
                    if (gap > PhaseTolerance && gap < 1f - PhaseTolerance)
                        next = Mathf.Min(next, gap);
                }
                widest = Mathf.Max(widest, next);
            }
            return widest;
        }

        private bool HoldForStep(ReadOnlySpan<LegState> states)
        {
            int waiting = -1;
            for (int i = 0; i < states.Length; i++)
            {
                if (states[i].IsSwinging) return false;
                if (waiting < 0 && states[i].PreviousLegPhase >= WaitPhase(states[i].DutyFactor))
                    waiting = i;
            }
            if (waiting < 0) return false;
            _phase = Mathf.Repeat(WaitPhase(states[waiting].DutyFactor) - states[waiting].PhaseOffset, 1f);
            return true;
        }

        private float WaitPhase(float dutyFactor)
        {
            return dutyFactor + _settings.WaitPoint * (1f - dutyFactor);
        }

        private void ShiftPattern(float deltaTime, ReadOnlySpan<Leg> legs, Span<LegState> states)
        {
            float step = _settings.PatternShiftRate * deltaTime / _cycleDuration;
            bool shifted = false;
            for (int i = 0; i < states.Length; i++)
            {
                ref LegState state = ref states[i];
                if (state.IsSwinging) continue;
                float shift = Mathf.Repeat(_settings.PhaseOffset(legs[i], _gait) - state.PhaseOffset + 0.5f, 1f) - 0.5f;
                if (Mathf.Abs(shift) <= PhaseTolerance) continue;
                state.PhaseOffset = Mathf.Repeat(state.PhaseOffset + Mathf.Clamp(shift, -step, step), 1f);
                shifted = true;
            }
            if (shifted)
                _footfallInterval = FootfallGap(states);
        }
    }
}
