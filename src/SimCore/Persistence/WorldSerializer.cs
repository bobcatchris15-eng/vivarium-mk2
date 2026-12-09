using System.Text.Json;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.SimCore.Persistence;

public sealed class SavedInternode
{
    public int Id { get; set; }
    public int ParentId { get; set; }
    public float[] BasePos { get; set; } = [];
    public float[] Dir { get; set; } = [];
    public float LengthCm { get; set; }
    public float TargetLengthCm { get; set; }
    public float RadiusCm { get; set; }
    public float Lignification { get; set; }
    public bool Alive { get; set; }
    public bool IsClimbing { get; set; }
}

public sealed class SavedBud
{
    public int Id { get; set; }
    public int ParentInternodeId { get; set; }
    public float[] Dir { get; set; } = [];
    public float Dormancy { get; set; }
    public float ShadeTimerDays { get; set; }
    public bool IsApical { get; set; }
    public bool Active { get; set; }
}

public sealed class SavedOrgan
{
    public int Id { get; set; }
    public int InternodeId { get; set; }
    public byte Kind { get; set; }
    public string ArchetypeId { get; set; } = string.Empty;
    public float[] LocalOffsetDir { get; set; } = [];
    public float YawRad { get; set; }
    public float PitchRad { get; set; }
    public float ScaleCm { get; set; }
    public float RadialOffsetCm { get; set; }
    public float AgeDays { get; set; }
    public float LifespanDays { get; set; }
    public float Maturity { get; set; }
    public float Turgor { get; set; }
    public float Chlorophyll { get; set; }
    public float Senescence { get; set; }
    public bool Attached { get; set; }
}

public sealed class SavedPlant
{
    public int PlantId { get; set; }
    public string SpeciesId { get; set; } = string.Empty;
    public float[] RootPos { get; set; } = [];
    public float[] AttachNormal { get; set; } = [];
    public bool IsElevated { get; set; }
    public float CarbonPool { get; set; }
    public float ReservePool { get; set; }
    public float PlantAgeDays { get; set; }
    public bool Alive { get; set; }
    public bool FinalBurst { get; set; }
    public Genome Genome { get; set; }
    public List<SavedInternode> Internodes { get; set; } = new();
    public List<SavedBud> Buds { get; set; } = new();
    public List<SavedOrgan> Organs { get; set; } = new();
}

public sealed class SavedFauna
{
    public string SpeciesId { get; set; } = string.Empty;
    public float[] Pos { get; set; } = [];
    public float Hunger { get; set; }
    public float Energy { get; set; }
    public Genome Genome { get; set; }
}

public sealed class SavedSpring
{
    public int Id { get; set; }
    public float XCm { get; set; }
    public float ZCm { get; set; }
    public float FlowRateCmPerSec { get; set; }
    public float RadiusCm { get; set; }
}

public sealed class WorldSaveData
{
    public int FormatVersion { get; set; } = 4;
    public string PresetId { get; set; } = "default";
    public float IslandDiameterM { get; set; } = 8.0f;
    public long TickNumber { get; set; }
    public double SimulatedDays { get; set; }
    public float? WaterTableCm { get; set; }
    public float[] TerrainHeightCm { get; set; } = [];
    public float[] WaterDepthCm { get; set; } = [];
    public float[] MineralDamCm { get; set; } = [];
    public float[] CapillaryMoisture { get; set; } = [];
    public float[] MossCoverage { get; set; } = [];
    public float[] LichenCoverage { get; set; } = [];
    public float[] DissolvedNitrogen { get; set; } = [];
    public float[] CoarseLitter { get; set; } = [];
    public float[] Aeration { get; set; } = [];
    public float[] PhysarumTrail { get; set; } = [];
    public List<SavedSpring> Springs { get; set; } = new();
    public List<SavedPlant> Plants { get; set; } = new();
    public List<SavedFauna> Fauna { get; set; } = new();
    public List<string> DormantSpeciesIds { get; set; } = new();
}

