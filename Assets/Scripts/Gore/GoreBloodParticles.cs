using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Висит на системе частиц крови: капля столкнулась с полом, стеной или телом гориллы (слой GoreSplat) →
/// пятно из пула GoreBloodSystem (на теле — прилипает к кости). В модуле Collision частиц должна стоять
/// галочка Send Collision Messages.
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
public class GoreBloodParticles : MonoBehaviour
{
    [Tooltip("Куда отдавать попадания. Пусто — GoreBloodSystem.Instance")]
    public GoreBloodSystem system;
    [Tooltip("Множитель размера пятна (капель из раны — мельче)")]
    public float decalScale = 1f;

    ParticleSystem ps;
    readonly List<ParticleCollisionEvent> events = new List<ParticleCollisionEvent>(32);

    void Awake() => ps = GetComponent<ParticleSystem>();

    void OnParticleCollision(GameObject other)
    {
        var target = system ? system : GoreBloodSystem.Instance;
        if (!target || !ps) return;
        int n = ps.GetCollisionEvents(other, events);
        float size = ps.main.startSize.constantMax * decalScale;
        for (int i = 0; i < n; i++)
        {
            var e = events[i];
            target.OnDropHit(e.intersection, e.normal, size * Random.Range(0.6f, 1f), e.velocity, e.colliderComponent);
        }
    }
}
