using System.Collections;
using Game.Managers;
using Game.Models;
using Game.WebSocket;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

namespace Game.UI
{
    public class TableLobbyUI : MonoBehaviour
    {
        [Header("Table List")]
        public Transform TableListParent;
        public LobbyTableCard TableCardPrefab;

        [Header("Create Table Menu")]
        public GameObject CreateTableMenuPanel;
        public Button OpenCreateMenuButton;
        public Button CloseCreateMenuButton;
        public Button CreateTableButton;

        [Header("Create Table Options")]
        public TMP_Dropdown ModeDropdown;       // 0 = CLASSIC, 1 = PROFESSIONAL
        public TMP_Dropdown VariantDropdown;    // 0 = ONE_VS_ONE, 1 = TWO_VS_TWO
        public TMP_InputField TurnDurationInput;
        public TMP_InputField EntryFeeInput;
        public TMP_InputField MinLevelInput;
        public TMP_InputField MinPointsInput;

        [Header("Filter Buttons")]
        public Button FilterAllButton;
        public Button FilterClassicButton;
        public Button FilterProfessionalButton;
        public Button FilterOneVsOneButton;
        public Button FilterTwoVsTwoButton;

        [Header("Other Buttons")]
        public Button RefreshButton;

        [Header("Status")]
        public TMP_Text StatusLabel;

        [Header("Scene")]
        public string GameSceneName = "Game";

        [Header("Defaults")]
        public int DefaultTurnDuration = 25;
        public int DefaultEntryFeeCoins = 0;
        public int DefaultMinLevel = 0;
        public int DefaultMinPoints = 0;
        public float RefreshIntervalSeconds = 5f;
        [Header("Create Table Popup")]
        public CreateTablePopupUI CreateTablePopup;
        private bool _busy;
        private Coroutine _refreshLoop;
        private Coroutine _pollGameLoop;
        private string _waitingRoomId;

        private string _modeFilter = null;       // null, CLASSIC, PROFESSIONAL
        private string _variantFilter = null;    // null, ONE_VS_ONE, TWO_VS_TWO
        private bool _loadingGame = false;

        private bool _refreshInProgress = false;
        private bool _refreshQueued = false;
        private float _lastRefreshTime = -999f;
        private float _refreshStartedAt = -999f;
        private string _loadingGameId = null;
        [SerializeField] private float MinRefreshGapSeconds = 1.0f;

        // Self-heal: when the lobby shows NO tables for a sustained period (e.g. a
        // stale socket/connection on the way back from a game), force a socket
        // reconnect so the next refresh can populate — instead of the list staying
        // empty "whatever I do". A healthy lobby always shows the 4 default tables,
        // so a prolonged zero-table state reliably signals a broken connection.
        private float _lastTablesShownTime = -999f;
        private float _lastStaleReconnectTime = -999f;
        [SerializeField] private float StaleLobbyReconnectSeconds = 12f;

        // If a refresh stays "in progress" longer than this, treat it as stranded
        // (e.g. a request that never returned) and let the next refresh force past
        // it. Must be longer than GameAPIClient's request timeout so we never cut
        // off a genuinely slow request. Safety net only — the request timeout is
        // the real fix.
        [SerializeField] private float RefreshStuckResetSeconds = 25f;


        private readonly System.Collections.Generic.Dictionary<string, LobbyTableCard> _tableCardsByRoomId
        = new System.Collections.Generic.Dictionary<string, LobbyTableCard>();

        private readonly System.Collections.Generic.Queue<LobbyTableCard> _tableCardPool
        = new System.Collections.Generic.Queue<LobbyTableCard>();

        private Coroutine _scheduledRefreshCoroutine;
        private Coroutine _launchDelayCoroutine;

        [SerializeField] private float SeatPreviewBeforeGameLoadSeconds = 0.45f;
        private void Start()
        {
            IsolateTableListCanvas();

            SetupCreateMenuDefaults();

            if (OpenCreateMenuButton != null)
            {
                OpenCreateMenuButton.onClick.RemoveAllListeners();
                OpenCreateMenuButton.onClick.AddListener(OpenCreateMenu);
            }

            if (CloseCreateMenuButton != null)
            {
                CloseCreateMenuButton.onClick.RemoveAllListeners();
                CloseCreateMenuButton.onClick.AddListener(CloseCreateMenu);
            }

            // IMPORTANT:
            // If using new popup, do NOT connect old TableLobbyUI CreateTableButton.
            // Your duplicate room creation happened because both old and new create buttons fired.
            if (CreateTablePopup == null && CreateTableButton != null)
            {
                CreateTableButton.onClick.RemoveAllListeners();
                CreateTableButton.onClick.AddListener(CreateTableFromMenu);
            }

            if (RefreshButton != null)
            {
                RefreshButton.onClick.RemoveAllListeners();
                RefreshButton.onClick.AddListener(RefreshTables);
            }

            if (FilterAllButton != null)
            {
                FilterAllButton.onClick.RemoveAllListeners();
                FilterAllButton.onClick.AddListener(ClearFilters);
            }

            if (FilterClassicButton != null)
            {
                FilterClassicButton.onClick.RemoveAllListeners();
                FilterClassicButton.onClick.AddListener(() => SetModeFilter("CLASSIC"));
            }

            if (FilterProfessionalButton != null)
            {
                FilterProfessionalButton.onClick.RemoveAllListeners();
                FilterProfessionalButton.onClick.AddListener(() => SetModeFilter("PROFESSIONAL"));
            }

            if (FilterOneVsOneButton != null)
            {
                FilterOneVsOneButton.onClick.RemoveAllListeners();
                FilterOneVsOneButton.onClick.AddListener(() => SetVariantFilter("ONE_VS_ONE"));
            }

            if (FilterTwoVsTwoButton != null)
            {
                FilterTwoVsTwoButton.onClick.RemoveAllListeners();
                FilterTwoVsTwoButton.onClick.AddListener(() => SetVariantFilter("TWO_VS_TWO"));
            }

            if (CreateTablePopup != null)
                CreateTablePopup.Owner = this;

            if (RoomManager.Instance != null)
            {
                RoomManager.Instance.OnRoomListRefreshed += OnRoomListRefreshed;
                RoomManager.Instance.OnRoomUpdated += OnRoomUpdated;
                RoomManager.Instance.OnError += OnRoomError;
            }

            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.OnStateUpdated += OnGameStateReceived;

            if (GameSocketClient.Instance != null)
            {
                GameSocketClient.Instance.OnError += OnSocketError;
                GameSocketClient.Instance.OnRoomListUpdated += OnSocketRoomListUpdated;
            }

            CloseCreateMenu();
            UpdateFilterButtonVisuals();

            // Debug.Log(
            //     $"[TableLobbyUI] Local user id={GetLocalUserId()} " +
            //     $"email={Auth.AuthManager.Instance?.CurrentUser?.email} " +
            //     $"username={Auth.AuthManager.Instance?.CurrentUser?.username}"
            // );

            StartCoroutine(InitializeLobbyWhenReady());
        }


        private bool IsSeatOccupiedBySomeoneElse(Room room, int seatIndex)
        {
            if (room == null || room.seatList == null)
                return false;

            string myUserId = GetLocalUserId();

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                if (seat.seatIndex != seatIndex)
                    continue;

                bool hasUser =
                    !string.IsNullOrEmpty(seat.userId) ||
                    !string.IsNullOrEmpty(seat.playerId);

                if (!hasUser)
                    return false;

                // Disconnected seats are visual stale data.
                // Do not block clicking locally.
                if (!seat.isConnected)
                    return false;

                bool mine =
                    !string.IsNullOrEmpty(myUserId) &&
                    (seat.userId == myUserId || seat.playerId == myUserId);

                return !mine;
            }

