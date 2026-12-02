using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Текстуры расчленёнки, которые генерируются кодом:
///  • базовые цвета Tripo-моделей — вынимаются из .glb как есть (JPEG 512 px);
///  • атлас пятен крови 2×2 (белый цвет + альфа под Alpha Clipping, тонируется материалом);
///  • сетка для пола и стен (1 тайл = 1 м);
///  • кровавые варианты однорукой гориллы: брызги и подтёки «запекаются» в развёртку по 3D-позициям
///    поверхности (рана на плече, грудь), две стадии — свежая и стёкшая ниже.
/// </summary>
static class GoreTextureBaker
{
    [Serializable] class GltfImage { public int bufferView = -1; public string mimeType; }
    [Serializable] class GltfBufferView { public int buffer; public int byteOffset; public int byteLength; }
    [Serializable] class GltfDoc { public GltfImage[] images; public GltfBufferView[] bufferViews; }

    /// Первая картинка, вшитая в .glb (байты файла и расширение).
    public static byte[] GlbImage(string glbPath, out string ext)
    {
        ext = ".png";
        var b = File.ReadAllBytes(glbPath);
        if (b.Length < 20 || BitConverter.ToUInt32(b, 0) != 0x46546C67) return null; // "glTF"
        int jsonLen = (int)BitConverter.ToUInt32(b, 12);
        var doc = JsonUtility.FromJson<GltfDoc>(Encoding.UTF8.GetString(b, 20, jsonLen));
        if (doc?.images == null || doc.images.Length == 0 || doc.bufferViews == null) return null;
        var img = doc.images[0];
        if (img.bufferView < 0 || img.bufferView >= doc.bufferViews.Length) return null;
        var bv = doc.bufferViews[img.bufferView];
        int binStart = 20 + jsonLen + 8;
        var data = new byte[bv.byteLength];
        Buffer.BlockCopy(b, binStart + bv.byteOffset, data, 0, bv.byteLength);
        ext = img.mimeType == "image/jpeg" ? ".jpg" : ".png";
        return data;
    }

