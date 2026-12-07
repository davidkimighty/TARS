using UnityEngine;

namespace TARS.Core
{
    public static class PhysicsSpring
    {
        public static float Acceleration(float error, float velocity, float frequency, float dampingRatio, float deltaTime)
        {
            Gains(frequency, dampingRatio, deltaTime, out float errorGain, out float velocityGain);
            return error * errorGain - velocity * velocityGain;
        }

        public static Vector3 Acceleration(Vector3 error, Vector3 velocity, float frequency, float dampingRatio, float deltaTime)
        {
            Gains(frequency, dampingRatio, deltaTime, out float errorGain, out float velocityGain);
            return error * errorGain - velocity * velocityGain;
        }

        private static void Gains(float frequency, float dampingRatio, float deltaTime, out float errorGain, out float velocityGain)
        {
            float omega = 2f * Mathf.PI * frequency;
            float stiffness = omega * omega;
            float damping = 2f * dampingRatio * omega;
            float scale = 1f / (1f + damping * deltaTime + stiffness * deltaTime * deltaTime);
            errorGain = stiffness * scale;
            velocityGain = (damping + stiffness * deltaTime) * scale;
        }
    }
}
