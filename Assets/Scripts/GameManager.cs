using System.Collections.Generic;
using TMPro;
using UnityEngine.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Runs one round: 3-2-1 countdown -> 20s of play -> buzzer -> results. Space restarts.
public class GameManager : MonoBehaviour
{
    public enum State { Countdown, Playing, Buzzer, Results }

    public static GameManager Instance { get; private set; }

    // Cups can only be grabbed while playing (true if there's no GameManager, so test scenes still work)
    public static bool InputEnabled => Instance == null || (Instance.CurrentState == State.Playing && !Instance.IsPaused);

    [Header("References")]
    public PyramidManager pyramid;
    public TMP_Text timerText;    // top center
    public TMP_Text scoreText;    // top left
    public TMP_Text centerText;   // countdown, "TIME!" and results

    [Header("Timing")]
    public float countdownTime = 3f;
    public float roundTime = 20f;
    public float buzzerSettleTime = 0.5f;   // physics keeps running this long after 0.0 before banking
    public float goDisplayTime = 0.5f;

    [Header("Timer warning")]
    public float warningAt = 5f;
    public Color timerColor = Color.white;
    public Color warningColor = Color.red;

    [Header("Pause / restart buttons")]
    public Image pauseButtonIcon;   // the Image on the pause button, swapped between the two sprites
    public Sprite pauseSprite;
    public Sprite playSprite;

    public State CurrentState { get; private set; }
    public bool IsPaused { get; private set; }
    string textBeforePause = "";

    float timeLeft;
    float stateTimer;
    int totalScore;
    int pyramidsCleared;
    static int bestScore; // survives restarts for this play session

    [Header("Wind clear")]
    public Vector2 windVelocityMin = new Vector2(14f, 4f);
    public Vector2 windVelocityMax = new Vector2(20f, 9f);
    public float windSpinMax = 720f;       // degrees per second, random direction
    public float blownCupLifetime = 2f;    // seconds before a blown cup is deleted

    [Header("Score pop-up")]
    public TMP_Text popupText;             // e.g. "+599", floats up and fades
    public float popupDuration = 0.9f;
    public float popupRise = 120f;         // pixels

    float popupTimer;
    Vector3 popupStart;

    void Awake() => Instance = this;
    void OnDestroy() { if (Instance == this) Instance = null; Time.timeScale = 1f; }

    void Start()
    {
        if (popupText != null) popupText.text = "";

        if (pyramid != null) pyramid.OnPyramidComplete += HandlePyramidComplete;

        CurrentState = State.Countdown;
        stateTimer = countdownTime;
        timeLeft = roundTime;
        UpdateHud();
    }

    void Update()
    {
        // Keyboard shortcut: P or Escape pauses
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.pKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame) TogglePause();
        }
        if (IsPaused) return;

        switch (CurrentState)
        {
            case State.Countdown:
                stateTimer -= Time.deltaTime;
                centerText.text = Mathf.CeilToInt(stateTimer).ToString();
                if (stateTimer <= 0f)
                {
                    CurrentState = State.Playing;
                    stateTimer = goDisplayTime;
                    centerText.text = "GO!";
                }
                break;

            case State.Playing:
                timeLeft -= Time.deltaTime;

                // Hide "GO!" after a moment
                if (stateTimer > 0f)
                {
                    stateTimer -= Time.deltaTime;
                    if (stateTimer <= 0f) centerText.text = "";
                }

                if (timeLeft <= 0f)
                {
                    timeLeft = 0f;
                    CurrentState = State.Buzzer;          // Draggable drops anything held
                    stateTimer = buzzerSettleTime;
                    centerText.text = "TIME!";
                }
                break;

            case State.Buzzer:
                stateTimer -= Time.deltaTime;
                if (stateTimer <= 0f) EndRound();
                break;

            case State.Results:
                if (kb != null && kb.spaceKey.wasPressedThisFrame) Restart();
                break;
        }

        AnimatePopup();
        UpdateHud();
    }

    void AnimatePopup()
    {
        if (popupText == null || popupTimer <= 0f) return;
        popupTimer -= Time.deltaTime;
        float t = 1f - Mathf.Clamp01(popupTimer / popupDuration);      // 0 -> 1
        popupText.rectTransform.position = popupStart + Vector3.up * popupRise * t;
        var col = popupText.color; col.a = 1f - t * t; popupText.color = col;
        if (popupTimer <= 0f) popupText.text = "";
    }

    // ---------- Buttons (hook these up in each Button's On Click) ----------

    public void TogglePause()
    {
        if (CurrentState == State.Results) return; // nothing to pause on the results screen

        IsPaused = !IsPaused;
        Time.timeScale = IsPaused ? 0f : 1f;       // freezes physics and every timer

        if (IsPaused)
        {
            textBeforePause = centerText.text;
            centerText.text = "PAUSED";
        }
        else centerText.text = textBeforePause;

        if (pauseButtonIcon != null)
            pauseButtonIcon.sprite = IsPaused ? playSprite : pauseSprite;
    }

    public void Restart()
    {
        Time.timeScale = 1f;                       // never reload while frozen
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    void HandlePyramidComplete()
    {
        if (CurrentState != State.Playing && CurrentState != State.Buzzer) return;

        totalScore += pyramid.FullScore;
        pyramidsCleared++;
        Debug.Log($"Pyramid banked: +{pyramid.FullScore}  (total {totalScore})");

        // Score pop-up where the top cup was
        Cup top = pyramid.pyramid[5];
        if (popupText != null && top != null && Camera.main != null)
        {
            popupStart = Camera.main.WorldToScreenPoint(top.transform.position);
            popupText.rectTransform.position = popupStart;
            popupText.text = $"+{pyramid.FullScore}";
            popupTimer = popupDuration;
        }

        // Wind clear: blow all 6 cups off to the right
        foreach (var c in (Cup[])pyramid.pyramid.Clone())
        {
            if (c == null) continue;
            Vector2 v = new Vector2(Random.Range(windVelocityMin.x, windVelocityMax.x),
                                    Random.Range(windVelocityMin.y, windVelocityMax.y));
            c.BlowAway(v, Random.Range(-windSpinMax, windSpinMax), blownCupLifetime);
        }
    }

    void EndRound()
    {
        int standing = pyramid != null ? pyramid.BankableScore : 0;
        totalScore += standing;
        if (totalScore > bestScore) bestScore = totalScore;

        Debug.Log($"Buzzer: +{standing} from cups still standing. Final score {totalScore}");

        CurrentState = State.Results;
        centerText.text =
            $"FINAL SCORE: {totalScore}\n" +
            $"Pyramids cleared: {pyramidsCleared}\n" +
            $"Standing at the buzzer: +{standing}\n" +
            $"Best: {bestScore}\n\n" +
            "Press SPACE to play again";
    }

    void UpdateHud()
    {
        if (timerText != null)
        {
            timerText.text = timeLeft.ToString("0.0");
            timerText.color = (CurrentState == State.Playing && timeLeft <= warningAt) || CurrentState == State.Buzzer
                ? warningColor : timerColor;
        }
        // Live score = points already banked + what the cups standing right now are worth.
        // Placing a valid cup adds its points immediately; knocking it out takes them back off.
        int live = CurrentState == State.Results || pyramid == null ? 0 : pyramid.BankableScore;
        if (scoreText != null) scoreText.text = $"Score: {totalScore + live}";
    }
}
