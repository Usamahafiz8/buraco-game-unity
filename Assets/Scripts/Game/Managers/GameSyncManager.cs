using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Game.API;
using Game.Models;
using Game.WebSocket;
using UnityEngine;

namespace Game.Managers
{
    /// <summary>
    /// Per the backend spec, ALL game moves go over WebSocket:
    ///   game:move:draw   → { gameId, source: "STOCK"|"DISCARD" }
    ///   game:move:discard → { gameId, cardId }
    ///   game:move:meld   → { gameId, cardIds: string[] }
    ///
    /// Server responds with:
    ///   game:move_played  — success, trigger state fetch
    ///   game:move_invalid — failure, surface reason to player
    ///
    /// REST is only used for FetchStateAsync (GET /v1/game/{id}/state).
    /// </summary>
    public class GameSyncManager : MonoBehaviour
    {
        public static GameSyncManager Instance { get; private set; }

        public GameState CurrentState { get; private set; }
        // Last decisive toss_result for the active game. Retained separately from
        // CurrentState (which is overwritten by deal_start/state_sync within
        // milliseconds) so a late-subscribing MultiplayerBridge can still replay the
        // opening toss instead of dealing with no toss shown.
        public GameState LastTossResult { get; private set; }
        public string ActiveGameId { get; private set; }
        public string LocalPlayerId { get; private set; }

        // ── Events ────────────────────────────────────────────────────────────
        public event Action<GameState> OnStateUpdated;

        // Fired when the server starts the next round of a multi-round match.
        // The match is NOT over — subscribers reset round-end state and keep
        // playing (no scoreboard). Carries the fresh-round state.
        public event Action<GameState> OnNewRound;
        public event Action<PlayerConnectionEvent> OnPlayerConnectionChanged;
        public event Action<string> OnGameOver;
        public event Action<string> OnError;
        public event Action OnReconnected;

        // Move result events (forwarded from socket)
        public event Action<MovePlayed> OnMovePlayed;
        public event Action<MoveInvalid> OnMoveInvalid;
        public event Action<GameEndEvent> OnGameEnded;

        // Fired when a peer's reconnect window expires without them rejoining
        // — i.e. they've effectively quit. Subscribers (MultiplayerBridge) use
        // this to tear the local player out of the dead game and bounce them
        // back to the menu/lobby. The payload is the playerId who left.
        public event Action<string> OnPeerAbandoned;

        // How long we wait beyond `reconnectWindowSeconds` before declaring a
        // peer has permanently abandoned the game. Clock skew, mobile sleep,
        // and a slow reconnect handshake can all add a few seconds, so a
        // small grace buffer prevents firing OnPeerAbandoned on someone who's
        // actually just slow to come back.
        // [SerializeField] private float _peerAbandonGraceSeconds = 5f;

        // Hard floor used when the server doesn't supply a reconnect window
        // (e.g. malformed event) — better than firing the abandon path
        // immediately on a transient blip.
        // [SerializeField] private float _peerAbandonMinWaitSeconds = 15f;

        [Header("Peer Reconnect / Inactive Forfeit")]
        [Tooltip("How many auto-played (server turn-timeout) moves an opponent may rack " +
                 "up before the match is ended in the active player's favor. Also the " +
                 "number of turn advances allowed after a peer socket-disconnects.")]
        [SerializeField] private int _peerInactiveForfeitAfterTurnAdvances = 12;

        private GameAPIClient _api;
        private bool _reconnecting;
        private bool _socketEventsWired;
        private int _stateVersion = 0;

        // Per-player disconnect → abandon timers. Keyed by serverPlayerId.
        // We cancel the entry when the player reconnects (HandlePlayerReconnected)
        // or when the game ends / is cleared (ClearGame).
        private class PeerDisconnectGrace
        {
            public string PlayerId;
            public string LastTurnKey;
            public int TurnAdvances;
        }

        private readonly Dictionary<string, PeerDisconnectGrace> _disconnectGrace =
            new Dictionary<string, PeerDisconnectGrace>();
        private readonly Dictionary<string, Coroutine> _abandonTimers =
            new Dictionary<string, Coroutine>();
        private string _lastGameEndNotificationKey;

        // Inactive-opponent forfeit (idle, NOT necessarily socket-disconnected).
        // The server auto-plays a player who isn't acting; we count those auto
        // moves and, once an opponent has been auto-played too many times in a
        // row, end the match in the active player's favor. Without this an idle
        // opponent makes the game run forever — the reported bug.
        private string _autoForfeitPeerId;
        private int _autoForfeitAutoMoves;
        private string _autoForfeitLastMoveKey;

