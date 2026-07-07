using UnityEngine;
using System.Collections.Generic;

// ─────────────────────────────────────────────────────────────────────────────
// DATA MODEL
// ─────────────────────────────────────────────────────────────────────────────


// ─────────────────────────────────────────────────────────────────────────────
// CARD ANIMATOR — SINGLETON
// ─────────────────────────────────────────────────────────────────────────────

public class CardAnimator : MonoBehaviour
{
    // ── Singleton ─────────────────────────────────────────────────────────────
    public static CardAnimator Instance { get; private set; }
    public AnimationCurve CardFlippingCurve;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        BuildLookup();
    }

    // ── Inspector ─────────────────────────────────────────────────────────────
    [Header("Animation Dataset")]
    [Tooltip("Add one entry per CardAnimationType you want to configure")]
    [SerializeField] private BuracoCardAnimationData[] AnimationDataSet;

    [Header("Testing Override")]
    [SerializeField] private bool testingMode = false;
    [SerializeField] private BuracoCardAnimationData testingData;
    public BuracoCardAnimationData TestingData => testingData;

    // individual testing data
    public BuracoCardAnimationData TestData_TossReveal;
    public BuracoCardAnimationData TestData_DeckToHands;
    public BuracoCardAnimationData TestData_DeckToPot;
    public BuracoCardAnimationData TestData_DeckToDiscard;
    public BuracoCardAnimationData TestData_DeckTransfer;
    public BuracoCardAnimationData TestData_HandReflow;
    public BuracoCardAnimationData TestData_DiscardReflow;
    public BuracoCardAnimationData TestData_HandToDiscard;
    public BuracoCardAnimationData TestData_DiscardToHand;

    // ── Internal ──────────────────────────────────────────────────────────────
    private Dictionary<CardAnimationType, BuracoCardAnimationData> _dataLookup;

    // ─────────────────────────────────────────────────────────────────────────
    // LOOKUP
    // ─────────────────────────────────────────────────────────────────────────

    private void BuildLookup()
    {
        _dataLookup = new Dictionary<CardAnimationType, BuracoCardAnimationData>();
        if (AnimationDataSet == null) return;

        foreach (var data in AnimationDataSet)
        {
            if (data == null) continue;

            if (!_dataLookup.ContainsKey(data.AnimationType))
                _dataLookup[data.AnimationType] = data;
            else
                Debug.LogWarning($"[CardAnimator] Duplicate AnimationType '{data.AnimationType}' — only first entry used.");
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // PUBLIC API
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Main entry point.
    /// Pass the CardView ROOT RectTransform — children are grabbed automatically:
    ///
    ///   CardView root  (cardRoot)      → MOVEMENT
    ///       Child_0    (child1)        → FLIP + SCALE
    ///           Child_1 (child2)       → SHAKE
    ///               Child_2 (child3)   → WOBBLE + Image
    /// </summary>
    public void PlayAnimation(
        CardAnimationType type,
        RectTransform cardRoot,
        Vector3 endWorldPos,
        System.Action onComplete = null)
    {
        if (cardRoot == null)
        {
            Debug.LogWarning("[CardAnimator] cardRoot is null.");
            onComplete?.Invoke();
            return;
        }

        // ── Auto-grab children from the card prefab ───────────────────────────
        RectTransform child1 = GetChildRT(cardRoot, 0);
        RectTransform child2 = child1 != null ? GetChildRT(child1, 0) : null;
        RectTransform child3 = child2 != null ? GetChildRT(child2, 0) : null;

        if (child1 == null || child2 == null || child3 == null)
            Debug.LogWarning($"[CardAnimator] '{cardRoot.name}' is missing expected Child_0 > Child_1 > Child_2 hierarchy. Effects may be skipped.");

        // ── Pick data ─────────────────────────────────────────────────────────
        BuracoCardAnimationData data = null;

        if (testingMode && testingData != null)
        {
            data = testingData;
        }
        else
        {
            if (_dataLookup == null) BuildLookup();

            if (!_dataLookup.TryGetValue(type, out data) || data == null)
            {
                Debug.LogWarning($"[CardAnimator] No BuracoCardAnimationData found for type '{type}'.");
                onComplete?.Invoke();
                return;
            }
        }

        // ── Fire ──────────────────────────────────────────────────────────────
        MoveCard(
            cardRoot,
            child1,
            child2,
            child3,
            endWorldPos,
            data.MoveDuration,
            data.MovementCurve,
            data.EnableWobble ? data.WobbleAtPercent : -1f,
            data.WobbleAmplitude,
            data.WobbleFrequency,
            data.WobbleDuration,
            data.EnableFlip   ? data.FlipAtPercent   : -1f,
            data.FlipDuration,
            data.EnableShake  ? data.ShakeAtPercent  : -1f,
            data.ShakeAmplitude,
            data.ShakeFrequency,
            data.ShakeDuration,
            data.EnableScale  ? data.ScaleAtPercent  : -1f,
            data.ScalePeak,
            data.ScaleDuration,
            data.ScaleCurve,
            onComplete
        );
    }

    // ─────────────────────────────────────────────────────────────────────────
    // CORE MOVE
    // ─────────────────────────────────────────────────────────────────────────

    private void MoveCard(
        RectTransform cardRoot,
        RectTransform child1,
        RectTransform child2,
        RectTransform child3,
        Vector3 endWorldPos,
        float moveDuration,
        AnimationCurve movementCurve,
        float wobbleAtPercent,
        float wobbleAmplitude,
        float wobbleFrequency,
        float wobbleDuration,
        float flipAtPercent,
        float flipDuration,
        float shakeAtPercent,
        float shakeAmplitude,
        float shakeFrequency,
        float shakeDuration,
        float scaleAtPercent,
        Vector3 scalePeak,
        float scaleDuration,
        AnimationCurve scaleCurve,
        System.Action onComplete = null)
    {
        // Cancel any previous tweens on this specific card
        LeanTween.cancel(cardRoot.gameObject);
        if (child1 != null) LeanTween.cancel(child1.gameObject);
        if (child2 != null) LeanTween.cancel(child2.gameObject);
        if (child3 != null) LeanTween.cancel(child3.gameObject);

        // Trigger flags
        bool wobbleTriggered = false;
        bool flipTriggered   = false;
        bool shakeTriggered  = false;
        bool scaleTriggered  = false;

        bool shouldWobble = wobbleAtPercent >= 0f && wobbleAtPercent <= 1f && wobbleAmplitude > 0f && child3 != null;
        bool shouldFlip   = flipAtPercent   >= 0f && flipAtPercent   <= 1f && child1 != null;
        bool shouldShake  = shakeAtPercent  >= 0f && shakeAtPercent  <= 1f && shakeAmplitude > 0f && child2 != null;
        bool shouldScale  = scaleAtPercent  >= 0f && scaleAtPercent  <= 1f && child1 != null;

        Vector3    startPos        = cardRoot.position;
        Quaternion originalRotation = child3 != null ? child3.localRotation : Quaternion.identity;
        Vector3    originalScale    = child1 != null ? child1.localScale    : Vector3.one;

        // Reset layers to clean state
        if (child1 != null) child1.localScale       = originalScale;
        if (child2 != null) child2.anchoredPosition  = Vector2.zero;
        if (child3 != null) child3.localRotation     = originalRotation;

        float elapsed = 0f;

        // ── MOVEMENT ──────────────────────────────────────────────────────────
        LeanTween.value(cardRoot.gameObject, 0f, 1f, moveDuration)
            .setEase(movementCurve)
            .setOnUpdate((float curveT) =>
            {
                cardRoot.position = Vector3.LerpUnclamped(startPos, endWorldPos, curveT);

                elapsed += Time.deltaTime;
                float rawPercent = Mathf.Clamp01(elapsed / moveDuration);

                // WOBBLE
                if (shouldWobble && !wobbleTriggered && rawPercent >= wobbleAtPercent)
                {
                    wobbleTriggered = true;
                    TriggerWobble(child3, wobbleAmplitude, wobbleFrequency, wobbleDuration, originalRotation);
                }

                // FLIP
                if (shouldFlip && !flipTriggered && rawPercent >= flipAtPercent)
                {
                    flipTriggered = true;
                    TriggerFlip(child1, flipDuration, originalRotation);
                }

                // SHAKE
                if (shouldShake && !shakeTriggered && rawPercent >= shakeAtPercent)
                {
                    shakeTriggered = true;
                    TriggerShake(child2, shakeAmplitude, shakeFrequency, shakeDuration);
                }

                // SCALE
                if (shouldScale && !scaleTriggered && rawPercent >= scaleAtPercent)
                {
                    scaleTriggered = true;
                    TriggerScale(child1, scalePeak, scaleDuration, originalScale, scaleCurve);
                }
            })
            .setOnComplete(() =>
            {
                cardRoot.position = endWorldPos;
                onComplete?.Invoke();
            });
    }

    // ─────────────────────────────────────────────────────────────────────────
    // EFFECTS
    // ─────────────────────────────────────────────────────────────────────────

    private void TriggerWobble(RectTransform child3, float amplitude, float frequency, float duration, Quaternion originalRotation)
    {
        LeanTween.cancel(child3.gameObject);

        LeanTween.value(child3.gameObject, 0f, 1f, duration)
            .setOnUpdate((float t) =>
            {
                float dampen = 1f - t;
                float angle  = Mathf.Sin(t * frequency * Mathf.PI) * amplitude * dampen;
                child3.localRotation = Quaternion.Euler(0f, 0f, angle);
            })
            .setOnComplete(() =>
            {
                child3.localRotation = originalRotation;
            });
    }

    private void TriggerFlip(RectTransform child1, float duration, Quaternion originalRotation)
    {
        LeanTween.cancel(child1.gameObject);

        LeanTween.scaleX(child1.gameObject, 0f, duration * 0.5f)
            .setEase(LeanTweenType.easeInQuad)
            .setOnComplete(() =>
            {
                OnFlipMidpoint(child1);

                LeanTween.scaleX(child1.gameObject, 1f, duration * 0.5f)
                    .setEase(LeanTweenType.easeOutQuad)
                    .setOnComplete(() =>
                    {
                        child1.localRotation = originalRotation;
                    });
            });
    }

    private void OnFlipMidpoint(RectTransform child1)
    {
        // Swap card face/back sprite here — card is invisible at this exact moment
        // child1.GetComponentInChildren<Image>().sprite = faceSprite;
        Debug.Log("[CardAnimator] Flip midpoint — swap face/back here.");
    }

    private void TriggerShake(RectTransform child2, float amplitude, float frequency, float duration)
    {
        LeanTween.cancel(child2.gameObject);
        child2.anchoredPosition = Vector2.zero;

        LeanTween.value(child2.gameObject, 0f, 1f, duration)
            .setOnUpdate((float t) =>
            {
                float dampen  = 1f - t;
                float offsetX = Mathf.Sin(t * frequency)        * amplitude * dampen;
                float offsetY = Mathf.Sin(t * frequency * 1.3f) * amplitude * dampen;
                child2.anchoredPosition = new Vector2(offsetX, offsetY);
            })
            .setOnComplete(() =>
            {
                child2.anchoredPosition = Vector2.zero;
            });
    }

    private void TriggerScale(RectTransform child1, Vector3 scalePeak, float duration, Vector3 originalScale, AnimationCurve scaleCurve)
    {
        LeanTween.cancel(child1.gameObject);
        child1.localScale = originalScale;

        float half = duration * 0.5f;

        LeanTween.value(child1.gameObject, 0f, 1f, half)
            .setEase(scaleCurve)
            .setOnUpdate((float t) =>
            {
                child1.localScale = Vector3.LerpUnclamped(originalScale, scalePeak, t);
            })
            .setOnComplete(() =>
            {
                LeanTween.value(child1.gameObject, 0f, 1f, half)
                    .setEase(scaleCurve)
                    .setOnUpdate((float t) =>
                    {
                        child1.localScale = Vector3.LerpUnclamped(scalePeak, originalScale, t);
                    })
                    .setOnComplete(() =>
                    {
                        child1.localScale = originalScale;
                    });
            });
    }

    // ─────────────────────────────────────────────────────────────────────────
    // HELPERS
    // ─────────────────────────────────────────────────────────────────────────

    private RectTransform GetChildRT(RectTransform parent, int index)
    {
        if (parent == null || parent.childCount <= index)
        {
            Debug.LogWarning($"[CardAnimator] Child at index {index} not found on '{parent?.name}'.");
            return null;
        }

        return parent.GetChild(index) as RectTransform;
    }
}