using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEngine;

/// <summary>
/// Общие помощники редакторских скриптов расчленёнки: папки, сохранение мешей и материалов с сохранением GUID,
/// настройка keywords URP-шейдеров так же, как это делает их инспектор.
/// </summary>
static class GoreEditorUtil
{
    public const string Lit = "Universal Render Pipeline/Lit";
    public const string SimpleLit = "Universal Render Pipeline/Simple Lit";
    public const string Unlit = "Universal Render Pipeline/Unlit";
    public const string ParticlesSimpleLit = "Universal Render Pipeline/Particles/Simple Lit";
    public const string ParticlesUnlit = "Universal Render Pipeline/Particles/Unlit";

    /// Создать папку (со всеми родителями), если её нет.
    public static void EnsureFolder(string path)
    {
        path = path.Replace('\\', '/').TrimEnd('/');
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    /// Сохранить меш как ассет; если ассет уже есть — переписать его содержимое (GUID и ссылки сохраняются).
    public static Mesh SaveMesh(Mesh mesh, string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing)
        {
            EditorUtility.CopySerialized(mesh, existing);
            existing.name = name;
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }
        mesh.name = name;
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    /// Материал по пути: создаётся или обновляется на месте (GUID сохраняется).
    public static Material Mat(string path, string shaderName, System.Action<Material> setup)
    {
        var shader = Shader.Find(shaderName);
        if (!shader)
        {
            Debug.LogError($"[Gore] нет шейдера {shaderName}");
            shader = Shader.Find(Lit);
        }
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        else if (m.shader != shader) m.shader = shader;
        setup(m);
        EditorUtility.SetDirty(m);
        return m;
    }

    /// URP Lit (Metallic): матовая или «мокрая» поверхность, по желанию — Alpha Clipping и свечение.
    public static void SetupLit(Material m, Texture tex, Color color, float smoothness, Color? emission = null,
        bool alphaClip = false, float cutoff = 0.5f, Vector2? tiling = null)
    {
        m.SetFloat("_WorkflowMode", 1f);
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_Cull", 2f);
        m.SetTexture("_BaseMap", tex);
        m.SetTextureScale("_BaseMap", tiling ?? Vector2.one);
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_SpecularHighlights", 1f);
        m.SetFloat("_EnvironmentReflections", 1f);
        m.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
        m.SetFloat("_Cutoff", cutoff);
        SetEmission(m, emission);
        m.enableInstancing = true;
        BaseShaderGUI.SetMaterialKeywords(m, LitGUI.SetMaterialKeywords);
    }

    /// URP Simple Lit: дешёвый блик (для пятен крови), по желанию — Alpha Clipping.
    public static void SetupSimpleLit(Material m, Texture tex, Color color, float smoothness, Color specular,
        bool alphaClip = false, float cutoff = 0.5f)
    {
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_Cull", 2f);
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetColor("_SpecColor", specular);
        m.SetFloat("_SpecularHighlights", 1f);
        m.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
        m.SetFloat("_Cutoff", cutoff);
        SetEmission(m, null);
        m.enableInstancing = true;
        BaseShaderGUI.SetMaterialKeywords(m, SimpleLitGUI.SetMaterialKeywords);
    }

    /// URP Unlit, непрозрачный.
    public static void SetupUnlit(Material m, Texture tex, Color color, Vector2? scale = null, Vector2? offset = null)
    {
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_Cull", 2f);
        m.SetFloat("_AlphaClip", 0f);
        m.SetTexture("_BaseMap", tex);
        m.SetTextureScale("_BaseMap", scale ?? Vector2.one);
        m.SetTextureOffset("_BaseMap", offset ?? Vector2.zero);
        m.SetColor("_BaseColor", color);
        BaseShaderGUI.SetMaterialKeywords(m);
    }

    /// URP Particles (Simple Lit или Unlit), НЕпрозрачный: без овердроу, с GPU instancing для Mesh-частиц.
    public static void SetupOpaqueParticles(Material m, bool lit, Color color, float smoothness)
    {
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_Cull", 2f);
        m.SetFloat("_ZWrite", 1f);
        m.SetFloat("_AlphaClip", 0f);
        m.SetFloat("_ColorMode", 0f); // Multiply: цвет частицы × цвет материала
        m.SetColor("_BaseColor", color);
        if (lit)
        {
            m.SetFloat("_Smoothness", smoothness);
            m.SetColor("_SpecColor", new Color(0.45f, 0.45f, 0.45f));
            m.SetFloat("_SpecularHighlights", 1f);
        }
        SetEmission(m, null);
        m.enableInstancing = true;
        if (lit) BaseShaderGUI.SetMaterialKeywords(m, SimpleLitGUI.SetMaterialKeywords, ParticleGUI.SetMaterialKeywords);
        else BaseShaderGUI.SetMaterialKeywords(m, null, ParticleGUI.SetMaterialKeywords);
    }

    static void SetEmission(Material m, Color? emission)
    {
        if (emission.HasValue)
        {
            m.SetColor("_EmissionColor", emission.Value);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            m.SetColor("_EmissionColor", Color.black);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }
    }

    /// Первый меш внутри импортированного GLB.
    public static Mesh GlbMesh(string glbPath) => AssetDatabase.LoadAllAssetsAtPath(glbPath).OfType<Mesh>().FirstOrDefault();

    /// Найти потомка по имени (в глубину).
    public static Transform FindDeep(Transform root, string name)
    {
        if (!root) return null;
        if (root.name == name) return root;
        foreach (Transform c in root)
        {
            var r = FindDeep(c, name);
            if (r) return r;
        }
        return null;
    }

    /// Слой всем потомкам.
    public static void SetLayer(GameObject go, int layer)
    {
        foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
    }
}
