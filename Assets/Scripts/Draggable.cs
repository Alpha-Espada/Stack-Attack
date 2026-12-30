using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

[RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public class Draggable : MonoBehaviour
{
    [Header("Follow")]
    [Range(0f, 1f)] public float followStrength = 0.5f; // how much of the gap to close per physics step
    public float maxFollowSpeed = 25f;

    [Header("Rotation")]
    public float holdRotationSpeed = 270f;
    public float tapRotationAngle = 15f;
    public float tapThreshold = 0.15f;
    [Range(0f, 1f)] public float rotateStrength = 0.5f;
    public float maxAngularSpeed = 1080f;
    public bool IsDragging => isDragging;

    Camera cam;
    Rigidbody2D rb;
    Cup cup;
    float baseGravity;
    bool isDragging;
    Vector2 grabOffset;
    float targetAngle;
    float heldA, heldS;

    void Awake()
    {
        cam = Camera.main;
        rb = GetComponent<Rigidbody2D>();
        cup = GetComponent<Cup>();
        baseGravity = rb.gravityScale;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
    }

    void Update()
    {
        if (!isDragging) return;
        var kb = Keyboard.current;
        if (kb == null) return;

        targetAngle += RotationInput(kb.aKey, ref heldA, +1f); // A = counter-clockwise
        targetAngle += RotationInput(kb.sKey, ref heldS, -1f); // S = clockwise
    }

    // Tap: instant 15 degree step on press. Hold past the threshold: continuous rotation.
    float RotationInput(KeyControl key, ref float held, float dir)
    {
        if (key.wasPressedThisFrame) { held = 0f; return dir * tapRotationAngle; }
        if (!key.isPressed) return 0f;
        held += Time.deltaTime;
        return held > tapThreshold ? dir * holdRotationSpeed * Time.deltaTime : 0f;
    }

    void FixedUpdate()
    {
        if (!isDragging) return;
        if (!GameManager.InputEnabled) { Release(); return; } // buzzer: drop whatever is held
        float dt = Time.fixedDeltaTime;

        // Spring-like follow: still collides and pushes other cups naturally
        Vector2 target = MouseWorld() + grabOffset;
        Vector2 vel = (target - rb.position) * followStrength / dt;
        rb.linearVelocity = Vector2.ClampMagnitude(vel, maxFollowSpeed);

        // Rotate through physics toward the target angle
        float gap = Mathf.DeltaAngle(rb.rotation, targetAngle);
        rb.angularVelocity = Mathf.Clamp(gap * rotateStrength / dt, -maxAngularSpeed, maxAngularSpeed);
    }

    void OnMouseDown()
    {
        if (!GameManager.InputEnabled) return; // no grabbing during countdown or after the buzzer
        isDragging = true;
        grabOffset = rb.position - MouseWorld();
        targetAngle = rb.rotation;
        heldA = heldS = 0f;
        rb.gravityScale = 0f;
    }

    void OnMouseUp() => Release();

    void Release()
    {
        if (!isDragging) return;
        isDragging = false;
        if (cup != null) cup.NotifyDropped();
        rb.gravityScale = baseGravity;
        rb.angularVelocity = 0f; // drop the spin, keep the linear momentum
    }

    Vector2 MouseWorld()
    {
        if (Mouse.current == null) return rb.position;
        Vector3 p = Mouse.current.position.ReadValue();
        p.z = Mathf.Abs(cam.transform.position.z);
        return cam.ScreenToWorldPoint(p);
    }
}