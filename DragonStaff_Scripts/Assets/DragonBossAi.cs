using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Dragon boss for the AR demo.
/// Circles in the sky out in front of the players (over the building), then flies in toward
/// them, breathes fire at them from a distance, and flies away again.
/// All distances are in meters and are relative to the target (the "player" transform).
/// </summary>
public class DragonBossAI : MonoBehaviour
{
    [Header("References")]
    public Animator animator;

    [Tooltip("What the dragon attacks. For a group of AR players, use an empty object at the " +
             "center of the group (or a shared anchor) rather than one person's headset.")]
    public Transform player;

    [Tooltip("Optional: the spot the dragon comes from (e.g. the building it flies over). " +
             "If empty, it uses the direction the player was facing when the game started.")]
    public Transform approachOrigin;

    [Tooltip("Optional: fire particle system, parented to the dragon's mouth and pointing along its forward axis.")]
    public ParticleSystem fireEffect;

    [Header("Flight")]
    [Tooltip("Cruising height above the player.")]
    public float flightHeight = 25f;
    public float flightSpeed = 12f;
    [Tooltip("How far out in front of the players the dragon circles while it waits.")]
    public float patrolDistance = 80f;
    [Tooltip("How far the dragon wanders around that circling point.")]
    public float patrolRadius = 30f;
    [Tooltip("How fast the dragon speeds up and slows down (m/s per second).")]
    public float acceleration = 20f;
    [Tooltip("Degrees per second the dragon can turn. Lower = wider, lazier turns.")]
    public float turnSpeed = 120f;

    [Header("Attack")]
    [Tooltip("How far out in front of the players the dragon starts its run.")]
    public float approachDistance = 100f;
    [Tooltip("Distance from the players where the dragon hovers and breathes fire. Bigger = further away.")]
    public float swoopDistance = 35f;
    [Tooltip("Height above the players while breathing fire. Smaller = less looking up.")]
    public float attackHeight = 9f;
    public float attackSpeed = 25f;
    public float attackCooldown = 8f;
    public float firstAttackDelay = 3f;
    public float fireAttackDuration = 3f;
    [Tooltip("How far away from the player the dragon flies while leaving.")]
    public float retreatDistance = 120f;
    [Tooltip("Fire only starts once the dragon is facing the player within this many degrees.")]
    public float fireAimTolerance = 15f;

    [Header("Animation")]
    [Tooltip("Animator trigger parameter that plays the fire / bite clip (used when Fire State Name is empty).")]
    public string fireTrigger = "BreatheFire";

    [Tooltip("Optional: exact name of the Animator state to play while flying, as shown in the Animator window. " +
             "If set, the script switches to it by name at the start and after each fire attack.")]
    public string flyStateName = "";

    [Tooltip("Optional: exact name of the Animator state to play while breathing fire. " +
             "If set, it is played by name instead of using the trigger.")]
    public string fireStateName = "";

    [Tooltip("Optional: exact name of the Animator state to play when the dragon dies (e.g. Die). " +
             "Empty = it just keeps its current animation while it falls.")]
    public string deathStateName = "";

    [Tooltip("Seconds to blend between the fly and fire animations.")]
    public float animationBlendSeconds = 0.25f;

    [Header("Fire damage")]
    [Tooltip("What takes the fire when no shield blocks it. Leave empty and a 'Team' health is added to the Player object.")]
    public Damageable team;

    [Tooltip("Damage per second to the team when the fire reaches it.")]
    public float fireDamagePerSecond = 15f;

    [Tooltip("Damage per second to a force field that blocks the fire. A shield with 100 health breaks in about 2 seconds of fire at 45.")]
    public float shieldDamagePerSecond = 45f;

    [Header("Events (hook up sound, haptics, damage, etc.)")]
    public UnityEvent onFireStart;
    public UnityEvent onFireEnd;

