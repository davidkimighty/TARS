using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TARS.SoftBody
{
    internal struct SoftBodySpring
    {
        public int A;
        public int B;
        public float3 Direction;
        public float Bias;
        public float VelocityScale;
        public float ImpulseScale;
        public float Impulse;
        public float Damping;
        public float DampingImpulse;
    }

    internal struct SoftBodyCellLimit
    {
        public int A;
        public int B;
        public int C;
        public int D;
        public float3 GradientB;
        public float3 GradientC;
        public float3 GradientD;
        public float Bias;
        public float VelocityScale;
        public float ImpulseScale;
        public float Impulse;
    }

    [BurstCompile]
    internal struct SoftBodySolverJob : IJob
    {
        private const float MinLength = 1e-5f;
        private const float MinGradientSqr = 1e-12f;
        private const float MinInertia = 1e-9f;
        private const float MinWeight = 1e-4f;
        private const float LimitStepRatio = 0.25f;
        private const float LimitDampingRatio = 1f;
        private const int DampingIterations = 4;

        private struct Softness
        {
            public float BiasRate;
            public float VelocityScale;
            public float ImpulseScale;

            public Softness(float omega, float dampingRatio, float deltaTime)
            {
                float response = 2f * dampingRatio + deltaTime * omega;
                float stiffness = deltaTime * omega * response;
                BiasRate = omega / response;
                ImpulseScale = 1f / (1f + stiffness);
                VelocityScale = stiffness * ImpulseScale;
            }
        }

        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Slots;
        [ReadOnly] public NativeArray<SoftBodyLink> Links;
        [ReadOnly] public NativeArray<SoftBodyCell> Cells;
        [ReadOnly] public NativeArray<int> Bodies;
        [ReadOnly] public NativeArray<int> PreviousBodies;
        [ReadOnly] public NativeArray<float> StartLengths;
        public NativeArray<float3> Velocities;
        public NativeArray<SoftBodySpring> Springs;
        public NativeArray<SoftBodyCellLimit> CellLimits;
        public float3x3 Shape;
        public float3x3 PreviousShape;
        public float Blend;
        public float DeltaTime;
        public float Frequency;
        public float DampingRatio;
        public float AngularDamping;
        public float Stiffening;
        public float MinVolume;
        public int Iterations;

        public void Execute()
        {
            DampSpin();
            float weight = math.smoothstep(0f, 1f, Blend);
            int springCount = AddSprings(Bodies, Shape, weight, Blend < 1f, 0);
            springCount = AddSprings(PreviousBodies, PreviousShape, 1f - weight, false, springCount);
            int limitCount = AddCellLimits(Bodies, weight, 0);
            limitCount = AddCellLimits(PreviousBodies, 1f - weight, limitCount);
            for (int i = 0; i < DampingIterations; i++)
            {
                for (int j = 0; j < springCount; j++)
                    DampSpring(j);
            }
            for (int i = 0; i < Iterations; i++)
            {
                if ((i & 1) == 0)
                {
                    for (int j = 0; j < springCount; j++)
                        SolveSpring(j);
                }
                else
                {
                    for (int j = springCount - 1; j >= 0; j--)
                        SolveSpring(j);
                }
                for (int j = 0; j < limitCount; j++)
                    SolveCellLimit(j);
            }
        }

        private void DampSpin()
        {
            float3 center = float3.zero;
            for (int i = 0; i < Positions.Length; i++)
                center += Positions[i];
            center /= Positions.Length;
            float3 momentum = float3.zero;
            float3x3 inertia = float3x3.zero;
            for (int i = 0; i < Positions.Length; i++)
            {
                float3 offset = Positions[i] - center;
                momentum += math.cross(offset, Velocities[i]);
                inertia += math.lengthsq(offset) * float3x3.identity - new float3x3(offset * offset.x, offset * offset.y, offset * offset.z);
            }
            if (math.determinant(inertia) < MinInertia) return;
            float3 spin = math.mul(math.inverse(inertia), momentum) * (1f - math.exp(-AngularDamping * DeltaTime));
            for (int i = 0; i < Positions.Length; i++)
                Velocities[i] -= math.cross(spin, Positions[i] - center);
        }

        private int AddSprings(NativeArray<int> bodies, float3x3 shape, float weight, bool eased, int count)
        {
            if (weight < MinWeight)
                return count;
            float omega = 2f * math.PI * Frequency * math.sqrt(weight);
            float dampingRatio = DampingRatio * math.sqrt(weight);
            for (int i = 0; i < Links.Length; i++)
            {
                SoftBodyLink link = Links[i];
                int a = bodies[link.A];
                int b = bodies[link.B];
                float3 offset = Positions[b] - Positions[a];
                float distance = math.length(offset);
                float length = math.length(math.mul(shape, Slots[link.B] - Slots[link.A]));
                if (eased)
                    length = math.lerp(StartLengths[i], length, weight);
                float strain = distance / length - 1f;
                float stiffened = omega * math.sqrt(1f + Stiffening * strain * strain);
                Softness softness = new Softness(stiffened, 0f, DeltaTime);
                Springs[count] = new SoftBodySpring
                {
                    A = a,
                    B = b,
                    Direction = distance > MinLength ? offset / distance : math.up(),
                    Bias = softness.BiasRate * (distance - length),
                    VelocityScale = 0.5f * softness.VelocityScale,
                    ImpulseScale = softness.ImpulseScale,
                    Damping = 2f * dampingRatio * stiffened * DeltaTime
                };
                count++;
            }
            return count;
        }

        private int AddCellLimits(NativeArray<int> bodies, float weight, int count)
        {
            if (weight < MinWeight)
                return count;
            float omega = 2f * math.PI * LimitStepRatio / DeltaTime * math.sqrt(weight);
            Softness softness = new Softness(omega, LimitDampingRatio * math.sqrt(weight), DeltaTime);
            for (int i = 0; i < Cells.Length; i++)
            {
                SoftBodyCell cell = Cells[i];
                int bodyA = bodies[cell.A];
                int bodyB = bodies[cell.B];
                int bodyC = bodies[cell.C];
                int bodyD = bodies[cell.D];
                float3 origin = Positions[bodyA];
                float3 b = Positions[bodyB] - origin;
                float3 c = Positions[bodyC] - origin;
                float3 d = Positions[bodyD] - origin;
                float3 gradientB = math.cross(c, d) / 6f;
                float missing = math.dot(b, gradientB) - MinVolume * cell.Volume;
                if (missing >= 0f) continue;
                float3 gradientC = math.cross(d, b) / 6f;
                float3 gradientD = math.cross(b, c) / 6f;
                float gradientSqr = math.lengthsq(gradientB) + math.lengthsq(gradientC) + math.lengthsq(gradientD) + math.lengthsq(gradientB + gradientC + gradientD);
                if (gradientSqr < MinGradientSqr) continue;
                float scale = math.rsqrt(gradientSqr);
                CellLimits[count] = new SoftBodyCellLimit
                {
                    A = bodyA,
                    B = bodyB,
                    C = bodyC,
                    D = bodyD,
                    GradientB = gradientB * scale,
                    GradientC = gradientC * scale,
                    GradientD = gradientD * scale,
                    Bias = softness.BiasRate * math.max(missing * scale, -math.pow(cell.Volume, 1f / 3f)),
                    VelocityScale = softness.VelocityScale,
                    ImpulseScale = softness.ImpulseScale
                };
                count++;
            }
            return count;
        }

        private void DampSpring(int index)
        {
            SoftBodySpring spring = Springs[index];
            float3 velocityA = Velocities[spring.A];
            float3 velocityB = Velocities[spring.B];
            float speed = math.dot(spring.Direction, velocityB - velocityA);
            float impulse = -(0.5f * spring.Damping * speed + spring.DampingImpulse) / (1f + spring.Damping);
            float3 change = spring.Direction * impulse;
            Velocities[spring.A] = velocityA - change;
            Velocities[spring.B] = velocityB + change;
            spring.DampingImpulse += impulse;
            Springs[index] = spring;
        }

        private void SolveSpring(int index)
        {
            SoftBodySpring spring = Springs[index];
            float3 velocityA = Velocities[spring.A];
            float3 velocityB = Velocities[spring.B];
            float speed = math.dot(spring.Direction, velocityB - velocityA);
            float impulse = -spring.VelocityScale * (speed + spring.Bias) - spring.ImpulseScale * spring.Impulse;
            float3 change = spring.Direction * impulse;
            Velocities[spring.A] = velocityA - change;
            Velocities[spring.B] = velocityB + change;
            spring.Impulse += impulse;
            Springs[index] = spring;
        }

        private void SolveCellLimit(int index)
        {
            SoftBodyCellLimit limit = CellLimits[index];
            float3 velocityA = Velocities[limit.A];
            float speed = math.dot(limit.GradientB, Velocities[limit.B] - velocityA) + math.dot(limit.GradientC, Velocities[limit.C] - velocityA) + math.dot(limit.GradientD, Velocities[limit.D] - velocityA);
            float total = math.max(limit.Impulse - limit.VelocityScale * (speed + limit.Bias) - limit.ImpulseScale * limit.Impulse, 0f);
            float change = total - limit.Impulse;
            Velocities[limit.A] = velocityA - (limit.GradientB + limit.GradientC + limit.GradientD) * change;
            Velocities[limit.B] += limit.GradientB * change;
            Velocities[limit.C] += limit.GradientC * change;
            Velocities[limit.D] += limit.GradientD * change;
            limit.Impulse = total;
            CellLimits[index] = limit;
        }
    }
}