    /// Записать файл, только если содержимое изменилось. Возвращает true, если файл переписан.
    public static bool WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path))
        {
            var old = File.ReadAllBytes(path);
            if (old.Length == bytes.Length)
            {
                bool same = true;
                for (int i = 0; i < old.Length && same; i++) same = old[i] == bytes[i];
                if (same) return false;
            }
        }
        File.WriteAllBytes(path, bytes);
        return true;
    }

    /// Настройки импорта текстуры (размер, повтор, альфа для Alpha Clipping).
    public static Texture2D ImportTexture(string path, int maxSize, bool repeat, bool alphaClip = false, int aniso = 1)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        if (ti)
        {
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.maxTextureSize = maxSize;
            ti.mipmapEnabled = true;
            ti.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = aniso;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.alphaSource = alphaClip ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.alphaIsTransparency = alphaClip;
            ti.mipMapsPreserveCoverage = alphaClip;
            ti.alphaTestReferenceValue = 0.45f;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ------------------------------------------------------------------ атлас пятен

    /// Атлас 2×2 пятен крови: клякса с неровным краем, капли-сателлиты и брызги-лучи.
    public static void MakeSplatAtlas(string path, int size = 512, int seed = 11)
    {
        var rng = new System.Random(seed);
        float R01() => (float)rng.NextDouble();
        var alpha = new float[size * size];
        int half = size / 2;
        for (int cell = 0; cell < 4; cell++)
        {
            int ox = (cell % 2) * half, oy = (cell / 2) * half;
            float cx = ox + half * 0.5f, cy = oy + half * 0.5f;
            float R = half * (0.2f + 0.05f * R01());
            float p1 = R01() * 6.28f, p2 = R01() * 6.28f, p3 = R01() * 6.28f;
            var circles = new List<Vector3>();
            int nb = 5 + rng.Next(4);
            for (int i = 0; i < nb; i++)
            {
                float a = R01() * 6.28f, d = R * (0.25f + 0.45f * R01());
                circles.Add(new Vector3(cx + Mathf.Cos(a) * d, cy + Mathf.Sin(a) * d, R * (0.3f + 0.3f * R01())));
            }
            int ns = 10 + rng.Next(10);
            for (int i = 0; i < ns; i++)
            {
                float a = R01() * 6.28f, d = R * (1.1f + 0.7f * R01());
                circles.Add(new Vector3(cx + Mathf.Cos(a) * d, cy + Mathf.Sin(a) * d, R * (0.04f + 0.1f * R01())));
            }
            int nr = 4 + rng.Next(4); // брызги-лучи: цепочки убывающих капель
            for (int i = 0; i < nr; i++)
            {
                float a = R01() * 6.28f, r = R * (0.16f + 0.08f * R01());
                for (float d = R * 0.8f; d < R * 1.9f && r > 1.2f; d += r * 1.3f, r *= 0.8f)
                    circles.Add(new Vector3(cx + Mathf.Cos(a) * d, cy + Mathf.Sin(a) * d, r));
            }
            for (int y = oy + 2; y < oy + half - 2; y++)
                for (int x = ox + 2; x < ox + half - 2; x++)
                {
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);
                    float rr = R * (1f + 0.16f * Mathf.Sin(3f * ang + p1) + 0.09f * Mathf.Sin(7f * ang + p2) + 0.05f * Mathf.Sin(13f * ang + p3));
                    float v = Mathf.Clamp01((rr - d) / 1.5f + 0.5f);
                    foreach (var c in circles)
                    {
                        float ex = x + 0.5f - c.x, ey = y + 0.5f - c.y;
                        v = Mathf.Max(v, Mathf.Clamp01((c.z - Mathf.Sqrt(ex * ex + ey * ey)) / 1.5f + 0.5f));
                    }
                    alpha[y * size + x] = v;
                }
        }
        var px = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
        {
            int x = i % size, y = i / size;
            float shade = 0.82f + 0.18f * Mathf.PerlinNoise(x * 0.06f, y * 0.06f);
            byte c = (byte)(255 * shade);
            px[i] = new Color32(c, c, c, (byte)(255 * alpha[i]));
        }
        SavePng(path, px, size, size);
    }

    // ------------------------------------------------------------------ сетка

    /// Сетка: 1 тайл = 1 м, тонкие линии через 25 см, жирная — по краю тайла.
    public static void MakeGrid(string path, int size = 256)
    {
        var px = new Color32[size * size];
        int minor = size / 4;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float v = 0.66f + 0.03f * Mathf.PerlinNoise(x * 0.08f, y * 0.08f);
                if (x % minor == 0 || y % minor == 0) v = 0.55f;
                if (x < 2 || y < 2) v = 0.40f;
                byte c = (byte)(255 * v);
                px[y * size + x] = new Color32(c, c, c, 255);
            }
        SavePng(path, px, size, size);
    }

    static void SavePng(string path, Color32[] px, int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.SetPixels32(px);
        tex.Apply();
        WriteIfChanged(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    // ------------------------------------------------------------------ кровавая однорукая

    struct Spot { public Vector3 c; public float r; }
    struct Streak { public float theta, y0, len, width, wigAmp, wigFreq, phase; }

    /// <summary>
    /// Запечь кровь на однорукую гориллу. pos — позиции вершин в осях модели (поза привязки), uv — развёртка,
    /// shoulder — плечо отрубленной руки (кость R_Upperarm), axis — центр торса по XZ, baseJpg — исходная текстура.
    /// Рана ищется сама: красные вершины текстуры рядом с плечом. Две стадии: свежая (брызги, короткие подтёки)
    /// и стёкшая (подтёки длиннее).
    /// </summary>
    public static string BakeBloody(byte[] baseJpg, Vector3[] pos, Vector2[] uv, int[] tris, Vector3 shoulder, Vector2 axis,
        string outFresh, string outHeavy, int size = 1024, int seed = 5)
    {
        var report = new StringBuilder();
        var baseTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        baseTex.LoadImage(baseJpg);
        var rng = new System.Random(seed);
        float R01() => (float)rng.NextDouble();
        float Rr(float a, float b) => a + (b - a) * R01();

        // высота модели — масштаб для всех размеров
        float yMin = float.MaxValue, yMax = float.MinValue;
        foreach (var p in pos) { yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y); }
        float H = Mathf.Max(1e-4f, yMax - yMin);

        // 1) рана: красные вершины текстуры рядом с плечом
        var woundPts = new List<Vector3>();
        for (int i = 0; i < pos.Length; i++)
        {
            if ((pos[i] - shoulder).magnitude > 0.35f * H) continue;
            Color c = baseTex.GetPixelBilinear(uv[i].x, uv[i].y);
            if (c.r > 0.3f && c.r > c.g * 2.2f && c.r > c.b * 2.2f) woundPts.Add(pos[i]);
        }
        Vector3 W = shoulder;
        float rW = 0.09f * H;
        if (woundPts.Count > 20)
        {
            W = Vector3.zero;
            foreach (var p in woundPts) W += p;
            W /= woundPts.Count;
            var d = new List<float>();
            foreach (var p in woundPts) d.Add((p - W).magnitude);
            d.Sort();
            rW = Mathf.Clamp(d[(int)(d.Count * 0.7f)], 0.04f * H, 0.16f * H);
        }
        report.Append($"рана: {woundPts.Count} красных вершин, центр {W}, радиус {rW / H:F3}H");

        // 2) брызги: точки на поверхности у раны и на груди
        var spots = new List<Spot>();
        var nearWound = new List<int>();
        var chest = new List<int>();
        for (int i = 0; i < pos.Length; i++)
        {
            float dw = (pos[i] - W).magnitude;
            if (dw > rW * 0.95f && dw < rW * 2.2f) nearWound.Add(i);
            bool front = pos[i].z > 0f;
            if (front && pos[i].y < W.y + 0.06f * H && pos[i].y > W.y - 0.42f * H && Mathf.Abs(pos[i].x - W.x) < 0.42f * H) chest.Add(i);
        }
        for (int k = 0; k < 46 && nearWound.Count > 0; k++)
            spots.Add(new Spot { c = pos[nearWound[rng.Next(nearWound.Count)]], r = Rr(0.008f, 0.03f) * H });
        for (int k = 0; k < 28 && chest.Count > 0; k++)
            spots.Add(new Spot { c = pos[chest[rng.Next(chest.Count)]], r = Rr(0.005f, 0.018f) * H });

        // 3) подтёки: от нижнего края раны и от брызг на груди — строго вниз по поверхности
        var streaks = new List<Streak>();
        var starts = new List<Vector3>();
        foreach (int i in nearWound) if (pos[i].y < W.y && (pos[i] - W).magnitude < rW * 1.5f) starts.Add(pos[i]);
        int fromWound = Mathf.Min(16, starts.Count);
        for (int k = 0; k < fromWound; k++) streaks.Add(MakeStreak(starts[rng.Next(starts.Count)]));
        for (int k = 0; k < 10 && spots.Count > 0; k++) streaks.Add(MakeStreak(spots[rng.Next(spots.Count)].c));

        Streak MakeStreak(Vector3 s) => new Streak
        {
            theta = Mathf.Atan2(s.x - axis.x, s.z - axis.y),
            y0 = s.y,
            len = Rr(0.1f, 0.45f) * H,
            width = Rr(0.008f, 0.02f) * H,
            wigAmp = Rr(0.002f, 0.006f) * H,
            wigFreq = Rr(40f, 90f) / H,
            phase = R01() * 6.28f,
        };

        // маска для точки поверхности: (свежая стадия, стёкшая стадия)
        Vector2 Mask(Vector3 p)
        {
            float m = 0f;
            float dw = (p - W).magnitude;
            // узкий кровавый ободок вокруг среза (сам срез — мясо из исходной текстуры — не закрашивается, см. Write)
            if (dw < rW * 1.3f) m = Mathf.Max(m, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(rW * 1.3f, rW * 0.95f, dw)));
            foreach (var s in spots)
            {
                float d = (p - s.c).magnitude;
                if (d < s.r) m = Mathf.Max(m, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(s.r, s.r * 0.55f, d)));
            }
            float m1 = m, m2 = m;
            float dx = p.x - axis.x, dz = p.z - axis.y;
            float rr = Mathf.Max(0.02f * H, Mathf.Sqrt(dx * dx + dz * dz));
            float th = Mathf.Atan2(dx, dz);
            foreach (var st in streaks)
            {
                if (p.y > st.y0 || p.y < st.y0 - st.len) continue;
                float thC = st.theta + st.wigAmp * Mathf.Sin(p.y * st.wigFreq + st.phase) / rr;
                float arc = Mathf.Abs(Mathf.DeltaAngle(th * Mathf.Rad2Deg, thC * Mathf.Rad2Deg)) * Mathf.Deg2Rad * rr;
                for (int stage = 0; stage < 2; stage++)
                {
                    float len = stage == 0 ? st.len * 0.38f : st.len;
                    float t = (st.y0 - p.y) / len;
                    if (t > 1f) continue;
                    float bulb = Mathf.Exp(-((t - 0.95f) / 0.06f) * ((t - 0.95f) / 0.06f));
                    float w = st.width * (1f - 0.4f * t) + st.width * 0.8f * bulb;
                    if (arc >= w) continue;
                    float v = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(w, w * 0.5f, arc));
                    if (stage == 0) m1 = Mathf.Max(m1, v); else m2 = Mathf.Max(m2, v);
                }
            }
            return new Vector2(m1, m2);
        }

        // 4) растеризация треугольников в UV-пространстве
        int n = size * size;
        var mk1 = new float[n];
        var mk2 = new float[n];
        var cov = new bool[n];
        for (int t = 0; t + 2 < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
            Vector2 a = uv[i0] * size, b = uv[i1] * size, c = uv[i2] * size;
            float area = Edge(a, b, c);
            if (Mathf.Abs(area) < 1e-8f) continue;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, size - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, size - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, size - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, size - 1);
            // треугольник далеко от раны и груди — крови на нём не будет, только покрытие
            Vector3 cen = (pos[i0] + pos[i1] + pos[i2]) / 3f;
            bool far = (cen - W).magnitude > 0.8f * H || cen.y > W.y + 0.25f * H;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f);
                    float w0 = Edge(b, c, q) / area, w1 = Edge(c, a, q) / area, w2 = 1f - w0 - w1;
                    if (w0 < -0.02f || w1 < -0.02f || w2 < -0.02f) continue;
                    int idx = y * size + x;
                    cov[idx] = true;
                    if (far) continue;
                    var m = Mask(pos[i0] * w0 + pos[i1] * w1 + pos[i2] * w2);
                    if (m.x > mk1[idx]) mk1[idx] = m.x;
                    if (m.y > mk2[idx]) mk2[idx] = m.y;
                }
        }
        // 5) расширяем маску за края островов развёртки — без швов на стыках
        for (int pass = 0; pass < 3; pass++)
        {
            var c1 = (float[])mk1.Clone();
            var c2 = (float[])mk2.Clone();
            var cc = (bool[])cov.Clone();
            for (int y = 1; y < size - 1; y++)
                for (int x = 1; x < size - 1; x++)
                {
                    int idx = y * size + x;
                    if (cov[idx]) continue;
                    float best1 = 0f, best2 = 0f; bool any = false;
                    for (int oy = -1; oy <= 1; oy++)
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int j = idx + oy * size + ox;
                            if (!cov[j]) continue;
                            any = true;
                            best1 = Mathf.Max(best1, mk1[j]);
                            best2 = Mathf.Max(best2, mk2[j]);
                        }
                    if (!any) continue;
                    c1[idx] = best1; c2[idx] = best2; cc[idx] = true;
                }
            mk1 = c1; mk2 = c2; cov = cc;
        }
        int bloodPx = 0;
        for (int i = 0; i < n; i++) if (mk2[i] > 0.5f) bloodPx++;
        report.Append($"; брызг {spots.Count}, подтёков {streaks.Count}, кровь на {100f * bloodPx / n:F1}% текстуры");

        // 6) смешиваем с базовой текстурой (апскейл до size)
        Write(outFresh, mk1);
        Write(outHeavy, mk2);
        UnityEngine.Object.DestroyImmediate(baseTex);
        return report.ToString();

        void Write(string path, float[] mask)
        {
            var px = new Color32[n];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int idx = y * size + x;
                    Color basec = baseTex.GetPixelBilinear((x + 0.5f) / size, (y + 0.5f) / size);
                    // мясо среза (ярко-красное в исходной текстуре) оставляем как есть — кровь только на шерсти и коже
                    float flesh = Mathf.Clamp01((basec.r - Mathf.Max(basec.g, basec.b) * 1.6f - 0.08f) / 0.15f);
                    float m = Mathf.Clamp01(mask[idx]) * (1f - flesh);
                    float tone = Mathf.PerlinNoise(x * 0.045f, y * 0.045f);
                    Color blood = Color.Lerp(new Color(0.22f, 0.008f, 0.012f), new Color(0.5f, 0.025f, 0.03f), tone);
                    Color c = Color.Lerp(basec, blood, m * 0.96f);
                    float rim = m * (1f - m) * 4f; // мокрый тёмный край пятна
                    c *= 1f - 0.25f * rim;
                    c.a = 1f;
                    px[idx] = c;
                }
            SavePng(path, px, size, size);
        }
    }

    static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
}