            return false;
        }

        private int GetMySeatIndex(Room room)
        {
            if (room == null)
                return -1;

            string myUserId = GetLocalUserId();

            if (string.IsNullOrEmpty(myUserId))
            {
                // Debug.LogWarning("[TableLobbyUI] GetMySeatIndex failed — local user id is null.");
                return -1;
            }

            if (room.seatList == null)
                return -1;

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                bool mine =
                    seat.userId == myUserId ||
                    seat.playerId == myUserId;

                if (mine)
                    return seat.seatIndex;
            }

            return -1;
        }



        private string GetLocalUserId()
        {
            if (Auth.AuthManager.Instance != null &&
                Auth.AuthManager.Instance.CurrentUser != null)
            {
                return Auth.AuthManager.Instance.CurrentUser.id;
            }

            return null;
        }


        private IEnumerator InitializeLobbyWhenReady()
        {
            SetStatus("Connecting to game server...");

            // Time-box the wait. Returning from a game should keep the
            // (DontDestroyOnLoad) managers ready, but if anything left them in a bad
            // state we must NOT wait forever — that strands the lobby on
            // "Connecting..." with an empty, unrefreshable list. Proceed after the
            // deadline; RefreshTables + the refresh loop then keep retrying.
            float readyDeadline = Time.realtimeSinceStartup + 8f;
            yield return new WaitUntil(() =>
                (GameNetworkManager.Instance != null &&
                 GameNetworkManager.Instance.IsReady &&
                 RoomManager.Instance != null &&
                 RoomManager.Instance.IsInitialized)
                || Time.realtimeSinceStartup >= readyDeadline
            );

            SetStatus("Cleaning previous lobby/game session...");

            _loadingGame = false;
            _loadingGameId = null;
            _waitingRoomId = null;
            _busy = false;
            _refreshQueued = false;
            _refreshInProgress = false;

            if (GameSyncManager.Instance != null)
            {
                if (!string.IsNullOrEmpty(GameSyncManager.Instance.ActiveGameId) &&
                    GameSocketClient.Instance != null)
                {
                    GameSocketClient.Instance.LeaveGame(GameSyncManager.Instance.ActiveGameId);
                }

                GameSyncManager.Instance.ClearGame();
            }

            if (GameSocketClient.Instance != null)
            {
                GameSocketClient.Instance.UnsubscribeLobby();
            }

            bool cleanupDone = false;

            try
            {
                RoomManager.Instance.HardResetLobbySessionAsync().ContinueWith(_ =>
                {
                    cleanupDone = true;
                });
            }
            catch (System.Exception ex)
            {
                // Synchronous throw — don't let it strand the lobby.
                Debug.LogWarning($"[TableLobbyUI] HardResetLobbySession threw: {ex.Message}");
                cleanupDone = true;
            }

            // IMPORTANT: time-box the cleanup. The session reset is best-effort
            // (clearing stale lobby seats); if it hangs or faults, proceeding
            // without it is fine — but WAITING FOREVER left the table list blank
            // and unrefreshable after a game (issue: "table list empty after a
            // game, won't refresh whatever I do").
            float cleanupDeadline = Time.realtimeSinceStartup + 4f;
            yield return new WaitUntil(() => cleanupDone || Time.realtimeSinceStartup >= cleanupDeadline);

            SetStatus("Loading tables...");

            // A long match can outlast the JWT — the token then expires and every room
            // fetch / socket reconnect fails, leaving a silent empty list. Ensure a
            // valid session FIRST: silently refresh with the stored refresh token, and
            // if that isn't possible, route to login so the user is never stranded.
            {
                var auth = Auth.AuthManager.Instance;
                if (auth != null && string.IsNullOrEmpty(auth.GetUsableAccessToken()))
                {
                    bool refreshed = false;

                    if (auth.HasRefreshToken())
                    {
                        SetStatus("Refreshing session…");
                        var refreshTask = auth.TryRefreshAccessTokenAsync();
                        yield return new WaitUntil(() => refreshTask.IsCompleted);
                        refreshed =
                            refreshTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion &&
                            refreshTask.Result;
                    }

                    if (!refreshed)
                    {
                        SetStatus("Your session expired. Please log in again.");
                        auth.HandleAuthExpired("Your session expired during the match. Please log in again.");
                        yield break;
                    }

                    SetStatus("Loading tables...");
                }
            }

            // Make sure the realtime socket is actually connected before we rely
            // on it for lobby updates — coming back from a game can leave it in a
            // stale state. ReconnectForCurrentAuth no-ops if already connected.
            if (GameSocketClient.Instance != null)
            {
                if (!GameSocketClient.Instance.IsConnected)
                    GameSocketClient.Instance.ReconnectForCurrentAuth();

                GameSocketClient.Instance.SubscribeLobby();
            }

            // Seed the self-heal timers so the stale-lobby reconnect can't fire
            // before the first fetch has had a chance to populate the list.
            _lastTablesShownTime = Time.realtimeSinceStartup;
            _lastStaleReconnectTime = Time.realtimeSinceStartup;

            RefreshTables();

            // Safety retry: the first refresh can race with the socket
            // re-subscribe / API warm-up right after returning from a game,
            // leaving the list momentarily empty. A second refresh shortly after
            // guarantees the tables populate.
            StartCoroutine(DelayedRefresh(1.0f));

            if (_refreshLoop != null)
                StopCoroutine(_refreshLoop);

            _refreshLoop = StartCoroutine(RefreshLoop());
        }
        private void OnDestroy()
        {
            if (_refreshLoop != null)
                StopCoroutine(_refreshLoop);

            if (_pollGameLoop != null)
                StopCoroutine(_pollGameLoop);

            if (RoomManager.Instance != null)
            {
                RoomManager.Instance.OnRoomListRefreshed -= OnRoomListRefreshed;
                RoomManager.Instance.OnRoomUpdated -= OnRoomUpdated;
                RoomManager.Instance.OnError -= OnRoomError;
            }

            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.OnStateUpdated -= OnGameStateReceived;

            if (GameSocketClient.Instance != null)
            {
                GameSocketClient.Instance.OnError -= OnSocketError;
                GameSocketClient.Instance.OnRoomListUpdated -= OnSocketRoomListUpdated;
                GameSocketClient.Instance.UnsubscribeLobby();
            }
        }
        private void OnSocketRoomListUpdated()
        {
            if (_loadingGame)
                return;

            // Debug.Log("[TableLobbyUI] Socket room list update received");

            if (_busy)
            {
                _refreshQueued = true;
                return;
            }

            // NOTE: We intentionally still refresh while the local player is
            // SEATED/waiting (_waitingRoomId set). Previously this returned early,
            // which meant a seated player never saw NEW tables created by others
            // until they left their seat. SyncMyLobbySeatFromRooms re-adopts our
            // own seat on every refresh and keeps CurrentRoom while waiting, so a
            // refresh here is safe. Only skip once the game is actually launching.
            if (_loadingGame)
                return;

            RefreshTables();
        }
        private void ScheduleLobbyRefresh(float delay)
        {
            if (_loadingGame)
                return;

            if (_scheduledRefreshCoroutine != null)
                StopCoroutine(_scheduledRefreshCoroutine);

            _scheduledRefreshCoroutine = StartCoroutine(RefreshWhenNotBusy(delay));
        }

        private IEnumerator RefreshWhenNotBusy(float delay)
        {
            while (_busy)
                yield return null;

            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            RefreshTables();
        }
        private void SetupCreateMenuDefaults()
        {
            if (ModeDropdown != null)
            {
                ModeDropdown.ClearOptions();
                ModeDropdown.AddOptions(new System.Collections.Generic.List<string>
                {
                    "Classic",
                    "Professional"
                });
                ModeDropdown.value = 0;
            }

            if (VariantDropdown != null)
            {
                VariantDropdown.ClearOptions();
                VariantDropdown.AddOptions(new System.Collections.Generic.List<string>
                {
                    "1v1",
                    "2v2"
                });
                VariantDropdown.value = 0;
            }

            if (TurnDurationInput != null)
                TurnDurationInput.text = DefaultTurnDuration.ToString();

            if (EntryFeeInput != null)
                EntryFeeInput.text = DefaultEntryFeeCoins.ToString();

            if (MinLevelInput != null)
                MinLevelInput.text = DefaultMinLevel.ToString();

            if (MinPointsInput != null)
                MinPointsInput.text = DefaultMinPoints.ToString();
        }

        private void OpenCreateMenu()
        {
            if (CreateTablePopup != null)
            {
                CreateTablePopup.Open();
                return;
            }

            if (CreateTableMenuPanel != null)
                CreateTableMenuPanel.SetActive(true);
        }
        public void OnTableCreatedFromPopup(Room room)
        {
            if (room == null)
                return;

            StopWaitingForGame();

            SetStatus(
                $"Table created: {PrettyMode(room.mode)} {PrettyVariant(room.variant)}\n" +
                $"Waiting for players. Room: {ShortId(room.id)}"
            );

            _waitingRoomId = room.id;
            StartWaitingForGame(room.id);

            ScheduleLobbyRefresh(0.35f);
        }
        private void CloseCreateMenu()
        {
            if (CreateTableMenuPanel != null)
                CreateTableMenuPanel.SetActive(false);
        }

        private IEnumerator RefreshLoop()
        {
            var wait = new WaitForSeconds(RefreshIntervalSeconds);

            while (true)
            {
                yield return wait;

                if (_busy)
                    continue;

                if (RoomManager.Instance == null || !RoomManager.Instance.IsInitialized)
                    continue;

                // Keep refreshing even while seated/waiting so a seated player
                // still sees NEW tables created by others. (Was: skip while
                // _waitingRoomId set — that hid new tables until you left your
                // seat.) Only stop once the game is actually launching.
                if (_loadingGame)
                    continue;

                MaybeSelfHealStaleLobby();

                RefreshTables();
            }
        }

        // If the lobby has shown zero tables for a sustained stretch, the realtime
        // socket / connection most likely went stale coming back from a game. Force
        // a reconnect + re-subscribe so the next refresh can populate, rather than
        // the list staying empty no matter how many times the user refreshes.
        private void MaybeSelfHealStaleLobby()
        {
            if (_loadingGame)
                return;

            float now = Time.realtimeSinceStartup;

            if (now - _lastTablesShownTime <= StaleLobbyReconnectSeconds)
                return;

            if (now - _lastStaleReconnectTime <= StaleLobbyReconnectSeconds)
                return;

            _lastStaleReconnectTime = now;

            if (GameSocketClient.Instance != null)
            {
                if (!GameSocketClient.Instance.IsConnected)
                    GameSocketClient.Instance.ReconnectForCurrentAuth();

                GameSocketClient.Instance.SubscribeLobby();
            }

            SetStatus("Reconnecting to the lobby…");
        }

        private async void RefreshTables()
        {
            if (RoomManager.Instance == null)
            {
                SetStatus("RoomManager missing.");
                return;
            }

            if (!RoomManager.Instance.IsInitialized)
            {
                SetStatus("Room manager is not ready yet...");
                return;
            }

            if (_refreshInProgress)
            {
                // Normally just queue behind the running refresh. BUT if that
                // refresh has been "in progress" far longer than any real request
                // could take, it was stranded (e.g. a request that never
                // returned). Force past it so THIS call can proceed — otherwise
                // the list stays empty and the Refresh button does nothing
                // "whatever I do".
                if (Time.unscaledTime - _refreshStartedAt < RefreshStuckResetSeconds)
                {
                    _refreshQueued = true;
                    return;
                }

                // Debug.LogWarning("[TableLobbyUI] Refresh was stuck — forcing reset.");
                _refreshInProgress = false;
            }

            float sinceLast = Time.unscaledTime - _lastRefreshTime;

            if (sinceLast < MinRefreshGapSeconds)
            {
                if (!_refreshQueued)
                    StartCoroutine(DelayedRefresh(MinRefreshGapSeconds - sinceLast));

                _refreshQueued = true;
                return;
            }

            _refreshInProgress = true;
            _refreshStartedAt = Time.unscaledTime;
            _refreshQueued = false;
            _lastRefreshTime = Time.unscaledTime;

            try
            {
                await RoomManager.Instance.RefreshRoomsAsync(null, null);
            }
            catch (System.Exception ex)
            {
                // Debug.LogError($"[TableLobbyUI] RefreshTables failed: {ex}");
            }
            finally
            {
                // ALWAYS clear the flag — a stranded "true" here is what makes the
                // table list permanently unrefreshable.
                _refreshInProgress = false;
            }

            if (_refreshQueued)
            {
                _refreshQueued = false;
                StartCoroutine(DelayedRefresh(MinRefreshGapSeconds));
            }
        }
        private IEnumerator DelayedRefresh(float delay)
        {
            yield return new WaitForSecondsRealtime(Mathf.Max(0.05f, delay));

            if (!_refreshInProgress)
                RefreshTables();
        }
        private void OnRoomListRefreshed(Room[] rooms)
        {
            SyncMyLobbySeatFromRooms(rooms);
            RenderRooms(rooms);
        }

        private void RenderRooms(Room[] rooms)
        {
            rooms ??= new Room[0];

            var visibleRooms = BuildVisibleLobbyRooms(rooms);

            var visibleIds = new System.Collections.Generic.HashSet<string>();

            foreach (var room in visibleRooms)
            {
                if (room == null || string.IsNullOrEmpty(room.id))
                    continue;

                visibleIds.Add(room.id);

                if (_tableCardsByRoomId.TryGetValue(room.id, out var existingCard) && existingCard != null)
                {
                    existingCard.Populate(room, this);
                }
                else
                {
                    AddOrUpdateTableCard(room);
                }
            }

            // Remove cards that are no longer visible.
            var removeIds = new System.Collections.Generic.List<string>();

            foreach (var pair in _tableCardsByRoomId)
            {
                if (!visibleIds.Contains(pair.Key))
                {
                    if (pair.Value != null)
                    {
                        pair.Value.gameObject.SetActive(false);
                        _tableCardPool.Enqueue(pair.Value);
                    }

                    removeIds.Add(pair.Key);
                }
            }

            foreach (string id in removeIds)
                _tableCardsByRoomId.Remove(id);

            // Enforce the computed order in the hierarchy so a freshly created
            // table actually appears first instead of wherever its card landed.
            int siblingIndex = 0;
            foreach (var room in visibleRooms)
            {
                if (room == null || string.IsNullOrEmpty(room.id))
                    continue;

                if (_tableCardsByRoomId.TryGetValue(room.id, out var card) && card != null)
                {
                    card.transform.SetSiblingIndex(siblingIndex);
                    siblingIndex++;
                }
            }

            if (visibleRooms.Count > 0)
                _lastTablesShownTime = Time.realtimeSinceStartup;

            SetStatus($"Tables shown: {visibleRooms.Count}");
        }
        private void AddOrUpdateTableCard(Room room)
        {
            if (room == null || string.IsNullOrEmpty(room.id))
                return;

            if (TableCardPrefab == null || TableListParent == null)
                return;

            LobbyTableCard card = _tableCardPool.Count > 0
                ? _tableCardPool.Dequeue()
                : Instantiate(TableCardPrefab, TableListParent);

            card.transform.SetParent(TableListParent, false);
            card.gameObject.SetActive(true);
            card.Populate(room, this);

            _tableCardsByRoomId[room.id] = card;
        }

        // Gives the table list its own nested Canvas so a lobby refresh only
        // rebuilds this subtree instead of the whole (static) home screen —
        // same runtime-canvas-promotion pattern as
        // MultiplayerInputBlocker.LiftAlwaysInteractiveAboveBlocker. No
        // overrideSorting: this is for rebuild isolation, not z-order.
        private void IsolateTableListCanvas()
        {
            if (TableListParent == null)
                return;

            var go = TableListParent.gameObject;

            if (go.GetComponent<Canvas>() == null)
                go.AddComponent<Canvas>();

            if (go.GetComponent<GraphicRaycaster>() == null)
                go.AddComponent<GraphicRaycaster>();
        }

        private void SyncMyLobbySeatFromRooms(Room[] rooms)
        {
            if (rooms == null || RoomManager.Instance == null)
                return;

            string myUserId = GetLocalUserId();

            if (string.IsNullOrEmpty(myUserId))
                return;

            Room foundRoom = null;
            int foundSeatIndex = -1;
            string foundTeamId = "";

            foreach (var room in rooms)
            {
                if (room == null)
                    continue;

                // IMPORTANT:
                // Do NOT only accept EMPTY/WAITING.
                // When second player joins, backend returns FULL with gameId=null for a while.
                // If we skip FULL here, CurrentRoom gets cleared and the client loses its seat.
                bool trackableLobbyRoom =
                    room.status == "EMPTY" ||
                    room.status == "WAITING" ||
                    room.status == "FULL" ||
                    room.status == "READY" ||
                    room.status == "STARTING" ||
                    string.IsNullOrEmpty(room.gameId);

                bool alreadyMyCurrentRoom =
                    RoomManager.Instance.CurrentRoom != null &&
                    RoomManager.Instance.CurrentRoom.id == room.id;

                if (!trackableLobbyRoom && !alreadyMyCurrentRoom)
                    continue;

                if (room.seatList == null)
                    continue;

                foreach (var seat in room.seatList)
                {
                    if (seat == null)
                        continue;

                    bool mine =
                        seat.userId == myUserId ||
                        seat.playerId == myUserId;

                    if (!mine)
                        continue;

                    foundRoom = room;
                    foundSeatIndex = seat.seatIndex;
                    foundTeamId = seat.teamId ?? "";
                    break;
                }

                if (foundRoom != null)
                    break;
            }

            if (foundRoom != null)
            {
                foundRoom.seatIndex = foundSeatIndex;
                foundRoom.teamId = foundTeamId;

                // IMPORTANT: silent adopt only.
                // Do not fire OnRoomUpdated from inside room-list refresh.
                RoomManager.Instance.AdoptLobbyRoom(foundRoom, notify: false);

                bool fullOrReady =
                    foundRoom.status == "FULL" ||
                    foundRoom.status == "READY" ||
                    foundRoom.status == "STARTING" ||
                    (foundRoom.maxPlayers > 0 &&
                     foundRoom.currentPlayers >= foundRoom.maxPlayers);

                if (string.IsNullOrEmpty(foundRoom.gameId) && fullOrReady)
                {
                    if (_waitingRoomId != foundRoom.id)
                        StartWaitingForGame(foundRoom.id);

                    SetStatus(
                        $"Table is full. Waiting for server to create gameId...\n" +
                        $"{foundRoom.currentPlayers}/{foundRoom.maxPlayers} seated"
                    );
                }

                return;
            }

            // Do not clear CurrentRoom while we are actively waiting for game creation.
            // This prevents losing the room between FULL and IN_PROGRESS.
            if (!string.IsNullOrEmpty(_waitingRoomId) &&
                RoomManager.Instance.CurrentRoom != null &&
                RoomManager.Instance.CurrentRoom.id == _waitingRoomId)
            {
                // Debug.LogWarning(
                //     $"[TableLobbyUI] Keeping current room while waiting for gameId. " +
                //     $"room={_waitingRoomId}"
                // );
                return;
            }

            RoomManager.Instance.ClearCurrentRoom();
        }

        private System.Collections.Generic.List<Room> BuildVisibleLobbyRooms(Room[] rooms)
        {
            var result = new System.Collections.Generic.List<Room>();

            if (rooms == null)
                return result;

            var requiredKeys = new System.Collections.Generic.HashSet<string>
    {
        "CLASSIC_ONE_VS_ONE",
        "PROFESSIONAL_ONE_VS_ONE",
        "CLASSIC_TWO_VS_TWO",
        "PROFESSIONAL_TWO_VS_TWO"
    };

            var seenDefaults = new System.Collections.Generic.HashSet<string>();

            var defaults = new System.Collections.Generic.List<Room>();

            // 1. Collect the 4 default lobby tables.
            foreach (var room in rooms)
            {
                if (room == null)
                    continue;

                if (!room.isDefaultTable)
                    continue;

                string key = $"{room.mode}_{room.variant}";

                if (!requiredKeys.Contains(key))
                    continue;

                if (seenDefaults.Contains(key))
                    continue;

                if (!PassesCurrentFilters(room))
                    continue;

                if (!IsDefaultRoomVisible(room))
                    continue;

                seenDefaults.Add(key);
                defaults.Add(room);
            }

            defaults.Sort((a, b) =>
                GetDefaultTableSortOrder(a).CompareTo(GetDefaultTableSortOrder(b))
            );

            // 2. Collect custom/player-created waiting tables, keeping a table
            //    that *I* created at the very top of the list. Tables I merely
            //    joined (created by someone else) keep their natural position.
            var myCreatedRooms = new System.Collections.Generic.List<Room>();
            var otherCustomRooms = new System.Collections.Generic.List<Room>();

            foreach (var room in rooms)
            {
                if (room == null)
                    continue;

                if (room.isDefaultTable)
                    continue;

                if (!PassesCurrentFilters(room))
                    continue;

                if (!ShouldShowCustomRoom(room))
                    continue;

                if (IsMyCreatedTable(room))
                    myCreatedRooms.Add(room);
                else
                    otherCustomRooms.Add(room);
            }

            // My created table(s) first, then defaults, then everyone else's.
            result.AddRange(myCreatedRooms);
            result.AddRange(defaults);
            result.AddRange(otherCustomRooms);

            return result;
        }

        // A table counts as "mine" only when I created/own it (host/owner),
        // not when I simply took a seat at someone else's table.
        private bool IsMyCreatedTable(Room room)
        {
            if (room == null || room.isDefaultTable)
                return false;

            string myUserId = GetLocalUserId();

            if (string.IsNullOrEmpty(myUserId))
                return false;

            return room.tableOwnerUserId == myUserId || room.hostId == myUserId;
        }
        private int GetDefaultTableSortOrder(Room room)
        {
            if (room == null)
                return 999;

            if (room.mode == "CLASSIC" && room.variant == "ONE_VS_ONE")
                return 0;

            if (room.mode == "PROFESSIONAL" && room.variant == "ONE_VS_ONE")
                return 1;

            if (room.mode == "CLASSIC" && room.variant == "TWO_VS_TWO")
                return 2;

            if (room.mode == "PROFESSIONAL" && room.variant == "TWO_VS_TWO")
                return 3;

            return 999;
        }

        private bool ShouldShowCustomRoom(Room room)
        {
            if (room == null)
                return false;

            // Only joinable custom rooms should appear in lobby.
            if (room.status != "WAITING")
                return false;

            // Use the MOST GENEROUS occupancy signal available. GET /rooms
            // sometimes reports currentPlayers=0 for a table that was JUST seated
            // (the seat write and the list read race on the server), which made a
            // freshly-seated custom table flicker in and out on other devices.
            // The seatList reflects the actual CONNECTED occupants, so take the
            // max of the two — a table with a real connected occupant stays
            // visible even while currentPlayers momentarily lags.
            int seated = Mathf.Max(room.currentPlayers, CountConnectedOccupiedSeats(room));

            if (room.maxPlayers > 0 && seated >= room.maxPlayers)
                return false;

            // Hide genuinely-empty custom rooms (no connected occupant by EITHER
            // signal). The isConnected check keeps stale/abandoned rooms hidden.
            if (seated <= 0)
                return false;

            return true;
        }

        // Counts seats that are BOTH occupied and connected, from the room's
        // seatList. A tolerant occupancy signal that doesn't flicker the way the
        // server's currentPlayers count can right after a seat change.
        private int CountConnectedOccupiedSeats(Room room)
        {
            if (room == null || room.seatList == null)
                return 0;

            int count = 0;

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                bool occupied =
                    !string.IsNullOrEmpty(seat.userId) ||
                    !string.IsNullOrEmpty(seat.playerId);

                if (occupied && seat.isConnected)
                    count++;
            }

            return count;
        }
        private bool IsDefaultRoomVisible(Room room)
        {
            if (room == null)
                return false;

            if (room.status == "EMPTY")
                return true;

            if (room.status != "WAITING")
                return false;

            // Show waiting default table only if it has an available seat.
            if (room.maxPlayers > 0 && room.currentPlayers >= room.maxPlayers)
                return false;

            if (room.seatList == null || room.seatList.Length == 0)
                return true;

            string myUserId = GetLocalUserId();

            bool hasMySeat = false;

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                if (!seat.isConnected)
                    continue;

                if (!string.IsNullOrEmpty(myUserId) &&
                    (seat.userId == myUserId || seat.playerId == myUserId))
                {
                    hasMySeat = true;
                    break;
                }
            }

            // Show if I am already seated there, or if the table still has empty seat.
            return hasMySeat || room.currentPlayers < room.maxPlayers;
        }



        private bool PassesCurrentFilters(Room room)
        {
            if (room == null)
                return false;

            if (!string.IsNullOrEmpty(_modeFilter) && room.mode != _modeFilter)
                return false;

            if (!string.IsNullOrEmpty(_variantFilter) && room.variant != _variantFilter)
                return false;

            return true;
        }

        private void ClearFilters()
        {
            _modeFilter = null;
            _variantFilter = null;
            UpdateFilterButtonVisuals();
            RefreshTables();
        }

        private void SetModeFilter(string mode)
        {
            _modeFilter = _modeFilter == mode ? null : mode;
            UpdateFilterButtonVisuals();
            RefreshTables();
        }

        private void SetVariantFilter(string variant)
        {
            _variantFilter = _variantFilter == variant ? null : variant;
            UpdateFilterButtonVisuals();
            RefreshTables();
        }

        private void UpdateFilterButtonVisuals()
        {
            HighlightButton(FilterAllButton, string.IsNullOrEmpty(_modeFilter) && string.IsNullOrEmpty(_variantFilter));
            HighlightButton(FilterClassicButton, _modeFilter == "CLASSIC");
            HighlightButton(FilterProfessionalButton, _modeFilter == "PROFESSIONAL");
            HighlightButton(FilterOneVsOneButton, _variantFilter == "ONE_VS_ONE");
            HighlightButton(FilterTwoVsTwoButton, _variantFilter == "TWO_VS_TWO");
        }

        private void CreateTableFromMenu()
        {
            string mode = GetSelectedMode();
            string variant = GetSelectedVariant();

            int turnDuration = ReadInt(TurnDurationInput, DefaultTurnDuration);
            int entryFee = ReadInt(EntryFeeInput, DefaultEntryFeeCoins);
            int minLevel = ReadInt(MinLevelInput, DefaultMinLevel);
            int minPoints = ReadInt(MinPointsInput, DefaultMinPoints);

            CreateTable(mode, variant, turnDuration, entryFee, minLevel, minPoints);
        }

        private string GetSelectedMode()
        {
            if (ModeDropdown == null)
                return "CLASSIC";

            return ModeDropdown.value == 1 ? "PROFESSIONAL" : "CLASSIC";
        }

        private string GetSelectedVariant()
        {
            if (VariantDropdown == null)
                return "ONE_VS_ONE";

            return VariantDropdown.value == 1 ? "TWO_VS_TWO" : "ONE_VS_ONE";
        }

        private int ReadInt(TMP_InputField input, int fallback)
        {
            if (input == null)
                return fallback;

            if (int.TryParse(input.text, out int value))
                return Mathf.Max(0, value);

            return fallback;
        }

        private async void CreateTable(
    string mode,
    string variant,
    int turnDuration,
    int entryFeeCoins,
    int minLevel,
    int minPoints)
        {
            if (_busy)
                return;

            _busy = true;
            SetButtonsInteractable(false);
            StopWaitingForGame();

            SetStatus($"Creating {PrettyMode(mode)} {PrettyVariant(variant)} table...");

            try
            {
                if (RoomManager.Instance.CurrentRoom != null)
                    await RoomManager.Instance.LeaveRoomAsync();

                var room = await RoomManager.Instance.CreateRoomAsync(new CreateRoomRequest
                {
                    mode = mode,
                    variant = variant,
                    turnDuration = turnDuration,
                    entryFeeCoins = entryFeeCoins,
                    minLevel = minLevel,

                    // Do not use game points here.
                    // This is only minimum user/player points requirement.
                     minPoints = 0,

                    // IMPORTANT: send the match target score from every table
                    // creation path. If this is omitted, the backend can fall
                    // back to a single-round / one-match default, which looks
                    // like the game auto-returns to lobby after one match.
                    //targetScore = 500
                });

                if (room == null)
                {
                    StopWaitingForGame();
                    SetStatus("Create table failed.");
                    _busy = false;
                    SetButtonsInteractable(true);
                    RefreshTables();
                    return;
                }

                CloseCreateMenu();

                SetStatus(
                    $"Table created: {PrettyMode(mode)} {PrettyVariant(variant)}\n" +
                    $"Waiting for players. Room: {ShortId(room.id)}"
                );

                _waitingRoomId = room.id;
                StartWaitingForGame(room.id);

                _busy = false;
                SetButtonsInteractable(true);
                StartCoroutine(DelayedRefresh(0.5f));
            }
            catch (System.Exception ex)
            {
                // Debug.LogError($"[TableLobbyUI] CreateTable failed: {ex}");

                StopWaitingForGame();
                SetStatus("Create table failed.");

                _busy = false;
                SetButtonsInteractable(true);
                RefreshTables();
            }
        }

        public async void JoinSeat(Room room, int seatIndex)
        {
            if (_busy || room == null)
                return;

            if (RoomManager.Instance == null)
            {
                SetStatus("Room manager is not ready.");
                return;
            }

            string targetRoomId = room.id;

            if (string.IsNullOrEmpty(targetRoomId))
            {
                SetStatus("Invalid table.");
                return;
            }

            _busy = true;
            SetButtonsInteractable(false);

            try
            {
                SetStatus("Checking latest table state...");

                Room freshRoom = null;
                bool fetchDone = false;

                FetchRoom(targetRoomId, r =>
                {
                    freshRoom = r;
                    fetchDone = true;
                });

                while (!fetchDone)
                    await System.Threading.Tasks.Task.Yield();

                if (freshRoom == null)
                {
                    SetStatus("Table no longer exists. Refreshing...");
                    _busy = false;
                    SetButtonsInteractable(true);
                    RefreshTables();
                    return;
                }

                bool hasGameId = !string.IsNullOrEmpty(freshRoom.gameId);

                bool fullOrStarted =
                    freshRoom.status == "FULL" ||
                    freshRoom.status == "READY" ||
                    freshRoom.status == "STARTING" ||
                    freshRoom.status == "IN_PROGRESS" ||
                    hasGameId ||
                    (freshRoom.maxPlayers > 0 && freshRoom.currentPlayers >= freshRoom.maxPlayers);

                if (hasGameId)
                {
                    LaunchGameOnce(freshRoom.gameId, freshRoom.variant);
                    return;
                }

                if (fullOrStarted)
                {
                    SetStatus("This table is already full or starting.");
                    _busy = false;
                    SetButtonsInteractable(true);
                    RefreshTables();
                    return;
                }

                if (IsSeatOccupiedBySomeoneElse(freshRoom, seatIndex))
                {
                    SetStatus("That seat is already occupied.");
                    _busy = false;
                    SetButtonsInteractable(true);
                    RefreshTables();
                    return;
                }

                int mySeatInThisRoom = GetMyConnectedSeatIndexInRoom(freshRoom);

                bool ok;

                if (mySeatInThisRoom >= 0)
                {
                    if (mySeatInThisRoom == seatIndex)
                    {
                        // Tapping the seat I'm already in removes me from it (unseat).
                        SetStatus($"Leaving seat {seatIndex}...");

                        StopWaitingForGame();

                        freshRoom.seatIndex = seatIndex;
                        freshRoom.teamId = GetTeamIdForSeat(freshRoom, seatIndex);

                        // Adopt so LeaveRoomAsync targets this exact room.
                        RoomManager.Instance.AdoptLobbyRoom(freshRoom, notify: false);

                        await RoomManager.Instance.LeaveRoomAsync();

                        _busy = false;
                        SetButtonsInteractable(true);
                        RefreshTables();
                        return;
                    }

                    SetStatus($"Switching from seat {mySeatInThisRoom} to seat {seatIndex}...");
                    ok = await RoomManager.Instance.SwitchSeatAsync(targetRoomId, seatIndex);

                    if (!ok)
                    {
                        // Debug.LogWarning("[TableLobbyUI] switch-seat failed. Trying join after lobby reset...");

                        await RoomManager.Instance.HardResetLobbySessionAsync();

                        ok = await RoomManager.Instance.JoinRoomAsync(targetRoomId, seatIndex);
                    }
                }
                else
                {
                    // Important:
                    // Clear this user's previous lobby seats before joining a different table.
                    if (RoomManager.Instance.CurrentRoom != null &&
                        RoomManager.Instance.CurrentRoom.id != targetRoomId)
                    {
                        await RoomManager.Instance.HardResetLobbySessionAsync();
                    }

                    SetStatus($"Joining seat {seatIndex}...");
                    ok = await RoomManager.Instance.JoinRoomAsync(targetRoomId, seatIndex);
                }

                if (!ok)
                {
                    SetStatus("Seat action failed. Refreshing lobby...");
                    _busy = false;
                    SetButtonsInteractable(true);
                    RefreshTables();
                    return;
                }

                Room joinedRoom = RoomManager.Instance.CurrentRoom;

                if (joinedRoom == null || joinedRoom.id != targetRoomId)
                {
                    joinedRoom = freshRoom;
                    joinedRoom.seatIndex = seatIndex;
                    joinedRoom.teamId = GetTeamIdForSeat(joinedRoom, seatIndex);
                    RoomManager.Instance.AdoptLobbyRoom(joinedRoom, notify: false);
                }

                _waitingRoomId = targetRoomId;
                StartWaitingForGame(targetRoomId);

                bool joinedHasGameId = !string.IsNullOrEmpty(joinedRoom.gameId);

                bool joinedFullOrReady =
                    joinedRoom.status == "FULL" ||
                    joinedRoom.status == "READY" ||
                    joinedRoom.status == "STARTING" ||
                    joinedRoom.status == "IN_PROGRESS" ||
                    (joinedRoom.maxPlayers > 0 && joinedRoom.currentPlayers >= joinedRoom.maxPlayers);

                if (joinedHasGameId)
                {
                    LaunchGameOnce(joinedRoom.gameId, joinedRoom.variant);
                    return;
                }

                if (joinedFullOrReady)
                {
                    SetStatus(
                        $"Table is full. Waiting for server to create gameId...\n" +
                        $"{joinedRoom.currentPlayers}/{joinedRoom.maxPlayers} seated"
                    );

                    _busy = false;
                    SetButtonsInteractable(true);
                    return;
                }

                SetStatus(
                    $"Sitting in seat {seatIndex}. Waiting for table to fill...\n" +
                    $"{joinedRoom.currentPlayers}/{joinedRoom.maxPlayers} seated"
                );

                _busy = false;
                SetButtonsInteractable(true);

                StartCoroutine(DelayedRefresh(0.5f));
            }
            catch (System.Exception ex)
            {
                // Debug.LogError($"[TableLobbyUI] JoinSeat failed: {ex}");
                SetStatus($"Seat action failed: {ex.Message}");

                _busy = false;
                SetButtonsInteractable(true);
                RefreshTables();
            }
        }
        private int GetMyConnectedSeatIndexInRoom(Room room)
        {
            if (room == null || room.seatList == null)
                return -1;

            string myUserId = GetLocalUserId();

            if (string.IsNullOrEmpty(myUserId))
                return -1;

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                bool mine =
                    seat.userId == myUserId ||
                    seat.playerId == myUserId;

                if (!mine)
                    continue;

                // Only count actually connected seats.
                // Disconnected stale seats must not cause switch-seat.
                if (!seat.isConnected)
                    continue;

                return seat.seatIndex;
            }

            return -1;
        }
        private void FinishSeatAction(bool refreshNow)
        {
            _busy = false;
            SetButtonsInteractable(true);

            if (refreshNow)
                StartCoroutine(DelayedRefresh(0.5f));
        }
        private void AdoptRoomAsMine(Room room, int seatIndex)
        {
            if (room == null)
                return;

            room.seatIndex = seatIndex;
            room.teamId = GetTeamIdForSeat(room, seatIndex);

            RoomManager.Instance.AdoptLobbyRoom(room);

            // Debug.Log(
            //     $"[TableLobbyUI] Adopted my lobby seat room={room.id} " +
            //     $"seat={seatIndex} team={room.teamId}"
            // );
        }

        private void RenderOrUpdateSingleRoom(Room room)
        {
            if (room == null || string.IsNullOrEmpty(room.id))
                return;

            if (_tableCardsByRoomId != null &&
                _tableCardsByRoomId.TryGetValue(room.id, out var card) &&
                card != null)
            {
                card.Populate(room, this);
                return;
            }

            RefreshTables();
        }
        private string GetTeamIdForSeat(Room room, int seatIndex)
        {
            if (room == null || room.seatList == null)
                return "";

            foreach (var seat in room.seatList)
            {
                if (seat == null)
                    continue;

                if (seat.seatIndex == seatIndex)
                    return seat.teamId ?? "";
            }

            return "";
        }
        private IEnumerator RefreshTablesDelayed(float delay)
        {
            yield return new WaitForSeconds(delay);

            if (!_busy)
                RefreshTables();
        }


        public async void LeaveCurrentTable()
        {
            if (_busy)
                return;

            if (RoomManager.Instance == null || RoomManager.Instance.CurrentRoom == null)
            {
                SetStatus("You are not seated at any table.");
                return;
            }

            _busy = true;
            SetButtonsInteractable(false);

            string roomId = RoomManager.Instance.CurrentRoom.id;
            SetStatus($"Leaving table {ShortId(roomId)}...");

            await RoomManager.Instance.LeaveRoomAsync();

            _waitingRoomId = null;

            if (_pollGameLoop != null)
            {
                StopCoroutine(_pollGameLoop);
                _pollGameLoop = null;
            }

            _busy = false;
            SetButtonsInteractable(true);
            RefreshTables();
        }
        private void StopWaitingForGame()
        {
            _waitingRoomId = null;

            if (_pollGameLoop != null)
            {
                StopCoroutine(_pollGameLoop);
                _pollGameLoop = null;
            }
        }
        private void StartWaitingForGame(string roomId)
        {
            if (_loadingGame)
                return;

            if (string.IsNullOrEmpty(roomId))
                return;

            if (_waitingRoomId == roomId && _pollGameLoop != null)
                return;

            _waitingRoomId = roomId;

            if (_pollGameLoop != null)
            {
                StopCoroutine(_pollGameLoop);
                _pollGameLoop = null;
            }

            _pollGameLoop = StartCoroutine(PollForGameStart(roomId));
        }

        private IEnumerator PollForGameStart(string roomId)
        {
            // Poll slowly while waiting for players, then fast once the table is
            // full so the FIRST-seated player launches into the game as soon as
            // the server creates the gameId (instead of having to re-tap a seat).
            var slowWait = new WaitForSecondsRealtime(1.5f);
            var fastWait = new WaitForSecondsRealtime(0.4f);
            int fullWithoutGameIdCount = 0;
            int consecutiveMissingFetches = 0;

            while (!string.IsNullOrEmpty(roomId) && _waitingRoomId == roomId)
            {
                yield return fullWithoutGameIdCount > 0 ? fastWait : slowWait;

                Room fresh = null;
                bool done = false;

                FetchRoom(roomId, r =>
                {
                    fresh = r;
                    done = true;
                });

                yield return new WaitUntil(() => done);

                if (fresh == null)
                {
                    // The room can briefly vanish from GET /rooms/{id} at the exact
                    // moment the server is creating the game. Don't abandon the
                    // wait on the first miss — the gameId usually appears a beat
                    // later. Only give up after several consecutive misses.
                    consecutiveMissingFetches++;

                    if (consecutiveMissingFetches < 4)
                        continue;

                    // Debug.LogWarning($"[TableLobbyUI] Waiting room no longer exists: {roomId}");

                    if (_waitingRoomId == roomId)
                        StopWaitingForGame();

                    SetStatus("Table no longer exists. Refreshing lobby.");
                    RefreshTables();
                    yield break;
                }

                consecutiveMissingFetches = 0;

                bool hasGameId = !string.IsNullOrEmpty(fresh.gameId);

                bool fullOrReady =
                    fresh.status == "FULL" ||
                    fresh.status == "READY" ||
                    fresh.status == "STARTING" ||
                    fresh.status == "IN_PROGRESS" ||
                    (fresh.maxPlayers > 0 && fresh.currentPlayers >= fresh.maxPlayers);

                if (hasGameId)
                {
                    if (!_loadingGame)
                        LaunchGameOnce(fresh.gameId, fresh.variant);

                    yield break;
                }

                // Keep local room reference alive.
                int mySeat = GetMySeatIndex(fresh);
                if (mySeat >= 0)
                    AdoptRoomAsMine(fresh, mySeat);
                else if (RoomManager.Instance.CurrentRoom != null &&
                         RoomManager.Instance.CurrentRoom.id == fresh.id)
                    RoomManager.Instance.AdoptLobbyRoom(fresh);

                if (fullOrReady)
                {
                    fullWithoutGameIdCount++;

                    SetStatus(
                        $"Table is full. Waiting for server to create gameId...\n" +
                        $"{fresh.currentPlayers}/{fresh.maxPlayers} seated"
                    );

                    // Debug.LogWarning(
                    //     $"[TableLobbyUI] Room {fresh.id} full but gameId is null. " +
                    //     $"status={fresh.status} players={fresh.currentPlayers}/{fresh.maxPlayers} " +
                    //     $"waitCount={fullWithoutGameIdCount}"
                    // );

                    // Do not spam RefreshTables here.
                    // It can race with CurrentRoom tracking.
                    continue;
                }

                fullWithoutGameIdCount = 0;

                SetStatus(
                    $"Waiting for table to fill.\n" +
                    $"{fresh.currentPlayers}/{fresh.maxPlayers} seated"
                );
            }
        }

        private async void FetchRoom(string roomId, System.Action<Room> callback)
        {
            if (string.IsNullOrEmpty(roomId))
            {
                callback?.Invoke(null);
                return;
            }

            if (RoomManager.Instance == null || !RoomManager.Instance.IsInitialized)
            {
                callback?.Invoke(null);
                return;
            }

            Room room = await RoomManager.Instance.GetRoomAsync(roomId);
            callback?.Invoke(room);
        }

        private void OnRoomUpdated(Room updatedRoom)
        {
            if (_loadingGame)
                return;

            if (updatedRoom == null || string.IsNullOrEmpty(updatedRoom.id))
                return;

            bool isCurrentRoom =
                RoomManager.Instance != null &&
                RoomManager.Instance.CurrentRoom != null &&
                updatedRoom.id == RoomManager.Instance.CurrentRoom.id;

            bool isWaitingRoom =
                !string.IsNullOrEmpty(_waitingRoomId) &&
                updatedRoom.id == _waitingRoomId;

            if (!isCurrentRoom && !isWaitingRoom)
            {
                // Do not refresh immediately from every unrelated room:update.
                // This can spam /v1/rooms and make the lobby heavy.
                return;
            }

            bool hasGameId = !string.IsNullOrEmpty(updatedRoom.gameId);

            bool fullOrReady =
                updatedRoom.status == "FULL" ||
                updatedRoom.status == "READY" ||
                updatedRoom.status == "STARTING" ||
                updatedRoom.status == "IN_PROGRESS" ||
                (updatedRoom.maxPlayers > 0 &&
                 updatedRoom.currentPlayers >= updatedRoom.maxPlayers);

            // Keep CurrentRoom updated silently.
            if (RoomManager.Instance != null)
            {
                int mySeat = GetMySeatIndex(updatedRoom);

                if (mySeat >= 0)
                {
                    updatedRoom.seatIndex = mySeat;
                    updatedRoom.teamId = GetTeamIdForSeat(updatedRoom, mySeat);
                }

                RoomManager.Instance.AdoptLobbyRoom(updatedRoom, notify: false);
            }

            if (hasGameId)
            {
                LaunchGameOnce(updatedRoom.gameId, updatedRoom.variant);
                return;
            }

            if (fullOrReady)
            {
                SetStatus(
                    $"Table is full. Waiting for server to create gameId...\n" +
                    $"{updatedRoom.currentPlayers}/{updatedRoom.maxPlayers} seated"
                );

                // Debug.LogWarning(
                //     $"[TableLobbyUI] room:update full/ready but gameId is null. " +
                //     $"room={updatedRoom.id} status={updatedRoom.status}"
                // );

                StartWaitingForGame(updatedRoom.id);
                return;
            }

            SetStatus(
                $"Waiting for table to fill.\n" +
                $"{updatedRoom.currentPlayers}/{updatedRoom.maxPlayers} seated"
            );
        }

        private void OnGameStateReceived(GameState state)
        {
            if (state == null)
                return;

            string gameId = !string.IsNullOrEmpty(state.gameId) ? state.gameId : state.id;

            if (string.IsNullOrEmpty(gameId))
                return;

            if (RoomManager.Instance == null || RoomManager.Instance.CurrentRoom == null)
                return;

            string variant = RoomManager.Instance.CurrentRoom.variant;

            LaunchGameOnce(gameId, variant);
        }

        private void LaunchGameOnce(string gameId, string variant)
        {
            if (string.IsNullOrEmpty(gameId))
            {
                // Debug.LogWarning("[TableLobbyUI] LaunchGame blocked — gameId is empty.");
                return;
            }

            if (_loadingGame)
            {
                // Debug.LogWarning(
                //     $"[TableLobbyUI] LaunchGame ignored — already loading. " +
                //     $"current={_loadingGameId} requested={gameId}"
                // );
                return;
            }

            _loadingGame = true;
            _loadingGameId = gameId;
            _busy = true;

            // Debug.Log($"[TableLobbyUI] LaunchGame ONCE gameId={gameId} variant={variant}");

            SetStatus("Table full. Loading game...");
            SetButtonsInteractable(false);

            StopWaitingForGame();

            if (_refreshLoop != null)
            {
                StopCoroutine(_refreshLoop);
                _refreshLoop = null;
            }

            if (_scheduledRefreshCoroutine != null)
            {
                StopCoroutine(_scheduledRefreshCoroutine);
                _scheduledRefreshCoroutine = null;
            }

            if (_launchDelayCoroutine != null)
            {
                StopCoroutine(_launchDelayCoroutine);
                _launchDelayCoroutine = null;
            }

            _refreshQueued = false;
            _refreshInProgress = false;

            if (GameSocketClient.Instance != null)
            {
                GameSocketClient.Instance.OnRoomListUpdated -= OnSocketRoomListUpdated;
                GameSocketClient.Instance.UnsubscribeLobby();
            }

            if (RoomManager.Instance != null)
            {
                RoomManager.Instance.OnRoomListRefreshed -= OnRoomListRefreshed;
                RoomManager.Instance.OnRoomUpdated -= OnRoomUpdated;
                RoomManager.Instance.OnError -= OnRoomError;
            }

            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.OnStateUpdated -= OnGameStateReceived;

            string launchRulesMode = RoomManager.Instance != null && RoomManager.Instance.CurrentRoom != null
                ? RoomManager.Instance.CurrentRoom.mode
                : null;

            GameModeManager.SetMultiplayerMode(gameId, variant, launchRulesMode);

            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.StartGame(gameId);

            PlayerPrefs.SetString("activeGameId", gameId);
            PlayerPrefs.Save();

            SceneManager.LoadScene(GameSceneName);
        }
        private async void OnApplicationQuit()
        {
            await LeaveLobbySeatIfNeeded();
        }



        private async System.Threading.Tasks.Task LeaveLobbySeatIfNeeded()
        {
            if (_loadingGame)
                return;

            if (RoomManager.Instance == null || RoomManager.Instance.CurrentRoom == null)
                return;

            var room = RoomManager.Instance.CurrentRoom;

            if (room.status == "EMPTY" || room.status == "WAITING")
            {
                // Debug.Log($"[TableLobbyUI] Leaving lobby seat before quit/pause room={room.id}");
                await RoomManager.Instance.LeaveRoomAsync();
            }
        }

        private void OnSocketError(string error)
        {
            if (string.IsNullOrEmpty(error))
                return;

            bool roomNotFound =
                error.Contains("ROOM_JOIN_FAILED") ||
                error.Contains("Room not found") ||
                error.Contains("room not found");

            if (roomNotFound)
            {
                // Debug.LogWarning($"[TableLobbyUI] Socket room error handled: {error}");

                StopWaitingForGame();

                if (RoomManager.Instance != null)
                    RoomManager.Instance.ClearCurrentRoom();

                SetStatus("Room no longer exists. Lobby refreshed.");
                RefreshTables();
                return;
            }

            SetStatus($"Server error: {error}");
            RefreshTables();
        }

        private static bool IsAuthError(string error)
        {
            if (string.IsNullOrEmpty(error))
                return false;

            return error.Contains("401") ||
                   error.IndexOf("unauthor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   error.IndexOf("jwt", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   error.IndexOf("expired", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnRoomError(string error)
        {
            if (string.IsNullOrEmpty(error))
                return;

            // An expired/invalid session surfaces here as a 401/Unauthorized on the
            // room fetch. There is currently no token refresh, so the only recovery
            // is re-login — tell the user clearly instead of leaving a silent empty
            // list that "won't refresh whatever I do".
            if (IsAuthError(error))
            {
                SetStatus("Your session has expired. Please log out and log back in to load tables.");
                return;
            }

            if (error.Contains("POINTS_REQUIREMENT_NOT_MET"))
            {
                StopWaitingForGame();

                SetStatus(
                    "Create table failed: points requirement not met. " +
                    "Do not send dropdown game points as minPoints."
                );

                RefreshTables();
                return;
            }

            if (error.Contains("Room not found"))
            {
                StopWaitingForGame();

                if (RoomManager.Instance != null)
                    RoomManager.Instance.ClearCurrentRoom();

                SetStatus("Room no longer exists. Lobby refreshed.");
                RefreshTables();
                return;
            }

            SetStatus($"Room error: {error}");
        }

        private void SetButtonsInteractable(bool value)
        {
            if (OpenCreateMenuButton != null) OpenCreateMenuButton.interactable = value;
            if (CloseCreateMenuButton != null) CloseCreateMenuButton.interactable = value;
            if (CreateTableButton != null) CreateTableButton.interactable = value;
            if (RefreshButton != null) RefreshButton.interactable = value;

            if (FilterAllButton != null) FilterAllButton.interactable = value;
            if (FilterClassicButton != null) FilterClassicButton.interactable = value;
            if (FilterProfessionalButton != null) FilterProfessionalButton.interactable = value;
            if (FilterOneVsOneButton != null) FilterOneVsOneButton.interactable = value;
            if (FilterTwoVsTwoButton != null) FilterTwoVsTwoButton.interactable = value;
        }

        private void SetStatus(string message)
        {
            // Debug.Log($"[TableLobbyUI] {message}");

            if (StatusLabel != null)
                StatusLabel.text = message;
        }

        private static void HighlightButton(Button button, bool selected)
        {
            if (button == null)
                return;

            var colors = button.colors;
            colors.normalColor = selected ? Color.green : Color.white;
            colors.selectedColor = selected ? Color.green : Color.white;
            colors.highlightedColor = selected ? Color.green : new Color(0.9f, 0.9f, 0.9f);
            button.colors = colors;
        }

        private string PrettyMode(string mode)
        {
            return mode == "PROFESSIONAL" ? "Professional" : "Classic";
        }

        private string PrettyVariant(string variant)
        {
            return variant == "TWO_VS_TWO" ? "2v2" : "1v1";
        }

        private string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id))
                return "";

            return id.Length <= 8 ? id : id.Substring(0, 8);
        }
    }
}