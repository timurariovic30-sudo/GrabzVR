using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Тянущиеся волокна между раной и оторванной частью: 14–20 нитей (LineRenderer, непрозрачный материал) —
/// тонкие алые капилляры и толстые тёмные мышечные жгуты, у каждой своё провисание, своя длина и своё время
/// разрыва. Пока часть отлетает, нити натягиваются (провисание уходит, нить истончается и дрожит); каждая
/// рвётся сама, когда расстояние превышает её порог (или вышло её время), — поэтому они лопаются по очереди,
/// а не разом. Половинки с отскоком назад (перехлёст за точку крепления) втягиваются к своим концам и исчезают.
/// </summary>
public class StretchingTendons : MonoBehaviour
{
    class Strand
    {
        public LineRenderer near, far;
        public Vector3 offA, offB;      // концы в локальных осях якорей
        public float width, sag, phase, wobble;
        public float snapDistance, snapTime;
        public bool snapped, done;
        public float snapT;
        public Vector3 breakPoint, whip;
    }

    const int Points = 10;
    const float RecoilTime = 0.22f;

    Transform anchorA, anchorB;
    Vector3 localA, localB;
    float age;
    readonly List<Strand> strands = new List<Strand>();
    readonly Vector3[] buffer = new Vector3[Points];

    /// <summary>Сколько нитей ещё не порвалось.</summary>
    public int IntactCount { get { int n = 0; foreach (var s in strands) if (!s.snapped) n++; return n; } }

    /// <summary>
    /// Создать пучок нитей между точкой aLocal на якоре a (рана) и bLocal на b (оторванная часть).
    /// count — число нитей (14–20); snapDistance / snapTime — средние порог разрыва и время жизни натяжения;
    /// spread — разброс концов вокруг точек (м); thickness — множитель толщины (палец — 0.5, разрыв тела — 1.2);
    /// thinOnly — только тонкие нити (палец).
    /// </summary>
    public static StretchingTendons Create(Transform a, Vector3 aLocal, Transform b, Vector3 bLocal, Material material,
        int count = 16, float snapDistance = 0.7f, float snapTime = 0.5f, float spread = 0.035f, float thickness = 1f, bool thinOnly = false)
    {
        if (!a || !b || !material) return null;
        var go = new GameObject("StretchingTendons");
        var st = go.AddComponent<StretchingTendons>();
        st.anchorA = a; st.anchorB = b;
        st.localA = aLocal; st.localB = bLocal;
        count = Mathf.Clamp(count, 1, 24);
        for (int i = 0; i < count; i++)
        {
            bool thick = !thinOnly && Random.value < 0.38f;
            var s = new Strand
            {
                offA = a.InverseTransformVector(Random.insideUnitSphere * spread * (thick ? 1f : 1.25f)),
                offB = b.InverseTransformVector(Random.insideUnitSphere * spread * (thick ? 0.8f : 1f)),
                width = (thick ? Random.Range(0.008f, 0.02f) : Random.Range(0.0015f, 0.0045f)) * thickness,
                sag = thick ? Random.Range(0.05f, 0.16f) : Random.Range(0.015f, 0.09f),
                phase = Random.Range(0f, 10f),
                wobble = thick ? 0.002f : 0.004f,
                // тонкие капилляры лопаются раньше, толстые жгуты тянутся дольше
                snapDistance = snapDistance * (thick ? Random.Range(0.85f, 1.7f) : Random.Range(0.35f, 1.05f)),
                snapTime = snapTime * (thick ? Random.Range(1.1f, 2.6f) : Random.Range(0.5f, 1.4f)),
            };
            Color c = thick
                ? Color.Lerp(new Color(0.24f, 0.01f, 0.015f), new Color(0.42f, 0.03f, 0.04f), Random.value)
                : Color.Lerp(new Color(0.55f, 0.03f, 0.05f), new Color(0.78f, 0.08f, 0.09f), Random.value);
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
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.5f, 0.7f), new Keyframe(1f, 1f));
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

    /// <summary>Порвать все нити прямо сейчас (с небольшим разбросом по времени).</summary>
    public void SnapAll()
    {
        foreach (var s in strands) s.snapTime = Mathf.Min(s.snapTime, age + Random.Range(0f, 0.12f));
    }

    void LateUpdate()
    {
        // длинный кадр (подгрузка, сборщик мусора) не должен «проглотить» натяжение и разрыв целиком
        float dt = Mathf.Min(Time.deltaTime, 1f / 45f);
        age += dt;
        if (!anchorA || !anchorB) { Destroy(gameObject); return; }
        Vector3 A = anchorA.TransformPoint(localA);
        Vector3 B = anchorB.TransformPoint(localB);
        float d = Vector3.Distance(A, B);

        bool anyAlive = false;
        foreach (var s in strands)
        {
            if (s.done) continue;
            anyAlive = true;
            Vector3 a = A + anchorA.TransformVector(s.offA);
            Vector3 b = B + anchorB.TransformVector(s.offB);
            float stretch = Mathf.Clamp01(d / Mathf.Max(0.01f, s.snapDistance));

            if (!s.snapped && (d > s.snapDistance || age > s.snapTime))
            {
                s.snapped = true;
                s.snapT = 0f;
                s.breakPoint = Curve(a, b, Sag(s, stretch), Random.Range(0.3f, 0.7f));
                s.whip = Random.onUnitSphere * Random.Range(0.03f, 0.09f);
                s.far.enabled = true;
            }

            if (!s.snapped)
            {
                // натяжение: провисание уходит, нить истончается и мелко дрожит
                float shake = s.wobble * stretch * stretch;
                for (int i = 0; i < Points; i++)
                {
                    float f = i / (float)(Points - 1);
                    Vector3 p = Curve(a, b, Sag(s, stretch), f);
                    p += Vector3.up * (Mathf.Sin(Time.time * 41f + s.phase + f * 7f) * shake * Mathf.Sin(f * Mathf.PI));
                    buffer[i] = p;
                }
                s.near.SetPositions(buffer);
                s.near.widthMultiplier = s.width * Mathf.Lerp(1f, 0.35f, stretch * stretch);
            }
            else
            {
                // разрыв: половинки отскакивают к своим концам с перехлёстом и тают
                s.snapT += dt / RecoilTime;
                float t = Mathf.Clamp01(s.snapT);
                float k = EaseOutBack(t);
                float swing = Mathf.Sin(t * Mathf.PI) * (1f - t);
                Vector3 tipA = Vector3.LerpUnclamped(s.breakPoint, a, k) + s.whip * swing;
                Vector3 tipB = Vector3.LerpUnclamped(s.breakPoint, b, k) - s.whip * swing;
                DrawHalf(s.near, a, tipA, s.sag * 0.5f * (1f - t));
                DrawHalf(s.far, b, tipB, s.sag * 0.5f * (1f - t));
                float w = s.width * 0.6f * Mathf.Clamp01((1f - t) / 0.4f);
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

    static float Sag(Strand s, float stretch) => s.sag * (1f - stretch) * (1f - stretch);

    static float EaseOutBack(float x)
    {
        const float c1 = 1.9f, c3 = c1 + 1f;
        float u = x - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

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
