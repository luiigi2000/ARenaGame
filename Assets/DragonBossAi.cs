using UnityEngine;
using UnityEngine.Events;

public class DragonBossAI : MonoBehaviour
{
    [Header("References")]
    public Animator animator;
    public Transform player;
    public Transform approachOrigin;
    public Transform headAim;
    public float headAimSpeed = 180f;
    public Vector3 headAimOffset = Vector3.zero;
    public ParticleSystem fireEffect;

    [Header("Flight")]
    public float flightHeight = 25f;
    public float flightSpeed = 12f;
    public float patrolDistance = 80f;
    public float patrolRadius = 30f;
    public float acceleration = 20f;
    public float turnSpeed = 120f;

    [Header("Attack")]
    public float approachDistance = 100f;
    public float swoopDistance = 45f;
    public float attackHeight = 12f;
    public float attackSpeed = 14f;
    public float attackCooldown = 8f;
    public float firstAttackDelay = 3f;
    public float fireAttackDuration = 3f;
    public float retreatDistance = 120f;
    public float fireAimTolerance = 15f;

    [Header("Animation")]
    public string fireTrigger = "BreatheFire";
    public string flyStateName = "";
    public string fireStateName = "";
    public string deathStateName = "";
    public float animationBlendSeconds = 0.25f;

    [Header("Fire Damage")]
    [Tooltip("Health that the fire damages. Leave empty to use (or create) a Damageable on the player.")]
    public Damageable team;
    public float fireDamagePerSecond = 15f;
    public float shieldDamagePerSecond = 45f;

    [Header("Events")]
    public UnityEvent onFireStart;
    public UnityEvent onFireEnd;

    [Header("Debug")]
    public bool showDebug = true;

    private enum DragonState
    {
        Patrol,
        Flank,
        Approach,
        Swoop,
        Attack,
        Retreat
    }

    // Navigation tuning
    private const float HoverArrivalDistance = 2.5f;
    private const float MaxDiveAngle = 35f;
    private const float MinPatrolLeg = 25f;
    private const float MaxLegSeconds = 25f;
    private const float MaxPitch = 55f;
    private const float StopDistance = 0.25f;
    private const float MinHeadingDistance = 0.5f;
    private const float ArriveBrakeFactor = 0.7f;
    private const float ArriveTurnFactor = 0.4f;
    private const float PitchTurnFactor = 0.5f;
    private const float FireReadyDistance = 5f;
    private const float LegTimeMargin = 1.5f;
    private const float MaxMouthReach = 80f;

    // Health and death
    private const float DragonMaxHealth = 200f;
    private const float TeamMaxHealth = 100f;
    private const float FallAcceleration = 25f;
    private const float GroundSearchRange = 2000f;

    private DragonState state = DragonState.Patrol;

    // Movement
    private Vector3 homePosition;
    private Vector3 targetPosition;
    private Vector3 velocity;
    private float heading;
    private float pitch;
    private float speedNow;

    // Approach direction (the side of the player the dragon attacks from)
    private Vector3 frontDir = Vector3.forward;
    private bool hasFrontDir;

    // Timers
    private float nextAttackTime;
    private float attackTimer;
    private float stateStartTime;
    private float legStartTime;
    private float legTimeLimit = MaxLegSeconds;

    // Fire
    private bool breathingFire;
    private bool fireBlocked;
    private float nextDamageLogTime;
    private float nextIdleFireLogTime;
    private ParticleSystem[] effects;
    private int fireTriggerHash;

    // Health and death
    private Damageable health;
    private bool dead;
    private float fallSpeed;
    private float groundY;

    private GUIStyle debugStyle;

    // ---------------------------------------------------------
    // LIFECYCLE
    // ---------------------------------------------------------

