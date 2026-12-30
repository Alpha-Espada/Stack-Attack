using System.Collections.Generic;
using UnityEngine;

// All the juice in one place: sounds, screen shake and wind streaks.
// Clips left empty are loaded from Assets/Resources/Audio by name, so it works with no setup.
public class Feedback : MonoBehaviour
{
    [Header("References")]
    public PyramidManager pyramid;
    [Tooltip("Left empty = Camera.main")]
    public Transform cameraToShake;

    [Header("Sounds (auto-loaded from Resources/Audio if empty)")]
    public AudioClip clack;     // cup hits something
    public AudioClip slot;      // cup turns green
    public AudioClip chime;     // row complete
    public AudioClip bonus;     // speed bonus
    public AudioClip whoosh;    // wind clear
    public AudioClip tick;      // clock
    public AudioClip beep;      // countdown 3, 2, 1
    public AudioClip go;        // GO!
    public AudioClip buzzer;    // 0.0

    [Header("Volume")]
    [Range(0f, 1f)] public float masterVolume = 0.8f;
    [Range(0f, 1f)] public float tickVolume = 0.35f;

    [Header("Clacks")]
    public float minClackSpeed = 1f;      // softer bumps make no sound
    public float loudClackSpeed = 8f;     // impacts this hard play at full volume
    public float clackCooldown = 0.04f;   // cup-on-cup hits report twice; this merges them

    [Header("Screen shake")]
    public float hardDropSpeed = 7f;      // impacts above this shake the screen
    public float shakeAmount = 0.12f;     // world units
    public float shakeTime = 0.15f;

    [Header("Wind streaks")]
    public Material trailMaterial;        // left empty = plain white sprite material
    public Color trailColor = new Color(1f, 1f, 1f, 0.6f);
    public float trailTime = 0.25f;
    public float trailWidth = 0.35f;

    const int voices = 10;
    readonly List<AudioSource> sources = new List<AudioSource>();
    int nextSource;

    float lastClack = -1f;
    float shakeTimer;
    Vector3 cameraBase;

    GameManager.State lastState;
    int lastCountdown = -1;
    float tickTimer;

    void Awake()
    {
        clack  = clack  ? clack  : Load("clack");
        slot   = slot   ? slot   : Load("slot");
        chime  = chime  ? chime  : Load("chime");
        bonus  = bonus  ? bonus  : Load("bonus");
        whoosh = whoosh ? whoosh : Load("whoosh");
        tick   = tick   ? tick   : Load("tick");
        beep   = beep   ? beep   : Load("beep");
        go     = go     ? go     : Load("go");
        buzzer = buzzer ? buzzer : Load("buzzer");

        for (int i = 0; i < voices; i++)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            sources.Add(s);
        }

        if (cameraToShake == null && Camera.main != null) cameraToShake = Camera.main.transform;
        if (cameraToShake != null) cameraBase = cameraToShake.localPosition;
    }

    static AudioClip Load(string name) => Resources.Load<AudioClip>("Audio/" + name);

    void OnEnable()
    {
        Cup.OnImpact += HandleImpact;
        if (pyramid != null)
        {
            pyramid.OnCupCounted += HandleCupCounted;
            pyramid.OnRowComplete += HandleRowComplete;
            pyramid.OnSpeedBonus += HandleSpeedBonus;
            pyramid.OnPyramidComplete += HandlePyramidComplete;
        }
    }

    void OnDisable()
    {
        Cup.OnImpact -= HandleImpact;   // static event: must unsubscribe or a restart leaks it
        if (pyramid != null)
        {
            pyramid.OnCupCounted -= HandleCupCounted;
            pyramid.OnRowComplete -= HandleRowComplete;
            pyramid.OnSpeedBonus -= HandleSpeedBonus;
            pyramid.OnPyramidComplete -= HandlePyramidComplete;
        }
    }

    void Start()
    {
        if (GameManager.Instance != null) lastState = GameManager.Instance.CurrentState;
    }

    // ---------- Playback ----------

    void Play(AudioClip clip, float volume = 1f, float pitch = 1f)
    {
        if (clip == null) return;
        var s = sources[nextSource];
        nextSource = (nextSource + 1) % sources.Count;
        s.pitch = pitch;
        s.PlayOneShot(clip, volume * masterVolume);
    }

    // ---------- Game events ----------

    void HandleImpact(Cup cup, float speed)
    {
        if (speed < minClackSpeed || Time.time - lastClack < clackCooldown) return;
        lastClack = Time.time;

        float loud = Mathf.InverseLerp(minClackSpeed, loudClackSpeed, speed);
        Play(clack, Mathf.Lerp(0.25f, 1f, loud), Random.Range(0.85f, 1.2f));

        if (speed >= hardDropSpeed) Shake();
    }

    void HandleCupCounted(Cup cup) => Play(slot, 0.6f, Random.Range(0.95f, 1.05f));

    // Each row up plays a higher chime
    void HandleRowComplete(int row) => Play(chime, 0.8f, 1f + row * 0.25f);

    // Bigger bonus = higher pitch
    void HandleSpeedBonus(Cup cup, int amount, string label) =>
        Play(bonus, 0.7f, Mathf.Lerp(0.9f, 1.5f, Mathf.InverseLerp(25f, 200f, amount)));

    void HandlePyramidComplete()
    {
        Play(whoosh, 1f);
        foreach (var c in pyramid.pyramid) // still filled while this event runs
            if (c != null) AddTrail(c.gameObject);
    }

    void AddTrail(GameObject cup)
    {
        var t = cup.AddComponent<TrailRenderer>();
        t.time = trailTime;
        t.startWidth = trailWidth;
        t.endWidth = 0f;
        t.minVertexDistance = 0.05f;
        if (trailMaterial == null) trailMaterial = new Material(Shader.Find("Sprites/Default"));
        t.material = trailMaterial;
        var end = trailColor; end.a = 0f;
        t.startColor = trailColor;
        t.endColor = end;
    }

    // ---------- Clock sounds ----------

    void Update()
    {
        UpdateShake();

        var gm = GameManager.Instance;
        if (gm == null || gm.IsPaused) return;
        var state = gm.CurrentState;

        if (state != lastState)
        {
            if (state == GameManager.State.Playing) { Play(go); tickTimer = 1f; }
            if (state == GameManager.State.Buzzer) Play(buzzer);
            lastState = state;
        }

        if (state == GameManager.State.Countdown)
        {
            int n = Mathf.CeilToInt(gm.CountdownLeft);
            if (n != lastCountdown && n > 0) Play(beep);
            lastCountdown = n;
        }

        // Tick every second, twice a second (and higher) in the last few seconds
        if (state == GameManager.State.Playing)
        {
            bool hurry = gm.TimeLeft <= gm.warningAt;
            tickTimer -= Time.deltaTime;
            if (tickTimer <= 0f)
            {
                Play(tick, tickVolume, hurry ? 1.3f : 1f);
                tickTimer += hurry ? 0.5f : 1f;
            }
        }
    }

    // ---------- Screen shake ----------

    void Shake() => shakeTimer = shakeTime;

    void UpdateShake()
    {
        if (cameraToShake == null) return;
        if (shakeTimer > 0f)
        {
            shakeTimer -= Time.unscaledDeltaTime;
            float strength = shakeAmount * Mathf.Clamp01(shakeTimer / shakeTime);
            cameraToShake.localPosition = cameraBase + (Vector3)(Random.insideUnitCircle * strength);
        }
        else cameraToShake.localPosition = cameraBase;
    }
}
