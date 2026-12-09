using System;
using UnityEngine;

namespace TARS.Limbs
{
    [Serializable]
    public struct LimbMuscle
    {
        [Min(0f)] public float Frequency;
        [Range(0f, 2f)] public float DampingRatio;
        [Min(0f)] public float MaxAcceleration;
        [Range(0f, 1f)] public float LimpTone;

        public bool IsActive => Frequency > 0f;
    }
}
