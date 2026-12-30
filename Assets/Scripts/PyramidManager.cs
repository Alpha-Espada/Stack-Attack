using System;
using System.Collections.Generic;
using UnityEngine;

// Validates and scores a 3-2-1 pyramid built ANYWHERE on the table, every physics frame.
// Pyramid index: 0-2 bottom (left to right), 3-4 middle, 5 top.
public class PyramidManager : MonoBehaviour
{
    [Header("Table")]
    public LayerMask tableLayer;

    [Header("Bottom row spacing (in cup widths, center to center)")]
    [Tooltip("Closest two bottom cups can be. ~1 = touching.")]
    public float minSpacing = 0.8f;
    [Tooltip("Furthest apart two bottom cups can be and still support a middle cup.")]
    public float maxSpacing = 1.4f;

    [Header("Upper rows")]
    [Tooltip("Max horizontal distance between an upper cup and the midpoint of the two cups below it.")]
    public float slotTolerance = 0.8f;

    [Header("Rules")]
    public float uprightTolerance = 15f;
    public float standTimeToClear = 0.5f;

    [Header("Highlight")]
    public Color highlightColor = new Color(0.3f, 1f, 0.4f);
    [Range(0f, 1f)] public float highlightBlend = 0.5f;

    // The cups currently forming the best pyramid (null = missing)
    public readonly Cup[] pyramid = new Cup[6];

    // Points that would bank if the buzzer went now: cup points (33 / 100 / 300) + their speed bonuses
    public int BankableScore { get; private set; }
    // The speed-bonus part of BankableScore
    public int BankableBonus { get; private set; }

    // What the last cleared pyramid was worth (read these in OnPyramidComplete)
    public int LastClearScore { get; private set; }
    public int LastClearBonus { get; private set; }

    // Fired once when all 6 cups have stood for standTimeToClear seconds
    public event Action OnPyramidComplete;
    // Fired when a cup starts counting (turns green)
    public event Action<Cup> OnCupCounted;
    // Fired when a row fills: 0 = bottom, 1 = middle, 2 = top
    public event Action<int> OnRowComplete;

    // Fired when a cup earns a speed bonus: (cup, bonus, label)
    public event Action<Cup, int, string> OnSpeedBonus;

    [Serializable]
    public struct SpeedTier
    {
        public float maxSeconds;   // the cup must count within this many seconds of the previous one
        public int bonus;
        public string label;
    }

    [Header("Speed bonus (time since the previous cup counted)")]
    [Tooltip("Checked top to bottom; the first tier the gap fits wins. Slower than the last tier = no bonus.")]
    public SpeedTier[] speedTiers =
    {
        new SpeedTier { maxSeconds = 1f, bonus = 200, label = "LIGHTNING!" },
        new SpeedTier { maxSeconds = 2f, bonus = 100, label = "BLAZING!" },
        new SpeedTier { maxSeconds = 3f, bonus = 50,  label = "QUICK!" },
        new SpeedTier { maxSeconds = 4f, bonus = 25,  label = "NICE" },
    };
    [Tooltip("A cup only earns a speed bonus if it counts within this many seconds of the FIRST time it was dropped. " +
             "Re-grabbing, staging cups off to the side, nesting, or pushing cups into place all miss out.")]
    public float firstDropWindow = 1.5f;
    float lastPlaceTime;

    // GameManager calls this at GO; a clear calls it too, so the first cup of each pyramid is timed fairly
    public void ResetSpeedClock() => lastPlaceTime = Time.time;

    readonly List<Cup> onTable = new List<Cup>();
    readonly HashSet<Cup> used = new HashSet<Cup>();
    readonly Cup[] trial = new Cup[6];
    float fullTimer;
    float notFullTime;
    bool firedForThisPyramid;
    const float fullGrace = 0.15f;

    void FixedUpdate()
    {
        FindBestPyramid();
        AwardSpeedBonuses();
        FireFeedbackEvents();
        BankableBonus = Bonus(pyramid);
        BankableScore = Score(pyramid) + BankableBonus;
        UpdateHighlights();
        LogScoreChange();
        CheckComplete();
    }

    // ---------- Detection ----------

    bool IsCandidate(Cup c) =>
        c.Body != null && !c.IsHeld && c.IsSettled && c.IsUpright(uprightTolerance);

