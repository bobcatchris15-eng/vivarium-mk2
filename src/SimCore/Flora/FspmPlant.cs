using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Substrate;

namespace VivariumMk2.SimCore.Flora;

public sealed class Internode
{
    public int Id;
    public int ParentId; // -1 for root base
    public Vec3 BasePosCm;
    public Vec3 Direction;
    public float LengthCm;
    public float TargetLengthCm;
    public float RadiusCm;
    public float Lignification; // 0 = green shoot, 1 = rigid woody stem
    public float AgeDays;
    public bool Alive = true;
    public readonly List<int> ChildIds = new(4);

    public Vec3 TipPosCm => BasePosCm + Direction * LengthCm;
}

public sealed class Bud
{
    public int Id;
    public int ParentInternodeId;
    public Vec3 Direction;
    public float Dormancy;      // 1 = dormant, 0 = ready to break
    public float ShadeTimerDays;
    public bool IsApical;
    public bool Active = true;
}

public sealed class OrganInstance
{
    public int Id;
    public int InternodeId;
    public string ArchetypeId = string.Empty;
    public Vec3 LocalOffsetDir;
    public float YawRad;
    public float ScaleCm;
    public float AgeDays;
    public float LifespanDays;
    public float Maturity;    // 0 -> 1
    public float Turgor;      // 0 -> 1
    public float Chlorophyll; // 0 -> 1
    public float Senescence;  // 0 -> 1
    public bool Attached = true;
}

/// <summary>
/// Self-organizing Functional-Structural Plant Model (Palubicki et al. 2009) + Pipe Model radial thickening.
/// </summary>
public sealed class FspmPlant
{
    public int PlantId { get; }
    public FloraSpeciesDef Species { get; }
    public Genome Genome { get; }
    public Vec3 RootPosCm { get; private set; }
    public Vec3 AttachNormal { get; set; } = Vec3.Up;
    public bool IsEpiphyticOrElevated { get; set; }
    public float CarbonPool { get; private set; } = 1.8f;
    private float _spreadTimerDays;

    public readonly List<Internode> Internodes = new(64);
    public readonly List<Bud> Buds = new(32);
    public readonly List<OrganInstance> Organs = new(64);

    private int _nextNodeId = 1;
    private int _nextBudId = 1;
    private int _nextOrganId = 1;

    public void ReanchorToGround(float newGroundYCm, Vec3 newNormal)
    {
        float dy = newGroundYCm - RootPosCm.Y;
        if (MathF.Abs(dy) > 1e-4f)
        {
            RootPosCm = new Vec3(RootPosCm.X, newGroundYCm, RootPosCm.Z);
            for (int i = 0; i < Internodes.Count; i++)
            {
                var n = Internodes[i];
                n.BasePosCm = new Vec3(n.BasePosCm.X, n.BasePosCm.Y + dy, n.BasePosCm.Z);
            }
        }
        AttachNormal = newNormal;
    }

    public void ReanchorToPosition(Vec3 newPosCm, Vec3 newNormal)
    {
        Vec3 delta = newPosCm - RootPosCm;
        RootPosCm = newPosCm;
        for (int i = 0; i < Internodes.Count; i++)
        {
            var n = Internodes[i];
            n.BasePosCm += delta;
        }
        AttachNormal = newNormal;
    }

    public FspmPlant(int plantId, FloraSpeciesDef species, Vec3 rootPosCm, Vec3 initialDir, Genome? genome = null)
    {
        PlantId = plantId;
        Species = species;
        Genome = genome ?? Genome.Default();
        RootPosCm = rootPosCm;

        var rootNode = new Internode
        {
            Id = _nextNodeId++,
            ParentId = -1,
            BasePosCm = rootPosCm,
            Direction = initialDir.Normalized(),
            LengthCm = 0.25f,
            TargetLengthCm = System.Math.Max(0.8f, species.Morphogenesis.InternodeLengthCm),
            RadiusCm = 0.055f,
            Lignification = 0.2f
        };
        Internodes.Add(rootNode);

        Buds.Add(new Bud
        {
            Id = _nextBudId++,
            ParentInternodeId = rootNode.Id,
            Direction = rootNode.Direction,
            Dormancy = 0.0f,
            IsApical = true
        });

        SpawnOrgan(rootNode.Id, new Vec3(0.7f, 0.3f, 0.2f).Normalized(), 0f);
    }

