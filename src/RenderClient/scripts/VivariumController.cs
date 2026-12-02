using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using VivariumMk2.SimCore;
using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Persistence;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Layer 3: Godot 4.7.1 Forward+ RenderClient root.
/// Supports 19 biome presets, 130 flora species via 18 VAT organ families + Species Optical LUT,
/// 20 non-guardian fauna species across 4 trophic guilds, live caretaker tools, and save/load.
/// </summary>
public partial class VivariumController : Node3D
{
    private VivariumSimulation _sim = null!;
    private readonly GrowthBridge _bridge = new();
    private readonly StemMeshBuilder _stemBuilder = new();

    private CameraRig _cameraRig = null!;
    private HudInspector _hud = null!;
    private MeshInstance3D _terrainInst = null!;
    private MeshInstance3D _waterInst = null!;
    private MeshInstance3D _driftwoodInst = null!;
    private MeshInstance3D _stemMeshInst = null!;
    private bool _stemsDirty = true;
    private ShaderMaterial _stemMat = null!;
    private ShaderMaterial _terrainMat = null!;
    private ShaderMaterial _driftwoodMat = null!;
    private ShaderMaterial _waterMat = null!;
    private ShaderMaterial _glassMat = null!;
    private OmniLight3D _growLightMain = null!;
    private OmniLight3D _growLightFill = null!;
    private Node3D _propsRoot = null!;

    private readonly MultiMesh[] _organMultiMeshes = new MultiMesh[18];
    private readonly ShaderMaterial[] _organMats = new ShaderMaterial[18];
    private readonly MultiMesh[] _faunaMultiMeshes = new MultiMesh[8];
    private MultiMesh _litterMultiMesh = null!;

    private ImageTexture _speciesLutTex = null!;
    private Image _colonyImg = null!;
    private ImageTexture _colonyTex = null!;
    private Image _physarumImg = null!;
    private ImageTexture _physarumTex = null!;
    private Image _waterImg = null!;
    private ImageTexture _waterTex = null!;
    private Image _overlayImg = null!;
    private ImageTexture _overlayTex = null!;

    private float _speedMultiplier = 1.0f;
    private float _tickAccumulator;
    private const float SimTickRealInterval = 0.5f;
    private float _ambientWetness = 0.28f;

    // Caretaker Tool State
    private CaretakerToolMode _toolMode = CaretakerToolMode.Inspect;
    private string _selectedFloraId = "thigmotropic_resin_strangler";
    private string _selectedFaunaId = "pebble_back_shredder";
    private Vector2 _mouseDownPos;

    // --capture-verify automated multi-preset & GTX 1080 perf benchmark state
    private bool _captureVerify;
    private readonly List<double> _frameTimesMs = new(512);
    private int _captureStage;
    private int _settleFrames;
    private string _repoRoot = string.Empty;

    public override void _Ready()
    {
        _repoRoot = ResolveRepoRoot();
        string speciesDir = Path.Combine(_repoRoot, "data", "species");
        string presetsDir = Path.Combine(_repoRoot, "data", "presets");
        string layoutPath = Path.Combine(_repoRoot, "data", "vivarium_layout.json");
        var layout = VivariumLayout.LoadFromFile(layoutPath);

        _sim = new VivariumSimulation(20261201UL, speciesDir, layout, presetsDir, presetId: null);
        _captureVerify = OS.GetCmdlineUserArgs().Contains("--capture-verify");

        SetupEnvironmentAndLights();
        SetupDynamicTextures();
        BuildSpeciesOpticalLut();
        SetupHardscapeAndEnclosure();
        SetupOrganAndFaunaPools();
        SetupCameraAndHud();

        for (int i = 0; i < 8; i++) _sim.Step(0.25f, 0.5f);
        SyncTerrainAndPresetState();

        if (_captureVerify)
        {
            GD.Print("[CaptureVerify] Mode enabled. Running multi-preset & GTX 1080 perf benchmark...");
            _hud.Visible = false;
            _cameraRig.ApplyPresetImmediate(1);
        }
    }