        // ── Unity ─────────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy() => UnwireSocketEvents();

        // ── Init ──────────────────────────────────────────────────────────────

        public void Init(GameAPIClient api, string localPlayerId)
        {
            _api = api;

            bool userChanged =
                !string.IsNullOrEmpty(localPlayerId) &&
                !string.IsNullOrEmpty(LocalPlayerId) &&
                LocalPlayerId != localPlayerId;

            if (userChanged)
            {
                // Debug.LogWarning(
                //     $"[GameSync] Auth user changed. " +
                //     $"oldLocalPlayerId={LocalPlayerId} newLocalPlayerId={localPlayerId}. " +
                //     $"Clearing stale game state."
                // );

                ActiveGameId = null;
                CurrentState = null;
                _reconnecting = false;

                PlayerPrefs.DeleteKey("activeGameId");
                PlayerPrefs.Save();
            }

            if (!string.IsNullOrEmpty(localPlayerId))
                LocalPlayerId = localPlayerId;

            // Debug.Log($"[GameSync] Init LocalPlayerId={LocalPlayerId}");

            WireSocketEvents();
        }

        public void ResetForAuthUser(string userId)
        {
            // Debug.Log($"[GameSync] ResetForAuthUser old={LocalPlayerId} new={userId}");

            if (!string.IsNullOrEmpty(ActiveGameId) && GameSocketClient.Instance != null)
                GameSocketClient.Instance.LeaveGame(ActiveGameId);

            ActiveGameId = null;
            CurrentState = null;
            _reconnecting = false;

            if (!string.IsNullOrEmpty(userId))
                LocalPlayerId = userId;

            PlayerPrefs.DeleteKey("activeGameId");
            PlayerPrefs.Save();
        }

        private void WireSocketEvents()
        {
            if (_socketEventsWired)
                UnwireSocketEvents();

            var s = GameSocketClient.Instance;
            if (s == null)
                return;

            s.OnMovePlayed += HandleMovePlayed;
            s.OnMoveInvalid += HandleMoveInvalid;
            s.OnGameEnd += HandleGameEnd;
            s.OnPlayerDisconnected += HandlePlayerDisconnected;
            s.OnPlayerReconnected += HandlePlayerReconnected;

            s.OnStartSnapshot += HandleStartSnapshot;
            s.OnTossResult += HandleTossResult;
            s.OnDealStart += HandleDealStart;
            s.OnStateSync += HandleStateSync;
            s.OnGameStateUpdated += HandleGameStateUpdated;
            s.OnNewRound += HandleNewRound;

            _socketEventsWired = true;
        }
        public event Action<GameState> OnStartSnapshot;
        public event Action<GameState> OnTossResult;

        public event Action<GameState> OnDealStart;
        public event Action<GameState> OnStateSync;
        private void HandleStartSnapshot(GameState state)
        {
            if (!IsForActiveGame(state, "start_snapshot"))
                return;

            // Debug.Log("[GameSync] game:start_snapshot received");
            CurrentState = state;
            OnStartSnapshot?.Invoke(state);
        }

        private void HandleTossResult(GameState state)
        {
            if (!IsForActiveGame(state, "toss_result"))
                return;

            // Debug.Log("[GameSync] game:toss_result received");
            CurrentState = state;

            // Buffer the toss so the bridge can replay it even if this live event
            // fired before the Gameplay scene finished subscribing. Keep the decisive
            // toss; a tie is superseded by the re-toss the server sends next.
            if (state?.toss != null && !state.toss.isTie)
                LastTossResult = state;

            OnTossResult?.Invoke(state);
        }

        private void HandleDealStart(GameState state)
        {
            if (state == null)
            {
                // Debug.LogWarning("[GameSync] game:deal_start ignored — state null");
                return;
            }

            if (!IsForActiveGame(state, "deal_start"))
                return;

            // Debug.Log("[GameSync] game:deal_start received");

            CurrentState = state;
            OnDealStart?.Invoke(state);
        }

