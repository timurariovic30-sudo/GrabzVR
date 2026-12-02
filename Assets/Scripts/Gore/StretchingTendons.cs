using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Тянущиеся волокна между раной и оторванной частью: 5–7 тёмно-красных нитей (LineRenderer) с провисанием вниз.
/// Пока часть отлетает, нити натягиваются (провисание уходит, нити истончаются); когда расстояние больше
/// snapDistance или прошло snapTime секунд, каждая нить «рвётся» в случайной точке и обе половинки с хлёстом
/// втягиваются к своим концам и исчезают. Материал — непрозрачный (без прозрачного овердроу).
/// </summary>
public class StretchingTendons : MonoBehaviour
{
    class Strand
    {
        public LineRenderer near, far;
        public Vector3 offA, offB;    // смещения концов в осях якорей
        public float width, sag, phase;
        public float snapAt = -1f;     // когда рвётся (сек от появления)
        public bool snapped, done;
        public float snapT;
        public Vector3 breakPoint, whip;
    }

    const int Points = 10;
    const float RecoilTime = 0.16f;

    Transform anchorA, anchorB;
    Vector3 localA, localB;
    float snapDistance, snapTime, age;
    bool snapping;
    readonly List<Strand> strands = new List<Strand>();
    readonly Vector3[] buffer = new Vector3[Points];

    /// <summary>
    /// Создать пучок нитей. a/b — якоря (кость раны и сегмент оторванной части), aLocal/bLocal — точки на них
    /// в их локальных осях. spread — разброс концов нитей вокруг точек (м).
    /// </summary>
    public static StretchingTendons Create(Transform a, Vector3 aLocal, Transform b, Vector3 bLocal, Material material,
        int count = 6, float snapDistance = 0.7f, float snapTime = 0.5f, float spread = 0.035f, float width = 0.009f)
    {
        if (!a || !b || !material) return null;
        var go = new GameObject("StretchingTendons");
        var st = go.AddComponent<StretchingTendons>();
        st.anchorA = a; st.anchorB = b;
        st.localA = aLocal; st.localB = bLocal;
        st.snapDistance = snapDistance;
        st.snapTime = snapTime;
        count = Mathf.Clamp(count, 1, 12);
        for (int i = 0; i < count; i++)
        {
            var s = new Strand
            {
                // смещения храним в локальных осях якорей, чтобы концы ехали вместе с раной и частью
                offA = a.InverseTransformVector(Random.insideUnitSphere * spread),
                offB = b.InverseTransformVector(Random.insideUnitSphere * spread * 0.8f),
                width = width * Random.Range(0.6f, 1.35f),
                sag = Random.Range(0.05f, 0.13f),
                phase = Random.Range(0f, 10f),
            };
            Color c = Color.Lerp(new Color(0.30f, 0.015f, 0.02f), new Color(0.52f, 0.03f, 0.04f), Random.value);
            s.near = MakeLine(go.transform, material, s.width, c);
            s.far = MakeLine(go.transform, material, s.width, c);
            s.far.enabled = false;
            st.strands.Add(s);
        }
        return st;
    }

    static LineRenderer MakeLine(Transform parent, Material mat, float width, Color color)
    {
        var go = new GameObject("Strand");
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.positionCount = Points;
        lr.widthMultiplier = width;
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.5f, 0.75f), new Keyframe(1f, 1f));
        lr.numCapVertices = 0;
        lr.numCornerVertices = 0;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.startColor = color;
        lr.endColor = color * 0.8f;
        return lr;
    }

    /// <summary>Порвать все нити прямо сейчас.</summary>
    public void SnapAll()
    {
        if (snapping) return;
        snapping = true;
        foreach (var s in strands) s.snapAt = age + Random.Range(0f, 0.07f);
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        age += dt;
        bool aliveA = anchorA, aliveB = anchorB;
        Vector3 A = aliveA ? anchorA.TransformPoint(localA) : Vector3.zero;
        Vector3 B = aliveB ? anchorB.TransformPoint(localB) : Vector3.zero;
        if (!aliveA || !aliveB)
        {
            // якорь пропал (часть удалена, игрок восстановлен) — нити просто исчезают
            Destroy(gameObject);
            return;
        }
        float d = Vector3.Distance(A, B);
        if (!snapping && (d > snapDistance || age > snapTime)) SnapAll();
        float stretch = Mathf.Clamp01(d / Mathf.Max(0.01f, snapDistance));

        bool anyAlive = false;
        foreach (var s in strands)
        {
            if (s.done) continue;
            anyAlive = true;
            Vector3 a = A + anchorA.TransformVector(s.offA);
            Vector3 b = B + anchorB.TransformVector(s.offB);

            if (!s.snapped && snapping && age >= s.snapAt)
            {
                s.snapped = true;
                s.snapT = 0f;
                float f = Random.Range(0.3f, 0.7f);
                s.breakPoint = Curve(a, b, CurrentSag(s, stretch), f);
                s.whip = Random.onUnitSphere * Random.Range(0.04f, 0.09f);
                s.far.enabled = true;
            }

            if (!s.snapped)
            {
                // натяжение: провисание уходит, нить истончается и слегка дрожит
                for (int i = 0; i < Points; i++)
                {
                    float f = i / (float)(Points - 1);
                    Vector3 p = Curve(a, b, CurrentSag(s, stretch), f);
                    p += Vector3.up * (Mathf.Sin(Time.time * 37f + s.phase + f * 6f) * 0.0025f * stretch * Mathf.Sin(f * Mathf.PI));
                    buffer[i] = p;
                }
                s.near.SetPositions(buffer);
                s.near.widthMultiplier = s.width * Mathf.Lerp(1f, 0.4f, stretch * stretch);
            }
            else
            {
                // разрыв: половинки с хлёстом втягиваются к своим концам
                s.snapT += dt / RecoilTime;
                float k = 1f - (1f - Mathf.Clamp01(s.snapT)) * (1f - Mathf.Clamp01(s.snapT)); // ease-out
                Vector3 tipA = Vector3.Lerp(s.breakPoint, a, k) + s.whip * Mathf.Sin(k * Mathf.PI);
                Vector3 tipB = Vector3.Lerp(s.breakPoint, b, k) - s.whip * Mathf.Sin(k * Mathf.PI);
                DrawHalf(s.near, a, tipA, s.sag * 0.4f);
                DrawHalf(s.far, b, tipB, s.sag * 0.4f);
                float w = s.width * 0.55f * (1f - k);
                s.near.widthMultiplier = w;
                s.far.widthMultiplier = w;
                if (s.snapT >= 1f)
                {
                    s.done = true;
                    s.near.enabled = false;
                    s.far.enabled = false;
                }
            }
        }
        if (!anyAlive) Destroy(gameObject);
    }

    float CurrentSag(Strand s, float stretch) => s.sag * (1f - stretch) * (1f - stretch);

    /// Квадратичная кривая Безье с провисанием середины вниз.
    static Vector3 Curve(Vector3 a, Vector3 b, float sag, float f)
    {
        Vector3 mid = (a + b) * 0.5f + Vector3.down * sag * 2f;
        float u = 1f - f;
        return u * u * a + 2f * u * f * mid + f * f * b;
    }

    void DrawHalf(LineRenderer lr, Vector3 from, Vector3 to, float sag)
    {
        for (int i = 0; i < Points; i++) buffer[i] = Curve(from, to, sag, i / (float)(Points - 1));
        lr.SetPositions(buffer);
    }
}
