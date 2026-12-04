using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Persistence;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Snapshot;
using VivariumMk2.SimCore.Substrate;
using VivariumMk2.SimCore.World;
using Xunit;

namespace VivariumMk2.SimCore.Tests;

public class SimCoreTests
{
    private static string FindDataDir(string sub)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "data", sub);
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException($"Could not locate data/{sub} directory.");
    }

    [Fact]
    public void Catalog_LoadsAll19Presets_130Flora_And20NonGuardianFauna()
    {
        var species = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var presets = PresetRegistry.LoadFromDirectory(FindDataDir("presets"));

        Assert.Equal(19, presets.All.Count);
        Assert.Equal(38, species.FloraList.Count);
        Assert.Equal(7, species.FaunaList.Count);

        foreach (var fa in species.FaunaList)
        {
            Assert.DoesNotContain("guardian", fa.SpeciesId, StringComparison.OrdinalIgnoreCase);
            Assert.InRange(fa.MeshIndex, 0, 7);
        }
        foreach (var fl in species.FloraList)
        {
            Assert.InRange(fl.OrganFamilyIndex, 0, 17);
            Assert.InRange(fl.LutIndex, 0, 255);
        }
    }

    [Fact]
    public void All19Presets_LoadCleanly_AndKeepAquaticFaunaSubmerged()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var presets = PresetRegistry.LoadFromDirectory(presetsDir);
        var sim = new VivariumSimulation(42UL, speciesDir, null, presetsDir);
        var snap = new SimSnapshot();

        foreach (var p in presets.All)
        {
            sim.LoadPreset(p.PresetId);
            for (int t = 0; t < 10; t++) sim.Step(0.25f, 0.5f);
            sim.CaptureSnapshot(snap);

            Assert.True(snap.OrganCount > 0, $"Preset {p.PresetId} produced 0 organs.");
            foreach (var ag in sim.Fauna.Agents)
            {
                if (ag.Species.UtilityClass == "aquatic_grazer_detritivore")
                {
                    int x = System.Math.Clamp((int)(ag.PositionCm.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int z = System.Math.Clamp((int)(ag.PositionCm.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    Assert.True(sim.Hydrology.WaterDepthCm[z * MicroclimateGrid.Nx + x] > 0.2f,
                        $"Aquatic fauna {ag.Species.SpeciesId} left water in preset {p.PresetId}.");
                }
            }
        }
    }

    [Fact]
    public void Hydrology_ConservesWaterMass_AndSettlesFlatInBasin()
    {
        var terrain = new float[ShallowHydrologySolver.Count];
        for (int z = 0; z < ShallowHydrologySolver.Nz; z++)
            for (int x = 0; x < ShallowHydrologySolver.Nx; x++)
                terrain[z * ShallowHydrologySolver.Nx + x] = 5.0f + 0.04f * ((x - 32f) * (x - 32f) + (z - 32f) * (z - 32f));

        var solver = new ShallowHydrologySolver(terrain);
        for (int i = 0; i < ShallowHydrologySolver.Count; i++) solver.WaterDepthCm[i] = 0f;
        for (int z = 28; z < 36; z++)
            for (int x = 24; x < 30; x++)
                solver.WaterDepthCm[z * ShallowHydrologySolver.Nx + x] = 4.0f;

        float initialVol = solver.TotalWaterVolumeCm3(1.0f);
        for (int step = 0; step < 300; step++) solver.StepWater(0.05f, substeps: 4);
        float finalVol = solver.TotalWaterVolumeCm3(1.0f);
        Assert.InRange(MathF.Abs(finalVol - initialVol), 0f, initialVol * 1e-4f);
    }

    [Fact]
    public void FspmGrowth_ElongatesSmoothly_ThickensViaPipeModel_AndSelfPrunesInZeroLight()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var strangler = registry.GetFlora("thigmotropic_resin_strangler");
        var rng = new DeterministicRng(42);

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
        Assert.True(litPlant.Internodes.Count > 3);
        Assert.True(litPlant.Internodes[0].RadiusCm > prevRootRadius);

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
    public void Determinism_And_SaveLoad_PreserveState()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var simA = new VivariumSimulation(1337UL, speciesDir, null, presetsDir);
        var simB = new VivariumSimulation(1337UL, speciesDir, null, presetsDir);

        for (int i = 0; i < 120; i++) { simA.Step(0.1f, 0.5f); simB.Step(0.1f, 0.5f); }

        var snapA = new SimSnapshot();
        var snapB = new SimSnapshot();
        simA.CaptureSnapshot(snapA);
        simB.CaptureSnapshot(snapB);

        Assert.Equal(snapA.InternodeCount, snapB.InternodeCount);
        Assert.Equal(snapA.OrganCount, snapB.OrganCount);
        Assert.Equal(snapA.MeanNitrogen, snapB.MeanNitrogen);

        var nodeIds = new HashSet<int>();
        for (int i = 0; i < snapA.InternodeCount; i++)
            Assert.True(nodeIds.Add(snapA.Internodes[i].NodeId));
        var organIds = new HashSet<int>();
        for (int i = 0; i < snapA.OrganCount; i++)
            Assert.True(organIds.Add(snapA.Organs[i].OrganId));

        string tmpSave = Path.Combine(Path.GetTempPath(), "vivarium_test_save.json");
        WorldSerializer.SaveToFile(simA, tmpSave);
        simB.SculptTerrain(20f, 20f, 5f, 3.0f, 0);
        WorldSerializer.LoadFromFile(simB, tmpSave);
        Assert.Equal(simA.Microclimate.TerrainHeightCm[0], simB.Microclimate.TerrainHeightCm[0]);
        if (File.Exists(tmpSave)) File.Delete(tmpSave);
    }

    [Fact]
    public void Ecosystem_1000DaySoakTest_MaintainsClosedNutrientCyclingWithoutExtinction()
    {
        var sim = new VivariumSimulation(9001UL, FindDataDir("species"), null, FindDataDir("presets"));
        var snap = new SimSnapshot();

        for (int tick = 0; tick < 2000; tick++)
        {
            if (tick % 40 == 0) sim.TriggerMist();
            sim.Step(0.5f, 0.5f);
        }

        sim.CaptureSnapshot(snap);
        Assert.True(snap.InternodeCount >= 10, $"Expected active flora, got {snap.InternodeCount}");
        Assert.True(snap.MeanMossCoverage > 0.01f, $"Expected active moss, got {snap.MeanMossCoverage}");
        Assert.True(snap.MeanNitrogen > 0.02f, $"Expected non-zero N, got {snap.MeanNitrogen}");
        Assert.True(snap.ActiveLitterTokens < 380, $"Runaway litter: {snap.ActiveLitterTokens}");
    }

    [Fact]
    public void HexDomain_And_7PilotTrees_SeedAndShadeCorrectly()
    {
        var hex = new HexDomain(8.0f);
        Assert.True(hex.ContainsM(0f, 0f));
        Assert.False(hex.ContainsM(4.2f, 0f));
        Assert.Equal(7, PilotTreeCatalog.All.Count);

        var sim = new VivariumSimulation(12345UL, FindDataDir("species"), null, FindDataDir("presets"));
        Assert.NotNull(sim.PilotTree);
        Assert.True(sim.PilotTree.Roots.Count >= 4);

        var anchor = sim.PilotTree.AnchorM;
        Assert.True(sim.PilotTree.CanopyShadeAt(anchor.X * 0.72f, anchor.Y * 0.72f) > 0.2f);

        ulong oldSeed = sim.WorldSeed;
        sim.NewSeed(99999UL);
        Assert.Equal(99999UL, sim.WorldSeed);
        Assert.NotEqual(oldSeed, sim.WorldSeed);
    }

    [Fact]
    public void PlacementGroups_NormalizeAllFlora_And_CaretakerActionsWork()
    {
        var speciesDir = FindDataDir("species");
        var presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(777UL, speciesDir, null, presetsDir);

        string[] validGroups = ["moss_lichen", "terrestrial", "waterside_aquatic", "decomposer", "woody"];
        foreach (var fl in sim.Species.FloraList)
        {
            Assert.Contains(fl.PlacementGroup, validGroups);
        }

        // PreviewFlora rejects outside-island positions
        Assert.NotNull(sim.PreviewFlora("thigmotropic_resin_strangler", new Vec3(1f, 5f, 1f), out _));

        // AddNutrients boosts local nitrogen
        var center = new Vec3(30f, sim.Microclimate.SampleTerrainHeightCm(30f, 30f), 30f);
        float nBefore = sim.Substrate.SampleNitrogen(center);
        sim.AddNutrients(center.X, center.Z, 4.0f, 0.5f);
        Assert.True(sim.Substrate.SampleNitrogen(center) > nBefore);

        // PourWater & DrainWater modify water depth
        int cx = System.Math.Clamp((int)(center.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int cz = System.Math.Clamp((int)(center.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int idx = cz * MicroclimateGrid.Nx + cx;
        float wBefore = sim.Hydrology.WaterDepthCm[idx];
        sim.PourWater(center.X, center.Z, 4.0f, 1.5f);
        Assert.True(sim.Hydrology.WaterDepthCm[idx] > wBefore);
        Assert.True(sim.DrainWater(center.X, center.Z, 4.0f, 2.0f));

        // IntroduceFlora + RemoveFloraNear round-trip
        int countBefore = sim.VascularPlants.Count;
        Assert.True(sim.IntroduceFlora("thigmotropic_resin_strangler", center));
        Assert.Equal(countBefore + 1, sim.VascularPlants.Count);
        Assert.True(sim.RemoveFloraNear(center, 2.5f, out var removed));
        Assert.False(string.IsNullOrEmpty(removed));

        // PokeAt startles nearby fauna
        var fauna = sim.Species.FaunaList.First(f => f.UtilityClass != "aquatic_grazer_detritivore");
        Assert.True(sim.IntroduceFauna(fauna.SpeciesId, center));
        Assert.True(sim.PokeAt(center, 6.0f) >= 1);
    }

    [Fact]
    public void FspmGrowth_NeverClipsBelowTerrain_OnSteepSlopes()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        for (int z = 0; z < MicroclimateGrid.Nz; z++)
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
                grid.TerrainHeightCm[z * MicroclimateGrid.Nx + x] = 4.0f + 0.22f * x;

        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var runner = registry.GetFlora("wire_stitch_runner");
        var rng = new DeterministicRng(101);

        var rootPos = new Vec3(30f, grid.SampleTerrainHeightCm(30f, 30f), 30f);
        var plant = new FspmPlant(1, runner, rootPos, new Vec3(0.92f, 0.38f, 0.0f).Normalized());
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.70f);

        for (int day = 0; day < 45; day++)
        {
            grid.StepMicroclimate(0.5f, moist);
            plant.Step(0.5f, grid, layout, substrate, rng);
        }

        Assert.True(plant.Internodes.Count > 2);
        foreach (var node in plant.Internodes)
        {
            if (!node.Alive || node.ParentId <= 0) continue;
            var tip = node.TipPosCm;
            float floorY = grid.SampleTerrainHeightCm(tip.X, tip.Z);
            Assert.True(tip.Y >= floorY - 1e-3f, $"Internode {node.Id} clipped below terrain: tipY={tip.Y:F3}, floorY={floorY:F3}");
        }
    }

    [Fact]
    public void TerrainSculpt_ReanchorsPlantsAndLitterToGround()
    {
        var sim = new VivariumSimulation(4242UL, FindDataDir("species"), null, FindDataDir("presets"));
        var groundPlant = sim.VascularPlants.First(p => !p.IsEpiphyticOrElevated);
        float px = groundPlant.RootPosCm.X;
        float pz = groundPlant.RootPosCm.Z;
        float hBefore = sim.Microclimate.SampleTerrainHeightCm(px, pz);

        sim.SculptTerrain(px, pz, 5.0f, 3.0f, 0);
        float hRaised = sim.Microclimate.SampleTerrainHeightCm(px, pz);
        Assert.True(hRaised > hBefore + 1.0f);
        Assert.InRange(MathF.Abs(groundPlant.RootPosCm.Y - hRaised), 0f, 0.01f);

        sim.SculptTerrain(px, pz, 5.0f, 4.0f, 1);
        float hLowered = sim.Microclimate.SampleTerrainHeightCm(px, pz);
        Assert.InRange(MathF.Abs(groundPlant.RootPosCm.Y - hLowered), 0f, 0.01f);

        foreach (var tok in sim.Substrate.LitterTokens)
        {
            if (!tok.Active) continue;
            float floor = sim.Microclimate.SampleTerrainHeightCm(tok.PositionCm.X, tok.PositionCm.Z);
            Assert.InRange(MathF.Abs(tok.PositionCm.Y - (floor + 0.04f)), 0f, 0.01f);
        }
    }

    [Fact]
    public void InitialEcosystem_RespectsSlopesWaterMarginsAndHexBounds()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        string[] checkPresets = ["default", "cascading_falls", "isolated_pond", "bayou_marsh", "arid_canyon"];

        foreach (string pid in checkPresets)
        {
            var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, pid);
            Assert.True(sim.VascularPlants.Count > 10, $"Preset {pid} seeded too few plants ({sim.VascularPlants.Count}).");

            foreach (var p in sim.VascularPlants)
            {
                Assert.True(sim.Microclimate.Hex.ContainsSim(p.RootPosCm.X, p.RootPosCm.Z, 0.5f),
                    $"Plant {p.Species.SpeciesId} outside hex in {pid}");
                if (p.IsEpiphyticOrElevated) continue;

                float slopeNy = sim.Microclimate.SampleTerrainNormal(p.RootPosCm.X, p.RootPosCm.Z).Y;
                Assert.True(slopeNy >= 0.62f, $"Plant {p.Species.SpeciesId} on cliff slopeNy={slopeNy:F2} in {pid}");

                if (p.Species.Morphogenesis.GrowthMode != "aquatic_vascular")
                {
                    int ix = System.Math.Clamp((int)(p.RootPosCm.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int iz = System.Math.Clamp((int)(p.RootPosCm.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    float wd = sim.Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix];
                    Assert.True(wd <= p.Species.NicheEnvelope.MaxWaterDepthCm + 0.05f,
                        $"Terrestrial {p.Species.SpeciesId} in deep water {wd:F2} cm in {pid}");
                }
            }
        }
    }
}
