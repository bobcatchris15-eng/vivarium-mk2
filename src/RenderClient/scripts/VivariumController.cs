using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using VivariumMk2.SimCore;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Layer 3: Godot 4.7.1 Forward+ RenderClient root.
/// Wires headless SimCore -> GrowthBridge interpolator -> MultiMeshInstance3D organs/fauna,
/// spline vascular stems, dynamic colony/Physarum/water textures, and the --capture-verify harness.
/// </summary>
public partial class VivariumController : Node3D
{
    private VivariumSimulation _sim = null!;
    private readonly GrowthBridge _bridge = new();
    private readonly StemMeshBuilder _stemBuilder = new();

    private CameraRig _cameraRig = null!;
    private HudInspector _hud = null!;
    private MeshInstance3D _stemMeshInst = null!;
    private ShaderMaterial _stemMat = null!;
    private ShaderMaterial _terrainMat = null!;
    private ShaderMaterial _driftwoodMat = null!;
    private ShaderMaterial _rockMat = null!;
    private ShaderMaterial _waterMat = null!;
    private ShaderMaterial _glassMat = null!;
    private OmniLight3D _growLightMain = null!;
    private OmniLight3D _growLightFill = null!;

    private readonly MultiMesh[] _organMultiMeshes = new MultiMesh[4];
    private readonly ShaderMaterial[] _organMats = new ShaderMaterial[4];
    private readonly MultiMesh[] _faunaMultiMeshes = new MultiMesh[3];
    private MultiMesh _litterMultiMesh = null!;

    // Dynamic SimCore -> GPU textures
    private Image _colonyImg = null!;
    private ImageTexture _colonyTex = null!;
    private Image _physarumImg = null!;
    private ImageTexture _physarumTex = null!;
    private Image _waterImg = null!;
    private ImageTexture _waterTex = null!;
    private Image _overlayImg = null!;
    private ImageTexture _overlayTex = null!;

    private float _speedMultiplier = 1.0f; // Calm real-time observation by default
    private float _tickAccumulator;
    private const float SimTickRealInterval = 0.5f; // 2 Hz ecological clock
    private float _ambientWetness = 0.28f;
    private int _overlayMode;

    // --capture-verify automated visual & frame-time benchmark state
    private bool _captureVerify;
    private readonly List<double> _frameTimesMs = new(512);
    private int _captureStage;
    private int _settleFrames;
    private string _repoRoot = string.Empty;

    public override void _Ready()
    {
        _repoRoot = ResolveRepoRoot();
        string speciesDir = Path.Combine(_repoRoot, "data", "species");
        string layoutPath = Path.Combine(_repoRoot, "data", "vivarium_layout.json");
        var layout = VivariumLayout.LoadFromFile(layoutPath);

        _sim = new VivariumSimulation(20261201UL, speciesDir, layout);
        _captureVerify = OS.GetCmdlineUserArgs().Contains("--capture-verify");

        SetupEnvironmentAndLights();
        SetupDynamicTextures();
        SetupHardscapeAndEnclosure();
        SetupOrganAndFaunaPools();
        SetupCameraAndHud();

        // Advance 2 days initially so seedlings & creek moss are already emerging
        for (int i = 0; i < 8; i++) _sim.Step(0.25f, 0.5f);
        _bridge.PushSnapshot(_sim.CaptureSnapshot);
        UpdateDynamicFieldTextures();
        UpdateInterpolatedVisuals(1.0f);

        if (_captureVerify)
        {
            GD.Print("[CaptureVerify] Mode enabled. Running Day 0/15/45/90 + GTX 1080 perf benchmark...");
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
            SsaoIntensity = 1.35f,
            SsilEnabled = true,
            SsilIntensity = 0.85f,
            GlowEnabled = true,
            GlowIntensity = 0.30f,
            GlowBloom = 0.10f
        };
        worldEnv.Environment = env;
        AddChild(worldEnv);

        // Overhead anodized aluminum LED grow-light bar at y = 0.445m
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
            Position = new Vector3(0.30f, 0.42f, 0.30f),
            LightColor = new Color(1.0f, 0.96f, 0.88f),
            LightEnergy = 1.85f,
            OmniRange = 1.9f,
            ShadowEnabled = true,
            ShadowBias = 0.008f
        };
        AddChild(_growLightMain);