    public void Step(
        float dtDays,
        MicroclimateGrid grid,
        VivariumLayout layout,
        SubstrateField substrate,
        DeterministicRng rng,
        int maxInternodes = 140,
        PropaguleBank? propagules = null)
    {
        // 1. Photosynthesis & organ physiology
        float nitrogen = substrate.SampleNitrogen(RootPosCm);
        float nFactor = System.Math.Clamp(0.45f + nitrogen * 0.75f, 0.3f, 1.35f);
        float totalSugarProduced = 0f;

        for (int i = 0; i < Organs.Count; i++)
        {
            var org = Organs[i];
            if (!org.Attached) continue;

            var node = FindInternode(org.InternodeId);
            if (node == null || !node.Alive)
            {
                org.Attached = false;
                continue;
            }

            Vec3 worldPos = node.TipPosCm;
            float par = grid.SamplePar(worldPos);
            float moist = grid.SampleMoisture(worldPos);

            org.AgeDays += dtDays;
            float lifeFrac = System.Math.Clamp(org.AgeDays / System.Math.Max(5f, org.LifespanDays), 0f, 1.05f);
            org.Maturity = lifeFrac;

            // Turgor responds smoothly to local moisture
            float targetTurgor = System.Math.Clamp((moist - 0.25f) / 0.55f, 0.25f, 1.0f);
            org.Turgor += (targetTurgor - org.Turgor) * System.Math.Clamp(dtDays * 4.0f, 0.05f, 1.0f);

            // Chlorophyll peaks in mature functional phase (0.3..0.8), drops during senescence
            float targetChlor = lifeFrac < 0.78f
                ? System.Math.Clamp(lifeFrac / 0.45f, 0.2f, 1.0f) * System.Math.Clamp(nFactor, 0.5f, 1.1f)
                : System.Math.Clamp(1.0f - (lifeFrac - 0.78f) / 0.22f, 0.05f, 1.0f);
            org.Chlorophyll += (System.Math.Clamp(targetChlor, 0f, 1f) - org.Chlorophyll) * System.Math.Clamp(dtDays * 3.0f, 0.05f, 1.0f);

            org.Senescence = System.Math.Clamp((lifeFrac - 0.80f) / 0.20f, 0f, 1f);

            if (lifeFrac < 0.90f)
            {
                float netPar = MathF.Max(0f, par - Species.Morphogenesis.LightCompensationPoint);
                totalSugarProduced += netPar * org.Turgor * org.Chlorophyll * dtDays * 2.1f;
                grid.AddLeafAreaAt(worldPos, 0.14f * System.Math.Clamp(org.Maturity * 2f, 0.1f, 1f));
            }

            if (lifeFrac >= 1.0f)
            {
                org.Attached = false;
                float lx = System.Math.Clamp(worldPos.X + rng.Range(-1.5f, 1.5f), 2f, 58f);
                float lz = System.Math.Clamp(worldPos.Z + rng.Range(-1.5f, 1.5f), 2f, 58f);
                float floorY = grid.SampleTerrainHeightCm(lx, lz);
                var dropPos = new Vec3(lx, floorY + 0.04f, lz);
                substrate.SpawnLitterToken(dropPos, 4.5f, Species.Organs.LitterNRatio, Species.Organs.LitterCaRatio);
            }
        }

        if (propagules != null && Internodes.Count >= 4)
        {
            _spreadTimerDays += dtDays;
            if (_spreadTimerDays >= Species.Morphogenesis.SpreadIntervalDays)
            {
                _spreadTimerDays = 0f;
                float r = Species.Morphogenesis.SpreadRadiusCm;
                float rawX = RootPosCm.X + rng.Range(-r, r);
                float rawZ = RootPosCm.Z + rng.Range(-r, r);
                var clamped = grid.Hex.ClampInsideSim(rawX, rawZ, 2.2f);
                float sx = clamped.X;
                float sz = clamped.Y;
                float sy = grid.SampleTerrainHeightCm(sx, sz);
                propagules.Deposit(Species.SpeciesId, new Vec3(sx, sy, sz), Genome.Mutate(rng));
            }
        }

        CarbonPool = System.Math.Clamp(CarbonPool + totalSugarProduced * nFactor - Internodes.Count * 0.004f * dtDays, 0.05f, 12.0f);
        if (totalSugarProduced > 0.05f)
            substrate.ConsumeNitrogen(RootPosCm, totalSugarProduced * 0.015f);

        // 2. Smooth S-Curve Elongation + Tropism + Progressive Lignification
        float growthRate = (Species.Morphogenesis.MaxRateMmPerDay * 0.1f) * dtDays; // mm -> cm
        float carbonSupply = System.Math.Clamp(CarbonPool / 1.5f, 0.15f, 1.35f);
        float lignRate = Species.Morphogenesis.LignificationDays > 0.1f
            ? dtDays / Species.Morphogenesis.LignificationDays
            : 0.0f;

        for (int i = 0; i < Internodes.Count; i++)
        {
            var node = Internodes[i];
            if (!node.Alive) continue;
            node.AgeDays += dtDays;

            // Update base pos from parent tip so segments stay stitched seamlessly
            if (node.ParentId > 0)
            {
                var p = FindInternode(node.ParentId);
                if (p != null) node.BasePosCm = p.TipPosCm;
            }

            // Logistic/Gompertz S-curve elongation: dL/dt = k * L * (1 - L / L_max)
            if (node.LengthCm < node.TargetLengthCm)
            {
                float lMax = node.TargetLengthCm;
                float k = (growthRate / MathF.Max(0.2f, lMax)) * 3.2f * carbonSupply;
                float dL = k * MathF.Max(0.08f, node.LengthCm) * (1.0f - node.LengthCm / lMax);
                node.LengthCm = System.Math.Clamp(node.LengthCm + dL, 0.05f, lMax);
            }

            // Tropism steering while lignification < 0.7
            if (node.Lignification < 0.7f)
            {
                Vec3 tip = node.TipPosCm;
                Vec3 parGrad = grid.SampleParGradient(tip);
                float sdf = layout.EvaluateHardscapeSdfCm(tip, out Vec3 surfNormal);

                Vec3 steer = parGrad * Species.Morphogenesis.PhototropismWeight
                           + Vec3.Up * 0.25f;

                // Thigmotropism: hug driftwood surface when within 3.5 cm
                if (Species.Morphogenesis.ThigmotropismWeight > 0.1f && sdf < 3.5f)
                {
                    // Tangent along surface + slight pull toward surface
                    Vec3 tangent = (node.Direction - surfNormal * Vec3.Dot(node.Direction, surfNormal)).Normalized();
                    Vec3 hug = sdf > 0.45f ? (-1f * surfNormal) * 0.65f : surfNormal * 0.35f;
                    steer += (tangent + hug) * Species.Morphogenesis.ThigmotropismWeight;
                }

                // Ground-support tropism: creep along terrain surface instead of diving into soil
                if (!IsEpiphyticOrElevated && node.ParentId > 0)
                {
                    float floorY = grid.SampleTerrainHeightCm(tip.X, tip.Z);
                    if (tip.Y < floorY + 0.8f)
                    {
                        Vec3 terrainNrm = grid.SampleTerrainNormal(tip.X, tip.Z);
                        Vec3 tangent = (node.Direction - terrainNrm * Vec3.Dot(node.Direction, terrainNrm)).Normalized();
                        steer += tangent * 0.7f + terrainNrm * 0.6f;
                    }
                }

                float flex = (1.0f - node.Lignification / 0.7f) * System.Math.Clamp(dtDays * 1.4f, 0.01f, 0.35f);
                node.Direction = Vec3.Lerp(node.Direction, steer.Normalized(), flex).Normalized();

                // Keep inside vivarium bounds (60 x 45 x 60 cm) with comfortable top clearance
                Vec3 nextTip = node.TipPosCm;
                if (nextTip.X < 3f || nextTip.X > 57f || nextTip.Z < 3f || nextTip.Z > 57f || nextTip.Y > 36f)
                {
                    Vec3 inward = new Vec3(30f - tip.X, 22f - tip.Y, 30f - tip.Z).Normalized();
                    node.Direction = Vec3.Lerp(node.Direction, inward, 0.35f).Normalized();
                }
            }

            if (!IsEpiphyticOrElevated && node.ParentId > 0 && node.LengthCm > 0.05f)
            {
                Vec3 curTip = node.TipPosCm;
                float tipFloor = grid.SampleTerrainHeightCm(curTip.X, curTip.Z) + 0.15f;
                if (curTip.Y < tipFloor)
                {
                    float dyNeeded = tipFloor - node.BasePosCm.Y;
                    float dirY = System.Math.Clamp(dyNeeded / node.LengthCm, -0.98f, 0.98f);
                    float horizSq = node.Direction.X * node.Direction.X + node.Direction.Z * node.Direction.Z;
                    if (horizSq > 1e-6f)
                    {
                        float horizScale = MathF.Sqrt(MathF.Max(0f, 1f - dirY * dirY) / horizSq);
                        node.Direction = new Vec3(node.Direction.X * horizScale, dirY, node.Direction.Z * horizScale).Normalized();
                    }
                    else
                    {
                        node.Direction = Vec3.Up;
                    }
                }
            }

            node.Lignification = System.Math.Clamp(node.Lignification + lignRate, 0f, 1f);
        }

        // 3. Bud perception, breaking dormancy, branching, & shade self-pruning
        if (Internodes.Count < maxInternodes && CarbonPool > 0.35f)
        {
            int budCount = Buds.Count;
            for (int i = 0; i < budCount; i++)
            {
                var bud = Buds[i];
                if (!bud.Active) continue;
                var parentNode = FindInternode(bud.ParentInternodeId);
                if (parentNode == null || !parentNode.Alive) { bud.Active = false; continue; }

                // Wait until parent internode reaches 80% target length before bud breaks
                if (parentNode.LengthCm < parentNode.TargetLengthCm * 0.80f) continue;

                Vec3 tip = parentNode.TipPosCm;
                float localPar = grid.SamplePar(tip);

                if (localPar < Species.Morphogenesis.LightCompensationPoint)
                {
                    bud.ShadeTimerDays += dtDays;
                    if (bud.ShadeTimerDays > 6.0f)
                        bud.Active = false; // Self-prune shaded bud
                    continue;
                }
                bud.ShadeTimerDays = 0f;

                float breakRate = bud.IsApical
                    ? 0.9f * carbonSupply
                    : (1.0f - Species.Morphogenesis.ApicalDominance) * 0.55f * carbonSupply;
                bud.Dormancy -= breakRate * dtDays;

                if (bud.Dormancy <= 0f && Internodes.Count < maxInternodes && CarbonPool > 0.28f)
                {
                    bud.Active = false;
                    CarbonPool -= 0.22f;
                    grid.MarkParDirty();

                    Vec3 parGrad = grid.SampleParGradient(tip);
                    Vec3 newDir = Vec3.Lerp(parentNode.Direction, (bud.Direction + parGrad * 0.45f).Normalized(), 0.5f).Normalized();

                    var child = new Internode
                    {
                        Id = _nextNodeId++,
                        ParentId = parentNode.Id,
                        BasePosCm = tip,
                        Direction = newDir,
                        LengthCm = 0.08f,
                        TargetLengthCm = Species.Morphogenesis.InternodeLengthCm * rng.Range(0.85f, 1.15f),
                        RadiusCm = 0.06f,
                        Lignification = 0.0f
                    };
                    Internodes.Add(child);
                    parentNode.ChildIds.Add(child.Id);

                    // Apical bud continues
                    Buds.Add(new Bud
                    {
                        Id = _nextBudId++,
                        ParentInternodeId = child.Id,
                        Direction = newDir,
                        Dormancy = 0.25f,
                        IsApical = true
                    });

                    // Axillary lateral bud
                    if (rng.NextFloat() < Species.Morphogenesis.BranchProbability)
                    {
                        Vec3 side = Vec3.Cross(newDir, MathF.Abs(newDir.Y) < 0.9f ? Vec3.Up : new Vec3(1f, 0f, 0f)).Normalized();
                        if (rng.NextFloat() < 0.5f) side = -1f * side;
                        Vec3 branchDir = (newDir * 0.65f + side * 0.65f + Vec3.Up * 0.25f).Normalized();
                        Buds.Add(new Bud
                        {
                            Id = _nextBudId++,
                            ParentInternodeId = child.Id,
                            Direction = branchDir,
                            Dormancy = 0.65f,
                            IsApical = false
                        });
                    }

                    // Spawn modular organ(s) with golden-angle phyllotaxis so stems stay lush
                    int organCount = Species.Morphogenesis.GrowthMode == "fspm_vascular" ? 2 : 1;
                    for (int k = 0; k < organCount; k++)
                    {
                        float yaw = (Organs.Count * 2.399963f + rng.Range(-0.2f, 0.2f)) % (MathF.PI * 2f);
                        Vec3 offDir = new Vec3(MathF.Cos(yaw), 0.18f + rng.Range(-0.12f, 0.22f), MathF.Sin(yaw)).Normalized();
                        SpawnOrgan(child.Id, offDir, yaw, rng.Range(0.82f, 1.18f));
                    }
                }
            }
        }

        // 4. Bottom-up Pipe Model Radial Thickening (Shinozaki et al., 1964)
        ComputePipeModelRadii(dtDays);
    }

