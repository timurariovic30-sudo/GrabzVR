using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Меши, которые строятся кодом: голова аватара отдельным мешем (для слоя LocalHead — своя камера её не видит),
/// капля крови для Mesh-частиц, коробки с UV в метрах для тестовой сцены.
/// </summary>
static class GoreMeshTools
{
    static readonly HashSet<string> HeadBones = new HashSet<string> { "Head", "FacialBone", "L_Eye", "R_Eye", "NeckTwist02" };

    /// <summary>
    /// Разделить скин-меш на тело и голову по весам костей головы (треугольник головы — средний вес > 0.5).
    /// Оба меша сохраняют индексы костей и bindposes исходного, поэтому работают с тем же массивом bones.
    /// </summary>
    public static void SplitHead(Mesh src, Transform[] bones, out Mesh body, out Mesh head, out int headTris)
    {
        var isHead = new bool[bones.Length];
        for (int i = 0; i < bones.Length; i++) isHead[i] = bones[i] && HeadBones.Contains(bones[i].name);
        var bw = src.boneWeights;
        var vertHead = new float[src.vertexCount];
        for (int v = 0; v < vertHead.Length && v < bw.Length; v++)
        {
            var w = bw[v];
            float h = 0f;
            if (isHead[w.boneIndex0]) h += w.weight0;
            if (isHead[w.boneIndex1]) h += w.weight1;
            if (isHead[w.boneIndex2]) h += w.weight2;
            if (isHead[w.boneIndex3]) h += w.weight3;
            vertHead[v] = h;
        }
        var bodyTris = new List<int>();
        var headList = new List<int>();
        var tri = src.triangles;
        for (int t = 0; t + 2 < tri.Length; t += 3)
        {
            float h = (vertHead[tri[t]] + vertHead[tri[t + 1]] + vertHead[tri[t + 2]]) / 3f;
            var dst = h > 0.5f ? headList : bodyTris;
            dst.Add(tri[t]); dst.Add(tri[t + 1]); dst.Add(tri[t + 2]);
        }
        headTris = headList.Count / 3;
        body = Compact(src, bodyTris);
        head = Compact(src, headList);
    }

    /// Новый меш только из нужных треугольников (лишние вершины выкидываются).
    static Mesh Compact(Mesh src, List<int> tris)
    {
        var map = new Dictionary<int, int>();
        var used = new List<int>();
        var newTris = new int[tris.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            if (!map.TryGetValue(tris[i], out int ni)) { ni = used.Count; map[tris[i]] = ni; used.Add(tris[i]); }
            newTris[i] = ni;
        }
        var v = src.vertices; var n = src.normals; var tg = src.tangents; var uv = src.uv; var uv2 = src.uv2; var col = src.colors;
        var bw = src.boneWeights;
        int cnt = used.Count;
        var m = new Mesh();
        if (cnt > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.vertices = Pick(v, used);
        if (n != null && n.Length == v.Length) m.normals = Pick(n, used);
        if (tg != null && tg.Length == v.Length) m.tangents = Pick(tg, used);
        if (uv != null && uv.Length == v.Length) m.uv = Pick(uv, used);
        if (uv2 != null && uv2.Length == v.Length) m.uv2 = Pick(uv2, used);
        if (col != null && col.Length == v.Length) m.colors = Pick(col, used);
        m.triangles = newTris;
        if (bw != null && bw.Length == v.Length) m.boneWeights = Pick(bw, used);
        m.bindposes = src.bindposes;
        m.RecalculateBounds();
        return m;
    }

    static T[] Pick<T>(T[] arr, List<int> idx)
    {
        var r = new T[idx.Count];
        for (int i = 0; i < r.Length; i++) r[i] = arr[idx[i]];
        return r;
    }

    /// <summary>Капля: шарик спереди (+Z) и вытянутый сужающийся хвост сзади, ~70 треугольников.</summary>
    public static Mesh DropMesh()
    {
        const int lon = 8, lat = 6;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= lat; i++)
        {
            float th = Mathf.PI * i / lat;           // 0 — нос (+Z), π — хвост (−Z)
            float z = Mathf.Cos(th), r = Mathf.Sin(th);
            if (z < 0f) { r *= 1f - 0.55f * (-z); z *= 1.8f; }
            for (int j = 0; j < lon; j++)
            {
                float ph = 2f * Mathf.PI * j / lon;
                verts.Add(new Vector3(Mathf.Cos(ph) * r * 0.5f, Mathf.Sin(ph) * r * 0.5f, z * 0.5f));
            }
        }
        for (int i = 0; i < lat; i++)
            for (int j = 0; j < lon; j++)
            {
                int a = i * lon + j, b = i * lon + (j + 1) % lon, c = (i + 1) * lon + j, d = (i + 1) * lon + (j + 1) % lon;
                if (i > 0) { tris.Add(a); tris.Add(b); tris.Add(c); }
                if (i < lat - 1) { tris.Add(b); tris.Add(d); tris.Add(c); }
            }
        var m = new Mesh { name = "Gore_BloodDrop" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    /// <summary>Коробка size с UV в метрах (1 тайл текстуры = 1 м на любой грани), центр в нуле.</summary>
    public static Mesh Box(Vector3 size)
    {
        var h = size * 0.5f;
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        void Face(Vector3 n, Vector3 u, Vector3 v, float su, float sv)
        {
            // четыре угла грани: центр грани + ±u ±v
            Vector3 c = Vector3.Scale(n, h);
            int s = verts.Count;
            Vector3 hu = u * su * 0.5f, hv = v * sv * 0.5f;
            verts.Add(c - hu - hv); verts.Add(c + hu - hv); verts.Add(c + hu + hv); verts.Add(c - hu + hv);
            for (int i = 0; i < 4; i++) norms.Add(n);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(su, 0)); uvs.Add(new Vector2(su, sv)); uvs.Add(new Vector2(0, sv));
            tris.Add(s); tris.Add(s + 2); tris.Add(s + 1);
            tris.Add(s); tris.Add(s + 3); tris.Add(s + 2);
        }
        Face(Vector3.up, Vector3.right, Vector3.forward, size.x, size.z);
        Face(Vector3.down, Vector3.right, Vector3.back, size.x, size.z);
        Face(Vector3.forward, Vector3.left, Vector3.up, size.x, size.y);
        Face(Vector3.back, Vector3.right, Vector3.up, size.x, size.y);
        Face(Vector3.right, Vector3.forward, Vector3.up, size.z, size.y);
        Face(Vector3.left, Vector3.back, Vector3.up, size.z, size.y);
        var m = new Mesh();
        m.SetVertices(verts);
        m.SetNormals(norms);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateTangents();
        m.RecalculateBounds();
        return m;
    }
}
