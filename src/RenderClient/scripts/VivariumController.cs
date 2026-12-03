using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using VivariumMk2.RenderClient.UI;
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
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Layer 3: Godot 4.7.1 Forward+ RenderClient for the 8.0 m Seed-Generated Floating Hexagonal Island
/// with Corner Pilot Trees, 19 biome presets, 130 flora (18 VAT families + Optical LUT), and 20 non-guardian fauna.
/// </summary>
public partial class VivariumController : Node3D
{
    private const float S = HexDomain.SimUnitsToMeters; // 8.0 / 60.0 = 0.133333 m/unit

    private VivariumSimulation _sim = null!;
    private readonly GrowthBridge _bridge = new();
    private readonly StemMeshBuilder _stemBuilder = new();

    private CameraRig _cameraRig = null!;
    private CanvasLayer _uiLayer = null!;
    private UiRoot _ui = null!;
    private ToolOverlayRenderer _overlay = null!;
    private Godot.Environment _worldEnv = null!;
    private MeshInstance3D _terrainInst = null!;
    private MeshInstance3D _undersideInst = null!;
    private MeshInstance3D _waterInst = null!;
    private MeshInstance3D _pilotWoodInst = null!;
    private MultiMeshInstance3D _pilotCanopyInst = null!;
    private ShaderMaterial _pilotWoodMat = null!;
    private ShaderMaterial _pilotCanopyMat = null!;
    private ShaderMaterial _voidSkyMat = null!;
    private readonly Dictionary<PilotSprigType, Mesh> _pilotSprigMeshes = new();
    private MeshInstance3D _stemMeshInst = null!;
    private bool _stemsDirty = true;

    private ShaderMaterial _stemMat = null!;
    private ShaderMaterial _terrainMat = null!;
    private ShaderMaterial _waterMat = null!;
    private DirectionalLight3D _sunLight = null!;
    private DirectionalLight3D _skyFill = null!;
    private DirectionalLight3D _rimLight = null!;
    private Node3D _propsRoot = null!;

    private readonly MultiMesh[] _organMultiMeshes = new MultiMesh[18];
    private readonly ShaderMaterial[] _organMats = new ShaderMaterial[18];
    private readonly MultiMesh[] _faunaMultiMeshes = new MultiMesh[8];
    private MultiMesh _litterMultiMesh = null!;
    private Node3D _speciesFloraRoot = null!;
    private ShaderMaterial _speciesFloraMat = null!;
    private readonly Dictionary<string, MultiMesh> _speciesFloraMeshes = new(StringComparer.Ordinal);
    private readonly List<ShaderMaterial> _speciesPbrMats = new(16);
    private readonly Dictionary<string, ImageTexture> _texCache = new(StringComparer.OrdinalIgnoreCase);
    private ImageTexture _defaultBarkAlb = null!;
    private ImageTexture _defaultBarkNrm = null!;

    private ImageTexture _speciesLutTex = null!;
    private Image _colonyImg = null!;
    private ImageTexture _colonyTex = null!;
    private Image _physarumImg = null!;
    private ImageTexture _physarumTex = null!;
    private Image _waterImg = null!;
    private ImageTexture _waterTex = null!;
    private Image _overlayImg = null!;
    private ImageTexture _overlayTex = null!;

