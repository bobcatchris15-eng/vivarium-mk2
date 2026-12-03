using System;
using System.IO;
using System.Text;
using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Loads exported per-species binary .vmesh assets into Godot ArrayMesh instances.
/// </summary>
public static class SpeciesMeshLoader
{
    public static ArrayMesh? LoadVmesh(string fullPath)
    {
        if (!File.Exists(fullPath)) return null;

        using var fs = File.OpenRead(fullPath);
        using var br = new BinaryReader(fs, Encoding.ASCII);

        byte m0 = br.ReadByte(), m1 = br.ReadByte(), m2 = br.ReadByte(), m3 = br.ReadByte();
        if (m0 != (byte)'V' || m1 != (byte)'M' || m2 != (byte)'S' || m3 != (byte)'H')
            throw new InvalidDataException($"Invalid .vmesh header in {fullPath}");

        int version = br.ReadInt32();
        if (version != 1)
            throw new InvalidDataException($"Unsupported .vmesh version {version} in {fullPath}");

        int vCount = br.ReadInt32();
        int iCount = br.ReadInt32();

        var verts = new Vector3[vCount];
        for (int i = 0; i < vCount; i++)
            verts[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        var norms = new Vector3[vCount];
        for (int i = 0; i < vCount; i++)
            norms[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        var cols = new Color[vCount];
        for (int i = 0; i < vCount; i++)
            cols[i] = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        var uv1 = new Vector2[vCount];
        for (int i = 0; i < vCount; i++)
            uv1[i] = new Vector2(br.ReadSingle(), br.ReadSingle());

        var uv2 = new Vector2[vCount];
        for (int i = 0; i < vCount; i++)
            uv2[i] = new Vector2(br.ReadSingle(), br.ReadSingle());

        var indices = new int[iCount];
        for (int i = 0; i < iCount; i++)
            indices[i] = br.ReadInt32();

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.TexUV] = uv1;
        arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
