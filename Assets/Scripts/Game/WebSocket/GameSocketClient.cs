using System;
using System.Collections;
using System.Threading.Tasks;
using Auth;
using Game.Managers;
using Game.Models;
using SocketIOClient;
using UnityEngine;

namespace Game.WebSocket
{
    /// <summary>
    /// All socket communication per the backend WebSocket spec.
    ///
    /// CLIENT → SERVER emits:
    ///   ping, room:subscribe, room:unsubscribe, room:join, room:leave,
    ///   game:join, game:reconnect,
    ///   game:move:draw, game:move:discard, game:move:meld
    ///
    /// SERVER → CLIENT events:
    ///   connect_ack, pong, error, exception,
    ///   room:joined_ack, room:list_update, room:player_joined, room:player_left, room:update,
    ///   game:state_sync, game:move_played, game:move_invalid, game:end,
    ///   game:player_disconnected, game:player_reconnected
    /// </summary>
    public class GameSocketClient : MonoBehaviour
    {
        public static GameSocketClient Instance { get; private set; }

        [Header("Connection")]
        [SerializeField] private string serverUrl = "http://34.204.168.150:3000";
        [SerializeField] private bool bypassSsl = false;
        [SerializeField] private bool autoReconnect = true;

        public bool IsConnected => _socket?.Connected ?? false;

        // ── Events ────────────────────────────────────────────────────────────
        public event Action OnConnected;
        public event Action<string> OnDisconnected;
        public event Action<string> OnError;
        public event Action<Game.Models.GameState> OnStartSnapshot;
        public event Action<Game.Models.GameState> OnTossResult;
        public event Action<Game.Models.GameState> OnDealStart;
        public event Action<Game.Models.GameState> OnStateSync;
        // Game move results — MultiplayerBridge subscribes to these
        public event Action<MovePlayed> OnMovePlayed;
        public event Action<MoveInvalid> OnMoveInvalid;
        public event Action<GameEndEvent> OnGameEnd;
        public event Action<PlayerDisconnected> OnPlayerDisconnected;
        public event Action<PlayerReconnected> OnPlayerReconnected;
        public string ConnectedUserId { get; private set; }
        private SocketIOUnity _socket;
        // The auth user id that _socket is currently being connected FOR. Set
        // at the moment we instantiate the SocketIOUnity, BEFORE we get
        // connect_ack back (ConnectedUserId stays empty until then). This lets
        // duplicate Connect() calls that fire while the handshake is still in
        // flight recognise the in-progress attempt as theirs and skip rather
        // than killing the half-built socket and racing the server.
        private string _connectingForUserId;
        private Coroutine _pingCoroutine;
        private float _lastReconnectKickTime;
        private int _reconnectKickAttempt;
        private static readonly float[] ReconnectKickBackoffSteps = { 2f, 4f, 8f, 16f, 30f };

        // ── Pending-move recovery ─────────────────────────────────────────────
        // A move (draw / discard / meld) emitted while the socket is momentarily
        // down — common on a slow or flaky connection — would otherwise be
        // silently dropped, forcing the player to notice and re-tap. Instead we
        // park the move here and auto-flush it the instant the socket is back.
        // The backend is authoritative, so a flushed move that is stale (the turn
        // already moved on) or duplicated (the player also re-tapped) is simply
        // answered with game:move_invalid and the client re-syncs — it can never
        // cause a desync.
        private struct PendingMove
        {
            public string Evt;
            public object Payload;
            public float QueuedAt;
        }

        private System.Collections.Generic.List<PendingMove> _pendingMoves =
            new System.Collections.Generic.List<PendingMove>();

        // Drop a parked move that never got a chance to send within this window —
        // by then the turn has almost certainly moved on, so flushing it would
        // only generate a useless move_invalid round-trip.
        private const float PendingMoveMaxAgeSeconds = 8f;

        // Emit a move now if connected, otherwise park it for auto-flush on
        // reconnect. Returns true only when the move actually went out on the
        // wire (preserves the existing "emitted?" contract callers rely on).
        private bool EmitMoveOrQueue(string evt, object payload)
        {
            if (!IsConnected)
            {
                QueuePendingMove(evt, payload);
                KickReconnect();
                return false;
            }

            // A fresh successful send supersedes any parked copy of the same move
            // so we don't double-send it when the pending queue later flushes.
            _pendingMoves.RemoveAll(m => m.Evt == evt);
            _socket.Emit(evt, payload);
            return true;
        }

        private void QueuePendingMove(string evt, object payload)
        {
            // Only the most recent move of a given type matters (you can't draw
            // twice in one turn), so collapse any older copy of the same event.
            _pendingMoves.RemoveAll(m => m.Evt == evt);
            _pendingMoves.Add(new PendingMove
            {
                Evt = evt,
                Payload = payload,
                QueuedAt = Time.unscaledTime
            });
        }

        private void FlushPendingMoves()
        {
            if (_pendingMoves.Count == 0 || !IsConnected || _socket == null)
                return;

            float now = Time.unscaledTime;
            var moves = _pendingMoves.ToArray();
            _pendingMoves.Clear();

            foreach (var m in moves)
            {
                if (now - m.QueuedAt > PendingMoveMaxAgeSeconds)
                    continue; // too stale — the turn has likely moved on

                try { _socket.Emit(m.Evt, m.Payload); }
                catch { /* socket may have dropped again mid-flush */ }
            }
        }

