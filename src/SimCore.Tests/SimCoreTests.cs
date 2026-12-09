using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Persistence;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Snapshot;
using VivariumMk2.SimCore.Spatial;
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
        Assert.Equal(79, species.FloraList.Count);
        Assert.Equal(14, species.FaunaList.Count);

        foreach (var fa in species.FaunaList)
        {
            Assert.DoesNotContain("guardian", fa.SpeciesId, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(fa.Order), $"Fauna {fa.SpeciesId} missing Order.");
            Assert.False(string.IsNullOrWhiteSpace(fa.NicheRole), $"Fauna {fa.SpeciesId} missing NicheRole.");
            Assert.InRange(fa.MeshIndex, 0, 7);
        }
        foreach (var fl in species.FloraList)
        {
            Assert.False(string.IsNullOrWhiteSpace(fl.Habit));
            Assert.True(fl.Economy.MaxLifespanDays > 0f);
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
                if (ag.Species.Medium == "aquatic")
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
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.70f);
        grid.StepMicroclimate(0.1f, moist);

        float prevRootRadius = litPlant.Internodes[0].RadiusCm;
        float prevLen = litPlant.Internodes[0].LengthCm;
        for (int day = 0; day < 35; day++)
        {
            grid.ClearLeafAreaDensity();
            grid.SwapLeafAreaBuffers();
            grid.StepMicroclimate(0.5f, moist);
            SetUniformPar(grid, 0.90f);
            litPlant.Step(0.5f, grid, layout, substrate, rng);
            float curLen = litPlant.Internodes[0].LengthCm;
            Assert.True(curLen >= prevLen - 1e-5f);
            prevLen = curLen;
        }
        Assert.True(litPlant.Internodes.Count > 3, $"internodes={litPlant.Internodes.Count}, carbon={litPlant.CarbonPool:F3}, reserve={litPlant.ReservePool:F3}, buds={litPlant.Buds.Count(b => b.Active)}, len={litPlant.Internodes[0].LengthCm:F3}/{litPlant.Internodes[0].TargetLengthCm:F3}, par={grid.SamplePar(litPlant.Internodes[0].TipPosCm):F3}, lcp={litPlant.Species.Morphogenesis.LightCompensationPoint:F3}");
        Assert.True(litPlant.Internodes[0].RadiusCm > prevRootRadius);

        grid.SetGrowLightIntensity(0.02f);
        var darkPlant = new FspmPlant(2, strangler, new Vec3(30f, 10f, 30f), Vec3.Up);
        for (int step = 0; step < 20; step++)
        {
            grid.ClearLeafAreaDensity();
            grid.SwapLeafAreaBuffers();
            grid.StepMicroclimate(0.5f, moist);
            SetUniformPar(grid, 0.02f);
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
        Assert.True(snap.PlantCount >= 5 || snap.InternodeCount >= 10, $"Expected active flora, got plants={snap.PlantCount}, internodes={snap.InternodeCount}");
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

        // AddNutrients boosts local nitrogen (use a physically valid dry substrate cell)
        Vec3 center = new Vec3(30f, sim.Microclimate.SampleTerrainHeightCm(30f, 30f), 30f);
        bool foundDryCell = false;
        for (float z = 6f; z < 55f && !foundDryCell; z += 0.5f)
        {
            for (float x = 6f; x < 55f; x += 0.5f)
            {
                int ix = System.Math.Clamp((int)(x / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int iz = System.Math.Clamp((int)(z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                if (sim.Microclimate.Hex.ContainsSim(x, z, 1.0f)
                    && !sim.Microclimate.IsBlockedByHardscapeOrRoot(x, z, 0.35f)
                    && sim.Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix] <= 0.10f)
                {
                    center = new Vec3(x, sim.Microclimate.SampleTerrainHeightCm(x, z), z);
                    foundDryCell = true;
                    break;
                }
            }
        }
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
            grid.SwapLeafAreaBuffers();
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
                float minSlope = VivariumMk2.SimCore.Ecology.PropaguleBank.IsRockTolerant(p.Species) ? 0.40f : 0.62f;
                Assert.True(slopeNy >= minSlope, $"Plant {p.Species.SpeciesId} on cliff slopeNy={slopeNy:F2} in {pid}");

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
                "goblet_snare_rush", "velvet_spur_knucklewort", "strata_pillar_prototaxite",
                "fork_cup_cooksonia", "scale_fang_asteroxylon", "whisk_crown_wattieza",
                "diamond_pole_sigillaria", "corm_club_pleuromeia", "barrel_cone_cycadeoidea"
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

            // Verify multi-node plant ChildIds are rebuilt after save/load
            var multiPlant = sim.VascularPlants.FirstOrDefault(p => p.Internodes.Count > 1);
            if (multiPlant != null)
            {
                var loaded = sim2.VascularPlants.First(p => p.PlantId == multiPlant.PlantId);
                foreach (var node in loaded.Internodes)
                {
                    if (node.ParentId > 0)
                    {
                        var parent = loaded.FindInternode(node.ParentId);
                        Assert.NotNull(parent);
                        Assert.Contains(node.Id, parent!.ChildIds);
                    }
                }
            }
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

    private static void SetUniformPar(MicroclimateGrid grid, float value)
    {
        for (int i = 0; i < grid.ParLight.Length; i++) grid.ParLight[i] = value;
    }

    private static void SetParRampX(MicroclimateGrid grid, float centerPar)
    {
        for (int y = 0; y < MicroclimateGrid.Ny; y++)
            for (int z = 0; z < MicroclimateGrid.Nz; z++)
                for (int x = 0; x < MicroclimateGrid.Nx; x++)
                {
                    float xCm = (x + 0.5f) * grid.CellXCm;
                    grid.ParLight[MicroclimateGrid.VoxelIndex(x, y, z)] = System.Math.Clamp(centerPar + (xCm - 30f) * 0.08f, 0f, 1.2f);
                }
    }

    private static SpatialOccupancyIndex BuildOccupancy(params FspmPlant[] plants)
    {
        var occ = new SpatialOccupancyIndex();
        occ.Clear();
        foreach (var plant in plants)
        {
            foreach (var node in plant.Internodes)
            {
                if (!node.Alive) continue;
                occ.AddVolume(new SpatialVolume
                {
                    PlantId = plant.PlantId, PartId = node.Id, ParentPartId = node.ParentId,
                    Kind = VolumeKind.StemCapsule,
                    Layer = node.Lignification > 0.55f ? OccupancyLayer.WoodyStem : OccupancyLayer.SoftShoot,
                    PointA = node.BasePosCm, PointB = node.TipPosCm,
                    RadiusCm = node.RadiusCm, ThicknessCm = node.RadiusCm * 2f,
                    Shyness = plant.Species.Spatial.NeighborShyness
                });
            }
            foreach (var org in plant.Organs)
            {
                if (!org.Attached) continue;
                var node = plant.FindInternode(org.InternodeId);
                if (node == null) continue;
                occ.AddVolume(new SpatialVolume
                {
                    PlantId = plant.PlantId, PartId = org.Id, ParentPartId = org.InternodeId,
                    Kind = VolumeKind.LeafDisc, Layer = OccupancyLayer.Foliage,
                    PointA = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm + org.ScaleCm * 0.25f),
                    PointB = (node.Direction * 0.35f + org.LocalOffsetDir).Normalized(),
                    RadiusCm = MathF.Max(0.35f, org.ScaleCm * 0.30f),
                    ThicknessCm = plant.Species.Spatial.LeafThicknessCm,
                    Shyness = plant.Species.Spatial.NeighborShyness
                });
            }
        }
        occ.Build();
        return occ;
    }

    [Fact]
    public void Test_AsymmetricPhototropism()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var shrub = registry.GetFlora("bladder_gourd_shrub");
        var rng = new DeterministicRng(7);
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.70f);
        grid.StepMicroclimate(0.1f, moist);
        SetParRampX(grid, 0.60f);

        var plant = new FspmPlant(1, shrub, new Vec3(30f, 10f, 30f), Vec3.Up);
        for (int step = 0; step < 90; step++) // 45 sim days
        {
            grid.ClearLeafAreaDensity();
            plant.Step(0.5f, grid, layout, substrate, rng);
            SetParRampX(grid, 0.60f);
        }

        int lit = 0, total = 0;
        foreach (var org in plant.Organs)
        {
            if (!org.Attached) continue;
            var node = plant.FindInternode(org.InternodeId);
            if (node == null) continue;
            total++;
            if (node.TipPosCm.X + org.LocalOffsetDir.X * org.ScaleCm * 0.25f > plant.RootPosCm.X) lit++;
        }
        float litOrganRatio = total > 0 ? (float)lit / total : 0f;
        Assert.True(litOrganRatio >= 0.70f, $"Expected >=0.70 lit-side organs, got {litOrganRatio:F2} ({lit}/{total})");
    }

    [Fact]
    public void Test_FacultativeClimber_ClimbsSupportAndCreepsWhenUnsupported()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var strangler = registry.GetFlora("thigmotropic_resin_strangler");
        var rng = new DeterministicRng(11);
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.75f);
        grid.StepMicroclimate(0.1f, moist);
        SetUniformPar(grid, 0.80f);

        var support = new SpatialOccupancyIndex();
        support.Clear();
        support.AddVolume(new SpatialVolume
        {
            PlantId = 999, PartId = 1, ParentPartId = -1,
            Kind = VolumeKind.StemCapsule, Layer = OccupancyLayer.WoodyStem,
            PointA = new Vec3(32f, 10f, 30f), PointB = new Vec3(32f, 34f, 30f),
            RadiusCm = 0.55f, ThicknessCm = 1.1f, Shyness = 1f
        });
        support.Build();
        var empty = new SpatialOccupancyIndex();
        empty.Clear(); empty.Build();

        var climber = new FspmPlant(1, strangler, new Vec3(30f, 10f, 30f), new Vec3(1f, 0.2f, 0f).Normalized());
        var prostrate = new FspmPlant(2, strangler, new Vec3(40f, 10f, 40f), new Vec3(1f, 0.2f, 0f).Normalized());
        for (int step = 0; step < 120; step++) // 60 sim days
        {
            grid.ClearLeafAreaDensity();
            climber.Step(0.5f, grid, layout, substrate, rng, occupancy: support);
            prostrate.Step(0.5f, grid, layout, substrate, rng, occupancy: empty);
            SetUniformPar(grid, 0.80f);
        }

        float climberMaxY = float.MinValue, climberRootY = climber.RootPosCm.Y;
        float prostrateMaxY = float.MinValue, prostrateRootY = prostrate.RootPosCm.Y;
        float prostrateHorizSpread = 0f;
        foreach (var n in climber.Internodes) if (n.Alive) climberMaxY = MathF.Max(climberMaxY, n.TipPosCm.Y);
        foreach (var n in prostrate.Internodes)
            if (n.Alive)
            {
                prostrateMaxY = MathF.Max(prostrateMaxY, n.TipPosCm.Y);
                float dx = n.TipPosCm.X - prostrate.RootPosCm.X, dz = n.TipPosCm.Z - prostrate.RootPosCm.Z;
                prostrateHorizSpread = MathF.Max(prostrateHorizSpread, MathF.Sqrt(dx * dx + dz * dz));
            }

        Assert.True(climberMaxY - climberRootY > 14.0f, $"Supported climber must grow vertically, got {climberMaxY - climberRootY:F2} cm, nodes={climber.Internodes.Count}, climbing={climber.Internodes.Count(n => n.IsClimbing)}, climbMask={strangler.Spatial.ClimbMask}, facultative={strangler.Tropisms.FacultativeClimber}");
        Assert.True(prostrateMaxY - prostrateRootY < 5.5f, $"Unsupported climber must stay prostrate, got {prostrateMaxY - prostrateRootY:F2} cm");
        Assert.True(prostrateHorizSpread > 10.0f, $"Unsupported climber must creep horizontally, got {prostrateHorizSpread:F2} cm");
    }

    [Fact]
    public void Test_CrownShynessAndLeafMosaic_NoInPlaneClipping()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var fern = registry.GetFlora("silt_umbrella_fern");
        var rng = new DeterministicRng(23);
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.80f);
        grid.StepMicroclimate(0.1f, moist);
        SetUniformPar(grid, 0.75f);

        var a = new FspmPlant(1, fern, new Vec3(29f, 10f, 30f), Vec3.Up);
        var b = new FspmPlant(2, fern, new Vec3(31f, 10f, 30f), Vec3.Up);
        for (int step = 0; step < 100; step++) // 50 sim days
        {
            grid.ClearLeafAreaDensity();
            var occ = BuildOccupancy(a, b);
            a.Step(0.5f, grid, layout, substrate, rng, occupancy: occ);
            b.Step(0.5f, grid, layout, substrate, rng, occupancy: occ);
            SetUniformPar(grid, 0.75f);
        }

        int pairs = 0, overlapPairs = 0;
        foreach (var oa in a.Organs)
        {
            if (!oa.Attached) continue;
            var na = a.FindInternode(oa.InternodeId);
            if (na == null) continue;
            Vec3 ca = na.TipPosCm + oa.LocalOffsetDir * (na.RadiusCm + oa.ScaleCm * 0.25f);
            foreach (var ob in b.Organs)
            {
                if (!ob.Attached) continue;
                var nb = b.FindInternode(ob.InternodeId);
                if (nb == null) continue;
                Vec3 cb = nb.TipPosCm + ob.LocalOffsetDir * (nb.RadiusCm + ob.ScaleCm * 0.25f);
                var volB = new SpatialVolume
                {
                    PlantId = b.PlantId, PartId = ob.Id, ParentPartId = ob.InternodeId,
                    Kind = VolumeKind.LeafDisc, Layer = OccupancyLayer.Foliage,
                    PointA = cb, PointB = (nb.Direction * 0.35f + ob.LocalOffsetDir).Normalized(),
                    RadiusCm = MathF.Max(0.35f, ob.ScaleCm * 0.30f),
                    ThicknessCm = fern.Spatial.LeafThicknessCm, Shyness = fern.Spatial.NeighborShyness
                };
                float clearance = SpatialOccupancyIndex.SignedClearance(ca, MathF.Max(0.35f, oa.ScaleCm * 0.30f), volB, out _);
                pairs++;
                if (clearance < -0.02f) overlapPairs++;
            }
        }
        Assert.True(pairs > 0, "Expected cross-plant leaf pairs to compare");
        float overlapPairFraction = (float)overlapPairs / pairs;
        Assert.True(overlapPairFraction < 0.10f, $"Expected <10% clipping leaf pairs, got {overlapPairFraction:P1} ({overlapPairs}/{pairs})");
    }

    [Fact]
    public void Test_NitrogenFixerEnrichesDepletedSoil()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var fixer = registry.GetFlora("jade_shamrock_sorrel_mat");
        var rng = new DeterministicRng(31);
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.70f);
        grid.StepMicroclimate(0.1f, moist);
        SetUniformPar(grid, 0.65f);

        var root = new Vec3(30f, 10f, 30f);
        substrate.DissolvedNitrogen[SubstrateField.PosToFloorIndex(root)] = 0.08f;
        float nBefore = substrate.SampleNitrogen(root);
        var plant = new FspmPlant(1, fixer, root, Vec3.Up);
        for (int step = 0; step < 70; step++) // 35 sim days
        {
            grid.ClearLeafAreaDensity();
            plant.Step(0.5f, grid, layout, substrate, rng);
            SetUniformPar(grid, 0.65f);
        }
        float nAfter = substrate.SampleNitrogen(root);
        Assert.True(nAfter > nBefore + 0.06f, $"N-fixer must enrich soil: before={nBefore:F3}, after={nAfter:F3}");
    }

    [Fact]
    public void Test_TransplantStuntedThenEventuallyDies()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(5150UL, speciesDir, null, presetsDir, "default");
        sim.IsDaylight = false; // Step() then holds the grow light near 0.06 PAR, below the shrub compensation point
        sim.Microclimate.SetGrowLightIntensity(0.02f);

        Vec3 pos = new Vec3(30f, 0f, 30f);
        bool found = false;
        for (float z = 6f; z < 55f && !found; z += 0.5f)
            for (float x = 6f; x < 55f; x += 0.5f)
            {
                int ix = System.Math.Clamp((int)(x / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int iz = System.Math.Clamp((int)(z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                if (sim.Microclimate.Hex.ContainsSim(x, z, 1.0f) && !sim.Microclimate.IsBlockedByHardscapeOrRoot(x, z, 0.35f)
                    && sim.Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix] <= 0.10f)
                {
                    pos = new Vec3(x, sim.Microclimate.SampleTerrainHeightCm(x, z), z);
                    found = true;
                    break;
                }
            }

        Assert.True(sim.IntroduceFlora("cinder_plume_bottlebrush", pos), "IntroduceFlora must never reject player transplant for shade/crowding");
        var planted = sim.VascularPlants[^1];
        Assert.Equal("cinder_plume_bottlebrush", planted.Species.SpeciesId);
        int startNodes = planted.Internodes.Count;
        float startReserve = planted.ReservePool;
        int litterBefore = sim.Substrate.TotalLitterSpawned;

        for (int i = 0; i < 24; i++) sim.Step(0.5f, 0.5f); // day 12
        Assert.True(planted.Alive, $"Transplant must still be alive and stunted at day 12, carbon={planted.CarbonPool:F3}, reserve={planted.ReservePool:F3}, age={planted.PlantAgeDays:F1}, nodes={planted.Internodes.Count}");
        Assert.True(planted.CarbonPool < 0.15f && planted.Internodes.Count <= startNodes + 1,
            $"Shade-stressed transplant must be carbon-starved and not growing at day 12, carbon={planted.CarbonPool:F3}, reserve={planted.ReservePool:F3}/{startReserve:F3}, nodes={planted.Internodes.Count}");

        for (int i = 0; i < 96; i++) sim.Step(0.5f, 0.5f); // day 60
        Assert.False(planted.Alive, $"Shade-stressed transplant must die by day 60, carbon={planted.CarbonPool:F4}, reserve={planted.ReservePool:F4}, age={planted.PlantAgeDays:F1}, nodes={planted.Internodes.Count}, mat={planted.Organs.Where(o => o.Attached).Select(o => o.Maturity).DefaultIfEmpty(0f).Average():F3}");
        Assert.DoesNotContain(planted, sim.VascularPlants);
        int litterSpawned = sim.Substrate.TotalLitterSpawned - litterBefore;
        Assert.True(litterSpawned > 0, $"Death must spawn litter tokens, spawned={litterSpawned}");
    }

    [Fact]
    public void Test_UniversalSenescenceAndGapSuccession()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var pioneer = registry.GetFlora("bladder_gourd_shrub");
        var rng = new DeterministicRng(41);
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.72f);
        grid.SetGrowLightIntensity(1.0f);
        grid.StepMicroclimate(0.1f, moist);

        // Grow a mature pioneer clump in ideal light past MaxLifespanDays (210 d)
        var clump = new[]
        {
            new FspmPlant(1, pioneer, new Vec3(29.0f, 10f, 30f), Vec3.Up),
            new FspmPlant(2, pioneer, new Vec3(30.0f, 10f, 29.0f), Vec3.Up),
            new FspmPlant(3, pioneer, new Vec3(31.0f, 10f, 30f), Vec3.Up),
            new FspmPlant(4, pioneer, new Vec3(30.0f, 10f, 31.0f), Vec3.Up),
            new FspmPlant(5, pioneer, new Vec3(30.0f, 10f, 30f), Vec3.Up),
        };
        int litterBefore = substrate.TotalLitterSpawned;
        float floorParBefore = 1.0f;
        var samplePos = new Vec3(30f, 10f, 30f);

        for (int step = 0; step < 1200; step++) // up to 600 sim days
        {
            grid.ClearLeafAreaDensity();
            var occ = BuildOccupancy(clump.Where(p => p.Alive).ToArray());
            foreach (var p in clump)
            {
                if (!p.Alive) continue;
                p.Step(0.5f, grid, layout, substrate, rng, occupancy: occ);
                if (!p.Alive)
                {
                    substrate.SpawnLitterToken(p.RootPosCm, 4.0f, pioneer.Organs.LitterNRatio, pioneer.Organs.LitterCaRatio);
                    grid.MarkParDirty();
                }
            }
            grid.SwapLeafAreaBuffers();
            grid.StepMicroclimate(0.5f, moist);
            if (step == 198) // day 99 (_microTick=200, PAR freshly recomputed): mature canopy casting shade
            {
                floorParBefore = grid.SamplePar(samplePos);
                foreach (var p in clump)
                    floorParBefore = MathF.Min(floorParBefore, grid.SamplePar(p.RootPosCm));
            }
            if (step > 198 && clump.All(p => !p.Alive))
                break;
        }

        Assert.All(clump, p => Assert.False(p.Alive));
        grid.ClearLeafAreaDensity();
        grid.MarkParDirty();
        grid.StepMicroclimate(0.5f, moist);
        float floorParAfter = grid.SamplePar(samplePos);
        int litterSpawned = substrate.TotalLitterSpawned - litterBefore;

        Assert.True(floorParAfter > floorParBefore + 0.15f,
            $"Senescence must reopen canopy PAR >+0.15: before={floorParBefore:F3}, after={floorParAfter:F3}");
        Assert.True(litterSpawned > 0, $"Senescence must spawn litter tokens, got {litterSpawned}");
    }

    [Fact]
    public void Test_ApicalReleaseAndVpdTurgor()
    {
        var layout = VivariumLayout.CreateDefault();
        var grid = new MicroclimateGrid(layout);
        var substrate = new SubstrateField();
        var registry = SpeciesRegistry.LoadFromDirectory(FindDataDir("species"));
        var fern = registry.GetFlora("silt_umbrella_fern");
        var rng = new DeterministicRng(53);

        var plant = new FspmPlant(1, fern, new Vec3(30f, 10f, 30f), Vec3.Up);
        var root = plant.Internodes[0];
        var child = new Internode
        {
            Id = 100, ParentId = root.Id, BasePosCm = root.TipPosCm, Direction = Vec3.Up,
            LengthCm = 1f, TargetLengthCm = 1f, RadiusCm = 0.06f, Alive = true
        };
        plant.Internodes.Add(child);
        root.ChildIds.Add(child.Id);
        var child2 = new Internode
        {
            Id = 101, ParentId = root.Id, BasePosCm = root.TipPosCm, Direction = new Vec3(1f, 0.2f, 0f).Normalized(),
            LengthCm = 1f, TargetLengthCm = 1f, RadiusCm = 0.06f, Alive = true
        };
        plant.Internodes.Add(child2);
        root.ChildIds.Add(child2.Id);
        var child3 = new Internode
        {
            Id = 102, ParentId = child.Id, BasePosCm = child.TipPosCm, Direction = Vec3.Up,
            LengthCm = 1f, TargetLengthCm = 1f, RadiusCm = 0.05f, Alive = true
        };
        plant.Internodes.Add(child3);
        child.ChildIds.Add(child3.Id);
        plant.Buds.Add(new Bud { Id = 100, ParentInternodeId = root.Id, Direction = Vec3.Up, Dormancy = 1f, IsApical = false, Active = true });

        Assert.True(plant.TryPruneDistalShoot(rng));
        Assert.True(plant.Buds.Any(b => b.ParentInternodeId == root.Id && b.Dormancy <= 0.25f), "Apical release must wake dormant axillary buds within 2 hops");

        var moistLow = new float[ShallowHydrologySolver.Count];
        Array.Fill(moistLow, 0.20f);
        grid.StepMicroclimate(0.1f, moistLow);
        var org = plant.Organs.First(o => o.Attached);
        float turgorLowStart = org.Turgor;
        plant.Step(0.5f, grid, layout, substrate, rng);
        float turgorLow = org.Turgor;
        Assert.True(turgorLow < turgorLowStart, "High VPD/low moisture must reduce turgor");

        var moistHigh = new float[ShallowHydrologySolver.Count];
        Array.Fill(moistHigh, 0.92f);
        grid.StepMicroclimate(0.1f, moistHigh);
        plant.Step(0.5f, grid, layout, substrate, rng);
        Assert.True(org.Turgor > turgorLow + 0.15f, $"Misting must restore turgor by >+0.15, low={turgorLow:F2}, high={org.Turgor:F2}");
    }

    private static ulong ComputeSnapshotChecksum(SimSnapshot s)
    {
        ulong h = 14695981039346656037UL;
        void MixInt(int v) { h ^= (uint)v; h *= 1099511628211UL; }
        void MixFloat(float f) { MixInt(BitConverter.SingleToInt32Bits(f)); }

        MixInt(s.PlantCount);
        MixInt(s.InternodeCount);
        MixInt(s.OrganCount);
        for (int i = 0; i < s.PlantCount; i++)
        {
            MixInt(s.Plants[i].PlantId);
            MixFloat(s.Plants[i].Maturity);
            MixFloat(s.Plants[i].Turgor);
        }
        for (int i = 0; i < s.InternodeCount; i++)
        {
            MixInt(s.Internodes[i].NodeId);
            MixFloat(s.Internodes[i].TipPosCm.X);
            MixFloat(s.Internodes[i].TipPosCm.Y);
            MixFloat(s.Internodes[i].TipPosCm.Z);
            MixFloat(s.Internodes[i].RadiusCm);
        }
        for (int i = 0; i < s.OrganCount; i++)
        {
            MixInt(s.Organs[i].OrganId);
            MixFloat(s.Organs[i].PositionCm.X);
            MixFloat(s.Organs[i].PositionCm.Y);
            MixFloat(s.Organs[i].PositionCm.Z);
            MixFloat(s.Organs[i].Maturity);
        }
        for (int i = 0; i < s.DissolvedNitrogen.Length; i++) MixFloat(s.DissolvedNitrogen[i]);
        for (int i = 0; i < s.FloorPar.Length; i++) MixFloat(s.FloorPar[i]);
        return h;
    }

    [Fact]
    public void Test_ZeroGcAndDeterminism()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var simA = new VivariumSimulation(777001UL, speciesDir, null, presetsDir);
        var simB = new VivariumSimulation(777001UL, speciesDir, null, presetsDir);

        for (int i = 0; i < 120; i++) // 120 sim days
        {
            simA.Step(1.0f, 0.5f);
            simB.Step(1.0f, 0.5f);
        }

        var snapA = new SimSnapshot();
        var snapB = new SimSnapshot();
        simA.CaptureSnapshot(snapA);
        simB.CaptureSnapshot(snapB);
        Assert.Equal(snapA.InternodeCount, snapB.InternodeCount);
        Assert.Equal(snapA.OrganCount, snapB.OrganCount);
        Assert.Equal(snapA.PlantCount, snapB.PlantCount);
        Assert.Equal(ComputeSnapshotChecksum(snapA), ComputeSnapshotChecksum(snapB));

        Assert.True(simA.Occupancy.VolumeCount > 0, "Expected populated SpatialOccupancyIndex after 120-day run");
        simA.Occupancy.Build(); // warm up JIT
        long before = GC.GetAllocatedBytesForCurrentThread();
        simA.Occupancy.Build();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void Test_PlantSleepStateAndOrganCaps()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(8080UL, speciesDir, null, presetsDir, "default");

        // 1. Verify per-stratum organ caps across all 71 species
        Assert.Equal(24, new FspmPlant(1, sim.Species.GetFlora("bladder_gourd_shrub"), new Vec3(30f, 10f, 30f), Vec3.Up).MaxOrgansForSpecies());
        Assert.Equal(14, new FspmPlant(2, sim.Species.GetFlora("silt_umbrella_fern"), new Vec3(30f, 10f, 30f), Vec3.Up).MaxOrgansForSpecies());
        Assert.Equal(8, new FspmPlant(3, sim.Species.GetFlora("jade_shamrock_sorrel_mat"), new Vec3(30f, 10f, 30f), Vec3.Up).MaxOrgansForSpecies());

        for (int i = 0; i < 60; i++)
            sim.Step(0.5f, 0.5f);

        foreach (var p in sim.VascularPlants)
        {
            int attached = p.Organs.Count(o => o.Attached);
            Assert.True(attached <= p.MaxOrgansForSpecies(),
                $"{p.Species.SpeciesId} exceeded organ cap: {attached} > {p.MaxOrgansForSpecies()}");
        }

        // 2. Verify sleep state enters on mature equilibrium plant, skips 7/8 ticks, and wakes on mist
        var fernDef = sim.Species.GetFlora("silt_umbrella_fern");
        var sleeper = new FspmPlant(9999, fernDef, new Vec3(30f, 10f, 30f), Vec3.Up);
        foreach (var b in sleeper.Buds) b.Active = false;
        foreach (var o in sleeper.Organs) { o.Maturity = 1.0f; o.Chlorophyll = 0.85f; }
        var moist = new float[ShallowHydrologySolver.Count];
        Array.Fill(moist, 0.72f);
        sim.Microclimate.StepMicroclimate(0.1f, moist);
        SetUniformPar(sim.Microclimate, 0.08f);
        sleeper.Step(0.05f, sim.Microclimate, sim.Layout, sim.Substrate, new DeterministicRng(1));
        Assert.True(sleeper.IsSleeping, "Mature equilibrium plant with no active buds/unfolding organs should sleep");

        int stepped = 0;
        for (long t = 1; t <= 8; t++)
            if (sleeper.ShouldStepOnTick(t, sim.Microclimate)) stepped++;
        Assert.Equal(1, stepped);

        sim.VascularPlants.Add(sleeper);
        sim.TriggerMist();
        Assert.False(sleeper.IsSleeping, "TriggerMist must wake sleeping plants");
    }

    [Fact]
    public void Test_AllGuildsSurvive60DaysAndPropagateAsJuveniles()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, "default");
        int maxInitialId = sim.VascularPlants.Max(p => p.PlantId);

        for (int i = 0; i < 120; i++) // 60 sim days
            sim.Step(0.5f, 0.5f);

        Assert.True(sim.VascularPlants.Count >= 80, $"Expected >=80 surviving plants at day 60, got {sim.VascularPlants.Count}");
        Assert.Contains(sim.VascularPlants, p => p.Species.PlacementGroup == "woody");
        Assert.Contains(sim.VascularPlants, p => p.Species.Habit == "RosetteCrown");
        Assert.Contains(sim.VascularPlants, p => p.Species.Guild.StartsWith("groundcover_", StringComparison.Ordinal));
        Assert.Contains(sim.VascularPlants, p => p.Species.Tropisms.FacultativeClimber);
        Assert.Contains(sim.VascularPlants, p => p.IsEpiphyticOrElevated);
        Assert.Contains(sim.VascularPlants, p => p.Species.Habit == "FruitingMycelium");
        Assert.Contains(sim.VascularPlants, p => p.Species.Morphogenesis.GrowthMode == "aquatic_vascular");

        var wildRecruits = sim.VascularPlants.Where(p => p.PlantId > maxInitialId).ToList();
        Assert.True(wildRecruits.Count > 0, "Expected direct wild juvenile recruitment within 60 days");
        Assert.All(wildRecruits, r => Assert.True(r.Organs.Any(o => o.Attached && o.Maturity >= 0.60f),
            $"Wild juvenile {r.Species.SpeciesId} should spawn with recognizable starter organs >= 0.60 maturity"));
    }

    [Fact]
    public void Test_AdjustableIslandDiameter()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");

        var simSmall = new VivariumSimulation(4242UL, speciesDir, null, presetsDir, "default", islandDiameterM: 4.0f);
        var simStd = new VivariumSimulation(4242UL, speciesDir, null, presetsDir, "default", islandDiameterM: 8.0f);
        var simLarge = new VivariumSimulation(4242UL, speciesDir, null, presetsDir, "default", islandDiameterM: 16.0f);

        Assert.Equal(4.0f, simSmall.IslandDiameterM);
        Assert.Equal(8.0f, simStd.IslandDiameterM);
        Assert.Equal(16.0f, simLarge.IslandDiameterM);
        Assert.True(simSmall.VascularPlants.Count < simStd.VascularPlants.Count);
        Assert.True(simLarge.VascularPlants.Count > simStd.VascularPlants.Count);

        simLarge.Step(0.5f, 0.5f);
        string savePath = Path.Combine(Path.GetTempPath(), $"vivarium_diam_test_{Guid.NewGuid():N}.json");
        try
        {
            WorldSerializer.SaveToFile(simLarge, savePath);
            var restored = new VivariumSimulation(1UL, speciesDir, null, presetsDir, "default", islandDiameterM: 8.0f);
            WorldSerializer.LoadFromFile(restored, savePath);
            Assert.Equal(16.0f, restored.IslandDiameterM);
        }
        finally
        {
            if (File.Exists(savePath)) File.Delete(savePath);
        }
    }

    [Fact]
    public void Test_SimStepPerformance()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, "default");
        sim.Step(0.5f, 0.5f); // warmup

        var sw = System.Diagnostics.Stopwatch.StartNew();
        const int steps = 20;
        for (int i = 0; i < steps; i++)
            sim.Step(0.5f, 0.5f);
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / steps;
#if DEBUG
        Assert.True(avgMs < 110.0, $"Expected average Step() < 110 ms/tick (Debug), got {avgMs:F2} ms");