    [Header("Debug")]
    [Tooltip("Shows a text readout in the Game view and draws the route in the Scene view " +
             "(and in the Game view when Gizmos is switched on). Untick before building for the glasses.")]
    public bool showDebug = true;

    private enum DragonState
    {
        Patrol,
        Approach,
        Swoop,
        Attack,
        Retreat
    }

    private const float HoverArrivalDistance = 2.5f; // hover point (the dragon brakes into it)
    private const float MaxDiveAngle = 35f;          // steepest glide the approach is planned around, in degrees
    private const float MinPatrolLeg = 25f;          // new patrol points are at least this far away
    private const float MaxLegSeconds = 25f;         // safety net so a leg can never last forever
    private const float MaxPitch = 55f;              // steepest climb / dive angle in degrees

    private DragonState state = DragonState.Patrol;

    private Vector3 homePosition;
    private Vector3 targetPosition;
    private Vector3 velocity;
    private float heading;  // flight direction as a compass angle in degrees (0 = world +Z)
    private float pitch;    // flight angle in degrees (positive = climbing)
    private float speedNow;
    private Vector3 frontDir = Vector3.forward; // horizontal direction from the players toward where the dragon appears
    private bool hasFrontDir;
    private float nextAttackTime;
    private float attackTimer;
    private float stateStartTime;
    private float legStartTime;
    private bool breathingFire;
    private int fireTriggerHash;

    private Damageable health;
    private bool dead;
    private float fallSpeed;
    private float groundY;

