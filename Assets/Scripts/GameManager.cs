using System.Collections.Generic;
using TMPro;
using UnityEngine.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Runs one round: 3-2-1 countdown -> 20s of play -> buzzer -> results. Space restarts.
public class GameManager : MonoBehaviour
{
    public enum State { Title, Countdown, Playing, Buzzer, Results }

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
    static int bestScore;                   // loaded from / saved to PlayerPrefs, so it survives closing the game
    const string BestScoreKey = "StackAttack.BestScore";
    static bool skipTitle;                  // Space / restart button go straight to the countdown

    // Read by Feedback for the countdown beeps and the ticking clock
    public float TimeLeft => timeLeft;
    public float CountdownLeft => CurrentState == State.Countdown ? stateTimer : 0f;

    [Header("Text overlay")]
    [Tooltip("Dark panel behind the centre text on the title, results and pause screens. Left empty = created automatically.")]
    public Image textOverlay;
    public Color textOverlayColor = new Color(0f, 0f, 0f, 0.92f);

    [Header("Title screen")]
    public string titleHeading = "STACK ATTACK";
    [Tooltip("Each entry is one bullet point.")]
    public string[] howToPlay =
    {
        "Drag cups with the mouse",
        "Rotate the held cup with A and S",
        "Build 3-2-1 pyramids before time runs out",
        "Quick, clean drops earn speed bonuses",
    };
    public string startPrompt = "Click or press SPACE to start";
    [Range(50, 100)] public int listSizePercent = 80;   // bullets a bit smaller than the heading
    public enum ListAlign { Left, Center, Right }
    public ListAlign bulletAlign = ListAlign.Left;
    [Tooltip("Gap between the bullets and the edge they are aligned to, as a % of the text box width.")]
    [Range(0, 40)] public int listEdgeMargin = 5;

