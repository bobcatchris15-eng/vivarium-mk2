using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Vivarium.Sim.Content;
using Vivarium.Sim.Geometry;

namespace ExportSpeciesMeshes;

internal static class Program
{
    private static int Main()
    {
        string mk1ContentRoot = @"E:\Vivarium\game\content";
        string mk2SpeciesDir = @"e:\Vivarium Mk 2\data\species";
        string outDir = @"e:\Vivarium Mk 2\src\RenderClient\assets\models\species";
        Directory.CreateDirectory(outDir);

        Console.WriteLine($"Loading Mk 1 content from {mk1ContentRoot}...");
        var lib = ContentLoader.Load(new DirectoryContentSource(mk1ContentRoot));
        Console.WriteLine($"Loaded {lib.Flora.Count} Mk 1 flora species.");

        var floraFiles = Directory.GetFiles(mk2SpeciesDir, "flora_*.json");
        Array.Sort(floraFiles, StringComparer.OrdinalIgnoreCase);

        var manifest = new List<object>(floraFiles.Length);
        int exported = 0;

        foreach (string path in floraFiles)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            string speciesId = root.GetProperty("species_id").GetString() ?? throw new InvalidOperationException(path);
            string displayName = root.GetProperty("display_name").GetString() ?? speciesId;

            double[] c1 = [0.22, 0.44, 0.16];
            double[] c2 = [0.46, 0.34, 0.14];
            if (root.TryGetProperty("optical", out var opt))
            {
                if (opt.TryGetProperty("color", out var jc1) && jc1.GetArrayLength() >= 3)
                    c1 = [jc1[0].GetDouble(), jc1[1].GetDouble(), jc1[2].GetDouble()];
                if (opt.TryGetProperty("color2", out var jc2) && jc2.GetArrayLength() >= 3)
                    c2 = [jc2[0].GetDouble(), jc2[1].GetDouble(), jc2[2].GetDouble()];
            }

            FloraSpeciesDef def;
            if (lib.FloraById(speciesId) is { } existing)
            {
                def = existing;
            }
            else
            {
                (string shape, double rMax, double hMax) = speciesId switch
                {
                    "calcifying_drip_moss" => ("capitula", 0.24, 0.14),
                    "pulsing_mycelial_slime" => ("crust", 0.28, 0.08),
                    "saprophytic_pitcher_fungus" => ("pitcher", 0.26, 0.36),
                    "thigmotropic_resin_strangler" => ("vine", 0.34, 0.72),
                    "turgor_bladder_lichen" => ("foliose", 0.26, 0.12),
                    _ => ("herb", 0.26, 0.28)
                };

                def = new FloraSpeciesDef
                {
                    Id = speciesId,
                    Name = displayName,
                    Shape = shape,
                    Color = c1,
                    Color2 = c2,
                    RadiusAtMax = rMax,
                    Height = hMax
                };
            }

            var mesh = OrganismMeshes.Flora(def, seed: 4242UL, juvenile: false, visualDetail: 0);
            int vCount = mesh.VertexCount;
            int iCount = mesh.Indices.Count;
            if (vCount == 0 || iCount == 0)
                throw new InvalidOperationException($"Species '{speciesId}' produced an empty mesh.");

            // Compute raw bounds to normalize cleanly to real-world meter proportions on the 8.0m island
            double maxXZ = 0.0;
            double minY = double.MaxValue;
            double maxY = double.MinValue;
            for (int i = 0; i < vCount; i++)
            {
                double x = mesh.Positions[i * 3];
                double y = mesh.Positions[i * 3 + 1];
                double z = mesh.Positions[i * 3 + 2];
                double xz = Math.Sqrt(x * x + z * z);
                if (xz > maxXZ) maxXZ = xz;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }

            double targetR = def.RadiusAtMax > 0.001 ? def.RadiusAtMax : 0.25;
            double targetH = def.Height > 0.001 ? def.Height : 0.30;
            if (def.Id == "siltstars") targetH /= 0.08;

            double rScale = Math.Clamp(targetR * 0.95, 0.14, 1.15);
            double hScale = Math.Clamp(targetH * 0.95, 0.10, 1.65);

            double rawH = Math.Max(1e-4, maxY - Math.Min(0.0, minY));
            double scaleXZ = maxXZ > 1e-4 ? rScale / Math.Max(0.75, maxXZ) : rScale;
            double scaleY = rawH > 1e-4 ? hScale / Math.Max(0.75, rawH) : hScale;

            float[] pos = new float[vCount * 3];
            for (int i = 0; i < vCount; i++)
            {
                pos[i * 3] = (float)(mesh.Positions[i * 3] * scaleXZ);
                pos[i * 3 + 1] = (float)(mesh.Positions[i * 3 + 1] * scaleY);
                pos[i * 3 + 2] = (float)(mesh.Positions[i * 3 + 2] * scaleXZ);
            }

            // Write binary .vmesh
            string outPath = Path.Combine(outDir, $"{speciesId}.vmesh");
            using (var fs = File.Create(outPath))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                bw.Write((byte)'V');
                bw.Write((byte)'M');
                bw.Write((byte)'S');
                bw.Write((byte)'H');
                bw.Write(1); // version
                bw.Write(vCount);
                bw.Write(iCount);

                for (int i = 0; i < vCount * 3; i++) bw.Write(pos[i]);
                for (int i = 0; i < vCount * 3; i++)
                    bw.Write(i < mesh.Normals.Count ? mesh.Normals[i] : (i % 3 == 1 ? 1f : 0f));
                for (int i = 0; i < vCount * 4; i++)
                    bw.Write(i < mesh.Colors.Count ? mesh.Colors[i] : 1f);
                for (int i = 0; i < vCount * 2; i++)
                    bw.Write(i < mesh.UV.Count ? mesh.UV[i] : 0f);
                for (int i = 0; i < vCount * 2; i++)
                    bw.Write(i < mesh.UV2.Count ? mesh.UV2[i] : 0f);
                for (int i = 0; i < iCount; i++)
                    bw.Write(mesh.Indices[i]);
            }

            manifest.Add(new
            {
                species_id = speciesId,
                shape = def.Shape,
                verts = vCount,
                tris = iCount / 3,
                scale_xz = Math.Round(scaleXZ, 3),
                scale_y = Math.Round(scaleY, 3)
            });
            exported++;
        }

        string manifestPath = Path.Combine(outDir, "manifest.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(new { count = exported, species = manifest }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Successfully exported {exported}/{floraFiles.Length} .vmesh files to {outDir}");
        return exported == floraFiles.Length ? 0 : 1;
    }
}