    void FindBestPyramid()
    {
        Array.Clear(pyramid, 0, 6);
        int bestScore = -1;

        // 1. Valid cups standing directly on the table, left to right
        onTable.Clear();
        foreach (var c in Cup.All)
            if (IsCandidate(c) && c.Body.IsTouchingLayers(tableLayer))
                onTable.Add(c);
        onTable.Sort((a, b) => a.transform.position.x.CompareTo(b.transform.position.x));

        // 2. Try every run of 1-3 neighbouring cups as the bottom row; keep the highest-scoring pyramid
        for (int i = 0; i < onTable.Count; i++)
        {
            Array.Clear(trial, 0, 6);
            used.Clear();

            trial[0] = onTable[i];
            if (i + 1 < onTable.Count && GoodGap(onTable[i], onTable[i + 1]))
            {
                trial[1] = onTable[i + 1];
                if (i + 2 < onTable.Count && GoodGap(onTable[i + 1], onTable[i + 2]))
                    trial[2] = onTable[i + 2];
            }
            for (int k = 0; k < 3; k++) if (trial[k]) used.Add(trial[k]);

            trial[3] = FindOnTop(trial[0], trial[1]);
            trial[4] = FindOnTop(trial[1], trial[2]);
            trial[5] = FindOnTop(trial[3], trial[4]);

            int s = Score(trial);
            if (s > bestScore)
            {
                bestScore = s;
                Array.Copy(trial, pyramid, 6);
            }
        }
    }

    bool GoodGap(Cup left, Cup right)
    {
        float width = left.Body.bounds.size.x;
        float gap = right.transform.position.x - left.transform.position.x;
        return gap >= width * minSpacing && gap <= width * maxSpacing;
    }

    // A free valid cup sitting between, above, and touching both supports
    Cup FindOnTop(Cup left, Cup right)
    {
        if (left == null || right == null) return null;

        float midX = (left.transform.position.x + right.transform.position.x) * 0.5f;
        float minY = Mathf.Max(left.transform.position.y, right.transform.position.y);

        foreach (var c in Cup.All)
        {
            if (used.Contains(c) || !IsCandidate(c)) continue;
            if (c.transform.position.y <= minY) continue;
            if (Mathf.Abs(c.transform.position.x - midX) > slotTolerance) continue;
            if (!c.Body.IsTouching(left.Body) || !c.Body.IsTouching(right.Body)) continue;

            used.Add(c);
            return c;
        }
        return null;
    }

    // ---------- Scoring ----------

    [Header("Points per cup")]
    public int level1Points = 33;   // each cup on the bottom (3-cup) level
    public int level2Points = 100;  // each cup on the middle (2-cup) level
    public int level3Points = 300;  // the top cup

    // A cup counts as soon as it is valid on its level (supports below it are checked in FindOnTop)
    int Score(Cup[] p)
    {
        Count(p, out int l1, out int l2, out int l3);
        return l1 * level1Points + l2 * level2Points + l3 * level3Points;
    }

    static void Count(Cup[] p, out int l1, out int l2, out int l3)
    {
        l1 = (p[0] ? 1 : 0) + (p[1] ? 1 : 0) + (p[2] ? 1 : 0);
        l2 = (p[3] ? 1 : 0) + (p[4] ? 1 : 0);
        l3 = p[5] ? 1 : 0;
    }

    // ---------- Feedback events (sounds) ----------

    readonly HashSet<Cup> countedLastStep = new HashSet<Cup>();
    readonly Dictionary<Cup, float> lastCountedEvent = new Dictionary<Cup, float>();
    readonly bool[] rowWasFull = new bool[3];
    readonly float[] lastRowEvent = { -9f, -9f, -9f };
    const float eventCooldown = 0.4f;   // stops jitter from re-triggering the same sound

    void FireFeedbackEvents()
    {
        foreach (var c in pyramid)
        {
            if (c == null || countedLastStep.Contains(c)) continue;
            if (lastCountedEvent.TryGetValue(c, out float t) && Time.time - t < eventCooldown) continue;
            lastCountedEvent[c] = Time.time;
            OnCupCounted?.Invoke(c);
        }
        countedLastStep.Clear();
        foreach (var c in pyramid) if (c != null) countedLastStep.Add(c);

        bool bottom = pyramid[0] && pyramid[1] && pyramid[2];
        bool middle = pyramid[3] && pyramid[4];
        bool top = pyramid[5];
        CheckRow(0, bottom);
        CheckRow(1, middle);
        CheckRow(2, top);
    }

    void CheckRow(int row, bool full)
    {
        if (full && !rowWasFull[row] && Time.time - lastRowEvent[row] >= eventCooldown)
        {
            lastRowEvent[row] = Time.time;
            OnRowComplete?.Invoke(row);
        }
        rowWasFull[row] = full;
    }