    string BuildTitleText()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(titleHeading).Append("\n\n");
        string align = bulletAlign.ToString().ToLower();
        string margin = bulletAlign == ListAlign.Right ? $"<margin-right={listEdgeMargin}%>"
                      : bulletAlign == ListAlign.Left  ? $"<margin-left={listEdgeMargin}%>"
                      : "<margin=0%>";
        sb.Append($"<size={listSizePercent}%><align={align}>{margin}");
        // <nobr> keeps each bullet on one line instead of wrapping
        foreach (var line in howToPlay) sb.Append("<nobr>\u2022 ").Append(line).Append("</nobr>\n");
        sb.Append("</margin></align></size>\n");
        sb.Append(startPrompt);
        if (bestScore > 0) sb.Append($"\n\nBest: {bestScore}");
        return sb.ToString();
    }

    [Header("Wind clear")]
    public Vector2 windVelocityMin = new Vector2(14f, 4f);
    public Vector2 windVelocityMax = new Vector2(20f, 9f);
    public float windSpinMax = 720f;       // degrees per second, random direction
    public float blownCupLifetime = 2f;    // seconds before a blown cup is deleted

    [Header("Score pop-ups")]
    public TMP_Text popupText;             // pyramid clear, e.g. "+749", floats up and fades
    [Tooltip("Optional smaller text for speed bonuses, e.g. \"QUICK! +50\".")]
    public TMP_Text bonusPopupText;
    public float popupDuration = 0.9f;
    public float popupRise = 120f;         // pixels

    float popupTimer, bonusTimer;
    Vector3 popupStart, bonusStart;
    int totalBonus;

    void Awake() => Instance = this;
    void OnDestroy() { if (Instance == this) Instance = null; Time.timeScale = 1f; }

    void Start()
    {
        if (popupText != null) popupText.text = "";
        if (bonusPopupText != null) bonusPopupText.text = "";

        if (pyramid != null)
        {
            pyramid.OnPyramidComplete += HandlePyramidComplete;
            pyramid.OnSpeedBonus += HandleSpeedBonus;
        }

        CreateOverlayIfMissing();
        bestScore = PlayerPrefs.GetInt(BestScoreKey, 0);
        timeLeft = roundTime;

        if (skipTitle) StartCountdown();
        else
        {
            CurrentState = State.Title;
            centerText.text = BuildTitleText();
        }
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
        UpdateOverlay();
        if (IsPaused) return;

        switch (CurrentState)
        {
            case State.Title:
                bool click = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
                if ((kb != null && kb.spaceKey.wasPressedThisFrame) || click) StartCountdown();
                break;

            case State.Countdown:
                stateTimer -= Time.deltaTime;
                centerText.text = Mathf.CeilToInt(stateTimer).ToString();
                if (stateTimer <= 0f)
                {
                    CurrentState = State.Playing;
                    stateTimer = goDisplayTime;
                    if (pyramid != null) pyramid.ResetSpeedClock();   // first cup is timed from GO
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

        AnimatePopups();
        UpdateHud();
    }

    // Full-screen dark panel placed just behind the centre text, so the text reads clearly over the game
    void CreateOverlayIfMissing()
    {
        if (textOverlay != null || centerText == null || centerText.canvas == null) return;

        Transform canvas = centerText.canvas.transform;
        Transform holder = centerText.transform;
        while (holder.parent != null && holder.parent != canvas) holder = holder.parent;

        var go = new GameObject("TextOverlay", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(canvas, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.SetSiblingIndex(holder.GetSiblingIndex());   // drawn just before (behind) the text

        textOverlay = go.GetComponent<Image>();
        textOverlay.raycastTarget = false;              // never blocks the pause / restart buttons
    }

    void UpdateOverlay()
    {
        if (textOverlay == null) return;
        textOverlay.color = textOverlayColor;
        bool show = CurrentState == State.Title || CurrentState == State.Results || IsPaused;
        if (textOverlay.gameObject.activeSelf != show) textOverlay.gameObject.SetActive(show);
    }

    void StartCountdown()
    {
        CurrentState = State.Countdown;
        stateTimer = countdownTime;
    }

    void AnimatePopups()
    {
        Animate(popupText, ref popupTimer, popupStart);
        Animate(bonusPopupText, ref bonusTimer, bonusStart);
    }

    void Animate(TMP_Text text, ref float timer, Vector3 start)
    {
        if (text == null || timer <= 0f) return;
        timer -= Time.deltaTime;
        float t = 1f - Mathf.Clamp01(timer / popupDuration);      // 0 -> 1
        text.rectTransform.position = start + Vector3.up * popupRise * t;
        var col = text.color; col.a = 1f - t * t; text.color = col;
        if (timer <= 0f) text.text = "";
    }

    void ShowPopup(TMP_Text text, ref float timer, ref Vector3 start, Vector3 worldPos, string message)
    {
        if (text == null || Camera.main == null) return;
        start = Camera.main.WorldToScreenPoint(worldPos);
        text.rectTransform.position = start;
        text.text = message;
        var col = text.color; col.a = 1f; text.color = col;
        timer = popupDuration;
    }

    void HandleSpeedBonus(Cup cup, int bonus, string label)
    {
        ShowPopup(bonusPopupText, ref bonusTimer, ref bonusStart, cup.transform.position, $"{label} +{bonus}");
    }

    // ---------- Buttons (hook these up in each Button's On Click) ----------

    public void TogglePause()
    {
        if (CurrentState == State.Results || CurrentState == State.Title) return; // nothing to pause there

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
        skipTitle = true;                          // the title only shows on the first launch
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    void HandlePyramidComplete()
    {
        if (CurrentState != State.Playing && CurrentState != State.Buzzer) return;

        totalScore += pyramid.LastClearScore;
        totalBonus += pyramid.LastClearBonus;
        pyramidsCleared++;
        Debug.Log($"Pyramid banked: +{pyramid.LastClearScore}  (total {totalScore})");

        // Score pop-up where the top cup was
        Cup top = pyramid.pyramid[5];
        if (top != null)
            ShowPopup(popupText, ref popupTimer, ref popupStart, top.transform.position, $"+{pyramid.LastClearScore}");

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
        totalBonus += pyramid != null ? pyramid.BankableBonus : 0;
        bool newBest = totalScore > bestScore;
        if (newBest)
        {
            bestScore = totalScore;
            PlayerPrefs.SetInt(BestScoreKey, bestScore);
            PlayerPrefs.Save();
        }

        Debug.Log($"Buzzer: +{standing} from cups still standing. Final score {totalScore}");

        CurrentState = State.Results;
        centerText.text =
            $"FINAL SCORE: {totalScore}\n" +
            $"Pyramids cleared: {pyramidsCleared}\n" +
            $"Standing at the buzzer: +{standing}\n" +
            $"Speed bonus (included): +{totalBonus}\n" +
            (newBest ? "NEW BEST!\n\n" : $"Best: {bestScore}\n\n") +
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