/// <summary>
/// Full-state deterministic world save/load persistence for Vivarium Mk 2.
/// </summary>
public static class WorldSerializer
{
    public static void SaveToFile(VivariumSimulation sim, string path)
    {
        var data = new WorldSaveData
        {
            PresetId = sim.ActivePreset.PresetId,
            IslandDiameterM = sim.IslandDiameterM,
            TickNumber = sim.TickNumber,
            SimulatedDays = sim.SimulatedDays,
            WaterTableCm = sim.Hydrology.WaterTableCm,
            TerrainHeightCm = (float[])sim.Microclimate.TerrainHeightCm.Clone(),
            WaterDepthCm = (float[])sim.Hydrology.WaterDepthCm.Clone(),
            MineralDamCm = (float[])sim.Hydrology.MineralDamCm.Clone(),
            CapillaryMoisture = (float[])sim.Hydrology.CapillaryMoisture.Clone(),
            MossCoverage = (float[])sim.Colonies.MossCoverage.Clone(),
            LichenCoverage = (float[])sim.Colonies.LichenCoverage.Clone(),
            DissolvedNitrogen = (float[])sim.Substrate.DissolvedNitrogen.Clone(),
            CoarseLitter = (float[])sim.Substrate.CoarseLitter.Clone(),
            Aeration = (float[])sim.Substrate.Aeration.Clone(),
            PhysarumTrail = (float[])sim.Physarum.TrailMap.Clone()
        };

        foreach (var d in sim.Propagules.DormantReserve)
            data.DormantSpeciesIds.Add(d.SpeciesId);

        foreach (var sp in sim.Hydrology.Springs)
        {
            data.Springs.Add(new SavedSpring
            {
                Id = sp.Id,
                XCm = sp.XCm,
                ZCm = sp.ZCm,
                FlowRateCmPerSec = sp.FlowRateCmPerSec,
                RadiusCm = sp.RadiusCm
            });
        }

        foreach (var p in sim.VascularPlants)
        {
            var sp = new SavedPlant
            {
                PlantId = p.PlantId,
                SpeciesId = p.Species.SpeciesId,
                RootPos = [p.RootPosCm.X, p.RootPosCm.Y, p.RootPosCm.Z],
                AttachNormal = [p.AttachNormal.X, p.AttachNormal.Y, p.AttachNormal.Z],
                IsElevated = p.IsEpiphyticOrElevated,
                CarbonPool = p.CarbonPool,
                ReservePool = p.ReservePool,
                PlantAgeDays = p.PlantAgeDays,
                Alive = p.Alive,
                FinalBurst = p.FinalPropaguleBurstEmitted,
                Genome = p.Genome
            };
            foreach (var n in p.Internodes)
            {
                sp.Internodes.Add(new SavedInternode
                {
                    Id = n.Id, ParentId = n.ParentId,
                    BasePos = [n.BasePosCm.X, n.BasePosCm.Y, n.BasePosCm.Z],
                    Dir = [n.Direction.X, n.Direction.Y, n.Direction.Z],
                    LengthCm = n.LengthCm, TargetLengthCm = n.TargetLengthCm,
                    RadiusCm = n.RadiusCm, Lignification = n.Lignification, Alive = n.Alive, IsClimbing = n.IsClimbing
                });
            }
            foreach (var b in p.Buds)
            {
                sp.Buds.Add(new SavedBud
                {
                    Id = b.Id, ParentInternodeId = b.ParentInternodeId,
                    Dir = [b.Direction.X, b.Direction.Y, b.Direction.Z],
                    Dormancy = b.Dormancy, ShadeTimerDays = b.ShadeTimerDays,
                    IsApical = b.IsApical, Active = b.Active
                });
            }
            foreach (var o in p.Organs)
            {
                sp.Organs.Add(new SavedOrgan
                {
                    Id = o.Id, InternodeId = o.InternodeId, Kind = (byte)o.Kind, ArchetypeId = o.ArchetypeId,
                    LocalOffsetDir = [o.LocalOffsetDir.X, o.LocalOffsetDir.Y, o.LocalOffsetDir.Z],
                    YawRad = o.YawRad, PitchRad = o.PitchRad, ScaleCm = o.ScaleCm, RadialOffsetCm = o.RadialOffsetCm,
                    AgeDays = o.AgeDays, LifespanDays = o.LifespanDays,
                    Maturity = o.Maturity, Turgor = o.Turgor, Chlorophyll = o.Chlorophyll,
                    Senescence = o.Senescence, Attached = o.Attached
                });
            }
            data.Plants.Add(sp);
        }

        foreach (var f in sim.Fauna.Agents)
        {
            if (!f.Alive) continue;
            data.Fauna.Add(new SavedFauna
            {
                SpeciesId = f.Species.SpeciesId,
                Pos = [f.PositionCm.X, f.PositionCm.Y, f.PositionCm.Z],
                Hunger = f.Hunger, Energy = f.Energy, Genome = f.Genome
            });
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, JsonSerializer.Serialize(data));
    }

