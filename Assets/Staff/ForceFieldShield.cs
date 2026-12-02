using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// A dome of protection around the team. The dragon's fire hits it instead of the team and wears
/// it down; when its health runs out it breaks and can't be raised again for a few seconds.
/// It has no collider, so anything fired from inside (fireballs) passes straight through.
/// ForceFieldSpell raises and lowers it.
/// </summary>
public class ForceFieldShield : MonoBehaviour
{
    /// <summary>All shields in the scene (the dragon checks these to see if its fire is blocked).</summary>
    public static readonly List<ForceFieldShield> All = new List<ForceFieldShield>();

    [Header("Size and strength")]
    public float radius = 3.5f;
    public float maxHealth = 100f;

    [Header("Recovery")]
    [Tooltip("Health regained per second while the shield is lowered and not being hit.")]
    public float regenPerSecond = 15f;

    [Tooltip("Seconds after the last hit before it starts recovering.")]
    public float regenDelay = 1.5f;

    [Tooltip("Seconds it can't be raised after breaking. Then it comes back at full health.")]
    public float brokenLockSeconds = 6f;

    [Header("Look")]
    public Color color = new Color(0.3f, 0.75f, 1f, 0.16f);
    public Color damagedColor = new Color(1f, 0.35f, 0.2f, 0.3f);

    [Tooltip("Optional: your own dome material. Empty = a plain see-through blue one.")]
    public Material shieldMaterial;

    [Header("Position")]
    [Tooltip("The dome stays centred on this (set automatically to the player's camera).")]
    public Transform follow;

    [Tooltip("Moves the dome centre up or down from the thing it follows.")]
    public float verticalOffset = -0.6f;

    [Header("Events")]
    public UnityEvent onBroken = new UnityEvent();
    public UnityEvent onRestored = new UnityEvent();

    public float Health { get; private set; }
    public bool IsUp { get; private set; }
    public bool IsBroken { get; private set; }

    public float Health01
    {
        get { return maxHealth > 0f ? Mathf.Clamp01(Health / maxHealth) : 0f; }
    }

    public float BrokenSecondsLeft
    {
        get { return IsBroken ? Mathf.Max(0f, brokenUntil - Time.time) : 0f; }
    }

    private GameObject visual;
    private Renderer visualRenderer;
    private bool tintable;
    private float brokenUntil;
    private float lastHitTime = -100f;
    private float flash;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    void Awake()
    {
        Health = maxHealth;
        BuildVisual();
    }

    void OnEnable()
    {
        if (!All.Contains(this))
            All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
        IsUp = false;

        if (visual != null)
            visual.SetActive(false);
    }

    /// <summary>Call after changing maxHealth from code.</summary>
    public void ResetHealth()
    {
        Health = maxHealth;
    }

    /// <summary>Puts the shield up. Returns false if it is broken.</summary>
    public bool Raise()
    {
        if (IsBroken)
            return false;

        IsUp = true;

        if (visual != null)
            visual.SetActive(true);

        return true;
    }

    public void Lower()
    {
        IsUp = false;

        if (visual != null)
            visual.SetActive(false);
    }

    /// <summary>The dragon's fire calls this. Does nothing if the shield isn't up.</summary>
    public void TakeDamage(float amount)
    {
        if (!IsUp || amount <= 0f)
            return;

        Health -= amount;
        lastHitTime = Time.time;
        flash = 1f;

        if (Health <= 0f)
            Break();
    }

    /// <summary>
    /// Does the line from..to pass through the dome? distance is how far along it the dome is hit.
    /// Fire that starts inside the dome is not blocked.
    /// </summary>
    public bool Intercepts(Vector3 from, Vector3 to, out float distance)
    {
        distance = 0f;

        if (!IsUp)
            return false;

        Vector3 d = to - from;
        float length = d.magnitude;

        if (length < 0.0001f)
            return false;

        d /= length;

        Vector3 f = from - transform.position;
        float c = f.sqrMagnitude - radius * radius;

        if (c <= 0f)
            return false;

        float b = Vector3.Dot(f, d);
        float discriminant = b * b - c;

        if (discriminant < 0f)
            return false;

        float t = -b - Mathf.Sqrt(discriminant);

        if (t < 0f || t > length)
            return false;

        distance = t;
        return true;
    }

    void Break()
    {
        Health = 0f;
        IsBroken = true;
        brokenUntil = Time.time + brokenLockSeconds;
        Lower();

        if (onBroken != null)
            onBroken.Invoke();
    }

    void Update()
    {
        if (follow != null)
            transform.position = follow.position + Vector3.up * verticalOffset;

        if (IsBroken)
        {
            if (Time.time >= brokenUntil)
            {
                IsBroken = false;
                Health = maxHealth;

                if (onRestored != null)
                    onRestored.Invoke();
            }
        }
        else if (!IsUp && Health < maxHealth && Time.time - lastHitTime >= regenDelay)
        {
            Health = Mathf.Min(maxHealth, Health + regenPerSecond * Time.deltaTime);
        }

        if (IsUp)
            UpdateLook();
    }

    // ----------------------------------------------------------------- look

    void BuildVisual()
    {
        visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        visual.name = "Shield Dome";
        SpellFx.RemoveCollider(visual);
        visual.transform.SetParent(transform, false);

        visualRenderer = visual.GetComponent<Renderer>();

        Material material = shieldMaterial != null ? new Material(shieldMaterial) : SpellFx.MakeUnlit(color);

        if (material != null)
            visualRenderer.material = material;

        tintable = visualRenderer.material != null &&
                   (visualRenderer.material.HasProperty("_Color") || visualRenderer.material.HasProperty("_BaseColor"));

        visualRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        visualRenderer.receiveShadows = false;

        visual.SetActive(false);
    }

    void UpdateLook()
    {
        visual.transform.localScale = Vector3.one * radius * 2f;

        if (!tintable)
            return;

        flash = Mathf.MoveTowards(flash, 0f, 4f * Time.deltaTime);

        // Blue when healthy, shifting to red as it takes damage, with a flash on each hit and a gentle pulse.
        Color c = Color.Lerp(damagedColor, color, Health01);
        c.a = Mathf.Clamp01(c.a * (0.9f + 0.1f * Mathf.Sin(Time.time * 6f)) + flash * 0.3f);

        visualRenderer.material.color = c;
    }
}