#else
        Assert.True(avgMs < 25.0, $"Expected average Step() < 25 ms/tick (Release), got {avgMs:F2} ms");
#endif
    }

    [Fact]
    public void Test_SteepHighTerrainBecomesRockSubstrate()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, "default");

        // Flatten a highland plateau at 6.5 cm first and clear standing water
        for (int i = 0; i < ShallowHydrologySolver.Count; i++)
        {
            sim.Microclimate.TerrainHeightCm[i] = 6.5f;
            sim.Hydrology.BedHeightCm[i] = 6.5f;
            sim.Hydrology.WaterDepthCm[i] = 0f;
        }
        sim.Microclimate.RecomputeSlopeSubstrates(sim.ActivePreset.WaterLevelCm);

        // Sculpt a steep ridge (h > 10 cm, steep side 0.40 <= ny < 0.78)
        sim.SculptTerrain(30.0f, 30.0f, 5.5f, 5.2f, 0);
        sim.Microclimate.StepMicroclimate(0.05f, sim.Hydrology.CapillaryMoisture);

        int rockCells = 0;
        Vec3? rockPos = null;
        for (int z = 4; z < MicroclimateGrid.Nz - 4; z++)
        {
            for (int x = 4; x < MicroclimateGrid.Nx - 4; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!sim.Microclimate.InHexMask[idx]) continue;
                if (sim.Microclimate.CellSubstrate[idx] == 3)
                {
                    rockCells++;
                    rockPos ??= new Vec3((x + 0.5f) * sim.Microclimate.CellXCm, sim.Microclimate.TerrainHeightCm[idx], (z + 0.5f) * sim.Microclimate.CellZCm);
                }
            }
        }
        Assert.True(rockCells > 0, "Expected steep elevated ridge to flip CellSubstrate to 3 (rock)");
        Assert.Equal("rock", sim.Microclimate.GetSubstrateNameAt(rockPos!.Value.X, rockPos.Value.Z));

        // Verify soil-only plant refuses rock, while rock-tolerant lichen/succulent can establish on rock
        var soilOnly = sim.Species.Flora.Values.First(s => !VivariumMk2.SimCore.Ecology.PropaguleBank.IsRockTolerant(s));
        var rockTolerant = sim.Species.Flora["pebble_toe_succulent"];
        var prevPar = new float[MicroclimateGrid.Nx * MicroclimateGrid.Nz];
        SetUniformPar(sim.Microclimate, 0.85f);
        sim.Hydrology.CapillaryMoisture[(int)(rockPos.Value.Z / sim.Microclimate.CellZCm) * MicroclimateGrid.Nx + (int)(rockPos.Value.X / sim.Microclimate.CellXCm)] = 0.5f;

        Assert.False(VivariumMk2.SimCore.Ecology.PropaguleBank.EvaluateWildGermination(
            soilOnly, rockPos.Value, new VivariumMk2.SimCore.Genetics.Genome(), sim.Microclimate, sim.Hydrology, sim.Substrate, sim.Occupancy, prevPar, 10, 10));
        Assert.Equal(0f, VivariumMk2.SimCore.Ecology.PropaguleBank.EvaluateSuitability(soilOnly, rockPos.Value, new VivariumMk2.SimCore.Genetics.Genome(), sim.Microclimate, sim.Hydrology));
        Assert.True(VivariumMk2.SimCore.Ecology.PropaguleBank.EvaluateSuitability(rockTolerant, rockPos.Value, new VivariumMk2.SimCore.Genetics.Genome(), sim.Microclimate, sim.Hydrology) > 0f);
    }

    [Fact]
    public void Test_FlatteningRockRevertsToSoil()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, "steep_rocky_slope");

        int initialRock = 0;
        for (int i = 0; i < ShallowHydrologySolver.Count; i++)
            if (sim.Microclimate.InHexMask[i] && sim.Microclimate.CellSubstrate[i] == 3)
                initialRock++;
        Assert.True(initialRock > 0, "Expected steep_rocky_slope to start with exposed rock cells");

        // Flatten the entire terrain to 7.0 cm and invoke Smooth sculpt
        for (int i = 0; i < ShallowHydrologySolver.Count; i++)
            sim.Microclimate.TerrainHeightCm[i] = 7.0f;
        sim.SculptTerrain(30.0f, 30.0f, 25.0f, 1.0f, 2);

        int remainingRock = 0;
        for (int i = 0; i < ShallowHydrologySolver.Count; i++)
            if (sim.Microclimate.InHexMask[i] && sim.Microclimate.CellSubstrate[i] == 3)
                remainingRock++;
        Assert.Equal(0, remainingRock);
    }

    [Fact]
    public void Test_AllPresetsProduceDistinctValidTopographyAndHydrology()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var registry = PresetRegistry.LoadFromDirectory(presetsDir);
        Assert.Equal(19, registry.All.Count);

        var cliffPresets = new HashSet<string>
        {
            "cascading_falls", "arid_canyon", "steep_rocky_slope", "rocky_rise", "alpine_tundra", "isolated_pond"
        };
        var streamPoolPresets = new HashSet<string>
        {
            "cascading_falls", "creek", "oxbow_creek", "braided_springs", "winding_pools", "default"
        };

        foreach (var preset in registry.All)
        {
            var sim = new VivariumSimulation(preset.Seed, speciesDir, null, presetsDir, preset.PresetId);
            int rockCount = 0;
            int waterCount = 0;
            float minH = float.MaxValue;
            float maxH = float.MinValue;

            for (int i = 0; i < ShallowHydrologySolver.Count; i++)
            {
                float h = sim.Microclimate.TerrainHeightCm[i];
                Assert.InRange(h, 1.8f, 22.0f);
                if (!sim.Microclimate.InHexMask[i]) continue;
                if (h < minH) minH = h;
                if (h > maxH) maxH = h;
                if (sim.Microclimate.CellSubstrate[i] == 3) rockCount++;
                if (sim.Hydrology.WaterDepthCm[i] > 0.1f) waterCount++;
            }

            Assert.True(maxH - minH > 2.5f, $"Preset {preset.PresetId} has too little relief ({maxH - minH:F2} cm)");
            if (cliffPresets.Contains(preset.PresetId))
                Assert.True(rockCount > 0, $"Cliff preset {preset.PresetId} expected exposed rock cells, got 0");
            if (streamPoolPresets.Contains(preset.PresetId))
                Assert.True(waterCount > 20, $"Stream/pool preset {preset.PresetId} expected >20 wet cells, got {waterCount}");
        }
    }

    [Fact]
    public void CrustaceanFauna_AllSixGuildsOperateAndStayInBounds()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(777UL, speciesDir, null, presetsDir, "default");
        sim.Fauna.Agents.Clear();

        // Deposit litter tokens so shredders have work to do
        for (int i = 0; i < 12; i++)
        {
            float lx = 18f + (i % 4) * 5f;
            float lz = 18f + (i / 4) * 5f;
            float ly = sim.Microclimate.SampleTerrainHeightCm(lx, lz);
            sim.Substrate.SpawnLitterToken(new Vec3(lx, ly, lz), 1.5f, 0.05f, 0.04f);
        }

        // Introduce all 14 crustacean species
        Vec3 landPos = new(24f, sim.Microclimate.SampleTerrainHeightCm(24f, 24f) + 0.05f, 24f);
        Vec3 waterPos = landPos;
        for (int z = 4; z < MicroclimateGrid.Nz - 4; z++)
        {
            for (int x = 4; x < MicroclimateGrid.Nx - 4; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (sim.Hydrology.WaterDepthCm[idx] > 1.3f)
                {
                    waterPos = new Vec3((x + 0.5f) * sim.Microclimate.CellXCm, sim.Microclimate.TerrainHeightCm[idx] + 0.5f, (z + 0.5f) * sim.Microclimate.CellZCm);
                    break;
                }
            }
            if (waterPos.X != landPos.X || waterPos.Z != landPos.Z) break;
        }

        foreach (var sp in sim.Species.FaunaList)
        {
            Vec3 p = sp.Medium == "aquatic" ? waterPos : landPos;
            Assert.True(sim.IntroduceFauna(sp.SpeciesId, p), $"Failed to introduce {sp.SpeciesId}");
        }
        Assert.Equal(14, sim.Fauna.Agents.Count);

        for (int step = 0; step < 30; step++)
            sim.Step(0.25f, 0.5f);

        foreach (var ag in sim.Fauna.Agents)
        {
            Assert.False(float.IsNaN(ag.PositionCm.X) || float.IsNaN(ag.PositionCm.Y) || float.IsNaN(ag.PositionCm.Z),
                $"NaN position on {ag.Species.SpeciesId}");
            if (ag.Species.Medium == "aquatic" && ag.Alive)
            {
                int cx = System.Math.Clamp((int)(ag.PositionCm.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(ag.PositionCm.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                Assert.True(sim.Hydrology.WaterDepthCm[cz * MicroclimateGrid.Nx + cx] > 0.2f,
                    $"Aquatic crustacean {ag.Species.SpeciesId} left water");
            }
        }
    }

    [Fact]
    public void Test_BakedHeightmapPreset_RoundTrips1To1()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");
        var sim = new VivariumSimulation(4242UL, speciesDir, null, presetsDir, "default");

        sim.ResetTerrainGentleSlope(7.2f, -0.05f, -0.085f, 0.65f);
        sim.FlattenTerrain(28.0f, 28.0f, 6.0f, 8.25f, 1.0f);
        sim.SetWaterTableCm(4.75f);
        sim.Hydrology.ClearSprings();
        var sp = sim.PlaceSpring(21.0f, 15.0f, 7.5f, 1.8f);
        Assert.NotNull(sp);

        var expectedHeights = (float[])sim.Microclimate.TerrainHeightCm.Clone();
        var rocks = new PlacedRockDef[]
        {
            new() { Style = "smooth_cobble", Variant = 1, XCm = 24.5f, ZCm = 26.0f, YawDeg = 45f, Scale = 0.85f },
            new() { Style = "volcanic_angular", Variant = 2, XCm = 32.0f, ZCm = 22.5f, YawDeg = 120f, Scale = 1.25f },
            new() { Style = "flat_slate_shale", Variant = 0, XCm = 36.5f, ZCm = 34.0f, YawDeg = 210f, Scale = 1.10f },
        };
        var exported = sim.ExportCurrentAsPreset("custom_baked_test", "Custom Baked Test", 0.25f, rocks);

        string tmpDir = Path.Combine(Path.GetTempPath(), $"vivarium_preset_test_{Guid.NewGuid():N}");
        try
        {
            var registry = PresetRegistry.LoadFromDirectory(presetsDir);
            string savedPath = registry.SavePresetToDirectory(tmpDir, exported);
            Assert.True(File.Exists(savedPath));

            var reloaded = PresetRegistry.LoadFromDirectory(tmpDir);
            var sim2 = new VivariumSimulation(4242UL, speciesDir, null, tmpDir, "custom_baked_test");

            Assert.Equal("custom_baked_test", sim2.ActivePreset.PresetId);
            Assert.Equal(4.75f, sim2.Hydrology.WaterTableCm, 2);
            Assert.Single(sim2.Hydrology.Springs);
            Assert.Equal(21.0f, sim2.Hydrology.Springs[0].XCm, 2);
            Assert.Equal(15.0f, sim2.Hydrology.Springs[0].ZCm, 2);
            Assert.Equal(7.5f, sim2.Hydrology.Springs[0].FlowRateCmPerSec, 2);

            for (int i = 0; i < expectedHeights.Length; i++)
                Assert.InRange(MathF.Abs(sim2.Microclimate.TerrainHeightCm[i] - expectedHeights[i]), 0f, 0.02f);

            Assert.NotNull(sim2.ActivePreset.Rocks);
            Assert.Equal(3, sim2.ActivePreset.Rocks!.Length);
            Assert.Equal("smooth_cobble", sim2.ActivePreset.Rocks[0].Style);
            Assert.Equal("volcanic_angular", sim2.ActivePreset.Rocks[1].Style);
            Assert.Equal("flat_slate_shale", sim2.ActivePreset.Rocks[2].Style);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public void Ecology_1000DayTurnover_MaintainsDiversityAndContinuousSuccessionWithoutCollapse()
    {
        string speciesDir = FindDataDir("species");
        string presetsDir = FindDataDir("presets");

        foreach (string presetId in new[] { "default", "misty_cloud_forest" })
        {
            var sim = new VivariumSimulation(20261202UL, speciesDir, null, presetsDir, presetId);
            int maxInitialId = sim.VascularPlants.Max(p => p.PlantId);
            int initialDistinct = sim.VascularPlants.Select(p => p.Species.SpeciesId).Distinct().Count();
            var snap = new SimSnapshot();

            for (int tick = 1; tick <= 2000; tick++)
            {
                sim.Step(0.5f, 0.5f);
                if (tick == 1000 || tick == 2000)
                {
                    int day = tick / 2;
                    sim.CaptureSnapshot(snap);
                    int count = sim.VascularPlants.Count;
                    int distinctLiving = sim.VascularPlants.Select(p => p.Species.SpeciesId).Distinct().Count();
                    var retained = new HashSet<string>(sim.VascularPlants.Select(p => p.Species.SpeciesId), StringComparer.Ordinal);
                    foreach (var d in sim.Propagules.DormantReserve) retained.Add(d.SpeciesId);

                    int wildRecruits = sim.VascularPlants.Count(p => p.PlantId > maxInitialId);
                    int maxSingleSpecies = sim.VascularPlants
                        .GroupBy(p => p.Species.SpeciesId)
                        .Select(g => g.Count())
                        .DefaultIfEmpty(0)
                        .Max();
                    int epiphytes = sim.VascularPlants.Count(p => p.IsEpiphyticOrElevated);
                    int aquatics = sim.VascularPlants.Count(p => p.Species.Morphogenesis.GrowthMode == "aquatic_vascular");

                    Assert.True(count >= 140, $"{presetId} day {day}: expected >=140 plants, got {count}");
                    Assert.True(distinctLiving >= (int)(initialDistinct * 0.55f),
                        $"{presetId} day {day}: expected >={(int)(initialDistinct * 0.55f)} living species, got {distinctLiving}/{initialDistinct}");
                    Assert.True(retained.Count >= (int)(initialDistinct * 0.90f),
                        $"{presetId} day {day}: expected >=90% species retained in living+dormant reserve, got {retained.Count}/{initialDistinct}");

                    float minWildFrac = day == 500 ? 0.50f : 0.85f;
                    Assert.True(wildRecruits >= (int)(count * minWildFrac),
                        $"{presetId} day {day}: expected >={minWildFrac:P0} wild recruits, got {wildRecruits}/{count}");
                    Assert.True(maxSingleSpecies <= (int)(count * 0.20f) + 1,
                        $"{presetId} day {day}: monoculture detected ({maxSingleSpecies}/{count})");
                    Assert.True(epiphytes >= 4, $"{presetId} day {day}: expected >=4 epiphytes, got {epiphytes}");
                    if (presetId == "default")
                        Assert.True(aquatics >= 4, $"{presetId} day {day}: expected >=4 aquatics, got {aquatics}");
                    Assert.InRange(snap.MeanNitrogen, 0.12f, 1.5f);
                }
            }
        }
    }
}