        // Soft front-fill bounce light so the layered soil cross-section & aerators read clearly
        _growLightFill = new OmniLight3D
        {
            Position = new Vector3(0.28f, 0.24f, 0.72f),
            LightColor = new Color(0.84f, 0.93f, 0.88f),
            LightEnergy = 0.42f,
            OmniRange = 1.5f,
            ShadowEnabled = false
        };
        AddChild(_growLightFill);

        // Subtle studio back-rim light to silhouette backlit mesophyll veins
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
        var img = Image.LoadFromFile(full);
        return ImageTexture.CreateFromImage(img);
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
        var gltf = new GltfDocument();
        var state = new GltfState();
        Error err = gltf.AppendFromFile(full, state);
        if (err != Error.Ok)
        {
            GD.PrintErr($"Failed to load photogrammetry prop {full}: {err}");
            return;
        }
        var sceneRoot = gltf.GenerateScene(state);
        var meshInst = FindFirstMeshInstance(sceneRoot);
        if (meshInst?.Mesh == null)
        {
            sceneRoot.QueueFree();
            return;
        }

        // Center the mesh AABB horizontally & rest its bottom at local y=0 so multi-object glTFs never overhang the tank
        Aabb aabb = meshInst.Mesh.GetAabb();
        Vector3 localOffset = new(-aabb.GetCenter().X, -aabb.Position.Y, -aabb.GetCenter().Z);

        var holder = new Node3D
        {
            Position = posM,
            RotationDegrees = rotDeg,
            Scale = new Vector3(scale, scale, scale)
        };
        var mi = new MeshInstance3D
        {
            Mesh = meshInst.Mesh,
            Position = localOffset
        };
        holder.AddChild(mi);
        AddChild(holder);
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

        // 1. Humus terrain floor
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

        var terrainInst = new MeshInstance3D
        {
            Name = "TerrainFloor",
            Mesh = LoadGlbMesh("hardscape/terrain_floor.glb"),
            MaterialOverride = _terrainMat
        };
        AddChild(terrainInst);

        // 2. Driftwood arch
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

        var driftwoodInst = new MeshInstance3D
        {
            Name = "DriftwoodArch",
            Mesh = LoadGlbMesh("hardscape/driftwood_arch.glb"),
            MaterialOverride = _driftwoodMat
        };
        AddChild(driftwoodInst);

        // 3. Real Poly Haven CC0 Photogrammetry Props (creek rocks, pebbles, root buttresses, bark debris, moss)
        _rockMat = new ShaderMaterial { Shader = surfaceShader }; // kept for uniform compatibility
        PlacePhotogrammetryProp("rock_moss_set_01", "rock_moss_set_01_1k.gltf", new Vector3(0.22f, 0.042f, 0.24f), new Vector3(0f, 25f, 0f), 0.075f);
        PlacePhotogrammetryProp("rock_moss_set_01", "rock_moss_set_01_1k.gltf", new Vector3(0.41f, 0.044f, 0.37f), new Vector3(0f, 130f, 0f), 0.085f);
        PlacePhotogrammetryProp("sand_rocks_small_01", "sand_rocks_small_01_1k.gltf", new Vector3(0.29f, 0.036f, 0.28f), new Vector3(0f, 40f, 0f), 0.10f);
        PlacePhotogrammetryProp("sand_rocks_small_01", "sand_rocks_small_01_1k.gltf", new Vector3(0.36f, 0.038f, 0.34f), new Vector3(0f, 195f, 0f), 0.09f);
        PlacePhotogrammetryProp("root_cluster_01", "root_cluster_01_1k.gltf", new Vector3(0.11f, 0.072f, 0.43f), new Vector3(0f, -35f, 0f), 0.07f);
        PlacePhotogrammetryProp("root_cluster_01", "root_cluster_01_1k.gltf", new Vector3(0.49f, 0.080f, 0.14f), new Vector3(0f, 145f, 0f), 0.065f);
        PlacePhotogrammetryProp("bark_debris_01", "bark_debris_01_1k.gltf", new Vector3(0.16f, 0.082f, 0.21f), new Vector3(4f, 65f, -3f), 0.08f);
        PlacePhotogrammetryProp("bark_debris_01", "bark_debris_01_1k.gltf", new Vector3(0.44f, 0.086f, 0.45f), new Vector3(-3f, 210f, 4f), 0.075f);
        PlacePhotogrammetryProp("moss_01", "moss_01_1k.gltf", new Vector3(0.25f, 0.056f, 0.22f), new Vector3(0f, 15f, 0f), 0.08f);
        PlacePhotogrammetryProp("moss_01", "moss_01_1k.gltf", new Vector3(0.38f, 0.054f, 0.39f), new Vector3(0f, 110f, 0f), 0.08f);

