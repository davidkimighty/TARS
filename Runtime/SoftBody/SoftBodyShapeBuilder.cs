using System;
using System.Collections.Generic;
using UnityEngine;

namespace TARS.SoftBody
{
    internal static class SoftBodyShapeBuilder
    {
        private const int SampleCount = 8192;
        private const int RelaxIterations = 96;
        private const int RigidMotions = 6;
        private const float CellRange = 1.5f;
        private const float MinCellVolume = 0.05f;
        private const double SequenceRoot = 1.2207440846057596;

        public static Vector3[] PlaceSlots(int count, Vector3 size)
        {
            Vector3[] samples = SampleEllipsoid(size * 0.5f);
            Vector3[] slots = new Vector3[count];
            Array.Copy(samples, slots, count);
            Vector3[] sums = new Vector3[count];
            int[] counts = new int[count];
            for (int i = 0; i < RelaxIterations; i++)
                Relax(samples, slots, sums, counts);
            Vector3 center = Vector3.zero;
            for (int i = 0; i < count; i++)
                center += slots[i];
            center /= count;
            for (int i = 0; i < count; i++)
                slots[i] -= center;
            return slots;
        }

        public static void FitHeight(Vector3[] slots, float height, float radiusScale)
        {
            float top = float.MinValue;
            float bottom = float.MaxValue;
            for (int i = 0; i < slots.Length; i++)
            {
                top = Mathf.Max(top, slots[i].y);
                bottom = Mathf.Min(bottom, slots[i].y);
            }
            float scale = height / (top - bottom + 2f * radiusScale * MeasureSpacing(slots));
            for (int i = 0; i < slots.Length; i++)
                slots[i] *= scale;
        }

        public static float MeasureSpacing(ReadOnlySpan<Vector3> slots)
        {
            float total = 0f;
            for (int i = 0; i < slots.Length; i++)
            {
                float nearestSqr = float.MaxValue;
                for (int j = 0; j < slots.Length; j++)
                {
                    if (j != i)
                        nearestSqr = Mathf.Min(nearestSqr, (slots[j] - slots[i]).sqrMagnitude);
                }
                total += Mathf.Sqrt(nearestSqr);
            }
            return total / slots.Length;
        }

        public static SoftBodyLink[] Connect(ReadOnlySpan<Vector3> slots, float range)
        {
            List<SoftBodyLink> links = new List<SoftBodyLink>();
            for (int i = 0; i < slots.Length; i++)
            {
                for (int j = i + 1; j < slots.Length; j++)
                {
                    float length = Vector3.Distance(slots[i], slots[j]);
                    if (length <= range)
                        links.Add(new SoftBodyLink { A = i, B = j, Length = length });
                }
            }
            return links.ToArray();
        }

        public static SoftBodyCell[] FindCells(ReadOnlySpan<Vector3> slots, float spacing)
        {
            float range = spacing * CellRange;
            float minVolume = spacing * spacing * spacing * MinCellVolume;
            List<SoftBodyCell> cells = new List<SoftBodyCell>();
            for (int a = 0; a < slots.Length; a++)
            {
                for (int b = a + 1; b < slots.Length; b++)
                {
                    if (!IsNear(slots, a, b, range)) continue;
                    for (int c = b + 1; c < slots.Length; c++)
                    {
                        if (!IsNear(slots, a, c, range) || !IsNear(slots, b, c, range)) continue;
                        for (int d = c + 1; d < slots.Length; d++)
                        {
                            if (!IsNear(slots, a, d, range) || !IsNear(slots, b, d, range) || !IsNear(slots, c, d, range)) continue;
                            float volume = Vector3.Dot(slots[b] - slots[a], Vector3.Cross(slots[c] - slots[a], slots[d] - slots[a])) / 6f;
                            if (Mathf.Abs(volume) < minVolume) continue;
                            bool flipped = volume < 0f;
                            cells.Add(new SoftBodyCell { A = a, B = b, C = flipped ? d : c, D = flipped ? c : d, Volume = Mathf.Abs(volume) });
                        }
                    }
                }
            }
            return cells.ToArray();
        }

        public static SoftBodyShapeError Validate(int slotCount, ReadOnlySpan<SoftBodyLink> links)
        {
            if (!IsConnected(slotCount, links))
                return SoftBodyShapeError.Disconnected;
            return links.Length < 3 * slotCount - RigidMotions ? SoftBodyShapeError.TooFewLinks : SoftBodyShapeError.None;
        }

        private static bool IsNear(ReadOnlySpan<Vector3> slots, int a, int b, float range)
        {
            return (slots[b] - slots[a]).sqrMagnitude <= range * range;
        }

        private static Vector3[] SampleEllipsoid(Vector3 extents)
        {
            Vector3[] samples = new Vector3[SampleCount];
            int found = 0;
            for (int i = 1; found < SampleCount; i++)
            {
                Vector3 point = new Vector3(Sequence(i, 1), Sequence(i, 2), Sequence(i, 3));
                if (point.sqrMagnitude > 1f) continue;
                samples[found] = Vector3.Scale(point, extents);
                found++;
            }
            return samples;
        }

        private static float Sequence(int index, int dimension)
        {
            double value = 0.5 + index / Math.Pow(SequenceRoot, dimension);
            return (float)((value - Math.Floor(value)) * 2.0 - 1.0);
        }

        private static void Relax(Vector3[] samples, Vector3[] slots, Vector3[] sums, int[] counts)
        {
            Array.Clear(sums, 0, sums.Length);
            Array.Clear(counts, 0, counts.Length);
            for (int i = 0; i < samples.Length; i++)
            {
                int nearest = FindNearest(slots, samples[i]);
                sums[nearest] += samples[i];
                counts[nearest]++;
            }
            for (int i = 0; i < slots.Length; i++)
            {
                if (counts[i] > 0)
                    slots[i] = sums[i] / counts[i];
            }
        }

        private static int FindNearest(Vector3[] slots, Vector3 point)
        {
            int nearest = 0;
            float nearestSqr = float.MaxValue;
            for (int i = 0; i < slots.Length; i++)
            {
                float distanceSqr = (slots[i] - point).sqrMagnitude;
                if (distanceSqr >= nearestSqr) continue;
                nearestSqr = distanceSqr;
                nearest = i;
            }
            return nearest;
        }

        private static bool IsConnected(int slotCount, ReadOnlySpan<SoftBodyLink> links)
        {
            int[] groups = new int[slotCount];
            for (int i = 0; i < slotCount; i++)
                groups[i] = i;
            int groupCount = slotCount;
            for (int i = 0; i < links.Length; i++)
            {
                int a = FindGroup(groups, links[i].A);
                int b = FindGroup(groups, links[i].B);
                if (a == b) continue;
                groups[a] = b;
                groupCount--;
            }
            return groupCount == 1;
        }

        private static int FindGroup(int[] groups, int index)
        {
            while (groups[index] != index)
                index = groups[index];
            return index;
        }
    }
}
