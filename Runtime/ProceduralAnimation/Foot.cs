using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public struct FootContext
    {
        public Leg Leg;
        public StepStyle Style;
        public Vector3 Position;
        public Quaternion Rotation;
        public float Alignment;
        public float RollWeight;
        public float Trailing;
    }

    public abstract class Foot : MonoBehaviour
    {
        public virtual bool Oriented => true;
        public virtual float Length => 0f;
        public virtual float Dorsiflexion => 0f;
        public virtual float Plantarflexion => 0f;

        public virtual void Plant(float reach)
        {
        }

        public virtual Vector3 Stance(in FootContext context, float progress, bool waiting)
        {
            return context.Position;
        }

        public virtual Vector3 Support(in FootContext context, bool lifted)
        {
            return context.Position;
        }

        public virtual Vector3 Give(in FootContext context, Vector3 hip, float reach, float share, Vector3 tip, out bool exhausted)
        {
            exhausted = false;
            return tip;
        }

        public virtual bool Flex(in FootContext context, out Vector3 tip)
        {
            tip = context.Position;
            return false;
        }

        public virtual void LiftOff(in FootContext context)
        {
        }

        public virtual Vector3 Landing(in FootContext context)
        {
            return context.Position;
        }

        public virtual void Swing(in FootContext context, float travel)
        {
        }

        public virtual bool TryRotate(Leg leg, Quaternion rotation, bool swinging, float progress, out Quaternion foot)
        {
            foot = rotation;
            return false;
        }
    }
}
