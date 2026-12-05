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
    private MeshInstance3D _rimRootsInst = null!;
    private MeshInstance3D _waterInst = null!;
    private Vector3? _stumpWorldPosM;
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
    private readonly Dictionary<string, MultiMesh> _speciesFaunaMeshes = new(StringComparer.Ordinal);
    private Node3D _speciesFaunaRoot = null!;
    private MultiMesh _litterMultiMesh = null!;
    private MultiMeshInstance3D _pebbleInst = null!;
    private MultiMesh _pebbleMultiMesh = null!;
    private MultiMeshInstance3D _moteInst = null!;
    private MultiMesh _moteMultiMesh = null!;
    private MultiMeshInstance3D _springMarkerInst = null!;
    private MultiMesh _springMarkerMm = null!;
    private Node3D _speciesFloraRoot = null!;
    private ShaderMaterial _speciesFloraMat = null!;
    private readonly Dictionary<string, MultiMesh> _speciesFloraMeshes = new(StringComparer.Ordinal);
    private readonly List<(MultiMesh Mm, MultiMeshInstance3D Inst)> _speciesFloraInstances = new(256);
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
    private Image _terrainHeightImg = null!;
    private ImageTexture _terrainHeightTex = null!;

    private readonly byte[] _colonyBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 4];
    private readonly byte[] _overlayBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 3];
    private readonly byte[] _waterBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 16];
    private readonly byte[] _terrainHeightBytes = new byte[MicroclimateGrid.Nx * MicroclimateGrid.Nz * 4];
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
    private float _springFlowRate = 4.5f;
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
    private float[]? _creekStrokeBaseline;
    private Vec2? _lastCreekStampSim;
    private Mesh? _rockGhostMesh;
    private readonly List<PlacedPropRecord> _placedRocks = new();
    private int _nextRockId = 1;
    private readonly List<EcoHistoryPoint> _history = new();
    private double _lastHistoryDay = -1.0;

    private static readonly float[] SpeedSteps = [1f, 10f, 50f, 100f];
    private int _speedIndex;

    private bool _captureVerify;
    private bool _lookdevMode;
    private bool _inSituReviewMode;
    private Node3D? _lookdevRoot;
    private readonly List<double> _frameTimesMs = new(512);
    private readonly List<(Action Setup, string FileName)> _inSituSteps = new();
    private readonly Dictionary<string, object> _inSituDiagnostics = new();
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
    public float SpringFlowRate => _springFlowRate;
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
        _inSituReviewMode = OS.GetCmdlineUserArgs().Contains("--in-situ-review");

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
        else if (_inSituReviewMode)
        {
            GD.Print("[InSituReview] Mode enabled. Capturing 27-shot in-situ ecosystem & species review...");
            _uiLayer.Visible = false;
            _overlay.HideCursor();
            _cameraRig.SetProcess(false);
            BuildInSituReviewPlan();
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
            _rimRootsInst.Mesh = TerrainMeshBuilder.BuildRimRootTendrilsMesh(
                _sim.Microclimate.TerrainHeightCm, _sim.Microclimate.Hex, _sim.WorldSeed);
            _sim.TerrainDirty = false;
        }
        _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(
            _sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex, _sim.Hydrology.MineralDamCm);
        UpdateSpringMarkers();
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
            AmbientLightEnergy = 0.78f,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.05f,
            SsaoEnabled = true,
            SsaoIntensity = 1.55f,
            SsilEnabled = false,
            GlowEnabled = true,
            GlowIntensity = 0.18f,
            GlowBloom = 0.03f
        };
        _worldEnv = env;
        worldEnv.Environment = env;
        AddChild(worldEnv);

        // Warm golden-hour sunlight casting rich dappled shadows across the 8.0m floating island
        _sunLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-38f, 38f, 0f),
            LightColor = new Color(1.0f, 0.94f, 0.83f),
            LightEnergy = 2.40f,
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
            LightColor = new Color(0.74f, 0.85f, 0.96f),
            LightEnergy = 0.34f,
            ShadowEnabled = false
        };
        AddChild(_skyFill);

        // Subtle cool rim light separating island underside & tree crown from the void
        _rimLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-22f, -148f, 0f),
            LightColor = new Color(0.85f, 0.91f, 1.0f),
            LightEnergy = 0.45f,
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
        _waterImg = Image.CreateEmpty(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgbaf);
        _waterTex = ImageTexture.CreateFromImage(_waterImg);
        _overlayImg = Image.CreateEmpty(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgb8);
        _overlayTex = ImageTexture.CreateFromImage(_overlayImg);
        _terrainHeightImg = Image.CreateEmpty(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rf);
        _terrainHeightTex = ImageTexture.CreateFromImage(_terrainHeightImg);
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
        using var img = Image.LoadFromFile(fullPath);
        if (img != null && !img.HasMipmaps())
            img.GenerateMipmaps();
        var tex = ImageTexture.CreateFromImage(img);
        _texCache[fullPath] = tex;
        return tex;
    }

    private Mesh LoadGlbMesh(string relPath) =>
        LoadGlbMeshAbs(Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", relPath));

    private Mesh LoadGlbMeshAbs(string full)
    {
        using var gltf = new GltfDocument();
        using var state = new GltfState();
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
        using var gltf = new GltfDocument();
        using var state = new GltfState();
        if (gltf.AppendFromFile(full, state) != Error.Ok) return null;
        var sceneRoot = gltf.GenerateScene(state);
        var meshInst = FindFirstMeshInstance(sceneRoot);
        if (meshInst?.Mesh == null) { sceneRoot.QueueFree(); return null; }

        Aabb aabb = meshInst.Mesh.GetAabb();
        Vector3 localOffset = new(-aabb.GetCenter().X, -aabb.Position.Y, -aabb.GetCenter().Z);

        float rFootM = Mathf.Max(aabb.Size.X, aabb.Size.Z) * 0.46f * scale;
        var simCenter = HexDomain.WorldXZToSim(posM.X, posM.Z);
        float minFootY = _sim.Microclimate.SampleTerrainHeightCm(simCenter.X, simCenter.Y) * S;
        for (int k = 0; k < 12; k++)
        {
            float ang = k * (Mathf.Tau / 12f);
            float sx = posM.X + Mathf.Cos(ang) * rFootM;
            float sz = posM.Z + Mathf.Sin(ang) * rFootM;
            var sSim = HexDomain.WorldXZToSim(sx, sz);
            float hy = _sim.Microclimate.SampleTerrainHeightCm(sSim.X, sSim.Y) * S;
            if (hy < minFootY) minFootY = hy;
        }
        float sinkDepth = Mathf.Max(0.03f, 0.22f * aabb.Size.Y * scale);
        posM.Y = Mathf.Min(posM.Y, minFootY - sinkDepth);

        var tNrmSim = _sim.Microclimate.SampleTerrainNormal(simCenter.X, simCenter.Y);
        Vector3 tNrm = new(tNrmSim.X, tNrmSim.Y, tNrmSim.Z);
        if (tNrm.LengthSquared() < 1e-4f) tNrm = Vector3.Up;
        tNrm = tNrm.Normalized();
        float maxTiltRad = Mathf.DegToRad(14f);
        float angleToUp = Vector3.Up.AngleTo(tNrm);
        Vector3 clampedUp = angleToUp > 1e-4f
            ? Vector3.Up.Slerp(tNrm, Mathf.Min(1f, maxTiltRad / angleToUp)).Normalized()
            : Vector3.Up;
        Vector3 refAx = Mathf.Abs(clampedUp.Y) < 0.92f ? Vector3.Up : Vector3.Right;
        Vector3 right = refAx.Cross(clampedUp).Normalized();
        Vector3 fwd = clampedUp.Cross(right).Normalized();
        Basis slopeBasis = new Basis(right, clampedUp, fwd);
        Basis rotBasis = Basis.FromEuler(new Vector3(Mathf.DegToRad(rotDeg.X), Mathf.DegToRad(rotDeg.Y), Mathf.DegToRad(rotDeg.Z)));

        var holder = new Node3D
        {
            Transform = new Transform3D((slopeBasis * rotBasis).Scaled(new Vector3(scale, scale, scale)), posM)
        };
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
        _terrainMat.SetShaderParameter("water_depth_tex", _waterTex);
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

        var rimRootsMat = new StandardMaterial3D
        {
            AlbedoTexture = LoadTextureFile("bark_albedo.jpg"),
            NormalEnabled = true,
            NormalTexture = LoadTextureFile("bark_normal.jpg"),
            RoughnessTexture = LoadTextureFile("bark_roughness.jpg"),
            AlbedoColor = new Color(0.42f, 0.34f, 0.25f),
            Roughness = 0.88f
        };
        _rimRootsInst = new MeshInstance3D
        {
            Name = "FloatingRimRoots",
            Mesh = TerrainMeshBuilder.BuildRimRootTendrilsMesh(_sim.Microclimate.TerrainHeightCm, _sim.Microclimate.Hex, _sim.WorldSeed),
            MaterialOverride = rimRootsMat
        };
        AddChild(_rimRootsInst);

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
        _waterMat.SetShaderParameter("hex_apothem", _sim.Microclimate.Hex.ApothemM);
        _waterInst = new MeshInstance3D
        {
            Name = "ShallowWater",
            Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex, _sim.Hydrology.MineralDamCm),
            Position = Vector3.Zero,
            MaterialOverride = _waterMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_waterInst);

        _springMarkerMm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = false,
            UseColors = false,
            InstanceCount = 32,
            VisibleInstanceCount = 0,
            Mesh = new TorusMesh { InnerRadius = 0.055f, OuterRadius = 0.095f, Rings = 24, RingSegments = 8 }
        };
        _springMarkerInst = new MultiMeshInstance3D
        {
            Name = "SpringMarkers",
            Multimesh = _springMarkerMm,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.55f, 0.92f, 0.98f, 0.72f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_springMarkerInst);
        UpdateSpringMarkers();

        _stemMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/vascular_stem.gdshader") };
        _stemMat.SetShaderParameter("bark_albedo", LoadTextureFile("bark_albedo.jpg"));
        _stemMat.SetShaderParameter("bark_normal", LoadTextureFile("bark_normal.jpg"));
        _stemMat.SetShaderParameter("bark_roughness", LoadTextureFile("bark_roughness.jpg"));
        _stemMeshInst = new MeshInstance3D { Name = "VascularStems", MaterialOverride = _stemMat, Visible = false };
        AddChild(_stemMeshInst);

        _speciesFloraMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/species_flora.gdshader") };
        _speciesFloraMat.SetShaderParameter("hex_apothem", _sim.Microclimate.Hex.ApothemM);
        _speciesFloraMat.SetShaderParameter("terrain_height_tex", _terrainHeightTex);
        _speciesFloraMat.SetShaderParameter("enable_terrain_conform", !_lookdevMode);
        _speciesFloraRoot = new Node3D { Name = "SpeciesFlora" };
        AddChild(_speciesFloraRoot);
    }

    private readonly List<(Vector3 Center, float Radius)> _cameraObstacles = new();

    private void PopulateBiomeProps(string presetId)
    {
        _placedRocks.Clear();
        _cameraObstacles.Clear();
        _stumpWorldPosM = null;
        _sim.Microclimate.ClearHardscapeProps();
        foreach (Node c in _propsRoot.GetChildren())
            c.QueueFree();

        bool isAridOrCold = presetId.Contains("arid") || presetId.Contains("tundra") || presetId.Contains("rock");
        bool isDeepWater = presetId.Contains("deep_inlet") || presetId.Contains("isolated_pond");
        // Compact grounded rock photogrammetry assets (never giant 4.6m sand_rocks_small_01 terrain sheet!)
        string rockAsset = isAridOrCold ? "namaqualand_boulder_02" : "rock_moss_set_02";
        string rockGltf = $"{rockAsset}_1k.gltf";
        float rockScaleMain = isAridOrCold ? 0.26f : 0.50f;

        Vector3? FindDryBankPos(float prefX, float prefZ, float sinkM, float footRSim = 3.0f, float maxSlopeDiff = 1.0f)
        {
            bool IsDryNeighborhood(float xSim, float zSim)
            {
                // Generous hex edge margin so wide photogrammetry boulders/debris never poke out of the island rim!
                if (!_sim.Microclimate.Hex.ContainsSim(xSim, zSim, 9.5f + footRSim)) return false;
                int cx = Mathf.Clamp((int)(xSim / _sim.Microclimate.CellXCm), 2, MicroclimateGrid.Nx - 3);
                int cz = Mathf.Clamp((int)(zSim / _sim.Microclimate.CellZCm), 2, MicroclimateGrid.Nz - 3);
                for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                        if (_sim.Hydrology.WaterDepthCm[(cz + dz) * MicroclimateGrid.Nx + (cx + dx)] > 0.05f)
                            return false;

                float minH = float.MaxValue, maxH = float.MinValue;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * (Mathf.Tau / 8f);
                    float h = _sim.Microclimate.SampleTerrainHeightCm(xSim + Mathf.Cos(a) * footRSim, zSim + Mathf.Sin(a) * footRSim);
                    if (h < minH) minH = h;
                    if (h > maxH) maxH = h;
                }
                return (maxH - minH) <= maxSlopeDiff;
            }

            float GroundMinM(float xSim, float zSim)
            {
                float minH = _sim.Microclimate.SampleTerrainHeightCm(xSim, zSim);
                float r = footRSim * 1.15f;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * (Mathf.Tau / 8f);
                    minH = Mathf.Min(minH, _sim.Microclimate.SampleTerrainHeightCm(xSim + Mathf.Cos(a) * r, zSim + Mathf.Sin(a) * r));
                }
                return minH * S - sinkM;
            }

            if (IsDryNeighborhood(prefX, prefZ))
                return new Vector3((prefX - 30f) * S, GroundMinM(prefX, prefZ), (prefZ - 30f) * S);

            for (float r = 2.0f; r <= 20.0f; r += 2.0f)
            {
                for (int a = 0; a < 16; a++)
                {
                    float ang = a * (Mathf.Tau / 16f);
                    float tx = prefX + Mathf.Cos(ang) * r;
                    float tz = prefZ + Mathf.Sin(ang) * r;
                    if (IsDryNeighborhood(tx, tz))
                        return new Vector3((tx - 30f) * S, GroundMinM(tx, tz), (tz - 30f) * S);
                }
            }

            // Never silently fall back onto a steep or wet creek bank!
            return null;
        }

        Vector3? AddGroundedProp(string asset, string gltf, float prefX, float prefZ, float sinkM, Vector3 rotDeg, float scale, float footRSim, float maxSlopeDiff = 1.0f)
        {
            Vector3? found = FindDryBankPos(prefX, prefZ, sinkM, footRSim, maxSlopeDiff);
            if (!found.HasValue) return null;
            Vector3 posM = found.Value;
            PlacePhotogrammetryProp(asset, gltf, posM, rotDeg, scale);
            var simPt = HexDomain.WorldXZToSim(posM.X, posM.Z);
            _sim.Microclimate.AddHardscapeProp(new Vec3(simPt.X, posM.Y / S, simPt.Y), footRSim);
            return posM;
        }

        AddGroundedProp(rockAsset, rockGltf, 20f, 21f, 0.08f, new Vector3(0f, 25f, 0f), rockScaleMain, 2.6f);
        AddGroundedProp(rockAsset, rockGltf, 44f, 40f, 0.07f, new Vector3(0f, 145f, 0f), rockScaleMain * 0.82f, 2.4f);

        if (isAridOrCold)
        {
            AddGroundedProp("dead_quiver_branch_01", "dead_quiver_branch_01_1k.gltf", 18f, 38f, 0.04f, new Vector3(8f, 45f, -6f), 0.65f, 2.4f);
        }
        else if (!isDeepWater)
        {
            _stumpWorldPosM = AddGroundedProp("tree_stump_01", "tree_stump_01_1k.gltf", 15.5f, 41.5f, 0.05f, new Vector3(0f, -35f, 0f), 0.62f, 2.8f, maxSlopeDiff: 1.35f);
            AddGroundedProp("bark_debris_01", "bark_debris_01_1k.gltf", 18f, 21f, 0.04f, new Vector3(4f, 65f, -3f), 0.58f, 2.0f);
            AddGroundedProp("moss_01", "moss_01_1k.gltf", 23f, 20f, 0.03f, new Vector3(0f, 15f, 0f), 0.62f, 1.8f);
        }

        // Remove any initial ground plants that overlap newly registered prop footprints
        _sim.VascularPlants.RemoveAll(p => !p.IsEpiphyticOrElevated && _sim.Microclimate.IsBlockedByHardscapeOrRoot(p.RootPosCm.X, p.RootPosCm.Z, 0.25f));
        PopulateCreekPebbles();
    }

    private void PopulateCreekPebbles()
    {
        if (_pebbleMultiMesh == null) return;
        var rng = new DeterministicRng(_sim.WorldSeed ^ 0x9EBB1E5UL);
        int placed = 0;
        int maxPebbles = _pebbleMultiMesh.InstanceCount;
        for (int z = 3; z < MicroclimateGrid.Nz - 3 && placed < maxPebbles; z++)
        {
            for (int x = 3; x < MicroclimateGrid.Nx - 3 && placed < maxPebbles; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!_sim.Microclimate.InHexMask[idx]) continue;
                float wd = _sim.Hydrology.WaterDepthCm[idx];
                if (wd < 0.14f) continue;

                int count = wd > 0.8f ? 3 : 2;
                for (int c = 0; c < count && placed < maxPebbles; c++)
                {
                    float pxSim = (x + rng.Range(0.1f, 0.9f)) * _sim.Microclimate.CellXCm;
                    float pzSim = (z + rng.Range(0.1f, 0.9f)) * _sim.Microclimate.CellZCm;
                    float pyM = _sim.Microclimate.SampleTerrainHeightCm(pxSim, pzSim) * S - 0.008f;
                    Vector3 posM = new((pxSim - 30f) * S, pyM, (pzSim - 30f) * S);
                    float sx = rng.Range(0.038f, 0.095f);
                    float sy = sx * rng.Range(0.45f, 0.72f);
                    float sz = sx * rng.Range(0.76f, 1.24f);
                    Basis b = Basis.Identity
                        .Rotated(Vector3.Up, rng.Range(0f, Mathf.Tau))
                        .Rotated(Vector3.Right, rng.Range(-0.22f, 0.22f))
                        .Rotated(Vector3.Forward, rng.Range(-0.18f, 0.18f))
                        .Scaled(new Vector3(sx, sy, sz));
                    _pebbleMultiMesh.SetInstanceTransform(placed, new Transform3D(b, posM));
                    if (_pebbleMultiMesh.UseColors)
                    {
                        float tone = rng.Range(0.55f, 0.96f);
                        float warm = rng.Range(-0.06f, 0.08f);
                        _pebbleMultiMesh.SetInstanceColor(placed, new Color(
                            Mathf.Clamp(tone + warm, 0.35f, 1.0f),
                            Mathf.Clamp(tone + warm * 0.4f, 0.35f, 1.0f),
                            Mathf.Clamp(tone - warm * 0.5f, 0.32f, 0.98f),
                            1.0f));
                    }
                    placed++;
                }
            }
        }
        _pebbleMultiMesh.VisibleInstanceCount = placed;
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

        _speciesFaunaRoot = new Node3D { Name = "SpeciesFauna" };
        AddChild(_speciesFaunaRoot);

        var pebbleMat = new StandardMaterial3D
        {
            AlbedoTexture = LoadTextureFile("rock_albedo.jpg"),
            NormalEnabled = true,
            NormalTexture = LoadTextureFile("rock_normal.jpg"),
            RoughnessTexture = LoadTextureFile("rock_roughness.jpg"),
            Roughness = 0.42f,
            VertexColorUseAsAlbedo = true,
            AlbedoColor = new Color(0.56f, 0.54f, 0.50f)
        };
        string pebbleGlb = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "props", "creek_pebble.glb");
        Mesh pebbleMesh = File.Exists(pebbleGlb)
            ? LoadGlbMeshAbs(pebbleGlb)
            : new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 10, Rings = 6 };
        _pebbleMultiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            InstanceCount = 280,
            VisibleInstanceCount = 0,
            Mesh = pebbleMesh
        };
        _pebbleInst = new MultiMeshInstance3D { Name = "CreekPebbles", Multimesh = _pebbleMultiMesh, MaterialOverride = pebbleMat };
        AddChild(_pebbleInst);
        PopulateCreekPebbles();

        // Soft radial-faded translucent mist & pollen billboard motes (ZERO hard white spheres!)
        var moteMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/void_mist_mote.gdshader") };
        _moteMultiMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            InstanceCount = 84,
            VisibleInstanceCount = 84,
            Mesh = new QuadMesh { Size = new Vector2(1.0f, 1.0f) }
        };
        var moteRng = new DeterministicRng(777333UL);
        for (int i = 0; i < 84; i++)
        {
            bool isUnderMist = i >= 54;
            float ang = moteRng.Range(0f, Mathf.Tau);
            float rad = isUnderMist ? moteRng.Range(1.8f, 4.8f) : moteRng.Range(0.9f, 3.8f);
            // Keep canopy pollen strictly airborne (y >= 1.65m so zero motes intersect terrain/vignette cameras!)
            // and keep void mist strictly below the island rim (y <= -0.85m)
            float y = isUnderMist ? moteRng.Range(-2.9f, -0.85f) : moteRng.Range(1.65f, 3.95f);
            float sz = isUnderMist ? moteRng.Range(0.22f, 0.42f) : moteRng.Range(0.016f, 0.036f);
            float warmFrac = isUnderMist ? moteRng.Range(0.0f, 0.18f) : moteRng.Range(0.68f, 1.0f);
            float alpha = isUnderMist ? moteRng.Range(0.016f, 0.030f) : moteRng.Range(0.025f, 0.048f);
            _moteMultiMesh.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(new Vector3(sz, sz, sz)), new Vector3(Mathf.Cos(ang) * rad, y, Mathf.Sin(ang) * rad)));
            _moteMultiMesh.SetInstanceCustomData(i, new Color(warmFrac, alpha, 0f, 1f));
        }
        _moteInst = new MultiMeshInstance3D { Name = "VoidMistMotes", Multimesh = _moteMultiMesh, MaterialOverride = moteMat };
        AddChild(_moteInst);

        var litterMat = new StandardMaterial3D
        {
            AlbedoTexture = LoadTextureFile("bark_albedo.jpg"),
            NormalEnabled = true,
            NormalTexture = LoadTextureFile("humus_normal.jpg"),
            RoughnessTexture = LoadTextureFile("humus_roughness.jpg"),
            AlbedoColor = new Color(0.56f, 0.38f, 0.22f),
            Roughness = 0.84f
        };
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
        _creekStrokeBaseline = null;
        _lastCreekStampSim = null;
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
            case CaretakerToolKind.DigCreek:
                _sculptRadiusM = Mathf.Clamp(_sculptRadiusM * f, 0.25f, 1.80f);
                break;
            case CaretakerToolKind.PourWater:
            case CaretakerToolKind.DrainWater:
                _waterRadiusM = Mathf.Clamp(_waterRadiusM * f, 0.20f, 1.50f);
                break;
            case CaretakerToolKind.PlaceSpring:
                _springFlowRate = Mathf.Clamp(_springFlowRate * f, 1.0f, 12.0f);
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
        else if (_selectedHit.Kind == HitKind.Spring)
        {
            if (_sim.RemoveSpring(_selectedHit.EntityId))
            {
                UpdateSpringMarkers();
                SelectHit(WorldHit.None);
                _ui.Toast("Removed water spring", false);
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

        if (_toolMode is CaretakerToolKind.Inspect or CaretakerToolKind.PickPlant or CaretakerToolKind.PlaceSpring)
        {
            if (_toolMode is CaretakerToolKind.Inspect or CaretakerToolKind.PlaceSpring)
            {
                var sp = _sim.FindNearestSpring(simCm.X, simCm.Z, 2.2f);
                if (sp != null)
                {
                    float sy = _sim.Microclimate.SampleTerrainHeightCm(sp.XCm, sp.ZCm);
                    var wXZ = HexDomain.SimToWorldXZ(sp.XCm, sp.ZCm);
                    return new WorldHit(HitKind.Spring, sp.Id, new Vector3(wXZ.X, sy * S, wXZ.Y), new Vec3(sp.XCm, sy, sp.ZCm));
                }
            }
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
        if (_captureVerify || _inSituReviewMode) return;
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
            case CaretakerToolKind.DigCreek:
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
            case CaretakerToolKind.PlaceSpring:
                radiusM = _hoverHit.Kind == HitKind.Spring ? 0.20f : 0.22f;
                if (_hoverHit.Kind == HitKind.Spring)
                    _hoverPreviewError = "click to remove spring";
                break;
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
        if (_selectedHit.Kind == HitKind.Spring)
        {
            var sp = _sim.Hydrology.Springs.FirstOrDefault(s => s.Id == _selectedHit.EntityId);
            if (sp == null) { _overlay.ShowSelection(null, 0.1f); return; }
            float sy = _sim.Microclimate.SampleTerrainHeightCm(sp.XCm, sp.ZCm);
            var wXZ = HexDomain.SimToWorldXZ(sp.XCm, sp.ZCm);
            _overlay.ShowSelection(new Vector3(wXZ.X, sy * S, wXZ.Y), 0.22f);
            return;
        }
        _overlay.ShowSelection(_selectedHit.WorldPosM, 0.20f);
    }

    private static bool IsBrushTool(CaretakerToolKind k) => k is
        CaretakerToolKind.TerrainRaise or CaretakerToolKind.TerrainLower or CaretakerToolKind.TerrainSmooth or
        CaretakerToolKind.DigCreek or CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater or
        CaretakerToolKind.Nutrients;

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_captureVerify || _inSituReviewMode) return;
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    if (_hoverHit.IsHit)
                    {
                        if (_toolMode == CaretakerToolKind.DigCreek)
                        {
                            _creekStrokeBaseline = (float[])_sim.Microclimate.TerrainHeightCm.Clone();
                            _lastCreekStampSim = null;
                        }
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
                        _creekStrokeBaseline = null;
                        _lastCreekStampSim = null;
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
                        CaretakerToolKind.TerrainSmooth => CaretakerToolKind.DigCreek,
                        _ => CaretakerToolKind.TerrainRaise
                    });
                    break;
                case Key.H:
                    SetTool(_toolMode switch
                    {
                        CaretakerToolKind.PourWater => CaretakerToolKind.DrainWater,
                        CaretakerToolKind.DrainWater => CaretakerToolKind.PlaceSpring,
                        _ => CaretakerToolKind.PourWater
                    });
                    break;
                case Key.Bracketleft: ResizeTool(-1); break;
                case Key.Bracketright: ResizeTool(1); break;
                case Key.R when _toolMode == CaretakerToolKind.PlaceRock: RotateProp(); break;
                case Key.F when _selectedHit.IsHit: FocusSelected(); break;
                case Key.Delete when _selectedHit.Kind is HitKind.Flora or HitKind.Rock or HitKind.Spring: RemoveSelected(); break;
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
                var node = PlacePhotogrammetryProp("rock_moss_set_02", "rock_moss_set_02_1k.gltf", hit.WorldPosM - new Vector3(0f, 0.05f, 0f), new Vector3(0f, yawDeg, 0f), _rockScale);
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

            case CaretakerToolKind.DigCreek:
            {
                _creekStrokeBaseline ??= (float[])_sim.Microclimate.TerrainHeightCm.Clone();
                Vec2 cur = new(hitCm.X, hitCm.Z);
                Vec2 prev = _lastCreekStampSim ?? cur;
                _lastCreekStampSim = cur;
                if (_sim.DigCreekSegment(prev, cur, _sculptRadiusM * HexDomain.MetersToSimUnits, 1.5f, _creekStrokeBaseline))
                    SyncTerrainAndPresetState();
                break;
            }

            case CaretakerToolKind.PourWater:
                _sim.PourWater(hitCm.X, hitCm.Z, _waterRadiusM * HexDomain.MetersToSimUnits, 0.50f);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                UpdateDynamicFieldTextures();
                _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex, _sim.Hydrology.MineralDamCm);
                break;

            case CaretakerToolKind.DrainWater:
                if (_sim.DrainWater(hitCm.X, hitCm.Z, _waterRadiusM * HexDomain.MetersToSimUnits, 0.60f))
                {
                    _bridge.PushSnapshot(_sim.CaptureSnapshot);
                    UpdateDynamicFieldTextures();
                    _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(_sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex, _sim.Hydrology.MineralDamCm);
                }
                break;

            case CaretakerToolKind.PlaceSpring:
                if (hit.Kind == HitKind.Spring)
                {
                    if (_sim.RemoveSpring(hit.EntityId))
                    {
                        UpdateSpringMarkers();
                        UpdateWaterVisualsOnly();
                        _ui.Toast("Removed spring", false);
                    }
                }
                else
                {
                    var sp = _sim.PlaceSpring(hitCm.X, hitCm.Z, _springFlowRate, 1.6f);
                    if (sp != null)
                    {
                        UpdateSpringMarkers();
                        UpdateWaterVisualsOnly();
                        _ui.Toast($"Placed spring (flow {sp.FlowRateCmPerSec:0.0} cm/s)", false);
                    }
                    else
                    {
                        _ui.Toast("Place spring inside the island rim", true);
                    }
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
        if (_inSituReviewMode) { StepInSituReview(dt); return; }
        if (_captureVerify) { StepCaptureVerify(dt); return; }

        UpdateHoverAndOverlay();

        if (_strokeActive)
        {
            if (!Input.IsMouseButtonPressed(MouseButton.Left) || !IsBrushTool(_toolMode))
            {
                _strokeActive = false;
                _creekStrokeBaseline = null;
                _lastCreekStampSim = null;
                SyncTerrainAndPresetState();
            }
            else if (_hoverHit.IsHit)
            {
                _strokeAccum += delta;
                double interval = _toolMode == CaretakerToolKind.DigCreek ? 0.025 : 0.07;
                if (_strokeAccum >= interval)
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
            float hydroDt = Mathf.Clamp(dt * Mathf.Clamp(_speedMultiplier, 0.25f, 3.0f), 0f, 0.05f);
            _sim.StepHydrologyRealtime(hydroDt);
            UpdateWaterVisualsOnly();

            _tickAccumulator += dt * _speedMultiplier;
            int steps = 0;
            while (_tickAccumulator >= SimTickRealInterval && steps < 6)
            {
                _tickAccumulator -= SimTickRealInterval;
                _sim.Step(0.06f, SimTickRealInterval, stepWater: false);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                stepped = true;
                _stemsDirty = true;
                steps++;
            }
        }
        if (stepped)
        {
            UpdateDynamicFieldTextures();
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

    private readonly Dictionary<string, ShaderMaterial> _speciesMatById = new(StringComparer.Ordinal);

    private MultiMesh? GetOrCreateSpeciesMultiMesh(string speciesId, int stage, int variantIdx = 0)
    {
        int effVar = stage >= 2 ? (Math.Abs(variantIdx) % 3) : 0;
        string spDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", speciesId);
        string variantPath = stage >= 2 ? Path.Combine(spDir, $"stage{stage}_v{effVar}.glb") : string.Empty;
        string glbPath = (!string.IsNullOrEmpty(variantPath) && File.Exists(variantPath))
            ? variantPath
            : Path.Combine(spDir, $"stage{stage}.glb");
        int cacheVar = glbPath == variantPath ? effVar : 0;
        string key = $"{speciesId}__s{stage}_v{cacheVar}";

        if (_speciesFloraMeshes.TryGetValue(key, out var existing))
            return existing;

        if (File.Exists(glbPath))
        {
            Mesh glbMesh = LoadGlbMeshAbs(glbPath);
            if (!_speciesMatById.TryGetValue(speciesId, out var pbrMat))
            {
                pbrMat = CreateWave1SpeciesMaterial(speciesId, spDir);
                _speciesMatById[speciesId] = pbrMat;
                _speciesPbrMats.Add(pbrMat);
            }

            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                UseColors = false,
                InstanceCount = 256,
                VisibleInstanceCount = 0,
                Mesh = glbMesh
            };
            var mmInst = new MultiMeshInstance3D
            {
                Name = $"Species_{key}",
                Multimesh = mm,
                MaterialOverride = pbrMat,
                CastShadow = IsGroundMatSpecies(speciesId)
                    ? GeometryInstance3D.ShadowCastingSetting.Off
                    : GeometryInstance3D.ShadowCastingSetting.On
            };
            _speciesFloraMeshes[key] = mm;
            _speciesFloraInstances.Add((mm, mmInst));
            _speciesFloraRoot.AddChild(mmInst);
            return mm;
        }

        // Fallback to .vmesh if species hasn't been authored with GLB yet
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
        var fInst = new MultiMeshInstance3D
        {
            Name = $"Species_{speciesId}",
            Multimesh = fmm,
            MaterialOverride = _speciesFloraMat
        };
        _speciesFloraMeshes[speciesId] = fmm;
        _speciesFloraInstances.Add((fmm, fInst));
        _speciesFloraRoot.AddChild(fInst);
        return fmm;
    }

    private static bool IsGroundMatSpecies(string speciesId) => speciesId is
        "wire_stitch_runner" or "silt_cress_creeper" or "calcifying_drip_moss" or
        "turgor_bladder_lichen" or "bristle_mat_turf" or "dew_lens_puddle_violet" or
        "pebble_toe_succulent" or "glass_bead_mist_lichen" or "cleft_ear_herb" or
        "litter_tongue_sedge" or "spore_quill_lawn_rush" or "pebble_clasp_river_pod" or
        "bubble_comb_creek_moss" or "rust_comb_bark_moss" or "siphon_bulb_air_vine" or
        "jade_shamrock_sorrel_mat" or "creeping_garnet_cotoneaster" or "peacock_scale_spikemoss" or
        "copper_rim_pennywort_mat" or "frost_vein_deadnettle_patch" or "black_wire_maidenhair_patch" or
        "sunstone_thyme_cushion" or "velvet_lobelia_trail_mat" or "silver_awn_meadow_sward" or
        "ruby_bead_stonecrop_mat" or "fen_pearl_cranberry_weave" or "emerald_velvet_bolster_moss";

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
        mat.SetShaderParameter("terrain_height_tex", _terrainHeightTex);
        mat.SetShaderParameter("enable_terrain_conform", !_lookdevMode);
        int conformMode = IsGroundMatSpecies(speciesId)
            ? 0
            : (speciesId is "coin_pelt_floating_mat" or "beard_skein_epiphyte" ? 2 : 1);
        float basalConformH = speciesId switch
        {
            "silt_umbrella_fern" or "hump_leaf_bramble" or "rattle_sedge_tussock" or
            "bellows_frond_cycad" or "tank_cradle_rosette" or "shuttlecock_plume_fern" or
            "ribbed_drum_hosta" or "flint_dagger_rosette" or "copper_scale_tea_bush" or
            "resin_needle_krummholz" or "hook_comb_velvet_fern" or "velvet_spur_knucklewort" => 0.36f,
            "tallow_bell_stalk" or "lattice_veil_stinkhorn" or "thigmotropic_resin_strangler" or
            "amber_antler_clavaria" => 0.16f,
            _ => 0.24f
        };
        float rootAnchorR = speciesId switch
        {
            "bladder_gourd_shrub" or "sponge_gall_elderbrush" or "knuckle_cane_reed" or
            "bell_rung_cane_horsetail" or "pitcher_cowl_fungus" or "tallow_bell_stalk" or
            "tiered_pagoda_dogwood" or "wax_lantern_kalmia" or "brook_tassel_willowwort" or
            "fenestrate_rib_aralia" or "cinder_plume_bottlebrush" or "peat_wing_myrtle" or
            "gnarl_loom_drupebrush" or "jaw_spindle_candelabra" => 0.18f,
            _ => 0.09f
        };
        mat.SetShaderParameter("ground_conform_mode", conformMode);
        mat.SetShaderParameter("basal_conform_height", basalConformH);
        mat.SetShaderParameter("root_anchor_radius", rootAnchorR);
        mat.SetShaderParameter("ground_clearance", conformMode == 0 ? 0.005f : 0.012f);
        mat.SetShaderParameter("support_cushion", conformMode == 0 ? 0.025f : 0.055f);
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
        mat.SetShaderParameter("leaf_albedo_tint", speciesId switch
        {
            // Non-destructive dusty sage-olive tint so wire_stitch_runner reads naturally instead of glowing white confetti
            "wire_stitch_runner" => new Color(0.56f, 0.66f, 0.52f),
            _ => Colors.White
        });
        mat.SetShaderParameter("stem_color", speciesId switch
        {
            "wire_stitch_runner" or "rust_comb_bark_moss" or "copper_scale_tea_bush" => new Color(0.50f, 0.28f, 0.16f),
            "coin_pelt_floating_mat" or "soot_velvet_giant_forb" or "black_wire_maidenhair_patch" => new Color(0.24f, 0.18f, 0.20f),
            "knuckle_cane_reed" or "bell_rung_cane_horsetail" or "whorl_plume_mare_tail" => new Color(0.38f, 0.44f, 0.26f),
            "tallow_bell_stalk" or "lattice_veil_stinkhorn" => new Color(0.76f, 0.70f, 0.58f),
            "pitcher_cowl_fungus" => new Color(0.54f, 0.37f, 0.24f),
            "amber_antler_clavaria" => new Color(0.84f, 0.68f, 0.42f),
            "silt_umbrella_fern" or "bellows_frond_cycad" or "shuttlecock_plume_fern" => new Color(0.34f, 0.27f, 0.17f),
            "beard_skein_epiphyte" => new Color(0.42f, 0.44f, 0.30f),
            "tiered_pagoda_dogwood" or "fenestrate_rib_aralia" => new Color(0.42f, 0.34f, 0.24f),
            "brook_tassel_willowwort" or "peat_wing_myrtle" => new Color(0.44f, 0.35f, 0.22f),
            "gnarl_loom_drupebrush" => new Color(0.20f, 0.14f, 0.10f),
            "jaw_spindle_candelabra" => new Color(0.22f, 0.21f, 0.22f),
            "hook_comb_velvet_fern" => new Color(0.20f, 0.15f, 0.14f),
            "goblet_snare_rush" => new Color(0.28f, 0.26f, 0.22f),
            "velvet_spur_knucklewort" => new Color(0.66f, 0.62f, 0.54f),
            _ => new Color(0.36f, 0.29f, 0.20f)
        });
        mat.SetShaderParameter("stem_woodiness", speciesId switch
        {
            "tallow_bell_stalk" or "lattice_veil_stinkhorn" or "pitcher_cowl_fungus" or "amber_antler_clavaria" => 0.08f,
            "knuckle_cane_reed" or "bell_rung_cane_horsetail" or "rattle_sedge_tussock" or "whorl_plume_mare_tail" or "slate_sabre_flag" or "goblet_snare_rush" => 0.22f,
            "hook_comb_velvet_fern" => 0.65f,
            "velvet_spur_knucklewort" => 0.45f,
            "ribbon_vein_current_weed" or "lantern_bladder_wort" or "silt_curtain_horn_alga" => 0.14f,
            _ => 1.0f
        });
        mat.SetShaderParameter("secondary_color", speciesId switch
        {
            "knuckle_cane_reed" or "turgor_bladder_lichen" => new Color(0.42f, 0.50f, 0.28f),
            "tallow_bell_stalk" => new Color(0.86f, 0.74f, 0.46f),
            "thigmotropic_resin_strangler" or "resin_needle_krummholz" => new Color(0.76f, 0.34f, 0.04f),
            "bell_rung_cane_horsetail" => new Color(0.64f, 0.42f, 0.22f),
            "sponge_gall_elderbrush" => new Color(0.62f, 0.48f, 0.30f),
            "lattice_veil_stinkhorn" => new Color(0.88f, 0.48f, 0.40f),
            "hump_leaf_bramble" or "creeping_garnet_cotoneaster" => new Color(0.62f, 0.16f, 0.18f),
            "wax_bead_umbrella_sedge" or "peat_wing_myrtle" => new Color(0.72f, 0.70f, 0.56f),
            "dew_lens_puddle_violet" or "glass_bead_mist_lichen" => new Color(0.55f, 0.78f, 0.76f),
            "bubble_comb_creek_moss" => new Color(0.62f, 0.82f, 0.78f),
            "tank_cradle_rosette" => new Color(0.16f, 0.28f, 0.24f),
            "pebble_toe_succulent" or "ruby_bead_stonecrop_mat" => new Color(0.68f, 0.26f, 0.24f),
            "calcifying_drip_moss" or "chalk_plate_shelf_cluster" or "mottled_parasol_mandrake" => new Color(0.82f, 0.80f, 0.72f),
            "lantern_bladder_wort" => new Color(0.46f, 0.58f, 0.28f),
            "chimney_spore_bog_lotus" => new Color(0.28f, 0.32f, 0.18f),
            "siphon_bulb_air_vine" => new Color(0.36f, 0.56f, 0.34f),
            "tiered_pagoda_dogwood" => new Color(0.68f, 0.18f, 0.20f),
            "wax_lantern_kalmia" => new Color(0.86f, 0.54f, 0.58f),
            "brook_tassel_willowwort" => new Color(0.66f, 0.72f, 0.36f),
            "cinder_plume_bottlebrush" => new Color(0.78f, 0.32f, 0.14f),
            "shuttlecock_plume_fern" => new Color(0.48f, 0.26f, 0.12f),
            "mist_feather_spire_forb" => new Color(0.84f, 0.58f, 0.52f),
            "slate_sabre_flag" or "frost_vein_deadnettle_patch" => new Color(0.52f, 0.30f, 0.46f),
            "amber_antler_clavaria" => new Color(0.84f, 0.56f, 0.16f),
            "sunstone_thyme_cushion" => new Color(0.78f, 0.52f, 0.46f),
            "velvet_lobelia_trail_mat" => new Color(0.36f, 0.44f, 0.70f),
            "silver_awn_meadow_sward" => new Color(0.72f, 0.68f, 0.52f),
            "fen_pearl_cranberry_weave" => new Color(0.82f, 0.58f, 0.62f),
            "gnarl_loom_drupebrush" => new Color(1.00f, 0.84f, 0.04f),
            "jaw_spindle_candelabra" => new Color(0.94f, 0.22f, 0.04f),
            "hook_comb_velvet_fern" => new Color(0.76f, 0.94f, 0.22f),
            "goblet_snare_rush" => new Color(0.70f, 0.92f, 0.14f),
            "velvet_spur_knucklewort" => new Color(0.60f, 0.22f, 0.82f),
            _ => new Color(0.48f, 0.30f, 0.16f)
        });
        mat.SetShaderParameter("secondary_roughness", speciesId switch
        {
            "thigmotropic_resin_strangler" or "dew_lens_puddle_violet" or "glass_bead_mist_lichen" or "bubble_comb_creek_moss" or "tank_cradle_rosette" or "resin_needle_krummholz" => 0.11f,
            "gnarl_loom_drupebrush" or "jaw_spindle_candelabra" or "hook_comb_velvet_fern" or "goblet_snare_rush" or "velvet_spur_knucklewort" => 0.19f,
            "tallow_bell_stalk" or "wax_bead_umbrella_sedge" or "siphon_bulb_air_vine" or "lantern_bladder_wort" or "wax_lantern_kalmia" or "creeping_garnet_cotoneaster" or "fen_pearl_cranberry_weave" => 0.24f,
            "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "bell_rung_cane_horsetail" or "chimney_spore_bog_lotus" => 0.68f,
            _ => 0.36f
        });
        mat.SetShaderParameter("secondary_clearcoat", speciesId switch
        {
            "gnarl_loom_drupebrush" => 0.94f,
            "jaw_spindle_candelabra" => 0.90f,
            "hook_comb_velvet_fern" or "goblet_snare_rush" or "velvet_spur_knucklewort" => 0.92f,
            _ => 0.38f
        });
        mat.SetShaderParameter("tertiary_color", speciesId switch
        {
            "gnarl_loom_drupebrush" => new Color(0.64f, 0.58f, 0.62f),
            "jaw_spindle_candelabra" => new Color(0.84f, 0.80f, 0.72f),
            "hook_comb_velvet_fern" => new Color(0.48f, 0.37f, 0.24f),
            "goblet_snare_rush" => new Color(0.38f, 0.25f, 0.36f),
            "velvet_spur_knucklewort" => new Color(0.64f, 0.34f, 0.18f),
            _ => new Color(0.65f, 0.60f, 0.62f)
        });
        mat.SetShaderParameter("tertiary_roughness", speciesId switch
        {
            "gnarl_loom_drupebrush" => 0.94f,
            "jaw_spindle_candelabra" => 0.84f,
            "hook_comb_velvet_fern" or "velvet_spur_knucklewort" => 0.93f,
            "goblet_snare_rush" => 0.86f,
            _ => 0.92f
        });
        mat.SetShaderParameter("tertiary_fuzz", speciesId switch
        {
            "gnarl_loom_drupebrush" => 0.88f,
            "jaw_spindle_candelabra" => 0.42f,
            "hook_comb_velvet_fern" => 0.72f,
            "goblet_snare_rush" => 0.58f,
            "velvet_spur_knucklewort" => 0.80f,
            _ => 0.75f
        });
        mat.SetShaderParameter("leaf_velvet", speciesId switch
        {
            "gnarl_loom_drupebrush" => 0.78f,
            "velvet_spur_knucklewort" => 0.74f,
            "hook_comb_velvet_fern" => 0.45f,
            _ => 0.0f
        });
        mat.SetShaderParameter("cuticle_clearcoat", speciesId switch
        {
            "ribbon_vein_current_weed" or "dew_lens_puddle_violet" or "bubble_comb_creek_moss" or "lantern_bladder_wort" or "copper_rim_pennywort_mat" => 0.32f,
            "coin_pelt_floating_mat" or "wire_stitch_runner" or "thigmotropic_resin_strangler" or "tank_cradle_rosette" or "copper_scale_tea_bush" or "creeping_garnet_cotoneaster" or "ruby_bead_stonecrop_mat" or "goblet_snare_rush" => 0.14f,
            "soot_velvet_giant_forb" or "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "beard_skein_epiphyte" or "rust_comb_bark_moss" or "emerald_velvet_bolster_moss" or "gnarl_loom_drupebrush" or "hook_comb_velvet_fern" or "velvet_spur_knucklewort" => 0.0f,
            "silt_umbrella_fern" or "bellows_frond_cycad" or "shuttlecock_plume_fern" or "ribbed_drum_hosta" => 0.16f,
            _ => 0.08f
        });
        mat.SetShaderParameter("roughness_scale", speciesId switch
        {
            "soot_velvet_giant_forb" or "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "beard_skein_epiphyte" or "rust_comb_bark_moss" => 1.28f,
            "coin_pelt_floating_mat" or "gnarl_loom_drupebrush" or "velvet_spur_knucklewort" => 1.15f,
            _ => 1.0f
        });
        mat.SetShaderParameter("specular_strength", speciesId switch
        {
            "soot_velvet_giant_forb" or "sponge_gall_elderbrush" or "chalk_plate_shelf_cluster" or "beard_skein_epiphyte" or "rust_comb_bark_moss" => 0.04f,
            "gnarl_loom_drupebrush" or "velvet_spur_knucklewort" or "hook_comb_velvet_fern" => 0.05f,
            "coin_pelt_floating_mat" => 0.08f,
            _ => 0.12f
        });
        mat.SetShaderParameter("backlight_strength", speciesId switch
        {
            "ribbon_vein_current_weed" or "bladder_gourd_shrub" or "lantern_bladder_wort" or "silt_curtain_horn_alga" => 0.72f,
            "silt_umbrella_fern" or "cleft_ear_herb" or "pelt_shield_forb" or "chimney_spore_bog_lotus" => 0.48f,
            "gnarl_loom_drupebrush" => 0.36f,
            _ => 0.28f
        });
        return mat;
    }

    private MultiMesh? GetOrCreateFaunaMultiMesh(string speciesId)
    {
        if (_speciesFaunaMeshes.TryGetValue(speciesId, out var existing))
            return existing;

        string spDir = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "species", speciesId);
        string glbPath = Path.Combine(spDir, "model.glb");
        Mesh fMesh = File.Exists(glbPath)
            ? LoadGlbMeshAbs(glbPath)
            : LoadGlbMesh($"fauna/{(_sim.Species.Fauna.TryGetValue(speciesId, out var fd) ? fd.MeshId : "fauna_shredder")}.glb");

        int locoMode = speciesId switch
        {
            "glass_edge_aerator" => 1,
            "cup_skimmer_amphipod" or "caddis_masonry_shredder" or "snorkel_silt_grazer" => 2,
            _ => 0
        };

        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/fauna_utility.gdshader") };
        mat.SetShaderParameter("locomotion_mode", locoMode);

        string albP = Path.Combine(spDir, "albedo.png");
        string nrmP = Path.Combine(spDir, "normal.png");
        string ormP = Path.Combine(spDir, "orm_thickness.png");
        bool hasPbr = File.Exists(albP) && File.Exists(nrmP) && File.Exists(ormP);
        if (hasPbr)
        {
            mat.SetShaderParameter("use_pbr_tex", true);
            mat.SetShaderParameter("albedo_tex", LoadTexAbs(albP));
            mat.SetShaderParameter("normal_tex", LoadTexAbs(nrmP));
            mat.SetShaderParameter("orm_tex", LoadTexAbs(ormP));
        }

        // UseColors = false when PBR is active so linear mesh COLOR_0 (crease AO + speckle mask) reaches fauna_utility.gdshader!
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            UseColors = !hasPbr,
            InstanceCount = 32,
            VisibleInstanceCount = 0,
            Mesh = fMesh
        };
        _speciesFaunaMeshes[speciesId] = mm;
        _speciesFaunaRoot.AddChild(new MultiMeshInstance3D { Name = $"Fauna_{speciesId}", Multimesh = mm, MaterialOverride = mat });
        return mm;
    }

    private void ResetFaunaVisibleCounts()
    {
        foreach (var mm in _speciesFaunaMeshes.Values)
            mm.VisibleInstanceCount = 0;
    }

    private void ResetSpeciesVisibleCounts()
    {
        foreach (var mm in _speciesFloraMeshes.Values)
            mm.VisibleInstanceCount = 0;
    }

    private void UpdateInterpolatedVisuals(float alpha)
    {
        _bridge.PackSpeciesFloraMultiMeshes(alpha, GetOrCreateSpeciesMultiMesh, ResetSpeciesVisibleCounts);
        for (int i = 0; i < _speciesFloraInstances.Count; i++)
        {
            var (mm, inst) = _speciesFloraInstances[i];
            inst.Visible = mm.VisibleInstanceCount > 0;
        }
        _bridge.PackFaunaMultiMeshes(alpha, GetOrCreateFaunaMultiMesh, ResetFaunaVisibleCounts);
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

            BitConverter.TryWriteBytes(_terrainHeightBytes.AsSpan(c4, 4), snap.TerrainHeightCm[i] * S);
        }
        _colonyImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgba8, _colonyBytes);
        _overlayImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgb8, _overlayBytes);
        _terrainHeightImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rf, _terrainHeightBytes);
        _colonyTex.Update(_colonyImg);
        _overlayTex.Update(_overlayImg);
        _terrainHeightTex.Update(_terrainHeightImg);

        PackAndUploadWaterTex(_sim.Hydrology.WaterDepthCm, _sim.Hydrology.VelocityX, _sim.Hydrology.VelocityZ, _sim.Hydrology.Turbulence);

        int pCount = PhysarumField.Size * PhysarumField.Size;
        for (int i = 0; i < pCount; i++)
            _physarumBytes[i] = (byte)Mathf.Clamp((int)(snap.PhysarumTrail[i] * 255f), 0, 255);
        _physarumImg.SetData(PhysarumField.Size, PhysarumField.Size, false, Image.Format.R8, _physarumBytes);
        _physarumTex.Update(_physarumImg);
    }

    private void PackAndUploadWaterTex(float[] depthCm, float[] velX, float[] velZ, float[] turb)
    {
        int n2 = MicroclimateGrid.Nx * MicroclimateGrid.Nz;
        for (int i = 0; i < n2; i++)
        {
            int w16 = i * 16;
            BitConverter.TryWriteBytes(_waterBytes.AsSpan(w16, 4), depthCm[i] * 0.1f);
            BitConverter.TryWriteBytes(_waterBytes.AsSpan(w16 + 4, 4), velX[i]);
            BitConverter.TryWriteBytes(_waterBytes.AsSpan(w16 + 8, 4), velZ[i]);
            BitConverter.TryWriteBytes(_waterBytes.AsSpan(w16 + 12, 4), turb[i]);
        }
        _waterImg.SetData(MicroclimateGrid.Nx, MicroclimateGrid.Nz, false, Image.Format.Rgbaf, _waterBytes);
        _waterTex.Update(_waterImg);
    }

    private void UpdateWaterVisualsOnly()
    {
        PackAndUploadWaterTex(_sim.Hydrology.WaterDepthCm, _sim.Hydrology.VelocityX, _sim.Hydrology.VelocityZ, _sim.Hydrology.Turbulence);
        _waterInst.Mesh = TerrainMeshBuilder.BuildWaterSurfaceMesh(
            _sim.Microclimate.TerrainHeightCm, _sim.Hydrology.WaterDepthCm, _sim.Microclimate.Hex, _sim.Hydrology.MineralDamCm);
    }

    private void UpdateSpringMarkers()
    {
        if (_springMarkerMm == null) return;
        int count = Math.Min(_sim.Hydrology.Springs.Count, _springMarkerMm.InstanceCount);
        _springMarkerMm.VisibleInstanceCount = count;
        for (int i = 0; i < count; i++)
        {
            var sp = _sim.Hydrology.Springs[i];
            float yCm = _sim.Microclimate.SampleTerrainHeightCm(sp.XCm, sp.ZCm);
            var wXZ = HexDomain.SimToWorldXZ(sp.XCm, sp.ZCm);
            float scale = Mathf.Clamp(0.65f + sp.FlowRateCmPerSec * 0.08f, 0.7f, 1.8f);
            _springMarkerMm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(new Vector3(scale, 1f, scale)), new Vector3(wXZ.X, yCm * S + 0.015f, wXZ.Y)));
        }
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
        _rimRootsInst.Visible = false;
        _waterInst.Visible = false;
        _pilotWoodInst.Visible = false;
        _pilotCanopyInst.Visible = false;
        _propsRoot.Visible = false;
        _speciesFloraRoot.Visible = false;
        _speciesFaunaRoot.Visible = false;
        _pebbleInst.Visible = false;
        _moteInst.Visible = false;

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
        HashSet<string>? lookdevOnly = null;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--lookdev-only=", StringComparison.OrdinalIgnoreCase))
            {
                lookdevOnly = arg.Substring("--lookdev-only=".Length)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet(StringComparer.Ordinal);
            }
        }
        if (lookdevOnly == null)
        {
            foreach (var pt in PilotTreeCatalog.All)
                _lookdevShots.Add(("pilot", pt.Id));
        }
        var floraIds = new List<string>();
        foreach (var f in _sim.Species.FloraList)
            if (lookdevOnly == null || lookdevOnly.Contains(f.SpeciesId))
                floraIds.Add(f.SpeciesId);
        floraIds.Sort(StringComparer.Ordinal);
        foreach (var fid in floraIds)
            _lookdevShots.Add(("flora", fid));
        if (lookdevOnly == null)
        {
            var faunaIds = new List<string>();
            foreach (var fa in _sim.Species.FaunaList) faunaIds.Add(fa.SpeciesId);
            faunaIds.Sort(StringComparer.Ordinal);
            foreach (var fid in faunaIds)
                _lookdevShots.Add(("fauna", fid));
        }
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

    // ------------------------------------------------------------------ In-Situ Review Harness (--in-situ-review)

    private void SetReviewCamera(Vector3 pos, Vector3 target)
    {
        _cameraRig.Camera.GlobalPosition = pos;
        _cameraRig.Camera.LookAt(target, Vector3.Up);
    }

    private void CollectEcosystemTelemetry(string label)
    {
        var speciesCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in _sim.VascularPlants)
        {
            speciesCounts.TryGetValue(p.Species.SpeciesId, out int c);
            speciesCounts[p.Species.SpeciesId] = c + 1;
        }

        int mossCells = 0, lichenCells = 0, waterCells = 0;
        float maxWaterCm = 0f;
        int n2 = MicroclimateGrid.Nx * MicroclimateGrid.Nz;
        for (int i = 0; i < n2; i++)
        {
            if (_sim.Colonies.MossCoverage[i] > 0.1f) mossCells++;
            if (_sim.Colonies.LichenCoverage[i] > 0.1f) lichenCells++;
            float wd = _sim.Hydrology.WaterDepthCm[i];
            if (wd > 0.2f) waterCells++;
            if (wd > maxWaterCm) maxWaterCm = wd;
        }

        var faunaList = new List<object>();
        foreach (var a in _sim.Fauna.Agents)
        {
            if (!a.Alive) continue;
            float xM = (a.PositionCm.X - 30f) * S;
            float yM = a.PositionCm.Y * S;
            float zM = (a.PositionCm.Z - 30f) * S;
            faunaList.Add(new
            {
                species_id = a.Species.SpeciesId,
                utility_class = a.Species.UtilityClass,
                x_m = Math.Round(xM, 3),
                y_m = Math.Round(yM, 3),
                z_m = Math.Round(zM, 3),
                inside_hex = _sim.Microclimate.Hex.ContainsM(xM, zM, 0f)
            });
        }

        _inSituDiagnostics[label] = new
        {
            preset_id = _sim.ActivePreset.PresetId,
            pilot_tree_id = _sim.PilotTree.Def.Id,
            simulated_days = Math.Round(_sim.SimulatedDays, 2),
            total_plants = _sim.VascularPlants.Count,
            species_counts = speciesCounts,
            moss_cells_gt_01 = mossCells,
            lichen_cells_gt_01 = lichenCells,
            water_cells_gt_02 = waterCells,
            max_water_depth_cm = Math.Round(maxWaterCm, 2),
            litter_count = _sim.Substrate.LitterTokens.Count,
            fauna_count = faunaList.Count,
            fauna_agents = faunaList
        };
    }

    private Vector3 SetupHabitatVignette(
        string habitatKey,
        string presetId,
        string pilotTreeId,
        string[] floraIds,
        string[] faunaIds,
        Func<string, int, Vec3> placePosSim)
    {
        CreateNewWorld(presetId, 20261202UL, pilotTreeId);
        _sim.VascularPlants.Clear();
        _sim.Fauna.Agents.Clear();
        _sim.Propagules.Pending.Clear();

        var floraEntries = new List<object>();
        var sumWorld = Vector3.Zero;
        int placedCount = 0;

        foreach (string fid in floraIds)
        {
            for (int copy = 0; copy < 2; copy++)
            {
                Vec3 pos = placePosSim(fid, copy);
                var clamped2D = _sim.Microclimate.Hex.ClampInsideSim(pos.X, pos.Z, 2.2f);
                pos = new Vec3(clamped2D.X, _sim.Microclimate.SampleTerrainHeightCm(clamped2D.X, clamped2D.Y), clamped2D.Y);

                string? previewErr = _sim.PreviewFlora(fid, pos, out float suit);
                bool introduced = _sim.IntroduceFlora(fid, pos);

                int cx = Math.Clamp((int)(pos.X / _sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = Math.Clamp((int)(pos.Z / _sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                float wd = _sim.Hydrology.WaterDepthCm[cz * MicroclimateGrid.Nx + cx];

                floraEntries.Add(new
                {
                    species_id = fid,
                    copy,
                    preview_error = previewErr,
                    suitability = Math.Round(suit, 3),
                    introduced,
                    x_m = Math.Round((pos.X - 30f) * S, 3),
                    y_m = Math.Round(pos.Y * S, 3),
                    z_m = Math.Round((pos.Z - 30f) * S, 3),
                    water_depth_cm = Math.Round(wd, 2)
                });

                sumWorld += new Vector3((pos.X - 30f) * S, pos.Y * S, (pos.Z - 30f) * S);
                placedCount++;
            }
        }

        AdvanceSimDays(18.0f);

        var rng = new DeterministicRng(20261203UL);
        foreach (string faId in faunaIds)
        {
            if (!_sim.Species.Fauna.TryGetValue(faId, out var fSpec)) continue;
            for (int copy = 0; copy < 3; copy++)
            {
                Vec3 pos = placePosSim(faId, copy);
                var clamped2D = _sim.Microclimate.Hex.ClampInsideSim(pos.X, pos.Z, 2.2f);
                int cx = Math.Clamp((int)(clamped2D.X / _sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = Math.Clamp((int)(clamped2D.Y / _sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int fIdx = cz * MicroclimateGrid.Nx + cx;
                float bedY = _sim.Microclimate.SampleTerrainHeightCm(clamped2D.X, clamped2D.Y);
                float wd = _sim.Hydrology.WaterDepthCm[fIdx];
                float yCm = fSpec.UtilityClass == "aquatic_grazer_detritivore"
                    ? bedY + Mathf.Max(0.25f, wd * 0.55f)
                    : bedY + 0.25f;
                _sim.Fauna.SpawnAgent(fSpec, new Vec3(clamped2D.X, yCm, clamped2D.Y), rng);
            }
        }

        _sim.Step(0.05f, 0.25f);
        SyncTerrainAndPresetState();

        _inSituDiagnostics[habitatKey] = new
        {
            preset_id = presetId,
            pilot_tree_id = pilotTreeId,
            flora = floraEntries,
            fauna_count = _sim.Fauna.Agents.Count
        };

        return placedCount > 0 ? sumWorld / placedCount : Vector3.Zero;
    }

    private (float X, float Z, float Depth) FindBestWaterCell(float minDepthCm, float targetXSim, float targetZSim, int offsetIdx)
    {
        var candidates = new List<(float X, float Z, float Depth, float Dist)>();
        for (int z = 4; z < MicroclimateGrid.Nz - 4; z++)
        {
            for (int x = 4; x < MicroclimateGrid.Nx - 4; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!_sim.Microclimate.InHexMask[idx]) continue;
                float d = _sim.Hydrology.WaterDepthCm[idx];
                if (d >= minDepthCm)
                {
                    float xSim = (x + 0.5f) * _sim.Microclimate.CellXCm;
                    float zSim = (z + 0.5f) * _sim.Microclimate.CellZCm;
                    if (!_sim.Microclimate.Hex.ContainsSim(xSim, zSim, 3.0f)) continue;
                    float dist = (xSim - targetXSim) * (xSim - targetXSim) + (zSim - targetZSim) * (zSim - targetZSim);
                    candidates.Add((xSim, zSim, d, dist));
                }
            }
        }
        if (candidates.Count == 0) return (targetXSim, targetZSim, 0f);
        candidates.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        int pick = Math.Clamp(offsetIdx * 3, 0, candidates.Count - 1);
        var c = candidates[pick];
        return (c.X, c.Z, c.Depth);
    }

    private (float X, float Z) FindWetBankCell(float targetXSim, float targetZSim, int offsetIdx)
    {
        var candidates = new List<(float X, float Z, float Dist)>();
        for (int z = 5; z < MicroclimateGrid.Nz - 5; z++)
        {
            for (int x = 5; x < MicroclimateGrid.Nx - 5; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!_sim.Microclimate.InHexMask[idx]) continue;
                if (_sim.Hydrology.WaterDepthCm[idx] >= 0.25f) continue;

                bool adjWater = false;
                for (int dz = -2; dz <= 2 && !adjWater; dz++)
                    for (int dx = -2; dx <= 2 && !adjWater; dx++)
                        if (_sim.Hydrology.WaterDepthCm[(z + dz) * MicroclimateGrid.Nx + (x + dx)] > 0.6f)
                            adjWater = true;
                if (!adjWater) continue;

                float xSim = (x + 0.5f) * _sim.Microclimate.CellXCm;
                float zSim = (z + 0.5f) * _sim.Microclimate.CellZCm;
                if (!_sim.Microclimate.Hex.ContainsSim(xSim, zSim, 3.0f)) continue;
                if (_sim.Microclimate.IsBlockedByHardscapeOrRoot(xSim, zSim, 0.55f)) continue;
                float dist = (xSim - targetXSim) * (xSim - targetXSim) + (zSim - targetZSim) * (zSim - targetZSim);
                candidates.Add((xSim, zSim, dist));
            }
        }
        if (candidates.Count == 0) return (targetXSim, targetZSim);
        candidates.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        int pick = Math.Clamp(offsetIdx * 4, 0, candidates.Count - 1);
        return (candidates[pick].X, candidates[pick].Z);
    }

    private void BuildInSituReviewPlan()
    {
        _inSituSteps.Clear();
        _inSituDiagnostics.Clear();

        // --- Part A: Unmodified Ecosystems & Island Shell (8 shots) ---
        _inSituSteps.Add((() =>
        {
            AdvanceSimDays(60.0f);
            CollectEcosystemTelemetry("default_day60");
            SetReviewCamera(new Vector3(9.0f, 5.2f, 9.0f), new Vector3(0f, 1.9f, 0f));
        }, "01_default_day60_hero.png"));

        _inSituSteps.Add((() =>
        {
            float gY = _sim.Microclimate.SampleTerrainHeightCm(14f, 44f) * S;
            SetReviewCamera(new Vector3(-2.1f, gY + 0.72f, 1.85f), new Vector3(0.8f, gY + 0.55f, -0.8f));
        }, "02_default_day60_eyelevel.png"));

        _inSituSteps.Add((() =>
        {
            SetReviewCamera(new Vector3(-8.5f, 4.8f, -7.5f), new Vector3(0f, 1.9f, 0f));
        }, "03_default_day60_back_angle.png"));

        _inSituSteps.Add((() =>
        {
            SetReviewCamera(new Vector3(2.2f, -1.2f, 8.8f), new Vector3(0f, -0.7f, 0f));
        }, "04_default_day60_rim_underside.png"));

        _inSituSteps.Add((() =>
        {
            SwitchBiomePreset("misty_cloud_forest");
            AdvanceSimDays(45.0f);
            CollectEcosystemTelemetry("misty_cloud_forest_day45");
            SetReviewCamera(new Vector3(9.0f, 5.2f, 9.0f), new Vector3(0f, 1.9f, 0f));
        }, "05_biome_misty_cloud_forest.png"));

        _inSituSteps.Add((() =>
        {
            SwitchBiomePreset("cascading_falls");
            AdvanceSimDays(45.0f);
            CollectEcosystemTelemetry("cascading_falls_day45");
            SetReviewCamera(new Vector3(9.0f, 5.2f, 9.0f), new Vector3(0f, 1.9f, 0f));
        }, "06_biome_cascading_falls.png"));

        _inSituSteps.Add((() =>
        {
            SwitchBiomePreset("bayou_marsh");
            AdvanceSimDays(45.0f);
            CollectEcosystemTelemetry("bayou_marsh_day45");
            SetReviewCamera(new Vector3(9.0f, 5.2f, 9.0f), new Vector3(0f, 1.9f, 0f));
        }, "07_biome_bayou_marsh.png"));

        _inSituSteps.Add((() =>
        {
            SwitchBiomePreset("arid_canyon");
            AdvanceSimDays(45.0f);
            CollectEcosystemTelemetry("arid_canyon_day45");
            SetReviewCamera(new Vector3(9.0f, 5.2f, 9.0f), new Vector3(0f, 1.9f, 0f));
        }, "08_biome_arid_canyon.png"));

        // --- Part B: All 7 Overstory Pilot Trees In-Situ (7 shots) ---
        string[] pilotIds =
        [
            "bellow_bark_anchorwood",
            "glass_pith_lantern_banyan",
            "chalk_knuckle_ironbough",
            "censer_pod_weeping_alder",
            "spindle_flute_cloud_fig",
            "copper_peel_shagbark",
            "gutter_frond_crown_palm"
        ];
        for (int pIdx = 0; pIdx < pilotIds.Length; pIdx++)
        {
            string treeId = pilotIds[pIdx];
            int shotNum = 11 + pIdx;
            _inSituSteps.Add((() =>
            {
                CreateNewWorld("default", 20261202UL, treeId);
                AdvanceSimDays(45.0f);
                var pt = _sim.PilotTree;
                Vector3 anchor = new(pt.AnchorM.X, pt.BaseHeightM, pt.AnchorM.Y);
                Vector3 inward = new Vector3(-anchor.X, 0f, -anchor.Z).Normalized();
                Vector3 side = new(-inward.Z, 0f, inward.X);
                Vector3 target = anchor * 0.65f + new Vector3(0f, pt.BaseHeightM + 1.85f, 0f);
                Vector3 camPos = target + inward * 4.8f + side * 2.6f + new Vector3(0f, 1.1f, 0f);
                SetReviewCamera(camPos, target);
            }, $"{shotNum}_pilot_{treeId}.png"));
        }

        // --- Part C: All 38 Flora & 7 Fauna in 6 Microhabitat Vignettes (12 shots) ---
        Vector3 habFocus = Vector3.Zero;

        // Habitat A: Sunlit Glade / Dry Knoll
        string[] habAFlora =
        [
            "bladder_gourd_shrub", "soot_velvet_giant_forb", "hump_leaf_bramble", "bellows_frond_cycad",
            "bristle_mat_turf", "wire_stitch_runner", "pebble_toe_succulent", "glass_bead_mist_lichen"
        ];
        _inSituSteps.Add((() =>
        {
            habFocus = SetupHabitatVignette("habA_glade", "default", "chalk_knuckle_ironbough", habAFlora, [], (id, copy) =>
            {
                int idx = Array.IndexOf(habAFlora, id);
                float angle = idx * 0.78f + copy * 0.35f;
                float r = 3.5f + copy * 3.8f;
                return new Vec3(19f + Mathf.Cos(angle) * r, 0f, 43f + Mathf.Sin(angle) * r);
            });
            SetReviewCamera(habFocus + new Vector3(2.4f, 1.55f, -2.5f), habFocus + new Vector3(0f, 0.35f, 0f));
        }, "21_habA_glade_wide.png"));
        _inSituSteps.Add((() =>
        {
            SetReviewCamera(habFocus + new Vector3(1.1f, 0.75f, -1.2f), habFocus + new Vector3(0f, 0.20f, 0f));
        }, "22_habA_glade_macro.png"));

        // Habitat B: Dappled Slope & Pilot Root Buttresses
        string[] habBFlora =
        [
            "sponge_gall_elderbrush", "silt_umbrella_fern", "pelt_shield_forb", "cleft_ear_herb",
            "litter_tongue_sedge", "spore_quill_lawn_rush", "turgor_bladder_lichen"
        ];
        string[] habBFauna = ["pebble_back_shredder", "glass_edge_aerator", "spore_mite_courier"];
        _inSituSteps.Add((() =>
        {
            habFocus = SetupHabitatVignette("habB_slope", "default", "bellow_bark_anchorwood", habBFlora, habBFauna, (id, copy) =>
            {
                var pt = _sim.PilotTree;
                Vec2 inward = new Vec2(-pt.AnchorM.X, -pt.AnchorM.Y).Normalized();
                Vec2 perp = new(-inward.Y, inward.X);
                Vec2 centerM = pt.AnchorM + inward * 1.85f;
                var centerSim = HexDomain.WorldXZToSim(centerM.X, centerM.Y);
                int idx = Math.Max(0, Array.IndexOf(habBFlora, id));
                if (Array.IndexOf(habBFauna, id) >= 0) idx = Array.IndexOf(habBFauna, id);
                float offA = (idx - 3) * 1.9f;
                float offB = (copy - 0.5f) * 2.8f;
                return new Vec3(centerSim.X + perp.X * offA + inward.X * offB, 0f, centerSim.Y + perp.Y * offA + inward.Y * offB);
            });
            SetReviewCamera(habFocus + new Vector3(-1.8f, 1.35f, 1.9f), habFocus + new Vector3(0f, 0.22f, 0f));
        }, "23_habB_slope_wide.png"));
        _inSituSteps.Add((() =>
        {
            SetReviewCamera(habFocus + new Vector3(-0.85f, 0.58f, 0.95f), habFocus + new Vector3(0f, 0.12f, 0f));
        }, "24_habB_slope_macro.png"));

        // Habitat C: Deep Shade, Stump & Deadwood Hollow
        string[] habCFlora =
        [
            "tallow_bell_stalk", "lattice_veil_stinkhorn", "pitcher_cowl_fungus",
            "chalk_plate_shelf_cluster", "dew_lens_puddle_violet"
        ];
        string[] habCFauna = ["lichen_fringe_grazer"];
        _inSituSteps.Add((() =>
        {
            // Place fungal cluster around the grounded tree_stump_01 and mount chalk_plate_shelf_cluster directly onto stump side bark!
            Vector3 stumpM = _stumpWorldPosM ?? new Vector3((15.5f - 30f) * S, _sim.Microclimate.SampleTerrainHeightCm(15.5f, 41.5f) * S, (41.5f - 30f) * S);
            var stumpSim = HexDomain.WorldXZToSim(stumpM.X, stumpM.Z);
            habFocus = SetupHabitatVignette("habC_shade", "default", "spindle_flute_cloud_fig", habCFlora, habCFauna, (id, copy) =>
            {
                Vector3 curStump = _stumpWorldPosM ?? new Vector3((15.5f - 30f) * S, _sim.Microclimate.SampleTerrainHeightCm(15.5f, 41.5f) * S, (41.5f - 30f) * S);
                var cSim = HexDomain.WorldXZToSim(curStump.X, curStump.Z);
                int idx = Math.Max(0, Array.IndexOf(habCFlora, id));
                float ang = idx * 1.15f + copy * 0.45f;
                float rad = id == "chalk_plate_shelf_cluster" ? 1.8f : (2.8f + copy * 2.1f);
                return new Vec3(cSim.X + Mathf.Cos(ang) * rad, 0f, cSim.Y + Mathf.Sin(ang) * rad);
            });
            // Re-seat chalk_plate_shelf_cluster instances onto the side bark of tree_stump_01 (never on flat soil!)
            if (_stumpWorldPosM.HasValue)
            {
                Vector3 stPos = _stumpWorldPosM.Value;
                int shelfIdx = 0;
                foreach (var pl in _sim.VascularPlants)
                {
                    if (pl.Species.SpeciesId != "chalk_plate_shelf_cluster") continue;
                    // Attach laterally onto the camera-facing side bark wall of tree_stump_01 (never on top!)
                    float ang = shelfIdx == 0 ? -0.55f : -1.25f;
                    Vec2 outN = new(MathF.Cos(ang), MathF.Sin(ang));
                    Vector3 barkW = stPos + new Vector3(outN.X * 0.28f, 0.15f + shelfIdx * 0.07f, outN.Y * 0.28f);
                    var barkSim = HexDomain.WorldXZToSim(barkW.X, barkW.Z);
                    pl.IsEpiphyticOrElevated = true;
                    var outNormal = new Vec3(outN.X, 0.0f, outN.Y).Normalized();
                    pl.ReanchorToPosition(new Vec3(barkSim.X, barkW.Y / S, barkSim.Y), outNormal);
                    shelfIdx++;
                }
                SyncTerrainAndPresetState();
                habFocus = stPos;
            }
            SetReviewCamera(habFocus + new Vector3(1.85f, 1.25f, -1.75f), habFocus + new Vector3(0f, 0.28f, 0f));
        }, "25_habC_shade_wide.png"));
        _inSituSteps.Add((() =>
        {
            SetReviewCamera(habFocus + new Vector3(0.95f, 0.62f, -0.92f), habFocus + new Vector3(0f, 0.22f, 0f));
        }, "26_habC_shade_macro.png"));

        // Habitat D: Epiphytic & Climbing Stratum at Pilot Trunk & Roots
        string[] habDFlora =
        [
            "thigmotropic_resin_strangler", "siphon_bulb_air_vine", "beard_skein_epiphyte",
            "tank_cradle_rosette", "rust_comb_bark_moss", "chalk_plate_shelf_cluster"
        ];
        _inSituSteps.Add((() =>
        {
            habFocus = SetupHabitatVignette("habD_epiphyte", "default", "glass_pith_lantern_banyan", habDFlora, [], (id, copy) =>
            {
                var pt = _sim.PilotTree;
                Vec2 inward = new Vec2(-pt.AnchorM.X, -pt.AnchorM.Y).Normalized();
                float tSample = id == "thigmotropic_resin_strangler" ? 0.03f : 0.26f;
                Vec3 tc = pt.TrunkCenterM(tSample);
                float trunkRM = pt.TrunkRadiusM(tSample);
                int idx = Array.IndexOf(habDFlora, id);
                float angOffset = id == "chalk_plate_shelf_cluster"
                    ? (0.58f + copy * 0.24f)
                    : ((idx - 2.5f) * 0.34f + copy * 0.18f);
                float baseAng = Mathf.Atan2(inward.Y, inward.X) + angOffset;
                float rM = id == "beard_skein_epiphyte"
                    ? trunkRM + 0.65f + copy * 0.35f
                    : (id == "chalk_plate_shelf_cluster" ? trunkRM * 0.94f : trunkRM * 1.04f);
                Vec2 pM = new Vec2(tc.X, tc.Z) + new Vec2(MathF.Cos(baseAng), MathF.Sin(baseAng)) * rM;
                var simPt = HexDomain.WorldXZToSim(pM.X, pM.Y);
                return new Vec3(simPt.X, 0f, simPt.Y);
            });
            var pt = _sim.PilotTree;
            Vector3 anchorW = new(pt.AnchorM.X, pt.BaseHeightM, pt.AnchorM.Y);
            Vector3 inward = new Vector3(-pt.AnchorM.X, 0f, -pt.AnchorM.Y).Normalized();
            SetReviewCamera(anchorW + inward * 3.8f + new Vector3(0f, 1.9f, 0f), anchorW + new Vector3(0f, 1.45f, 0f));
        }, "27_habD_epiphyte_wide.png"));
        _inSituSteps.Add((() =>
        {
            var pt = _sim.PilotTree;
            Vector3 anchorW = new(pt.AnchorM.X, pt.BaseHeightM, pt.AnchorM.Y);
            Vector3 inward = new Vector3(-pt.AnchorM.X, 0f, -pt.AnchorM.Y).Normalized();
            SetReviewCamera(anchorW + inward * 2.1f + new Vector3(0.4f, 1.35f, 0.4f), anchorW + new Vector3(0f, 1.15f, 0f));
        }, "28_habD_epiphyte_macro.png"));

        // Habitat E: Flowing Creek, Riffles & Wet Margins
        string[] habEFlora =
        [
            "ribbon_vein_current_weed", "pebble_clasp_river_pod", "bubble_comb_creek_moss",
            "knuckle_cane_reed", "bell_rung_cane_horsetail", "rattle_sedge_tussock",
            "wax_bead_umbrella_sedge", "silt_cress_creeper", "calcifying_drip_moss"
        ];
        string[] habEFauna = ["caddis_masonry_shredder"];
        _inSituSteps.Add((() =>
        {
            habFocus = SetupHabitatVignette("habE_creek", "default", "censer_pod_weeping_alder", habEFlora, habEFauna, (id, copy) =>
            {
                bool aquatic = id is "ribbon_vein_current_weed" or "pebble_clasp_river_pod" or "bubble_comb_creek_moss" or "caddis_masonry_shredder";
                int idx = Math.Max(0, Array.IndexOf(habEFlora, id));
                if (aquatic)
                {
                    var w = FindBestWaterCell(1.0f, 32f, 32f, idx * 2 + copy);
                    return new Vec3(w.X, 0f, w.Z);
                }
                else
                {
                    var b = FindWetBankCell(32f, 32f, (idx - 3) * 2 + copy);
                    return new Vec3(b.X, 0f, b.Z);
                }
            });
            SetReviewCamera(habFocus + new Vector3(-2.1f, 1.35f, -1.9f), habFocus + new Vector3(0f, 0.25f, 0f));
        }, "29_habE_creek_wide.png"));
        _inSituSteps.Add((() =>
        {
            // Elevated unobstructed angle looking cleanly across creek channel, submerged flora & wet bank
            SetReviewCamera(habFocus + new Vector3(-0.78f, 0.88f, -1.15f), habFocus + new Vector3(0.05f, 0.14f, 0.05f));
        }, "30_habE_creek_macro.png"));

        // Habitat F: Standing Basin / Calm Pool
        string[] habFFlora =
        [
            "coin_pelt_floating_mat", "chimney_spore_bog_lotus",
            "lantern_bladder_wort", "silt_curtain_horn_alga"
        ];
        string[] habFFauna = ["cup_skimmer_amphipod", "snorkel_silt_grazer"];
        _inSituSteps.Add((() =>
        {
            habFocus = SetupHabitatVignette("habF_pool", "isolated_pond", "gutter_frond_crown_palm", habFFlora, habFFauna, (id, copy) =>
            {
                int idx = Math.Max(0, Array.IndexOf(habFFlora, id));
                if (Array.IndexOf(habFFauna, id) >= 0) idx = Array.IndexOf(habFFauna, id) + 1;
                var w = FindBestWaterCell(1.5f, 30f, 30f, idx * 3 + copy);
                return new Vec3(w.X, 0f, w.Z);
            });
            // Nudged right so Pilot Tree trunk frames the background instead of eating 35% of left frame
            SetReviewCamera(habFocus + new Vector3(2.30f, 1.28f, 1.25f), habFocus + new Vector3(0.28f, 0.12f, -0.10f));
        }, "31_habF_pool_wide.png"));
        _inSituSteps.Add((() =>
        {
            SetReviewCamera(habFocus + new Vector3(0.95f, 0.56f, 0.72f), habFocus + new Vector3(0.08f, 0.08f, 0f));
        }, "32_habF_pool_macro.png"));
    }

    private void StepInSituReview(float dt)
    {
        if (_settleFrames == 0)
        {
            if (_captureStage >= _inSituSteps.Count)
            {
                string capDir = Path.Combine(_repoRoot, "captures", "in_situ");
                Directory.CreateDirectory(capDir);
                File.WriteAllText(
                    Path.Combine(capDir, "in_situ_diagnostics.json"),
                    JsonSerializer.Serialize(_inSituDiagnostics, new JsonSerializerOptions { WriteIndented = true }));
                GD.Print($"[InSituReview] All {_inSituSteps.Count} shots & diagnostics saved to {capDir}. Exiting.");
                GetTree().Quit(0);
                return;
            }
            _inSituSteps[_captureStage].Setup();
        }

        _settleFrames++;
        if (_settleFrames < 5) return;

        string dir = Path.Combine(_repoRoot, "captures", "in_situ");
        Directory.CreateDirectory(dir);
        SaveShot(Path.Combine(dir, _inSituSteps[_captureStage].FileName));
        _captureStage++;
        _settleFrames = 0;
    }
}