    void Start()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator != null)
        {
            animator.applyRootMotion = false;

            if (string.IsNullOrEmpty(flyStateName))
            {
                Debug.LogWarning(
                    "[Dragon] Fly State Name is empty, so the Animator's default state plays while flying. " +
                    "If that is your attack animation, enter the exact name of your flying state in Fly State Name.",
                    this
                );
            }
        }

        Rigidbody body = GetComponent<Rigidbody>();

        if (body != null && !body.isKinematic)
        {
            Debug.LogWarning(
                "[Dragon] Moves the transform directly. Set the Rigidbody to Is Kinematic or remove it.",
                this
            );
        }

        fireTriggerHash = Animator.StringToHash(fireTrigger);

        SetUpHealth();

        if (player == null)
        {
            Debug.LogError("[Dragon] Player is not assigned, so the dragon will not attack.", this);
        }
        else
        {
            EnsureTeamHealth();
            LogSetupProblems();

            if (showDebug && team != null)
            {
                Debug.Log(
                    "[Dragon] Fire will damage '" + team.label + "' on object '" +
                    team.gameObject.name + "' (Health " + team.Health +
                    ", fireDamagePerSecond " + fireDamagePerSecond + ").",
                    team
                );
            }
        }

        homePosition = transform.position;
        heading = transform.eulerAngles.y;
        nextAttackTime = Time.time + firstAttackDelay;

        effects = GetComponentsInChildren<ParticleSystem>(true);
        LogFireEffectReport();

        SetFire(false);
        PlayFlyAnimation();

        UpdateFrontDirection();
        PickNewPatrolTarget();
    }

    void OnDestroy()
    {
        if (health != null)
            health.onDied.RemoveListener(OnDied);
    }

    void Update()
    {
        if (dead)
        {
            Fall();
            return;
        }

        if (player == null)
            return;

        UpdateFrontDirection();

        switch (state)
        {
            case DragonState.Patrol:   UpdatePatrol();   break;
            case DragonState.Flank:    UpdateFlank();    break;
            case DragonState.Approach: UpdateApproach(); break;
            case DragonState.Swoop:    UpdateSwoop();    break;
            case DragonState.Attack:   UpdateAttack();   break;
            case DragonState.Retreat:  UpdateRetreat();  break;
        }

        WarnIfFireWithoutDamage();
    }

    // Catches the case where the fire effect is visibly playing but the dragon's
    // own fire attack (the only place damage is applied) never started.
    void WarnIfFireWithoutDamage()
    {
        if (!showDebug || breathingFire || Time.time < nextIdleFireLogTime)
            return;

        string emitting = EmittingEffectNames();

        if (emitting.Length == 0)
            return;

        nextIdleFireLogTime = Time.time + 2f;

        Debug.LogWarning(
            "[Dragon] Particle systems emitting while the dragon is NOT in its fire attack (state " +
            state + "): " + emitting + "\nNo damage is applied in this state. Something else is " +
            "playing them: check Play On Awake, animation events, or UnityEvents.",
            this
        );
    }

    string EmittingEffectNames()
    {
        string names = "";

        if (fireEffect != null && fireEffect.isEmitting)
            names += "'" + fireEffect.name + "' (Fire Effect slot) ";

        if (effects != null)
        {
            foreach (ParticleSystem ps in effects)
            {
                if (ps != null && ps != fireEffect && ps.isEmitting)
                    names += "'" + ps.name + "' ";
            }
        }

        return names;
    }

    // One-time startup report: which particle systems exist, and which one
    // the Fire Effect slot actually points at.
    void LogFireEffectReport()
    {
        if (!showDebug)
            return;

        bool slotIsChild =
            fireEffect == null || System.Array.IndexOf(effects, fireEffect) >= 0;

        string report =
            "[Dragon] Diagnostics v5. Fire Effect slot: " + FireEffectStatus() +
            (slotIsChild ? "" : " (NOT a child of the dragon)") +
            ". Particle systems under the dragon: " + effects.Length;

        foreach (ParticleSystem ps in effects)
        {
            report +=
                "\n  - " + ps.name +
                (ps == fireEffect ? " [Fire Effect slot]" : "") +
                ": playOnAwake=" + ps.main.playOnAwake +
                ", looping=" + ps.main.loop +
                ", emitting=" + ps.isEmitting;
        }

        Debug.Log(report, this);
    }

    string FireEffectStatus()
    {
        if (fireEffect == null)
            return "NOT ASSIGNED";

        // A prefab asset from the Project window has no scene, so Play() on it shows nothing.
        if (!fireEffect.gameObject.scene.IsValid())
            return "'" + fireEffect.name + "' is a PREFAB ASSET (drag the copy from the Hierarchy instead)";

        return "'" + fireEffect.name + "'" + (fireEffect.isEmitting ? " (emitting)" : " (stopped)");
    }

    string CurrentClipName()
    {
        if (animator == null)
            return "no Animator";

        AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);

        return clips.Length > 0 && clips[0].clip != null
            ? clips[0].clip.name
            : "none";
    }

    // ---------------------------------------------------------
    // STATES
    // ---------------------------------------------------------

    void SetState(DragonState newState)
    {
        if (showDebug && player != null)
        {
            Vector3 fromPlayer = transform.position - player.position;
            float flat = new Vector2(fromPlayer.x, fromPlayer.z).magnitude;

            Debug.Log(
                "[Dragon] " + state + " -> " + newState + ". Dragon is " +
                flat.ToString("0") + " m from the player (flat) and " +
                fromPlayer.y.ToString("0") + " m above, " +
                Vector3.Distance(transform.position, targetPosition).ToString("0") +
                " m from its current target.",
                this
            );
        }

        state = newState;
        stateStartTime = Time.time;

        // Long legs (such as flying in from far away) get more time than the default.
        float legDistance = Vector3.Distance(transform.position, targetPosition);

        legTimeLimit = Mathf.Max(
            MaxLegSeconds,
            LegTimeMargin * legDistance / Mathf.Max(flightSpeed, 1f)
        );
    }

    void UpdatePatrol()
    {
        MoveTowardsTarget(flightSpeed);

        bool reachedTarget =
            Vector3.Distance(transform.position, targetPosition) < FlyThroughRadius;

        if (reachedTarget || Time.time - legStartTime > MaxLegSeconds)
            PickNewPatrolTarget();

        if (Time.time >= nextAttackTime)
            BeginApproach();
    }

    void UpdateFlank()
    {
        MoveTowardsTarget(flightSpeed);

        if (Arrived(FlyThroughRadius))
            BeginApproachRun();
    }

    void UpdateApproach()
    {
        MoveTowardsTarget(flightSpeed);

        if (Arrived(FlyThroughRadius))
            BeginSwoop();
    }

    void UpdateSwoop()
    {
        MoveTowardsTarget(attackSpeed, true);
        AimHeadAtPlayer();

        if (Arrived(HoverArrivalDistance))
        {
            attackTimer = fireAttackDuration;
            SetState(DragonState.Attack);
        }
    }

    void UpdateAttack()
    {
        Steer(attackSpeed, true);
        FacePlayer();
        AimHeadAtPlayer();

        if (!breathingFire)
        {
            // Only breathe fire once the dragon has actually stopped at its hover point.
            if (AtHoverPoint() && AimAngleToPlayer() <= fireAimTolerance)
                StartFire();
            else if (Time.time - stateStartTime > legTimeLimit)
                BeginRetreat();

            return;
        }

        ApplyFireDamage(Time.deltaTime);

        attackTimer -= Time.deltaTime;

        if (attackTimer <= 0f)
            BeginRetreat();
    }

    void UpdateRetreat()
    {
        MoveTowardsTarget(flightSpeed);

        if (Arrived(FlyThroughRadius))
        {
            PickNewPatrolTarget();
            SetState(DragonState.Patrol);
        }
    }

    float FlyThroughRadius
    {
        get
        {
            return Mathf.Max(
                8f,
                1.3f * flightSpeed /
                (Mathf.Max(turnSpeed, 1f) * Mathf.Deg2Rad)
            );
        }
    }

    bool Arrived(float radius)
    {
        float distance = Vector3.Distance(transform.position, targetPosition);

        if (distance < radius)
            return true;

        if (Time.time - stateStartTime > legTimeLimit)
        {
            if (showDebug)
            {
                Debug.LogWarning(
                    "[Dragon] " + state + " timed out after " + legTimeLimit.ToString("0") +
                    " s and moved on while still " + distance.ToString("0") +
                    " m from its target.",
                    this
                );
            }

            return true;
        }

        return false;
    }

    // ---------------------------------------------------------
    // PATROL AND ATTACK ROUTE
    // ---------------------------------------------------------

    Vector3 ComputeFrontDirection()
    {
        Vector3 dir = approachOrigin != null
            ? approachOrigin.position - player.position
            : player.forward;

        dir.y = 0f;

        return dir.sqrMagnitude < 0.01f
            ? Vector3.forward
            : dir.normalized;
    }

    void UpdateFrontDirection()
    {
        if (player == null)
            return;

        // Without an approach origin, the direction is locked on the first frame.
        if (hasFrontDir && approachOrigin == null)
            return;

        frontDir = ComputeFrontDirection();
        hasFrontDir = true;
    }

    // How far the mouth sits ahead of the dragon's pivot. The hover point is pushed back by
    // this much so the mouth, not the pivot, ends up swoopDistance from the player.
    float MouthReach
    {
        get
        {
            if (fireEffect == null || !fireEffect.gameObject.scene.IsValid())
                return 0f;

            Vector3 local = transform.InverseTransformPoint(fireEffect.transform.position);

            return Mathf.Clamp(local.z * transform.lossyScale.z, 0f, MaxMouthReach);
        }
    }

    // True when the dragon is on the far side of the player from where it attacks, so a
    // straight flight to the front would pass over the player.
    bool IsBehindPlayer()
    {
        Vector3 offset = transform.position - player.position;
        offset.y = 0f;

        return Vector3.Dot(offset, frontDir) < 0f;
    }

    // A point out to the side of the player, on the side the dragon is already on.
    Vector3 FlankPoint()
    {
        Vector3 offset = transform.position - player.position;
        offset.y = 0f;

        Vector3 side = Vector3.Cross(Vector3.up, frontDir);

        if (Vector3.Dot(offset, side) < 0f)
            side = -side;

        float distance = Mathf.Max(approachDistance, swoopDistance + MouthReach);

        return player.position +
               side * distance +
               Vector3.up * flightHeight;
    }

    void BeginApproach()
    {
        if (IsBehindPlayer())
        {
            targetPosition = FlankPoint();
            SetState(DragonState.Flank);
            return;
        }

        BeginApproachRun();
    }

    void BeginApproachRun()
    {
        float diveRun =
            Mathf.Max(0f, flightHeight - attackHeight) /
            Mathf.Tan(MaxDiveAngle * Mathf.Deg2Rad);

        float startDistance = Mathf.Max(
            approachDistance,
            swoopDistance + MouthReach + diveRun
        );

        targetPosition =
            player.position +
            frontDir * startDistance +
            Vector3.up * flightHeight;

        SetState(DragonState.Approach);
    }

   void BeginSwoop()
{
    // Find the direction from the player toward the dragon.
    Vector3 approachDirection = transform.position - player.position;
    approachDirection.y = 0f;

    if (approachDirection.sqrMagnitude < 0.01f)
        approachDirection = -frontDir;

    approachDirection.Normalize();

    // Keep the dragon on its current side of the player.
    frontDir = approachDirection;

    // Set a stopping point in front of the player, away from their position.
    targetPosition = player.position
        + approachDirection * (swoopDistance + MouthReach)
        + Vector3.up * attackHeight;

    if (showDebug)
    {
        Debug.Log(
            "[Dragon] Swoop target: " + targetPosition
            + " | Distance from player: "
            + Vector3.Distance(targetPosition, player.position).ToString("0.0")
            + " m",
            this
        );
    }

    SetState(DragonState.Swoop);
}
    bool AtHoverPoint()
    {
        return Vector3.Distance(transform.position, targetPosition) < FireReadyDistance;
    }

    void BeginRetreat()
    {
        StopFire();

        Vector3 away = transform.position - player.position;
        away.y = 0f;

        away = away.sqrMagnitude < 0.01f
            ? frontDir
            : away.normalized;

        targetPosition =
            player.position +
            away * retreatDistance +
            Vector3.up * flightHeight;

        nextAttackTime = Time.time + attackCooldown;

        SetState(DragonState.Retreat);
    }

    void PickNewPatrolTarget()
    {
        Vector3 center = player != null
            ? player.position +
              frontDir * patrolDistance +
              Vector3.up * flightHeight
            : homePosition;

        for (int i = 0; i < 8; i++)
        {
            targetPosition = center + new Vector3(
                Random.Range(-patrolRadius, patrolRadius),
                0f,
                Random.Range(-patrolRadius, patrolRadius)
            );

            if ((targetPosition - transform.position).sqrMagnitude >
                MinPatrolLeg * MinPatrolLeg)
                break;
        }

        legStartTime = Time.time;
    }

    // ---------------------------------------------------------
    // HEALTH AND FIRE DAMAGE
    // ---------------------------------------------------------

    void SetUpHealth()
    {
        health = GetComponent<Damageable>();

        if (health == null)
        {
            health = gameObject.AddComponent<Damageable>();
            health.Configure(
                "Dragon",
                DragonMaxHealth,
                true,
                Damageable.BarPosition.TopCenter
            );
        }

        health.onDied.AddListener(OnDied);
    }

    // Finds the health the fire should damage: the one assigned in the
    // inspector, otherwise one on the player, otherwise a new one.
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
            team.Configure(
                "Team",
                TeamMaxHealth,
                false,
                Damageable.BarPosition.BottomLeft
            );
        }
    }

    // Where the fire leaves the dragon: the effect if assigned, otherwise the dragon itself.
    Vector3 FireOrigin
    {
        get
        {
            return fireEffect != null
                ? fireEffect.transform.position
                : transform.position;
        }
    }

    void ApplyFireDamage(float deltaTime)
    {
        EnsureTeamHealth();

        if (team == null)
            return;

        ForceFieldShield blocker = FindBlockingShield(FireOrigin, player.position);
        fireBlocked = blocker != null;

        float healthBefore = team.Health;

        if (fireBlocked)
            blocker.TakeDamage(shieldDamagePerSecond * deltaTime);
        else
            team.TakeDamage(fireDamagePerSecond * deltaTime);

        LogDamageTick(blocker, healthBefore);
    }

    // Once per second while breathing fire, says exactly where the damage went.
    void LogDamageTick(ForceFieldShield blocker, float healthBefore)
    {
        if (!showDebug || Time.time < nextDamageLogTime)
            return;

        nextDamageLogTime = Time.time + 1f;

        string target =
            "'" + team.label + "' on object '" + team.gameObject.name + "'";

        if (blocker != null)
        {
            Debug.Log(
                "[Dragon] Fire is hitting shield '" + blocker.name +
                "', so " + target + " takes no damage.",
                blocker
            );
        }
        else if (fireDamagePerSecond <= 0f)
        {
            Debug.LogWarning(
                "[Dragon] fireDamagePerSecond is " + fireDamagePerSecond +
                " on this component. Raise it in the Inspector.",
                this
            );
        }
        else if (Mathf.Approximately(team.Health, healthBefore))
        {
            Debug.LogWarning(
                "[Dragon] Called TakeDamage on " + target +
                " but its Health stayed at " + team.Health +
                ". Check Damageable.TakeDamage (invulnerable flag, minimum damage, team check).",
                team
            );
        }
        else
        {
            Debug.Log(
                "[Dragon] Fire hit " + target + ": Health " +
                healthBefore.ToString("0.0") + " -> " + team.Health.ToString("0.0"),
                team
            );
        }
    }

    // Returns the closest shield between the fire and the target, if any.
    ForceFieldShield FindBlockingShield(Vector3 from, Vector3 to)
    {
        ForceFieldShield nearest = null;
        float nearestDistance = float.MaxValue;

        for (int i = 0; i < ForceFieldShield.All.Count; i++)
        {
            ForceFieldShield shield = ForceFieldShield.All[i];
            float distance;

            if (shield != null &&
                shield.Intercepts(from, to, out distance) &&
                distance < nearestDistance)
            {
                nearest = shield;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    // ---------------------------------------------------------
    // DEATH
    // ---------------------------------------------------------

    void OnDied()
{
    if (dead) return;

    dead = true;
    velocity = Vector3.zero;
    speedNow = 0f;

    if (animator != null)
    {
        animator.CrossFadeInFixedTime(
            deathStateName,
            animationBlendSeconds
        );
    }
}

    void Fall()
    {
        fallSpeed += FallAcceleration * Time.deltaTime;

        Vector3 p = transform.position;
        p.y = Mathf.Max(groundY, p.y - fallSpeed * Time.deltaTime);
        transform.position = p;
    }

    float FindGroundY()
    {
        RaycastHit[] hits = Physics.RaycastAll(
            transform.position,
            Vector3.down,
            GroundSearchRange,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore
        );

        float bestDistance = float.MaxValue;
        float height = 0f;

        foreach (RaycastHit hit in hits)
        {
            // Ignore the dragon's own colliders.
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

        float reference = player != null
            ? player.position.y
            : homePosition.y;

        return reference - 1.5f;
    }

    // ---------------------------------------------------------
    // ANIMATION
    // ---------------------------------------------------------

    void PlayFlyAnimation()
    {
        if (animator != null && !string.IsNullOrEmpty(flyStateName))
        {
            animator.CrossFadeInFixedTime(
                flyStateName,
                animationBlendSeconds
            );
        }
    }

    void PlayFireAnimation()
    {
        if (animator == null)
            return;

        if (!string.IsNullOrEmpty(fireStateName))
        {
            animator.CrossFadeInFixedTime(
                fireStateName,
                animationBlendSeconds
            );
        }
        else
        {
            animator.SetTrigger(fireTriggerHash);
        }
    }

    // ---------------------------------------------------------
    // FIRE EFFECT
    // ---------------------------------------------------------

    void StartFire()
    {
        animator.CrossFadeInFixedTime("Fly Flame Attack", animationBlendSeconds);
        breathingFire = true;

        if (showDebug)
        {
            Debug.Log(
                "[Dragon] Starting fire attack. Aim angle " +
                AimAngleToPlayer().ToString("0") + " degrees, distance " +
                Vector3.Distance(transform.position, player.position).ToString("0") + " m.",
                this
            );
        }

        PlayFireAnimation();
        SetFire(true);

        onFireStart?.Invoke();
    }

    void StopFire()
    {
        if (!breathingFire)
            return;

        breathingFire = false;
        fireBlocked = false;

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

    // ---------------------------------------------------------
    // MOVEMENT
    // ---------------------------------------------------------

    void MoveTowardsTarget(float speed, bool arrive = false)
    {
        Steer(speed, arrive);

        Vector3 direction = velocity.sqrMagnitude > 1f
            ? velocity
            : targetPosition - transform.position;

        TurnTowards(direction);
    }

    void Steer(float speed, bool arrive)
    {
        Vector3 toTarget = targetPosition - transform.position;
        float distance = toTarget.magnitude;

        float desiredSpeed = arrive ? ArriveSpeed(speed, distance) : speed;

        if (distance > StopDistance)
            SteerHeadingAndPitch(toTarget);

        speedNow = Mathf.MoveTowards(
            speedNow,
            desiredSpeed,
            acceleration * Time.deltaTime
        );

        float yaw = heading * Mathf.Deg2Rad;
        float tilt = pitch * Mathf.Deg2Rad;

        velocity = new Vector3(
            Mathf.Sin(yaw) * Mathf.Cos(tilt),
            Mathf.Sin(tilt),
            Mathf.Cos(yaw) * Mathf.Cos(tilt)
        ) * speedNow;

        Vector3 movement = velocity * Time.deltaTime;

        // Prevent the dragon from stepping past its hover point.
        if (arrive && distance > 0f && movement.magnitude >= distance)
        {
            transform.position = targetPosition;
            speedNow = 0f;
            velocity = Vector3.zero;
            return;
        }

        transform.position += movement;
    }

    // Slows the dragon down as it nears a hover point.
    float ArriveSpeed(float maxSpeed, float distance)
    {
        if (distance < StopDistance)
            return 0f;

        float brakeSpeed = Mathf.Sqrt(
            2f * acceleration * ArriveBrakeFactor * distance
        );

        float turnLimitedSpeed =
            ArriveTurnFactor * turnSpeed * Mathf.Deg2Rad * distance;

        return Mathf.Min(maxSpeed, Mathf.Min(brakeSpeed, turnLimitedSpeed));
    }

    void SteerHeadingAndPitch(Vector3 toTarget)
    {
        float flatDistance = new Vector2(toTarget.x, toTarget.z).magnitude;

        if (flatDistance > MinHeadingDistance)
        {
            float desiredHeading =
                Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;

            heading = Mathf.MoveTowardsAngle(
                heading,
                desiredHeading,
                turnSpeed * Time.deltaTime
            );
        }

        float desiredPitch = Mathf.Clamp(
            Mathf.Atan2(toTarget.y, flatDistance) * Mathf.Rad2Deg,
            -MaxPitch,
            MaxPitch
        );

        pitch = Mathf.MoveTowards(
            pitch,
            desiredPitch,
            turnSpeed * PitchTurnFactor * Time.deltaTime
        );
    }

    // ---------------------------------------------------------
    // AIMING
    // ---------------------------------------------------------

    void AimHeadAtPlayer()
    {
        if (headAim == null || player == null)
            return;

        Vector3 direction = player.position - headAim.position;

        if (direction.sqrMagnitude < 0.001f)
            return;

        Quaternion targetRotation =
            Quaternion.LookRotation(direction.normalized, Vector3.up) *
            Quaternion.Euler(headAimOffset);

        headAim.rotation = Quaternion.RotateTowards(
            headAim.rotation,
            targetRotation,
            headAimSpeed * Time.deltaTime
        );
    }

    void FacePlayer()
    {
        if (player == null)
            return;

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
        return Vector3.Angle(
            transform.forward,
            player.position - transform.position
        );
    }

    // ---------------------------------------------------------
    // DEBUG
    // ---------------------------------------------------------

    void LogSetupProblems()
    {
        if (!showDebug || player == null)
            return;

        Debug.Log(
            "[Dragon] Player = '" + player.name +
            "' at " + player.position +
            ", dragon starts at " + transform.position +
            ", dragon scale " + transform.lossyScale +
            ", dragon parent = " +
            (transform.parent != null ? transform.parent.name : "none") +
            "\n[Dragon] flightHeight " + flightHeight +
            ", patrolDistance " + patrolDistance +
            ", approachDistance " + approachDistance +
            ", swoopDistance " + swoopDistance +
            ", attackHeight " + attackHeight +
            ", turnSpeed " + turnSpeed,
            this
        );

        if (player == transform || player.IsChildOf(transform))
        {
            Debug.LogWarning(
                "[Dragon] Player is the dragon itself or its child. Assign the actual player.",
                this
            );
        }

        if (transform.IsChildOf(player))
        {
            Debug.LogWarning("[Dragon] Unparent the dragon from the Player object.", this);
        }
        else if (transform.parent != null)
        {
            Debug.LogWarning(
                "[Dragon] Dragon has a parent. If that parent moves, the dragon may move too.",
                this
            );
        }

        Vector3 scale = transform.lossyScale;
        float biggestScale = Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));

        if (biggestScale > 4f)
        {
            Debug.LogWarning(
                "[Dragon] Dragon scale is " + biggestScale.ToString("0.#") +
                "x. Its apparent distance may be misleading.",
                this
            );
        }

        Camera cam = Camera.main;

        if (cam != null)
        {
            float gap = Vector3.Distance(cam.transform.position, player.position);

            if (gap > 3f)
            {
                Debug.LogWarning(
                    "[Dragon] Player target is " + gap.ToString("0.#") +
                    " m from the main camera. Check the assigned target.",
                    this
                );
            }
        }
    }

    void OnGUI()
    {
        if (!showDebug || !Application.isPlaying)
            return;

        if (debugStyle == null)
        {
            debugStyle = new GUIStyle(GUI.skin.label);
            debugStyle.fontSize = 20;
            debugStyle.normal.textColor = Color.yellow;
        }

        string debugText =
            "Dragon: " + state +
            (breathingFire ? " (fire)" : "") +
            "\nspeed " + speedNow.ToString("0.0") + " m/s";

        if (player != null)
        {
            Vector3 toPlayer = player.position - transform.position;
            float flat = new Vector2(toPlayer.x, toPlayer.z).magnitude;

            debugText +=
                "\n" + flat.ToString("0") + " m away, " +
                (-toPlayer.y).ToString("0") + " m above the player" +
                "\ntarget " +
                Vector3.Distance(transform.position, targetPosition).ToString("0") +
                " m away";
        }
        else
        {
            debugText += "\nno Player assigned";
        }

        if (team != null)
        {
            debugText +=
                "\n" + team.label + " HP " + team.Health.ToString("0") +
                (fireBlocked ? " (fire blocked by shield)" : "");
        }

        debugText +=
            "\nanimation: " + CurrentClipName() +
            "\nfire FX: " + FireEffectStatus() +
            "\nshields in scene: " + ForceFieldShield.All.Count;

        if (player != null)
            debugText += "\naim angle: " + AimAngleToPlayer().ToString("0") + " deg";

        GUI.Label(new Rect(20, 20, 1100, 400), debugText, debugStyle);
    }

    void OnDrawGizmos()
    {
        if (!showDebug || player == null)
            return;

        Vector3 front = hasFrontDir ? frontDir : ComputeFrontDirection();

        Vector3 hover =
            player.position +
            front * (swoopDistance + MouthReach) +
            Vector3.up * attackHeight;

        Vector3 patrol =
            player.position +
            front * patrolDistance +
            Vector3.up * flightHeight;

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

            // The line damage is checked along: cyan = reaches the player, magenta = blocked by a shield.
            if (breathingFire)
            {
                Gizmos.color = fireBlocked ? Color.magenta : Color.cyan;
                Gizmos.DrawLine(FireOrigin, player.position);
            }
        }
    }
}
