using System.Collections.Generic;
using UnityEngine;

// Keeps the tray at the top stocked: cups appear at random x positions and random angles.
// When a tray cup is grabbed, knocked out of the tray or destroyed, a new one appears after a short delay.
public class CupSpawner : MonoBehaviour
{
    [Header("Cup")]
    public Cup cupPrefab;

    [Header("Tray area (world X range and spawn height)")]
    public Transform trayLeft;      // empty object at the left end of the tray, at spawn height
    public Transform trayRight;     // empty object at the right end of the tray
    public float minGapBetweenCups = 2.6f;   // keep new cups from spawning inside each other
    public float leftTrayDistance = 2f;      // a cup this far below the tray counts as gone from it
    public float liftStep = 0.2f;            // how far to nudge a spawned cup up when it overlaps something

    [Header("Rules")]
    public int cupsInTray = 2;
    public float respawnDelay = 0.3f;

    readonly List<Cup> trayCups = new List<Cup>();
    readonly List<float> pendingSpawns = new List<float>();

    void Start()
    {
        for (int i = 0; i < cupsInTray; i++) Spawn();
    }

    void Update()
    {
        float trayY = trayLeft.position.y;

        // Forget cups that were grabbed, knocked out of the tray, or destroyed
        for (int i = trayCups.Count - 1; i >= 0; i--)
        {
            Cup c = trayCups[i];
            bool gone = c == null || c.IsHeld || c.transform.position.y < trayY - leftTrayDistance;
            if (gone)
            {
                trayCups.RemoveAt(i);
                pendingSpawns.Add(respawnDelay);
            }
        }

        // Count down queued respawns
        for (int i = pendingSpawns.Count - 1; i >= 0; i--)
        {
            pendingSpawns[i] -= Time.deltaTime;
            if (pendingSpawns[i] <= 0f)
            {
                pendingSpawns.RemoveAt(i);
                Spawn();
            }
        }
    }

    void Spawn()
    {
        if (trayCups.Count >= cupsInTray) return;

        float minX = trayLeft.position.x, maxX = trayRight.position.x;
        float y = trayLeft.position.y;

        // Try a few random spots that aren't on top of another tray cup
        float x = Random.Range(minX, maxX);
        for (int attempt = 0; attempt < 15; attempt++)
        {
            x = Random.Range(minX, maxX);
            bool clear = true;
            foreach (var other in trayCups)
                if (other != null && Mathf.Abs(other.transform.position.x - x) < minGapBetweenCups) { clear = false; break; }
            if (clear) break;
        }

        Quaternion rot = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        Cup cup = Instantiate(cupPrefab, new Vector3(x, y, 0f), rot);
        LiftClearOfObstacles(cup);
        trayCups.Add(cup);
    }

    // A tilted cup can poke into the shelf (or another cup) and get stuck.
    // Nudge it upward until its body overlaps nothing solid.
    readonly List<Collider2D> overlaps = new List<Collider2D>();

    void LiftClearOfObstacles(Cup cup)
    {
        if (cup.Body == null) return;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.NoFilter();
        filter.useTriggers = false;

        for (int step = 0; step < 40; step++)
        {
            Physics2D.SyncTransforms();
            overlaps.Clear();
            cup.Body.Overlap(filter, overlaps);
            overlaps.RemoveAll(c => c == null || c.isTrigger || c.attachedRigidbody == cup.Body.attachedRigidbody);
            if (overlaps.Count == 0) return;

            cup.transform.position += Vector3.up * liftStep;
        }
    }
}
