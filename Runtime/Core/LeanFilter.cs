using UnityEngine;

namespace TARS.Core
{
    public class LeanFilter
    {
        private const float MinGravity = 1e-3f;

        private Vector3 _value;

        public Vector3 Value => _value;

        public void Update(Vector3 traction, Vector3 up, float weight, float gain, float maxAngle, float time, float deltaTime)
        {
            Vector3 target = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(traction, up) / Mathf.Max(weight, MinGravity) * gain, Mathf.Tan(maxAngle * Mathf.Deg2Rad));
            _value = Vector3.Lerp(_value, target, 1f - Mathf.Exp(-deltaTime / time));
        }

        public void Reset()
        {
            _value = Vector3.zero;
        }
    }
}
