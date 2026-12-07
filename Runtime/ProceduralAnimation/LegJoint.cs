using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    [Serializable]
    public struct LegJoint
    {
        [SerializeField] private Transform _bone;
        [SerializeField] private Vector2 _swing;
        [SerializeField] private Vector2 _side;

        public LegJoint(Transform bone, Vector2 swing, Vector2 side)
        {
            _bone = bone;
            _swing = swing;
            _side = side;
        }

        public Transform Bone => _bone;
        public Vector2 Swing => _swing;
        public Vector2 Side => _side;
        public float Fold => LegIK.FoldEnd(_swing);
    }
}
