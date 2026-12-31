using UnityEngine;

/// <summary>Turns a standing figure toward something instead of snapping it round. Goes away when done or when somebody else steers.</summary>
[DisallowMultipleComponent]
public sealed class SmoothTurn : MonoBehaviour
{
    private float wanted, left, spin;

    public static void Toward(Transform figure, Vector3 way)
    {
        way.y = 0f;
        if (figure == null || way.sqrMagnitude < 1e-4f) return;
        if (!Application.isPlaying || !figure.gameObject.activeInHierarchy) { figure.rotation = Quaternion.LookRotation(way, Vector3.up); return; }
        if (!figure.TryGetComponent(out SmoothTurn turn)) turn = figure.gameObject.AddComponent<SmoothTurn>();
        turn.wanted = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
        turn.left = figure.eulerAngles.y;
        turn.enabled = true;
    }

    private void Update()
    {
        float yaw = transform.eulerAngles.y;
        if (Mathf.Abs(Mathf.DeltaAngle(yaw, left)) > 0.5f) { spin = 0f; enabled = false; return; } // on the march by now
        yaw = Mathf.SmoothDampAngle(yaw, wanted, ref spin, 0.24f, UnitVisualMotion.FastestTurn, Mathf.Max(0.0001f, Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
        bool done = Mathf.Abs(Mathf.DeltaAngle(yaw, wanted)) < 0.3f;
        left = done ? wanted : yaw;
        transform.rotation = Quaternion.Euler(0f, left, 0f);
        if (done) { spin = 0f; enabled = false; }
    }
}