    void Start()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator != null)
        {
            // This script moves the dragon. If the animation clips move it too ("root motion"),
            // the two fight each other and the dragon snaps and jerks around the sky.
            animator.applyRootMotion = false;
        }

        Rigidbody body = GetComponent<Rigidbody>();
        if (body != null && !body.isKinematic)
            Debug.LogWarning("DragonBossAI moves the transform directly. Set the Rigidbody to Is Kinematic or remove it.", this);

        fireTriggerHash = Animator.StringToHash(fireTrigger);

        // The dragon's health. Add a Damageable to it yourself to change the numbers, or one is created.
        health = GetComponent<Damageable>();

        if (health == null)
        {
            health = gameObject.AddComponent<Damageable>();
            health.Configure("Dragon", 200f, true, Damageable.BarPosition.TopCenter);
        }

        health.onDied.AddListener(OnDied);

        LogSetupProblems();

        homePosition = transform.position;
        heading = transform.eulerAngles.y;
        nextAttackTime = Time.time + firstAttackDelay;

        SetFire(false);
        PlayFlyAnimation();

        UpdateFrontDirection();
        PickNewPatrolTarget();
    }

    void Update()
    {
        if (dead)
        {
            Fall();
            return;
        }

        UpdateFrontDirection();

        if (player == null)
        {
            // No target: stop any attack in progress and just fly around.
            if (state != DragonState.Patrol)
            {
                StopFire();
                SetState(DragonState.Patrol);
                PickNewPatrolTarget();
            }

            Patrol();
            return;
        }

        switch (state)
        {
            case DragonState.Patrol:
                Patrol();

                if (Time.time >= nextAttackTime)
                    BeginApproach();
                break;

            case DragonState.Approach:
                // Fly in toward the players from far out in front.
                MoveTowardsTarget(flightSpeed);

                if (Arrived(FlyThroughRadius))
                    BeginSwoop();
                break;

            case DragonState.Swoop:
                // Glide down to the hover point in front of the players, braking into it.
                MoveTowardsTarget(attackSpeed, true);

                if (Arrived(HoverArrivalDistance))
                {
                    attackTimer = fireAttackDuration;
                    SetState(DragonState.Attack);
                }
                break;

            case DragonState.Attack:
                // Keep settling onto the hover point while turning to face the players.
                Steer(attackSpeed, true);
                FacePlayer();

                if (!breathingFire)
                {
                    // Wait until the dragon is actually looking at the players.
                    if (AimAngleToPlayer() <= fireAimTolerance)
                        StartFire();
                }
                else
                {
                    ApplyFireDamage(Time.deltaTime);

                    attackTimer -= Time.deltaTime;

                    if (attackTimer <= 0f)
                        BeginRetreat();
                }
                break;

            case DragonState.Retreat:
                MoveTowardsTarget(flightSpeed);

                if (Arrived(FlyThroughRadius))
                {
                    PickNewPatrolTarget();
                    SetState(DragonState.Patrol);
                }
                break;
        }
    }

    // ---------------------------------------------------------------- states

    void SetState(DragonState newState)
    {
        state = newState;
        stateStartTime = Time.time;
    }

    // Waypoints the dragon flies through count as reached inside this radius. It is wider than the
    // dragon's tightest turn, so a waypoint can never sit inside the turn and leave it circling.
    float FlyThroughRadius
    {
        get { return Mathf.Max(8f, 1.3f * flightSpeed / (Mathf.Max(turnSpeed, 1f) * Mathf.Deg2Rad)); }
    }

    bool Arrived(float radius)
    {
        if (Vector3.Distance(transform.position, targetPosition) < radius)
            return true;

        // Safety net: never get stuck in one leg.
        return Time.time - stateStartTime > MaxLegSeconds;
    }

    // Works out which way is "in front of the players" for the dragon's route.
    void UpdateFrontDirection()
    {
        if (player == null)
            return;

        // Without an approach origin, lock in the direction the player was facing at the start,
        // so turning a headset doesn't drag the dragon's route around.
        if (hasFrontDir && approachOrigin == null)
            return;

        Vector3 dir = approachOrigin != null
            ? approachOrigin.position - player.position
            : player.forward;

        dir.y = 0f;
        frontDir = dir.sqrMagnitude < 0.01f ? Vector3.forward : dir.normalized;
        hasFrontDir = true;
    }

    void Patrol()
    {
        MoveTowardsTarget(flightSpeed);

        bool reached = Vector3.Distance(transform.position, targetPosition) < FlyThroughRadius;

        if (reached || Time.time - legStartTime > MaxLegSeconds)
            PickNewPatrolTarget();
    }

    void BeginApproach()
    {
        // Start the run from far out in front of the players, at cruising height. The start is
        // pushed further out if needed so the glide down to the hover point is never steeper than
        // the dragon can fly: a too-steep dive makes it overshoot the hover point and circle.
        float diveRun = Mathf.Max(0f, flightHeight - attackHeight) / Mathf.Tan(MaxDiveAngle * Mathf.Deg2Rad);
        float startDistance = Mathf.Max(approachDistance, swoopDistance + diveRun);

        targetPosition =
            player.position
            + frontDir * startDistance
            + Vector3.up * flightHeight;

        SetState(DragonState.Approach);
    }

    void BeginSwoop()
    {
        // Hover point in front of the players and only a little above them, so the dragon
        // is visible in the glasses' narrow field of view without looking up at it.
        targetPosition =
            player.position
            + frontDir * swoopDistance
            + Vector3.up * attackHeight;

        SetState(DragonState.Swoop);
    }

    void BeginRetreat()
    {
        StopFire();

        // Fly back out the way it came, climbing back to cruising height.
        Vector3 away = transform.position - player.position;
        away.y = 0f;
        away = away.sqrMagnitude < 0.01f ? frontDir : away.normalized;

        targetPosition =
            player.position
            + away * retreatDistance
            + Vector3.up * flightHeight;

        nextAttackTime = Time.time + attackCooldown;
        SetState(DragonState.Retreat);
    }

    void PickNewPatrolTarget()
    {
        // Circle out in front of the players (not overhead). Height is relative to the player,
        // or to where the dragon started if there is no player.
        Vector3 center = player != null
            ? player.position + frontDir * patrolDistance + Vector3.up * flightHeight
            : homePosition;

        // Avoid points right next to the dragon: they'd force a tight U-turn.
        for (int i = 0; i < 8; i++)
        {
            targetPosition = center + new Vector3(
                Random.Range(-patrolRadius, patrolRadius),
                0f,
                Random.Range(-patrolRadius, patrolRadius)
            );

            if ((targetPosition - transform.position).sqrMagnitude > MinPatrolLeg * MinPatrolLeg)
                break;
        }

        legStartTime = Time.time;
    }

    // ---------------------------------------------------------- fire damage

    // While the dragon breathes fire, the fire travels from its mouth to the team. A force field
    // in the way soaks it up (and wears down); otherwise the team takes the damage.
    void ApplyFireDamage(float deltaTime)
    {
        Vector3 from = fireEffect != null ? fireEffect.transform.position : transform.position;
        Vector3 to = player.position;

        ForceFieldShield blocker = null;
        float blockDistance = float.MaxValue;

        for (int i = 0; i < ForceFieldShield.All.Count; i++)
        {
            ForceFieldShield shield = ForceFieldShield.All[i];
            float distance;

            if (shield != null && shield.Intercepts(from, to, out distance) && distance < blockDistance)
            {
                blocker = shield;
                blockDistance = distance;
            }
        }

        if (blocker != null)
        {
            blocker.TakeDamage(shieldDamagePerSecond * deltaTime);
            return;
        }

        EnsureTeamHealth();

        if (team != null)
            team.TakeDamage(fireDamagePerSecond * deltaTime);
    }

    void EnsureTeamHealth()
    {
        if (team != null || player == null)
            return;

        team = player.GetComponentInParent<Damageable>();

        if (team == health)
            team = null;

        if (team == null)
        {
            team = player.gameObject.AddComponent<Damageable>();
            team.Configure("Team", 100f, false, Damageable.BarPosition.BottomLeft);
        }
    }

    // ----------------------------------------------------------------- death

    void OnDied()
    {
        dead = true;
        StopFire();
        SetFire(false);

        if (animator != null && !string.IsNullOrEmpty(deathStateName))
            animator.CrossFadeInFixedTime(deathStateName, animationBlendSeconds);

        fallSpeed = 0f;
        groundY = FindGroundY();
    }

    // The dead dragon drops out of the sky and stops on the ground.
    void Fall()
    {
        fallSpeed += 25f * Time.deltaTime;

        Vector3 p = transform.position;
        p.y = Mathf.Max(groundY, p.y - fallSpeed * Time.deltaTime);
        transform.position = p;
    }

    float FindGroundY()
    {
        RaycastHit[] hits = Physics.RaycastAll(transform.position, Vector3.down, 2000f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float bestDistance = float.MaxValue;
        float height = 0f;

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider.transform.IsChildOf(transform))
                continue;

            if (hit.distance < bestDistance)
            {
                bestDistance = hit.distance;
                height = hit.point.y;
            }
        }

        if (bestDistance < float.MaxValue)
            return height;

        // No ground collider: land about where the players' feet are.
        float reference = player != null ? player.position.y : homePosition.y;
        return reference - 1.5f;
    }

    // ------------------------------------------------------------- animation

    void PlayFlyAnimation()
    {
        if (animator != null && !string.IsNullOrEmpty(flyStateName))
            animator.CrossFadeInFixedTime(flyStateName, animationBlendSeconds);
    }

    void PlayFireAnimation()
    {
        if (animator == null)
            return;

        if (!string.IsNullOrEmpty(fireStateName))
            animator.CrossFadeInFixedTime(fireStateName, animationBlendSeconds);
        else
            animator.SetTrigger(fireTriggerHash);
    }

    // ------------------------------------------------------------------ fire

    void StartFire()
    {
        breathingFire = true;

        PlayFireAnimation();
        SetFire(true);
        onFireStart?.Invoke();
    }

    void StopFire()
    {
        if (!breathingFire)
            return;

        breathingFire = false;
        SetFire(false);
        PlayFlyAnimation();
        onFireEnd?.Invoke();
    }

    void SetFire(bool on)
    {
        if (fireEffect == null)
            return;

        if (on)
            fireEffect.Play();
        else
            fireEffect.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    // -------------------------------------------------------------- movement

    // Fly toward the target and face the way we're actually moving.
    void MoveTowardsTarget(float speed, bool arrive = false)
    {
        Steer(speed, arrive);

        // Face the direction of travel (or the target while still almost at rest).
        Vector3 heading = velocity.sqrMagnitude > 1f
            ? velocity
            : targetPosition - transform.position;

        TurnTowards(heading);
    }

    // Flies toward the target the way a bird would: it turns flat (left / right) at a limited
    // rate, climbs and dives at a limited angle, and speeds up or slows down gradually. This
    // gives smooth arcs and never a loop-the-loop. With arrive = true it slows down to stop
    // at the target instead of flying through it.
    void Steer(float speed, bool arrive)
    {
        Vector3 toTarget = targetPosition - transform.position;
        float distance = toTarget.magnitude;

        float desiredSpeed = speed;
        if (arrive)
        {
            // Brake early enough to stop in time, and never fly faster than the dragon can turn
            // in toward the target (turning radius at most 40% of the distance). Without the second
            // limit it can arrive going sideways, be unable to turn in, and orbit the hover point.
            float brakeSpeed = Mathf.Sqrt(2f * acceleration * 0.7f * distance);
            float turnLimitedSpeed = 0.4f * turnSpeed * Mathf.Deg2Rad * distance;

            desiredSpeed = distance < 0.25f
                ? 0f
                : Mathf.Min(speed, Mathf.Min(brakeSpeed, turnLimitedSpeed));
        }

        if (distance > 0.25f)
        {
            float flatDistance = new Vector2(toTarget.x, toTarget.z).magnitude;

            // Turn left / right toward the target (held steady when it's almost straight above or below).
            if (flatDistance > 0.5f)
            {
                float desiredHeading = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
                heading = Mathf.MoveTowardsAngle(heading, desiredHeading, turnSpeed * Time.deltaTime);
            }

            // Climb or dive toward it, at a gentler rate than turning.
            float desiredPitch = Mathf.Clamp(Mathf.Atan2(toTarget.y, flatDistance) * Mathf.Rad2Deg, -MaxPitch, MaxPitch);
            pitch = Mathf.MoveTowards(pitch, desiredPitch, turnSpeed * 0.5f * Time.deltaTime);
        }

        speedNow = Mathf.MoveTowards(speedNow, desiredSpeed, acceleration * Time.deltaTime);

        float yaw = heading * Mathf.Deg2Rad;
        float tilt = pitch * Mathf.Deg2Rad;

        velocity = new Vector3(
            Mathf.Sin(yaw) * Mathf.Cos(tilt),
            Mathf.Sin(tilt),
            Mathf.Cos(yaw) * Mathf.Cos(tilt)
        ) * speedNow;

        transform.position += velocity * Time.deltaTime;
    }

    void FacePlayer()
    {
        TurnTowards(player.position - transform.position);
    }

    void TurnTowards(Vector3 direction)
    {
        if (direction.sqrMagnitude < 0.01f)
            return;

        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            Quaternion.LookRotation(direction),
            turnSpeed * Time.deltaTime
        );
    }

    float AimAngleToPlayer()
    {
        return Vector3.Angle(transform.forward, player.position - transform.position);
    }

    // ----------------------------------------------------------------- debug

    // Prints the values the dragon is really using and warns about setups that put it on top of you.
    void LogSetupProblems()
    {
        if (!showDebug)
            return;

        if (player == null)
        {
            Debug.LogWarning("[Dragon] Player is not assigned, so the dragon just wanders and never attacks.", this);
            return;
        }

        Debug.Log("[Dragon] Player = '" + player.name + "' at " + player.position +
                  ", dragon starts at " + transform.position +
                  ", dragon scale " + transform.lossyScale +
                  ", dragon parent = " + (transform.parent != null ? transform.parent.name : "none") +
                  "\n[Dragon] Values in use: flightHeight " + flightHeight +
                  ", patrolDistance " + patrolDistance +
                  ", approachDistance " + approachDistance +
                  ", swoopDistance " + swoopDistance +
                  ", attackHeight " + attackHeight +
                  ", turnSpeed " + turnSpeed, this);

        if (player == transform || player.IsChildOf(transform))
            Debug.LogWarning("[Dragon] Player is the dragon itself (or part of it). The target moves with the dragon, so it can never settle. Assign the players' object instead.", this);

        if (transform.IsChildOf(player))
            Debug.LogWarning("[Dragon] The dragon is a child of the Player object, so it is carried around with the player. Unparent the dragon.", this);

        if (transform.parent != null && !transform.IsChildOf(player))
            Debug.LogWarning("[Dragon] The dragon has a parent ('" + transform.parent.name + "'). If that object moves, scales or rotates, the dragon is dragged with it. Unparent it unless that's intended.", this);

        float biggest = Mathf.Max(transform.lossyScale.x, Mathf.Max(transform.lossyScale.y, transform.lossyScale.z));
        if (biggest > 4f)
            Debug.LogWarning("[Dragon] The dragon is scaled " + biggest.ToString("0.#") + "x, so it looks much closer than its real distance. Shrink it or push the distances out.", this);

        Camera cam = Camera.main;
        if (cam != null)
        {
            float gap = Vector3.Distance(cam.transform.position, player.position);
            if (gap > 3f)
                Debug.LogWarning("[Dragon] The Player object is " + gap.ToString("0.#") + " m from the main camera, so the dragon attacks that spot, not where the camera is. Move it to the camera or assign the camera.", this);
        }
    }

    GUIStyle debugStyle;

    void OnGUI()
    {
        if (!showDebug || !Application.isPlaying)
            return;

        if (debugStyle == null)
        {
            debugStyle = new GUIStyle(GUI.skin.label);
            debugStyle.fontSize = 26;
            debugStyle.normal.textColor = Color.yellow;
        }

        string text = "Dragon: " + state + (breathingFire ? " (fire)" : "") +
                      "\nspeed " + speedNow.ToString("0.0") + " m/s";

        if (player != null)
        {
            Vector3 toPlayer = player.position - transform.position;
            float flat = new Vector2(toPlayer.x, toPlayer.z).magnitude;

            text += "\n" + flat.ToString("0") + " m away, " +
                    (-toPlayer.y).ToString("0") + " m above the player" +
                    "\ntarget " + Vector3.Distance(transform.position, targetPosition).ToString("0") + " m away";
        }
        else
        {
            text += "\nno Player assigned";
        }

        GUI.Label(new Rect(20, 20, 900, 200), text, debugStyle);
    }

    void OnDrawGizmos()
    {
        if (!showDebug || player == null)
            return;

        Vector3 front = frontDir;
        if (!hasFrontDir)
        {
            Vector3 dir = approachOrigin != null ? approachOrigin.position - player.position : player.forward;
            dir.y = 0f;
            front = dir.sqrMagnitude < 0.01f ? Vector3.forward : dir.normalized;
        }

        // The spot the dragon attacks (white), where it hovers to breathe fire (red), and its patrol area (green).
        Vector3 hover = player.position + front * swoopDistance + Vector3.up * attackHeight;
        Vector3 patrol = player.position + front * patrolDistance + Vector3.up * flightHeight;

        Gizmos.color = Color.white;
        Gizmos.DrawWireSphere(player.position, 1f);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(hover, 2f);
        Gizmos.DrawLine(player.position, hover);

        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(patrol, patrolRadius);

        if (Application.isPlaying)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(transform.position, targetPosition);
            Gizmos.DrawWireSphere(targetPosition, 1.5f);
        }
    }
}
