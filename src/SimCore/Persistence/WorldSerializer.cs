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
}

public sealed class SavedPlant
{
    public int PlantId { get; set; }
    public string SpeciesId { get; set; } = string.Empty;
    public float[] RootPos { get; set; } = [];
    public Genome Genome { get; set; }
    public List<SavedInternode> Internodes { get; set; } = new();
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
    public int FormatVersion { get; set; } = 3;
    public string PresetId { get; set; } = "default";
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
                    RadiusCm = n.RadiusCm, Lignification = n.Lignification, Alive = n.Alive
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

        sim.LoadPreset(data.PresetId);
        sim.RestoreClock(data.TickNumber, data.SimulatedDays);

        if (data.WaterTableCm.HasValue)
            sim.Hydrology.WaterTableCm = data.WaterTableCm.Value;

        if (data.FormatVersion >= 3)
        {
            sim.Hydrology.ClearSprings();
            foreach (var sp in data.Springs)
                sim.Hydrology.AddSpring(sp.XCm, sp.ZCm, sp.FlowRateCmPerSec, sp.RadiusCm);
        }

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
                var plant = new FspmPlant(sp.PlantId, def, root, Vec3.Up, sp.Genome);
                if (sp.Internodes.Count > 0)
                {
                    plant.Internodes.Clear();
                    foreach (var sn in sp.Internodes)
                    {
                        plant.Internodes.Add(new Internode
                        {
                            Id = sn.Id, ParentId = sn.ParentId,
                            BasePosCm = new Vec3(sn.BasePos[0], sn.BasePos[1], sn.BasePos[2]),
                            Direction = new Vec3(sn.Dir[0], sn.Dir[1], sn.Dir[2]),
                            LengthCm = sn.LengthCm, TargetLengthCm = sn.TargetLengthCm,
                            RadiusCm = sn.RadiusCm, Lignification = sn.Lignification, Alive = sn.Alive
                        });
                    }
                }
                sim.VascularPlants.Add(plant);
            }
        }

        if (data.Fauna.Count > 0)
        {
            sim.Fauna.Agents.Clear();
            var rng = new DeterministicRng((ulong)(data.TickNumber + 1));
            foreach (var sf in data.Fauna)
            {
                if (!sim.Species.Fauna.TryGetValue(sf.SpeciesId, out var fDef)) continue;
                sim.Fauna.SpawnAgent(fDef, new Vec3(sf.Pos[0], sf.Pos[1], sf.Pos[2]), rng, sf.Genome);
            }
        }

        sim.TerrainDirty = true;
    }
}