        // 4. Shallow Creek Water plane at y = 0.0465m (4.65 cm)
        _waterMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/shallow_water.gdshader") };
        _waterMat.SetShaderParameter("water_depth_tex", _waterTex);
        var waterMesh = new PlaneMesh { Size = new Vector2(0.60f, 0.60f), SubdivideWidth = 32, SubdivideDepth = 32 };
        var waterInst = new MeshInstance3D
        {
            Name = "ShallowWater",
            Mesh = waterMesh,
            Position = new Vector3(0.30f, 0.0465f, 0.30f),
            MaterialOverride = _waterMat
        };
        AddChild(waterInst);

        // 5. Vascular FSPM stem mesh holder
        _stemMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/vascular_stem.gdshader") };
        _stemMat.SetShaderParameter("bark_albedo", LoadTextureFile("bark_albedo.jpg"));
        _stemMat.SetShaderParameter("bark_normal", LoadTextureFile("bark_normal.jpg"));
        _stemMat.SetShaderParameter("bark_roughness", LoadTextureFile("bark_roughness.jpg"));

        _stemMeshInst = new MeshInstance3D
        {
            Name = "VascularStems",
            MaterialOverride = _stemMat
        };
        AddChild(_stemMeshInst);

        // 6. Rimless Glass Terrarium Enclosure (60x45x60 cm) + Silicone Corner Seams + Dark Slate Base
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