    private readonly byte[] _colonyBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 4];
    private readonly byte[] _overlayBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 3];
    private readonly byte[] _waterBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 4];
    private readonly byte[] _physarumBytes = new byte[PhysarumField.Size * PhysarumField.Size];

    private float _speedMultiplier = 1.0f;
    private bool _paused;
    private float _tickAccumulator;
    private const float SimTickRealInterval = 0.5f;
    private float _ambientWetness = 0.28f;

    private CaretakerToolKind _toolMode = CaretakerToolKind.Inspect;
    private string _selectedFloraId = "thigmotropic_resin_strangler";
    private string _selectedFaunaId = "pebble_back_shredder";
    private float _sculptRadiusM = 0.65f;
    private float _waterRadiusM = 0.45f;
    private float _nutrientRadiusM = 0.50f;
    private float _rockScale = 0.70f;
    private float _rockHeadingRad;
    private int _overlayMode;
    private string? _currentSaveName;
    private bool _ssaoEnabled = true;
    private bool _glowEnabled = true;
    private int _maxFps = 60;

    private WorldHit _hoverHit = WorldHit.None;
    private WorldHit _selectedHit = WorldHit.None;
    private string? _hoverPreviewError;
    private float _hoverSuitability;
    private bool _strokeActive;
    private double _strokeAccum;
    private Mesh? _rockGhostMesh;
    private readonly List<PlacedPropRecord> _placedRocks = new();
    private int _nextRockId = 1;
    private readonly List<EcoHistoryPoint> _history = new();
    private double _lastHistoryDay = -1.0;

    private static readonly float[] SpeedSteps = [1f, 10f, 50f, 100f];
    private int _speedIndex;

    private bool _captureVerify;
    private bool _lookdevMode;
    private Node3D? _lookdevRoot;
    private readonly List<double> _frameTimesMs = new(512);
    private int _captureStage;
    private int _settleFrames;
    private string _repoRoot = string.Empty;

    public VivariumSimulation Sim => _sim;
    public CameraRig CameraRig => _cameraRig;
    public GrowthBridge Bridge => _bridge;
    public List<EcoHistoryPoint> History => _history;
    public CaretakerToolKind ActiveTool => _toolMode;
    public string SelectedFloraId => _selectedFloraId;
    public string SelectedFaunaId => _selectedFaunaId;
    public WorldHit HoverHit => _hoverHit;
    public WorldHit SelectedHit => _selectedHit;
    public string? HoverPreviewError => _hoverPreviewError;
    public float HoverSuitability => _hoverSuitability;
    public float SculptRadiusM => _sculptRadiusM;
    public float WaterRadiusM => _waterRadiusM;
    public float NutrientRadiusM => _nutrientRadiusM;
    public float RockScale => _rockScale;
    public float RockHeadingRad => _rockHeadingRad;
    public float SpeedMultiplier => _speedMultiplier;
    public bool Paused => _paused;
    public int OverlayMode => _overlayMode;
    public string? CurrentSaveName => _currentSaveName;
    public string RepoRoot => _repoRoot;
    public bool SsaoEnabled => _ssaoEnabled;
    public bool GlowEnabled => _glowEnabled;
    public int MaxFps => _maxFps;

    public event Action<CaretakerToolKind>? ToolChanged;
    public event Action<WorldHit>? SelectionChanged;
    public event Action? WorldChanged;

    public override void _Ready()
    {
        _repoRoot = ResolveRepoRoot();
        string speciesDir = Path.Combine(_repoRoot, "data", "species");
        string presetsDir = Path.Combine(_repoRoot, "data", "presets");
        string layoutPath = Path.Combine(_repoRoot, "data", "vivarium_layout.json");
        var layout = VivariumLayout.LoadFromFile(layoutPath);

        _sim = new VivariumSimulation(20261202UL, speciesDir, layout, presetsDir, presetId: null);
        _captureVerify = OS.GetCmdlineUserArgs().Contains("--capture-verify");
        _lookdevMode = OS.GetCmdlineUserArgs().Contains("--lookdev");

        SetupEnvironmentAndLights();
        SetupDynamicTextures();
        BuildSpeciesOpticalLut();
        SetupIslandAndPilotTree();
        SetupOrganAndFaunaPools();
        SetupCameraAndHud();

        for (int i = 0; i < 8; i++) _sim.Step(0.25f, 0.5f);
        SyncTerrainAndPresetState();
        RecordHistory(force: true);

        if (_lookdevMode)
        {
            GD.Print("[Lookdev] Mode enabled. Capturing Wave 1 species macro portraits...");
            _uiLayer.Visible = false;
            _overlay.HideCursor();
            SetupLookdevStage();
        }
        else if (_captureVerify)
        {
            GD.Print("[CaptureVerify] Mode enabled. Running 8m Floating Island multi-preset & GTX 1080 perf benchmark...");
            _uiLayer.Visible = false;
            _overlay.HideCursor();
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
            var (topRim, under) = TerrainMeshBuilder.BuildFloatingHexIsland(
                _sim.Microclimate.TerrainHeightCm, _sim.Microclimate.Hex, _sim.WorldSeed);
            _terrainInst.Mesh = topRim;
            _undersideInst.Mesh = under;
            _sim.TerrainDirty = false;
        }
        _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(
            _sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex);
        _bridge.PushSnapshot(_sim.CaptureSnapshot);
        _stemsDirty = true;
        UpdateDynamicFieldTextures();
        UpdateInterpolatedVisuals(1.0f);
    }

    private void RebuildPilotTreeVisuals()
    {
        var tree = _sim.PilotTree;
        float SampleGroundM(float xM, float zM)
        {
            var simPt = HexDomain.WorldXZToSim(xM, zM);
            return _sim.Microclimate.SampleTerrainHeightCm(simPt.X, simPt.Y) * S;
        }

        var res = PilotTreeBuilder.BuildPilotTree(tree, SampleGroundM, _sim.Microclimate.Hex);
        _pilotWoodInst.Mesh = res.WoodMesh;

        Color barkTint = new(
            Mathf.Clamp(tree.Def.BarkColor.X * 1.15f, 0.22f, 0.85f),
            Mathf.Clamp(tree.Def.BarkColor.Y * 1.15f, 0.18f, 0.80f),
            Mathf.Clamp(tree.Def.BarkColor.Z * 1.15f, 0.14f, 0.72f));
        Color foliageCol = new(tree.Def.FoliageColor.X, tree.Def.FoliageColor.Y, tree.Def.FoliageColor.Z);

        string spBarkDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", tree.Def.Id);
        string spAlb = Path.Combine(spBarkDir, "albedo.png");
        string spNrm = Path.Combine(spBarkDir, "normal.png");
        if (File.Exists(spAlb) && File.Exists(spNrm))
        {
            _pilotWoodMat.SetShaderParameter("bark_albedo", LoadTexAbs(spAlb));
            _pilotWoodMat.SetShaderParameter("bark_normal", LoadTexAbs(spNrm));
            _pilotWoodMat.SetShaderParameter("bark_tint", new Color(0.88f, 0.87f, 0.85f));
        }
        else
        {
            _pilotWoodMat.SetShaderParameter("bark_albedo", _defaultBarkAlb);
            _pilotWoodMat.SetShaderParameter("bark_normal", _defaultBarkNrm);
            _pilotWoodMat.SetShaderParameter("bark_tint", barkTint);
        }
        _pilotWoodMat.SetShaderParameter("moss_amount", res.MossAmount);
        _pilotWoodMat.SetShaderParameter("hex_apothem", _sim.Microclimate.Hex.ApothemM);

        _pilotCanopyMat.SetShaderParameter("foliage_color", foliageCol);
        _pilotCanopyMat.SetShaderParameter("bark_color", barkTint);

        var mm = _pilotCanopyInst.Multimesh;
        mm.Mesh = _pilotSprigMeshes[res.SprigType];
        mm.InstanceCount = res.Sprigs.Count;
        mm.VisibleInstanceCount = res.Sprigs.Count;
        for (int i = 0; i < res.Sprigs.Count; i++)
        {
            mm.SetInstanceTransform(i, res.Sprigs[i].Transform);
            mm.SetInstanceCustomData(i, res.Sprigs[i].CustomData);
        }

        _cameraRig?.SetPilotTreeCorner(new Vector3(tree.AnchorM.X, tree.BaseHeightM, tree.AnchorM.Y));
    }

    private void BuildSpeciesOpticalLut()
    {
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
        _voidSkyMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/void_sky.gdshader") };
        _voidSkyMat.SetShaderParameter("daylight", 1.0f);

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _voidSkyMat, ProcessMode = Sky.ProcessModeEnum.Incremental },
            BackgroundEnergyMultiplier = 1.0f,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.88f,
            AmbientLightEnergy = 0.72f,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.05f,
            SsaoEnabled = true,
            SsaoIntensity = 1.35f,
            SsilEnabled = false,
            GlowEnabled = true,
            GlowIntensity = 0.18f,
            GlowBloom = 0.03f
        };
        _worldEnv = env;
        worldEnv.Environment = env;
        AddChild(worldEnv);

        // Warm Sunlight casting soft shadows from the Corner Pilot Tree across the 8.0m floating island
        _sunLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-44f, 42f, 0f),
            LightColor = new Color(1.0f, 0.95f, 0.86f),
            LightEnergy = 2.05f,
            ShadowEnabled = true,
            ShadowBias = 0.025f,
            ShadowNormalBias = 1.2f,
            DirectionalShadowMaxDistance = 26.0f,
            DirectionalShadowSplit1 = 0.15f,
            DirectionalShadowSplit2 = 0.35f,
            DirectionalShadowSplit3 = 0.65f,
            DirectionalShadowBlendSplits = true
        };
        AddChild(_sunLight);
        _voidSkyMat.SetShaderParameter("sun_dir", _sunLight.GlobalTransform.Basis.Z);

        // Cool atmospheric hemisphere fill light
        _skyFill = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-35f, -135f, 0f),
            LightColor = new Color(0.76f, 0.86f, 0.96f),
            LightEnergy = 0.52f,
            ShadowEnabled = false
        };
        AddChild(_skyFill);

        // Subtle cool rim light separating island underside & tree crown from the void
        _rimLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-22f, -148f, 0f),
            LightColor = new Color(0.85f, 0.91f, 1.0f),
            LightEnergy = 0.42f,
            ShadowEnabled = false
        };
        AddChild(_rimLight);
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
        return LoadTexAbs(full);
    }

    private ImageTexture LoadTexAbs(string fullPath)
    {
        if (_texCache.TryGetValue(fullPath, out var cached))
            return cached;
        var tex = ImageTexture.CreateFromImage(Image.LoadFromFile(fullPath));
        _texCache[fullPath] = tex;
        return tex;
    }

    private Mesh LoadGlbMesh(string relPath) =>
        LoadGlbMeshAbs(Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", relPath));

    private Mesh LoadGlbMeshAbs(string full)
    {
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

    private Node3D? PlacePhotogrammetryProp(string assetDirName, string gltfFileName, Vector3 posM, Vector3 rotDeg, float scale)
    {
        string full = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "photogrammetry", assetDirName, gltfFileName);
        if (!File.Exists(full)) return null;
        var gltf = new GltfDocument();
        var state = new GltfState();
        if (gltf.AppendFromFile(full, state) != Error.Ok) return null;
        var sceneRoot = gltf.GenerateScene(state);
        var meshInst = FindFirstMeshInstance(sceneRoot);
        if (meshInst?.Mesh == null) { sceneRoot.QueueFree(); return null; }

        Aabb aabb = meshInst.Mesh.GetAabb();
        Vector3 localOffset = new(-aabb.GetCenter().X, -aabb.Position.Y, -aabb.GetCenter().Z);

        var holder = new Node3D { Position = posM, RotationDegrees = rotDeg, Scale = new Vector3(scale, scale, scale) };
        holder.AddChild(new MeshInstance3D { Mesh = meshInst.Mesh, Position = localOffset });
        _propsRoot.AddChild(holder);
        _cameraObstacles.Add((
            posM + new Vector3(0f, aabb.Size.Y * 0.45f * scale, 0f),
            Mathf.Max(aabb.Size.X, aabb.Size.Z) * 0.42f * scale));
        sceneRoot.QueueFree();
        return holder;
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

    private void SetupIslandAndPilotTree()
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
        _terrainMat.SetShaderParameter("uv_scale", 8.5f);
        _terrainMat.SetShaderParameter("enable_colonies", true);

        var (topRim, under) = TerrainMeshBuilder.BuildFloatingHexIsland(
            _sim.Microclimate.TerrainHeightCm, _sim.Microclimate.Hex, _sim.WorldSeed);

        _terrainInst = new MeshInstance3D
        {
            Name = "FloatingHexTerrain",
            Mesh = topRim,
            MaterialOverride = _terrainMat
        };
        AddChild(_terrainInst);

        var rockUnderMat = new StandardMaterial3D
        {
            AlbedoTexture = LoadTextureFile("rock_albedo.jpg"),
            NormalEnabled = true,
            NormalTexture = LoadTextureFile("rock_normal.jpg"),
            RoughnessTexture = LoadTextureFile("rock_roughness.jpg"),
            Uv1Scale = new Vector3(2.5f, 2.5f, 2.5f),
            AlbedoColor = new Color(0.68f, 0.64f, 0.58f)
        };
        _undersideInst = new MeshInstance3D
        {
            Name = "FloatingRockUnderside",
            Mesh = under,
            MaterialOverride = rockUnderMat
        };
        AddChild(_undersideInst);

        // Corner Pilot Tree (sculpted bole/roots/boughs + 3D botanical sprig MultiMesh)
        _pilotSprigMeshes[PilotSprigType.Hemlock] = LoadGlbMesh("pilot/pilot_sprig_conifer_hemlock.glb");
        _pilotSprigMeshes[PilotSprigType.Spruce] = LoadGlbMesh("pilot/pilot_sprig_conifer_spruce.glb");
        _pilotSprigMeshes[PilotSprigType.Broadleaf] = LoadGlbMesh("pilot/pilot_sprig_broadleaf.glb");
        _pilotSprigMeshes[PilotSprigType.Weeping] = LoadGlbMesh("pilot/pilot_sprig_weeping.glb");
        _pilotSprigMeshes[PilotSprigType.RosetteFrond] = LoadGlbMesh("pilot/pilot_sprig_rosette_frond.glb");

        _defaultBarkAlb = LoadTextureFile("bark_albedo.jpg");
        _defaultBarkNrm = LoadTextureFile("bark_normal.jpg");

        _pilotWoodMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/pilot_tree_wood.gdshader") };
        _pilotWoodMat.SetShaderParameter("bark_albedo", _defaultBarkAlb);
        _pilotWoodMat.SetShaderParameter("bark_normal", _defaultBarkNrm);
        _pilotWoodMat.SetShaderParameter("bark_roughness", LoadTextureFile("bark_roughness.jpg"));
        _pilotWoodMat.SetShaderParameter("moss_albedo", mossAlb);
        _pilotWoodMat.SetShaderParameter("moss_normal", mossNrm);
        _pilotWoodMat.SetShaderParameter("hex_apothem", _sim.Microclimate.Hex.ApothemM);

        _pilotWoodInst = new MeshInstance3D { Name = "PilotTreeWood", MaterialOverride = _pilotWoodMat };
        AddChild(_pilotWoodInst);

        _pilotCanopyMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/pilot_tree_canopy.gdshader") };
        var canopyMm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            UseColors = false,
            InstanceCount = 256,
            VisibleInstanceCount = 0,
            Mesh = _pilotSprigMeshes[PilotSprigType.Hemlock]
        };
        _pilotCanopyInst = new MultiMeshInstance3D
        {
            Name = "PilotTreeCanopy",
            Multimesh = canopyMm,
            MaterialOverride = _pilotCanopyMat
        };
        AddChild(_pilotCanopyInst);
        RebuildPilotTreeVisuals();

        _propsRoot = new Node3D { Name = "PhotogrammetryProps" };
        AddChild(_propsRoot);
        PopulateBiomeProps(_sim.ActivePreset.PresetId);

        _waterMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/shallow_water.gdshader") };
        _waterMat.SetShaderParameter("water_depth_tex", _waterTex);
        _waterInst = new MeshInstance3D
        {
            Name = "ShallowWater",
            Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex),
            Position = Vector3.Zero,
            MaterialOverride = _waterMat
        };
        AddChild(_waterInst);

        _stemMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/vascular_stem.gdshader") };
        _stemMat.SetShaderParameter("bark_albedo", LoadTextureFile("bark_albedo.jpg"));
        _stemMat.SetShaderParameter("bark_normal", LoadTextureFile("bark_normal.jpg"));
        _stemMat.SetShaderParameter("bark_roughness", LoadTextureFile("bark_roughness.jpg"));
        _stemMeshInst = new MeshInstance3D { Name = "VascularStems", MaterialOverride = _stemMat, Visible = false };
        AddChild(_stemMeshInst);

        _speciesFloraMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/species_flora.gdshader") };
        _speciesFloraMat.SetShaderParameter("hex_apothem", _sim.Microclimate.Hex.ApothemM);
        _speciesFloraRoot = new Node3D { Name = "SpeciesFlora" };
        AddChild(_speciesFloraRoot);
    }

    private readonly List<(Vector3 Center, float Radius)> _cameraObstacles = new();

    private void PopulateBiomeProps(string presetId)
    {
        _placedRocks.Clear();
        _cameraObstacles.Clear();
        foreach (Node c in _propsRoot.GetChildren())
            c.QueueFree();

        bool isAridOrCold = presetId.Contains("arid") || presetId.Contains("tundra") || presetId.Contains("rock");
        bool isDeepWater = presetId.Contains("deep_inlet") || presetId.Contains("isolated_pond");
        string rockAsset = isAridOrCold ? "namaqualand_boulder_02" : "rock_moss_set_01";
        string rockGltf = $"{rockAsset}_1k.gltf";

        Vector3 FindDryBankPos(float prefX, float prefZ, float sinkM)
        {
            bool IsDryNeighborhood(float xSim, float zSim)
            {
                if (!_sim.Microclimate.Hex.ContainsSim(xSim, zSim, 5.5f)) return false;
                int cx = Mathf.Clamp((int)(xSim / _sim.Microclimate.CellXCm), 1, MicroclimateGrid.Nx - 2);
                int cz = Mathf.Clamp((int)(zSim / _sim.Microclimate.CellZCm), 1, MicroclimateGrid.Nz - 2);
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (_sim.Hydrology.WaterDepthCm[(cz + dz) * MicroclimateGrid.Nx + (cx + dx)] > 0.05f)
                            return false;
                return true;
            }

            if (IsDryNeighborhood(prefX, prefZ))
            {
                float yM = _sim.Microclimate.SampleTerrainHeightCm(prefX, prefZ) * S - sinkM;
                return new Vector3((prefX - 30f) * S, yM, (prefZ - 30f) * S);
            }

            for (float r = 2.5f; r <= 18.0f; r += 2.5f)
            {
                for (int a = 0; a < 12; a++)
                {
                    float ang = a * (Mathf.Tau / 12f);
                    float tx = prefX + Mathf.Cos(ang) * r;
                    float tz = prefZ + Mathf.Sin(ang) * r;
                    if (IsDryNeighborhood(tx, tz))
                    {
                        float yM = _sim.Microclimate.SampleTerrainHeightCm(tx, tz) * S - sinkM;
                        return new Vector3((tx - 30f) * S, yM, (tz - 30f) * S);
                    }
                }
            }

            float fallbackY = _sim.Microclimate.SampleTerrainHeightCm(prefX, prefZ) * S - sinkM;
            return new Vector3((prefX - 30f) * S, fallbackY, (prefZ - 30f) * S);
        }

        PlacePhotogrammetryProp(rockAsset, rockGltf, FindDryBankPos(20f, 21f, 0.05f), new Vector3(0f, 25f, 0f), 0.44f);
        PlacePhotogrammetryProp(rockAsset, rockGltf, FindDryBankPos(42f, 38f, 0.05f), new Vector3(0f, 130f, 0f), 0.52f);

        if (isAridOrCold)
        {
            PlacePhotogrammetryProp("dead_quiver_branch_01", "dead_quiver_branch_01_1k.gltf", FindDryBankPos(18f, 38f, 0.03f), new Vector3(8f, 45f, -6f), 0.65f);
        }
        else if (!isDeepWater)
        {
            PlacePhotogrammetryProp("tree_stump_01", "tree_stump_01_1k.gltf", FindDryBankPos(15f, 42f, 0.04f), new Vector3(0f, -35f, 0f), 0.60f);
            PlacePhotogrammetryProp("bark_debris_01", "bark_debris_01_1k.gltf", FindDryBankPos(18f, 21f, 0.02f), new Vector3(4f, 65f, -3f), 0.58f);
            PlacePhotogrammetryProp("moss_01", "moss_01_1k.gltf", FindDryBankPos(23f, 20f, 0.02f), new Vector3(0f, 15f, 0f), 0.62f);
        }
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
            AddChild(new MultiMeshInstance3D { Name = $"Organs_{arch}", Multimesh = mm, MaterialOverride = mat, Visible = false });
        }

        var faunaShader = GD.Load<Shader>("res://assets/shaders/fauna_utility.gdshader");
        string[] faunaMeshes = SpeciesRegistry.FaunaMeshNames;
        int[] locoModes = [0, 1, 0, 0, 2, 2, 0, 3];
        for (int i = 0; i < faunaMeshes.Length; i++)
        {
            var mat = new ShaderMaterial { Shader = faunaShader };
            mat.SetShaderParameter("locomotion_mode", locoModes[i]);
            string? overrideRel = i switch
            {
                0 => Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", "pebble_back_shredder", "model.glb"),
                1 => Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", "glass_edge_aerator", "model.glb"),
                2 => Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", "lichen_fringe_grazer", "model.glb"),
                3 => Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", "spore_mite_courier", "model.glb"),
                4 => Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", "cup_skimmer_amphipod", "model.glb"),
                5 => Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", "caddis_masonry_shredder", "model.glb"),
                _ => null
            };
            Mesh fMesh = (overrideRel != null && File.Exists(overrideRel))
                ? LoadGlbMeshAbs(overrideRel)
                : LoadGlbMesh($"fauna/{faunaMeshes[i]}.glb");
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = true,
                InstanceCount = 32,
                VisibleInstanceCount = 0,
                Mesh = fMesh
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

    private Vector3 ResolveCameraCollision(Vector3 pos)
    {
        if (_lookdevMode) return pos;
        const float margin = 0.18f;

        // 1. Pilot Tree trunk cylinder & surface roots
        var pt = _sim.PilotTree;
        float trunkR = pt.Def.TrunkRadiusM * 0.78f + margin;
        float topY = pt.BaseHeightM + pt.Def.TrunkHeightM * 0.72f;
        if (pos.Y >= pt.BaseHeightM - 0.25f && pos.Y <= topY)
        {
            Vector2 d = new(pos.X - pt.AnchorM.X, pos.Z - pt.AnchorM.Y);
            float len = d.Length();
            if (len < trunkR)
            {
                Vector2 dir = len > 1e-4f ? d / len : new Vector2(0f, 1f);
                pos.X = pt.AnchorM.X + dir.X * trunkR;
                pos.Z = pt.AnchorM.Y + dir.Y * trunkR;
            }
        }
        foreach (var path in pt.Roots)
        {
            foreach (var s in path.Samples)
            {
                Vector3 c = new(s.PosM.X, s.HeightM + s.HeightM * 0.35f, s.PosM.Y);
                float r = Mathf.Max(s.WidthM, s.HeightM) * 0.75f + margin;
                Vector3 diff = pos - c;
                float d2 = diff.LengthSquared();
                if (d2 < r * r)
                {
                    Vector3 dir = d2 > 1e-6f ? diff / Mathf.Sqrt(d2) : Vector3.Up;
                    pos = c + dir * r;
                }
            }
        }

        // 2. Photogrammetry props: rocks, boulders, fallen logs, stumps
        foreach (var (center, radius) in _cameraObstacles)
        {
            float r = radius + margin;
            Vector3 diff = pos - center;
            float d2 = diff.LengthSquared();
            if (d2 < r * r)
            {
                Vector3 dir = d2 > 1e-6f ? diff / Mathf.Sqrt(d2) : Vector3.Up;
                pos = center + dir * r;
            }
        }

        // 3. Island terrain surface & rocky underside cone
        if (_sim.Microclimate.Hex.ContainsM(pos.X, pos.Z, -0.22f))
        {
            var simPt = HexDomain.WorldXZToSim(pos.X, pos.Z);
            float groundY = _sim.Microclimate.SampleTerrainHeightCm(simPt.X, simPt.Y) * S;
            if (pos.Y >= -0.35f && pos.Y < groundY + 0.16f)
            {
                pos.Y = groundY + 0.16f;
            }
            else if (pos.Y < -0.35f && pos.Y > -3.1f)
            {
                float rXZ = Mathf.Sqrt(pos.X * pos.X + pos.Z * pos.Z);
                float coneR = Mathf.Lerp(3.75f, 0.45f, Mathf.Clamp((-pos.Y - 0.35f) / 2.75f, 0f, 1f)) + margin;
                if (rXZ < coneR)
                {
                    Vector2 dir = rXZ > 1e-4f ? new Vector2(pos.X / rXZ, pos.Z / rXZ) : new Vector2(1f, 0f);
                    pos.X = dir.X * coneR;
                    pos.Z = dir.Y * coneR;
                }
            }
        }

        return pos;
    }

    private void SetupCameraAndHud()
    {
        _cameraRig = new CameraRig { Name = "CameraRig" };
        _cameraRig.SetPilotTreeCorner(new Vector3(_sim.PilotTree.AnchorM.X, _sim.PilotTree.BaseHeightM, _sim.PilotTree.AnchorM.Y));
        _cameraRig.CollisionResolver = ResolveCameraCollision;
        _cameraRig.AddChild(new Camera3D
        {
            Name = "Camera3D",
            Fov = 42.0f,
            Near = 0.05f,
            Far = 80.0f
        });
        AddChild(_cameraRig);

        _overlay = new ToolOverlayRenderer { Name = "ToolOverlay" };
        AddChild(_overlay);

        _uiLayer = new CanvasLayer { Name = "UiLayer", Layer = 5 };
        AddChild(_uiLayer);
        _ui = new UiRoot { Name = "UiRoot", Controller = this };
        _uiLayer.AddChild(_ui);

        Engine.MaxFps = _maxFps;
    }

    // ------------------------------------------------------------------ UI & Caretaker API

    public void SetTool(CaretakerToolKind kind)
    {
        _strokeActive = false;
        _toolMode = kind;
        ToolChanged?.Invoke(kind);
    }

    public void ChooseSpecies(string id, bool fauna)
    {
        if (fauna)
        {
            _selectedFaunaId = id;
            SetTool(CaretakerToolKind.IntroduceFauna);
        }
        else
        {
            _selectedFloraId = id;
            SetTool(CaretakerToolKind.IntroduceFlora);
        }
    }

    public void SelectHit(WorldHit hit)
    {
        _selectedHit = hit;
        SelectionChanged?.Invoke(hit);
    }

    public PlacedPropRecord? FindPlacedRock(int id)
    {
        for (int i = 0; i < _placedRocks.Count; i++)
            if (_placedRocks[i].Id == id) return _placedRocks[i];
        return null;
    }

    public void ResizeTool(int dir)
    {
        float f = dir > 0 ? 1.15f : 1f / 1.15f;
        switch (_toolMode)
        {
            case CaretakerToolKind.TerrainRaise:
            case CaretakerToolKind.TerrainLower:
            case CaretakerToolKind.TerrainSmooth:
                _sculptRadiusM = Mathf.Clamp(_sculptRadiusM * f, 0.25f, 1.80f);
                break;
            case CaretakerToolKind.PourWater:
            case CaretakerToolKind.DrainWater:
                _waterRadiusM = Mathf.Clamp(_waterRadiusM * f, 0.20f, 1.50f);
                break;
            case CaretakerToolKind.Nutrients:
                _nutrientRadiusM = Mathf.Clamp(_nutrientRadiusM * f, 0.20f, 1.50f);
                break;
            case CaretakerToolKind.PlaceRock:
                _rockScale = Mathf.Clamp(_rockScale * f, 0.30f, 1.40f);
                break;
        }
        ToolChanged?.Invoke(_toolMode);
    }

    public void RotateProp()
    {
        _rockHeadingRad = (_rockHeadingRad + Mathf.Pi / 8f) % Mathf.Tau;
        ToolChanged?.Invoke(_toolMode);
    }

    public void RemoveSelected()
    {
        if (!_selectedHit.IsHit) return;
        if (_selectedHit.Kind == HitKind.Flora)
        {
            int idx = _sim.VascularPlants.FindIndex(p => p.PlantId == _selectedHit.EntityId);
            if (idx >= 0)
            {
                string name = _sim.VascularPlants[idx].Species.DisplayName;
                _sim.VascularPlants.RemoveAt(idx);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                _stemsDirty = true;
                SelectHit(WorldHit.None);
                _ui.Toast($"Removed {name}", false);
            }
        }
        else if (_selectedHit.Kind == HitKind.Rock)
        {
            int idx = _placedRocks.FindIndex(r => r.Id == _selectedHit.EntityId);
            if (idx >= 0)
            {
                var rec = _placedRocks[idx];
                _placedRocks.RemoveAt(idx);
                if (IsInstanceValid(rec.Node)) rec.Node.QueueFree();
                SelectHit(WorldHit.None);
                _ui.Toast("Removed mossy boulder", false);
            }
        }
    }

    public void FocusSelected()
    {
        if (!_selectedHit.IsHit) return;
        var hit = _selectedHit;
        _cameraRig.FocusOn(() =>
        {
            if (hit.Kind == HitKind.Flora)
            {
                var pl = _sim.VascularPlants.FirstOrDefault(p => p.PlantId == hit.EntityId);
                if (pl != null) return new Vector3((pl.RootPosCm.X - 30f) * S, pl.RootPosCm.Y * S + 0.15f, (pl.RootPosCm.Z - 30f) * S);
            }
            else if (hit.Kind == HitKind.Fauna)
            {
                var ag = _sim.Fauna.Agents.FirstOrDefault(a => a.Alive && a.Id == hit.EntityId);
                if (ag != null) return new Vector3((ag.PositionCm.X - 30f) * S, ag.PositionCm.Y * S + 0.08f, (ag.PositionCm.Z - 30f) * S);
            }
            return hit.WorldPosM;
        }, hit.Kind is HitKind.Flora or HitKind.Fauna ? 2.2f : 3.2f);
    }

    public void TogglePause() => _paused = !_paused;

    public void Slower()
    {
        _paused = false;
        _speedIndex = Math.Max(0, _speedIndex - 1);
        _speedMultiplier = SpeedSteps[_speedIndex];
    }

    public void Faster()
    {
        _paused = false;
        _speedIndex = Math.Min(SpeedSteps.Length - 1, _speedIndex + 1);
        _speedMultiplier = SpeedSteps[_speedIndex];
    }

    public void CreateNewWorld(string presetId, ulong seed, string? pilotTreeId)
    {
        _bridge.Reset();
        _sim.LoadPreset(presetId, seed, pilotTreeId);
        for (int i = 0; i < 6; i++) _sim.Step(0.25f, 0.5f);
        RebuildPilotTreeVisuals();
        PopulateBiomeProps(presetId);
        SyncTerrainAndPresetState();
        _history.Clear();
        _lastHistoryDay = -1.0;
        RecordHistory(force: true);
        WorldChanged?.Invoke();
    }

    private void SwitchBiomePreset(string presetId)
    {
        CreateNewWorld(presetId, _sim.Presets.TryGet(presetId)?.Seed ?? _sim.WorldSeed, null);
    }

    private void SwitchPilotTree(string treeId)
    {
        _sim.SetPilotTree(treeId);
        RebuildPilotTreeVisuals();
    }

    public (bool Ok, string Message) SaveWorldNamed(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            name = _currentSaveName ?? _sim.ActivePreset.PresetId;
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Trim();
        if (string.IsNullOrEmpty(name)) name = "vivarium";

        string savePath = Path.Combine(_repoRoot, "saves", name + ".json");
        try
        {
            WorldSerializer.SaveToFile(_sim, savePath);
            _currentSaveName = name;
            return (true, $"Saved '{name}' (Day {_sim.SimulatedDays:0.0})");
        }
        catch (Exception ex)
        {
            return (false, "Save failed: " + ex.Message);
        }
    }

    public (bool Ok, string Message) LoadWorldFromPath(string path)
    {
        if (!File.Exists(path)) return (false, "Save file not found.");
        try
        {
            _bridge.Reset();
            WorldSerializer.LoadFromFile(_sim, path);
            RebuildPilotTreeVisuals();
            PopulateBiomeProps(_sim.ActivePreset.PresetId);
            SyncTerrainAndPresetState();
            _currentSaveName = Path.GetFileNameWithoutExtension(path);
            _history.Clear();
            _lastHistoryDay = -1.0;
            RecordHistory(force: true);
            WorldChanged?.Invoke();
            return (true, $"Loaded '{_currentSaveName}'");
        }
        catch (Exception ex)
        {
            return (false, "Load failed: " + ex.Message);
        }
    }

    public List<(string Path, string FileName, DateTime ModifiedUtc, string? Summary)> ListSaveFiles()
    {
        var result = new List<(string, string, DateTime, string?)>();
        string dir = Path.Combine(_repoRoot, "saves");
        if (!Directory.Exists(dir)) return result;

        var files = new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc);
        foreach (var f in files)
        {
            string? summary = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f.FullName));
                var root = doc.RootElement;
                string preset = root.TryGetProperty("PresetId", out var p) ? (p.GetString() ?? "default") : "default";
                double day = root.TryGetProperty("SimulatedDays", out var d) ? d.GetDouble() : 0.0;
                int plants = root.TryGetProperty("Plants", out var pl) ? pl.GetArrayLength() : 0;
                int fauna = root.TryGetProperty("Fauna", out var fa) ? fa.GetArrayLength() : 0;
                summary = $"{preset}, day {day:0.0}, {plants} plants / {fauna} fauna";
            }
            catch
            {
                summary = "unreadable save";
            }
            result.Add((f.FullName, f.Name, f.LastWriteTimeUtc, summary));
        }
        return result;
    }

    public void SetGraphicsOptions(bool ssao, bool glow, int maxFps)
    {
        _ssaoEnabled = ssao;
        _glowEnabled = glow;
        _maxFps = maxFps;
        if (_worldEnv != null)
        {
            _worldEnv.SsaoEnabled = ssao;
            _worldEnv.GlowEnabled = glow;
        }
        Engine.MaxFps = maxFps;
    }

    public void TriggerMistEvent() { _sim.TriggerMist(); _ambientWetness = 0.92f; }

    public void ToggleDayNight()
    {
        _sim.IsDaylight = !_sim.IsDaylight;
        _sunLight.LightEnergy = _sim.IsDaylight ? 2.05f : 0.14f;
        _skyFill.LightEnergy = _sim.IsDaylight ? 0.52f : 0.10f;
        _rimLight.LightEnergy = _sim.IsDaylight ? 0.42f : 0.14f;
        _voidSkyMat.SetShaderParameter("daylight", _sim.IsDaylight ? 1.0f : 0.08f);
    }

    public void SetOverlayMode(int mode)
    {
        _overlayMode = mode;
        _terrainMat.SetShaderParameter("overlay_mode", mode);
    }

    // ------------------------------------------------------------------ Raycasting, Hover & Input

    private WorldHit RaycastWorld(Vector2 screenPos)
    {
        var cam = _cameraRig.Camera;
        if (cam == null) return WorldHit.None;
        Vector3 rayOrigin = cam.ProjectRayOrigin(screenPos);
        Vector3 rayDir = cam.ProjectRayNormal(screenPos);

        Vector3? hitM = null;
        for (float t = 0.2f; t < 35.0f; t += 0.05f)
        {
            Vector3 p = rayOrigin + rayDir * t;
            if (_sim.Microclimate.Hex.ContainsM(p.X, p.Z))
            {
                var simPt = HexDomain.WorldXZToSim(p.X, p.Z);
                float hM = _sim.Microclimate.SampleTerrainHeightCm(simPt.X, simPt.Y) * S;
                if (p.Y <= hM) { hitM = new Vector3(p.X, hM, p.Z); break; }
            }
        }
        if (!hitM.HasValue) return WorldHit.None;

        var simXZ = HexDomain.WorldXZToSim(hitM.Value.X, hitM.Value.Z);
        Vec3 simCm = new(simXZ.X, hitM.Value.Y / S, simXZ.Y);

        if (_toolMode is CaretakerToolKind.Inspect or CaretakerToolKind.PickPlant)
        {
            var fauna = _toolMode == CaretakerToolKind.Inspect ? _sim.FindNearestFauna(simCm, 2.5f) : null;
            if (fauna != null)
                return new WorldHit(HitKind.Fauna, fauna.Id, new Vector3((fauna.PositionCm.X - 30f) * S, fauna.PositionCm.Y * S, (fauna.PositionCm.Z - 30f) * S), fauna.PositionCm);

            var plant = _sim.FindNearestPlant(simCm, 2.8f);
            if (plant != null)
                return new WorldHit(HitKind.Flora, plant.PlantId, new Vector3((plant.RootPosCm.X - 30f) * S, plant.RootPosCm.Y * S, (plant.RootPosCm.Z - 30f) * S), plant.RootPosCm);

            if (_toolMode == CaretakerToolKind.Inspect)
            {
                foreach (var r in _placedRocks)
                {
                    if ((new Vector2(hitM.Value.X - r.WorldPosM.X, hitM.Value.Z - r.WorldPosM.Z)).Length() <= r.RadiusM * 1.15f)
                        return new WorldHit(HitKind.Rock, r.Id, r.WorldPosM, r.SimPosCm);
                }
            }
        }

        int cx = Math.Clamp((int)(simCm.X / _sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int cz = Math.Clamp((int)(simCm.Z / _sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        bool wet = _sim.Hydrology.WaterDepthCm[cz * MicroclimateGrid.Nx + cx] > 0.25f;
        return new WorldHit(wet ? HitKind.Water : HitKind.Terrain, 0, hitM.Value, simCm);
    }

    private void UpdateHoverAndOverlay()
    {
        if (_captureVerify) return;
        var vp = GetViewport();
        bool overUi = vp.GuiGetHoveredControl() != null || _ui.Radial.IsOpen || _ui.Windows.AnyOpen;
        _hoverHit = overUi ? WorldHit.None : RaycastWorld(vp.GetMousePosition());

        if (!_hoverHit.IsHit)
        {
            _overlay.HideCursor();
            _hoverPreviewError = null;
            _hoverSuitability = 0f;
            UpdateSelectionRing();
            return;
        }

        _hoverPreviewError = null;
        float radiusM = 0.14f;
        switch (_toolMode)
        {
            case CaretakerToolKind.Inspect:
                radiusM = _hoverHit.Kind is HitKind.Flora or HitKind.Fauna ? 0.18f : 0.10f;
                break;
            case CaretakerToolKind.PickPlant:
            {
                var sim = _sim;
                int x = Math.Clamp((int)(_hoverHit.SimPosCm.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int z = Math.Clamp((int)(_hoverHit.SimPosCm.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int idx = z * MicroclimateGrid.Nx + x;
                bool hasTarget = _hoverHit.Kind == HitKind.Flora || sim.Colonies.MossCoverage[idx] > 0.1f || sim.Colonies.LichenCoverage[idx] > 0.1f;
                if (!hasTarget) _hoverPreviewError = "point at a plant or moss patch";
                radiusM = 0.22f;
                break;
            }
            case CaretakerToolKind.Nutrients:
                radiusM = _nutrientRadiusM;
                break;
            case CaretakerToolKind.Poke:
                radiusM = 0.45f;
                break;
            case CaretakerToolKind.PlaceRock:
                radiusM = 0.35f * _rockScale;
                _rockGhostMesh ??= new SphereMesh { Radius = 1f, Height = 1.4f };
                _overlay.ShowGhost(_rockGhostMesh, new Transform3D(new Basis(Vector3.Up, _rockHeadingRad) * Basis.FromScale(new Vector3(radiusM * 1.1f, radiusM * 0.7f, radiusM)), _hoverHit.WorldPosM), true);
                break;
            case CaretakerToolKind.IntroduceFlora:
                _hoverPreviewError = _sim.PreviewFlora(_selectedFloraId, _hoverHit.SimPosCm, out _hoverSuitability);
                radiusM = 0.18f;
                break;
            case CaretakerToolKind.IntroduceFauna:
                _hoverPreviewError = _sim.PreviewFauna(_selectedFaunaId, _hoverHit.SimPosCm);
                radiusM = 0.18f;
                break;
            case CaretakerToolKind.TerrainRaise:
            case CaretakerToolKind.TerrainLower:
            case CaretakerToolKind.TerrainSmooth:
                radiusM = _sculptRadiusM;
                break;
            case CaretakerToolKind.PourWater:
                radiusM = _waterRadiusM;
                break;
            case CaretakerToolKind.DrainWater:
            {
                radiusM = _waterRadiusM;
                int x = Math.Clamp((int)(_hoverHit.SimPosCm.X / _sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int z = Math.Clamp((int)(_hoverHit.SimPosCm.Z / _sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                if (_sim.Hydrology.WaterDepthCm[z * MicroclimateGrid.Nx + x] <= 0.05f)
                    _hoverPreviewError = "no surface water here";
                break;
            }
        }

        if (_toolMode != CaretakerToolKind.PlaceRock)
            _overlay.HideGhost();
        _overlay.ShowCursor(_hoverHit.WorldPosM, radiusM, _hoverPreviewError == null);
        UpdateSelectionRing();
    }

    private void UpdateSelectionRing()
    {
        if (!_selectedHit.IsHit) { _overlay.ShowSelection(null, 0.1f); return; }
        if (_selectedHit.Kind == HitKind.Flora)
        {
            var pl = _sim.VascularPlants.FirstOrDefault(p => p.PlantId == _selectedHit.EntityId);
            if (pl == null) { _overlay.ShowSelection(null, 0.1f); return; }
            _overlay.ShowSelection(new Vector3((pl.RootPosCm.X - 30f) * S, pl.RootPosCm.Y * S, (pl.RootPosCm.Z - 30f) * S), 0.24f);
            return;
        }
        if (_selectedHit.Kind == HitKind.Fauna)
        {
            var ag = _sim.Fauna.Agents.FirstOrDefault(a => a.Alive && a.Id == _selectedHit.EntityId);
            if (ag == null) { _overlay.ShowSelection(null, 0.1f); return; }
            _overlay.ShowSelection(new Vector3((ag.PositionCm.X - 30f) * S, ag.PositionCm.Y * S, (ag.PositionCm.Z - 30f) * S), 0.18f);
            return;
        }
        if (_selectedHit.Kind == HitKind.Rock)
        {
            var rec = FindPlacedRock(_selectedHit.EntityId);
            if (rec == null) { _overlay.ShowSelection(null, 0.1f); return; }
            _overlay.ShowSelection(rec.WorldPosM, rec.RadiusM * 1.15f);
            return;
        }
        _overlay.ShowSelection(_selectedHit.WorldPosM, 0.20f);
    }

    private static bool IsBrushTool(CaretakerToolKind k) => k is
        CaretakerToolKind.TerrainRaise or CaretakerToolKind.TerrainLower or CaretakerToolKind.TerrainSmooth or
        CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater or CaretakerToolKind.Nutrients;

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_captureVerify) return;
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    if (_hoverHit.IsHit)
                    {
                        ApplyToolAt(_hoverHit);
                        if (IsBrushTool(_toolMode))
                        {
                            _strokeActive = true;
                            _strokeAccum = 0;
                        }
                        GetViewport().SetInputAsHandled();
                    }
                }
                else
                {
                    if (_strokeActive)
                    {
                        _strokeActive = false;
                        SyncTerrainAndPresetState();
                    }
                }
            }
            else if (mb.Pressed && (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown) && (mb.CtrlPressed || mb.ShiftPressed))
            {
                ResizeTool(mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
                GetViewport().SetInputAsHandled();
            }
        }
        else if (@event is InputEventKey k && k.Pressed && !k.Echo && !_cameraRig.KeyboardBlocked)
        {
            switch (k.Keycode)
            {
                case Key.Key1: SetTool(CaretakerToolKind.Inspect); break;
                case Key.Key2: SetTool(CaretakerToolKind.PickPlant); break;
                case Key.Key3: SetTool(CaretakerToolKind.Nutrients); break;
                case Key.Key4: SetTool(CaretakerToolKind.Poke); break;
                case Key.Key5: SetTool(CaretakerToolKind.PlaceRock); break;
                case Key.Key6: SetTool(CaretakerToolKind.IntroduceFlora); break;
                case Key.Key7: SetTool(CaretakerToolKind.IntroduceFauna); break;
                case Key.G:
                    SetTool(_toolMode switch
                    {
                        CaretakerToolKind.TerrainRaise => CaretakerToolKind.TerrainLower,
                        CaretakerToolKind.TerrainLower => CaretakerToolKind.TerrainSmooth,
                        _ => CaretakerToolKind.TerrainRaise
                    });
                    break;
                case Key.H:
                    SetTool(_toolMode == CaretakerToolKind.PourWater ? CaretakerToolKind.DrainWater : CaretakerToolKind.PourWater);
                    break;
                case Key.Bracketleft: ResizeTool(-1); break;
                case Key.Bracketright: ResizeTool(1); break;
                case Key.R when _toolMode == CaretakerToolKind.PlaceRock: RotateProp(); break;
                case Key.F when _selectedHit.IsHit: FocusSelected(); break;
                case Key.Delete when _selectedHit.Kind is HitKind.Flora or HitKind.Rock: RemoveSelected(); break;
                default: return;
            }
            GetViewport().SetInputAsHandled();
        }
    }

    private void ApplyToolAt(WorldHit hit)
    {
        if (!hit.IsHit) return;
        Vec3 hitCm = hit.SimPosCm;
        switch (_toolMode)
        {
            case CaretakerToolKind.Inspect:
                SelectHit(hit);
                break;

            case CaretakerToolKind.PickPlant:
                if (_sim.RemoveFloraNear(hitCm, 3.2f, out var removed))
                {
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    _stemsDirty = true;
                    UpdateDynamicFieldTextures();
                    _ui.Toast($"Removed {removed}", false);
                }
                else
                {
                    _ui.Toast("No plant or moss patch here", true);
                }
                break;

            case CaretakerToolKind.Nutrients:
                _sim.AddNutrients(hitCm.X, hitCm.Z, _nutrientRadiusM * HexDomain.MetersToSimUnits, 0.30f);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                UpdateDynamicFieldTextures();
                break;

            case CaretakerToolKind.Poke:
            {
                int n = _sim.PokeAt(hitCm, 6.5f);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                _ui.Toast(n > 0 ? $"Startled {n} critter{(n > 1 ? "s" : "")}" : "Nothing nearby to poke", n == 0);
                break;
            }

            case CaretakerToolKind.PlaceRock:
            {
                float yawDeg = Mathf.RadToDeg(_rockHeadingRad);
                var node = PlacePhotogrammetryProp("rock_moss_set_01", "rock_moss_set_01_1k.gltf", hit.WorldPosM - new Vector3(0f, 0.05f, 0f), new Vector3(0f, yawDeg, 0f), _rockScale);
                float radM = 0.35f * _rockScale;
                _sim.Microclimate.AddHardscapeProp(hitCm, radM * HexDomain.MetersToSimUnits);
                if (node != null)
                {
                    var rec = new PlacedPropRecord
                    {
                        Id = _nextRockId++,
                        Node = node,
                        WorldPosM = hit.WorldPosM,
                        SimPosCm = hitCm,
                        Scale = _rockScale,
                        RadiusM = radM
                    };
                    _placedRocks.Add(rec);
                    SelectHit(new WorldHit(HitKind.Rock, rec.Id, rec.WorldPosM, rec.SimPosCm));
                }
                _ui.Toast("Placed mossy boulder", false);
                break;
            }

            case CaretakerToolKind.IntroduceFlora:
            {
                string? err = _sim.PreviewFlora(_selectedFloraId, hitCm, out float suit);
                if (err != null)
                {
                    _ui.Toast(err, true);
                    break;
                }
                if (_sim.IntroduceFlora(_selectedFloraId, hitCm))
                {
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    _stemsDirty = true;
                    UpdateDynamicFieldTextures();
                    UpdateInterpolatedVisuals(1.0f);
                    string name = _sim.Species.Flora.TryGetValue(_selectedFloraId, out var sp) ? sp.DisplayName : _selectedFloraId;
                    _ui.Toast($"Planted {name} ({suit * 100f:0}% suitability)", false);
                }
                break;
            }

            case CaretakerToolKind.IntroduceFauna:
            {
                string? err = _sim.PreviewFauna(_selectedFaunaId, hitCm);
                if (err != null)
                {
                    _ui.Toast(err, true);
                    break;
                }
                if (_sim.IntroduceFauna(_selectedFaunaId, hitCm + new Vec3(0f, 0.3f, 0f)))
                {
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    string name = _sim.Species.Fauna.TryGetValue(_selectedFaunaId, out var sp) ? sp.DisplayName : _selectedFaunaId;
                    _ui.Toast($"Introduced {name}", false);
                }
                break;
            }

            case CaretakerToolKind.TerrainRaise:
                _sim.SculptTerrain(hitCm.X, hitCm.Z, _sculptRadiusM * HexDomain.MetersToSimUnits, 0.9f, 0);
                SyncTerrainAndPresetState();
                break;

            case CaretakerToolKind.TerrainLower:
                _sim.SculptTerrain(hitCm.X, hitCm.Z, _sculptRadiusM * HexDomain.MetersToSimUnits, 0.9f, 1);
                SyncTerrainAndPresetState();
                break;

            case CaretakerToolKind.TerrainSmooth:
                _sim.SculptTerrain(hitCm.X, hitCm.Z, _sculptRadiusM * HexDomain.MetersToSimUnits, 0.9f, 2);
                SyncTerrainAndPresetState();
                break;

            case CaretakerToolKind.PourWater:
                _sim.PourWater(hitCm.X, hitCm.Z, _waterRadiusM * HexDomain.MetersToSimUnits, 0.50f);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                UpdateDynamicFieldTextures();
                _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex);
                break;

            case CaretakerToolKind.DrainWater:
                if (_sim.DrainWater(hitCm.X, hitCm.Z, _waterRadiusM * HexDomain.MetersToSimUnits, 0.60f))
                {
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    UpdateDynamicFieldTextures();
                    _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex);
                }
                break;
        }
    }

    private void RecordHistory(bool force = false)
    {
        if (!force && _sim.SimulatedDays - _lastHistoryDay < 0.25) return;
        _lastHistoryDay = _sim.SimulatedDays;

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in _sim.VascularPlants)
        {
            counts.TryGetValue(p.Species.SpeciesId, out int c);
            counts[p.Species.SpeciesId] = c + 1;
        }
        var snap = _bridge.Curr;
        _history.Add(new EcoHistoryPoint
        {
            SimDays = _sim.SimulatedDays,
            PlantCount = _sim.VascularPlants.Count,
            OrganCount = snap.OrganCount,
            FaunaCount = snap.FaunaCount,
            MossPct = snap.MeanMossCoverage * 100f,
            MeanNitrogen = snap.MeanNitrogen,
            WaterVolumeCm3 = snap.TotalWaterVolumeCm3,
            LitterCount = snap.ActiveLitterTokens,
            SpeciesCounts = counts
        });
        while (_history.Count > 120) _history.RemoveAt(0);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_lookdevMode) { StepLookdev(dt); return; }
        if (_captureVerify) { StepCaptureVerify(dt); return; }

        UpdateHoverAndOverlay();

        if (_strokeActive)
        {
            if (!Input.IsMouseButtonPressed(MouseButton.Left) || !IsBrushTool(_toolMode))
            {
                _strokeActive = false;
                SyncTerrainAndPresetState();
            }
            else if (_hoverHit.IsHit)
            {
                _strokeAccum += delta;
                if (_strokeAccum >= 0.07)
                {
                    _strokeAccum = 0;
                    ApplyToolAt(_hoverHit);
                }
            }
        }

        _ambientWetness = Mathf.Max(0.24f, _ambientWetness - dt * 0.04f);
        ApplyWetnessUniforms();

        bool stepped = false;
        if (!_paused && _speedMultiplier > 0.01f)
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
            _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex);
            RecordHistory();
        }

        float alpha = !_paused && _speedMultiplier > 0.01f ? Mathf.Clamp(_tickAccumulator / SimTickRealInterval, 0f, 1f) : 1f;
        if ((!_paused && _speedMultiplier > 0.01f) || _stemsDirty)
            UpdateInterpolatedVisuals(alpha);
    }

    private void ApplyWetnessUniforms()
    {
        _terrainMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _stemMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _pilotWoodMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _pilotCanopyMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _speciesFloraMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        for (int i = 0; i < _speciesPbrMats.Count; i++)
            _speciesPbrMats[i].SetShaderParameter("ambient_wetness", _ambientWetness);
        for (int i = 0; i < _organMats.Length; i++)
            _organMats[i].SetShaderParameter("ambient_wetness", _ambientWetness);
    }

    private MultiMesh? GetOrCreateSpeciesMultiMesh(string speciesId, int stage)
    {
        string key = $"{speciesId}__s{stage}";
        if (_speciesFloraMeshes.TryGetValue(key, out var existing))
            return existing;

        string spDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", speciesId);
        string glbPath = Path.Combine(spDir, $"stage{stage}.glb");
        if (File.Exists(glbPath))
        {
            Mesh glbMesh = LoadGlbMeshAbs(glbPath);
            var pbrMat = CreateWave1SpeciesMaterial(speciesId, spDir);
            _speciesPbrMats.Add(pbrMat);

            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = false,
                InstanceCount = 256,
                VisibleInstanceCount = 0,
                Mesh = glbMesh
            };
            _speciesFloraMeshes[key] = mm;
            _speciesFloraRoot.AddChild(new MultiMeshInstance3D
            {
                Name = $"Species_{key}",
                Multimesh = mm,
                MaterialOverride = pbrMat
            });
            return mm;
        }

        // Fallback to .vmesh if Wave 2/3 species hasn't been authored with Flow PBR yet
        if (_speciesFloraMeshes.TryGetValue(speciesId, out var fallbackExisting))
            return fallbackExisting;

        string vmeshPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "species", $"{speciesId}.vmesh");
        var vmesh = SpeciesMeshLoader.LoadVmesh(vmeshPath);
        if (vmesh == null) return null;

        var fmm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            UseColors = false,
            InstanceCount = 256,
            VisibleInstanceCount = 0,
            Mesh = vmesh
        };
        _speciesFloraMeshes[speciesId] = fmm;
        _speciesFloraRoot.AddChild(new MultiMeshInstance3D
        {
            Name = $"Species_{speciesId}",
            Multimesh = fmm,
            MaterialOverride = _speciesFloraMat
        });
        return fmm;
    }

    private Texture2D? _stemBarkAlb, _stemBarkNrm, _stemBarkRgh, _organNrm, _organRgh;

    private ShaderMaterial CreateWave1SpeciesMaterial(string speciesId, string spDir)
    {
        _stemBarkAlb ??= LoadTextureFile("bark_albedo.jpg");
        _stemBarkNrm ??= LoadTextureFile("bark_normal.jpg");
        _stemBarkRgh ??= LoadTextureFile("bark_roughness.jpg");
        _organNrm ??= LoadTextureFile("humus_normal.jpg");
        _organRgh ??= LoadTextureFile("humus_roughness.jpg");

        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/species_pbr_flora.gdshader") };
        mat.SetShaderParameter("hex_apothem", _lookdevMode ? 999.0f : _sim.Microclimate.Hex.ApothemM);
        mat.SetShaderParameter("ambient_wetness", _lookdevMode ? 0.06f : _ambientWetness);
        mat.SetShaderParameter("has_stem_pbr", true);
        mat.SetShaderParameter("stem_albedo_tex", _stemBarkAlb);
        mat.SetShaderParameter("stem_normal_tex", _stemBarkNrm);
        mat.SetShaderParameter("stem_roughness_tex", _stemBarkRgh);
        mat.SetShaderParameter("has_organ_pbr", true);
        mat.SetShaderParameter("organ_normal_tex", _organNrm);
        mat.SetShaderParameter("organ_roughness_tex", _organRgh);

        string albAlpha = Path.Combine(spDir, "albedo_alpha.png");
        string albTile = Path.Combine(spDir, "albedo.png");
        string nrmPath = Path.Combine(spDir, "normal.png");
        string ormPath = Path.Combine(spDir, "orm_thickness.png");

        bool hasCutout = File.Exists(albAlpha);
        bool hasTile = File.Exists(albTile);
        if (hasCutout) mat.SetShaderParameter("albedo_alpha_tex", LoadTexAbs(albAlpha));
        else if (hasTile) mat.SetShaderParameter("albedo_alpha_tex", LoadTexAbs(albTile));
        if (File.Exists(nrmPath)) mat.SetShaderParameter("normal_tex", LoadTexAbs(nrmPath));
        if (File.Exists(ormPath)) mat.SetShaderParameter("orm_thickness_tex", LoadTexAbs(ormPath));

        string secAlb = Path.Combine(spDir, "bladder_albedo_alpha.png");
        string secNrm = Path.Combine(spDir, "bladder_normal.png");
        string secOrm = Path.Combine(spDir, "bladder_orm_thickness.png");
        if (File.Exists(secAlb) && File.Exists(secNrm) && File.Exists(secOrm))
        {
            mat.SetShaderParameter("has_secondary_tex", true);
            mat.SetShaderParameter("secondary_albedo_tex", LoadTexAbs(secAlb));
            mat.SetShaderParameter("secondary_normal_tex", LoadTexAbs(secNrm));
            mat.SetShaderParameter("secondary_orm_tex", LoadTexAbs(secOrm));
        }

        mat.SetShaderParameter("use_alpha_scissor", hasCutout);
        mat.SetShaderParameter("is_tileable", hasTile && !hasCutout);
        mat.SetShaderParameter("is_aquatic", speciesId is
            "ribbon_vein_current_weed" or "coin_pelt_floating_mat" or "pebble_clasp_river_pod" or
            "bubble_comb_creek_moss" or "lantern_bladder_wort" or "chimney_spore_bog_lotus" or "silt_curtain_horn_alga");
        mat.SetShaderParameter("is_slime", false);
        mat.SetShaderParameter("stem_color", speciesId switch
        {
            "wire_stitch_runner" or "rust_comb_bark_moss" => new Color(0.42f, 0.22f, 0.12f),
            "coin_pelt_floating_mat" or "soot_velvet_giant_forb" => new Color(0.24f, 0.16f, 0.22f),
            "knuckle_cane_reed" or "bell_rung_cane_horsetail" => new Color(0.32f, 0.36f, 0.22f),
            "tallow_bell_stalk" or "lattice_veil_stinkhorn" => new Color(0.68f, 0.62f, 0.50f),
            "silt_umbrella_fern" or "bellows_frond_cycad" => new Color(0.22f, 0.18f, 0.10f),
            _ => new Color(0.24f, 0.20f, 0.14f)
        });
        mat.SetShaderParameter("secondary_color", speciesId switch
        {
            "knuckle_cane_reed" or "turgor_bladder_lichen" => new Color(0.42f, 0.50f, 0.28f),
            "tallow_bell_stalk" => new Color(0.18f, 0.14f, 0.10f),
            "thigmotropic_resin_strangler" => new Color(0.86f, 0.52f, 0.10f),
            "bell_rung_cane_horsetail" => new Color(0.64f, 0.42f, 0.22f),
            "sponge_gall_elderbrush" => new Color(0.62f, 0.48f, 0.30f),
            "lattice_veil_stinkhorn" => new Color(0.88f, 0.48f, 0.40f),
            "hump_leaf_bramble" => new Color(0.28f, 0.12f, 0.18f),
            "wax_bead_umbrella_sedge" => new Color(0.88f, 0.86f, 0.80f),
            "dew_lens_puddle_violet" or "glass_bead_mist_lichen" => new Color(0.76f, 0.88f, 0.90f),
            "bubble_comb_creek_moss" => new Color(0.84f, 0.94f, 0.92f),
            "pebble_toe_succulent" => new Color(0.68f, 0.36f, 0.26f),
            "calcifying_drip_moss" or "chalk_plate_shelf_cluster" => new Color(0.82f, 0.80f, 0.72f),
            "lantern_bladder_wort" => new Color(0.46f, 0.58f, 0.28f),
            "chimney_spore_bog_lotus" => new Color(0.44f, 0.38f, 0.24f),
            "siphon_bulb_air_vine" => new Color(0.36f, 0.56f, 0.34f),
            _ => new Color(0.48f, 0.30f, 0.16f)
        });
        mat.SetShaderParameter("secondary_roughness", speciesId switch
        {
            "thigmotropic_resin_strangler" or "dew_lens_puddle_violet" or "glass_bead_mist_lichen" or "bubble_comb_creek_moss" => 0.12f,
            "tallow_bell_stalk" or "wax_bead_umbrella_sedge" or "siphon_bulb_air_vine" or "lantern_bladder_wort" => 0.22f,
            "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "bell_rung_cane_horsetail" => 0.72f,
            _ => 0.36f
        });
        mat.SetShaderParameter("cuticle_clearcoat", speciesId switch
        {
            "ribbon_vein_current_weed" or "dew_lens_puddle_violet" or "bubble_comb_creek_moss" or "lantern_bladder_wort" => 0.36f,
            "coin_pelt_floating_mat" or "wire_stitch_runner" or "thigmotropic_resin_strangler" or "tank_cradle_rosette" => 0.16f,
            "soot_velvet_giant_forb" or "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "beard_skein_epiphyte" => 0.0f,
            "silt_umbrella_fern" or "bellows_frond_cycad" => 0.18f,
            _ => 0.10f
        });
        mat.SetShaderParameter("roughness_scale", speciesId switch
        {
            "soot_velvet_giant_forb" or "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "beard_skein_epiphyte" => 1.25f,
            "coin_pelt_floating_mat" => 1.15f,
            _ => 1.0f
        });
        mat.SetShaderParameter("specular_strength", speciesId switch
        {
            "soot_velvet_giant_forb" or "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "beard_skein_epiphyte" => 0.04f,
            "coin_pelt_floating_mat" => 0.08f,
            _ => 0.14f
        });
        mat.SetShaderParameter("backlight_strength", speciesId switch
        {
            "ribbon_vein_current_weed" or "bladder_gourd_shrub" or "lantern_bladder_wort" or "silt_curtain_horn_alga" => 0.72f,
            "silt_umbrella_fern" or "cleft_ear_herb" or "pelt_shield_forb" or "chimney_spore_bog_lotus" => 0.48f,
            _ => 0.28f
        });
        return mat;
    }

    private void ResetSpeciesVisibleCounts()
    {
        foreach (var mm in _speciesFloraMeshes.Values)
            mm.VisibleInstanceCount = 0;
    }

    private void UpdateInterpolatedVisuals(float alpha)
    {
        _bridge.PackSpeciesFloraMultiMeshes(alpha, GetOrCreateSpeciesMultiMesh, ResetSpeciesVisibleCounts);
        _bridge.PackFaunaMultiMeshes(alpha, _faunaMultiMeshes);
        _bridge.PackLitterMultiMesh(_litterMultiMesh);
        _stemsDirty = false;
    }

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
                AdvanceSimDays(60.0f);
                SaveShot(Path.Combine(capDir, "island_default_day60.png"));
                _cameraRig.ApplyPresetImmediate(3);
                break;
            case 1:
                SaveShot(Path.Combine(capDir, "pilot_tree_closeup.png"));
                _cameraRig.ApplyPresetImmediate(2);
                break;
            case 2:
                SaveShot(Path.Combine(capDir, "island_macro_creek.png"));
                _cameraRig.ApplyPresetImmediate(4);
                break;
            case 3:
                SaveShot(Path.Combine(capDir, "island_rim_underside.png"));
                SwitchBiomePreset("cascading_falls");
                SwitchPilotTree("chalk_knuckle_ironbough");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 4:
                SaveShot(Path.Combine(capDir, "island_cascading_falls.png"));
                SwitchBiomePreset("misty_cloud_forest");
                SwitchPilotTree("glass_pith_lantern_banyan");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 5:
                SaveShot(Path.Combine(capDir, "island_misty_cloud_forest.png"));
                SwitchBiomePreset("arid_canyon");
                SwitchPilotTree("censer_pod_weeping_alder");
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 6:
                SaveShot(Path.Combine(capDir, "island_arid_canyon.png"));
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
            renderer = "Godot 4.7.1 Forward+ (.NET 8) - 8m Floating Hex Island",
            resolution = "1600x900",
            samples = sorted.Count,
            avg_frame_ms = Math.Round(avg, 2),
            avg_fps = Math.Round(1000.0 / avg, 1),
            p95_frame_ms = Math.Round(p95, 2),
            p99_frame_ms = Math.Round(p99, 2),
            total_flora_species = _sim.Species.FloraList.Count,
            total_fauna_species = _sim.Species.FaunaList.Count,
            total_presets = _sim.Presets.All.Count,
            pilot_trees = PilotTreeCatalog.All.Count
        };
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    private readonly List<(string Kind, string Id)> _lookdevShots = new();
    private MeshInstance3D? _lookdevPedestal;

    private void SetupLookdevStage()
    {
        _cameraRig.SetProcess(false);
        _terrainInst.Visible = false;
        _undersideInst.Visible = false;
        _waterInst.Visible = false;
        _pilotWoodInst.Visible = false;
        _pilotCanopyInst.Visible = false;
        _propsRoot.Visible = false;
        _speciesFloraRoot.Visible = false;

        foreach (Node child in GetChildren())
        {
            if (child is Node3D n3 &&
                (n3.Name.ToString().StartsWith("Fauna_") ||
                 n3.Name == "LitterTokens" ||
                 n3.Name.ToString().StartsWith("Organs_")))
            {
                n3.Visible = false;
            }
        }

        _lookdevRoot = new Node3D { Name = "LookdevStage" };
        AddChild(_lookdevRoot);

        var pedMat = new StandardMaterial3D { AlbedoColor = new Color(0.14f, 0.13f, 0.12f), Roughness = 0.85f };
        _lookdevPedestal = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.55f, BottomRadius = 0.60f, Height = 0.04f },
            Position = new Vector3(0f, -0.02f, 0f),
            MaterialOverride = pedMat
        };
        _lookdevRoot.AddChild(_lookdevPedestal);

        _lookdevShots.Clear();
        foreach (var pt in PilotTreeCatalog.All)
            _lookdevShots.Add(("pilot", pt.Id));
        var floraIds = new List<string>();
        foreach (var f in _sim.Species.FloraList) floraIds.Add(f.SpeciesId);
        floraIds.Sort(StringComparer.Ordinal);
        foreach (var fid in floraIds)
            _lookdevShots.Add(("flora", fid));
        var faunaIds = new List<string>();
        foreach (var fa in _sim.Species.FaunaList) faunaIds.Add(fa.SpeciesId);
        faunaIds.Sort(StringComparer.Ordinal);
        foreach (var fid in faunaIds)
            _lookdevShots.Add(("fauna", fid));
    }

    private void StepLookdev(float dt)
    {
        _settleFrames++;
        if (_settleFrames < 4) return;
        _settleFrames = 0;

        string capDir = Path.Combine(_repoRoot, "captures", "lookdev");
        Directory.CreateDirectory(capDir);

        if (_captureStage > 0 && _captureStage <= _lookdevShots.Count)
        {
            var prev = _lookdevShots[_captureStage - 1];
            SaveShot(Path.Combine(capDir, $"{prev.Kind}_{prev.Id}.png"));
        }

        if (_captureStage >= _lookdevShots.Count)
        {
            GD.Print($"[Lookdev] All {_lookdevShots.Count} isolated portraits captured to {capDir}. Exiting.");
            GetTree().Quit(0);
            return;
        }

        var oldSubs = new List<Node>();
        foreach (Node c in _lookdevRoot!.GetChildren())
            if (c.Name.ToString().StartsWith("Subject")) oldSubs.Add(c);
        foreach (var old in oldSubs)
        {
            _lookdevRoot.RemoveChild(old);
            old.QueueFree();
        }

        var spec = _lookdevShots[_captureStage];
        var subject = new Node3D { Name = "Subject" };
        _lookdevRoot.AddChild(subject);

        Aabb aabb = new Aabb(new Vector3(-0.2f, 0f, -0.2f), new Vector3(0.4f, 0.4f, 0.4f));

        if (spec.Kind == "pilot")
        {
            PilotTreeDef ptDef = PilotTreeCatalog.All[0];
            foreach (var pt in PilotTreeCatalog.All)
                if (pt.Id == spec.Id) { ptDef = pt; break; }
            var ptState = new PilotTreeState(ptDef, 0, 0x12345678UL, _sim.Microclimate.Hex, (_, _) => 0f);
            var res = PilotTreeBuilder.BuildPilotTree(ptState, (_, _) => 0f, _sim.Microclimate.Hex, fullRound: true);
            subject.Position = new Vector3(-ptState.AnchorM.X, -ptState.BaseHeightM, -ptState.AnchorM.Y);

            var woodMat = (ShaderMaterial)_pilotWoodMat.Duplicate();
            string spDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", spec.Id);
            string spAlb = Path.Combine(spDir, "albedo.png");
            string spNrm = Path.Combine(spDir, "normal.png");
            if (File.Exists(spAlb) && File.Exists(spNrm))
            {
                woodMat.SetShaderParameter("bark_albedo", LoadTexAbs(spAlb));
                woodMat.SetShaderParameter("bark_normal", LoadTexAbs(spNrm));
                woodMat.SetShaderParameter("bark_tint", new Color(0.88f, 0.87f, 0.85f));
            }
            woodMat.SetShaderParameter("moss_amount", res.MossAmount);
            woodMat.SetShaderParameter("hex_apothem", 999.0f);
            subject.AddChild(new MeshInstance3D { Mesh = res.WoodMesh, MaterialOverride = woodMat });

            var canMat = (ShaderMaterial)_pilotCanopyMat.Duplicate();
            canMat.SetShaderParameter("foliage_color", new Color(ptDef.FoliageColor.X, ptDef.FoliageColor.Y, ptDef.FoliageColor.Z));
            canMat.SetShaderParameter("bark_color", new Color(ptDef.BarkColor.X, ptDef.BarkColor.Y, ptDef.BarkColor.Z));
            var cmm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = false,
                Mesh = _pilotSprigMeshes[res.SprigType],
                InstanceCount = res.Sprigs.Count,
                VisibleInstanceCount = res.Sprigs.Count
            };
            for (int i = 0; i < res.Sprigs.Count; i++)
            {
                cmm.SetInstanceTransform(i, res.Sprigs[i].Transform);
                cmm.SetInstanceCustomData(i, res.Sprigs[i].CustomData);
            }
            subject.AddChild(new MultiMeshInstance3D { Multimesh = cmm, MaterialOverride = canMat });
            aabb = res.WoodMesh.GetAabb();
            aabb.Position += subject.Position;
        }
        else if (spec.Kind == "fauna")
        {
            string spDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", spec.Id);
            Mesh fMesh = LoadGlbMeshAbs(Path.Combine(spDir, "model.glb"));
            var fMat = new StandardMaterial3D { Roughness = 0.55f };
            string albP = Path.Combine(spDir, "albedo.png");
            string nrmP = Path.Combine(spDir, "normal.png");
            string ormP = Path.Combine(spDir, "orm_thickness.png");
            if (File.Exists(albP)) fMat.AlbedoTexture = LoadTexAbs(albP);
            if (File.Exists(nrmP)) { fMat.NormalEnabled = true; fMat.NormalTexture = LoadTexAbs(nrmP); }
            if (File.Exists(ormP))
            {
                var ormTex = LoadTexAbs(ormP);
                fMat.RoughnessTexture = ormTex;
                fMat.RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Green;
                fMat.AOTexture = ormTex;
                fMat.AOTextureChannel = BaseMaterial3D.TextureChannel.Red;
                fMat.AOEnabled = true;
            }
            subject.AddChild(new MeshInstance3D { Mesh = fMesh, MaterialOverride = fMat });
            aabb = fMesh.GetAabb();
        }
        else
        {
            string spDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", spec.Id);
            var mat = CreateWave1SpeciesMaterial(spec.Id, spDir);
            Mesh mesh = LoadGlbMeshAbs(Path.Combine(spDir, "stage2.glb"));
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = false,
                InstanceCount = 1,
                VisibleInstanceCount = 1,
                Mesh = mesh
            };
            mm.SetInstanceTransform(0, Transform3D.Identity);
            mm.SetInstanceCustomData(0, new Color(1.0f, 1.0f, 0.0f, 0.5f));
            subject.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = mat });
            aabb = mesh.GetAabb();
        }

        Vector3 center = aabb.GetCenter();
        float radius = Mathf.Max(0.08f, aabb.Size.Length() * 0.52f);
        float dist = radius * 2.45f;
        if (_lookdevPedestal != null)
        {
            float pedScale = Mathf.Clamp(radius * 1.65f, 0.35f, 5.5f);
            _lookdevPedestal.Scale = new Vector3(pedScale, 1f, pedScale);
        }

        _cameraRig.Camera.GlobalPosition = center + new Vector3(dist * 0.72f, dist * 0.38f, dist * 0.72f);
        _cameraRig.Camera.LookAt(center, Vector3.Up);
        _captureStage++;
    }
}