    private void SpawnOrgan(int internodeId, Vec3 offsetDir, float yawRad, float scaleJitter = 1.0f)
    {
        if (string.IsNullOrEmpty(Species.Organs.ArchetypeId) || Species.Organs.ArchetypeId == "none")
            return;

        Organs.Add(new OrganInstance
        {
            Id = _nextOrganId++,
            InternodeId = internodeId,
            ArchetypeId = Species.Organs.ArchetypeId,
            LocalOffsetDir = offsetDir,
            YawRad = yawRad,
            ScaleCm = Species.Organs.OrganScaleCm * scaleJitter,
            AgeDays = 0.01f,
            LifespanDays = Species.Organs.LifespanDays,
            Maturity = 0.01f,
            Turgor = 0.85f,
            Chlorophyll = 0.25f,
            Senescence = 0.0f,
            Attached = true
        });
    }

    public bool TryPruneDistalShoot(DeterministicRng rng)
    {
        // Selective Canopy Pruner grazes a random young non-root internode
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (Internodes.Count <= 3) return false;
            int idx = rng.RangeInt(1, Internodes.Count);
            var node = Internodes[idx];
            if (node.Alive && node.ChildIds.Count == 0)
            {
                node.Alive = false;
                return true;
            }
        }
        return false;
    }

    public void ComputePipeModelRadii(float dtDays)
    {
        float exp = Species.Morphogenesis.PipeExponent;
        float leafRadiusCm = 0.095f;
        float smooth = System.Math.Clamp(dtDays * 2.5f, 0.05f, 1.0f);

        // Traverse reverse topological order (children always have higher indices than parents)
        for (int i = Internodes.Count - 1; i >= 0; i--)
        {
            var node = Internodes[i];
            if (!node.Alive) continue;

            float sumPow = 0f;
            int activeChildren = 0;
            for (int c = 0; c < node.ChildIds.Count; c++)
            {
                var child = FindInternode(node.ChildIds[c]);
                if (child != null && child.Alive)
                {
                    sumPow += MathF.Pow(child.RadiusCm, exp);
                    activeChildren++;
                }
            }

            if (activeChildren == 0)
            {
                float ageFactor = System.Math.Clamp(node.LengthCm / MathF.Max(0.2f, node.TargetLengthCm), 0.25f, 1.0f);
                float targetR = leafRadiusCm * ageFactor;
                node.RadiusCm += (targetR - node.RadiusCm) * smooth;
            }
            else
            {
                float targetR = MathF.Pow(sumPow + MathF.Pow(leafRadiusCm * 0.5f, exp), 1.0f / exp);
                node.RadiusCm += (targetR - node.RadiusCm) * smooth;
            }
        }
    }

    public Internode? FindInternode(int id)
    {
        // Ids are sequential starting at 1
        int approxIdx = id - 1;
        if (approxIdx >= 0 && approxIdx < Internodes.Count && Internodes[approxIdx].Id == id)
            return Internodes[approxIdx];
        for (int i = 0; i < Internodes.Count; i++)
            if (Internodes[i].Id == id) return Internodes[i];
        return null;
    }
}