        // Base plinth
        var plinthMat = new StandardMaterial3D { AlbedoColor = new Color(0.06f, 0.065f, 0.06f), Roughness = 0.72f };
        var plinth = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.64f, 0.025f, 0.64f) },
            Position = new Vector3(0.30f, -0.0125f, 0.30f),
            MaterialOverride = plinthMat
        };
        AddChild(plinth);
    }

    private void AddGlassWall(string name, Vector3 pos, Vector2 size, Vector3 rotDeg)
    {
        var quad = new QuadMesh { Size = size };
        var mi = new MeshInstance3D
        {
            Name = name,
            Mesh = quad,
            Position = pos,
            RotationDegrees = rotDeg,
            MaterialOverride = _glassMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(mi);
    }

    private void SetupOrganAndFaunaPools()
    {
        var organShader = GD.Load<Shader>("res://assets/shaders/botanical_organ.gdshader");
        string[] archetypes =
        [
            "resin_strangler_frond",
            "pitcher_fungus_urn",
            "drip_moss_tuft",
            "bladder_lichen_blister"
        ];
        Color[] budCols = [new(0.58f, 0.22f, 0.16f), new(0.45f, 0.18f, 0.15f), new(0.35f, 0.48f, 0.14f), new(0.32f, 0.36f, 0.22f)];
        Color[] matCols = [new(0.16f, 0.36f, 0.13f), new(0.48f, 0.26f, 0.14f), new(0.20f, 0.42f, 0.16f), new(0.38f, 0.45f, 0.28f)];
        Color[] senCols = [new(0.46f, 0.34f, 0.14f), new(0.28f, 0.18f, 0.11f), new(0.76f, 0.78f, 0.72f), new(0.34f, 0.32f, 0.22f)];
        float[] clearcoats = [0.78f, 0.65f, 0.18f, 0.85f];
        float[] velvets = [0.10f, 0.18f, 0.72f, 0.05f];

        for (int i = 0; i < archetypes.Length; i++)
        {
            string arch = archetypes[i];
            Mesh mesh = LoadGlbMesh($"organs/{arch}.glb");

            string metaPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "organs", $"{arch}_vat_meta.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
            int w = doc.RootElement.GetProperty("width").GetInt32();
            int h = doc.RootElement.GetProperty("height").GetInt32();

            string binPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "organs", $"{arch}_vat_pos.bin");
            byte[] vatBytes = File.ReadAllBytes(binPath);
            var vatImg = Image.CreateFromData(w, h, false, Image.Format.Rgbf, vatBytes);
            var vatTex = ImageTexture.CreateFromImage(vatImg);

            string thickPath = Path.Combine(_repoRoot, "src", "RenderClient", "assets", "models", "organs", $"{arch}_thickness.png");
            var thickTex = ImageTexture.CreateFromImage(Image.LoadFromFile(thickPath));

            var mat = new ShaderMaterial { Shader = organShader };
            mat.SetShaderParameter("vat_pos_tex", vatTex);
            mat.SetShaderParameter("thickness_tex", thickTex);
            mat.SetShaderParameter("bud_color", budCols[i]);
            mat.SetShaderParameter("mature_color", matCols[i]);
            mat.SetShaderParameter("senescent_color", senCols[i]);
            mat.SetShaderParameter("cuticle_clearcoat", clearcoats[i]);
            mat.SetShaderParameter("trichome_velvet", velvets[i]);
            _organMats[i] = mat;

            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                InstanceCount = 1024,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            _organMultiMeshes[i] = mm;

            var mmi = new MultiMeshInstance3D
            {
                Name = $"Organs_{arch}",
                Multimesh = mm,
                MaterialOverride = mat
            };
            AddChild(mmi);
        }

        // Utility Fauna MultiMesh pools
        string[] faunaGlbs = ["pebble_back_shredder", "glass_edge_aerator", "lichen_fringe_grazer"];
        Color[] faunaCols = [new(0.28f, 0.25f, 0.20f), new(0.56f, 0.42f, 0.34f), new(0.32f, 0.38f, 0.24f)];
        for (int i = 0; i < faunaGlbs.Length; i++)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = faunaCols[i],
                Roughness = 0.24f,
                ClearcoatEnabled = true,
                Clearcoat = 0.6f
            };
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                InstanceCount = 24,
                VisibleInstanceCount = 0,
                Mesh = LoadGlbMesh($"fauna/{faunaGlbs[i]}.glb")
            };
            _faunaMultiMeshes[i] = mm;
            AddChild(new MultiMeshInstance3D { Name = $"Fauna_{faunaGlbs[i]}", Multimesh = mm, MaterialOverride = mat });
        }

        // Curled fallen leaf litter tokens MultiMesh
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
        var cam = new Camera3D
        {
            Name = "Camera3D",
            Fov = 38.0f,
            Near = 0.02f,
            Far = 12.0f,
            Attributes = new CameraAttributesPractical
            {
                DofBlurFarEnabled = true,
                DofBlurFarDistance = 1.15f,
                DofBlurFarTransition = 0.65f,
                DofBlurAmount = 0.06f
            }
        };
        _cameraRig.AddChild(cam);
        AddChild(_cameraRig);

        _hud = new HudInspector { Name = "HudInspector" };
        _hud.SpeedChanged += s => _speedMultiplier = s;
        _hud.MistRequested += TriggerMistEvent;
        _hud.DayNightToggled += ToggleDayNight;
        _hud.OverlayModeChanged += SetOverlayMode;
        _hud.CameraPresetRequested += p => _cameraRig.SetPreset(p);
        AddChild(_hud);
    }

    private void TriggerMistEvent()
    {
        _sim.TriggerMist();
        _ambientWetness = 0.92f;
    }

    private void ToggleDayNight()
    {
        _sim.IsDaylight = !_sim.IsDaylight;
        _growLightMain.LightEnergy = _sim.IsDaylight ? 1.85f : 0.16f;
        _growLightFill.LightEnergy = _sim.IsDaylight ? 0.42f : 0.08f;
    }

    private void SetOverlayMode(int mode)
    {
        _overlayMode = mode;
        _terrainMat.SetShaderParameter("overlay_mode", mode);
        _driftwoodMat.SetShaderParameter("overlay_mode", mode);
        _rockMat.SetShaderParameter("overlay_mode", mode);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_captureVerify)
        {
            StepCaptureVerify(dt);
            return;
        }

        _ambientWetness = Mathf.Max(0.24f, _ambientWetness - dt * 0.04f);
        ApplyWetnessUniforms();

        if (_speedMultiplier > 0.01f)
        {
            _tickAccumulator += dt * _speedMultiplier;
            int steps = 0;
            while (_tickAccumulator >= SimTickRealInterval && steps < 6)
            {
                _tickAccumulator -= SimTickRealInterval;
                _sim.Step(0.06f, SimTickRealInterval);
                _bridge.PushSnapshot(_sim.CaptureSnapshot);
                UpdateDynamicFieldTextures();
                steps++;
            }
        }

        float alpha = _speedMultiplier > 0.01f ? Mathf.Clamp(_tickAccumulator / SimTickRealInterval, 0f, 1f) : 1f;
        UpdateInterpolatedVisuals(alpha);

        float fps = (float)Engine.GetFramesPerSecond();
        _hud.UpdateTelemetry(_bridge.Curr, fps, dt * 1000f, _speedMultiplier);
    }

    private void ApplyWetnessUniforms()
    {
        _terrainMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _driftwoodMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _rockMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        _stemMat.SetShaderParameter("ambient_wetness", _ambientWetness);
        for (int i = 0; i < _organMats.Length; i++)
            _organMats[i].SetShaderParameter("ambient_wetness", _ambientWetness);
    }

    private void UpdateInterpolatedVisuals(float alpha)
    {
        _bridge.InterpolateInternodes(alpha);
        _stemMeshInst.Mesh = _stemBuilder.BuildStemMesh(_bridge.InterpInternodes, _bridge.InterpInternodeCount);
        _bridge.PackOrganMultiMeshes(alpha, _organMultiMeshes);
        _bridge.PackFaunaMultiMeshes(alpha, _faunaMultiMeshes);
        _bridge.PackLitterMultiMesh(_litterMultiMesh);
    }

    private void UpdateDynamicFieldTextures()
    {
        var snap = _bridge.Curr;
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;

        for (int z = 0; z < nz; z++)
        {
            for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x;
                _colonyImg.SetPixel(x, z, new Color(
                    snap.MossCoverage[i],
                    snap.LichenCoverage[i],
                    snap.CapillaryMoisture[i],
                    Mathf.Clamp(snap.MineralDamCm[i], 0f, 1f)));
                _waterImg.SetPixel(x, z, new Color(snap.WaterDepthCm[i] * 0.1f, 0f, 0f, 1f));
                _overlayImg.SetPixel(x, z, new Color(
                    Mathf.Clamp(snap.FloorPar[i], 0f, 1f),
                    Mathf.Clamp(snap.CapillaryMoisture[i], 0f, 1f),
                    Mathf.Clamp(snap.MeanNitrogen > 0f ? snap.DissolvedNitrogen[i] * 0.8f : 0f, 0f, 1f)));
            }
        }
        _colonyTex.Update(_colonyImg);
        _waterTex.Update(_waterImg);
        _overlayTex.Update(_overlayImg);

        int pSize = PhysarumField.Size;
        for (int y = 0; y < pSize; y++)
            for (int x = 0; x < pSize; x++)
                _physarumImg.SetPixel(x, y, new Color(snap.PhysarumTrail[y * pSize + x], 0f, 0f, 1f));
        _physarumTex.Update(_physarumImg);
    }

    private void StepCaptureVerify(float dt)
    {
        _frameTimesMs.Add(dt * 1000.0);
        _settleFrames++;
        if (_settleFrames < 6) return;
        _settleFrames = 0;

        string capDir = Path.Combine(_repoRoot, "captures");
        Directory.CreateDirectory(capDir);

        switch (_captureStage)
        {
            case 0:
                SaveShot(Path.Combine(capDir, "day02_overview.png"));
                AdvanceSimDays(13.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 1:
                SaveShot(Path.Combine(capDir, "day15_overview.png"));
                AdvanceSimDays(30.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 2:
                SaveShot(Path.Combine(capDir, "day45_overview.png"));
                AdvanceSimDays(45.0f);
                _cameraRig.ApplyPresetImmediate(1);
                break;
            case 3:
                SaveShot(Path.Combine(capDir, "day90_overview.png"));
                _cameraRig.ApplyPresetImmediate(2);
                break;
            case 4:
                SaveShot(Path.Combine(capDir, "day90_macro_creek.png"));
                _cameraRig.ApplyPresetImmediate(3);
                break;
            case 5:
                SaveShot(Path.Combine(capDir, "day90_macro_canopy.png"));
                _cameraRig.ApplyPresetImmediate(4);
                break;
            case 6:
                SaveShot(Path.Combine(capDir, "day90_macro_soil.png"));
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
        _bridge.PushSnapshot(_sim.CaptureSnapshot);
        UpdateDynamicFieldTextures();
        UpdateInterpolatedVisuals(1.0f);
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
            day90_internodes = _bridge.Curr.InternodeCount,
            day90_organs = _bridge.Curr.OrganCount,
            day90_moss_pct = Math.Round(_bridge.Curr.MeanMossCoverage * 100.0, 1)
        };
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
}