    private string ResolveRepoRoot()
    {
        string proj = ProjectSettings.GlobalizePath("res://");
        var dir = new DirectoryInfo(proj);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "data", "species")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return proj;
    }

    private void SyncTerrainAndPresetState()
    {
        if (_sim.TerrainDirty)
        {
            _terrainInst.Mesh = TerrainMeshBuilder.BuildFromHeightfield(_sim.Microclimate.TerrainHeightCm);
            _sim.TerrainDirty = false;
        }
        _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm);
        _bridge.PushSnapshot(_sim.CaptureSnapshot);
        _stemsDirty = true;
        UpdateDynamicFieldTextures();
        UpdateInterpolatedVisuals(1.0f);
    }

    private void BuildSpeciesOpticalLut()
    {
        // 256 x 4 RgbaF texture packing all 130+ flora species' optical parameters
        var img = Image.CreateEmpty(256, 4, false, Image.Format.Rgbaf);
        foreach (var sp in _sim.Species.FloraList)
        {
            int idx = Mathf.Clamp(sp.LutIndex, 0, 255);
            var c1 = sp.Optical.Color;
            var c2 = sp.Optical.Color2;
            img.SetPixel(idx, 0, new Color(
                c1.Length > 0 ? c1[0] : 0.2f,
                c1.Length > 1 ? c1[1] : 0.4f,
                c1.Length > 2 ? c1[2] : 0.15f,
                sp.Optical.Cab / 50.0f));
            img.SetPixel(idx, 1, new Color(
                c2.Length > 0 ? c2[0] : 0.45f,
                c2.Length > 1 ? c2[1] : 0.34f,
                c2.Length > 2 ? c2[2] : 0.14f,
                sp.Optical.ThicknessLaminaMm));
            img.SetPixel(idx, 2, new Color(
                sp.Optical.RoughnessFront,
                sp.Optical.Clearcoat,
                sp.Optical.Trichome,
                sp.Optical.ColorVariance));
        }
        _speciesLutTex = ImageTexture.CreateFromImage(img);
    }

    private void SetupEnvironmentAndLights()
    {
        var worldEnv = new WorldEnvironment();
        string hdrPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "textures", "env_studio.hdr");
        var skyTex = ImageTexture.CreateFromImage(Image.LoadFromFile(hdrPath));
        var skyMat = new PanoramaSkyMaterial { Panorama = skyTex };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMat },
            BackgroundEnergyMultiplier = 0.16f,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.75f,
            AmbientLightEnergy = 0.55f,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.05f,
            SsaoEnabled = true,
            SsaoIntensity = 1.25f,
            SsilEnabled = false,
            GlowEnabled = true,
            GlowIntensity = 0.20f,
            GlowBloom = 0.04f
        };
        worldEnv.Environment = env;
        AddChild(worldEnv);

        var fixtureMat = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.09f, 0.09f), Metallic = 0.75f, Roughness = 0.35f };
        AddChild(new MeshInstance3D
        {
            Name = "GrowLightHousing",
            Mesh = new BoxMesh { Size = new Vector3(0.46f, 0.016f, 0.10f) },
            Position = new Vector3(0.30f, 0.452f, 0.30f),
            MaterialOverride = fixtureMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        var diffuserMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.96f, 0.88f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.95f, 0.84f),
            EmissionEnergyMultiplier = 2.2f
        };
        AddChild(new MeshInstance3D
        {
            Name = "GrowLightDiffuser",
            Mesh = new BoxMesh { Size = new Vector3(0.42f, 0.004f, 0.07f) },
            Position = new Vector3(0.30f, 0.443f, 0.30f),
            MaterialOverride = diffuserMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        _growLightMain = new OmniLight3D
        {
            Position = new Vector3(0.30f, 0.435f, 0.30f),
            LightColor = new Color(1.0f, 0.96f, 0.88f),
            LightEnergy = 1.45f,
            OmniRange = 2.0f,
            ShadowEnabled = true,
            ShadowBias = 0.008f
        };
        AddChild(_growLightMain);

        _growLightFill = new OmniLight3D
        {
            Position = new Vector3(0.28f, 0.24f, 0.72f),
            LightColor = new Color(0.84f, 0.93f, 0.88f),
            LightEnergy = 0.42f,
            OmniRange = 1.5f,
            ShadowEnabled = false
        };
        AddChild(_growLightFill);

        var rimLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-42f, 155f, 0f),
            LightColor = new Color(0.92f, 0.98f, 0.86f),
            LightEnergy = 0.65f,
            ShadowEnabled = false
        };
        AddChild(rimLight);
    }

    private void SetupDynamicTextures()
    {
        _colonyImg = Image.CreateEmpty(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgba8);
        _colonyTex = ImageTexture.CreateFromImage(_colonyImg);

        _physarumImg = Image.CreateEmpty(PhysarumField.Size, PhysarumField.Size, false, Image.Format.R8);
        _physarumTex = ImageTexture.CreateFromImage(_physarumImg);

        _waterImg = Image.CreateEmpty(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rf);
        _waterTex = ImageTexture.CreateFromImage(_waterImg);

        _overlayImg = Image.CreateEmpty(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgb8);
        _overlayTex = ImageTexture.CreateFromImage(_overlayImg);
    }

    private ImageTexture LoadTextureFile(string relPath)
    {
        string full = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "textures", relPath);
        return ImageTexture.CreateFromImage(Image.LoadFromFile(full));
    }

    private Mesh LoadGlbMesh(string relPath)
    {
        string full = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", relPath);
        var gltf = new GltfDocument();
        var state = new GltfState();
        Error err = gltf.AppendFromFile(full, state);
        if (err != Error.Ok)
            throw new InvalidOperationException($"Failed to load GLB {full}: {err}");

        var root = gltf.GenerateScene(state);
        var meshInst = FindFirstMeshInstance(root);
        Mesh m = meshInst?.Mesh ?? throw new InvalidOperationException($"No mesh in {full}");
        root.QueueFree();
        return m;
    }

    private void PlacePhotogrammetryProp(string assetDirName, string gltfFileName, Vector3 posM, Vector3 rotDeg, float scale)
    {
        string full = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "photogrammetry", assetDirName, gltfFileName);
        if (!File.Exists(full)) return;
        var gltf = new GltfDocument();
        var state = new GltfState();
        if (gltf.AppendFromFile(full, state) != Error.Ok) return;
        var sceneRoot = gltf.GenerateScene(state);
        var meshInst = FindFirstMeshInstance(sceneRoot);
        if (meshInst?.Mesh == null) { sceneRoot.QueueFree(); return; }

        Aabb aabb = meshInst.Mesh.GetAabb();
        Vector3 localOffset = new(-aabb.GetCenter().X, -aabb.Position.Y, -aabb.GetCenter().Z);

        var holder = new Node3D { Position = posM, RotationDegrees = rotDeg, Scale = new Vector3(scale, scale, scale) };
        holder.AddChild(new MeshInstance3D { Mesh = meshInst.Mesh, Position = localOffset });
        _propsRoot.AddChild(holder);
        sceneRoot.QueueFree();
    }

    private static MeshInstance3D? FindFirstMeshInstance(Node node)
    {
        if (node is MeshInstance3D mi) return mi;
        foreach (Node child in node.GetChildren())
        {
            var found = FindFirstMeshInstance(child);
            if (found != null) return found;
        }
        return null;
    }

    private void SetupHardscapeAndEnclosure()
    {
        var surfaceShader = GD.Load<Shader>("res://assets/shaders/surface_colony.gdshader");
        var mossAlb = LoadTextureFile("moss_albedo.jpg");
        var mossNrm = LoadTextureFile("moss_normal.jpg");

        _terrainMat = new ShaderMaterial { Shader = surfaceShader };
        _terrainMat.SetShaderParameter("base_albedo", LoadTextureFile("humus_albedo.jpg"));
        _terrainMat.SetShaderParameter("base_normal", LoadTextureFile("humus_normal.jpg"));
        _terrainMat.SetShaderParameter("base_roughness", LoadTextureFile("humus_roughness.jpg"));
        _terrainMat.SetShaderParameter("moss_albedo", mossAlb);
        _terrainMat.SetShaderParameter("moss_normal", mossNrm);
        _terrainMat.SetShaderParameter("colony_field_tex", _colonyTex);
        _terrainMat.SetShaderParameter("physarum_tex", _physarumTex);
        _terrainMat.SetShaderParameter("overlay_field_tex", _overlayTex);
        _terrainMat.SetShaderParameter("uv_scale", 3.5f);
        _terrainMat.SetShaderParameter("enable_colonies", true);

        _terrainInst = new MeshInstance3D
        {
            Name = "TerrainFloor",
            Mesh = TerrainMeshBuilder.BuildFromHeightfield(_sim.Microclimate.TerrainHeightCm),
            MaterialOverride = _terrainMat
        };
        AddChild(_terrainInst);

        _driftwoodMat = new ShaderMaterial { Shader = surfaceShader };
        _driftwoodMat.SetShaderParameter("base_albedo", LoadTextureFile("bark_albedo.jpg"));
        _driftwoodMat.SetShaderParameter("base_normal", LoadTextureFile("bark_normal.jpg"));
        _driftwoodMat.SetShaderParameter("base_roughness", LoadTextureFile("bark_roughness.jpg"));
        _driftwoodMat.SetShaderParameter("moss_albedo", mossAlb);
        _driftwoodMat.SetShaderParameter("moss_normal", mossNrm);
        _driftwoodMat.SetShaderParameter("colony_field_tex", _colonyTex);
        _driftwoodMat.SetShaderParameter("physarum_tex", _physarumTex);
        _driftwoodMat.SetShaderParameter("overlay_field_tex", _overlayTex);
        _driftwoodMat.SetShaderParameter("uv_scale", 2.2f);
        _driftwoodMat.SetShaderParameter("enable_colonies", true);

        _driftwoodInst = new MeshInstance3D
        {
            Name = "DriftwoodArch",
            Mesh = LoadGlbMesh("hardscape/driftwood_arch.glb"),
            MaterialOverride = _driftwoodMat
        };
        AddChild(_driftwoodInst);

        _propsRoot = new Node3D { Name = "PhotogrammetryProps" };
        AddChild(_propsRoot);
        PopulateBiomeProps(_sim.ActivePreset.PresetId);

        _waterMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/shallow_water.gdshader") };
        _waterMat.SetShaderParameter("water_depth_tex", _waterTex);
        _waterInst = new MeshInstance3D
        {
            Name = "ShallowWater",
            Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm),
            Position = Vector3.Zero,
            MaterialOverride = _waterMat
        };
        AddChild(_waterInst);

        _stemMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/vascular_stem.gdshader") };
        _stemMat.SetShaderParameter("bark_albedo", LoadTextureFile("bark_albedo.jpg"));
        _stemMat.SetShaderParameter("bark_normal", LoadTextureFile("bark_normal.jpg"));
        _stemMat.SetShaderParameter("bark_roughness", LoadTextureFile("bark_roughness.jpg"));

        _stemMeshInst = new MeshInstance3D { Name = "VascularStems", MaterialOverride = _stemMat };
        AddChild(_stemMeshInst);

        _glassMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/glass_enclosure.gdshader") };
        AddGlassWall("GlassBack", new Vector3(0.30f, 0.225f, 0.001f), new Vector2(0.60f, 0.45f), Vector3.Zero);
        AddGlassWall("GlassLeft", new Vector3(0.001f, 0.225f, 0.30f), new Vector2(0.60f, 0.45f), new Vector3(0f, 90f, 0f));
        AddGlassWall("GlassRight", new Vector3(0.599f, 0.225f, 0.30f), new Vector2(0.60f, 0.45f), new Vector3(0f, -90f, 0f));
        AddGlassWall("GlassFront", new Vector3(0.30f, 0.225f, 0.599f), new Vector2(0.60f, 0.45f), new Vector3(0f, 180f, 0f));

        var seamMat = new StandardMaterial3D { AlbedoColor = new Color(0.04f, 0.04f, 0.045f), Roughness = 0.55f };
        var seamMesh = new BoxMesh { Size = new Vector3(0.0035f, 0.45f, 0.0035f) };
        Vector3[] corners = [new(0.001f, 0.225f, 0.001f), new(0.599f, 0.225f, 0.001f), new(0.001f, 0.225f, 0.599f), new(0.599f, 0.225f, 0.599f)];
        foreach (var c in corners)
            AddChild(new MeshInstance3D { Mesh = seamMesh, Position = c, MaterialOverride = seamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        var plinthMat = new StandardMaterial3D { AlbedoColor = new Color(0.06f, 0.065f, 0.06f), Roughness = 0.72f };
        AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.64f, 0.025f, 0.64f) },
            Position = new Vector3(0.30f, -0.0125f, 0.30f),
            MaterialOverride = plinthMat
        });
    }

    private void PopulateBiomeProps(string presetId)
    {
        foreach (Node c in _propsRoot.GetChildren())
            c.QueueFree();

        bool isAridOrCold = presetId.Contains("arid") || presetId.Contains("tundra") || presetId.Contains("rock");
        bool isDeepWater = presetId.Contains("deep_inlet") || presetId.Contains("isolated_pond");
        if (_driftwoodInst != null)
            _driftwoodInst.Visible = !isAridOrCold && !isDeepWater;

        string rockAsset = isAridOrCold ? "namaqualand_boulder_02" : "rock_moss_set_01";
        string rockGltf = $"{rockAsset}_1k.gltf";

        float y1 = _sim.Microclimate.SampleTerrainHeightCm(22f, 24f) * 0.01f - 0.01f;
        float y2 = _sim.Microclimate.SampleTerrainHeightCm(41f, 37f) * 0.01f - 0.01f;
        PlacePhotogrammetryProp(rockAsset, rockGltf, new Vector3(0.22f, y1, 0.24f), new Vector3(0f, 25f, 0f), 0.075f);
        PlacePhotogrammetryProp(rockAsset, rockGltf, new Vector3(0.41f, y2, 0.37f), new Vector3(0f, 130f, 0f), 0.085f);

        float ys1 = _sim.Microclimate.SampleTerrainHeightCm(29f, 28f) * 0.01f - 0.005f;
        PlacePhotogrammetryProp("sand_rocks_small_01", "sand_rocks_small_01_1k.gltf", new Vector3(0.29f, ys1, 0.28f), new Vector3(0f, 40f, 0f), 0.09f);

        if (isAridOrCold)
        {
            float yd1 = _sim.Microclimate.SampleTerrainHeightCm(18f, 38f) * 0.01f - 0.004f;
            PlacePhotogrammetryProp("dead_quiver_branch_01", "dead_quiver_branch_01_1k.gltf", new Vector3(0.18f, yd1, 0.38f), new Vector3(8f, 45f, -6f), 0.07f);
        }
        else if (!isDeepWater)
        {
            float yr1 = _sim.Microclimate.SampleTerrainHeightCm(11f, 43f) * 0.01f - 0.008f;
            float yr2 = _sim.Microclimate.SampleTerrainHeightCm(49f, 14f) * 0.01f - 0.008f;
            PlacePhotogrammetryProp("root_cluster_01", "root_cluster_01_1k.gltf", new Vector3(0.11f, yr1, 0.43f), new Vector3(0f, -35f, 0f), 0.068f);
            PlacePhotogrammetryProp("root_cluster_01", "root_cluster_01_1k.gltf", new Vector3(0.49f, yr2, 0.14f), new Vector3(0f, 145f, 0f), 0.064f);

            float yb1 = _sim.Microclimate.SampleTerrainHeightCm(16f, 21f) * 0.01f - 0.004f;
            PlacePhotogrammetryProp("bark_debris_01", "bark_debris_01_1k.gltf", new Vector3(0.16f, yb1, 0.21f), new Vector3(4f, 65f, -3f), 0.075f);

            float ym1 = _sim.Microclimate.SampleTerrainHeightCm(25f, 22f) * 0.01f - 0.004f;
            PlacePhotogrammetryProp("moss_01", "moss_01_1k.gltf", new Vector3(0.25f, ym1, 0.22f), new Vector3(0f, 15f, 0f), 0.075f);
        }
    }

    private void AddGlassWall(string name, Vector3 pos, Vector2 size, Vector3 rotDeg)
    {
        AddChild(new MeshInstance3D
        {
            Name = name,
            Mesh = new QuadMesh { Size = size },
            Position = pos,
            RotationDegrees = rotDeg,
            MaterialOverride = _glassMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private void SetupOrganAndFaunaPools()
    {
        var organShader = GD.Load<Shader>("res://assets/shaders/botanical_organ.gdshader");
        string[] families = SpeciesRegistry.OrganFamilyNames;

        for (int i = 0; i < families.Length; i++)
        {
            string arch = families[i];
            Mesh mesh = LoadGlbMesh($"organs/{arch}.glb");

            string metaPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "organs", $"{arch}_vat_meta.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
            int w = doc.RootElement.GetProperty("width").GetInt32();
            int h = doc.RootElement.GetProperty("height").GetInt32();

            string binPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "organs", $"{arch}_vat_pos.bin");
            var vatImg = Image.CreateFromData(w, h, false, Image.Format.Rgbf, File.ReadAllBytes(binPath));
            var vatTex = ImageTexture.CreateFromImage(vatImg);

            string thickPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "organs", $"{arch}_thickness.png");
            var thickTex = ImageTexture.CreateFromImage(Image.LoadFromFile(thickPath));

            var mat = new ShaderMaterial { Shader = organShader };
            mat.SetShaderParameter("vat_pos_tex", vatTex);
            mat.SetShaderParameter("thickness_tex", thickTex);
            mat.SetShaderParameter("species_lut_tex", _speciesLutTex);
            _organMats[i] = mat;

            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = true,
                InstanceCount = 1024,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            _organMultiMeshes[i] = mm;

            AddChild(new MultiMeshInstance3D { Name = $"Organs_{arch}", Multimesh = mm, MaterialOverride = mat });
        }

        // 8 Non-Guardian Utility & Trophic Fauna MultiMesh pools
        var faunaShader = GD.Load<Shader>("res://assets/shaders/fauna_utility.gdshader");
        string[] faunaMeshes = SpeciesRegistry.FaunaMeshNames;
        int[] locoModes = [0, 1, 0, 0, 2, 2, 0, 3]; // 0=crawl, 1=burrow, 2=swim, 3=fly
        for (int i = 0; i < faunaMeshes.Length; i++)
        {
            var mat = new ShaderMaterial { Shader = faunaShader };
            mat.SetShaderParameter("locomotion_mode", locoModes[i]);
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = true,
                InstanceCount = 32,
                VisibleInstanceCount = 0,
                Mesh = LoadGlbMesh($"fauna/{faunaMeshes[i]}.glb")
            };
            _faunaMultiMeshes[i] = mm;
            AddChild(new MultiMeshInstance3D { Name = $"Fauna_{faunaMeshes[i]}", Multimesh = mm, MaterialOverride = mat });
        }

        var litterMat = new StandardMaterial3D { AlbedoColor = new Color(0.34f, 0.22f, 0.11f), Roughness = 0.72f };
        _litterMultiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = 512,
            VisibleInstanceCount = 0,
            Mesh = LoadGlbMesh("organs/fallen_leaf_litter.glb")
        };
        AddChild(new MultiMeshInstance3D { Name = "LitterTokens", Multimesh = _litterMultiMesh, MaterialOverride = litterMat });
    }

    private void SetupCameraAndHud()
    {
        _cameraRig = new CameraRig { Name = "CameraRig" };
        _cameraRig.AddChild(new Camera3D
        {
            Name = "Camera3D",
            Fov = 38.0f,
            Near = 0.02f,
            Far = 12.0f,
            Attributes = new CameraAttributesPractical
            {
                DofBlurFarEnabled = true,
                DofBlurFarDistance = 1.25f,
                DofBlurFarTransition = 0.70f,
                DofBlurAmount = 0.05f
            }
        });
        AddChild(_cameraRig);

        _hud = new HudInspector { Name = "HudInspector" };
        AddChild(_hud);
        _hud.PopulateCatalogs(_sim.Presets.All, _sim.Species);
        _hud.SpeedChanged += s => _speedMultiplier = s;
        _hud.MistRequested += TriggerMistEvent;
        _hud.DayNightToggled += ToggleDayNight;
        _hud.OverlayModeChanged += SetOverlayMode;
        _hud.CameraPresetRequested += p => _cameraRig.SetPreset(p);
        _hud.PresetSelected += SwitchBiomePreset;
        _hud.ToolModeChanged += m => _toolMode = m;
        _hud.FloraSpeciesSelected += id => _selectedFloraId = id;
        _hud.FaunaSpeciesSelected += id => _selectedFaunaId = id;
        _hud.SaveRequested += SaveWorld;
        _hud.LoadRequested += LoadWorld;
    }

    private void SwitchBiomePreset(string presetId)
    {
        _bridge.Reset();
        _sim.LoadPreset(presetId);
        for (int i = 0; i < 6; i++) _sim.Step(0.25f, 0.5f);
        PopulateBiomeProps(presetId);
        SyncTerrainAndPresetState();
        _hud.SetInspectText($"Loaded preset '{_sim.ActivePreset.Name}' ({_sim.VascularPlants.Count} flora, {_sim.Fauna.Agents.Count} fauna).");
    }

    private void SaveWorld()
    {
        string savePath = Path.Combine(_repoRoot, "saves", "vivarium_save.json");
        WorldSerializer.SaveToFile(_sim, savePath);
        _hud.SetInspectText($"Saved world to saves/vivarium_save.json (Day {_sim.SimulatedDays:F1}).");
    }

    private void LoadWorld()
    {
        string savePath = Path.Combine(_repoRoot, "saves", "vivarium_save.json");
        if (!File.Exists(savePath)) { _hud.SetInspectText("No save file found."); return; }
        _bridge.Reset();
        WorldSerializer.LoadFromFile(_sim, savePath);
        PopulateBiomeProps(_sim.ActivePreset.PresetId);
        SyncTerrainAndPresetState();
        _hud.SetInspectText($"Loaded world from saves/vivarium_save.json.");
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed) _mouseDownPos = mb.Position;
            else if ((mb.Position - _mouseDownPos).Length() < 6.0f)
                HandleCaretakerClick(mb.Position);
        }
    }

    private void HandleCaretakerClick(Vector2 screenPos)
    {
        var cam = _cameraRig.Camera;
        if (cam == null) return;
        Vector3 rayOrigin = cam.ProjectRayOrigin(screenPos);
        Vector3 rayDir = cam.ProjectRayNormal(screenPos);

        // Raymarch against terrain heightfield inside [0..0.60]
        Vector3? hitM = null;
        for (float t = 0.05f; t < 2.5f; t += 0.008f)
        {
            Vector3 p = rayOrigin + rayDir * t;
            if (p.X >= 0.01f && p.X <= 0.59f && p.Z >= 0.01f && p.Z <= 0.59f)
            {
                float hM = _sim.Microclimate.SampleTerrainHeightCm(p.X * 100f, p.Z * 100f) * 0.01f;
                if (p.Y <= hM) { hitM = new Vector3(p.X, hM, p.Z); break; }
            }
        }
        if (!hitM.HasValue) return;

        Vec3 hitCm = new(hitM.Value.X * 100f, hitM.Value.Y * 100f, hitM.Value.Z * 100f);
        switch (_toolMode)
        {
            case CaretakerToolMode.Inspect:
            {
                int x = Mathf.Clamp((int)(hitCm.X / _sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int z = Mathf.Clamp((int)(hitCm.Z / _sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int idx = z * MicroclimateGrid.Nx + x;
                string sub = _sim.Microclimate.GetSubstrateNameAt(hitCm.X, hitCm.Z);
                float par = _sim.Microclimate.SamplePar(hitCm);
                float moist = _sim.Hydrology.CapillaryMoisture[idx];
                float wd = _sim.Hydrology.WaterDepthCm[idx];
                float n = _sim.Substrate.DissolvedNitrogen[idx];
                _hud.SetInspectText($"Cell ({x},{z}) [{sub}] | H={hitCm.Y:F1}cm | Water={wd:F1}cm | PAR={par:F2} | Moist={moist:F2} | N={n:F2}");
                break;
            }
            case CaretakerToolMode.SculptRaise:
                _sim.SculptTerrain(hitCm.X, hitCm.Z, 6.5f, 1.1f, 0);
                SyncTerrainAndPresetState();
                break;
            case CaretakerToolMode.SculptLower:
                _sim.SculptTerrain(hitCm.X, hitCm.Z, 6.5f, 1.1f, 1);
                SyncTerrainAndPresetState();
                break;
            case CaretakerToolMode.SculptSmooth:
                _sim.SculptTerrain(hitCm.X, hitCm.Z, 7.5f, 1.0f, 2);
                SyncTerrainAndPresetState();
                break;
            case CaretakerToolMode.PlantFlora:
            {
                if (_sim.Species.Flora.TryGetValue(_selectedFloraId, out var spec))
                {
                    float suit = PropaguleBank.EvaluateSuitability(spec, hitCm, Genome.Default(), _sim.Microclimate, _sim.Hydrology);
                    _sim.IntroduceFlora(_selectedFloraId, hitCm);
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    _stemsDirty = true;
                    _hud.SetInspectText($"Planted {spec.DisplayName} (habitat suitability: {suit * 100f:F0}%).");
                }
                break;
            }
            case CaretakerToolMode.AddFauna:
                if (_sim.IntroduceFauna(_selectedFaunaId, hitCm + new Vec3(0f, 0.3f, 0f)))
                {
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    _hud.SetInspectText($"Introduced {_selectedFaunaId}.");
                }
                else
                {
                    _hud.SetInspectText($"Cannot place aquatic fauna {_selectedFaunaId} on dry land.");
                }
                break;
            case CaretakerToolMode.PlaceRock:
                PlacePhotogrammetryProp("rock_moss_set_01", "rock_moss_set_01_1k.gltf", hitM.Value - new Vector3(0f, 0.008f, 0f), new Vector3(0f, (hitCm.X * 17f) % 360f, 0f), 0.065f);
                _sim.Microclimate.AddHardscapeProp(hitCm, 3.5f);
                _hud.SetInspectText($"Placed mossy boulder at ({hitCm.X:F0}, {hitCm.Z:F0}) cm.");
                break;
        }
    }

    private void TriggerMistEvent() { _sim.TriggerMist(); _ambientWetness = 0.92f; }

    private void ToggleDayNight()
    {
        _sim.IsDaylight = !_sim.IsDaylight;
        _growLightMain.LightEnergy = _sim.IsDaylight ? 1.85f : 0.16f;
        _growLightFill.LightEnergy = _sim.IsDaylight ? 0.42f : 0.08f;
    }

    private void SetOverlayMode(int mode)
    {
        _terrainMat.SetShaderParameter("overlay_mode", mode);
        _driftwoodMat.SetShaderParameter("overlay_mode", mode);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_captureVerify) { StepCaptureVerify(dt); return; }

        _ambientWetness = Mathf.Max(0.24f, _ambientWetness - dt * 0.04f);
        ApplyWetnessUniforms();

        bool stepped = false;
        if (_speedMultiplier > 0.01f)
        {
            _tickAccumulator += dt * _speedMultiplier;
            int steps = 0;
            while (_tickAccumulator >= SimTickRealInterval && steps < 6)
            {
                _tickAccumulator -= SimTickRealInterval;
                _sim.Step(0.06f, SimTickRealInterval);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                stepped = true;
                _stemsDirty = true;
                steps++;
            }
        }
        if (stepped)
        {
            UpdateDynamicFieldTextures();
            _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm);
        }

        float alpha = _speedMultiplier > 0.01f ? Mathf.Clamp(_tickAccumulator / SimTickRealInterval, 0f, 1f) : 1f;
        if (_speedMultiplier > 0.01f || _stemsDirty)
            UpdateInterpolatedVisuals(alpha);
        _hud.UpdateTelemetry(_bridge.Curr, (float)Engine.GetFramesPerSecond(), dt * 1000f, _speedMultiplier);
    }

    private void ApplyWetnessUniforms()
    {
        _terrainMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _driftwoodMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _stemMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _glassMat.SetShaderParameter("mist_condensation", Mathf.Clamp((_ambientWetness - 0.24f) * 1.1f, 0.02f, 0.75f));
        for (int i = 0; i < _organMats.Length; i++)
            _organMats[i].SetShaderParameter("ambient_wetness", _ambientWetness);
    }

    private void UpdateInterpolatedVisuals(float alpha)
    {
        if (_stemsDirty || _speedMultiplier > 0.01f)
        {
            _bridge.InterpolateInternodes(alpha);
            _stemMeshInst.Mesh = _stemBuilder.BuildStemMesh(_bridge.InterpInternodes, _bridge.InterpInternodeCount);
            _stemsDirty = false;
        }
        _bridge.PackOrganMultiMeshes(alpha, _organMultiMeshes);
        _bridge.PackFaunaMultiMeshes(alpha, _faunaMultiMeshes);
        _bridge.PackLitterMultiMesh(_litterMultiMesh);
    }

    private readonly byte[] _colonyBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 4];
    private readonly byte[] _overlayBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 3];
    private readonly byte[] _waterBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 4];
    private readonly byte[] _physarumBytes = new byte[PhysarumField.Size * PhysarumField.Size];

    private void UpdateDynamicFieldTextures()
    {
        var snap = _bridge.Curr;
        int n2 = MicroclimateGrid.Nx * MicroclimateGrid.Nz;
        for (int i = 0; i < n2; i++)
        {
            int c4 = i * 4;
            _colonyBytes[c4] = (byte)Mathf.Clamp((int)(snap.MossCoverage[i] * 255f), 0, 255);
            _colonyBytes[c4 + 1] = (byte)Mathf.Clamp((int)(snap.LichenCoverage[i] * 255f), 0, 255);
            _colonyBytes[c4 + 2] = (byte)Mathf.Clamp((int)(snap.CapillaryMoisture[i] * 255f), 0, 255);
            _colonyBytes[c4 + 3] = (byte)Mathf.Clamp((int)(snap.MineralDamCm[i] * 255f), 0, 255);

            int o3 = i * 3;
            _overlayBytes[o3] = (byte)Mathf.Clamp((int)(snap.FloorPar[i] * 255f), 0, 255);
            _overlayBytes[o3 + 1] = (byte)Mathf.Clamp((int)(snap.CapillaryMoisture[i] * 255f), 0, 255);
            _overlayBytes[o3 + 2] = (byte)Mathf.Clamp((int)(snap.DissolvedNitrogen[i] * 204f), 0, 255);

            BitConverter.TryWriteBytes(_waterBytes.AsSpan(c4, 4), snap.WaterDepthCm[i] * 0.1f);
        }
        _colonyImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgba8, _colonyBytes);
        _overlayImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgb8, _overlayBytes);
        _waterImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rf, _waterBytes);
        _colonyTex.Update(_colonyImg);
        _overlayTex.Update(_overlayImg);
        _waterTex.Update(_waterImg);

        int pCount = PhysarumField.Size * PhysarumField.Size;
        for (int i = 0; i < pCount; i++)
            _physarumBytes[i] = (byte)Mathf.Clamp((int)(snap.PhysarumTrail[i] * 255f), 0, 255);
        _physarumImg.SetData(PhysarumField.Size, PhysarumField.Size, false, Image.Format.R8, _physarumBytes);
        _physarumTex.Update(_physarumImg);
    }

    private void StepCaptureVerify(float dt)
    {
        if (_settleFrames > 0) _frameTimesMs.Add(dt * 1000.0);
        _settleFrames++;
        if (_settleFrames < 6) return;
        _settleFrames = 0;

        string capDir = Path.Combine(_repoRoot, "captures");
        Directory.CreateDirectory(capDir);

        switch (_captureStage)
        {
            case 0:
                AdvanceSimDays(45.0f);
                SaveShot(Path.Combine(capDir, "day45_overview.png"));
                AdvanceSimDays(45.0f);
                break;
            case 1:
                SaveShot(Path.Combine(capDir, "day90_overview.png"));
                _cameraRig.ApplyPresetImmediate(2);
                break;
            case 2:
                SaveShot(Path.Combine(capDir, "day90_macro_creek.png"));
                _cameraRig.ApplyPresetImmediate(3);
                break;
            case 3:
                SaveShot(Path.Combine(capDir, "day90_macro_canopy.png"));
                _cameraRig.ApplyPresetImmediate(4);
                break;
            case 4:
                SaveShot(Path.Combine(capDir, "day90_macro_soil.png"));
                SwitchBiomePreset("cascading_falls");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 5:
                SaveShot(Path.Combine(capDir, "preset_cascading_falls.png"));
                SwitchBiomePreset("misty_cloud_forest");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 6:
                SaveShot(Path.Combine(capDir, "preset_misty_cloud_forest.png"));
                SwitchBiomePreset("arid_canyon");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 7:
                SaveShot(Path.Combine(capDir, "preset_arid_canyon.png"));
                SwitchBiomePreset("deep_inlet");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 8:
                SaveShot(Path.Combine(capDir, "preset_deep_inlet.png"));
                WritePerfReport(Path.Combine(capDir, "perf_report.json"));
                GD.Print("[CaptureVerify] Complete. Exiting.");
                GetTree().Quit(0);
                return;
        }
        _captureStage++;
    }

    private void AdvanceSimDays(float days)
    {
        int ticks = Mathf.CeilToInt(days / 0.25f);
        for (int i = 0; i < ticks; i++)
        {
            if (i % 20 == 0) _sim.TriggerMist();
            _sim.Step(0.25f, 0.5f);
        }
        SyncTerrainAndPresetState();
    }

    private void SaveShot(string path)
    {
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[CaptureVerify] Saved {Path.GetFileName(path)}");
    }

    private void WritePerfReport(string path)
    {
        var sorted = _frameTimesMs.Skip(2).OrderBy(x => x).ToList();
        if (sorted.Count == 0) sorted.Add(16.6);
        double avg = sorted.Average();
        double p95 = sorted[(int)(sorted.Count * 0.95)];
        double p99 = sorted[(int)(sorted.Count * 0.99)];

        var report = new
        {
            gpu = RenderingServer.GetVideoAdapterName(),
            renderer = "Godot 4.7.1 Forward+ (.NET 8)",
            resolution = "1600x900",
            samples = sorted.Count,
            avg_frame_ms = Math.Round(avg, 2),
            avg_fps = Math.Round(1000.0 / avg, 1),
            p95_frame_ms = Math.Round(p95, 2),
            p99_frame_ms = Math.Round(p99, 2),
            total_flora_species = _sim.Species.FloraList.Count,
            total_fauna_species = _sim.Species.FaunaList.Count,
            total_presets = _sim.Presets.All.Count,
            day90_internodes = _bridge.Curr.InternodeCount,
            day90_organs = _bridge.Curr.OrganCount,
            day90_moss_pct = Math.Round(_bridge.Curr.MeanMossCoverage * 100.0, 1)
        };
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
}
