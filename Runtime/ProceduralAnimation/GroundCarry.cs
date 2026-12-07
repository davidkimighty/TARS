using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    internal static class GroundCarry
    {
        public static void Attach(ref LegState state, Collider surface)
        {
            state.Surface = surface;
            state.GroundBody = null;
            state.Ground = null;
            if (surface == null) return;
            state.GroundBody = surface.attachedRigidbody;
            if (surface.gameObject.isStatic) return;
            state.Ground = state.GroundBody != null ? state.GroundBody.transform : surface.transform;
            state.GroundPosition = state.Ground.InverseTransformPoint(state.FootPosition);
            state.GroundRotation = Quaternion.Inverse(state.Ground.rotation) * state.FootRotation;
        }

        public static void Carry(Span<LegState> states, MotionTracker motion)
        {
            Vector3 supportTravel = Vector3.zero;
            Vector3 supportSpin = Vector3.zero;
            Vector3 allTravel = Vector3.zero;
            Vector3 allSpin = Vector3.zero;
            int support = 0;
            bool carried = false;
            for (int i = 0; i < states.Length; i++)
            {
                ref LegState state = ref states[i];
                bool supporting = !state.IsSwinging && !state.IsFree;
                if (supporting)
                    support++;
                if (ReferenceEquals(state.Ground, null)) continue;
                if (state.Ground == null)
                {
                    state.Ground = null;
                    continue;
                }
                carried = true;
                Vector3 position = state.Ground.TransformPoint(state.GroundPosition);
                Quaternion rotation = state.Ground.rotation * state.GroundRotation;
                Vector3 moved;
                Vector3 spun;
                if (state.IsSwinging)
                {
                    moved = position - state.LiftOffPosition;
                    spun = MotionTracker.AngleVector(rotation * Quaternion.Inverse(state.LiftOffRotation));
                    state.LiftOffPosition = position;
                    state.LiftOffRotation = rotation;
                    state.LiftOffAnklePosition = position + rotation * state.LiftOffAnkleOffset;
                }
                else
                {
                    moved = position - state.FootPosition;
                    spun = MotionTracker.AngleVector(rotation * Quaternion.Inverse(state.FootRotation));
                    state.FootPosition = position;
                    state.FootRotation = rotation;
                }
                allTravel += moved;
                allSpin += spun;
                if (!supporting) continue;
                supportTravel += moved;
                supportSpin += spun;
            }
            if (!carried) return;
            Vector3 travel;
            Vector3 spin;
            if (support > 0)
            {
                travel = supportTravel / support;
                spin = supportSpin / support;
            }
            else
            {
                travel = allTravel / states.Length;
                spin = allSpin / states.Length;
            }
            motion.Carry(travel, spin);
            for (int i = 0; i < states.Length; i++)
            {
                if (states[i].IsSwinging)
                    states[i].Placement += travel;
            }
        }
    }
}
