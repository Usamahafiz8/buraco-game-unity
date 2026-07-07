using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Buraco;
using Game.WebSocket;
using UnityEngine;
using UnityEngine.SceneManagement;
using GameState = Game.Models.GameState;
using ServerPlayer = Game.Models.PlayerGameState;
using ServerCardData = Game.Models.CardData;
using ConnectionEvent = Game.Models.PlayerConnectionEvent;
using MovePlayed = Game.Models.MovePlayed;
using MoveInvalid = Game.Models.MoveInvalid;
using GameEndEvent = Game.Models.GameEndEvent;
using Game.Models;
using MeldType = Buraco.MeldType;

namespace Game.Managers
{
    /// <summary>
    /// GAME scene only.  Connects server GameState pushes to BuracoGameState/SimpleUIController.
    ///
    /// Opening animation (identical on BOTH screens):
    ///   Uses the game-ID as a deterministic random seed so every client shuffles
    ///   the same deck and sees the same toss/deal sequence.
    ///   After the animation, ApplyServerState() overwrites the local state with the
    ///   server's authoritative cards and a forced UI rebuild ensures clean rendering.
    ///
    /// Ongoing sync:
    ///   Every server push → ApplyServerState → Refresh → NotifyStateChanged.
    ///
    /// Action routing:
    ///   GameManager.DrawFromDeck / DiscardSelected / MeldSelected / AddSelectedToMeld
    ///   all call GameSyncManager API in multiplayer.
    ///   GetCardId / GetMeldId supply the server UUIDs those calls need.
    /// </summary>
    public class MultiplayerBridge : MonoBehaviour
    {
        public static MultiplayerBridge Instance { get; private set; }
        private string _lastAnimatedMoveKey = "";
        private string _discardArrivalRefreshMoveKey = "";
        private bool _suppressAuthoritativeMoveAnimation = false;
        // ── Server ID tables ──────────────────────────────────────────────────
        private static readonly Dictionary<Card, string> _cardIds = new();
        private static readonly Dictionary<Meld, string> _meldIds = new();
        private static readonly Dictionary<string, Card> _serverToLocal = new();
        private Coroutine _localTurnTimeoutWatcherCo;
        private string _localTurnTimeoutWatcherKey;
        private bool _timeoutDiscardSentThisTurn = false;
        private string _timeoutDiscardSentTurnKey = null;

        [Tooltip("Fire slightly before server timeout so client auto-move beats backend turn-skip.")]
        public float TurnTimeoutAutoFireEarlySeconds = 4f;

        [Tooltip("Print timeout watcher diagnostics.")]
        public bool DebugTurnTimeoutAutoPlay = true;

        public static string GetCardId(Card c) =>
            c != null && _cardIds.TryGetValue(c, out var id) ? id : null;
        public static string GetMeldId(Meld m) =>
            m != null && _meldIds.TryGetValue(m, out var id) ? id : null;

        [Header("Player Name Labels (optional — assign in Inspector)")]
        [Tooltip("Text above your hand (bottom of screen)")]
        public TMPro.TMP_Text LocalPlayerNameLabel;
        [Tooltip("Text above opponent's hand (top of screen)")]
        public TMPro.TMP_Text OpponentNameLabel;

        [Header("Auto-Leave On Opponent Abandon")]
        [Tooltip("Scene to load when an opponent quits the game permanently (no reconnect during the server's reconnect window). Must be in Build Settings.")]
        public string MenuSceneName = "Menu";
        [Tooltip("If true, an optional banner / status message is shown on the GameOverPanel before the menu scene loads. Set MenuLoadDelaySeconds to give the player time to read it.")]
        public bool ShowAbandonMessage = true;
        [Tooltip("Seconds to wait before switching scenes after detecting the opponent abandoned.")]
        public float MenuLoadDelaySeconds = 0f;
        private bool _localEndPanelShown = false;
        [Header("End-Of-Match Scoreboard")]
        [Tooltip("Buraco Plus-style scoreboard shown to BOTH players when the match ends (normal finish, resign, or opponent abandon). If left empty, the player is routed straight to the menu scene as before.")]
        public Game.UI.MatchResultPanel MatchResultPanel;
        [Tooltip("Seconds to show the round result screen before dealing the next round.")]
        public float RoundResultHoldSeconds = 10f;

        private bool _abandonRouteInFlight = false;
        // winnerIds from the most recent game:end event. The server awards the win
        // to the remaining team on an abandon, so this is the authoritative
        // "who won" for a forfeit — used to resolve the leave/forfeit result
        // (esp. 2v2, where the client can't tell which teammate left).
        private string[] _lastGameEndWinnerIds;
        // Normal game:end is not the same as abandon/exit. Keep this separate
        // so a completed match can show the result screen and stay in the game
        // scene instead of being treated like a forced lobby return.
        private bool _normalGameEndHandled = false;
        private GameState _pendingStartSnapshot;
        private GameState _pendingTossResult;
        private bool _playedBackendOpeningSequence;
        // ── Reflection fields (read once, reused) ─────────────────────────────
        private FieldInfo _openingDealRunning;
        private FieldInfo _cardViews;
        private FieldInfo _uiHandOrder;
        private FieldInfo _selected;
        private string _lastPotAwardSignature;
        // Previous pot counts, used to detect a pot pickup by a count→0 drop when
        // the backend does NOT send lastMove.potAwarded (fallback animation).
        // -1 = uninitialized (no transition detection on the first state apply).
        private int _prevPotACount = -1;
        private int _prevPotBCount = -1;
        // ── Private state ─────────────────────────────────────────────────────
        private Buraco.GameManager _gm;
        private SimpleUIController _ui;
        private string _localPlayerId;
        // Local player's server seat, captured whenever the local player is id-matched
        // in a full state. The flat game:toss_result carries only seatIndex (no userId),
        // so the toss falls back to this to render from each device's own perspective.
        private int _localSeatIndex = -1;
        private bool _dealStarted;
        private HashSet<string> _lastLocalHandIds = new HashSet<string>();
        private string _pendingAddToMeldId;
        private readonly HashSet<string> _pendingAddToMeldCardIds = new HashSet<string>();
        private float _pendingAddToMeldStartedAt;
        private string _pendingMoveType;
        // ── Unity ─────────────────────────────────────────────────────────────
        private string _pendingMeldTargetId;
        private readonly HashSet<string> _pendingMeldCardIds = new HashSet<string>();
        private bool _pendingMeldIsAddToExisting;
        private float _pendingMeldStartedAt;
        public static string LocalPlayerId =>
    Instance != null ? Instance._localPlayerId : null;
        private bool _backendOpeningDealRunning;
        private bool _backendTossPlayed;
        private bool _backendTossPlaying;
        private bool _screenIsTwoVsTwo = false;
        private int _screenPlayerCount = 2;

        public static bool ScreenIsTwoVsTwo =>
            Instance != null && Instance._screenIsTwoVsTwo;

        public static int ScreenPlayerCount =>
            Instance != null ? Instance._screenPlayerCount : 2;
        private bool _backendDealPlaying;
        private bool _holdingNewRoundStart;
        // Highest round already routed through the result-screen transition, so each
        // round shows the scoreboard at most once — whether the signal arrived via a
        // game:new_round event OR a plain state update that advanced the round. The
        // first active round seen is recorded as a baseline (no scoreboard) so a fresh
        // start / resume never false-triggers. Resets per game (the bridge is recreated
        // on the Game-scene load).
        private int _lastTransitionedRound = 0;
        private bool _roundBaselineSet = false;
        private int _heldNewRoundNumber = -1;
        private GameState _heldNewRoundState;
        private Coroutine _newRoundTransitionCo;
        // Set when the player taps NEXT ROUND on the inter-round scoreboard — ends the
        // result-hold early so the new round deals immediately instead of waiting out
        // RoundResultHoldSeconds. Local to this device (each player can skip their own hold).
        private bool _skipRoundHold = false;
        // Client-side count of rounds that have actually finished (incremented on every
        // real transition). Used as the authoritative "finished round" number for the
        // scoreboard title and the de-dupe baseline, because the server's currentRound
        // can arrive un-incremented in the game:new_round payload — in which case the
        // round-number-based guards (currentRound > 1) all fail and the deal would start
        // with no scoreboard and no hold. The explicit game:new_round EVENT is itself the
        // proof a round ended, so we don't depend on currentRound to trigger the hold.
        private int _clientCompletedRounds = 0;
        // Signature of the last game:new_round we acted on, so a duplicate/re-sent event
        // for the SAME round (reconnect rebroadcast) doesn't replay the scoreboard.
        private string _lastHandledNewRoundKey;
        private int _last75RuleInitializedRound = -1;
        private Coroutine _remoteStateAnimationCo;
        // FIFO of states waiting behind an in-flight remote animation. Fast AI
        // auto-play sends a turn's moves (draw → meld → meld → discard → advance)
        // back-to-back; queuing lets each animation finish instead of the next
        // state cutting it short. CRUCIALLY this queues NON-animating states too
        // (e.g. the turn-advance carrying the final board) so they can't apply the
        // finished board early and make the queued melds snap.
        private struct PendingRemoteState { public GameState state; public bool animate; }
        private readonly System.Collections.Generic.Queue<PendingRemoteState> _remoteAnimQueue =
            new System.Collections.Generic.Queue<PendingRemoteState>();
        private const int RemoteAnimQueueMax = 48;
        private GameState _queuedDealStartState;
        private class PendingMeldAnim
        {
            public int PlayerIndex;
            public int MeldIndex;
            public List<Card> Cards;
        }
        private string _lastKnownTurnPlayerId;
        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }
        [Header("Turn Timer")]
        public TMPro.TMP_Text TurnTimerText;

        [Header("Per-Avatar Turn Timers")]
        [Tooltip("Wire ONE TMP text per screen seat — placed on each player's avatar. " +
                 "Index 0=bottom local, 1=right opponent, 2=top partner, 3=left opponent. " +
                 "On every render only the CURRENT player's seat shows the countdown; the " +
                 "other seats are cleared. Leave entries null for seats that don't exist in " +
                 "your variant (1v1 uses 0 and 2 only). " +
                 "When any of these slots is wired, the legacy side TurnTimerText is suppressed.")]
        public TMPro.TMP_Text[] PerPlayerTurnTimerTexts = new TMPro.TMP_Text[4];

        [Tooltip("Optional. Wire a GameObject per seat (e.g. the timer ring / pill) that should be SHOWN " +
                 "only on the current player's avatar and hidden on everyone else. Indexing matches " +
                 "PerPlayerTurnTimerTexts. Leave entries null to skip toggling for that seat.")]
        public GameObject[] PerPlayerTurnTimerRoots = new GameObject[4];
        [Tooltip("Fallback seconds used if the server state doesn't include a turn duration.")]
        public float DefaultTurnSeconds = 30f;
        private bool _turnTimerRunning = false;
        // Cache the last-rendered timer label/slot so RenderTurnTimer (called every
        // frame) only rewrites the TMP text when the displayed second or active slot
        // actually changes — avoids a per-frame string alloc + TMP mesh re-tessellation.
        private string _lastRenderedTimerLabel = null;
        private int _lastRenderedTimerSlot = -2;
        [Tooltip("On local turn timeout, auto-draw (if needed) then discard a random card to end the turn. Turn this OFF if your server already auto-plays on timeout, to avoid a double move. (Note: this only controls THIS client's local auto-play of YOUR turn; the server still enforces its own turn timeout.)")]
        public bool EnableTurnTimeoutAutoPlay = true;
        [Header("Auto-Play Debug Overlay")]
        [Tooltip("Show an on-screen overlay with a live auto-play On/Off toggle and the consecutive AI auto-turn count per player. Default OFF — its OnGUI/GUILayout runs every frame and allocates GC, so only enable it while testing. (The Next-Round button on the scoreboard works regardless of this flag.)")]
        public bool ShowAutoPlayDebugOverlay = false;
        [Tooltip("Consecutive auto-played turns after which the SERVER is expected to forfeit the inactive player. Used only for the overlay's warning + a console log — the forfeit itself is server-authoritative.")]
        public int AutoPlayForfeitTurns = 12;
        [Tooltip("Enables the per-state [MPBridge VERIFY] diagnostic log. Default OFF — it runs on every applied state and is expensive on device. Only turn on while debugging.")]
        public bool VerboseMpLogging = false;
        // Consecutive auto-played (AI/timeout) turns per server player id. Incremented on
        // an auto turn-ending discard; reset to 0 the moment that player acts manually.
        // Drives the "AI turn N" overlay and flags when the server should have forfeited.
        private readonly Dictionary<string, int> _autoTurnsByPlayer = new Dictionary<string, int>();
        private string _lastCountedMoveKey = "";
        // Realtime instant (Time.realtimeSinceStartup) at which the current turn
        // expires. Driven by a deadline rather than a per-frame decrement so all
        // clients converge on the same countdown.
        private float _turnDeadline = 0f;
        // Identifies the current turn so the timer resets exactly once per turn
        // (not on every state push, which made the two clients diverge).
        private string _timerTurnKey = null;
        private GameState _deferredTurnTimerState = null;
        private string _dealReleasedTimerTurnKey = null;
        // Set when returning from background so the next applied state re-anchors the
        // countdown HARD to the server's authoritative turnTimeRemaining (the server
        // timer kept running while we were suspended; the client must resume to it, not
        // reset to full or keep a stale local value).
        private bool _forceTimerResyncToServer = false;

        // Turn-timeout auto-play state (local player only). On timeout: if we
        // haven't drawn, draw from the deck then discard a random card; if we
        // already drew, just discard a random card.
        private bool _autoDrawTriggeredThisTurn = false;
        private bool _autoDiscardTriggeredThisTurn = false;
        private bool _autoDiscardPending = false;
        private Coroutine _timeoutAutoPlayCo;
        private string _timeoutAutoPlayTurnKey;
        private int _autoDrawStartHandCount = -1;

        [Tooltip("After auto-draw on timeout, wait this long for server state before trying random discard.")]
        public float TimeoutDrawToDiscardWaitSeconds = 3.0f;
        // True once the local player has actually picked a card this turn (drew
        // from deck OR took the discard pile). Detected by the local hand COUNT
        // growing past its turn-start value (robust against card-id/representation
        // changes that happen when the turn flips). Latched for the turn.
        private bool _pickedCardThisTurn = false;
        private string _lastAutoPlayCurrentId = null;
        private int _handCountAtTurnStart = -1;
        private float _lastTimeoutDiagTime = -10f;
        [Tooltip("If the local player hasn't picked a card, auto-draw from the deck this many seconds BEFORE the timer ends — so the draw definitely registers while they still keep the rest of the time to meld/discard.")]
        public float TurnTimeoutAutoDrawLeadSeconds = 2f;

        [Tooltip("Extra HOLD (seconds) after an opponent's meld / add-to-meld animation " +
                 "before the board applies and the next queued move plays. Makes each " +
                 "action prominent during fast AI auto-play (draw → meld → meld → " +
                 "discard) instead of flashing by. ~1.5 reads well; set 0 to disable.")]
        public float RemoteMeldActionHoldSeconds = 0.75f;

        [Tooltip("Extra HOLD (seconds) after an opponent's draw / take-discard / discard " +
                 "animation, so non-meld auto-play actions are also clearly visible.")]
        public float RemoteActionHoldSeconds = 0.3f;

        [Tooltip("Minimum visible pause after each server AI / timeout auto-play move " +
                 "before the next queued auto move starts. Keeps rapid draw -> meld -> " +
                 "add -> discard bursts from visually collapsing into one board snap.")]
        public float AutoMoveInterMoveDelaySeconds = 0.3f;

        [Header("Reconnection")]
        [Tooltip("Seconds a dropped connection has to recover before the match is ended for everyone.")]
        public float ReconnectTimeoutSeconds = 10f;
        [Tooltip("Don't flash 'Reconnecting' for blips shorter than this (seconds).")]
        public float ReconnectShowDelaySeconds = 0.5f;
        [Tooltip("Optional overlay shown while reconnecting. Make it a full-screen raycast blocker so the player can't touch the board. If empty, only the toast + input lock are used.")]
        public GameObject ReconnectingOverlay;
        [Tooltip("Optional text on the reconnecting overlay.")]
        public TMPro.TMP_Text ReconnectingText;

        private bool _reconnecting;
        private float _disconnectedFor;
        private bool _hasAppliedFirstState;

        [Tooltip("How many times to try to reconnect a dropped socket during a match " +
                 "before giving up and ending the match for everyone (the dropped " +
                 "player leaves → server forfeits them → opponent wins).")]
        public int MaxReconnectAttempts = 3;
        [Tooltip("Seconds between reconnect attempts. 3 attempts × this ≈ the total " +
                 "reconnect window before the match ends.")]
        public float ReconnectAttemptIntervalSeconds = 3f;
        private int _reconnectAttempts;
        private float _lastReconnectAttemptAt;

        private static readonly HashSet<Card> _serverHiddenCards = new HashSet<Card>();
        private string _lastAppliedMoveSource;
        private HashSet<string> _lastDiscardIds = new HashSet<string>();
        private bool _discardTrackerReady = false;
        private string _handArrivalRefreshMoveKey = "";
        private Coroutine _turnAutoStepCo;
        private string _turnAutoStepKey;

        private bool _turnAutoDrawSentThisTurn = false;
        private bool _turnAutoDiscardSentThisTurn = false;
        private int _turnAutoStartHandCount = -1;

        // True while it IS the local player's turn. Used to detect the turn ENDING
        // (often via timeout auto-play) so we can restore any optimistically-staged
        // meld cards the server reverted — otherwise they stay stranded on a meld
        // row and can't be selected (reported bug).
        private bool _localTurnWasActive = false;

        [Header("Turn Auto Play Timing")]
        [Tooltip("DEPRECATED — no longer used. The local auto-play no longer fires at a fixed " +
                 "second of the turn; it only engages AFTER the timer runs out (see " +
                 "TurnTimeoutAutoPlayGraceSeconds).")]
        public float AutoDrawAtTurnSecond = 25f;

        [Tooltip("Send discard just before server's 30s timeout so backend does not reject as NOT_YOUR_TURN.")]
        public float AutoDiscardAtTurnSecond = 29.75f;

        [Tooltip("If draw packet is slow, wait this long for hand count to increase before discarding.")]
        public float AutoDrawConfirmGraceSeconds = 2.0f;

        [Tooltip("Client SAFETY NET only: seconds to wait PAST the turn deadline for the server " +
                 "to auto-play a timed-out turn before the client completes it. The active player " +
                 "keeps their ENTIRE turn — nothing auto-plays before the timer reaches 0.")]
        public float TurnTimeoutAutoPlayGraceSeconds = 3f;
        public static bool IsServerHiddenCard(Card c)
        {
            return c != null && _serverHiddenCards.Contains(c);
        }
        private HashSet<string> GetLocalHandIds(GameState state)
        {
            var ids = new HashSet<string>();

            if (state == null)
                return ids;

            var hand = state.localHand;

            if (hand == null || hand.Length == 0)
            {
                var ordered = OrderLocalFirst(state.players);
                var localPlayer = ordered.FirstOrDefault(p =>
                    p != null &&
                    (
                        p.PlayerId == _localPlayerId ||
                        p.id == _localPlayerId ||
                        p.userId == _localPlayerId ||
                        p.playerId == _localPlayerId
                    )
                );

                if (localPlayer != null)
                    hand = localPlayer.hand ?? localPlayer.parsedHand;
            }

            if (hand != null)
            {
                foreach (var c in hand)
                {
                    if (c != null && !string.IsNullOrEmpty(c.id))
                        ids.Add(c.id);
                }
            }

            return ids;
        }
        private bool IsLocalServerPlayer(PlayerGameState sp)
        {
            if (sp == null)
                return false;

            if (!string.IsNullOrEmpty(_localPlayerId) &&
                (sp.PlayerId == _localPlayerId ||
                 sp.id == _localPlayerId ||
                 sp.userId == _localPlayerId ||
                 sp.playerId == _localPlayerId))
                return true;

            // Flat game:toss_result players have only { playerId, seatIndex } and no
            // id/userId that matches the connect-ack id. For those entries only, match
            // by the local seat captured from an earlier full state — otherwise both
            // devices would fall through to raw server order and show the same card at
            // the bottom. Full-state players always carry id/userId, so this never
            // triggers for them and their matching is unchanged.
            if (_localSeatIndex >= 0 &&
                sp.seatIndex >= 0 &&
                sp.seatIndex == _localSeatIndex &&
                string.IsNullOrEmpty(sp.id) &&
                string.IsNullOrEmpty(sp.userId))
                return true;

            return false;
        }
        private void StopTurnAutoStepRoutine()
        {
            _turnAutoStepKey = null;

            if (_turnAutoStepCo != null)
            {
                StopCoroutine(_turnAutoStepCo);
                _turnAutoStepCo = null;
            }

            _autoDiscardPending = false;
            _timeoutAutoPlayTurnKey = null;
            _autoDrawStartHandCount = -1;
        }
        private IEnumerator TurnAutoStepRoutine(string turnKey, float turnSeconds, int startHandCount)
        {
            _turnAutoStepKey = turnKey;
            _turnAutoStartHandCount = startHandCount;
            _turnAutoDrawSentThisTurn = false;
            _turnAutoDiscardSentThisTurn = false;

            float startTime = Time.realtimeSinceStartup;

            // Give the local player their ENTIRE turn — nothing auto-plays before
            // the timer hits 0. The server auto-plays a timed-out turn; this client
            // step is a SAFETY NET that only engages a short grace AFTER the
            // deadline, and only if the server still hasn't taken over.
            //
            // (Previously this drew at a hardcoded AutoDrawAtTurnSecond = 25s, so on
            // a 60s turn the AI took a card with ~35s still on the clock — the
            // reported "AI takes a card before my time is up" bug.)
            float fireAt = Mathf.Max(0.5f, turnSeconds) + Mathf.Max(0f, TurnTimeoutAutoPlayGraceSeconds);

            Debug.Log(
                $"[MPBridge] Turn auto-step SAFETY NET armed key={turnKey} " +
                $"fireAt={fireAt:F2}s (turn={turnSeconds:F2}s + grace) startHand={startHandCount}"
            );

            // Wait until the deadline has fully passed (plus grace). Normally the
            // server auto-plays the timed-out turn well before this, which flips the
            // turn and makes IsLocalTurnActive() false — cancelling us here so the
            // client never acts on its own.
            while (Time.realtimeSinceStartup - startTime < fireAt)
            {
                if (_turnAutoStepKey != turnKey || !IsLocalTurnActive())
                {
                    Debug.Log($"[MPBridge] Turn auto-step cancelled — turn changed / server took over. key={turnKey}");
                    yield break;
                }

                yield return null;
            }

            if (_turnAutoStepKey != turnKey || !IsLocalTurnActive())
                yield break;

            // Still our turn well past the deadline and the server never stepped in
            // — complete the turn so the match can't stall. ExecuteTurnTimeoutAutoPlay
            // draws first if no card was picked, then discards (and no-ops if the
            // turn already moved on).
            Debug.LogWarning(
                $"[MPBridge] Turn deadline elapsed and the server didn't auto-play — " +
                $"client completing the timed-out turn. key={turnKey}");

            ExecuteTurnTimeoutAutoPlay(turnKey);
        }

        // Re-arms the local turn-timeout auto-play safety net to a NEW remaining time
        // WITHOUT changing the turn. Used when the server resets the turn timer mid-turn
        // (e.g. after taking a pot pushes a refreshed, larger turnTimeRemaining): the
        // safety net was armed once at turn start, so without rearming it still fires at
        // the original deadline and auto-discards by the previous timer, not the new one.
        private void RearmLocalAutoStep(float seconds)
        {
            if (_turnAutoStepCo == null || !IsLocalTurnActive())
                return;

            string key = _turnAutoStepKey; // preserve this turn's key (StopTurnAutoStepRoutine clears it)

            Debug.Log($"[MPBridge] Mid-turn timer reset — rearming local auto-play to {seconds:F2}s. key={key}");

            StopTurnAutoStepRoutine();
            _turnAutoStepCo = StartCoroutine(TurnAutoStepRoutine(key, seconds, GetLocalHandCount()));
        }

        private int PositiveSeatDistance(int fromSeat, int toSeat)
        {
            if (fromSeat < 0 || toSeat < 0)
                return 999;

            return (toSeat - fromSeat + 4) % 4;
        }

        private int GetScreenIndexForPlayerId(List<PlayerGameState> ordered, string playerId)
        {
            if (ordered == null || string.IsNullOrEmpty(playerId))
                return -1;

            for (int i = 0; i < ordered.Count; i++)
            {
                var p = ordered[i];

                if (p == null)
                    continue;

                if (p.PlayerId == playerId ||
                    p.id == playerId ||
                    p.userId == playerId ||
                    p.playerId == playerId)
                {
                    return i;
                }
            }

            return -1;
        }
        private HashSet<string> GetDiscardIds(GameState state)
        {
            var ids = new HashSet<string>();

            if (state == null)
                return ids;

            if (state.discardPile != null && state.discardPile.Length > 0)
            {
                foreach (var c in state.discardPile)
                {
                    if (c != null && !string.IsNullOrEmpty(c.id))
                        ids.Add(c.id);
                }

                return ids;
            }

            var top = state.TopDiscard;
            if (top != null && !string.IsNullOrEmpty(top.id))
                ids.Add(top.id);

            return ids;
        }
        private Card CreateServerHiddenCard()
        {
            var c = new Card(Suit.None, Rank.Joker);
            _serverHiddenCards.Add(c);
            return c;
        }
        private bool HasPendingAddToMeld()
        {
            return !string.IsNullOrEmpty(_pendingAddToMeldId) &&
                   _pendingAddToMeldCardIds.Count > 0;
        }

