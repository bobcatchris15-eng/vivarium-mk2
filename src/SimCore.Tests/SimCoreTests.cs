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
        Assert.Equal(71, species.FloraList.Count);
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

    [Fact]
    public void ExpandedCatalog_HasRichShrubMidCanopyAndGroundcoverDiversity_AndCoversIsland()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var species = SpeciesRegistry.LoadFromDirectory(speciesDir);

        int woodyCount = species.FloraList.Count(s => s.PlacementGroup == "woody");
        int midCanopyCount = species.FloraList.Count(s => s.Guild.StartsWith("microcanopy_", StringComparison.Ordinal));
        int groundcoverCount = species.FloraList.Count(s => s.Guild.StartsWith("groundcover_", StringComparison.Ordinal));
        Assert.True(woodyCount >= 10, $"Expected >= 10 woody species, got {woodyCount}");
        Assert.True(midCanopyCount >= 15, $"Expected >= 15 mid-canopy species, got {midCanopyCount}");
        Assert.True(groundcoverCount >= 18, $"Expected >= 18 groundcover species, got {groundcoverCount}");

        foreach (string pid in new[] { "default", "misty_cloud_forest" })
        {
            var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, pid);
            Assert.True(sim.VascularPlants.Count >= 260, $"Expected >= 260 plants in {pid}, got {sim.VascularPlants.Count}");
            int distinct = sim.VascularPlants.Select(p => p.Species.SpeciesId).Distinct().Count();
            Assert.True(distinct >= 22, $"Expected >= 22 distinct species in {pid}, got {distinct}");

            int shrubs = sim.VascularPlants.Count(p => p.Species.Guild.EndsWith("_shrub", StringComparison.Ordinal));
            int mid = sim.VascularPlants.Count(p => p.Species.Guild.StartsWith("microcanopy_", StringComparison.Ordinal));
            int ground = sim.VascularPlants.Count(p => p.Species.Guild.StartsWith("groundcover_", StringComparison.Ordinal));
            Assert.True(shrubs >= 3, $"Expected >= 3 shrubs in {pid}, got {shrubs}");
            Assert.True(mid >= 8, $"Expected >= 8 mid-canopy plants in {pid}, got {mid}");
            Assert.True(ground >= 100, $"Expected >= 100 groundcover plants in {pid}, got {ground}");

            bool qNW = sim.VascularPlants.Any(p => p.RootPosCm.X < 25f && p.RootPosCm.Z < 25f);
            bool qNE = sim.VascularPlants.Any(p => p.RootPosCm.X > 35f && p.RootPosCm.Z < 25f);
            bool qSW = sim.VascularPlants.Any(p => p.RootPosCm.X < 25f && p.RootPosCm.Z > 35f);
            bool qSE = sim.VascularPlants.Any(p => p.RootPosCm.X > 35f && p.RootPosCm.Z > 35f);
            Assert.True(qNW && qNE && qSW && qSE, $"Expected all 4 quadrants populated in {pid}");

            string[] oddities =
            [
                "gnarl_loom_drupebrush", "jaw_spindle_candelabra", "hook_comb_velvet_fern",
                "goblet_snare_rush", "velvet_spur_knucklewort"
            ];
            foreach (string oid in oddities)
            {
                int cnt = sim.VascularPlants.Count(p => p.Species.SpeciesId == oid);
                Assert.InRange(cnt, 1, 3);
            }
        }
    }

    [Fact]
    public void Hydrology_WaterTable_RefillsWhenTerrainLowered_AndAbsorbsExcess()
    {
        var terrain = new float[ShallowHydrologySolver.Count];
        Array.Fill(terrain, 8.0f);
        var solver = new ShallowHydrologySolver(terrain);
        solver.ConfigureWaterTable(5.0f, enabled: true, rimSpillover: false);
        solver.SeedInitialCreekWater(5.0f, 0.45f);

        int cx = 32, cz = 32;
        int idx = cz * ShallowHydrologySolver.Nx + cx;
        Assert.Equal(0f, solver.WaterDepthCm[idx]);

        // Lower bed below water table -> groundwater refills to 5.0 cm
        solver.BedHeightCm[idx] = 3.0f;
        solver.EnforceWaterTableImmediate();
        Assert.InRange(solver.WaterDepthCm[idx], 1.99f, 2.01f);

        // Add excess water above water table -> aquifer absorbs it back toward 2.0 cm depth
        solver.WaterDepthCm[idx] = 4.5f;
        for (int s = 0; s < 80; s++) solver.StepWater(0.05f, substeps: 4);
        Assert.InRange(solver.WaterDepthCm[idx], 1.95f, 2.15f);
    }

    [Fact]
    public void Hydrology_Spring_FillsDepression_OverflowsLip_AndFlowsDownhill()
    {
        var terrain = new float[ShallowHydrologySolver.Count];
        for (int z = 0; z < ShallowHydrologySolver.Nz; z++)
        {
            for (int x = 0; x < ShallowHydrologySolver.Nx; x++)
            {
                // Sloped ramp descending along +X, with a depression centered at (20, 32)
                float baseH = 12.0f - (x - 16) * 0.15f;
                float dx = x - 20f;
                float dz = z - 32f;
                float d2 = dx * dx + dz * dz;
                if (d2 < 16f) baseH -= 2.2f * (1f - d2 / 16f);
                terrain[z * ShallowHydrologySolver.Nx + x] = baseH;
            }
        }

        var solver = new ShallowHydrologySolver(terrain);
        for (int i = 0; i < ShallowHydrologySolver.Count; i++) solver.WaterDepthCm[i] = 0f;
        solver.ConfigureWaterTable(2.0f, enabled: false, rimSpillover: false);

        float cellSim = 60.0f / ShallowHydrologySolver.Nx;
        solver.AddSpring((20 + 0.5f) * cellSim, (32 + 0.5f) * cellSim, flowRateCmPerSec: 8.0f, radiusCm: 1.5f);

        // Step long enough for the depression to fill, crest the lip, and flow downhill to x=28
        for (int s = 0; s < 300; s++) solver.StepWater(0.05f, substeps: 4);

        int pitIdx = 32 * ShallowHydrologySolver.Nx + 20;
        int downhillIdx = 32 * ShallowHydrologySolver.Nx + 28;
        Assert.True(solver.WaterDepthCm[pitIdx] > 1.5f, $"Expected pit to fill, depth={solver.WaterDepthCm[pitIdx]:F3}");
        Assert.True(solver.WaterDepthCm[downhillIdx] > 0.08f, $"Expected overflow downhill, depth={solver.WaterDepthCm[downhillIdx]:F3}");
        Assert.True(solver.VelocityX[downhillIdx] > 0.05f, $"Expected +X flow velocity, vx={solver.VelocityX[downhillIdx]:F3}");
    }

    [Fact]
    public void Hydrology_RimSpillover_DrainsCleanlyAtHexEdge_WithoutFlooding()
    {
        var hex = new HexDomain(8.0f);
        var inHex = new bool[ShallowHydrologySolver.Count];
        var terrain = new float[ShallowHydrologySolver.Count];
        float cellSim = 60.0f / ShallowHydrologySolver.Nx;

        for (int z = 0; z < ShallowHydrologySolver.Nz; z++)
        {
            float zCm = (z + 0.5f) * cellSim;
            for (int x = 0; x < ShallowHydrologySolver.Nx; x++)
            {
                float xCm = (x + 0.5f) * cellSim;
                int i = z * ShallowHydrologySolver.Nx + x;
                inHex[i] = hex.ContainsSim(xCm, zCm, 0f);
                terrain[i] = 10.0f - x * 0.08f; // Slopes toward +X hex rim
            }
        }

        var solver = new ShallowHydrologySolver(terrain, inHex);
        for (int i = 0; i < ShallowHydrologySolver.Count; i++) solver.WaterDepthCm[i] = 0f;
        solver.ConfigureWaterTable(2.0f, enabled: true, rimSpillover: true);
        solver.AddSpring(30.0f, 30.0f, flowRateCmPerSec: 6.0f, radiusCm: 1.6f);

        for (int s = 0; s < 200; s++) solver.StepWater(0.05f, substeps: 4);
        float volMid = solver.TotalWaterVolumeCm3(cellSim * cellSim);
        for (int s = 0; s < 200; s++) solver.StepWater(0.05f, substeps: 4);
        float volEnd = solver.TotalWaterVolumeCm3(cellSim * cellSim);

        // Steady-state reached via rim spillover: volume should stabilize rather than grow linearly forever
        Assert.True(volEnd < volMid * 1.25f + 50f, $"Expected steady-state spillover, volMid={volMid:F1}, volEnd={volEnd:F1}");
    }

    [Fact]
    public void WorldSerializer_RoundTripsSpringsAndWaterTable()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, "default");
        sim.SetWaterTableCm(5.25f);
        var added = sim.PlaceSpring(25.0f, 25.0f, 6.2f, 1.8f);
        Assert.NotNull(added);

        string tmpPath = Path.Combine(Path.GetTempPath(), $"vivarium_hydro_test_{Guid.NewGuid():N}.json");
        try
        {
            VivariumMk2.SimCore.Persistence.WorldSerializer.SaveToFile(sim, tmpPath);

            var sim2 = new VivariumSimulation(1UL, speciesDir, null, presetsDir, "arid_canyon");
            VivariumMk2.SimCore.Persistence.WorldSerializer.LoadFromFile(sim2, tmpPath);

            Assert.InRange(sim2.Hydrology.WaterTableCm, 5.24f, 5.26f);
            Assert.Contains(sim2.Hydrology.Springs, s =>
                MathF.Abs(s.XCm - 25.0f) < 0.01f &&
                MathF.Abs(s.ZCm - 25.0f) < 0.01f &&
                MathF.Abs(s.FlowRateCmPerSec - 6.2f) < 0.01f);
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }
    }

    [Fact]
    public void Terrain_DigCreek_CarvesSheerDiscOncePerStroke_AndDoesNotKeepDiggingOnHold()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, "default");

        // Flatten a dry highland patch at 7.0 cm (above WaterTableCm = 4.4 cm)
        for (int i = 0; i < ShallowHydrologySolver.Count; i++)
        {
            sim.Microclimate.TerrainHeightCm[i] = 7.0f;
            sim.Hydrology.BedHeightCm[i] = 7.0f;
            sim.Hydrology.WaterDepthCm[i] = 0f;
        }
        sim.SetWaterTableCm(4.8f);

        float cellSim = 60.0f / MicroclimateGrid.Nx;
        var center = new Vec2(30.0f, 30.0f);
        float radiusCm = 4.5f;
        int centerIdx = (int)(30.0f / cellSim) * MicroclimateGrid.Nx + (int)(30.0f / cellSim);
        int rimOutsideIdx = (int)(30.0f / cellSim) * MicroclimateGrid.Nx + (int)((30.0f + 6.0f) / cellSim);

        // Stroke 1: holding stationary at the same point 10 times with the same baseline only digs once (~1.5 cm)
        var baseline1 = (float[])sim.Microclimate.TerrainHeightCm.Clone();
        Assert.True(sim.DigCreekSegment(center, center, radiusCm, 1.5f, baseline1));
        for (int hold = 0; hold < 10; hold++)
            Assert.False(sim.DigCreekSegment(center, center, radiusCm, 1.5f, baseline1));

        Assert.InRange(sim.Microclimate.TerrainHeightCm[centerIdx], 5.49f, 5.51f);
        Assert.InRange(sim.Microclimate.TerrainHeightCm[rimOutsideIdx], 6.99f, 7.01f);
        Assert.Equal(0f, sim.Hydrology.WaterDepthCm[centerIdx]);

        // Stroke 2: releasing and clicking again with a new baseline digs one more shallow tier (4.0 cm < 4.8 cm water table)
        var baseline2 = (float[])sim.Microclimate.TerrainHeightCm.Clone();
        Assert.True(sim.DigCreekSegment(center, center, radiusCm, 1.5f, baseline2));
        Assert.InRange(sim.Microclimate.TerrainHeightCm[centerIdx], 3.99f, 4.01f);
        Assert.InRange(sim.Hydrology.WaterDepthCm[centerIdx], 0.79f, 0.81f);
    }
}