        private IEnumerator FlushPendingMovesSoon()
        {
            // Give game:reconnect / room rejoin a moment to land server-side so a
            // flushed move isn't processed before the server has re-attached this
            // socket to the game room.
            yield return new WaitForSecondsRealtime(0.75f);
            FlushPendingMoves();
        }

        // Force a fresh socket if the current one is missing or disconnected.
        // Throttled so rapid retries don't thrash the connection. Public so the
        // bridge's connection monitor can keep retrying during a match even after
        // the SocketIO client's built-in auto-reconnect attempts are exhausted.
        public void KickReconnect()
        {
            float now = Time.unscaledTime;
            float cooldown = ReconnectKickBackoffSteps[Mathf.Clamp(_reconnectKickAttempt, 0, ReconnectKickBackoffSteps.Length - 1)];
            if (now - _lastReconnectKickTime < cooldown)
                return;

            _lastReconnectKickTime = now;
            _reconnectKickAttempt++;
            // Debug.Log("[GameSocket] KickReconnect — forcing socket rebuild");
            Connect();
        }
        public event System.Action OnRoomListUpdated;
        public event System.Action<Game.Models.GameState> OnGameStateUpdated;

        // Fired when the server starts the NEXT round of a multi-round (target
        // score) match. Carries the full fresh-round state. The match is NOT over
        // — clients apply the new round and keep playing (no scoreboard).
        public event System.Action<Game.Models.GameState> OnNewRound;
        // ── Unity ─────────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start() => StartCoroutine(ConnectWhenReady());

        private IEnumerator ConnectWhenReady()
        {
            yield return new UnityEngine.WaitUntil(() =>
                AuthManager.Instance != null &&
                !string.IsNullOrEmpty(AuthManager.Instance.GetUsableAccessToken()));
            // Debug.Log("[GameSocket] Token ready — connecting");
            Connect();
        }
        // GameSocketClient.cs
        public bool EmitAddToMeld(string gameId, string meldId, string[] cardIds)
        {
            // Debug.Log(
            //     $"[GameSocket] Emit game:move:add-to-meld " +
            //     $"gameId={gameId} meldId={meldId} cards=[{string.Join(",", cardIds ?? Array.Empty<string>())}]"
            // );

            // Note: add-to-meld is keyed by meldId, so two different melds can be
            // legitimately pending at once. QueuePendingMove collapses by event
            // name only, so a second add-to-meld for a different meld while
            // offline would overwrite the first. That's an acceptable edge — the
            // far more common case is a single move dropped by a brief blip — and
            // the server re-sync keeps everything consistent regardless.
            return EmitMoveOrQueue("game:move:add-to-meld", new
            {
                gameId,
                meldId,
                cardIds
            });
        }
        private void OnDestroy() => DestroySocket();

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                return;

            // Mobile resume: the socket object can still exist while its
            // connection is dead, so checking only _socket == null leaves the
            // game stuck in a reconnect-looking state. Always ask Connect() to
            // reconcile; it already no-ops when the live socket is valid.
            if (!string.IsNullOrEmpty(AuthManager.Instance?.GetUsableAccessToken()))
            {
                Connect();
                RejoinActiveGame();
                _ = GameSyncManager.Instance?.ReconnectAsync();
                StartCoroutine(FlushPendingMovesSoon());
            }
        }

        // ── Connect ───────────────────────────────────────────────────────────
        public void LeaveRoom(string roomId)
        {
            if (string.IsNullOrEmpty(roomId))
                return;

            // Debug.Log($"[GameSocket] Emit room:leave roomId={roomId}");

            if (_socket != null && _socket.Connected)
                _socket.EmitAsync("room:leave", new { roomId });
        }

        public void LeaveGame(string gameId)
        {
            if (string.IsNullOrEmpty(gameId))
                return;

            // Diagnostic: every game:leave emit is logged with a stack trace so
            // we can see WHO triggered an unexpected resignation. The server
            // treats game:leave as a resign and broadcasts game:end (reason
            // "resigned"), so a stray emit looks like the player quit.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log(
                $"[GameSocket] Emit game:leave (LeaveGame) gameId={gameId}\n" +
                $"caller:\n{System.Environment.StackTrace}"
            );
#endif