        private bool ServerStateContainsPendingAdd(GameState state)
        {
            if (state == null || !HasPendingAddToMeld())
                return false;

            IEnumerable<MeldData> melds = Enumerable.Empty<MeldData>();

            if (state.localMelds != null)
                melds = melds.Concat(state.localMelds);

            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    if (p?.melds != null)
                        melds = melds.Concat(p.melds);
                }
            }

            var target = melds.FirstOrDefault(m => m != null && m.id == _pendingAddToMeldId);

            if (target?.cards == null)
                return false;

            var serverCardIds = new HashSet<string>(
                target.cards
                    .Where(c => c != null && !string.IsNullOrEmpty(c.id))
                    .Select(c => c.id)
            );

            return _pendingAddToMeldCardIds.All(id => serverCardIds.Contains(id));
        }

        private bool ServerStateStillHasPendingCardsInHand(GameState state)
        {
            if (state == null || !HasPendingAddToMeld())
                return false;

            var hand = state.localHand;

            if (hand == null)
                return false;

            return hand.Any(c =>
                c != null &&
                !string.IsNullOrEmpty(c.id) &&
                _pendingAddToMeldCardIds.Contains(c.id));
        }

        private void ClearPendingAddToMeld()
        {
            if (HasPendingAddToMeld())
                Debug.Log("[MPBridge] Pending AddToMeld cleared");

            _pendingAddToMeldId = null;
            _pendingAddToMeldCardIds.Clear();
            _pendingAddToMeldStartedAt = 0f;
        }

        private bool ShouldIgnoreStaleStateDuringPendingAdd(GameState state)
        {
            if (!HasPendingAddToMeld())
                return false;

            // If backend confirmed the card is in the meld, accept state.
            if (ServerStateContainsPendingAdd(state))
            {
                ClearPendingAddToMeld();
                return false;
            }

            // If the LOCAL player's turn has ENDED in this state (e.g. a timeout
            // auto-discard advanced the turn), the add was never committed in time — stop
            // ignoring states. Accept the authoritative state so the un-committed cards
            // return to the HAND MODEL (not just visually); otherwise the revert is dropped
            // for the whole 2s grace and the returned run cards stay out of the hand model,
            // so CanSelectHandCard (which requires hand.Contains) leaves them unselectable.
            string pendingAddCurrentId = ResolveCurrentPlayerId(state);
            bool localTurnEnded =
                !string.IsNullOrEmpty(pendingAddCurrentId) &&
                !string.IsNullOrEmpty(_localPlayerId) &&
                pendingAddCurrentId != _localPlayerId;

            if (localTurnEnded)
            {
                Debug.Log("[MPBridge] Pending AddToMeld — local turn ended; accepting authoritative state so the un-committed cards return to the hand.");
                ClearPendingAddToMeld();
                return false;
            }

            // If state still says pending card is in hand, and it arrived soon after our emit,
            // this is probably an older state update. Ignore to avoid snapping card back.
            bool stillInHand = ServerStateStillHasPendingCardsInHand(state);
            bool withinGraceWindow = Time.realtimeSinceStartup - _pendingAddToMeldStartedAt < 2.0f;

            if (stillInHand && withinGraceWindow)
            {
                Debug.LogWarning(
                    $"[MPBridge] Ignoring stale state during pending AddToMeld. " +
                    $"meldId={_pendingAddToMeldId} cards=[{string.Join(",", _pendingAddToMeldCardIds)}]"
                );

                return true;
            }

            // If timeout passed and server still did not confirm, accept server state and rollback.
            if (!withinGraceWindow)
            {
                Debug.LogWarning("[MPBridge] Pending AddToMeld timed out. Accepting server rollback.");
                ClearPendingAddToMeld();
            }

            return false;
        }

        private void Start()
        {
            if (!GameModeManager.IsMultiplayer)
            {
                enabled = false;
                return;
            }

            _gm = FindFirstObjectByType<Buraco.GameManager>();
            _ui = FindFirstObjectByType<SimpleUIController>();
            RefreshLocalPlayerId();

            if (_gm == null) { Debug.LogError("[MPBridge] GameManager not found"); return; }
            if (_ui == null) { Debug.LogError("[MPBridge] SimpleUIController not found"); return; }

            CacheReflectionFields();

            FindFirstObjectByType<BuracoAIController>()?.SetAIEnabled(false);

            HideSetupPanel();
            _gm.InputLocked = true;
            GameSyncManager.Instance.OnStartSnapshot += OnStartSnapshot;
            GameSyncManager.Instance.OnTossResult += OnTossResult;
            GameSyncManager.Instance.OnDealStart += OnDealStart;
            GameSyncManager.Instance.OnStateSync += OnStateSync;
            GameSyncManager.Instance.OnStateUpdated += OnServerState;
            GameSyncManager.Instance.OnNewRound += OnNewRoundFromServer;
            GameSyncManager.Instance.OnPlayerConnectionChanged += OnPlayerConnect;
            GameSyncManager.Instance.OnMovePlayed += OnMovePlayed;
            GameSyncManager.Instance.OnMoveInvalid += OnMoveInvalid;
            GameSyncManager.Instance.OnGameEnded += OnGameEnded;
            GameSyncManager.Instance.OnPeerAbandoned += OnPeerAbandoned;

            // NEXT ROUND button on the inter-round scoreboard → skip the result hold.
            if (MatchResultPanel != null)
                MatchResultPanel.OnNextRoundRequested += SkipRoundHold;

            // Persist gameId so the socket can reconnect after a crash
            UnityEngine.PlayerPrefs.SetString("activeGameId", GameModeManager.ActiveGameId ?? "");
            UnityEngine.PlayerPrefs.Save();

            // Use cached state if it arrived before the scene finished loading
            if (GameSyncManager.Instance != null &&
     GameSyncManager.Instance.ActiveGameId != GameModeManager.ActiveGameId &&
     !string.IsNullOrEmpty(GameModeManager.ActiveGameId))
            {
                Debug.LogWarning(
                    $"[MPBridge] GameSync active game mismatch on scene start. " +
                    $"GameSync={GameSyncManager.Instance.ActiveGameId} " +
                    $"GameMode={GameModeManager.ActiveGameId}. Rebinding."
                );

                GameSyncManager.Instance.StartGame(GameModeManager.ActiveGameId);
            }

            var cached = GameSyncManager.Instance.CurrentState;

            if (cached != null && IsGameActive(cached) && IsStateForCurrentGame(cached))
            {
                Debug.Log("[MPBridge] Using cached state from GameSyncManager");
                OnServerState(cached);
            }
            else
            {
                StartCoroutine(FetchUntilReady());
            }

            Debug.Log($"[MPBridge] Active  localId={_localPlayerId}  gameId={GameModeManager.ActiveGameId}");
        }

        private void OnDestroy()
        {
            if (GameSyncManager.Instance != null)
            {
                GameSyncManager.Instance.OnStartSnapshot -= OnStartSnapshot;
                GameSyncManager.Instance.OnTossResult -= OnTossResult;
                GameSyncManager.Instance.OnDealStart -= OnDealStart;
                GameSyncManager.Instance.OnStateSync -= OnStateSync;
                GameSyncManager.Instance.OnStateUpdated -= OnServerState;
                GameSyncManager.Instance.OnNewRound -= OnNewRoundFromServer;
                GameSyncManager.Instance.OnPlayerConnectionChanged -= OnPlayerConnect;
                GameSyncManager.Instance.OnMovePlayed -= OnMovePlayed;
                GameSyncManager.Instance.OnMoveInvalid -= OnMoveInvalid;
                GameSyncManager.Instance.OnGameEnded -= OnGameEnded;
                GameSyncManager.Instance.OnPeerAbandoned -= OnPeerAbandoned;
            }

            if (MatchResultPanel != null)
                MatchResultPanel.OnNextRoundRequested -= SkipRoundHold;

            ClearIdTables();
        }

        // Graceful-quit hook. When the user closes the app (or hits Stop in
        // Editor) while inside an active game, synchronously flush
        // game:leave AND tear down the socket so the other player gets a
        // fast notification instead of waiting for the server's TCP
        // keepalive timeout (~30s). The remote side of this — receiving
        // the disconnect and bouncing the remaining player back to the
        // lobby — is already wired through GameSyncManager.OnPeerAbandoned
        // → MultiplayerBridge.OnPeerAbandoned.
        //
        // Reliability matrix:
        //   * Editor → Mobile  : OnApplicationQuit fires on Stop, this
        //     blocks for a few hundred ms to flush bytes, mobile peer is
        //     notified within ~1–3s via OnPeerAbandoned.
        //   * Mobile → Editor  : OnApplicationQuit is unreliable on mobile
        //     (OS may hard-kill the process). The OnApplicationPause(true)
        //     fallback below catches the more common "user swipes app away"
        //     path. If even that doesn't run, the server's TCP keepalive
        //     eventually detects the drop and the editor peer abandons
        //     after the normal reconnect window.
        private void OnApplicationQuit()
        {
            Debug.Log("[MPBridge] Application quit/background lifecycle: not sending game:leave.");
        }

        // Some mobile OS / Unity combinations skip OnApplicationQuit entirely
        // when the app is swiped away from the recents list. They DO call
        // OnApplicationPause(true) right before the process is suspended /
        // killed though, so we use that as a secondary close hook. We only
        // emit the leave if the pause persists for long enough that the
        // player is clearly gone (not just a quick notification overlay) —
        // see the delayed coroutine.
        private bool _pendingMobileBackgroundLeave = false;
        private Coroutine _mobileBackgroundLeaveCo;

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                _pendingMobileBackgroundLeave = false;
            }
            else
            {
                _pendingMobileBackgroundLeave = false;
                if (_mobileBackgroundLeaveCo != null)
                {
                    StopCoroutine(_mobileBackgroundLeaveCo);
                    _mobileBackgroundLeaveCo = null;
                }

                // Re-anchor the turn timer to the server's authoritative remaining when
                // the refreshed state lands (set BEFORE the fetch so it's consumed by the
                // resulting state apply).
                _forceTimerResyncToServer = true;

                _ = GameSyncManager.Instance?.ReconnectAsync();
                _ = GameSyncManager.Instance?.FetchStateAsync();
            }
        }

        // Some platforms deliver only OnApplicationFocus (not OnApplicationPause) when
        // returning from background. Flag a timer resync here too; GameSyncManager already
        // owns the focus→refetch, so this only marks intent — the next applied state
        // re-anchors the countdown to the server's turnTimeRemaining.
        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && GameModeManager.IsMultiplayer)
                _forceTimerResyncToServer = true;
        }

        // After this many seconds backgrounded, assume the user closed the
        // app and emit the leave to free the peer's session. 10 seconds is
        // the product-side rule: paused < 10s == "glanced at a notification,
        // came back" (no penalty, no leave), paused ≥ 10s == "they're gone,
        // end the match for the other player too".
        //
        // The leave path here (ForceGracefulGameLeave →
        // LeaveGameSyncAndDisconnect) emits game:leave to the server, which
        // — in 1v1 — triggers gateway.handleDisconnect → abandonGame() and
        // fires game:end (reason=player_abandoned) to the remaining peer.
        // Player 2 then auto-routes to the menu via OnGameEnded above.
        [SerializeField] private float _mobileBackgroundLeaveAfterSeconds = 10f;

        private System.Collections.IEnumerator MobileBackgroundLeaveCoroutine()
        {
            yield return new UnityEngine.WaitForSecondsRealtime(
                Mathf.Max(1f, _mobileBackgroundLeaveAfterSeconds)
            );

            if (!_pendingMobileBackgroundLeave)
                yield break;

            _pendingMobileBackgroundLeave = false;
            ForceGracefulGameLeave("OnApplicationPause-timeout", routeOut: true);
        }

        private void ForceGracefulGameLeave(string source, bool routeOut = false)
        {
            string activeGameId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.ActiveGameId
                : null;

            if (string.IsNullOrEmpty(activeGameId))
                return;

            if (GameSocketClient.Instance != null)
            {
                try
                {
                    GameSocketClient.Instance.LeaveGameSyncAndDisconnect(activeGameId);
                }
                catch
                {
                    // Best-effort — socket may already be torn down.
                }
            }

            // When we leave because the app stayed backgrounded too long, the
            // match is over for us. Tear down the local game and return to the
            // table list so this device doesn't keep showing a match it has
            // already left server-side (the "game still going on iPhone" bug).
            if (routeOut && !_abandonRouteInFlight)
            {
                _abandonRouteInFlight = true;

                if (_gm != null)
                {
                    if (_gm.S != null)
                        _gm.S.RoundEnded = true;

                    _gm.InputLocked = true;
                    _gm.NotifyStateChanged();
                }

                StopTurnTimer();
                StartCoroutine(RouteToMenuAfterDelay(0f));
            }
        }

        // ── Reflection cache ──────────────────────────────────────────────────

        private void CacheReflectionFields()
        {
            const BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
            const BindingFlags pub = BindingFlags.Public | BindingFlags.Instance;
            var t = typeof(SimpleUIController);

            _openingDealRunning = t.GetField("openingDealRunning", priv);
            _cardViews = t.GetField("cardViews", priv);
            _uiHandOrder = t.GetField("uiHandOrder", priv);
            _selected = t.GetField("selected", priv);
        }

        private bool IsDealAnimating() => _openingDealRunning?.GetValue(_ui) is true;

        private bool IsOpeningDealBlockingTurnTimer()
        {
            return _backendOpeningDealRunning ||
                   _backendDealPlaying ||
                   _backendTossPlaying ||
                   _queuedDealStartState != null ||
                   IsDealAnimating();
        }

        // True while a remote / auto-play move animation is still playing (the
        // remote-anim queue is draining). The next player's turn timer is HELD until
        // this clears, so a player never loses time watching the opponent's / AI's
        // autoplay animate — the timer starts fresh only once the animation finishes.
        private bool IsRemoteAnimationBlockingTurnTimer()
        {
            return _remoteStateAnimationCo != null ||
                   (_remoteAnimQueue != null && _remoteAnimQueue.Count > 0);
        }

        /// <summary>
        /// Clears BOTH layers of input locking:
        ///   1. GameManager.InputLocked  → drives MultiplayerInputBlocker overlay
        ///   2. SimpleUIController's internal lock → left true after the deal animation
        /// </summary>
        // MultiplayerBridge.cs

        private void UnlockInput(bool myTurn)
        {
            if (_gm == null || _ui == null)
                return;

            _gm.InputLocked = !myTurn;

            var setInputLockedMethod = typeof(SimpleUIController)
                .GetMethod(
                    "SetInputLocked",
                    BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new[] { typeof(bool) },
                    null
                );

            setInputLockedMethod?.Invoke(_ui, new object[] { !myTurn });

            // IMPORTANT:
            // Force buttons/raycast states to refresh immediately.
            // Otherwise server may say myTurn=True but UI buttons stay disabled.
            var refreshInputMethod = typeof(SimpleUIController)
                .GetMethod(
                    "RefreshInputInteractivity",
                    BindingFlags.NonPublic | BindingFlags.Instance
                );

            refreshInputMethod?.Invoke(_ui, null);

            // IMPORTANT:
            // Refresh MultiplayerInputBlocker / UI listeners.
            _gm.NotifyStateChanged();

            Debug.Log($"[MPBridge] Input lock updated — myTurn={myTurn}");
        }
        private string ResolveCurrentPlayerId(GameState state)
        {
            if (state == null) return "";

            if (!string.IsNullOrEmpty(state.currentPlayerId))
                return state.currentPlayerId;

            if (!string.IsNullOrEmpty(_lastKnownTurnPlayerId))
                return _lastKnownTurnPlayerId;

            if (state.turnOrder != null &&
                state.currentTurnIndex >= 0 &&
                state.currentTurnIndex < state.turnOrder.Length)
            {
                return state.turnOrder[state.currentTurnIndex];
            }

            return "";
        }
        // ── Setup panel ───────────────────────────────────────────────────────
        private void RefreshLocalPlayerId()
        {
            string socketId = Game.WebSocket.GameSocketClient.Instance?.ConnectedUserId;
            string syncId = GameSyncManager.Instance?.LocalPlayerId;
            string authId = Auth.AuthManager.Instance?.CurrentUser?.id;

            // Most trusted: socket connect_ack.
            if (!string.IsNullOrEmpty(socketId))
            {
                _localPlayerId = socketId;
                return;
            }

            // Second: GameSyncManager, if socket already passed it there.
            if (!string.IsNullOrEmpty(syncId))
            {
                _localPlayerId = syncId;
                return;
            }

            // Last fallback only.
            if (!string.IsNullOrEmpty(authId))
            {
                _localPlayerId = authId;
                return;
            }

            Debug.LogError("[MPBridge] Could not resolve local player id.");
        }
        private void HideSetupPanel()
        {
            FindFirstObjectByType<Buraco.MatchSetupUI>()?.SetupPanel?.SetActive(false);
            (typeof(SimpleUIController)
                .GetField("SetupPanel", BindingFlags.Public | BindingFlags.Instance)
                ?.GetValue(_ui) as GameObject)?.SetActive(false);

            _gm.S = new BuracoGameState();
            _gm.S.Rules.Version = GameVersion.Classic;
            _gm.S.Phase = TurnPhase.MustDrawOrTakeDiscard;
            _gm.S.Deck = new Deck(new List<Card>());
            _gm.S.Players.Add(new Buraco.PlayerState("You"));
            _gm.S.Players.Add(new Buraco.PlayerState("Opponent"));
        }

        // ── Fetch loop ────────────────────────────────────────────────────────

        private IEnumerator FetchUntilReady()
        {
            yield return null;
            var wait = new WaitForSeconds(2f);
            string gameId = GameModeManager.ActiveGameId;

            for (int i = 0; i < 30 && !_dealStarted; i++)
            {
                // 1. Poll REST in case state appeared there
                _ = GameSyncManager.Instance.FetchStateAsync();

                // 2. Re-emit game:join every 4 s so the server re-sends game:state
                //    (handles the case where the socket event fired before scene load)
                if (i % 2 == 0 && !string.IsNullOrEmpty(gameId))
                {
                    Debug.Log($"[MPBridge] Re-emitting game:join to request state — attempt {i + 1}");
                    var socket = GameSocketClient.Instance;
                    if (socket != null) socket.JoinGame(gameId);
                }

                yield return wait;
            }

            if (!_dealStarted)
                Debug.LogError("[MPBridge] Game state never arrived after 60 s. " +
                               "Check backend: GET /v1/game/{id}/state should return players with handCount > 0.");
        }

        // ── Server state entry point ──────────────────────────────────────────
        private void OnStartSnapshot(GameState state)
        {
            if (state == null) return;

            Debug.Log("[MPBridge] start_snapshot received");
            UpdateScreenLayoutFromState(state);

            _pendingStartSnapshot = state;

            // Build seats/names only. Do not apply hand yet.
            ApplySeatSnapshot(state);
        }

        private void OnTossResult(GameState state)
        {
            if (state == null)
                return;

            UpdateScreenLayoutFromState(state);
            Debug.Log("[MPBridge] toss_result received");
            _pendingTossResult = state;

            if (_backendTossPlayed || _backendTossPlaying)
                return;

            StartCoroutine(PlayBackendTossSequence(state));
        }

        private void OnDealStart(GameState state)
        {
            if (state == null)
                return;
            UpdateScreenLayoutFromState(state);

            Debug.Log("[MPBridge] deal_start received");

            // A round-result scoreboard is being held. If the server drives the next
            // round's deal via deal_start (instead of the deal that NewRoundTransitionCo
            // runs after the hold), capture it and let the transition own the deal so the
            // cards don't fly out underneath the scoreboard.
            if (_holdingNewRoundStart)
            {
                Debug.Log("[MPBridge] deal_start held — round-result scoreboard is showing; transition will deal after the hold.");
                _heldNewRoundState = state;
                return;
            }

            // Resuming into an already-in-progress game (e.g. reconnect after the
            // screen locked) — the deal already happened, so DON'T replay the opening
            // animation if the server re-sends deal_start; just sync the board.
            if (_playedBackendOpeningSequence || ResumingIntoInProgressGame(state))
            {
                Debug.Log("[MPBridge] deal_start ignored — deal already done / resuming in-progress game; syncing instead.");
                _dealStarted = true;
                _playedBackendOpeningSequence = true;
                StartCoroutine(DealThenSync(state));
                return;
            }

            if (!_dealStarted)
                _dealStarted = true;

            // If toss is still animating, do not start deal yet.
            if (_backendTossPlaying)
            {
                Debug.Log("[MPBridge] deal_start queued until toss animation completes");
                _queuedDealStartState = state;
                return;
            }

            if (_backendDealPlaying)
            {
                Debug.Log("[MPBridge] deal_start ignored — deal animation already running");
                return;
            }

            // deal_start arrived but the opening toss never played — its live event was
            // missed before this scene subscribed. Route through the opening path, which
            // captures our seat (ApplySeatSnapshot), replays the buffered toss, and then
            // always deals — so the toss is never skipped or shown after the cards.
            if (!_backendTossPlayed && !_backendTossPlaying)
            {
                var bufferedToss = GameSyncManager.Instance?.LastTossResult;

                if (bufferedToss != null && bufferedToss.toss != null && !bufferedToss.toss.isTie)
                {
                    Debug.Log("[MPBridge] deal_start before toss — replaying buffered toss, then dealing");
                    StartCoroutine(PlayBackendOpeningFromState(state));
                    return;
                }
            }

            StartCoroutine(PlayBackendDealSequence(state));
        }
        private IEnumerator PlayBackendOpeningFromState(GameState state)
        {
            if (state == null)
                yield break;
            UpdateScreenLayoutFromState(state);
            Debug.Log("[MPBridge] Playing backend opening from full state");

            ApplySeatSnapshot(state);

            // Prefer this state's toss; otherwise replay the buffered toss_result, whose
            // live event likely fired before this scene subscribed (CurrentState has since
            // been overwritten by deal_start). ApplySeatSnapshot above already captured our
            // seat, so the flat buffered toss still renders from our perspective.
            GameState tossState =
                state.toss != null ? state : GameSyncManager.Instance?.LastTossResult;

            if (!_backendTossPlayed && tossState != null && tossState.toss != null && !tossState.toss.isTie)
                yield return StartCoroutine(PlayBackendTossSequence(tossState));

            yield return StartCoroutine(PlayBackendDealSequence(state));
        }
        private IEnumerator PlayBackendTossSequence(GameState state)
        {
            if (state == null || state.toss == null || state.toss.players == null)
                yield break;

            // A TIE has no winner to show. The server re-tosses on a tie and sends
            // another toss_result, so DON'T display this one — otherwise we'd flash a
            // winner-less toss AND latch _backendTossPlayed (line below), which would
            // hide the decisive re-toss. Skip and wait for the deciding toss so the
            // player only ever sees one toss, with a clear winner.
            if (state.toss.isTie)
            {
                Debug.Log("[MPBridge] Toss is a TIE — skipping display; awaiting the decisive re-toss.");
                yield break;
            }

            RefreshLocalPlayerId();

            var ordered = OrderLocalFirst(state.players);

            if (ordered == null || ordered.Count == 0)
            {
                Debug.LogWarning("[MPBridge] Cannot play toss animation — no ordered players.");
                yield break;
            }

            var tossVisuals = new List<SimpleUIController.BackendTossVisual>();

            for (int screenIndex = 0; screenIndex < ordered.Count; screenIndex++)
            {
                var sp = ordered[screenIndex];

                if (sp == null)
                    continue;

                var tossPlayer = state.toss.players.FirstOrDefault(tp =>
                    tp != null &&
                    (
                        tp.playerId == sp.PlayerId ||
                        tp.playerId == sp.id ||
                        tp.playerId == sp.userId ||
                        tp.seatIndex == sp.seatIndex
                    )
                );

                if (tossPlayer == null || tossPlayer.card == null)
                {
                    Debug.LogWarning(
                        $"[MPBridge] Missing toss card for screenIndex={screenIndex} " +
                        $"player={sp.PlayerId} seat={sp.seatIndex}"
                    );
                    continue;
                }

                Card card = GetOrMap(tossPlayer.card);

                bool isWinner =
                    !string.IsNullOrEmpty(state.toss.winnerPlayerId) &&
                    (
                        state.toss.winnerPlayerId == sp.PlayerId ||
                        state.toss.winnerPlayerId == sp.id ||
                        state.toss.winnerPlayerId == sp.userId
                    );

                bool isLocal = IsLocalServerPlayer(sp);

                tossVisuals.Add(new SimpleUIController.BackendTossVisual
                {
                    playerIndex = screenIndex,
                    card = card,
                    isWinner = isWinner,
                    playerName = !string.IsNullOrEmpty(sp.username)
                        ? sp.username
                        : isLocal ? "You" : $"Player {screenIndex + 1}"
                });
            }

            if (tossVisuals.Count == 0)
            {
                Debug.LogWarning("[MPBridge] Cannot play toss animation — no toss visuals built.");
                yield break;
            }

            Debug.Log(
                $"[MPBridge] Toss animation cards={tossVisuals.Count} " +
                $"winner={state.toss.winnerPlayerId} winnerSeat={state.toss.winnerSeatIndex}"
            );

            _backendTossPlaying = true;
            _backendTossPlayed = true;

            yield return StartCoroutine(_ui.PlayBackendTossAnimation(tossVisuals));

            _backendTossPlaying = false;

            if (_queuedDealStartState != null)
            {
                var queued = _queuedDealStartState;
                _queuedDealStartState = null;

                Debug.Log("[MPBridge] Starting queued deal_start after toss");
                StartCoroutine(PlayBackendDealSequence(queued));
            }
        }
        private IEnumerator PlayBackendDealSequence(GameState state)
        {
            if (state == null)
                yield break;

            if (_backendDealPlaying)
                yield break;
            UpdateScreenLayoutFromState(state);
            Debug.Log("[MPBridge] Playing backend deal animation");

            _backendDealPlaying = true;
            _backendOpeningDealRunning = true;

            _ui.BeginBackendOpeningAnimation();

            // Apply real backend cards into local game state,
            // but do not let draw/add-card animation run during opening.
            ApplyServerState(state);

            yield return StartCoroutine(_ui.PlayBackendDealAnimationFromCurrentServerState());

            _backendOpeningDealRunning = false;
            _playedBackendOpeningSequence = true;

            ApplyServerState(state);
            ForceRebuildCardViews();
            _ui.ForceEndBackendOpeningAnimationAsync();

            _backendOpeningDealRunning = false;
            _backendDealPlaying = false;

            ApplyServerState(GameSyncManager.Instance.CurrentState ?? state);


            Debug.Log("[MPBridge] Backend opening animation complete");
        }

        private void OnStateSync(GameState state)
        {
            if (state == null) return;

            Debug.Log("[MPBridge] state_sync received");

            // A round-result scoreboard is currently held — do NOT apply/rebuild the
            // board underneath it. OnServerState (via ShouldHoldNewRoundState) captures
            // the latest state and NewRoundTransitionCo deals it when the hold ends. This
            // guard does not depend on currentRound (which can arrive stale on a new round).
            if (_holdingNewRoundStart)
            {
                Debug.Log("[MPBridge] state_sync held — round-result scoreboard is showing.");
                return;
            }

            // GameSyncManager.HandleStateSync invokes this first, then immediately
            // calls ApplyState(), which raises OnStateUpdated and enters OnServerState.
            // During active play, applying/rebuilding here pre-places cards in their
            // final discard/meld slots before the animation queue sees lastMove, so
            // the later animated path has nothing visible to move. Let OnServerState
            // own all gameplay lastMove snapshots.
            if (_dealStarted &&
                !_backendOpeningDealRunning &&
                !_backendDealPlaying &&
                !_backendTossPlaying &&
                IsGameActive(state) &&
                state.lastMove != null &&
                !string.IsNullOrEmpty(state.lastMove.type))
            {
                Debug.Log(
                    $"[MPBridge] state_sync gameplay move deferred to animated path type={state.lastMove.type}"
                );
                return;
            }

            // A round ADVANCE must go through the result-screen hold, not a direct apply
            // here. Defer it to OnServerState's round-advance detection (which the
            // subsequent ApplyState re-raise of OnStateUpdated enters) so the scoreboard
            // shows before the new round is dealt.
            if (IsGameActive(state) &&
                _roundBaselineSet &&
                state.currentRound > _lastTransitionedRound)
            {
                Debug.Log($"[MPBridge] state_sync round advance deferred to result-screen hold — round={state.currentRound}");
                return;
            }

            _playedBackendOpeningSequence = true;

            _suppressAuthoritativeMoveAnimation = true;
            ApplyServerState(state);
            ForceRebuildCardViews();
            _suppressAuthoritativeMoveAnimation = false;
        }
        private void ApplySeatSnapshot(GameState state)
        {
            if (state == null)
                return;

            UpdateScreenLayoutFromState(state);
            RefreshLocalPlayerId();

            if (_gm.S == null)
                _gm.S = new BuracoGameState();

            if (_gm.S.Players == null)
                _gm.S.Players = new List<PlayerState>();

            var ordered = OrderLocalFirst(state.players);

            int desiredCount = _screenIsTwoVsTwo ? 4 : 2;

            while (_gm.S.Players.Count < desiredCount)
                _gm.S.Players.Add(new PlayerState($"P{_gm.S.Players.Count + 1}"));

            while (_gm.S.Players.Count > desiredCount && _gm.S.Players.Count > 0)
                _gm.S.Players.RemoveAt(_gm.S.Players.Count - 1);

            for (int i = 0; i < Mathf.Min(ordered.Count, _gm.S.Players.Count); i++)
            {
                var sp = ordered[i];
                var lp = _gm.S.Players[i];

                bool isLocal = IsLocalServerPlayer(sp);

                lp.ServerPlayerId = sp.PlayerId;
                lp.TeamId = sp.teamId;
                lp.SeatIndex = sp.seatIndex;

                // Remember our own seat from this full state so the flat toss_result
                // (which lacks userId) can still be rendered from our perspective.
                if (isLocal && sp.seatIndex >= 0)
                    _localSeatIndex = sp.seatIndex;

                lp.Name =
                    !string.IsNullOrEmpty(sp.username)
                        ? sp.username
                        : isLocal ? "You" : $"Player {i + 1}";
            }

            if (LocalPlayerNameLabel != null)
            {
                var local = _gm.S.Players.FirstOrDefault(p => p.ServerPlayerId == _localPlayerId);
                LocalPlayerNameLabel.text = local != null ? local.Name : "You";
            }

            if (OpponentNameLabel != null && _gm.S.Players.Count > 1)
                OpponentNameLabel.text = _gm.S.Players[1].Name;
        }
        private IEnumerator PlayBackendTossThenWaitForDeal(GameState state)
        {
            _playedBackendOpeningSequence = true;

            // TODO: connect this to your existing offline toss visual method.
            // For now, log exact cards/winner and wait briefly.
            if (state.toss != null && state.toss.players != null)
            {
                foreach (var tp in state.toss.players)
                {
                    Debug.Log(
                        $"[MPBridge] Toss card player={tp.playerId} " +
                        $"seat={tp.seatIndex} card={tp.card?.rank}{tp.card?.suit} value={tp.rankValue}"
                    );
                }

                Debug.Log($"[MPBridge] Toss winner={state.toss.winnerPlayerId}");
            }

            yield return new WaitForSeconds(1.0f);
        }

        private IEnumerator PlayBackendDealThenApply(GameState state)
        {
            _playedBackendOpeningSequence = true;

            // Important: Apply server cards first so deal animation uses real cards.
            ApplyServerState(state);

            // If you have an existing offline deal animation entry point,
            // call it here using state.localHand / state.players handCount.
            // Otherwise force rebuild.
            ForceRebuildCardViews();

            yield return null;
        }

        private void OnServerState(GameState state)
        {
            if (!IsStateForCurrentGame(state))
                return;
            if (_gm == null || state == null || _ui == null)
                return;

            // Round-advance detection — fallback for when the server advances the round
            // via a plain state update instead of a game:new_round event. Route it
            // through the SAME result-screen hold so the scoreboard always shows. The
            // first active round we see is just a baseline (covers a fresh round-1 start
            // AND resuming into a mid-match round), so it never false-triggers.
            if (IsGameActive(state) && state.currentRound > 0)
            {
                if (!_roundBaselineSet)
                {
                    _roundBaselineSet = true;
                    _lastTransitionedRound = state.currentRound;
                }
                else if (state.currentRound > _lastTransitionedRound && !_holdingNewRoundStart)
                {
                    BeginNewRoundTransition(state);
                }
            }

            if (ShouldHoldNewRoundState(state))
            {
                _heldNewRoundState = state;
                Debug.Log($"[MPBridge] Holding fresh round {state.currentRound} until round result screen completes.");
                return;
            }

            UpdateScreenLayoutFromState(state);

            RefreshLocalPlayerId();

            if (!IsGameActive(state))
            {
                Debug.Log($"[MPBridge] Waiting for active game. status={state.status}");
                return;
            }

            // FIRST game state fallback:
            // If deal_start was missed, still play backend opening animation instead of force rebuilding.
            if (!_dealStarted)
            {
                _dealStarted = true;

                // Only play the opening toss+deal animation when the game is genuinely
                // STARTING. If we're resuming into an already-in-progress game (the
                // screen locked and we logged back in), the cards are already dealt —
                // just sync the board, don't replay the deal animation.
                if (HasRealCardData(state) &&
                    !_playedBackendOpeningSequence &&
                    !ResumingIntoInProgressGame(state))
                {
                    StartCoroutine(PlayBackendOpeningFromState(state));
                }
                else
                {
                    _playedBackendOpeningSequence = true;
                    StartCoroutine(DealThenSync(state));
                }

                return;
            }

            if (_backendOpeningDealRunning || _backendDealPlaying || _backendTossPlaying)
            {
                _suppressAuthoritativeMoveAnimation = true;
                ApplyServerState(state);
                TryShowLocalEndPanelFromState(state);
                _ui.Refresh();
                _suppressAuthoritativeMoveAnimation = false;
                return;
            }

            bool wantAnimate = ShouldAnimateRemoteStateBeforeApply(state);

            // While a remote animation sequence is in flight, QUEUE EVERY incoming
            // state — animating OR not. Fast AI auto-play sends draw → meld → meld →
            // discard → TURN-ADVANCE back-to-back; the turn-advance (and any other
            // non-animating state) carries the FINISHED board. If we applied it
            // immediately it would park every melded card in its row before the
            // queued meld flights run, and the double-animation guard would then
            // skip them → snap. Queuing it behind the animations preserves order.
            if (_remoteStateAnimationCo != null || _remoteAnimQueue.Count > 0)
            {
                if (_remoteAnimQueue.Count < RemoteAnimQueueMax)
                {
                    _remoteAnimQueue.Enqueue(new PendingRemoteState { state = state, animate = wantAnimate });
                }
                else
                {
                    // Overflow safety: catch up by applying the latest state now.
                    _suppressAuthoritativeMoveAnimation = true;
                    ApplyServerState(state);
                    _ui.Refresh();
                    _suppressAuthoritativeMoveAnimation = false;
                }
                return;
            }

            if (wantAnimate)
            {
                _remoteStateAnimationCo = StartCoroutine(ProcessRemoteState(state, true));
                return;
            }

            // Local move or non-animated state.
            // IMPORTANT:
            // Only apply server state once.
            // Do not Refresh before draw/discard arrival animation,
            // because Refresh/SyncHands/SyncDiscard will snap layout to final positions.

            bool deferLocalDiscardRefresh = ShouldDeferRefreshForLocalDiscardArrival(state);
            bool deferHandArrivalRefresh = !deferLocalDiscardRefresh && ShouldDeferRefreshForHandArrival(state);

            string discardArrivalKey = deferLocalDiscardRefresh ? BuildMoveAnimationKey(state) : "";
            string handArrivalKey = deferHandArrivalRefresh ? BuildMoveAnimationKey(state) : "";

            if (deferLocalDiscardRefresh)
            {
                _discardArrivalRefreshMoveKey = discardArrivalKey;
                _ui.BeginMultiplayerDiscardArrivalAnimation();
            }
            else if (deferHandArrivalRefresh)
            {
                _handArrivalRefreshMoveKey = handArrivalKey;
                _ui.BeginMultiplayerHandArrivalAnimation();
            }

            // Apply final authoritative state ONCE.
            ApplyServerState(state);
            TryShowLocalEndPanelFromState(state);

            if (!deferLocalDiscardRefresh && !deferHandArrivalRefresh)
                _ui.Refresh();

            if (deferLocalDiscardRefresh)
            {
                Card discardedCard = FindDiscardedCardInFinalState(state, state.lastMove);
                int discardIndex = FindDiscardedCardIndexInFinalState(state, state.lastMove);

                bool started = _ui.AnimateMultiplayerConfirmedLocalDiscard(
                    discardedCard,
                    discardIndex
                );

                float delay = started ? GetDiscardArrivalRefreshDelay() : 0f;

                // Mark handled so duplicate socket/REST state cannot replay this move.
                _lastAnimatedMoveKey = discardArrivalKey;

                _ui.EndMultiplayerDiscardArrivalAnimation(delay);
                StartCoroutine(ClearDiscardArrivalRefreshKeyAfter(delay + 0.05f, discardArrivalKey));
                HoldRemoteQueueForDeferredAnimation(state, delay);

                return;
            }

            if (deferHandArrivalRefresh)
            {
                TryPlayAuthoritativeMoveAnimation(state);

                float delay = GetHandArrivalRefreshDelay(state);
                _ui.EndMultiplayerHandArrivalAnimation(delay);
                StartCoroutine(ClearHandArrivalRefreshKeyAfter(delay + 0.05f, handArrivalKey));
                HoldRemoteQueueForDeferredAnimation(state, delay);

                return;
            }

            // Normal state / normal local move.
            TryPlayAuthoritativeMoveAnimation(state);
        }

        private void HoldRemoteQueueForDeferredAnimation(GameState state, float visualDelay)
        {
            if (_remoteStateAnimationCo != null)
                return;

            float delay = Mathf.Max(0f, visualDelay);

            if (state != null &&
                state.lastMove != null &&
                IsAutoMove(state.lastMove, NormalizeMoveType(state.lastMove.type)))
            {
                delay += Mathf.Max(0f, AutoMoveInterMoveDelaySeconds);
            }

            _remoteStateAnimationCo = StartCoroutine(ReleaseRemoteQueueAfterDeferredAnimation(delay));
        }

        private IEnumerator ReleaseRemoteQueueAfterDeferredAnimation(float delay)
        {
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            _remoteStateAnimationCo = null;

            if (_remoteAnimQueue.Count > 0)
            {
                var next = _remoteAnimQueue.Dequeue();
                _remoteStateAnimationCo = StartCoroutine(ProcessRemoteState(next.state, next.animate));
            }
        }
        private void ApplyServerStateWithoutVisualRefresh(GameState state)
        {
            bool oldSuppress = _suppressAuthoritativeMoveAnimation;
            _suppressAuthoritativeMoveAnimation = true;

            ApplyServerState(state);

            _suppressAuthoritativeMoveAnimation = oldSuppress;
        }
        private bool ShouldAnimateRemoteStateBeforeApply(GameState state)
        {
            if (_suppressAuthoritativeMoveAnimation)
                return false;

            if (state == null || state.lastMove == null)
                return false;

            var move = state.lastMove;
            string moveType = NormalizeMoveType(move.type);

            if (string.IsNullOrEmpty(moveType))
                return false;

            string actorId = ResolveActorIdForAnimation(state, move);

            if (string.IsNullOrEmpty(actorId))
                return false;

            string moveKey = BuildMoveAnimationKey(state);

            if (moveKey == _lastAnimatedMoveKey)
                return false;

            var ordered = OrderLocalFirst(state.players);
            int actorIndex = FindScreenPlayerIndexByServerId(ordered, actorId);

            if (actorIndex < 0)
                return false;

            // The local player's OWN (clicked) moves were already shown optimistically,
            // so they're skipped. But the server's AI/timeout AUTO-PLAY moves for the
            // local seat were NOT shown — animate (and queue) those so the local
            // player's auto-played turns animate like the opponent's. A meld whose
            // cards are still in the local hand (LocalMeldNotYetShown) is treated as
            // un-shown too, so it animates even when the server forgot the isAuto flag.
            if (actorIndex == 0 && !IsAutoMove(move, moveType) && !LocalMeldNotYetShown(state, move, moveType))
                return false;

            string source = !string.IsNullOrEmpty(move.source)
                ? move.source.Trim().ToUpperInvariant()
                : "";

            bool drawFromDiscard =
                moveType == "PICKUP_DISCARD" ||
                moveType == "TAKE_DISCARD" ||
                moveType == "DRAW_DISCARD" ||
                source == "DISCARD" ||
                source == "DISCARD_PILE";

            switch (moveType)
            {
                case "DRAW":
                case "PICKUP_DISCARD":
                case "TAKE_DISCARD":
                case "DRAW_DISCARD":
                    // Apply state first then animate the ACTUAL newly created
                    // opponent-hand cards using the same animation function the
                    // local actor uses (AnimateMultiplayerCardsToHand →
                    // AnimateCardToHandSlot). Pre-applying gives us real GOs to
                    // animate, eliminating the temp-visual swap that made remote
                    // draws/pickups look different from local.
                    return false;

                case "DISCARD":
                case "TIMEOUT_DISCARD":
                case "MELD":
                case "PLAY_MELD":
                case "ADD_TO_MELD":
                    return true;
            }

            return move.potAwarded != null && move.potAwarded.cardCount > 0;
        }

        // Processes one queued state in order. If `animate`, it plays the move on
        // the OLD board first, holds for the visual, THEN applies the authoritative
        // board. If not (e.g. a turn-advance), it just applies the board — but only
        // AFTER the preceding animations have run, so it can't preempt them. Then it
        // drains the next queued state.
        private IEnumerator ProcessRemoteState(GameState state, bool animate)
        {
            if (animate)
            {
                // Animate using the current OLD board, then hold for the visual.
                TryPlayAuthoritativeMoveAnimation(state);
                yield return new WaitForSecondsRealtime(GetAuthoritativeMoveVisualDelay(state.lastMove));
            }

            // Apply authoritative board (suppress the move-anim path; an animated
            // state already played its flight above, a non-animated one shouldn't
            // re-trigger anything).
            _suppressAuthoritativeMoveAnimation = true;
            ApplyServerState(state);
            // FORCE the refresh (not the suppress-respecting Refresh()): the meld
            // animation latches the UI's suppressRefresh, and during a fast auto
            // turn it could still be latched here — which left melded cards sitting
            // in the hand (count already decreased) until the NEXT state cleared
            // the flag and snapped them into the meld. The move's animation window
            // has already elapsed above, so forcing the sync now is correct.
            _ui.ForceImmediateRefresh();
            _suppressAuthoritativeMoveAnimation = false;

            if (state != null &&
                state.lastMove != null &&
                IsAutoMove(state.lastMove, NormalizeMoveType(state.lastMove.type)))
            {
                float pause = Mathf.Max(0f, AutoMoveInterMoveDelaySeconds);
                if (pause > 0f)
                    yield return new WaitForSecondsRealtime(pause);
            }

            _remoteStateAnimationCo = null;

            // Drain the next queued state (keeps the whole auto-play turn —
            // draw → meld → meld → discard → advance — playing in order).
            if (_remoteAnimQueue.Count > 0)
            {
                var next = _remoteAnimQueue.Dequeue();
                _remoteStateAnimationCo = StartCoroutine(ProcessRemoteState(next.state, next.animate));
            }
        }

        // Drops any pending remote-move animations and stops the in-flight one.
        // Called on round/game transitions so stale moves don't animate afterward.
        private void ClearRemoteAnimQueue()
        {
            _remoteAnimQueue.Clear();

            if (_remoteStateAnimationCo != null)
            {
                StopCoroutine(_remoteStateAnimationCo);
                _remoteStateAnimationCo = null;
            }

            // Defensive: a force-stopped in-flight coroutine can't run its own cleanup, so
            // make sure the move-animation suppression isn't left latched on — otherwise it
            // would silently suppress every later ApplyServerState/Refresh on this device.
            _suppressAuthoritativeMoveAnimation = false;
        }
        /// <summary>
        /// Force-sync local TurnPhase from the authoritative server turnPhase.
        /// Prevents stuck "Draw blocked. Wrong phase=CanMeld" after an optimistic
        /// mutation desyncs the local phase from the server's view.
        /// </summary>
        private void SyncLocalPhaseFromServer(Game.Models.GameState state)
        {
            var gm = _gm != null
                ? _gm
                : FindFirstObjectByType<Buraco.GameManager>();

            if (gm == null || gm.S == null || state == null)
                return;

            string serverPhase = state.turnPhase ?? string.Empty;

            Buraco.TurnPhase newPhase = serverPhase switch
            {
                "MUST_DRAW" => Buraco.TurnPhase.MustDrawOrTakeDiscard,
                "CAN_MELD" => Buraco.TurnPhase.CanMeld,
                "MUST_DISCARD" => Buraco.TurnPhase.MustDiscardOrClose,
                _ => gm.S.Phase
            };

            bool isMyTurn = !string.IsNullOrEmpty(state.currentPlayerId)
                            && state.currentPlayerId == LocalPlayerId;

            // If it's not my turn the only valid client-side phase is "waiting to draw".
            // Anything else (e.g. a lingering CanMeld from a rejected optimistic draw)
            // would block the next turn — force-reset it.
            if (!isMyTurn)
                newPhase = Buraco.TurnPhase.MustDrawOrTakeDiscard;

            if (gm.S.Phase != newPhase)
            {
                Debug.Log(
                    $"[MPBridge] Phase sync: local={gm.S.Phase} → server={newPhase} " +
                    $"(serverPhase='{serverPhase}', myTurn={isMyTurn})"
                );
                gm.S.Phase = newPhase;
            }
        }
        private float GetAuthoritativeMoveVisualDelay(LastMoveData move)
        {
            if (move == null)
                return 0.40f;

            string type = NormalizeMoveType(move.type);
            int count = Mathf.Max(1, GetMoveCardIds(move).Length);

            // Extra holds make each action prominent during fast AI auto-play.
            float meldHold = Mathf.Max(0f, RemoteMeldActionHoldSeconds);
            float actionHold = Mathf.Max(0f, RemoteActionHoldSeconds);

            switch (type)
            {
                case "PICKUP_DISCARD":
                case "TAKE_DISCARD":
                case "DRAW_DISCARD":
                    return 1.05f + actionHold;

                case "MELD":
                case "PLAY_MELD":
                case "ADD_TO_MELD":
                    // Match local meld duration so the authoritative refresh doesn't pop
                    // before/after the unified animation finishes, then HOLD so the
                    // laid-down meld is clearly visible before the next move.
                    return Mathf.Max(0.55f, _ui != null ? _ui.CardMoveDuration + 0.20f : 0.65f) + meldHold;

                case "DISCARD":
                case "TIMEOUT_DISCARD":
                    {
                        // Cover the full DiscardCurveData animation length plus a
                        // small tail so ApplyServerState's SyncDiscard does not snap
                        // the real card GO into the discard slot while the moving
                        // visual is still mid-flight. A literal 0.40f used to fire
                        // ApplyServerState long before the animation finished, which
                        // is why users saw the discarded card "appear" at the slot
                        // before the flight completed.
                        float discardDur = _ui != null && _ui.DiscardCurveData != null
                            ? _ui.DiscardCurveData.DesiredDuration
                            : 0.40f;
                        return Mathf.Max(0.40f, discardDur + 0.10f) + actionHold;
                    }

                case "DRAW":
                default:
                    return 0.75f + actionHold;
            }
        }

        private bool IsStateForCurrentGame(GameState state)
        {
            if (state == null)
                return false;

            string expected = GameModeManager.ActiveGameId;

            if (string.IsNullOrEmpty(expected))
                return false;

            string stateGameId =
                !string.IsNullOrEmpty(state.gameId)
                    ? state.gameId
                    : state.id;

            if (string.IsNullOrEmpty(stateGameId))
                return false;

            bool ok = stateGameId == expected;

            if (!ok)
            {
                Debug.LogWarning(
                    $"[MPBridge] Ignoring cached/stale state. " +
                    $"stateGameId={stateGameId} expected={expected}"
                );
            }

            return ok;
        }


        private void TryPlayAuthoritativeMoveAnimation(GameState state)
        {
            if (_suppressAuthoritativeMoveAnimation)
                return;

            if (state == null || state.lastMove == null)
                return;

            if (_ui == null || _gm == null || _gm.S == null || _gm.S.Players == null)
                return;

            var move = state.lastMove;

            string moveType = NormalizeMoveType(move.type);

            if (string.IsNullOrEmpty(moveType))
                return;

            string actorId = ResolveActorIdForAnimation(state, move);

            if (string.IsNullOrEmpty(actorId))
                return;

            string moveKey = BuildMoveAnimationKey(state);

            if (moveKey == _lastAnimatedMoveKey)
            {
                Debug.Log($"[MPBridge] Skip duplicate authoritative animation key={moveKey}");
                return;
            }

            var ordered = OrderLocalFirst(state.players);

            int actorIndex = FindScreenPlayerIndexByServerId(ordered, actorId);

            if (actorIndex < 0)
            {
                Debug.LogWarning($"[MPBridge] Cannot animate move. actor not found playerId={actorId} type={moveType}");
                return;
            }

            bool actorIsLocal = actorIndex == 0;

            // Mark as handled before any return, so duplicate socket/REST state does not replay it.
            _lastAnimatedMoveKey = moveKey;

            // IMPORTANT:
            // Local player's CLICKED moves already used local/single-player-style
            // animation from the click action, so don't replay them. But the server's
            // AI/timeout AUTO-PLAY moves for the local seat were never shown locally —
            // animate those (gated on the auto flag, OR on a meld whose cards are still
            // in the local hand, so real clicks are never double-animated but an
            // un-flagged auto meld still animates instead of snapping).
            if (actorIsLocal && !IsAutoMove(move, moveType) && !LocalMeldNotYetShown(state, move, moveType))
            {
                Debug.Log($"[MPBridge] Skip local authoritative animation type={moveType} key={moveKey}");

                // Pot award is special: if you do NOT already animate local pot pickup elsewhere,
                // you can allow only pot animation here. Otherwise keep this skipped too.
                if (move.potAwarded != null && move.potAwarded.cardCount > 0)
                {
                    // Optional only. Comment out if pot already animates locally.
                    // AnimateAuthoritativePotAward(move, ordered);
                }

                return;
            }

            string localTeamId = ordered.Count > 0 ? ordered[0].teamId : "";
            string actorTeamId = actorIndex >= 0 && actorIndex < ordered.Count
                ? ordered[actorIndex].teamId
                : move.teamId;

            bool actorIsLocalTeam =
                !string.IsNullOrEmpty(localTeamId) &&
                !string.IsNullOrEmpty(actorTeamId) &&
                localTeamId == actorTeamId;

            Debug.Log(
                $"[MPBridge] Animate remote authoritative move type={moveType} " +
                $"actorIndex={actorIndex} cards=[{string.Join(",", GetMoveCardIds(move))}]"
            );

            switch (moveType)
            {
                case "DRAW":
                case "PICKUP_DISCARD":
                case "TAKE_DISCARD":
                case "DRAW_DISCARD":
                    AnimateAuthoritativeDrawLikeMove(move, actorIndex, false);
                    break;

                case "DISCARD":
                case "TIMEOUT_DISCARD":
                    if (actorIsLocal && IsAutoMove(move, moveType))
                    {
                        if (OptimisticallyApplyLocalAutoDiscard(state, move, actorIndex, out var discardedCard, out var discardIndex))
                        {
                            _ui.AnimateMultiplayerConfirmedLocalDiscard(discardedCard, discardIndex);
                        }
                        else
                        {
                            AnimateAuthoritativeDiscard(state, move, actorIndex, false);
                        }
                    }
                    else
                    {
                        AnimateAuthoritativeDiscard(state, move, actorIndex, false);
                    }
                    break;

                case "MELD":
                case "PLAY_MELD":
                case "ADD_TO_MELD":
                    AnimateAuthoritativeMeldLikeMove(state, move, actorIndex, false, actorIsLocalTeam);
                    break;

                case "PICKUP_POT":
                    break;
            }

            if (move.potAwarded != null && move.potAwarded.cardCount > 0)
                AnimateAuthoritativePotAward(move, ordered);
        }

        // True when a move was made by the server's turn-timeout / AI auto-play
        // rather than a manual action — via the explicit isAuto flag or a
        // TIMEOUT_/AUTO_ move type. Used to decide whether the LOCAL seat's move
        // needs animating (an auto move was never shown optimistically).
        private bool IsAutoMove(LastMoveData move, string normalizedType)
        {
            if (move == null)
                return false;

            if (move.isAuto)
                return true;

            // Check the RAW type — NormalizeMoveType strips the TIMEOUT_/AUTO_
            // prefix, so we can't rely on the normalized string here.
            string raw = move.type != null ? move.type.Trim().ToUpperInvariant() : "";
            return raw.StartsWith("TIMEOUT") || raw.StartsWith("AUTO");
        }

        // Tracks consecutive auto-played (AI/timeout) turns per player so the overlay can
        // show "AI turn N" and flag when the server should have forfeited an inactive
        // player. Counts the turn-ENDING discard only (one per turn, not each sub-move);
        // any MANUAL move by a player resets their streak — they're active again. The
        // forfeit itself is server-authoritative; this is observation only.
        private void TrackAutoPlayForMove(GameState state)
        {
            if (state == null || state.lastMove == null)
                return;

            // De-dupe: the same lastMove is re-pushed across multiple state events.
            // Combine the move key with the turn key so distinct turns always differ.
            string countKey = BuildMoveAnimationKey(state) + "|" + BuildTurnTimerKey(state);
            if (string.IsNullOrEmpty(countKey) || countKey == _lastCountedMoveKey)
                return;
            _lastCountedMoveKey = countKey;

            var move = state.lastMove;
            string moveType = NormalizeMoveType(move.type);
            string actorId = ResolveActorIdForAnimation(state, move);

            if (string.IsNullOrEmpty(actorId))
                return;

            if (!IsAutoMove(move, moveType))
            {
                // Manual action → the player is active again.
                _autoTurnsByPlayer[actorId] = 0;
                return;
            }

            // Auto move. Only the discard ends a turn, so count it there.
            if (moveType != "DISCARD")
                return;

            _autoTurnsByPlayer.TryGetValue(actorId, out int n);
            n++;
            _autoTurnsByPlayer[actorId] = n;

            if (AutoPlayForfeitTurns > 0 && n >= AutoPlayForfeitTurns)
                Debug.LogWarning(
                    $"[MPBridge] Player {actorId} has been auto-played {n} consecutive turns " +
                    $"(>= {AutoPlayForfeitTurns}). The SERVER should have forfeited them and sent game:end."
                );
        }

        private string ResolvePlayerDisplayName(string serverId)
        {
            if (string.IsNullOrEmpty(serverId))
                return "?";

            if (!string.IsNullOrEmpty(_localPlayerId) && serverId == _localPlayerId)
                return "You";

            if (_gm != null && _gm.S != null && _gm.S.Players != null)
            {
                foreach (var p in _gm.S.Players)
                    if (p != null && p.ServerPlayerId == serverId && !string.IsNullOrEmpty(p.Name))
                        return p.Name;
            }

            return serverId.Length > 6 ? serverId.Substring(0, 6) : serverId;
        }

        // Lightweight on-screen overlay: a live On/Off toggle for this client's local
        // auto-play, and the consecutive AI auto-turn count per player. Immediate-mode so
        // it needs no scene wiring; disable via ShowAutoPlayDebugOverlay in the Inspector.
        private void OnGUI()
        {
            if (!GameModeManager.IsMultiplayer)
                return;

            // NEXT ROUND fallback button — works even if no scoreboard Button is wired to
            // MatchResultPanel.NextRoundButton. Shown only while the inter-round scoreboard
            // hold is active; tapping it skips the wait and deals the new round now.
            if (_holdingNewRoundStart)
            {
                float bw = 220f, bh = 56f;
                var r = new Rect((Screen.width - bw) * 0.5f, Screen.height - bh - 40f, bw, bh);
                if (GUI.Button(r, "▶  NEXT ROUND"))
                    SkipRoundHold();
            }

            if (!ShowAutoPlayDebugOverlay)
                return;

            GUILayout.BeginArea(new Rect(10f, 10f, 250f, 240f), GUI.skin.box);

            GUILayout.Label("AUTO-PLAY");

            if (GUILayout.Button(
                    EnableTurnTimeoutAutoPlay
                        ? "My-turn auto-play: ON  (tap to turn OFF)"
                        : "My-turn auto-play: OFF  (tap to turn ON)"))
            {
                EnableTurnTimeoutAutoPlay = !EnableTurnTimeoutAutoPlay;
            }

            bool anyAuto = false;
            foreach (var kv in _autoTurnsByPlayer)
            {
                if (kv.Value <= 0)
                    continue;

                anyAuto = true;
                string name = ResolvePlayerDisplayName(kv.Key);
                bool overForfeit = AutoPlayForfeitTurns > 0 && kv.Value >= AutoPlayForfeitTurns;

                GUILayout.Label(
                    overForfeit
                        ? $"{name}: AI turn {kv.Value}  — server should forfeit!"
                        : $"{name}: AI turn {kv.Value}"
                );
            }

            if (!anyAuto)
                GUILayout.Label("No AI auto-play active.");

            GUILayout.EndArea();
        }

        // For the LOCAL seat, tells a meld the player CLICKED (already shown
        // optimistically — its cards were removed from the hand MODEL and reparented
        // into the meld row the instant they were laid down) apart from one the server
        // AUTO-PLAYED on a timed-out / inactive local turn (cards were never moved and
        // are still in the local hand). The server does not always tag auto melds with
        // isAuto, so we cannot rely on IsAutoMove alone — and it may also leave
        // lastMove.cardIds EMPTY for melds (carrying the cards only inside the meld
        // object), so we cannot rely on GetMoveCardIds either. Detect the un-shown
        // case from the MELD PAYLOAD: if the local player's melds in the NEW state
        // reference any card that is STILL in the local hand MODEL, the meld was not
        // shown (a clicked meld removes its cards from the hand model synchronously)
        // and must be animated to the meld like a normal play. Without this the cards
        // sit in the hand (count already decreased) and only snap into the meld row
        // when the next player's draw/discard state arrives — the reported bug.
        // Returns false for clicked melds (their cards already left the hand model) so
        // they are never double-animated, and false for non-meld moves.
        private bool LocalMeldNotYetShown(GameState state, LastMoveData move, string moveType)
        {
            if (moveType != "MELD" && moveType != "ADD_TO_MELD")
                return false;

            if (state == null || _gm == null || _gm.S == null ||
                _gm.S.Players == null || _gm.S.Players.Count == 0)
                return false;

            var localHand = _gm.S.Players[0].Hand;
            if (localHand == null || localHand.Count == 0)
                return false;

            var handSet = new HashSet<Card>(localHand.Where(c => c != null));
            if (handSet.Count == 0)
                return false;

            // Scan EVERY meld container in the NEW state (per-player, team, and the
            // parser's local snapshot — covers 1v1 and 2v2 regardless of whether the
            // server populated lastMove.meldId / cardIds). Only the LOCAL player's
            // not-yet-shown meld can reference a card that is still in the local hand
            // model — an opponent's meld cards resolve to different instances — so any
            // hit means an auto-played local meld whose cards never animated out.
            foreach (var m in EnumerateAllMelds(state))
            {
                if (MeldReferencesCardInHand(m, handSet))
                {
                    Debug.Log($"[MPBridge] LocalMeldNotYetShown=TRUE — auto-played local {moveType} (meld still holds a card in the local hand); will animate it.");
                    return true;
                }
            }

            return false;
        }

        // Every meld the server state carries, across all containers it might use.
        private IEnumerable<MeldData> EnumerateAllMelds(GameState state)
        {
            if (state == null)
                yield break;

            if (state.localMelds != null)
                foreach (var m in state.localMelds)
                    yield return m;

            if (state.players != null)
                foreach (var p in state.players)
                    if (p?.melds != null)
                        foreach (var m in p.melds)
                            yield return m;

            if (state.teams != null)
                foreach (var t in state.teams)
                    if (t?.melds != null)
                        foreach (var m in t.melds)
                            yield return m;

            if (state.teamMeldsByTeam != null)
                foreach (var kv in state.teamMeldsByTeam)
                    if (kv.Value != null)
                        foreach (var m in kv.Value)
                            yield return m;
        }

        // True if any card in the server meld <paramref name="m"/> resolves to a local
        // Card that is still present in <paramref name="handSet"/> (the local hand
        // model). Cards are matched through _serverToLocal, which holds the SAME Card
        // instances the local hand is built from (GetOrMap), so reference containment
        // is reliable.
        private bool MeldReferencesCardInHand(MeldData m, HashSet<Card> handSet)
        {
            if (m?.cards == null || handSet == null || handSet.Count == 0)
                return false;

            foreach (var cd in m.cards)
            {
                if (cd == null || string.IsNullOrEmpty(cd.id))
                    continue;

                var c = ResolveLocalCardFromServerId(cd.id);
                if (c != null && handSet.Contains(c))
                    return true;
            }

            return false;
        }

        // Resolves the acting player's server id for an authoritative move. The
        // server's AI / timeout auto-play moves can omit lastMove.playerId, which
        // made BOTH animation gates bail (no actor) → the move snapped instead of
        // animating. Fall back to inferring the actor: draw/meld don't advance the
        // turn so the actor is the current player; a discard advances it so (1v1)
        // the actor is the OTHER player.
        private string ResolveActorIdForAnimation(GameState state, LastMoveData move)
        {
            if (move != null && !string.IsNullOrEmpty(move.playerId))
                return move.playerId;

            if (state == null)
                return "";

            string type = NormalizeMoveType(move != null ? move.type : null);

            if (type != "DISCARD")
                return state.currentPlayerId ?? "";

            // Discard ended the turn — the actor is whoever is NOT now current.
            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    string pid = p != null ? p.PlayerId : null;
                    if (!string.IsNullOrEmpty(pid) && pid != state.currentPlayerId)
                        return pid;
                }
            }

            return state.currentPlayerId ?? "";
        }

        private string NormalizeMoveType(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return "";

            string t = raw.Trim().ToUpperInvariant();

            // Strip the auto-play prefix the server puts on timeout / AI moves so
            // they animate through the SAME cases as manual moves. Without this,
            // TIMEOUT_MELD / TIMEOUT_ADD_TO_MELD / TIMEOUT_DRAW matched no animation
            // case and the cards just snapped in. (TIMEOUT_DISCARD already worked
            // because it had an explicit case.)
            if (t.StartsWith("TIMEOUT_"))
                t = t.Substring("TIMEOUT_".Length);
            else if (t.StartsWith("AUTO_"))
                t = t.Substring("AUTO_".Length);

            if (t == "PLAY_MELD")
                return "MELD";

            if (t == "ADD")
                return "ADD_TO_MELD";

            if (t == "DRAW_FROM_DISCARD" || t == "TAKE_DISCARD")
                return "PICKUP_DISCARD";

            return t;
        }

        private string BuildMoveAnimationKey(GameState state)
        {
            if (state == null || state.lastMove == null)
                return "";

            var m = state.lastMove;

            string gameId = !string.IsNullOrEmpty(state.gameId) ? state.gameId : state.id;
            string cards = string.Join(",", GetMoveCardIds(m));
            string inferredMeldDelta = "";

            string normalizedType = NormalizeMoveType(m.type);
            if ((normalizedType == "MELD" || normalizedType == "ADD_TO_MELD") &&
                string.IsNullOrEmpty(cards))
            {
                string actorId = ResolveActorIdForAnimation(state, m);
                var ordered = OrderLocalFirst(state.players);
                int actorIndex = FindScreenPlayerIndexByServerId(ordered, actorId);
                inferredMeldDelta = string.Join(",", InferMovedCardIdsFromMeldDelta(state, m, actorIndex));
            }

            string potKey = "";

            if (m.potAwarded != null)
            {
                potKey =
                    $"pot:{m.potAwarded.playerId}:" +
                    $"{m.potAwarded.teamId}:" +
                    $"{m.potAwarded.potIndex}:" +
                    $"{m.potAwarded.cardCount}:" +
                    $"{string.Join(",", m.potAwarded.cardIds ?? Array.Empty<string>())}";
            }

            // IMPORTANT:
            // Do NOT include currentPlayerId or turnPhase here.
            // Socket state and REST state can contain the same lastMove but different phase/turn timing.
            return
                $"{gameId}|" +
                $"{normalizedType}|" +
                $"{m.playerId}|" +
                $"{m.teamId}|" +
                $"{m.source}|" +
                $"{m.meldId}|" +
                $"{m.PrimaryCardId}|" +
                $"{cards}|" +
                $"{inferredMeldDelta}|" +
                $"{potKey}";
        }

        private string[] GetMoveCardIds(LastMoveData move)
        {
            if (move == null)
                return Array.Empty<string>();

            if (move.cardIds != null && move.cardIds.Length > 0)
                return move.cardIds.Where(id => !string.IsNullOrEmpty(id)).ToArray();

            string primary = move.PrimaryCardId;

            if (!string.IsNullOrEmpty(primary))
                return new[] { primary };

            return Array.Empty<string>();
        }

        private int FindScreenPlayerIndexByServerId(List<PlayerGameState> ordered, string serverPlayerId)
        {
            if (ordered == null || string.IsNullOrEmpty(serverPlayerId))
                return -1;

            for (int i = 0; i < ordered.Count; i++)
            {
                var p = ordered[i];

                if (p == null)
                    continue;

                if (p.PlayerId == serverPlayerId ||
                    p.id == serverPlayerId ||
                    p.userId == serverPlayerId ||
                    p.playerId == serverPlayerId)
                {
                    return i;
                }
            }

            return -1;
        }
        private void AnimateAuthoritativeDrawLikeMove(
    LastMoveData move,
    int actorIndex,
    bool actorIsLocal)
        {
            if (actorIsLocal)
                return;

            string moveType = NormalizeMoveType(move.type);

            string source = !string.IsNullOrEmpty(move.source)
                ? move.source.Trim().ToUpperInvariant()
                : "STOCK";

            string[] ids = GetMoveCardIds(move);

            bool fromDiscard =
                moveType == "PICKUP_DISCARD" ||
                moveType == "TAKE_DISCARD" ||
                moveType == "DRAW_DISCARD" ||
                source == "DISCARD" ||
                source == "DISCARD_PILE";

            int count = ids != null && ids.Length > 0 ? ids.Length : 1;

            // BOTH stock-draw AND pickup-discard now run AFTER ApplyServerState
            // (see ShouldAnimateRemoteStateBeforeApply). The freshly added hidden
            // cards already exist at the end of the actor's hand. Animate THEM
            // through the exact same function the local actor uses — bit-for-bit
            // identical motion, curve, duration, and final slot landing. Only the
            // start anchor differs by source: deck for stock, discard for pickup.
            string sourceTag = fromDiscard ? "DISCARD" : "STOCK";

            if (_gm != null && _gm.S != null && _gm.S.Players != null &&
                actorIndex >= 0 && actorIndex < _gm.S.Players.Count)
            {
                var actorHand = _gm.S.Players[actorIndex].Hand;
                if (actorHand != null && actorHand.Count > 0)
                {
                    // Take the LAST `count` cards — they're the freshly added ones.
                    int take = Mathf.Min(count, actorHand.Count);
                    var newCards = new List<Buraco.Card>(take);
                    for (int i = actorHand.Count - take; i < actorHand.Count; i++)
                        newCards.Add(actorHand[i]);

                    Debug.Log(
                        $"[MPBridge] Remote {moveType} -> local-style pipeline " +
                        $"actorIndex={actorIndex} count={newCards.Count} source={sourceTag}"
                    );

                    _ui.AnimateMultiplayerCardsToHand(actorIndex, newCards, sourceTag);
                    return;
                }
            }

            // Defensive fallback: actor's hand wasn't populated as expected.
            // Fall back to a temp-visual flight so something still animates.
            Debug.LogWarning(
                $"[MPBridge] Remote draw fallback (no actor hand cards) " +
                $"actorIndex={actorIndex} count={count} source={sourceTag}"
            );

            _ui.AnimateMultiplayerMoveToHand(
                actorIndex,
                new List<Card>(),
                count,
                sourceTag
            );
        }


        private void AnimateAuthoritativeDiscard(
    GameState state,
    LastMoveData move,
    int actorIndex,
    bool actorIsLocal)
        {
            if (actorIsLocal)
                return;

            Card discardedCard = FindDiscardedCardInFinalState(state, move);
            int discardIndex = FindDiscardedCardIndexInFinalState(state, move);

            if (discardedCard == null)
            {
                Debug.LogWarning(
                    $"[MPBridge] Could not resolve discarded card. " +
                    $"Will fallback, but animation may be face-down. cardId={move?.PrimaryCardId}"
                );
            }

            _ui.AnimateMultiplayerMoveToDiscard(
                actorIndex,
                frontCard: discardedCard,
                hiddenCard: false,
                finalDiscardIndex: discardIndex
            );
        }

        private bool OptimisticallyApplyLocalAutoDiscard(
            GameState state,
            LastMoveData move,
            int actorIndex,
            out Card discardedCard,
            out int discardIndex)
        {
            discardedCard = null;
            discardIndex = 0;

            if (_gm == null || _gm.S == null || _gm.S.Players == null)
                return false;

            if (actorIndex != 0 || actorIndex >= _gm.S.Players.Count)
                return false;

            discardedCard = FindDiscardedCardInFinalState(state, move);
            discardIndex = FindDiscardedCardIndexInFinalState(state, move);

            if (discardedCard == null)
                return false;

            var player = _gm.S.Players[actorIndex];
            if (player == null || player.Hand == null)
                return false;

            bool removedFromHand = player.Hand.Remove(discardedCard);

            if (!removedFromHand)
            {
                string wantedId = move != null ? move.PrimaryCardId : null;
                if (!string.IsNullOrEmpty(wantedId))
                {
                    for (int i = player.Hand.Count - 1; i >= 0; i--)
                    {
                        var c = player.Hand[i];
                        if (c != null && GetCardId(c) == wantedId)
                        {
                            discardedCard = c;
                            player.Hand.RemoveAt(i);
                            removedFromHand = true;
                            break;
                        }
                    }
                }
            }

            if (!removedFromHand)
                return false;

            if (_gm.S.Discard == null)
                _gm.S.Discard = new DiscardPile();

            bool alreadyInDiscard = _gm.S.Discard.Cards != null &&
                _gm.S.Discard.Cards.Contains(discardedCard);

            if (!alreadyInDiscard)
                _gm.S.Discard.Add(discardedCard);

            _gm.S.Phase = TurnPhase.MustDrawOrTakeDiscard;

            Debug.Log(
                $"[MPBridge] Optimistically applied local auto discard " +
                $"card={discardedCard} index={discardIndex}"
            );

            return true;
        }

        private Card FindDiscardedCardInFinalState(GameState state, LastMoveData move)
        {
            if (state == null)
                return null;

            string wantedId = move != null ? move.PrimaryCardId : "";

            if (string.IsNullOrEmpty(wantedId))
            {
                string[] ids = GetMoveCardIds(move);
                if (ids != null && ids.Length > 0)
                    wantedId = ids[0];
            }

            if (state.discardPile != null && state.discardPile.Length > 0)
            {
                if (!string.IsNullOrEmpty(wantedId))
                {
                    foreach (var cd in state.discardPile)
                    {
                        if (cd != null && cd.id == wantedId)
                            return GetOrMap(cd);
                    }
                }

                // Fallback: discarded card should be the final top card.
                return GetOrMap(state.discardPile[state.discardPile.Length - 1]);
            }

            if (state.TopDiscard != null)
                return GetOrMap(state.TopDiscard);

            return null;
        }

        private int FindDiscardedCardIndexInFinalState(GameState state, LastMoveData move)
        {
            if (state == null)
                return 0;

            string wantedId = move != null ? move.PrimaryCardId : "";

            if (string.IsNullOrEmpty(wantedId))
            {
                string[] ids = GetMoveCardIds(move);
                if (ids != null && ids.Length > 0)
                    wantedId = ids[0];
            }

            if (state.discardPile != null && state.discardPile.Length > 0)
            {
                if (!string.IsNullOrEmpty(wantedId))
                {
                    for (int i = 0; i < state.discardPile.Length; i++)
                    {
                        if (state.discardPile[i] != null &&
                            state.discardPile[i].id == wantedId)
                            return i;
                    }
                }

                return state.discardPile.Length - 1;
            }

            return 0;
        }

        private void AnimateAuthoritativeMeldLikeMove(
    GameState state,
    LastMoveData move,
    int actorIndex,
    bool actorIsLocal,
    bool actorIsLocalTeam)
        {
            if (actorIsLocal)
                return;

            string[] ids = GetMoveCardIds(move);
            if ((ids == null || ids.Length == 0) &&
                (NormalizeMoveType(move.type) == "MELD" || NormalizeMoveType(move.type) == "ADD_TO_MELD"))
            {
                ids = InferMovedCardIdsFromMeldDelta(state, move, actorIndex);
            }

            // IMPORTANT: call FindMovedCardsInFinalMeldState BEFORE
            // ResolveLocalCardsFromServerIds. The "Find" variant walks the server's
            // meld payload and pipes every card through GetOrMap — which both
            // registers each cardId in _serverToLocal AND returns the proper local
            // Card ref. For an opponent meld these IDs are brand new on the client
            // (the opponent's hand is just CreateServerHiddenCard placeholders), so
            // a plain Resolve lookup would return empty and we'd be stuck on the
            // temp-visual fallback. Walking the meld payload first guarantees the
            // local-player-style animation path is reachable for the actor too.
            List<Card> movedLocalCards = FindMovedCardsInFinalMeldState(state, move, ids);

            // OPTIMISTICALLY APPLY the actor's meld to _gm.S NOW (pre-apply).
            // Without this, LayoutMeldRowsForPlayer reads
            // _gm.S.Players[actorIndex].Melds[meldIndex].Cards.Count to size the
            // meld row — and for a brand-new remote meld the entry doesn't exist
            // yet (count=0) or, for ADD_TO_MELD, has the OLD card count. Result:
            // cards animate to a wrong slot computed against a wrongly-sized row.
            // ApplyServerState's SyncMelds re-syncs the same meld idempotently via
            // GetOrMap (same Card instances), so this is a safe optimistic write.
            OptimisticallyApplyActorMeld(state, move, actorIndex);

            // Resolve the target meld index against the source that SyncMelds will
            // use to populate GM.S.Players[actorIndex].Melds — i.e. the actor's
            // own state.players[actorIndex].melds (or _gm.S if state was already
            // applied). The previous approach used FindTargetMeldIndexInState
            // which searched teamMeldsByTeam first, and that array can have a
            // different ordering than state.players[].melds — making remote-actor
            // melds fly to the WRONG meld row.
            int targetMeldIndex = FindLocalMeldIndexContaining(actorIndex, movedLocalCards);

            // Pre-apply scenario: SyncMelds hasn't run yet so _gm.S doesn't
            // contain the new meld. Search the actor's player.melds in the
            // server state instead — that's the same ordering SyncMelds will
            // produce on apply.
            if (targetMeldIndex < 0)
                targetMeldIndex = FindActorMeldIndexInServerState(state, move, actorIndex, ids);

            // Last-resort fallback if even server actor melds aren't present yet.
            if (targetMeldIndex < 0)
                targetMeldIndex = FindTargetMeldIndexInState(state, move);

            // Last-resort fallback: server didn't include card data in the meld
            // payload either (shouldn't happen, but defensive). Use temp visuals
            // with hidden backs so something still animates.
            if (movedLocalCards == null || movedLocalCards.Count == 0)
            {
                int hiddenCount = Mathf.Max(1, ids != null ? ids.Length : 1);
                int finalMeldCardCount = FindFinalMeldCardCountInState(state, move);
                if (finalMeldCardCount <= 0)
                    finalMeldCardCount = hiddenCount;

                _ui.AnimateMultiplayerMoveToMeld(
                    actorIndex,
                    frontCards: new List<Card>(),
                    hiddenCardCount: hiddenCount,
                    localTeam: actorIsLocalTeam,
                    targetMeldIndex: targetMeldIndex,
                    finalMeldCardCount: finalMeldCardCount
                );
                return;
            }

            // Use the EXACT same animation entry point local player uses. The UI
            // side snaps any freshly-created card GO to the actor's hand panel
            // before flying it to the meld row, so the motion looks identical
            // whether the actor is local or remote.
            bool started = _ui.AnimateMultiplayerConfirmedMeld(
                movedLocalCards,
                actorIndex,
                targetMeldIndex
            );

            if (!started)
            {
                // Defensive fallback with face-up temp visuals so the opponent's
                // melded cards are at least revealed.
                _ui.AnimateMultiplayerMoveToMeld(
                    actorIndex,
                    frontCards: movedLocalCards,
                    hiddenCardCount: 0,
                    localTeam: actorIsLocalTeam,
                    targetMeldIndex: targetMeldIndex,
                    finalMeldCardCount: FindFinalMeldCardCountInState(state, move)
                );
            }
        }
        private List<Card> FindMovedCardsInFinalMeldState(
    GameState state,
    LastMoveData move,
    string[] movedIds)
        {
            var result = new List<Card>();

            if (state == null)
                return result;

            if (movedIds == null || movedIds.Length == 0)
                return result;

            var wanted = new HashSet<string>(
                movedIds.Where(id => !string.IsNullOrEmpty(id))
            );

            if (wanted.Count == 0)
                return result;

            IEnumerable<MeldData> allMelds = Enumerable.Empty<MeldData>();

            if (state.localMelds != null)
                allMelds = allMelds.Concat(state.localMelds);

            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    if (p?.melds != null)
                        allMelds = allMelds.Concat(p.melds);
                }
            }

            if (state.teams != null)
            {
                foreach (var t in state.teams)
                {
                    if (t?.melds != null)
                        allMelds = allMelds.Concat(t.melds);
                }
            }

            if (state.teamMeldsByTeam != null)
            {
                foreach (var kv in state.teamMeldsByTeam)
                {
                    if (kv.Value != null)
                        allMelds = allMelds.Concat(kv.Value);
                }
            }

            MeldData target = null;

            if (!string.IsNullOrEmpty(move.meldId))
                target = allMelds.FirstOrDefault(m => m != null && m.id == move.meldId);

            if (target == null)
            {
                target = allMelds.FirstOrDefault(m =>
                    m != null &&
                    m.cards != null &&
                    m.cards.Any(c => c != null && wanted.Contains(c.id))
                );
            }

            if (target?.cards == null)
                return result;

            foreach (string id in movedIds)
            {
                var serverCard = target.cards.FirstOrDefault(c =>
                    c != null &&
                    c.id == id
                );

                if (serverCard != null)
                    result.Add(GetOrMap(serverCard));
            }

            return result;
        }

        private string[] InferMovedCardIdsFromMeldDelta(GameState state, LastMoveData move, int actorIndex)
        {
            if (state == null || move == null)
                return Array.Empty<string>();

            MeldData serverMeld = FindActorServerMeld(state, move, actorIndex);
            if (serverMeld?.cards == null || serverMeld.cards.Length == 0)
                return Array.Empty<string>();

            var finalIds = serverMeld.cards
                .Where(c => c != null && !string.IsNullOrEmpty(c.id))
                .Select(c => c.id)
                .ToList();

            if (finalIds.Count == 0)
                return Array.Empty<string>();

            string moveType = NormalizeMoveType(move.type);

            if (moveType == "MELD")
                return finalIds.ToArray();

            var oldIds = new HashSet<string>();

            if (_gm != null &&
                _gm.S != null &&
                _gm.S.Players != null &&
                actorIndex >= 0 &&
                actorIndex < _gm.S.Players.Count &&
                _gm.S.Players[actorIndex]?.Melds != null)
            {
                string serverMeldId = !string.IsNullOrEmpty(serverMeld.id) ? serverMeld.id : move.meldId;
                Meld oldMeld = null;

                if (!string.IsNullOrEmpty(serverMeldId))
                {
                    oldMeld = _gm.S.Players[actorIndex].Melds.FirstOrDefault(m =>
                        m != null &&
                        string.Equals(GetMeldId(m), serverMeldId, StringComparison.Ordinal));
                }

                if (oldMeld == null)
                {
                    var finalSet = new HashSet<string>(finalIds);
                    oldMeld = _gm.S.Players[actorIndex].Melds.FirstOrDefault(m =>
                        m?.Cards != null &&
                        m.Cards.Any(c =>
                        {
                            string id = GetCardId(c);
                            return !string.IsNullOrEmpty(id) && finalSet.Contains(id);
                        }));
                }

                if (oldMeld?.Cards != null)
                {
                    foreach (var c in oldMeld.Cards)
                    {
                        string id = GetCardId(c);
                        if (!string.IsNullOrEmpty(id))
                            oldIds.Add(id);
                    }
                }
            }

            var delta = finalIds.Where(id => !oldIds.Contains(id)).ToArray();
            if (delta.Length > 0)
                return delta;

            return finalIds.ToArray();
        }

        /// <summary>
        /// Find the meldIndex on the ACTOR's local <c>_gm.S.Players[actorIndex].Melds</c>
        /// that contains at least one of the moved cards. This is the same list
        /// <see cref="SimpleUIController.AnimateMultiplayerConfirmedMeld"/> indexes
        /// into, so the returned index is guaranteed to point at the right meld row
        /// — unlike <see cref="FindTargetMeldIndexInState"/> which searches server
        /// arrays whose order may not match the local <c>Melds</c> list.
        /// </summary>
        private int FindLocalMeldIndexContaining(int actorIndex, List<Card> movedCards)
        {
            if (_gm == null || _gm.S == null || _gm.S.Players == null)
                return -1;

            if (actorIndex < 0 || actorIndex >= _gm.S.Players.Count)
                return -1;

            if (movedCards == null || movedCards.Count == 0)
                return -1;

            var player = _gm.S.Players[actorIndex];
            if (player?.Melds == null)
                return -1;

            // Use Card reference equality — movedCards came from GetOrMap, so the
            // same instance lives inside the relevant local Meld.Cards.
            var moved = new HashSet<Card>(movedCards.Where(c => c != null));
            if (moved.Count == 0)
                return -1;

            for (int i = 0; i < player.Melds.Count; i++)
            {
                var meld = player.Melds[i];
                if (meld?.Cards == null)
                    continue;

                foreach (var c in meld.Cards)
                {
                    if (c != null && moved.Contains(c))
                        return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Locate the server <see cref="MeldData"/> for the actor's just-played
        /// move — either matched by <c>move.meldId</c> or by containing any of the
        /// moved card IDs. Used by <see cref="OptimisticallyApplyActorMeld"/> to
        /// build a local Meld so the animation layout has correct data pre-apply.
        /// Searches the actor's per-player melds first, then falls back to the
        /// team meld containers — the server can populate either depending on
        /// the game mode (1v1 puts melds on player.melds; 2v2 often only fills
        /// teamMeldsByTeam / teams[].melds).
        /// </summary>
        private MeldData FindActorServerMeld(GameState state, LastMoveData move, int actorIndex)
        {
            if (state == null)
                return null;

            string meldId = move?.meldId ?? "";
            string[] ids = GetMoveCardIds(move);
            var wanted = ids != null && ids.Length > 0
                ? new HashSet<string>(ids.Where(id => !string.IsNullOrEmpty(id)))
                : new HashSet<string>();

            MeldData hit = null;

            // 1) Actor's per-player melds — the cheapest and most common source.
            if (state.players != null && state.players.Length > 0)
            {
                var ordered = OrderLocalFirst(state.players);
                if (actorIndex >= 0 && actorIndex < ordered.Count)
                {
                    var actorPlayer = ordered[actorIndex];
                    hit = FindMeldInArray(actorPlayer?.melds, meldId, wanted);
                    if (hit != null)
                        return hit;
                }
            }

            // 2) Team meld containers — necessary so 2v2 ADD_TO_MELD / MELD on
            // an opponent meld still resolves a server meld to pre-apply. Without
            // this, OptimisticallyApplyActorMeld bails out, FindLocalMeldIndexContaining
            // returns -1, AnimateMultiplayerConfirmedMeld is skipped, and the
            // fallback temp-visual flight fires — which is exactly the
            // "animate to single position then snap to slot" symptom.
            if (state.teamMeldsByTeam != null && state.teamMeldsByTeam.Count > 0)
            {
                string actorTeamId = move?.teamId ?? "";

                if (!string.IsNullOrEmpty(actorTeamId) &&
                    state.teamMeldsByTeam.TryGetValue(actorTeamId, out var teamMelds))
                {
                    hit = FindMeldInArray(teamMelds, meldId, wanted);
                    if (hit != null)
                        return hit;
                }

                foreach (var kv in state.teamMeldsByTeam)
                {
                    hit = FindMeldInArray(kv.Value, meldId, wanted);
                    if (hit != null)
                        return hit;
                }
            }

            if (state.teams != null)
            {
                foreach (var team in state.teams)
                {
                    hit = FindMeldInArray(team?.melds, meldId, wanted);
                    if (hit != null)
                        return hit;
                }
            }

            // 3) Local team meld snapshot from the parser (catch-all).
            hit = FindMeldInArray(state.localMelds, meldId, wanted);
            if (hit != null)
                return hit;

            return null;
        }

        private static MeldData FindMeldInArray(MeldData[] melds, string meldId, HashSet<string> wantedCardIds)
        {
            if (melds == null || melds.Length == 0)
                return null;

            if (!string.IsNullOrEmpty(meldId))
            {
                foreach (var m in melds)
                {
                    if (m != null && m.id == meldId)
                        return m;
                }
            }

            if (wantedCardIds == null || wantedCardIds.Count == 0)
                return null;

            foreach (var m in melds)
            {
                if (m?.cards == null) continue;
                for (int j = 0; j < m.cards.Length; j++)
                {
                    var cd = m.cards[j];
                    if (cd != null && wantedCardIds.Contains(cd.id))
                        return m;
                }
            }

            return null;
        }

        /// <summary>
        /// Pre-apply optimistic write of the actor's affected meld into
        /// <c>_gm.S.Players[actorIndex].Melds</c>. Required so
        /// <see cref="SimpleUIController.AnimateMultiplayerConfirmedMeld"/> and
        /// <see cref="SimpleUIController.LayoutMeldRowsForPlayer"/> can size the
        /// meld row and resolve <c>finalMeldCards.IndexOf(newCard)</c> correctly
        /// BEFORE ApplyServerState runs. Without this, ADD_TO_MELD's new cards
        /// have <c>IndexOf == -1</c> (skipped or wrong slot) and brand-new melds
        /// have cardCount=0 (wrong row size). For both CREATE and ADD this builds
        /// the *final* meld object from the server payload via
        /// <see cref="BuildMeldFromServer"/> and either appends a new entry or
        /// replaces the matching existing entry. ApplyServerState's SyncMelds
        /// re-syncs the same meld idempotently (same cardIds → same Card via
        /// GetOrMap → same GOs), so this write doesn't desynchronise state.
        /// </summary>
        private void OptimisticallyApplyActorMeld(GameState state, LastMoveData move, int actorIndex)
        {
            if (_gm == null || _gm.S == null || _gm.S.Players == null)
                return;

            if (actorIndex < 0 || actorIndex >= _gm.S.Players.Count)
                return;

            var player = _gm.S.Players[actorIndex];
            if (player == null) return;

            if (player.Melds == null)
                player.Melds = new List<Meld>();

            MeldData serverMeld = FindActorServerMeld(state, move, actorIndex);
            if (serverMeld == null)
                return;

            var visualMeld = BuildMeldFromServer(serverMeld);
            if (visualMeld == null)
                return;

            string[] movedIdsForAnimation = GetMoveCardIds(move);
            if ((movedIdsForAnimation == null || movedIdsForAnimation.Length == 0) &&
                (NormalizeMoveType(move?.type) == "MELD" || NormalizeMoveType(move?.type) == "ADD_TO_MELD"))
            {
                movedIdsForAnimation = InferMovedCardIdsFromMeldDelta(state, move, actorIndex);
            }

            RemoveMovedCardsFromActorHandForAnimation(player, move, visualMeld, movedIdsForAnimation);

            // 1) Replace by matching meld id (preferred — preserves Meld slot in
            //    Melds list across CREATE → ADD evolutions).
            string serverMeldId = !string.IsNullOrEmpty(serverMeld.id) ? serverMeld.id : null;
            if (!string.IsNullOrEmpty(serverMeldId))
            {
                for (int i = 0; i < player.Melds.Count; i++)
                {
                    var existing = player.Melds[i];
                    if (existing != null && GetMeldId(existing) == serverMeldId)
                    {
                        player.Melds[i] = visualMeld;
                        // Carry the id mapping forward.
                        _meldIds[visualMeld] = serverMeldId;
                        return;
                    }
                }
            }

            // 2) Replace by Card-reference overlap (ADD_TO_MELD where the existing
            //    meld doesn't carry an id yet on the client).
            if (visualMeld.Cards != null)
            {
                for (int i = 0; i < player.Melds.Count; i++)
                {
                    var existing = player.Melds[i];
                    if (existing?.Cards == null) continue;
                    bool overlap = false;
                    foreach (var c in visualMeld.Cards)
                    {
                        if (c != null && existing.Cards.Contains(c))
                        {
                            overlap = true;
                            break;
                        }
                    }
                    if (overlap)
                    {
                        player.Melds[i] = visualMeld;
                        if (!string.IsNullOrEmpty(serverMeldId))
                            _meldIds[visualMeld] = serverMeldId;
                        return;
                    }
                }
            }

            // 3) Brand-new meld — append at the end (matches the order
            //    state.players[actorIndex].melds will reflect on apply).
            player.Melds.Add(visualMeld);
            if (!string.IsNullOrEmpty(serverMeldId))
                _meldIds[visualMeld] = serverMeldId;
        }

        private void RemoveMovedCardsFromActorHandForAnimation(
            PlayerState player,
            LastMoveData move,
            Meld visualMeld,
            string[] movedIdsOverride = null)
        {
            if (player == null || player.Hand == null || player.Hand.Count == 0)
                return;

            string[] movedIds = movedIdsOverride != null && movedIdsOverride.Length > 0
                ? movedIdsOverride
                : GetMoveCardIds(move);
            var wanted = movedIds != null && movedIds.Length > 0
                ? new HashSet<string>(movedIds.Where(id => !string.IsNullOrEmpty(id)))
                : new HashSet<string>();

            int expectedRemoveCount = wanted.Count > 0
                ? wanted.Count
                : (visualMeld?.Cards != null ? visualMeld.Cards.Count : 0);

            int removed = 0;

            if (wanted.Count > 0)
            {
                for (int i = player.Hand.Count - 1; i >= 0; i--)
                {
                    var c = player.Hand[i];
                    string id = c != null ? GetCardId(c) : null;

                    if (!string.IsNullOrEmpty(id) && wanted.Contains(id))
                    {
                        player.Hand.RemoveAt(i);
                        removed++;
                    }
                }
            }

            // Opponent hands are represented by hidden placeholder cards that do
            // not carry the melded card ids. Remove the same number from the end
            // so their hand panel closes space during the meld/add animation too.
            int remaining = Mathf.Max(0, expectedRemoveCount - removed);
            for (int i = player.Hand.Count - 1; i >= 0 && remaining > 0; i--)
            {
                var c = player.Hand[i];
                string id = c != null ? GetCardId(c) : null;

                if (!string.IsNullOrEmpty(id) && wanted.Contains(id))
                    continue;

                if (string.IsNullOrEmpty(id) || _serverHiddenCards.Contains(c))
                {
                    player.Hand.RemoveAt(i);
                    remaining--;
                    removed++;
                }
            }

            if (removed > 0)
            {
                Debug.Log(
                    $"[MPBridge] Pre-applied meld hand shrink player={player.Name} " +
                    $"removed={removed} expected={expectedRemoveCount}"
                );
            }
        }

        /// <summary>
        /// Find the meldIndex inside the actor's server-state <c>players[].melds</c>
        /// (in screen-ordered order, same indexing scheme used everywhere else in
        /// this bridge). This matches the ordering <see cref="SyncMelds"/> will
        /// populate <c>_gm.S.Players[actorIndex].Melds</c> from on apply — so
        /// passing the returned index to
        /// <see cref="SimpleUIController.AnimateMultiplayerConfirmedMeld"/> is
        /// guaranteed to address the right meld row, even when this runs BEFORE
        /// <see cref="ApplyServerState"/>.
        /// </summary>
        private int FindActorMeldIndexInServerState(
            GameState state,
            LastMoveData move,
            int actorIndex,
            string[] movedIds)
        {
            if (state?.players == null || state.players.Length == 0)
                return -1;

            var ordered = OrderLocalFirst(state.players);
            if (actorIndex < 0 || actorIndex >= ordered.Count)
                return -1;

            var actorPlayer = ordered[actorIndex];
            if (actorPlayer?.melds == null || actorPlayer.melds.Length == 0)
                return -1;

            // 1) Match by explicit meldId from the move payload.
            string meldId = move?.meldId ?? "";
            if (!string.IsNullOrEmpty(meldId))
            {
                for (int i = 0; i < actorPlayer.melds.Length; i++)
                {
                    if (actorPlayer.melds[i] != null && actorPlayer.melds[i].id == meldId)
                        return i;
                }
            }

            // 2) Fallback: the meld containing any of the moved cardIds.
            if (movedIds != null && movedIds.Length > 0)
            {
                var wanted = new HashSet<string>(
                    movedIds.Where(id => !string.IsNullOrEmpty(id))
                );

                if (wanted.Count > 0)
                {
                    for (int i = 0; i < actorPlayer.melds.Length; i++)
                    {
                        var meld = actorPlayer.melds[i];
                        if (meld?.cards == null) continue;

                        for (int j = 0; j < meld.cards.Length; j++)
                        {
                            var cd = meld.cards[j];
                            if (cd != null && wanted.Contains(cd.id))
                                return i;
                        }
                    }
                }
            }

            return -1;
        }

        private int FindTargetMeldIndexInState(GameState state, LastMoveData move)
        {
            if (state == null || move == null)
                return -1;

            string meldId = move.meldId ?? "";

            // 1) Preferred: teamMeldsByTeam from parser.
            if (state.teamMeldsByTeam != null && state.teamMeldsByTeam.Count > 0)
            {
                if (!string.IsNullOrEmpty(move.teamId) &&
                    state.teamMeldsByTeam.TryGetValue(move.teamId, out var teamMelds) &&
                    teamMelds != null)
                {
                    int index = FindMeldIndexInArray(teamMelds, meldId, move);
                    if (index >= 0)
                        return index;
                }

                foreach (var kv in state.teamMeldsByTeam)
                {
                    int index = FindMeldIndexInArray(kv.Value, meldId, move);
                    if (index >= 0)
                        return index;
                }
            }

            // 2) Player melds fallback.
            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    if (p == null || p.melds == null)
                        continue;

                    int index = FindMeldIndexInArray(p.melds, meldId, move);
                    if (index >= 0)
                        return index;
                }
            }

            // 3) Team array fallback.
            if (state.teams != null)
            {
                foreach (var team in state.teams)
                {
                    if (team == null || team.melds == null)
                        continue;

                    int index = FindMeldIndexInArray(team.melds, meldId, move);
                    if (index >= 0)
                        return index;
                }
            }

            return -1;
        }
        private bool IsDrawLikeMove(GameState state)
        {
            if (state == null || state.lastMove == null)
                return false;

            var move = state.lastMove;
            string moveType = NormalizeMoveType(move.type);
            string source = !string.IsNullOrEmpty(move.source)
                ? move.source.Trim().ToUpperInvariant()
                : "";

            return
                moveType == "DRAW" ||
                moveType == "PICKUP_DISCARD" ||
                moveType == "TAKE_DISCARD" ||
                moveType == "DRAW_DISCARD" ||
                source == "STOCK" ||
                source == "DISCARD" ||
                source == "DISCARD_PILE";
        }

        private bool ShouldDeferRefreshForHandArrival(GameState state)
        {
            if (!IsDrawLikeMove(state))
                return false;

            string key = BuildMoveAnimationKey(state);

            if (!string.IsNullOrEmpty(key) && key == _handArrivalRefreshMoveKey)
                return true;

            if (!string.IsNullOrEmpty(key) && key == _lastAnimatedMoveKey)
                return false;

            return true;
        }

        private float GetHandArrivalRefreshDelay(GameState state)
        {
            int count = 1;

            if (state != null && state.lastMove != null)
            {
                var ids = GetMoveCardIds(state.lastMove);
                if (ids != null && ids.Length > 0)
                    count = ids.Length;
            }

            float duration = _ui != null && _ui.MultiplayerDrawAnimDuration > 0f
                ? _ui.MultiplayerDrawAnimDuration
                : 0.35f;

            return duration + Mathf.Max(0, count - 1) * 0.04f + 0.08f;
        }

        private IEnumerator ClearHandArrivalRefreshKeyAfter(float delay, string key)
        {
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            if (_handArrivalRefreshMoveKey == key)
                _handArrivalRefreshMoveKey = "";
        }
        private int FindMeldIndexInArray(MeldData[] melds, string meldId, LastMoveData move)
        {
            if (melds == null)
                return -1;

            if (!string.IsNullOrEmpty(meldId))
            {
                for (int i = 0; i < melds.Length; i++)
                {
                    if (melds[i] != null && melds[i].id == meldId)
                        return i;
                }
            }

            // Fallback if backend ever omits meldId:
            // find the meld containing all moved cardIds.
            string[] cardIds = GetMoveCardIds(move);

            if (cardIds == null || cardIds.Length == 0)
                return -1;

            var wanted = new HashSet<string>(cardIds.Where(x => !string.IsNullOrEmpty(x)));

            if (wanted.Count == 0)
                return -1;

            for (int i = 0; i < melds.Length; i++)
            {
                var m = melds[i];

                if (m == null || m.cards == null)
                    continue;

                var have = new HashSet<string>(
                    m.cards
                        .Where(c => c != null && !string.IsNullOrEmpty(c.id))
                        .Select(c => c.id)
                );

                if (wanted.All(id => have.Contains(id)))
                    return i;
            }

            return -1;
        }

        private int FindFinalMeldCardCountInState(GameState state, LastMoveData move)
        {
            if (state == null || move == null)
                return 0;

            string meldId = move.meldId ?? "";

            if (state.teamMeldsByTeam != null && state.teamMeldsByTeam.Count > 0)
            {
                if (!string.IsNullOrEmpty(move.teamId) &&
                    state.teamMeldsByTeam.TryGetValue(move.teamId, out var teamMelds) &&
                    teamMelds != null)
                {
                    int count = FindMeldCardCountInArray(teamMelds, meldId, move);
                    if (count > 0)
                        return count;
                }

                foreach (var kv in state.teamMeldsByTeam)
                {
                    int count = FindMeldCardCountInArray(kv.Value, meldId, move);
                    if (count > 0)
                        return count;
                }
            }

            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    if (p == null || p.melds == null)
                        continue;

                    int count = FindMeldCardCountInArray(p.melds, meldId, move);
                    if (count > 0)
                        return count;
                }
            }

            if (state.teams != null)
            {
                foreach (var team in state.teams)
                {
                    if (team == null || team.melds == null)
                        continue;

                    int count = FindMeldCardCountInArray(team.melds, meldId, move);
                    if (count > 0)
                        return count;
                }
            }

            return 0;
        }

        private int FindMeldCardCountInArray(MeldData[] melds, string meldId, LastMoveData move)
        {
            int index = FindMeldIndexInArray(melds, meldId, move);

            if (index < 0 || melds == null || index >= melds.Length)
                return 0;

            return melds[index]?.cards != null ? melds[index].cards.Length : 0;
        }

        private void AnimateAuthoritativePotAward(LastMoveData move, List<PlayerGameState> ordered)
        {
            if (move?.potAwarded == null)
                return;

            int actorIndex = FindScreenPlayerIndexByServerId(ordered, move.potAwarded.playerId);

            if (actorIndex < 0)
                return;

            bool actorIsLocal = actorIndex == 0;

            List<Card> frontCards = actorIsLocal
                ? ResolveLocalCardsFromServerIds(move.potAwarded.cardIds)
                : new List<Card>();

            int hiddenCount = actorIsLocal
                ? Mathf.Max(0, move.potAwarded.cardCount - frontCards.Count)
                : move.potAwarded.cardCount;

            _ui.AnimateMultiplayerMoveToHand(actorIndex, frontCards, hiddenCount, "POT");
        }
        private Card ResolveLocalCardFromServerId(string serverCardId)
        {
            if (string.IsNullOrEmpty(serverCardId))
                return null;

            if (_serverToLocal.TryGetValue(serverCardId, out var card) && card != null)
                return card;

            return null;
        }

        private List<Card> ResolveLocalCardsFromServerIds(string[] serverCardIds)
        {
            var result = new List<Card>();

            if (serverCardIds == null || serverCardIds.Length == 0)
                return result;

            foreach (string id in serverCardIds)
            {
                Card c = ResolveLocalCardFromServerId(id);

                if (c != null && !result.Contains(c))
                    result.Add(c);
            }

            return result;
        }
        // Game is active if status is IN_PROGRESS with at least 2 players
        private static bool IsGameActive(GameState state) =>
            state.players != null && state.players.Length >= 2 &&
            (state.status == "IN_PROGRESS" || state.status == "STARTING" ||
             state.status == "ACTIVE" || state.status == "IN_PROGRESS");

        // State has actual dealt cards — checks all possible sources
        private static bool HasRealCardData(GameState state) =>
            // ServerStateParser extracted myHand / hands-dict
            (state.localHand != null && state.localHand.Length > 0) ||
            // GET response: players[].handCount populated by updated ParsePlayersArray
            (state.players != null && state.players.Length > 0 &&
             state.players.Any(p => p.handCount > 0 || (p.hand != null && p.hand.Length > 0)) &&
             state.StockCount > 0);

        // True when the incoming state is an already-IN-PROGRESS game we're resuming
        // into (e.g. reconnect after the screen locked / logging back in) rather than
        // a fresh game just starting. The opening toss+deal animation must NOT replay
        // in that case — the cards are already dealt, so we just sync the board.
        // Detected from signals that are never present at the opening: a real
        // gameplay move, melds on the board, or a grown discard pile.
        private bool ResumingIntoInProgressGame(GameState state)
        {
            if (state == null)
                return false;

            // Melds on the board never exist at the opening deal.
            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    if (p != null && p.melds != null && p.melds.Length > 0)
                        return true;
                }
            }

            // A gameplay move that cannot occur during the deal (draw / meld /
            // add-to-meld / take-discard / pot pickup). We deliberately do NOT treat
            // a bare DISCARD as proof of progress because the opening's initial
            // discard flip can be reported as one — and the only cost of missing
            // that narrow case is a harmless re-show of the deal, never a wrong skip
            // of a genuine opening.
            if (state.lastMove != null)
            {
                string t = state.lastMove.type != null
                    ? state.lastMove.type.Trim().ToUpperInvariant()
                    : "";
                if (t.Contains("DRAW") || t.Contains("MELD") || t.Contains("TAKE") || t.Contains("PICK"))
                    return true;
            }

            // Past-opening signals that don't depend on the move type, so a resume
            // whose latest reported move is a bare DISCARD (ignored above) still
            // skips the deal replay. The opening deal is always round 1 and leaves
            // exactly ONE card in the discard (the initial flip); either of these
            // means real play has already happened.
            if (state.currentRound > 1)
                return true;

            if (state.discardPileCount > 1)
                return true;

            return false;
        }

        // ── Opening deal ──────────────────────────────────────────────────────

        private IEnumerator DealThenSync(GameState serverState)
        {
            _gm.InputLocked = true;

            // No fake offline deal in multiplayer.
            // The server already dealt cards. Applying fake local cards first corrupts
            // hands, turn, discard, and card IDs.
            yield return null;

            var latestState = GameSyncManager.Instance.CurrentState ?? serverState;

            ClearIdTables();
            ApplyServerState(latestState);
            ForceRebuildCardViews();

            Debug.Log("[MPBridge] Multiplayer board synced from server state");
        }

        /// <summary>
        /// Builds a full Classic deck shuffled with the game-ID as seed.
        /// Both clients use the same seed → identical animation on every screen.
        /// </summary>
        private void BuildDeterministicDeck(GameState state)
        {
            var ordered = OrderLocalFirst(state.players);
            string name0 = ordered.Count > 0 ? (ordered[0].username ?? "You") : "You";
            string name1 = ordered.Count > 1 ? (ordered[1].username ?? "Opponent") : "Opponent";

            // Deterministic seed from game ID — same on EVERY device in this match
            int seed = Math.Abs(GameModeManager.ActiveGameId?.GetHashCode() ?? 0);
            if (seed == 0) seed = 12345;
            var rng = new System.Random(seed);

            // Build a full 2-deck Classic set (108 cards with Jokers)
            var all = new List<Card>();
            for (int d = 0; d < 2; d++)
            {
                foreach (Suit s in new[] { Suit.Clubs, Suit.Diamonds, Suit.Hearts, Suit.Spades })
                    for (int r = 1; r <= 13; r++)
                        all.Add(new Card(s, (Rank)r));
                all.Add(new Card(Suit.None, Rank.Joker));
                all.Add(new Card(Suit.None, Rank.Joker));
            }

            // Fisher-Yates shuffle using the deterministic RNG
            for (int i = all.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (all[i], all[j]) = (all[j], all[i]);
            }

            _gm.S = new BuracoGameState();
            _gm.S.Rules.Version = GameVersion.Classic;
            _gm.S.Phase = TurnPhase.MustDrawOrTakeDiscard;
            _gm.S.Deck = new Deck(all);
            _gm.S.Players.Add(new Buraco.PlayerState(name0));
            _gm.S.Players.Add(new Buraco.PlayerState(name1));

            Debug.Log($"[MPBridge] Deterministic deck built — seed={seed} cards={all.Count}");
        }

        // ── Apply authoritative server state ──────────────────────────────────

        // ── Apply authoritative server state ──────────────────────────────────

        // ── Apply authoritative server state ──────────────────────────────────
        private TurnPhase ResolveTurnPhaseFromServer(GameState state, bool myTurn, bool roundEnded)
        {
            if (roundEnded || !myTurn)
                return TurnPhase.MustDrawOrTakeDiscard;

            string phase = state?.turnPhase;

            if (string.IsNullOrEmpty(phase))
                return TurnPhase.MustDrawOrTakeDiscard;

            phase = phase.Trim().ToUpperInvariant();

            if (phase == "MUST_DRAW" ||
                phase == "MUST_DRAW_OR_TAKE_DISCARD" ||
                phase == "DRAW")
            {
                return TurnPhase.MustDrawOrTakeDiscard;
            }

            if (phase == "CAN_MELD" ||
                phase == "CAN_MELD_OR_DISCARD" ||
                phase == "MELD" ||
                phase == "MELD_OR_DISCARD")
            {
                return TurnPhase.CanMeld;
            }

            if (phase == "MUST_DISCARD" ||
                phase == "MUST_DISCARD_OR_CLOSE" ||
                phase == "DISCARD")
            {
                return TurnPhase.MustDiscardOrClose;
            }

            Debug.LogWarning($"[MPBridge] Unknown server turnPhase='{phase}', defaulting to MustDrawOrTakeDiscard");
            return TurnPhase.MustDrawOrTakeDiscard;
        }
        private void ApplyServerState(GameState state)
        {
            if (state == null || _gm == null || _ui == null)
                return;

            if (ShouldIgnoreStaleStateDuringPendingAdd(state))
                return;

            // We've applied real game state → the reconnection monitor may run.
            _hasAppliedFirstState = true;

            int previousStockCount = _gm?.S?.Deck != null ? _gm.S.Deck.Count : -1;
            int previousDiscardCount = _gm?.S?.Discard != null ? _gm.S.Discard.Count : -1;

            var previousDiscardIds = new HashSet<string>(_lastDiscardIds);
            var incomingDiscardIds = GetDiscardIds(state);

            var newlyAddedDiscardIds = incomingDiscardIds
                .Where(id => !previousDiscardIds.Contains(id))
                .ToList();

            RefreshLocalPlayerId();
            // Per-state diagnostic — builds a 5-field string + Debug.Log on EVERY applied
            // state, which is costly on device and multiplies when the server emits more
            // states. Gated off by default; enable VerboseMpLogging only while debugging.
            if (VerboseMpLogging)
                Debug.Log(
                    $"[MPBridge VERIFY] auth={Auth.AuthManager.Instance?.CurrentUser?.id} " +
                    $"socket={Game.WebSocket.GameSocketClient.Instance?.ConnectedUserId} " +
                    $"sync={GameSyncManager.Instance?.LocalPlayerId} " +
                    $"bridgeLocal={_localPlayerId} " +
                    $"currentPlayer={state.currentPlayerId} " +
                    $"turnPhase={state.turnPhase}"
                );
            SyncLocalPhaseFromServer(state);

            UpdateTurnTimerFromState(state);
            TrackAutoPlayForMove(state);

            if (_gm.S == null)
                _gm.S = new BuracoGameState();

            if (_gm.S.Rules == null)
                _gm.S.Rules = new RulesConfig();

            // Apply the server's authoritative rule config so local logic (in-game
            // display, pre-checks, and the local scoreboard fallback) uses the
            // correct mode instead of always assuming Classic.
            ApplyServerRulesConfig(state);

            if (_gm.S.Players == null)
                _gm.S.Players = new List<PlayerState>();

            if (_gm.S.Discard == null)
                _gm.S.Discard = new DiscardPile();

            if (_gm.S.PotA == null)
                _gm.S.PotA = new Pot();

            if (_gm.S.PotB == null)
                _gm.S.PotB = new Pot();

            // Track hand delta before applying new state.
            var previousHandIds = new HashSet<string>(_lastLocalHandIds);
            var incomingHandIds = GetLocalHandIds(state);

            var addedCardIds = incomingHandIds
                .Where(id => !previousHandIds.Contains(id))
                .ToList();

            _cardIds.Clear();
            _meldIds.Clear();
            _serverHiddenCards.Clear();

            var ordered = OrderLocalFirst(state.players);

            int playerCount = Mathf.Max(ordered.Count, 2);

            while (_gm.S.Players.Count < playerCount)
                _gm.S.Players.Add(new PlayerState($"P{_gm.S.Players.Count + 1}"));

            while (_gm.S.Players.Count > playerCount && _gm.S.Players.Count > 0)
                _gm.S.Players.RemoveAt(_gm.S.Players.Count - 1);

            // Players / hands / melds
            // Players / hands / melds
            for (int i = 0; i < ordered.Count; i++)
            {
                var sp = ordered[i];
                var lp = _gm.S.Players[i];

                bool isLocal = IsLocalServerPlayer(sp);

                lp.ServerPlayerId = sp.PlayerId;
                lp.TeamId = sp.teamId;
                lp.SeatIndex = sp.seatIndex;

                // Remember our own seat from this full state so the flat toss_result
                // (which lacks userId) can still be rendered from our perspective.
                if (isLocal && sp.seatIndex >= 0)
                    _localSeatIndex = sp.seatIndex;

                lp.Name = !string.IsNullOrEmpty(sp.username)
                    ? sp.username
                    : (isLocal ? "You" : $"Player {i + 1}");

                lp.Score = sp.score;
                lp.Hand.Clear();

                // keep your existing hand/meld code below...



                if (isLocal)
                {
                    ServerCardData[] hand = GetCardsForLocalPlayer(state, sp);

                    if (hand != null && hand.Length > 0)
                    {
                        foreach (var cd in hand)
                            lp.Hand.Add(GetOrMap(cd));
                    }
                    else
                    {
                        int count = 0;

                        if (sp.parsedHandCount > 0)
                            count = sp.parsedHandCount;
                        else if (sp.handCount > 0)
                            count = sp.handCount;

                        for (int ci = 0; ci < count; ci++)
                            lp.Hand.Add(CreateServerHiddenCard());

                        Debug.LogWarning(
                            $"[MPBridge] Local hand has no real cards. Showing {count} hidden cards. " +
                            $"localId='{_localPlayerId}' playerId='{sp.PlayerId}' " +
                            $"localHand={state.localHand?.Length ?? 0} sp.hand={sp.hand?.Length ?? 0}"
                        );
                    }
                }
                else
                {
                    int count = 0;
                    string opponentId = sp.PlayerId;

                    if (!string.IsNullOrEmpty(opponentId) &&
                        state.opponentHandCounts != null &&
                        state.opponentHandCounts.TryGetValue(opponentId, out int serverCount))
                    {
                        count = serverCount;
                    }

                    if (count == 0 && sp.parsedHandCount > 0)
                        count = sp.parsedHandCount;

                    if (count == 0 && sp.handCount > 0)
                        count = sp.handCount;

                    if (count == 0 && sp.hand != null)
                        count = sp.hand.Length;

                    for (int ci = 0; ci < count; ci++)
                        lp.Hand.Add(CreateServerHiddenCard());
                }

                SyncMelds(lp, sp, state, isLocalPlayer: isLocal);

                Debug.Log(
                    $"[MPBridge] Player screenIndex={i} " +
                    $"id={sp.PlayerId} team={sp.teamId} " +
                    $"isLocal={isLocal} hand={lp.Hand.Count} melds={lp.Melds.Count}"
                );
            }

            // Only 2v2 should overwrite player melds with shared team melds.

            if (GameModeManager.IsTwoVsTwo)
            {
                ApplyTwoVsTwoTeamMelds(state, ordered);
            }
            // Stock / draw deck
            int stockCount = Mathf.Max(0, state.StockCount);

            var deckDummies = Enumerable.Range(0, stockCount)
                .Select(_ => CreateServerHiddenCard())
                .ToList();

            _gm.S.Deck = new Deck(deckDummies);

            // Discard pile
            _gm.S.Discard.TakeAll();

            int discardCount = Mathf.Max(0, state.DiscardCount);

            if (state.discardPile != null && state.discardPile.Length > 0)
            {
                foreach (var cd in state.discardPile)
                    _gm.S.Discard.Add(GetOrMap(cd));

                discardCount = state.discardPile.Length;
            }
            else
            {
                var topDiscard = state.TopDiscard;

                if (discardCount == 0 && topDiscard != null)
                    discardCount = 1;

                for (int i = 0; i < Mathf.Max(0, discardCount - 1); i++)
                    _gm.S.Discard.Add(CreateServerHiddenCard());

                if (topDiscard != null)
                    _gm.S.Discard.Add(GetOrMap(topDiscard));
            }

            Debug.Log(
                $"[MPBridge] Discard applied count={discardCount} " +
                $"localDiscardCards={_gm.S.Discard.Count} top={_gm.S.Discard.Top}"
            );

            // Pots
            _gm.S.PotA.Cards.Clear();
            _gm.S.PotB.Cards.Clear();

            int potACount = Mathf.Max(0, state.PotACount);
            int potBCount = Mathf.Max(0, state.PotBCount);

            // Detect a pot pickup purely from the count dropping to zero. Used as
            // a fallback animation trigger when the backend omits potAwarded.
            // (_prevPot*Count == -1 on the first apply → no false transition.)
            bool potAJustTakenByCount = _prevPotACount > 0 && potACount == 0;
            bool potBJustTakenByCount = _prevPotBCount > 0 && potBCount == 0;
            int potAPrevCount = _prevPotACount;
            int potBPrevCount = _prevPotBCount;

            _prevPotACount = potACount;
            _prevPotBCount = potBCount;

            _gm.S.PotA.Taken = potACount <= 0;
            _gm.S.PotB.Taken = potBCount <= 0;

            // The server doesn't send a per-player "potsTaken", but the Classic
            // last-card/close rules need it. Infer it: if both pots are still in
            // the morto, nobody has taken one yet (fresh round) → reset. Once a
            // pot is awarded (below) we set the taker's PotsTaken, and it
            // persists because the PlayerState objects are reused across pushes.
            if (!_gm.S.PotA.Taken && !_gm.S.PotB.Taken && _gm.S.Players != null)
            {
                foreach (var pl in _gm.S.Players)
                    if (pl != null) pl.PotsTaken = 0;
            }

            for (int i = 0; i < potACount; i++)
                _gm.S.PotA.Cards.Add(CreateServerHiddenCard());

            for (int i = 0; i < potBCount; i++)
                _gm.S.PotB.Cards.Add(CreateServerHiddenCard());

            _ui.ForceShowMultiplayerBoardVisuals();

            // Turn owner
            string currentId = ResolveCurrentPlayerId(state);

            bool roundEnded =
                string.Equals(state.status, "FINISHED", StringComparison.OrdinalIgnoreCase);

            bool validLocalPlayer =
                !string.IsNullOrEmpty(_localPlayerId) &&
                ordered.Any(p => p.PlayerId == _localPlayerId);

            bool myTurn =
                validLocalPlayer &&
                !roundEnded &&
                !string.IsNullOrEmpty(currentId) &&
                currentId == _localPlayerId;

            // 0 = local/bottom, 1 = opponent/top
            int currentScreenIndex = GetScreenIndexForPlayerId(ordered, currentId);

            if (currentScreenIndex < 0)
                currentScreenIndex = myTurn ? 0 : 1;

            _gm.S.CurrentPlayerIndex = currentScreenIndex;
            _gm.S.RoundEnded = roundEnded;
            Sync75RuleForRound(state);

            TurnPhase resolvedPhase = ResolveTurnPhaseFromServer(state, myTurn, roundEnded);
            _gm.S.Phase = resolvedPhase;

            UnlockInput(myTurn);

            // Restore phase after UnlockInput paths.
            _gm.S.Phase = resolvedPhase;

            // Turn-timeout auto-play per-turn tracking (after the hand is applied).
            // Detect the moment the turn becomes OURS (current player went from
            // not-us to us) and reset; then track "picked a card" from the hand
            // COUNT growing past its turn-start value. Count-based detection is
            // robust against the card-id churn that happens when the turn flips
            // (which previously false-marked "picked" and made the timeout discard
            // without drawing). This runs on EVERY push so the opponent's turn in
            // between two of our turns is accounted for.
            bool turnInputReady = !IsOpeningDealBlockingTurnTimer();
            bool turnBecameMine = turnInputReady && myTurn && _lastAutoPlayCurrentId != _localPlayerId;

            if (turnInputReady)
                _lastAutoPlayCurrentId = currentId;

            int localHandCount =
                (_gm.S.Players.Count > 0 && _gm.S.Players[0] != null && _gm.S.Players[0].Hand != null)
                    ? _gm.S.Players[0].Hand.Count
                    : 0;

            if (turnBecameMine)
            {
                _handCountAtTurnStart = localHandCount;
                _pickedCardThisTurn = false;

                _autoDrawTriggeredThisTurn = false;
                _autoDiscardTriggeredThisTurn = false;
                _autoDiscardPending = false;
                _autoDrawStartHandCount = -1;
                _timeoutAutoPlayTurnKey = null;

                _timeoutDiscardSentThisTurn = false;
                _timeoutDiscardSentTurnKey = null;

                _turnAutoDrawSentThisTurn = false;
                _turnAutoDiscardSentThisTurn = false;
                _turnAutoStartHandCount = localHandCount;
                _localTurnWasActive = true;

                if (_timeoutAutoPlayCo != null)
                {
                    StopCoroutine(_timeoutAutoPlayCo);
                    _timeoutAutoPlayCo = null;
                }

                if (_localTurnTimeoutWatcherCo != null)
                {
                    StopCoroutine(_localTurnTimeoutWatcherCo);
                    _localTurnTimeoutWatcherCo = null;
                }

                StopTurnAutoStepRoutine();

                string watcherKey = $"{state.currentRound}:{state.currentTurnIndex}:{currentId}";
                float seconds = watcherKey == _dealReleasedTimerTurnKey
                    ? GetFullTurnDurationFromState(state)
                    : GetTurnSecondsFromState(state);

                _turnAutoStepCo = StartCoroutine(
                    TurnAutoStepRoutine(watcherKey, seconds, localHandCount)
                );
            }
            if (turnInputReady && !myTurn)
            {
                // Our turn just ended (commonly via timeout auto-play). Restore any
                // optimistically-staged meld cards the server did NOT confirm —
                // otherwise they sit stranded on a meld row, unselectable, until a
                // much later state sync. ResetAfterRejectedMultiplayerMove re-homes
                // them into the hand, re-enables selection, and clears the latched
                // suppressRefresh. (Committed melds are untouched — their cards live
                // in the meld model, not the hand, so the restore skips them.)
                if (_localTurnWasActive)
                {
                    _localTurnWasActive = false;
                    _ui?.ResetAfterRejectedMultiplayerMove();
                }

                StopTurnAutoStepRoutine();

                _autoDrawTriggeredThisTurn = false;
                _autoDiscardTriggeredThisTurn = false;
                _autoDiscardPending = false;

                if (_timeoutAutoPlayCo != null)
                {
                    StopCoroutine(_timeoutAutoPlayCo);
                    _timeoutAutoPlayCo = null;
                }

                if (_localTurnTimeoutWatcherCo != null)
                {
                    StopCoroutine(_localTurnTimeoutWatcherCo);
                    _localTurnTimeoutWatcherCo = null;
                }

                _localTurnTimeoutWatcherKey = null;
            }
            // Latched: once the hand has grown past the turn-start count, we've
            // picked a card (drew or took the discard pile) this turn.
            if (turnInputReady && myTurn && _handCountAtTurnStart >= 0 && localHandCount > _handCountAtTurnStart)
                _pickedCardThisTurn = true;

            // Sync UI internal hand order.
            _ui.ReconcileMultiplayerHandOrders();

            // Clear invalid selections.
            if (_selected?.GetValue(_ui) is HashSet<Card> selectedSet)
            {
                if (_gm.S.Players.Count > 0)
                {
                    var localHandSet = new HashSet<Card>(_gm.S.Players[0].Hand);
                    selectedSet.RemoveWhere(c => c == null || !localHandSet.Contains(c));
                }
                else
                {
                    selectedSet.Clear();
                }
            }

            // Labels
            string localName = _gm.S.Players.Count > 0 ? _gm.S.Players[0].Name : "You";
            string opponentName = _gm.S.Players.Count > 1 ? _gm.S.Players[1].Name : "Opponent";

            if (LocalPlayerNameLabel != null)
                LocalPlayerNameLabel.text = myTurn ? $"► {localName}" : localName;

            if (OpponentNameLabel != null)
                OpponentNameLabel.text = !myTurn && !roundEnded ? $"► {opponentName}" : opponentName;

            // Backend-confirmed meld animation.
            bool startedConfirmedMeldAnimation = false;

            var pendingMeldAnim = TryBuildConfirmedPendingMeldAnimation();

            if (pendingMeldAnim != null)
            {
                startedConfirmedMeldAnimation =
                    _ui.AnimateMultiplayerConfirmedMeld(
                        pendingMeldAnim.Cards,
                        pendingMeldAnim.PlayerIndex,
                        pendingMeldAnim.MeldIndex
                    );

                if (startedConfirmedMeldAnimation)
                    ClearPendingMeldAnimation();
            }

            // Backend-confirmed pot award animation.
            bool potAwardedToLocal = false;
            bool startedPotAwardAnimation = false;

            var potAward = state.lastMove != null ? state.lastMove.potAwarded : null;

            if (!_backendOpeningDealRunning && potAward != null)
            {
                string[] awardCardIds = potAward.cardIds ?? Array.Empty<string>();

                string potAwardSignature =
                    $"{state.gameId}:{potAward.playerId}:{potAward.potIndex}:{potAward.cardCount}:{string.Join(",", awardCardIds)}";

                bool shouldAnimatePotAward =
                    !string.IsNullOrEmpty(potAward.playerId) &&
                    potAward.cardCount > 0 &&
                    potAwardSignature != _lastPotAwardSignature;

                if (shouldAnimatePotAward)
                {
                    potAwardedToLocal = potAward.playerId == _localPlayerId;

                    int targetPlayerIndex = potAwardedToLocal ? 0 : 1;

                    Debug.Log(
                        $"[MPBridge] Pot awarded confirmed. " +
                        $"player={potAward.playerId} local={potAwardedToLocal} " +
                        $"targetIndex={targetPlayerIndex} potIndex={potAward.potIndex} " +
                        $"cards={potAward.cardCount}"
                    );

                    // Local: animate the REAL cards now in our hand. Remote:
                    // animate the face-down pot placeholders to the opponent.
                    if (potAwardedToLocal)
                        startedPotAwardAnimation =
                            _ui.AnimateLocalPotCardsToHand(GetLocalHandCardsByIds(addedCardIds));
                    else
                        startedPotAwardAnimation =
                            _ui.AnimateMultiplayerPotAward(
                                targetPlayerIndex,
                                potAward.potIndex,
                                potAward.cardCount
                            );

                    MarkPlayerTookPot(targetPlayerIndex);

                    _lastPotAwardSignature = potAwardSignature;
                }
            }
            else if (!_backendOpeningDealRunning && potAward == null)
            {
                // Fallback when the backend doesn't send lastMove.potAwarded.
                // We infer a pot pickup from EITHER:
                //   • a pot's card count dropping to zero, OR
                //   • the LOCAL hand suddenly gaining many cards at once (a pot
                //     is ~11 cards; a normal draw is 1–2), which is the
                //     "cards suddenly appear in my hand" symptom.
                bool localHandGrewBig = addedCardIds.Count >= 6;

                if (potAJustTakenByCount || potBJustTakenByCount || localHandGrewBig)
                {
                    // A big local-hand jump means WE took the pot. Otherwise the
                    // taker is whoever made the last move / owns the turn.
                    string takerId = localHandGrewBig
                        ? _localPlayerId
                        : (state.lastMove != null && !string.IsNullOrEmpty(state.lastMove.playerId)
                            ? state.lastMove.playerId
                            : currentId);

                    potAwardedToLocal = takerId == _localPlayerId;
                    int targetPlayerIndex = potAwardedToLocal ? 0 : 1;

                    int cardCountHint =
                        potAJustTakenByCount ? potAPrevCount :
                        potBJustTakenByCount ? potBPrevCount :
                        addedCardIds.Count;

                    Debug.Log(
                        $"[MPBridge] Pot pickup inferred (dropA={potAJustTakenByCount} " +
                        $"dropB={potBJustTakenByCount} handGrew={addedCardIds.Count}). " +
                        $"taker={takerId} local={potAwardedToLocal} hint={cardCountHint}"
                    );

                    // Local: animate the REAL cards now in our hand. Remote:
                    // let the UI pick which pot to fly from its own pot lists.
                    if (potAwardedToLocal)
                        startedPotAwardAnimation =
                            _ui.AnimateLocalPotCardsToHand(GetLocalHandCardsByIds(addedCardIds));
                    else
                        startedPotAwardAnimation =
                            _ui.AnimateMultiplayerPotAwardAuto(targetPlayerIndex, cardCountHint);

                    MarkPlayerTookPot(targetPlayerIndex);
                }
            }

            // If backend awarded a pot to local player, many cards may enter hand.
            // Do not animate them as normal deck/discard draw cards.
            bool skipNormalAddedCardAnimation =
                potAwardedToLocal &&
                startedPotAwardAnimation;

            // Start this before NotifyStateChanged(), because that refresh pass
            // snaps non-animating hand cards into final slots. Registering the
            // tweens first lets existing cards slide aside for the incoming cards.
            if (!_backendOpeningDealRunning &&
                !skipNormalAddedCardAnimation &&
                myTurn &&
                addedCardIds.Count > 0)
            {
                var addedCards = new List<Card>();

                if (_gm.S.Players.Count > 0)
                {
                    foreach (var c in _gm.S.Players[0].Hand)
                    {
                        string id = GetCardId(c);

                        if (!string.IsNullOrEmpty(id) && addedCardIds.Contains(id))
                            addedCards.Add(c);
                    }
                }

                string animationSource = ResolveDrawAnimationSource(
                    previousStockCount,
                    stockCount,
                    previousDiscardCount,
                    discardCount,
                    addedCardIds.Count
                );

                Debug.Log(
                    $"[MPBridge] Animating added cards source={animationSource} " +
                    $"cards={string.Join(",", addedCardIds)}"
                );

                _ui.AnimateMultiplayerCardsToLocalHand(addedCards, animationSource);
            }

            _gm.NotifyStateChanged();

            // Discard animation tracking.
            if (!_discardTrackerReady)
            {
                _lastDiscardIds.Clear();
                _lastDiscardIds.UnionWith(incomingDiscardIds);
                _discardTrackerReady = true;
            }
            else
            {
                // NOTE: Do NOT animate opponent discard here.
                // TryPlayAuthoritativeMoveAnimation already plays the authoritative
                // discard animation via AnimateAuthoritativeDiscard using lastMove data.
                // Animating here too causes a duplicate "ghost" flight from the wrong panel
                // (e.g. HandPanelP2 right-side panel in 1v1 where no player sits).
                _lastDiscardIds.Clear();
                _lastDiscardIds.UnionWith(incomingDiscardIds);
            }

            // Save latest hand ids after applying state.
            _lastLocalHandIds = incomingHandIds;

            localHandCount = _gm.S.Players.Count > 0 ? _gm.S.Players[0].Hand.Count : -1;
            int opponentHandCount = _gm.S.Players.Count > 1 ? _gm.S.Players[1].Hand.Count : -1;

            Debug.Log(
                $"[MPBridge] ApplyServerState " +
                $"myTurn={myTurn} phase={_gm.S.Phase} serverTurnPhase='{state.turnPhase}' " +
                $"currentId='{currentId}' localId='{_localPlayerId}' " +
                $"validLocal={validLocalPlayer} currentIndex={_gm.S.CurrentPlayerIndex} " +
                $"localHand={localHandCount} opponentHand={opponentHandCount} " +
                $"stock={stockCount} discardCount={discardCount} " +
                $"potA={potACount} potB={potBCount} " +
                $"meldAnim={startedConfirmedMeldAnimation} potAnim={startedPotAwardAnimation} " +
                $"players=[{string.Join(",", ordered.Select(p => p.PlayerId))}]"
            );
        }
        private void TryShowLocalEndPanelFromState(GameState state)
        {
            if (_localEndPanelShown)
                return;

            if (state == null || _gm == null || _gm.S == null || _ui == null)
                return;

            bool finished =
                string.Equals(state.status, "FINISHED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(state.status, "COMPLETED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(state.status, "ENDED", StringComparison.OrdinalIgnoreCase) ||
                // A game that was abandoned while THIS device was backgrounded
                // comes back as ABANDONED/ABORTED on the resume state fetch — treat
                // it as finished too, otherwise the match keeps "running" here even
                // though it ended for everyone else.
                string.Equals(state.status, "ABANDONED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(state.status, "ABORTED", StringComparison.OrdinalIgnoreCase) ||
                _gm.S.RoundEnded;

            if (!finished)
                return;

            _localEndPanelShown = true;

            _gm.S.RoundEnded = true;
            _gm.InputLocked = true;

            // When a MatchResultPanel is wired, show the authoritative scoreboard
            // from this finished state. This is deduped via _normalGameEndHandled
            // so the game:end socket event won't show it twice — and crucially it
            // also covers the RESUME case where we fetch a finished/abandoned state
            // over REST and never receive the game:end event (app was backgrounded
            // when the match actually ended). Do NOT dump the score breakdown onto
            // the GameOverPanel.
            if (MatchResultPanel != null)
            {
                _gm.NotifyStateChanged();

                if (!_normalGameEndHandled)
                {
                    _normalGameEndHandled = true;

                    string gid = !string.IsNullOrEmpty(state.gameId) ? state.gameId
                        : (!string.IsNullOrEmpty(state.id) ? state.id
                        : (GameSyncManager.Instance != null ? GameSyncManager.Instance.ActiveGameId : null));

                    ShowMatchResultFromServer(gid, "Match finished.");
                }

                return;
            }

            int winnerIndex = -1;

            if (_gm.S.EndInfo != null && _gm.S.EndInfo.WinnerIndex >= 0)
            {
                winnerIndex = _gm.S.EndInfo.WinnerIndex;
            }
            else if (_gm.S.Players != null && _gm.S.Players.Count > 0)
            {
                int bestScore = _gm.S.Players[0].Score;
                winnerIndex = 0;
                bool tie = false;

                for (int i = 1; i < _gm.S.Players.Count; i++)
                {
                    if (_gm.S.Players[i].Score > bestScore)
                    {
                        bestScore = _gm.S.Players[i].Score;
                        winnerIndex = i;
                        tie = false;
                    }
                    else if (_gm.S.Players[i].Score == bestScore)
                    {
                        tie = true;
                    }
                }

                if (tie)
                    winnerIndex = -1;
            }

            string reason = "Match finished.";

            if (_gm.S.EndInfo != null && !string.IsNullOrEmpty(_gm.S.EndInfo.Reason))
                reason = _gm.S.EndInfo.Reason;
            else if (state.lastMove != null && !string.IsNullOrEmpty(state.lastMove.type))
                reason = $"Last move: {state.lastMove.type}";

            var lines = new List<string>();
            lines.Add(reason);
            lines.Add("");

            if (_gm.S.Players != null)
            {
                for (int i = 0; i < _gm.S.Players.Count; i++)
                {
                    var p = _gm.S.Players[i];
                    if (p == null)
                        continue;

                    int meldPoints = p.Melds != null
                        ? p.Melds.Sum(m => Scoring.MeldPoints(m, _gm.S.Rules))
                        : 0;

                    int handPenalty = p.Hand != null
                        ? p.Hand.Sum(c => Scoring.CardPoints(c, _gm.S.Rules))
                        : 0;

                    lines.Add(
                        $"{p.Name}\n" +
                        $"Score: {p.Score}\n" +
                        $"Meld points: {meldPoints}\n" +
                        $"Hand penalty: -{handPenalty}\n" +
                        $"Cards left: {(p.Hand != null ? p.Hand.Count : 0)}\n" +
                        $"Pots taken: {p.PotsTaken}\n" +
                        $"Buraco: {(p.HasBuraco ? "Yes" : "No")}"
                    );
                    lines.Add("");
                }
            }

            lines.Add($"Deck cards left: {(_gm.S.Deck != null ? _gm.S.Deck.Count : 0)}");
            lines.Add($"Discard cards: {(_gm.S.Discard != null ? _gm.S.Discard.Count : 0)}");
            lines.Add($"Pot A: {(_gm.S.PotA.Taken ? "Taken" : "Available")} ({_gm.S.PotA.Cards.Count})");
            lines.Add($"Pot B: {(_gm.S.PotB.Taken ? "Taken" : "Available")} ({_gm.S.PotB.Cards.Count})");

            var info = new GameEndInfo
            {
                Type = GameEndType.MatchEnd,
                WinnerIndex = winnerIndex,
                Reason = string.Join("\n", lines)
            };

            var method = typeof(SimpleUIController).GetMethod(
                "OnGameEnded",
                BindingFlags.NonPublic | BindingFlags.Instance
            );

            method?.Invoke(_ui, new object[] { info });

            _gm.NotifyStateChanged();
        }
        // Maps the server's mode / endMode / makart onto the local RulesConfig.
        // Falls back to the room variant when the game state omits the mode, and
        // leaves the existing value untouched if neither is available (so we never
        // regress to a wrong default mid-game).
        private void ApplyServerRulesConfig(GameState state)
        {
            if (_gm == null || _gm.S == null || _gm.S.Rules == null || state == null)
                return;

            // ── Version (Classic / Professional) ─────────────────────────────
            string modeStr = !string.IsNullOrEmpty(state.mode)
                ? state.mode
                : (RoomManager.Instance != null && RoomManager.Instance.CurrentRoom != null
                    ? RoomManager.Instance.CurrentRoom.mode
                    : null);

            if (!string.IsNullOrEmpty(modeStr))
            {
                _gm.S.Rules.Version = modeStr.Trim().ToUpperInvariant() == "PROFESSIONAL"
                    ? GameVersion.Professional
                    : GameVersion.Classic;

                // Keep GameModeManager.IsProfessional/IsClassic in sync with the
                // authoritative mode so any code reading those flags is correct.
                GameModeManager.SetActiveRulesMode(modeStr);
            }

            // ── End mode (Direct / Indirect) — Professional only ─────────────
            string endModeStr = !string.IsNullOrEmpty(state.endMode)
                ? state.endMode
                : (RoomManager.Instance != null && RoomManager.Instance.CurrentRoom != null
                    ? RoomManager.Instance.CurrentRoom.endMode
                    : null);

            if (_gm.S.Rules.Version == GameVersion.Professional && !string.IsNullOrEmpty(endModeStr))
            {
                _gm.S.Rules.EndMode = endModeStr.Trim().ToUpperInvariant() == "DIRECT"
                    ? EndMode.Direct
                    : EndMode.Indirect;
            }

            // ── MAKART option — Professional only ────────────────────────────
            if (_gm.S.Rules.Version == GameVersion.Professional)
            {
                // state.makart is a bool that defaults false; prefer it, but fall
                // back to the room's flag when the game state didn't carry it.
                bool makart = state.makart;
                if (!makart && RoomManager.Instance != null && RoomManager.Instance.CurrentRoom != null)
                    makart = RoomManager.Instance.CurrentRoom.makart;

                _gm.S.Rules.MakartOption = makart;
            }
            else
            {
                _gm.S.Rules.MakartOption = false;
            }
        }

        private void UpdateScreenLayoutFromState(GameState state)
        {
            if (state == null)
                return;

            string variant = !string.IsNullOrEmpty(state.variant)
                ? state.variant.Trim().ToUpperInvariant()
                : "";

            int serverPlayerCount = state.players != null ? state.players.Length : 0;

            _screenIsTwoVsTwo =
                variant == "TWO_VS_TWO" ||
                variant == "2V2" ||
                serverPlayerCount >= 4;

            _screenPlayerCount = _screenIsTwoVsTwo ? 4 : 2;

            Debug.Log(
                $"[MPBridge] Layout from SERVER variant={variant} " +
                $"serverPlayers={serverPlayerCount} twoVsTwo={_screenIsTwoVsTwo}"
            );
        }
        private void ApplyTwoVsTwoTeamMelds(GameState state, List<PlayerGameState> ordered)
        {
            if (state == null || ordered == null || ordered.Count == 0)
                return;

            if (_gm == null || _gm.S == null || _gm.S.Players == null)
                return;

            string localTeamId = ordered[0].teamId;

            if (string.IsNullOrEmpty(localTeamId))
            {
                Debug.LogWarning("[MPBridge] 2v2 team meld sync failed: localTeamId empty");
                return;
            }

            string opponentTeamId = ordered
                .FirstOrDefault(p => p != null && p.teamId != localTeamId)
                ?.teamId;

            if (string.IsNullOrEmpty(opponentTeamId))
            {
                Debug.LogWarning($"[MPBridge] 2v2 team meld sync failed: opponentTeamId empty. localTeam={localTeamId}");
                return;
            }

            MeldData[] localTeamMeldData = GetTeamMeldsFromState(state, localTeamId);
            MeldData[] opponentTeamMeldData = GetTeamMeldsFromState(state, opponentTeamId);

            // Clear all player melds first, because in 2v2 melds are team-owned.
            foreach (var p in _gm.S.Players)
            {
                if (p != null)
                    p.Melds.Clear();
            }

            var localTeamMelds = new List<Meld>();
            var opponentTeamMelds = new List<Meld>();

            foreach (var md in localTeamMeldData)
            {
                var m = BuildMeldFromServer(md);
                if (m != null)
                    localTeamMelds.Add(m);
            }

            foreach (var md in opponentTeamMeldData)
            {
                var m = BuildMeldFromServer(md);
                if (m != null)
                    opponentTeamMelds.Add(m);
            }

            if (_gm.S.Players.Count > 0)
                _gm.S.Players[0].Melds = localTeamMelds;

            if (_gm.S.Players.Count > 1)
                _gm.S.Players[1].Melds = opponentTeamMelds;

            if (_gm.S.Players.Count > 2)
                _gm.S.Players[2].Melds = localTeamMelds;

            if (_gm.S.Players.Count > 3)
                _gm.S.Players[3].Melds = opponentTeamMelds;

            Debug.Log(
                $"[MPBridge] 2v2 team melds applied " +
                $"localTeam={localTeamId} localMelds={localTeamMelds.Count} " +
                $"opponentTeam={opponentTeamId} opponentMelds={opponentTeamMelds.Count}"
            );
        }
        private Meld BuildMeldFromServer(MeldData sm)
        {
            if (sm == null)
                return null;

            var serverCards = new List<Card>();

            if (sm.cards != null)
            {
                foreach (var cd in sm.cards)
                    serverCards.Add(GetOrMap(cd));
            }

            if (serverCards.Count == 0)
                return null;

            RulesConfig rules =
                _gm != null && _gm.S != null && _gm.S.Rules != null
                    ? _gm.S.Rules
                    : new RulesConfig();

            Meld normalizedMeld = null;

            string serverType = sm.type != null
                ? sm.type.Trim().ToUpperInvariant()
                : "";

            if (serverType == "RUN")
            {
                if (MeldValidator.TryCreateMeld(serverCards.ToList(), rules, out var offlineRun, out _) &&
                    offlineRun.Type == MeldType.Run)
                {
                    normalizedMeld = offlineRun;
                }
                else
                {
                    normalizedMeld = new Meld
                    {
                        Type = MeldType.Run,
                        Cards = serverCards.ToList()
                    };
                }
            }
            else if (serverType == "SET")
            {
                if (MeldValidator.TryCreateMeld(serverCards.ToList(), rules, out var offlineSet, out _) &&
                    offlineSet.Type == MeldType.Set)
                {
                    normalizedMeld = offlineSet;
                }
                else
                {
                    normalizedMeld = new Meld
                    {
                        Type = MeldType.Set,
                        Cards = serverCards
                            .OrderBy(c => c != null && rules.IsWild(c) ? 1 : 0)
                            .ToList()
                    };
                }
            }
            else if (MeldValidator.TryCreateMeld(serverCards.ToList(), rules, out var inferred, out var inferReason))
            {
                normalizedMeld = inferred;
            }
            else
            {
                normalizedMeld = new Meld
                {
                    Type = LooksLikeRunByShape(serverCards, rules) ? MeldType.Run : MeldType.Set,
                    Cards = serverCards.ToList()
                };

                Debug.LogWarning(
                    $"[MPBridge] Could not fully infer meld with offline validator. " +
                    $"reason='{inferReason}' fallbackType={normalizedMeld.Type} cards=[{string.Join(",", serverCards)}]"
                );
            }

            if (sm.isBuraco || sm.isCanasta)
                normalizedMeld.BuracoType = (sm.isClean || sm.isNatural) ? BuracoType.Clean : BuracoType.Dirty;
            else
                normalizedMeld.BuracoType = BuracoType.None;

            normalizedMeld.IsBuracoOf2 =
                rules.Version == GameVersion.Professional &&
                normalizedMeld.Cards != null &&
                normalizedMeld.Cards.Count >= 7 &&
                normalizedMeld.Cards.All(c => c != null && c.Rank == Rank.Two);

            if (normalizedMeld.IsBuracoOf2)
                normalizedMeld.BuracoType = BuracoType.Clean;

            if (!string.IsNullOrEmpty(sm.id))
            {
                _meldIds[normalizedMeld] = sm.id;

                Debug.Log(
                    $"[MPBridge] Mapped meld serverId={sm.id} " +
                    $"teamId={sm.teamId} type={normalizedMeld.Type} " +
                    $"cards=[{string.Join(",", normalizedMeld.Cards)}]"
                );
            }
            else
            {
                Debug.LogWarning("[MPBridge] Server meld has no id; add-to-meld will not work for this meld.");
            }

            return normalizedMeld;
        }

        private MeldData[] GetTeamMeldsFromState(GameState state, string teamId)
        {
            if (state == null || string.IsNullOrEmpty(teamId))
                return Array.Empty<MeldData>();

            // Preferred backend contract:
            // teamMelds: { "1": [...], "2": [...] }
            if (state.teamMeldsByTeam != null &&
                state.teamMeldsByTeam.TryGetValue(teamId, out var teamMelds) &&
                teamMelds != null)
            {
                Debug.Log($"[MPBridge] teamMeldsByTeam[{teamId}] count={teamMelds.Length}");
                return teamMelds;
            }

            // Fallback: collect melds from ALL players on this team.
            // Do not return only the first matching player.
            var collected = new List<MeldData>();
            var seenMeldIds = new HashSet<string>();

            if (state.players != null)
            {
                foreach (var p in state.players)
                {
                    if (p == null)
                        continue;

                    if (p.teamId != teamId)
                        continue;

                    if (p.melds == null || p.melds.Length == 0)
                        continue;

                    foreach (var m in p.melds)
                    {
                        if (m == null)
                            continue;

                        string id = m.id ?? "";

                        // Avoid duplicates if backend repeats team melds on both teammates.
                        if (!string.IsNullOrEmpty(id))
                        {
                            if (!seenMeldIds.Add(id))
                                continue;
                        }

                        collected.Add(m);
                    }
                }
            }

            Debug.Log($"[MPBridge] Fallback collected team={teamId} melds={collected.Count}");

            return collected.ToArray();
        }
        private string ResolveDrawAnimationSource(
            int previousStockCount,
            int currentStockCount,
            int previousDiscardCount,
            int currentDiscardCount,
            int addedCardCount)
        {
            if (addedCardCount <= 0)
                return "UNKNOWN";

            // Stock draw: stock count goes down by 1 and hand gets 1 card.
            if (previousStockCount >= 0 &&
                currentStockCount < previousStockCount &&
                addedCardCount == 1)
            {
                return "STOCK";
            }

            // Discard pickup: discard count goes down and hand gets one or more cards.
            if (previousDiscardCount >= 0 &&
                currentDiscardCount < previousDiscardCount &&
                addedCardCount >= 1)
            {
                return "DISCARD";
            }

            return "STOCK";
        }
        // ── Meld sync ─────────────────────────────────────────────────────────

        private void SyncMelds(PlayerState lp, ServerPlayer sp, GameState state, bool isLocalPlayer = false)
        {
            if (lp == null)
                return;

            lp.Melds.Clear();

            if (state == null || sp == null)
                return;

            // ─────────────────────────────────────────────────────────────
            // 1v1 / normal player meld sync
            // Local player:
            // Prefer myMelds because backend sends authenticated player's melds there.
            // ─────────────────────────────────────────────────────────────
            if (isLocalPlayer && state.localMelds != null && state.localMelds.Length > 0)
            {
                foreach (var sm in state.localMelds)
                    AddMeld(lp, sm);

                Debug.Log($"[MPBridge] SyncMelds local from myMelds count={lp.Melds.Count}");
                return;
            }

            // ─────────────────────────────────────────────────────────────
            // Player-level melds from players[].melds
            // This should be the normal source for opponent melds in 1v1.
            // ─────────────────────────────────────────────────────────────
            if (sp.melds != null && sp.melds.Length > 0)
            {
                foreach (var sm in sp.melds)
                    AddMeld(lp, sm);

                Debug.Log(
                    $"[MPBridge] SyncMelds player={sp.PlayerId} " +
                    $"from players[].melds count={lp.Melds.Count}"
                );

                return;
            }

            // ─────────────────────────────────────────────────────────────
            // teamMelds fallback.
            // This fixes 1v1 when backend stores melds by team instead of player.
            // In 1v1 each player is usually their own team.
            // ─────────────────────────────────────────────────────────────
            if (!string.IsNullOrEmpty(sp.teamId) &&
                state.teamMeldsByTeam != null &&
                state.teamMeldsByTeam.TryGetValue(sp.teamId, out var teamMelds) &&
                teamMelds != null &&
                teamMelds.Length > 0)
            {
                foreach (var sm in teamMelds)
                    AddMeld(lp, sm);

                Debug.Log(
                    $"[MPBridge] SyncMelds player={sp.PlayerId} " +
                    $"team={sp.teamId} from teamMelds count={lp.Melds.Count}"
                );

                return;
            }

            // ─────────────────────────────────────────────────────────────
            // teams[] fallback.
            // ─────────────────────────────────────────────────────────────
            if (state.teams != null)
            {
                string pid = sp.PlayerId;

                var team = state.teams.FirstOrDefault(t =>
                    t != null &&
                    t.playerIds != null &&
                    (
                        (!string.IsNullOrEmpty(pid) && t.playerIds.Contains(pid)) ||
                        t.playerIds.Any(id => id == sp.id || id == sp.userId || id == sp.playerId)
                    ));

                if (team != null && team.melds != null && team.melds.Length > 0)
                {
                    foreach (var sm in team.melds)
                        AddMeld(lp, sm);

                    Debug.Log(
                        $"[MPBridge] SyncMelds player={sp.PlayerId} " +
                        $"from teams[] count={lp.Melds.Count}"
                    );

                    return;
                }
            }

            Debug.Log(
                $"[MPBridge] SyncMelds EMPTY player={sp.PlayerId} " +
                $"isLocal={isLocalPlayer} team={sp.teamId} " +
                $"spMelds={sp.melds?.Length ?? 0} " +
                $"myMelds={state.localMelds?.Length ?? 0} " +
                $"teamMeldsKnown={(state.teamMeldsByTeam != null ? state.teamMeldsByTeam.Count : 0)}"
            );
        }
        private bool IsDiscardLikeMove(GameState state)
        {
            if (state == null || state.lastMove == null)
                return false;

            string moveType = NormalizeMoveType(state.lastMove.type);
            return moveType == "DISCARD" || moveType == "TIMEOUT_DISCARD";
        }

        private bool ShouldDeferRefreshForLocalDiscardArrival(GameState state)
        {
            if (_suppressAuthoritativeMoveAnimation)
                return false;

            if (!IsDiscardLikeMove(state))
                return false;

            string moveKey = BuildMoveAnimationKey(state);

            if (!string.IsNullOrEmpty(moveKey) &&
                (moveKey == _lastAnimatedMoveKey || moveKey == _discardArrivalRefreshMoveKey))
                return false;

            string actorId = !string.IsNullOrEmpty(state.lastMove.playerId)
                ? state.lastMove.playerId
                : "";

            if (string.IsNullOrEmpty(actorId))
                return false;

            var ordered = OrderLocalFirst(state.players);
            int actorIndex = FindScreenPlayerIndexByServerId(ordered, actorId);

            // Remote discards are handled by ProcessRemoteState() on the old board.
            // This defer path is only for the local actor, whose server state arrives before
            // the visual discard can be safely finalized.
            return actorIndex == 0;
        }

        private float GetDiscardArrivalRefreshDelay()
        {
            float discardDur = _ui != null && _ui.DiscardCurveData != null
                ? _ui.DiscardCurveData.DesiredDuration
                : 0.40f;

            return Mathf.Max(0.40f, discardDur + 0.12f);
        }

        private IEnumerator ClearDiscardArrivalRefreshKeyAfter(float delay, string key)
        {
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            if (_discardArrivalRefreshMoveKey == key)
                _discardArrivalRefreshMoveKey = "";
        }
        private void AddMeld(PlayerState player, MeldData sm)
        {
            if (player == null)
                return;

            var meld = BuildMeldFromServer(sm);

            if (meld != null)
                player.Melds.Add(meld);
        }
        private bool LooksLikeRunByShape(List<Card> cards, RulesConfig rules)
        {
            if (cards == null || cards.Count < 3)
                return false;

            var naturals = cards
                .Where(c => c != null && !rules.IsWild(c) && !c.IsJoker && c.Suit != Suit.None)
                .ToList();

            if (naturals.Count < 2)
                return false;

            bool sameSuit = naturals.All(c => c.Suit == naturals[0].Suit);
            bool sameRank = naturals.All(c => c.Rank == naturals[0].Rank);

            // Same suit + different ranks means it is probably a run,
            // especially for Joker + 3 + 4.
            return sameSuit && !sameRank;
        }
        private List<Card> NormalizeSetCardsLikeBackend(List<Card> cards, RulesConfig rules)
        {
            if (cards == null)
                return new List<Card>();

            // Backend says SET = naturals first then wilds.
            return cards
                .OrderBy(c => c != null && rules.IsWild(c) ? 1 : 0)
                .ToList();
        }

        private List<Card> NormalizeRunCardsLikeOffline(List<Card> cards, RulesConfig rules)
        {
            if (cards == null)
                return new List<Card>();

            // Best path: ask offline validator to sort.
            if (MeldValidator.TryCreateMeld(cards.ToList(), rules, out var offlineMeld, out _) &&
                offlineMeld.Type == MeldType.Run)
            {
                return offlineMeld.Cards.ToList();
            }

            // Fallback: high-to-low, wild in first internal gap, else lower end.
            var wilds = cards.Where(c => c != null && rules.IsWild(c)).ToList();
            var naturals = cards.Where(c => c != null && !rules.IsWild(c)).ToList();

            bool aceHigh =
                naturals.Any(c =>
                    c.Rank == Rank.Ten ||
                    c.Rank == Rank.Jack ||
                    c.Rank == Rank.Queen ||
                    c.Rank == Rank.King ||
                    c.Rank == Rank.Ace);

            int Value(Card c)
            {
                if (c.Rank == Rank.Ace)
                    return aceHigh ? 14 : 1;

                return (int)c.Rank;
            }

            var sortedNaturals = naturals
                .OrderByDescending(Value)
                .ToList();

            if (wilds.Count == 0)
                return sortedNaturals;

            var wild = wilds[0];

            for (int i = 1; i < sortedNaturals.Count; i++)
            {
                int prev = Value(sortedNaturals[i - 1]);
                int cur = Value(sortedNaturals[i]);

                if (prev - cur == 2)
                {
                    var result = new List<Card>();
                    result.AddRange(sortedNaturals.Take(i));
                    result.Add(wild);
                    result.AddRange(sortedNaturals.Skip(i));
                    return result;
                }
            }

            sortedNaturals.Add(wild);
            return sortedNaturals;
        }

        private MeldType ResolveServerMeldTypeFallback(MeldData sm, List<Card> cards)
        {
            string serverType = sm?.type != null ? sm.type.Trim().ToUpperInvariant() : "";

            if (serverType == "RUN" || serverType == "SEQUENCE" || serverType == "STRAIGHT")
                return MeldType.Run;

            if (serverType == "SET" || serverType == "GROUP" || serverType == "TRIPLET")
                return MeldType.Set;

            RulesConfig rules =
                _gm != null && _gm.S != null && _gm.S.Rules != null
                    ? _gm.S.Rules
                    : new RulesConfig();

            var naturals = cards
                .Where(c => c != null && !rules.IsWild(c) && !c.IsJoker && c.Suit != Suit.None)
                .ToList();

            if (naturals.Count >= 2)
            {
                bool sameSuit = naturals.All(c => c.Suit == naturals[0].Suit);
                bool sameRank = naturals.All(c => c.Rank == naturals[0].Rank);

                if (sameSuit && !sameRank)
                    return MeldType.Run;
            }

            return MeldType.Set;
        }

        private MeldType ResolveServerMeldType(MeldData sm, List<Card> cards)
        {
            string serverType = sm?.type != null ? sm.type.Trim().ToUpperInvariant() : "";

            if (serverType == "RUN" ||
                serverType == "SEQUENCE" ||
                serverType == "STRAIGHT")
            {
                return MeldType.Run;
            }

            if (serverType == "SET" ||
                serverType == "GROUP" ||
                serverType == "TRIPLET")
            {
                return MeldType.Set;
            }

            // Server did not send type, so infer from cards.
            if (LooksLikeRun(cards))
                return MeldType.Run;

            return MeldType.Set;
        }

        private bool LooksLikeRun(List<Card> cards)
        {
            if (cards == null || cards.Count < 3)
                return false;

            RulesConfig rules = _gm != null && _gm.S != null && _gm.S.Rules != null
                ? _gm.S.Rules
                : new RulesConfig();

            var naturals = cards
                .Where(c => c != null && !rules.IsWild(c) && !c.IsJoker && c.Suit != Suit.None)
                .ToList();

            int wildCount = cards.Count(c => c != null && rules.IsWild(c));

            // A run needs at least two natural cards to infer suit/order safely.
            if (naturals.Count < 2)
                return false;

            Suit suit = naturals[0].Suit;

            if (naturals.Any(c => c.Suit != suit))
                return false;

            var values = naturals
                .Select(GetServerRunRankValue)
                .OrderBy(v => v)
                .ToList();

            if (values.Distinct().Count() != values.Count)
                return false;

            int gapsNeeded = 0;

            for (int i = 1; i < values.Count; i++)
            {
                int diff = values[i] - values[i - 1];

                if (diff <= 0)
                    return false;

                gapsNeeded += diff - 1;
            }

            return gapsNeeded <= wildCount;
        }

        private int GetServerRunRankValue(Card c)
        {
            if (c == null)
                return 0;

            // Buraco run value: A can be high. This is enough for inferring server meld type.
            return c.Rank switch
            {
                Rank.Ace => 14,
                Rank.Jack => 11,
                Rank.Queen => 12,
                Rank.King => 13,
                _ => (int)c.Rank
            };
        }
        // ── Force UI rebuild ──────────────────────────────────────────────────

        /// <summary>
        /// Destroys every card view GameObject and clears SimpleUIController's
        /// internal caches so that the next Refresh() creates fresh views for the
        /// current BuracoGameState (server cards), with no stale animation-card views
        /// blocking rendering.
        /// </summary>
        private void ForceRebuildCardViews()
        {
            // Destroy all existing card GameObjects
            if (_cardViews?.GetValue(_ui) is Dictionary<Card, GameObject> views)
            {
                foreach (var go in views.Values)
                    if (go != null) Destroy(go);
                views.Clear();
            }

            // Clear the hand order cache so Refresh re-derives it from game state
            if (_uiHandOrder?.GetValue(_ui) is Dictionary<int, List<Card>> order)
                order.Clear();

            // Clear selected cards
            if (_selected?.GetValue(_ui) is HashSet<Card> sel)
                sel.Clear();

            // Now Refresh creates fresh views for every card in _gm.S
            _ui.Refresh();
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private List<PlayerGameState> OrderLocalFirst(PlayerGameState[] players)
        {
            var list = players != null
                ? players.Where(p => p != null).ToList()
                : new List<PlayerGameState>();

            if (list.Count == 0)
                return list;

            // 1v1:
            // local player always screen index 0.
            // opponent always screen index 1.
            if (!GameModeManager.IsTwoVsTwo)
            {
                int localIndex = list.FindIndex(p => IsLocalServerPlayer(p));

                if (localIndex <= 0)
                    return list;

                var localPlayer = list[localIndex];
                list.RemoveAt(localIndex);
                list.Insert(0, localPlayer);

                return list;
            }

            // 2v2:
            // rotate table so local is bottom, partner top, opponents sides.
            var localServerPlayer = list.FirstOrDefault(p => IsLocalServerPlayer(p));

            if (localServerPlayer == null)
            {
                Debug.LogWarning("[MPBridge] OrderLocalFirst 2v2 failed: local player not found. Falling back to seat order.");

                return list
                    .OrderBy(p => p.seatIndex < 0 ? 999 : p.seatIndex)
                    .ToList();
            }

            string localTeamId = localServerPlayer.teamId;
            int localSeatIndex = localServerPlayer.seatIndex;

            var partnerPlayer = list.FirstOrDefault(p =>
                p != null &&
                p.PlayerId != localServerPlayer.PlayerId &&
                p.teamId == localTeamId);

            var opponentPlayers = list
                .Where(p =>
                    p != null &&
                    p.PlayerId != localServerPlayer.PlayerId &&
                    p.teamId != localTeamId)
                .OrderBy(p => PositiveSeatDistance(localSeatIndex, p.seatIndex))
                .ToList();

            var ordered = new List<PlayerGameState>();

            ordered.Add(localServerPlayer);

            if (opponentPlayers.Count > 0)
                ordered.Add(opponentPlayers[0]);

            if (partnerPlayer != null)
                ordered.Add(partnerPlayer);

            if (opponentPlayers.Count > 1)
                ordered.Add(opponentPlayers[1]);

            foreach (var p in list)
            {
                if (p == null) continue;

                bool alreadyAdded = ordered.Any(x =>
                    x != null &&
                    (
                        x.PlayerId == p.PlayerId ||
                        x.id == p.id ||
                        x.userId == p.userId ||
                        x.playerId == p.playerId
                    )
                );

                if (!alreadyAdded)
                    ordered.Add(p);
            }

            return ordered;
        }

        private float GetTurnSecondsFromState(GameState state)
        {
            if (state == null)
                return GetConfiguredTurnDuration();

            if (state.turnTimeRemaining > 0.01f)
                return state.turnTimeRemaining;

            if (state.turnDuration > 0)
                return state.turnDuration;

            return GetConfiguredTurnDuration();
        }

        private float GetFullTurnDurationFromState(GameState state)
        {
            if (state != null && state.turnDuration > 0)
                return state.turnDuration;

            return GetConfiguredTurnDuration();
        }

        // Fallback turn length when the game state doesn't carry turnDuration:
        // use the value configured for THIS table (the room) before the generic
        // 30s default. This is what fixes "I picked 60s but the in-game timer
        // shows 30s" when the server omits turnDuration from the game state.
        private float GetConfiguredTurnDuration()
        {
            var room = RoomManager.Instance != null ? RoomManager.Instance.CurrentRoom : null;
            if (room != null && room.turnDuration > 0)
                return room.turnDuration;

            return DefaultTurnSeconds;
        }
        private IEnumerator LocalTurnTimeoutWatcher(string turnKey, float seconds)
        {
            _localTurnTimeoutWatcherKey = turnKey;

            float waitSeconds = Mathf.Max(0.1f, seconds - Mathf.Max(0f, TurnTimeoutAutoFireEarlySeconds));
            float fireAt = Time.realtimeSinceStartup + waitSeconds;

            if (DebugTurnTimeoutAutoPlay)
            {
                Debug.Log(
                    $"[MPBridge] Local timeout watcher START key={turnKey} " +
                    $"seconds={seconds:F2} wait={waitSeconds:F2} " +
                    $"picked={_pickedCardThisTurn} phase={(_gm != null && _gm.S != null ? _gm.S.Phase.ToString() : "null")}"
                );
            }

            while (Time.realtimeSinceStartup < fireAt)
            {
                if (_localTurnTimeoutWatcherKey != turnKey)
                {
                    if (DebugTurnTimeoutAutoPlay)
                        Debug.Log($"[MPBridge] Local timeout watcher CANCEL key changed old={turnKey} new={_localTurnTimeoutWatcherKey}");

                    yield break;
                }

                if (!IsLocalTurnActive())
                {
                    if (DebugTurnTimeoutAutoPlay)
                    {
                        Debug.LogWarning(
                            $"[MPBridge] Local timeout watcher LOST RACE — server already changed turn before client auto-play. " +
                            $"key={turnKey} curIdx={(_gm != null && _gm.S != null ? _gm.S.CurrentPlayerIndex : -99)} " +
                            $"phase={(_gm != null && _gm.S != null ? _gm.S.Phase.ToString() : "null")} " +
                            $"picked={_pickedCardThisTurn} hand={GetLocalHandCount()}"
                        );
                    }

                    yield break;
                }

                yield return null;
            }

            if (_localTurnTimeoutWatcherKey != turnKey || !IsLocalTurnActive())
            {
                if (DebugTurnTimeoutAutoPlay)
                    Debug.Log($"[MPBridge] Local timeout watcher FIRE skipped key={turnKey} localTurn={IsLocalTurnActive()}");

                yield break;
            }

            if (_autoDiscardTriggeredThisTurn)
            {
                if (DebugTurnTimeoutAutoPlay)
                    Debug.Log($"[MPBridge] Local timeout watcher FIRE ignored already triggered key={turnKey}");

                yield break;
            }

            if (DebugTurnTimeoutAutoPlay)
            {
                Debug.Log(
                    $"[MPBridge] Local timeout watcher FIRE key={turnKey} " +
                    $"picked={_pickedCardThisTurn} hand={GetLocalHandCount()} phase={_gm.S.Phase}"
                );
            }

            ExecuteTurnTimeoutAutoPlay(turnKey);
        }
        private void ExecuteTurnTimeoutAutoPlay(string turnKey)
        {
            if (!EnableTurnTimeoutAutoPlay)
            {
                Debug.LogWarning("[MPBridge] Timeout auto-play blocked — EnableTurnTimeoutAutoPlay is false.");
                return;
            }

            if (_reconnecting || _abandonRouteInFlight)
            {
                Debug.LogWarning($"[MPBridge] Timeout auto-play blocked — reconnecting={_reconnecting} abandon={_abandonRouteInFlight}");
                return;
            }

            if (!IsLocalTurnActive())
            {
                Debug.LogWarning(
                    $"[MPBridge] Timeout auto-play blocked — not local turn. " +
                    $"curIdx={(_gm != null && _gm.S != null ? _gm.S.CurrentPlayerIndex : -99)}"
                );
                return;
            }

            if (_autoDiscardTriggeredThisTurn)
                return;

            _autoDiscardTriggeredThisTurn = true;

            int currentHandCount = GetLocalHandCount();

            bool drawConfirmed =
                _pickedCardThisTurn ||
                (_handCountAtTurnStart >= 0 && currentHandCount > _handCountAtTurnStart);

            if (drawConfirmed)
            {
                Debug.Log(
                    $"[MPBridge] Timeout auto-play: draw already confirmed, discarding. " +
                    $"startHand={_handCountAtTurnStart} currentHand={currentHandCount} picked={_pickedCardThisTurn}"
                );

                AutoDiscardRandom("draw-confirmed");
                return;
            }

            Debug.Log(
                $"[MPBridge] Timeout auto-play: no draw confirmed, drawing stock first. " +
                $"startHand={_handCountAtTurnStart} currentHand={currentHandCount} phase={_gm.S.Phase}"
            );

            if (_timeoutAutoPlayCo != null)
                StopCoroutine(_timeoutAutoPlayCo);

            _timeoutAutoPlayTurnKey = turnKey;
            _timeoutAutoPlayCo = StartCoroutine(AutoDrawThenDiscardOnTimeout(turnKey));
        }


        private Card CreateDiscardBackCard()
        {
            return new Card(Suit.None, Rank.Joker);
        }
        private ServerPlayer FindOwnerOfCards(GameState state, ServerCardData[] cards)
        {
            if (state?.players == null || cards == null || cards.Length == 0)
                return null;

            var ids = new HashSet<string>(
                cards.Where(c => c != null && !string.IsNullOrEmpty(c.id))
                     .Select(c => c.id)
            );

            if (ids.Count == 0)
                return null;

            foreach (var p in state.players)
            {
                if (p?.hand == null || p.hand.Length == 0)
                    continue;

                var pIds = new HashSet<string>(
                    p.hand.Where(c => c != null && !string.IsNullOrEmpty(c.id))
                          .Select(c => c.id)
                );

                if (pIds.Count == ids.Count && ids.All(pIds.Contains))
                    return p;
            }

            return null;
        }
        private ServerCardData[] GetCardsForLocalPlayer(GameState state, ServerPlayer localServerPlayer)
        {
            if (state == null || localServerPlayer == null)
                return null;

            string localPid = localServerPlayer.PlayerId;

            // Best source: the player entry that actually matches local player.
            if (localServerPlayer.hand != null && localServerPlayer.hand.Length > 0)
                return localServerPlayer.hand;

            if (localServerPlayer.parsedHand != null && localServerPlayer.parsedHand.Length > 0)
                return localServerPlayer.parsedHand;

            // Use state.localHand ONLY if it really belongs to this local player.
            if (state.localHand != null && state.localHand.Length > 0)
            {
                var owner = FindOwnerOfCards(state, state.localHand);

                if (owner == null)
                {
                    // Parser may only expose localHand, without owner info.
                    // In that case use it only when current auth user exists in players.
                    if (!string.IsNullOrEmpty(_localPlayerId) && localPid == _localPlayerId)
                        return state.localHand;
                }
                else if (owner.PlayerId == localPid)
                {
                    return state.localHand;
                }
                else
                {
                    Debug.LogWarning(
                        $"[MPBridge] Ignoring foreign localHand. " +
                        $"localId='{_localPlayerId}' localPlayer='{localPid}' localHandOwner='{owner.PlayerId}'"
                    );
                }
            }

            return null;
        }
        private void ShowLocalGameOverOnly(string reason)
        {
            if (_ui != null && _ui.GameOverPanel != null)
            {
                _ui.GameOverPanel.SetActive(true);

                if (_ui.GameOverTitleText != null)
                    _ui.GameOverTitleText.text = "GAME OVER";

                if (_ui.GameOverReasonText != null)
                    _ui.GameOverReasonText.text = string.IsNullOrWhiteSpace(reason)
                        ? "Match finished."
                        : reason;

                return;
            }

            _ui?.ShowToast("Match finished.");
        }
        public static void MarkPendingCreateMeld(string[] cardIds)
        {
            if (Instance == null)
                return;

            Instance._pendingMeldTargetId = null;
            Instance._pendingMeldIsAddToExisting = false;
            Instance._pendingMeldCardIds.Clear();

            if (cardIds != null)
            {
                foreach (var id in cardIds)
                {
                    if (!string.IsNullOrEmpty(id))
                        Instance._pendingMeldCardIds.Add(id);
                }
            }

            Instance._pendingMeldStartedAt = Time.realtimeSinceStartup;

            Debug.Log($"[MPBridge] Pending CreateMeld cards=[{string.Join(",", Instance._pendingMeldCardIds)}]");
        }

        public static void MarkPendingAddToMeld(string meldId, string[] cardIds)
        {
            if (Instance == null)
                return;

            Instance._pendingMeldTargetId = meldId;
            Instance._pendingMeldIsAddToExisting = true;
            Instance._pendingMeldCardIds.Clear();

            if (cardIds != null)
            {
                foreach (var id in cardIds)
                {
                    if (!string.IsNullOrEmpty(id))
                        Instance._pendingMeldCardIds.Add(id);
                }
            }

            Instance._pendingMeldStartedAt = Time.realtimeSinceStartup;

            Debug.Log(
                $"[MPBridge] Pending AddToMeld meldId={meldId} " +
                $"cards=[{string.Join(",", Instance._pendingMeldCardIds)}]"
            );
        }

        private bool HasPendingMeldAnimation()
        {
            return _pendingMeldCardIds.Count > 0;
        }

        private void ClearPendingMeldAnimation()
        {
            if (HasPendingMeldAnimation())
                Debug.Log("[MPBridge] Pending meld animation cleared");

            _pendingMeldTargetId = null;
            _pendingMeldIsAddToExisting = false;
            _pendingMeldCardIds.Clear();
            _pendingMeldStartedAt = 0f;
        }

        private PendingMeldAnim TryBuildConfirmedPendingMeldAnimation()
        {
            if (!HasPendingMeldAnimation())
                return null;

            if (_gm == null || _gm.S == null || _gm.S.Players == null || _gm.S.Players.Count == 0)
                return null;

            // Only animate local player's confirmed meld actions.
            int playerIndex = 0;
            var player = _gm.S.Players[playerIndex];

            if (player == null || player.Melds == null)
                return null;

            for (int meldIndex = 0; meldIndex < player.Melds.Count; meldIndex++)
            {
                var meld = player.Melds[meldIndex];

                if (meld == null || meld.Cards == null)
                    continue;

                string serverMeldId = GetMeldId(meld);

                if (_pendingMeldIsAddToExisting &&
                    !string.IsNullOrEmpty(_pendingMeldTargetId) &&
                    serverMeldId != _pendingMeldTargetId)
                {
                    continue;
                }

                var idsInMeld = new HashSet<string>();

                foreach (var c in meld.Cards)
                {
                    string id = GetCardId(c);
                    if (!string.IsNullOrEmpty(id))
                        idsInMeld.Add(id);
                }

                bool allPendingCardsConfirmed =
                    _pendingMeldCardIds.All(id => idsInMeld.Contains(id));

                if (!allPendingCardsConfirmed)
                    continue;

                var movedCards = new List<Card>();

                foreach (var c in meld.Cards)
                {
                    string id = GetCardId(c);

                    if (!string.IsNullOrEmpty(id) && _pendingMeldCardIds.Contains(id))
                        movedCards.Add(c);
                }

                if (movedCards.Count == 0)
                    continue;

                return new PendingMeldAnim
                {
                    PlayerIndex = playerIndex,
                    MeldIndex = meldIndex,
                    Cards = movedCards
                };
            }

            // Timeout: backend did not confirm this meld action.
            if (Time.realtimeSinceStartup - _pendingMeldStartedAt > 3f)
            {
                Debug.LogWarning("[MPBridge] Pending meld animation timed out.");
                ClearPendingMeldAnimation();
            }

            return null;
        }
        private Card GetOrMap(ServerCardData cd)
        {
            if (cd == null) return new Card(Suit.None, Rank.Joker);
            if (!string.IsNullOrEmpty(cd.id) && _serverToLocal.TryGetValue(cd.id, out var existing))
            {
                _cardIds[existing] = cd.id;
                return existing;
            }
            var c = new Card(ParseSuit(cd.suit), ParseRank(cd.rank));
            if (!string.IsNullOrEmpty(cd.id)) { _cardIds[c] = cd.id; _serverToLocal[cd.id] = c; }
            return c;
        }

        private void ClearIdTables()
        {
            _cardIds.Clear();
            _meldIds.Clear();
            _serverToLocal.Clear();
            _last75RuleInitializedRound = -1;
        }

        private void Sync75RuleForRound(GameState state)
        {
            if (state == null || _gm == null || _gm.S == null || _gm.S.Players == null)
                return;

            // The server's currentRound is unreliable (game:new_round can arrive
            // un-incremented), so keying the rule off it left the 75-rule stuck thinking
            // it was always round 1 → it CLEARED the rule every round and never activated
            // in round 2+. Use the client's authoritative completed-round counter instead:
            // _clientCompletedRounds is 0 in round 1, 1 in round 2, … so the current round
            // is that + 1. Take the max with currentRound in case the server is correct and
            // ahead (e.g. after a reconnect that skipped a transition).
            int round = Mathf.Max(state.currentRound, _clientCompletedRounds + 1);

            if (round <= 1)
            {
                if (_last75RuleInitializedRound != round)
                {
                    foreach (var player in _gm.S.Players)
                        _gm.Clear75RuleForPlayer(player);

                    _last75RuleInitializedRound = round;
                }

                return;
            }

            if (_last75RuleInitializedRound == round)
                return;

            foreach (var player in _gm.S.Players)
            {
                if (player == null)
                    continue;

                int score = Get75RuleScoreForPlayer(state, player);

                if (score >= Buraco.GameManager.SeventyFiveRuleTriggerScore)
                    _gm.Activate75RuleForPlayer(player);
                else
                    _gm.Clear75RuleForPlayer(player);
            }

            _last75RuleInitializedRound = round;

            // Proactively notify the LOCAL player (screen index 0) of the requirement the
            // moment the rule activates for the round, so they aren't surprised by a
            // rejection. The escalating-penalty message is still shown on a short attempt.
            var localPlayer = _gm.S.Players.Count > 0 ? _gm.S.Players[0] : null;
            if (localPlayer != null &&
                localPlayer.SeventyFiveRuleActive &&
                !localPlayer.SeventyFiveRuleSatisfiedThisRound)
            {
                int req = localPlayer.SeventyFiveRuleRequiredScore > 0
                    ? localPlayer.SeventyFiveRuleRequiredScore
                    : Buraco.GameManager.SeventyFiveRuleBaseRequirement;

                _ui?.ShowToast(
                    $"75-rule: you have {Get75RuleScoreForPlayer(state, localPlayer)}+ points — " +
                    $"your first meld this round must total at least {req} points."
                );
            }
        }

        private int Get75RuleScoreForPlayer(GameState state, PlayerState player)
        {
            if (state != null &&
                state.teams != null &&
                player != null &&
                !string.IsNullOrEmpty(player.TeamId))
            {
                var team = state.teams.FirstOrDefault(t =>
                    t != null &&
                    string.Equals(t.id, player.TeamId, StringComparison.OrdinalIgnoreCase));

                if (team != null)
                    return team.score;
            }

            return player != null ? player.Score : 0;
        }

        private void OnPlayerConnect(ConnectionEvent ev)
        {
            if (ev == null)
                return;

            Debug.Log($"[MPBridge] {ev.username} connected={ev.connected}");

            // Do not show the remote-player toast for our own reconnect event.
            if (!string.IsNullOrEmpty(ev.playerId) && ev.playerId == _localPlayerId)
                return;

            string name = !string.IsNullOrEmpty(ev.username) ? ev.username : "Other player";

            if (!ev.connected)
                // Don't promise a specific countdown here — the disconnect grace /
                // forfeit is decided by the server (it keeps the match alive and
                // auto-plays the absent player's turns, forfeiting them only after
                // the configured grace). A hard "closes in 10s" message both
                // mis-stated that policy and implied an immediate end.
                _ui?.ShowToast($"{name} disconnected — waiting for them to return…");
            else
                _ui?.ShowToast($"{name} reconnected.");
        }

        // ── Socket move result handlers ────────────────────────────────────────
        private string ResolveTurnPlayerId(GameState state)
        {
            if (state == null) return "";

            if (!string.IsNullOrEmpty(state.currentPlayerId))
                return state.currentPlayerId;

            if (!string.IsNullOrEmpty(_lastKnownTurnPlayerId))
                return _lastKnownTurnPlayerId;

            return "";
        }
        private void OnMovePlayed(MovePlayed ev)
        {
            Debug.Log($"[MPBridge] Move played — type={ev.moveType} nextTurn={ev.nextTurnPlayerId}");

            if (!string.IsNullOrEmpty(ev.nextTurnPlayerId))
                _lastKnownTurnPlayerId = ev.nextTurnPlayerId;

            // Do NOT reset phase here.
            // GameSyncManager will fetch authoritative state and ApplyServerState will lock/unlock.
        }

        private void OnMoveInvalid(MoveInvalid ev)
        {
            Debug.LogWarning($"[MPBridge] Move invalid: {ev?.reason}");

            // Unlock input immediately so the player isn't stuck waiting for the
            // FetchStateAsync round-trip. If the server's view disagrees with ours,
            // the incoming state will re-lock correctly.
            if (_gm != null)
                _gm.InputLocked = false;

            ClearPendingAddToMeld();
            ClearPendingMeldAnimation();

            if (_ui != null)
            {
                _ui.ResetAfterRejectedMultiplayerMove();

                // Tell the player WHY the move was rejected (toast), humanizing
                // any UPPER_SNAKE_CASE server reason code.
                _ui.ShowToast(HumanizeMoveReason(ev != null ? ev.reason : null));
            }

            _ = GameSyncManager.Instance.FetchStateAsync();
        }

        // Turn a server reason ("NOT_YOUR_TURN") into readable text
        // ("Not your turn"). Leaves already-readable sentences untouched.
        private static string HumanizeMoveReason(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return "That move isn't allowed right now.";

            // Already a human sentence (has spaces / lowercase) — show as-is.
            if (reason.IndexOf(' ') >= 0)
                return reason;

            string text = reason.Replace('_', ' ').Trim().ToLowerInvariant();

            if (text.Length > 0)
                text = char.ToUpperInvariant(text[0]) + text.Substring(1);

            return text;
        }

        private bool ShouldHoldNewRoundState(GameState state)
        {
            if (!_holdingNewRoundStart || state == null)
                return false;

            // Let a real match-end through so the final scoreboard / game:end is never
            // swallowed by the per-round hold.
            if (string.Equals(state.status, "FINISHED", StringComparison.OrdinalIgnoreCase))
                return false;

            // While the round-result scoreboard is up, suppress EVERY active state push
            // so the next round's board can't paint underneath it. We can't key this on
            // state.currentRound == _heldNewRoundNumber, because the server has been seen
            // to send the new round with a stale/zero currentRound — that comparison would
            // fail and the deal would show through the scoreboard. Holding all active
            // states for the (bounded) hold window is safe: NewRoundTransitionCo captures
            // the latest held state and deals it the instant the hold ends.
            return IsGameActive(state);
        }

        // The server started the next round of a multi-round (target-score)
        // match. Show the just-finished round's scores, hold briefly, then deal
        // the fresh round without letting the new state repaint underneath.
        //
        // Receiving game:new_round is ITSELF proof a round just ended — the server only
        // emits it between rounds. So this path ALWAYS shows the scoreboard + 10s hold,
        // independent of state.currentRound (which has been observed arriving NOT
        // incremented, which previously made every "round > 1" guard fail → the next
        // round dealt instantly with no result screen).
        private void OnNewRoundFromServer(GameState state)
        {
            Debug.Log($"[MPBridge] game:new_round event — round={state?.currentRound} lastScores={state?.lastRoundScores?.Length}");

            // De-dupe a re-broadcast of the SAME round (e.g. on reconnect) so the
            // scoreboard isn't replayed for a round we already transitioned through.
            string key = BuildNewRoundKey(state);
            if (!string.IsNullOrEmpty(key) && key == _lastHandledNewRoundKey)
            {
                Debug.Log("[MPBridge] game:new_round ignored — duplicate of the round already handled.");
                return;
            }
            _lastHandledNewRoundKey = key;

            BeginNewRoundTransition(state, isExplicitNewRoundEvent: true);
        }

        // Single entry point for starting a round transition (result-screen hold, then
        // deal). Called by the game:new_round EVENT (isExplicitNewRoundEvent: true — always
        // holds) AND by OnServerState's round-advance detection (currentRound-based, used
        // only for servers that bump currentRound without emitting game:new_round).
        // Tapping NEXT ROUND on the inter-round scoreboard calls this — it ends the
        // result hold early so NewRoundTransitionCo deals the new round right away. The
        // new round's state is already buffered locally (_heldNewRoundState), so this is
        // a purely local skip of the wait; no server round-trip is needed. Each device
        // skips its own hold independently.
        public void SkipRoundHold()
        {
            if (_holdingNewRoundStart)
            {
                Debug.Log("[MPBridge] NEXT ROUND tapped — ending result hold early.");
                _skipRoundHold = true;
            }
        }

        private void BeginNewRoundTransition(GameState state, bool isExplicitNewRoundEvent = false)
        {
            if (state == null || _ui == null)
                return;

            // Re-entrancy guard: never start a second transition while one is already
            // holding/dealing. This is what de-dupes the explicit event vs. the
            // currentRound-fallback (whichever fires first wins; the other no-ops).
            if (_holdingNewRoundStart || _newRoundTransitionCo != null)
                return;

            int serverRound = state.currentRound > 0 ? state.currentRound : 0;

            // currentRound-fallback path: only fire once per server round, and only when
            // the round actually advanced past the baseline. The explicit event bypasses
            // this (the event itself is the trigger; currentRound may be stale).
            if (!isExplicitNewRoundEvent && serverRound <= _lastTransitionedRound)
                return;

            _clientCompletedRounds++;
            if (serverRound > _lastTransitionedRound)
                _lastTransitionedRound = serverRound;
            _roundBaselineSet = true;

            Debug.Log($"[MPBridge] New round transition — serverRound={serverRound} clientCompleted={_clientCompletedRounds} explicit={isExplicitNewRoundEvent}");

            _normalGameEndHandled = false;
            _localEndPanelShown = false;
            _abandonRouteInFlight = false;

            // Drop the previous round's awarded winners so a stale list can't leak
            // into the next round's win/loss resolution.
            _lastGameEndWinnerIds = null;

            // Discard any leftover remote-move animations from the previous round
            // so they don't fire over the new deal.
            ClearRemoteAnimQueue();

            if (_gm != null && _gm.S != null)
                _gm.S.RoundEnded = true;

            // Clear the per-turn timer until the new round's state re-establishes it.
            StopTurnTimer();

            // The toss only happens on the very first round; mark it played so
            // PlayBackendDealSequence never triggers a toss for a new round.
            _backendTossPlayed = true;
            _backendTossPlaying = false;
            _queuedDealStartState = null;

            // Defensive: ensure the deal guard is clear so the sequence runs.
            _backendDealPlaying = false;

            if (_newRoundTransitionCo != null)
                StopCoroutine(_newRoundTransitionCo);

            // New-round deal is started by NewRoundTransitionCo after the result hold.
            _heldNewRoundState = state;
            _heldNewRoundNumber = serverRound;
            // Hold (show the scoreboard) whenever this is a genuine round transition: an
            // explicit game:new_round event, OR a currentRound advance past round 1.
            _holdingNewRoundStart = true;

            _newRoundTransitionCo = StartCoroutine(NewRoundTransitionCo(state));
        }

        private IEnumerator NewRoundTransitionCo(GameState state)
        {
            if (state == null)
                yield break;

            // _holdingNewRoundStart is set true by BeginNewRoundTransition for every real
            // round transition (it no longer depends on currentRound > 1). Show the
            // just-finished round's scoreboard and hold for RoundResultHoldSeconds.
            ShowRoundResultBeforeNextRound(state);

            // Hold the scoreboard for RoundResultHoldSeconds, but end early if the player
            // taps NEXT ROUND (sets _skipRoundHold). Polled in realtime so it matches the
            // old WaitForSecondsRealtime behavior and works while the game is paused.
            _skipRoundHold = false;
            float hold = Mathf.Max(0f, RoundResultHoldSeconds);
            float elapsed = 0f;
            while (elapsed < hold && !_skipRoundHold)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            _skipRoundHold = false;

            if (MatchResultPanel != null)
                MatchResultPanel.Hide();

            _holdingNewRoundStart = false;
            var dealState = _heldNewRoundState ?? state;
            _heldNewRoundState = null;
            _heldNewRoundNumber = -1;

            // Re-anchor the round baseline to the round we are actually dealing. The
            // server's currentRound is unreliable (game:new_round can arrive un-incremented),
            // so without this the new round's own gameplay states can satisfy
            // `currentRound > _lastTransitionedRound` and get deferred / re-trigger a spurious
            // second scoreboard on the device that ISN'T in turn (it renders opponent moves
            // only via the incoming-state path). Only ever moves the baseline forward, and
            // the explicit game:new_round event remains the real next-round trigger.
            int dealtRound = dealState != null ? dealState.currentRound : 0;
            int anchorRound = Mathf.Max(dealtRound, _clientCompletedRounds + 1);
            if (anchorRound > _lastTransitionedRound)
                _lastTransitionedRound = anchorRound;

            // Drop any stale per-move refresh-defer keys from the finished round so they
            // can't suppress the first move of the new round.
            _discardArrivalRefreshMoveKey = "";
            _handArrivalRefreshMoveKey = "";

            if (_gm != null && _gm.S != null)
                _gm.S.RoundEnded = false;

            StartCoroutine(PlayBackendDealSequence(dealState));
            _newRoundTransitionCo = null;
        }

        // A lightweight signature of a new-round payload so a duplicate re-broadcast of
        // the same round is ignored. Combines the round number with the just-finished
        // scores (and local hand size as a tie-breaker) — enough to tell two distinct
        // rounds apart without depending on currentRound being incremented.
        private string BuildNewRoundKey(GameState state)
        {
            if (state == null)
                return null;

            int scoreLen = state.lastRoundScores?.Length ?? 0;

            // No distinguishing signal (no incremented round AND no round scores) → return
            // null so the caller does NOT de-dupe. De-duping on a degenerate key would
            // make every round look identical and silently drop the 2nd+ round transition,
            // which is far worse than a rare scoreboard replay on a reconnect rebroadcast.
            if (state.currentRound <= 0 && scoreLen == 0)
                return null;

            int scoreSig = 0;
            if (state.lastRoundScores != null)
            {
                for (int i = 0; i < state.lastRoundScores.Length; i++)
                {
                    var s = state.lastRoundScores[i];
                    if (s != null)
                        scoreSig = scoreSig * 31 + s.roundScore * 7 + s.matchScore;
                }
            }

            return $"{state.currentRound}|{scoreLen}|{scoreSig}";
        }

        private void ShowRoundResultBeforeNextRound(GameState newRoundState)
        {
            var result = BuildRoundResultFromNewRoundState(newRoundState);

            if (MatchResultPanel != null && result != null)
            {
                MatchResultPanel.Show(result, GameSyncManager.Instance?.LocalPlayerId);
                return;
            }

            // Fallback (no panel assigned, or no score data): a toast so the player still
            // sees the round closed. Use the client-side completed-round count, not the
            // server currentRound, which can arrive un-incremented.
            if (_ui != null)
            {
                int finished = Mathf.Max(1, _clientCompletedRounds);
                _ui.ShowToast($"Round {finished} complete. Next round starts soon.");
            }
        }

        private MatchResult BuildRoundResultFromNewRoundState(GameState newRoundState)
        {
            if (newRoundState == null)
                return null;

            string gameId = !string.IsNullOrEmpty(newRoundState.gameId)
                ? newRoundState.gameId
                : newRoundState.id;

            PlayerMatchScore[] players = null;

            if (newRoundState.lastRoundScores != null && newRoundState.lastRoundScores.Length > 0)
            {
                players = newRoundState.lastRoundScores
                    .Where(p => p != null)
                    .Select(CloneRoundScore)
                    .ToArray();
            }

            if (players == null || players.Length == 0)
                players = BuildFallbackRoundScores(newRoundState);

            if (players == null || players.Length == 0)
                return null;

            // Put the LOCAL player's row first so the panel labels "my"/"opponent"
            // correctly on BOTH devices. Otherwise, if the server keys lastRoundScores by a
            // non-userId, MatchResultPanel.FindLocal's id match fails and it defaults to
            // players[0] — the SAME entry on both devices — which is exactly the reported
            // cross-device mismatch. (The score NUMBERS must still come from the server's
            // lastRoundScores; this only fixes the my/opponent assignment.)
            players = OrderRoundScoresLocalFirst(players);

            ApplyRoundResultLabels(players);

            // Prefer the client-side completed-round count: the server's currentRound has
            // been seen arriving un-incremented, which would make this read "Round 1
            // complete" for every round. Fall back to currentRound-1 if it's ever higher.
            int finishedRound = Mathf.Max(Mathf.Max(1, newRoundState.currentRound - 1), _clientCompletedRounds);

            return new MatchResult
            {
                gameId = gameId,
                reason = $"Round {finishedRound} complete",
                winnerTeam = -1,
                isRoundSummary = true,
                roundNumber = finishedRound,
                players = players
            };
        }

        // Puts the local player's score row at index 0 (matched by server id, then by
        // display name) and tags it with the local id, so MatchResultPanel resolves the
        // "my" column to THIS device's player on both devices. Authoritative score values
        // must still come from the server's lastRoundScores — this only fixes labeling.
        private PlayerMatchScore[] OrderRoundScoresLocalFirst(PlayerMatchScore[] players)
        {
            if (players == null || players.Length < 2)
                return players;

            string localId = GameSyncManager.Instance != null ? GameSyncManager.Instance.LocalPlayerId : null;
            string localName = (_gm != null && _gm.S != null && _gm.S.Players != null &&
                                _gm.S.Players.Count > 0 && _gm.S.Players[0] != null)
                ? _gm.S.Players[0].Name
                : null;

            int localIdx = -1;

            if (!string.IsNullOrEmpty(localId))
                localIdx = Array.FindIndex(players, p => p != null && p.playerId == localId);

            if (localIdx < 0 && !string.IsNullOrEmpty(localName) && localName != "You")
                localIdx = Array.FindIndex(players, p => p != null && p.playerName == localName);

            if (localIdx < 0)
                return players; // can't identify the local row — leave order untouched

            // Tag the local row with the local id so the panel's id match also succeeds.
            if (!string.IsNullOrEmpty(localId) && players[localIdx] != null)
                players[localIdx].playerId = localId;

            if (localIdx == 0)
                return players;

            var list = players.ToList();
            var local = list[localIdx];
            list.RemoveAt(localIdx);
            list.Insert(0, local);
            return list.ToArray();
        }

        private PlayerMatchScore CloneRoundScore(PlayerMatchScore source)
        {
            if (source == null)
                return null;

            var clone = new PlayerMatchScore
            {
                playerId = source.playerId,
                playerName = source.playerName,
                result = string.IsNullOrEmpty(source.result) ? "DRAW" : source.result,
                boardScore = source.boardScore,
                cleanBuraco = source.cleanBuraco,
                semiCleanBuraco = source.semiCleanBuraco,
                dirtyBuraco = source.dirtyBuraco,
                potNotTaken = source.potNotTaken,
                paidCards = source.paidCards,
                finishBonus = source.finishBonus,
                roundScore = source.roundScore,
                matchScore = source.matchScore
            };

            if (clone.boardScore == 0 && clone.roundScore != 0)
                clone.boardScore = clone.roundScore;

            return clone;
        }

        private PlayerMatchScore[] BuildFallbackRoundScores(GameState newRoundState)
        {
            if (newRoundState == null || newRoundState.players == null)
                return Array.Empty<PlayerMatchScore>();

            string localId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.LocalPlayerId
                : null;

            var ordered = OrderLocalFirst(newRoundState.players);
            var scores = new List<PlayerMatchScore>();

            for (int i = 0; i < ordered.Count; i++)
            {
                var sp = ordered[i];
                if (sp == null)
                    continue;

                int previousMatchScore = 0;
                if (_gm != null &&
                    _gm.S != null &&
                    _gm.S.Players != null &&
                    i >= 0 &&
                    i < _gm.S.Players.Count &&
                    _gm.S.Players[i] != null)
                {
                    previousMatchScore = _gm.S.Players[i].Score;
                }

                int roundScore = sp.roundScore != 0
                    ? sp.roundScore
                    : sp.score - previousMatchScore;

                scores.Add(new PlayerMatchScore
                {
                    playerId = i == 0 && !string.IsNullOrEmpty(localId) ? localId : sp.PlayerId,
                    playerName = !string.IsNullOrEmpty(sp.username) ? sp.username : (i == 0 ? "You" : $"Player {i + 1}"),
                    result = "DRAW",
                    boardScore = roundScore,
                    roundScore = roundScore,
                    matchScore = sp.score
                });
            }

            return scores.ToArray();
        }

        private void ApplyRoundResultLabels(PlayerMatchScore[] players)
        {
            if (players == null || players.Length == 0)
                return;

            int best = players.Max(p => p != null ? p.roundScore : 0);
            int winners = players.Count(p => p != null && p.roundScore == best);

            foreach (var p in players)
            {
                if (p == null)
                    continue;

                p.result = winners > 1
                    ? "DRAW"
                    : (p.roundScore == best ? "WIN" : "LOSS");
            }
        }

        private void OnGameEnded(GameEndEvent ev)
        {
            Debug.Log(
                $"[MPBridge] Game ended — winnerTeam={(ev != null ? ev.winnerTeam : -1)} " +
                $"reason={(ev == null || string.IsNullOrEmpty(ev.reason) ? "(normal)" : ev.reason)}"
            );

            // Remember the server's awarded winners for the forfeit result resolver.
            _lastGameEndWinnerIds = ev?.winnerIds;

            // Stop any queued/in-flight remote-move animations so they don't play
            // over the end-of-match scoreboard.
            ClearRemoteAnimQueue();

            if (_gm != null)
            {
                if (_gm.S != null)
                {
                    _gm.S.RoundEnded = true;
                    TryShowLocalEndPanelFromState(GameSyncManager.Instance != null ? GameSyncManager.Instance.CurrentState : null);
                }
                _gm.InputLocked = true;
                _gm.NotifyStateChanged();
            }
            UnityEngine.PlayerPrefs.DeleteKey("activeGameId");
            UnityEngine.PlayerPrefs.Save();
            StopTurnTimer();

            // If WE initiated the exit/resign (and already showed our own
            // scoreboard in ResignAndExit), ignore our own echoed game:end.
            if (_normalGameEndHandled)
                return;

            _normalGameEndHandled = true;

            // Show the end-of-match scoreboard for EVERY game end — normal finish,
            // the opponent resigning/exiting, or an abandon. Previously an
            // abandon/resign reason routed straight to the menu with no scoreboard
            // ("the other device is just out of the game"); now both players see
            // the result like Buraco Plus, and the MatchResultPanel's EXIT button
            // returns to the table list.

            if (MatchResultPanel != null)
            {
                string gameId = ev != null && !string.IsNullOrEmpty(ev.gameId)
                    ? ev.gameId
                    : (GameSyncManager.Instance != null ? GameSyncManager.Instance.ActiveGameId : null);

                ShowMatchResultFromServer(gameId, ev?.reason);
                return;
            }

            ShowLocalGameOverOnly(ev != null ? ev.reason : null);
        }

        // Resolves the real local-hand Card objects for a set of server card
        // ids (used to animate the actual pot cards that just entered the hand).
        private List<Card> GetLocalHandCardsByIds(List<string> ids)
        {
            var result = new List<Card>();

            if (ids == null || ids.Count == 0 ||
                _gm == null || _gm.S == null ||
                _gm.S.Players == null || _gm.S.Players.Count == 0 ||
                _gm.S.Players[0] == null || _gm.S.Players[0].Hand == null)
                return result;

            foreach (var c in _gm.S.Players[0].Hand)
            {
                string id = GetCardId(c);
                if (!string.IsNullOrEmpty(id) && ids.Contains(id))
                    result.Add(c);
            }

            return result;
        }

        // Records that a player has taken a pot (the server doesn't send a
        // per-player potsTaken flag). Persists across state pushes because the
        // PlayerState objects are reused; reset to 0 at round start (both pots
        // back in the morto). Needed for the Classic last-card/close rules.
        private void MarkPlayerTookPot(int playerIndex)
        {
            if (_gm == null || _gm.S == null || _gm.S.Players == null)
                return;

            if (playerIndex < 0 || playerIndex >= _gm.S.Players.Count)
                return;

            var pl = _gm.S.Players[playerIndex];
            if (pl != null && pl.PotsTaken < 2)
                pl.PotsTaken++;
        }

        // ── Turn timer ────────────────────────────────────────────────────────

        private void Update()
        {
            MonitorConnection();
            TryStartDeferredTurnTimerAfterDeal();

            if (_turnTimerRunning)
            {
                RenderTurnTimer();
            }
        }

        // ── Turn-timeout auto-play ────────────────────────────────────────────

        private bool IsLocalTurnActive()
        {
            return _gm != null &&
                   _gm.S != null &&
                   !_gm.S.RoundEnded &&
                   _gm.S.Players != null &&
                   _gm.S.Players.Count > 0 &&
                   _gm.S.CurrentPlayerIndex == 0;
        }

        // Two-stage turn-timeout auto-play for the LOCAL player:
        //   Stage 1 — a couple seconds before the end, if no card was picked,
        //             auto-draw from the deck (so the draw definitely happens;
        //             the player keeps the rest of the time to meld/discard).
        //   Stage 2 — at the deadline, discard a random card to end the turn
        //             (drawing first if the draw still somehow hasn't landed).
        private void CheckTurnTimeoutAutoPlay()
        {
            float remaining = _turnDeadline - Time.realtimeSinceStartup;

            if (DebugTurnTimeoutAutoPlay &&
                remaining <= 3f &&
                Time.unscaledTime - _lastTimeoutDiagTime > 1f)
            {
                _lastTimeoutDiagTime = Time.unscaledTime;

                Debug.Log(
                    $"[MPBridge] timeout-check remaining={remaining:F2} " +
                    $"timerRunning={_turnTimerRunning} enable={EnableTurnTimeoutAutoPlay} " +
                    $"localTurn={IsLocalTurnActive()} " +
                    $"curIdx={(_gm != null && _gm.S != null ? _gm.S.CurrentPlayerIndex : -99)} " +
                    $"picked={_pickedCardThisTurn} phase={(_gm != null && _gm.S != null ? _gm.S.Phase.ToString() : "null")} " +
                    $"key={_timerTurnKey}"
                );
            }

            if (remaining > 0f)
                return;

            ExecuteTurnTimeoutAutoPlay(_timerTurnKey);
        }
        private IEnumerator AutoDrawThenDiscardOnTimeout(string turnKey)
        {
            if (!IsLocalTurnActive())
                yield break;

            if (turnKey != _timerTurnKey)
                yield break;

            _autoDrawTriggeredThisTurn = true;
            _autoDiscardPending = true;
            _autoDrawStartHandCount = GetLocalHandCount();

            Debug.Log(
                $"[MPBridge] Timeout draw step START. " +
                $"handBeforeDraw={_autoDrawStartHandCount} phase={_gm.S.Phase}"
            );

            bool drawSent = GameSyncManager.Instance != null && GameSyncManager.Instance.DrawFromStock();

            if (!drawSent)
            {
                Debug.LogWarning("[MPBridge] Timeout auto-draw failed — socket/game not ready.");
                _autoDiscardPending = false;
                yield break;
            }

            float endWait = Time.realtimeSinceStartup + Mathf.Max(0.5f, TimeoutDrawToDiscardWaitSeconds);

            while (Time.realtimeSinceStartup < endWait)
            {
                if (!IsLocalTurnActive())
                {
                    _autoDiscardPending = false;
                    yield break;
                }

                if (turnKey != _timerTurnKey)
                {
                    _autoDiscardPending = false;
                    yield break;
                }

                int nowHand = GetLocalHandCount();

                bool drawConfirmed =
                    _pickedCardThisTurn ||
                    nowHand > _autoDrawStartHandCount;

                if (drawConfirmed)
                {
                    Debug.Log(
                        $"[MPBridge] Timeout draw confirmed. " +
                        $"handBeforeDraw={_autoDrawStartHandCount} handNow={nowHand} picked={_pickedCardThisTurn}"
                    );
                    break;
                }

                yield return null;
            }

            if (!IsLocalTurnActive() || turnKey != _timerTurnKey)
            {
                _autoDiscardPending = false;
                yield break;
            }

            int finalHand = GetLocalHandCount();

            bool canDiscardNow =
                _pickedCardThisTurn ||
                finalHand > _autoDrawStartHandCount;

            if (!canDiscardNow)
            {
                Debug.LogWarning(
                    $"[MPBridge] Timeout draw NOT confirmed — will NOT discard. " +
                    $"handBeforeDraw={_autoDrawStartHandCount} handNow={finalHand} phase={_gm.S.Phase}"
                );

                // Important: keep pending false so Update() does not discard from old hand.
                _autoDiscardPending = false;
                yield break;
            }

            if (!_autoDiscardPending || _timeoutDiscardSentThisTurn)
            {
                Debug.Log(
                    $"[MPBridge] AutoDrawThenDiscardOnTimeout stopped — discard already handled. " +
                    $"pending={_autoDiscardPending} sent={_timeoutDiscardSentThisTurn}"
                );
                yield break;
            }

            Debug.Log("[MPBridge] Timeout draw confirmed — now discarding random card.");
            AutoDiscardRandom("AutoDrawThenDiscardOnTimeout");
        }
        private int GetLocalHandCount()
        {
            if (_gm == null ||
                _gm.S == null ||
                _gm.S.Players == null ||
                _gm.S.Players.Count == 0 ||
                _gm.S.Players[0] == null ||
                _gm.S.Players[0].Hand == null)
            {
                return 0;
            }

            return _gm.S.Players[0].Hand.Count;
        }
        private void TryAutoDiscardAfterDraw()
        {
            if (!_autoDiscardPending)
                return;

            if (!IsLocalTurnActive())
            {
                _autoDiscardPending = false;
                return;
            }

            if (!string.IsNullOrEmpty(_timeoutAutoPlayTurnKey) &&
                _timeoutAutoPlayTurnKey != _timerTurnKey)
            {
                _autoDiscardPending = false;
                return;
            }

            int nowHand = GetLocalHandCount();

            bool drawLanded =
                _pickedCardThisTurn ||
                (_autoDrawStartHandCount >= 0 && nowHand > _autoDrawStartHandCount);

            if (!drawLanded)
                return;

            Debug.Log(
                $"[MPBridge] TryAutoDiscardAfterDraw confirmed draw. " +
                $"handBeforeDraw={_autoDrawStartHandCount} handNow={nowHand}"
            );

            AutoDiscardRandom("TryAutoDiscardAfterDraw");
        }

        // Discards a random LEGAL card from the local hand (respects the
        // last-card / Buraco close rules via GameManager.CanDiscard).
        private bool AutoDiscardRandom(string source = "timeout")
        {
            if (_timeoutDiscardSentThisTurn || _turnAutoDiscardSentThisTurn)
            {
                Debug.LogWarning(
                    $"[MPBridge] AutoDiscardRandom blocked duplicate. " +
                    $"source={source} timerKey={_timerTurnKey}"
                );
                return false;
            }

            if (!IsLocalTurnActive())
            {
                Debug.LogWarning(
                    $"[MPBridge] AutoDiscardRandom blocked — not local turn. " +
                    $"source={source} curIdx={(_gm != null && _gm.S != null ? _gm.S.CurrentPlayerIndex : -99)}"
                );
                return false;
            }

            // rest of your existing legal-card discard code...

            if (_gm == null || _gm.S == null || _gm.S.Players == null || _gm.S.Players.Count == 0)
                return false;

            var hand = _gm.S.Players[0].Hand;

            if (hand == null || hand.Count == 0)
                return false;

            var legal = new List<Card>();

            foreach (var c in hand)
            {
                if (c == null)
                    continue;

                if (_gm.CanDiscard(c, out _))
                    legal.Add(c);
            }

            if (legal.Count == 0)
            {
                Debug.LogWarning("[MPBridge] Timeout auto-discard found no legal card to discard.");
                return false;
            }

            Card pick = legal[UnityEngine.Random.Range(0, legal.Count)];
            string cardId = GetCardId(pick);

            if (string.IsNullOrEmpty(cardId))
            {
                Debug.LogWarning($"[MPBridge] Timeout auto-discard failed — no server card id for {pick}");
                return false;
            }

            _timeoutDiscardSentThisTurn = true;
            _timeoutDiscardSentTurnKey = _timerTurnKey;
            _turnAutoDiscardSentThisTurn = true;

            Debug.Log($"[MPBridge] Timeout auto-discard source={source} card={pick} id={cardId}");

            GameSyncManager.Instance?.DiscardCard(cardId);
            return true;
        }

        // ── Reconnection handling ─────────────────────────────────────────────

        // Watches the live socket connection during an active match. On a drop
        // it shows a "Reconnecting..." toast/overlay and blocks play; on
        // recovery it resumes; and if the connection doesn't come back within
        // ReconnectTimeoutSeconds it ends the match (server abandons it for the
        // other players, and we leave to the table list).
        private void MonitorConnection()
        {
            if (_normalGameEndHandled || _abandonRouteInFlight)
                return;

            // Only monitor once we're actually in an active game.
            if (!_hasAppliedFirstState)
                return;

            if (GameSyncManager.Instance == null ||
                string.IsNullOrEmpty(GameSyncManager.Instance.ActiveGameId))
                return;

            bool connected =
                GameSocketClient.Instance != null &&
                GameSocketClient.Instance.IsConnected;

            if (connected)
            {
                if (_reconnecting)
                    EndReconnecting();

                _disconnectedFor = 0f;
                _reconnectAttempts = 0;
                _lastReconnectAttemptAt = 0f;
                return;
            }

            _disconnectedFor += Time.unscaledDeltaTime;

            // Surface the UI only after a short grace so quick auto-recovering
            // blips don't flash the overlay.
            if (!_reconnecting && _disconnectedFor >= Mathf.Max(0f, ReconnectShowDelaySeconds))
                BeginReconnecting();

            int maxAttempts = Mathf.Max(1, MaxReconnectAttempts);
            float interval = Mathf.Max(0.5f, ReconnectAttemptIntervalSeconds);

            // BOUNDED reconnect: make up to MaxReconnectAttempts attempts, one every
            // `interval` seconds. The SocketIO client's own auto-reconnect can stall
            // and leave the player stuck on "Reconnecting…" forever; bounding it means
            // we either come back or cleanly END the match instead of hanging.
            if (_reconnectAttempts < maxAttempts &&
                (_reconnectAttempts == 0 || _disconnectedFor - _lastReconnectAttemptAt >= interval))
            {
                _reconnectAttempts++;
                _lastReconnectAttemptAt = _disconnectedFor;

                GameSocketClient.Instance?.KickReconnect();

                if (ReconnectingText != null)
                    ReconnectingText.text = $"Reconnecting… ({_reconnectAttempts}/{maxAttempts})";

                Debug.LogWarning($"[MPBridge] Reconnect attempt {_reconnectAttempts}/{maxAttempts}");
            }
            else if (_reconnectAttempts >= maxAttempts &&
                     _disconnectedFor - _lastReconnectAttemptAt >= interval)
            {
                // All attempts used and still offline → end the match for everyone.
                // This device leaves; the server forfeits us so the opponent wins
                // (and neither side is left frozen / desynced).
                Debug.LogWarning("[MPBridge] Reconnect failed after max attempts — ending match.");
                EndMatchAfterReconnectFailure();
            }
        }

        private void BeginReconnecting()
        {
            _reconnecting = true;

            if (_gm != null)
            {
                _gm.InputLocked = true;
                _gm.NotifyStateChanged();
            }

            StopTurnTimer();

            if (ReconnectingOverlay != null)
                ReconnectingOverlay.SetActive(true);

            if (ReconnectingText != null)
                ReconnectingText.text = "Reconnecting...";

            _ui?.ShowToast("Reconnecting...");

            Debug.LogWarning("[MPBridge] Connection lost — reconnecting...");
        }

        private void EndReconnecting()
        {
            _reconnecting = false;
            _disconnectedFor = 0f;
            _reconnectAttempts = 0;
            _lastReconnectAttemptAt = 0f;

            if (ReconnectingOverlay != null)
                ReconnectingOverlay.SetActive(false);

            _ui?.ShowToast("Reconnected.");

            // Re-fetch authoritative state so the board, turn and timer are
            // correct again, then let the normal state-apply unlock input.
            if (_gm != null)
                _gm.InputLocked = false;

            _ = GameSyncManager.Instance?.FetchStateAsync();

            Debug.Log("[MPBridge] Reconnected.");
        }

        private void EndMatchAfterReconnectFailure()
        {
            if (_normalGameEndHandled || _abandonRouteInFlight)
                return;

            _reconnecting = false;
            _abandonRouteInFlight = true;

            if (ReconnectingOverlay != null)
                ReconnectingOverlay.SetActive(false);

            _ui?.ShowToast("Connection lost. Leaving match.");

            if (_gm != null)
            {
                if (_gm.S != null)
                    _gm.S.RoundEnded = true;

                _gm.InputLocked = true;
                _gm.NotifyStateChanged();
            }

            StopTurnTimer();

            // Best-effort: tell the server we're leaving. Even if this can't be
            // delivered (we're offline), the server's own disconnect/abandon
            // handling ends the match for the remaining players. We just leave.
            string gameId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.ActiveGameId
                : null;

            if (!string.IsNullOrEmpty(gameId) && GameSocketClient.Instance != null)
            {
                try { GameSocketClient.Instance.LeaveGameSyncAndDisconnect(gameId); }
                catch (Exception ex) { Debug.LogWarning($"[MPBridge] Leave on reconnect-fail threw: {ex.Message}"); }
            }

            Debug.LogWarning("[MPBridge] Reconnect failed within timeout — ending match.");
            StartCoroutine(RouteToMenuAfterDelay(0f));
        }

        // Polled every frame from Update(). Releases the held turn timer once BOTH the
        // opening deal AND any remote/auto-play animation have finished — so the next
        // player's timer starts fresh (full duration) only when they can actually act,
        // never while the autoplay is still animating.
        private void TryStartDeferredTurnTimerAfterDeal()
        {
            if (_deferredTurnTimerState == null ||
                IsOpeningDealBlockingTurnTimer() ||
                IsRemoteAnimationBlockingTurnTimer())
                return;

            var state = _deferredTurnTimerState;
            _deferredTurnTimerState = null;

            UpdateTurnTimerFromState(state, forceFullDuration: true);
        }

        private static string BuildTurnTimerKey(GameState state)
        {
            if (state == null)
                return string.Empty;

            return $"{state.currentRound}:{state.currentTurnIndex}:{state.currentPlayerId}";
        }

        // Keep the countdown in sync ACROSS clients. The timer resets only when
        // the turn actually changes (so extra state pushes within a turn don't
        // restart it differently on each device), and re-anchors to the server's
        // authoritative turnTimeRemaining whenever it's provided so both clients
        // converge on the same value instead of drifting apart.
        private void UpdateTurnTimerFromState(GameState state, bool forceFullDuration = false)
        {
            // NOTE: do NOT gate on TurnTimerText here — the timer deadline drives
            // the turn-timeout AUTO-PLAY, which must work even if the visual timer
            // label isn't wired in the Inspector. RenderTurnTimer no-ops when the
            // label is missing.
            if (state == null)
                return;

            bool roundOver =
                (_gm != null && _gm.S != null && _gm.S.RoundEnded) ||
                state.status == "COMPLETED" ||
                state.status == "ENDED" ||
                state.status == "FINISHED";

            if (roundOver)
            {
                _deferredTurnTimerState = null;
                StopTurnAutoStepRoutine();
                StopTurnTimer();
                return;
            }

            if (IsOpeningDealBlockingTurnTimer() || IsRemoteAnimationBlockingTurnTimer())
            {
                _deferredTurnTimerState = state;
                _lastAutoPlayCurrentId = null;
                StopTurnAutoStepRoutine();
                StopTurnTimer();
                return;
            }

            string turnKey = BuildTurnTimerKey(state);

            if (!forceFullDuration && _deferredTurnTimerState != null)
            {
                forceFullDuration = BuildTurnTimerKey(_deferredTurnTimerState) == turnKey;
                _deferredTurnTimerState = null;
            }

            bool turnChanged = turnKey != _timerTurnKey;

            float serverRemaining = state.turnTimeRemaining;
            float fullDuration = GetFullTurnDurationFromState(state);

            if (turnChanged && _dealReleasedTimerTurnKey != turnKey)
                _dealReleasedTimerTurnKey = null;

            // Resume from background: re-anchor HARD to the server's remaining (down OR
            // up), overriding the normal up-only convergence guard. While suspended our
            // local countdown froze/drifted but the server's authoritative timer kept
            // running — so we resume to its value. Never reset to full here: if the
            // server didn't send a remaining, keep the existing deadline instead of
            // restarting the turn.
            if (_forceTimerResyncToServer)
            {
                _forceTimerResyncToServer = false;

                if (serverRemaining > 0.01f)
                {
                    _turnDeadline = Time.realtimeSinceStartup + serverRemaining;
                    _timerTurnKey = turnKey;
                    _dealReleasedTimerTurnKey = turnKey;
                    SetTurnTimerRunning(true);
                    RenderTurnTimer();
                    return;
                }
            }

            if (turnChanged || !_turnTimerRunning)
            {
                // New turn → start from the authoritative remaining (or full).
                float seconds = forceFullDuration
                    ? fullDuration
                    : serverRemaining > 0.01f ? serverRemaining : fullDuration;
                _turnDeadline = Time.realtimeSinceStartup + seconds;
                _timerTurnKey = turnKey;
                SetTurnTimerRunning(true);

                if (forceFullDuration)
                    _dealReleasedTimerTurnKey = turnKey;
            }
            else if (serverRemaining > 0.01f)
            {
                // Same turn — re-anchor to the server's remaining so the two
                // clients converge rather than drift.
                float previousDeadline = _turnDeadline;

                if (_dealReleasedTimerTurnKey == turnKey)
                {
                    float localRemaining = _turnDeadline - Time.realtimeSinceStartup;

                    if (serverRemaining > localRemaining + 0.25f)
                        _turnDeadline = Time.realtimeSinceStartup + serverRemaining;
                }
                else
                {
                    _turnDeadline = Time.realtimeSinceStartup + serverRemaining;
                }

                // The deadline jumped meaningfully LATER mid-turn — e.g. taking a pot
                // resets the turn timer to full. The on-screen timer now reflects that;
                // rearm the LOCAL auto-play safety net too, otherwise it still fires at the
                // old (shorter) deadline and auto-discards according to the previous timer.
                if (_turnDeadline > previousDeadline + 0.25f)
                    RearmLocalAutoStep(serverRemaining);
            }

            RenderTurnTimer();
        }

        private void RenderTurnTimer()
        {
            float remaining = _turnDeadline - Time.realtimeSinceStartup;
            int secs = Mathf.CeilToInt(Mathf.Max(0f, remaining));
            string label = secs.ToString();

            bool perAvatarWired = HasPerAvatarTimerSlots();
            int currentSeat = (_gm != null && _gm.S != null) ? _gm.S.CurrentPlayerIndex : -1;

            // The per-avatar timer slots are wired by SCREEN position
            // (0=bottom/local, 1=right, 2=top, 3=left), the same layout as the hand
            // panels. The game-state seat index is NOT that screen slot in 1v1 (the
            // single opponent is seat 1 but is shown on TOP = slot 2), so map it the
            // same way the hand-panel/glow code does before indexing the arrays.
            int currentSlot = MapSeatToScreenSlot(currentSeat);

            // Skip the TMP text writes when nothing visible changed this frame (the
            // countdown only ticks once per second; ~59/60 frames are identical).
            if (label == _lastRenderedTimerLabel && currentSlot == _lastRenderedTimerSlot)
                return;
            _lastRenderedTimerLabel = label;
            _lastRenderedTimerSlot = currentSlot;

            if (perAvatarWired)
            {
                // Per-avatar mode: only the current player's slot shows the
                // countdown; every other slot is blanked out so the timer
                // visually "belongs" to the player whose turn it is — including
                // the opponent's avatar when it's their turn.
                for (int i = 0; i < PerPlayerTurnTimerTexts.Length; i++)
                {
                    var t = PerPlayerTurnTimerTexts[i];
                    if (t == null) continue;
                    t.text = (i == currentSlot) ? label : string.Empty;
                }

                if (PerPlayerTurnTimerRoots != null)
                {
                    for (int i = 0; i < PerPlayerTurnTimerRoots.Length; i++)
                    {
                        var go = PerPlayerTurnTimerRoots[i];
                        if (go == null) continue;
                        bool active = (i == currentSlot);
                        if (go.activeSelf != active) go.SetActive(active);
                    }
                }

                // Suppress the legacy side label so it doesn't double up.
                if (TurnTimerText != null && TurnTimerText.text.Length > 0)
                    TurnTimerText.text = string.Empty;
                return;
            }

            // Legacy single-side label (used until you wire per-avatar slots).
            if (TurnTimerText == null)
                return;

            TurnTimerText.text = label;
        }

        // Maps a game-state seat index to the on-SCREEN slot used by the
        // per-avatar timer arrays / hand panels (0=bottom local, 1=right, 2=top,
        // 3=left). Mirrors SimpleUIController.GetHandPanelHighlightBg so the timer
        // appears on the same avatar that's highlighted / holds the cards.
        private int MapSeatToScreenSlot(int seatIndex)
        {
            if (seatIndex < 0) return -1;
            if (seatIndex == 0) return 0; // bottom (local)

            bool twoVsTwo =
                Game.Managers.GameModeManager.IsMultiplayer &&
                Game.Managers.GameModeManager.IsTwoVsTwo;

            if (twoVsTwo)
                return seatIndex; // 1=right, 2=top, 3=left already match

            // 1v1: the single opponent (seat 1) is shown on the TOP avatar (slot 2).
            return seatIndex == 1 ? 2 : seatIndex;
        }

        private bool HasPerAvatarTimerSlots()
        {
            if (PerPlayerTurnTimerTexts == null) return false;
            for (int i = 0; i < PerPlayerTurnTimerTexts.Length; i++)
                if (PerPlayerTurnTimerTexts[i] != null) return true;
            return false;
        }

        private void SetTurnTimerRunning(bool running)
        {
            _turnTimerRunning = running;

            // Force the next RenderTurnTimer to write fresh, so a restart can't be
            // skipped by a stale cache match.
            if (!running)
            {
                _lastRenderedTimerLabel = null;
                _lastRenderedTimerSlot = -2;
            }

            // Keep the turn glow in sync with the countdown.
            if (_ui != null)
                _ui.SetTurnTimerActiveForGlow(running);
        }

        private void StopTurnTimer()
        {
            SetTurnTimerRunning(false);
            _timerTurnKey = null;
            _dealReleasedTimerTurnKey = null;
            _localTurnTimeoutWatcherKey = null;

            if (_localTurnTimeoutWatcherCo != null)
            {
                StopCoroutine(_localTurnTimeoutWatcherCo);
                _localTurnTimeoutWatcherCo = null;
            }

            if (TurnTimerText != null)
                TurnTimerText.text = "";

            // Clear every per-avatar timer slot and hide its visual root so the
            // ring/pill disappears between turns / after the round ends.
            if (PerPlayerTurnTimerTexts != null)
            {
                for (int i = 0; i < PerPlayerTurnTimerTexts.Length; i++)
                    if (PerPlayerTurnTimerTexts[i] != null)
                        PerPlayerTurnTimerTexts[i].text = string.Empty;
            }

            if (PerPlayerTurnTimerRoots != null)
            {
                for (int i = 0; i < PerPlayerTurnTimerRoots.Length; i++)
                {
                    var go = PerPlayerTurnTimerRoots[i];
                    if (go != null && go.activeSelf) go.SetActive(false);
                }
            }
        }

        // True when the game ended because a player left/dropped/resigned (as
        // opposed to a legitimate win). Such ends must evict ALL players right
        // away with no scoreboard.
        private static bool IsLeaveReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return false;

            string r = reason.ToLowerInvariant();

            return r.Contains("abandon") ||
                   r.Contains("left") ||
                   r.Contains("leave") ||
                   r.Contains("resign") ||
                   r.Contains("quit") ||
                   r.Contains("disconnect") ||
                   r.Contains("forfeit");
        }

        // ── In-game Exit / resign ─────────────────────────────────────────────

        /// <summary>
        /// Called by the in-game Exit button in a MULTIPLAYER match. Leaves the
        /// match IMMEDIATELY with no result panel. The leave emits game:leave →
        /// the server abandons the game and fires game:end (player_abandoned)
        /// to the opponent, whose client also leaves immediately (no panel).
        /// </summary>
        public void ResignAndExit()
        {
            if (_normalGameEndHandled || _abandonRouteInFlight)
                return;

            // Mark the end as handled so the server's echoed game:end (from the
            // leave below) doesn't re-run end handling, and suppress reconnect
            // monitoring while the scoreboard is shown.
            _normalGameEndHandled = true;
            _abandonRouteInFlight = true;

            Debug.Log("[MPBridge] Exit button clicked — ending match for both players.");

            if (_gm != null)
            {
                if (_gm.S != null)
                    _gm.S.RoundEnded = true;

                _gm.InputLocked = true;
                _gm.NotifyStateChanged();
            }

            StopTurnTimer();
            StopTurnAutoStepRoutine();

            string gameId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.ActiveGameId
                : null;

            if (string.IsNullOrEmpty(gameId))
                gameId = GameModeManager.ActiveGameId;

            // Tell the server we left so it ends the match and fires game:end to
            // the opponent (whose client then shows its own scoreboard).
            // Synchronous emit because we do NOT change scenes here anymore.
            if (!string.IsNullOrEmpty(gameId) && GameSocketClient.Instance != null)
            {
                GameSocketClient.Instance.LeaveGameSyncAndKeepSocket(gameId);
            }
            else
            {
                Debug.LogWarning("[MPBridge] Exit clicked but no active gameId/socket found.");
            }

            UnityEngine.PlayerPrefs.DeleteKey("activeGameId");
            UnityEngine.PlayerPrefs.Save();

            // Show OUR end-of-match scoreboard instead of routing straight to the
            // menu. The MatchResultPanel's EXIT button returns to the table list.
            // (Do NOT ClearGame here — the local scoreboard fallback reads the
            // game state; the panel's EXIT clears the session on the way out.)
            if (MatchResultPanel != null)
                ShowMatchResultFromServer(gameId, "resigned");
            else
                ShowLocalGameOverOnly("You left the match.");
        }

        // Fetch the final scores for a finished game and show the scoreboard.
        //
        // Three sources of truth, in priority order:
        //   1. Server result in the CLIENT shape (playerId/playerName/breakdown
        //      fields) — used as-is. Future-proofs the day the backend computes
        //      and returns the full per-category breakdown.
        //   2. Server result in the BACKEND shape (userId/user.username/score) —
        //      authoritative winner + names + totals overlaid on the locally
        //      computed per-category breakdown.
        //   3. No server data — purely local estimate.
        private async void ShowMatchResultFromServer(string gameId, string fallbackReason)
        {
            MatchResult clientShaped = null;
            string rawJson = null;

            if (!string.IsNullOrEmpty(gameId) &&
                GameNetworkManager.Instance != null &&
                GameNetworkManager.Instance.API != null)
            {
                var r = await GameNetworkManager.Instance.API.GetGameResultAsync(gameId);
                if (r.IsSuccess)
                {
                    clientShaped = r.Data;
                    rawJson = r.RawJson;
                }
                else
                {
                    Debug.LogWarning($"[MPBridge] Could not fetch match result: {r.ErrorMessage}");
                }
            }

            // Always compute the local breakdown — used both as a fallback and
            // as the per-category base for the merge.
            var localResult = BuildLocalMatchResult(gameId, fallbackReason);

            MatchResult finalResult = null;

            // 1) Server already returned the client shape.
            if (LooksLikeClientShape(clientShaped))
            {
                finalResult = clientShaped;
            }
            else
            {
                // 2) Re-parse the raw JSON into the actual backend shape and
                //    overlay authoritative fields onto the local breakdown.
                var serverShape = TryParseServerMatchResult(rawJson);
                if (serverShape != null)
                    finalResult = MergeServerOverLocal(localResult, serverShape, fallbackReason);
            }

            // 3) No usable server data — show the local estimate.
            if (finalResult == null)
                finalResult = localResult;

            if (finalResult == null)
                finalResult = new MatchResult { gameId = gameId, reason = fallbackReason };

            ApplyLeaveWinLossOutcome(finalResult, fallbackReason);

            if (MatchResultPanel != null)
                MatchResultPanel.Show(finalResult, GameSyncManager.Instance?.LocalPlayerId);
            else
                RouteToTableListFallback();
        }

        // Returns true when the server response already deserialized into the
        // PlayerMatchScore shape (playerName populated on at least one player).
        // If the backend ever sends matching field names, that path takes over
        // automatically — no further client change needed.
        private static bool LooksLikeClientShape(MatchResult r)
        {
            if (r == null || r.players == null || r.players.Length == 0)
                return false;

            foreach (var p in r.players)
                if (p != null && !string.IsNullOrEmpty(p.playerName))
                    return true;

            return false;
        }

        // Parses the actual backend response (userId / user.username / score)
        // from the already-unwrapped RawJson. Returns null when the payload is
        // missing, empty, or clearly not the backend shape (no userId on any
        // player), so the caller can fall through to the local estimate.
        private static ServerMatchResult TryParseServerMatchResult(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson))
                return null;

            ServerMatchResult srv;
            try { srv = JsonUtility.FromJson<ServerMatchResult>(rawJson); }
            catch { return null; }

            if (srv == null || srv.players == null || srv.players.Length == 0)
                return null;

            foreach (var p in srv.players)
                if (p != null && !string.IsNullOrEmpty(p.userId))
                    return srv;

            return null;
        }

        // Overlays server-authoritative root fields and per-player identity +
        // total onto the locally computed result. Per-category breakdown
        // (boardScore / buracos / paidCards / etc.) stays from the local
        // estimate because the backend doesn't return that breakdown yet.
        private MatchResult MergeServerOverLocal(MatchResult local, ServerMatchResult srv, string fallbackReason)
        {
            if (local == null)
                local = new MatchResult { players = new PlayerMatchScore[0] };

            // Root
            if (!string.IsNullOrEmpty(srv.gameId)) local.gameId = srv.gameId;
            if (srv.winnerTeam >= 0)              local.winnerTeam = srv.winnerTeam;
            if (srv.winnerIds != null && srv.winnerIds.Length > 0)
                local.winnerIds = srv.winnerIds;

            local.reason = !string.IsNullOrEmpty(srv.reason)
                ? srv.reason
                : (!string.IsNullOrEmpty(local.reason) ? local.reason : fallbackReason);

            // Per-player merge
            string localId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.LocalPlayerId
                : null;

            ServerMatchPlayer takenForLocal = !string.IsNullOrEmpty(localId)
                ? FindServerPlayerByUserId(srv, localId)
                : null;

            if (local.players != null)
            {
                for (int li = 0; li < local.players.Length; li++)
                {
                    var lp = local.players[li];
                    if (lp == null) continue;

                    ServerMatchPlayer match = null;

                    // Screen 0 is always the local player on this bridge.
                    if (li == 0 && takenForLocal != null)
                        match = takenForLocal;

                    // Other screens: match by username (local _gm.S.Players[i].Name
                    // is the server username at gameplay time).
                    if (match == null && !string.IsNullOrEmpty(lp.playerName))
                        match = FindServerPlayerByUsername(srv, lp.playerName);

                    // 1v1 fallback: with two server players and the local one
                    // already taken, the remaining entry must be the opponent.
                    if (match == null && srv.players.Length == 2 && li == 1)
                    {
                        foreach (var sp in srv.players)
                        {
                            if (sp != null && sp != takenForLocal)
                            {
                                match = sp;
                                break;
                            }
                        }
                    }

                    if (match == null)
                        continue;

                    if (!string.IsNullOrEmpty(match.userId))
                        lp.playerId = match.userId;

                    if (match.user != null && !string.IsNullOrEmpty(match.user.username))
                        lp.playerName = match.user.username;

                    // Server-authoritative cumulative match total.
                    lp.matchScore = match.score;

                    if (!string.IsNullOrEmpty(match.result))
                        lp.result = match.result;
                    else if (srv.winnerIds != null && srv.winnerIds.Length > 0 && !string.IsNullOrEmpty(match.userId))
                        lp.result = srv.winnerIds.Contains(match.userId) ? "WIN" : "LOSS";
                }
            }

            return local;
        }

        private static ServerMatchPlayer FindServerPlayerByUserId(ServerMatchResult srv, string userId)
        {
            if (srv == null || srv.players == null || string.IsNullOrEmpty(userId))
                return null;

            foreach (var p in srv.players)
                if (p != null && p.userId == userId)
                    return p;

            return null;
        }

        private static ServerMatchPlayer FindServerPlayerByUsername(ServerMatchResult srv, string username)
        {
            if (srv == null || srv.players == null || string.IsNullOrEmpty(username))
                return null;

            foreach (var p in srv.players)
            {
                if (p == null || p.user == null) continue;

                if (string.Equals(p.user.username, username, StringComparison.OrdinalIgnoreCase))
                    return p;
            }

            return null;
        }

        // Builds an end-of-match score breakdown from the authoritative local
        // game state (mirrors GameManager.EndRound's scoring). Used when the
        // backend result endpoint doesn't provide one, so the scoreboard still
        // shows real per-player numbers and a correct winner in the title.
        private MatchResult BuildLocalMatchResult(string gameId, string reason)
        {
            if (_gm == null || _gm.S == null || _gm.S.Players == null || _gm.S.Players.Count == 0)
                return null;

            var rules = _gm.S.Rules;
            string localId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.LocalPlayerId
                : null;

            var scores = new List<PlayerMatchScore>();

            for (int i = 0; i < _gm.S.Players.Count; i++)
            {
                var p = _gm.S.Players[i];
                if (p == null)
                    continue;

                int boardScore = p.Melds != null
                    ? p.Melds.Sum(m => m.Cards.Sum(c => Scoring.CardPoints(c, rules)))
                    : 0;

                int clean = 0, semi = 0, dirty = 0;
                if (p.Melds != null)
                {
                    foreach (var m in p.Melds)
                    {
                        switch (m.BuracoType)
                        {
                            case BuracoType.Clean: clean += Scoring.BuracoBonus(BuracoType.Clean, rules); break;
                            case BuracoType.SemiClean: semi += Scoring.BuracoBonus(BuracoType.SemiClean, rules); break;
                            case BuracoType.Dirty: dirty += Scoring.BuracoBonus(BuracoType.Dirty, rules); break;
                        }
                    }
                }

                int handPenalty = p.Hand != null
                    ? p.Hand.Sum(c => Scoring.CardPoints(c, rules))
                    : 0;

                int potPenalty = p.HasTakenPot ? 0 : 100;

                // The player who closed ends with an empty hand.
                int finishBonus = (p.Hand == null || p.Hand.Count == 0) ? 100 : 0;

                int roundScore = boardScore + clean + semi + dirty + finishBonus - potPenalty - handPenalty;

                scores.Add(new PlayerMatchScore
                {
                    // Screen index 0 is always the local player in this bridge,
                    // so map its id to localPlayerId for the left column.
                    playerId = (i == 0) ? localId : $"seat_{i}",
                    playerName = !string.IsNullOrEmpty(p.Name) ? p.Name : (i == 0 ? "You" : "Opponent"),
                    result = "DRAW",
                    boardScore = boardScore,
                    cleanBuraco = clean,
                    semiCleanBuraco = semi,
                    dirtyBuraco = dirty,
                    potNotTaken = -potPenalty,
                    paidCards = -handPenalty,
                    finishBonus = finishBonus,
                    roundScore = roundScore,
                    matchScore = p.Score
                });
            }

            if (scores.Count == 0)
                return null;

            return new MatchResult
            {
                gameId = gameId,
                reason = reason,
                winnerTeam = -1,
                players = scores.ToArray()
            };
        }

        private void ApplyLeaveWinLossOutcome(MatchResult result, string fallbackReason)
        {
            if (result == null || result.players == null || result.players.Length == 0)
                return;

            // The game ended by a leave if EITHER the result's own reason OR the
            // game:end reason (fallbackReason) says so. The server's match-result
            // reason is sometimes a generic "completed" even for an abandon, while
            // the leave signal lives in the game:end event — so check both.
            string leaveReason =
                IsLeaveReason(result.reason) ? result.reason :
                IsLeaveReason(fallbackReason) ? fallbackReason :
                null;

            bool weLeft = _abandonRouteInFlight;
            bool haveWinnerIds = _lastGameEndWinnerIds != null && _lastGameEndWinnerIds.Length > 0;

            // Apply an authoritative outcome only when we actually KNOW who won:
            //   • a leave / resign / forfeit reason, OR
            //   • THIS device initiated the exit (so we lost), OR
            //   • the server named the winners (winnerIds) — this covers an
            //     opponent leaving even when game:end carried NO reason string,
            //     which is the bug where the player who STAYED saw "TIE".
            // Otherwise leave the server/local result untouched (normal finish).
            if (leaveReason == null && !weLeft && !haveWinnerIds)
                return;

            // A LEAVE / RESIGN / FORFEIT is NOT score-based: the player who left
            // LOSES and the player who stayed WINS, regardless of who had more
            // points. The server's score-based per-player WIN/LOSS (which can name
            // the higher-scoring quitter as the winner) is OVERRIDDEN here.
            string localId = GameSyncManager.Instance != null
                ? GameSyncManager.Instance.LocalPlayerId
                : null;

            PlayerMatchScore local = FindResultPlayer(result.players, localId) ?? result.players[0];
            bool isTwoVsTwo = Game.Managers.GameModeManager.IsTwoVsTwo;

            // Is this a LEAVE/forfeit (vs. a normal finish that simply carried a
            // winner list)? Either an explicit leave reason or this device exiting.
            bool isLeave = leaveReason != null || weLeft;

            // Decide whether the LOCAL player won — most-reliable signal first:
            //   1. If THIS device initiated the leave → it definitely LOST.
            //   2. A leave we did NOT initiate → the opponent left, so we (who
            //      stayed) WIN. In 1v1 that's unambiguous and does NOT trust the
            //      server (so a higher-scoring quitter can't be mis-awarded the
            //      win); in 2v2 we can't tell which teammate left, so use the
            //      server's winnerIds when present.
            //   3. Normal finish carrying winnerIds → trust the server's winners.
            bool localWon;
            if (weLeft)
            {
                localWon = false;
            }
            else if (isLeave)
            {
                if (isTwoVsTwo && haveWinnerIds && !string.IsNullOrEmpty(localId))
                    localWon = System.Array.IndexOf(_lastGameEndWinnerIds, localId) >= 0;
                else
                    localWon = true; // 1v1 (or no winner list): the one who stayed wins
            }
            else
            {
                // Not a leave — only reached because winnerIds was present (the
                // early return filters out the no-signal case). OnGameEnded sets
                // _lastGameEndWinnerIds fresh right before this, so it's current.
                localWon = haveWinnerIds && !string.IsNullOrEmpty(localId) &&
                           System.Array.IndexOf(_lastGameEndWinnerIds, localId) >= 0;
            }

            foreach (var p in result.players)
            {
                if (p == null) continue;

                bool isLocal = p == local;

                // 2v2: honor the server's named winners per-player when the id is
                // known (handles the local player's teammate correctly).
                if (!isLocal && isTwoVsTwo &&
                    _lastGameEndWinnerIds != null && _lastGameEndWinnerIds.Length > 0 &&
                    !string.IsNullOrEmpty(p.playerId))
                {
                    p.result = System.Array.IndexOf(_lastGameEndWinnerIds, p.playerId) >= 0 ? "WIN" : "LOSS";
                }
                else
                {
                    // 1v1 (or unknown id): the other player is simply the opposite
                    // of the local outcome.
                    p.result = isLocal
                        ? (localWon ? "WIN" : "LOSS")
                        : (localWon ? "LOSS" : "WIN");
                }
            }

            // Stamp the leave reason onto the result ONLY when it really was a
            // leave, so MatchResultPanel.BuildTitle adds its "(X left)" note then
            // (and not on a normal finish that was resolved purely from winnerIds).
            // Overwrites even a non-empty generic reason like "completed".
            if (leaveReason != null)
                result.reason = leaveReason;
        }

        private static bool HasExplicitWinLoss(PlayerMatchScore[] players)
        {
            if (players == null)
                return false;

            foreach (var p in players)
            {
                if (p == null || string.IsNullOrEmpty(p.result))
                    continue;

                if (string.Equals(p.result, "WIN", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.result, "LOSS", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool TryApplyWinnerIds(MatchResult result)
        {
            if (result == null || result.players == null || result.players.Length == 0)
                return false;

            if (result.winnerIds == null || result.winnerIds.Length == 0)
                return false;

            bool applied = false;
            foreach (var p in result.players)
            {
                if (p == null || string.IsNullOrEmpty(p.playerId))
                    continue;

                p.result = result.winnerIds.Contains(p.playerId) ? "WIN" : "LOSS";
                applied = true;
            }

            return applied;
        }

        private static PlayerMatchScore FindResultPlayer(PlayerMatchScore[] players, string playerId)
        {
            if (players == null || string.IsNullOrEmpty(playerId))
                return null;

            foreach (var p in players)
                if (p != null && p.playerId == playerId)
                    return p;

            return null;
        }

        private void RouteToTableListFallback()
        {
            // This is called only when a normal result could not be displayed.
            // Do not route to lobby automatically; keep the player in the game
            // scene and show a simple game-over message.
            ShowLocalGameOverOnly("Match finished.");
        }

        // GameSyncManager fires this when a peer fails to reconnect within
        // the server's reconnect window. The remaining player has nothing to
        // play against, so we tear the game down and route them back to the
        // menu / lobby scene.
        // The inactivity forfeit is the SERVER's decision — NOT ours. This used to
        // end the game and show a scoreboard locally the instant a client's own
        // counter hit the threshold, which broke in three ways the moment two
        // devices each ran it independently:
        //   • cumulative, not consecutive — the count rose on EVERY turn advance
        //     (including the active player's own moves), so a player who kept
        //     playing was still forfeited "after 12 moves overall";
        //   • each device declared the OTHER player the one who left, so both
        //     players saw themselves win;
        //   • the local scoreboard appeared while the server game kept running.
        //
        // So we no longer END the game here. We treat the local detection only as a
        // hint to RE-SYNC: if the server has decided the inactive player forfeited,
        // its authoritative game:end / FINISHED state arrives (now or via this
        // fetch) and ends the game consistently on BOTH devices. The server must
        // own the "12 CONSECUTIVE auto-plays -> forfeit" rule (see notes).
        private void OnPeerAbandoned(string peerPlayerId)
        {
            if (_abandonRouteInFlight || _normalGameEndHandled)
                return;

            Debug.LogWarning(
                $"[MPBridge] Peer {peerPlayerId} looks inactive — re-syncing from server. " +
                "The server is authoritative for the inactivity forfeit; not ending the game locally."
            );

            // Pull the authoritative state. If the server already ended the game,
            // the FINISHED state / game:end will route through the normal end path
            // and show the SAME result on both devices.
            if (GameSyncManager.Instance != null)
                _ = GameSyncManager.Instance.FetchStateAsync();
        }

        private IEnumerator RouteToMenuAfterDelay(float seconds)
        {
            yield return new WaitForSecondsRealtime(Mathf.Max(0f, seconds));

            // Clear local game tracking BEFORE scene load so any lingering
            // listeners (GameSyncManager, RoomManager) see a clean slate.
            GameSyncManager.Instance?.ClearGame();
            RoomManager.Instance?.ClearCurrentRoom();
            if (string.IsNullOrEmpty(MenuSceneName))
            {
                Debug.LogError(
                    "[MPBridge] MenuSceneName is empty — cannot route after " +
                    "opponent abandon. Set it in the Inspector on MultiplayerBridge."
                );
                _abandonRouteInFlight = false;
                yield break;
            }

            // Reset for the next game. SceneManager.LoadScene destroys this
            // MultiplayerBridge along with the Game scene; if it's already
            // marked DontDestroyOnLoad in your project the flag below stops
            // a second OnPeerAbandoned from re-entering this routine.
            _abandonRouteInFlight = false;
            SceneManager.LoadScene(MenuSceneName);
        }

        private static Suit ParseSuit(string s) => s?.ToUpper() switch
        {
            "HEARTS" => Suit.Hearts,
            "DIAMONDS" => Suit.Diamonds,
            "CLUBS" => Suit.Clubs,
            "SPADES" => Suit.Spades,
            _ => Suit.Hearts
        };

        private static Rank ParseRank(string r) => r?.ToUpper() switch
        {
            // Full English names (legacy format)
            "ACE" => Rank.Ace,
            "TWO" => Rank.Two,
            "THREE" => Rank.Three,
            "FOUR" => Rank.Four,
            "FIVE" => Rank.Five,
            "SIX" => Rank.Six,
            "SEVEN" => Rank.Seven,
            "EIGHT" => Rank.Eight,
            "NINE" => Rank.Nine,
            "TEN" => Rank.Ten,
            "JACK" => Rank.Jack,
            "QUEEN" => Rank.Queen,
            "KING" => Rank.King,
            "JOKER" => Rank.Joker,
            // Server abbreviated format
            "A" => Rank.Ace,
            "2" => Rank.Two,
            "3" => Rank.Three,
            "4" => Rank.Four,
            "5" => Rank.Five,
            "6" => Rank.Six,
            "7" => Rank.Seven,
            "8" => Rank.Eight,
            "9" => Rank.Nine,
            "10" => Rank.Ten,
            "J" => Rank.Jack,
            "Q" => Rank.Queen,
            "K" => Rank.King,
            _ => Rank.Two
        };
    }
}
