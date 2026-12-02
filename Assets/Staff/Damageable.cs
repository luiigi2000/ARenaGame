using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Health for anything that can be hurt: put it on the dragon, and on the player / team object.
/// Player spells (fireballs) only hurt things with "Hit By Player Spells" ticked.
/// Fireballs don't need colliders: they test against a sphere around the model (the hitbox).
/// </summary>
public class Damageable : MonoBehaviour
{
    public enum BarPosition
    {
        None,
        TopCenter,
        BottomLeft
    }

    [Header("Health")]
    public string label = "Target";
    public float maxHealth = 100f;

    [Tooltip("Tick for enemies (the dragon). Untick for the team, so fireballs can't hurt your own side.")]
    public bool hitByPlayerSpells = true;

    [Header("Hitbox (what fireballs can hit)")]
    [Tooltip("Radius in meters of the sphere fireballs hit. 0 = work it out from the model's size. " +
             "Select the object to see the red sphere in the Scene view.")]
    public float hitRadius = 0f;

    [Tooltip("Moves the hitbox sphere away from the middle of the model (in the object's own space).")]
    public Vector3 hitCenterOffset = Vector3.zero;

    [Header("On-screen health bar")]
    public BarPosition bar = BarPosition.TopCenter;

    [Header("Events")]
    public UnityEvent onDamaged = new UnityEvent();
    public UnityEvent onDied = new UnityEvent();

    /// <summary>Everything that can currently be hurt (used by fireballs to find targets).</summary>
    public static readonly List<Damageable> All = new List<Damageable>();

    public float Health { get; private set; }

    public bool IsDead
    {
        get { return Health <= 0f; }
    }

    private bool hitboxReady;
    private Vector3 autoCenterLocal;
    private float autoRadiusLocal = 1f;

    private static GUIStyle barStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    void Awake()
    {
        Health = maxHealth;
    }

    void Start()
    {
        // Work out the hitbox now, while the model is in its normal pose.
        if (hitByPlayerSpells)
            EnsureHitbox();
    }

    void OnEnable()
    {
        if (!All.Contains(this))
            All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
    }

    /// <summary>Sets everything at once. Used when a Damageable is created from code.</summary>
    public void Configure(string newLabel, float newMaxHealth, bool playerSpellsCanHit, BarPosition newBar)
    {
        label = newLabel;
        maxHealth = newMaxHealth;
        Health = newMaxHealth;
        hitByPlayerSpells = playerSpellsCanHit;
        bar = newBar;
    }

    public void TakeDamage(float amount)
    {
        if (IsDead || amount <= 0f)
            return;

        Health = Mathf.Max(0f, Health - amount);

        if (onDamaged != null)
            onDamaged.Invoke();

        if (Health <= 0f && onDied != null)
            onDied.Invoke();
    }

    // --------------------------------------------------------------- hitbox

    private float MaxScale
    {
        get
        {
            Vector3 s = transform.lossyScale;
            return Mathf.Max(0.0001f, Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z))));
        }
    }

    private void EnsureHitbox()
    {
        // In play mode work it out once. In the editor redo it every time (it's only for the gizmo).
        if (Application.isPlaying)
        {
            if (hitboxReady)
                return;

            hitboxReady = true;
        }

        Bounds bounds = new Bounds(transform.position, Vector3.zero);
        bool found = false;

        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            // Skip particles, trails and lines: their bounds jump around.
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer))
                continue;

            if (!found)
            {
                bounds = r.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        if (!found)
        {
            autoCenterLocal = Vector3.zero;
            autoRadiusLocal = 1f;
            return;
        }

        Vector3 e = bounds.extents;

        autoCenterLocal = transform.InverseTransformPoint(bounds.center);
        autoRadiusLocal = ((e.x + e.y + e.z) / 3f) / MaxScale;
    }

    public Vector3 HitCenter
    {
        get
        {
            EnsureHitbox();
            return transform.TransformPoint(autoCenterLocal + hitCenterOffset);
        }
    }

    public float HitRadius
    {
        get
        {
            if (hitRadius > 0f)
                return hitRadius;

            EnsureHitbox();
            return autoRadiusLocal * MaxScale;
        }
    }

    /// <summary>
    /// Finds the first thing the line from..to passes through (a sphere test against each hitbox).
    /// fraction is how far along the line it hit, 0 to 1. extraRadius makes the line fatter.
    /// </summary>
    public static bool Raycast(Vector3 from, Vector3 to, float extraRadius, out Damageable hit, out float fraction)
    {
        hit = null;
        fraction = 1f;

        Vector3 d = to - from;
        float a = Vector3.Dot(d, d);

        if (a < 0.00000001f)
            return false;

        for (int i = 0; i < All.Count; i++)
        {
            Damageable target = All[i];

            if (target == null || !target.hitByPlayerSpells || target.IsDead)
                continue;

            float r = target.HitRadius + extraRadius;
            Vector3 f = from - target.HitCenter;
            float c = Vector3.Dot(f, f) - r * r;
            float t;

            if (c <= 0f)
            {
                // Starting inside the sphere.
                t = 0f;
            }
            else
            {
                float b = 2f * Vector3.Dot(f, d);
                float disc = b * b - 4f * a * c;

                if (disc < 0f)
                    continue;

                t = (-b - Mathf.Sqrt(disc)) / (2f * a);

                if (t < 0f || t > 1f)
                    continue;
            }

            if (hit == null || t < fraction)
            {
                hit = target;
                fraction = t;
            }
        }

        return hit != null;
    }

    // ------------------------------------------------------------------ gui

    void OnGUI()
    {
        if (bar == BarPosition.None || !Application.isPlaying)
            return;

        if (barStyle == null)
        {
            barStyle = new GUIStyle(GUI.skin.label);
            barStyle.fontSize = 20;
            barStyle.alignment = TextAnchor.MiddleCenter;
            barStyle.normal.textColor = Color.white;
        }

        float w = bar == BarPosition.TopCenter ? 520f : 320f;
        float h = 28f;
        float x = bar == BarPosition.TopCenter ? (Screen.width - w) * 0.5f : 20f;
        float y = bar == BarPosition.TopCenter ? 20f : Screen.height - h - 20f;

        float fraction = maxHealth > 0f ? Mathf.Clamp01(Health / maxHealth) : 0f;

        Color old = GUI.color;

        GUI.color = new Color(0f, 0f, 0f, 0.65f);
        GUI.DrawTexture(new Rect(x - 3f, y - 3f, w + 6f, h + 6f), Texture2D.whiteTexture);

        GUI.color = Color.Lerp(new Color(0.85f, 0.15f, 0.1f), new Color(0.2f, 0.8f, 0.25f), fraction);
        GUI.DrawTexture(new Rect(x, y, w * fraction, h), Texture2D.whiteTexture);

        GUI.color = Color.white;
        GUI.Label(new Rect(x, y, w, h), label + "  " + Mathf.CeilToInt(Health) + " / " + Mathf.CeilToInt(maxHealth), barStyle);

        GUI.color = old;
    }

    void OnDrawGizmosSelected()
    {
        if (!hitByPlayerSpells)
            return;

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(HitCenter, HitRadius);
    }
}
