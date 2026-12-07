using System;
using UnityEngine;

namespace TARS.ProceduralAnimation.Samples
{
    [DefaultExecutionOrder(-10)]
    public abstract class SampleBodyMotion : MonoBehaviour
    {
        [SerializeField] private LegRig _rig;

        private void Awake()
        {
            RestorePose();
        }

        private void OnEnable()
        {
            _rig.BeforeSolve += Pose;
        }

        private void OnDisable()
        {
            _rig.BeforeSolve -= Pose;
        }

        protected abstract void RestorePose();

        protected abstract void ApplyPose(LegRig rig, float deltaTime);

        protected void Output(LegRig rig, Transform moved, Vector3 restLocalPosition, Quaternion restLocalRotation, Vector3 offset, Quaternion turn)
        {
            Quaternion bodyRotation = rig.BodyRotation;
            PoseMoved(moved, restLocalPosition, restLocalRotation, bodyRotation, offset, turn);
            CorrectReach(moved, rig.States, rig.Legs, bodyRotation * Vector3.up);
        }

        protected static Vector3 RestOrigin(LegRig rig, Transform moved, Vector3 restLocalPosition)
        {
            return rig.ToBodyPoint(moved.parent != null ? moved.parent.TransformPoint(restLocalPosition) : restLocalPosition);
        }

        private static void PoseMoved(Transform moved, Vector3 restLocalPosition, Quaternion restLocalRotation, Quaternion bodyRotation, Vector3 offset, Quaternion turn)
        {
            Transform parent = moved.parent;
            Quaternion parentInBody = Quaternion.Inverse(bodyRotation) * (parent != null ? parent.rotation : Quaternion.identity);
            moved.localPosition = restLocalPosition + ToParentVector(parent, bodyRotation * offset);
            moved.localRotation = Quaternion.Inverse(parentInBody) * turn * parentInBody * restLocalRotation;
        }

        private static void CorrectReach(Transform moved, ReadOnlySpan<LegState> states, ReadOnlySpan<Leg> legs, Vector3 up)
        {
            float correction = 0f;
            for (int i = 0; i < legs.Length; i++)
            {
                if (states[i].IsSwinging || !legs[i].transform.IsChildOf(moved)) continue;
                float reach = states[i].MaxReach;
                Vector3 toAnkle = states[i].SupportAnkle - legs[i].Upper.position;
                float vertical = Vector3.Dot(toAnkle, up);
                float horizontalSqr = (toAnkle - up * vertical).sqrMagnitude;
                if (horizontalSqr >= reach * reach) continue;
                correction = Mathf.Min(correction, vertical + Mathf.Sqrt(reach * reach - horizontalSqr));
            }
            if (correction < 0f)
                moved.localPosition += ToParentVector(moved.parent, up * correction);
        }

        private static Vector3 ToParentVector(Transform parent, Vector3 worldVector)
        {
            return parent != null ? parent.InverseTransformVector(worldVector) : worldVector;
        }

        private void Pose(float deltaTime)
        {
            ApplyPose(_rig, deltaTime);
        }
    }
}
