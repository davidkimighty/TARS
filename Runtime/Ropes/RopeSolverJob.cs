using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.Ropes
{
    internal enum RopeEnd
    {
        Free,
        Pin,
        Body
    }

    internal enum RopeShapeType
    {
        Sphere,
        Capsule,
        Box
    }

    internal struct RopeBody
    {
        public float3 Origin;
        public quaternion Start;
        public float3 Position;
        public quaternion Rotation;
        public float3 Velocity;
        public float3 AngularVelocity;
        public float3 Fall;
        public float3 InverseInertia;
        public quaternion InertiaRotation;
        public float InverseMass;
    }

    internal struct RopeShape
    {
        public RopeShapeType Type;
        public float3 Position;
        public quaternion Rotation;
        public float3 Size;
        public float3 Pivot;
        public float3 Velocity;
        public float3 AngularVelocity;
        public float Reach;
    }

    internal struct RopeContact
    {
        public float3 Point;
        public float3 Normal;
        public float3 Velocity;
        public bool Active;
    }

    internal struct RopeBlock
    {
        public float3 Normal;
        public float Gap;
        public float Hold;
    }

    internal struct RopeOutput
    {
        public float3 Min;
        public float3 Max;
        public float MaxSpeed;
        public float PeakTension;
        public float StartTension;
        public float EndTension;
        public int PeakSegment;
    }

    [BurstCompile]
    internal struct RopeSolverJob : IJob
    {
        private const float MinLength = 1e-6f;
        private const float MinPivot = 1e-6f;
        private const float Tolerance = 2e-3f;
        private const float LinearError = 0.02f;
        private const float UniformSpread = 0.05f;
        private const int MaxPasses = 3;
        private const int ChunkSize = 16;
        private const int MaskBits = 64;
        private const float DeepRatio = 0.5f;
        private const float MaxDepenetrationSpeed = 2f;

        public NativeArray<float3> Positions;
        public NativeArray<float3> Velocities;
        public NativeArray<float3> Previous;
        public NativeArray<float3> Normals;
        public NativeArray<float> Tensions;
        public NativeArray<float> Upper;
        public NativeArray<float> Rhs;
        public NativeArray<RopeBody> Bodies;
        public NativeArray<RopeShape> Shapes;
        [ReadOnly] public NativeArray<RopeSurface> Surfaces;
        [ReadOnly] public NativeArray<SpherecastCommand> Casts;
        [ReadOnly] public NativeArray<RaycastHit> Hits;
        [ReadOnly] public NativeArray<int> Slots;
        public NativeArray<RopeContact> Contacts;
        public NativeArray<RopeBlock> Blocks;
        public NativeArray<RopeOutput> Output;
        public NativeArray<float> RestLengths;
        public float3 Gravity;
        public float3 StartFrom;
        public float3 StartTo;
        public float3 EndFrom;
        public float3 EndTo;
        public float3 StartLocal;
        public float3 EndLocal;
        public RopeEnd StartMode;
        public RopeEnd EndMode;
        public int StartBody;
        public int EndBody;
        public int BodyCount;
        public int ShapeCount;
        public int SurfaceCount;
        public int CastStart;
        public int CastCount;
        public int Substeps;
        public float DeltaTime;
        public float Reeled;
        public float Radius;
        public float Margin;
        public float InverseMass;
        public float StretchCompliance;
        public float BendStiffness;
        public float BreakPoint;
        public float Drag;
        public float Friction;

        public void Execute()
        {
            int last = Positions.Length - 1;
            float step = DeltaTime / Substeps;
            float3 startVelocity = (StartTo - StartFrom) / DeltaTime;
            float3 endVelocity = (EndTo - EndFrom) / DeltaTime;
            float firstRest = RestLengths[0];
            float reach = 0f;
            float tether = 0f;
            for (int i = 0; i < last; i++)
            {
                Tensions[i] = 0f;
                reach += RestLengths[i];
            }
            float excess = math.max(0f, Overreach(reach - Reeled));
            float slack = LinearError * reach / last;
            ReadHits();
            if (ShapeCount == 0 && CastCount == 0)
            {
                for (int i = 0; i <= last; i++)
                    Blocks[i] = default;
            }
            for (int i = 0; i < Substeps; i++)
            {
                float progress = (i + 1f) / Substeps;
                float time = DeltaTime * progress;
                float pending = Reeled * (1f - progress);
                float give = 1f + excess * (1f - progress) / reach;
                RestLengths[0] = firstRest - pending;
                Predict(step, time);
                Advance(step);
                if (StartMode == RopeEnd.Pin)
                {
                    Positions[0] = math.lerp(StartFrom, StartTo, progress);
                    Velocities[0] = startVelocity;
                }
                if (EndMode == RopeEnd.Pin)
                {
                    Positions[last] = math.lerp(EndFrom, EndTo, progress);
                    Velocities[last] = endVelocity;
                }
                FollowBodies();
                tether += SolveTether(step, time, (reach - pending) * give);
                SolveStretch(step, time, give, slack);
            }
            Report(step, tether);
        }

        private static quaternion Turn(quaternion rotation, float3 angle)
        {
            return math.normalize(new quaternion(rotation.value + 0.5f * math.mul(new quaternion(new float4(angle, 0f)), rotation).value));
        }

        private static float3 Spin(in RopeBody body, float3 torque)
        {
            quaternion frame = math.mul(body.Rotation, body.InertiaRotation);
            return math.rotate(frame, body.InverseInertia * math.rotate(math.conjugate(frame), torque));
        }

        private static float3 Weigh(in RopeBody body, float3 arm, float3 direction)
        {
            return body.InverseMass * direction + math.cross(Spin(body, math.cross(arm, direction)), arm);
        }

        private static float Distance(in RopeShape shape, float3 point, out float3 normal)
        {
            float3 offset = point - shape.Position;
            if (shape.Type == RopeShapeType.Box)
            {
                float3 local = math.rotate(math.conjugate(shape.Rotation), offset);
                float3 side = math.select(new float3(-1f), new float3(1f), local >= 0f);
                float3 excess = math.abs(local) - shape.Size;
                float3 outside = math.max(excess, 0f);
                float outer = math.length(outside);
                if (outer > MinLength)
                {
                    normal = math.rotate(shape.Rotation, side * outside / outer);
                    return outer;
                }
                float3 axis = excess.x >= excess.y && excess.x >= excess.z ? math.right() : excess.y >= excess.z ? math.up() : math.forward();
                normal = math.rotate(shape.Rotation, side * axis);
                return math.cmax(excess);
            }
            if (shape.Type == RopeShapeType.Capsule)
            {
                float3 axis = math.rotate(shape.Rotation, math.up());
                offset -= axis * math.clamp(math.dot(offset, axis), -shape.Size.y, shape.Size.y);
            }
            float length = math.length(offset);
            normal = length > MinLength ? offset / length : math.up();
            return length - shape.Size.x;
        }

        private static void Place(ref RopeBody body, float time)
        {
            float3 angle = body.AngularVelocity * time;
            float size = math.length(angle);
            body.Position = body.Origin + body.Velocity * time;
            body.Rotation = size > MinLength ? math.mul(quaternion.AxisAngle(angle / size, size), body.Start) : body.Start;
        }

        private void ReadHits()
        {
            float castRadius = Radius * RopeCastJob.CastRadiusRatio;
            for (int i = CastStart; i < CastStart + CastCount; i++)
            {
                SpherecastCommand command = Casts[i];
                float3 origin = command.origin;
                float3 direction = command.direction;
                RopeContact contact = default;
                float nearest = float.MaxValue;
                for (int j = 0; j < RopeCastJob.MaxHits; j++)
                {
                    RaycastHit hit = Hits[i * RopeCastJob.MaxHits + j];
                    EntityId id = hit.colliderEntityId;
                    if (id == EntityId.None) break;
                    float distance = hit.distance;
                    int surface = Find(id);
                    if (distance >= nearest || surface < 0) continue;
                    float3 point = hit.point;
                    bool overlapping = distance <= 0f && math.all(point == 0f);
                    bool backed = Slots[i] % RopeState.ContactsPerParticle != 0;
                    if (overlapping && !backed) continue;
                    RopeSurface found = Surfaces[surface];
                    nearest = distance;
                    contact.Active = true;
                    contact.Point = overlapping ? origin + direction * (castRadius + Radius) : point;
                    contact.Normal = overlapping ? -direction : (float3)hit.normal;
                    contact.Velocity = found.Velocity + math.cross(found.AngularVelocity, contact.Point - found.Pivot);
                }
                Contacts[Slots[i]] = contact;
            }
        }

        private int Find(EntityId id)
        {
            for (int i = 0; i < SurfaceCount; i++)
            {
                if (Surfaces[i].Id == id)
                    return i;
            }
            return -1;
        }

        private void Predict(float step, float time)
        {
            for (int i = 0; i < BodyCount; i++)
            {
                RopeBody body = Bodies[i];
                Place(ref body, time);
                Bodies[i] = body;
            }
            float damping = math.max(0f, 1f - Drag * step);
            float3 fall = Gravity * step;
            for (int i = 0; i < Positions.Length; i++)
            {
                float3 velocity = (Velocities[i] + fall) * damping;
                Previous[i] = Positions[i];
                Velocities[i] = velocity;
                Positions[i] += velocity * step;
            }
        }

        private void FollowBodies()
        {
            if (StartMode == RopeEnd.Body)
            {
                RopeBody body = Bodies[StartBody];
                float3 arm = math.rotate(body.Rotation, StartLocal);
                Positions[0] = body.Position + arm;
                Velocities[0] = body.Velocity + math.cross(body.AngularVelocity, arm);
            }
            if (EndMode == RopeEnd.Body)
            {
                int last = Positions.Length - 1;
                RopeBody body = Bodies[EndBody];
                float3 arm = math.rotate(body.Rotation, EndLocal);
                Positions[last] = body.Position + arm;
                Velocities[last] = body.Velocity + math.cross(body.AngularVelocity, arm);
            }
        }

        private bool Tethered()
        {
            bool startHeld = StartMode == RopeEnd.Body;
            bool endHeld = EndMode == RopeEnd.Body;
            return StartMode != RopeEnd.Free && EndMode != RopeEnd.Free && (startHeld || endHeld) && !(startHeld && endHeld && StartBody == EndBody);
        }

        private float Overreach(float reach)
        {
            if (!Tethered())
                return 0f;
            float3 start = StartMode == RopeEnd.Body ? Bodies[StartBody].Origin + math.rotate(Bodies[StartBody].Start, StartLocal) : StartFrom;
            float3 end = EndMode == RopeEnd.Body ? Bodies[EndBody].Origin + math.rotate(Bodies[EndBody].Start, EndLocal) : EndFrom;
            return math.distance(start, end) - reach;
        }

        private float SolveTether(float step, float time, float reach)
        {
            int last = Positions.Length - 1;
            bool startHeld = StartMode == RopeEnd.Body;
            bool endHeld = EndMode == RopeEnd.Body;
            if (!Tethered())
                return 0f;
            float3 offset = Positions[last] - Positions[0];
            float length = math.length(offset);
            if (length <= reach)
                return 0f;
            float3 normal = offset / length;
            RopeBody startBody = startHeld ? Bodies[StartBody] : default;
            RopeBody endBody = endHeld ? Bodies[EndBody] : default;
            float3 startArm = math.rotate(startBody.Rotation, StartLocal);
            float3 endArm = math.rotate(endBody.Rotation, EndLocal);
            float weight = math.dot(normal, Weigh(startBody, startArm, normal) + Weigh(endBody, endArm, normal)) * time / step + StretchCompliance * last / (step * step);
            if (weight <= 0f)
                return 0f;
            float pull = (reach - length) / weight;
            if (startHeld)
                Push(StartBody, startArm, -normal * pull, step, time);
            if (endHeld)
                Push(EndBody, endArm, normal * pull, step, time);
            FollowBodies();
            return pull;
        }

        private void SolveStretch(float step, float time, float give, float slack)
        {
            bool colliding = ShapeCount > 0 || CastCount > 0;
            for (int pass = 0; pass < MaxPasses; pass++)
            {
                float error = Measure(give);
                if (pass > 0 && error < Tolerance) return;
                Relax(step, time);
                if (pass == 0 && BendStiffness > 0f)
                    SolveBend(step);
                float pushed = colliding ? Project(step, pass == 0 ? Friction : 0f) : 0f;
                if (StretchCompliance > 0f || pushed <= slack && error < LinearError) return;
            }
        }

        private float Measure(float give)
        {
            int last = Positions.Length - 1;
            float error = 0f;
            for (int i = 0; i < last; i++)
            {
                float3 offset = Positions[i + 1] - Positions[i];
                float length = math.length(offset);
                float rest = RestLengths[i] * give;
                Normals[i] = length > MinLength ? offset / length : i > 0 ? Normals[i - 1] : math.up();
                Rhs[i] = rest - length;
                error = math.max(error, math.abs(rest - length) / rest);
            }
            return error;
        }

        private void Relax(float step, float time)
        {
            int last = Positions.Length - 1;
            int first = StartMode == RopeEnd.Free ? 0 : 1;
            int end = EndMode == RopeEnd.Free ? last : last - 1;
            float softness = StretchCompliance / (step * step);
            float lead = (StartMode == RopeEnd.Body && EndMode == RopeEnd.Body && StartBody == EndBody ? 2f : 1f) * time / step;
            RopeBody startBody = StartMode == RopeEnd.Body ? Bodies[StartBody] : default;
            RopeBody endBody = EndMode == RopeEnd.Body ? Bodies[EndBody] : default;
            float3 startArm = math.rotate(startBody.Rotation, StartLocal);
            float3 endArm = math.rotate(endBody.Rotation, EndLocal);
            for (int i = 0; i < last; i++)
            {
                float3 normal = Normals[i];
                float3 near = i >= first ? Weigh(i, normal) : StartMode == RopeEnd.Body ? lead * Weigh(startBody, startArm, normal) : float3.zero;
                float3 far = i < end ? Weigh(i + 1, normal) : EndMode == RopeEnd.Body ? lead * Weigh(endBody, endArm, normal) : float3.zero;
                float lower = i > 0 ? -math.dot(Normals[i - 1], near) : 0f;
                float upper = i + 1 < last ? -math.dot(Normals[i + 1], far) : 0f;
                float pivot = math.dot(normal, near + far) + softness;
                if (i > 0)
                {
                    pivot -= lower * Upper[i - 1];
                    Rhs[i] -= lower * Rhs[i - 1];
                }
                float scale = pivot > MinPivot * InverseMass ? 1f / pivot : 0f;
                Upper[i] = upper * scale;
                Rhs[i] *= scale;
            }
            for (int i = last - 2; i >= 0; i--)
                Rhs[i] -= Upper[i] * Rhs[i + 1];
            for (int i = first; i <= end; i++)
            {
                float3 force = (i > 0 ? Normals[i - 1] * Rhs[i - 1] : float3.zero) - (i < last ? Normals[i] * Rhs[i] : float3.zero);
                RopeBlock block = Blocks[i];
                float push = math.dot(block.Normal, force);
                float3 shift = InverseMass * (force - block.Normal * (block.Hold * push));
                block.Hold = block.Gap + InverseMass * push < 0f ? 1f : 0f;
                Blocks[i] = block;
                Positions[i] += shift;
                Velocities[i] += shift / step;
            }
            if (StartMode == RopeEnd.Body)
                Push(StartBody, startArm, -Normals[0] * Rhs[0], step, time);
            if (EndMode == RopeEnd.Body)
                Push(EndBody, endArm, Normals[last - 1] * Rhs[last - 1], step, time);
            FollowBodies();
            for (int i = 0; i < last; i++)
                Tensions[i] += Rhs[i];
        }

        private float3 Weigh(int index, float3 direction)
        {
            RopeBlock block = Blocks[index];
            return InverseMass * (direction - block.Normal * (block.Hold * math.dot(block.Normal, direction)));
        }

        private void Push(int index, float3 arm, float3 push, float step, float time)
        {
            RopeBody body = Bodies[index];
            body.Velocity += body.InverseMass * push / step;
            body.AngularVelocity += Spin(body, math.cross(arm, push)) / step;
            Place(ref body, time);
            Bodies[index] = body;
        }

        private void SolveBend(float step)
        {
            int last = Positions.Length - 1;
            float softness = 1f / (BendStiffness * step * step);
            for (int i = 0; i + 2 <= last; i++)
            {
                float nearWeight = i > 0 || StartMode == RopeEnd.Free ? InverseMass : 0f;
                float farWeight = i + 2 < last || EndMode == RopeEnd.Free ? InverseMass : 0f;
                float3 offset = Positions[i + 2] - Positions[i];
                float length = math.length(offset);
                float error = length - RestLengths[i] - RestLengths[i + 1];
                if (error >= 0f || length < MinLength || nearWeight + farWeight <= 0f) continue;
                float3 push = offset / length * (-error / (nearWeight + farWeight + softness));
                Positions[i] -= nearWeight * push;
                Velocities[i] -= nearWeight * push / step;
                Positions[i + 2] += farWeight * push;
                Velocities[i + 2] += farWeight * push / step;
            }
        }

        private void Advance(float step)
        {
            for (int i = 0; i < ShapeCount; i++)
            {
                RopeShape shape = Shapes[i];
                shape.Position += (shape.Velocity + math.cross(shape.AngularVelocity, shape.Position - shape.Pivot)) * step;
                shape.Pivot += shape.Velocity * step;
                shape.Rotation = Turn(shape.Rotation, shape.AngularVelocity * step);
                Shapes[i] = shape;
            }
            if (CastCount == 0) return;
            for (int i = 0; i < Contacts.Length; i++)
            {
                RopeContact contact = Contacts[i];
                if (!contact.Active) continue;
                contact.Point += contact.Velocity * step;
                Contacts[i] = contact;
            }
        }

        private float Project(float step, float friction)
        {
            int count = Positions.Length;
            int first = StartMode == RopeEnd.Free ? 0 : 1;
            int end = EndMode == RopeEnd.Free ? count : count - 1;
            int masked = math.min(ShapeCount, MaskBits);
            float reach = Radius + Margin;
            float deepest = 0f;
            for (int chunk = first; chunk < end; chunk += ChunkSize)
            {
                int stop = math.min(chunk + ChunkSize, end);
                float3 min = Positions[chunk];
                float3 max = min;
                ulong mask = 0;
                for (int i = chunk + 1; i < stop; i++)
                {
                    min = math.min(min, Positions[i]);
                    max = math.max(max, Positions[i]);
                }
                for (int i = 0; i < masked; i++)
                {
                    RopeShape shape = Shapes[i];
                    float range = shape.Reach + reach + Radius;
                    if (math.distancesq(math.clamp(shape.Position, min, max), shape.Position) <= range * range)
                        mask |= 1UL << i;
                }
                for (int i = chunk; i < stop; i++)
                {
                    float3 position = Positions[i];
                    float3 velocity = Velocities[i];
                    float3 previous = Previous[i];
                    float3 block = float3.zero;
                    float gap = Margin;
                    for (ulong bits = mask; bits != 0; bits &= bits - 1)
                        deepest = math.max(deepest, Press(Shapes[math.tzcnt(bits)], ref position, ref velocity, previous, ref block, ref gap, step, friction));
                    for (int j = MaskBits; j < ShapeCount; j++)
                        deepest = math.max(deepest, Press(Shapes[j], ref position, ref velocity, previous, ref block, ref gap, step, friction));
                    for (int j = 0; j < RopeState.ContactsPerParticle && CastCount > 0; j++)
                    {
                        RopeContact contact = Contacts[i * RopeState.ContactsPerParticle + j];
                        if (!contact.Active) continue;
                        float depth = Radius - math.dot(position - contact.Point, contact.Normal);
                        if (depth <= -Margin) continue;
                        block += contact.Normal * (depth + Margin);
                        gap = math.min(gap, -depth);
                        if (depth <= 0f) continue;
                        Resolve(ref position, ref velocity, previous, contact.Normal, depth, contact.Velocity, step, friction);
                        deepest = math.max(deepest, depth);
                    }
                    Positions[i] = position;
                    Velocities[i] = velocity;
                    RopeBlock held = Blocks[i];
                    held.Normal = math.normalizesafe(block);
                    held.Gap = math.max(0f, gap);
                    Blocks[i] = held;
                }
            }
            if (StartMode != RopeEnd.Free)
                Blocks[1] = default;
            if (EndMode != RopeEnd.Free)
                Blocks[count - 2] = default;
            return deepest;
        }

        private float Press(in RopeShape shape, ref float3 position, ref float3 velocity, float3 previous, ref float3 block, ref float gap, float step, float friction)
        {
            float reach = shape.Reach + Radius + Margin;
            if (math.distancesq(position, shape.Position) > reach * reach)
                return 0f;
            float depth = Radius - Distance(shape, position, out float3 normal);
            if (depth <= -Margin)
                return 0f;
            float3 surfaceVelocity = shape.Velocity + math.cross(shape.AngularVelocity, position - shape.Pivot);
            if (depth > DeepRatio * Radius)
            {
                float3 carried = previous + surfaceVelocity * step;
                float before = Distance(shape, carried, out float3 entry);
                if (before > 0f && math.dot(entry, normal) < 0f)
                {
                    normal = entry;
                    depth = Radius - math.dot(position - carried, entry) - before;
                }
            }
            block += normal * (depth + Margin);
            gap = math.min(gap, -depth);
            if (depth <= 0f)
                return 0f;
            Resolve(ref position, ref velocity, previous, normal, depth, surfaceVelocity, step, friction);
            return depth;
        }

        private void Resolve(ref float3 position, ref float3 velocity, float3 previous, float3 normal, float depth, float3 surfaceVelocity, float step, float friction)
        {
            float approach = math.dot(velocity - surfaceVelocity, normal);
            position += normal * depth;
            velocity += normal * math.max(0f, math.min(approach + depth / step, MaxDepenetrationSpeed) - approach);
            float3 slide = position - previous - surfaceVelocity * step;
            slide -= normal * math.dot(slide, normal);
            float distance = math.length(slide);
            if (friction <= 0f || distance < MinLength) return;
            float3 grip = slide * math.min(1f, friction * depth / distance);
            position -= grip;
            velocity -= grip / step;
        }

        private void Report(float step, float tether)
        {
            int last = Positions.Length - 1;
            float scale = -1f / (Substeps * step * step);
            RopeOutput output = new RopeOutput { Min = Positions[0], Max = Positions[0], PeakSegment = 0, PeakTension = float.MinValue };
            for (int i = 0; i <= last; i++)
            {
                output.Min = math.min(output.Min, Positions[i]);
                output.Max = math.max(output.Max, Positions[i]);
                output.MaxSpeed = math.max(output.MaxSpeed, math.lengthsq(Velocities[i]));
            }
            output.MaxSpeed = math.sqrt(output.MaxSpeed);
            float lowest = float.MaxValue;
            for (int i = 0; i < last; i++)
            {
                float tension = (Tensions[i] + tether) * scale;
                Tensions[i] = tension;
                lowest = math.min(lowest, tension);
                if (tension <= output.PeakTension) continue;
                output.PeakTension = tension;
                output.PeakSegment = i;
            }
            if (output.PeakTension - lowest < UniformSpread * output.PeakTension)
                output.PeakSegment = math.clamp((int)(BreakPoint * last), 0, last - 1);
            output.StartTension = Tensions[0];
            output.EndTension = Tensions[last - 1];
            Output[0] = output;
        }
    }
}
