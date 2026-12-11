using System;
using Unity.Mathematics;

namespace TARS.Ropes
{
    internal static class RopeLayout
    {
        private const int CurveSamples = 64;
        private const int SagIterations = 24;
        private const float SlackTolerance = 1e-3f;
        private const float MinChord = 1e-5f;
        private const float MaxAlignment = 0.9f;

        public static int CountFor(float length, float spacing)
        {
            return math.max(2, (int)math.round(length / spacing) + 1);
        }

        public static void FillRests(Span<float> rests, float length, float spacing)
        {
            for (int i = 1; i < rests.Length; i++)
                rests[i] = spacing;
            rests[0] = length - (rests.Length - 1) * spacing;
        }

        public static void FillLine(Span<float3> positions, ReadOnlySpan<float> rests, float3 start, float3 direction)
        {
            float travelled = 0f;
            positions[0] = start;
            for (int i = 1; i < positions.Length; i++)
            {
                travelled += rests[i - 1];
                positions[i] = start + direction * travelled;
            }
        }

        public static void FillSpan(Span<float3> positions, ReadOnlySpan<float> rests, float3 start, float3 end, float3 down)
        {
            float length = 0f;
            for (int i = 0; i < rests.Length; i++)
                length += rests[i];
            float chord = math.distance(start, end);
            if (length <= chord * (1f + SlackTolerance) && chord > MinChord)
            {
                FillLine(positions, rests, start, (end - start) / length);
                return;
            }
            if (chord <= MinChord || math.abs(math.dot(end - start, down)) > MaxAlignment * chord)
                down = math.normalize(down + math.normalize(math.cross(down, math.abs(down.y) < math.abs(down.x) ? math.up() : math.right())));
            float low = 0f;
            float high = length;
            for (int i = 0; i < SagIterations; i++)
            {
                float middle = 0.5f * (low + high);
                if (Measure(start, end, down, middle) < length)
                    low = middle;
                else
                    high = middle;
            }
            float sag = 0.5f * (low + high);
            float scale = Measure(start, end, down, sag) / length;
            float target = 0f;
            float travelled = 0f;
            float3 from = start;
            int sample = 1;
            positions[0] = start;
            for (int i = 1; i < positions.Length; i++)
            {
                target += rests[i - 1] * scale;
                float3 to = Curve(start, end, down, sag, (float)sample / CurveSamples);
                float piece = math.distance(from, to);
                while (travelled + piece < target && sample < CurveSamples)
                {
                    travelled += piece;
                    from = to;
                    sample++;
                    to = Curve(start, end, down, sag, (float)sample / CurveSamples);
                    piece = math.distance(from, to);
                }
                positions[i] = piece > MinChord ? math.lerp(from, to, math.saturate((target - travelled) / piece)) : to;
            }
        }

        private static float3 Curve(float3 start, float3 end, float3 down, float sag, float time)
        {
            return math.lerp(start, end, time) + down * (sag * 4f * time * (1f - time));
        }

        private static float Measure(float3 start, float3 end, float3 down, float sag)
        {
            float length = 0f;
            float3 from = start;
            for (int i = 1; i <= CurveSamples; i++)
            {
                float3 to = Curve(start, end, down, sag, (float)i / CurveSamples);
                length += math.distance(from, to);
                from = to;
            }
            return length;
        }
    }
}