        private void HandleStateSync(GameState state)
        {
            if (!IsForActiveGame(state, "state_sync"))
                return;

            // Debug.Log("[GameSync] game:state_sync received");
            CurrentState = state;

            OnStateSync?.Invoke(state);
            ApplyState(state);
        }
        private void UnwireSocketEvents()
        {
            var s = GameSocketClient.Instance;

            if (s == null)
            {
                _socketEventsWired = false;
                return;
            }

            s.OnMovePlayed -= HandleMovePlayed;
            s.OnMoveInvalid -= HandleMoveInvalid;
            s.OnGameEnd -= HandleGameEnd;
            s.OnPlayerDisconnected -= HandlePlayerDisconnected;
            s.OnPlayerReconnected -= HandlePlayerReconnected;

            // IMPORTANT: these must be -=, not +=
            s.OnStartSnapshot -= HandleStartSnapshot;
            s.OnTossResult -= HandleTossResult;
            s.OnDealStart -= HandleDealStart;
            s.OnStateSync -= HandleStateSync;
            s.OnGameStateUpdated -= HandleGameStateUpdated;
            s.OnNewRound -= HandleNewRound;

            _socketEventsWired = false;
        }
        private void HandleGameStateUpdated(GameState state)
        {
            if (state == null)
            {
                // Debug.LogWarning("[GameSync] game:state_updated ignored — state null");
                return;
            }

            if (!IsForActiveGame(state, "state_updated"))
                return;

            // Debug.Log(
            //     $"[GameSync] game:state_updated applied — " +
            //     $"currentPlayer={state.currentPlayerId} phase={state.turnPhase} " +
            //     $"stock={state.StockCount} discard={state.DiscardCount} " +
            //     $"myHand={state.localHand?.Length ?? 0}"
            // );

            ApplyState(state);
        }

        private void HandleNewRound(GameState state)
        {
            if (state == null)
                return;

            if (!IsForActiveGame(state, "new_round"))
                return;

            Debug.Log(
                $"[GameSync] game:new_round applied — round={state.currentRound} " +
                $"currentPlayer={state.currentPlayerId}"
            );

            // Tell subscribers FIRST so they can clear round-end / match-end flags
            // before the fresh-round state is applied (otherwise the apply path
            // could be treated as a finished game and show the scoreboard).
            OnNewRound?.Invoke(state);

            // Then apply the fresh round exactly like any other state push.
            ApplyState(state);
        }
        // ── Game lifecycle ────────────────────────────────────────────────────

        public void StartGame(string gameId)
        {
            if (string.IsNullOrEmpty(gameId))
            {
                // Debug.LogError("[GameSync] StartGame failed — gameId empty");
                return;
            }

            if (ActiveGameId == gameId)
            {
                // Debug.Log($"[GameSync] StartGame ignored — already active gameId={gameId}");
                return;
            }

            // Debug.Log($"[GameSync] Switching active game: old={ActiveGameId} new={gameId}");

            ActiveGameId = gameId;
            CurrentState = null;
            LastTossResult = null;
            _reconnecting = false;
            _stateVersion = 0;
            ResetInactiveOpponentForfeit();
            PlayerPrefs.SetString("activeGameId", gameId);
            PlayerPrefs.Save();

            if (GameSocketClient.Instance != null)
                GameSocketClient.Instance.JoinGame(gameId);

            // Debug.Log($"[GameSync] Game started: {gameId}");
        }

        public void ClearGame()
        {
            // Debug.Log($"[GameSync] ClearGame old={ActiveGameId}");

            // Abandon timers are scoped to a game — drop them all here so an
            // in-flight timer can't fire OnPeerAbandoned after we've already
            // left the game (which would re-trigger the auto-leave UI).
            CancelAllAbandonTimers();

            ActiveGameId = null;
            CurrentState = null;
            _reconnecting = false;
            _consecutiveNotFound = 0;
            ResetInactiveOpponentForfeit();

            PlayerPrefs.DeleteKey("activeGameId");
            PlayerPrefs.Save();
        }
        private string GetStateGameId(GameState state)
        {
            if (state == null)
                return null;

            if (!string.IsNullOrEmpty(state.gameId))
                return state.gameId;

            if (!string.IsNullOrEmpty(state.id))
                return state.id;

            return null;
        }

        private bool IsForActiveGame(GameState state, string source)
        {
            string stateGameId = GetStateGameId(state);

            if (string.IsNullOrEmpty(ActiveGameId))
            {
                // Debug.LogWarning($"[GameSync] Ignoring {source} — no ActiveGameId. stateGameId={stateGameId}");
                return false;
            }

            if (string.IsNullOrEmpty(stateGameId))
            {
                // Debug.LogWarning($"[GameSync] {source} has no state gameId. Allowing only because ActiveGameId={ActiveGameId}");
                return true;
            }

            if (stateGameId != ActiveGameId)
            {
                // Debug.LogWarning(
                //     $"[GameSync] Ignoring stale {source}. " +
                //     $"stateGameId={stateGameId} ActiveGameId={ActiveGameId}"
                // );
                return false;
            }

            return true;
        }