    public static void LoadFromFile(VivariumSimulation sim, string path)
    {
        var data = JsonSerializer.Deserialize<WorldSaveData>(File.ReadAllText(path))
            ?? throw new InvalidDataException($"Invalid save file: {path}");
        if (data.FormatVersion != 4)
            throw new InvalidDataException($"Unsupported save format {data.FormatVersion}; this build requires v4 organ-graph saves.");

        float diameterM = data.IslandDiameterM >= 4.0f && data.IslandDiameterM <= 16.0f ? data.IslandDiameterM : 8.0f;
        sim.LoadPreset(data.PresetId, islandDiameterM: diameterM);
        sim.RestoreClock(data.TickNumber, data.SimulatedDays);

        if (data.WaterTableCm.HasValue)
            sim.Hydrology.WaterTableCm = data.WaterTableCm.Value;

        sim.Hydrology.ClearSprings();
        foreach (var sp in data.Springs)
            sim.Hydrology.AddSpring(sp.XCm, sp.ZCm, sp.FlowRateCmPerSec, sp.RadiusCm);

        if (data.TerrainHeightCm.Length == sim.Microclimate.TerrainHeightCm.Length)
        {
            Array.Copy(data.TerrainHeightCm, sim.Microclimate.TerrainHeightCm, data.TerrainHeightCm.Length);
            Array.Copy(data.TerrainHeightCm, sim.Hydrology.BedHeightCm, data.TerrainHeightCm.Length);
        }
        if (data.WaterDepthCm.Length == sim.Hydrology.WaterDepthCm.Length)
            Array.Copy(data.WaterDepthCm, sim.Hydrology.WaterDepthCm, data.WaterDepthCm.Length);
        if (data.MineralDamCm.Length == sim.Hydrology.MineralDamCm.Length)
            Array.Copy(data.MineralDamCm, sim.Hydrology.MineralDamCm, data.MineralDamCm.Length);
        if (data.CapillaryMoisture.Length == sim.Hydrology.CapillaryMoisture.Length)
            Array.Copy(data.CapillaryMoisture, sim.Hydrology.CapillaryMoisture, data.CapillaryMoisture.Length);
        if (data.MossCoverage.Length == sim.Colonies.MossCoverage.Length)
            Array.Copy(data.MossCoverage, sim.Colonies.MossCoverage, data.MossCoverage.Length);
        if (data.LichenCoverage.Length == sim.Colonies.LichenCoverage.Length)
            Array.Copy(data.LichenCoverage, sim.Colonies.LichenCoverage, data.LichenCoverage.Length);
        if (data.DissolvedNitrogen.Length == sim.Substrate.DissolvedNitrogen.Length)
            Array.Copy(data.DissolvedNitrogen, sim.Substrate.DissolvedNitrogen, data.DissolvedNitrogen.Length);
        if (data.CoarseLitter.Length == sim.Substrate.CoarseLitter.Length)
            Array.Copy(data.CoarseLitter, sim.Substrate.CoarseLitter, data.CoarseLitter.Length);
        if (data.Aeration.Length == sim.Substrate.Aeration.Length)
            Array.Copy(data.Aeration, sim.Substrate.Aeration, data.Aeration.Length);
        if (data.PhysarumTrail.Length == sim.Physarum.TrailMap.Length)
            Array.Copy(data.PhysarumTrail, sim.Physarum.TrailMap, data.PhysarumTrail.Length);

        if (data.Plants.Count > 0)
        {
            sim.VascularPlants.Clear();
            foreach (var sp in data.Plants)
            {
                if (!sim.Species.Flora.TryGetValue(sp.SpeciesId, out var def)) continue;
                var root = new Vec3(sp.RootPos[0], sp.RootPos[1], sp.RootPos[2]);
                var attach = sp.AttachNormal.Length >= 3 ? new Vec3(sp.AttachNormal[0], sp.AttachNormal[1], sp.AttachNormal[2]) : Vec3.Up;
                var plant = new FspmPlant(sp.PlantId, def, root, attach, sp.Genome, sim.Species.Manifest.GetOrDefault(sp.SpeciesId));
                var internodes = new List<Internode>(sp.Internodes.Count);
                foreach (var sn in sp.Internodes)
                {
                    internodes.Add(new Internode
                    {
                        Id = sn.Id, ParentId = sn.ParentId,
                        BasePosCm = new Vec3(sn.BasePos[0], sn.BasePos[1], sn.BasePos[2]),
                        Direction = new Vec3(sn.Dir[0], sn.Dir[1], sn.Dir[2]).Normalized(),
                        LengthCm = sn.LengthCm, TargetLengthCm = sn.TargetLengthCm,
                        RadiusCm = sn.RadiusCm, Lignification = sn.Lignification, Alive = sn.Alive, IsClimbing = sn.IsClimbing
                    });
                }
                var buds = new List<Bud>(sp.Buds.Count);
                foreach (var sb in sp.Buds)
                {
                    buds.Add(new Bud
                    {
                        Id = sb.Id, ParentInternodeId = sb.ParentInternodeId,
                        Direction = new Vec3(sb.Dir[0], sb.Dir[1], sb.Dir[2]).Normalized(),
                        Dormancy = sb.Dormancy, ShadeTimerDays = sb.ShadeTimerDays,
                        IsApical = sb.IsApical, Active = sb.Active
                    });
                }
                var organs = new List<OrganInstance>(sp.Organs.Count);
                foreach (var so in sp.Organs)
                {
                    organs.Add(new OrganInstance
                    {
                        Id = so.Id, InternodeId = so.InternodeId, Kind = (OrganKind)so.Kind, ArchetypeId = so.ArchetypeId,
                        LocalOffsetDir = new Vec3(so.LocalOffsetDir[0], so.LocalOffsetDir[1], so.LocalOffsetDir[2]).Normalized(),
                        YawRad = so.YawRad, PitchRad = so.PitchRad, ScaleCm = so.ScaleCm, RadialOffsetCm = so.RadialOffsetCm,
                        AgeDays = so.AgeDays, LifespanDays = so.LifespanDays,
                        Maturity = so.Maturity, Turgor = so.Turgor, Chlorophyll = so.Chlorophyll,
                        Senescence = so.Senescence, Attached = so.Attached
                    });
                }
                plant.RestoreOrganGraphState(root, attach, sp.IsElevated, sp.CarbonPool, sp.ReservePool,
                    sp.PlantAgeDays, sp.Alive, sp.FinalBurst, internodes, buds, organs);
                sim.VascularPlants.Add(plant);
            }
        }

        sim.Propagules.Clear();
        for (int i = 0; i < sim.VascularPlants.Count; i++)
        {
            var vp = sim.VascularPlants[i];
            sim.Propagules.RegisterSpecies(vp.Species.SpeciesId, vp.RootPosCm, vp.Genome);
        }
        if (data.DormantSpeciesIds.Count > 0)
        {
            var center = new Vec3(30f, sim.Microclimate.SampleTerrainHeightCm(30f, 30f), 30f);
            foreach (string sid in data.DormantSpeciesIds)
            {
                if (!sim.Species.Flora.ContainsKey(sid)) continue;
                bool alreadyRegistered = false;
                for (int d = 0; d < sim.Propagules.DormantReserve.Count; d++)
                {
                    if (sim.Propagules.DormantReserve[d].SpeciesId == sid) { alreadyRegistered = true; break; }
                }
                if (!alreadyRegistered)
                    sim.Propagules.RegisterSpecies(sid, center, Genetics.Genome.Default());
            }
        }

        if (data.Fauna.Count > 0)
        {
            sim.Fauna.Agents.Clear();
            var rng = new DeterministicRng((ulong)(data.TickNumber + 1));
            foreach (var sf in data.Fauna)
            {
                string resolvedId = LegacyFaunaIdMap.TryGetValue(sf.SpeciesId, out string? mapped) ? mapped : sf.SpeciesId;
                if (!sim.Species.Fauna.TryGetValue(resolvedId, out var fDef)) continue;
                sim.Fauna.SpawnAgent(fDef, new Vec3(sf.Pos[0], sf.Pos[1], sf.Pos[2]), rng, sf.Genome);
            }
        }

        sim.TerrainDirty = true;
    }

    private static readonly Dictionary<string, string> LegacyFaunaIdMap = new(StringComparer.Ordinal)
    {
        ["pebble_back_shredder"] = "shale_pill_isopod",
        ["glass_edge_aerator"] = "chimney_clay_craylet",
        ["lichen_fringe_grazer"] = "lichen_mantle_crab",
        ["spore_mite_courier"] = "peat_hopper_scud",
        ["cup_skimmer_amphipod"] = "creek_keel_scud",
        ["caddis_masonry_shredder"] = "glass_fan_shrimp",
        ["snorkel_silt_grazer"] = "tri_shield_tadpole"
    };
}
