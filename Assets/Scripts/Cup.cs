using System;
using System.Collections.Generic;
using UnityEngine;

// Tracks the state the pyramid validation needs: held, upright, settled.
[RequireComponent(typeof(Rigidbody2D))]
public class Cup : MonoBehaviour
{
    public static readonly List<Cup> All = new List<Cup>();

    // Any cup hit anything: (cup, impact speed). Feedback plays clacks and shakes the screen from this.
    public static event Action<Cup, float> OnImpact;

    [Tooltip("The solid U-shaped physics collider (NOT the grab trigger). Auto-found if left empty.")]
    public Collider2D body;

    [Tooltip("Z rotation at which the cup stands upright (wide end down).")]
    public float uprightAngle = 180f;

    [Header("Settled check")]
    public float settleSpeed = 0.3f;      // max linear speed to count as still
    public float settleAngular = 15f;     // max angular speed (deg/s) to count as still
    public float settleTime = 0.3f;       // how long it must stay still
    public float jitterGrace = 0.1f;      // brief physics jitter shorter than this doesn't reset the timer

    Rigidbody2D rb;
    Draggable drag;
    float stillTime;
    float restlessTime;

    public Collider2D Body => body;

    // Speed bonus: set the first time this cup counts in the pyramid.
    // If it gets knocked out and put back, it keeps that bonus but never earns a new one.
    public bool HasBeenPlaced { get; set; }
    public int SpeedBonus { get; set; }

    // How many times the player has let go of this cup, and when they first did.
    // Only a cup that counts straight off its FIRST drop can earn a speed bonus.
    public int DropCount { get; private set; }
    public float FirstDropTime { get; private set; } = -1f;

    public void NotifyDropped()
    {
        DropCount++;
        if (DropCount == 1) FirstDropTime = Time.time;
    }
    public bool IsHeld => drag != null && drag.IsDragging;
    public bool IsSettled => stillTime >= settleTime;
    // Upright = Z rotation within tolerance of uprightAngle.
    // The Cup prefab stands wide-end-down at Z = 180, so that's the default.
    public bool IsUpright(float tolerance) =>
        Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.z, uprightAngle)) <= tolerance;

    void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        drag = GetComponent<Draggable>();

        if (body == null)
        {
            foreach (var c in GetComponents<Collider2D>())
                if (!c.isTrigger) { body = c; break; }
        }
    }

    // ---- Green tint when this cup counts toward the pyramid ----
    Renderer rend;
    MaterialPropertyBlock mpb;
    Color baseColor = Color.white;
    bool counted;

    void Start()
    {
        rend = GetComponentInChildren<Renderer>();
        mpb = new MaterialPropertyBlock();
        if (rend != null && rend.sharedMaterial != null)
        {
            var m = rend.sharedMaterial;
            if (m.HasProperty("_BaseColor")) baseColor = m.GetColor("_BaseColor");
            else if (m.HasProperty("_Color")) baseColor = m.GetColor("_Color");
        }
    }

    public void SetCounted(bool on, Color highlight, float blend)
    {
        if (on == counted || rend == null) return;
        counted = on;
        Color c = on ? Color.Lerp(baseColor, highlight, blend) : baseColor;
        rend.GetPropertyBlock(mpb);
        mpb.SetColor("_BaseColor", c);
        mpb.SetColor("_Color", c);
        rend.SetPropertyBlock(mpb);
    }

    // Wind clear: fling the cup away and remove it from play
    public void BlowAway(Vector2 velocity, float spin, float lifetime)
    {
        if (drag != null) drag.enabled = false;
        foreach (var c in GetComponents<Collider2D>()) c.enabled = false; // pass through everything, can't be clicked
        rb.gravityScale = 0.3f;
        rb.linearVelocity = velocity;
        rb.angularVelocity = spin;
        SetCounted(false, Color.white, 0f);
        enabled = false;                 // OnDisable removes it from Cup.All, so it never scores again
        Destroy(gameObject, lifetime);
    }

    void OnCollisionEnter2D(Collision2D collision) =>
        OnImpact?.Invoke(this, collision.relativeVelocity.magnitude);

    void OnEnable()  => All.Add(this);
    void OnDisable() => All.Remove(this);

    void FixedUpdate()
    {
        bool calm = !IsHeld
                    && rb.linearVelocity.sqrMagnitude < settleSpeed * settleSpeed
                    && Mathf.Abs(rb.angularVelocity) < settleAngular;

        if (calm)
        {
            stillTime += Time.fixedDeltaTime;
            restlessTime = 0f;
        }
        else
        {
            restlessTime += Time.fixedDeltaTime;
            if (IsHeld || restlessTime > jitterGrace) stillTime = 0f;
        }
    }
}
