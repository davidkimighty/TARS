using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace TARS.SoftBody
{
    internal sealed class SoftBodyRoles : IDisposable
    {
        public NativeArray<float3> Slots;
        public NativeArray<SoftBodyLink> Links;
        public NativeArray<SoftBodyCell> Cells;
        public NativeArray<int> Bodies;
        public NativeArray<int> PreviousBodies;
        public NativeArray<float> StartLengths;

        private float _blendTime;

        public float Height { get; set; } = 1f;
        public float Squeeze { get; set; } = 1f;
        public float SqueezeAngle { get; set; }
        public float3x3 Shape => CreateShape(Height, Squeeze, SqueezeAngle);
        public float3x3 PreviousShape { get; private set; } = float3x3.identity;
        public float Blend { get; private set; } = 1f;
        public bool IsBlending => Blend < 1f;

        public SoftBodyRoles(SoftBodyShape shape, float scale)
        {
            Slots = new NativeArray<float3>(shape.Slots.Length, Allocator.Persistent);
            Links = new NativeArray<SoftBodyLink>(shape.Links.Length, Allocator.Persistent);
            SoftBodyCell[] cells = SoftBodyShapeBuilder.FindCells(shape.Slots, shape.Spacing);
            for (int i = 0; i < cells.Length; i++)
                cells[i].Volume *= scale * scale * scale;
            Cells = new NativeArray<SoftBodyCell>(cells, Allocator.Persistent);
            Bodies = new NativeArray<int>(Slots.Length, Allocator.Persistent);
            PreviousBodies = new NativeArray<int>(Slots.Length, Allocator.Persistent);
            StartLengths = new NativeArray<float>(Links.Length, Allocator.Persistent);
            for (int i = 0; i < Links.Length; i++)
            {
                SoftBodyLink link = shape.Links[i];
                link.Length *= scale;
                Links[i] = link;
            }
            for (int i = 0; i < Slots.Length; i++)
            {
                Slots[i] = (float3)shape.Slots[i] * scale;
                Bodies[i] = i;
                PreviousBodies[i] = i;
            }
        }

        public void Dispose()
        {
            Slots.Dispose();
            Links.Dispose();
            Cells.Dispose();
            Bodies.Dispose();
            PreviousBodies.Dispose();
            StartLengths.Dispose();
        }

        public static float3x3 CreateShape(float height, float squeeze, float angle)
        {
            float width = math.rsqrt(height);
            float3x3 turn = new float3x3(quaternion.RotateY(angle));
            float3x3 squeezed = math.mul(math.mul(turn, float3x3.Scale(squeeze, 1f, 1f / squeeze)), math.transpose(turn));
            return math.mul(float3x3.Scale(width, height, width), squeezed);
        }

        public void Advance(float deltaTime)
        {
            if (IsBlending)
                Blend = _blendTime > 0f ? Mathf.Min(Blend + deltaTime / _blendTime, 1f) : 1f;
        }

        public void Assign(NativeArray<int> bodies, NativeArray<float3> positions, float height, float blendTime)
        {
            PreviousShape = Shape;
            PreviousBodies.CopyFrom(Bodies);
            Bodies.CopyFrom(bodies);
            Height = height;
            Blend = 0f;
            _blendTime = blendTime;
            for (int i = 0; i < Links.Length; i++)
                StartLengths[i] = math.distance(positions[Bodies[Links[i].A]], positions[Bodies[Links[i].B]]);
        }
    }
}