    static int Bonus(Cup[] p)
    {
        int b = 0;
        foreach (var c in p) if (c != null) b += c.SpeedBonus;
        return b;
    }

    // A cup counting for the first time gets a bonus based on how soon it came after the previous one
    void AwardSpeedBonuses()
    {
        if (GameManager.Instance != null && GameManager.Instance.CurrentState != GameManager.State.Playing) return;

        foreach (var c in pyramid)
        {
            if (c == null || c.HasBeenPlaced) continue;
            c.HasBeenPlaced = true;

            float gap = Time.time - lastPlaceTime;
            lastPlaceTime = Time.time;

            // Anti-farming: the bonus is only for a clean first drop that counts right away
            bool cleanDrop = c.DropCount == 1 && Time.time - c.FirstDropTime <= firstDropWindow;

            string label = null;
            if (cleanDrop)
            {
                foreach (var tier in speedTiers)
                {
                    if (gap > tier.maxSeconds) continue;
                    c.SpeedBonus = tier.bonus;
                    label = tier.label;
                    break;
                }
            }

            Debug.Log($"{c.name} counted {gap:F2}s after the previous cup: +{c.SpeedBonus} speed bonus" +
                      (cleanDrop ? "" : $" (no bonus: not a clean first drop)"));
            if (c.SpeedBonus > 0) OnSpeedBonus?.Invoke(c, c.SpeedBonus, label);
        }
    }

    // Cup points only (no speed bonus)
    public int FullScore => 3 * level1Points + 2 * level2Points + level3Points;

    // Every cup that currently scores lights up
    void UpdateHighlights()
    {
        foreach (var c in Cup.All)
            c.SetCounted(Array.IndexOf(pyramid, c) >= 0, highlightColor, highlightBlend);
    }

    int lastLoggedScore = -1;

    // Log only when the score changes
    void LogScoreChange()
    {
        if (BankableScore == lastLoggedScore) return;
        lastLoggedScore = BankableScore;
        Count(pyramid, out int l1, out int l2, out int l3);
        Debug.Log($"Level 1: {l1} x {level1Points} = {l1 * level1Points} | " +
                  $"Level 2: {l2} x {level2Points} = {l2 * level2Points} | " +
                  $"Level 3: {l3} x {level3Points} = {l3 * level3Points} | " +
                  $"Speed bonus: {BankableBonus} | Total: {BankableScore}");
    }

    void CheckComplete()
    {
        bool full = pyramid[0] && pyramid[1] && pyramid[2] && pyramid[3] && pyramid[4] && pyramid[5];
        if (!full)
        {
            // Ignore brief flickers so jitter doesn't restart the count
            notFullTime += Time.fixedDeltaTime;
            if (notFullTime > fullGrace) { fullTimer = 0f; firedForThisPyramid = false; }
            return;
        }
        notFullTime = 0f;
        if (firedForThisPyramid) return;

        fullTimer += Time.fixedDeltaTime;
        if (fullTimer >= standTimeToClear)
        {
            firedForThisPyramid = true;
            LastClearScore = BankableScore;
            LastClearBonus = BankableBonus;
            Debug.Log($"Pyramid complete! +{LastClearScore} ({FullScore} + {LastClearBonus} speed bonus)");
            OnPyramidComplete?.Invoke();

            // Those cups are banked and blown away: stop counting them as standing
            Array.Clear(pyramid, 0, 6);
            BankableScore = 0;
            BankableBonus = 0;
            ResetSpeedClock();
        }
    }

    // ---------- Debug ----------

    [Header("Debug")]
    public bool showDebug = true;

    void OnGUI()
    {
        if (!showDebug) return;
        string s = $"Score now: {BankableScore} (speed bonus {BankableBonus}, last cup {Time.time - lastPlaceTime:F1}s ago)\nPyramid: ";
        for (int i = 0; i < 6; i++) s += pyramid[i] ? "[X]" : "[ ]";
        s += $"\nFull for: {fullTimer:F2}s / {standTimeToClear}s";
        foreach (var c in Cup.All)
        {
            s += $"\n{c.name}  x={c.transform.position.x:F2}  held={c.IsHeld}  upright={c.IsUpright(uprightTolerance)}" +
                 $"  settled={c.IsSettled}  onTable={(c.Body && c.Body.IsTouchingLayers(tableLayer))}";
        }
        GUI.color = Color.white;
        GUI.Label(new Rect(10, 10, 900, 400), s);
    }
}
