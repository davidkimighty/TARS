using System;
using Unity.Collections;
using Unity.Mathematics;

namespace TARS.Ropes
{
    internal sealed class RopeState : IDisposable
    {
        public const int ContactsPerParticle = 2;
        public const int BodyCapacity = 2;

        private const int ShapeCapacity = 16;
        private const int SurfaceCapacity = 4;

        public readonly int Capacity;
        public NativeArray<float3> Positions;
        public NativeArray<float3> StepStart;
        public NativeArray<float3> Velocities;
        public NativeArray<float3> Previous;
        public NativeArray<float3> Normals;
        public NativeArray<float> RestLengths;
        public NativeArray<float> Tensions;
        public NativeArray<float> Upper;
        public NativeArray<float> Rhs;
        public NativeArray<RopeContact> Contacts;
        public NativeArray<RopeBlock> Blocks;
        public NativeArray<RopeBody> Bodies;
        public NativeArray<RopeShape> Shapes;
        public NativeArray<RopeSurface> Surfaces;
        public NativeArray<RopeOutput> Output;
        public int Head;
        public int Count;

        public int Last => Head + Count - 1;

        public float Length
        {
            get
            {
                float length = 0f;
                for (int i = Head; i < Last; i++)
                    length += RestLengths[i];
                return length;
            }
        }

        public RopeState(int capacity)
        {
            Capacity = capacity;
            Positions = new NativeArray<float3>(capacity, Allocator.Persistent);
            StepStart = new NativeArray<float3>(capacity, Allocator.Persistent);
            Velocities = new NativeArray<float3>(capacity, Allocator.Persistent);
            Previous = new NativeArray<float3>(capacity, Allocator.Persistent);
            Normals = new NativeArray<float3>(capacity, Allocator.Persistent);
            RestLengths = new NativeArray<float>(capacity, Allocator.Persistent);
            Tensions = new NativeArray<float>(capacity, Allocator.Persistent);
            Upper = new NativeArray<float>(capacity, Allocator.Persistent);
            Rhs = new NativeArray<float>(capacity, Allocator.Persistent);
            Contacts = new NativeArray<RopeContact>(capacity * ContactsPerParticle, Allocator.Persistent);
            Blocks = new NativeArray<RopeBlock>(capacity, Allocator.Persistent);
            Bodies = new NativeArray<RopeBody>(BodyCapacity, Allocator.Persistent);
            Shapes = new NativeArray<RopeShape>(ShapeCapacity, Allocator.Persistent);
            Surfaces = new NativeArray<RopeSurface>(SurfaceCapacity, Allocator.Persistent);
            Output = new NativeArray<RopeOutput>(1, Allocator.Persistent);
        }

        public void Dispose()
        {
            Positions.Dispose();
            StepStart.Dispose();
            Velocities.Dispose();
            Previous.Dispose();
            Normals.Dispose();
            RestLengths.Dispose();
            Tensions.Dispose();
            Upper.Dispose();
            Rhs.Dispose();
            Contacts.Dispose();
            Blocks.Dispose();
            Bodies.Dispose();
            Shapes.Dispose();
            Surfaces.Dispose();
            Output.Dispose();
        }

        public void AddShape(int index, in RopeShape shape)
        {
            Grow(ref Shapes, index);
            Shapes[index] = shape;
        }

        public void AddSurface(int index, in RopeSurface surface)
        {
            Grow(ref Surfaces, index);
            Surfaces[index] = surface;
        }

        public void ClearContacts()
        {
            for (int i = Head * ContactsPerParticle; i < (Head + Count) * ContactsPerParticle; i++)
                Contacts[i] = default;
            for (int i = Head; i <= Last; i++)
                Blocks[i] = default;
        }

        public void Rest()
        {
            for (int i = Head; i <= Last; i++)
            {
                Velocities[i] = float3.zero;
                StepStart[i] = Positions[i];
            }
        }

        private static void Grow<T>(ref NativeArray<T> buffer, int index) where T : struct
        {
            if (index < buffer.Length) return;
            NativeArray<T> grown = new NativeArray<T>(buffer.Length * 2, Allocator.Persistent);
            NativeArray<T>.Copy(buffer, grown, buffer.Length);
            buffer.Dispose();
            buffer = grown;
        }
    }
}
