// Scripts/Buraco/SimpleUIController.cs
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

using Cysharp.Threading.Tasks;
using CardGame.TestCase;
using System;
using System.Threading.Tasks;
using UnityEngine.XR;
using UnityEngine.EventSystems;
namespace Buraco
{
    public class SimpleUIController : MonoBehaviour
    {
        private readonly HashSet<Card> cardsForcedToDiscardAnimation = new HashSet<Card>();
        private int pendingRefreshVersion = 0;
        [Header("Multiplayer Draw Animation")]
        public RectTransform MultiplayerDrawDeckStartAnchor;
        public RectTransform MultiplayerDiscardStartAnchor;
        public float MultiplayerDrawAnimDuration = 0.35f;
        [Header("Multiplayer Moving Card Size")]
        public float MultiplayerMeldMovingCardScale = 0.72f;
        public bool RotateSideHandCardsImmediately = true;
        private Coroutine deferredRefreshCo;
        public GameManager GM;
        [Header("UI Refs")]
        public GameObject SetupPanel;
        public Transform HandPanelP1;
        public Transform HandPanelP2;

        [Header("Meld Panels")]
        public Transform MeldsPanelP1;
        public Transform MeldsPanelP2;
        private readonly Dictionary<Card, Coroutine> discardFlightCos = new Dictionary<Card, Coroutine>();
        public TMPro.TMP_Text TopBarText;
        public TMPro.TMP_Text LogText;

        [Header("Score UI")]
        public TMPro.TMP_Text ScoreText;

        [Tooltip("Per-player in-game score labels, placed near each player's avatar/" +
                 "hand panel. Each shows the player's TOTAL combined score (carried " +
                 "from all previous rounds + what they've laid down this round) and " +
                 "their CURRENT round points. Mapping mirrors the hand panels:\n" +
                 "P1 = bottom local, P2 = right opponent (2v2), P3 = top partner / " +
                 "top opponent (1v1), P4 = left opponent (2v2).")]
        public TMPro.TMP_Text ScoreLabelP1;          // bottom local
        public TMPro.TMP_Text ScoreLabelP2;          // right opponent (2v2)
        public TMPro.TMP_Text ScoreLabelP3Partner;   // top partner (2v2) / top opponent (1v1)
        public TMPro.TMP_Text ScoreLabelP4Opponent;  // left opponent (2v2)

        [Tooltip("Optional per-player NAME labels for the dark score 'pill' " +
                 "(name on the left, the round/total value on the right). Same " +
                 "screen-slot mapping as the score labels. Leave empty to show the " +
                 "name inside the value label instead.")]
        public TMPro.TMP_Text ScoreNameP1;
        public TMPro.TMP_Text ScoreNameP2;
        public TMPro.TMP_Text ScoreNameP3Partner;
        public TMPro.TMP_Text ScoreNameP4Opponent;

        public enum ScoreLabelStyle
        {
            // "30/30"  — current round / combined total (the dark pill look).
            RoundSlashTotal = 0,
            // "Total 30\nRound 30" — two stacked lines.
            TwoLines = 1,
            // "30 (+30)" — total with the round delta in parentheses.
            TotalWithRound = 2,
        }

        [Tooltip("How each per-player score value is formatted. RoundSlashTotal " +
                 "('round/total', e.g. 30/30) matches the dark name/score pill style.")]
        public ScoreLabelStyle ScoreLabelFormat = ScoreLabelStyle.RoundSlashTotal;

        [Tooltip("When no separate ScoreName label is assigned, prefix the value " +
                 "with the player name (e.g. 'North  0/0').")]
        public bool ScoreLabelIncludeNameWhenNoNameLabel = true;

        [Header("Prefabs")]
        public GameObject CardViewPrefab; // MUST have RectTransform + CardView + Button (optional)
        private readonly Dictionary<RectTransform, int> animationVersions = new Dictionary<RectTransform, int>();
        private int nextAnimationVersion = 1;
        private const int DiscardAnimSortingOrder = 5000;
        [Header("Game Over UI")]
        public GameObject GameOverPanel;
        public TMPro.TMP_Text GameOverTitleText;
        public TMPro.TMP_Text GameOverReasonText;

        [Header("In-Game Exit")]
        [Tooltip("Exit button shown during gameplay. In multiplayer it resigns/ends the match for BOTH players and shows the scoreboard; offline it returns to the table list.")]
        public Button InGameExitButton;
        [Tooltip("Scene that hosts the table list / lobby, used for offline exit.")]
        public string ExitToTableListSceneName = "Menu";

        [Header("Player Feedback Toast")]
        [Tooltip("Buraco Plus-style toast for instructional messages (e.g. 'Not your turn', 'You cannot leave 1 card without a Buraco').")]
        public Game.UI.GameToast Toast;

        public GameObject MeldRowPrefab;   // row prefab
        public Text SelectedMeldText;

        [Header("Discard UI")]
        public Transform DiscardPanel;
        public Button DiscardPanelButton;

        [Header("Meld Click UI")]
        public Button MeldsPanelButton1;
        public Button MeldsPanelButton2;

        [Header("Card Sprites")]
        public CardSpriteDatabase CardSprites;

        [Header("Animation")]

        public AnimationCurve MoveCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        [Header("Animation curves custom data")]
        public CustomAnimationData DefaultMoveCurveData;
        public CustomAnimationData HandToMeldCurveData;
        public CustomAnimationData DiscardCurveData;
        public CustomAnimationData TossDestroyCurveData;
        public CustomAnimationData PotDealCurveData;
        public CustomAnimationData PotToHandCurveData;
        public CustomAnimationData PotImageHideCurveData;

        public CustomAnimationData PotToDeckCurveData;
        public CustomAnimationData DeckTransferCurveData;
        private Coroutine multiplayerDiscardArrivalEndCo;
        [Header("Animation Curves")]
        public AnimationCurve DefaultMoveCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve HandToMeldCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve DiscardCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve TossDestroyCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve PotDealCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve PotToHandCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve PotToDeckCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve PotImageHideCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        public AnimationCurve DeckTransferCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        private readonly HashSet<Card> directDiscardReflowCards = new HashSet<Card>();
        private readonly HashSet<Card> selected = new HashSet<Card>();
        private int selectedMeldIndex = -1;
        [Header("Anchors")]
        public RectTransform DeckAnchor; // assign to your Deck button RectTransform (or an empty child placed on it)
                                         // -----------------------------
                                         // POOLING / PERSISTENT UI
                                         // -----------------------------
                                         // Card UID -> UI GameObject
        private readonly Dictionary<Card, GameObject> cardViews = new Dictionary<Card, GameObject>();
        // playerIndex -> list of rowGOs (index = meldIndex)
        private readonly Dictionary<int, List<GameObject>> meldRows = new Dictionary<int, List<GameObject>>();

        private enum HandSortMode { RankGroups, Sequence }
        private HandSortMode currentSortMode = HandSortMode.RankGroups;

        // Clicking a sort button again (same mode) toggles ascending/descending.
        private bool _sortDescending = false;
        private bool suppressRefresh = false;
        private bool refreshPending = false;


        [Header("Meld Group Layout")]
        public float MeldRunGap = 60f;          // preferred distance between meld groups
        public float MeldMinCardScale = 0.75f;  // minimum allowed scale when panel is too full
        public int MeldFullSizeMaxCount = 9;     // keep melds full-size up to this many; shrink gradually beyond
        public float MeldAbsoluteMinCardScale = 0.3f; // smooth lower bound for gradual compaction (replaces the hard 0.75 floor)

        public float MeldMinRunGap = 8f;            // minimum allowed gap between meld rows when space is tight
        public bool LockMeldCardSizeAtMinScale = true; // keep card size fixed once min scale is reached
        public bool UseFixedCompactMeldSize = true; // once compact mode starts, keep card size fixed

        [Tooltip("Force the LOCAL player's meld-area width in px, bypassing auto width resolution. " +
                 "Use when YOUR melds squeeze into one side with empty space left over. 0 = auto. " +
                 "Set to roughly the meld box's pixel width.")]
        public float LocalMeldPanelWidthOverride = 0f;

        [Tooltip("Force the OPPONENT meld-area width in px. 0 = auto.")]
        public float OpponentMeldPanelWidthOverride = 0f;

        [Header("Meld Panel Padding")]
        public float MeldPanelLeftPadding = 25f;
        public float MeldPanelRightPadding = 25f;
        private readonly HashSet<Card> cardsTakenWhileMovingToDiscard = new HashSet<Card>();
        private readonly Dictionary<int, List<Card>> uiHandOrder = new Dictionary<int, List<Card>>();

        [Header("Opening Deal Animation")]
        public float OpeningDealStartDelay = 2f;
        public float OpeningDealGap = 0.15f;
        public float OpeningComparePause = 0.75f;
        [Header("Opening Deal Animation")]
        public float OpeningStartDelay = 2f;
        public float TossCardMoveDuration = 0.35f;
        public float TossPauseAfterReveal = 0.8f;
        public float TossDestroyDuration = 0.20f;
        public float TossDestroyPause = 0.20f;
        public float RealDealGap = 0.10f;
        public float RealDealMoveDuration = 0.22f;
        public float InitialDiscardMoveDuration = 0.22f;


        [Header("Opening Toss Anchors")]
        public RectTransform TossAnchorP1;          // local bottom
        public RectTransform TossAnchorP2;          // right opponent
        public RectTransform TossAnchorP3Partner;   // top partner
        public RectTransform TossAnchorP4Opponent;  // left opponent

        [Header("Hand Sorting Animation")]
        private bool openingDealRunning = false;

        [Header("Manual Discard Layout")]
        public float DiscardCardWidth = 90f;
        public float DiscardCardHeight = 130f;
        public float DiscardLeftPadding = 10f;
        public float DiscardTopPadding = 10f;
        public float DiscardStackOffsetX = 0f;
        public float DiscardStackOffsetY = 0f;

        [Header("Discard Stack Animation")]
        public float DiscardReflowDuration = 0.20f;

        [Header("Discard Stack Spacing")]
        // Max spacing should equal DiscardCardWidth so cards touch edge-to-edge
        // (no gap, no overlap) when the panel has room for all of them.
        // Min spacing is the overlap floor used when too many cards must fit.
        public float DiscardMinSpacingX = 10f;
        public float DiscardMaxSpacingX = 82f;
        public float DiscardMinSpacingY = 0f;
        public float DiscardMaxSpacingY = 0f;


        [Header("Pot UI")]
        public GameObject Pot1Image;
        public GameObject Pot2Image;

        [Header("Pot Deal Anchors")]
        public RectTransform PotAnchor1;
        public RectTransform PotAnchor2;

        [Header("Pot Animation")]
        public float PotDealMoveDuration = 0.22f;
        public float PotDestroyDuration = 0.25f;
        private readonly List<Card> potACardsUI = new List<Card>();
        private readonly List<Card> potBCardsUI = new List<Card>();
        public Sprite CardBack;



        [Header("Side Player Containers (2v2 only)")]
        [Tooltip("Root GameObject of the RIGHT-side player container (avatar + hand panel + melds + name + timer + any background). " +
                 "Automatically HIDDEN in 1v1 and SHOWN in 2v2. Wire the highest-level container you want hidden in 1v1 so its children " +
                 "(HandPanelP2, MeldsPanelP2, avatar, etc.) disappear together.")]
        public GameObject RightSidePlayerContainer;

        [Tooltip("Root GameObject of the LEFT-side player container (avatar + hand panel + melds + name + timer + any background). " +
                 "Automatically HIDDEN in 1v1 and SHOWN in 2v2. Wire the highest-level container you want hidden in 1v1.")]
        public GameObject LeftSidePlayerContainer;

        [Header("Turn Highlight")]
        public Image HandPanelP1Bg;          // bottom local
        public Image HandPanelP2Bg;          // right opponent
        public Image HandPanelP3PartnerBg;   // top partner
        public Image HandPanelP4OpponentBg;  // left opponent

        [Range(0f, 1f)] public float ActiveHandAlpha = 0.18f;
        [Range(0f, 1f)] public float InactiveHandAlpha = 0f;

        public Color ActiveHandColor = new Color(1f, 0.9f, 0.2f, 1f);   // warm glow
        public Color InactiveHandColor = new Color(1f, 1f, 1f, 1f);

        [Header("Turn Highlight Glow (emission halo)")]
        [Tooltip("Number of soft halo layers stacked BEHIND each active hand panel's sprite to fake an emission glow. " +
                 "0 disables the halo entirely (back to a flat tint). 3–4 looks like a real glow without overdraw cost.")]
        [Range(0, 100)] public int TurnHighlightGlowLayers = 3;

        [Min(1.0f)]
        [Tooltip("Each halo layer is this many times larger than the previous one (1.0 = no growth). " +
                 "1.08 means layer 1 = 1.08×, layer 2 = 1.16×, layer 3 = 1.24× — a tight ~24% halo around the sprite. " +
                 "Push to 1.15–1.25 for a wider, softer halo.")]
        public float TurnHighlightGlowLayerScale = 1.10f;

        [Range(0f, 1f)]
        [Tooltip("Alpha of the FIRST halo layer (closest to the sprite). Higher = brighter glow core.")]
        public float TurnHighlightGlowStartAlpha = 0.55f;

        [Range(0f, 1f)]
        [Tooltip("Alpha falloff between successive halo layers. 0.6 = each layer is 60% as bright as the previous, producing a soft fade-out.")]
        public float TurnHighlightGlowAlphaFalloff = 0.6f;

        [Tooltip("Tint color of the halo layers. Defaults to a soft warm cream " +
                 "(like the reference screenshot's glow).")]
        public Color TurnHighlightGlowColor = new Color(1f, 0.97f, 0.82f, 1f);

        [Header("Turn Highlight Glow — SIMPLE (recommended)")]
        [Tooltip("ON (recommended): the glow is driven by the two intuitive " +
                 "controls below — Thickness (how far it spreads past the panel, " +
                 "in pixels) and Intensity (brightness). This works on ANY panel " +
                 "size and can't be 'turned off by accident' like the old Layer " +
                 "Scale / Alpha Falloff sliders.\n" +
                 "OFF: falls back to the old multiplicative Layer Scale / Start " +
                 "Alpha / Alpha Falloff model.")]
        public bool TurnHighlightGlowSimpleMode = true;

        [Range(0f, 200f)]
        [Tooltip("How far the glow spreads OUTWARD beyond the panel edge, in " +
                 "pixels. 0 = no glow (this is what Layer Scale = 1 was doing). " +
                 "24–48 gives a soft halo like the reference screenshot.")]
        public float TurnHighlightGlowThicknessPixels = 36f;

        [Range(0f, 1f)]
        [Tooltip("Overall brightness of the glow core (the layer hugging the " +
                 "panel). 0.4–0.7 looks like a real emission glow; 1 is very hot.")]
        public float TurnHighlightGlowIntensity = 0.6f;

        [Tooltip("ON: the glow is shown around EVERY visible hand/cards panel at " +
                 "ALL times (not just the player whose turn it is). The per-turn " +
                 "TINT (Active Hand Color) still marks whose turn it is on top of " +
                 "the always-on glow. OFF: glow only the active player's panel.")]
        public bool AlwaysGlowHandPanels = false;

        [Tooltip("ON: the glow hugs the player's actual CARD STRIP (its live " +
                 "width/height as the hand grows or shrinks) instead of the wide " +
                 "hit-test panel behind it. This is what keeps the glow 'close to " +
                 "the cards'. OFF: glow matches the full background panel rect.")]
        public bool GlowHugsCardStrip = true;

        [Tooltip("Extra padding (in card-local pixels) added around the card strip " +
                 "before the glow spread, so the glow base sits slightly OUTSIDE " +
                 "the cards (e.g. cards take 1.0 → glow base ~1.1). Applied on every " +
                 "side. Only used when Glow Hugs Card Strip is ON.")]
        public float GlowCardStripPadding = 14f;

        [Tooltip("ON (multiplayer): the turn glow is shown ONLY while that player's " +
                 "turn timer is actually counting down. The moment the timer stops " +
                 "(turn handed over, paused, round/game end) the glow turns off. " +
                 "Offline (no turn timer) is unaffected — the glow still follows " +
                 "the active turn.")]
        public bool GlowOnlyWhileTurnTimerRunning = true;

        // Set by MultiplayerBridge whenever the turn timer starts/stops. Gates the
        // turn glow when GlowOnlyWhileTurnTimerRunning is on (multiplayer).
        private bool _turnTimerActiveForGlow = false;

        // Internal: lazily-created halo Image siblings per HandPanelP*Bg.
        // Created once, reused forever, shown only when the panel is active.
        private readonly System.Collections.Generic.Dictionary<Image, System.Collections.Generic.List<Image>>
            _haloLayersByPanel =
                new System.Collections.Generic.Dictionary<Image, System.Collections.Generic.List<Image>>();

        [Tooltip("How fast the glow EASES to the card strip's new size/position " +
                 "when a hand grows or shrinks. Higher = snappier; ~10-14 is a " +
                 "smooth glide. Set 0 to snap instantly (no animation).")]
        public float GlowResizeLerpSpeed = 12f;

        // Per-panel smoothing state for the card-hugging glow. Update() eases the
        // 'cur' pose toward the 'target' pose set by ApplyGlowHaloLayers, so the
        // glow grows/shrinks smoothly with the hand instead of snapping.
        private class GlowHugRuntime
        {
            public bool active;
            public bool hasCurrent;
            public int playerIndex = -1;        // for live re-targeting in Update()
            public RectTransform handRect;      // the card strip this glow hugs
            public Vector3 targetCenter, curCenter;
            public Quaternion targetRot, curRot;
            public Vector2 targetBaseSize, curBaseSize;
        }
        private readonly System.Collections.Generic.Dictionary<Image, GlowHugRuntime>
            _glowHugByPanel = new System.Collections.Generic.Dictionary<Image, GlowHugRuntime>();

        // A dedicated container, created as the FIRST sibling of the player panels'
        // parent, that holds all glow halos. Being first sibling guarantees the
        // glow renders BEHIND every player panel (and therefore behind their card
        // backs), regardless of each panel's own Mask / ScrollRect setup.
        private readonly System.Collections.Generic.Dictionary<Transform, RectTransform>
            _glowLayerByParent = new System.Collections.Generic.Dictionary<Transform, RectTransform>();

        private RectTransform GetOrCreateGlowLayer(Transform panelParent)
        {
            if (panelParent == null)
                return null;

            if (!_glowLayerByParent.TryGetValue(panelParent, out var rt) || rt == null)
            {
                var go = new GameObject("TurnGlowLayer", typeof(RectTransform));
                rt = (RectTransform)go.transform;
                rt.SetParent(panelParent, false);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
                rt.localScale = Vector3.one;
                _glowLayerByParent[panelParent] = rt;
            }

            PositionGlowLayerBehindPanels(rt, panelParent);
            return rt;
        }

        // Places the glow layer just BEFORE the earliest player-panel sibling, so
        // the glow renders behind every player panel (and their card backs) but
        // still IN FRONT of the table background (which is an earlier sibling).
        private void PositionGlowLayerBehindPanels(RectTransform layer, Transform panelParent)
        {
            if (layer == null || panelParent == null)
                return;

            // Move out of the way first so the panel indices are clean, then
            // insert right before the earliest panel — idempotent across calls.
            layer.SetAsLastSibling();

            Image[] bgs = { HandPanelP1Bg, HandPanelP2Bg, HandPanelP3PartnerBg, HandPanelP4OpponentBg };
            int minIdx = int.MaxValue;
            foreach (var b in bgs)
            {
                if (b == null || b.transform.parent != panelParent) continue;
                int idx = b.transform.GetSiblingIndex();
                if (idx < minIdx) minIdx = idx;
            }

            if (minIdx == int.MaxValue)
                return; // no panels under this parent — leave it last

            layer.SetSiblingIndex(minIdx);
        }

        [Header("Manual Hand Layout")]
        private bool inputLocked = false;
        private readonly HashSet<Card> cardsMovingToDiscard = new HashSet<Card>();
        [Header("Card Counts")]
        public TMPro.TMP_Text Player1HandCountText;
        public TMPro.TMP_Text OpponentHandCountText;
        public TMPro.TMP_Text DeckCountText;
        // NEW
        public int HandTwoRowThreshold = 15;
        public float HandSecondRowYOffset = 140f;

        private bool professionalDeckRefillRunning = false;

        [Header("Meld Row Position")]







        [Header("Deck Visual UI")]
        public GameObject DealDeckImage;               // image shown during opening deal
        public TMPro.TMP_Text DealDeckCountText;       // count shown on that image

        [Header("Real Draw Deck UI")]
        public GameObject DrawDeckImage;               // image on the actual draw-deck button
        public TMPro.TMP_Text DrawDeckCountText;       // count on actual draw-deck button
        public RectTransform DrawDeckButtonAnchor;     // target anchor on draw button

        [Header("Deck Visual Animation")]
        public float DeckTransferToDrawButtonDuration = 0.30f;


        [SerializeField] bool _cardSetupDone = false;


        [Header("Multiplayer Meld Panels")]
        public Transform LocalMeldsPanel;
        public Transform OpponentMeldsPanel;
        public float MeldRowYPadding = 0f;
        [Header("Opening Deck Middle Anchor")]
        public RectTransform OpeningDealDeckMiddleAnchor;

        private Transform _dealDeckOriginalParent;
        private Vector2 _dealDeckOriginalAnchorMin;
        private Vector2 _dealDeckOriginalAnchorMax;
        private Vector2 _dealDeckOriginalPivot;
        private Vector2 _dealDeckOriginalAnchoredPos;
        private Vector2 _dealDeckOriginalSize;
        private Quaternion _dealDeckOriginalLocalRot;
        private Vector3 _dealDeckOriginalLocalScale;
        private bool _dealDeckPoseCached;
        [Header("2v2 Hand Panels")]
        public Transform HandPanelP3Partner;
        public Transform HandPanelP4Opponent;

        [Header("2v2 Shared Team Meld Panels")]
        public Transform LocalTeamMeldPanel;
        public Transform OpponentTeamMeldPanel;

        [Header("Performance")]
        [SerializeField] private bool ShowCardDebugText = false;

        private void SetCardDebugText(CardView cv, string text)
        {
            if (cv == null) return;
            cv.SetDebugText(ShowCardDebugText ? text : "");
        }
        private void RefreshTurnHandHighlight()
        {
            // Side player containers (left + right) only exist in 2v2 — hide
            // them entirely in 1v1 so the screen isn't cluttered with empty
            // avatars / hand strips that belong to seats nobody fills. Runs
            // every state refresh so a mode switch reflects immediately.
            ApplySidePlayerContainerVisibility();

            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            Image[] allPanels =
            {
                HandPanelP1Bg, HandPanelP2Bg, HandPanelP3PartnerBg, HandPanelP4OpponentBg
            };

            // Clear the TINT on every panel up front. (Glow is driven exactly ONCE
            // per panel below — toggling it off-then-on here would reset the
            // hugging-glow's ease state every refresh and make it snap.)
            foreach (var panel in allPanels)
                SetHandPanelTint(panel, false);

            if (openingDealRunning || GM.S.RoundEnded)
            {
                foreach (var panel in allPanels)
                    SetHandPanelGlow(panel, false);
                return;
            }

            int maxPlayers =
                Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo
                    ? 4
                    : 2;

            int playerCount = Mathf.Min(maxPlayers, GM.S.Players.Count);
            int current = GM.S.CurrentPlayerIndex;

            // Turn-timer gate: in multiplayer, the glow is shown only while the
            // active player's turn timer is actually running. Offline (no timer)
            // bypasses the gate so the glow still follows the active turn.
            bool timerGateOk =
                !GlowOnlyWhileTurnTimerRunning ||
                !Game.Managers.GameModeManager.IsMultiplayer ||
                _turnTimerActiveForGlow;

            // Glow: when AlwaysGlowHandPanels is on, every visible panel keeps a
            // permanent glow; otherwise only the active player's panel glows.
            // The glow is sized to HUG the player's actual card strip (not the
            // wide hit-test panel), so it stays tight around the cards whether
            // the hand is full or down to a couple of cards.
            //
            // Each panel gets a SINGLE SetHandPanelGlow call so the ease state is
            // preserved between refreshes (no off→on toggle → no snap).
            var glowedPanels = new HashSet<Image>();
            for (int i = 0; i < playerCount; i++)
            {
                bool glow = (AlwaysGlowHandPanels || (i == current)) && timerGateOk;

                RectTransform handRect = GetHandPanelForPlayer(i) as RectTransform;
                int handCount =
                    (GM.S.Players[i] != null && GM.S.Players[i].Hand != null)
                        ? GM.S.Players[i].Hand.Count
                        : 0;

                Image bg = GetHandPanelHighlightBg(i);
                SetHandPanelGlow(bg, glow, handRect, handCount, i);
                if (bg != null)
                    glowedPanels.Add(bg);
            }

            // Turn glow OFF only for panels not covered above (e.g. the unused
            // side panels in 1v1) — without touching the active panel's ease.
            foreach (var panel in allPanels)
            {
                if (panel != null && !glowedPanels.Contains(panel))
                    SetHandPanelGlow(panel, false);
            }

            // Tint: always marks ONLY whose turn it is, on top of the glow.
            if (current >= 0 && current < playerCount)
                SetHandPanelTint(GetHandPanelHighlightBg(current), true);
        }

        // Called by MultiplayerBridge when the turn timer starts/stops, so the
        // glow can appear/disappear in lock-step with the countdown (instead of
        // waiting for the next state refresh).
        public void SetTurnTimerActiveForGlow(bool running)
        {
            if (_turnTimerActiveForGlow == running)
                return;

            _turnTimerActiveForGlow = running;
            RefreshTurnHandHighlight();
        }

        // Hides the left + right side player containers in 1v1, shows them in
        // 2v2. The mode comes from IsFourPlayerLayoutActive() so this works in
        // both multiplayer (driven by server variant) and offline (driven by
        // GM.S.Players.Count). Called every state refresh so a mode change
        // takes effect immediately.
        private void ApplySidePlayerContainerVisibility()
        {
            bool show = IsFourPlayerLayoutActive();

            if (RightSidePlayerContainer != null && RightSidePlayerContainer.activeSelf != show)
                RightSidePlayerContainer.SetActive(show);

            if (LeftSidePlayerContainer != null && LeftSidePlayerContainer.activeSelf != show)
                LeftSidePlayerContainer.SetActive(show);
        }

        // Lazily creates N halo Images on the dedicated glow layer (which sits
        // behind all player panels), using the SAME sprite as the hand-panel
        // background. In hug mode each halo is positioned/sized over the card
        // strip; created once per panel and reused; hidden by default.
        private void EnsureGlowHaloLayers(Image bg)
        {
            if (bg == null || TurnHighlightGlowLayers <= 0)
                return;

            if (!_haloLayersByPanel.TryGetValue(bg, out var layers) || layers == null)
            {
                layers = new System.Collections.Generic.List<Image>();
                _haloLayersByPanel[bg] = layers;
            }

            // Already have enough — nothing to do.
            if (layers.Count >= TurnHighlightGlowLayers)
                return;

            // Halos live on a dedicated layer BEHIND all player panels, so they
            // can never cover any panel's card backs (the opponent panels are
            // masked ScrollRects whose content is the hand).
            Transform parent = GetOrCreateGlowLayer(bg.transform.parent);
            if (parent == null)
                return;

            var bgRT = bg.rectTransform;

            while (layers.Count < TurnHighlightGlowLayers)
            {
                var go = new GameObject(
                    $"{bg.name}_GlowHalo_{layers.Count}",
                    typeof(RectTransform),
                    typeof(CanvasRenderer),
                    typeof(Image),
                    typeof(UnityEngine.UI.LayoutElement));

                go.transform.SetParent(parent, false);

                var rt = (RectTransform)go.transform;
                rt.anchorMin = bgRT.anchorMin;
                rt.anchorMax = bgRT.anchorMax;
                rt.pivot = bgRT.pivot;
                rt.anchoredPosition = bgRT.anchoredPosition;
                rt.sizeDelta = bgRT.sizeDelta;

                var img = go.GetComponent<Image>();
                img.sprite = bg.sprite;
                img.type = bg.type;
                img.preserveAspect = bg.preserveAspect;
                img.raycastTarget = false;

                // Don't let layout groups (if any) push these around — they're
                // a purely visual overlay, not part of any flow layout.
                var le = go.GetComponent<UnityEngine.UI.LayoutElement>();
                le.ignoreLayout = true;

                go.SetActive(false);
                layers.Add(img);
            }
        }

        // Shows/hides + configures the halo layers around a panel. Each layer
        // grows by TurnHighlightGlowLayerScale^(i+1) and fades by
        // StartAlpha * Falloff^i, producing a smooth outward emission halo.
        private void ApplyGlowHaloLayers(Image bg, bool active, RectTransform handRect = null, int cardCount = 0, int playerIndex = -1)
        {
            if (bg == null)
                return;

            if (!_haloLayersByPanel.TryGetValue(bg, out var layers) || layers == null)
                return;

            // Decide whether to hug the card strip. We need a valid footprint;
            // otherwise we fall back to the panel-rect behavior below.
            Vector2 stripCenterLocal = Vector2.zero;
            Vector2 stripSizeLocal = Vector2.zero;
            bool hugCards =
                active &&
                GlowHugsCardStrip &&
                TryGetHandCardFootprintLocal(handRect, cardCount, out stripCenterLocal, out stripSizeLocal);

            // World pose + size of the card strip, used only when hugging.
            Vector3 stripWorldCenter = Vector3.zero;
            Quaternion stripWorldRot = Quaternion.identity;
            Vector2 stripBaseSize = Vector2.zero;   // in halo-parent local units
            if (hugCards)
                ComputeHugTargetPose(bg, handRect, stripCenterLocal, stripSizeLocal,
                    out stripWorldCenter, out stripWorldRot, out stripBaseSize);

            // Record / clear the smoothing target so Update() can ease the glow to
            // its new size & position as the hand grows or shrinks.
            if (hugCards)
            {
                if (!_glowHugByPanel.TryGetValue(bg, out var hug) || hug == null)
                {
                    hug = new GlowHugRuntime();
                    _glowHugByPanel[bg] = hug;
                }

                bool wasActive = hug.active;
                hug.active = true;
                hug.playerIndex = playerIndex;
                hug.handRect = handRect;
                hug.targetCenter = stripWorldCenter;
                hug.targetRot = stripWorldRot;
                hug.targetBaseSize = stripBaseSize;

                // Snap to target ONLY on a genuine activation (panel was off last
                // refresh), the very first time, or when smoothing is disabled.
                // While the panel STAYS active, keep the eased 'current' pose so a
                // growing/shrinking hand glides instead of snapping.
                if (!wasActive || !hug.hasCurrent || GlowResizeLerpSpeed <= 0f)
                {
                    hug.curCenter = stripWorldCenter;
                    hug.curRot = stripWorldRot;
                    hug.curBaseSize = stripBaseSize;
                    hug.hasCurrent = true;
                }

                // Use the (possibly mid-ease) current pose for this immediate apply;
                // Update() keeps easing it toward target on subsequent frames.
                stripWorldCenter = hug.curCenter;
                stripWorldRot = hug.curRot;
                stripBaseSize = hug.curBaseSize;
            }
            else if (_glowHugByPanel.TryGetValue(bg, out var hug) && hug != null)
            {
                // Not hugging this refresh (inactive turn, no cards, or feature
                // off) — stop easing. Mark inactive so the NEXT activation snaps
                // to the fresh target (no slide in from a stale pose).
                hug.active = false;
            }

            // SIMPLE (default) drives everything from Thickness (pixels the glow
            // spreads past the panel) + Intensity (brightness). This is robust:
            // it can't be silently disabled by a Layer Scale of 1.
            bool simple = TurnHighlightGlowSimpleMode;

            float growth = Mathf.Max(1f, TurnHighlightGlowLayerScale);
            float startA = simple
                ? Mathf.Clamp01(TurnHighlightGlowIntensity)
                : Mathf.Clamp01(TurnHighlightGlowStartAlpha);
            // A fixed, pleasant per-layer fade in simple mode so the glow always
            // fades softly to its outer edge (no opaque outer rings).
            float falloff = simple ? 0.62f : Mathf.Clamp01(TurnHighlightGlowAlphaFalloff);

            float thickness = Mathf.Max(0f, TurnHighlightGlowThicknessPixels);
            int layerCount = Mathf.Max(1, layers.Count);

            // Actual rendered pixel size of the panel — works even for stretch-
            // anchored panels — so we can convert "pixels of spread" into a scale.
            Vector2 panelSize = bg.rectTransform.rect.size;

            for (int i = 0; i < layers.Count; i++)
            {
                var halo = layers[i];
                if (halo == null) continue;

                if (!active)
                {
                    if (halo.gameObject.activeSelf) halo.gameObject.SetActive(false);
                    continue;
                }

                // Keep the sprite/type in sync in case the original was changed
                // at runtime (theme swap, etc.).
                halo.sprite = bg.sprite;
                halo.type = bg.type;
                halo.preserveAspect = bg.preserveAspect;

                var haloRT = halo.rectTransform;

                if (hugCards)
                {
                    // HUG MODE: drive the halo directly off the card strip's live
                    // world pose + size (here the smoothed 'current' pose), so the
                    // glow tracks the cards (not the wide hit-test panel).
                    ApplyHugGeometryToHalo(
                        haloRT, i, layerCount, stripWorldCenter, stripWorldRot, stripBaseSize);
                }
                else
                {
                    // PANEL MODE: RE-SYNC the halo's rect to the panel's CURRENT
                    // geometry every refresh so the glow tracks the panel, then
                    // grow outward via localScale.
                    var bgRT = bg.rectTransform;
                    haloRT.anchorMin = bgRT.anchorMin;
                    haloRT.anchorMax = bgRT.anchorMax;
                    haloRT.pivot = bgRT.pivot;
                    haloRT.anchoredPosition = bgRT.anchoredPosition;
                    haloRT.sizeDelta = bgRT.sizeDelta;
                    haloRT.localRotation = Quaternion.identity;

                    if (simple)
                    {
                        // Layer i spreads (i+1)/layerCount of the full thickness on
                        // every side. Convert that uniform pixel spread into a
                        // per-axis scale so the halo width is even all around,
                        // regardless of the panel's aspect ratio.
                        float spread = thickness * (i + 1) / layerCount;
                        float sx = panelSize.x > 1f ? (panelSize.x + 2f * spread) / panelSize.x : 1f;
                        float sy = panelSize.y > 1f ? (panelSize.y + 2f * spread) / panelSize.y : 1f;
                        haloRT.localScale = new Vector3(sx, sy, 1f);
                    }
                    else
                    {
                        float scale = Mathf.Pow(growth, i + 1);
                        haloRT.localScale = new Vector3(scale, scale, 1f);
                    }
                }

                float alpha = startA * Mathf.Pow(falloff, i);
                var c = TurnHighlightGlowColor;
                c.a = Mathf.Clamp01(alpha);
                halo.color = c;

                if (!halo.gameObject.activeSelf) halo.gameObject.SetActive(true);
            }
        }

        // Computes the world pose + halo-parent-local base size for a card strip's
        // footprint. Shared by the refresh-time apply and the per-frame Update()
        // re-targeting so the glow tracks the cards consistently.
        private void ComputeHugTargetPose(
            Image bg, RectTransform handRect, Vector2 centerLocal, Vector2 sizeLocal,
            out Vector3 worldCenter, out Quaternion worldRot, out Vector2 baseSize)
        {
            worldCenter = handRect.TransformPoint(centerLocal);
            worldRot = handRect.rotation;

            // Convert the strip size from handRect-local units into the halo
            // parent's local units (handles the cards panel and the glow layer
            // sitting under transforms with different scales).
            RectTransform haloParent = bg.transform.parent as RectTransform;
            float px = handRect.lossyScale.x != 0f && haloParent != null && haloParent.lossyScale.x != 0f
                ? handRect.lossyScale.x / haloParent.lossyScale.x : 1f;
            float py = handRect.lossyScale.y != 0f && haloParent != null && haloParent.lossyScale.y != 0f
                ? handRect.lossyScale.y / haloParent.lossyScale.y : 1f;

            float pad = Mathf.Max(0f, GlowCardStripPadding);
            baseSize = new Vector2(
                sizeLocal.x * px + 2f * pad,
                sizeLocal.y * py + 2f * pad);
        }

        // Positions/sizes one hug-mode halo layer for the given card-strip pose.
        // Shared by the refresh-time apply and the per-frame Update() easing so
        // both produce identical geometry.
        private void ApplyHugGeometryToHalo(
            RectTransform haloRT, int layerIndex, int layerCount,
            Vector3 center, Quaternion rot, Vector2 baseSize)
        {
            if (haloRT == null) return;

            float thickness = Mathf.Max(0f, TurnHighlightGlowThicknessPixels);
            float spread = thickness * (layerIndex + 1) / Mathf.Max(1, layerCount);

            haloRT.anchorMin = new Vector2(0.5f, 0.5f);
            haloRT.anchorMax = new Vector2(0.5f, 0.5f);
            haloRT.pivot = new Vector2(0.5f, 0.5f);
            haloRT.localScale = Vector3.one;
            haloRT.sizeDelta = new Vector2(baseSize.x + 2f * spread, baseSize.y + 2f * spread);
            haloRT.position = center;
            haloRT.rotation = rot;

            // Pin the halo to the canvas plane. Setting a WORLD position can carry
            // a Z offset from the card strip's transform; in a Screen Space-Camera
            // / World Space canvas a non-zero Z would draw the glow IN FRONT of the
            // cards (hiding the opponent's face-down backs). Zeroing local Z forces
            // render order to be purely hierarchy-based, so the glow stays behind
            // its panel's cards.
            Vector3 lp = haloRT.localPosition;
            lp.z = 0f;
            haloRT.localPosition = lp;
        }

        // Eases each active card-hugging glow toward its latest target pose every
        // frame, so the glow glides as the hand grows/shrinks rather than snapping.
        private void Update()
        {
            if (_glowHugByPanel.Count == 0 || GlowResizeLerpSpeed <= 0f)
                return;

            // Frame-rate-independent exponential smoothing (unscaled so it eases
            // even while gameplay is paused / input-locked).
            float t = 1f - Mathf.Exp(-GlowResizeLerpSpeed * Time.unscaledDeltaTime);

            foreach (var kv in _glowHugByPanel)
            {
                var bg = kv.Key;
                var hug = kv.Value;

                if (bg == null || hug == null || !hug.active || !hug.hasCurrent)
                    continue;

                if (!_haloLayersByPanel.TryGetValue(bg, out var layers) || layers == null)
                    continue;

                // LIVE re-target: recompute the card-strip footprint from the
                // current game state every frame. State pushes can be deferred
                // during draw/discard animations (suppressRefresh), so reading it
                // here keeps the glow growing/shrinking IN STEP with the cards as
                // they animate in and the remaining cards reflow.
                if (hug.handRect != null &&
                    GM != null && GM.S != null && GM.S.Players != null &&
                    hug.playerIndex >= 0 && hug.playerIndex < GM.S.Players.Count)
                {
                    var p = GM.S.Players[hug.playerIndex];
                    int n = (p != null && p.Hand != null) ? p.Hand.Count : 0;

                    if (TryGetHandCardFootprintLocal(hug.handRect, n, out var cL, out var sL))
                    {
                        ComputeHugTargetPose(bg, hug.handRect, cL, sL,
                            out hug.targetCenter, out hug.targetRot, out hug.targetBaseSize);
                    }
                }

                hug.curCenter = Vector3.Lerp(hug.curCenter, hug.targetCenter, t);
                hug.curRot = Quaternion.Slerp(hug.curRot, hug.targetRot, t);
                hug.curBaseSize = Vector2.Lerp(hug.curBaseSize, hug.targetBaseSize, t);

                int layerCount = Mathf.Max(1, layers.Count);
                for (int i = 0; i < layers.Count; i++)
                {
                    var halo = layers[i];
                    if (halo == null || !halo.gameObject.activeSelf)
                        continue;

                    ApplyHugGeometryToHalo(
                        halo.rectTransform, i, layerCount,
                        hug.curCenter, hug.curRot, hug.curBaseSize);
                }
            }
        }

        private Transform GetTeamMeldPanel(bool localTeam)
        {
            if (Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                if (localTeam && LocalTeamMeldPanel != null)
                    return LocalTeamMeldPanel;

                if (!localTeam && OpponentTeamMeldPanel != null)
                    return OpponentTeamMeldPanel;
            }

            return localTeam ? MeldsPanelP1 : MeldsPanelP2;
        }
        private void SetHandPanelHighlight(Image bg, bool active)
        {
            // Back-compat: drive both the tint and the glow together.
            SetHandPanelTint(bg, active);
            SetHandPanelGlow(bg, active);
        }

        // Turn TINT only — recolors the panel sprite to mark whose turn it is.
        private void SetHandPanelTint(Image bg, bool active)
        {
            if (bg == null) return;

            Color c = active ? ActiveHandColor : InactiveHandColor;
            c.a = active ? ActiveHandAlpha : InactiveHandAlpha;
            bg.color = c;
        }

        // Emission GLOW only — show/hide the halo siblings around the panel.
        // handRect + cardCount (optional) let the glow hug the live card strip
        // instead of the wide hit-test panel.
        private void SetHandPanelGlow(Image bg, bool on, RectTransform handRect = null, int cardCount = 0, int playerIndex = -1)
        {
            if (bg == null) return;

            // Build the halo siblings on demand the first time this panel needs
            // them, then show/hide + resize them to match the panel.
            if (on && TurnHighlightGlowLayers > 0)
                EnsureGlowHaloLayers(bg);

            ApplyGlowHaloLayers(bg, on, handRect, cardCount, playerIndex);
        }

        // Computes the live bounding box of a player's card strip in handRect-
        // LOCAL space (using the exact same layout math the cards use), so the
        // glow can be sized to hug the cards. Returns false if there are no cards
        // or no hand rect (caller falls back to the panel rect).
        private bool TryGetHandCardFootprintLocal(
            RectTransform handRect, int cardCount, out Vector2 centerLocal, out Vector2 sizeLocal)
        {
            centerLocal = Vector2.zero;
            sizeLocal = Vector2.zero;

            if (handRect == null || cardCount <= 0)
                return false;

            float cardW = GetHandCardWidthFor(handRect);
            float cardH = GetHandCardHeightFor(handRect);

            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;

            for (int idx = 0; idx < cardCount; idx++)
            {
                Vector2 p = GetHandSlotLocalPosition(handRect, cardCount, idx);
                if (p.x - cardW * 0.5f < minX) minX = p.x - cardW * 0.5f;
                if (p.x + cardW * 0.5f > maxX) maxX = p.x + cardW * 0.5f;
                if (p.y - cardH * 0.5f < minY) minY = p.y - cardH * 0.5f;
                if (p.y + cardH * 0.5f > maxY) maxY = p.y + cardH * 0.5f;
            }

            if (maxX < minX || maxY < minY)
                return false;

            centerLocal = new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
            sizeLocal = new Vector2(maxX - minX, maxY - minY);
            return true;
        }


        private Quaternion GetHandTargetWorldRotation(int playerIndex, RectTransform handRect)
        {
            if (handRect != null)
                return handRect.rotation;

            if (IsFourPlayerLayoutActive())
            {
                if (playerIndex == 1) return Quaternion.Euler(0f, 0f, -90f);
                if (playerIndex == 3) return Quaternion.Euler(0f, 0f, 90f);
            }

            return Quaternion.identity;
        }
        private RectTransform EnsureRuntimeAnimationLayer()
        {
            if (AnimationLayer != null)
                return AnimationLayer as RectTransform;

            Canvas canvas = GetComponentInParent<Canvas>();

            if (canvas == null)
                canvas = FindObjectOfType<Canvas>();

            if (canvas == null)
            {
                Debug.LogError("[UI] No Canvas found. Cannot create runtime animation layer.");
                return null;
            }

            GameObject layerGO = new GameObject(
                "RuntimeAnimationLayer",
                typeof(RectTransform),
                typeof(CanvasGroup)
            );

            RectTransform rt = layerGO.GetComponent<RectTransform>();
            rt.SetParent(canvas.transform, false);

            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;

            layerGO.transform.SetAsLastSibling();

            CanvasGroup cg = layerGO.GetComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            cg.interactable = false;

            AnimationLayer = rt;

            Debug.LogWarning("[UI] AnimationLayer was missing. Created RuntimeAnimationLayer automatically.");

            return rt;
        }
        private Transform GetInvisibleCardParkParent()
        {
            // Never park cards under HiddenCardPool if it can be visible in the scene.
            // In this project HiddenCardPool / DealFromAnchor can be on-screen.
            RectTransform layer = AnimationLayer as RectTransform;

            if (layer == null)
                layer = EnsureRuntimeAnimationLayer();

            if (layer != null)
                return layer;

            return transform;
        }

        private void ParkCardInvisible(RectTransform rt)
        {
            if (rt == null)
                return;

            KillTween(rt, false);

            Transform parent = GetInvisibleCardParkParent();

            if (parent != null)
                rt.SetParent(parent, false);

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(-99999f, -99999f);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;

            rt.gameObject.SetActive(false);
        }
        private void SetCardAsBack(GameObject go)
        {
            if (go == null) return;

            var cv = go.GetComponent<CardView>();
            if (cv != null && CardSprites != null && CardSprites.backSprite != null)

            {
                cv.SetSprite(CardSprites.backSprite);
                cv.SetSelected(false);
                cv.SetDebugText("");
            }
        }
        private void SetCardAsFront(GameObject go, Card card)
        {
            if (go == null || card == null) return;

            if (Game.Managers.MultiplayerBridge.IsServerHiddenCard(card))
            {
                SetCardAsBack(go);
                return;
            }

            var cv = go.GetComponent<CardView>();
            if (cv != null && CardSprites != null)
            {
                cv.SetSprite(CardSprites.Get(card));
                SetCardDebugText(cv, card.ToString());
            }
        }
        public void StartOpeningDeal()
        {
            if (openingDealRunning || GM == null || GM.S == null) return;
            StartCoroutine(OpenDealCoroutine());
        }
        private Image GetHandPanelHighlightBg(int playerIndex)
        {
            if (playerIndex == 0)
                return HandPanelP1Bg; // bottom local

            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                if (playerIndex == 1)
                    return HandPanelP2Bg; // right opponent

                if (playerIndex == 2)
                    return HandPanelP3PartnerBg; // top partner

                if (playerIndex == 3)
                    return HandPanelP4OpponentBg; // left opponent
            }

            // 1v1:
            // playerIndex 1 is opponent, and opponent is shown on TOP panel.
            if (playerIndex == 1)
            {
                if (HandPanelP3PartnerBg != null)
                    return HandPanelP3PartnerBg;

                return HandPanelP2Bg;
            }

            return null;
        }
        private IEnumerator OpenDealCoroutine()
        {
            openingDealRunning = true;
            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            selected.Clear();
            ResetAllUIHandOrdersFromGameState();
            Refresh();
            SetDeckVisualVisible(true, false);
            RefreshDeckVisualCount();

            if (Pot1Image != null) Pot1Image.SetActive(false);
            if (Pot2Image != null) Pot2Image.SetActive(false);

            yield return new WaitForSecondsRealtime(OpeningStartDelay);

            // -------------------------
            // 1) Toss cards simultaneously
            // -------------------------
            Card tossP1 = GM.DrawRawCard();
            Card tossP2 = GM.DrawRawCard();

            // Resolve a TIE in code (no repeated on-screen toss): if both cards have
            // the same value (e.g. both 9), draw a fresh pair until one is higher, so
            // only the DECISIVE pair is ever animated and the player sees a single
            // toss with a clear winner. Toss cards are burned from the stock as
            // before (the deck has ample spare cards); the safety cap prevents any
            // loop if the deck somehow runs dry.
            int tossTieGuard = 0;
            while (tossP1 != null && tossP2 != null &&
                   GM.CompareCardsForOpening(tossP1, tossP2) == 0 &&
                   tossTieGuard++ < 20)
            {
                AppendLog($"Toss tie ({tossP1} vs {tossP2}) — re-tossing.");
                tossP1 = GM.DrawRawCard();
                tossP2 = GM.DrawRawCard();
            }

            GameObject tossGO1 = null;
            GameObject tossGO2 = null;

            if (tossP1 != null)
            {
                tossGO1 = GetOrCreateCardGO(tossP1);
                AnimateCardFromDeckToAnchor(
                    tossGO1,
                    TossAnchorP1,
                    TossCardMoveDuration,
                    true
                ).Forget();
            }

            if (tossP2 != null)
            {
                tossGO2 = GetOrCreateCardGO(tossP2);
                AnimateCardFromDeckToAnchor(
                    tossGO2,
                    TossAnchorP2,
                    TossCardMoveDuration,
                    true
                ).Forget();
            }

            // Wait for both to finish
            yield return new WaitForSecondsRealtime(TossCardMoveDuration);
            yield return new WaitForSecondsRealtime(TossPauseAfterReveal);

            int cmp = GM.CompareCardsForOpening(tossP1, tossP2);
            if (cmp >= 0)
            {
                GM.SetStartingPlayer(0);
                AppendLog($"Toss: {tossP1} vs {tossP2} -> Player 1 starts");
            }
            else
            {
                GM.SetStartingPlayer(1);
                AppendLog($"Toss: {tossP1} vs {tossP2} -> Player 2 starts");
            }

            // -------------------------
            // 2) Destroy toss cards simultaneously
            // -------------------------
            if (tossGO1 != null)
                AnimateAndDestroyTossCard(tossGO1, TossDestroyDuration).Forget();

            if (tossGO2 != null)
                AnimateAndDestroyTossCard(tossGO2, TossDestroyDuration).Forget();

            // Wait for both to finish
            yield return new WaitForSecondsRealtime(TossDestroyDuration);
            yield return new WaitForSecondsRealtime(TossDestroyPause);

            // -------------------------
            // 3) Real deal to hands
            // -------------------------
            int p1Count = 0;
            int p2Count = 0;

            while (p1Count < GM.S.Rules.HandSize || p2Count < GM.S.Rules.HandSize)
            {
                if (p1Count < GM.S.Rules.HandSize)
                {
                    var c = GM.DealCardToPlayer(0, false);
                    if (c != null)
                    {
                        p1Count++;
                        RefreshDeckVisualCount();

                        StartCoroutine(
                            AnimateOpeningCardToHand(c, 0, p1Count - 1, p1Count, RealDealMoveDuration)
                        );

                        yield return new WaitForSecondsRealtime(ScaledDuration(RealDealGap));
                    }
                }

                if (p2Count < GM.S.Rules.HandSize)
                {
                    var c = GM.DealCardToPlayer(1, false);
                    if (c != null)
                    {
                        p2Count++;
                        RefreshDeckVisualCount();

                        StartCoroutine(
                            AnimateOpeningCardToHand(c, 1, p2Count - 1, p2Count, RealDealMoveDuration)
                        );

                        yield return new WaitForSecondsRealtime(ScaledDuration(RealDealGap));
                    }
                }
            }

            // -------------------------
            // 4) Pots
            // -------------------------
            ResetPotVisual(Pot1Image);
            ResetPotVisual(Pot2Image);
            potACardsUI.Clear();
            potBCardsUI.Clear();

            for (int i = 0; i < GM.S.Rules.PotSize; i++)
            {
                var c = GM.DealCardToPot(true);
                if (c != null)
                {
                    RefreshDeckVisualCount();
                    var go = GetOrCreateCardGO(c);
                    if (go != null)
                    {
                        StartCoroutine(
                            AnimateCardFromDeckToPot(go, PotAnchor1, potACardsUI, c, PotDealMoveDuration)
                        );

                        float stagger = ScaledDuration(PotDealMoveDuration * PotDealStartNormalized);
                        yield return new WaitForSecondsRealtime(stagger);
                    }
                }
            }

            for (int i = 0; i < GM.S.Rules.PotSize; i++)
            {
                var c = GM.DealCardToPot(false);
                if (c != null)
                {
                    RefreshDeckVisualCount();
                    var go = GetOrCreateCardGO(c);
                    if (go != null)
                    {
                        StartCoroutine(
                            AnimateCardFromDeckToPot(go, PotAnchor2, potBCardsUI, c, PotDealMoveDuration)
                        );

                        float stagger = ScaledDuration(PotDealMoveDuration * PotDealStartNormalized);
                        yield return new WaitForSecondsRealtime(stagger);
                    }
                }
            }

            // -------------------------
            // 5) Real initial discard only
            // -------------------------
            var firstDiscard = GM.CreateInitialDiscard();
            if (firstDiscard != null)
            {
                var discardGO = GetOrCreateCardGO(firstDiscard);
                if (discardGO != null)
                {
                    yield return AnimateSpecificCardToDiscard(
                        discardGO,
                        GM.S.Discard.Cards.Count - 1,
                        InitialDiscardMoveDuration
                    ).ToCoroutine();
                }
            }

            while (animating.Count > 0)
                yield return null;

            yield return null;

            uiHandOrder[0] = GM.S.Players[0].Hand.ToList();
            uiHandOrder[1] = GM.S.Players[1].Hand.ToList();

            SyncHands(GM.S);

            yield return StartCoroutine(AnimateOpeningDeckToDrawButton());

            openingDealRunning = false;
            EndSuppressedRefresh();

            _cardSetupDone = true;
        }
        private int GetPlayerIndexForHandPanel(Transform handPanel)
        {
            if (handPanel == null)
                return 0;

            if (handPanel == HandPanelP1)
                return 0;

            bool fourPlayer = IsFourPlayerLayoutActive();

            if (fourPlayer)
            {
                if (handPanel == HandPanelP2)
                    return 1;

                if (handPanel == HandPanelP3Partner)
                    return 2;

                if (handPanel == HandPanelP4Opponent)
                    return 3;
            }
            else
            {
                // 1v1 top opponent panel.
                if (handPanel == HandPanelP3Partner)
                    return 1;

                // fallback if top panel is not assigned
                if (handPanel == HandPanelP2)
                    return 1;
            }

            return 0;
        }
        private IEnumerator AnimateOpeningDeckToDrawButton()
        {
            SetFinalDrawDeckSpriteVisible(false);
            if (DealDeckImage == null || DrawDeckButtonAnchor == null)
            {
                SetDeckVisualVisible(false, true);
                RefreshDeckVisualCount();
                DeckAnchor = DrawDeckButtonAnchor != null ? DrawDeckButtonAnchor : DeckAnchor;
                yield break;
            }

            var rt = DealDeckImage.GetComponent<RectTransform>();
            if (rt == null)
            {
                SetDeckVisualVisible(false, true);
                RefreshDeckVisualCount();
                DeckAnchor = DrawDeckButtonAnchor != null ? DrawDeckButtonAnchor : DeckAnchor;
                yield break;
            }

            Transform originalParent = rt.parent;
            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;
            Vector2 startSize = rt.sizeDelta;
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetDrawDeckButtonTargetSize();

            Vector2 endSize = GetDrawDeckButtonTargetSize();

            rt.SetParent(AnimationLayer != null ? AnimationLayer : originalParent, true);
            rt.position = startPos;
            rt.rotation = startRot;
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;

            Vector3 startScale = Vector3.one;
            Vector3 endScale = new Vector3(
                endSize.x / Mathf.Max(0.0001f, startSize.x),
                endSize.y / Mathf.Max(0.0001f, startSize.y),
                1f
            );

            yield return AnimateGenericToRotation(
                rt,
                DrawDeckButtonAnchor.position,
                DrawDeckButtonAnchor.rotation,
                DeckTransferCurveData.DesiredDuration,
                DeckTransferCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.DeckTransfer
            ).ToCoroutine();

            SetDeckVisualVisible(false, true);
            RefreshDeckVisualCount();

            DeckAnchor = DrawDeckButtonAnchor;

            // Important:
            // Reset DealDeckImage back to the middle while hidden,
            // so the next toss/deal does not start from the draw-deck button.
            ResetOpeningDealDeckPose();

            // Hide opening middle deck first.
            if (DealDeckImage != null)
                DealDeckImage.SetActive(false);

            if (DealDeckCountText != null)
                DealDeckCountText.gameObject.SetActive(false);

            // Now show final draw deck.
            SetFinalDrawDeckSpriteVisible(true);
            RefreshDeckVisualCount();

            DeckAnchor = DrawDeckButtonAnchor;

            // Reset opening deck back to middle while hidden for next round/reconnect.
            ResetOpeningDealDeckPose();
        }
        public bool AnimateMultiplayerPotAward(int targetPlayerIndex, int potIndex, int cardCount)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            if (cardCount <= 0)
            {
                Debug.LogWarning("[UI] AnimateMultiplayerPotAward ignored — cardCount <= 0");
                return false;
            }

            if (targetPlayerIndex < 0 || targetPlayerIndex > 1)
            {
                Debug.LogWarning($"[UI] AnimateMultiplayerPotAward ignored — invalid targetPlayerIndex={targetPlayerIndex}");
                return false;
            }

            bool tookPotA = potIndex == 0;
            bool tookPotB = potIndex == 1;

            if (!tookPotA && !tookPotB)
            {
                Debug.LogWarning($"[UI] AnimateMultiplayerPotAward ignored — invalid potIndex={potIndex}");
                return false;
            }

            Debug.Log(
                $"[UI] AnimateMultiplayerPotAward targetPlayer={targetPlayerIndex} " +
                $"potIndex={potIndex} cardCount={cardCount}"
            );

            // Reuse the same visual path as offline pot award.
            HandlePotAwardVisuals(tookPotA, tookPotB, targetPlayerIndex);

            return true;
        }

        // Multiplayer fallback: when the backend doesn't tell us WHICH pot was
        // taken, infer it from the UI's own pot-card lists. A pot that is now
        // marked Taken but still has its dealt card GOs in potX CardsUI is the
        // one that was just picked up — animate those cards to the player.
        public bool AnimateMultiplayerPotAwardAuto(int targetPlayerIndex, int cardCountHint)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            if (GM == null || GM.S == null)
                return false;

            if (targetPlayerIndex < 0 || targetPlayerIndex > 1)
                return false;

            if (GM.S.PotA != null && GM.S.PotA.Taken && potACardsUI.Count > 0)
                return AnimateMultiplayerPotAward(targetPlayerIndex, 0, Mathf.Max(1, potACardsUI.Count));

            if (GM.S.PotB != null && GM.S.PotB.Taken && potBCardsUI.Count > 0)
                return AnimateMultiplayerPotAward(targetPlayerIndex, 1, Mathf.Max(1, potBCardsUI.Count));

            return false;
        }

        // Local pot pickup in multiplayer. The face-down pot PLACEHOLDER cards
        // aren't the real cards — the real pot cards have just entered the local
        // hand via server state. So animate THOSE real cards flying from the pot
        // anchor to their hand slots (same visual as offline). Without this the
        // cards just snapped into the hand with no animation.
        public bool AnimateLocalPotCardsToHand(System.Collections.Generic.List<Card> realCards)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            if (realCards == null || realCards.Count == 0)
                return false;

            if (GM == null || GM.S == null)
                return false;

            RectTransform anchor;

            if (GM.S.PotA != null && GM.S.PotA.Taken && potACardsUI.Count > 0)
            {
                anchor = PotAnchor1;
                StartCoroutine(AnimateAndDestroyPotImage(Pot1Image, PotDestroyDuration));
                potACardsUI.Clear();
            }
            else if (GM.S.PotB != null && GM.S.PotB.Taken && potBCardsUI.Count > 0)
            {
                anchor = PotAnchor2;
                StartCoroutine(AnimateAndDestroyPotImage(Pot2Image, PotDestroyDuration));
                potBCardsUI.Clear();
            }
            else
            {
                // Pot visuals already consumed — still fly from a sensible anchor.
                anchor = (GM.S.PotB != null && GM.S.PotB.Taken) ? PotAnchor2 : PotAnchor1;
            }

            if (anchor == null)
                return false;

            // Animate the REAL local-hand cards (playerIndex 0) from the pot
            // anchor to their hand slots.
            AnimatePotCardsToHand(realCards, anchor, 0);
            return true;
        }
        private void SetDeckVisualVisible(bool openingDeckVisible, bool drawDeckVisible)
        {
            if (DealDeckImage != null)
                DealDeckImage.SetActive(openingDeckVisible);

            if (DealDeckCountText != null)
                DealDeckCountText.gameObject.SetActive(openingDeckVisible);

            if (DrawDeckImage != null)
                DrawDeckImage.SetActive(drawDeckVisible);

            if (DrawDeckCountText != null)
                DrawDeckCountText.gameObject.SetActive(drawDeckVisible);
        }

        private void RefreshDeckVisualCount()
        {
            int deckCount = 0;

            if (GM != null && GM.S != null && GM.S.Deck != null)
                deckCount = GM.S.Deck.Count;

            if (DealDeckCountText != null)
                DealDeckCountText.text = deckCount.ToString();

            if (DrawDeckCountText != null)
                DrawDeckCountText.text = deckCount.ToString();
        }

        private void RefreshPotVisualVisibility()
        {
            if (GM == null || GM.S == null) return;

            if (Pot1Image != null)
                Pot1Image.SetActive(!GM.S.PotA.Taken && potACardsUI.Count > 0);

            if (Pot2Image != null)
                Pot2Image.SetActive(!GM.S.PotB.Taken && potBCardsUI.Count > 0);
        }
        private void RefreshCardCountLabels(BuracoGameState S)
        {
            if (S == null || S.Players == null) return;

            // Player 1 hand count
            if (Player1HandCountText != null)
            {
                int count = 0;

                if (S.Players.Count > 0 && S.Players[0] != null && S.Players[0].Hand != null)
                    count = S.Players[0].Hand.Count;

                Player1HandCountText.text = count.ToString();
                Player1HandCountText.gameObject.SetActive(true);
            }

            // Player 2 / opponent hand count
            if (OpponentHandCountText != null)
            {
                int count = 0;

                if (S.Players.Count > 1 && S.Players[1] != null && S.Players[1].Hand != null)
                    count = S.Players[1].Hand.Count;

                OpponentHandCountText.text = count.ToString();
                OpponentHandCountText.gameObject.SetActive(true);
            }

            // Deck count
            if (DeckCountText != null)
            {
                int deckCount = (S.Deck != null) ? S.Deck.Count : 0;
                DeckCountText.text = deckCount.ToString();
                DeckCountText.gameObject.SetActive(true);
            }
        }
        private bool IsCardStillHiddenInPot(Card card)
        {
            if (card == null || GM == null || GM.S == null) return false;

            bool inPotAHidden = !GM.S.PotA.Taken && potACardsUI.Contains(card);
            bool inPotBHidden = !GM.S.PotB.Taken && potBCardsUI.Contains(card);

            return inPotAHidden || inPotBHidden;
        }
        private void AnimatePotCardsToHand(List<Card> potCards, RectTransform sourceAnchor, int playerIndex)
        {
            if (potCards == null || potCards.Count == 0 || GM == null || GM.S == null) return;

            Transform handPanel = (playerIndex == 0) ? HandPanelP1 : HandPanelP2;
            if (handPanel == null) return;

            var uiOrder = GetOrCreateUIHandOrder(playerIndex, GM.S.Players[playerIndex].Hand);

            foreach (var card in potCards)
            {
                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                go.SetActive(true);
                SetCardAsFront(go, card);

                var rt = go.GetComponent<RectTransform>();
                if (rt != null && sourceAnchor != null && AnimationLayer != null)
                {
                    rt.SetParent(AnimationLayer, true);
                    rt.position = sourceAnchor.position;
                    rt.rotation = sourceAnchor.rotation;
                    rt.localScale = Vector3.one;
                    rt.sizeDelta = GetHandTargetSize();
                }

                int targetIndex = uiOrder.IndexOf(card);
                if (targetIndex < 0) targetIndex = uiOrder.Count - 1;

                AnimateCardToHandSlot(go, handPanel, targetIndex, uiOrder.Count, PotToHandCurveData.DesiredDuration, PotToHandCurveData.Curve).Forget();
            }
        }
        private void HandlePotAwardVisuals(bool tookPotA, bool tookPotB, int playerIndex)
        {
            if (tookPotA)
            {
                StartCoroutine(AnimateAndDestroyPotImage(Pot1Image, PotDestroyDuration));
                AnimatePotCardsToHand(potACardsUI, PotAnchor1, playerIndex);
                potACardsUI.Clear();
            }

            if (tookPotB)
            {
                StartCoroutine(AnimateAndDestroyPotImage(Pot2Image, PotDestroyDuration));
                AnimatePotCardsToHand(potBCardsUI, PotAnchor2, playerIndex);
                potBCardsUI.Clear();
            }
        }
        private async UniTask AnimateAndDestroyTossCard(GameObject cardGO, float duration)
        {
            if (cardGO == null) return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null)
            {
                Destroy(cardGO);
                return;
            }

            var cg = cardGO.GetComponent<CanvasGroup>();
            if (cg == null) cg = cardGO.AddComponent<CanvasGroup>();

            Vector2 size = GetCurrentCardSize(rt);
            if (size.x <= 0.001f || size.y <= 0.001f)
                size = GetHandTargetSize();

            await AnimateGeneric(
                rt,
                rt.position,
                TossDestroyCurveData.DesiredDuration,
                TossDestroyCurveData.Curve,
                size,
                size,
                0f,
                per => cg.alpha = Mathf.Lerp(1f, 0f, per)
            );

            var cv = cardGO.GetComponent<CardView>();
            if (cv != null && cv.Card != null)
                cardViews.Remove(cv.Card);

            Destroy(cardGO);
        }

        private async UniTask AnimateCardFromDeckToAnchor(
            GameObject cardGO,
            RectTransform targetAnchor,
            float duration,
            bool faceUp = true)
        {

            Debug.Log("Toss is finally revealed");
            if (cardGO == null || targetAnchor == null || DeckAnchor == null || AnimationLayer == null)
                return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            var cv = cardGO.GetComponent<CardView>();
            if (cv != null && faceUp && CardSprites != null && cv.Card != null)
                cv.SetSprite(CardSprites.Get(cv.Card));

            rt.SetParent(AnimationLayer, true);
            rt.position = DeckAnchor.position;
            rt.rotation = DeckAnchor.rotation;
            rt.localScale = Vector3.one;
            rt.sizeDelta = GetHandTargetSize();

            await AnimateGenericToRotation(
                rt,
                targetAnchor.position,
                targetAnchor.rotation,
                duration,
                DefaultMoveCurve,
                rt.sizeDelta,
                rt.sizeDelta,
                CardAnimationType.TossReveal
            );

            rt.SetParent(targetAnchor, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
        }

        private async UniTask AnimateSpecificCardToDiscard(GameObject cardGO, int discardIndex, float duration)
        {
            if (cardGO == null || DiscardPanel == null || AnimationLayer == null)
                return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            Vector2 startSize = GetHandTargetSize();
            Vector2 endSize = GetDiscardTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            if (DeckAnchor != null)
            {
                rt.position = DeckAnchor.position;
                rt.rotation = DeckAnchor.rotation;
            }

            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;

            Vector3 endWorldPos = GetExactDiscardTargetWorldPosition((RectTransform)DiscardPanel, discardIndex);
            Quaternion endWorldRot = ((RectTransform)DiscardPanel).rotation;

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                endWorldRot,
                DiscardCurveData.DesiredDuration,
                DiscardCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.DeckToDiscard
            );

            PlaceCardInDiscardWithoutPop(rt, discardIndex);
            ApplyCardInteractivityForParent(rt.gameObject, DiscardPanel);
            AnimateDiscardPileReflow(DiscardReflowDuration, rt);
        }

        private IEnumerator AnimateOpeningCardToHand(
     Card card,
     int playerIndex,
     int cardIndex,
     int totalCount,
     float moveDuration)
        {
            if (card == null)
                yield break;

            Transform handPanel = GetHandPanelForPlayer(playerIndex);
            if (handPanel == null)
                yield break;

            RectTransform handRect = handPanel as RectTransform;
            if (handRect == null)
                yield break;

            GameObject cardGO = GetOrCreateCardGO(card);
            if (cardGO == null)
                yield break;

            // Opening/mobile fix:
            // HideAllCardViewsForOpening() disables cards before deal animation.
            // Re-enable only this card right before it flies from deck.
            cardGO.SetActive(true);

            if (ShouldShowHandFaceDown(playerIndex))
                SetCardAsBack(cardGO);
            else
                SetCardAsFront(cardGO, card);

            RectTransform rt = cardGO.GetComponent<RectTransform>();
            if (rt == null)
                yield break;

            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            RectTransform startAnchor =
                DeckAnchor != null
                    ? DeckAnchor
                    : OpeningDealDeckMiddleAnchor != null
                        ? OpeningDealDeckMiddleAnchor
                        : DrawDeckButtonAnchor;

            if (animLayer == null || startAnchor == null)
            {
                Debug.LogError(
                    $"[UI] Cannot animate opening card to hand. " +
                    $"animLayer null={animLayer == null}, startAnchor null={startAnchor == null}"
                );
                yield break;
            }

            Vector2 startSize = GetOpeningDealSourceSize();
            // Opening deal animation lands each card in its destination hand.
            // For opponents (top / left / right), use OpponentHandCardWidth /
            // Height so the card shrinks to the correct strip size during
            // flight; otherwise the card pops to the smaller opponent slot
            // size on landing after running the whole animation at local-hand
            // size — visible as a one-frame "snap" after every opening card.
            Vector2 endSize = new Vector2(
                GetHandCardWidthFor(handRect),
                GetHandCardHeightFor(handRect)
            );

            // Always force card to start from deck/animation layer.
            // This prevents Android/build one-frame pop in the final hand.
            rt.SetParent(animLayer, true);
            rt.position = startAnchor.position;
            rt.rotation = startAnchor.rotation;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;
            rt.SetAsLastSibling();

            Canvas.ForceUpdateCanvases();
            yield return null;

            int fixedIndex = cardIndex;

            Vector3 endWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                rt,
                handRect,
                totalCount,
                fixedIndex,
                endSize
            );

            Quaternion endWorldRot = GetHandTargetWorldRotation(playerIndex, handRect);

            yield return AnimateGenericToRotation(
                rt,
                endWorldPos,
                endWorldRot,
                moveDuration,
                DefaultMoveCurve,
                startSize,
                endSize,
                CardAnimationType.DeckToHand
            ).ToCoroutine();

            // Snap into final real hand layout after flying animation completes.
            rt.SetParent(handRect, false);
            SetupCardRectForHand(rt);

            rt.anchoredPosition = GetHandSlotLocalPosition(
                handRect,
                totalCount,
                fixedIndex
            );

            // Parent hand panel already owns rotation, so local rotation should be clean.
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.sizeDelta = endSize;
            rt.SetSiblingIndex(fixedIndex);

            if (ShouldShowHandFaceDown(playerIndex))
                SetCardAsBack(cardGO);
            else
                SetCardAsFront(cardGO, card);

            ApplyCardInteractivityForParent(rt.gameObject, handRect);
        }
        private bool TryFindCardOwnerInHand(Card card, out int ownerPlayerIndex)
        {
            ownerPlayerIndex = -1;

            if (card == null || GM == null || GM.S == null || GM.S.Players == null)
                return false;

            for (int i = 0; i < GM.S.Players.Count; i++)
            {
                var p = GM.S.Players[i];
                if (p != null && p.Hand != null && p.Hand.Contains(card))
                {
                    ownerPlayerIndex = i;
                    return true;
                }
            }

            return false;
        }
        private async UniTask AnimateCardFromDeckToDiscard(GameObject cardGO, int discardIndex)
        {
            if (cardGO == null || DiscardPanel == null || AnimationLayer == null) return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            KillTween(rt, false);

            Vector2 startSize = GetCurrentCardSize(rt);
            Vector2 endSize = GetDiscardTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;

            Vector3 endWorldPos = GetExactDiscardTargetWorldPosition((RectTransform)DiscardPanel, discardIndex);
            Quaternion endWorldRot = ((RectTransform)DiscardPanel).rotation;

            Vector3 startScale = Vector3.one;
            Vector3 endScale = new Vector3(
                endSize.x / Mathf.Max(0.0001f, startSize.x),
                endSize.y / Mathf.Max(0.0001f, startSize.y),
                1f
            );

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                endWorldRot,
                DiscardCurveData.DesiredDuration,
                DiscardCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.DeckToDiscard
            );

            PlaceCardInDiscardWithoutPop(rt, discardIndex);
            ApplyCardInteractivityForParent(rt.gameObject, DiscardPanel);
            AnimateDiscardPileReflow(DiscardReflowDuration, rt);
        }



        private List<Card> GetOrCreateUIHandOrder(int playerIndex, List<Card> actualHand)
        {
            if (!uiHandOrder.TryGetValue(playerIndex, out var order) || order == null)
            {
                order = new List<Card>();
                uiHandOrder[playerIndex] = order;
            }

            // remove cards no longer in real hand
            order.RemoveAll(c => c == null || actualHand == null || !actualHand.Contains(c));

            // append newly added cards at the end. Skip cards that are currently
            // being optimistically discarded — in multiplayer the card still lives in
            // actualHand until the server responds, but re-adding it here would
            // re-introduce it at the rightmost hand slot during reflow.
            if (actualHand != null)
            {
                foreach (var c in actualHand)
                {
                    if (c == null || order.Contains(c))
                        continue;
                    if (cardsMovingToDiscard.Contains(c) || cardsForcedToDiscardAnimation.Contains(c))
                        continue;
                    order.Add(c);
                }
            }

            return order;
        }

        private void RemoveCardFromAllUIOrders(Card card)
        {
            if (card == null) return;

            foreach (var kv in uiHandOrder)
                kv.Value?.Remove(card);
        }

        private void ResetAllUIHandOrdersFromGameState()
        {
            uiHandOrder.Clear();

            if (GM == null || GM.S == null || GM.S.Players == null) return;

            for (int i = 0; i < GM.S.Players.Count; i++)
            {
                var p = GM.S.Players[i];
                uiHandOrder[i] = (p != null && p.Hand != null) ? new List<Card>(p.Hand) : new List<Card>();
            }
        }














        private void SetupCardRectForHand(RectTransform rt)
        {
            if (rt == null) return;

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            // Opponent hand panels use a smaller card size so their face-down
            // strip stays compact. We look at the rect's current parent — every
            // caller of this function parents the card to the target hand panel
            // first (see SnapCardToHandSlot, AnimateCardInHandToSlot, etc.) so
            // rt.parent is the authoritative answer here.
            RectTransform parentRect = rt.parent as RectTransform;
            bool opponent = IsOpponentHandRect(parentRect);

            float w = opponent ? OpponentHandCardWidth : HandCardWidth;
            float h = opponent ? OpponentHandCardHeight : HandCardHeight;
            rt.sizeDelta = new Vector2(w, h);
        }


        private void SnapCardToHandSlot(GameObject go, Transform handPanel, int index, int cardCount)
        {
            if (go == null || handPanel == null) return;

            var rt = go.GetComponent<RectTransform>();
            var handRect = handPanel as RectTransform;
            if (rt == null || handRect == null) return;

            // A card GO can arrive here SetActive(false) if it was hidden by the
            // pickup-discard animation. Re-enable it so the hand slot isn't empty.
            if (!go.activeSelf) go.SetActive(true);

            rt.SetParent(handPanel, false);

            // Hard reset any leftover animation effects from wobble / hot rotation
            ResetCardVisualEffectsImmediate(rt);

            SetupCardRectForHand(rt);
            rt.anchoredPosition = GetHandSlotLocalPosition(handRect, cardCount, index);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(index);
        }

        private async UniTask AnimateCardInHandToSlot(
    RectTransform rt,
    RectTransform handRect,
    int index,
    int cardCount,
    float duration)
        {
            if (rt == null || handRect == null)
                return;

            KillTween(rt, false);

            int ownerPlayerIndex = GetPlayerIndexForHandPanel(handRect);

            // Target hand sizing — opponent hands use a smaller card so the
            // strip stays compact. Without this the card would visually pop
            // to local-hand size during the reflow tween.
            Vector2 endSize = new Vector2(
                GetHandCardWidthFor(handRect),
                GetHandCardHeightFor(handRect)
            );

            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = endSize;

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            Vector2 targetLocal = GetHandSlotLocalPosition(handRect, cardCount, index);
            Vector3 targetWorld = handRect.TransformPoint(new Vector3(targetLocal.x, targetLocal.y, 0f));

            await AnimateGenericToRotation(
                rt,
                targetWorld,
                GetHandTargetWorldRotation(ownerPlayerIndex, handRect),
                duration,
                DefaultMoveCurve,
                startSize,
                endSize,
                CardAnimationType.HandReflow
            );

            if (rt == null)
                return;

            var cv = rt.GetComponent<CardView>();
            if (cv != null && cv.Card != null)
            {
                if (cardsMovingToDiscard.Contains(cv.Card) || cardsForcedToDiscardAnimation.Contains(cv.Card))
                    return;
            }

            rt.sizeDelta = endSize;
            rt.SetSiblingIndex(index);
            rt.anchoredPosition = targetLocal;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
        }

        private void AnimateHandToCurrentOrder(
            Transform handPanel,
            int playerIndex,
            List<Card> actualHand,
            float duration = -1f,
            Card exceptCard = null)
        {
            if (handPanel == null || actualHand == null) return;
            if (duration < 0f) duration = HandReflowDuration;

            var handRect = handPanel as RectTransform;
            if (handRect == null) return;

            var displayOrder = GetOrCreateUIHandOrder(playerIndex, actualHand);
            int count = displayOrder.Count;
            bool isCurrentPlayer = (GM != null && GM.S != null && GM.S.CurrentPlayerIndex == playerIndex);

            for (int i = 0; i < count; i++)
            {
                var card = displayOrder[i];
                if (card == null) continue;
                if (exceptCard != null && card == exceptCard) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                go.SetActive(true);
                SetCardAsFront(go, card);

                if (rt.parent != handPanel)
                {
                    SetRectTransformWithoutVisualJump(
                        rt,
                        handRect,
                        new Vector2(0.5f, 0.5f),
                        new Vector2(0.5f, 0.5f),
                        new Vector2(0.5f, 0.5f),
                        GetHandTargetSize()
                    );
                }
                else
                {
                    SetupCardRectForHand(rt);
                }

                AnimateCardInHandToSlot(rt, handRect, i, count, duration).Forget();

                UpdateCardVisual(go, card, isCurrentPlayer);
                ApplyCardInteractivityForParent(go, handPanel);
            }
        }

        private void AnimateHandToPredictedCount(
            Transform handPanel,
            int playerIndex,
            List<Card> actualHand,
            int predictedCardCount,
            float duration = -1f)
        {
            if (handPanel == null || actualHand == null) return;
            if (duration < 0f) duration = HandReflowDuration;

            var handRect = handPanel as RectTransform;
            if (handRect == null) return;

            var displayOrder = GetOrCreateUIHandOrder(playerIndex, actualHand);
            int finalCount = Mathf.Max(predictedCardCount, displayOrder.Count);
            bool isCurrentPlayer = (GM != null && GM.S != null && GM.S.CurrentPlayerIndex == playerIndex);
            bool faceDown = ShouldShowHandFaceDown(playerIndex);

            for (int i = 0; i < displayOrder.Count; i++)
            {
                var card = displayOrder[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                go.SetActive(true);

                if (faceDown)
                    SetCardAsBack(go);
                else
                    SetCardAsFront(go, card);

                if (rt.parent != handPanel)
                {
                    SetRectTransformWithoutVisualJump(
                        rt,
                        handRect,
                        new Vector2(0.5f, 0.5f),
                        new Vector2(0.5f, 0.5f),
                        new Vector2(0.5f, 0.5f),
                        GetHandTargetSize()
                    );
                }
                else
                {
                    SetupCardRectForHand(rt);
                }

                AnimateCardInHandToSlot(rt, handRect, i, finalCount, duration).Forget();

                UpdateCardVisual(go, card, isCurrentPlayer);
                ApplyCardInteractivityForParent(go, handPanel);
            }
        }

        private async UniTask AnimateCardToHandSlot(
    GameObject cardGO,
    Transform handPanel,
    int index,
    int cardCount,
    float duration = -1f,
    AnimationCurve curveOverride = null)
        {
            if (cardGO == null || handPanel == null || AnimationLayer == null)
                return;

            var cvEnsureFront = cardGO.GetComponent<CardView>();
            if (cvEnsureFront != null && cvEnsureFront.Card != null)
                SetCardAsFront(cardGO, cvEnsureFront.Card);

            var rt = cardGO.GetComponent<RectTransform>();
            var handRect = handPanel as RectTransform;
            if (rt == null || handRect == null)
                return;

            Card card = cvEnsureFront != null ? cvEnsureFront.Card : null;
            if (card == null)
                return;

            if (duration < 0f)
                duration = CardMoveDuration;

            int ownerPlayerIndex = GetPlayerIndexForHandPanel(handPanel);

            ApplyMovingHandCardInteractivity(cardGO, ownerPlayerIndex);

            // Opponent hands use a smaller card so the strip stays compact.
            Vector2 endSize = new Vector2(
                GetHandCardWidthFor(handRect),
                GetHandCardHeightFor(handRect)
            );

            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = endSize;

            Vector3 endWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                rt,
                handRect,
                cardCount,
                index,
                endSize
            );

            Vector3 startWorldPos = rt.position;
            Quaternion startWorldRot = rt.rotation;

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.position = startWorldPos;
            rt.rotation = startWorldRot;
            rt.sizeDelta = startSize;
            rt.localScale = Vector3.one;

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                GetHandTargetWorldRotation(ownerPlayerIndex, handRect),
                duration,
                curveOverride ?? DefaultMoveCurve,
                startSize,
                endSize,
                CardAnimationType.DiscardToHand
            );

            if (rt == null || cardGO == null)
                return;

            if (cardsMovingToDiscard.Contains(card) || cardsForcedToDiscardAnimation.Contains(card))
                return;

            bool stillInThisHand =
                GM != null &&
                GM.S != null &&
                ownerPlayerIndex >= 0 &&
                ownerPlayerIndex < GM.S.Players.Count &&
                GM.S.Players[ownerPlayerIndex] != null &&
                GM.S.Players[ownerPlayerIndex].Hand != null &&
                GM.S.Players[ownerPlayerIndex].Hand.Contains(card);

            if (!stillInThisHand)
            {
                RequestCardVisualReconcile(card);
                return;
            }

            var liveHand = GM.S.Players[ownerPlayerIndex].Hand;
            var liveOrder = GetOrCreateUIHandOrder(ownerPlayerIndex, liveHand);
            int liveIndex = liveOrder.IndexOf(card);

            if (liveIndex < 0)
                liveIndex = Mathf.Max(0, liveOrder.Count - 1);

            rt.SetParent(handRect, false);
            SetupCardRectForHand(rt);
            rt.anchoredPosition = GetHandSlotLocalPosition(handRect, liveOrder.Count, liveIndex);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(liveIndex);

            ApplyCardInteractivityForParent(rt.gameObject, handRect);
        }

        private void ForceSnapHandToCurrentState(int playerIndex, HashSet<Card> exclude = null)
        {
            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return;

            Transform handPanel = GetHandPanelForPlayer(playerIndex);
            if (handPanel == null)
                return;

            var handRect = handPanel as RectTransform;
            if (handRect == null)
                return;

            var player = GM.S.Players[playerIndex];
            if (player == null || player.Hand == null)
                return;

            var displayOrder = GetOrCreateUIHandOrder(playerIndex, player.Hand);
            bool isCurrentPlayer = GM.S.CurrentPlayerIndex == playerIndex;

            for (int i = 0; i < displayOrder.Count; i++)
            {
                var card = displayOrder[i];
                if (card == null)
                    continue;

                if (exclude != null && exclude.Contains(card))
                    continue;

                var go = GetOrCreateCardGO(card);
                if (go == null)
                    continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null)
                    continue;

                KillTween(rt, false);

                go.SetActive(true);

                if (ShouldShowHandFaceDown(playerIndex))
                    SetCardAsBack(go);
                else
                    SetCardAsFront(go, card);

                SnapCardToHandSlot(go, handPanel, i, displayOrder.Count);
                UpdateCardVisual(go, card, isCurrentPlayer);
                ApplyCardInteractivityForParent(go, handPanel);
            }
        }
        private Vector2 GetOpeningDealSourceSize()
        {
            if (DealDeckImage != null)
            {
                var rt = DealDeckImage.GetComponent<RectTransform>();
                if (rt != null && rt.rect.width > 0f && rt.rect.height > 0f)
                    return rt.rect.size;
            }

            if (DrawDeckButtonAnchor != null)
                return GetDrawDeckButtonTargetSize();

            return GetHandTargetSize();
        }
        private Vector3 GetHandTargetWorldPositionForCurrentPivot(
            RectTransform movingCardRT,
            RectTransform handRect,
            int cardCount,
            int index,
            Vector2 finalCardSize)
        {
            if (movingCardRT == null || handRect == null)
                return handRect != null ? handRect.position : Vector3.zero;

            // Final snapped hand card center in hand local space
            Vector2 slotCenterLocal = GetHandSlotLocalPosition(handRect, cardCount, index);

            // During animation, the moving card still uses its CURRENT pivot.
            // We want that pivot to end up at the position that would make the visual card
            // line up exactly with the final centered hand card.
            float offsetX = (movingCardRT.pivot.x - 0.5f) * finalCardSize.x;
            float offsetY = (movingCardRT.pivot.y - 0.5f) * finalCardSize.y;

            Vector3 localPoint = new Vector3(
                slotCenterLocal.x + offsetX,
                slotCenterLocal.y + offsetY,
                0f
            );

            return handRect.TransformPoint(localPoint);
        }













        private void OnGMStateChanged()
        {
            if (suppressRefresh)
            {
                refreshPending = true;
                return;
            }
            Refresh();
        }
        private void EndSuppressedRefresh()
        {
            suppressRefresh = false;
            bool hadPending = refreshPending;
            refreshPending = false;

            if (hadPending)
                RequestDeferredRefresh();
            else
                Refresh();

            SetInputLocked(false);
        }

        // Forces an immediate, NON-suppressed refresh. The bridge calls this after
        // an authoritative move's animation window has elapsed, to GUARANTEE the
        // board syncs (cards leave the hand, land in the meld, hand reflows) even
        // if a prior meld animation left suppressRefresh latched. Without this, an
        // auto-play meld could decrease the hand count in data but leave the card
        // GOs sitting in the hand until the NEXT state cleared the suppression —
        // which then snapped them into the meld.
        public void ForceImmediateRefresh()
        {
            suppressRefresh = false;
            refreshPending = false;
            Refresh();
        }
        private void OnDestroy()
        {
            if (GM != null)
            {
                GM.StateChanged -= OnGMStateChanged;
                GM.Log -= AppendLog;
                GM.GameEnded -= OnGameEnded;
                GM.ProfessionalPotMovedToDeck -= OnProfessionalPotMovedToDeck;
            }

            animating.Clear();
            animMeldOrder.Clear();
        }
        private void OnProfessionalPotMovedToDeck(bool fromPotA, int cardCount)
        {
            StartCoroutine(AnimateProfessionalPotToDeck_Co(fromPotA));
        }

        private IEnumerator AnimateProfessionalPotToDeck_Co(bool fromPotA)
        {
            if (DeckAnchor == null || AnimationLayer == null)
                yield break;

            List<Card> sourceList = fromPotA ? potACardsUI : potBCardsUI;
            RectTransform sourceAnchor = fromPotA ? PotAnchor1 : PotAnchor2;
            GameObject potImage = fromPotA ? Pot1Image : Pot2Image;

            if (sourceList == null || sourceList.Count == 0 || sourceAnchor == null)
                yield break;

            professionalDeckRefillRunning = true;
            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            var cardsToMove = sourceList.ToList();

            for (int i = 0; i < cardsToMove.Count; i++)
            {
                var card = cardsToMove[i];
                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                go.SetActive(true);
                SetCardAsBack(go);

                yield return StartCoroutine(
                    AnimateCardFromPotToDeck_Co(go, sourceAnchor, DeckAnchor, PotDealMoveDuration)
                );
                RefreshDeckVisualCount();

                yield return new WaitForSecondsRealtime(ScaledDuration(RealDealGap));
            }

            sourceList.Clear();

            if (potImage != null)
                yield return StartCoroutine(AnimateAndDestroyPotImage(potImage, PotDestroyDuration));

            professionalDeckRefillRunning = false;
            EndSuppressedRefresh();
            SetInputLocked(false);
        }
        private IEnumerator AnimateCardFromPotToDeck_Co(
            GameObject cardGO,
            RectTransform sourceAnchor,
            RectTransform deckAnchor,
            float duration)
        {
            if (cardGO == null || sourceAnchor == null || deckAnchor == null || AnimationLayer == null)
                yield break;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) yield break;

            KillTween(rt, false);
            Vector2 startSize = GetCurrentCardSize(rt);
            Vector2 endSize = GetHandTargetSize();
            cardGO.SetActive(true);
            SetCardAsBack(cardGO);

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            rt.position = sourceAnchor.position;
            rt.rotation = sourceAnchor.rotation;
            rt.localScale = Vector3.one;
            rt.sizeDelta = GetHandTargetSize();

            yield return AnimateGenericToRotation(
                rt,
                deckAnchor.position,
                deckAnchor.rotation,
                PotToDeckCurveData.DesiredDuration,
                PotToDeckCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.PotToDeck
            ).ToCoroutine();

            ParkCardInvisible(rt);
        }


        private Coroutine multiplayerHandArrivalEndCo;

        public void BeginMultiplayerHandArrivalAnimation()
        {
            // Server already applied the new hand, but we must not Refresh()/SyncHands yet.
            // Otherwise existing cards snap into the final layout before the incoming card flies in.
            suppressRefresh = true;
            refreshPending = false;

            allowHandSelectionWhileAnimating = true;
            RefreshInputInteractivity();
        }

        public void EndMultiplayerHandArrivalAnimation(float delay)
        {
            if (multiplayerHandArrivalEndCo != null)
                StopCoroutine(multiplayerHandArrivalEndCo);

            multiplayerHandArrivalEndCo = StartCoroutine(EndMultiplayerHandArrivalAnimationCo(delay));
        }

        private IEnumerator EndMultiplayerHandArrivalAnimationCo(float delay)
        {
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(ScaledDuration(delay));

            suppressRefresh = false;
            refreshPending = false;
            allowHandSelectionWhileAnimating = false;

            Refresh();
            RefreshInputInteractivity();

            // Keep final input state synced with authoritative server lock.
            SetInputLocked(GM != null && GM.InputLocked);

            multiplayerHandArrivalEndCo = null;
        }
        private async UniTask AnimateCardFromPotToDeck(GameObject cardGO, RectTransform deckAnchor, float duration)
        {
            if (cardGO == null || deckAnchor == null || AnimationLayer == null)
                return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            KillTween(rt, false);

            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetPotTargetSize();

            Vector2 endSize = GetHandTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;

            await AnimateGenericToRotation(
                rt,
                deckAnchor.position,
                deckAnchor.rotation,
                PotToDeckCurveData.DesiredDuration,
                PotToDeckCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.PotToDeck
            );

            Transform parkParent = HiddenCardPool != null ? HiddenCardPool : AnimationLayer;
            rt.SetParent(parkParent, false);
            rt.sizeDelta = endSize;
            rt.localScale = Vector3.one;
            cardGO.SetActive(false);
        }

        void Awake()
        {
            if (GM == null) GM = FindObjectOfType<GameManager>();
            GM.StateChanged += OnGMStateChanged;
            GM.Log += AppendLog;
            GM.GameEnded += OnGameEnded;
            GM.ProfessionalPotMovedToDeck += OnProfessionalPotMovedToDeck;
        }

        void Start()
        {
            BindGameEndEvent();
            BindDiscardEvent();
            ConfigureMeldContentPanel(MeldsPanelP1);
            ConfigureMeldContentPanel(MeldsPanelP2);
            CacheOpeningDealDeckPose();
            EnsureMeldPanelsAboveHands();

            if (GM != null && GM.S != null && GM.S.Players != null && GM.S.Players.Count > 0)
                Refresh();

            SetDeckVisualVisible(false, false);

            if (Pot1Image != null) Pot1Image.SetActive(false);
            if (Pot2Image != null) Pot2Image.SetActive(false);

            RefreshDeckVisualCount();
            RefreshPotVisualVisibility();

            if (DiscardPanelButton != null)
                DiscardPanelButton.onClick.AddListener(OnDiscardPileClicked);

            if (MeldsPanelButton1 != null)
            {
                // Keep the meld panel from ever looking "highlighted". The panel
                // lit up because the Button colour-tint used the bright Normal
                // colour when interactable (the player's turn) and a dim colour
                // when not. Collapse every state onto the dim/disabled colour so
                // the panel renders the same un-highlighted way on or off turn,
                // while staying clickable.
                NeutralizeButtonHighlight(MeldsPanelButton1);
                MeldsPanelButton1.onClick.AddListener(() => OnMeldsPanelClicked(0));
            }

            if (MeldsPanelButton2 != null)
            {
                NeutralizeButtonHighlight(MeldsPanelButton2);
                MeldsPanelButton2.onClick.AddListener(() => OnMeldsPanelClicked(1));
            }

            if (InGameExitButton != null)
            {
                InGameExitButton.onClick.RemoveAllListeners();
                InGameExitButton.onClick.AddListener(OnInGameExitClicked);
            }

        }

        // Exit the current match from gameplay. In multiplayer this resigns —
        // the server ends the match for BOTH players and each sees the final
        // scoreboard. Offline (AI/practice) it just returns to the table list.
        public void OnInGameExitClicked()
        {
            // Confirm before leaving so an accidental tap doesn't forfeit a live
            // match. The player only actually exits when they tap "Yes"; "No"
            // simply closes the dialog and they stay in the game.
            Game.UI.ConfirmDialog.Show(
                "Are you sure you want to exit the game?",
                onYes: PerformInGameExit,
                onNo: null,
                title: null,
                yesText: "Yes",
                noText: "No");
        }

        // The actual leave/forfeit, run only after the player confirms.
        private void PerformInGameExit()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.MultiplayerBridge.Instance != null)
            {
                // Resign: server ends the match and the leaver's own scoreboard
                // shows "YOU LOSE!" while the opponent's shows "YOU WIN!".
                Game.Managers.MultiplayerBridge.Instance.ResignAndExit();
                return;
            }

            // Offline / AI game — no opponent to notify, just leave.
            Game.Managers.GameSyncManager.Instance?.ClearGame();
            UnityEngine.PlayerPrefs.DeleteKey("activeGameId");
            UnityEngine.PlayerPrefs.Save();

            // Open the Menu scene on the table list (Lobby), not the home screen.
            Game.UI.MenuStartupRouter.RequestOpenLobby();

            if (!string.IsNullOrEmpty(ExitToTableListSceneName))
                UnityEngine.SceneManagement.SceneManager.LoadScene(ExitToTableListSceneName);
        }

        // Force a Button to render the same (un-highlighted) way regardless of
        // its Normal / Highlighted / Pressed / Selected / Disabled state by
        // collapsing every colour onto the dim disabled colour. Used for the
        // meld panels so they never flash a turn highlight.
        private void NeutralizeButtonHighlight(Button button)
        {
            if (button == null) return;

            button.transition = Selectable.Transition.ColorTint;

            ColorBlock cb = button.colors;
            Color flat = cb.disabledColor;
            cb.normalColor = flat;
            cb.highlightedColor = flat;
            cb.pressedColor = flat;
            cb.selectedColor = flat;
            cb.disabledColor = flat;
            button.colors = cb;
        }

        private void EnsureMeldPanelCanvasAboveHands(Transform t, int sortingOrder)
        {
            if (t == null) return;

            var canvas = t.GetComponent<Canvas>();
            if (canvas == null)
                canvas = t.gameObject.AddComponent<Canvas>();

            canvas.overrideSorting = true;
            canvas.sortingOrder = sortingOrder;

            var raycaster = t.GetComponent<GraphicRaycaster>();
            if (raycaster == null)
                raycaster = t.gameObject.AddComponent<GraphicRaycaster>();
        }

        // -----------------------------
        // Sorting UI only (no mutation)
        // -----------------------------
        public void OnSortByRank()
        {
            if (professionalDeckRefillRunning) return;
            if (GM == null || GM.S == null || GM.S.Players == null) return;

            int playerIndex = GetLocalActionPlayerIndex();

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return;

            // Same button again → flip ascending/descending. Switching from the
            // other mode → start ascending.
            if (currentSortMode == HandSortMode.RankGroups)
                _sortDescending = !_sortDescending;
            else
            {
                currentSortMode = HandSortMode.RankGroups;
                _sortDescending = false;
            }

            var player = GM.S.Players[playerIndex];
            var uiOrder = GetOrCreateUIHandOrder(playerIndex, player.Hand);
            var sorted = GetSortedHandForUI(uiOrder);

            uiHandOrder[playerIndex] = sorted;
            AnimateSortedHand(playerIndex);
        }
        public void OnSortBySequence()
        {
            if (professionalDeckRefillRunning) return;
            if (GM == null || GM.S == null || GM.S.Players == null) return;

            int playerIndex = GetLocalActionPlayerIndex();

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return;

            // Same button again → flip ascending/descending. Switching from the
            // other mode → start ascending.
            if (currentSortMode == HandSortMode.Sequence)
                _sortDescending = !_sortDescending;
            else
            {
                currentSortMode = HandSortMode.Sequence;
                _sortDescending = false;
            }

            var player = GM.S.Players[playerIndex];
            var uiOrder = GetOrCreateUIHandOrder(playerIndex, player.Hand);
            var sorted = GetSortedHandForUI(uiOrder);

            uiHandOrder[playerIndex] = sorted;
            AnimateSortedHand(playerIndex);
        }
        public void ReconcileMultiplayerHandOrders()
        {
            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            for (int i = 0; i < GM.S.Players.Count; i++)
            {
                var hand = GM.S.Players[i].Hand;
                if (hand == null)
                    continue;

                // This preserves existing UI order, removes missing cards,
                // and appends newly received server cards at the end.
                GetOrCreateUIHandOrder(i, hand);
            }
        }

        private async UniTask TryAddSelectedCardsToExistingMeld(
    int playerIndex,
    int meldIdx,
    Transform meldPanel)
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                playerIndex = 0;
                meldPanel = GetMeldPanelForPlayer(0);

                Debug.Log(
                    $"[UI] MP TryAddSelectedCardsToExistingMeld player={playerIndex} " +
                    $"meld={meldIdx} selected={selected.Count}"
                );

                if (!CanAttemptMultiplayerMeldAction(out var blockReason))
                {
                    AppendLog(blockReason);
                    Debug.LogWarning("[UI] Multiplayer add-to-meld blocked: " + blockReason);
                    ResetAfterRejectedMultiplayerMove();
                    return;
                }

                if (GM == null || GM.S == null || GM.S.Players == null)
                    return;

                if (meldIdx < 0 || meldIdx >= GM.S.Players[0].Melds.Count)
                {
                    AppendLog("Invalid meld.");
                    Debug.LogWarning($"[UI] MP add-to-meld invalid meld index={meldIdx}");
                    return;
                }

                if (selected.Count == 0)
                {
                    selectedMeldIndex = meldIdx;

                    if (SelectedMeldText != null)
                        SelectedMeldText.text = $"Selected Meld: #{selectedMeldIndex}";

                    AppendLog($"Selected meld #{selectedMeldIndex}. Now select card(s), then click this meld again.");
                    return;
                }

                var cardsToSend = selected.ToList();

                if (!GM.AddSelectedToMeld(cardsToSend, meldIdx, out var offlineMeldReason))
                {
                    AppendLog("Add failed: " + offlineMeldReason);
                    Debug.LogWarning("[UI] MP add-to-meld request failed: " + offlineMeldReason);
                    ResetAfterRejectedMultiplayerMove();
                    return;
                }

                // Multiplayer: do not animate/remove locally.
                // Wait for backend game:state_updated.
                // Local player should see immediate hand -> existing meld animation.
                // Run the SAME visual sequence as offline single-player add-to-meld.
                // Do not call Refresh() here; backend game:state_updated will reconcile.
                AnimateMultiplayerAddToMeldExactlyLikeOffline(
                    cardsToSend,
                    meldIdx,
                    meldPanel
                );

                AppendLog("Add to meld sent. Waiting for server...");
                return;
            }

            // KEEP YOUR EXISTING OFFLINE CODE BELOW THIS POINT.

            Debug.Log(
                $"[UI] TryAddSelectedCardsToExistingMeld player={playerIndex} meld={meldIdx} " +
                $"selected={selected.Count} inputLocked={inputLocked} suppress={suppressRefresh}"
            );

            if (professionalDeckRefillRunning)
                return;

            bool allowDuringIncomingAnim = CanActDuringHandIncomingAnimation();

            if ((inputLocked && !allowDuringIncomingAnim) ||
                (suppressRefresh && !allowDuringIncomingAnim))
            {
                Debug.LogWarning("[UI] Add-to-meld blocked by inputLocked/suppressRefresh");
                return;
            }

            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
            {
                Debug.LogWarning($"[UI] Add-to-meld failed: invalid player index {playerIndex}");
                return;
            }

            if (Game.Managers.GameModeManager.IsMultiplayer && playerIndex != 0)
            {
                AppendLog("You can only add cards to your own melds.");
                return;
            }

            if (GM.S.CurrentPlayerIndex != playerIndex)
            {
                AppendLog("Not your turn.");
                Debug.LogWarning($"[UI] Add-to-meld failed: current={GM.S.CurrentPlayerIndex}, target={playerIndex}");
                return;
            }

            if (meldIdx < 0 || meldIdx >= GM.S.Players[playerIndex].Melds.Count)
            {
                AppendLog("Invalid meld.");
                Debug.LogWarning($"[UI] Add-to-meld failed: invalid meld index {meldIdx}");
                return;
            }

            if (selected.Count == 0)
            {
                selectedMeldIndex = meldIdx;

                if (SelectedMeldText != null)
                    SelectedMeldText.text = $"Selected Meld: #{selectedMeldIndex}";

                AppendLog($"Selected meld #{selectedMeldIndex}. Now select card(s), then click this meld again.");
                Debug.Log($"[UI] Existing meld selected only. selectedMeldIndex={selectedMeldIndex}");
                return;
            }

            var list = selected.ToList();

            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            if (!GM.AddSelectedToMeld(list, meldIdx, out var reason))
            {
                suppressRefresh = false;
                refreshPending = false;

                SetInputLocked(false);

                foreach (var c in list)
                {
                    if (c == null) continue;

                    var go = GetOrCreateCardGO(c);
                    if (go == null) continue;

                    ApplyCardInteractivityForParent(go, playerIndex == 0 ? HandPanelP1 : HandPanelP2);

                    var cv = go.GetComponent<CardView>();
                    if (cv != null)
                        cv.SetSelected(selected.Contains(c));
                }

                Refresh();

                AppendLog("Add failed: " + reason);
                Debug.LogWarning("[UI] Add-to-meld failed: " + reason);
                return;
            }

            var finalMeldCards = GetDisplayCardsForMeld(GM.S.Players[playerIndex].Melds[meldIdx]);
            var updatedRowGO = GetOrCreateMeldRow(playerIndex, meldIdx, meldPanel);

            if (updatedRowGO == null)
            {
                EndSuppressedRefresh();
                return;
            }

            ApplyTemporaryMeldSorting(finalMeldCards);
            ApplyFinalMeldSiblingOrder(updatedRowGO.transform, finalMeldCards);

            bool tookPotA = !potABefore && GM.S.PotA.Taken;
            bool tookPotB = !potBBefore && GM.S.PotB.Taken;
            HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

            foreach (var c in list)
                RemoveCardFromAllUIOrders(c);

            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            var movedSet = new HashSet<Card>(list);
            var finalIndexByCard = new Dictionary<Card, int>();
            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card != null && !finalIndexByCard.ContainsKey(card))
                    finalIndexByCard[card] = i;
            }

            foreach (var existingCard in finalMeldCards)
            {
                if (movedSet.Contains(existingCard))
                    continue;

                var existingGO = GetOrCreateCardGO(existingCard);
                if (existingGO == null) continue;

                var existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT == null) continue;
                if (existingRT.parent != updatedRowGO.transform) continue;
                if (animating.Contains(existingRT)) continue;

                if (!finalIndexByCard.TryGetValue(existingCard, out int newIndex)) continue;

                AnimateCardInMeldToSlot(
                    existingRT,
                    updatedRowGO.transform,
                    newIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );

                ApplyCardInteractivityForParent(existingGO, updatedRowGO.transform);
            }

            await UniTask.Yield(PlayerLoopTiming.Update);

            foreach (var c in list)
            {
                var cardGO = GetOrCreateCardGO(c);
                if (cardGO == null) continue;

                Transform sourceHand = playerIndex == 0 ? HandPanelP1 : HandPanelP2;

                if (!finalIndexByCard.TryGetValue(c, out int targetIndex)) continue;

                AnimateCardFromHandToParentSlot(
                    cardGO,
                    sourceHand,
                    updatedRowGO.transform,
                    targetIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );
            }

            selected.Clear();

            StartCoroutine(EndAfterMeldAnim(
                CardMoveDuration,
                updatedRowGO.transform,
                finalMeldCards
            ));
        }
        public void ResetAfterRejectedMultiplayerMove()
        {
            suppressRefresh = false;
            refreshPending = false;

            bool shouldLock =
                Game.Managers.GameModeManager.IsMultiplayer &&
                GM != null &&
                GM.InputLocked;

            SetInputLocked(shouldLock);

            selected.Clear();
            selectedMeldIndex = -1;

            if (SelectedMeldText != null)
                SelectedMeldText.text = "Selected Meld: none";

            // The local player's hand, so we can FORCE optimistically-moved cards
            // (e.g. a card animated onto a meld row for an add that the server then
            // rejected) back to the hand panel and re-enable them. Relying on the
            // card's *current* parent left such cards stranded on the meld row and
            // unselectable until a later full state sync.
            var localHand =
                (GM != null && GM.S != null && GM.S.Players != null && GM.S.Players.Count > 0)
                    ? GM.S.Players[0].Hand
                    : null;

            if (cardViews != null)
            {
                foreach (var kv in cardViews)
                {
                    var go = kv.Value;
                    if (go == null)
                        continue;

                    var rt = go.GetComponent<RectTransform>();
                    if (rt != null)
                        KillTween(rt, false);

                    var cv = go.GetComponent<CardView>();
                    if (cv != null)
                        cv.SetSelected(false);

                    Card c = cv != null ? cv.Card : null;
                    bool belongsToLocalHand = c != null && localHand != null && localHand.Contains(c);

                    if (belongsToLocalHand && HandPanelP1 != null)
                    {
                        // Re-home to the hand and treat it as a hand card so it
                        // becomes selectable again on the owner's turn — regardless
                        // of where the rejected optimistic animation left it.
                        if (rt != null && go.transform.parent != HandPanelP1)
                            rt.SetParent(HandPanelP1, false);

                        ApplyCardInteractivityForParent(go, HandPanelP1);
                    }
                    else
                    {
                        ApplyCardInteractivityForParent(go, go.transform.parent);
                    }
                }
            }

            Refresh();

            Debug.Log("[UI] ResetAfterRejectedMultiplayerMove completed");
        }
        private List<Card> GetOfflineNormalizedMeldDisplayCards(Meld meld)
        {
            if (meld == null || meld.Cards == null)
                return new List<Card>();

            if (GM == null || GM.S == null || GM.S.Rules == null)
                return meld.Cards.ToList();

            // Use offline validator to get exact offline order for runs.
            if (MeldValidator.TryCreateMeld(meld.Cards.ToList(), GM.S.Rules, out var normalized, out _))
                return normalized.Cards.ToList();

            return meld.Cards.ToList();
        }
        private List<Card> GetDisplayCardsForMeld(
            Meld meld,
            Dictionary<Meld, List<Card>> displayCache = null)
        {
            if (meld == null || meld.Cards == null)
                return new List<Card>();

            if (displayCache != null && displayCache.TryGetValue(meld, out var cached))
                return cached;

            List<Card> result;

            if (GM == null || GM.S == null || GM.S.Rules == null)
            {
                result = meld.Cards.ToList();
                if (displayCache != null)
                    displayCache[meld] = result;
                return result;
            }

            if (meld.Type == MeldType.Run)
            {
                if (MeldValidator.TryCreateMeld(meld.Cards.ToList(), GM.S.Rules, out var normalized, out _) &&
                    normalized.Type == MeldType.Run)
                {
                    result = normalized.Cards.ToList();
                    if (displayCache != null)
                        displayCache[meld] = result;
                    return result;
                }
            }

            if (meld.Type == MeldType.Set)
            {
                result = meld.Cards
                    .OrderBy(c => c != null && GM.S.Rules.IsWild(c) ? 1 : 0)
                    .ToList();
                if (displayCache != null)
                    displayCache[meld] = result;
                return result;
            }

            result = meld.Cards.ToList();
            if (displayCache != null)
                displayCache[meld] = result;
            return result;
        }
        private List<Card> GetSortedHandForUI(List<Card> hand)
        {
            if (hand == null) return new List<Card>();

            int SuitOrder(Suit s)
            {
                switch (s)
                {
                    case Suit.Diamonds: return 0;
                    case Suit.Clubs: return 1;
                    case Suit.Hearts: return 2;
                    case Suit.Spades: return 3;
                    default: return 99;
                }
            }

            // Wildcards (Jokers, then 2s) always lead the hand in BOTH modes, so
            // they're grouped in one predictable spot instead of scattered (a
            // joker has no suit so it used to fall to the end in sequence mode,
            // and a 2 sat at its low rank position — issue: "wildcards not placed
            // correctly in 234").
            int WildLeadKey(Card c)
            {
                if (c == null) return 9;
                if (c.IsJoker) return 0;   // jokers first
                if (c.IsTwo)   return 1;   // then 2s (Pinella)
                return 2;                  // naturals after the wildcards
            }

            // Aces always sort HIGH (after King), even though an Ace can be PLAYED
            // low in a run (A-2-3). Rank.Ace == 1 in the enum, so without this an
            // Ace sorted before the 3 — the reported bug. (Wild 2s lead via
            // WildLeadKey, so they're handled separately and unaffected.)
            int RankSortValue(Card c)
            {
                if (c == null) return 0;
                return c.Rank == Rank.Ace ? 14 : (int)c.Rank;
            }

            // Direction multiplier for the natural-rank ordering. Wildcards stay
            // grouped at the front regardless of direction; only the naturals
            // flip between ascending and descending.
            int dir = _sortDescending ? -1 : 1;

            if (currentSortMode == HandSortMode.RankGroups)
            {
                return hand
                    .OrderBy(WildLeadKey)                    // wildcards first
                    .ThenBy(c => dir * RankSortValue(c))     // naturals by rank (Ace high), asc/desc
                    .ThenBy(c => SuitOrder(c.Suit))
                    .ToList();
            }
            else
            {
                // Sequence mode: wildcards first, then suit groups, then rank
                // within suit (asc/desc) for building runs.
                return hand
                    .OrderBy(WildLeadKey)                    // wildcards first
                    .ThenBy(c => SuitOrder(c.Suit))          // then by suit
                    .ThenBy(c => dir * RankSortValue(c))     // rank within suit (Ace high), asc/desc
                    .ToList();
            }
        }

        // -----------------------------
        // Actions
        // -----------------------------

        private float _lastDrawDeckEnableTime = -1f;
        private float _lastDrawDeckClickTime = -1f;
        public void OnDrawDeck()
        {

            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                float now = Time.unscaledTime;


                if (GM == null || GM.S == null)
                    return;

                if (inputLocked || openingDealRunning || professionalDeckRefillRunning)
                {
                    Debug.LogWarning(
                        $"[UI] Draw blocked. inputLocked={inputLocked} " +
                        $"opening={openingDealRunning} professionalRefill={professionalDeckRefillRunning}"
                    );
                    return;
                }

                if (GM.S.CurrentPlayerIndex != 0)
                {
                    Debug.LogWarning($"[UI] Draw blocked. Not local turn. current={GM.S.CurrentPlayerIndex}");
                    return;
                }

                if (GM.S.Phase != TurnPhase.MustDrawOrTakeDiscard)
                {
                    Debug.LogWarning($"[UI] Draw blocked. Wrong phase={GM.S.Phase}");
                    return;
                }
                // Only suppress a true rapid duplicate after a valid draw click.
                // Do not reject the first tap just because the server unlocked the
                // button a few frames ago — that was causing the 2-3 tap symptom.
                if (_lastDrawDeckClickTime > 0f && (now - _lastDrawDeckClickTime) < 0.15f)
                {
                    Debug.LogWarning("[UI] OnDrawDeck rejected — rapid duplicate click");
                    return;
                }

                _lastDrawDeckClickTime = now;
                Debug.Log($"[UI] OnDrawDeck accepted gap={now - _lastDrawDeckEnableTime:F3}s");
                GM.DrawFromDeck();
                return;
            }
            if (inputLocked || professionalDeckRefillRunning) return;
            if (suppressRefresh) return;
            if (GM == null || GM.S == null || GM.S.RoundEnded) return;

            DrawFromDeckFlow().Forget();
        }

        private async UniTaskVoid DrawFromDeckFlow()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                GM.DrawFromDeck();
                return;
            }
            int playerIndex = GM.S.CurrentPlayerIndex;

            // Allow selecting other hand cards while the drawn card flies in
            allowHandSelectionWhileAnimating = true;
            RefreshInputInteractivity();

            suppressRefresh = true;
            refreshPending = false;


            try
            {
                var drawn = GM.DrawFromDeck();
                RefreshDeckVisualCount();

                if (drawn == null)
                {
                    EndSuppressedRefresh();
                    return;
                }

                var cardGO = GetOrCreateCardGO(drawn);
                if (cardGO == null)
                {
                    EndSuppressedRefresh();
                    return;
                }

                cardGO.SetActive(true);
                SetCardAsFront(cardGO, drawn);

                var cv = cardGO.GetComponent<CardView>();
                if (cv != null)
                {
                    cv.SetSelected(false);
                    cv.SetTurnHalo(false);
                    cv.SetDebugText(drawn.ToString());
                }

                var rt = cardGO.GetComponent<RectTransform>();
                if (rt != null && DeckAnchor != null && AnimationLayer != null)
                {
                    rt.SetParent(AnimationLayer, true);
                    rt.position = DeckAnchor.position;
                    rt.rotation = DeckAnchor.rotation;
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.localScale = Vector3.one;
                    rt.sizeDelta = GetDrawDeckButtonTargetSize();

                    Canvas.ForceUpdateCanvases();
                }

                ApplyMovingHandCardInteractivity(cardGO, playerIndex);

                Transform handPanel = (playerIndex == 0) ? HandPanelP1 : HandPanelP2;
                if (handPanel != null)
                {
                    var uiOrder = GetOrCreateUIHandOrder(playerIndex, GM.S.Current.Hand);
                    int drawnIndex = uiOrder.IndexOf(drawn);
                    if (drawnIndex < 0) drawnIndex = uiOrder.Count - 1;

                    AnimateHandToCurrentOrder(handPanel, playerIndex, GM.S.Current.Hand, CardMoveDuration, drawn);

                    await AnimateCardToHandSlot(cardGO, handPanel, drawnIndex, uiOrder.Count, CardMoveDuration);
                }

                EndSuppressedRefresh();
            }
            finally
            {
                allowHandSelectionWhileAnimating = false;
                RefreshInputInteractivity();
            }
        }

        public void OnTakeDiscard()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
            {
                if (GM == null || GM.S == null)
                    return;

                if (inputLocked || openingDealRunning || professionalDeckRefillRunning)
                {
                    Debug.LogWarning(
                        $"[UI] Take discard blocked. inputLocked={inputLocked} " +
                        $"opening={openingDealRunning} professionalRefill={professionalDeckRefillRunning}"
                    );
                    return;
                }

                if (GM.S.CurrentPlayerIndex != 0)
                {
                    Debug.LogWarning($"[UI] Take discard blocked. Not local turn. current={GM.S.CurrentPlayerIndex}");
                    return;
                }

                if (GM.S.Phase != TurnPhase.MustDrawOrTakeDiscard)
                {
                    Debug.LogWarning($"[UI] Take discard blocked. Wrong phase={GM.S.Phase}");
                    return;
                }

                int discardCount = GM.S.Discard != null && GM.S.Discard.Cards != null
                    ? GM.S.Discard.Cards.Count
                    : 0;

                int currentHandCount =
                    GM.S.Players != null &&
                    GM.S.Players.Count > 0 &&
                    GM.S.Players[0] != null &&
                    GM.S.Players[0].Hand != null
                        ? GM.S.Players[0].Hand.Count
                        : 0;

                bool sent = GM.TakeDiscardPile();
                if (sent && discardCount > 0)
                {
                    Transform predictedHandPanel = GetHandPanelForPlayer(0);
                    AnimateHandToPredictedCount(
                        predictedHandPanel,
                        0,
                        GM.S.Players[0].Hand,
                        currentHandCount + discardCount,
                        MultiplayerDrawAnimDuration > 0f ? MultiplayerDrawAnimDuration : HandReflowDuration
                    );
                }

                return;
            }
            if (professionalDeckRefillRunning) return;
            if (openingDealRunning) return;

            if (GM == null || GM.S == null || GM.S.RoundEnded) return;

            var S = GM.S;

            if (S.Phase != TurnPhase.MustDrawOrTakeDiscard)
            {
                AppendLog("You must finish your turn actions first.");
                return;
            }

            if (S.Discard == null || S.Discard.Cards == null || S.Discard.Cards.Count == 0)
            {
                AppendLog("Discard is empty.");
                return;
            }

            // important: taking discard should also unselect current hand selection

            int playerIndex = S.CurrentPlayerIndex;
            Transform handPanel = (playerIndex == 0) ? HandPanelP1 : HandPanelP2;

            if (handPanel == null)
            {
                AppendLog("Hand panel missing.");
                return;
            }

            var fullDiscardBeforeTake = S.Discard.Cards.Where(c => c != null).ToList();

            var stationaryTakenCards = fullDiscardBeforeTake
                .Where(c => !cardsMovingToDiscard.Contains(c))
                .ToList();

            var movingTakenCards = fullDiscardBeforeTake
                .Where(c => cardsMovingToDiscard.Contains(c))
                .ToList();

            foreach (var card in stationaryTakenCards)
                GetOrCreateCardGO(card);

            suppressRefresh = true;
            refreshPending = false;

            allowHandSelectionWhileAnimating = true;
            RefreshInputInteractivity();

            bool success = GM.TakeDiscardPile();
            if (!success)
            {
                allowHandSelectionWhileAnimating = false;
                RefreshInputInteractivity();
                EndSuppressedRefresh();
                return;
            }

            if (GM.S == null || GM.S.Current == null)
            {
                allowHandSelectionWhileAnimating = false;
                RefreshInputInteractivity();
                EndSuppressedRefresh();
                return;
            }

            var uiOrder = GetOrCreateUIHandOrder(playerIndex, GM.S.Current.Hand);

            foreach (var c in movingTakenCards)
                cardsTakenWhileMovingToDiscard.Add(c);

            // CRITICAL: clear the discard-intent flags for cards that were
            // still mid-flight when the user took the pile. If we leave them
            // set, GetLiveDestination keeps returning Discard while the new
            // reconcile pass runs (because of the early-out in
            // GetLiveDestination that honours cardsMovingToDiscard /
            // cardsForcedToDiscardAnimation), and the reconcile loop ends
            // with the card snapped to the discard slot instead of routing
            // it through MoveCardToHandState. Worse, the stale flag also
            // gates SyncMeldsForPlayer / MoveCardToMeldState — so if any
            // other path (re-)classifies that card as belonging to a meld
            // (e.g. an optimistic add-to-meld from the take-pile flow), the
            // visual gets stranded somewhere on the canvas (the symptom
            // users hit as "discarded card stuck in meld panel" right after
            // a fast discard → take-pile sequence).
            foreach (var card in movingTakenCards)
            {
                cardsMovingToDiscard.Remove(card);
                cardsForcedToDiscardAnimation.Remove(card);
            }

            // Redirect cards that were still flying toward discard
            foreach (var card in movingTakenCards)
            {
                var cardGO = GetOrCreateCardGO(card);
                if (cardGO == null) continue;

                RequestCardVisualReconcile(card);
            }

            var excludedFromReflow = new HashSet<Card>(stationaryTakenCards);
            foreach (var c in movingTakenCards)
                excludedFromReflow.Add(c);

            foreach (var taken in stationaryTakenCards)
            {
                var existingGO = GetOrCreateCardGO(taken);
                if (existingGO == null) continue;

                var existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT != null)
                    KillTween(existingRT, false);
            }

            // Reflow only cards already in hand before take
            AnimateHandToCurrentOrderExcluding(
                handPanel,
                playerIndex,
                GM.S.Current.Hand,
                excludedFromReflow,
                CardMoveDuration
            );

            // Animate only the cards that were visually already sitting in discard
            foreach (var card in stationaryTakenCards)
            {
                RequestCardVisualReconcile(card);
            }

            RefreshSelectedCardVisuals();

            StartCoroutine(EndTakeDiscardSuppressionAfterAnimation(CardMoveDuration));
        }

        private IEnumerator EndTakeDiscardSuppressionAfterAnimation(float fallbackDuration)
        {
            float duration = GetIncomingHandAnimationDuration(fallbackDuration);

            yield return new WaitForSecondsRealtime(duration + 0.05f);

            allowHandSelectionWhileAnimating = false;
            RefreshInputInteractivity();
            EndSuppressedRefresh();
        }

        private float GetIncomingHandAnimationDuration(float fallbackDuration)
        {
            float duration = Mathf.Max(0f, fallbackDuration, HandReflowDuration);

            if (DefaultMoveCurveData != null)
                duration = Mathf.Max(duration, DefaultMoveCurveData.DesiredDuration);

            var animator = CardAnimator.Instance;
            if (animator != null)
            {
                if (animator.TestData_DiscardToHand != null && animator.TestData_DiscardToHand.MoveDuration > 0f)
                    duration = Mathf.Max(duration, animator.TestData_DiscardToHand.MoveDuration);

                if (animator.TestData_HandReflow != null && animator.TestData_HandReflow.MoveDuration > 0f)
                    duration = Mathf.Max(duration, animator.TestData_HandReflow.MoveDuration);
            }

            return ScaledDuration(duration);
        }

        private void AnimateMultiplayerCreateMeldExactlyLikeOffline(List<Card> movingCards)
        {
            int playerIndex = 0;

            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            if (movingCards == null)
                return;

            movingCards = movingCards
                .Where(c => c != null)
                .ToList();

            if (movingCards.Count < 3)
                return;

            Transform meldPanel = GetMeldPanelForPlayer(playerIndex);

            if (meldPanel == null)
            {
                Debug.LogWarning("[UI] MP local create meld animation failed: meldPanel null");
                ResetAfterRejectedMultiplayerMove();
                return;
            }

            // This is only for local visual animation.
            // The real server request was already sent by GM.MeldSelected(...) multiplayer branch.
            if (!MeldValidator.TryCreateMeld(
                    movingCards.ToList(),
                    GM.S.Rules,
                    out var visualMeld,
                    out var visualReason))
            {
                Debug.LogWarning("[UI] MP local visual meld validation failed: " + visualReason);
                ResetAfterRejectedMultiplayerMove();
                return;
            }

            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            PlayerState player = GM.S.Players[playerIndex];

            // Optimistic local visual mutation, same shape as offline.
            // Server state will overwrite this when game:state_updated arrives.
            foreach (var c in movingCards)
                player.Hand.Remove(c);

            player.Melds.Add(visualMeld);

            int meldIndex = player.Melds.Count - 1;

            var rowGO = GetOrCreateMeldRow(playerIndex, meldIndex, meldPanel);

            if (rowGO == null)
            {
                EndSuppressedRefresh();
                AppendLog("Meld animation failed: row is null.");
                return;
            }

            bool tookPotA = !potABefore && GM.S.PotA.Taken;
            bool tookPotB = !potBBefore && GM.S.PotB.Taken;

            HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

            var finalMeldCards = GetDisplayCardsForMeld(player.Melds[meldIndex]);

            ApplyTemporaryMeldSorting(finalMeldCards);
            ApplyFinalMeldSiblingOrder(rowGO.transform, finalMeldCards);

            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            var movedSet = new HashSet<Card>(movingCards);
            var finalIndexByCard = new Dictionary<Card, int>();
            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card != null && !finalIndexByCard.ContainsKey(card))
                    finalIndexByCard[card] = i;
            }

            foreach (var existingCard in finalMeldCards)
            {
                if (movedSet.Contains(existingCard))
                    continue;

                var existingGO = GetOrCreateCardGO(existingCard);
                if (existingGO == null)
                    continue;

                var existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT == null)
                    continue;

                if (existingRT.parent != rowGO.transform)
                    continue;

                if (animating.Contains(existingRT))
                    continue;

                if (!finalIndexByCard.TryGetValue(existingCard, out int newIndex))
                    continue;

                AnimateCardInMeldToSlot(
                    existingRT,
                    rowGO.transform,
                    newIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );

                ApplyCardInteractivityForParent(existingGO, rowGO.transform);
            }

            foreach (var c in movingCards)
                RemoveCardFromAllUIOrders(c);

            foreach (var c in movingCards)
            {
                var cardGO = GetOrCreateCardGO(c);
                if (cardGO == null)
                    continue;

                SetCardAsFront(cardGO, c);

                Transform sourceHand = HandPanelP1;

                if (!finalIndexByCard.TryGetValue(c, out int targetIndex))
                    continue;

                AnimateCardFromHandToParentSlot(
                    cardGO,
                    sourceHand,
                    rowGO.transform,
                    targetIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );


            }


            selected.Clear();
            selectedMeldIndex = -1;

            if (SelectedMeldText != null)
                SelectedMeldText.text = "Selected Meld: none";

            StartCoroutine(EndAfterMeldAnim(
                CardMoveDuration,
                rowGO.transform,
                finalMeldCards
            ));
        }
        private IEnumerator RevealMeldCardAfterDelay(GameObject go, Card card, float delay)
        {
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            if (go == null || card == null)
                yield break;

            // Safety: never reveal while still inside any hand panel.
            if (TryGetHandOwnerIndex(go, out _))
            {
                SetCardAsBack(go);
                yield break;
            }

            SetCardAsFront(go, card);
        }
        private void AnimateMultiplayerAddToMeldExactlyLikeOffline(
    List<Card> list,
    int meldIdx,
    Transform meldPanel)
        {
            int playerIndex = 0;

            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            if (list == null || list.Count == 0)
                return;

            if (meldIdx < 0 || meldIdx >= GM.S.Players[playerIndex].Melds.Count)
            {
                Debug.LogWarning($"[UI] MP local add animation failed: invalid meldIdx={meldIdx}");
                ResetAfterRejectedMultiplayerMove();
                return;
            }

            if (meldPanel == null)
                meldPanel = GetMeldPanelForPlayer(playerIndex);

            if (meldPanel == null)
            {
                Debug.LogWarning("[UI] MP local add animation failed: meldPanel null");
                ResetAfterRejectedMultiplayerMove();
                return;
            }

            list = list
                .Where(c => c != null)
                .ToList();

            if (list.Count == 0)
                return;

            PlayerState player = GM.S.Players[playerIndex];
            Meld targetMeld = player.Melds[meldIdx];

            if (targetMeld == null)
            {
                Debug.LogWarning("[UI] MP local add animation failed: targetMeld null");
                ResetAfterRejectedMultiplayerMove();
                return;
            }

            var combinedCards = targetMeld.Cards
                .Concat(list)
                .Where(c => c != null)
                .ToList();

            // Visual-only normalized final meld, same ordering rules as offline.
            if (!MeldValidator.TryCreateMeld(
                    combinedCards,
                    GM.S.Rules,
                    out var normalizedFinalMeld,
                    out var visualReason))
            {
                Debug.LogWarning("[UI] MP local add visual validation failed: " + visualReason);
                ResetAfterRejectedMultiplayerMove();
                return;
            }

            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            // Optimistic local visual mutation.
            // Server authoritative state will overwrite this.
            foreach (var c in list)
                player.Hand.Remove(c);

            targetMeld.Type = normalizedFinalMeld.Type;
            targetMeld.Cards = normalizedFinalMeld.Cards.ToList();
            targetMeld.BuracoType = normalizedFinalMeld.BuracoType;
            targetMeld.EverDirty = normalizedFinalMeld.EverDirty;
            targetMeld.IsBuracoOf2 = normalizedFinalMeld.IsBuracoOf2;

            var finalMeldCards = GetDisplayCardsForMeld(player.Melds[meldIdx]);
            var updatedRowGO = GetOrCreateMeldRow(playerIndex, meldIdx, meldPanel);

            if (updatedRowGO == null)
            {
                EndSuppressedRefresh();
                return;
            }

            ApplyTemporaryMeldSorting(finalMeldCards);
            ApplyFinalMeldSiblingOrder(updatedRowGO.transform, finalMeldCards);

            bool tookPotA = !potABefore && GM.S.PotA.Taken;
            bool tookPotB = !potBBefore && GM.S.PotB.Taken;

            HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

            foreach (var c in list)
                RemoveCardFromAllUIOrders(c);

            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            var movedSet = new HashSet<Card>(list);
            var finalIndexByCard = new Dictionary<Card, int>();
            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card != null && !finalIndexByCard.ContainsKey(card))
                    finalIndexByCard[card] = i;
            }

            foreach (var existingCard in finalMeldCards)
            {
                if (movedSet.Contains(existingCard))
                    continue;

                var existingGO = GetOrCreateCardGO(existingCard);
                if (existingGO == null)
                    continue;

                var existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT == null)
                    continue;

                if (existingRT.parent != updatedRowGO.transform)
                    continue;

                if (animating.Contains(existingRT))
                    continue;

                if (!finalIndexByCard.TryGetValue(existingCard, out int newIndex))
                    continue;

                AnimateCardInMeldToSlot(
                    existingRT,
                    updatedRowGO.transform,
                    newIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );

                ApplyCardInteractivityForParent(existingGO, updatedRowGO.transform);
            }

            foreach (var c in list)
            {
                var cardGO = GetOrCreateCardGO(c);
                if (cardGO == null)
                    continue;

                SetCardAsFront(cardGO, c);

                Transform sourceHand = HandPanelP1;

                if (!finalIndexByCard.TryGetValue(c, out int targetIndex))
                    continue;

                AnimateCardFromHandToParentSlot(
                    cardGO,
                    sourceHand,
                    updatedRowGO.transform,
                    targetIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );

            }

            selected.Clear();
            selectedMeldIndex = -1;

            if (SelectedMeldText != null)
                SelectedMeldText.text = "Selected Meld: none";

            StartCoroutine(EndAfterMeldAnim(
                CardMoveDuration,
                updatedRowGO.transform,
                finalMeldCards
            ));
        }

        private IEnumerator EndLocalPendingMeldVisual()
        {
            yield return new WaitForSecondsRealtime(
                HandToMeldCurveData != null
                    ? Mathf.Max(0.05f, HandToMeldCurveData.DesiredDuration + 0.10f)
                    : Mathf.Max(0.05f, CardMoveDuration + 0.10f)
            );

            suppressRefresh = false;

            // Do not force Refresh here.
            // The backend game:state_updated will rebuild the authoritative meld.
            RefreshInputInteractivity();
        }
        private bool CanActDuringHandIncomingAnimation()
        {
            if (GM == null || GM.S == null) return false;
            if (professionalDeckRefillRunning) return false;
            if (openingDealRunning) return false;
            if (GM.S.RoundEnded) return false;

            // Allow actions while a card is animating into hand
            // as long as we explicitly enabled this mode.
            return allowHandSelectionWhileAnimating;
        }
        private void DisableMovingCardInteraction(GameObject cardGO)
        {
            if (cardGO == null) return;

            var btn = cardGO.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.interactable = false;
            }

            SetHandDragEnabled(cardGO, false);
            SetCardRaycastBlocking(cardGO, false);

            var cv = cardGO.GetComponent<CardView>();
            if (cv != null)
            {
                cv.SetSelected(false);
                cv.SetTurnHalo(false);
            }
        }
        private void RequestDeferredRefresh(float delay = 0.02f)
        {
            pendingRefreshVersion++;

            if (deferredRefreshCo != null)
                StopCoroutine(deferredRefreshCo);

            deferredRefreshCo = StartCoroutine(DeferredRefreshCo(pendingRefreshVersion, delay));
        }

        private IEnumerator DeferredRefreshCo(int version, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);

            // Let logic continue immediately, but avoid fighting with current frame reparenting
            if (version != pendingRefreshVersion)
                yield break;

            Refresh();
            deferredRefreshCo = null;
        }
        private int GetLocalActionPlayerIndex()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer)
                return 0; // local/bottom hand is always player index 0 in multiplayer

            return GM != null && GM.S != null ? GM.S.CurrentPlayerIndex : 0;
        }
        public void OnMeldsPanelClicked(int playerIndex)
        {
            Debug.Log($"[UI] EMPTY MELD PANEL clicked player={playerIndex} selected={selected.Count}");

            bool isMultiplayer = Game.Managers.GameModeManager.IsMultiplayer;

            if (isMultiplayer)
                playerIndex = 0;

            if (GM == null || GM.S == null || GM.S.Players == null)
                return;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return;

            Transform meldPanel = GetMeldPanelForPlayer(playerIndex);

            if (meldPanel == null)
            {
                Debug.LogWarning($"[UI] OnMeldsPanelClicked failed: meldPanel is null for player={playerIndex}");
                return;
            }

            // ─────────────────────────────────────────────────────────────
            // MULTIPLAYER REQUEST-ONLY FLOW
            // No optimistic movement/animation here.
            // Server must confirm through game:state_updated.
            // ─────────────────────────────────────────────────────────────
            if (isMultiplayer)
            {
                if (!CanAttemptMultiplayerMeldAction(out var mpBlockReason))
                {
                    AppendLog(mpBlockReason);
                    Debug.LogWarning("[UI] Multiplayer meld blocked: " + mpBlockReason);
                    ResetAfterRejectedMultiplayerMove();
                    return;
                }

                if (selected.Count == 0)
                {
                    AppendLog("Select card(s) first.");
                    return;
                }

                // 1 or 2 cards = add to existing meld fallback.
                if (selected.Count < 3)
                {
                    int targetMeldIndex = ResolveMeldIndexFromPointer(0, meldPanel);

                    // If the actual row/card click set selectedMeldIndex, use that as fallback.
                    if (targetMeldIndex < 0)
                        targetMeldIndex = selectedMeldIndex;

                    // IMPORTANT:
                    // Do NOT default to meld 0 anymore.
                    // That was the bug causing every add-to-meld to go to first row.
                    if (targetMeldIndex < 0 ||
                        targetMeldIndex >= GM.S.Players[0].Melds.Count)
                    {
                        AppendLog("Click the existing meld row you want to add to.");
                        Debug.LogWarning(
                            $"[UI] Add-to-meld target not resolved. " +
                            $"selectedMeldIndex={selectedMeldIndex} meldCount={GM.S.Players[0].Melds.Count}"
                        );
                        return;
                    }

                    selectedMeldIndex = targetMeldIndex;

                    Debug.Log(
                        $"[UI] Multiplayer request AddToExistingMeld " +
                        $"meld={targetMeldIndex} selected={selected.Count}"
                    );

                    TryAddSelectedCardsToExistingMeld(0, targetMeldIndex, meldPanel).Forget();
                    return;
                }
                // 3+ cards = create new meld request — UNLESS the selection
                // would actually merge into an existing meld of the same shape.
                // In that case we must route through the same add-to-meld path
                // the 1–2 card branch uses, so the animation flies straight to
                // the existing meld row instead of flashing toward a new slot
                // for a frame and then snapping when the server confirms.
                var movingCards = selected.ToList();

                int autoMergeIndex = GM.FindMergeTargetMeldIndex(movingCards);
                if (autoMergeIndex >= 0)
                {
                    selectedMeldIndex = autoMergeIndex;

                    Debug.Log(
                        $"[UI] Multiplayer auto-merge — routing 3+ cards through " +
                        $"AddToExistingMeld meld={autoMergeIndex} selected={movingCards.Count}"
                    );

                    TryAddSelectedCardsToExistingMeld(0, autoMergeIndex, meldPanel).Forget();
                    return;
                }

                if (!GM.MeldSelected(movingCards, out var meldRequestReason))
                {
                    AppendLog("Meld failed: " + meldRequestReason);
                    Debug.LogWarning("[UI] Multiplayer meld request failed: " + meldRequestReason);
                    ResetAfterRejectedMultiplayerMove();
                    return;
                }

                // Exact offline visual path.
                // Do NOT call Refresh() here.
                AnimateMultiplayerCreateMeldExactlyLikeOffline(movingCards);

                AppendLog("Meld sent. Waiting for server.");
                return;
            }

            // ─────────────────────────────────────────────────────────────
            // ORIGINAL OFFLINE FLOW
            // ─────────────────────────────────────────────────────────────

            bool allowDuringIncomingAnim = CanActDuringHandIncomingAnimation();

            if ((inputLocked && !allowDuringIncomingAnim) ||
                professionalDeckRefillRunning ||
                (suppressRefresh && !allowDuringIncomingAnim))
            {
                return;
            }

            if (GM == null || GM.S == null || GM.S.RoundEnded)
                return;

            if (GM.S.CurrentPlayerIndex != playerIndex)
            {
                AppendLog("Not your turn.");
                return;
            }

            if (selected.Count < 3)
            {
                AppendLog("Select 3+ cards, then click Melds area to create a meld.");
                return;
            }

            var offlineMovingCards = selected.ToList();

            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            if (GM.MeldSelected(offlineMovingCards, out var offlineReason))
            {
                int meldIndex = GM.LastAffectedMeldIndex;

                if (meldIndex < 0 || meldIndex >= GM.S.Players[playerIndex].Melds.Count)
                {
                    EndSuppressedRefresh();
                    AppendLog("Meld animation failed: invalid target meld index.");
                    return;
                }

                var rowGO = GetOrCreateMeldRow(playerIndex, meldIndex, meldPanel);

                if (rowGO == null)
                {
                    EndSuppressedRefresh();
                    AppendLog("Meld animation failed: row is null.");
                    return;
                }

                bool tookPotA = !potABefore && GM.S.PotA.Taken;
                bool tookPotB = !potBBefore && GM.S.PotB.Taken;

                HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

                var finalMeldCards = GetDisplayCardsForMeld(GM.S.Players[playerIndex].Melds[meldIndex]);

                ApplyTemporaryMeldSorting(finalMeldCards);
                ApplyFinalMeldSiblingOrder(rowGO.transform, finalMeldCards);

                LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
                var movedSet = new HashSet<Card>(offlineMovingCards);
                var finalIndexByCard = new Dictionary<Card, int>();
                for (int i = 0; i < finalMeldCards.Count; i++)
                {
                    var card = finalMeldCards[i];
                    if (card != null && !finalIndexByCard.ContainsKey(card))
                        finalIndexByCard[card] = i;
                }

                foreach (var existingCard in finalMeldCards)
                {
                    if (movedSet.Contains(existingCard))
                        continue;

                    var existingGO = GetOrCreateCardGO(existingCard);
                    if (existingGO == null)
                        continue;

                    var existingRT = existingGO.GetComponent<RectTransform>();
                    if (existingRT == null)
                        continue;

                    if (existingRT.parent != rowGO.transform)
                        continue;

                    if (animating.Contains(existingRT))
                        continue;

                    if (!finalIndexByCard.TryGetValue(existingCard, out int newIndex))
                        continue;

                    AnimateCardInMeldToSlot(
                        existingRT,
                        rowGO.transform,
                        newIndex,
                        finalMeldCards.Count,
                        CardMoveDuration
                    );

                    ApplyCardInteractivityForParent(existingGO, rowGO.transform);
                }

                foreach (var c in offlineMovingCards)
                    RemoveCardFromAllUIOrders(c);

                foreach (var c in offlineMovingCards)
                {
                    var cardGO = GetOrCreateCardGO(c);
                    if (cardGO == null)
                        continue;

                    Transform sourceHand = playerIndex == 0 ? HandPanelP1 : HandPanelP2;

                    if (!finalIndexByCard.TryGetValue(c, out int targetIndex))
                        continue;

                    AnimateCardFromHandToParentSlot(
                        cardGO,
                        sourceHand,
                        rowGO.transform,
                        targetIndex,
                        finalMeldCards.Count,
                        CardMoveDuration
                    );

                }

                selected.Clear();

                StartCoroutine(EndAfterMeldAnim(
                    CardMoveDuration,
                    rowGO.transform,
                    finalMeldCards
                ));

                return;
            }

            EndSuppressedRefresh();
            AppendLog("Meld failed: " + offlineReason);
        }
        public async Task ForceEndBackendOpeningAnimationAsync()
        {
            openingDealRunning = false;
            suppressRefresh = false;
            refreshPending = false;

            selected.Clear();
            selectedMeldIndex = -1;

            // Keep actual gameplay lock from GameManager.
            await UniTask.Delay(500);
            SetInputLocked(false);
            SetInputLocked(GM != null && GM.InputLocked);

            SetFinalDrawDeckSpriteVisible(true);

            Refresh();
            RefreshInputInteractivity();

            Debug.Log("[UI] ForceEndBackendOpeningAnimation");
        }



        private Vector3 GetHandTargetWorldPosition(RectTransform movingCardRT, RectTransform handRect, int cardCount, int index)
        {
            if (movingCardRT == null || handRect == null)
                return handRect != null ? handRect.position : Vector3.zero;

            Vector2 anchored = GetHandSlotLocalPosition(handRect, cardCount, index);

            // Final snapped hand card uses:
            // anchorMin = anchorMax = (0.5, 0.5)
            // pivot = (0.5, 0.5)
            // anchoredPosition = anchored
            //
            // So first get the final slot CENTER in hand local space.
            float slotLocalX = anchored.x;
            float slotLocalY = anchored.y;

            // During animation, movingCardRT still has its current pivot
            // (for discard cards usually 0,1), so offset the target point
            // so that THIS current pivot lands where it should before snap.
            float pivotOffsetX = movingCardRT.rect.width * (movingCardRT.pivot.x - 0.5f);
            float pivotOffsetY = movingCardRT.rect.height * (movingCardRT.pivot.y - 0.5f);

            Vector3 localPoint = new Vector3(
                slotLocalX + pivotOffsetX,
                slotLocalY + pivotOffsetY,
                0f
            );

            return handRect.TransformPoint(localPoint);
        }

        private void ClearSelectionVisuals()
        {
            if (selected.Count == 0) return;

            foreach (var card in selected.ToList())
            {
                if (card == null) continue;

                if (cardViews.TryGetValue(card, out var go) && go != null)
                {
                    var cv = go.GetComponent<CardView>();
                    if (cv != null)
                    {
                        cv.SetSelected(false);
                        SetCardDebugText(cv, card.ToString());
                    }
                }
            }

            selected.Clear();
        }

        private void AnimateCardFromHandToParentSlot(
    GameObject cardGO,
    Transform sourceHand,
    Transform targetParent,
    int orderIndex,
    int totalCards,
    float duration = -1f,
    bool animateScale = true,
    float finalScale = 1f)
        {
            if (cardGO == null || sourceHand == null || targetParent == null) return;

            cardGO.SetActive(true);
            var cardRT = cardGO.GetComponent<RectTransform>();
            if (cardRT == null) return;

            if (duration < 0f)
                duration = HandToMeldCurveData != null ? HandToMeldCurveData.DesiredDuration : CardMoveDuration;

            // DISCARD path unchanged
            if (targetParent == DiscardPanel)
            {
                var discardRect = targetParent as RectTransform;
                if (discardRect == null || AnimationLayer == null)
                    return;

                KillTween(cardRT, false);

                var cv0 = cardRT.GetComponent<CardView>();
                Card movingCard0 = cv0 != null ? cv0.Card : null;
                if (cv0 != null) cv0.SetSelected(false);

                DisableMovingCardInteraction(cardGO);

                int playerIndex0 = (sourceHand == HandPanelP1) ? 0 : 1;

                Vector2 startSize0 = GetCurrentCardSize(cardRT);
                if (startSize0.x <= 0.001f || startSize0.y <= 0.001f)
                    startSize0 = GetHandTargetSize();

                Vector2 endSize0 = GetDiscardTargetSize();

                Vector3 currentWorldPos = cardRT.position;
                Quaternion currentWorldRot = cardRT.rotation;

                SetRectTransformWithoutVisualJump(
                    cardRT,
                    AnimationLayer,
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    startSize0
                );

                BringAnimationLayerToFront();
                cardRT.position = currentWorldPos;
                cardRT.rotation = currentWorldRot;
                cardRT.localScale = Vector3.one;
                cardRT.sizeDelta = startSize0;
                cardRT.SetAsLastSibling();

                Vector3 endWorldPos0 = GetExactDiscardTargetWorldPosition(discardRect, orderIndex);
                Quaternion endWorldRot0 = Quaternion.identity;

                if (GM != null && GM.S != null && playerIndex0 >= 0 && playerIndex0 < GM.S.Players.Count)
                {
                    AnimateHandToCurrentOrder(
                        sourceHand,
                        playerIndex0,
                        GM.S.Players[playerIndex0].Hand,
                        duration,
                        movingCard0
                    );
                }

                AnimateMoveToDiscardAsync(
                    cardRT,
                    targetParent,
                    orderIndex,
                    duration,
                    endWorldPos0,
                    endWorldRot0,
                    endSize0
                ).Forget();

                return;
            }

            // MELD path: animate INSIDE the target row, not under AnimationLayer
            var rowRect = targetParent as RectTransform;
            if (rowRect == null) return;

            KillTween(cardRT, false);

            var cv = cardRT.GetComponent<CardView>();
            Card movingCard = cv != null ? cv.Card : null;
            if (cv != null) cv.SetSelected(false);

            DisableMovingCardInteraction(cardGO);

            int sourcePlayerIndex = (sourceHand == HandPanelP1) ? 0 : 1;

            Meld meld = null;
            int targetPlayerIndex = GetPlayerIndexFromMeldRow(targetParent);
            int meldIndex = targetParent.GetSiblingIndex();



            if (GM != null && GM.S != null &&
                targetPlayerIndex >= 0 && targetPlayerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[targetPlayerIndex].Melds.Count)
            {
                meld = GM.S.Players[targetPlayerIndex].Melds[meldIndex];
            }

            GetResolvedMeldMetrics(targetParent, totalCards, out float resolvedWidth, out float resolvedHeight, out float resolvedOverlap);
            Vector2 resolvedSize = new Vector2(resolvedWidth, resolvedHeight);

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, orderIndex, totalCards);
            Vector2 finalAnchoredPos = GetMeldCardAnchoredPosition(
                meld,
                orderIndex,
                horizontal,
                resolvedOverlap,
                resolvedWidth,
                resolvedHeight
            );
            Quaternion finalLocalRot = horizontal ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;

            if (GM != null && GM.S != null &&
                sourcePlayerIndex >= 0 && sourcePlayerIndex < GM.S.Players.Count)
            {
                AnimateHandToCurrentOrder(
                    sourceHand,
                    sourcePlayerIndex,
                    GM.S.Players[sourcePlayerIndex].Hand,
                    duration,
                    movingCard
                );
            }

            Vector2 startSize = GetCurrentCardSize(cardRT);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetHandTargetSize();

            Vector3 worldStart = cardRT.position;
            Quaternion worldStartRot = cardRT.rotation;

            // Put the card into its FINAL parent and FINAL anchor/pivot BEFORE animating
            SetRectTransformWithoutVisualJump(
                cardRT,
                rowRect,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                startSize
            );

            // Restore exact visual start after reparent
            cardRT.anchoredPosition = GetAnchoredPositionInParentForCurrentPivot(cardRT, rowRect, worldStart);
            cardRT.localRotation = Quaternion.Inverse(rowRect.rotation) * worldStartRot;
            cardRT.localScale = Vector3.one;
            cardRT.sizeDelta = startSize;
            cardRT.SetSiblingIndex(orderIndex + 1);

            SetCardTemporarySorting(cardGO, MeldAnimSortingBase + orderIndex);
            animMeldOrder[cardRT] = orderIndex;
            RefreshAnimatingMeldVisualOrder();

            AnimateMoveToMeldAsync(
                cardRT,
                targetParent,
                orderIndex,
                totalCards,
                duration,
                resolvedSize,
                finalAnchoredPos,
                finalLocalRot,
                horizontal
            ).Forget();
        }
        private void GetMeldLayoutMetrics(RectTransform rowRect, int totalCards, out float cardWidth, out float cardHeight, out float overlap)
        {
            cardWidth = MeldCardWidth;
            cardHeight = MeldCardHeight;
            overlap = MeldVerticalOverlap;
        }
        private Vector3 GetExactMeldTopLeftWorldPosition(Transform row, int orderIndex, int totalCards)
        {
            var rowRect = row as RectTransform;
            if (rowRect == null) return row != null ? row.position : Vector3.zero;

            Meld meld = null;


            int playerIndex = GetPlayerIndexFromMeldRow(row);

            int meldIndex = row.GetSiblingIndex();

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            GetResolvedMeldMetrics(row, totalCards, out float cardWidth, out float cardHeight, out float overlap);

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, orderIndex, totalCards);
            Vector2 anchored = GetMeldCardAnchoredPosition(
                meld,
                orderIndex,
                horizontal,
                overlap,
                cardWidth,
                cardHeight
            );

            return GetWorldPointFromAnchoredTopLeft(rowRect, anchored);
        }

        private async UniTask AnimateMoveToDiscardAsync(
        RectTransform cardRT,
        Transform targetParent,
        int orderIndex,
        float duration,
        Vector3 endWorldPos,
        Quaternion endWorldRot,
        Vector2 endSize,
        int finalDiscardCountOverride = -1)
        {
            if (cardRT == null || targetParent == null) return;

            Vector2 startSize = cardRT.sizeDelta;
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetHandTargetSize();

            if (AnimationLayer != null && cardRT.parent != AnimationLayer)
            {
                Vector3 pos = cardRT.position;
                Quaternion rot = cardRT.rotation;

                SetRectTransformWithoutVisualJump(
                    cardRT,
                    AnimationLayer,
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    startSize
                );

                BringAnimationLayerToFront();
                cardRT.position = pos;
                cardRT.rotation = rot;
                cardRT.localScale = Vector3.one;
                cardRT.sizeDelta = startSize;
                cardRT.SetAsLastSibling();
            }
            int finalDiscardCount = finalDiscardCountOverride > 0
                            ? finalDiscardCountOverride
                            : (GM != null && GM.S != null && GM.S.Discard != null
                                ? GM.S.Discard.Cards.Count
                                : Mathf.Max(1, orderIndex + 1));

            AnimateDiscardPileReflowForIncomingCard(
                finalDiscardCount,
                orderIndex,
                duration,
                cardRT
            );
            await AnimateGenericToRotation(
                cardRT,
                endWorldPos,
                endWorldRot,
                duration,
                DiscardCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.HandToDiscard
            );

            if (cardRT == null) return;

            PlaceCardInDiscardWithoutPop(cardRT, orderIndex);
            ApplyCardInteractivityForParent(cardRT.gameObject, targetParent);
        }
        private async UniTask AnimateMoveToMeldAsync(
    RectTransform cardRT,
    Transform targetParent,
    int orderIndex,
    int totalCards,
    float duration,
    Vector2 resolvedSize,
    Vector2 finalAnchoredPos,
    Quaternion finalLocalRot,
    bool horizontal)
        {
            if (cardRT == null || targetParent == null) return;

            var rowRect = targetParent as RectTransform;
            if (rowRect == null) return;

            SetHandDragEnabled(cardRT.gameObject, false);

            // IMPORTANT:
            // Card is already inside the target row with final anchor/pivot.
            // So animate directly in local row space.
            await AnimateRectTransformLocal(
                cardRT,
                finalAnchoredPos,
                finalLocalRot,
                resolvedSize,
                duration,
                HandToMeldCurveData.Curve
            );

            if (cardRT == null) return;

            animMeldOrder.Remove(cardRT);
            RefreshAnimatingMeldVisualOrder();

            var cv = cardRT.GetComponent<CardView>();
            Card card = cv != null ? cv.Card : null;
            if (card != null)
            {
                var liveDestination = GetLiveDestination(card);
                bool stillBelongsToMeld =
                    liveDestination == CardVisualDestination.MeldP1 ||
                    liveDestination == CardVisualDestination.MeldP2;

                if (!stillBelongsToMeld || cardRT.parent != targetParent)
                {
                    ClearCardTemporarySorting(cardRT.gameObject);
                    RequestCardVisualReconcile(card);
                    return;
                }
            }

            cardRT.SetSiblingIndex(orderIndex + 1);

            SetHandDragEnabled(cardRT.gameObject, false);
            ApplyCardInteractivityForParent(cardRT.gameObject, targetParent);
        }
        private void EnsureMeldPanelsAboveHands()
        {
            if (MeldsPanelP1 != null)
            {
                var p = MeldsPanelP1.parent;
                if (p != null) p.SetAsLastSibling();
            }

            if (MeldsPanelP2 != null)
            {
                var p = MeldsPanelP2.parent;
                if (p != null) p.SetAsLastSibling();
            }
        }
        private async UniTask AnimateRectTransformLocal(
    RectTransform rt,
    Vector2 endAnchoredPos,
    Quaternion endLocalRot,
    Vector2 endSize,
    float duration,
    AnimationCurve curve = null,
    Action<float> onProgress = null)
        {
            if (rt == null) return;

            KillTween(rt, false);
            int version = RegisterAnimationStart(rt);

            Vector2 startPos = rt.anchoredPosition;
            Quaternion startRot = rt.localRotation;

            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = endSize;

            float d = Mathf.Max(0.0001f, ScaledDuration(duration));
            float t = 0f;

            try
            {
                while (t < d)
                {
                    if (!IsAnimationCurrent(rt, version) || rt == null)
                        return;

                    float p = t / d;

                    // 🔥 Smooth ease-out (fast start, slow end)
                    float e;
                    if (curve != null && curve.length > 0)
                    {
                        e = curve.Evaluate(p);
                    }
                    else
                    {
                        // Ease-Out Cubic (very smooth for UI)
                        e = 1f - Mathf.Pow(1f - p, 3f);
                    }

                    // 🔥 Smooth interpolation (NO unclamped)
                    rt.anchoredPosition = Vector2.Lerp(startPos, endAnchoredPos, e);
                    rt.localRotation = Quaternion.Lerp(startRot, endLocalRot, e);

                    // 👇 Slightly damp size change (reduces "snappy" feel)
                    float sizeE = Mathf.Lerp(e, 1f - Mathf.Pow(1f - p, 2f), 0.5f);
                    rt.sizeDelta = Vector2.Lerp(startSize, endSize, sizeE);

                    rt.localScale = Vector3.one;

                    onProgress?.Invoke(e);

                    t += Time.deltaTime; // 🔥 smoother than unscaled
                    await UniTask.Yield(PlayerLoopTiming.Update);
                }

                if (!IsAnimationCurrent(rt, version) || rt == null)
                    return;

                // Final snap (clean)
                rt.anchoredPosition = endAnchoredPos;
                rt.localRotation = endLocalRot;
                rt.sizeDelta = endSize;
                rt.localScale = Vector3.one;
            }
            finally
            {
                RegisterAnimationEnd(rt, version);
            }
        }


        private Quaternion GetExactMeldTargetWorldRotation(Transform row, int orderIndex, int totalCards)
        {
            var rowRect = row as RectTransform;
            if (rowRect == null) return row != null ? row.rotation : Quaternion.identity;

            Meld meld = null;
            int playerIndex = GetPlayerIndexFromMeldRow(row);

            int meldIndex = row.GetSiblingIndex();

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, orderIndex, totalCards);
            return horizontal
                ? rowRect.rotation * Quaternion.Euler(0f, 0f, 90f)
                : rowRect.rotation;
        }
        private void PlaceCardInDiscardWithoutPop(RectTransform rt, int index)
        {
            if (rt == null || DiscardPanel == null) return;

            var panel = DiscardPanel as RectTransform;
            if (panel == null) return;

            // A GO landing here can be SetActive(false) if it was previously hidden
            // by the pickup-discard animation. Re-enable so the slot is visible.
            if (rt.gameObject != null && !rt.gameObject.activeSelf)
                rt.gameObject.SetActive(true);

            rt.SetParent(panel, false);
            SetupCardRectForDiscard(rt);
            rt.anchoredPosition = GetDiscardAnchoredPositionForIndex(index);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(index);

            DisableCardTopRender(rt.gameObject);
            SetCardRaycastBlocking(rt.gameObject, false);
        }
        private void EnableCardTopRender(GameObject cardGO, int sortingOrder = 500)
        {
            if (cardGO == null) return;

            var marker = cardGO.GetComponent<TemporaryCardTopCanvas>();
            if (marker == null)
                marker = cardGO.AddComponent<TemporaryCardTopCanvas>();

            var canvas = cardGO.GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = cardGO.AddComponent<Canvas>();
                marker.AddedCanvas = true;
            }
            else
            {
                marker.AddedCanvas = false;
            }

            canvas.overrideSorting = true;
            canvas.sortingOrder = sortingOrder;

            var raycaster = cardGO.GetComponent<GraphicRaycaster>();
            if (raycaster == null)
            {
                raycaster = cardGO.AddComponent<GraphicRaycaster>();
                marker.AddedRaycaster = true;
            }
            else
            {
                marker.AddedRaycaster = false;
            }

            // During drag, do not let the dragged card block itself.
            raycaster.enabled = false;

            var cg = cardGO.GetComponent<CanvasGroup>();
            if (cg == null)
                cg = cardGO.AddComponent<CanvasGroup>();

            cg.blocksRaycasts = false;
            cg.interactable = false;
            cg.alpha = 0.92f;
        }

        private void DisableCardTopRender(GameObject cardGO)
        {
            if (cardGO == null) return;

            var marker = cardGO.GetComponent<TemporaryCardTopCanvas>();

            var cg = cardGO.GetComponent<CanvasGroup>();
            if (cg != null)
            {
                cg.alpha = 1f;
                cg.blocksRaycasts = true;
                cg.interactable = true;
            }

            var raycaster = cardGO.GetComponent<GraphicRaycaster>();
            if (raycaster != null)
            {
                if (marker != null && marker.AddedRaycaster)
                    Destroy(raycaster);
                else
                    raycaster.enabled = true;
            }

            var canvas = cardGO.GetComponent<Canvas>();
            if (canvas != null)
            {
                if (marker != null && marker.AddedCanvas)
                {
                    Destroy(canvas);
                }
                else
                {
                    canvas.overrideSorting = false;
                    canvas.sortingOrder = 0;
                }
            }

            if (marker != null)
                Destroy(marker);
        }
        private void RestoreDroppedHandCardState(GameObject cardGO, Transform handPanel, Card card, int ownerPlayerIndex)
        {
            if (cardGO == null || handPanel == null) return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            // Remove temporary drag canvas first
            DisableCardTopRender(cardGO);

            // Put the card back under the real hand hierarchy
            SetRectTransformWithoutVisualJump(
                rt,
                handPanel as RectTransform,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                GetHandTargetSize()
            );

            rt.localScale = Vector3.one;

            if (card != null)
                SetCardAsFront(cardGO, card);

            // The local MP hand (index 0) is always face-up and tappable regardless of
            // whose turn it is, so treat it as "current" here too — otherwise a card
            // dropped after an off-turn drag would be left face-wrong / raycast-disabled.
            bool isCurrentPlayerHand =
                GM != null &&
                GM.S != null &&
                ownerPlayerIndex >= 0 &&
                (ownerPlayerIndex == GM.S.CurrentPlayerIndex ||
                 (Game.Managers.GameModeManager.IsMultiplayer && ownerPlayerIndex == 0));

            UpdateCardVisual(cardGO, card, isCurrentPlayerHand);
            ApplyCardInteractivityForParent(cardGO, handPanel);
            SetCardRaycastBlocking(cardGO, isCurrentPlayerHand);
        }
        private void PlaceCardInMeldWithoutPop(RectTransform rt, Transform row, int orderIndex, int totalCards)
        {
            DisableCardTopRender(rt.gameObject);
            if (rt == null || row == null) return;

            // Symmetry with SnapCardToMeldSlot: never park a card in a meld
            // row if that card is in discard motion. Even though most callers
            // of PlaceCardInMeldWithoutPop are meld-only animation paths, a
            // stale optimistic meld + an in-flight discard for the same Card
            // would otherwise produce the flash-in-meld symptom.
            var cvCheck = rt.GetComponent<CardView>();
            if (cvCheck != null && cvCheck.Card != null &&
                (cardsMovingToDiscard.Contains(cvCheck.Card) ||
                 cardsForcedToDiscardAnimation.Contains(cvCheck.Card)))
            {
                return;
            }

            var rowRect = row as RectTransform;
            if (rowRect == null) return;

            GetResolvedMeldMetrics(row, totalCards, out float cardWidth, out float cardHeight, out float overlap);
            rt.SetParent(row, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(cardWidth, cardHeight);
            rt.localScale = Vector3.one;

            bool horizontal = false;
            Meld meld = null;

            int meldIndex = row.GetSiblingIndex();
            int playerIndex = GetPlayerIndexFromMeldRow(row);
            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            int visualIndex = orderIndex;
            horizontal = ShouldRotateMeldCardHorizontal(meld, visualIndex, totalCards);

            rt.anchoredPosition = GetMeldCardAnchoredPosition(
                meld,
                visualIndex,
                horizontal,
                overlap,
                cardWidth,
                cardHeight
            );
            ApplyMeldCardOrientation(rt, horizontal);
            rt.SetSiblingIndex(orderIndex + 1);
        }
        private void RefreshSelectedCardVisuals()
        {
            foreach (var kv in cardViews)
            {
                if (kv.Value == null) continue;

                var go = kv.Value;
                var cv = go.GetComponent<CardView>();
                if (cv == null || cv.Card == null) continue;

                bool isSelected = selected.Contains(cv.Card);
                cv.SetSelected(isSelected);
                cv.SetDebugText(isSelected ? "[*] " + cv.Card.ToString() : cv.Card.ToString());
            }
        }
        public void OnDiscardPileClicked()
        {
            if (professionalDeckRefillRunning) return;
            if (GM == null || GM.S == null || GM.S.RoundEnded) return;

            var S = GM.S;

            // IMPORTANT:
            // While a discard animation is still resolving, we still want to allow
            // taking the discard pile at the start of the next turn.
            bool allowTakeDuringSuppressedRefresh =
    suppressRefresh && S.Phase == TurnPhase.MustDrawOrTakeDiscard;

            bool allowPlayDuringIncomingAnim =
                suppressRefresh &&
                allowHandSelectionWhileAnimating &&
                (S.Phase == TurnPhase.CanMeld || S.Phase == TurnPhase.MustDiscardOrClose);

            bool allowDuringSuppressedRefresh =
                allowTakeDuringSuppressedRefresh || allowPlayDuringIncomingAnim;

            if (inputLocked && !allowDuringSuppressedRefresh) return;
            if (suppressRefresh && !allowDuringSuppressedRefresh) return;

            if (S.Phase == TurnPhase.MustDrawOrTakeDiscard)
            {
                OnTakeDiscard();
                return;
            }

            if (S.Phase == TurnPhase.CanMeld || S.Phase == TurnPhase.MustDiscardOrClose)
            {
                if (selected.Count != 1)
                {
                    AppendLog("Select exactly 1 card to discard (then click discard pile).");
                    return;
                }

                var card = selected.First();
                var cardGO = GetOrCreateCardGO(card);
                if (cardGO == null || DiscardPanel == null) return;

                // Validate the discard BEFORE committing to any animation, so a
                // rule-blocked discard (e.g. Classic: last card can't close
                // without a Buraco after a pot was taken) shows a message and
                // runs NO animation — the card stays in hand.
                if (!GM.CanDiscard(card, out var discardBlockReason))
                {
                    AppendLog(discardBlockReason);
                    return;
                }

                int sourcePlayerIndex = S.CurrentPlayerIndex;
                Transform sourceHand = (sourcePlayerIndex == 0) ? HandPanelP1 : HandPanelP2;

                bool potABefore = GM.S.PotA.Taken;
                bool potBBefore = GM.S.PotB.Taken;
                int playerBefore = GM.S.CurrentPlayerIndex;

                suppressRefresh = true;
                refreshPending = false;

                cardsMovingToDiscard.Add(card);
                cardsForcedToDiscardAnimation.Add(card);

                GM.DiscardSelected(card);
                RemoveCardFromAllUIOrders(card);

                // Reflow old hand immediately
                if (GM != null && GM.S != null && sourcePlayerIndex >= 0 && sourcePlayerIndex < GM.S.Players.Count)
                {
                    AnimateHandToCurrentOrder(
                        sourceHand,
                        sourcePlayerIndex,
                        GM.S.Players[sourcePlayerIndex].Hand,
                        CardMoveDuration,
                        card
                    );
                }

                // Single owner-controlled motion
                RequestCardVisualReconcile(card);

                // IMPORTANT: do not keep UI globally suppressed forever
                EndSuppressedRefreshWithoutUnlock();

                selected.Clear();
                return;
            }

            AppendLog("Discard pile click: Take discard (start of turn) or Discard 1 selected card (during turn).");
        }


        private void SnapHandNowToGameState(int playerIndex)
        {
            if (GM == null || GM.S == null) return;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return;

            Transform handPanel = (playerIndex == 0) ? HandPanelP1 : HandPanelP2;
            if (handPanel == null) return;

            var handRect = handPanel as RectTransform;
            if (handRect == null) return;

            var player = GM.S.Players[playerIndex];
            if (player == null || player.Hand == null) return;

            var displayOrder = GetOrCreateUIHandOrder(playerIndex, player.Hand);
            bool isCurrentPlayer = (GM.S.CurrentPlayerIndex == playerIndex);

            for (int i = 0; i < displayOrder.Count; i++)
            {
                var card = displayOrder[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                // Only snap cards that are still actually in this hand.
                if (rt.parent == handPanel)
                {
                    KillTween(rt, false);
                    SnapCardToHandSlot(go, handPanel, i, displayOrder.Count);
                }

                UpdateCardVisual(go, card, isCurrentPlayer);
                ApplyCardInteractivityForParent(go, handPanel);
            }
        }
        private void ApplyMovingHandCardInteractivity(GameObject cardGO, int ownerPlayerIndex)
        {
            if (cardGO == null || GM == null || GM.S == null)
                return;

            var cv = cardGO.GetComponent<CardView>();
            var btn = cardGO.GetComponent<Button>();
            var drag = cardGO.GetComponent<HandCardDragDrop>();

            Card card = cv != null ? cv.Card : null;
            bool canInteract = false;

            if (card != null)
            {
                canInteract =
                    CanSelectHandCard(ownerPlayerIndex, card) &&
                    (!inputLocked || allowHandSelectionWhileAnimating ||
                        (Game.Managers.GameModeManager.IsMultiplayer && ownerPlayerIndex == 0)) &&
                    !professionalDeckRefillRunning &&
                    !openingDealRunning &&
                    !GM.S.RoundEnded;
            }

            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.interactable = canInteract;

                if (canInteract && card != null)
                {
                    btn.onClick.AddListener(() =>
                    {
                        if (drag != null && drag.enabled && drag.ShouldBlockClick)
                            return;

                        if (selected.Contains(card))
                            selected.Remove(card);
                        else
                            selected.Add(card);

                        bool nowSelected = selected.Contains(card);

                        var view = cardGO.GetComponent<CardView>();
                        if (view != null)
                        {
                            view.SetSelected(nowSelected);
                            view.SetTurnHalo(true);
                            view.SetDebugText(nowSelected ? "[*] " + card.ToString() : card.ToString());
                        }
                    });
                }
            }

            SetHandDragEnabled(cardGO, canInteract);
            SetCardRaycastBlocking(cardGO, canInteract);

            if (cv != null)
            {
                bool selectedVisual = canInteract && selected.Contains(card);
                cv.SetSelected(selectedVisual);
                cv.SetTurnHalo(canInteract);
            }
        }

        private void EndSuppressedRefreshWithoutUnlock()
        {
            suppressRefresh = false;
            bool hadPending = refreshPending;
            refreshPending = false;

            if (hadPending)
                RequestDeferredRefresh();
            else
                Refresh();
        }
        private IEnumerator AnimateDiscardFromHand_Co(
    GameObject cardGO,
    Transform sourceHand,
    int sourcePlayerIndex,
    Card discardedCard,
    float duration)
        {
            if (cardGO == null || sourceHand == null || GM == null || GM.S == null || DiscardPanel == null || AnimationLayer == null)
            {
                cardsMovingToDiscard.Remove(discardedCard);
                discardFlightCos.Remove(discardedCard);
                yield break;
            }

            var handRect = sourceHand as RectTransform;
            var discardRect = DiscardPanel as RectTransform;
            var discardRT = cardGO.GetComponent<RectTransform>();
            cardGO.SetActive(true);

            if (handRect == null || discardRect == null || discardRT == null)
            {
                cardsMovingToDiscard.Remove(discardedCard);
                discardFlightCos.Remove(discardedCard);
                yield break;
            }

            if (sourcePlayerIndex < 0 || sourcePlayerIndex >= GM.S.Players.Count)
            {
                cardsMovingToDiscard.Remove(discardedCard);
                discardFlightCos.Remove(discardedCard);
                yield break;
            }

            var displayOrder = GetOrCreateUIHandOrder(sourcePlayerIndex, GM.S.Players[sourcePlayerIndex].Hand);
            int finalCount = displayOrder.Count;

            for (int i = 0; i < finalCount; i++)
            {
                var c = displayOrder[i];
                if (c == null || c == discardedCard) continue;

                var go = GetOrCreateCardGO(c);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;
                if (rt.parent != sourceHand) continue;

                go.SetActive(true);
                SetCardAsFront(go, c);

                AnimateCardInHandToSlot(rt, handRect, i, finalCount, duration).Forget();

                UpdateCardVisual(go, c, GM.S.CurrentPlayerIndex == sourcePlayerIndex);
                ApplyCardInteractivityForParent(go, sourceHand);
            }

            int discardIndex = Mathf.Max(0, GM.S.Discard.Cards.Count - 1);

            KillTween(discardRT, false);

            var discardView = discardRT.GetComponent<CardView>();
            if (discardView != null)
                discardView.SetSelected(false);

            DisableMovingCardInteraction(cardGO);
            cardsForcedToDiscardAnimation.Add(discardedCard);
            ForceCardIntoAnimationLayerForDiscard(cardGO);
            Vector2 startSize = GetCurrentCardSize(discardRT);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetHandTargetSize();

            Vector2 endSize = GetDiscardTargetSize();

            Vector3 currentWorldPos = discardRT.position;
            Quaternion currentWorldRot = discardRT.rotation;

            // IMPORTANT:
            // While animating, card lives under AnimationLayer so it stays above all panels.
            SetRectTransformWithoutVisualJump(
                discardRT,
                AnimationLayer,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                startSize
            );

            BringAnimationLayerToFront();
            discardRT.position = currentWorldPos;
            discardRT.rotation = currentWorldRot;
            discardRT.localScale = Vector3.one;
            discardRT.sizeDelta = startSize;
            discardRT.SetAsLastSibling();

            Vector3 endPos = GetExactDiscardTargetWorldPosition(discardRect, discardIndex);

            // Reflow the rest of the pile concurrently with the incoming card's
            // flight so the pile slides to make space WHILE the card is moving in,
            // not after it lands. The flying card is excluded.
            AnimateDiscardPileReflow(DiscardReflowDuration, discardRT);

            yield return AnimateRectTransformInterruptible(
                discardRT,
                endPos,
                Quaternion.identity,
                endSize,
                DiscardCurveData.DesiredDuration,
                DiscardCurveData.Curve
            );

            bool stillInDiscard =
                GM != null &&
                GM.S != null &&
                GM.S.Discard != null &&
                GM.S.Discard.Cards != null &&
                GM.S.Discard.Cards.Contains(discardedCard);

            if (stillInDiscard)
            {
                PlaceCardInDiscardWithoutPop(discardRT, discardIndex);

                var cv = discardRT.GetComponent<CardView>();
                if (cv != null) cv.SetSelected(false);

                ApplyCardInteractivityForParent(discardRT.gameObject, DiscardPanel);

                cardsMovingToDiscard.Remove(discardedCard);
                discardFlightCos.Remove(discardedCard);
                EndSuppressedRefreshWithoutUnlock();
                cardsForcedToDiscardAnimation.Remove(discardedCard);
                yield break;
            }

            bool wasTakenDuringFlight = cardsTakenWhileMovingToDiscard.Contains(discardedCard);

            if (TryFindCardOwnerInHand(discardedCard, out int ownerPlayerIndex))
            {
                Transform ownerHand = (ownerPlayerIndex == 0) ? HandPanelP1 : HandPanelP2;
                if (ownerHand != null)
                {
                    var ownerHandRect = ownerHand as RectTransform;
                    var ownerOrder = GetOrCreateUIHandOrder(ownerPlayerIndex, GM.S.Players[ownerPlayerIndex].Hand);
                    int targetIndex = ownerOrder.IndexOf(discardedCard);
                    if (targetIndex < 0) targetIndex = ownerOrder.Count - 1;

                    discardRT.SetParent(ownerHand, false);
                    SetupCardRectForHand(discardRT);
                    discardRT.anchoredPosition = GetHandSlotLocalPosition(ownerHandRect, ownerOrder.Count, targetIndex);
                    discardRT.localRotation = Quaternion.identity;
                    discardRT.localScale = Vector3.one;
                    discardRT.SetSiblingIndex(targetIndex);

                    SetCardAsFront(cardGO, discardedCard);
                    UpdateCardVisual(cardGO, discardedCard, GM.S.CurrentPlayerIndex == ownerPlayerIndex);
                    ApplyCardInteractivityForParent(cardGO, ownerHand);

                    if (!wasTakenDuringFlight)
                    {
                        AnimateHandToCurrentOrder(
                            ownerHand,
                            ownerPlayerIndex,
                            GM.S.Players[ownerPlayerIndex].Hand,
                            HandReflowDuration
                        );
                    }
                }
            }
            else
            {
                Transform parkParent = HiddenCardPool != null ? HiddenCardPool : AnimationLayer;
                discardRT.SetParent(parkParent, false);
                cardGO.SetActive(false);
            }

            cardsTakenWhileMovingToDiscard.Remove(discardedCard);
            cardsMovingToDiscard.Remove(discardedCard);
            discardFlightCos.Remove(discardedCard);
            EndSuppressedRefreshWithoutUnlock();
            cardsForcedToDiscardAnimation.Remove(discardedCard);
        }




        private void AnimateHandToCurrentOrderExcluding(
            Transform handPanel,
            int playerIndex,
            List<Card> actualHand,
            HashSet<Card> excludedCards,
            float duration = -1f,
            bool applyVisuals = true)
        {
            if (handPanel == null || actualHand == null) return;
            if (duration < 0f) duration = HandReflowDuration;

            var handRect = handPanel as RectTransform;
            if (handRect == null) return;

            var displayOrder = GetOrCreateUIHandOrder(playerIndex, actualHand);
            int count = displayOrder.Count;
            bool isCurrentPlayer = (GM != null && GM.S != null && GM.S.CurrentPlayerIndex == playerIndex);

            for (int i = 0; i < count; i++)
            {
                var card = displayOrder[i];
                if (card == null) continue;
                if (excludedCards != null && excludedCards.Contains(card)) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                go.SetActive(true);
                SetCardAsFront(go, card);

                if (rt.parent != handPanel)
                {
                    SetRectTransformWithoutVisualJump(
                        rt,
                        handRect,
                        new Vector2(0.5f, 0.5f),
                        new Vector2(0.5f, 0.5f),
                        new Vector2(0.5f, 0.5f),
                        GetHandTargetSize()
                    );
                }
                else
                {
                    SetupCardRectForHand(rt);
                }

                AnimateCardInHandToSlot(rt, handRect, i, count, duration).Forget();

                // During a live drag-reorder we only need to slide cards to their
                // new slots. Their sprite / selection / click-wiring don't change
                // between preview frames, so skip the per-card re-skin + interactivity
                // rewire (both do GetComponent work and RemoveAllListeners) that would
                // otherwise run for every hand card on every slot change. The drop
                // commit + deferred Refresh re-applies full visuals afterward.
                if (applyVisuals)
                {
                    UpdateCardVisual(go, card, isCurrentPlayer);
                    ApplyCardInteractivityForParent(go, handPanel);
                }
            }
        }
        private Vector3 GetDiscardTargetWorldPositionForCurrentPivot(
            RectTransform movingCardRT,
            RectTransform discardRect,
            int discardIndex,
            Vector2 finalCardSize)
        {
            if (movingCardRT == null || discardRect == null)
                return discardRect != null ? discardRect.position : Vector3.zero;

            // Final discard slot uses top-left anchored layout inside discard panel
            Vector2 anchored = GetDiscardAnchoredPositionForIndex(discardIndex);

            // This anchored position represents the final TOP-LEFT of the card
            // in discardRect local space.
            Vector3 finalTopLeftWorld = GetWorldPointFromAnchoredTopLeft(discardRect, anchored);
            Vector3 finalTopLeftLocal = discardRect.InverseTransformPoint(finalTopLeftWorld);

            // Convert from final top-left to the moving card's CURRENT pivot
            float offsetX = movingCardRT.pivot.x * finalCardSize.x;
            float offsetY = -(1f - movingCardRT.pivot.y) * finalCardSize.y;

            Vector3 targetLocal = finalTopLeftLocal + new Vector3(offsetX, offsetY, 0f);
            return discardRect.TransformPoint(targetLocal);
        }
















        private IEnumerator EndAfterAnim(float seconds)
        {
            yield return new WaitForSecondsRealtime(ScaledDuration(seconds));

            // Do NOT wait for all tweens.
            // Just allow the state refresh path to continue.
            EndSuppressedRefresh();
        }

        // -----------------------------
        // Refresh UI WITHOUT Destroy/Instantiate
        // -----------------------------
        public void Refresh()
        {
            if (GM == null || GM.S == null) return;
            var S = GM.S;
            RefreshCardCountLabels(S);
            PruneOrphanedCardViews(S);
            RefreshTurnHandHighlight();
            // Scores
            RefreshPlayerScores(S);

            if (S.Players == null || S.Players.Count < 2) return;
            if (S.Current == null) return;

            if (TopBarText != null)
            {
                TopBarText.text =
                    $"Version: {S.Rules.Version} | Turn: {S.Current.Name} | Phase: {S.Phase}\n" +
                    $"Deck: {S.Deck.Count} | DiscardTop: {S.Discard.Top} | PotA: {(S.PotA.Taken ? "Taken" : "Available")} | PotB: {(S.PotB.Taken ? "Taken" : "Available")}";
            }

            // Ensure all cards that exist in game state have a UI GO and are parented correctly.
            SyncHands(S);



            SyncDiscard(S);
            SyncMelds(S);
        }

        // Updates the in-game player scores: the combined debug block (ScoreText)
        // AND the per-player labels near each avatar/hand panel.
        //
        // Two numbers per player:
        //   • ROUND  = live points this player has laid down THIS round
        //              (ComputeLiveBoardScore — recomputed every Refresh).
        //   • TOTAL  = carried score from all previous rounds (p.Score) + ROUND,
        //              i.e. their cumulative match progress.
        private void RefreshPlayerScores(BuracoGameState S)
        {
            if (S == null || S.Players == null)
                return;

            // 1) Combined debug/overview block (if assigned).
            if (ScoreText != null)
            {
                string lines = "";
                for (int i = 0; i < S.Players.Count; i++)
                {
                    var p = S.Players[i];
                    if (p == null) continue;

                    int round = ComputeLiveBoardScore(p, S.Rules);
                    int total = round + p.Score;

                    string turnMark = (i == S.CurrentPlayerIndex) ? " (Turn)" : "";
                    lines += $"{p.Name}{turnMark}: {total} (round {round})\n";
                }
                ScoreText.text = lines.TrimEnd();
            }

            // 2) Per-player labels near each avatar/hand panel.
            //    The label is positioned by SCREEN slot (local always bottom), so
            //    map game-state player index → screen slot the same way the hand
            //    panels / turn highlight do.
            for (int i = 0; i < S.Players.Count; i++)
            {
                var valueLabel = GetScoreLabelForPlayer(i);
                var nameLabel = GetScoreNameLabelForPlayer(i);

                if (valueLabel == null && nameLabel == null)
                    continue;

                var p = S.Players[i];
                if (p == null)
                {
                    if (valueLabel != null) valueLabel.text = "";
                    if (nameLabel != null) nameLabel.text = "";
                    continue;
                }

                int round = ComputeLiveBoardScore(p, S.Rules);
                int total = round + p.Score;

                string value = FormatScoreValue(round, total);

                // Name goes in its own label if assigned (pill: name left, value
                // right); otherwise optionally prefix it onto the value label.
                if (nameLabel != null)
                {
                    nameLabel.text = p.Name;
                    if (valueLabel != null)
                        valueLabel.text = value;
                }
                else if (valueLabel != null)
                {
                    valueLabel.text = ScoreLabelIncludeNameWhenNoNameLabel
                        ? $"{p.Name}  {value}"
                        : value;
                }
            }
        }

        private string FormatScoreValue(int round, int total)
        {
            switch (ScoreLabelFormat)
            {
                case ScoreLabelStyle.TwoLines:
                    return $"Total {total}\nRound {round}";
                case ScoreLabelStyle.TotalWithRound:
                    return $"{total} (+{round})";
                case ScoreLabelStyle.RoundSlashTotal:
                default:
                    return $"{round}/{total}";
            }
        }

        // Maps a game-state player index to the score label sitting at that
        // player's SCREEN position. Mirrors GetHandPanelHighlightBg so the score
        // shows under the correct avatar in both 1v1 and 2v2.
        private TMPro.TMP_Text GetScoreLabelForPlayer(int playerIndex)
        {
            if (playerIndex == 0)
                return ScoreLabelP1; // bottom local

            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                if (playerIndex == 1)
                    return ScoreLabelP2;         // right opponent
                if (playerIndex == 2)
                    return ScoreLabelP3Partner;  // top partner
                if (playerIndex == 3)
                    return ScoreLabelP4Opponent; // left opponent
                return null;
            }

            // 1v1: opponent is shown on the TOP panel.
            if (playerIndex == 1)
                return ScoreLabelP3Partner != null ? ScoreLabelP3Partner : ScoreLabelP2;

            return null;
        }

        // Same screen-slot mapping as GetScoreLabelForPlayer, for the optional
        // separate NAME label of the dark score pill.
        private TMPro.TMP_Text GetScoreNameLabelForPlayer(int playerIndex)
        {
            if (playerIndex == 0)
                return ScoreNameP1; // bottom local

            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                if (playerIndex == 1)
                    return ScoreNameP2;         // right opponent
                if (playerIndex == 2)
                    return ScoreNameP3Partner;  // top partner
                if (playerIndex == 3)
                    return ScoreNameP4Opponent; // left opponent
                return null;
            }

            // 1v1: opponent is shown on the TOP panel.
            if (playerIndex == 1)
                return ScoreNameP3Partner != null ? ScoreNameP3Partner : ScoreNameP2;

            return null;
        }

        // Live "board score" for a player: the total points of everything they
        // have laid down (each meld's card points + its buraco bonus). Used to
        // show a running score that updates on every meld/move.
        private int ComputeLiveBoardScore(PlayerState player, RulesConfig rules)
        {
            if (player == null || player.Melds == null || rules == null)
                return 0;

            int total = 0;
            foreach (var meld in player.Melds)
            {
                if (meld == null)
                    continue;

                total += Buraco.Scoring.MeldPoints(meld, rules);
            }

            return total;
        }
        private void ForceCardIntoAnimationLayerForDiscard(GameObject cardGO)
        {
            if (cardGO == null || AnimationLayer == null) return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            Vector3 worldPos = rt.position;
            Quaternion worldRot = rt.rotation;

            Vector2 size = GetCurrentCardSize(rt);
            if (size.x <= 0.001f || size.y <= 0.001f)
                size = GetHandTargetSize();

            KillTween(rt, false);

            SetRectTransformWithoutVisualJump(
                rt,
                AnimationLayer,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                size
            );

            BringAnimationLayerToFront();

            rt.position = worldPos;
            rt.rotation = worldRot;
            rt.localScale = Vector3.one;
            rt.sizeDelta = size;
            rt.SetAsLastSibling();
        }
        private void SyncHands(BuracoGameState S)
        {
            if (S == null || S.Players == null)
                return;

            int maxPlayers = Game.Managers.GameModeManager.IsMultiplayer &&
                             Game.Managers.GameModeManager.IsTwoVsTwo
                ? 4
                : 2;

            int count = Mathf.Min(maxPlayers, S.Players.Count);

            for (int i = 0; i < count; i++)
            {
                Transform handPanel = GetHandPanelForPlayer(i);

                if (handPanel != null)
                    SyncHandForPlayer(i, handPanel, S);
            }
        }












































        private void SyncHandForPlayer(int playerIndex, Transform handPanel, BuracoGameState S)
        {
            if (handPanel == null) return;
            if (S == null || S.Players == null) return;
            if (playerIndex < 0 || playerIndex >= S.Players.Count) return;

            var player = S.Players[playerIndex];
            if (player == null) return;

            bool isCurrentPlayer = (S.CurrentPlayerIndex == playerIndex);
            bool faceDown = ShouldShowHandFaceDown(playerIndex);

            var displayOrder = GetOrCreateUIHandOrder(playerIndex, player.Hand);
            int count = displayOrder.Count;
            var handRect = handPanel as RectTransform;

            for (int i = 0; i < count; i++)
            {
                var card = displayOrder[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();

                // skipSnap: leave a LEGIT in-flight tween's POSITION alone (a card
                // reflowing inside the hand, or arriving via the animation layer).
                // We still re-apply interactivity below — only the position snap is
                // skipped so we don't fight the tween.
                bool skipSnap = false;
                if (rt != null && animating.Contains(rt))
                {
                    if (rt.parent == AnimationLayer)
                    {
                        // Arriving via the animation layer (draw / discard-pile
                        // pickup) — leave its flight alone.
                        skipSnap = true;
                    }
                    else if (rt.parent == handPanel)
                    {
                        // In-hand but animating (a reflow tween). If it's already
                        // heading to its correct slot, leave it. But if it has
                        // drifted far from the slot it SHOULD occupy for the current
                        // hand count — which happens after a discard during fast
                        // auto-play: the count drops but the card was mid-tween and
                        // never reflowed, leaving a GAP until the next card — kill
                        // the stale tween and re-snap so the gap closes immediately.
                        bool targetStillCurrent = true;

                        if (handRect != null &&
                            handReflowWorldTargets.TryGetValue(rt, out var trackedWorldTarget))
                        {
                            Vector2 correctSlot = GetHandSlotLocalPosition(handRect, count, i);
                            Vector3 correctWorldTarget = handRect.TransformPoint(new Vector3(correctSlot.x, correctSlot.y, 0f));
                            targetStillCurrent = Vector3.Distance(trackedWorldTarget, correctWorldTarget) <= 1.0f;
                        }

                        if (targetStillCurrent)
                            skipSnap = true;
                        else
                            KillTween(rt, false);
                    }
                    else
                    {
                        // Server says this card belongs in the hand but it's
                        // stranded elsewhere (e.g. on a meld row after a meld move
                        // that got interrupted/reverted/rejected). Kill the stuck
                        // tween and fall through to re-home + re-enable it.
                        KillTween(rt, false);
                    }
                }

                if (!skipSnap)
                {
                    bool canSmoothReflow =
                        rt != null &&
                        handRect != null &&
                        rt.parent == handPanel &&
                        go.activeInHierarchy &&
                        !openingDealRunning &&
                        !cardsMovingToDiscard.Contains(card) &&
                        !cardsForcedToDiscardAnimation.Contains(card);

                    if (canSmoothReflow)
                    {
                        SetupCardRectForHand(rt);
                        Vector2 correctSlot = GetHandSlotLocalPosition(handRect, count, i);

                        if (Vector2.Distance(rt.anchoredPosition, correctSlot) > 1.0f)
                        {
                            AnimateCardInHandToSlot(rt, handRect, i, count, HandReflowDuration).Forget();
                            skipSnap = true;
                        }
                    }

                    if (!skipSnap)
                        SnapCardToHandSlot(go, handPanel, i, count);
                }

                if (faceDown)
                    SetCardAsBack(go);
                else
                    UpdateCardVisual(go, card, isCurrentPlayer);

                // ALWAYS re-apply interactivity — even for an animating card that's
                // already parented to the hand. A card that was melded then returned
                // to the hand had its button stripped by DisableMovingCardInteraction;
                // if it's also still flagged animating (its return tween hasn't been
                // cleared), the old code skipped this call entirely and the card
                // stayed unselectable on the owner's turn until some later event
                // cleared the flag. Re-applying here restores selection immediately.
                ApplyCardInteractivityForParent(go, handPanel);
            }
        }

        private void SyncDiscard(BuracoGameState S)
        {
            if (DiscardPanel == null || S.Discard == null) return;

            for (int i = 0; i < S.Discard.Cards.Count; i++)
            {
                var card = S.Discard.Cards[i];
                if (card == null) continue;

                // IMPORTANT:
                // if this card is currently animating from hand -> discard,
                // do not snap it into discard yet
                if (cardsMovingToDiscard.Contains(card))
                    continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;
                if (animating.Contains(rt)) continue;

                SnapCardToDiscardSlot(go, i);

                ApplyCardInteractivityForParent(go, DiscardPanel);
                SetCardRaycastBlocking(go, false);

                var cv = go.GetComponent<CardView>();
                if (cv != null) cv.SetSelected(false);
            }

            // Clean up orphan cards still parented to DiscardPanel after a pickup.
            // Two kinds of orphan show up here:
            //   1. Real card GOs (CardView.Card != null) whose Card is no longer in
            //      S.Discard.Cards — left behind after a discard pickup if SyncHands
            //      couldn't reparent them (e.g. opponent's hand is hidden so the Card
            //      identity isn't reused on this client).
            //   2. Stray temp animation visuals (CardView.Card == null) — produced by
            //      AnimateMoveToDiscardAsync, which ends every remote-discard animation
            //      with PlaceCardInDiscardWithoutPop. The real Card-bound GO is created
            //      separately by SyncDiscard above, leaving the temp visual stacked at
            //      the same slot. After a pickup the real GO leaves and the temp stays.
            // Both kinds produce the "cards remain in the discard pile" visual.
            HashSet<Card> liveDiscardSet = null;
            if (S.Discard.Cards != null && S.Discard.Cards.Count > 0)
            {
                liveDiscardSet = new HashSet<Card>();
                foreach (var c in S.Discard.Cards)
                {
                    if (c != null) liveDiscardSet.Add(c);
                }
            }


            int childCount = DiscardPanel.childCount;
            for (int i = childCount - 1; i >= 0; i--)
            {
                var child = DiscardPanel.GetChild(i);
                if (child == null) continue;

                var cv = child.GetComponent<CardView>();
                if (cv == null) continue;

                var card = cv.Card;

                if (card != null)
                {
                    // Live discard card — leave it positioned where SyncDiscard placed it.
                    if (liveDiscardSet != null && liveDiscardSet.Contains(card))
                        continue;

                    // Mid-flight TO discard — leave it alone, it'll finish and land cleanly.
                    if (cardsMovingToDiscard.Contains(card) || cardsForcedToDiscardAnimation.Contains(card))
                        continue;
                }

                var rt = child as RectTransform;
                if (rt != null && animating.Contains(rt))
                    continue;

                if (card == null)
                {
                    // Stray temp animation visual that was parked into the pile by
                    // PlaceCardInDiscardWithoutPop at the end of a remote-discard
                    // animation. The real Card-bound GO is the authoritative one;
                    // destroy this stray so it doesn't pile up on the discard slot.
                    if (rt != null) KillTween(rt, false);
                    if (child.gameObject != null) Destroy(child.gameObject);
                    continue;
                }

                // Real card no longer in the live discard pile — park it under the
                // hidden pool so it stops rendering at a stale discard slot. Keep
                // whatever active state it already has: SnapCardToHandSlot /
                // SnapCardToDiscardSlot reactivate on reuse, and parking an inactive
                // GO avoids a brief flash at the hidden-pool position.
                if (rt != null)
                {
                    ParkCardInvisible(rt);
                }
            }
        }

        // SyncMeldsForPlayer + LayoutMeldRowsForPlayer re-touch every existing meld
        // and every card in it on every Refresh, even for moves that never touch
        // melds (draws, discards, opponent non-meld moves). That cost grows with
        // total melds laid down and is the main driver behind the client falling
        // visibly behind on slower devices once the table fills up. Melds are
        // append-only (MeldValidator only ever adds cards), so (meld count, total
        // card count) reliably detects "nothing changed" and lets us skip the
        // whole pass for the common case.
        private readonly Dictionary<int, (int meldCount, int totalCards)> _lastSyncedMeldSignature
            = new Dictionary<int, (int, int)>();

        private static (int meldCount, int totalCards) ComputeMeldSignature(PlayerState player)
        {
            int meldCount = player?.Melds?.Count ?? 0;
            int totalCards = 0;
            if (player?.Melds != null)
                for (int i = 0; i < player.Melds.Count; i++)
                    totalCards += player.Melds[i]?.Cards?.Count ?? 0;
            return (meldCount, totalCards);
        }

        private bool SyncMeldsForPlayerIfChanged(int playerIndex, Transform meldPanel, bool isCurrentPlayer, BuracoGameState state)
        {
            var player = (state?.Players != null && playerIndex < state.Players.Count) ? state.Players[playerIndex] : null;
            var sig = ComputeMeldSignature(player);

            if (_lastSyncedMeldSignature.TryGetValue(playerIndex, out var last) && last == sig)
                return false;

            SyncMeldsForPlayer(playerIndex, meldPanel, isCurrentPlayer, state);
            _lastSyncedMeldSignature[playerIndex] = sig;
            return true;
        }

        private void SyncMelds(BuracoGameState state)
        {
            if (state == null || state.Players == null)
                return;

            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                Transform localTeamPanel = GetTeamMeldPanel(true);
                Transform opponentTeamPanel = GetTeamMeldPanel(false);

#if UNITY_EDITOR
                Debug.Log(
                    $"[UI] Sync 2v2 team melds " +
                    $"localPanel={(localTeamPanel != null ? localTeamPanel.name : "NULL")} " +
                    $"opponentPanel={(opponentTeamPanel != null ? opponentTeamPanel.name : "NULL")} " +
                    $"localMelds={(state.Players.Count > 0 ? state.Players[0].Melds.Count : -1)} " +
                    $"opponentMelds={(state.Players.Count > 1 ? state.Players[1].Melds.Count : -1)}"
                );
#endif

                if (localTeamPanel != null && state.Players.Count > 0)
                    SyncMeldsForPlayerIfChanged(0, localTeamPanel, true, state);

                if (opponentTeamPanel != null && state.Players.Count > 1)
                    SyncMeldsForPlayerIfChanged(1, opponentTeamPanel, false, state);

                return;
            }

            Transform localPanel = GetMeldPanelForPlayer(0);
            Transform opponentPanel = GetMeldPanelForPlayer(1);

            if (localPanel != null && state.Players.Count > 0)
                SyncMeldsForPlayerIfChanged(0, localPanel, true, state);

            if (opponentPanel != null && state.Players.Count > 1)
                SyncMeldsForPlayerIfChanged(1, opponentPanel, false, state);
        }
        private Transform GetMeldPanelForPlayer(int playerIndex)
        {
            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                bool localTeam = playerIndex == 0 || playerIndex == 2;
                return GetTeamMeldPanel(localTeam);
            }

            if (playerIndex == 0)
            {
                if (LocalMeldsPanel != null) return LocalMeldsPanel;
                return MeldsPanelP1;
            }

            if (playerIndex == 1)
            {
                if (OpponentMeldsPanel != null) return OpponentMeldsPanel;
                return MeldsPanelP2;
            }

            return null;
        }

        private int GetPlayerIndexFromMeldPanel(Transform panel)
        {
            if (panel == null) return -1;

            if (panel == LocalMeldsPanel || panel == MeldsPanelP1)
                return 0;

            if (panel == OpponentMeldsPanel || panel == MeldsPanelP2)
                return 1;

            return -1;
        }

        private int GetPlayerIndexFromMeldRow(Transform row)
        {
            if (row == null) return -1;
            return GetPlayerIndexFromMeldPanel(row.parent);
        }
        private async void SyncMeldsForPlayer(int playerIndex, Transform meldPanel, bool isCurrentPlayer, BuracoGameState S)
        {
#if UNITY_EDITOR
            Debug.Log($"[UI] SyncMeldsForPlayer player={playerIndex}");
#endif

            if (meldPanel == null) return;
            if (S == null || S.Players == null) return;
            if (playerIndex < 0 || playerIndex >= S.Players.Count) return;

            var player = S.Players[playerIndex];
            if (player == null) return;
            if (MeldRowPrefab == null) return;

            // Shared with LayoutMeldRowsForPlayer below so each meld's display-card
            // list (which can involve a LINQ sort for Set-type melds) is computed
            // once per Refresh, not twice.
            var displayCache = new Dictionary<Meld, List<Card>>();

            for (int i = 0; i < player.Melds.Count; i++)
            {
                int meldIdx = i;
                var meld = player.Melds[meldIdx];
                if (meld == null) continue;

                var rowGO = GetOrCreateMeldRow(playerIndex, meldIdx, meldPanel);
                if (rowGO == null) continue;

                rowGO.name = $"MeldRow_P{playerIndex}_{meldIdx}";
                TagMeldTarget(rowGO, playerIndex, meldIdx);
                bool twoVsTwo =
                    Game.Managers.GameModeManager.IsMultiplayer &&
                    Game.Managers.GameModeManager.IsTwoVsTwo;

                bool isLocalTeamMeld = playerIndex == 0 || playerIndex == 2;
                string teamId = "";

                if (GM != null &&
                    GM.S != null &&
                    GM.S.Players != null &&
                    playerIndex >= 0 &&
                    playerIndex < GM.S.Players.Count)
                {
                    teamId = GM.S.Players[playerIndex].TeamId;
                }

                rowGO.name = twoVsTwo
                    ? $"TeamMeldRow_{(isLocalTeamMeld ? "Local" : "Opponent")}_{meldIdx}"
                    : $"MeldRow_P{playerIndex}_{meldIdx}";

                TagMeldTarget(
                    rowGO,
                    playerIndex,
                    meldIdx,
                    isTeamMeld: twoVsTwo,
                    isLocalTeamMeld: isLocalTeamMeld,
                    teamId: teamId
                );
                WireExistingMeldClick(rowGO, playerIndex, meldIdx, meldPanel);

                var orderedCards = GetDisplayCardsForMeld(meld, displayCache);

                for (int cIndex = 0; cIndex < orderedCards.Count; cIndex++)
                {
                    var c = orderedCards[cIndex];
                    if (c == null) continue;

                    var cardGO = GetOrCreateCardGO(c);
                    if (cardGO == null) continue;

                    TagMeldTarget(
    cardGO,
    playerIndex,
    meldIdx,
    isTeamMeld: twoVsTwo,
    isLocalTeamMeld: isLocalTeamMeld,
    teamId: teamId
);

                    var rt = cardGO.GetComponent<RectTransform>();
                    if (rt != null && animating.Contains(rt)) continue;

                    // A card that is currently mid-flight to the discard pile
                    // (or just locked onto the discard animation) must not be
                    // re-snapped into a meld row here. Without this guard the
                    // card visually flickers into one of the player's meld
                    // rows for one frame whenever a Refresh pass runs while
                    // discard / take-discard is animating.
                    if (cardsMovingToDiscard.Contains(c) ||
                        cardsForcedToDiscardAnimation.Contains(c))
                        continue;

                    SnapCardToMeldSlot(cardGO, rowGO.transform, cIndex, orderedCards.Count);
                    ApplyCardInteractivityForParent(cardGO, rowGO.transform);

                    var cv = cardGO.GetComponent<CardView>();
                    if (cv != null)
                        cv.SetSelected(false);

                    WireExistingMeldClick(cardGO, playerIndex, meldIdx, meldPanel);
                }

                // Orphan sweep: any card currently parented under this meld row
                // that is NOT actually part of the meld (per state) must be
                // evicted. This catches the "discarded card stuck in meld
                // panel" symptom that surfaces after a fast discard → take-
                // pile sequence — a half-completed MoveCardToMeldState may
                // have reparented the card into the row before the reconcile
                // loop was invalidated, leaving the GO stuck here.
                EvictStrayCardsFromMeldRow(rowGO.transform, orderedCards);
            }

            // Deactivate meld rows that no longer map to a current meld (e.g. a new
            // round with fewer/zero melds). A leftover active row is a live Image =
            // a draw batch that would otherwise accumulate round over round.
            // LayoutMeldRowsForPlayer skips inactive rows, and GetOrCreateMeldRow
            // reactivates a row when it is needed again.
            if (meldRows.TryGetValue(playerIndex, out var allRows) && allRows != null)
            {
                for (int i = player.Melds.Count; i < allRows.Count; i++)
                {
                    if (allRows[i] != null && allRows[i].activeSelf)
                        allRows[i].SetActive(false);
                }
            }

            LayoutMeldRowsForPlayer(playerIndex, meldPanel, displayCache: displayCache);
        }

        private void EvictStrayCardsFromMeldRow(Transform row, System.Collections.Generic.List<Card> legitimateCards)
        {
            if (row == null) return;

            var legitSet = new System.Collections.Generic.HashSet<Card>();
            if (legitimateCards != null)
            {
                foreach (var c in legitimateCards)
                    if (c != null) legitSet.Add(c);
            }


            for (int i = row.childCount - 1; i >= 0; i--)
            {
                var child = row.GetChild(i);
                if (child == null) continue;

                var cv = child.GetComponent<CardView>();
                if (cv == null) continue;

                var c = cv.Card;
                if (c == null) continue;

                // Card belongs to this meld — leave it.
                if (legitSet.Contains(c))
                    continue;

                // Card is mid-flight to discard or to another animation
                // target — don't yank it; the animation owns it.
                var rt = child as RectTransform;
                if (rt != null && animating.Contains(rt))
                    continue;
                if (cardsMovingToDiscard.Contains(c) ||
                    cardsForcedToDiscardAnimation.Contains(c))
                    continue;

                // Stray. Reparent based on where it actually belongs:
                // hand → its hand panel; discard → discard panel; otherwise
                // park under the hidden pool and let the next Sync pass
                // (or the next ReconcileCardVisualAsync) place it.
                bool routed = false;

                if (GM != null && GM.S != null && GM.S.Discard != null &&
                    GM.S.Discard.Cards != null && GM.S.Discard.Cards.Contains(c) &&
                    DiscardPanel != null)
                {
                    // GM.S.Discard.Cards is IReadOnlyList<Card>, which has no
                    // IndexOf — fall back to a manual scan.
                    int discardIndex = -1;
                    for (int di = 0; di < GM.S.Discard.Cards.Count; di++)
                    {
                        if (GM.S.Discard.Cards[di] == c)
                        {
                            discardIndex = di;
                            break;
                        }
                    }
                    if (discardIndex < 0)
                        discardIndex = GM.S.Discard.Cards.Count - 1;
                    SnapCardToDiscardSlot(child.gameObject, discardIndex);
                    routed = true;
                }
                else if (TryFindCardOwnerInHand(c, out int ownerPlayerIdx))
                {
                    Transform ownerHand = GetHandPanelForPlayer(ownerPlayerIdx);
                    if (ownerHand != null)
                    {
                        var ownerHandRect = ownerHand as RectTransform;
                        var ownerOrder = GetOrCreateUIHandOrder(
                            ownerPlayerIdx,
                            GM.S.Players[ownerPlayerIdx].Hand);
                        int targetIdx = ownerOrder.IndexOf(c);
                        if (targetIdx < 0)
                            targetIdx = Mathf.Max(0, ownerOrder.Count - 1);

                        SnapCardToHandSlot(
                            child.gameObject,
                            ownerHand,
                            targetIdx,
                            ownerOrder.Count);
                        routed = true;
                    }
                }

                if (!routed && rt != null)
                {
                    ParkCardInvisible(rt);
                }
            }
        }
        public void AnimateMultiplayerMoveToHand(
    int playerIndex,
    List<Card> frontCards,
    int hiddenCardCount,
    string source)
        {
            Transform handPanel = GetHandPanelForPlayer(playerIndex);

            if (handPanel == null)
            {
                Debug.LogWarning($"[UI] AnimateMultiplayerMoveToHand failed: no hand panel for playerIndex={playerIndex}");
                return;
            }

            RectTransform handRect = handPanel as RectTransform;

            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            if (animLayer == null)
            {
                Debug.LogWarning("[UI] AnimateMultiplayerMoveToHand failed: AnimationLayer missing");
                return;
            }

            RectTransform startAnchor = null;

            bool fromDiscard =
                string.Equals(source, "DISCARD", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(source, "DISCARD_PILE", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(source, "PICKUP_DISCARD", StringComparison.OrdinalIgnoreCase);

            if (fromDiscard)
            {
                startAnchor = MultiplayerDiscardStartAnchor != null
                    ? MultiplayerDiscardStartAnchor
                    : DiscardPanel as RectTransform;
            }
            else
            {
                startAnchor = MultiplayerDrawDeckStartAnchor != null
                    ? MultiplayerDrawDeckStartAnchor
                    : DrawDeckButtonAnchor != null
                        ? DrawDeckButtonAnchor
                        : DeckAnchor;
            }

            if (startAnchor == null)
            {
                Debug.LogWarning(
                    $"[UI] AnimateMultiplayerMoveToHand failed: no start anchor. " +
                    $"source={source} playerIndex={playerIndex}"
                );
                return;
            }

            List<Card> cardsToAnimate = frontCards != null
                ? new List<Card>(frontCards)
                : new List<Card>();

            for (int i = 0; i < hiddenCardCount; i++)
                cardsToAnimate.Add(null);

            if (cardsToAnimate.Count == 0)
                return;

            // Use the destination hand's sizing — opponent draws should land
            // at OpponentHandCardWidth/Height, not at the local hand size.
            Vector2 cardSize = new Vector2(
                GetHandCardWidthFor(handRect),
                GetHandCardHeightFor(handRect)
            );

            for (int i = 0; i < cardsToAnimate.Count; i++)
            {
                Card card = cardsToAnimate[i];

                // Draw-to-hand for remote players should stay back-side.
                bool showFront = card != null && playerIndex == 0;

                GameObject movingGO = CreateMultiplayerMovingCardVisual(card, showFront);

                if (movingGO == null)
                {
                    Debug.LogWarning("[UI] AnimateMultiplayerMoveToHand failed: movingGO null");
                    continue;
                }

                movingGO.SetActive(true);

                RectTransform rt = movingGO.GetComponent<RectTransform>();

                if (rt == null)
                    continue;

                rt.SetParent(animLayer, true);
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);

                rt.position = startAnchor.position;
                rt.rotation = GetMovingCardStartRotationForPlayer(playerIndex, startAnchor, handRect);
                rt.localScale = Vector3.one;
                rt.sizeDelta = cardSize;
                rt.SetAsLastSibling();

                // Match local-draw duration: fall back to the same DefaultMoveCurveData
                // value the local path uses, not a hard-coded 0.35f.
                float duration = MultiplayerDrawAnimDuration > 0f
                    ? MultiplayerDrawAnimDuration
                    : (DefaultMoveCurveData != null ? DefaultMoveCurveData.DesiredDuration : 0.35f);

                float stagger = i * 0.035f;

                // REMOTE DRAW PARITY:
                // The local-draw animation lands the card on its EXACT hand slot
                // (AnimateCardToHandSlot does that). The remote temp-visual path
                // used to land at handPanel.position (the panel's centre), then
                // get destroyed — and SyncHandForPlayer's real card GO would pop
                // in at a different slot, producing a visible jump. Compute the
                // future slot world position so the temp visual lands exactly
                // where the real card will sit, hiding the swap.
                int liveHandCount = (GM != null && GM.S != null &&
                    GM.S.Players != null &&
                    playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                    GM.S.Players[playerIndex].Hand != null)
                    ? GM.S.Players[playerIndex].Hand.Count
                    : 0;

                int newTotal = liveHandCount + cardsToAnimate.Count;
                int newIndex = liveHandCount + i;
                Vector3 slotWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                    rt, handRect, newTotal, newIndex, cardSize);
                Quaternion slotWorldRot = GetHandTargetWorldRotation(playerIndex, handRect);

                Debug.Log(
                    $"[UI] AnimateMultiplayerMoveToHand playerIndex={playerIndex} " +
                    $"source={source} from={startAnchor.name} to={handPanel.name} " +
                    $"slot={newIndex}/{newTotal} cards={cardsToAnimate.Count}"
                );

                StartCoroutine(
                    AnimateTempCardToWorldWithSizeAndOptionalFlip(
                        movingGO,
                        revealCard: null, // remote draw stays face-down
                        slotWorldPos,
                        slotWorldRot,
                        duration,
                        DefaultMoveCurveData != null ? DefaultMoveCurveData.Curve : DefaultMoveCurve,
                        stagger,
                        startSize: cardSize,
                        endSize: cardSize,
                        destroyAfter: true
                    )
                );
            }

            RefreshDeckVisualCount();
        }

        public void AnimateMultiplayerMoveToDiscard(
     int playerIndex,
     Card frontCard,
     bool hiddenCard,
     int finalDiscardIndex = -1)
        {
            if (DiscardPanel == null)
                return;

            Transform handPanel = GetHandPanelForPlayer(playerIndex);

            if (handPanel == null)
            {
                Debug.LogWarning($"[UI] Discard animation failed: no hand panel for playerIndex={playerIndex}");
                return;
            }

            RectTransform discardRect = DiscardPanel as RectTransform;
            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            if (discardRect == null || animLayer == null)
                return;

            // Important:
            // Remote discard is public information after the server state arrives.
            // So it should animate FACE-UP, exactly like local discard.
            bool showFront = frontCard != null && !hiddenCard;

            GameObject movingGO = CreateMultiplayerMovingCardVisual(frontCard, showFront);

            if (movingGO == null)
                return;

            movingGO.SetActive(true);

            if (frontCard != null)
                SetCardAsFront(movingGO, frontCard);
            else
                SetCardAsBack(movingGO);

            RectTransform rt = movingGO.GetComponent<RectTransform>();

            if (rt == null)
                return;

            KillTween(rt, false);
            DisableMovingCardInteraction(movingGO);

            Vector2 startSize = GetHandTargetSize();
            Vector2 endSize = GetDiscardTargetSize();

            rt.SetParent(animLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            rt.position = handPanel.position;
            rt.rotation = GetHandTargetWorldRotation(playerIndex, handPanel as RectTransform);
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;
            rt.SetAsLastSibling();

            int discardIndex = finalDiscardIndex;

            if (discardIndex < 0 && GM != null && GM.S != null && GM.S.Discard != null)
                discardIndex = Mathf.Max(0, GM.S.Discard.Count - 1);

            if (discardIndex < 0)
                discardIndex = 0;


            int currentDiscardCount = GM != null && GM.S != null && GM.S.Discard != null
                ? GM.S.Discard.Cards.Count
                : 0;

            // Remote discard is animated before ApplyServerState(), so GM.S.Discard
            // still has the old count. Preview the final count now so existing
            // pile cards start sliding while the incoming card is flying.

            int finalDiscardCount = discardIndex + 1;

            if (GM != null && GM.S != null && GM.S.Discard != null)
            {
                // Remote animation is running on OLD board, so old count is one less.
                // Final count must include the incoming discard card.
                finalDiscardCount = Mathf.Max(finalDiscardCount, GM.S.Discard.Cards.Count + 1);
            }

            Vector3 endWorldPos = GetExactDiscardTargetWorldPosition(
                discardRect,
                discardIndex,
                finalDiscardCount
            );
            Quaternion endWorldRot = discardRect.rotation;

            float duration =
                DiscardCurveData != null
                    ? DiscardCurveData.DesiredDuration
                    : 0.35f;

            Debug.Log(
                $"[UI] Remote discard exact animation playerIndex={playerIndex} " +
                $"from={handPanel.name} discardIndex={discardIndex} " +
                $"faceUp={frontCard != null} startSize={startSize} endSize={endSize}"
            );

            // CRITICAL: Mark the discarded card as in-flight BEFORE ApplyServerState
            // can run. Without this, the authoritative ApplyServerState (which fires
            // ~0.40s after the animation starts via the visual delay in
            // GetAuthoritativeMoveVisualDelay) triggers SyncDiscard, which creates
            // the real Card-bound GO and snaps it into the discard slot WHILE the
            // temp moving visual is still mid-flight. The user sees the discarded
            // card appear at the destination before the animation completes.
            //
            // Adding to cardsMovingToDiscard + cardsForcedToDiscardAnimation makes
            // SyncDiscard skip both creating the real card GO at the slot and the
            // stray-temp cleanup pass (which would otherwise destroy our moving
            // visual mid-air). The real GO is then placed by the post-animation
            // continuation below, at which point the temp visual is destroyed.
            if (frontCard != null)
            {
                cardsMovingToDiscard.Add(frontCard);
                cardsForcedToDiscardAnimation.Add(frontCard);
            }

            FinishRemoteDiscardAfterAnimation(
                rt,
                movingGO,
                frontCard,
                discardIndex,
                duration,
                endWorldPos,
                endWorldRot,
                endSize,
                finalDiscardCount
            ).Forget();
        }

        private async UniTaskVoid FinishRemoteDiscardAfterAnimation(
       RectTransform rt,
       GameObject movingGO,
       Card frontCard,
       int discardIndex,
       float duration,
       Vector3 endWorldPos,
       Quaternion endWorldRot,
       Vector2 endSize,
       int finalDiscardCount)
        {
            try
            {
                await AnimateMoveToDiscardAsync(
                    rt,
                    DiscardPanel,
                    discardIndex,
                    duration,
                    endWorldPos,
                    endWorldRot,
                    endSize,
                    finalDiscardCount
                );
            }
            finally
            {
                // Release the SyncDiscard skip-guards now that the moving visual has
                // reached the discard slot. From this point on it's safe for the
                // real Card-bound GO to occupy the slot.
                if (frontCard != null)
                {
                    cardsMovingToDiscard.Remove(frontCard);
                    cardsForcedToDiscardAnimation.Remove(frontCard);
                }

                // Promote the just-landed visual to the canonical real card GO if
                // we have a Card object for it. Without this, the temp visual (no
                // CardView.Card binding) would stay on the discard pile until the
                // next SyncDiscard pass — leaving the discard slot occupied by a
                // GO that isn't linked to any Card, which breaks click/pickup.
                RectTransform landedRT = null;

                if (frontCard != null && movingGO != null)
                {
                    var existingGO = GetOrCreateCardGO(frontCard);

                    if (existingGO != null && existingGO != movingGO)
                    {
                        // The real Card already has its own GO somewhere (e.g. it
                        // was previously in the deck/pot/hand). Snap it to the
                        // discard slot and destroy the temp visual.
                        var existingRT = existingGO.GetComponent<RectTransform>();
                        if (existingRT != null)
                            KillTween(existingRT, false);

                        existingGO.SetActive(true);
                        SetCardAsFront(existingGO, frontCard);
                        SnapCardToDiscardSlot(existingGO, discardIndex);
                        ApplyCardInteractivityForParent(existingGO, DiscardPanel);

                        landedRT = existingRT;

                        if (movingGO != null)
                            Destroy(movingGO);
                    }
                    else
                    {
                        // The temp visual IS the only GO we have for this card.
                        // Bind it to the Card so future SyncDiscard passes treat
                        // it as canonical (no duplicate, no stray cleanup).
                        var cv = movingGO.GetComponent<CardView>();
                        if (cv != null)
                        {
                            cv.Bind(frontCard);
                            if (CardSprites != null)
                                cv.SetSprite(CardSprites.Get(frontCard));
                            cv.SetDebugText(frontCard.ToString());
                        }

                        cardViews[frontCard] = movingGO;
                        SnapCardToDiscardSlot(movingGO, discardIndex);
                        ApplyCardInteractivityForParent(movingGO, DiscardPanel);

                        landedRT = movingGO.GetComponent<RectTransform>();
                    }
                }

                // Match the local-discard path (AnimateDiscardFromHand_Co, around
                // line 4235): once the freshly-discarded card has landed, animate
                // the OTHER cards in the discard pile to their new (compressed)
                // slots. Without this, the remote viewer sees the new card snap
                // into place while the rest of the pile stays at the old, less-
                // compressed positions — manifesting as visible gaps between
                // cards in the pile.
                AnimateDiscardPileReflow(DiscardReflowDuration, landedRT);
            }
        }

        public void AnimateMultiplayerMoveToMeld(
    int playerIndex,
    List<Card> frontCards,
    int hiddenCardCount,
    bool localTeam,
    int targetMeldIndex = -1,
    int finalMeldCardCount = -1)
        {
            Transform sourceHand = GetHandPanelForPlayer(playerIndex);
            Transform targetPanel = GetTeamMeldPanel(localTeam);

            if (sourceHand == null || targetPanel == null)
                return;

            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            if (animLayer == null)
                return;

            RectTransform sourceHandRect = sourceHand as RectTransform;

            List<Card> cardsToAnimate = frontCards != null
                ? new List<Card>(frontCards)
                : new List<Card>();

            for (int i = 0; i < hiddenCardCount; i++)
                cardsToAnimate.Add(null);

            if (cardsToAnimate.Count == 0)
                return;

            Vector2 handSize = GetHandTargetSize();
            Vector2 meldMoveSize = GetMultiplayerMeldMovingCardSize();

            int movedCount = cardsToAnimate.Count;

            if (finalMeldCardCount < movedCount)
                finalMeldCardCount = movedCount;

            int firstMovedVisualIndex = Mathf.Max(0, finalMeldCardCount - movedCount);

            // PRE-SIZE the target row to its FINAL card count so the
            // GetEstimatedRemoteMeldSlotWorldPosition / GetExactMeldTargetWorld
            // calls below derive overlap and slot Y from the row geometry the
            // cards will land in — not the stale OLD-count geometry. Without
            // this, ADD_TO_MELD temp visuals fly to a position computed against
            // the row's pre-add height, then SyncMelds enlarges the row and
            // snaps the real card to a different slot, producing the
            // "animate-to-cluster then snap" symptom remote viewers see.
            EnsureMeldRowSizedForCardCount(
                playerIndex,
                targetMeldIndex,
                targetPanel,
                finalMeldCardCount
            );

            for (int i = 0; i < cardsToAnimate.Count; i++)
            {
                Card card = cardsToAnimate[i];

                // Local player can show front immediately.
                // Remote player starts back-side, then flips to front during meld animation.
                bool showFrontImmediately = card != null && !ShouldShowHandFaceDown(playerIndex);

                // Remote hand-to-meld visual must stay BG while leaving the hand.
                // Final meld refresh will show the real card face in the meld area.
                bool flipToFrontDuringMove = false;

                GameObject movingGO = CreateMultiplayerMovingCardVisual(card, showFrontImmediately);

                if (movingGO == null)
                    continue;

                movingGO.SetActive(true);

                RectTransform rt = movingGO.GetComponent<RectTransform>();

                if (rt == null)
                    continue;

                rt.SetParent(animLayer, true);
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);

                // Start at a SPECIFIC slot in the actor's hand instead of
                // sourceHand.position (which is the panel centre — same point
                // for every card). Spreading the start positions makes the
                // multi-card flight look like multiple cards departing from
                // different parts of the opponent's hand, instead of a stack
                // of cards collapsing out of a single point in the middle.
                int spreadCount = Mathf.Max(1, movedCount);
                Vector2 startSlotLocal = sourceHandRect != null
                    ? GetHandSlotLocalPosition(sourceHandRect, spreadCount, i)
                    : Vector2.zero;
                Vector3 startWorldPos = sourceHandRect != null
                    ? sourceHandRect.TransformPoint(startSlotLocal)
                    : sourceHand.position;

                rt.position = startWorldPos;
                rt.rotation = GetHandTargetWorldRotation(playerIndex, sourceHandRect);
                rt.sizeDelta = handSize;
                rt.localScale = Vector3.one;
                rt.SetAsLastSibling();

                int targetVisualIndex = firstMovedVisualIndex + i;

                Vector3 endWorldPos = GetEstimatedRemoteMeldSlotWorldPosition(
                    rt,
                    targetPanel,
                    targetMeldIndex,
                    targetVisualIndex,
                    finalMeldCardCount,
                    meldMoveSize
                );

                Quaternion endWorldRot = targetPanel.rotation;

                float stagger = i * 0.035f;

                StartCoroutine(
                    AnimateTempCardToWorldWithSizeAndOptionalFlip(
                        movingGO,
                        revealCard: flipToFrontDuringMove ? card : null,
                        endWorldPos,
                        endWorldRot,
                        HandToMeldCurveData != null ? HandToMeldCurveData.DesiredDuration : 0.45f,
                        HandToMeldCurveData != null ? HandToMeldCurveData.Curve : HandToMeldCurve,
                        stagger,
                        handSize,
                        meldMoveSize,
                        destroyAfter: true
                    )
                );
            }
        }

        /// <summary>
        /// Resize an existing meld row's RectTransform (and lay it out in the
        /// panel) to fit <paramref name="finalCardCount"/> cards BEFORE we
        /// compute slot world positions for the temp-visual fallback. This
        /// closes the gap between estimated-flight-end and the slot
        /// SyncMelds will eventually snap the real card to, eliminating the
        /// "animate to wrong place then snap" jump for remote ADD_TO_MELD.
        /// </summary>
        private void EnsureMeldRowSizedForCardCount(
            int playerIndex,
            int meldIndex,
            Transform meldPanel,
            int finalCardCount)
        {
            if (meldPanel == null || meldIndex < 0 || finalCardCount <= 0)
                return;

            // Resolve the row GO without ever creating a fresh one — we only
            // want to PRE-SIZE existing rows. If the row doesn't exist yet
            // (brand-new CREATE-meld case), the estimation block in
            // GetEstimatedRemoteMeldSlotWorldPosition handles the layout
            // already; creating a stub row here would interfere with the
            // proper SyncMelds creation that follows.
            if (!meldRows.TryGetValue(playerIndex, out var rows))
                return;

            if (rows == null || meldIndex >= rows.Count)
                return;

            var rowGO = rows[meldIndex];
            if (rowGO == null)
                return;

            var rowRT = rowGO.GetComponent<RectTransform>();
            if (rowRT == null)
                return;

            // Pick overlap consistent with how LayoutMeldRowsForPlayer would
            // size the same row at finalCardCount.
            float effectiveOverlap = GetFixedMeldVerticalOverlap(MeldVerticalOverlap, finalCardCount);
            float newHeight = MeldCardHeight + Mathf.Max(0, (finalCardCount - 1) * effectiveOverlap);

            rowRT.anchorMin = new Vector2(0f, 1f);
            rowRT.anchorMax = new Vector2(0f, 1f);
            rowRT.pivot = new Vector2(0f, 1f);
            rowRT.sizeDelta = new Vector2(MeldCardWidth, newHeight);

            // Re-run the full panel layout so the row's anchored position is
            // consistent with neighbours. skipChildLayout keeps the existing
            // (animating) cards in their current positions — we only care
            // about the row geometry here.
            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            Canvas.ForceUpdateCanvases();
        }
        private IEnumerator AnimateTempCardToWorldWithSizeAndOptionalFlip(
    GameObject go,
    Card revealCard,
    Vector3 endWorldPos,
    Quaternion endWorldRot,
    float duration,
    AnimationCurve curve,
    float delay,
    Vector2 startSize,
    Vector2 endSize,
    bool destroyAfter)
        {
            if (go == null)
                yield break;

            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            RectTransform rt = go.GetComponent<RectTransform>();

            if (rt == null)
                yield break;

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;

            Vector2 initialSize = startSize;
            if (initialSize.x <= 0.01f || initialSize.y <= 0.01f)
                initialSize = rt.sizeDelta;

            Vector2 finalSize = endSize;
            if (finalSize.x <= 0.01f || finalSize.y <= 0.01f)
                finalSize = initialSize;

            float d = Mathf.Max(0.01f, duration);
            float t = 0f;

            bool flipped = revealCard == null;
            bool flipStarted = false;
            float flipT = 0f;
            float flipDuration = 0.16f;

            while (t < d)
            {
                t += Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(t / d);
                float e = curve != null ? curve.Evaluate(p) : p;

                rt.position = Vector3.LerpUnclamped(startPos, endWorldPos, e);
                rt.rotation = Quaternion.SlerpUnclamped(startRot, endWorldRot, e);
                rt.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, e);

                if (!flipped && p >= 0.35f)
                    flipStarted = true;

                if (flipStarted && !flipped)
                {
                    flipT += Time.unscaledDeltaTime;
                    float fp = Mathf.Clamp01(flipT / flipDuration);

                    float sx;

                    if (fp < 0.5f)
                    {
                        sx = Mathf.Lerp(1f, 0.05f, fp / 0.5f);
                    }
                    else
                    {
                        if (!flipped)
                        {
                            SetCardAsFront(go, revealCard);
                            flipped = true;
                        }

                        sx = Mathf.Lerp(0.05f, 1f, (fp - 0.5f) / 0.5f);
                    }

                    rt.localScale = new Vector3(sx, 1f, 1f);
                }
                else
                {
                    rt.localScale = Vector3.one;
                }

                yield return null;
            }

            if (revealCard != null)
                SetCardAsFront(go, revealCard);

            rt.position = endWorldPos;
            rt.rotation = endWorldRot;
            rt.sizeDelta = finalSize;
            rt.localScale = Vector3.one;

            if (destroyAfter && go != null)
                Destroy(go);
        }
        public void AnimateMultiplayerPickupDiscardPileToHand(
    int playerIndex,
    int expectedCount = -1)
        {
            if (DiscardPanel == null)
            {
                Debug.LogWarning("[UI] Pickup discard animation failed: DiscardPanel is null");
                return;
            }

            Transform handPanel = GetHandPanelForPlayer(playerIndex);

            if (handPanel == null)
            {
                Debug.LogWarning($"[UI] Pickup discard animation failed: no hand panel for playerIndex={playerIndex}");
                return;
            }

            RectTransform handRect = handPanel as RectTransform;
            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            if (animLayer == null)
            {
                Debug.LogWarning("[UI] Pickup discard animation failed: AnimationLayer missing");
                return;
            }

            // Get currently visible discard cards from OLD UI state.
            // This runs before ApplyServerState(), so the discard pile still exists visually.
            List<GameObject> discardCardGOs = DiscardPanel
                .GetComponentsInChildren<CardView>(false)
                .Where(cv => cv != null && cv.gameObject.activeInHierarchy)
                .Select(cv => cv.gameObject)
                .Distinct()
                .OrderBy(go => go.transform.GetSiblingIndex())
                .ToList();

            if (expectedCount > 0 && discardCardGOs.Count > expectedCount)
            {
                // Usually Buraco takes all discard cards, but if backend sends cardIds,
                // animate the top/last expectedCount cards.
                discardCardGOs = discardCardGOs
                    .Skip(Mathf.Max(0, discardCardGOs.Count - expectedCount))
                    .ToList();
            }

            if (discardCardGOs.Count == 0)
            {
                Debug.LogWarning(
                    $"[UI] Pickup discard animation fallback: no visible discard cards. " +
                    $"Animating one back card to playerIndex={playerIndex}"
                );

                AnimateMultiplayerMoveToHand(
                    playerIndex,
                    frontCards: new List<Card>(),
                    hiddenCardCount: expectedCount > 0 ? expectedCount : 1,
                    source: "DISCARD"
                );

                return;
            }

            Vector2 startSize = GetHandTargetSize();
            Vector2 endSize = GetHandTargetSize();

            Debug.Log(
                $"[UI] Pickup discard animation playerIndex={playerIndex} " +
                $"cards={discardCardGOs.Count} to={handPanel.name}"
            );

            for (int i = 0; i < discardCardGOs.Count; i++)
            {
                GameObject sourceGO = discardCardGOs[i];

                if (sourceGO == null)
                    continue;

                RectTransform sourceRT = sourceGO.GetComponent<RectTransform>();

                if (sourceRT == null)
                    continue;

                GameObject movingGO = CreateTempCardVisualFromExistingGO(
                    sourceGO,
                    animLayer
                );

                if (movingGO == null)
                    continue;

                RectTransform movingRT = movingGO.GetComponent<RectTransform>();

                if (movingRT == null)
                {
                    Destroy(movingGO);
                    continue;
                }

                // Hide the original discard card during pickup animation.
                // Final ApplyServerState + Refresh will rebuild the real hand/discard state.
                sourceGO.SetActive(false);

                movingRT.position = sourceRT.position;
                movingRT.rotation = sourceRT.rotation;
                movingRT.localScale = Vector3.one;
                movingRT.sizeDelta = sourceRT.sizeDelta.sqrMagnitude > 0.01f
                    ? sourceRT.sizeDelta
                    : startSize;
                movingRT.SetAsLastSibling();

                // REMOTE PICKUP PARITY:
                // Land each picked-up card on its exact future hand slot, not on
                // the panel centre. SyncHandForPlayer will recreate the real
                // hidden-card GO at the same slot, so the temp visual destroy +
                // real GO appear is invisible.
                int liveHandCount = (GM != null && GM.S != null &&
                    GM.S.Players != null &&
                    playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                    GM.S.Players[playerIndex].Hand != null)
                    ? GM.S.Players[playerIndex].Hand.Count
                    : 0;

                int newTotal = liveHandCount + discardCardGOs.Count;
                int newIndex = liveHandCount + i;
                Vector3 slotWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                    movingRT, handRect, newTotal, newIndex, endSize);

                float stagger = i * 0.04f;

                // Match local-pickup duration: same MultiplayerDrawAnimDuration
                // or DefaultMoveCurveData fallback the local AnimateMultiplayerCardsToLocalHand uses.
                float pickupDuration = MultiplayerDrawAnimDuration > 0f
                    ? MultiplayerDrawAnimDuration
                    : (DefaultMoveCurveData != null ? DefaultMoveCurveData.DesiredDuration : 0.40f);

                StartCoroutine(
                    AnimateDiscardPickupCardToHandAndFlipBack(
                        movingGO,
                        slotWorldPos,
                        GetHandTargetWorldRotation(playerIndex, handRect),
                        pickupDuration,
                        DefaultMoveCurveData != null ? DefaultMoveCurveData.Curve : DefaultMoveCurve,
                        stagger,
                        movingRT.sizeDelta,
                        endSize,
                        destroyAfter: true
                    )
                );
            }
        }
        private GameObject CreateTempCardVisualFromExistingGO(
    GameObject sourceGO,
    RectTransform animLayer)
        {
            if (sourceGO == null || CardViewPrefab == null || animLayer == null)
                return null;

            GameObject go = Instantiate(CardViewPrefab, animLayer);
            go.SetActive(true);

            RectTransform rt = go.GetComponent<RectTransform>();
            RectTransform sourceRT = sourceGO.GetComponent<RectTransform>();

            if (rt != null && sourceRT != null)
            {
                rt.position = sourceRT.position;
                rt.rotation = sourceRT.rotation;
                rt.localScale = Vector3.one;
                rt.sizeDelta = sourceRT.sizeDelta;
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
            }

            // Copy visible face-up sprite from the discard pile card.
            Image srcImage = sourceGO.GetComponentInChildren<Image>();
            Image dstImage = go.GetComponentInChildren<Image>();

            if (srcImage != null && dstImage != null)
                dstImage.sprite = srcImage.sprite;

            CardView cv = go.GetComponent<CardView>();

            if (cv != null)
            {
                cv.SetSelected(false);
                cv.SetDebugText("");
            }

            CanvasGroup cg = go.GetComponent<CanvasGroup>();

            if (cg == null)
                cg = go.AddComponent<CanvasGroup>();

            cg.blocksRaycasts = false;
            cg.interactable = false;

            return go;
        }

        private IEnumerator AnimateDiscardPickupCardToHandAndFlipBack(
            GameObject go,
            Vector3 endWorldPos,
            Quaternion endWorldRotation,
            float duration,
            AnimationCurve curve,
            float delay,
            Vector2 startSize,
            Vector2 endSize,
            bool destroyAfter)
        {
            if (go == null)
                yield break;

            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            RectTransform rt = go.GetComponent<RectTransform>();

            if (rt == null)
                yield break;

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;

            Vector3 endPos = endWorldPos;
            Quaternion endRot = endWorldRotation;

            Vector2 initialSize = startSize;
            if (initialSize.x <= 0.01f || initialSize.y <= 0.01f)
                initialSize = rt.sizeDelta;

            Vector2 finalSize = endSize;
            if (finalSize.x <= 0.01f || finalSize.y <= 0.01f)
                finalSize = initialSize;

            float d = Mathf.Max(0.01f, duration);
            float t = 0f;

            bool flipStarted = false;
            bool flippedToBack = false;
            float flipT = 0f;
            float flipDuration = 0.16f;

            while (t < d)
            {
                t += Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(t / d);
                float e = curve != null ? curve.Evaluate(p) : p;

                rt.position = Vector3.LerpUnclamped(startPos, endPos, e);
                rt.rotation = Quaternion.SlerpUnclamped(startRot, endRot, e);
                rt.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, e);

                // Start face-up from discard pile.
                // While moving to opponent hand, flip to back.
                if (!flippedToBack && p >= 0.25f)
                    flipStarted = true;

                if (flipStarted && !flippedToBack)
                {
                    flipT += Time.unscaledDeltaTime;
                    float fp = Mathf.Clamp01(flipT / flipDuration);

                    if (fp < 0.5f)
                    {
                        float sx = Mathf.Lerp(1f, 0.05f, fp / 0.5f);
                        rt.localScale = new Vector3(sx, 1f, 1f);
                    }
                    else
                    {
                        if (!flippedToBack)
                        {
                            SetCardAsBack(go);
                            flippedToBack = true;
                        }

                        float sx = Mathf.Lerp(0.05f, 1f, (fp - 0.5f) / 0.5f);
                        rt.localScale = new Vector3(sx, 1f, 1f);
                    }
                }
                else
                {
                    rt.localScale = Vector3.one;
                }

                yield return null;
            }

            SetCardAsBack(go);

            rt.position = endPos;
            rt.rotation = endRot;
            rt.sizeDelta = finalSize;
            rt.localScale = Vector3.one;

            if (destroyAfter && go != null)
                Destroy(go);
        }
        public void AnimateRemoteStockDrawVisual(int playerIndex, int count)
        {
            if (count <= 0)
                count = 1;

            Transform handPanel = GetHandPanelForPlayer(playerIndex);

            if (handPanel == null)
            {
                Debug.LogWarning($"[UI] Remote stock draw failed: no hand panel for playerIndex={playerIndex}");
                return;
            }

            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            if (animLayer == null)
            {
                Debug.LogWarning("[UI] Remote stock draw failed: no animation layer");
                return;
            }

            RectTransform startAnchor =
                MultiplayerDrawDeckStartAnchor != null
                    ? MultiplayerDrawDeckStartAnchor
                    : DrawDeckButtonAnchor != null
                        ? DrawDeckButtonAnchor
                        : DeckAnchor != null
                            ? DeckAnchor
                            : OpeningDealDeckMiddleAnchor;

            if (startAnchor == null)
            {
                Debug.LogWarning("[UI] Remote stock draw failed: no deck start anchor");
                return;
            }

            Sprite backSprite = GetRuntimeBackSprite();
            Vector2 cardSize = GetHandTargetSize();

            Debug.Log(
                $"[UI] Remote stock draw START playerIndex={playerIndex} " +
                $"from={startAnchor.name} to={handPanel.name} count={count}"
            );

            for (int i = 0; i < count; i++)
            {
                GameObject go = CreateRuntimeTempCardImage(
                    $"RemoteStockDraw_{i}",
                    backSprite,
                    animLayer,
                    cardSize
                );

                if (go == null)
                    continue;

                RectTransform rt = go.GetComponent<RectTransform>();

                rt.position = startAnchor.position;
                rt.rotation = startAnchor.rotation;
                rt.localScale = Vector3.one;
                rt.SetAsLastSibling();

                StartCoroutine(
                    FlyRuntimeTempCardToHand(
                        go,
                        handPanel,
                        GetHandTargetWorldRotation(playerIndex, handPanel as RectTransform),
                        MultiplayerDrawAnimDuration > 0f ? MultiplayerDrawAnimDuration : 0.45f,
                        i * 0.04f,
                        flipToBack: false,
                        backSprite: backSprite
                    )
                );
            }
        }

        public void AnimateRemotePickupDiscardPileVisual(int playerIndex, int expectedCount = -1)
        {
            Transform handPanel = GetHandPanelForPlayer(playerIndex);

            if (handPanel == null)
            {
                Debug.LogWarning($"[UI] Remote pickup discard failed: no hand panel for playerIndex={playerIndex}");
                return;
            }

            if (DiscardPanel == null)
            {
                Debug.LogWarning("[UI] Remote pickup discard failed: DiscardPanel is null");
                return;
            }

            RectTransform animLayer = EnsureRuntimeAnimationLayer();

            if (animLayer == null)
            {
                Debug.LogWarning("[UI] Remote pickup discard failed: no animation layer");
                return;
            }

            Sprite backSprite = GetRuntimeBackSprite();
            Vector2 cardSize = GetHandTargetSize();

            List<RectTransform> discardCards = DiscardPanel
                .GetComponentsInChildren<CardView>(true)
                .Where(cv => cv != null && cv.gameObject.activeInHierarchy)
                .Select(cv => cv.GetComponent<RectTransform>())
                .Where(rt => rt != null)
                .OrderBy(rt => rt.GetSiblingIndex())
                .ToList();

            if (expectedCount > 0 && discardCards.Count > expectedCount)
            {
                discardCards = discardCards
                    .Skip(Mathf.Max(0, discardCards.Count - expectedCount))
                    .ToList();
            }

            Debug.Log(
                $"[UI] Remote pickup discard START playerIndex={playerIndex} " +
                $"visibleDiscardCards={discardCards.Count} expectedCount={expectedCount} to={handPanel.name}"
            );

            if (discardCards.Count == 0)
            {
                RectTransform fallbackStart =
                    MultiplayerDiscardStartAnchor != null
                        ? MultiplayerDiscardStartAnchor
                        : DiscardPanel as RectTransform;

                GameObject fallbackGO = CreateRuntimeTempCardImage(
                    "RemotePickupDiscardFallback",
                    backSprite,
                    animLayer,
                    cardSize
                );

                if (fallbackGO == null || fallbackStart == null)
                    return;

                RectTransform rt = fallbackGO.GetComponent<RectTransform>();
                rt.position = fallbackStart.position;
                rt.rotation = fallbackStart.rotation;
                rt.localScale = Vector3.one;
                rt.SetAsLastSibling();

                StartCoroutine(
                    FlyRuntimeTempCardToHand(
                        fallbackGO,
                        handPanel,
                        GetHandTargetWorldRotation(playerIndex, handPanel as RectTransform),
                        0.55f,
                        0f,
                        flipToBack: false,
                        backSprite: backSprite
                    )
                );

                return;
            }

            for (int i = 0; i < discardCards.Count; i++)
            {
                RectTransform sourceRT = discardCards[i];

                if (sourceRT == null)
                    continue;

                Sprite faceSprite = FindVisibleSprite(sourceRT.gameObject);

                GameObject go = CreateRuntimeTempCardImage(
                    $"RemotePickupDiscard_{i}",
                    faceSprite != null ? faceSprite : backSprite,
                    animLayer,
                    sourceRT.sizeDelta.sqrMagnitude > 0.01f ? sourceRT.sizeDelta : cardSize
                );

                if (go == null)
                    continue;

                RectTransform rt = go.GetComponent<RectTransform>();

                rt.position = sourceRT.position;
                rt.rotation = sourceRT.rotation;
                rt.localScale = Vector3.one;
                rt.SetAsLastSibling();

                // Hide original discard card immediately.
                // Server refresh will rebuild real discard/hand after the temp animation.
                sourceRT.gameObject.SetActive(false);

                StartCoroutine(
                    FlyRuntimeTempCardToHand(
                        go,
                        handPanel,
                        GetHandTargetWorldRotation(playerIndex, handPanel as RectTransform),
                        0.55f,
                        i * 0.045f,
                        flipToBack: true,
                        backSprite: backSprite
                    )
                );
            }
        }

        private GameObject CreateRuntimeTempCardImage(
            string name,
            Sprite sprite,
            RectTransform parent,
            Vector2 size)
        {
            if (parent == null)
                return null;

            GameObject go = new GameObject(
                name,
                typeof(RectTransform),
                typeof(CanvasGroup),
                typeof(Image)
            );

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size.sqrMagnitude > 0.01f ? size : GetHandTargetSize();
            rt.localScale = Vector3.one;

            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            img.preserveAspect = true;

            CanvasGroup cg = go.GetComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            cg.interactable = false;
            cg.alpha = 1f;

            go.transform.SetAsLastSibling();
            go.SetActive(true);

            return go;
        }

        private IEnumerator FlyRuntimeTempCardToHand(
            GameObject go,
            Transform handPanel,
            Quaternion endRotation,
            float duration,
            float delay,
            bool flipToBack,
            Sprite backSprite)
        {
            if (go == null || handPanel == null)
                yield break;

            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            RectTransform rt = go.GetComponent<RectTransform>();
            Image img = go.GetComponent<Image>();

            if (rt == null)
                yield break;

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;

            Vector3 endPos = handPanel.position;
            Quaternion endRot = endRotation;

            Vector2 startSize = rt.sizeDelta;
            Vector2 endSize = GetHandTargetSize();

            float d = Mathf.Max(0.01f, duration);
            float t = 0f;

            bool flipStarted = false;
            bool flipped = !flipToBack;
            float flipT = 0f;
            const float flipDuration = 0.16f;

            while (t < d)
            {
                t += Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(t / d);
                float e = DefaultMoveCurve != null ? DefaultMoveCurve.Evaluate(p) : p;

                rt.position = Vector3.LerpUnclamped(startPos, endPos, e);
                rt.rotation = Quaternion.SlerpUnclamped(startRot, endRot, e);
                rt.sizeDelta = Vector2.LerpUnclamped(startSize, endSize, e);

                if (flipToBack && !flipped && p >= 0.25f)
                    flipStarted = true;

                if (flipStarted && !flipped)
                {
                    flipT += Time.unscaledDeltaTime;
                    float fp = Mathf.Clamp01(flipT / flipDuration);

                    if (fp < 0.5f)
                    {
                        float sx = Mathf.Lerp(1f, 0.05f, fp / 0.5f);
                        rt.localScale = new Vector3(sx, 1f, 1f);
                    }
                    else
                    {
                        if (img != null && backSprite != null)
                            img.sprite = backSprite;

                        flipped = true;

                        float sx = Mathf.Lerp(0.05f, 1f, (fp - 0.5f) / 0.5f);
                        rt.localScale = new Vector3(sx, 1f, 1f);
                    }
                }
                else
                {
                    rt.localScale = Vector3.one;
                }

                yield return null;
            }

            if (img != null && flipToBack && backSprite != null)
                img.sprite = backSprite;

            rt.position = endPos;
            rt.rotation = endRot;
            rt.sizeDelta = endSize;
            rt.localScale = Vector3.one;

            Destroy(go);
        }

        private Sprite GetRuntimeBackSprite()
        {
            if (CardSprites != null && CardSprites.backSprite != null)
                return CardSprites.backSprite;

            if (CardBack != null)
                return CardBack;

            return null;
        }

        private Sprite FindVisibleSprite(GameObject sourceGO)
        {
            if (sourceGO == null)
                return null;

            Image[] images = sourceGO.GetComponentsInChildren<Image>(true);

            Image best = images
                .Where(i => i != null && i.sprite != null)
                .OrderByDescending(i =>
                {
                    RectTransform rt = i.rectTransform;
                    return rt != null ? rt.rect.width * rt.rect.height : 0f;
                })
                .FirstOrDefault();

            return best != null ? best.sprite : null;
        }
        private IEnumerator AnimateTempCardToWorldWithSize(
    GameObject go,
    Vector3 endWorldPos,
    Quaternion endWorldRot,
    float duration,
    AnimationCurve curve,
    float delay,
    Vector2 startSize,
    Vector2 endSize,
    bool destroyAfter)
        {
            if (go == null)
                yield break;

            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            RectTransform rt = go.GetComponent<RectTransform>();

            if (rt == null)
                yield break;

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;

            Vector2 initialSize = startSize;
            if (initialSize.x <= 0.01f || initialSize.y <= 0.01f)
                initialSize = rt.sizeDelta;

            Vector2 finalSize = endSize;
            if (finalSize.x <= 0.01f || finalSize.y <= 0.01f)
                finalSize = initialSize;

            float d = Mathf.Max(0.01f, duration);
            float t = 0f;

            while (t < d)
            {
                t += Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(t / d);
                float e = curve != null ? curve.Evaluate(p) : p;

                rt.position = Vector3.LerpUnclamped(startPos, endWorldPos, e);
                rt.rotation = Quaternion.SlerpUnclamped(startRot, endWorldRot, e);
                rt.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, e);
                rt.localScale = Vector3.one;

                yield return null;
            }

            rt.position = endWorldPos;
            rt.rotation = endWorldRot;
            rt.sizeDelta = finalSize;
            rt.localScale = Vector3.one;

            if (destroyAfter && go != null)
                Destroy(go);
        }

        private Vector3 GetEstimatedRemoteMeldSlotWorldPosition(
            RectTransform movingRT,
            Transform targetPanel,
            int targetMeldIndex,
            int cardVisualIndex,
            int finalMeldCardCount,
            Vector2 finalCardSize)
        {
            if (targetPanel == null)
                return Vector3.zero;

            // If the row already exists, use your exact meld-slot function.
            if (targetMeldIndex >= 0 && targetMeldIndex < targetPanel.childCount)
            {
                Transform row = targetPanel.GetChild(targetMeldIndex);

                if (row != null)
                {
                    return GetExactMeldTargetWorldPositionForCurrentPivot(
                        movingRT,
                        row,
                        cardVisualIndex,
                        finalMeldCardCount,
                        finalCardSize
                    );
                }
            }

            // New meld row does not exist yet, so estimate using the same horizontal row layout.
            RectTransform panelRT = targetPanel as RectTransform;

            if (panelRT == null)
                return targetPanel.position;

            int existingRows = 0;

            for (int i = 0; i < targetPanel.childCount; i++)
            {
                if (targetPanel.GetChild(i).gameObject.activeSelf)
                    existingRows++;
            }

            int rowCountAfter =
                targetMeldIndex >= 0
                    ? Mathf.Max(existingRows, targetMeldIndex + 1)
                    : existingRows + 1;

            int rowIndex =
                targetMeldIndex >= 0
                    ? targetMeldIndex
                    : rowCountAfter - 1;

            rowIndex = Mathf.Clamp(rowIndex, 0, Mathf.Max(0, rowCountAfter - 1));

            float visibleWidth = GetMeldVisibleWidth(panelRT);
            float usableWidth = Mathf.Max(1f, visibleWidth - MeldPanelLeftPadding - MeldPanelRightPadding);

            float cardWidth = MeldCardWidth;
            float cardHeight = MeldCardHeight;
            float overlap = MeldVerticalOverlap;

            float compactScale = Mathf.Clamp(MeldMinCardScale, 0.1f, 1f);
            float rowGap = MeldRunGap;
            float minGap = Mathf.Min(MeldMinRunGap, rowGap);

            if (rowCountAfter > 1)
            {
                float fullSizeGap = (usableWidth - rowCountAfter * MeldCardWidth) / (rowCountAfter - 1);
                rowGap = Mathf.Clamp(fullSizeGap, minGap, MeldRunGap);
            }
            else
            {
                rowGap = 0f;
            }

            float totalWidth = rowCountAfter * cardWidth + (rowCountAfter - 1) * rowGap;

            if (totalWidth > usableWidth)
            {
                cardWidth = MeldCardWidth * compactScale;
                cardHeight = MeldCardHeight * compactScale;
                overlap = MeldVerticalOverlap * compactScale;

                if (rowCountAfter > 1)
                {
                    float compactGap = (usableWidth - rowCountAfter * cardWidth) / (rowCountAfter - 1);
                    rowGap = Mathf.Clamp(compactGap, minGap, MeldRunGap);
                }
            }

            float effectiveOverlap = GetFixedMeldVerticalOverlap(overlap, finalMeldCardCount);

            Meld meld = null;
            int playerIndex = GetPlayerIndexFromMeldPanel(targetPanel);

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                targetMeldIndex >= 0 && targetMeldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[targetMeldIndex];
            }

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, cardVisualIndex, finalMeldCardCount);
            Vector2 cardAnchored = GetMeldCardAnchoredPosition(
                meld,
                cardVisualIndex,
                horizontal,
                effectiveOverlap,
                cardWidth,
                cardHeight
            );

            float rowX = MeldPanelLeftPadding + rowIndex * (cardWidth + rowGap);
            float rowY = MeldRowYPadding;

            float cardTopLeftX = rowX + cardAnchored.x;
            float cardTopLeftY = rowY + cardAnchored.y;

            // Convert top-left style local point into world, respecting panel pivot/scale.
            Vector2 panelSize = panelRT.rect.size;

            Vector3 localPoint = new Vector3(
                -panelSize.x * panelRT.pivot.x + cardTopLeftX,
                 panelSize.y * (1f - panelRT.pivot.y) + cardTopLeftY,
                0f
            );

            // Moving temp card usually has center pivot; offset so its center lands on the slot.
            localPoint.x += finalCardSize.x * movingRT.pivot.x;
            localPoint.y -= finalCardSize.y * (1f - movingRT.pivot.y);

            return panelRT.TransformPoint(localPoint);
        }
        private IEnumerator AnimateTempCardToTransformWithSize(
    GameObject go,
    Transform target,
    float duration,
    AnimationCurve curve,
    float delay,
    Vector2 startSize,
    Vector2 endSize,
    bool keepStartRotationForSideHand,
    bool destroyAfter)
        {
            if (go == null || target == null)
                yield break;

            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            RectTransform rt = go.GetComponent<RectTransform>();

            if (rt == null)
                yield break;

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;
            Vector2 initialSize = startSize;

            if (initialSize.x <= 0.01f || initialSize.y <= 0.01f)
                initialSize = rt.sizeDelta;

            Vector2 finalSize = endSize;

            if (finalSize.x <= 0.01f || finalSize.y <= 0.01f)
                finalSize = initialSize;

            Vector3 endPos = target.position;

            Quaternion endRot = keepStartRotationForSideHand
                ? startRot
                : target.rotation;

            float d = Mathf.Max(0.01f, duration);
            float t = 0f;

            while (t < d)
            {
                t += Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(t / d);
                float e = curve != null ? curve.Evaluate(p) : p;

                rt.position = Vector3.LerpUnclamped(startPos, endPos, e);
                rt.rotation = Quaternion.SlerpUnclamped(startRot, endRot, e);
                rt.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, e);

                yield return null;
            }

            rt.position = endPos;
            rt.rotation = endRot;
            rt.sizeDelta = finalSize;

            if (destroyAfter && go != null)
                Destroy(go);
        }
        private GameObject CreateMultiplayerMovingCardVisual(Card card, bool showFront)
        {
            if (CardViewPrefab == null)
                return null;

            Transform parent = AnimationLayer != null ? AnimationLayer : transform;

            GameObject go = Instantiate(CardViewPrefab, parent);
            go.SetActive(true);

            RectTransform rt = go.GetComponent<RectTransform>();

            if (rt != null)
            {
                rt.localScale = Vector3.one;
                rt.sizeDelta = GetHandTargetSize();
                rt.SetAsLastSibling();
            }

            if (showFront && card != null)
                SetCardAsFront(go, card);
            else
                SetCardAsBack(go);

            SetCardRaycastBlocking(go, false);
            SetHandDragEnabled(go, false);

            var cv = go.GetComponent<CardView>();
            if (cv != null)
            {
                cv.SetSelected(false);
                cv.SetTurnHalo(false);
            }

            return go;
        }

        private IEnumerator AnimateTempCardToTransform(
            GameObject go,
            Transform target,
            float duration,
            AnimationCurve curve,
            float delay,
            bool destroyAfter)
        {
            if (go == null || target == null)
                yield break;

            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            RectTransform rt = go.GetComponent<RectTransform>();

            if (rt == null)
                yield break;

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;

            Vector3 endPos = target.position;
            Quaternion endRot = target.rotation;

            float d = Mathf.Max(0.01f, duration);
            float t = 0f;

            while (t < d)
            {
                t += Time.unscaledDeltaTime;

                float p = Mathf.Clamp01(t / d);
                float e = curve != null ? curve.Evaluate(p) : p;

                rt.position = Vector3.LerpUnclamped(startPos, endPos, e);
                rt.rotation = Quaternion.SlerpUnclamped(startRot, endRot, e);

                yield return null;
            }

            rt.position = endPos;
            rt.rotation = endRot;

            if (destroyAfter && go != null)
                Destroy(go);
        }
        private void WireExistingMeldClick(GameObject targetGO, int playerIndex, int meldIdx, Transform meldPanel)
        {
            if (targetGO == null)
                return;

            var button = targetGO.GetComponent<Button>();

            if (button == null)
                button = targetGO.AddComponent<Button>();

            bool canClick =
                GM != null &&
                GM.S != null &&
                !GM.S.RoundEnded &&
                GM.S.CurrentPlayerIndex == 0 &&
                playerIndex == 0;

            button.interactable = canClick;
            button.onClick.RemoveAllListeners();
            SetMeldClickRaycastEnabled(targetGO, canClick);

            button.onClick.AddListener(() =>
{
    selectedMeldIndex = meldIdx;

    Debug.Log(
        $"[UI] Existing meld clicked player={playerIndex} meld={meldIdx} " +
        $"selected={selected.Count} current={GM?.S?.CurrentPlayerIndex} " +
        $"inputLocked={inputLocked} suppressRefresh={suppressRefresh}"
    );

    TryAddSelectedCardsToExistingMeld(playerIndex, meldIdx, meldPanel).Forget();
});
        }

        private void SetMeldClickRaycastEnabled(GameObject targetGO, bool enabled)
        {
            if (targetGO == null)
                return;

            var cg = targetGO.GetComponent<CanvasGroup>();
            if (cg == null)
                cg = targetGO.AddComponent<CanvasGroup>();

            cg.blocksRaycasts = enabled;
            cg.interactable = enabled;

            var graphics = targetGO.GetComponentsInChildren<Graphic>(true);
            foreach (var g in graphics)
            {
                if (g != null)
                    g.raycastTarget = enabled;
            }
        }
        private void WireMeldRowClick(GameObject rowGO, int playerIndex, int meldIdx, Transform meldPanel)
        {
            if (rowGO == null) return;

            var rowButton = rowGO.GetComponent<Button>();
            if (rowButton == null)
                rowButton = rowGO.AddComponent<Button>();

            rowButton.transition = Selectable.Transition.None;

            bool canEditThisMeld =
                GM != null &&
                GM.S != null &&
                !GM.S.RoundEnded &&
                GM.S.CurrentPlayerIndex == 0 &&
                playerIndex == 0;

            rowButton.interactable = canEditThisMeld;
            rowButton.onClick.RemoveAllListeners();

            rowButton.onClick.AddListener(() =>
            {
                Debug.Log($"[UI] Meld row clicked player={playerIndex} meld={meldIdx} selected={selected.Count}");
                TryAddSelectedCardsToExistingMeld(playerIndex, meldIdx, meldPanel).Forget();
            });
        }

        private void WireMeldCardClick(GameObject cardGO, int playerIndex, int meldIdx, Transform meldPanel)
        {
            if (cardGO == null) return;

            var button = cardGO.GetComponent<Button>();
            if (button == null)
                button = cardGO.AddComponent<Button>();

            bool canEditThisMeld =
                GM != null &&
                GM.S != null &&
                !GM.S.RoundEnded &&
                GM.S.CurrentPlayerIndex == 0 &&
                playerIndex == 0;

            button.interactable = canEditThisMeld;
            button.onClick.RemoveAllListeners();

            button.onClick.AddListener(() =>
            {
                Debug.Log($"[UI] Meld card clicked player={playerIndex} meld={meldIdx} selected={selected.Count}");
                TryAddSelectedCardsToExistingMeld(playerIndex, meldIdx, meldPanel).Forget();
            });
        }
        private Button GetDrawDeckButton()
        {
            Button b = null;

            if (DrawDeckImage != null)
            {
                b = DrawDeckImage.GetComponent<Button>();
                if (b == null) b = DrawDeckImage.GetComponentInParent<Button>();
                if (b == null) b = DrawDeckImage.GetComponentInChildren<Button>(true);
                if (b != null) return b;
            }

            if (DrawDeckButtonAnchor != null)
            {
                b = DrawDeckButtonAnchor.GetComponent<Button>();
                if (b == null) b = DrawDeckButtonAnchor.GetComponentInParent<Button>();
                if (b == null) b = DrawDeckButtonAnchor.GetComponentInChildren<Button>(true);
                if (b != null) return b;
            }

            if (DeckAnchor != null)
            {
                b = DeckAnchor.GetComponent<Button>();
                if (b == null) b = DeckAnchor.GetComponentInParent<Button>();
                if (b == null) b = DeckAnchor.GetComponentInChildren<Button>(true);
                if (b != null) return b;
            }

            return null;
        }
        private void SetFinalDrawDeckSpriteVisible(bool visible)
        {
            if (DrawDeckImage != null)
                DrawDeckImage.SetActive(visible);

            if (DrawDeckCountText != null)
                DrawDeckCountText.gameObject.SetActive(visible);
        }
        public void AnimateMultiplayerOpponentDiscard(List<Card> cards)
        {
            if (cards == null || cards.Count == 0) return;
            if (GM == null || GM.S == null) return;
            if (DiscardPanel == null || AnimationLayer == null) return;

            Transform sourceHand = HandPanelP2; // opponent/top hand
            RectTransform sourceRect = sourceHand as RectTransform;

            foreach (var card in cards)
            {
                if (card == null) continue;

                GameObject go = GetOrCreateCardGO(card);
                if (go == null) continue;

                SetCardAsFront(go, card);
                go.SetActive(true);

                RectTransform rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                Vector2 startSize = GetHandTargetSize();

                rt.SetParent(AnimationLayer, true);

                if (sourceRect != null)
                    rt.position = sourceRect.position;
                else
                    rt.position = DiscardPanel.position;

                rt.rotation = sourceRect != null ? sourceRect.rotation : Quaternion.identity;
                rt.localScale = Vector3.one;
                rt.sizeDelta = startSize;

                int discardIndex = IndexOfReadOnlyCardList(GM.S.Discard.Cards, card);
                if (discardIndex < 0)
                    discardIndex = GM.S.Discard.Count - 1;

                AnimateSpecificCardToDiscardFromCurrentPosition(go, discardIndex, DiscardCurveData.DesiredDuration).Forget();
            }
        }
        private int IndexOfReadOnlyCardList(IReadOnlyList<Card> list, Card card)
        {
            if (list == null || card == null)
                return -1;

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], card) || list[i] == card)
                    return i;
            }

            return -1;
        }
        private async UniTask AnimateSpecificCardToDiscardFromCurrentPosition(
    GameObject cardGO,
    int discardIndex,
    float duration)
        {
            if (cardGO == null || DiscardPanel == null || AnimationLayer == null)
                return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            KillTween(rt, false);

            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetHandTargetSize();

            Vector2 endSize = GetDiscardTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;

            Vector3 endWorldPos = GetExactDiscardTargetWorldPosition((RectTransform)DiscardPanel, discardIndex);
            Quaternion endWorldRot = ((RectTransform)DiscardPanel).rotation;

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                endWorldRot,
                duration,
                DiscardCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.HandToDiscard
            );

            PlaceCardInDiscardWithoutPop(rt, discardIndex);
            ApplyCardInteractivityForParent(cardGO, DiscardPanel);
            AnimateDiscardPileReflow(DiscardReflowDuration, rt);
        }
        private void SnapCardToMeldSlot(GameObject go, Transform row, int orderIndex, int totalCards)
        {
            if (go == null || row == null) return;

            // HARD GUARD: a card that's currently flagged for discard motion
            // (either the user just clicked discard, or a remote actor's
            // discard animation is in flight) must NEVER be parked under a
            // meld row by ANY caller. SyncMeldsForPlayer's snap loop and
            // EndAfterMeldAnim's final-hard-snap pass both reach this
            // function with finalMeldCards / orderedCards lists derived
            // from server state — but in the rapid "A discards → B grabs
            // pile → B discards" sequence, the same Card instance can be
            // simultaneously "in a meld" (state) and "in discard flight"
            // (cardsMovingToDiscard flag) for a few frames around state
            // updates. Without this guard, the card flashes inside the
            // meld row before the next Refresh's eviction sweep cleans it
            // up.
            var cvCheck = go.GetComponent<CardView>();
            if (cvCheck != null && cvCheck.Card != null &&
                (cardsMovingToDiscard.Contains(cvCheck.Card) ||
                 cardsForcedToDiscardAnimation.Contains(cvCheck.Card)))
            {
                return;
            }

            // Safety net to match SnapCardToHandSlot / SnapCardToDiscardSlot —
            // if a caller routed an inactive GO here (e.g. one previously
            // parked by PruneOrphanedCardViews), make sure it renders.
            if (!go.activeSelf) go.SetActive(true);
            DisableCardTopRender(go);
            var rt = go.GetComponent<RectTransform>();
            var rowRect = row as RectTransform;
            if (rt == null || rowRect == null) return;

            GetResolvedMeldMetrics(row, totalCards, out float cardWidth, out float cardHeight, out float overlap);
            rt.SetParent(row, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);

            bool horizontal = false;
            Meld meld = null;

            int meldIndex = row.GetSiblingIndex();
            int playerIndex = GetPlayerIndexFromMeldRow(row);

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            int visualIndex = orderIndex;
            horizontal = ShouldRotateMeldCardHorizontal(meld, visualIndex, totalCards);

            rt.anchoredPosition = GetMeldCardAnchoredPosition(
                meld,
                visualIndex,
                horizontal,
                overlap,
                cardWidth,
                cardHeight
            );
            rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, cardWidth);
            rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, cardHeight);
            rt.localScale = Vector3.one;
            ApplyMeldCardOrientation(rt, horizontal);
            rt.SetSiblingIndex(orderIndex + 1);
        }
        private void UpdateCardVisual(GameObject go, Card card, bool isCurrentPlayerHand)
        {
            if (go == null)
                return;

            var cv = go.GetComponent<CardView>();

            if (cv != null && CardSprites != null)
            {
                if (ShouldRenderAsBackInHand(go, card))
                {
                    cv.SetSprite(CardSprites.backSprite);
                    cv.SetSelected(false);
                    cv.SetTurnHalo(isCurrentPlayerHand);
                    cv.SetDebugText("");
                }
                else
                {
                    cv.SetSprite(CardSprites.Get(card));
                    bool isSelected = selected.Contains(card);
                    cv.SetSelected(isSelected);
                    cv.SetTurnHalo(isCurrentPlayerHand);
                    cv.SetDebugText(isSelected ? "[*] " + card.ToString() : card.ToString());
                }
            }

            var btn = go.GetComponent<Button>();
            if (btn == null) return;

            btn.onClick.RemoveAllListeners();
            btn.interactable = false;

            if (!isCurrentPlayerHand || card == null || ShouldRenderAsBackInHand(go, card))
            {
                SetHandDragEnabled(go, false);
                SetCardRaycastBlocking(go, false);
                return;
            }

            btn.interactable = true;

            btn.onClick.AddListener(() =>
            {
                var drag = go.GetComponent<HandCardDragDrop>();
                if (drag != null && drag.enabled && drag.ShouldBlockClick)
                    return;

                if (selected.Contains(card))
                    selected.Remove(card);
                else
                    selected.Add(card);

                bool nowSelected = selected.Contains(card);

                var view = go.GetComponent<CardView>();
                if (view != null)
                {
                    view.SetSelected(nowSelected);
                    view.SetTurnHalo(true);
                    view.SetDebugText(nowSelected ? "[*] " + card.ToString() : card.ToString());
                }
            });

            SetHandDragEnabled(go, true);
            SetCardRaycastBlocking(go, true);
        }
        private void GetResolvedMeldMetrics(Transform row, int totalCards, out float cardWidth, out float cardHeight, out float overlap)
        {
            cardWidth = MeldCardWidth;
            cardHeight = MeldCardHeight;
            overlap = MeldVerticalOverlap;

            var rowRect = row as RectTransform;
            if (rowRect == null) return;
            if (rowRect.rect.width <= 0f) return;

            cardWidth = rowRect.rect.width;

            float scale = cardWidth / Mathf.Max(0.0001f, MeldCardWidth);
            cardHeight = MeldCardHeight * scale;
            overlap = MeldVerticalOverlap * scale;

            if (totalCards > 1 && rowRect.rect.height > cardHeight)
                overlap = (rowRect.rect.height - cardHeight) / (totalCards - 1);
        }
        // -----------------------------
        // Pool helpers
        // -----------------------------
        // Recycles a GameObject that belonged to a card from a previous, now-
        // finished round instead of instantiating a new one. Every round deals
        // ~108 brand-new Card instances (GameManager.StartNewRound), and since
        // Card has no value equality, those GameObjects would otherwise sit
        // permanently parked and unused for the rest of the match (cardViews
        // is never cleared) — reusing them keeps total CardView GameObject
        // count bounded to roughly one deck's worth instead of growing every
        // round. Only pulls from _permanentlyDeadCardViews, which is only
        // populated for cards already confirmed not-alive AND not mid-
        // animation/drag, so nothing else in the game can still be referencing
        // this GameObject by its old card identity.
        private GameObject TryReuseDeadCardGO()
        {
            // MultiplayerBridge.ForceRebuildCardViews reaches into cardViews via
            // reflection (reconnect/resync paths) and Destroys every GameObject +
            // clears the dictionary directly, with no knowledge of this set — so
            // entries here can go stale (their GameObject destroyed, their
            // cardViews entry gone) without warning. Skip over any number of
            // stale entries in one call instead of giving up after the first
            // miss, so a burst of staleness drains immediately rather than
            // trickling out one wasted attempt per future card creation.
            while (_permanentlyDeadCardViews.Count > 0)
            {
                Card deadCard = null;
                foreach (var c in _permanentlyDeadCardViews)
                {
                    deadCard = c;
                    break;
                }

                _permanentlyDeadCardViews.Remove(deadCard);

                if (!cardViews.TryGetValue(deadCard, out var go) || go == null)
                {
                    cardViews.Remove(deadCard);
                    continue;
                }

                cardViews.Remove(deadCard);

                // Clear any listener left over from the previous card's life —
                // every caller that wires a click handler (WireExistingMeldClick,
                // UpdateCardVisual, ...) already does this itself before adding
                // its own, but the button is also non-interactable until one of
                // those runs, so this is a defensive belt-and-braces clear, not
                // load-bearing.
                var oldBtn = go.GetComponent<Button>();
                if (oldBtn != null)
                    oldBtn.onClick.RemoveAllListeners();

                return go;
            }

            return null;
        }

        private GameObject GetOrCreateCardGO(Card card)
        {
            if (card == null) return null;

            if (cardViews.TryGetValue(card, out var existing) && existing != null)
                return existing;

            // Pick a non-rendering parent for the just-created GO so it can't
            // flash anywhere visible between Instantiate and the caller's
            // first SnapCard…Slot / SetParent. In the user's scene
            // HiddenCardPool happens to be wired to DealFromAnchor — which IS
            // on-screen — so using HiddenCardPool alone produced the "card
            // briefly appears as a child of DealFromAnchor and then goes
            // away" flash on the meld panel. Prefer AnimationLayer (always
            // present, sits above everything; the snap functions overwrite
            // both parent and position immediately) and fall back to
            // HiddenCardPool only if AnimationLayer is missing.
            Transform parkParent = GetInvisibleCardParkParent();

            var go = TryReuseDeadCardGO();
            if (go != null)
            {
                go.SetActive(true);
                if (parkParent != null)
                    go.transform.SetParent(parkParent, false);
            }
            else
            {
                go = parkParent != null
                    ? Instantiate(CardViewPrefab, parkParent)
                    : Instantiate(CardViewPrefab);
            }
            go.name = $"Card_{card}";

            // Also push the freshly-created GO way off-screen until a caller
            // reparents/repositions it. Every SnapCardTo…Slot and animation
            // path overwrites anchoredPosition (or position) and localScale
            // before they matter, so this only "kicks in" for the one frame
            // between Instantiate and the caller's first position assignment
            // — which is exactly the flash we're trying to eliminate.
            var initRT = go.GetComponent<RectTransform>();
            if (initRT != null)
            {
                initRT.anchorMin = new Vector2(0.5f, 0.5f);
                initRT.anchorMax = new Vector2(0.5f, 0.5f);
                initRT.pivot = new Vector2(0.5f, 0.5f);
                initRT.anchoredPosition = new Vector2(-99999f, -99999f);
                initRT.localScale = Vector3.one;
            }

            cardViews[card] = go;

            var cv = go.GetComponent<CardView>();
            if (cv != null)
            {
                cv.Bind(card);
                var drag = go.GetComponent<HandCardDragDrop>();
                if (drag == null)
                    drag = go.AddComponent<HandCardDragDrop>();

                drag.Init(this);
                if (CardSprites != null)
                {
                    if (Game.Managers.MultiplayerBridge.IsServerHiddenCard(card))
                    {
                        cv.SetSprite(CardSprites.backSprite);
                        cv.SetDebugText("");
                    }
                    else
                    {
                        cv.SetSprite(CardSprites.Get(card));
                        SetCardDebugText(cv, card.ToString());
                    }
                }

                cv.SetSelected(false);
            }

            var btn = go.GetComponent<Button>();
            if (btn != null)
                btn.interactable = false;

            return go;
        }


        private async UniTask AnimateCardInMeldToSlot(
     RectTransform rt,
     Transform row,
     int orderIndex,
     int totalCards,
     float duration)
        {
            if (rt == null || row == null) return;

            var rowRect = row as RectTransform;
            if (rowRect == null) return;

            KillTween(rt, false);
            SetCardTemporarySorting(rt.gameObject, MeldAnimSortingBase + orderIndex);

            // 🔥 IMPORTANT: Set anchors/pivot BEFORE animation (prevents end snap)
            if (rt.anchorMin != new Vector2(0f, 1f) || rt.anchorMax != new Vector2(0f, 1f))
            {
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
            }

            GetResolvedMeldMetrics(row, totalCards, out float cardWidth, out float cardHeight, out float overlap);

            Meld meld = null;
            int meldIndex = row.GetSiblingIndex();
            int playerIndex = GetPlayerIndexFromMeldRow(row);

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, orderIndex, totalCards);

            Vector2 targetPos = GetMeldCardAnchoredPosition(
                meld,
                orderIndex,
                horizontal,
                overlap,
                cardWidth,
                cardHeight
            );
            Quaternion targetRot = horizontal ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;
            Vector2 endSize = new Vector2(cardWidth, cardHeight);

            // Capture start AFTER anchors are correct
            Vector2 startPos = rt.anchoredPosition;
            Quaternion startRot = rt.localRotation;
            Vector2 startSize = GetCurrentCardSize(rt);

            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = endSize;

            // Only update order — no reparenting
            rt.SetSiblingIndex(orderIndex + 1);

            // 🔥 Smooth animation (NO snap at end)
            await AnimateRectTransformLocal(
                rt,
                targetPos,
                targetRot,
                endSize,
                duration,
                HandToMeldCurveData.Curve
            );

            // 🔥 FINAL: DO NOTHING (this is the key)
            // No anchor changes
            // No position snapping
            // No size snapping

            // Only ensure correct render order
            if (rt != null)
                rt.SetSiblingIndex(orderIndex + 1);
        }
        private GameObject GetOrCreateMeldRow(int playerIndex, int meldIndex, Transform meldPanel)
        {
            if (!meldRows.TryGetValue(playerIndex, out var rows))
            {
                rows = new List<GameObject>();
                meldRows[playerIndex] = rows;
            }

            while (rows.Count <= meldIndex)
                rows.Add(null);

            bool newlyCreated = false;

            if (rows[meldIndex] == null)
            {
                var row = Instantiate(MeldRowPrefab, meldPanel);
                row.name = $"MeldRow_P{playerIndex}_{meldIndex}";
                rows[meldIndex] = row;
                newlyCreated = true;
            }

            var rowGO = rows[meldIndex];
            var rowRT = rowGO.GetComponent<RectTransform>();

            if (rowGO.transform.parent != meldPanel)
                rowGO.transform.SetParent(meldPanel, false);

            rowGO.transform.SetSiblingIndex(meldIndex);

            if (rowRT != null)
            {
                rowRT.anchorMin = new Vector2(0f, 1f);
                rowRT.anchorMax = new Vector2(0f, 1f);
                rowRT.pivot = new Vector2(0f, 1f);

                // Only give it a default size when first created.
                // After that, LayoutMeldRowsForPlayer owns the row size.
                if (newlyCreated)
                    rowRT.sizeDelta = new Vector2(MeldCardWidth, MeldCardHeight);
            }

            var rowImage = rowGO.GetComponent<Image>();
            if (rowImage != null)
                rowImage.raycastTarget = true;

            // A row reused after being deactivated as "stale" (see SyncMeldsForPlayer)
            // must be reactivated before it can show its meld again.
            if (!rowGO.activeSelf)
                rowGO.SetActive(true);

            return rowGO;
        }

        private void LayoutMeldRowsForPlayer(int playerIndex, Transform meldPanel, bool skipChildLayout = false, Dictionary<Meld, List<Card>> displayCache = null)
        {
            if (meldPanel == null) return;
            if (!meldRows.TryGetValue(playerIndex, out var rows)) return;

            var panelRT = meldPanel as RectTransform;
            if (panelRT == null) return;

            float visibleWidth = GetMeldVisibleWidth(panelRT);

            // Optional explicit per-panel width override (Inspector). Fixes the case
            // where one side auto-resolves a too-small width and squeezes its melds
            // into part of the panel with the rest left empty. 0 = auto.
            float widthOverride = (playerIndex == 0)
                ? LocalMeldPanelWidthOverride
                : OpponentMeldPanelWidthOverride;
            if (widthOverride > 1f)
                visibleWidth = widthOverride;

            float usableWidth = Mathf.Max(1f, visibleWidth - MeldPanelLeftPadding - MeldPanelRightPadding);

            var activeRows = new List<RectTransform>();
            for (int i = 0; i < rows.Count; i++)
            {
                var rowGO = rows[i];
                if (rowGO == null || !rowGO.activeSelf) continue;

                var rowRT = rowGO.GetComponent<RectTransform>();
                if (rowRT == null) continue;

                activeRows.Add(rowRT);
            }

            if (activeRows.Count == 0) return;

            int rowCount = activeRows.Count;

            // Base metrics
            float baseCardWidth = MeldCardWidth;
            float baseCardHeight = MeldCardHeight;
            float baseOverlap = MeldVerticalOverlap;

            // Gradual, count-based horizontal compaction.
            // 1) Keep full size while rowCount <= MeldFullSizeMaxCount (default 9).
            // 2) Beyond that, shrink SMOOTHLY (scale = max/N) so N melds occupy about
            //    the same width as MeldFullSizeMaxCount full-size melds — never
            //    overflowing that reference, a little smaller with each added meld.
            // 3) Also clamp to a width-fit scale so the row can never overflow the
            //    panel's real usable width.
            int fullSizeMax = Mathf.Max(1, MeldFullSizeMaxCount);
            float absMinScale = Mathf.Clamp(MeldAbsoluteMinCardScale, 0.1f, 1f);

            float countScale = 1f;
            if (rowCount > fullSizeMax)
                countScale = (float)fullSizeMax / rowCount;   // smooth: 9/10, 9/11, ...

            float minGap = Mathf.Min(MeldMinRunGap, MeldRunGap);

            // Width-fit scale: cards + minimum gaps must fit inside usableWidth.
            float widthForCards = usableWidth - Mathf.Max(0, rowCount - 1) * minGap;
            float fitScale = 1f;
            if (rowCount * baseCardWidth > 0f)
                fitScale = widthForCards / (rowCount * baseCardWidth);

            // Final scale: never larger than full size, never below the smooth floor,
            // never wider than the panel.
            float scale = Mathf.Clamp(Mathf.Min(countScale, fitScale), absMinScale, 1f);

            float cardWidth = baseCardWidth * scale;
            float cardHeight = baseCardHeight * scale;
            float overlap = baseOverlap * scale;

            // Distribute remaining slack as gap, clamped to [minGap, MeldRunGap].
            float rowGap;
            if (rowCount > 1)
            {
                float slackGap = (usableWidth - rowCount * cardWidth) / (rowCount - 1);
                rowGap = Mathf.Clamp(slackGap, minGap, MeldRunGap);
            }
            else
            {
                rowGap = 0f;
            }

            float totalWidth = rowCount * cardWidth + Mathf.Max(0, rowCount - 1) * rowGap;

            float x = MeldPanelLeftPadding;
            float maxHeight = 0f;
            displayCache ??= new Dictionary<Meld, List<Card>>();

            foreach (var rowRT in activeRows)
            {
                int meldIndex = rowRT.GetSiblingIndex();
                int cardCount = 0;

                if (GM != null && GM.S != null &&
                    playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                    meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
                {
                    var meld = GM.S.Players[playerIndex].Melds[meldIndex];
                    cardCount = (meld != null) ? GetDisplayCardsForMeld(meld, displayCache).Count : 0;
                }

                // Apply your exact squeeze table:
                // 7=55, 8=50, 9=45, 10=40, 11=35, 12+=30
                float effectiveOverlap = GetFixedMeldVerticalOverlap(overlap, cardCount);

                float rowHeight = cardHeight + Mathf.Max(0, (cardCount - 1) * effectiveOverlap);

                rowRT.anchorMin = new Vector2(0f, 1f);
                rowRT.anchorMax = new Vector2(0f, 1f);
                rowRT.pivot = new Vector2(0f, 1f);
                rowRT.sizeDelta = new Vector2(cardWidth, rowHeight);

                if (!animating.Contains(rowRT))
                {
                    rowRT.anchoredPosition = new Vector2(x, MeldRowYPadding);
                }
                else
                {
                    _ = AnimateRectTransformLocal(
                        rowRT,
                        new Vector2(x, MeldRowYPadding),
                        rowRT.localRotation,
                        rowRT.sizeDelta,
                        0.08f,
                        HandToMeldCurveData.Curve
                    );
                }

                if (!skipChildLayout)
                    LayoutCardsInsideMeldRow_Safe(rowRT, cardWidth, cardHeight, effectiveOverlap, displayCache);

                x += cardWidth + rowGap;
                maxHeight = Mathf.Max(maxHeight, rowHeight);
            }

            float contentWidth = totalWidth + MeldPanelLeftPadding + MeldPanelRightPadding;
            panelRT.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Max(visibleWidth, contentWidth));
            panelRT.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(panelRT.rect.height, maxHeight));
        }
        private float GetFixedMeldVerticalOverlap(float defaultOverlap, int cardCount)
        {
            switch (cardCount)
            {
                case 8: return 55f;
                case 9: return 50f;
                case 10: return 45f;
                case 11: return 40f;
                case 12: return 35f;
                default:
                    if (cardCount >= 13)
                        return 30f;

                    return defaultOverlap;
            }
        }
        // ── SAFE LAYOUT FUNCTION ──
        private void LayoutCardsInsideMeldRow_Safe(
            RectTransform rowRT,
            float cardWidth,
            float cardHeight,
            float overlap,
            Dictionary<Meld, List<Card>> displayCache = null)
        {
            if (rowRT == null || GM == null || GM.S == null) return;

            // IMPORTANT: use GetPlayerIndexFromMeldPanel so this works for the
            // LocalMeldsPanel / OpponentMeldsPanel pair too — not just the legacy
            // MeldsPanelP1 / MeldsPanelP2. Without this, opponent meld rows under
            // OpponentMeldsPanel returned playerIndex=-1 and the cards inside
            // them were never positioned. The animation target was then computed
            // against an unlaid-out row, producing the "animates to one place,
            // snaps to another" mismatch users see on remote melds.
            int playerIndex = GetPlayerIndexFromMeldPanel(rowRT.parent);

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return;

            int meldIndex = rowRT.GetSiblingIndex();
            if (meldIndex < 0 || meldIndex >= GM.S.Players[playerIndex].Melds.Count) return;

            Meld meld = GM.S.Players[playerIndex].Melds[meldIndex];
            if (meld == null) return;

            var displayCards = GetDisplayCardsForMeld(meld, displayCache);
            int totalCards = displayCards.Count;

            for (int visualIndex = 0; visualIndex < totalCards; visualIndex++)
            {
                var card = displayCards[visualIndex];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var childRT = go.GetComponent<RectTransform>();
                if (childRT == null) continue;
                if (childRT.parent != rowRT) continue;

                // Never touch actively animating cards here.
                if (animating.Contains(childRT)) continue;

                bool horizontal = ShouldRotateMeldCardHorizontal(meld, visualIndex, totalCards);

                childRT.anchorMin = new Vector2(0f, 1f);
                childRT.anchorMax = new Vector2(0f, 1f);
                childRT.pivot = new Vector2(0f, 1f);
                childRT.sizeDelta = new Vector2(cardWidth, cardHeight);
                childRT.anchoredPosition = GetMeldCardAnchoredPosition(
                    meld,
                    visualIndex,
                    horizontal,
                    overlap,
                    cardWidth,
                    cardHeight
                );
                childRT.localScale = Vector3.one;
                ApplyMeldCardOrientation(childRT, horizontal);
                childRT.SetSiblingIndex(visualIndex + 1);
            }
        }

        private float GetMeldVisibleWidth(RectTransform meldContent)
        {
            if (meldContent == null) return 0f;

            // The meld panel is a ScrollRect ROOT whose visible "box" is its Viewport
            // CHILD, so the true visible width is the ScrollRect's viewport width.
            // (Walking ANCESTORS for a "Viewport" never finds it — the Viewport is a
            // child — and grabbing the parent container is wrong: that is the TableArea
            // holding the deck + BOTH meld panels, ~3x too wide, which made the melds
            // overflow the panel.)
            var scrollRect = meldContent.GetComponentInParent<ScrollRect>();
            if (scrollRect != null && scrollRect.viewport != null &&
                scrollRect.viewport.rect.width > 1f)
                return scrollRect.viewport.rect.width;

            // Legacy: an ANCESTOR named "Viewport" or carrying a Mask/RectMask2D.
            Transform p = meldContent.parent;
            while (p != null)
            {
                if (p.name == "Viewport")
                {
                    var viewportRT = p as RectTransform;
                    if (viewportRT != null && viewportRT.rect.width > 1f)
                        return viewportRT.rect.width;
                }

                var mask = p.GetComponent<Mask>();
                var rectMask = p.GetComponent<RectMask2D>();
                if (mask != null || rectMask != null)
                {
                    var rt = p as RectTransform;
                    if (rt != null && rt.rect.width > 1f)
                        return rt.rect.width;
                }

                p = p.parent;
            }

            // A DESCENDANT viewport / RectMask2D (in case the panel wraps one).
            var childMask = meldContent.GetComponentInChildren<RectMask2D>();
            if (childMask != null)
            {
                var rt = childMask.transform as RectTransform;
                if (rt != null && rt.rect.width > 1f)
                    return rt.rect.width;
            }

            // Last resort: the panel's OWN width (the ScrollView root, sized by its
            // layout group) — NOT meldContent.parent, which is the ~3x-too-wide
            // TableArea container.
            return meldContent.rect.width;
        }




        [Header("Horizontal Meld Card Offset")]
        public float HorizontalMeldOffsetX = -22.2f;
        public float HorizontalMeldOffsetY = -112f; // because -322 - (-210) = -112


        [Header("Semi-Clean Last Vertical Card Offset")]
        public float SemiCleanLastVerticalExtraY = -25f;


        private Vector2 GetMeldCardAnchoredPosition(Meld meld, int cardIndexInRow, bool horizontal, float overlap)
        {
            return GetMeldCardAnchoredPosition(
                meld,
                cardIndexInRow,
                horizontal,
                overlap,
                MeldCardWidth,
                MeldCardHeight
            );
        }

        private Vector2 GetMeldCardAnchoredPosition(
            Meld meld,
            int cardIndexInRow,
            bool horizontal,
            float overlap,
            float cardWidth,
            float cardHeight)
        {
            Vector2 basePos = new Vector2(0f, -(cardIndexInRow * overlap));
            float scaleX = cardWidth / Mathf.Max(0.0001f, MeldCardWidth);
            float scaleY = cardHeight / Mathf.Max(0.0001f, MeldCardHeight);
            Vector2 horizontalOffset = new Vector2(
                HorizontalMeldOffsetX * scaleX,
                HorizontalMeldOffsetY * scaleY
            );

            if (horizontal)
                basePos += horizontalOffset;

            // Semi-clean: the wildcard remains vertical, but it should sit at
            // the midpoint of the rotated previous card. This must use the
            // resolved card size; fixed offsets drift on tablet compact layouts.
            if (meld != null &&
                meld.BuracoType == BuracoType.SemiClean &&
                cardIndexInRow == meld.Cards.Count - 1 &&
                !horizontal)
            {
                float previousHorizontalY = -((cardIndexInRow - 1) * overlap) + horizontalOffset.y;
                basePos.y = previousHorizontalY + (cardWidth * 0.5f);
            }

            return basePos;
        }




        private void LayoutCardsInsideMeldRow(RectTransform rowRT, float cardWidth, float cardHeight, float overlap)
        {
            if (rowRT == null) return;

            int meldIndex = rowRT.GetSiblingIndex();
            // Use GetPlayerIndexFromMeldPanel so LocalMeldsPanel / OpponentMeldsPanel
            // are recognised in addition to the legacy MeldsPanelP1 / MeldsPanelP2.
            int playerIndex = GetPlayerIndexFromMeldPanel(rowRT.parent);

            Meld meld = null;
            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            if (meld == null) return;

            var displayCards = GetDisplayCardsForMeld(meld);
            int totalCards = displayCards.Count;

            for (int visualIndex = 0; visualIndex < totalCards; visualIndex++)
            {
                var card = displayCards[visualIndex];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var child = go.GetComponent<RectTransform>();
                if (child == null) continue;

                if (child.parent != rowRT)
                    continue;

                if (animating.Contains(child))
                    continue;

                child.anchorMin = new Vector2(0f, 1f);
                child.anchorMax = new Vector2(0f, 1f);
                child.pivot = new Vector2(0f, 1f);

                child.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, cardWidth);
                child.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, cardHeight);

                bool horizontal = ShouldRotateMeldCardHorizontal(meld, visualIndex, totalCards);
                child.anchoredPosition = GetMeldCardAnchoredPosition(
                    meld,
                    visualIndex,
                    horizontal,
                    overlap,
                    cardWidth,
                    cardHeight
                );
                child.localScale = Vector3.one;
                ApplyMeldCardOrientation(child, horizontal);

                child.SetSiblingIndex(visualIndex + 1);
            }
        }

        private void ApplyFinalMeldSiblingOrder(Transform row, List<Card> finalMeldCards)
        {
            if (row == null || finalMeldCards == null) return;

            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                // Only reorder cards already inside this row.
                // Do NOT steal cards from hand before animation starts.
                if (rt.parent == row)
                    rt.SetSiblingIndex(i + 1);
            }
        }









        private const int MeldAnimSortingBase = 3000;

        private void SetCardTemporarySorting(GameObject cardGO, int sortingOrder)
        {
            if (cardGO == null) return;

            var canvas = cardGO.GetComponent<Canvas>();
            if (canvas == null)
                canvas = cardGO.AddComponent<Canvas>();

            canvas.overrideSorting = true;
            canvas.sortingOrder = sortingOrder;

            var raycaster = cardGO.GetComponent<GraphicRaycaster>();
            if (raycaster != null)
                raycaster.enabled = false;
        }

        private void ClearCardTemporarySorting(GameObject cardGO)
        {
            if (cardGO == null) return;

            // An active DRAG render canvas is owned by EnableCardTopRender (it carries a
            // TemporaryCardTopCanvas marker and is torn down by DisableCardTopRender) —
            // never touch it here.
            if (cardGO.GetComponent<TemporaryCardTopCanvas>() != null)
                return;

            // The CardView prefab has NO Canvas; any Canvas here was added by
            // SetCardTemporarySorting for a meld animation. DESTROY it (don't merely
            // toggle overrideSorting) — a leftover nested Canvas stays a draw-batch
            // boundary forever, and because card GameObjects are pooled (never
            // destroyed) the batch count climbs monotonically over a match (the
            // reported 80→120). A GraphicRaycaster is only useful alongside that
            // Canvas, so remove it too; card clicks use the main canvas raycaster.
            var canvas = cardGO.GetComponent<Canvas>();
            if (canvas != null)
                Destroy(canvas);

            var raycaster = cardGO.GetComponent<GraphicRaycaster>();
            if (raycaster != null)
                Destroy(raycaster);
        }

        private void ApplyTemporaryMeldSorting(List<Card> finalMeldCards)
        {
            if (finalMeldCards == null) return;

            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                // Higher visual index = more in front
                SetCardTemporarySorting(go, MeldAnimSortingBase + i);
            }
        }

        private void ClearTemporaryMeldSorting(List<Card> finalMeldCards)
        {
            if (finalMeldCards == null) return;

            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                ClearCardTemporarySorting(go);
            }
        }

        private IEnumerator EndAfterMeldAnim(float seconds, Transform row, List<Card> finalMeldCards)
        {
            yield return new WaitForSecondsRealtime(ScaledDuration(seconds));

            // Drain any per-card meld animations that haven't quite finished yet.
            // Without this drain, the final-snap loop below can run while a card
            // is still on its last lerp step — SnapCardToMeldSlot then yanks the
            // card to its slot, producing the "animate-toward-cluster then snap
            // into place" jump remote viewers see on opponent melds. Cap the
            // drain so a stuck animation can't deadlock cleanup.
            if (row != null && finalMeldCards != null)
            {
                float maxExtraWait = 0.5f;
                float waited = 0f;

                while (waited < maxExtraWait)
                {
                    bool anyStillAnimating = false;

                    foreach (var card in finalMeldCards)
                    {
                        if (card == null) continue;

                        if (!cardViews.TryGetValue(card, out var existingGO) || existingGO == null)
                            continue;

                        var rt = existingGO.GetComponent<RectTransform>();
                        if (rt == null) continue;

                        if (animating.Contains(rt))
                        {
                            anyStillAnimating = true;
                            break;
                        }
                    }

                    if (!anyStillAnimating)
                        break;

                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            ApplyFinalMeldSiblingOrder(row, finalMeldCards);

            // FINAL HARD SNAP — every card in the meld lands at the EXACT slot
            // position SnapCardToMeldSlot would compute. Without this, tiny
            // mid-frame layout differences (row width re-evaluation, meld data
            // being replaced by ApplyServerState, etc.) can leave the animation
            // endpoint slightly off the final resting position — and Refresh's
            // later SyncMeldsForPlayer would visibly snap the card to the
            // correct spot. Snapping here unifies "animation destination" and
            // "card final position".
            if (row != null)
            {
                int totalCards = finalMeldCards != null ? finalMeldCards.Count : 0;
                for (int i = 0; i < totalCards; i++)
                {
                    var card = finalMeldCards[i];
                    if (card == null) continue;

                    // CRITICAL: a card that was just discarded (or is in the
                    // middle of a remote discard animation) must NEVER be
                    // pulled into a meld row by this final-snap pass. The
                    // rapid "A discard → B grab → B discard" sequence can
                    // include a card here that's simultaneously listed in
                    // some meld's finalMeldCards array (stale optimistic
                    // state) and in cardsMovingToDiscard / Forced — letting
                    // this path run for it produced the visible "card flashes
                    // in meld, then jumps to discard" the user reported.
                    if (cardsMovingToDiscard.Contains(card) ||
                        cardsForcedToDiscardAnimation.Contains(card))
                        continue;

                    var go = GetOrCreateCardGO(card);
                    if (go == null) continue;

                    var rt = go.GetComponent<RectTransform>();
                    if (rt == null) continue;

                    // Skip cards that are STILL animating (drain above timed out).
                    // SnapCardToMeldSlot would otherwise interrupt and teleport
                    // the card to its end slot — exactly the "snap" symptom.
                    if (animating.Contains(rt))
                        KillTween(rt, false);

                    animMeldOrder.Remove(rt);

                    // Pull the card into the row if it's not there already (only
                    // skips here would normally be cards still mid-flight from a
                    // chained animation — we want them at row anyway).
                    if (rt.parent != row)
                        rt.SetParent(row, false);

                    // SnapCardToMeldSlot computes the exact slot anchored
                    // position, size, sibling order, and orientation — same
                    // function the next Refresh's SyncMeldsForPlayer will use.
                    go.SetActive(true);
                    SetCardAsFront(go, card);
                    SnapCardToMeldSlot(go, row, i, totalCards);
                    ApplyCardInteractivityForParent(go, row);
                }
            }

            RefreshAnimatingMeldVisualOrder();

            yield return null;

            ClearTemporaryMeldSorting(finalMeldCards);
            EndSuppressedRefresh();
        }


















        private void ResetPotVisual(GameObject potImage)
        {
            if (potImage == null) return;

            potImage.SetActive(true);

            var rt = potImage.GetComponent<RectTransform>();
            if (rt != null)
                rt.localScale = Vector3.one;

            var cg = potImage.GetComponent<CanvasGroup>();
            if (cg != null)
                cg.alpha = 1f;
        }
        private void ConfigureMeldContentPanel(Transform meldPanel)
        {
            if (meldPanel == null) return;

            var rt = meldPanel as RectTransform;
            if (rt == null) return;

            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = Vector2.zero;

            // Important: remove any size that makes it float oddly
            if (rt.sizeDelta.x < 1f) rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1f);
            if (rt.sizeDelta.y < 1f) rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 1f);
        }

        // -----------------------------
        // Animation method (your version)
        // -----------------------------



        // -----------------------------
        // Game end UI
        // -----------------------------
        private void OnGameEnded(GameEndInfo info)
        {
            if (GameOverPanel == null)
                return;

            GameOverPanel.SetActive(true);

            if (GameOverTitleText != null)
            {
                if (info.WinnerIndex < 0)
                    GameOverTitleText.text = "TIE!";
                else
                    GameOverTitleText.text = (info.WinnerIndex == 0) ? "YOU WIN!" : "YOU LOSE!";
            }

            if (GameOverReasonText != null)
            {
                GameOverReasonText.text =
                    $"{info.Type}\n\n" +
                    $"{info.Reason}";
            }

            SetInputLocked(true);
            selected.Clear();
            Refresh();
        }

        public void OnRestartClassic()
        {
            if (GameOverPanel != null) GameOverPanel.SetActive(false);
            GM.StartNewRound(GameVersion.Classic);
            selected.Clear();
            ResetAllUIHandOrdersFromGameState();
            Refresh();
        }

        public void OnRestartProfessional()
        {
            if (GameOverPanel != null) GameOverPanel.SetActive(false);
            GM.StartNewRound(GameVersion.Professional);
            selected.Clear();
            ResetAllUIHandOrdersFromGameState();
            Refresh();
        }

        private void AppendLog(string msg)
        {
            if (LogText != null)
                LogText.text = msg + "\n" + LogText.text;

            // Also surface player-facing feedback as an on-screen toast.
            if (IsPlayerFacingMessage(msg))
                ShowToast(msg);
        }

        // Public entry point so other systems (e.g. MultiplayerBridge's
        // move-rejected handler) can show instructional toasts too.
        public void ShowToast(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg))
                return;

            // Auto-find the toast if the Inspector slot wasn't wired, so wrong-
            // move feedback still reaches the player. (Searches inactive too.)
            if (Toast == null)
                Toast = FindObjectOfType<Game.UI.GameToast>(true);

            if (Toast != null)
                Toast.Show(msg);
            else
                Debug.LogWarning($"[UI] No GameToast in scene — cannot show toast: {msg}");
        }

        // Filter out internal/diagnostic log lines so only messages that help
        // the player understand the situation become toasts.
        private static bool IsPlayerFacingMessage(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg))
                return false;

            string m = msg.ToLowerInvariant();

            // Internal/animation/wiring diagnostics — not useful to players.
            if (m.Contains("animation failed") ||
                m.Contains("row is null") ||
                m.Contains("panel missing") ||
                m.Contains("hand panel") ||
                m.Contains("invalid target meld index") ||
                m.Contains("server id yet") ||
                m.Contains("no server id") ||
                m.Contains("has no server id"))
                return false;

            return true;
        }












        // Cards currently animating (so Refresh() does NOT re-parent them)
        private readonly HashSet<RectTransform> animating = new HashSet<RectTransform>();
        private readonly Dictionary<RectTransform, Vector3> handReflowWorldTargets = new Dictionary<RectTransform, Vector3>();

        private Coroutine refreshCo;

        private void RefreshAfter(float seconds)
        {
            if (refreshCo != null) StopCoroutine(refreshCo);
            refreshCo = StartCoroutine(RefreshAfterCo(seconds));
        }

        private IEnumerator RefreshAfterCo(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            Refresh();
            refreshCo = null;
        }





        [Header("Pool")]
        public Transform HiddenCardPool; // empty RectTransform (no layout). If null, AnimationLayer used


        // Cards that have been confirmed not-alive AND not mid-animation at least
        // once. New rounds always deal brand-new Card instances (see
        // GameManager.StartNewRound), so once a specific Card object is out of
        // every player's hand/melds/discard/pot and not mid-flight, it can never
        // become alive again for the rest of the match — skip it on all future
        // scans instead of re-running GetComponent/SetActive/reparent for it on
        // every single move. Without this, cardViews (never cleared, one entry
        // per Card object ever dealt) grows every round, and this whole scan
        // grows with it for the rest of the match even though only the current
        // round's ~108 cards can ever change state again.
        private readonly HashSet<Card> _permanentlyDeadCardViews = new HashSet<Card>();

        private void PruneOrphanedCardViews(BuracoGameState S)
        {
            if (S == null) return;

            // Cards that SHOULD exist in UI right now
            var alive = new HashSet<Card>();

            // hands
            foreach (var p in S.Players)
            {
                if (p == null) continue;
                foreach (var c in p.Hand) if (c != null) alive.Add(c);

                // melds
                foreach (var m in p.Melds)
                {
                    if (m == null) continue;
                    foreach (var c in m.Cards) if (c != null) alive.Add(c);
                }
            }

            // discard
            // discard
            if (S.Discard != null)
                foreach (var c in S.Discard.Cards)
                    if (c != null) alive.Add(c);

            // hidden pot UI cards
            foreach (var c in potACardsUI)
                if (c != null) alive.Add(c);

            foreach (var c in potBCardsUI)
                if (c != null) alive.Add(c);

            // Hide any pooled GO that is not alive anymore (ex: old round cards)
            var parkParent = HiddenCardPool != null ? HiddenCardPool : AnimationLayer;

            // copy keys to avoid "collection modified" issues
            var keys = cardViews.Keys.ToList();

            foreach (var card in keys)
            {
                if (_permanentlyDeadCardViews.Contains(card))
                    continue;

                if (!cardViews.TryGetValue(card, out var go) || go == null)
                {
                    cardViews.Remove(card);
                    continue;
                }

                // Catch-all leak reaper: a card at rest must carry NO Canvas (the
                // prefab has none). If a meld animation finished/was interrupted
                // without clearing its temp-sorting Canvas, destroy it now so it stops
                // being a permanent draw-batch boundary. Skip cards mid-animation/drag
                // (their Canvas is actively driving z-order).
                var go_rt = go.transform as RectTransform;
                bool go_busy =
                    (go_rt != null && animating.Contains(go_rt)) ||
                    (go_rt != null && go_rt == draggingHandRT) ||
                    go.GetComponent<TemporaryCardTopCanvas>() != null;

                if (!go_busy && go.GetComponent<Canvas>() != null)
                    ClearCardTemporarySorting(go);

                if (!alive.Contains(card))
                {
                    go.SetActive(false);
                    if (parkParent != null) go.transform.SetParent(parkParent, false);

                    // Settled (not mid-animation) and not alive: this exact Card
                    // instance can never become alive again, so it's safe to
                    // never revisit.
                    if (!go_busy)
                        _permanentlyDeadCardViews.Add(card);
                }
                else
                {
                    // hidden pot cards should stay hidden until the pot is actually awarded
                    if (IsCardStillHiddenInPot(card))
                    {
                        if (go.activeSelf) go.SetActive(false);
                        if (parkParent != null && go.transform.parent != parkParent)
                            go.transform.SetParent(parkParent, false);
                    }
                    else
                    {
                        if (!go.activeSelf) go.SetActive(true);
                    }
                }
            }
        }


















































        private void ApplyCardInteractivityForParent(GameObject cardGO, Transform parent)
        {
            if (cardGO == null || GM == null || GM.S == null)
                return;

            var btn = cardGO.GetComponent<Button>();
            var cv = cardGO.GetComponent<CardView>();
            var drag = cardGO.GetComponent<HandCardDragDrop>();

            Card card = cv != null ? cv.Card : null;

            bool clickable = false;
            bool selectedVisual = false;
            bool blocksRaycasts = false;
            bool turnHalo = false;

            bool allowGeneralInput =
                !professionalDeckRefillRunning &&
                !openingDealRunning &&
                !GM.S.RoundEnded;

            bool TrySetupSelectableForOwner(int ownerPlayerIndex)
            {
                if (card == null)
                    return false;

                bool canSelect =
                    CanSelectHandCard(ownerPlayerIndex, card) &&
                    (!inputLocked || allowHandSelectionWhileAnimating ||
                        (Game.Managers.GameModeManager.IsMultiplayer && ownerPlayerIndex == 0)) &&
                    allowGeneralInput;

                if (btn != null)
                {
                    btn.onClick.RemoveAllListeners();
                    btn.interactable = canSelect;

                    if (canSelect)
                    {
                        btn.onClick.AddListener(() =>
                        {
                            if (drag != null && drag.enabled && drag.ShouldBlockClick)
                                return;

                            if (selected.Contains(card))
                                selected.Remove(card);
                            else
                                selected.Add(card);

                            bool nowSelected = selected.Contains(card);

                            var view = cardGO.GetComponent<CardView>();
                            if (view != null)
                            {
                                view.SetSelected(nowSelected);
                                view.SetTurnHalo(true);
                                view.SetDebugText(nowSelected ? "[*] " + card.ToString() : card.ToString());
                            }
                        });
                    }
                }

                clickable = canSelect;
                blocksRaycasts = canSelect;
                turnHalo = canSelect;
                selectedVisual = canSelect && selected.Contains(card);

                SetHandDragEnabled(cardGO, canSelect);
                return canSelect;
            }

            if (parent == HandPanelP1)
            {
                TrySetupSelectableForOwner(0);
            }
            else if (parent == HandPanelP2)
            {
                TrySetupSelectableForOwner(1);
            }
            else if (parent == AnimationLayer)
            {
                int owner = -1;
                if (card != null && TryFindCardOwnerInHand(card, out owner))
                {
                    TrySetupSelectableForOwner(owner);
                }
                else
                {
                    if (btn != null)
                    {
                        btn.onClick.RemoveAllListeners();
                        btn.interactable = false;
                    }

                    SetHandDragEnabled(cardGO, false);
                    clickable = false;
                    blocksRaycasts = false;
                    turnHalo = false;
                    selectedVisual = false;
                }
            }
            else
            {
                // discard / meld / other parents
                if (btn != null)
                {
                    btn.onClick.RemoveAllListeners();
                    btn.interactable = false;
                }

                SetHandDragEnabled(cardGO, false);
                clickable = false;
                blocksRaycasts = false;
                turnHalo = false;
                selectedVisual = false;
            }

            if (cv != null)
            {
                cv.SetSelected(selectedVisual);
                cv.SetTurnHalo(turnHalo);
                cv.SetDebugText(card != null
                    ? (selectedVisual ? "[*] " + card.ToString() : card.ToString())
                    : "");
            }

            SetCardRaycastBlocking(cardGO, blocksRaycasts);
        }





















        [Header("Manual Hand Layout")]
        public float HandCardWidth = 90f;
        public float HandCardHeight = 130f;




        public float HandMinSpacing = -35f;
        public float HandMaxSpacing = 6f;
        public float HandY = 0f;

        [Tooltip("During a hand sync, a card that's still flagged 'animating' at the " +
                 "hand panel is normally left to finish its reflow tween. But if it " +
                 "has drifted MORE than this many pixels from the slot it should " +
                 "occupy for the current card count (e.g. a gap left after a discard " +
                 "during fast auto-play), it's re-snapped so the gap closes instead " +
                 "of lingering until the next card.")]
        public float HandReflowResnapThreshold = 12f;

        [Header("Opponent Hand Layout")]
        // Opponent cards (top / left / right players) render face-down and just
        // serve as a count indicator. They don't need to be as large as the
        // local hand, and they must always stay in a single row regardless of
        // hand size so they don't wrap into a second strip on the screen.
        [Tooltip("Width of an opponent's hand card. Smaller than HandCardWidth so the opponent strip stays compact.")]
        public float OpponentHandCardWidth = 55f;
        [Tooltip("Height of an opponent's hand card. Should keep roughly the same aspect ratio as HandCardWidth/HandCardHeight.")]
        public float OpponentHandCardHeight = 80f;
        [Tooltip("Minimum spacing for opponent cards. Negative = cards can overlap to fan in when crowded. Opponent hands never wrap to a second row, so this floor controls how tightly they pack.")]
        public float OpponentHandMinSpacing = -38f;
        [Tooltip("Maximum spacing for opponent cards. Set near 0 so the strip stays tight when only a few cards remain.")]
        public float OpponentHandMaxSpacing = 0f;

        [Tooltip("Maximum horizontal width (in panel-local units) the opponent's hand strip is allowed to occupy. " +
                 "Even when the actual hand panel is wider (it often spans most of the row for hit-testing), the cards " +
                 "lay out as if the panel were only this wide — so the face-down strip stays compact over the opponent's " +
                 "avatar instead of stretching across the screen. Cards overlap as needed to fit. " +
                 "Set 0 to disable and use the panel's full width.")]
        public float OpponentHandMaxStripWidth = 260f;









        private readonly Dictionary<RectTransform, int> animMeldOrder = new Dictionary<RectTransform, int>();





        // Reused buffers so this per-card z-order refresh doesn't allocate a LINQ
        // Where/OrderBy/ToList chain on every call — it runs once per melded card,
        // so that GC churn showed up as animation jank on device.
        private readonly List<KeyValuePair<RectTransform, int>> _animOrderBuffer =
            new List<KeyValuePair<RectTransform, int>>();
        private static readonly System.Comparison<KeyValuePair<RectTransform, int>> _animOrderComparison =
            (a, b) => a.Value.CompareTo(b.Value);

        private void RefreshAnimatingMeldVisualOrder()
        {
            if (AnimationLayer == null) return;

            _animOrderBuffer.Clear();
            foreach (var kv in animMeldOrder)
            {
                if (kv.Key != null && kv.Key.parent == AnimationLayer)
                    _animOrderBuffer.Add(kv);
            }

            _animOrderBuffer.Sort(_animOrderComparison);

            for (int i = 0; i < _animOrderBuffer.Count; i++)
            {
                if (_animOrderBuffer[i].Key != null)
                    _animOrderBuffer[i].Key.SetSiblingIndex(i);
            }
        }




        private Vector2 GetDiscardAnchoredPositionForIndex(int index, int cardCount)
        {
            cardCount = Mathf.Max(1, cardCount);
            Vector2 spacing = GetAdaptiveDiscardSpacing(cardCount);

            var panel = DiscardPanel as RectTransform;
            if (panel == null)
                return Vector2.zero;

            float panelWidth = panel.rect.width;
            float panelHeight = panel.rect.height;

            // Convert "top-left style layout" into center-anchored card-center positions
            float leftX = -panelWidth * 0.5f + DiscardLeftPadding + DiscardCardWidth * 0.5f;
            float topY = panelHeight * 0.5f - DiscardTopPadding - DiscardCardHeight * 0.5f;

            float x = leftX + index * spacing.x;
            float y = topY - index * spacing.y;

            return new Vector2(x, y);
        }

        private Vector2 GetDiscardAnchoredPositionForIndex(int index)
        {
            int cardCount = 1;

            if (GM != null && GM.S != null && GM.S.Discard != null && GM.S.Discard.Cards != null)
                cardCount = Mathf.Max(1, GM.S.Discard.Cards.Count);

            return GetDiscardAnchoredPositionForIndex(index, cardCount);
        }
        private void AnimateDiscardPileReflowForIncomingCard(
        int finalDiscardCount,
        int incomingIndex,
        float duration = -1f,
        RectTransform except = null)
        {
            if (DiscardPanel == null || GM == null || GM.S == null || GM.S.Discard == null)
                return;

            if (duration < 0f)
                duration = DiscardReflowDuration;

            int currentCount = GM.S.Discard.Cards.Count;
            finalDiscardCount = Mathf.Max(finalDiscardCount, currentCount, incomingIndex + 1);

            if (finalDiscardCount <= 0)
                return;

            incomingIndex = Mathf.Clamp(incomingIndex, 0, finalDiscardCount - 1);

            // If the current model is already the final model, it contains the incoming
            // card. If not, we are previewing a remote discard before ApplyServerState(),
            // so existing cards at/after the insertion point shift by one.
            bool modelAlreadyFinal = currentCount >= finalDiscardCount;

            for (int oldIndex = 0; oldIndex < currentCount; oldIndex++)
            {
                var card = GM.S.Discard.Cards[oldIndex];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;
                if (rt == except) continue;
                if (animating.Contains(rt)) continue;
                if (rt.parent != DiscardPanel) continue;

                int targetIndex = oldIndex;

                if (!modelAlreadyFinal && oldIndex >= incomingIndex)
                    targetIndex = oldIndex + 1;

                if (targetIndex < 0 || targetIndex >= finalDiscardCount)
                    continue;

                KillTween(rt, false);

                rt.SetParent(DiscardPanel, false);
                SetupCardRectForDiscard(rt);

                Vector2 target = GetDiscardAnchoredPositionForIndex(targetIndex, finalDiscardCount);
                AnimateDiscardReflowSingle(rt, target, targetIndex, duration).Forget();
            }
        }
        private void AnimateDiscardPileReflow(float duration = -1f, RectTransform except = null)
        {
            if (DiscardPanel == null || GM == null || GM.S == null || GM.S.Discard == null) return;

            int cardCount = GM.S.Discard.Cards.Count;
            AnimateDiscardPileReflowForIncomingCard(cardCount, cardCount - 1, duration, except);
        }
        private async UniTask AnimateDiscardReflowSingle(
    RectTransform rt,
    Vector2 target,
    int siblingIndex,
    float duration)
        {
            if (rt == null || DiscardPanel == null)
                return;

            var discardRect = DiscardPanel as RectTransform;
            if (discardRect == null)
                return;

            Vector3 worldTarget = discardRect.TransformPoint(new Vector3(target.x, target.y, 0f));

            Vector2 startSize = GetDiscardTargetSize();
            Vector2 endSize = GetDiscardTargetSize();

            await AnimateGenericToRotation(
                rt,
                worldTarget,
                discardRect.rotation,
                DiscardCurveData.DesiredDuration,
                DiscardCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.DiscardReflow
            );

            if (rt == null)
                return;

            rt.anchoredPosition = target;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(siblingIndex);
        }
        private void SetupCardRectForDiscard(RectTransform rt)
        {
            if (rt == null) return;

            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(DiscardCardWidth, DiscardCardHeight);
        }
















        private void SetTopLeftRectWithoutVisualJump(RectTransform rt, RectTransform parent, Vector2 size)
        {
            if (rt == null || parent == null) return;

            // Preserve current top-left world position
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            Vector3 currentTopLeftWorld = corners[1];

            rt.SetParent(parent, true);

            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = size;
            rt.localScale = Vector3.one;

            // Restore same top-left visually in the new parent/anchor space
            Vector2 localPoint;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent,
                RectTransformUtility.WorldToScreenPoint(null, currentTopLeftWorld),
                null,
                out localPoint
            );

            float anchoredX = localPoint.x + parent.rect.width * parent.pivot.x;
            float anchoredY = localPoint.y - parent.rect.height * (1f - parent.pivot.y);

            rt.anchoredPosition = new Vector2(anchoredX, anchoredY);
        }





















        private int GetMeldCardVisualIndex(Transform row, int siblingIndex)
        {
            if (row == null) return 0;

            int visual = 0;
            int max = Mathf.Min(siblingIndex, row.childCount);

            for (int i = 0; i < max; i++)
            {
                var child = row.GetChild(i);
                if (child != null && child.GetComponent<CardView>() != null)
                    visual++;
            }

            return visual;
        }

        private Vector2 GetTargetAnchoredPosition(Transform targetParent, int targetSiblingIndex)
        {
            if (targetParent == null) return Vector2.zero;

            if (targetParent == DiscardPanel)
            {
                return GetDiscardAnchoredPositionForIndex(targetSiblingIndex);
            }

            // Meld row
            int meldCardIndex = GetMeldCardVisualIndex(targetParent, targetSiblingIndex);
            return GetMeldAnchoredPositionForIndex(meldCardIndex);
        }

        private Vector3 GetTargetWorldPositionForParent(
            RectTransform movingCardRT,
            Transform targetParent,
            int orderIndex,
            int totalCards)
        {
            var targetRect = targetParent as RectTransform;
            if (movingCardRT == null || targetRect == null)
                return targetParent != null ? targetParent.position : Vector3.zero;

            Vector2 anchoredTarget;

            if (targetParent == DiscardPanel)
                anchoredTarget = GetDiscardAnchoredPositionForIndex(orderIndex);
            else
                anchoredTarget = GetMeldAnchoredPositionForIndex(orderIndex);

            // Final snapped card in discard/meld uses:
            // anchorMin = anchorMax = (0,1)
            // pivot = (0,1)
            // anchoredPosition = anchoredTarget
            //
            // So first compute the final slot's TOP-LEFT pivot point in target local space.
            float slotLocalX = anchoredTarget.x - targetRect.rect.width * targetRect.pivot.x;
            float slotLocalY = anchoredTarget.y + targetRect.rect.height * (1f - targetRect.pivot.y);

            // During animation, the moving card still has its CURRENT pivot
            // (often 0.5,0.5 from hand), so offset to the moving card's pivot.
            float pivotOffsetX = movingCardRT.rect.width * movingCardRT.pivot.x;
            float pivotOffsetY = -movingCardRT.rect.height * (1f - movingCardRT.pivot.y);

            Vector3 localPoint = new Vector3(
                slotLocalX + pivotOffsetX,
                slotLocalY + pivotOffsetY,
                0f
            );

            return targetRect.TransformPoint(localPoint);
        }

        private void SnapCardToDiscardSlot(GameObject go, int index)
        {
            if (go == null || DiscardPanel == null) return;

            var rt = go.GetComponent<RectTransform>();
            var panel = DiscardPanel as RectTransform;
            if (rt == null || panel == null) return;

            // A card GO can arrive here SetActive(false) if it was previously hidden
            // by the pickup-discard animation. Re-enable it so the slot doesn't end
            // up with an invisible card.
            if (!go.activeSelf) go.SetActive(true);

            rt.SetParent(panel, false);
            SetupCardRectForDiscard(rt);
            rt.anchoredPosition = GetDiscardAnchoredPositionForIndex(index);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(index);
            SetCardRaycastBlocking(go, false);

        }
        private Vector3 GetMeldTargetWorldPosition(RectTransform movingCardRT, Transform meldRow, int orderIndex)
        {
            var rowRect = meldRow as RectTransform;
            if (movingCardRT == null || rowRect == null)
                return meldRow != null ? meldRow.position : Vector3.zero;

            Vector2 anchored = GetMeldAnchoredPositionForIndex(orderIndex);

            // Final snapped card in meld row uses:
            // anchorMin = anchorMax = (0,1)
            // pivot = (0,1)
            // anchoredPosition = anchored
            //
            // First get that final slot's TOP-LEFT pivot point in row local space.
            float slotLocalX = anchored.x - rowRect.rect.width * rowRect.pivot.x;
            float slotLocalY = anchored.y + rowRect.rect.height * (1f - rowRect.pivot.y);

            // But during animation, movingCardRT still has its current pivot
            // (usually 0.5, 0.5 from hand), so we must offset from the final top-left
            // by the moving card's current pivot.
            float pivotOffsetX = movingCardRT.rect.width * movingCardRT.pivot.x;
            float pivotOffsetY = -movingCardRT.rect.height * (1f - movingCardRT.pivot.y);

            Vector3 localPoint = new Vector3(
                slotLocalX + pivotOffsetX,
                slotLocalY + pivotOffsetY,
                0f
            );

            return rowRect.TransformPoint(localPoint);
        }

        [Header("Manual Meld Layout")]
        public float MeldVerticalOverlap = 35f;
        public float MeldCardWidth = 90f;
        public float MeldCardHeight = 130f;
        private Vector2 GetMeldAnchoredPositionForIndex(int cardIndexInRow)
        {
            return new Vector2(0f, -(cardIndexInRow * MeldVerticalOverlap));
        }

        private bool IsChildOf(Transform child, Transform parent)
        {
            if (child == null || parent == null)
                return false;

            Transform t = child;
            while (t != null)
            {
                if (t == parent)
                    return true;

                t = t.parent;
            }

            return false;
        }

        private bool TryGetHandOwnerIndex(GameObject go, out int playerIndex)
        {
            playerIndex = -1;

            if (go == null)
                return false;

            Transform t = go.transform;

            if (IsChildOf(t, HandPanelP1))
            {
                playerIndex = 0;
                return true;
            }

            if (IsChildOf(t, HandPanelP2))
            {
                playerIndex = GetPlayerIndexForHandPanel(HandPanelP2);
                return true;
            }

            if (IsChildOf(t, HandPanelP3Partner))
            {
                playerIndex = GetPlayerIndexForHandPanel(HandPanelP3Partner);
                return true;
            }

            if (IsChildOf(t, HandPanelP4Opponent))
            {
                playerIndex = GetPlayerIndexForHandPanel(HandPanelP4Opponent);
                return true;
            }

            return false;
        }

        private bool ShouldRenderAsBackInHand(GameObject go, Card card)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            // Server-hidden placeholders must NEVER show their Joker face.
            if (Game.Managers.MultiplayerBridge.IsServerHiddenCard(card))
                return true;

            // Any card currently inside a remote hand panel must stay card-back.
            if (TryGetHandOwnerIndex(go, out int ownerPlayerIndex))
                return ShouldShowHandFaceDown(ownerPlayerIndex);

            return false;
        }

        private void SetRaycastTargetRecursively(GameObject go, bool enabled)
        {
            if (go == null) return;

            var graphics = go.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
            foreach (var g in graphics)
                g.raycastTarget = enabled;
        }

        private void SetCardRaycastBlocking(GameObject cardGO, bool enabled)
        {
            if (cardGO == null) return;

            var cg = cardGO.GetComponent<CanvasGroup>();
            if (cg == null)
                cg = cardGO.AddComponent<CanvasGroup>();

            cg.blocksRaycasts = enabled;
            cg.interactable = enabled;

            var btn = cardGO.GetComponent<Button>();
            if (btn != null)
                btn.interactable = enabled;

            var graphics = cardGO.GetComponentsInChildren<Graphic>(true);
            foreach (var g in graphics)
            {
                if (g == null) continue;
                g.raycastTarget = enabled;
            }
        }








        private Vector2 GetCurrentCardSize(RectTransform rt)
        {
            if (rt == null) return Vector2.zero;
            return rt.rect.size;
        }
        private Vector2 GetHandTargetSize()
        {
            return new Vector2(HandCardWidth, HandCardHeight);
        }
        private Vector2 GetDiscardTargetSize()
        {
            return new Vector2(DiscardCardWidth, DiscardCardHeight);
        }
        private Vector2 GetMeldTargetSize(Transform row, int totalCards)
        {
            GetResolvedMeldMetrics(row, totalCards, out float cardWidth, out float cardHeight, out _);
            return new Vector2(cardWidth, cardHeight);
        }









        private Vector3 GetWorldPositionInParentForTopLeftAnchored(
            RectTransform parentRect,
            Vector2 anchoredPosition)
        {
            if (parentRect == null)
                return Vector3.zero;

            Vector3[] corners = new Vector3[4];
            parentRect.GetWorldCorners(corners);

            // corners:
            // 0 = bottom-left
            // 1 = top-left
            // 2 = top-right
            // 3 = bottom-right
            Vector3 topLeft = corners[1];

            return topLeft + new Vector3(anchoredPosition.x, anchoredPosition.y, 0f);
        }
























        private void KillTween(RectTransform rt, bool complete = false)
        {
            if (rt == null) return;

            // Invalidate any running animation on this rect
            animationVersions[rt] = nextAnimationVersion++;

            animating.Remove(rt);
            handReflowWorldTargets.Remove(rt);

            if (animMeldOrder.Remove(rt))
                RefreshAnimatingMeldVisualOrder();

            // IMPORTANT:
            // If a card animation is interrupted mid-wobble / mid-hot-rotation,
            // its nested children can remain rotated.
            // Reset them immediately so redirected cards do not stay tilted in hand.
            ResetCardVisualEffectsImmediate(rt);

            // If this card is already under a hand panel, force the root straight too.
            if (rt.parent == HandPanelP1 || rt.parent == HandPanelP2)
            {
                rt.localRotation = Quaternion.identity;
                rt.localScale = Vector3.one;
            }
        }

        private int RegisterAnimationStart(RectTransform rt)
        {
            if (rt == null) return -1;

            int version = nextAnimationVersion++;
            animationVersions[rt] = version;
            animating.Add(rt);

            return version;
        }

        private void RegisterAnimationEnd(RectTransform rt, int version)
        {
            if (rt == null) return;

            if (animationVersions.TryGetValue(rt, out int current) && current == version)
            {
                animationVersions.Remove(rt);
                animating.Remove(rt);
                handReflowWorldTargets.Remove(rt);

                if (animMeldOrder.Remove(rt))
                    RefreshAnimatingMeldVisualOrder();
            }
        }

        private CustomAnimationData BuildAnimationData(
     RectTransform rt,
     Vector3 endWorldPos,
     float duration,
     AnimationCurve curve,
     Vector2 initialSize,
     Vector2 finalSize,
     float zRotationDelta)
        {
            return new CustomAnimationData
            {
                Curve = (curve != null && curve.length > 0)
                    ? curve
                    : AnimationCurve.Linear(0f, 0f, 1f, 1f),

                DesiredDuration = ScaledDuration(duration),
                StartingPoint = rt.position,
                EndingPoint = endWorldPos,
                SlowDownStrength = 1f,

                DataForScaling = new ScalingData
                {
                    InitialSize = initialSize,
                    FinalSize = finalSize
                },

                DataForRotation = new RotationData
                {
                    axis = RotationData.RotationAxis.Z,
                    angle = zRotationDelta
                }
            };
        }











        private bool ShouldRotateMeldCardHorizontal(Meld meld, int visualCardIndex, int totalCards)
        {
            if (meld == null || totalCards <= 0) return false;
            if (meld.BuracoType == BuracoType.None) return false;

            switch (meld.BuracoType)
            {
                case BuracoType.Clean:
                    // last 2 visible cards
                    return visualCardIndex >= totalCards - 2;

                case BuracoType.Dirty:
                    // last visible card
                    return visualCardIndex == totalCards - 1;

                case BuracoType.SemiClean:
                    // second-last visible card horizontal
                    return visualCardIndex == totalCards - 2;

                default:
                    return false;
            }
        }

        private void ApplyMeldCardOrientation(RectTransform rt, bool horizontal)
        {
            if (rt == null) return;

            rt.localRotation = horizontal
                ? Quaternion.Euler(0f, 0f, 90f)
                : Quaternion.identity;
        }
        private bool IsAnimationCurrent(RectTransform rt, int version)
        {
            if (rt == null) return false;
            return animationVersions.TryGetValue(rt, out int current) && current == version;
        }

        private void SetHandDragEnabled(GameObject cardGO, bool enabled)
        {
            if (cardGO == null) return;

            var drag = cardGO.GetComponent<HandCardDragDrop>();
            if (drag == null) return;

            // Do NOT force rotation here.
            // Meld/discard animations control rotation themselves.
            drag.enabled = enabled;
        }


        private async UniTask AnimateCardToFixedHandSlot(
    GameObject cardGO,
    Transform handPanel,
    int fixedIndex,
    int finalCardCount,
    float duration = -1f)
        {
            if (cardGO == null || handPanel == null || AnimationLayer == null)
                return;

            var rt = cardGO.GetComponent<RectTransform>();
            var handRect = handPanel as RectTransform;
            if (rt == null || handRect == null)
                return;

            if (duration < 0f)
                duration = CardMoveDuration;

            int ownerPlayerIndex = GetPlayerIndexForHandPanel(handPanel);

            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetHandTargetSize();

            Vector2 endSize = GetHandTargetSize();

            Vector3 endWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                rt,
                handRect,
                finalCardCount,
                fixedIndex,
                endSize
            );

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                GetHandTargetWorldRotation(ownerPlayerIndex, handRect),
                duration,
                DefaultMoveCurve,
                startSize,
                endSize,
                CardAnimationType.DeckToHand
            );

            var cvAfter = cardGO.GetComponent<CardView>();
            Card card = cvAfter != null ? cvAfter.Card : null;

            if (card != null)
            {
                if (cardsMovingToDiscard.Contains(card) || cardsForcedToDiscardAnimation.Contains(card))
                    return;

                bool stillInThisHand =
                    GM != null &&
                    GM.S != null &&
                    ownerPlayerIndex >= 0 &&
                    ownerPlayerIndex < GM.S.Players.Count &&
                    GM.S.Players[ownerPlayerIndex] != null &&
                    GM.S.Players[ownerPlayerIndex].Hand != null &&
                    GM.S.Players[ownerPlayerIndex].Hand.Contains(card);

                if (!stillInThisHand)
                {
                    RequestCardVisualReconcile(card);
                    return;
                }

                var liveHand = GM.S.Players[ownerPlayerIndex].Hand;
                var liveOrder = GetOrCreateUIHandOrder(ownerPlayerIndex, liveHand);
                int liveIndex = liveOrder.IndexOf(card);

                if (liveIndex < 0)
                    liveIndex = Mathf.Max(0, liveOrder.Count - 1);

                rt.SetParent(handRect, false);
                SetupCardRectForHand(rt);
                rt.anchoredPosition = GetHandSlotLocalPosition(handRect, liveOrder.Count, liveIndex);
                rt.localRotation = Quaternion.identity;
                rt.localScale = Vector3.one;
                rt.SetSiblingIndex(liveIndex);

                ApplyCardInteractivityForParent(rt.gameObject, handRect);
            }
        }










        // public void OnRestartClassic()
        // {
        //     if (GameOverPanel != null) GameOverPanel.SetActive(false);
        //     GM.StartNewRound(GameVersion.Classic);
        //     selected.Clear();
        //     ResetAllUIHandOrdersFromGameState();
        //     StartOpeningDeal();
        // }

        // public void OnRestartProfessional()
        // {
        //     if (GameOverPanel != null) GameOverPanel.SetActive(false);
        //     GM.StartNewRound(GameVersion.Professional);
        //     selected.Clear();
        //     ResetAllUIHandOrdersFromGameState();
        //     StartOpeningDeal();
        // }

        private bool CanAttemptMultiplayerMeldAction(out string reason)
        {
            reason = "";

            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return true;

            if (GM == null || GM.S == null)
            {
                reason = "Game is not ready.";
                return false;
            }

            if (GM.S.RoundEnded)
            {
                reason = "Round already ended.";
                return false;
            }

            if (inputLocked || GM.InputLocked)
            {
                reason = "Not your turn.";
                return false;
            }

            // In multiplayer, local/bottom player must always be index 0.
            if (GM.S.CurrentPlayerIndex != 0)
            {
                reason = "Not your turn.";
                return false;
            }

            // Important:
            // You cannot meld before drawing/taking discard.
            if (GM.S.Phase == TurnPhase.MustDrawOrTakeDiscard)
            {
                reason = "Draw from deck or take discard pile first.";
                return false;
            }

            if (GM.S.Phase != TurnPhase.CanMeld &&
                GM.S.Phase != TurnPhase.MustDiscardOrClose)
            {
                reason = "You cannot meld right now.";
                return false;
            }

            return true;
        }

        private void AnimateSortedHand(int playerIndex)
        {
            if (GM == null || GM.S == null) return;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return;

            Transform handPanel = (playerIndex == 0) ? HandPanelP1 : HandPanelP2;
            if (handPanel == null) return;

            var player = GM.S.Players[playerIndex];
            if (player == null || player.Hand == null) return;

            // Make sure visuals/interactivity are up to date first
            var displayOrder = GetOrCreateUIHandOrder(playerIndex, player.Hand);
            int count = displayOrder.Count;
            bool isCurrentPlayer = (GM.S.CurrentPlayerIndex == playerIndex);

            for (int i = 0; i < count; i++)
            {
                var card = displayOrder[i];
                if (card == null) continue;

                var go = GetOrCreateCardGO(card);
                if (go == null) continue;

                // Ensure card is in the hand before tweening
                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;
                if (animating.Contains(rt)) continue;

                if (rt.parent != handPanel)
                    SnapCardToHandSlot(go, handPanel, i, count);

                UpdateCardVisual(go, card, isCurrentPlayer);
                ApplyCardInteractivityForParent(go, handPanel);
            }

            // Animate to the new UI order
            AnimateHandToCurrentOrder(handPanel, playerIndex, player.Hand, HandSortDuration);
        }


        private IEnumerator AnimateCardFromDeckToPot(
            GameObject cardGO,
            RectTransform potAnchor,
            List<Card> potList,
            Card card,
            float duration)
        {
            if (cardGO == null || potAnchor == null || DeckAnchor == null || AnimationLayer == null || card == null)
                yield break;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) yield break;

            KillTween(rt, false);

            SetCardAsBack(cardGO);

            Vector2 startSize = GetHandTargetSize();
            Vector2 potSize = GetPotTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.position = DeckAnchor.position;
            rt.rotation = DeckAnchor.rotation;
            rt.localScale = Vector3.one;
            rt.sizeDelta = startSize;

            Vector3 startScale = Vector3.one;
            Vector3 endScale = new Vector3(
                potSize.x / Mathf.Max(0.0001f, startSize.x),
                potSize.y / Mathf.Max(0.0001f, startSize.y),
                1f
            );

            yield return AnimateGenericToRotation(
                rt,
                potAnchor.position,
                potAnchor.rotation,
                PotDealCurveData.DesiredDuration,
                PotDealCurveData.Curve,
                startSize,
                potSize,
                CardAnimationType.DeckToPot
            ).ToCoroutine();

            if (!potList.Contains(card))
                potList.Add(card);

            Transform parkParent = HiddenCardPool != null ? HiddenCardPool : AnimationLayer;
            rt.SetParent(parkParent, false);
            rt.sizeDelta = potSize;
            rt.localScale = Vector3.one;
            cardGO.SetActive(false);
        }


        private IEnumerator AnimateAndDestroyPotImage(GameObject potImage, float duration)
        {
            if (potImage == null)
                yield break;

            var rt = potImage.GetComponent<RectTransform>();
            if (rt == null)
            {
                potImage.SetActive(false);
                yield break;
            }

            var cg = potImage.GetComponent<CanvasGroup>();
            if (cg == null)
                cg = potImage.AddComponent<CanvasGroup>();

            Vector2 size = rt.sizeDelta;
            if (size.x <= 0.001f || size.y <= 0.001f)
                size = rt.rect.size;

            yield return AnimateGeneric(
                rt,
                rt.position,
                PotImageHideCurveData.DesiredDuration,
                PotImageHideCurveData.Curve,
                size,
                size,
                0f,
                per => cg.alpha = Mathf.Lerp(1f, 0f, per)
            ).ToCoroutine();

            potImage.SetActive(false);
        }


        private Vector3 GetWorldPointFromAnchoredTopLeft(RectTransform parent, Vector2 anchoredPos)
        {
            if (parent == null) return Vector3.zero;

            // Convert a top-left anchoredPosition into the parent's true local space first,
            // then transform that local point into world space.
            // This stays correct across resolution changes, canvas scaling, and parent transforms.
            Vector2 parentSize = parent.rect.size;

            Vector3 localPoint = new Vector3(
                -parentSize.x * parent.pivot.x + anchoredPos.x,
                 parentSize.y * (1f - parent.pivot.y) + anchoredPos.y,
                0f
            );

            return parent.TransformPoint(localPoint);
        }

        private Vector3 GetExactHandTargetWorldPosition(RectTransform handRect, int cardCount, int index)
        {
            if (handRect == null) return Vector3.zero;

            Vector2 anchored = GetHandSlotLocalPosition(handRect, cardCount, index);
            return handRect.TransformPoint(new Vector3(anchored.x, anchored.y, 0f));
        }

        private Vector3 GetExactDiscardTargetWorldPosition(RectTransform discardRect, int index)
        {
            if (discardRect == null) return Vector3.zero;

            Vector2 anchored = GetDiscardAnchoredPositionForIndex(index);
            return discardRect.TransformPoint(new Vector3(anchored.x, anchored.y, 0f));
        }


        private Vector3 GetExactMeldTargetWorldPosition(Transform row, int orderIndex, int totalCards)
        {
            var rowRect = row as RectTransform;
            if (rowRect == null) return row != null ? row.position : Vector3.zero;

            Meld meld = null;
            int playerIndex = GetPlayerIndexFromMeldRow(row);

            int meldIndex = row.GetSiblingIndex();

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            GetResolvedMeldMetrics(row, totalCards, out float resolvedWidth, out float resolvedHeight, out float overlap);

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, orderIndex, totalCards);
            Vector2 anchored = GetMeldCardAnchoredPosition(
                meld,
                orderIndex,
                horizontal,
                overlap,
                resolvedWidth,
                resolvedHeight
            );

            return GetWorldPointFromAnchoredTopLeft(rowRect, anchored);
        }
        private bool gameEndSubscribed = false;

        private void BindGameEndEvent()
        {
            if (GM == null)
                GM = FindObjectOfType<GameManager>();

            if (GM == null || gameEndSubscribed)
                return;

            GM.GameEnded -= OnGameEnded;
            GM.GameEnded += OnGameEnded;
            gameEndSubscribed = true;
        }

        private void OnEnable()
        {
            BindGameEndEvent();
            BindDiscardEvent();
        }

        private void OnDisable()
        {
            UnbindDiscardEvent();

            if (GM != null)
                GM.GameEnded -= OnGameEnded;

            gameEndSubscribed = false;
        }
        private Vector3 GetExactMeldTargetWorldPositionForCurrentPivot(
    RectTransform movingCardRT,
    Transform row,
    int orderIndex,
    int totalCards,
    Vector2 finalCardSize)
        {
            var rowRect = row as RectTransform;
            if (movingCardRT == null || rowRect == null)
                return row != null ? row.position : Vector3.zero;

            Meld meld = null;
            int playerIndex = GetPlayerIndexFromMeldRow(row);

            int meldIndex = row.GetSiblingIndex();

            if (GM != null && GM.S != null &&
                playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                meldIndex >= 0 && meldIndex < GM.S.Players[playerIndex].Melds.Count)
            {
                meld = GM.S.Players[playerIndex].Melds[meldIndex];
            }

            GetResolvedMeldMetrics(row, totalCards, out float resolvedWidth, out float resolvedHeight, out float overlap);

            bool horizontal = ShouldRotateMeldCardHorizontal(meld, orderIndex, totalCards);
            Vector2 anchored = GetMeldCardAnchoredPosition(
                meld,
                orderIndex,
                horizontal,
                overlap,
                resolvedWidth,
                resolvedHeight
            );

            // Exact final top-left pivot point in world space
            Vector3 finalTopLeftWorld = GetWorldPointFromAnchoredTopLeft(rowRect, anchored);

            Quaternion finalWorldRot = horizontal
                ? rowRect.rotation * Quaternion.Euler(0f, 0f, 90f)
                : rowRect.rotation;

            // Offset from final top-left to the CURRENT moving pivot,
            // using the FINAL card size that will be used inside the meld row.
            Vector3 localOffsetFromTopLeftToCurrentPivot = new Vector3(
                movingCardRT.pivot.x * finalCardSize.x,
                -(1f - movingCardRT.pivot.y) * finalCardSize.y,
                0f
            );

            return finalTopLeftWorld + finalWorldRot * localOffsetFromTopLeftToCurrentPivot;
        }
        private void SetRectTransformWithoutVisualJump(
            RectTransform rt,
            RectTransform newParent,
            Vector2 newAnchorMin,
            Vector2 newAnchorMax,
            Vector2 newPivot,
            Vector2 newSizeDelta)
        {
            if (rt == null || newParent == null) return;

            Canvas canvas = newParent.GetComponentInParent<Canvas>();
            Camera cam = null;

            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                cam = canvas.worldCamera;

            Vector3 pivotWorld = rt.position;
            Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(cam, pivotWorld);

            rt.SetParent(newParent, false);
            rt.anchorMin = newAnchorMin;
            rt.anchorMax = newAnchorMax;
            rt.pivot = newPivot;
            rt.sizeDelta = newSizeDelta;
            rt.localScale = Vector3.one;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(newParent, screenPoint, cam, out var localPoint))
            {
                Vector2 parentSize = newParent.rect.size;

                float anchorRefX = Mathf.Lerp(-parentSize.x * newParent.pivot.x, parentSize.x * (1f - newParent.pivot.x), rt.anchorMin.x);
                float anchorRefY = Mathf.Lerp(-parentSize.y * newParent.pivot.y, parentSize.y * (1f - newParent.pivot.y), rt.anchorMin.y);

                rt.anchoredPosition = new Vector2(
                    localPoint.x - anchorRefX,
                    localPoint.y - anchorRefY
                );
            }
        }

        private Vector3 GetExactDiscardPivotWorldPosition(RectTransform discardRect, int index)
        {
            if (discardRect == null) return Vector3.zero;

            Vector2 anchored = GetDiscardAnchoredPositionForIndex(index);
            return GetWorldPointFromAnchoredTopLeft(discardRect, anchored);
        }


        private float ScaledDuration(float duration)
        {
            if (AnimationSpeedMultiplier <= 0.0001f) return duration;
            return duration / AnimationSpeedMultiplier;
        }

        private AnimationCurve GetMoveCurve()
        {
            return DefaultMoveCurve;
        }

        private Vector2 GetAdaptiveDiscardSpacing(int cardCount)
        {
            var panel = DiscardPanel as RectTransform;
            if (panel == null || cardCount <= 1)
                return new Vector2(DiscardMaxSpacingX, DiscardMaxSpacingY);

            float availableWidth = panel.rect.width - DiscardLeftPadding - DiscardCardWidth;
            float availableHeight = panel.rect.height - DiscardTopPadding - DiscardCardHeight;

            // spacing that would exactly fit all cards inside the panel
            float fitSpacingX = availableWidth / Mathf.Max(1, cardCount - 1);
            float fitSpacingY = availableHeight / Mathf.Max(1, cardCount - 1);

            float spacingX = Mathf.Clamp(fitSpacingX, DiscardMinSpacingX, DiscardMaxSpacingX);
            float spacingY = Mathf.Clamp(fitSpacingY, DiscardMinSpacingY, DiscardMaxSpacingY);

            return new Vector2(spacingX, spacingY);
        }



        [Header("Animation Speed Multiplier")]
        public float AnimationSpeedMultiplier = 1f; // 1 = normal, 2 = twice as fast, 0.5 = slower
        public RectTransform AnimationLayer;     // full-screen RectTransform (no layout group)
        public float CardMoveDuration = 0.15f;
        public float HandSortDuration = 0.28f;
        public float HandReflowDuration = 0.20f;











        private void StopDiscardFlight(Card card)
        {
            if (card == null) return;

            if (discardFlightCos.TryGetValue(card, out var co) && co != null)
                StopCoroutine(co);

            discardFlightCos.Remove(card);
        }

        private IEnumerator AnimateRectTransformInterruptible(
    RectTransform rt,
    Vector3 endWorldPos,
    Quaternion endWorldRot,
    Vector2 endSize,
    float duration,
    AnimationCurve curve)
        {
            if (rt == null) yield break;

            KillTween(rt, false);
            int version = RegisterAnimationStart(rt);

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;
            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = endSize;

            float d = Mathf.Max(0.0001f, ScaledDuration(duration));
            float t = 0f;

            // Establish top-of-layer render order ONCE before the loop (was
            // per-frame → canvas rebuild each frame per in-flight card).
            if (AnimationLayer != null)
            {
                BringAnimationLayerToFront();
                if (rt.parent == AnimationLayer)
                    rt.SetAsLastSibling();
            }

            try
            {
                while (t < d)
                {
                    if (!IsAnimationCurrent(rt, version)) yield break;
                    if (rt == null) yield break;

                    float p = t / d;
                    float e = (curve != null && curve.length > 0) ? curve.Evaluate(p) : p;

                    rt.position = Vector3.LerpUnclamped(startPos, endWorldPos, e);
                    rt.rotation = Quaternion.SlerpUnclamped(startRot, endWorldRot, e);
                    rt.sizeDelta = Vector2.LerpUnclamped(startSize, endSize, e);
                    rt.localScale = Vector3.one;

                    t += Time.unscaledDeltaTime;
                    yield return null;
                }

                if (!IsAnimationCurrent(rt, version)) yield break;
                if (rt == null) yield break;

                rt.position = endWorldPos;
                rt.rotation = endWorldRot;
                rt.sizeDelta = endSize;
                rt.localScale = Vector3.one;
            }
            finally
            {
                RegisterAnimationEnd(rt, version);
            }
        }

        private async UniTask AnimateTakenDiscardCardToHand(
    GameObject cardGO,
    Card card,
    Transform handPanel,
    int playerIndex,
    int targetIndex,
    int cardCount,
    float duration)
        {
            try
            {
                if (cardGO == null || card == null || AnimationLayer == null)
                    return;

                var rt = cardGO.GetComponent<RectTransform>();
                if (rt == null)
                    return;

                cardGO.SetActive(true);
                SetCardAsFront(cardGO, card);

                Vector3 currentWorldPos = rt.position;
                Quaternion currentWorldRot = rt.rotation;

                Vector2 startSize = GetCurrentCardSize(rt);
                if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                    startSize = GetDiscardTargetSize();

                rt.SetParent(AnimationLayer, true);
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.position = currentWorldPos;
                rt.rotation = currentWorldRot;
                rt.sizeDelta = startSize;
                rt.localScale = Vector3.one;
                rt.SetAsLastSibling();

                ApplyMovingHandCardInteractivity(cardGO, playerIndex);
                ApplyCardInteractivityForParent(cardGO, AnimationLayer);

                var targetHandRect = handPanel as RectTransform;
                if (targetHandRect == null)
                    return;

                Vector2 endSize = GetHandTargetSize();

                Vector3 endWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                    rt,
                    targetHandRect,
                    cardCount,
                    targetIndex,
                    endSize
                );

                await AnimateGenericToRotation(
                    rt,
                    endWorldPos,
                    GetHandTargetWorldRotation(playerIndex, targetHandRect),
                    duration,
                    DefaultMoveCurve,
                    startSize,
                    endSize,
                    CardAnimationType.DiscardToHand
                );

                if (rt == null || cardGO == null)
                    return;

                bool inDiscard =
                    GM != null &&
                    GM.S != null &&
                    GM.S.Discard != null &&
                    GM.S.Discard.Cards != null &&
                    GM.S.Discard.Cards.Contains(card);

                bool movingToDiscardNow =
                    cardsMovingToDiscard.Contains(card) ||
                    cardsForcedToDiscardAnimation.Contains(card);

                // CASE 1: card now belongs to some player's hand
                if (TryFindCardOwnerInHand(card, out int liveOwnerPlayerIndex))
                {
                    Transform liveHandPanel = GetHandPanelForPlayer(liveOwnerPlayerIndex);
                    var liveHandRect = liveHandPanel as RectTransform;

                    if (liveHandRect != null &&
                        GM != null &&
                        GM.S != null &&
                        liveOwnerPlayerIndex >= 0 &&
                        liveOwnerPlayerIndex < GM.S.Players.Count &&
                        GM.S.Players[liveOwnerPlayerIndex] != null &&
                        GM.S.Players[liveOwnerPlayerIndex].Hand != null)
                    {
                        var liveHand = GM.S.Players[liveOwnerPlayerIndex].Hand;

                        int liveCardCount = liveHand.Count;
                        int liveTargetIndex = -1;

                        for (int i = 0; i < liveHand.Count; i++)
                        {
                            if (liveHand[i] == card)
                            {
                                liveTargetIndex = i;
                                break;
                            }
                        }

                        if (liveTargetIndex < 0)
                            liveTargetIndex = Mathf.Max(0, liveCardCount - 1);

                        cardsTakenWhileMovingToDiscard.Remove(card);
                        cardsMovingToDiscard.Remove(card);
                        cardsForcedToDiscardAnimation.Remove(card);

                        rt.SetParent(liveHandRect, false);
                        SetupCardRectForHand(rt);
                        rt.anchoredPosition = GetHandSlotLocalPosition(
                            liveHandRect,
                            liveCardCount,
                            liveTargetIndex
                        );
                        rt.localRotation = Quaternion.identity;
                        rt.localScale = Vector3.one;
                        rt.SetSiblingIndex(liveTargetIndex);

                        SetCardAsFront(cardGO, card);

                        UpdateCardVisual(
                            cardGO,
                            card,
                            GM.S.CurrentPlayerIndex == liveOwnerPlayerIndex
                        );

                        ApplyCardInteractivityForParent(cardGO, liveHandPanel);

                        AnimateHandToCurrentOrder(
                            liveHandPanel,
                            liveOwnerPlayerIndex,
                            GM.S.Players[liveOwnerPlayerIndex].Hand.ToList(),
                            HandReflowDuration
                        );

                        return;
                    }
                }

                // CASE 2: card got discarded again while this take animation was running
                if (movingToDiscardNow)
                {
                    if (DiscardPanel != null)
                    {
                        var discardRect = DiscardPanel as RectTransform;

                        if (discardRect != null)
                        {
                            int discardIndex = 0;

                            if (GM != null && GM.S != null && GM.S.Discard != null && GM.S.Discard.Cards != null)
                            {
                                discardIndex = GM.S.Discard.Cards.Count - 1;

                                for (int i = 0; i < GM.S.Discard.Cards.Count; i++)
                                {
                                    if (GM.S.Discard.Cards[i] == card)
                                    {
                                        discardIndex = i;
                                        break;
                                    }
                                }

                                if (discardIndex < 0)
                                    discardIndex = Mathf.Max(0, GM.S.Discard.Cards.Count - 1);
                            }

                            Vector2 discardEndSize = GetDiscardTargetSize();

                            Vector3 restartPos = rt.position;
                            Quaternion restartRot = rt.rotation;

                            Vector2 restartSize = GetCurrentCardSize(rt);
                            if (restartSize.x <= 0.001f || restartSize.y <= 0.001f)
                                restartSize = GetHandTargetSize();

                            rt.SetParent(AnimationLayer, true);
                            rt.anchorMin = new Vector2(0.5f, 0.5f);
                            rt.anchorMax = new Vector2(0.5f, 0.5f);
                            rt.pivot = new Vector2(0.5f, 0.5f);
                            rt.position = restartPos;
                            rt.rotation = restartRot;
                            rt.sizeDelta = restartSize;
                            rt.localScale = Vector3.one;
                            rt.SetAsLastSibling();

                            await AnimateGenericToRotation(
                                rt,
                                GetExactDiscardTargetWorldPosition(discardRect, discardIndex),
                                discardRect.rotation,
                                DiscardCurveData.DesiredDuration,
                                DiscardCurveData.Curve,
                                restartSize,
                                discardEndSize,
                                CardAnimationType.DiscardToHand
                            );

                            if (rt == null)
                                return;

                            bool stillReallyInDiscard =
                                GM != null &&
                                GM.S != null &&
                                GM.S.Discard != null &&
                                GM.S.Discard.Cards != null &&
                                GM.S.Discard.Cards.Contains(card);

                            if (stillReallyInDiscard)
                            {
                                PlaceCardInDiscardWithoutPop(rt, discardIndex);
                                ApplyCardInteractivityForParent(cardGO, DiscardPanel);
                                AnimateDiscardPileReflow(DiscardReflowDuration, rt);
                            }
                            else
                            {
                                ForceCardIntoAnimationLayerForDiscard(cardGO);
                            }
                        }
                    }

                    return;
                }

                // CASE 3: state changed unexpectedly, reconcile visual.
                RequestCardVisualReconcile(card);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UI] AnimateTakenDiscardCardToHand failed: {ex.Message}");
                RequestCardVisualReconcile(card);
            }
        }


        private void BringAnimationLayerToFront()
        {
            if (AnimationLayer == null) return;
            AnimationLayer.SetAsLastSibling();
        }








































        // Returns true if the given hand panel belongs to an opponent (top
        // partner, right opponent, or left opponent). Only the LOCAL hand
        // (HandPanelP1) should use the full-size layout and the two-row
        // fallback for crowded hands.
        private bool IsOpponentHandRect(RectTransform handRect)
        {
            if (handRect == null) return false;
            Transform t = handRect;
            return t == HandPanelP2 ||
                   t == HandPanelP3Partner ||
                   t == HandPanelP4Opponent;
        }

        private float GetHandCardWidthFor(RectTransform handRect) =>
            IsOpponentHandRect(handRect) ? OpponentHandCardWidth : HandCardWidth;

        private float GetHandCardHeightFor(RectTransform handRect) =>
            IsOpponentHandRect(handRect) ? OpponentHandCardHeight : HandCardHeight;

        private int GetHandRowCount(int cardCount)
        {
            return cardCount > HandTwoRowThreshold ? 2 : 1;
        }

        // Opponent hands ALWAYS stay in a single row — wrapping into two rows
        // makes the strip of face-down cards intrude into the play area. The
        // single-row constraint is enforced here so every downstream helper
        // (row data, spacing, slot position, Y-axis offset) skips the two-row
        // logic for opponents regardless of their card count.
        private int GetHandRowCountFor(RectTransform handRect, int cardCount)
        {
            if (IsOpponentHandRect(handRect))
                return 1;
            return GetHandRowCount(cardCount);
        }

        private void GetHandRowData(int cardCount, int index, out int row, out int indexInRow, out int cardsInRow)
        {
            GetHandRowDataFor(null, cardCount, index, out row, out indexInRow, out cardsInRow);
        }

        private void GetHandRowDataFor(
            RectTransform handRect,
            int cardCount,
            int index,
            out int row,
            out int indexInRow,
            out int cardsInRow)
        {
            row = 0;
            indexInRow = index;
            cardsInRow = Mathf.Max(0, cardCount);

            if (cardCount <= 0)
                return;

            if (GetHandRowCountFor(handRect, cardCount) == 1)
            {
                row = 0;
                indexInRow = index;
                cardsInRow = cardCount;
                return;
            }

            // split across 2 rows as evenly as possible (local hand only —
            // opponent hands take the early-return above).
            int topRowCount = Mathf.CeilToInt(cardCount * 0.5f);
            int bottomRowCount = cardCount - topRowCount;

            if (index < topRowCount)
            {
                row = 0;
                indexInRow = index;
                cardsInRow = topRowCount;
            }
            else
            {
                row = 1;
                indexInRow = index - topRowCount;
                cardsInRow = bottomRowCount;
            }
        }

        private float GetHandSpacing(RectTransform handRect, int cardsInThisRow)
        {
            bool opponent = IsOpponentHandRect(handRect);

            float cardW = opponent ? OpponentHandCardWidth : HandCardWidth;
            float maxSpacing = opponent ? OpponentHandMaxSpacing : HandMaxSpacing;
            float minSpacing = opponent ? OpponentHandMinSpacing : HandMinSpacing;

            if (handRect == null || cardsInThisRow <= 1)
                return maxSpacing;

            // With few cards, the panel almost always has room — never let
            // them overlap. (HandMinSpacing is negative so many-card hands
            // can fan in, but a 2-card hand should never hide one under
            // the other.) Opponent hands skip this floor because they're
            // expected to fan inward as the opponent draws — their min
            // spacing controls the floor.
            float floorSpacing = (!opponent && cardsInThisRow <= 2) ? 0f : minSpacing;

            float availableWidth = handRect.rect.width;

            // Cap the opponent strip width so the face-down cards stay compact
            // over the avatar instead of fanning across the whole panel. The
            // panel itself is intentionally wide for hit-testing / centering,
            // but the visible card strip should not match it.
            if (opponent && OpponentHandMaxStripWidth > 0f)
                availableWidth = Mathf.Min(availableWidth, OpponentHandMaxStripWidth);

            if (availableWidth <= 0f)
                return floorSpacing;

            float spacing = (availableWidth - (cardsInThisRow * cardW)) / Mathf.Max(1, cardsInThisRow - 1);

            // Opponent hands must ALWAYS stay inside their panel, no matter how
            // many cards they hold (e.g. after taking a pot). We allow unlimited
            // overlap by dropping the minimum-spacing floor and only capping the
            // maximum, so the strip shrinks to fit instead of spilling out of
            // the panel. The local player's hand keeps its fixed min spacing
            // (it can fan into two rows instead).
            if (opponent)
                return Mathf.Min(spacing, maxSpacing);

            return Mathf.Clamp(spacing, floorSpacing, maxSpacing);
        }

        private Vector2 GetHandSlotLocalPosition(RectTransform handRect, int cardCount, int index)
        {
            if (handRect == null || cardCount <= 0)
                return Vector2.zero;

            GetHandRowDataFor(handRect, cardCount, index, out int row, out int indexInRow, out int cardsInRow);

            float cardW = GetHandCardWidthFor(handRect);
            float spacing = GetHandSpacing(handRect, cardsInRow);
            float totalWidth = (cardsInRow * cardW) + ((cardsInRow - 1) * spacing);
            float startX = -totalWidth * 0.5f + (cardW * 0.5f);
            float x = startX + indexInRow * (cardW + spacing);

            // 1 row -> HandY
            // 2 rows -> HandTwoRowsCenterY (local-only; opponent always = 1 row)
            int rowsForThisHand = GetHandRowCountFor(handRect, cardCount);
            float y = (rowsForThisHand == 2) ? HandTwoRowsCenterY : HandY;

            if (rowsForThisHand == 2)
                y += (row == 0) ? (HandSecondRowYOffset * 0.5f) : (-HandSecondRowYOffset * 0.5f);

            return new Vector2(x, y);
        }

        private Vector3 GetHandSlotWorldPosition(RectTransform handRect, int cardCount, int index)
        {
            Vector2 local = GetHandSlotLocalPosition(handRect, cardCount, index);
            return handRect.TransformPoint(local);
        }









        public float HandTwoRowsCenterY = -40f;



        private void SetInputLocked(bool locked)
        {
            inputLocked = locked;
            RefreshInputInteractivity();
        }

        private void RefreshInputInteractivity()
        {
            bool baseAllowed =
                !inputLocked &&
                !professionalDeckRefillRunning &&
                !openingDealRunning &&
                GM != null &&
                GM.S != null &&
                !GM.S.RoundEnded;

            bool isLocalTurn =
                baseAllowed &&
                GM.S.CurrentPlayerIndex == 0;

            bool mustDraw =
                isLocalTurn &&
                GM.S.Phase == TurnPhase.MustDrawOrTakeDiscard;

            bool canMeldOrDiscard =
                isLocalTurn &&
                (
                    GM.S.Phase == TurnPhase.CanMeld ||
                    GM.S.Phase == TurnPhase.MustDiscardOrClose
                );

            bool hasDeck =
                GM.S.Deck != null &&
                GM.S.Deck.Count > 0;

            bool hasDiscard =
                GM.S.Discard != null &&
                GM.S.Discard.Cards != null &&
                GM.S.Discard.Cards.Count > 0;

            // IMPORTANT:
            // Explicitly re-enable draw deck button when server says this client must draw.
            Button drawDeckButton = GetDrawDeckButton();
            if (drawDeckButton != null)
            {
                bool wasInteractable = drawDeckButton.interactable;
                drawDeckButton.interactable = mustDraw && hasDeck;

                if (!wasInteractable && drawDeckButton.interactable)
                {
                    _lastDrawDeckEnableTime = Time.unscaledTime;
                    UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
                }
            }

            // Discard panel has two jobs:
            // 1. At start of turn: take discard pile.
            // 2. After draw/meld: discard selected card.
            if (DiscardPanelButton != null)
            {
                DiscardPanelButton.interactable =
                    (mustDraw && hasDiscard) ||
                    canMeldOrDiscard;
            }

            // In local-screen multiplayer, local player is always index 0.
            if (MeldsPanelButton1 != null)
                MeldsPanelButton1.interactable = canMeldOrDiscard;

            if (MeldsPanelButton2 != null)
                MeldsPanelButton2.interactable = false;

            // Also refresh every card button/raycast state.
            if (GM != null && GM.S != null)
            {
                foreach (var kv in cardViews)
                {
                    if (kv.Value == null)
                        continue;

                    var go = kv.Value;
                    var parent = go.transform.parent;

                    ApplyCardInteractivityForParent(go, parent);
                }
            }
        }

        [Header("Pot Card Size")]
        public float PotCardWidth = 70f;
        public float PotCardHeight = 100f;

        [Header("Pot Deal Stagger")]
        [Range(0.05f, 1f)] public float PotDealStartNormalized = 0.5f;
        // 0.5 = next card starts when previous reaches about halfway
        // 0.35 = next starts a bit before halfway

        private Vector2 GetPotTargetSize()
        {
            return new Vector2(PotCardWidth, PotCardHeight);
        }




        [Header("Draw Deck Button Card Size")]
        public float DrawDeckButtonWidth = 90f;
        public float DrawDeckButtonHeight = 130f;

        private Vector2 GetDrawDeckButtonTargetSize()
        {
            return new Vector2(DrawDeckButtonWidth, DrawDeckButtonHeight);
        }














































        private async UniTask AnimateGeneric(
      RectTransform rt,
      Vector3 endWorldPos,
      float duration,
      AnimationCurve curve,
      Vector2? startSize = null,
      Vector2? endSize = null,
      float zRotationDelta = 0f,
      Action<float> onProgress = null)
        {
            if (rt == null) return;

            KillTween(rt, false);
            int version = RegisterAnimationStart(rt);

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;
            Quaternion endRot = startRot * Quaternion.Euler(0f, 0f, zRotationDelta);

            Vector2 initialSize = startSize ?? GetCurrentCardSize(rt);
            Vector2 finalSize = endSize ?? GetCurrentCardSize(rt);

            if (initialSize.x <= 0.001f || initialSize.y <= 0.001f)
                initialSize = finalSize;

            float d = Mathf.Max(0.0001f, ScaledDuration(duration));
            float t = 0f;

            rt.sizeDelta = initialSize;
            rt.localScale = Vector3.one;

            // Establish top-of-layer render order ONCE before the loop. Doing it
            // every frame (as before) reordered canvas siblings each frame and
            // forced a uGUI canvas rebuild per in-flight card — the main stutter
            // source when several cards move at once.
            if (AnimationLayer != null)
            {
                BringAnimationLayerToFront();
                if (rt.parent == AnimationLayer)
                    rt.SetAsLastSibling();
            }

            try
            {
                while (t < d)
                {
                    if (!IsAnimationCurrent(rt, version)) return;
                    if (rt == null) return;

                    float p = t / d;
                    float e = (curve != null && curve.length > 0) ? curve.Evaluate(p) : p;

                    rt.position = Vector3.LerpUnclamped(startPos, endWorldPos, e);
                    rt.rotation = Quaternion.SlerpUnclamped(startRot, endRot, e);
                    rt.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, e);
                    rt.localScale = Vector3.one;

                    onProgress?.Invoke(e);

                    t += Time.unscaledDeltaTime;
                    await UniTask.Yield(PlayerLoopTiming.Update);
                }

                if (!IsAnimationCurrent(rt, version)) return;
                if (rt == null) return;

                if (AnimationLayer != null)
                {
                    BringAnimationLayerToFront();
                    if (rt.parent == AnimationLayer)
                        rt.SetAsLastSibling();
                }

                rt.position = endWorldPos;
                rt.rotation = endRot;
                rt.sizeDelta = finalSize;
                rt.localScale = Vector3.one;
            }
            finally
            {
                RegisterAnimationEnd(rt, version);
            }
        }

        private bool IsFourPlayerLayoutActive()
        {
            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.MultiplayerBridge.Instance != null)
            {
                return Game.Managers.MultiplayerBridge.ScreenIsTwoVsTwo;
            }

            return GM != null &&
                   GM.S != null &&
                   GM.S.Players != null &&
                   GM.S.Players.Count >= 4;
        }

        private Transform GetHandPanelForPlayer(int playerIndex)
        {
            if (playerIndex == 0)
                return HandPanelP1;

            bool fourPlayer = IsFourPlayerLayoutActive();

            if (fourPlayer)
            {
                if (playerIndex == 1)
                    return HandPanelP2;          // right opponent in 2v2

                if (playerIndex == 2)
                    return HandPanelP3Partner;   // top partner in 2v2

                if (playerIndex == 3)
                    return HandPanelP4Opponent;  // left opponent in 2v2

                return null;
            }

            // 1v1 opponent is TOP, never right.
            if (playerIndex == 1)
            {
                if (HandPanelP3Partner != null)
                    return HandPanelP3Partner;

                return HandPanelP2;
            }

            return null;
        }
        private void HideAllCardViewsForOpening()
        {
            foreach (var kv in cardViews)
            {
                GameObject go = kv.Value;
                if (go == null)
                    continue;

                go.SetActive(false);
            }
        }

        private RectTransform GetTossAnchorForPlayer(int playerIndex)
        {
            if (playerIndex == 0)
                return TossAnchorP1; // bottom local

            if (Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo)
            {
                if (playerIndex == 1)
                    return TossAnchorP2; // right opponent

                if (playerIndex == 2)
                    return TossAnchorP3Partner; // top partner

                if (playerIndex == 3)
                    return TossAnchorP4Opponent; // left opponent
            }

            // 1v1 opponent toss card should appear at top.
            if (playerIndex == 1)
            {
                if (TossAnchorP3Partner != null)
                    return TossAnchorP3Partner;

                return TossAnchorP2;
            }

            return null;
        }

        private bool ShouldShowHandFaceDown(int playerIndex)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            if (GM == null || GM.S == null || GM.S.Players == null)
                return true;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return true;

            string localId = Game.Managers.MultiplayerBridge.LocalPlayerId;

            if (string.IsNullOrEmpty(localId))
                return playerIndex != 0;

            var p = GM.S.Players[playerIndex];

            return p == null || p.ServerPlayerId != localId;
        }
        public CustomAnimationData TestData;


        /// <summary>
        /// Main method for animation
        /// </summary>
        /// <param name="rt"></param>
        /// <param name="endWorldPos"></param>
        /// <param name="endWorldRot"></param>
        /// <param name="duration"></param>
        /// <param name="curve"></param>
        /// <param name="startSize"></param>
        /// <param name="endSize"></param>
        /// <param name="animationType"></param>
        /// <param name="onProgress"></param>
        /// <returns></returns>

        private async UniTask AnimateGenericToRotation(
            RectTransform rt,
            Vector3 endWorldPos,
            Quaternion endWorldRot,
            float duration,
            AnimationCurve curve,
            Vector2? startSize = null,
            Vector2? endSize = null,
            CardAnimationType animationType = CardAnimationType.Default,
            Action<float> onProgress = null)
        {
            if (rt == null) return;

            // ─────────────────────────────────────────────
            // FETCH DATA
            // ─────────────────────────────────────────────
            BuracoCardAnimationData data = CardAnimator.Instance?.TestingData;

            if (animationType == CardAnimationType.TossReveal) data = CardAnimator.Instance.TestData_TossReveal;
            else if (animationType == CardAnimationType.DeckToHand) data = CardAnimator.Instance.TestData_DeckToHands;
            else if (animationType == CardAnimationType.DeckToPot) data = CardAnimator.Instance.TestData_DeckToPot;
            else if (animationType == CardAnimationType.DeckToDiscard) data = CardAnimator.Instance.TestData_DeckToDiscard;
            else if (animationType == CardAnimationType.DeckTransfer) data = CardAnimator.Instance.TestData_DeckTransfer;
            else if (animationType == CardAnimationType.HandReflow) data = CardAnimator.Instance.TestData_HandReflow;
            else if (animationType == CardAnimationType.HandToDiscard) data = CardAnimator.Instance.TestData_HandToDiscard;
            else if (animationType == CardAnimationType.DiscardToHand) data = CardAnimator.Instance.TestData_DiscardToHand;
            else if (animationType == CardAnimationType.DiscardReflow) data = CardAnimator.Instance.TestData_DiscardReflow;

            // Override duration and curve from data, but only when that data is
            // actually configured. An unconfigured reflow entry (MoveDuration 0,
            // empty curve) would otherwise collapse the tween to a single frame,
            // making cards snap instead of sliding to make space. Falling back to
            // the caller-supplied duration/curve keeps the reflow as smooth as the
            // incoming card it is making room for.
            if (data != null)
            {
                if (data.MoveDuration > 0f)
                    duration = data.MoveDuration;
                if (data.MovementCurve != null && data.MovementCurve.length > 0)
                    curve = data.MovementCurve;
            }

            // ─────────────────────────────────────────────
            // GRAB HIERARCHY
            // ─────────────────────────────────────────────
            RectTransform child1 = rt.childCount > 0 ? rt.GetChild(0) as RectTransform : null;
            RectTransform child2 = child1 != null && child1.childCount > 0 ? child1.GetChild(0) as RectTransform : null;
            RectTransform child3 = child2 != null && child2.childCount > 0 ? child2.GetChild(0) as RectTransform : null;
            RectTransform child4 = child3 != null && child3.childCount > 0 ? child3.GetChild(0) as RectTransform : null;

            // ─────────────────────────────────────────────
            // BASE SETUP
            // ─────────────────────────────────────────────
            KillTween(rt, false);
            int version = RegisterAnimationStart(rt);

            Vector3 startPos = rt.position;
            Quaternion startRot = rt.rotation;

            Vector2 initialSize = startSize ?? GetCurrentCardSize(rt);
            Vector2 finalSize = endSize ?? GetCurrentCardSize(rt);

            if (animationType == CardAnimationType.HandReflow)
                handReflowWorldTargets[rt] = endWorldPos;

            if (initialSize.x <= 0.001f || initialSize.y <= 0.001f)
                initialSize = finalSize;

            float d = Mathf.Max(0.0001f, ScaledDuration(duration));
            float t = 0f;

            rt.sizeDelta = initialSize;
            rt.localScale = Vector3.one;

            // ─────────────────────────────────────────────
            // CACHE ORIGINAL CHILD TRANSFORMS
            // ─────────────────────────────────────────────
            Vector3 originalScale = child1 != null ? child1.localScale : Vector3.one;
            Quaternion originalRot_child3 = child3 != null ? child3.localRotation : Quaternion.identity;
            Quaternion originalRot_child4 = child4 != null ? child4.localRotation : Quaternion.identity;

            // Reset children to clean state
            if (child1 != null) child1.localScale = originalScale;
            if (child2 != null) child2.anchoredPosition = Vector2.zero;
            if (child3 != null) child3.localRotation = originalRot_child3;
            if (child4 != null) child4.localRotation = originalRot_child4;

            // ─────────────────────────────────────────────
            // EFFECT STATE
            // ─────────────────────────────────────────────
            bool flipTriggered = false;
            bool shakeTriggered = false;
            bool scaleTriggered = false;
            bool hotRotTriggered = false;

            float flipStart = 0f;
            float shakeStart = 0f;
            float scaleStart = 0f;
            float hotRotStart = 0f;

            bool flipMidpointFired = false;

            // ─────────────────────────────────────────────
            // FORCE TRIGGER ZERO-PERCENT EFFECTS
            // ─────────────────────────────────────────────
            if (data != null && data.EnableHotRotation)
            {
                hotRotTriggered = true;
                hotRotStart = 0f;
            }

            // ─────────────────────────────────────────────
            // LOOP
            // ─────────────────────────────────────────────
            try
            {
                // ─────────────────────────────────────────────
                // PRE-TRIGGER effects that start at 0
                // ─────────────────────────────────────────────
                if (data != null)
                {
                    if (data.EnableFlip && data.FlipAtPercent <= 0f) { flipTriggered = true; flipStart = 0f; flipMidpointFired = false; }
                    if (data.EnableShake && data.ShakeAtPercent <= 0f) { shakeTriggered = true; shakeStart = 0f; }
                    if (data.EnableScale && data.ScaleAtPercent <= 0f) { scaleTriggered = true; scaleStart = 0f; }
                    if (data.EnableHotRotation && data.HotRotationAtPercent <= 0f) { hotRotTriggered = true; hotRotStart = 0f; }
                }

                // Establish top-of-layer render order ONCE before the loop (was
                // per-frame → canvas rebuild each frame per in-flight card).
                if (AnimationLayer != null)
                {
                    BringAnimationLayerToFront();
                    if (rt.parent == AnimationLayer)
                        rt.SetAsLastSibling();
                }

                // Debug.Log($"[HotRot] PRE-TRIGGER check — hotRotTriggered: {hotRotTriggered}, hotRotStart: {hotRotStart}");
                // Debug.Log($"[HotRot] d = {d}, duration = {duration}");
                while (t < d)
                {
                    float p = t / d;
                    //  Debug.Log($"[HotRot] t={t}, p={p}, hotRotTriggered={hotRotTriggered}, ht={Mathf.Clamp01((t - hotRotStart) / Mathf.Max(0.0001f, data.HotRotationDuration))}");
                    if (!IsAnimationCurrent(rt, version)) return;
                    if (rt == null) return;

                    float e = (curve != null && curve.length > 0) ? curve.Evaluate(p) : p;

                    //  Debug.Log($"[HotRot] t={t}, p={p}, hotRotTriggered={hotRotTriggered}, ht={Mathf.Clamp01((t - hotRotStart) / Mathf.Max(0.0001f, data.HotRotationDuration))}");

                    // ── BASE TRANSFORM ─────────────────────────────
                    rt.position = Vector3.LerpUnclamped(startPos, endWorldPos, e);
                    rt.rotation = Quaternion.SlerpUnclamped(startRot, endWorldRot, e);
                    rt.sizeDelta = Vector2.LerpUnclamped(initialSize, finalSize, e);

                    // ── TRIGGER CHECKS ─────────────────────────────
                    if (data != null)
                    {
                        if (!flipTriggered && data.EnableFlip && p >= data.FlipAtPercent)
                        {
                            flipTriggered = true;
                            flipStart = t;
                            flipMidpointFired = false;
                        }

                        if (!shakeTriggered && data.EnableShake && p >= data.ShakeAtPercent)
                        {
                            shakeTriggered = true;
                            shakeStart = t;
                        }

                        if (!scaleTriggered && data.EnableScale && p >= data.ScaleAtPercent)
                        {
                            scaleTriggered = true;
                            scaleStart = t;
                        }

                        if (data != null)
                        {
                            if (!flipTriggered && data.EnableFlip && p >= data.FlipAtPercent)
                            {
                                flipTriggered = true;
                                flipStart = t;
                                flipMidpointFired = false;
                            }

                            if (!shakeTriggered && data.EnableShake && p >= data.ShakeAtPercent)
                            {
                                shakeTriggered = true;
                                shakeStart = t;
                            }

                            if (!scaleTriggered && data.EnableScale && p >= data.ScaleAtPercent)
                            {
                                scaleTriggered = true;
                                scaleStart = t;
                            }

                            // hotRot no longer triggered here — handled above before loop
                        }
                    }

                    // ───────────────────────────────────────────────
                    // SHAKE — child2 anchoredPosition
                    // ───────────────────────────────────────────────
                    if (shakeTriggered && child2 != null && data != null)
                    {
                        float st = Mathf.Clamp01((t - shakeStart) / Mathf.Max(0.0001f, data.ShakeDuration));

                        if (st < 1f)
                        {
                            float damp = 1f - st;
                            float x = Mathf.Sin(st * data.ShakeFrequency) * data.ShakeAmplitude * damp;
                            float y = Mathf.Sin(st * data.ShakeFrequency * 1.3f) * data.ShakeAmplitude * damp;
                            child2.anchoredPosition = new Vector2(x, y);
                        }
                        else
                        {
                            child2.anchoredPosition = Vector2.Lerp(child2.anchoredPosition, Vector2.zero, 0.3f);

                            if (child2.anchoredPosition.magnitude < 0.1f)
                                child2.anchoredPosition = Vector2.zero;
                        }
                    }

                    // ───────────────────────────────────────────────
                    // SCALE — child1 localScale
                    // ───────────────────────────────────────────────
                    if (scaleTriggered && child1 != null && data != null)
                    {
                        float st = Mathf.Clamp01((t - scaleStart) / Mathf.Max(0.0001f, data.ScaleDuration));

                        if (st < 1f)
                        {
                            if (st < 0.5f)
                            {
                                float up = st / 0.5f;
                                float eased = data.ScaleCurve.Evaluate(up);
                                child1.localScale = Vector3.LerpUnclamped(originalScale, data.ScalePeak, eased);
                            }
                            else
                            {
                                float down = (st - 0.5f) / 0.5f;
                                float eased = 1f - data.ScaleCurve.Evaluate(1f - down);
                                child1.localScale = Vector3.LerpUnclamped(data.ScalePeak, originalScale, eased);
                            }
                        }
                        else
                        {
                            child1.localScale = originalScale;
                        }
                    }

                    // ───────────────────────────────────────────────
                    // FLIP — child1 scaleX collapse/expand
                    // ───────────────────────────────────────────────
                    if (flipTriggered && child1 != null && data != null)
                    {
                        AnimationCurve flipCurve = CardAnimator.Instance != null
                            ? CardAnimator.Instance.CardFlippingCurve
                            : AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

                        float ft = Mathf.Clamp01((t - flipStart) / Mathf.Max(0.0001f, data.FlipDuration));

                        if (ft < 0.5f)
                        {
                            float t01 = ft / 0.5f;
                            float eased = flipCurve.Evaluate(t01);
                            float v = Mathf.Lerp(1f, 0f, eased);
                            child1.localScale = new Vector3(v, child1.localScale.y, 1f);
                        }
                        else
                        {
                            float t01 = (ft - 0.5f) / 0.5f;
                            float eased = 1f - flipCurve.Evaluate(1f - t01);
                            float v = Mathf.Lerp(0f, 1f, eased);

                            if (!flipMidpointFired && child1.localScale.x <= 0.05f)
                            {
                                flipMidpointFired = true;
                                // swap sprite here:
                                // child1.GetComponentInChildren<Image>().sprite = faceSprite;
                            }

                            child1.localScale = new Vector3(v, child1.localScale.y, 1f);
                        }

                        if (ft >= 1f)
                            child1.localScale = new Vector3(1f, child1.localScale.y, 1f);
                    }

                    // ───────────────────────────────────────────────
                    // HOT ROTATION — child4 localRotation
                    // ───────────────────────────────────────────────
                    if (hotRotTriggered && child4 != null && data != null)
                    {
                        float ht = Mathf.Clamp01((t - hotRotStart) / Mathf.Max(0.0001f, data.HotRotationDuration));

                        if (ht < 1f)
                        {
                            float curveVal = (data.HotRotationCurve != null && data.HotRotationCurve.length > 0)
                                ? data.HotRotationCurve.Evaluate(ht)
                                : 1f;

                            float degreesThisFrame = data.HotRotationSpeed * data.HotRotationDamping * curveVal * Time.unscaledDeltaTime;
                            child4.localRotation *= Quaternion.AngleAxis(degreesThisFrame, data.HotRotationAxis.normalized);
                        }
                        else
                        {
                            // keep spinning until we are close to the original rotation
                            // instead of snapping, complete the nearest full rotation back to original
                            float angleDiff = Quaternion.Angle(child4.localRotation, originalRot_child4);

                            if (angleDiff > 0.5f)
                            {
                                // continue spinning at same speed but decelerating to original
                                float degreesThisFrame = data.HotRotationSpeed * data.HotRotationDamping * Time.unscaledDeltaTime;
                                child4.localRotation = Quaternion.RotateTowards(
                                    child4.localRotation,
                                    originalRot_child4,
                                    degreesThisFrame
                                );
                            }
                            else
                            {
                                child4.localRotation = originalRot_child4;
                            }
                        }
                    }

                    onProgress?.Invoke(e);

                    t += Time.unscaledDeltaTime;
                    await UniTask.Yield(PlayerLoopTiming.Update);
                }

                // ─────────────────────────────────────────────
                // FINAL SNAP
                // ─────────────────────────────────────────────
                if (!IsAnimationCurrent(rt, version)) return;
                if (rt == null) return;

                if (AnimationLayer != null)
                {
                    BringAnimationLayerToFront();
                    if (rt.parent == AnimationLayer)
                        rt.SetAsLastSibling();
                }

                rt.position = endWorldPos;
                rt.rotation = endWorldRot;
                rt.sizeDelta = finalSize;
                rt.localScale = Vector3.one;

                // Restore all children cleanly
                if (child1 != null) child1.localScale = originalScale;
                if (child2 != null) child2.anchoredPosition = Vector2.zero;
                if (child3 != null) child3.localRotation = originalRot_child3;
                if (child4 != null) child4.localRotation = originalRot_child4;
            }
            finally
            {
                RegisterAnimationEnd(rt, version);
            }
        }




        private bool allowHandSelectionWhileAnimating = false;



        private bool CanSelectHandCard(int ownerPlayerIndex, Card card)
        {
            if (GM == null || GM.S == null || card == null) return false;
            if (professionalDeckRefillRunning) return false;
            if (openingDealRunning) return false;
            if (GM.S.RoundEnded) return false;

            // In multiplayer the local player's own hand (screen index 0) stays
            // selectable / arrangeable regardless of whose turn it is — actually
            // COMMITTING a move out of turn is still blocked separately
            // (CanAttemptMultiplayerMeldAction, plus the draw / take-discard gates).
            // Offline / AI keeps the strict turn-owner gate.
            bool localMpHand = Game.Managers.GameModeManager.IsMultiplayer && ownerPlayerIndex == 0;
            if (!localMpHand && GM.S.CurrentPlayerIndex != ownerPlayerIndex) return false;

            if (ownerPlayerIndex < 0 || ownerPlayerIndex >= GM.S.Players.Count) return false;

            var hand = GM.S.Players[ownerPlayerIndex]?.Hand;
            return hand != null && hand.Contains(card);
        }











































        private readonly Dictionary<Card, int> cardMotionVersion = new Dictionary<Card, int>();
        private int nextCardMotionVersion = 1;

        private enum CardVisualDestination
        {
            None,
            Hidden,
            HandP1,
            HandP2,
            Discard,
            MeldP1,
            MeldP2
        }

        private bool TryFindCardOwnerInMeld(Card card, out int ownerPlayerIndex, out int meldIndex, out int cardIndex)
        {
            ownerPlayerIndex = -1;
            meldIndex = -1;
            cardIndex = -1;

            if (card == null || GM == null || GM.S == null || GM.S.Players == null)
                return false;

            for (int p = 0; p < GM.S.Players.Count; p++)
            {
                var player = GM.S.Players[p];
                if (player == null || player.Melds == null) continue;

                for (int m = 0; m < player.Melds.Count; m++)
                {
                    var meld = player.Melds[m];
                    if (meld == null || meld.Cards == null) continue;

                    var displayCards = GetDisplayCardsForMeld(meld);
                    for (int i = 0; i < displayCards.Count; i++)
                    {
                        if (displayCards[i] == card)
                        {
                            ownerPlayerIndex = p;
                            meldIndex = m;
                            cardIndex = i;
                            return true;
                        }
                    }
                }
            }

            return false;
        }
        private int BeginCardMotion(Card card)
        {
            if (card == null) return -1;

            int version = nextCardMotionVersion++;
            cardMotionVersion[card] = version;

            // old discard coroutine must die too
            StopDiscardFlight(card);

            return version;
        }

        private bool IsCardMotionCurrent(Card card, int version)
        {
            if (card == null) return false;
            return cardMotionVersion.TryGetValue(card, out var current) && current == version;
        }

        private void InvalidateCardMotion(Card card)
        {
            if (card == null) return;

            cardMotionVersion[card] = nextCardMotionVersion++;
            StopDiscardFlight(card);
        }

        private CardVisualDestination GetLiveDestination(Card card)
        {
            if (card == null || GM == null || GM.S == null)
                return CardVisualDestination.Hidden;

            // Multiplayer: local discard is optimistic — server hasn't moved the card
            // out of the hand yet, but the player committed it. Honor that intent so
            // the card flies straight to the discard pile instead of via the hand's
            // rightmost slot.
            if (cardsMovingToDiscard.Contains(card) || cardsForcedToDiscardAnimation.Contains(card))
                return CardVisualDestination.Discard;

            if (GM.S.Discard != null && GM.S.Discard.Cards != null && GM.S.Discard.Cards.Contains(card))
                return CardVisualDestination.Discard;

            if (GM.S.Players != null)
            {
                if (GM.S.Players.Count > 0 && GM.S.Players[0]?.Hand != null && GM.S.Players[0].Hand.Contains(card))
                    return CardVisualDestination.HandP1;

                if (GM.S.Players.Count > 1 && GM.S.Players[1]?.Hand != null && GM.S.Players[1].Hand.Contains(card))
                    return CardVisualDestination.HandP2;
            }

            if (TryFindCardOwnerInMeld(card, out int meldPlayer, out _, out _))
                return meldPlayer == 0 ? CardVisualDestination.MeldP1 : CardVisualDestination.MeldP2;

            return CardVisualDestination.Hidden;
        }

        private int GetDiscardIndex(Card card)
        {
            if (card == null || GM == null || GM.S == null || GM.S.Discard == null || GM.S.Discard.Cards == null)
                return 0;

            for (int i = 0; i < GM.S.Discard.Cards.Count; i++)
            {
                if (GM.S.Discard.Cards[i] == card)
                    return i;
            }

            // Card not in the pile yet (e.g. multiplayer optimistic discard before
            // the server response). Target the NEXT slot, not the current top —
            // otherwise the new card lands on top of the existing top card.
            return GM.S.Discard.Cards.Count;
        }

        private int GetHandIndex(int playerIndex, Card card)
        {
            if (card == null || GM == null || GM.S == null) return 0;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return 0;

            var hand = GM.S.Players[playerIndex]?.Hand;
            if (hand == null || hand.Count == 0) return 0;

            for (int i = 0; i < hand.Count; i++)
            {
                if (hand[i] == card)
                    return i;
            }

            return Mathf.Max(0, hand.Count - 1);
        }




        private void RequestCardVisualReconcile(Card card)
        {
            if (card == null) return;

            var go = GetOrCreateCardGO(card);
            if (go == null) return;

            ReconcileCardVisualAsync(go, card).Forget();
        }

        private async UniTask ReconcileCardVisualAsync(GameObject cardGO, Card card)
        {
            if (cardGO == null || card == null || AnimationLayer == null)
                return;

            int version = BeginCardMotion(card);

            while (true)
            {
                if (!IsCardMotionCurrent(card, version))
                    return;

                var destination = GetLiveDestination(card);

                switch (destination)
                {
                    case CardVisualDestination.HandP1:
                        await MoveCardToHandState(cardGO, card, 0, version);
                        break;

                    case CardVisualDestination.HandP2:
                        await MoveCardToHandState(cardGO, card, 1, version);
                        break;

                    case CardVisualDestination.Discard:
                        await MoveCardToDiscardState(cardGO, card, version);
                        break;

                    case CardVisualDestination.MeldP1:
                    case CardVisualDestination.MeldP2:
                        await MoveCardToMeldState(cardGO, card, version);
                        break;

                    default:
                        MoveCardToHiddenState(cardGO, card, version);
                        return;
                }

                if (!IsCardMotionCurrent(card, version))
                    return;

                // if destination is now stable, stop
                var liveAfter = GetLiveDestination(card);
                if (liveAfter == destination)
                    return;

                // otherwise loop and continue from CURRENT visual position
            }
        }

        private async UniTask MoveCardToMeldState(GameObject cardGO, Card card, int version)
        {
            if (cardGO == null || card == null) return;
            if (!IsCardMotionCurrent(card, version)) return;

            // Belt-and-suspenders: GetLiveDestination already routes cards
            // with active discard intent to MoveCardToDiscardState, but if
            // the discard flags get set in between (e.g. a Refresh races a
            // discard click) we don't want this path to reparent the card
            // into the meld row and animate it there — the user perceives
            // that as a "card flashes in the run" glitch.
            if (cardsMovingToDiscard.Contains(card) ||
                cardsForcedToDiscardAnimation.Contains(card))
                return;

            if (!TryFindCardOwnerInMeld(card, out int playerIndex, out int meldIndex, out int cardIndex))
                return;

            // Use the same panel resolver everything else uses so LocalMeldsPanel
            // / OpponentMeldsPanel work alongside the legacy MeldsPanelP1/P2.
            Transform meldPanel = GetMeldPanelForPlayer(playerIndex);
            if (meldPanel == null) return;

            var rowGO = GetOrCreateMeldRow(playerIndex, meldIndex, meldPanel);
            if (rowGO == null) return;

            var row = rowGO.transform;
            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            var meld = GM.S.Players[playerIndex].Melds[meldIndex];
            var finalMeldCards = GetDisplayCardsForMeld(meld);
            int totalCards = finalMeldCards.Count;

            cardIndex = finalMeldCards.IndexOf(card);
            if (cardIndex < 0) return;

            cardGO.SetActive(true);
            SetCardAsFront(cardGO, card);

            KillTween(rt, false);
            DisableCardTopRender(cardGO);
            SetHandDragEnabled(cardGO, false);

            GetResolvedMeldMetrics(row, totalCards, out float cardWidth, out float cardHeight, out float overlap);
            bool horizontal = ShouldRotateMeldCardHorizontal(meld, cardIndex, totalCards);
            Vector2 finalPos = GetMeldCardAnchoredPosition(
                meld,
                cardIndex,
                horizontal,
                overlap,
                cardWidth,
                cardHeight
            );
            Quaternion finalRot = horizontal ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;

            Vector2 currentSize = GetCurrentCardSize(rt);
            if (currentSize.x <= 0.001f || currentSize.y <= 0.001f)
                currentSize = GetHandTargetSize();

            SetRectTransformWithoutVisualJump(
                rt,
                row as RectTransform,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                currentSize
            );

            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(cardIndex + 1);

            await AnimateRectTransformLocal(
                rt,
                finalPos,
                finalRot,
                new Vector2(cardWidth, cardHeight),
                HandToMeldCurveData.DesiredDuration,
                HandToMeldCurveData.Curve
            );

            if (!IsCardMotionCurrent(card, version) || rt == null)
                return;

            if (!TryFindCardOwnerInMeld(card, out int p2, out int m2, out int i2))
                return;

            if (p2 != playerIndex || m2 != meldIndex)
                return;

            DisableCardTopRender(cardGO);
            SetHandDragEnabled(cardGO, false);

            rt.SetParent(row, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = GetMeldCardAnchoredPosition(
                GM.S.Players[playerIndex].Melds[meldIndex],
                i2,
                ShouldRotateMeldCardHorizontal(GM.S.Players[playerIndex].Melds[meldIndex], i2, totalCards),
                overlap,
                cardWidth,
                cardHeight
            );
            rt.sizeDelta = new Vector2(cardWidth, cardHeight);
            rt.localRotation = ShouldRotateMeldCardHorizontal(GM.S.Players[playerIndex].Melds[meldIndex], i2, totalCards)
                ? Quaternion.Euler(0f, 0f, 90f)
                : Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(i2 + 1);

            ApplyCardInteractivityForParent(cardGO, row);
        }

        private async UniTask MoveCardToHandState(GameObject cardGO, Card card, int playerIndex, int version)
        {
            if (cardGO == null || card == null) return;
            if (!IsCardMotionCurrent(card, version)) return;

            Transform handPanel = GetHandPanelForPlayer(playerIndex);
            var handRect = handPanel as RectTransform;
            var rt = cardGO.GetComponent<RectTransform>();

            if (handRect == null || rt == null) return;

            cardGO.SetActive(true);
            SetCardAsFront(cardGO, card);

            KillTween(rt, false);

            Vector3 startWorldPos = rt.position;
            Quaternion startWorldRot = rt.rotation;
            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetDiscardTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.position = startWorldPos;
            rt.rotation = startWorldRot;
            rt.sizeDelta = startSize;
            rt.localScale = Vector3.one;
            rt.SetAsLastSibling();

            var liveHand = GM.S.Players[playerIndex].Hand;
            var liveUiOrder = GetOrCreateUIHandOrder(playerIndex, liveHand);

            int handCount = liveUiOrder.Count;
            int handIndex = liveUiOrder.IndexOf(card);
            if (handIndex < 0) handIndex = Mathf.Max(0, handCount - 1);

            Vector2 endSize = GetHandTargetSize();
            Vector3 endWorldPos = GetHandTargetWorldPositionForCurrentPivot(
                rt,
                handRect,
                handCount,
                handIndex,
                endSize
            );

            // Slide the existing hand cards into the larger layout WHILE the picked
            // card flies in, so the hand opens up a slot as the card moves rather
            // than snapping over once it lands. The incoming card is excluded.
            AnimateHandToCurrentOrder(
                handPanel,
                playerIndex,
                GM.S.Players[playerIndex].Hand.ToList(),
                CardMoveDuration,
                card
            );

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                GetHandTargetWorldRotation(playerIndex, handRect),
                CardMoveDuration,
                DefaultMoveCurve,
                startSize,
                endSize,
                CardAnimationType.DiscardToHand
            );

            if (!IsCardMotionCurrent(card, version) || rt == null)
                return;

            if (GetLiveDestination(card) != (playerIndex == 0 ? CardVisualDestination.HandP1 : CardVisualDestination.HandP2))
                return;

            liveHand = GM.S.Players[playerIndex].Hand;
            liveUiOrder = GetOrCreateUIHandOrder(playerIndex, liveHand);

            handCount = liveUiOrder.Count;
            handIndex = liveUiOrder.IndexOf(card);
            if (handIndex < 0) handIndex = Mathf.Max(0, handCount - 1);

            rt.SetParent(handRect, false);
            SetupCardRectForHand(rt);
            rt.anchoredPosition = GetHandSlotLocalPosition(handRect, handCount, handIndex);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            rt.SetSiblingIndex(handIndex);

            cardsMovingToDiscard.Remove(card);
            cardsForcedToDiscardAnimation.Remove(card);
            cardsTakenWhileMovingToDiscard.Remove(card);

            UpdateCardVisual(cardGO, card, GM.S.CurrentPlayerIndex == playerIndex);
            ApplyCardInteractivityForParent(cardGO, handPanel);
        }



        private async UniTask MoveCardToDiscardState(GameObject cardGO, Card card, int version)
        {
            if (cardGO == null || card == null || DiscardPanel == null) return;
            if (!IsCardMotionCurrent(card, version)) return;

            var rt = cardGO.GetComponent<RectTransform>();
            var discardRect = DiscardPanel as RectTransform;
            if (rt == null || discardRect == null) return;

            cardGO.SetActive(true);
            SetCardAsFront(cardGO, card);

            KillTween(rt, false);

            Vector3 startWorldPos = rt.position;
            Quaternion startWorldRot = rt.rotation;
            Vector2 startSize = GetCurrentCardSize(rt);
            if (startSize.x <= 0.001f || startSize.y <= 0.001f)
                startSize = GetHandTargetSize();

            rt.SetParent(AnimationLayer, true);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.position = startWorldPos;
            rt.rotation = startWorldRot;
            rt.sizeDelta = startSize;
            rt.localScale = Vector3.one;
            rt.SetAsLastSibling();

            Vector2 endSize = GetDiscardTargetSize();

            // MoveCardToDiscardState runs from the LIVE/current local state,
            // so do not use finalDiscardIndex here.
            int discardIndex = GetDiscardIndex(card);

            if (discardIndex < 0 && GM != null && GM.S != null && GM.S.Discard != null)
                discardIndex = Mathf.Max(0, GM.S.Discard.Cards.Count - 1);

            if (discardIndex < 0)
                discardIndex = 0;

            int finalDiscardCount =
                GM != null &&
                GM.S != null &&
                GM.S.Discard != null &&
                GM.S.Discard.Cards != null
                    ? GM.S.Discard.Cards.Count
                    : Mathf.Max(1, discardIndex + 1);

            finalDiscardCount = Mathf.Max(1, finalDiscardCount);

            Vector3 endWorldPos = GetExactDiscardTargetWorldPosition(
                discardRect,
                discardIndex,
                finalDiscardCount
            );

            Quaternion endWorldRot = discardRect.rotation;

            AnimateDiscardPileReflowForIncomingCard(
                finalDiscardCount,
                discardIndex,
                DiscardReflowDuration,
                rt
            );

            await AnimateGenericToRotation(
                rt,
                endWorldPos,
                endWorldRot,
                DiscardCurveData.DesiredDuration,
                DiscardCurveData.Curve,
                startSize,
                endSize,
                CardAnimationType.HandToDiscard
            );

            if (!IsCardMotionCurrent(card, version) || rt == null)
                return;

            if (GetLiveDestination(card) != CardVisualDestination.Discard)
                return;

            discardIndex = GetDiscardIndex(card);

            PlaceCardInDiscardWithoutPop(rt, discardIndex);
            ApplyCardInteractivityForParent(cardGO, DiscardPanel);

            cardsMovingToDiscard.Remove(card);
            cardsForcedToDiscardAnimation.Remove(card);
            cardsTakenWhileMovingToDiscard.Remove(card);
        }
        private void MoveCardToHiddenState(GameObject cardGO, Card card, int version)
        {
            if (cardGO == null || card == null) return;
            if (!IsCardMotionCurrent(card, version)) return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt == null) return;

            KillTween(rt, false);

            Transform parkParent = HiddenCardPool != null ? HiddenCardPool : AnimationLayer;
            rt.SetParent(parkParent, false);
            rt.localScale = Vector3.one;
            cardGO.SetActive(false);

            cardsMovingToDiscard.Remove(card);
            cardsForcedToDiscardAnimation.Remove(card);
            cardsTakenWhileMovingToDiscard.Remove(card);
        }































































        [Header("Hand Drag")]
        public float DragLiftScale = 1.12f;
        public int DragSortingOrder = 7000;
        public float DragReorderDuration = 0.12f;
        public float DragSnapDuration = 0.16f;

        private Card draggingHandCard = null;
        private int draggingHandPlayerIndex = -1;
        private RectTransform draggingHandRT = null;
        private Transform draggingOriginalParent = null;
        private int draggingLastPreviewIndex = -1;




        public bool CanStartHandDrag(Card card, out int ownerPlayerIndex)
        {
            ownerPlayerIndex = -1;

            if (card == null || GM == null || GM.S == null)
                return false;

            if (professionalDeckRefillRunning || openingDealRunning || suppressRefresh)
                return false;

            if (GM.S.RoundEnded)
                return false;

            if (!TryFindCardOwnerInHand(card, out ownerPlayerIndex))
                return false;

            // In multiplayer the local player's own hand (index 0) can be reordered by
            // drag regardless of whose turn it is — CommitHandDragOrder only reorders the
            // LOCAL UI hand order and never sends a server move, so it is purely cosmetic
            // arranging. Offline / AI keeps the strict input-lock + turn gate.
            bool localMpHand = Game.Managers.GameModeManager.IsMultiplayer && ownerPlayerIndex == 0;
            if (!localMpHand)
            {
                if (inputLocked)
                    return false;

                if (ownerPlayerIndex != GM.S.CurrentPlayerIndex)
                    return false;
            }

            if (cardsMovingToDiscard.Contains(card) || cardsForcedToDiscardAnimation.Contains(card))
                return false;

            return true;
        }

        public void BeginHandDrag(Card card, GameObject cardGO, int ownerPlayerIndex)
        {
            if (card == null || cardGO == null || AnimationLayer == null || GM == null || GM.S == null)
                return;

            draggingHandCard = card;
            draggingHandPlayerIndex = ownerPlayerIndex;
            draggingHandRT = cardGO.GetComponent<RectTransform>();
            draggingOriginalParent = draggingHandRT != null ? draggingHandRT.parent : null;

            draggingCardsGroup.Clear();
            draggingCardOffsetX.Clear();
            draggingGroupObjects.Clear();

            var hand = GM.S.Players[ownerPlayerIndex].Hand;
            var uiOrder = GetOrCreateUIHandOrder(ownerPlayerIndex, hand);
            draggingCardsGroup.AddRange(GetDraggedCardsGroup(card, ownerPlayerIndex));

            int leaderIndex = uiOrder.IndexOf(card);
            if (leaderIndex < 0)
                leaderIndex = 0;

            Vector2 handSize = GetHandTargetSize();

            foreach (var draggedCard in draggingCardsGroup)
            {
                GameObject go = GetOrCreateCardGO(draggedCard);
                if (go == null) continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                KillTween(rt, false);

                Vector3 worldPos = rt.position;
                Quaternion worldRot = rt.rotation;

                SetRectTransformWithoutVisualJump(
                    rt,
                    AnimationLayer,
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    handSize
                );

                rt.position = worldPos;
                rt.rotation = worldRot;
                rt.localScale = Vector3.one;

                EnableCardTopRender(go, DragSortingOrder);

                if (draggedCard == card)
                {
                    rt.localScale = Vector3.one * DragLiftScale;
                    rt.SetAsLastSibling();
                    draggingHandRT = rt;
                }
                else
                {
                    rt.localScale = Vector3.one * (DragLiftScale * 0.98f);
                }

                draggingGroupObjects[draggedCard] = go;

                int index = uiOrder.IndexOf(draggedCard);
                float offset = (index - leaderIndex) * 1f;
                draggingCardOffsetX[draggedCard] = offset;
            }

            draggingLastPreviewIndex = leaderIndex;
        }
        public void UpdateDraggedGroupVisuals(Card leaderCard, RectTransform leaderRT)
        {
            if (leaderCard == null || leaderRT == null)
                return;

            foreach (var draggedCard in draggingCardsGroup)
            {
                if (draggedCard == null || draggedCard == leaderCard)
                    continue;

                if (!draggingGroupObjects.TryGetValue(draggedCard, out var go) || go == null)
                    continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt == null)
                    continue;

                float offsetX = 0f;
                draggingCardOffsetX.TryGetValue(draggedCard, out offsetX);

                Vector2 targetPos = leaderRT.anchoredPosition + new Vector2(offsetX, 0f);

                rt.anchoredPosition = Vector2.Lerp(
                    rt.anchoredPosition,
                    targetPos,
                    1f - Mathf.Exp(-18f * Time.unscaledDeltaTime)
                );

                rt.localRotation = Quaternion.Lerp(
                    rt.localRotation,
                    leaderRT.localRotation,
                    1f - Mathf.Exp(-14f * Time.unscaledDeltaTime)
                );

                rt.localScale = Vector3.Lerp(
                    rt.localScale,
                    Vector3.one * (DragLiftScale * 0.98f),
                    1f - Mathf.Exp(-14f * Time.unscaledDeltaTime)
                );
            }
        }
        public void UpdateHandDrag(Card card, RectTransform draggedRT, PointerEventData eventData)
        {
            if (draggedRT == null || card == null || GM == null || GM.S == null)
                return;

            int previewIndex = GetHandInsertIndexFromWorld(card, draggedRT.position, draggingHandPlayerIndex);
            if (previewIndex != draggingLastPreviewIndex)
            {
                PreviewHandDragOrder(draggingHandPlayerIndex, draggingCardsGroup, previewIndex);
                draggingLastPreviewIndex = previewIndex;
            }
        }

        public void EndHandDrag(Card card, GameObject cardGO, int ownerPlayerIndex)
        {
            if (card == null || cardGO == null || GM == null || GM.S == null)
                return;

            Transform handPanel = ownerPlayerIndex == 0 ? HandPanelP1 : HandPanelP2;
            if (handPanel == null)
                return;

            var liveHand = GM.S.Players[ownerPlayerIndex].Hand;
            var liveOrder = GetOrCreateUIHandOrder(ownerPlayerIndex, liveHand);

            CommitHandDragOrder(ownerPlayerIndex, draggingCardsGroup, draggingLastPreviewIndex);

            // Restore only leader
            RestoreDroppedHandCardState(cardGO, handPanel, card, ownerPlayerIndex);

            int finalLeaderIndex = liveOrder.IndexOf(card);
            if (finalLeaderIndex < 0)
                finalLeaderIndex = 0;

            AnimateCardToHandSlot(
                cardGO,
                handPanel,
                finalLeaderIndex,
                liveOrder.Count,
                DragSnapDuration
            ).Forget();

            // Followers: just clean drag visuals, do not parent them to hand here
            foreach (var draggedCard in draggingCardsGroup)
            {
                if (draggedCard == null || draggedCard == card)
                    continue;

                if (!draggingGroupObjects.TryGetValue(draggedCard, out var go) || go == null)
                    continue;

                ReleaseDraggedFollowerAfterGroupDrop(go, draggedCard);
            }

            // Reflow only non-dragged cards
            var excluded = new HashSet<Card>(draggingCardsGroup);

            AnimateHandToCurrentOrderExcluding(
                handPanel,
                ownerPlayerIndex,
                liveHand,
                excluded,
                DragSnapDuration
            );

            RequestDeferredRefresh(0.02f);

            draggingCardsGroup.Clear();
            draggingCardOffsetX.Clear();
            draggingGroupObjects.Clear();

            draggingHandCard = null;
            draggingHandPlayerIndex = -1;
            draggingHandRT = null;
            draggingOriginalParent = null;
            draggingLastPreviewIndex = -1;
        }
        private void CacheOpeningDealDeckPose()
        {
            if (_dealDeckPoseCached)
                return;

            if (DealDeckImage == null)
                return;

            var rt = DealDeckImage.GetComponent<RectTransform>();
            if (rt == null)
                return;

            _dealDeckOriginalParent = rt.parent;
            _dealDeckOriginalAnchorMin = rt.anchorMin;
            _dealDeckOriginalAnchorMax = rt.anchorMax;
            _dealDeckOriginalPivot = rt.pivot;
            _dealDeckOriginalAnchoredPos = rt.anchoredPosition;
            _dealDeckOriginalSize = rt.sizeDelta;
            _dealDeckOriginalLocalRot = rt.localRotation;
            _dealDeckOriginalLocalScale = rt.localScale;

            _dealDeckPoseCached = true;
        }

        private void ResetOpeningDealDeckPose()
        {
            if (DealDeckImage == null)
                return;

            var rt = DealDeckImage.GetComponent<RectTransform>();
            if (rt == null)
                return;

            // PREFERRED: explicit middle anchor from Inspector.
            // This is what we want for both single-player and multiplayer.
            if (OpeningDealDeckMiddleAnchor != null)
            {
                rt.SetParent(OpeningDealDeckMiddleAnchor.parent, false);

                rt.anchorMin = OpeningDealDeckMiddleAnchor.anchorMin;
                rt.anchorMax = OpeningDealDeckMiddleAnchor.anchorMax;
                rt.pivot = OpeningDealDeckMiddleAnchor.pivot;
                rt.anchoredPosition = OpeningDealDeckMiddleAnchor.anchoredPosition;
                rt.sizeDelta = OpeningDealDeckMiddleAnchor.sizeDelta;
                rt.localRotation = OpeningDealDeckMiddleAnchor.localRotation;
                rt.localScale = OpeningDealDeckMiddleAnchor.localScale;

                Debug.Log(
                    $"[UI] DealDeckImage moved to MIDDLE anchor at world={rt.position}"
                );
                return;
            }

            // Fallback: restore original cached scene pose.
            CacheOpeningDealDeckPose();

            if (!_dealDeckPoseCached)
            {
                Debug.LogWarning(
                    "[UI] Cannot center deal deck — OpeningDealDeckMiddleAnchor not assigned " +
                    "AND no cached pose. Assign OpeningDealDeckMiddleAnchor in the Inspector."
                );
                return;
            }

            rt.SetParent(_dealDeckOriginalParent, false);
            rt.anchorMin = _dealDeckOriginalAnchorMin;
            rt.anchorMax = _dealDeckOriginalAnchorMax;
            rt.pivot = _dealDeckOriginalPivot;
            rt.anchoredPosition = _dealDeckOriginalAnchoredPos;
            rt.sizeDelta = _dealDeckOriginalSize;
            rt.localRotation = _dealDeckOriginalLocalRot;
            rt.localScale = _dealDeckOriginalLocalScale;
        }
        private void ReleaseDraggedFollowerAfterGroupDrop(GameObject cardGO, Card card)
        {
            if (cardGO == null)
                return;

            var rt = cardGO.GetComponent<RectTransform>();
            if (rt != null)
            {
                KillTween(rt, false);
                rt.localRotation = Quaternion.identity;
                rt.localScale = Vector3.one;
            }

            DisableCardTopRender(cardGO);

            var cv = cardGO.GetComponent<CardView>();
            if (cv != null && card != null)
            {
                SetCardAsFront(cardGO, card);
                cv.SetSelected(selected.Contains(card));
                cv.SetTurnHalo(true);
                cv.SetDebugText(selected.Contains(card) ? "[*] " + card.ToString() : card.ToString());
            }
        }
        public bool AnimateMultiplayerConfirmedMeld(
    List<Card> movedCards,
    int playerIndex,
    int meldIndex)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            if (movedCards == null || movedCards.Count == 0)
                return false;

            if (GM == null || GM.S == null || GM.S.Players == null)
                return false;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return false;

            if (meldIndex < 0 || meldIndex >= GM.S.Players[playerIndex].Melds.Count)
                return false;

            Transform meldPanel = GetMeldPanelForPlayer(playerIndex);
            Transform sourceHand = GetHandPanelForPlayer(playerIndex);

            if (meldPanel == null || sourceHand == null)
                return false;

            var meld = GM.S.Players[playerIndex].Melds[meldIndex];
            var finalMeldCards = GetDisplayCardsForMeld(meld);

            if (finalMeldCards == null || finalMeldCards.Count == 0)
                return false;

            var rowGO = GetOrCreateMeldRow(playerIndex, meldIndex, meldPanel);

            if (rowGO == null)
                return false;

#if UNITY_EDITOR
            Debug.Log(
                $"[UI] AnimateMultiplayerConfirmedMeld player={playerIndex} " +
                $"meld={meldIndex} moved=[{string.Join(",", movedCards.Select(c => c.ToString()))}]"
            );
#endif

            suppressRefresh = true;
            refreshPending = false;

            selected.Clear();
            selectedMeldIndex = -1;

            if (SelectedMeldText != null)
                SelectedMeldText.text = "Selected Meld: none";

            ApplyTemporaryMeldSorting(finalMeldCards);
            ApplyFinalMeldSiblingOrder(rowGO.transform, finalMeldCards);

            foreach (var c in movedCards)
                RemoveCardFromAllUIOrders(c);

            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            var movedSet = new HashSet<Card>(movedCards);
            var finalIndexByCard = new Dictionary<Card, int>();
            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card != null && !finalIndexByCard.ContainsKey(card))
                    finalIndexByCard[card] = i;
            }

            // Reflow existing meld cards first, same as offline.
            foreach (var existingCard in finalMeldCards)
            {
                if (movedSet.Contains(existingCard))
                    continue;

                var existingGO = GetOrCreateCardGO(existingCard);
                if (existingGO == null)
                    continue;

                var existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT == null)
                    continue;

                if (existingRT.parent != rowGO.transform)
                    continue;

                if (animating.Contains(existingRT))
                    continue;

                if (!finalIndexByCard.TryGetValue(existingCard, out int newIndex))
                    continue;

                AnimateCardInMeldToSlot(
                    existingRT,
                    rowGO.transform,
                    newIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );

                ApplyCardInteractivityForParent(existingGO, rowGO.transform);
            }

            // Animate confirmed moved cards from their current hand position to meld.
            int animatedCount = 0;
            int alreadyInRowCount = 0;
            bool remoteSourceHand = ShouldShowHandFaceDown(playerIndex);
            var claimedSourceHandGOs = new HashSet<GameObject>();

            for (int movedLoopIndex = 0; movedLoopIndex < movedCards.Count; movedLoopIndex++)
            {
                var c = movedCards[movedLoopIndex];
                if (c == null)
                    continue;

                var cardGO = remoteSourceHand
                    ? ClaimVisibleHandCardForMeld(
                        playerIndex,
                        sourceHand,
                        c,
                        claimedSourceHandGOs
                    )
                    : null;

                if (cardGO == null)
                    cardGO = GetOrCreateCardGO(c);

                if (cardGO == null)
                    continue;

                var rt = cardGO.GetComponent<RectTransform>();

                bool hasTargetIndex = finalIndexByCard.TryGetValue(c, out int targetIndex);

                if (!hasTargetIndex)
                {
                    // The moved card is not present in the meld's display cards.
                    // Almost always means OptimisticallyApplyActorMeld failed to
                    // pre-apply the server meld (e.g. the server payload didn't
                    // surface the meld in any container we search), so the local
                    // meld still reflects the OLD state. Continuing here would
                    // leave the moved card frozen wherever GetOrCreateCardGO
                    // dropped it — that's exactly the "no animation, card just
                    // snaps into the meld after refresh" symptom for remote
                    // ADD_TO_MELD. Bail out so the caller can run the temp-visual
                    // fallback (AnimateMultiplayerMoveToMeld), which estimates
                    // the destination directly from the server state and at least
                    // gives the user a visible flight.
                    Debug.LogWarning(
                        $"[UI] AnimateMultiplayerConfirmedMeld bail: card {c} not in finalMeldCards " +
                        $"(player={playerIndex} meld={meldIndex}). Falling back."
                    );
                    // Clear the suppression flags we set above but DO NOT call
                    // EndSuppressedRefresh() — that would fire Refresh() →
                    // SyncMelds(), which snaps the real cards into their final
                    // slots BEFORE the fallback flight has had a chance to play.
                    // The fallback would then animate temp visuals on top of
                    // already-placed real cards. Let the post-animation
                    // ApplyServerState do the refresh as the fallback expects.
                    suppressRefresh = false;
                    refreshPending = false;
                    return false;
                }

                // DOUBLE-ANIMATION GUARD (local actor):
                // If a card is already parented to the target meld row, the local
                // optimistic animation (AnimateMultiplayerCreateMeldExactlyLikeOffline)
                // has already played it from hand → meld. The server-confirmed
                // animation that follows would replay the exact same motion — once
                // back to the hand, then to the meld again — making the local
                // user see a visible double meld animation. Skip those cards here;
                // the row is already in its correct end state.
                if (rt != null && rt.parent == rowGO.transform)
                {
                    alreadyInRowCount++;
                    continue;
                }

                if (rt != null)
                    KillTween(rt, false);

                cardGO.SetActive(true);

                // While the card is visually leaving a remote hand, keep it as BG.
                // Do not show Joker/front in the remote player's hand panel.
                if (remoteSourceHand)
                    SetCardAsBack(cardGO);
                else
                    SetCardAsFront(cardGO, c);

                // REMOTE-ACTOR PARITY:
                // For local melds, the moved card GOs already live in the local
                // hand panel at their selected-slot positions — the animation
                // starts from those visible positions. For REMOTE melds the GOs
                // are freshly created at the prefab default (often origin), so
                // the flight would start from the wrong place. Snap each moved
                // card to a SLOT POSITION in the actor's hand (spread across the
                // remaining hand cards) so the flight visually originates from
                // the opponent's hand area — not from a single centre point.
                bool wasFreshlyReparented = false;
                if (rt != null && rt.parent != sourceHand)
                {
                    var sourceHandRect = sourceHand as RectTransform;
                    Vector2 handSize = GetHandTargetSize();

                    rt.SetParent(sourceHand, false);
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = handSize;
                    rt.localScale = Vector3.one;
                    rt.localRotation = Quaternion.identity;

                    // Spread across the actor's remaining hand slots. movedCards
                    // are indexed 0..N-1; each gets a different slot so the
                    // visual departure looks like multiple cards leaving from
                    // different parts of the hand, just like local.
                    int handCount = (GM != null && GM.S != null &&
                        GM.S.Players != null &&
                        playerIndex >= 0 && playerIndex < GM.S.Players.Count &&
                        GM.S.Players[playerIndex].Hand != null)
                        ? GM.S.Players[playerIndex].Hand.Count
                        : 0;

                    int spreadCount = Mathf.Max(handCount, movedCards.Count);
                    int movedIndex = movedLoopIndex;
                    int spreadSlot = Mathf.Clamp(movedIndex, 0, Mathf.Max(0, spreadCount - 1));

                    rt.anchoredPosition = GetHandSlotLocalPosition(sourceHandRect, Mathf.Max(1, spreadCount), spreadSlot);
                    wasFreshlyReparented = true;
                }

                // CRITICAL for ADD_TO_MELD remote (and any fresh-GO case): force
                // Unity to recalculate the RectTransform's world position NOW.
                // AnimateCardFromHandToParentSlot reads `rt.position` immediately
                // and uses it as the animation's worldStart — but Unity defers
                // layout recalculation until the next canvas update, so without
                // this force-update the world position is stale (often (0,0,0)
                // for a freshly-instantiated GO). The animation would then start
                // off-screen and look like it's not playing at all.
                if (wasFreshlyReparented)
                    Canvas.ForceUpdateCanvases();

#if UNITY_EDITOR
                Debug.Log(
                    $"[UI] AnimateMultiplayerConfirmedMeld animate moved card={c} " +
                    $"player={playerIndex} meld={meldIndex} target={targetIndex}/{finalMeldCards.Count} " +
                    $"freshSnap={wasFreshlyReparented} startWorld={(rt != null ? rt.position.ToString("F1") : "<null>")}"
                );
#endif

                AnimateCardFromHandToParentSlot(
                    cardGO,
                    sourceHand,
                    rowGO.transform,
                    targetIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );
                if (remoteSourceHand)
                    StartCoroutine(RevealMeldCardAfterDelay(cardGO, c, CardMoveDuration));
                animatedCount++;
            }

            // Sanity check: if nothing actually animated AND no cards were already
            // parked in the row (which would mean local-optimistic already played),
            // surface failure so the caller falls back to the temp-visual flight.
            // This catches edge cases where every moved card hit `targetIndex < 0`
            // earlier and we returned false above — but defensive belt-and-braces
            // in case future changes break that path silently.
            if (animatedCount == 0 && alreadyInRowCount == 0)
            {
                Debug.LogWarning(
                    $"[UI] AnimateMultiplayerConfirmedMeld did not animate any cards " +
                    $"player={playerIndex} meld={meldIndex} moved={movedCards.Count}. Falling back."
                );
                suppressRefresh = false;
                refreshPending = false;
                return false;
            }

            StartCoroutine(EndAfterMeldAnim(
                CardMoveDuration,
                rowGO.transform,
                finalMeldCards
            ));

            return true;
        }

        private GameObject ClaimVisibleHandCardForMeld(
            int playerIndex,
            Transform sourceHand,
            Card meldCard,
            HashSet<GameObject> claimed)
        {
            if (sourceHand == null || meldCard == null)
                return null;

            if (cardViews.TryGetValue(meldCard, out var alreadyMapped) &&
                alreadyMapped != null &&
                alreadyMapped.transform != null &&
                alreadyMapped.transform.parent == sourceHand &&
                (claimed == null || !claimed.Contains(alreadyMapped)))
            {
                claimed?.Add(alreadyMapped);
                return alreadyMapped;
            }

            HashSet<Card> liveHandCards = null;
            if (GM != null &&
                GM.S != null &&
                GM.S.Players != null &&
                playerIndex >= 0 &&
                playerIndex < GM.S.Players.Count &&
                GM.S.Players[playerIndex] != null &&
                GM.S.Players[playerIndex].Hand != null)
            {
                liveHandCards = new HashSet<Card>(GM.S.Players[playerIndex].Hand);
            }

            GameObject fallback = null;

            for (int i = sourceHand.childCount - 1; i >= 0; i--)
            {
                var child = sourceHand.GetChild(i);
                if (child == null || child.gameObject == null)
                    continue;

                var go = child.gameObject;
                if (claimed != null && claimed.Contains(go))
                    continue;

                if (!go.activeInHierarchy)
                    continue;

                var cv = go.GetComponent<CardView>();
                if (cv == null)
                    continue;

                var rt = go.GetComponent<RectTransform>();
                if (rt != null && animating.Contains(rt))
                    continue;

                Card oldCard = cv.Card;
                bool oldCardStillInHand =
                    oldCard != null &&
                    liveHandCards != null &&
                    liveHandCards.Contains(oldCard);

                if (fallback == null)
                    fallback = go;

                // Prefer the orphan visual that data already removed from hand.
                if (!oldCardStillInHand)
                    return ClaimHandCardGOAsMeldCard(go, oldCard, meldCard, claimed);
            }

            return ClaimHandCardGOAsMeldCard(fallback, null, meldCard, claimed);
        }

        private GameObject ClaimHandCardGOAsMeldCard(
            GameObject go,
            Card oldCard,
            Card meldCard,
            HashSet<GameObject> claimed)
        {
            if (go == null || meldCard == null)
                return null;

            var cv = go.GetComponent<CardView>();
            if (cv == null)
                return null;

            if (oldCard == null)
                oldCard = cv.Card;

            if (oldCard != null && !ReferenceEquals(oldCard, meldCard))
            {
                if (cardViews.TryGetValue(oldCard, out var mapped) && mapped == go)
                    cardViews.Remove(oldCard);

                RemoveCardFromAllUIOrders(oldCard);
            }

            KillTween(go.GetComponent<RectTransform>(), false);
            cv.Bind(meldCard);
            cardViews[meldCard] = go;
            claimed?.Add(go);

            return go;
        }
        public void BeginBackendOpeningAnimation()
        {
            openingDealRunning = true;
            SetInputLocked(true);

            suppressRefresh = true;
            refreshPending = false;

            selected.Clear();
            selectedMeldIndex = -1;

            ResetAllUIHandOrdersFromGameState();

            // Important for Android: prevent one-frame pre-render of final hand.
            HideAllCardViewsForOpening();
            Canvas.ForceUpdateCanvases();

            SetDeckVisualVisible(true, false);
            UseOpeningDealDeckAsDeckAnchor();

            SetFinalDrawDeckSpriteVisible(false);

            RefreshDeckVisualCount();

            if (Pot1Image != null) Pot1Image.SetActive(false);
            if (Pot2Image != null) Pot2Image.SetActive(false);

            Debug.Log("[UI] BeginBackendOpeningAnimation");
        }
        public IEnumerator PlayBackendTossAnimation(
    Card localCard,
    Card opponentCard,
    bool localWon,
    string localName,
    string opponentName)
        {
            if (localCard == null || opponentCard == null)
                yield break;

            openingDealRunning = true;
            SetInputLocked(true);

            SetDeckVisualVisible(true, false);
            UseOpeningDealDeckAsDeckAnchor();
            RefreshDeckVisualCount();

            if (DeckAnchor == null || TossAnchorP1 == null || TossAnchorP2 == null)
            {
                Debug.LogWarning("[UI] Cannot play backend toss — missing DeckAnchor/TossAnchorP1/TossAnchorP2.");
                yield break;
            }

            Debug.Log(
                $"[UI] Backend toss animation local={localCard} opponent={opponentCard} " +
                $"localWon={localWon}"
            );

            GameObject localGO = GetOrCreateCardGO(localCard);
            GameObject opponentGO = GetOrCreateCardGO(opponentCard);

            if (localGO != null)
            {
                localGO.SetActive(true);
                SetCardAsFront(localGO, localCard);

                AnimateCardFromDeckToAnchor(
                    localGO,
                    TossAnchorP1,
                    TossCardMoveDuration,
                    true
                ).Forget();
            }

            if (opponentGO != null)
            {
                opponentGO.SetActive(true);
                SetCardAsFront(opponentGO, opponentCard);

                AnimateCardFromDeckToAnchor(
                    opponentGO,
                    TossAnchorP2,
                    TossCardMoveDuration,
                    true
                ).Forget();
            }

            yield return new WaitForSecondsRealtime(TossCardMoveDuration);
            yield return new WaitForSecondsRealtime(TossPauseAfterReveal);

            if (localWon)
                AppendLog($"Toss: {localCard} vs {opponentCard} -> {localName} starts");
            else
                AppendLog($"Toss: {localCard} vs {opponentCard} -> {opponentName} starts");

            if (localGO != null)
                AnimateAndDestroyTossCard(localGO, TossDestroyDuration).Forget();

            if (opponentGO != null)
                AnimateAndDestroyTossCard(opponentGO, TossDestroyDuration).Forget();

            yield return new WaitForSecondsRealtime(TossDestroyDuration);
            yield return new WaitForSecondsRealtime(TossDestroyPause);

            // Keep openingDealRunning true here if deal_start is queued/coming.
            // It will be ended after backend deal animation completes.
        }
        public IEnumerator PlayBackendDealAnimationFromCurrentServerState()
        {
            if (GM == null || GM.S == null || GM.S.Players == null || GM.S.Players.Count < 2)
            {
                Debug.LogWarning("[UI] Backend deal aborted — invalid state. Clearing opening lock.");
                ForceEndBackendOpeningAnimationAsync();
                yield break;
            }

            Debug.Log("[UI] PlayBackendDealAnimationFromCurrentServerState");

            openingDealRunning = true;
            SetInputLocked(true);

            suppressRefresh = true;
            refreshPending = false;
            HideAllCardViewsForOpening();
            Canvas.ForceUpdateCanvases();
            yield return null;

            selected.Clear();
            selectedMeldIndex = -1;

            SetDeckVisualVisible(true, false);

            // CRITICAL: anchor deck visual to the middle of the screen
            // so multiplayer cards distribute from center, just like single-player toss.
            UseOpeningDealDeckAsDeckAnchor();

            RefreshDeckVisualCount();

            if (Pot1Image != null) Pot1Image.SetActive(false);
            if (Pot2Image != null) Pot2Image.SetActive(false);

            int playerCount =
    Game.Managers.GameModeManager.IsMultiplayer &&
    Game.Managers.MultiplayerBridge.ScreenIsTwoVsTwo
        ? Mathf.Min(4, GM.S.Players.Count)
        : Mathf.Min(2, GM.S.Players.Count);

            var hands = new List<Card>[playerCount];
            int maxHandCount = 0;

            for (int p = 0; p < playerCount; p++)
            {
                hands[p] = GM.S.Players[p].Hand != null
                    ? GM.S.Players[p].Hand.ToList()
                    : new List<Card>();

                uiHandOrder[p] = hands[p].ToList();
                maxHandCount = Mathf.Max(maxHandCount, hands[p].Count);
            }

            // Deal clockwise / screen order:
            // 0 bottom local, 1 right opponent, 2 top partner, 3 left opponent.
            for (int cardIndex = 0; cardIndex < maxHandCount; cardIndex++)
            {
                for (int p = 0; p < playerCount; p++)
                {
                    if (cardIndex >= hands[p].Count)
                        continue;

                    var c = hands[p][cardIndex];
                    if (c == null)
                        continue;

                    StartCoroutine(
                        AnimateOpeningCardToHand(
                            c,
                            p,
                            cardIndex,
                            hands[p].Count,
                            RealDealMoveDuration
                        )
                    );

                    RefreshDeckVisualCount();
                    yield return new WaitForSecondsRealtime(ScaledDuration(RealDealGap));
                }
            }

            // Pots from backend state
            ResetPotVisual(Pot1Image);
            ResetPotVisual(Pot2Image);

            potACardsUI.Clear();
            potBCardsUI.Clear();

            if (GM.S.PotA != null && GM.S.PotA.Cards != null && !GM.S.PotA.Taken)
            {
                var potA = GM.S.PotA.Cards.Where(c => c != null).ToList();

                for (int i = 0; i < potA.Count; i++)
                {
                    var c = potA[i];
                    var go = GetOrCreateCardGO(c);

                    if (go != null && PotAnchor1 != null)
                    {
                        StartCoroutine(
                            AnimateCardFromDeckToPot(
                                go,
                                PotAnchor1,
                                potACardsUI,
                                c,
                                PotDealMoveDuration
                            )
                        );

                        RefreshDeckVisualCount();
                        yield return new WaitForSecondsRealtime(ScaledDuration(RealDealGap * 0.5f));
                    }
                }
            }

            if (GM.S.PotB != null && GM.S.PotB.Cards != null && !GM.S.PotB.Taken)
            {
                var potB = GM.S.PotB.Cards.Where(c => c != null).ToList();

                for (int i = 0; i < potB.Count; i++)
                {
                    var c = potB[i];
                    var go = GetOrCreateCardGO(c);

                    if (go != null && PotAnchor2 != null)
                    {
                        StartCoroutine(
                            AnimateCardFromDeckToPot(
                                go,
                                PotAnchor2,
                                potBCardsUI,
                                c,
                                PotDealMoveDuration
                            )
                        );

                        RefreshDeckVisualCount();
                        yield return new WaitForSecondsRealtime(ScaledDuration(RealDealGap * 0.5f));
                    }
                }
            }

            // Initial discard
            if (GM.S.Discard != null && GM.S.Discard.Cards != null)
            {
                var discardCards = GM.S.Discard.Cards.Where(c => c != null).ToList();

                for (int i = 0; i < discardCards.Count; i++)
                {
                    var c = discardCards[i];
                    var go = GetOrCreateCardGO(c);

                    if (go != null)
                    {
                        yield return AnimateSpecificCardToDiscard(
                            go,
                            i,
                            InitialDiscardMoveDuration
                        ).ToCoroutine();
                    }
                }
            }

            while (animating.Count > 0)
                yield return null;

            yield return null;

            SyncHands(GM.S);

            yield return StartCoroutine(AnimateOpeningDeckToDrawButton());

            openingDealRunning = false;
            suppressRefresh = false;
            refreshPending = false;

            _cardSetupDone = true;

            Refresh();

            Debug.Log("[UI] Backend 2v2 deal animation complete");
        }
        private void UseOpeningDealDeckAsDeckAnchor()
        {
            if (DealDeckImage == null)
                return;

            // Reset to the middle screen anchor.
            // This guarantees the opening deck visual sits at the center,
            // so all cards distribute from the middle of the screen in both
            // single-player and multiplayer.
            ResetOpeningDealDeckPose();

            var rt = DealDeckImage.GetComponent<RectTransform>();

            if (rt == null)
                return;

            DealDeckImage.SetActive(true);

            if (DealDeckCountText != null)
                DealDeckCountText.gameObject.SetActive(true);

            // Hide final draw deck while opening deck is being used.
            SetFinalDrawDeckSpriteVisible(false);

            rt.localScale = Vector3.one;

            // CRITICAL: use the middle anchor explicitly if assigned,
            // otherwise fall back to the deal-deck image's own rect.
            if (OpeningDealDeckMiddleAnchor != null)
                DeckAnchor = OpeningDealDeckMiddleAnchor;
            else
                DeckAnchor = rt;

            UnityEngine.Canvas.ForceUpdateCanvases();

            Debug.Log(
                $"[UI] DeckAnchor reset to MIDDLE anchor: {DeckAnchor.name} " +
                $"pos={DeckAnchor.position} (multiplayer={Game.Managers.GameModeManager.IsMultiplayer})"
            );
        }
        public void BeginMultiplayerDiscardArrivalAnimation()
        {
            // Same idea as hand-arrival suppression:
            // the server state may already contain the new discard card, but Refresh()
            // must not SyncDiscard/Snap before the card flight starts.
            suppressRefresh = true;
            refreshPending = false;

            RefreshInputInteractivity();
        }

        public void EndMultiplayerDiscardArrivalAnimation(float delay)
        {
            if (multiplayerDiscardArrivalEndCo != null)
                StopCoroutine(multiplayerDiscardArrivalEndCo);

            multiplayerDiscardArrivalEndCo = StartCoroutine(EndMultiplayerDiscardArrivalAnimationCo(delay));
        }

        private IEnumerator EndMultiplayerDiscardArrivalAnimationCo(float delay)
        {
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(ScaledDuration(delay));

            suppressRefresh = false;
            refreshPending = false;

            Refresh();
            RefreshInputInteractivity();

            // Restore UI lock state from the authoritative bridge/game-manager lock.
            SetInputLocked(GM != null && GM.InputLocked);

            multiplayerDiscardArrivalEndCo = null;
        }

        public bool AnimateMultiplayerConfirmedLocalDiscard(Card discardedCard, int finalDiscardIndex = -1)
        {
            if (discardedCard == null || DiscardPanel == null || AnimationLayer == null)
                return false;

            GameObject go = GetOrCreateCardGO(discardedCard);
            if (go == null)
                return false;

            var rt = go.GetComponent<RectTransform>();
            if (rt == null)
                return false;

            // The real card is already visually in the local hand because the bridge
            // applies server state WITHOUT Refresh(). Move that same GO to discard.
            go.SetActive(true);
            SetCardAsFront(go, discardedCard);
            DisableMovingCardInteraction(go);
            KillTween(rt, false);

            selected.Remove(discardedCard);
            cardsMovingToDiscard.Add(discardedCard);
            cardsForcedToDiscardAnimation.Add(discardedCard);

            // Reflow the remaining local hand so the discarded card's gap closes.
            // The manual discard path (OnDiscardPileClicked) already reflows
            // optimistically before sending to the server; the turn-timeout
            // auto-discard sends straight to the server, so without this the
            // remaining cards stay put and leave a hole until the next refresh.
            if (GM != null && GM.S != null && GM.S.Players != null && GM.S.Players.Count > 0)
            {
                Transform localHand = GetHandPanelForPlayer(0);
                if (localHand == null)
                    localHand = HandPanelP1;

                if (localHand != null)
                {
                    RemoveCardFromAllUIOrders(discardedCard);
                    AnimateHandToCurrentOrder(
                        localHand,
                        0,
                        GM.S.Players[0].Hand,
                        CardMoveDuration,
                        discardedCard
                    );
                }
            }

            // Reconcile now routes to MoveCardToDiscardState() because the server state
            // has already placed this card inside GM.S.Discard. That method does the
            // actual flight and starts discard-pile reflow at the same time.
            RequestCardVisualReconcile(discardedCard);
            return true;
        }
        private void PreviewHandDragOrder(int playerIndex, List<Card> draggedCards, int insertIndex)
        {
            if (GM == null || GM.S == null) return;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return;
            if (draggedCards == null || draggedCards.Count == 0) return;

            var actualHand = GM.S.Players[playerIndex].Hand;
            var order = GetOrCreateUIHandOrder(playerIndex, actualHand);

            var block = draggedCards.Where(c => c != null && order.Contains(c)).ToList();
            if (block.Count == 0) return;

            foreach (var c in block)
                order.Remove(c);

            insertIndex = Mathf.Clamp(insertIndex, 0, order.Count);

            for (int i = 0; i < block.Count; i++)
                order.Insert(insertIndex + i, block[i]);

            Transform handPanel = playerIndex == 0 ? HandPanelP1 : HandPanelP2;

            // IMPORTANT:
            // Reflow only NON-dragged cards.
            var excluded = new HashSet<Card>(block);

            AnimateHandToCurrentOrderExcluding(
                handPanel,
                playerIndex,
                actualHand,
                excluded,
                DragReorderDuration,
                applyVisuals: false   // live drag: positions only; skip re-skinning every card each slot change
            );
        }

        private void CommitHandDragOrder(int playerIndex, List<Card> draggedCards, int insertIndex)
        {
            if (GM == null || GM.S == null) return;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return;
            if (draggedCards == null || draggedCards.Count == 0) return;

            var actualHand = GM.S.Players[playerIndex].Hand;
            var order = GetOrCreateUIHandOrder(playerIndex, actualHand);

            var block = draggedCards.Where(c => c != null && order.Contains(c)).ToList();
            if (block.Count == 0) return;

            foreach (var c in block)
                order.Remove(c);

            insertIndex = Mathf.Clamp(insertIndex, 0, order.Count);

            for (int i = 0; i < block.Count; i++)
                order.Insert(insertIndex + i, block[i]);
        }
        private int GetHandInsertIndexFromWorld(Card leaderCard, Vector3 draggedWorldPos, int playerIndex)
        {
            Transform handPanel = playerIndex == 0 ? HandPanelP1 : HandPanelP2;
            var handRect = handPanel as RectTransform;
            if (handRect == null)
                return 0;

            var actualHand = GM.S.Players[playerIndex].Hand;
            var order = GetOrCreateUIHandOrder(playerIndex, actualHand);

            var excluded = new HashSet<Card>(draggingCardsGroup);
            if (excluded.Count == 0 && leaderCard != null)
                excluded.Add(leaderCard);

            var compareCards = order.Where(c => c != null && !excluded.Contains(c)).ToList();
            if (compareCards.Count == 0)
                return 0;

            float draggedLocalX = handRect.InverseTransformPoint(draggedWorldPos).x;

            for (int i = 0; i < compareCards.Count; i++)
            {
                Card compare = compareCards[i];
                int originalIndex = order.IndexOf(compare);
                Vector2 slot = GetHandSlotLocalPosition(handRect, order.Count, originalIndex);

                if (draggedLocalX < slot.x)
                    return i;
            }

            return compareCards.Count;
        }
        private readonly List<Card> draggingCardsGroup = new List<Card>();
        private readonly Dictionary<Card, float> draggingCardOffsetX = new Dictionary<Card, float>();
        private readonly Dictionary<Card, GameObject> draggingGroupObjects = new Dictionary<Card, GameObject>();
        private List<Card> GetDraggedCardsGroup(Card leaderCard, int ownerPlayerIndex)
        {
            var result = new List<Card>();

            if (GM == null || GM.S == null)
                return result;

            if (ownerPlayerIndex < 0 || ownerPlayerIndex >= GM.S.Players.Count)
                return result;

            var hand = GM.S.Players[ownerPlayerIndex].Hand;
            var uiOrder = GetOrCreateUIHandOrder(ownerPlayerIndex, hand);

            bool leaderIsSelected = selected.Contains(leaderCard);

            if (leaderIsSelected)
            {
                foreach (var c in uiOrder)
                {
                    if (c != null && selected.Contains(c) && hand.Contains(c))
                        result.Add(c);
                }
            }

            if (result.Count == 0)
                result.Add(leaderCard);

            return result;
        }












        private Vector2 GetAnchoredPositionInParentForCurrentPivot(RectTransform child, RectTransform parent, Vector3 worldPosition)
        {
            if (child == null || parent == null)
                return Vector2.zero;

            Vector3 localPoint = parent.InverseTransformPoint(worldPosition);

            float anchoredX = localPoint.x + parent.rect.width * parent.pivot.x;
            float anchoredY = localPoint.y - parent.rect.height * (1f - parent.pivot.y);

            anchoredX -= child.pivot.x * child.rect.width;
            anchoredY += (1f - child.pivot.y) * child.rect.height;

            return new Vector2(anchoredX, anchoredY);
        }
















        private void ResetCardVisualEffectsImmediate(RectTransform rt)
        {
            if (rt == null) return;

            RectTransform child1 = rt.childCount > 0 ? rt.GetChild(0) as RectTransform : null;
            RectTransform child2 = child1 != null && child1.childCount > 0 ? child1.GetChild(0) as RectTransform : null;
            RectTransform child3 = child2 != null && child2.childCount > 0 ? child2.GetChild(0) as RectTransform : null;
            RectTransform child4 = child3 != null && child3.childCount > 0 ? child3.GetChild(0) as RectTransform : null;

            if (child1 != null)
                child1.localScale = Vector3.one;

            if (child2 != null)
                child2.anchoredPosition = Vector2.zero;

            // Important: clear wobble / rotation effects immediately
            if (child3 != null)
                child3.localRotation = Quaternion.identity;

            if (child4 != null)
                child4.localRotation = Quaternion.identity;
        }



        private void TagMeldTarget(
     GameObject go,
     int playerIndex,
     int meldIndex,
     bool isTeamMeld = false,
     bool isLocalTeamMeld = true,
     string teamId = null)
        {
            if (go == null)
                return;

            var tag = go.GetComponent<MeldTargetTag>();

            if (tag == null)
                tag = go.AddComponent<MeldTargetTag>();

            tag.PlayerIndex = playerIndex;
            tag.MeldIndex = meldIndex;
            tag.IsTeamMeld = isTeamMeld;
            tag.IsLocalTeamMeld = isLocalTeamMeld;
            tag.TeamId = teamId ?? "";
        }

        private int ResolveMeldIndexFromPointer(int playerIndex, Transform meldPanel)
        {
            if (meldPanel == null)
                return -1;

            Vector2 pointerPos = Input.mousePosition;

            Camera eventCamera = null;
            var canvas = meldPanel.GetComponentInParent<UnityEngine.Canvas>();

            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                eventCamera = canvas.worldCamera;

            bool twoVsTwo =
                Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo;

            var tags = meldPanel.GetComponentsInChildren<MeldTargetTag>(true);

            MeldTargetTag best = null;
            float bestArea = float.MaxValue;

            foreach (var tag in tags)
            {
                if (tag == null)
                    continue;

                if (tag.MeldIndex < 0)
                    continue;

                if (twoVsTwo)
                {
                    // In 2v2, local player can only add to local team meld panel.
                    if (!tag.IsTeamMeld || !tag.IsLocalTeamMeld)
                        continue;
                }
                else
                {
                    if (tag.PlayerIndex != playerIndex)
                        continue;
                }

                var rt = tag.GetComponent<RectTransform>();
                if (rt == null)
                    continue;

                if (!RectTransformUtility.RectangleContainsScreenPoint(rt, pointerPos, eventCamera))
                    continue;

                float area = Mathf.Abs(rt.rect.width * rt.rect.height);

                if (area < bestArea)
                {
                    bestArea = area;
                    best = tag;
                }
            }

            if (best != null)
            {
                Debug.Log(
                    $"[UI] Pointer resolved meld target player={playerIndex} " +
                    $"meld={best.MeldIndex} teamMeld={best.IsTeamMeld} localTeam={best.IsLocalTeamMeld} object={best.name}"
                );

                return best.MeldIndex;
            }

            return -1;
        }


        ///////////////////////////////////////////////////---------------AI-------------------//////////////////////////////////////////////////////////////
        /// 
        /// 
        /// 
        /// 
        /// 

        public void AnimateServerDrawToHand(Card card, int playerIndex)
        {
            if (card == null) return;

            Transform handPanel = playerIndex == 0 ? HandPanelP1 : HandPanelP2;
            var uiOrder = GetOrCreateUIHandOrder(playerIndex, GM.S.Players[playerIndex].Hand);

            if (!uiOrder.Contains(card))
                uiOrder.Add(card);

            var go = GetOrCreateCardGO(card);
            SetCardAsFront(go, card);

            if (go != null && DeckAnchor != null && AnimationLayer != null)
            {
                var rt = go.GetComponent<RectTransform>();
                rt.SetParent(AnimationLayer, true);
                rt.position = DeckAnchor.position;
                rt.rotation = DeckAnchor.rotation;
                rt.localScale = Vector3.one;
                rt.sizeDelta = GetHandTargetSize();

                int index = uiOrder.IndexOf(card);

                AnimateCardToHandSlot(
                    go,
                    handPanel,
                    index,
                    uiOrder.Count,
                    DefaultMoveCurveData.DesiredDuration,
                    DefaultMoveCurveData.Curve
                ).Forget();
            }

            RefreshDeckVisualCount();
        }

        // =========================================================
        // AI PUBLIC ANIMATION API
        // Called by BuracoAIController.
        // Keep these inside SimpleUIController.
        // =========================================================
        public void ForceShowMultiplayerBoardVisuals()
        {
            if (DealDeckImage != null)
                DealDeckImage.SetActive(false);

            bool hasDeck =
                GM != null &&
                GM.S != null &&
                GM.S.Deck != null &&
                GM.S.Deck.Count > 0;

            if (DrawDeckImage != null)
                DrawDeckImage.SetActive(hasDeck);

            if (DrawDeckCountText != null)
                DrawDeckCountText.text = hasDeck ? GM.S.Deck.Count.ToString() : "0";

            if (DeckCountText != null)
                DeckCountText.text = hasDeck ? GM.S.Deck.Count.ToString() : "0";

            if (DrawDeckButtonAnchor != null)
                DeckAnchor = DrawDeckButtonAnchor;

            if (Pot1Image != null)
                Pot1Image.SetActive(GM != null && GM.S != null && !GM.S.PotA.Taken && GM.S.PotA.Cards.Count > 0);

            if (Pot2Image != null)
                Pot2Image.SetActive(GM != null && GM.S != null && !GM.S.PotB.Taken && GM.S.PotB.Cards.Count > 0);
        }
        public IEnumerator AI_DrawFromDeckAnimated(int playerIndex)
        {
            if (GM == null || GM.S == null || GM.S.RoundEnded) yield break;
            if (GM.S.CurrentPlayerIndex != playerIndex) yield break;
            if (GM.S.Phase != TurnPhase.MustDrawOrTakeDiscard) yield break;

            Card beforeTop = null;

            suppressRefresh = true;
            refreshPending = false;

            Card drawn = GM.DrawFromDeck();
            if (drawn == null)
            {
                EndSuppressedRefresh();
                yield break;
            }

            Transform handPanel = playerIndex == 0 ? HandPanelP1 : HandPanelP2;
            var uiOrder = GetOrCreateUIHandOrder(playerIndex, GM.S.Players[playerIndex].Hand);

            if (!uiOrder.Contains(drawn))
                uiOrder.Add(drawn);

            GameObject go = GetOrCreateCardGO(drawn);
            SetCardAsFront(go, drawn);

            if (go != null && DeckAnchor != null && AnimationLayer != null)
            {
                RectTransform rt = go.GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.SetParent(AnimationLayer, true);
                    rt.position = DeckAnchor.position;
                    rt.rotation = DeckAnchor.rotation;
                    rt.localScale = Vector3.one;
                    rt.sizeDelta = GetHandTargetSize();
                }

                int index = uiOrder.IndexOf(drawn);
                AnimateCardToHandSlot(
                    go,
                    handPanel,
                    index,
                    uiOrder.Count,
                    DefaultMoveCurveData.DesiredDuration,
                    DefaultMoveCurveData.Curve
                ).Forget();
            }

            RefreshDeckVisualCount();
            EndSuppressedRefreshWithoutUnlock();

            yield return new WaitForSecondsRealtime(DefaultMoveCurveData.DesiredDuration);
            EndSuppressedRefresh();
        }
        private Vector3 GetExactDiscardTargetWorldPosition(
            RectTransform discardRect,
            int index,
            int finalDiscardCount)
        {
            if (discardRect == null)
                return Vector3.zero;

            finalDiscardCount = Mathf.Max(1, finalDiscardCount);
            index = Mathf.Clamp(index, 0, finalDiscardCount - 1);

            Vector2 anchored = GetDiscardAnchoredPositionForIndex(index, finalDiscardCount);
            return discardRect.TransformPoint(new Vector3(anchored.x, anchored.y, 0f));
        }
        public IEnumerator AI_TakeDiscardPileAnimated(int playerIndex)
        {
            if (GM == null || GM.S == null || GM.S.RoundEnded) yield break;
            if (GM.S.CurrentPlayerIndex != playerIndex) yield break;
            if (GM.S.Phase != TurnPhase.MustDrawOrTakeDiscard) yield break;
            if (GM.S.Discard == null || GM.S.Discard.Count == 0) yield break;

            Transform handPanel = playerIndex == 0 ? HandPanelP1 : HandPanelP2;

            var takenBefore = GM.S.Discard.Cards.Where(c => c != null).ToList();
            foreach (var c in takenBefore)
                GetOrCreateCardGO(c);

            suppressRefresh = true;
            refreshPending = false;

            bool success = GM.TakeDiscardPile();
            if (!success)
            {
                EndSuppressedRefresh();
                yield break;
            }

            var uiOrder = GetOrCreateUIHandOrder(playerIndex, GM.S.Players[playerIndex].Hand);

            foreach (var card in takenBefore)
            {
                if (!uiOrder.Contains(card))
                    uiOrder.Add(card);

                RequestCardVisualReconcile(card);
            }

            RefreshSelectedCardVisuals();
            EndSuppressedRefreshWithoutUnlock();

            yield return new WaitForSecondsRealtime(DiscardCurveData.DesiredDuration + 0.15f);
            EndSuppressedRefresh();
        }

        public IEnumerator AI_CreateMeldAnimated(int playerIndex, List<Card> cards)
        {
            if (GM == null || GM.S == null || GM.S.RoundEnded) yield break;
            if (cards == null || cards.Count < 3) yield break;
            if (GM.S.CurrentPlayerIndex != playerIndex) yield break;

            Transform sourceHand = playerIndex == 0 ? HandPanelP1 : HandPanelP2;
            Transform meldPanel = GetMeldPanelForPlayer(playerIndex);

            if (sourceHand == null || meldPanel == null) yield break;

            var movingCards = cards.Where(c => c != null).ToList();
            if (movingCards.Count < 3) yield break;

            Dictionary<Card, Vector3> startWorldPos = new Dictionary<Card, Vector3>();
            Dictionary<Card, Quaternion> startWorldRot = new Dictionary<Card, Quaternion>();
            Dictionary<Card, Vector2> startSize = new Dictionary<Card, Vector2>();

            Canvas.ForceUpdateCanvases();

            foreach (var c in movingCards)
            {
                GameObject go = GetOrCreateCardGO(c);
                if (go == null) continue;

                go.SetActive(true);
                SetCardAsFront(go, c);

                RectTransform rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                startWorldPos[c] = rt.position;
                startWorldRot[c] = rt.rotation;

                Vector2 s = GetCurrentCardSize(rt);
                if (s.x <= 0.001f || s.y <= 0.001f)
                    s = GetHandTargetSize();

                startSize[c] = s;
            }

            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            if (!GM.MeldSelected(movingCards, out var reason))
            {
                EndSuppressedRefresh();
                AppendLog("AI create meld failed: " + reason);
                yield break;
            }

            int meldIndex = GM.LastAffectedMeldIndex;

            if (meldIndex < 0 || meldIndex >= GM.S.Players[playerIndex].Melds.Count)
            {
                EndSuppressedRefresh();
                AppendLog("AI meld animation failed: invalid target meld index.");
                yield break;
            }

            var rowGO = GetOrCreateMeldRow(playerIndex, meldIndex, meldPanel);
            if (rowGO == null)
            {
                EndSuppressedRefresh();
                yield break;
            }

            bool tookPotA = !potABefore && GM.S.PotA.Taken;
            bool tookPotB = !potBBefore && GM.S.PotB.Taken;
            HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

            var finalMeldCards = GetDisplayCardsForMeld(GM.S.Players[playerIndex].Melds[meldIndex]);

            ApplyTemporaryMeldSorting(finalMeldCards);
            ApplyFinalMeldSiblingOrder(rowGO.transform, finalMeldCards);

            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            var finalIndexByCard = new Dictionary<Card, int>();
            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var card = finalMeldCards[i];
                if (card != null && !finalIndexByCard.ContainsKey(card))
                    finalIndexByCard[card] = i;
            }

            foreach (var c in movingCards)
                RemoveCardFromAllUIOrders(c);

            foreach (var c in movingCards)
            {
                GameObject cardGO = GetOrCreateCardGO(c);
                if (cardGO == null) continue;

                RectTransform rt = cardGO.GetComponent<RectTransform>();
                if (rt == null) continue;

                // Restore exact original hand start position.
                if (startWorldPos.TryGetValue(c, out var pos))
                {
                    rt.SetParent(AnimationLayer, true);
                    rt.position = pos;
                    rt.rotation = startWorldRot.TryGetValue(c, out var rot) ? rot : Quaternion.identity;
                    rt.localScale = Vector3.one;

                    if (startSize.TryGetValue(c, out var size))
                        rt.sizeDelta = size;
                }

                if (!finalIndexByCard.TryGetValue(c, out int targetIndex)) continue;

                AnimateCardFromHandToParentSlot(
                    cardGO,
                    sourceHand,
                    rowGO.transform,
                    targetIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );
            }

            selected.Clear();

            StartCoroutine(EndAfterMeldAnim(CardMoveDuration, rowGO.transform, finalMeldCards));
        }

        public IEnumerator AI_AddCardToMeldAnimated(int playerIndex, Card card, int meldIndex)
        {
            if (card == null) yield break;

            var list = new List<Card> { card };

            yield return AI_AddCardsToMeldAnimated(playerIndex, list, meldIndex);
        }
        public IEnumerator AI_AddCardsToMeldAnimated(int playerIndex, List<Card> list, int meldIndex)
        {
            if (GM == null || GM.S == null || GM.S.RoundEnded) yield break;
            if (list == null || list.Count == 0) yield break;
            if (GM.S.CurrentPlayerIndex != playerIndex) yield break;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) yield break;
            if (meldIndex < 0 || meldIndex >= GM.S.Players[playerIndex].Melds.Count) yield break;

            Transform sourceHand = playerIndex == 0 ? HandPanelP1 : HandPanelP2;
            Transform meldPanel = GetMeldPanelForPlayer(playerIndex);

            if (sourceHand == null || meldPanel == null) yield break;

            // IMPORTANT:
            // Capture visual objects BEFORE game state mutation.
            // This prevents cards from appearing directly inside meld.
            Dictionary<Card, Vector3> startWorldPos = new Dictionary<Card, Vector3>();
            Dictionary<Card, Quaternion> startWorldRot = new Dictionary<Card, Quaternion>();
            Dictionary<Card, Vector2> startSize = new Dictionary<Card, Vector2>();

            Canvas.ForceUpdateCanvases();

            foreach (var c in list)
            {
                if (c == null) continue;

                GameObject go = GetOrCreateCardGO(c);
                if (go == null) continue;

                go.SetActive(true);
                SetCardAsFront(go, c);

                RectTransform rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                // If card is in hand, keep its exact visible hand position.
                startWorldPos[c] = rt.position;
                startWorldRot[c] = rt.rotation;

                Vector2 s = GetCurrentCardSize(rt);
                if (s.x <= 0.001f || s.y <= 0.001f)
                    s = GetHandTargetSize();

                startSize[c] = s;
            }

            SetInputLocked(true);
            suppressRefresh = true;
            refreshPending = false;

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            // Use SAME GameManager method as player clicking an existing meld row.
            if (!GM.AddSelectedToMeld(list, meldIndex, out var reason))
            {
                EndSuppressedRefresh();
                AppendLog("AI add-to-meld failed: " + reason);
                yield break;
            }

            var finalMeldCards = GetDisplayCardsForMeld(GM.S.Players[playerIndex].Melds[meldIndex]);

            var updatedRowGO = GetOrCreateMeldRow(playerIndex, meldIndex, meldPanel);
            if (updatedRowGO == null)
            {
                EndSuppressedRefresh();
                yield break;
            }

            ApplyTemporaryMeldSorting(finalMeldCards);
            ApplyFinalMeldSiblingOrder(updatedRowGO.transform, finalMeldCards);

            bool tookPotA = !potABefore && GM.S.PotA.Taken;
            bool tookPotB = !potBBefore && GM.S.PotB.Taken;
            HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

            foreach (var c in list)
                RemoveCardFromAllUIOrders(c);

            // SAME as player:
            // Put row in final layout first so target positions are correct.
            LayoutMeldRowsForPlayer(playerIndex, meldPanel, true);
            var movedSet = new HashSet<Card>(list);
            var finalIndexByCard = new Dictionary<Card, int>();
            for (int i = 0; i < finalMeldCards.Count; i++)
            {
                var finalCard = finalMeldCards[i];
                if (finalCard != null && !finalIndexByCard.ContainsKey(finalCard))
                    finalIndexByCard[finalCard] = i;
            }

            // 1) Existing meld cards move first and make space.
            foreach (var existingCard in finalMeldCards)
            {
                if (movedSet.Contains(existingCard))
                    continue;

                GameObject existingGO = GetOrCreateCardGO(existingCard);
                if (existingGO == null) continue;

                RectTransform existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT == null) continue;
                if (existingRT.parent != updatedRowGO.transform) continue;
                if (animating.Contains(existingRT)) continue;

                if (!finalIndexByCard.TryGetValue(existingCard, out int newIndex)) continue;

                AnimateCardInMeldToSlot(
                    existingRT,
                    updatedRowGO.transform,
                    newIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );

                ApplyCardInteractivityForParent(existingGO, updatedRowGO.transform);
            }

            // Give existing cards one frame to start moving, same feel as player add.
            yield return null;

            // 2) Incoming AI hand cards fly from their real hand slot to the meld row.
            foreach (var c in list)
            {
                if (c == null) continue;

                GameObject cardGO = GetOrCreateCardGO(c);
                if (cardGO == null) continue;

                RectTransform rt = cardGO.GetComponent<RectTransform>();
                if (rt == null) continue;

                // Restore exact captured hand visual start.
                // This fixes wrong starting position when multiple cards are added.
                if (startWorldPos.TryGetValue(c, out var pos))
                {
                    rt.SetParent(AnimationLayer, true);
                    rt.position = pos;
                    rt.rotation = startWorldRot.TryGetValue(c, out var rot) ? rot : Quaternion.identity;
                    rt.localScale = Vector3.one;

                    if (startSize.TryGetValue(c, out var size))
                        rt.sizeDelta = size;
                }

                if (!finalIndexByCard.TryGetValue(c, out int targetIndex)) continue;

                AnimateCardFromHandToParentSlot(
                    cardGO,
                    sourceHand,
                    updatedRowGO.transform,
                    targetIndex,
                    finalMeldCards.Count,
                    CardMoveDuration
                );
            }

            selected.Clear();

            StartCoroutine(EndAfterMeldAnim(CardMoveDuration, updatedRowGO.transform, finalMeldCards));
        }
        public IEnumerator AI_DiscardAnimated(int playerIndex, Card card)
        {
            if (card == null)
                yield break;

            if (GM == null || GM.S == null || GM.S.RoundEnded)
                yield break;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                yield break;

            if (GM.S.CurrentPlayerIndex != playerIndex)
                yield break;

            if (!GM.S.Players[playerIndex].Hand.Contains(card))
                yield break;

            if (!GM.CanDiscard(card, out var discardBlockReason))
            {
                AppendLog(discardBlockReason);
                yield break;
            }

            Transform sourceHand = GetHandPanelForPlayer(playerIndex);

            if (sourceHand == null)
                sourceHand = playerIndex == 0 ? HandPanelP1 : HandPanelP2;

            suppressRefresh = true;
            refreshPending = false;

            cardsMovingToDiscard.Add(card);
            cardsForcedToDiscardAnimation.Add(card);

            bool potABefore = GM.S.PotA.Taken;
            bool potBBefore = GM.S.PotB.Taken;

            GM.DiscardSelected(card);

            // This is the important part:
            // remove discarded card from UI order, then animate remaining hand cards
            // into their new slots instead of snapping.
            RemoveCardFromAllUIOrders(card);

            if (playerIndex >= 0 && playerIndex < GM.S.Players.Count)
            {
                AnimateHandToCurrentOrder(
                    sourceHand,
                    playerIndex,
                    GM.S.Players[playerIndex].Hand,
                    CardMoveDuration,
                    card
                );
            }

            RequestCardVisualReconcile(card);

            bool tookPotA = !potABefore && GM.S.PotA.Taken;
            bool tookPotB = !potBBefore && GM.S.PotB.Taken;
            HandlePotAwardVisuals(tookPotA, tookPotB, playerIndex);

            EndSuppressedRefreshWithoutUnlock();

            yield return new WaitForSecondsRealtime(DiscardCurveData.DesiredDuration + 0.15f);

            EndSuppressedRefresh();
        }

        private bool discardEventSubscribed = false;

        private void BindDiscardEvent()
        {
            if (GM == null)
                GM = FindObjectOfType<GameManager>();

            if (GM == null || discardEventSubscribed)
                return;

            GM.CardDiscarded -= OnCardDiscardedByGameManager;
            GM.CardDiscarded += OnCardDiscardedByGameManager;
            discardEventSubscribed = true;
        }

        private void UnbindDiscardEvent()
        {
            if (GM != null)
                GM.CardDiscarded -= OnCardDiscardedByGameManager;

            discardEventSubscribed = false;
        }

        private void OnCardDiscardedByGameManager(int playerIndex, Card card)
        {
            if (card == null || GM == null || GM.S == null)
                return;

            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count)
                return;

            // Manual discard / AI_DiscardAnimated already controls this animation path.
            // This event fallback is for direct GameManager discard, like AI timeout.
            if (cardsMovingToDiscard.Contains(card) || cardsForcedToDiscardAnimation.Contains(card))
                return;

            if (!directDiscardReflowCards.Add(card))
                return;

            StartCoroutine(AnimateDirectDiscardReflowFromGameManager(playerIndex, card));
        }

        private IEnumerator AnimateDirectDiscardReflowFromGameManager(int playerIndex, Card card)
        {
            Transform handPanel = GetHandPanelForPlayer(playerIndex);

            if (handPanel == null)
                handPanel = playerIndex == 0 ? HandPanelP1 : HandPanelP2;

            if (handPanel == null)
            {
                directDiscardReflowCards.Remove(card);
                yield break;
            }

            // Critical:
            // GameManager.DiscardSelected() will call StateChanged after this event.
            // If suppressRefresh is false, Refresh() will snap cards and kill the gap animation.
            suppressRefresh = true;
            refreshPending = false;

            cardsMovingToDiscard.Add(card);
            cardsForcedToDiscardAnimation.Add(card);

            RemoveCardFromAllUIOrders(card);

            if (playerIndex >= 0 && playerIndex < GM.S.Players.Count)
            {
                AnimateHandToCurrentOrder(
                    handPanel,
                    playerIndex,
                    GM.S.Players[playerIndex].Hand,
                    CardMoveDuration,
                    card
                );
            }

            // Move discarded card to discard pile using your existing reconcile path.
            RequestCardVisualReconcile(card);

            yield return new WaitForSecondsRealtime(CardMoveDuration + 0.10f);

            cardsMovingToDiscard.Remove(card);
            cardsForcedToDiscardAnimation.Remove(card);
            directDiscardReflowCards.Remove(card);

            EndSuppressedRefresh();
        }


        public void AnimateMultiplayerCardsToLocalHand(List<Card> cards, string source)
        {
            // Back-compat wrapper. Local player is always screen index 0.
            AnimateMultiplayerCardsToHand(0, cards, source);
        }

        /// <summary>
        /// Generalised version of AnimateMultiplayerCardsToLocalHand. Works for
        /// ANY player index (local or remote). The remote-actor animation pipeline
        /// uses this so the opponent's draw / pickup looks bit-for-bit identical
        /// to what the actor sees locally — same start anchor, same easing curve,
        /// same duration, same final slot landing position.
        /// </summary>
        public void AnimateMultiplayerCardsToHand(int playerIndex, List<Card> cards, string source)
        {
            if (cards == null || cards.Count == 0) return;
            if (GM == null || GM.S == null || GM.S.Players == null || GM.S.Players.Count == 0) return;
            if (playerIndex < 0 || playerIndex >= GM.S.Players.Count) return;

            Transform handPanel = GetHandPanelForPlayer(playerIndex);
            if (handPanel == null) return;

            RectTransform startAnchor = null;

            if (string.Equals(source, "DISCARD", StringComparison.OrdinalIgnoreCase))
                startAnchor = MultiplayerDiscardStartAnchor;
            else
                startAnchor = MultiplayerDrawDeckStartAnchor != null
                    ? MultiplayerDrawDeckStartAnchor
                    : DrawDeckButtonAnchor;

            if (startAnchor == null)
                startAnchor = DrawDeckButtonAnchor;

            var liveHand = GM.S.Players[playerIndex].Hand;
            var uiOrder = GetOrCreateUIHandOrder(playerIndex, liveHand);
            bool faceDown = ShouldShowHandFaceDown(playerIndex);

            // First pass: add the incoming cards to the UI order so the slot-count
            // / slot-index math below reflects the FINAL post-arrival layout.
            foreach (var card in cards)
            {
                if (card == null) continue;
                if (!uiOrder.Contains(card)) uiOrder.Add(card);
            }

            // REFLOW: existing hand cards must slide into their new positions in
            // the larger layout, otherwise a visible gap opens between the old
            // hand cards and the freshly arrived ones. The incoming cards are
            // animated separately below — skip them here.
            var incomingSet = new HashSet<Card>(cards);
            var handRect = handPanel as RectTransform;
            float reflowDuration = MultiplayerDrawAnimDuration > 0f
                ? MultiplayerDrawAnimDuration
                : (DefaultMoveCurveData != null ? DefaultMoveCurveData.DesiredDuration : HandReflowDuration);

            for (int i = 0; i < uiOrder.Count; i++)
            {
                var existing = uiOrder[i];
                if (existing == null) continue;
                if (incomingSet.Contains(existing)) continue;

                var existingGO = GetOrCreateCardGO(existing);
                if (existingGO == null) continue;

                var existingRT = existingGO.GetComponent<RectTransform>();
                if (existingRT == null) continue;
                if (existingRT.parent != handPanel) continue;

                AnimateCardInHandToSlot(existingRT, handRect, i, uiOrder.Count, reflowDuration).Forget();
            }

            // Second pass: animate each incoming card from the source anchor to
            // its final slot in the post-arrival layout.
            foreach (var card in cards)
            {
                if (card == null) continue;

                GameObject go = GetOrCreateCardGO(card);
                if (go == null) continue;

                // Remote players' hands are hidden — show card back during the
                // flight. Local player sees the actual face.
                if (faceDown)
                    SetCardAsBack(go);
                else
                    SetCardAsFront(go, card);

                RectTransform rt = go.GetComponent<RectTransform>();
                if (rt == null) continue;

                int finalIndex = uiOrder.IndexOf(card);
                if (finalIndex < 0)
                    finalIndex = Mathf.Max(0, liveHand.IndexOf(card));

                if (AnimationLayer != null && startAnchor != null)
                {
                    rt.SetParent(AnimationLayer, true);
                    rt.position = startAnchor.position;
                    rt.rotation = startAnchor.rotation;
                    rt.localScale = Vector3.one;
                    rt.sizeDelta = GetHandTargetSize();
                }

                float duration = MultiplayerDrawAnimDuration > 0f
                    ? MultiplayerDrawAnimDuration
                    : DefaultMoveCurveData.DesiredDuration;

                AnimationCurve curve = DefaultMoveCurveData.Curve;

                AnimateCardToHandSlot(
                    go,
                    handPanel,
                    finalIndex,
                    uiOrder.Count,
                    duration,
                    curve
                ).Forget();
            }

            RefreshDeckVisualCount();
        }
        private bool IsSideHandPlayer(int playerIndex)
        {
            if (!Game.Managers.GameModeManager.IsMultiplayer)
                return false;

            return IsFourPlayerLayoutActive() && (playerIndex == 1 || playerIndex == 3);
        }

        private Vector2 GetMultiplayerMeldMovingCardSize()
        {
            Vector2 handSize = GetHandTargetSize();

            if (handSize.x <= 0.01f || handSize.y <= 0.01f)
                handSize = new Vector2(90f, 130f);

            return handSize * Mathf.Clamp(MultiplayerMeldMovingCardScale, 0.35f, 1.25f);
        }

        private Quaternion GetMovingCardStartRotationForPlayer(int playerIndex, RectTransform startAnchor, RectTransform targetHand)
        {
            if (RotateSideHandCardsImmediately && IsSideHandPlayer(playerIndex))
                return GetHandTargetWorldRotation(playerIndex, targetHand);

            if (startAnchor != null)
                return startAnchor.rotation;

            if (targetHand != null)
                return targetHand.rotation;

            return Quaternion.identity;
        }
        public IEnumerator PlayBackendTossAnimation(List<BackendTossVisual> tosses)
        {
            if (tosses == null || tosses.Count == 0)
                yield break;

            openingDealRunning = true;
            SetInputLocked(true);

            SetDeckVisualVisible(true, false);
            UseOpeningDealDeckAsDeckAnchor();
            RefreshDeckVisualCount();

            if (DeckAnchor == null)
            {
                Debug.LogWarning("[UI] Cannot play backend toss — DeckAnchor missing.");
                yield break;
            }

            var spawned = new List<GameObject>();

            foreach (var t in tosses)
            {
                if (t == null || t.card == null)
                    continue;

                RectTransform anchor = GetTossAnchorForPlayer(t.playerIndex);

                if (anchor == null)
                {
                    Debug.LogWarning($"[UI] Missing toss anchor for playerIndex={t.playerIndex}");
                    continue;
                }

                GameObject go = GetOrCreateCardGO(t.card);

                if (go == null)
                    continue;

                go.SetActive(true);
                SetCardAsFront(go, t.card);

                spawned.Add(go);

                AnimateCardFromDeckToAnchor(
                    go,
                    anchor,
                    TossCardMoveDuration,
                    true
                ).Forget();
            }

            yield return new WaitForSecondsRealtime(TossCardMoveDuration);
            yield return new WaitForSecondsRealtime(TossPauseAfterReveal);

            var winner = tosses.FirstOrDefault(t => t != null && t.isWinner);

            if (winner != null)
                AppendLog($"Toss winner: {winner.playerName} with {winner.card}");

            foreach (var go in spawned)
            {
                if (go != null)
                    AnimateAndDestroyTossCard(go, TossDestroyDuration).Forget();
            }

            yield return new WaitForSecondsRealtime(TossDestroyDuration);
            yield return new WaitForSecondsRealtime(TossDestroyPause);
        }

        public class BackendTossVisual
        {
            public int playerIndex;
            public Card card;
            public bool isWinner;
            public string playerName;
        }

    }




}