        // ── App lifecycle ─────────────────────────────────────────────────────

        private float _lastResumeRefetchTime = -10f;

        // Consecutive GET-state 404s; used to confirm a game is really gone
        // before evicting (see FetchStateAsync).
        private int _consecutiveNotFound = 0;

        private void OnApplicationPause(bool paused)
        {
            if (!paused && !string.IsNullOrEmpty(ActiveGameId))
                TriggerResumeRefetch("pause→resume");
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && !string.IsNullOrEmpty(ActiveGameId))
                TriggerResumeRefetch("focus→gained");
        }

        // OnApplicationPause(false) and OnApplicationFocus(true) typically both
        // fire on resume. Without a debounce, two ReconnectAsync calls race,
        // and the first can early-out via `_reconnecting` so the second never
        // refreshes state. Debounce so resume always produces exactly one
        // authoritative fetch.
        private Coroutine _resumeRefetchCo;

        private void TriggerResumeRefetch(string source)
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastResumeRefetchTime < 0.5f)
            {
                // Debug.Log($"[GameSync] Skipping resume refetch ({source}) — already triggered.");
                return;
            }
            _lastResumeRefetchTime = now;

            if (_resumeRefetchCo != null)
                StopCoroutine(_resumeRefetchCo);

            _resumeRefetchCo = StartCoroutine(ResumeRefetchRoutine());
        }

        // On resume from background we must re-validate the game with the server.
        // FetchStateAsync requires TWO consecutive 404s before it evicts (so a
        // brief not-found right after game creation doesn't wrongly drop a player).
        // A single resume fetch therefore would NOT catch a game that ended /was
        // abandoned while we were backgrounded — leaving the match "still running"
        // on this device. So if the first fetch sees a not-found, do a confirming
        // second fetch to reach the threshold and evict + show the end screen.
        private System.Collections.IEnumerator ResumeRefetchRoutine()
        {
            var first = ReconnectAsync();
            yield return new WaitUntil(() => first.IsCompleted);

            if (!string.IsNullOrEmpty(ActiveGameId) && _consecutiveNotFound > 0)
            {
                yield return new WaitForSecondsRealtime(0.6f);

                if (!string.IsNullOrEmpty(ActiveGameId))
                {
                    var second = FetchStateAsync();
                    yield return new WaitUntil(() => second.IsCompleted);
                }
            }
        }

        public async Task ReconnectAsync()
        {
            if (_reconnecting) return;
            _reconnecting = true;
            try
            {
                // Debug.Log("[GameSync] Reconnecting...");
                await FetchStateAsync();
                OnReconnected?.Invoke();
                // Debug.Log("[GameSync] Reconnected successfully");
            }
            finally
            {
                _reconnecting = false;
            }
        }

        // ── State fetch (REST) ────────────────────────────────────────────────

        public async Task FetchStateAsync()
        {
            if (string.IsNullOrEmpty(ActiveGameId)) return;

            var result = await _api.GetGameStateAsync(ActiveGameId);
            if (!result.IsSuccess)
            {
                // A 404 means the game no longer exists on the server — it ended
                // (or was torn down because the opponent's client abandoned it)
                // while THIS device was backgrounded and missed the game:end
                // socket event. Treat it as a finished match and evict, so the
                // client doesn't keep showing a game that's already over
                // elsewhere. (Transient network errors return other codes / 0
                // and are ignored as before.)
                //
                // Require TWO consecutive 404s so a brief not-found blip right
                // after the game is created (server still warming up) doesn't
                // wrongly evict a player who legitimately just launched.
                if (result.StatusCode == 404 && !string.IsNullOrEmpty(ActiveGameId))
                {
                    _consecutiveNotFound++;

                    if (_consecutiveNotFound >= 2)
                    {
                        string goneGameId = ActiveGameId;
                        Debug.LogWarning(
                            $"[GameSync] Active game {goneGameId} not found (404 x{_consecutiveNotFound}) — treating as ended.");

                        OnGameEnded?.Invoke(new GameEndEvent
                        {
                            gameId = goneGameId,
                            reason = "player_abandoned"
                        });

                        ClearGame();
                    }
                }

                // Debug.LogWarning($"[GameSync] FetchState failed: {result.ErrorMessage}");
                return;
            }

            _consecutiveNotFound = 0;

            // Use ServerStateParser to handle the actual server response format
            string uid = Auth.AuthManager.Instance?.CurrentUser?.id ?? LocalPlayerId;
            GameState state = null;
            if (!string.IsNullOrEmpty(result.RawJson))
            {
                try { state = Game.Util.ServerStateParser.Parse(result.RawJson, uid); }
                catch (Exception ex) { Debug.LogWarning($"[GameSync] ServerStateParser failed: {ex.Message}"); }
            }
            state ??= result.Data;

            ApplyState(state);
        }

        // ── Socket move emits (spec: moves go via WebSocket) ──────────────────

        /// <summary>Draw from stock pile (source="STOCK") or discard pile (source="DISCARD").</summary>
        public bool DrawFromStock()
        {
            if (!EnsureActiveGameMatchesMode())
            {
                // Debug.LogWarning("[GameSync] DrawFromStock failed — no valid active game");
                return false;
            }

            // Debug.Log(
            //     $"[GameSync] Socket draw STOCK gameId={ActiveGameId} " +
            //     $"modeGameId={GameModeManager.ActiveGameId}"
            // );

            return GameSocketClient.Instance?.EmitDraw(ActiveGameId, "STOCK") ?? false;
        }

        public bool DrawFromDiscard()
        {
            if (!EnsureActiveGameMatchesMode())
            {
                // Debug.LogWarning("[GameSync] DrawFromDiscard failed — no valid active game");
                return false;
            }

            // Debug.Log(
            //     $"[GameSync] Socket draw DISCARD gameId={ActiveGameId} " +
            //     $"modeGameId={GameModeManager.ActiveGameId}"
            // );

            return GameSocketClient.Instance?.EmitDraw(ActiveGameId, "DISCARD") ?? false;
        }

        public bool DiscardCard(string cardId)
        {
            if (!EnsureActiveGameMatchesMode() || string.IsNullOrEmpty(cardId))
                return false;

            return GameSocketClient.Instance?.EmitDiscard(ActiveGameId, cardId) ?? false;
        }

        public bool PlayMeld(string[] cardIds)
        {
            if (!EnsureActiveGameMatchesMode() || cardIds == null || cardIds.Length == 0)
                return false;

            return GameSocketClient.Instance?.EmitMeld(ActiveGameId, cardIds) ?? false;
        }

        // ── Socket event handlers ─────────────────────────────────────────────

        /// <summary>A move was successfully executed — refresh state from server.</summary>
        private void HandleMovePlayed(MovePlayed ev)
        {
            // Debug.Log($"[GameSync] game:move_played type={ev.moveType} nextTurn={ev.nextTurnPlayerId}");
            int observedStateVersion = _stateVersion;
            OnMovePlayed?.Invoke(ev);

            // Normal path: backend immediately pushes game:state_updated.
            // Safety path: if that push is missed/delayed, fetch the state so
            // the local player never stays locked and forced to tap 2-3 times.
            StartCoroutine(FetchStateIfMoveDidNotProduceState(observedStateVersion));
        }
        private IEnumerator FetchStateIfMoveDidNotProduceState(int observedStateVersion)
        {
            yield return new WaitForSecondsRealtime(0.35f);

            if (!string.IsNullOrEmpty(ActiveGameId) && _stateVersion == observedStateVersion)
                _ = FetchStateAsync();
        }
        private void HandleMoveInvalid(MoveInvalid ev)
        {
            // Debug.LogWarning($"[GameSync] game:move_invalid gameId={ev.gameId} reason={ev.reason}");

            OnMoveInvalid?.Invoke(ev);
            OnError?.Invoke(ev.reason);

            _ = FetchStateAsync();
        }

        private void HandleGameEnd(GameEndEvent ev)
        {
            Debug.Log(
               $"[GameSync] game:end gameId={ev?.gameId} winnerTeam={ev?.winnerTeam ?? -1} " +
               $"reason={(ev == null || string.IsNullOrEmpty(ev.reason) ? "(empty)" : ev.reason)}"
           );

            NotifyGameEndedOnce(ev);
            ClearGame();
        }
        private void NotifyGameEndedOnce(GameEndEvent ev)
        {
            if (ev == null)
                ev = new GameEndEvent();

            string id = !string.IsNullOrEmpty(ev.gameId) ? ev.gameId : ActiveGameId;
            string key = $"{id}|{ev.reason}|{ev.winnerTeam}";

            if (!string.IsNullOrEmpty(key) && key == _lastGameEndNotificationKey)
                return;

            _lastGameEndNotificationKey = key;

            OnGameEnded?.Invoke(ev);

            // Map to existing game-over string for backwards compatibility.
            OnGameOver?.Invoke($"Team {ev.winnerTeam} wins");
        }
        private void HandlePlayerDisconnected(PlayerDisconnected ev)
        {
            // Debug.Log($"[GameSync] game:player_disconnected playerId={ev.playerId} window={ev.reconnectWindowSeconds}s");
            OnPlayerConnectionChanged?.Invoke(new PlayerConnectionEvent
            {
                playerId = ev.playerId,
                connected = false,
                aiTakeover = false
            });

            // Re-fetch authoritative state so the staying client never holds
            // stale turn info while a peer is offline (server may auto-skip,
            // auto-play, or pause the round during this window).
            if (!string.IsNullOrEmpty(ActiveGameId))
                _ = FetchStateAsync();

            // Don't start the abandon timer for the LOCAL player — if it's our
            // own socket that briefly dropped, the OS/network may have woken
            // us back up and we'd be killing our own game.
            if (!string.IsNullOrEmpty(ev.playerId) &&
                ev.playerId != LocalPlayerId &&
                !string.IsNullOrEmpty(ActiveGameId))
            {
                StartAbandonTimer(ev.playerId, ev.reconnectWindowSeconds);
            }
        }

        private void HandlePlayerReconnected(PlayerReconnected ev)
        {
            // Debug.Log($"[GameSync] game:player_reconnected playerId={ev.playerId}");

            // Cancel any in-flight abandon timer for this peer — they made it
            // back before the window expired.
            CancelAbandonTimer(ev.playerId);

            OnPlayerConnectionChanged?.Invoke(new PlayerConnectionEvent
            {
                playerId = ev.playerId,
                connected = true,
                aiTakeover = false
            });

            // The staying client must re-sync after a peer rejoins — otherwise
            // its CurrentPlayerId / turnPhase can stay stuck on whatever it had
            // before the peer dropped, which silently blocks legal actions like
            // "take discard pile".
            if (!string.IsNullOrEmpty(ActiveGameId))
                _ = FetchStateAsync();
        }

        // ── Abandon timers ────────────────────────────────────────────────────

        private void StartAbandonTimer(string playerId, int reconnectWindowSeconds)
        {
            if (string.IsNullOrEmpty(playerId))
                return;

            // Replace any existing timer for the same peer (e.g. a second
            // disconnect event while one is already ticking — server hiccup).
            CancelAbandonTimer(playerId);

            _disconnectGrace[playerId] = new PeerDisconnectGrace
            {
                PlayerId = playerId,
                LastTurnKey = BuildTurnKey(CurrentState),
                TurnAdvances = 0
            };
        }

        private void CancelAbandonTimer(string playerId)
        {
            if (string.IsNullOrEmpty(playerId))
                return;

            _disconnectGrace.Remove(playerId);
        }

        private void CancelAllAbandonTimers()
        {
            _disconnectGrace.Clear();
        }

        private IEnumerator AbandonTimerCoroutine(string playerId, float wait)
        {
            yield return new WaitForSecondsRealtime(wait);

            // After the wait, if the timer is still registered for this peer
            // (i.e. HandlePlayerReconnected didn't cancel it) AND we're still
            // in the same active game, treat them as permanently gone.
            if (_abandonTimers.ContainsKey(playerId) &&
                !string.IsNullOrEmpty(ActiveGameId))
            {
                _abandonTimers.Remove(playerId);
                // Debug.LogWarning(
                //     $"[GameSync] Peer {playerId} did not reconnect — firing OnPeerAbandoned."
                // );
                OnPeerAbandoned?.Invoke(playerId);
            }
        }

        // ── State apply ───────────────────────────────────────────────────────

        private void UpdateDisconnectGraceFromState(GameState state)
        {
            if (state == null || _disconnectGrace.Count == 0)
                return;

            string turnKey = BuildTurnKey(state);
            if (string.IsNullOrEmpty(turnKey))
                return;

            int maxTurns = Mathf.Max(1, _peerInactiveForfeitAfterTurnAdvances);
            var forfeited = new List<string>();

            foreach (var kv in _disconnectGrace)
            {
                var grace = kv.Value;
                if (grace == null)
                    continue;

                if (string.IsNullOrEmpty(grace.LastTurnKey))
                {
                    grace.LastTurnKey = turnKey;
                    continue;
                }

                if (grace.LastTurnKey == turnKey)
                    continue;

                grace.LastTurnKey = turnKey;
                grace.TurnAdvances++;

                if (grace.TurnAdvances >= maxTurns)
                    forfeited.Add(kv.Key);
            }

            foreach (string playerId in forfeited)
            {
                _disconnectGrace.Remove(playerId);
                OnPeerAbandoned?.Invoke(playerId);
            }
        }

        private static string BuildTurnKey(GameState state)
        {
            if (state == null)
                return string.Empty;

            return $"{state.currentRound}:{state.currentTurnIndex}:{state.currentPlayerId}";
        }

        // ── Inactive-opponent forfeit ─────────────────────────────────────────
        // Ends the match when the server keeps auto-playing an opponent who isn't
        // acting. This does NOT need a socket-disconnect event (the existing
        // _disconnectGrace path covers that) — it triggers purely from the auto-play
        // flag on the broadcast moves, so an idle-but-connected opponent no longer
        // makes the game run forever.

        private void ResetInactiveOpponentForfeit()
        {
            _autoForfeitPeerId = null;
            _autoForfeitAutoMoves = 0;
            _autoForfeitLastMoveKey = null;
        }

        private void UpdateInactiveOpponentForfeit(GameState state)
        {
            if (state == null)
                return;

            var lm = state.lastMove;
            if (lm == null)
                return;

            // Count each distinct move once — a socket push and the REST safety
            // fetch can both deliver the same move.
            string moveKey = BuildAutoForfeitMoveKey(state, lm);
            if (!string.IsNullOrEmpty(moveKey) && moveKey == _autoForfeitLastMoveKey)
                return;
            _autoForfeitLastMoveKey = moveKey;

            string actorId = ResolveLastMoveActorId(state, lm);

            // Unknown actor, or OUR OWN move — neither tells us about an opponent's
            // inactivity, so leave the streak untouched.
            if (string.IsNullOrEmpty(actorId) || actorId == LocalPlayerId)
                return;

            if (IsAutoLastMove(lm))
            {
                if (_autoForfeitPeerId != actorId)
                {
                    _autoForfeitPeerId = actorId;
                    _autoForfeitAutoMoves = 0;
                }

                _autoForfeitAutoMoves++;

                int threshold = Mathf.Max(1, _peerInactiveForfeitAfterTurnAdvances);

                Debug.Log($"[GameSync] Opponent {actorId} auto-played {_autoForfeitAutoMoves}/{threshold} moves.");

                if (_autoForfeitAutoMoves >= threshold)
                {
                    string forfeited = _autoForfeitPeerId;
                    ResetInactiveOpponentForfeit();

                    Debug.LogWarning(
                        $"[GameSync] Opponent {forfeited} auto-played {threshold} moves " +
                        "(inactive) — ending the game in the active player's favor.");

                    OnPeerAbandoned?.Invoke(forfeited);
                }
            }
            else if (_autoForfeitPeerId == actorId)
            {
                // The opponent made a real move — they're active again. Reset.
                _autoForfeitPeerId = null;
                _autoForfeitAutoMoves = 0;
            }
        }

        // A move the server auto-played on the actor's behalf (turn-timeout / AI),
        // via the explicit flag or a TIMEOUT_/AUTO_ move type.
        private static bool IsAutoLastMove(LastMoveData lm)
        {
            if (lm == null)
                return false;

            if (lm.isAuto)
                return true;

            string raw = lm.type != null ? lm.type.Trim().ToUpperInvariant() : "";
            return raw.StartsWith("TIMEOUT") || raw.StartsWith("AUTO");
        }

        private string BuildAutoForfeitMoveKey(GameState state, LastMoveData lm)
        {
            if (lm == null)
                return null;

            return string.Join("|",
                GetStateGameId(state) ?? "",
                state.currentRound.ToString(),
                state.currentTurnIndex.ToString(),
                state.currentPlayerId ?? "",
                lm.type ?? "",
                lm.playerId ?? "",
                lm.cardId ?? "",
                lm.drawnCardId ?? "",
                lm.discardedCardId ?? "",
                lm.meldId ?? "");
        }

        // Who made the last move. Prefer the server-provided id; fall back (1v1
        // only) to the single non-local player when the turn has just passed back
        // to us — i.e. the move that produced this state ended the opponent's turn.
        private string ResolveLastMoveActorId(GameState state, LastMoveData lm)
        {
            if (lm != null && !string.IsNullOrEmpty(lm.playerId))
                return lm.playerId;

            if (state != null && state.players != null && state.players.Length == 2 &&
                !string.IsNullOrEmpty(LocalPlayerId) &&
                !string.IsNullOrEmpty(state.currentPlayerId) &&
                state.currentPlayerId == LocalPlayerId)
            {
                foreach (var p in state.players)
                {
                    string pid = p != null ? p.PlayerId : null;
                    if (!string.IsNullOrEmpty(pid) && pid != LocalPlayerId)
                        return pid;
                }
            }

            return null;
        }

        public void HandleServerStateUpdate(GameState newState) => ApplyState(newState);

        public void HandlePlayerConnection(PlayerConnectionEvent ev)
        {
            // Debug.Log($"[GameSync] Player {ev.username} connected={ev.connected}");
            OnPlayerConnectionChanged?.Invoke(ev);
        }

        private void ApplyState(GameState state)
        {
            if (state == null)
                return;

            if (!IsForActiveGame(state, "ApplyState"))
                return;

            CurrentState = state;
            _stateVersion++;
            // Debug.Log(
            //     $"[GameSync] State applied — gameId={GetStateGameId(state)} " +
            //     $"status={state.status} currentPlayer={state.CurrentPlayerId}"
            // );

            OnStateUpdated?.Invoke(state);
            UpdateDisconnectGraceFromState(state);
            UpdateInactiveOpponentForfeit(state);

            if (state.status == "FINISHED")
            {
                // Some backend paths send only a final game:state_updated / REST
                // FINISHED state and the peer can miss game:end. Still notify
                // MultiplayerBridge so it can route out instead of leaving the
                // board frozen with ActiveGameId already cleared.
                NotifyGameEndedOnce(new GameEndEvent
                {
                    gameId = GetStateGameId(state) ?? ActiveGameId,
                    reason = "player_abandoned"
                });
                ClearGame();
            }
        }
        private bool EnsureActiveGameMatchesMode()
        {
            string expectedGameId = GameModeManager.ActiveGameId;

            if (string.IsNullOrEmpty(expectedGameId))
            {
                // Debug.LogWarning("[GameSync] No GameModeManager.ActiveGameId");
                return !string.IsNullOrEmpty(ActiveGameId);
            }

            if (ActiveGameId != expectedGameId)
            {
                // Debug.LogWarning(
                //     $"[GameSync] ActiveGameId mismatch. " +
                //     $"GameSync={ActiveGameId} GameModeManager={expectedGameId}. Rebinding now."
                // );

                StartGame(expectedGameId);
            }

            return !string.IsNullOrEmpty(ActiveGameId);
        }

        // ── Legacy REST move wrappers (kept for compilation compat) ──────────
        // These are no longer used but kept to avoid breaking existing callers
        // that haven't been updated yet. They redirect to socket moves.

        public System.Threading.Tasks.Task<bool> DrawAsync(string source)
        {
            if (source?.ToUpper() == "DISCARD") DrawFromDiscard();
            else DrawFromStock();
            return System.Threading.Tasks.Task.FromResult(true);
        }

        public System.Threading.Tasks.Task<bool> DiscardAsync(string cardId)
        {
            DiscardCard(cardId);
            return System.Threading.Tasks.Task.FromResult(true);
        }
        // GameSyncManager.cs
        public void AddToMeld(string meldId, string[] cardIds)
        {
            if (!EnsureActiveGameMatchesMode())
                return;

            if (string.IsNullOrEmpty(meldId))
            {
                // Debug.LogWarning("[GameSync] AddToMeld failed — meldId empty");
                return;
            }

            if (cardIds == null || cardIds.Length == 0)
            {
                // Debug.LogWarning("[GameSync] AddToMeld failed — no cards");
                return;
            }

            // Debug.Log(
            //     $"[GameSync] Socket AddToMeld gameId={ActiveGameId} " +
            //     $"meldId={meldId} cards=[{string.Join(",", cardIds)}]"
            // );

            GameSocketClient.Instance?.EmitAddToMeld(ActiveGameId, meldId, cardIds);
        }

        public System.Threading.Tasks.Task<bool> AddToMeldAsync(string meldId, string[] cardIds)
        {
            AddToMeld(meldId, cardIds);
            return System.Threading.Tasks.Task.FromResult(true);
        }
        public System.Threading.Tasks.Task<bool> PlayMeldAsync(string[] cardIds, string meldType)
        {
            PlayMeld(cardIds);
            return System.Threading.Tasks.Task.FromResult(true);
        }



        public System.Threading.Tasks.Task<bool> PickupPotAsync()
        {
            // Pot pickup is implicit — server handles when hand empties
            return System.Threading.Tasks.Task.FromResult(true);
        }
        public void SetLocalPlayerId(string userId)
        {
            if (string.IsNullOrEmpty(userId)) return;

            LocalPlayerId = userId;
            // Debug.Log($"[GameSync] LocalPlayerId set from socket/auth = {LocalPlayerId}");
        }

    }
}
