using UnityEngine;

/// <summary>
/// Оторванную часть можно взять рукой (GoreGrabber): вешается на корень части, тела ищутся в детях
/// (у ragdoll — сегменты, у торса — одно тело). Рука держит тот сегмент, за который схватила,
/// остальные болтаются на суставах.
/// </summary>
public class GoreGrabbable : MonoBehaviour
{
    /// <summary>Кто держит часть сейчас (null — лежит).</summary>
    public GoreGrabber Holder { get; private set; }
    /// <summary>Часть в руке.</summary>
    public bool IsHeld => Holder != null;

    /// <summary>Вызывает GoreGrabber при хвате.</summary>
    public void OnGrabbed(GoreGrabber by)
    {
        if (Holder && Holder != by) Holder.Release();
        Holder = by;
    }

    /// <summary>Вызывает GoreGrabber при отпускании.</summary>
    public void OnReleased(GoreGrabber by)
    {
        if (Holder == by) Holder = null;
    }

    void OnDisable()
    {
        if (Holder) Holder.Release();
    }
}
