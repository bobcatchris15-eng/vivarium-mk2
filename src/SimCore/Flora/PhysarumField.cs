using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Substrate;

namespace VivariumMk2.SimCore.Flora;

/// <summary>
/// Jeff Jones Physarum polycephalum agent-trail diffusion model on a 128x128 substrate grid.
/// Veins reinforce toward fresh litter/humus nutrient deposits and retract when depleted.
/// </summary>
public sealed class PhysarumField
{
    public const int Size = 128;
    public const int CellCount = Size * Size;

    public readonly float[] TrailMap = new float[CellCount];
    private readonly float[] _trailScratch = new float[CellCount];

    private struct Agent
    {
        public float X;
        public float Y;
        public float Angle;
    }

    private readonly Agent[] _agents;

    public PhysarumField(int agentCount, DeterministicRng rng)
    {
        _agents = new Agent[agentCount];
        for (int i = 0; i < agentCount; i++)
        {
            _agents[i] = new Agent
            {
                X = rng.Range(18f, Size - 18f),
                Y = rng.Range(18f, Size - 18f),
                Angle = rng.Range(0f, MathF.PI * 2f)
            };
        }
    }

    public void Step(float dtDays, SubstrateField substrate, float[] capillaryMoisture, DeterministicRng rng)
    {
        const float sensorAngle = 0.48f;
        const float sensorDist = 3.2f;
        const float turnSpeed = 0.55f;
        float stepSize = System.Math.Clamp(0.85f + dtDays * 2.5f, 0.75f, 1.5f);

        // 1. Move agents & deposit trail
        for (int i = 0; i < _agents.Length; i++)
        {
            var a = _agents[i];
            float fCenter = SampleAttraction(a.X + MathF.Cos(a.Angle) * sensorDist, a.Y + MathF.Sin(a.Angle) * sensorDist, substrate, capillaryMoisture);
            float fLeft = SampleAttraction(a.X + MathF.Cos(a.Angle + sensorAngle) * sensorDist, a.Y + MathF.Sin(a.Angle + sensorAngle) * sensorDist, substrate, capillaryMoisture);
            float fRight = SampleAttraction(a.X + MathF.Cos(a.Angle - sensorAngle) * sensorDist, a.Y + MathF.Sin(a.Angle - sensorAngle) * sensorDist, substrate, capillaryMoisture);

            if (fCenter > fLeft && fCenter > fRight)
            {
                // stay straight
            }
            else if (fCenter < fLeft && fCenter < fRight)
            {
                a.Angle += (rng.NextFloat() < 0.5f ? 1f : -1f) * turnSpeed;
            }
            else if (fLeft > fRight)
            {
                a.Angle += turnSpeed;
            }
            else if (fRight > fLeft)
            {
                a.Angle -= turnSpeed;
            }

            float nx = a.X + MathF.Cos(a.Angle) * stepSize;
            float ny = a.Y + MathF.Sin(a.Angle) * stepSize;

            if (nx < 2f || nx >= Size - 2f || ny < 2f || ny >= Size - 2f)
            {
                a.Angle += MathF.PI * 0.75f + rng.Range(-0.3f, 0.3f);
                nx = System.Math.Clamp(nx, 2f, Size - 3f);
                ny = System.Math.Clamp(ny, 2f, Size - 3f);
            }

            a.X = nx;
            a.Y = ny;
            _agents[i] = a;

            int idx = (int)ny * Size + (int)nx;
            TrailMap[idx] = System.Math.Clamp(TrailMap[idx] + 0.35f, 0f, 1f);
        }

        // 2. 3x3 Diffusion + evaporation
        float decay = System.Math.Clamp(0.92f - dtDays * 0.08f, 0.78f, 0.95f);
        for (int y = 1; y < Size - 1; y++)
        {
            for (int x = 1; x < Size - 1; x++)
            {
                int idx = y * Size + x;
                float sum = TrailMap[idx] * 2f
                          + TrailMap[idx - 1] + TrailMap[idx + 1]
                          + TrailMap[idx - Size] + TrailMap[idx + Size];
                _trailScratch[idx] = System.Math.Clamp((sum / 6.0f) * decay, 0f, 1f);
            }
        }
        Array.Copy(_trailScratch, TrailMap, CellCount);
    }

    private float SampleAttraction(float x, float y, SubstrateField substrate, float[] capillaryMoisture)
    {
        int ix = System.Math.Clamp((int)x, 0, Size - 1);
        int iy = System.Math.Clamp((int)y, 0, Size - 1);
        int sx = ix * MicroclimateGrid.Nx / Size;
        int sz = iy * MicroclimateGrid.Nz / Size;
        int sIdx = sz * MicroclimateGrid.Nx + sx;

        float food = substrate.CoarseLitter[sIdx] * 0.9f + substrate.FaecalHumus[sIdx] * 0.45f;
        float moist = capillaryMoisture[sIdx];
        return TrailMap[iy * Size + ix] * 0.65f + food * moist * 0.85f;
    }
}