            if (_socket != null && _socket.Connected)
                _socket.EmitAsync("game:leave", new { gameId });
        }
        public void LeaveGameSyncAndKeepSocket(string gameId)
        {
            if (string.IsNullOrEmpty(gameId))
                return;

            try
            {
                if (_socket != null && _socket.Connected)
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log(
                        $"[GameSocket] Sync emit game:leave (KeepSocket) gameId={gameId}\n" +
                        $"caller:\n{System.Environment.StackTrace}"
                    );
#endif

                    var emit = _socket.EmitAsync("game:leave", new { gameId });

                    // Fire-and-forget: the caller (MultiplayerBridge) no longer changes
                    // scenes right after this call, so nothing downstream depends on the
                    // emit having flushed. Don't block the main thread waiting for it.
                    emit?.ContinueWith(_ => { }, TaskContinuationOptions.ExecuteSynchronously);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[GameSocket] LeaveGameSyncAndKeepSocket failed: {ex.Message}");
            }
        }
        // Called from MultiplayerBridge.OnApplicationQuit. Synchronously flush
        // a game:leave to the server AND tear down the socket so the server
        // sees a graceful disconnect immediately, rather than waiting on the
        // ~30s TCP keepalive timeout to discover the peer is gone. Without
        // this, the remaining player can sit on a frozen board for half a
        // minute after the other side closes the editor / app.
        //
        // We intentionally block here (Task.Wait) — OnApplicationQuit is a
        // one-shot teardown moment, blocking for a few hundred ms is fine
        // and gives the network layer time to actually send the bytes
        // before the process exits.
        public void LeaveGameSyncAndDisconnect(string gameId)
        {
            try
            {
                if (_socket != null && _socket.Connected && !string.IsNullOrEmpty(gameId))
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    Debug.Log(
                        $"[GameSocket] Sync emit game:leave (Disconnect) gameId={gameId}\n" +
                        $"caller:\n{System.Environment.StackTrace}"
                    );
#endif

                    var emit = _socket.EmitAsync("game:leave", new { gameId });
                    if (emit != null)
                    {
                        try { emit.Wait(300); } catch { /* timeout / disposed */ }
                    }
                }
            }
            catch { /* socket may already be torn down */ }

            try
            {
                if (_socket != null)
                {
                    StopPing();
                    _socket.Disconnect();
                }
            }
            catch { /* best-effort */ }
        }
        public void Connect()
        {
            string token = AuthManager.Instance?.GetUsableAccessToken();
            string authUserId = AuthManager.Instance?.CurrentUser?.id;

            if (string.IsNullOrEmpty(token))
            {
                // Debug.LogWarning("[GameSocket] Connect blocked — token is empty.");
                return;
            }

            if (_socket != null && IsConnected && ConnectedUserId == authUserId)
            {
                // Debug.Log($"[GameSocket] Already connected for auth user {authUserId}");
                return;
            }

            // CRITICAL: If a socket is already mid-handshake for THIS same auth
            // user (we just haven't received connect_ack yet, so ConnectedUserId
            // is empty), do NOT kill it and re-create. The previous version of
            // this method would, which produced two near-simultaneous sockets
            // for the same account — the server then sent `session:kicked`
            // ("Logged in on another device") to whichever one it considered
            // the older session, even though both connections came from this
            // same client. See GameNetworkManager.InitializeOrRefreshNetwork
            // which calls both ReconnectForCurrentAuth() and Connect() in
            // sequence; the second call used to clobber the first.
            if (_socket != null &&
                !string.IsNullOrEmpty(_connectingForUserId) &&
                _connectingForUserId == authUserId)
            {
                // Debug.Log(
                //     $"[GameSocket] Connect skipped — already connecting for " +
                //     $"auth user {authUserId} (socket is mid-handshake)."
                // );
                return;
            }

            if (_socket != null)
            {
                // Debug.LogWarning(
                //     $"[GameSocket] Existing socket does not match current auth. " +
                //     $"connectedUser={ConnectedUserId} authUser={authUserId} " +
                //     $"connectingFor={_connectingForUserId}. Recreating socket."
                // );

                StopPing();

                try { _socket.Disconnect(); }
                catch { }

                _socket = null;
                ConnectedUserId = null;
                _connectingForUserId = null;
            }


            var options = new SocketIOOptions
            {
                Transport = SocketIOClient.Transport.TransportProtocol.WebSocket,
                AutoUpgrade = false,
                Reconnection = autoReconnect,
                ReconnectionAttempts = 10,
                ReconnectionDelay = 2000,
                Auth = new System.Collections.Generic.Dictionary<string, string>
                {
                    { "token",         token },
                    { "authorization", $"Bearer {token}" }
                },
                ExtraHeaders = new System.Collections.Generic.Dictionary<string, string>
                {
                    { "Authorization", $"Bearer {token}" }
                }
            };

            _connectingForUserId = authUserId;
            _socket = new SocketIOUnity(serverUrl, options);
            RegisterHandlers();
            _socket.Connect();
        }

        public void Disconnect()
        {
            if (_socket == null) return;
            // Debug.Log("[GameSocket] Disconnecting");
            _socket.Disconnect();
        }

        private void DestroySocket()
        {
            StopPing();
            if (_socket == null) return;
            // Debug.Log("[GameSocket] Destroying socket");
            _socket.Disconnect();
            _socket = null;
            _connectingForUserId = null;
        }

        // ── CLIENT → SERVER emits ─────────────────────────────────────────────

        // Connection
        public void SubscribeLobby()
        {
            // Debug.Log("[GameSocket] Emit room:subscribe");
            _socket?.Emit("room:subscribe");
        }

        public void UnsubscribeLobby()
        {
            // Debug.Log("[GameSocket] Emit room:unsubscribe");
            _socket?.Emit("room:unsubscribe");
        }

        // Room
        public void JoinRoom(string roomId)
        {
            // Debug.Log($"[GameSocket] Emit room:join roomId={roomId}");
            _socket?.Emit("room:join", roomId);
        }


        public void ReconnectForCurrentAuth()
        {
            string authUserId = AuthManager.Instance?.CurrentUser?.id;

            // Debug.Log(
            //     $"[GameSocket] ReconnectForCurrentAuth " +
            //     $"oldConnectedUserId={ConnectedUserId} authUserId={authUserId} " +
            //     $"connectingFor={_connectingForUserId}"
            // );

            // If we're already connected OR already mid-handshake for this same
            // auth user, don't tear it down just to immediately re-create it.
            // The teardown-then-recreate pattern is what produced two
            // simultaneous sockets for the same account, which the server
            // (correctly, from its perspective) treats as a duplicate login
            // and kicks one of with `session:kicked`.
            if (!string.IsNullOrEmpty(authUserId) &&
                (ConnectedUserId == authUserId || _connectingForUserId == authUserId) &&
                _socket != null)
            {
                Debug.Log(
                    $"[GameSocket] ReconnectForCurrentAuth skipped — socket " +
                    $"already established or in-progress for user {authUserId}."
                );
                return;
            }

            StopPing();

            if (_socket != null)
            {
                try { _socket.Disconnect(); }
                catch { }

                _socket = null;
            }

            ConnectedUserId = null;
            _connectingForUserId = null;

            if (!string.IsNullOrEmpty(AuthManager.Instance?.GetUsableAccessToken()))
                Connect();
        }
        // Game channel
        public void JoinGame(string gameId)
        {
            // Debug.Log($"[GameSocket] Emit game:join gameId={gameId}");
            _socket?.Emit("game:join", new { gameId });
        }

        public void ReconnectGame(string gameId)
        {
            // Debug.Log($"[GameSocket] Emit game:reconnect gameId={gameId}");
            _socket?.Emit("game:reconnect", new { gameId });
        }

        // ── Game moves (socket-based per spec) ────────────────────────────────

        public bool EmitDraw(string gameId, string source = "STOCK")
        {
            // Debug.Log($"[GameSocket] Emit game:move:draw source={source}");
            return EmitMoveOrQueue("game:move:draw", new { gameId, source });
        }

        public bool EmitDiscard(string gameId, string cardId)
        {
            // Debug.Log($"[GameSocket] Emit game:move:discard cardId={cardId}");
            return EmitMoveOrQueue("game:move:discard", new { gameId, cardId });
        }

        public bool EmitMeld(string gameId, string[] cardIds)
        {
            // Debug.Log($"[GameSocket] Emit game:move:meld cards={cardIds.Length}");
            return EmitMoveOrQueue("game:move:meld", new { gameId, cardIds });
        }

        // ── Ping ──────────────────────────────────────────────────────────────

        private void StartPing()
        {
            StopPing();
            _pingCoroutine = StartCoroutine(PingLoop());
        }

        private void StopPing()
        {
            if (_pingCoroutine != null) { StopCoroutine(_pingCoroutine); _pingCoroutine = null; }
        }

        private IEnumerator PingLoop()
        {
            var wait = new WaitForSeconds(20f);
            while (true)
            {
                yield return wait;
                if (_socket != null && IsConnected)
                {
                    _socket.Emit("ping");
                    // Debug.Log("[GameSocket] ping →");
                }
            }
        }

        // ── Rejoin helpers ────────────────────────────────────────────────────

        private void RejoinCurrentRoom()
        {
            var room = RoomManager.Instance?.CurrentRoom;

            if (room == null)
                return;

            if (string.IsNullOrEmpty(room.id))
                return;

            // Do not rejoin completed/deleted/stale room channels blindly.
            if (room.status != "EMPTY" &&
                room.status != "WAITING" &&
                room.status != "FULL" &&
                room.status != "READY" &&
                room.status != "STARTING")
            {
                // Debug.Log($"[GameSocket] Skip room rejoin because status={room.status}");
                return;
            }

            // Debug.Log($"[GameSocket] Verifying room before socket rejoin roomId={room.id}");
            StartCoroutine(VerifyAndRejoinCurrentRoom(room.id));
        }
        private bool IsAuthFailure(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return false;

            return raw.Contains("AUTH_FAILED") ||
                   raw.Contains("Invalid or expired token") ||
                   raw.Contains("jwt expired") ||
                   raw.Contains("Unauthorized") ||
                   raw.Contains("401");
        }

        // Socket.IO surfaces forced server-side disconnects with these specific
        // reason strings. They mean "the server told this socket to leave", as
        // opposed to network blips ("ping timeout", "transport close") or the
        // client choosing to disconnect ("io client disconnect"). The most
        // common cause of a server kick in this app is a duplicate sign-in for
        // the same account from another device, so we route the user back to
        // the login scene rather than silently sitting on a dead socket.
        private bool IsServerKick(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return false;

            string normalized = reason.Trim().ToLowerInvariant();

            return normalized == "io server disconnect" ||
                   normalized == "server namespace disconnect" ||
                   normalized.Contains("server disconnect");
        }

        private void HandleSocketAuthFailure(string raw)
        {
            // Debug.LogWarning($"[GameSocket] Auth failure handled: {raw}");

            StopPing();

            if (_socket != null)
            {
                try
                {
                    _socket.Disconnect();
                }
                catch
                {
                    // ignored
                }

                _socket = null;
            }

            ConnectedUserId = null;
            _connectingForUserId = null;

            // Use the caller-supplied reason when it's already a user-friendly
            // sentence (e.g. the "signed in from another device" message we
            // pass in for server kicks). For low-level error payloads like
            // "AUTH_FAILED jwt expired" fall back to the generic copy so we
            // don't surface server jargon to the player.
            string userMessage = LooksLikeUserMessage(raw)
                ? raw
                : "Session expired. Please login again.";

            AuthManager.Instance?.HandleAuthExpired(userMessage);
        }

        private static bool LooksLikeUserMessage(string s)
        {
            if (string.IsNullOrEmpty(s))
                return false;

            // Server error payloads are short tokens or JSON-ish blobs. Anything
            // long, sentence-cased, and free of code-y characters is treated as
            // already-formatted user copy.
            if (s.Length < 12) return false;
            if (s.Contains("{") || s.Contains("}") || s.Contains("\"")) return false;
            if (s.Contains("AUTH_FAILED") || s.Contains("jwt") ||
                s.Contains("401") || s.Contains("Unauthorized"))
                return false;

            return true;
        }
        private IEnumerator VerifyAndRejoinCurrentRoom(string roomId)
        {
            if (RoomManager.Instance == null || !RoomManager.Instance.IsInitialized)
                yield break;

            var task = RoomManager.Instance.GetRoomAsync(roomId);

            while (!task.IsCompleted)
                yield return null;

            Room fresh = task.Result;

            if (fresh == null)
            {
                // Debug.LogWarning($"[GameSocket] Room no longer exists, skip socket room:join roomId={roomId}");
                RoomManager.Instance.ClearCurrentRoom();
                yield break;
            }

            // Debug.Log($"[GameSocket] Re-emitting room:join after verified roomId={roomId}");
            JoinRoom(roomId);
        }

        private void RejoinActiveGame()
        {
            string savedGameId = UnityEngine.PlayerPrefs.GetString("activeGameId", "");
            if (!string.IsNullOrEmpty(savedGameId))
            {
                // Debug.Log($"[GameSocket] Re-emitting game:reconnect after socket reconnect gameId={savedGameId}");
                ReconnectGame(savedGameId);
            }
        }

        // ── JSON field extractor (fallback when GetValue<T> leaves fields empty) ──

        private static string ExtractJsonField(string raw, string key)
        {
            string kq = $"\"{key}\":\"";
            int idx = raw.IndexOf(kq, System.StringComparison.Ordinal);
            if (idx < 0) return null;
            int start = idx + kq.Length;
            int end = raw.IndexOf('"', start);
            return end < 0 ? null : raw.Substring(start, end - start);
        }
        private static string ExtractFirstJsonObject(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return raw;

            raw = raw.Trim();

            // SocketIO response.ToString() often returns: [{"gameId":"..."}]
            if (raw.StartsWith("["))
            {
                int start = raw.IndexOf('{');
                int end = raw.LastIndexOf('}');

                if (start >= 0 && end > start)
                    return raw.Substring(start, end - start + 1);
            }

            return raw;
        }
        // ── Register all event handlers ───────────────────────────────────────
        private Game.Models.GameState ParseSocketStatePayload(string raw)
        {
            string json = ExtractFirstJsonObject(raw);

            string localUserId =
                !string.IsNullOrEmpty(ConnectedUserId)
                    ? ConnectedUserId
                    : Game.Managers.GameSyncManager.Instance?.LocalPlayerId;

            try
            {
                return Game.Util.ServerStateParser.Parse(json, localUserId);
            }
            catch (Exception ex)
            {
                // Debug.LogWarning($"[GameSocket] ParseSocketStatePayload failed: {ex.Message}");
                return null;
            }
        }
        private static int ExtractJsonInt(string raw, string key, int fallback = 0)
        {
            if (string.IsNullOrEmpty(raw) || string.IsNullOrEmpty(key))
                return fallback;

            string pattern = $"\"{key}\":";
            int idx = raw.IndexOf(pattern, System.StringComparison.Ordinal);
            if (idx < 0) return fallback;

            int start = idx + pattern.Length;
            while (start < raw.Length && char.IsWhiteSpace(raw[start]))
                start++;

            int end = start;
            while (end < raw.Length && (char.IsDigit(raw[end]) || raw[end] == '-'))
                end++;

            if (end <= start) return fallback;

            return int.TryParse(raw.Substring(start, end - start), out int value)
                ? value
                : fallback;
        }
        private void RegisterHandlers()
        {
            // ── Catch-all (debug — remove in production) ──────────────────────
            _socket.OnAny((eventName, response) =>
            {
                // UnityThread.executeInUpdate(() =>
                // Debug.Log($"[GameSocket] <<ANY>> event='{eventName}' raw={response}"));
            });
            _socket.On("game:state_updated", resp =>
            {
                UnityThread.executeInUpdate(() =>
                {
                    string raw = resp.ToString();
                    // Debug.Log($"[GameSocket] game:state_updated raw={raw}");

                    string json = ExtractFirstJsonObject(raw);

                    string localUserId = !string.IsNullOrEmpty(ConnectedUserId)
                        ? ConnectedUserId
                        : Game.Managers.GameSyncManager.Instance?.LocalPlayerId;

                    var state = Game.Util.ServerStateParser.Parse(json, localUserId);

                    if (state == null)
                    {
                        // Debug.LogWarning("[GameSocket] game:state_updated parse returned null");
                        return;
                    }

                    OnGameStateUpdated?.Invoke(state);
                });
            });

            // ── New round (multi-round / target-score matches) ────────────────
            // The server emits this when a round ends but the match isn't over;
            // it carries the full fresh-round state (new hands/pots/discard, the
            // round incremented, and lastRoundScores). Parse it like a state push
            // and route to OnNewRound so the client applies it and keeps playing
            // WITHOUT showing the end-of-match scoreboard.
            _socket.On("game:new_round", resp =>
            {
                UnityThread.executeInUpdate(() =>
                {
                    string raw = resp.ToString();
                    Debug.Log($"[GameSocket] game:new_round raw={raw}");

                    string json = ExtractFirstJsonObject(raw);

                    string localUserId = !string.IsNullOrEmpty(ConnectedUserId)
                        ? ConnectedUserId
                        : Game.Managers.GameSyncManager.Instance?.LocalPlayerId;

                    var state = Game.Util.ServerStateParser.Parse(json, localUserId);

                    if (state == null)
                    {
                        Debug.LogWarning("[GameSocket] game:new_round parse returned null");
                        return;
                    }

                    OnNewRound?.Invoke(state);
                });
            });
            // ── Connection lifecycle ──────────────────────────────────────────

            _socket.OnConnected += (sender, e) =>
            {
                // Debug.Log("[GameSocket] Connected");
                _reconnectKickAttempt = 0;
                UnityThread.executeInUpdate(() =>
                {
                    OnConnected?.Invoke();
                    RejoinCurrentRoom();
                    RejoinActiveGame();
                    StartPing();
                    _ = GameSyncManager.Instance?.ReconnectAsync();
                    StartCoroutine(FlushPendingMovesSoon());
                });
            };

            _socket.OnDisconnected += (sender, reason) =>
            {
                // Debug.LogWarning($"[GameSocket] Disconnected: {reason}");
                UnityThread.executeInUpdate(() =>
                {
                    StopPing();

                    // Server-initiated disconnects ("io server disconnect" /
                    // "server namespace disconnect") fire when the backend
                    // explicitly calls socket.disconnect() — the canonical case
                    // is the same account signing in from another device, which
                    // kicks the older session. Socket.IO will NOT auto-reconnect
                    // in this scenario, so we have to drop the local session
                    // and route the user back to the login scene to sign in
                    // again (possibly with a different account).
                    if (IsServerKick(reason))
                    {
                        // Debug.LogWarning(
                        //     $"[GameSocket] Server kick detected (reason='{reason}'). " +
                        //     "Treating as forced sign-out — likely a concurrent login elsewhere."
                        // );
                        HandleSocketAuthFailure(
                            "Your account signed in from another device. Please log in again."
                        );
                        return;
                    }

                    OnDisconnected?.Invoke(reason);
                });
            };

            _socket.OnError += (sender, error) =>
 {
     // Debug.LogError($"[GameSocket] Error: {error}");

     UnityThread.executeInUpdate(() =>
     {
         if (IsAuthFailure(error))
         {
             HandleSocketAuthFailure(error);
             return;
         }

         OnError?.Invoke(error);
     });
 };

            _socket.OnReconnected += (sender, attempt) =>
            {
                //   Debug.Log($"[GameSocket] Reconnected after {attempt} attempts");
                _reconnectKickAttempt = 0;
                UnityThread.executeInUpdate(() =>
                {
                    OnConnected?.Invoke();
                    RejoinCurrentRoom();
                    RejoinActiveGame();
                    StartPing();
                    _ = GameSyncManager.Instance?.ReconnectAsync();
                    StartCoroutine(FlushPendingMovesSoon());
                });
            };

            // ── connect_ack ───────────────────────────────────────────────────

            _socket.On("connect_ack", resp =>
 {
     string raw = resp.ToString();
     //  Debug.Log($"[GameSocket] connect_ack raw={raw}");

     ConnectedUserId = ExtractJsonField(raw, "userId");
     string authUserId = AuthManager.Instance?.CurrentUser?.id;

     // Handshake is complete — clear the in-flight marker so a later legitimate
     // re-auth (different user, expired token, etc.) is allowed to rebuild the
     // socket. Leaving this set would make a real auth-change path silently
     // no-op via the in-flight guard in Connect().
     _connectingForUserId = null;

     if (!string.IsNullOrEmpty(authUserId) && ConnectedUserId != authUserId)
     {
         //  Debug.LogError(
         //      $"[GameSocket] AUTH/SOCKET USER MISMATCH. " +
         //      $"authUserId={authUserId} socketUserId={ConnectedUserId}. Reconnecting."
         //  );

         ReconnectForCurrentAuth();
         return;
     }

     if (!string.IsNullOrEmpty(ConnectedUserId))
     {
         //  Debug.Log($"[GameSocket] ConnectedUserId={ConnectedUserId}");

         if (Game.Managers.GameSyncManager.Instance != null)
             Game.Managers.GameSyncManager.Instance.SetLocalPlayerId(ConnectedUserId);
     }
     else
     {
         //  Debug.LogWarning("[GameSocket] connect_ack did not contain userId");
     }
 });

            // ── pong ──────────────────────────────────────────────────────────

            _socket.On("pong", response =>
            {
                // Debug.Log("[GameSocket] ← pong");
            });

            // ── Room events ───────────────────────────────────────────────────

            _socket.On("room:joined_ack", response =>
            {
                // Debug.Log("[GameSocket] room:joined_ack — server confirmed socket channel join");
            });

            _socket.On("room:join", response =>
            {
                // Debug.Log("[GameSocket] room:join ack");
            });

            _socket.On("room:player_joined", response =>
            {
                // Debug.Log("[GameSocket] room:player_joined received");
                // A player took a seat somewhere in the lobby. Refresh the table
                // list on every lobby client so the seated table shows up right
                // away. Without this the list only updated on the slow poll,
                // which made a seated table appear on some devices but not others.
                UnityThread.executeInUpdate(() =>
                {
                    OnRoomListUpdated?.Invoke();
                });
            });

            _socket.On("room:player_left", response =>
            {
                // Debug.Log("[GameSocket] room:player_left received");
                // A player left a seat. Refresh so the freed seat / removed table
                // reflects on every device immediately.
                UnityThread.executeInUpdate(() =>
                {
                    OnRoomListUpdated?.Invoke();
                });
            });

            _socket.On("room:update", response =>
            {
                try
                {
                    string raw = response.ToString();
                    // Debug.Log($"[GameSocket] room:update received. raw={raw}");

                    var payload = response.GetValue<RoomUpdateEvent>();
                    UnityThread.executeInUpdate(() =>
                    {
                        if (payload?.room != null && !string.IsNullOrEmpty(payload.gameId))
                            payload.room.gameId = payload.gameId;

                        if (payload?.room != null)
                            RoomManager.Instance?.HandleRoomUpdate(payload.room);

                        if (!string.IsNullOrEmpty(payload?.gameId))
                        {
                            // Debug.Log($"[GameSocket] Game created — gameId={payload.gameId}. Joining game channel.");
                            JoinGame(payload.gameId);
                            GameSyncManager.Instance?.StartGame(payload.gameId);
                        }
                    });
                }
                catch (Exception ex)
                {
                    // Debug.LogWarning($"[GameSocket] room:update parse error: {ex.Message}");
                }
            });
            _socket.On("room:list_update", response =>
            {
                // Debug.Log("[GameSocket] room:list_update received");
                UnityThread.executeInUpdate(() =>
                {
                    OnRoomListUpdated?.Invoke();
                });
            });

            _socket.On("room:list_updated", response =>
            {
                // Debug.Log("[GameSocket] room:list_updated received");
                UnityThread.executeInUpdate(() =>
                {
                    OnRoomListUpdated?.Invoke();
                });
            });
            // ── Game move results (primary gameplay events) ───────────────────

            _socket.On("game:move_played", response =>
            {
                // Debug.Log("[GameSocket] game:move_played received");
                try
                {
                    string raw = response.ToString();
                    // Debug.Log($"[GameSocket] game:move_played raw={raw}");

                    var ev = new MovePlayed();
                    try { var typed = response.GetValue<MovePlayed>(0); if (typed != null) ev = typed; }
                    catch { }

                    // Fill in fields that may have been missed by typed parse
                    if (string.IsNullOrEmpty(ev.moveType)) ev.moveType = ExtractJsonField(raw, "moveType");
                    if (string.IsNullOrEmpty(ev.nextTurnPlayerId)) ev.nextTurnPlayerId = ExtractJsonField(raw, "nextTurnPlayerId");
                    if (string.IsNullOrEmpty(ev.gameId)) ev.gameId = ExtractJsonField(raw, "gameId");

                    var evCopy = ev;
                    UnityThread.executeInUpdate(() => OnMovePlayed?.Invoke(evCopy));
                }
                catch (Exception ex)
                {
                    UnityThread.executeInUpdate(() => _ = GameSyncManager.Instance?.FetchStateAsync());
                }
            });
            _socket.On("game:start_snapshot", resp =>
            {
                UnityThread.executeInUpdate(() =>
                {
                    string raw = resp.ToString();
                    // Debug.Log($"[GameSocket] game:start_snapshot raw={raw}");

                    var state = ParseSocketStatePayload(raw);
                    if (state != null)
                        OnStartSnapshot?.Invoke(state);
                });
            });

            _socket.On("game:toss_result", resp =>
            {
                UnityThread.executeInUpdate(() =>
                {
                    string raw = resp.ToString();
                    //   Debug.Log($"[GameSocket] game:toss_result raw={raw}");

                    var state = ParseSocketStatePayload(raw);
                    if (state != null)
                        OnTossResult?.Invoke(state);
                });
            });

            _socket.On("game:deal_start", resp =>
            {
                UnityThread.executeInUpdate(() =>
                {
                    string raw = resp.ToString();
                    //   Debug.Log($"[GameSocket] game:deal_start raw={raw}");

                    var state = ParseSocketStatePayload(raw);
                    if (state != null)
                        OnDealStart?.Invoke(state);
                });
            });

            _socket.On("game:state_sync", resp =>
            {
                UnityThread.executeInUpdate(() =>
                {
                    string raw = resp.ToString();
                    //  Debug.Log($"[GameSocket] game:state_sync raw={raw}");

                    var state = ParseSocketStatePayload(raw);
                    if (state != null)
                        OnStateSync?.Invoke(state);
                    else
                        // Parsing this specific push failed (malformed payload,
                        // unexpected shape) — don't silently drop the sync.
                        // Fall back to a REST fetch so the client still catches
                        // up, same safety net a since-removed duplicate handler
                        // used to provide unconditionally on every push.
                        _ = GameSyncManager.Instance?.FetchStateAsync();
                });
            });
            _socket.On("game:move_invalid", response =>
            {
                //   Debug.Log("[GameSocket] game:move_invalid received");
                try
                {
                    // SocketIOUnity wraps data as [{...}] — GetValue<T>() without index
                    // often returns an empty object. Parse from raw string as fallback.
                    string raw = response.ToString();
                    //      Debug.LogWarning($"[GameSocket] game:move_invalid raw={raw}");

                    var ev = new MoveInvalid();
                    // Try typed parse first (index 0)
                    try { var typed = response.GetValue<MoveInvalid>(0); if (typed != null) ev = typed; }
                    catch { }

                    // If reason still empty, extract manually from raw JSON
                    if (string.IsNullOrEmpty(ev.reason))
                        ev.reason = ExtractJsonField(raw, "reason");
                    if (string.IsNullOrEmpty(ev.gameId))
                        ev.gameId = ExtractJsonField(raw, "gameId");

                    var evCopy = ev;
                    UnityThread.executeInUpdate(() => OnMoveInvalid?.Invoke(evCopy));
                }
                catch (Exception ex)
                {
                    //  Debug.LogWarning($"[GameSocket] game:move_invalid parse error: {ex.Message}");
                }
            });

            // ── Game end ──────────────────────────────────────────────────────

            _socket.On("game:end", response =>
 {
     try
     {
         string raw = response.ToString();
         Debug.Log($"[GameSocket] game:end raw={raw}");

         var ev = new GameEndEvent();

         try
         {
             var typed = response.GetValue<GameEndEvent>(0);
             if (typed != null) ev = typed;
         }
         catch
         {
             try
             {
                 var typed = response.GetValue<GameEndEvent>();
                 if (typed != null) ev = typed;
             }
             catch { }
         }

         if (string.IsNullOrEmpty(ev.gameId))
             ev.gameId = ExtractJsonField(raw, "gameId");

         if (string.IsNullOrEmpty(ev.reason))
             ev.reason = ExtractJsonField(raw, "reason");

         ev.winnerTeam = ExtractJsonInt(raw, "winnerTeam", ev.winnerTeam);

         UnityThread.executeInUpdate(() =>
         {
             OnGameEnd?.Invoke(ev);
             UnityEngine.PlayerPrefs.DeleteKey("activeGameId");
             UnityEngine.PlayerPrefs.Save();
         });
     }
     catch (Exception ex)
     {
         Debug.LogWarning($"[GameSocket] game:end parse error: {ex.Message}");
     }
 });

            // ── Player connection events ──────────────────────────────────────

            _socket.On("game:player_disconnected", response =>
            {
                // Debug.Log("[GameSocket] game:player_disconnected received");
                try
                {
                    var ev = response.GetValue<PlayerDisconnected>();
                    UnityThread.executeInUpdate(() =>
                    {
                        if (ev != null) OnPlayerDisconnected?.Invoke(ev);
                    });
                }
                catch (Exception ex)
                {
                    //  Debug.LogWarning($"[GameSocket] game:player_disconnected parse error: {ex.Message}");
                }
            });

            _socket.On("game:player_reconnected", response =>
            {
                //  Debug.Log("[GameSocket] game:player_reconnected received");
                try
                {
                    var ev = response.GetValue<PlayerReconnected>();
                    UnityThread.executeInUpdate(() =>
                    {
                        if (ev != null) OnPlayerReconnected?.Invoke(ev);
                    });
                }
                catch (Exception ex)
                {
                    //    Debug.LogWarning($"[GameSocket] game:player_reconnected parse error: {ex.Message}");
                }
            });

            // ── Legacy / fallback events ──────────────────────────────────────

            _socket.On("game:state", response =>
            {
                //   Debug.Log("[GameSocket] game:state (legacy) received — triggering state fetch");
                UnityThread.executeInUpdate(() => _ = GameSyncManager.Instance?.FetchStateAsync());
            });

            _socket.On("game:update", response =>
            {
                //   Debug.Log("[GameSocket] game:update (legacy) received — triggering state fetch");
                UnityThread.executeInUpdate(() => _ = GameSyncManager.Instance?.FetchStateAsync());
            });

            _socket.On("exception", response =>
 {
     string raw = response.ToString();
     //    Debug.LogError($"[GameSocket] SERVER EXCEPTION: {raw}");

     UnityThread.executeInUpdate(() =>
     {
         if (IsAuthFailure(raw))
         {
             HandleSocketAuthFailure(raw);
             return;
         }

         OnError?.Invoke($"Server error: {raw}");
     });
 });

            _socket.On("error", response =>
 {
     string raw = response.ToString();
     //    Debug.LogError($"[GameSocket] error event: {raw}");

     UnityThread.executeInUpdate(() =>
     {
         if (IsAuthFailure(raw))
         {
             HandleSocketAuthFailure(raw);
             return;
         }

         OnError?.Invoke(raw);
     });
 });
        }
    }
}
