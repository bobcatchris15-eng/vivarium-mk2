using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Snapshot;
using VivariumMk2.SimCore.Substrate;
using Xunit;

namespace VivariumMk2.SimCore.Tests;

public class SimCoreTests
{
    private static string FindSpeciesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "data", "species");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate data/species directory.");
    }

    [Fact]
    public void Hydrology_ConservesWaterMass_AndSettlesFlatInBasin()
    {
        var terrain = new float[ShallowHydrologySolver.Count];
        for (int z = 0; z < ShallowHydrologySolver.Nz; z++)
        {
            for (int x = 0; x < ShallowHydrologySolver.Nx; x++)
            {
                float dx = x - 32f;
                float dz = z - 32f;
                terrain[z * ShallowHydrologySolver.Nx + x] = 5.0f + 0.04f * (dx * dx + dz * dz);
            }
        }

        var solver = new ShallowHydrologySolver(terrain);
        // Pour a mound of water on one side of the basin
        for (int i = 0; i < ShallowHydrologySolver.Count; i++) solver.WaterDepthCm[i] = 0f;
        for (int z = 28; z < 36; z++)
            for (int x = 24; x < 30; x++)
                solver.WaterDepthCm[z * ShallowHydrologySolver.Nx + x] = 4.0f;

        float initialVol = solver.TotalWaterVolumeCm3(1.0f);
        for (int step = 0; step < 300; step++)
            solver.StepWater(0.05f, substeps: 4);

        float finalVol = solver.TotalWaterVolumeCm3(1.0f);
        Assert.InRange(MathF.Abs(finalVol - initialVol), 0f, initialVol * 1e-4f);

        // Verify water spread across basin center and settled near flat surface
        float hCenter = solver.BedHeightCm[32 * 64 + 32] + solver.WaterDepthCm[32 * 64 + 32];
        float hRight = solver.BedHeightCm[32 * 64 + 35] + solver.WaterDepthCm[32 * 64 + 35];
        Assert.True(solver.WaterDepthCm[32 * 64 + 35] > 0.1f);
        Assert.InRange(MathF.Abs(hCenter - hRight), 0f, 0.35f);
    }

    [Fact]
    public void FspmGrowth_ElongatesSmoothly_ThickensViaPipeModel_AndSelfPrunesInZeroLight()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindSpeciesDir());
        var strangler = registry.GetFlora("thigmotropic_resin_strangler");
        var rng = new DeterministicRng(42);

        // Plant 1: Normal overhead light -> grows & thickens
        var litPlant = new FspmPlant(1, strangler, new Vec3(30f, 10f, 30f), new Vec3(0.4f, 0.9f, 0.0f));
        grid.StepMicroclimate(0.1f, new float[ShallowHydrologySolver.Count]);

        float prevRootRadius = litPlant.Internodes[0].RadiusCm;
        float prevLen = litPlant.Internodes[0].LengthCm;
        for (int day = 0; day < 25; day++)
        {
            litPlant.Step(0.5f, grid, layout, substrate, rng);
            float curLen = litPlant.Internodes[0].LengthCm;
            Assert.True(curLen >= prevLen - 1e-5f);
            prevLen = curLen;
        }
        Assert.True(litPlant.Internodes.Count > 3, "Lit plant should branch and add internodes.");
        Assert.True(litPlant.Internodes[0].RadiusCm > prevRootRadius, "Pipe Model should thicken parent stem.");

        // Plant 2: Zero light -> buds self-prune
        Array.Clear(grid.ParLight);
        var darkPlant = new FspmPlant(2, strangler, new Vec3(30f, 10f, 30f), Vec3.Up);
        for (int step = 0; step < 20; step++)
        {
            Array.Clear(grid.ParLight);
            darkPlant.Step(0.5f, grid, layout, substrate, rng);
        }
        Assert.All(darkPlant.Buds, b => Assert.False(b.Active));
    }

    [Fact]
    public void Determinism_IdenticalSeedProducesBitIdenticalSnapshots()
    {
        string speciesDir = FindSpeciesDir();
        var simA = new VivariumSimulation(1337UL, speciesDir);
        var simB = new VivariumSimulation(1337UL, speciesDir);

        for (int i = 0; i < 200; i++)
        {
            simA.Step(0.1f, 0.5f);
            simB.Step(0.1f, 0.5f);
        }

        var snapA = new SimSnapshot();
        var snapB = new SimSnapshot();
        simA.CaptureSnapshot(snapA);
        simB.CaptureSnapshot(snapB);

        Assert.Equal(snapA.InternodeCount, snapB.InternodeCount);
        Assert.Equal(snapA.OrganCount, snapB.OrganCount);
        Assert.Equal(snapA.FaunaCount, snapB.FaunaCount);
        Assert.Equal(snapA.TotalWaterVolumeCm3, snapB.TotalWaterVolumeCm3);
        Assert.Equal(snapA.MeanNitrogen, snapB.MeanNitrogen);
        Assert.Equal(snapA.PhysarumTrail[5000], snapB.PhysarumTrail[5000]);

        // Verify global NodeId and OrganId uniqueness across all plants & colonies
        var nodeIds = new HashSet<int>();
        for (int i = 0; i < snapA.InternodeCount; i++)
            Assert.True(nodeIds.Add(snapA.Internodes[i].NodeId), $"Duplicate NodeId {snapA.Internodes[i].NodeId}");
        var organIds = new HashSet<int>();
        for (int i = 0; i < snapA.OrganCount; i++)
            Assert.True(organIds.Add(snapA.Organs[i].OrganId), $"Duplicate OrganId {snapA.Organs[i].OrganId}");
    }

    [Fact]
    public void Ecosystem_1000DaySoakTest_MaintainsClosedNutrientCyclingWithoutExtinction()
    {
        var sim = new VivariumSimulation(9001UL, FindSpeciesDir());
        var snap = new SimSnapshot();

        // 1,000 simulated days at 0.5 day/tick = 2,000 ticks
        for (int tick = 0; tick < 2000; tick++)
        {
            if (tick % 40 == 0) sim.TriggerMist();
            sim.Step(0.5f, 0.5f);
        }

        sim.CaptureSnapshot(snap);

        Assert.True(snap.InternodeCount >= 10, $"Expected active vascular flora, got {snap.InternodeCount}");
        Assert.True(snap.MeanMossCoverage > 0.01f, $"Expected active moss coverage, got {snap.MeanMossCoverage}");
        Assert.True(snap.MeanNitrogen > 0.02f, $"Expected non-zero dissolved N, got {snap.MeanNitrogen}");
        Assert.True(snap.ActiveLitterTokens < 380, $"Expected shredders to prevent runaway litter pileup, got {snap.ActiveLitterTokens}");
        Assert.True(snap.TotalLitterShredded > 0, "Expected Pebble-Back Shredders to process litter tokens.");
    }
}
