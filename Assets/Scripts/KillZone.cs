using UnityEngine;

// A trigger below the table. Any cup that falls into it is lost.
[RequireComponent(typeof(Collider2D))]
public class KillZone : MonoBehaviour
{
    void Reset() => GetComponent<Collider2D>().isTrigger = true;

    void OnTriggerEnter2D(Collider2D other)
    {
        var rb = other.attachedRigidbody;
        if (rb == null) return;
        var cup = rb.gameObject.GetComponent<Cup>();
        if (cup != null) Destroy(cup.gameObject);
    }
}
