using System;
using UnityEngine;

namespace TARS.Ropes
{
    [Serializable]
    public struct RopeAnchor
    {
        public Transform Target;
        public Rigidbody Body;
        public Vector3 Point;

        public bool IsSet => Body != null || Target != null;

        public RopeAnchor(Transform target, Vector3 point)
        {
            Target = target;
            Body = null;
            Point = point;
        }

        public RopeAnchor(Rigidbody body, Vector3 point)
        {
            Target = null;
            Body = body;
            Point = point;
        }

        internal RopeEnd Resolve(out Vector3 point)
        {
            if (Body != null)
            {
                point = Body.position + Body.rotation * Vector3.Scale(Point, Body.transform.lossyScale);
                return Body.isKinematic ? RopeEnd.Pin : RopeEnd.Body;
            }
            if (Target != null)
            {
                point = Target.TransformPoint(Point);
                return RopeEnd.Pin;
            }
            point = default;
            return RopeEnd.Free;
        }

        internal bool TryGetViewPoint(out Vector3 point)
        {
            Transform frame = Body != null ? Body.transform : Target;
            point = frame != null ? frame.TransformPoint(Point) : default;
            return frame != null;
        }
    }
}
