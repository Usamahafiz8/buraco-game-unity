using System.Collections;
using Game.Managers;
using Game.Models;
using Game.WebSocket;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.UI
{
    public class QuickMatchUI : MonoBehaviour
    {
        [Header("Buttons")]
        public Button CreateMatchButton;              // seat 0, team 1
        public Button JoinMatchButton;                // seat 2, team 1 partner
        public Button JoinPlayer3OpponentButton;      // seat 1, team 2 right opponent
        public Button JoinPlayer4OpponentButton;      // seat 3, team 2 left opponent

        [Header("Status")]
        public TMPro.TMP_Text StatusLabel;

        [Header("Scene")]
        public string GameSceneName = "Game";

        [Header("2v2 Testing")]
        public string Mode = "CLASSIC";
        public string Variant = "TWO_VS_TWO";
        public int TurnDuration = 25;
        public int EntryFeeCoins = 0;
        public int MinLevel = 0;
        public int MinPoints = 0;

        private bool _busy = false;

        private const int SeatCreator = 0;
        private const int SeatRightOpponent = 1;
        private const int SeatPartner = 2;
        private const int SeatLeftOpponent = 3;

        private void Start()
        {
            CreateMatchButton?.onClick.AddListener(OnCreateMatch);
            JoinMatchButton?.onClick.AddListener(OnJoinAsPartner);
            JoinPlayer3OpponentButton?.onClick.AddListener(OnJoinAsRightOpponent);
            JoinPlayer4OpponentButton?.onClick.AddListener(OnJoinAsLeftOpponent);

            if (GameSocketClient.Instance != null)
                GameSocketClient.Instance.OnError += OnSocketError;
        }

        private void OnDestroy()
        {
            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.OnStateUpdated -= OnGameStateReceived;

            if (GameSocketClient.Instance != null)
                GameSocketClient.Instance.OnError -= OnSocketError;
        }

        private void OnSocketError(string error)
        {
            if (!_busy) return;

            SetStatus($"SERVER ERROR:\n{error}");
            StopAllCoroutines();
            SetBusy(false);
        }

        private async void OnCreateMatch()
        {
            if (_busy) return;

            SetBusy(true);
            SetStatus("Creating 2v2 match as Player 1 / seat 0 / team 1...");

            if (RoomManager.Instance.CurrentRoom != null)
                await RoomManager.Instance.LeaveRoomAsync();

            var room = await RoomManager.Instance.CreateRoomAsync(new CreateRoomRequest
            {
                mode = Mode,
                variant = Variant,
                turnDuration = TurnDuration,
                entryFeeCoins = EntryFeeCoins,
                minLevel = MinLevel,
                minPoints = MinPoints
            });

            if (room == null)
            {
                SetStatus("Failed to create 2v2 match.");
                SetBusy(false);
                return;
            }

            SetStatus(
                $"2v2 room created.\n" +
                $"You are Player 1 / seat 0 / team 1.\n" +
                $"Room: {ShortId(room.id)}"
            );

            SubscribeAndPoll(room.id);
        }

        private void OnJoinAsPartner()
        {
            JoinOpenTwoVsTwoRoomAtSeat(
                SeatPartner,
                "Joining as Player 2 / partner / seat 2 / team 1..."
            );
        }

        private void OnJoinAsRightOpponent()
        {
            JoinOpenTwoVsTwoRoomAtSeat(
                SeatRightOpponent,
                "Joining as Player 3 / right opponent / seat 1 / team 2..."
            );
        }

        private void OnJoinAsLeftOpponent()
        {
            JoinOpenTwoVsTwoRoomAtSeat(
                SeatLeftOpponent,
                "Joining as Player 4 / left opponent / seat 3 / team 2..."
            );
        }

        private async void JoinOpenTwoVsTwoRoomAtSeat(int requestedSeatIndex, string status)
        {
            if (_busy) return;

            SetBusy(true);
            SetStatus(status);

            if (RoomManager.Instance.CurrentRoom != null)
                await RoomManager.Instance.LeaveRoomAsync();

            await RoomManager.Instance.RefreshRoomsAsync(null, Variant);

            string targetRoomId = null;

            foreach (var room in RoomManager.Instance.RoomList)
            {
                if (room == null) continue;

                bool joinable =
                    room.variant == Variant &&
                    room.status == "WAITING" &&
                    room.currentPlayers < room.maxPlayers;

                if (!joinable)
                    continue;

                targetRoomId = room.id;
                break;
            }

            if (string.IsNullOrEmpty(targetRoomId))
            {
                SetStatus("No open 2v2 room found.\nAsk Player 1 to press Create Match first.");
                SetBusy(false);
                return;
            }

            SetStatus($"Joining room {ShortId(targetRoomId)} at seat {requestedSeatIndex}...");

            bool ok = await RoomManager.Instance.JoinRoomAsync(targetRoomId, requestedSeatIndex);

            if (!ok)
            {
                SetStatus(
                    $"Failed to join seat {requestedSeatIndex}.\n\n" +
                    $"Possible backend errors:\n" +
                    $"- SEAT_TAKEN\n" +
                    $"- ROOM_FULL\n" +
                    $"- ALREADY_IN_ROOM\n" +
                    $"- SEAT_SELECTION_NOT_SUPPORTED_FOR_1V1"
                );

                SetBusy(false);
                return;
            }

            SetStatus($"Joined seat {requestedSeatIndex}. Waiting for game to start...");
            SubscribeAndPoll(targetRoomId);
        }

        private void SubscribeAndPoll(string roomId)
        {
            if (GameSyncManager.Instance != null)
            {
                GameSyncManager.Instance.OnStateUpdated -= OnGameStateReceived;
                GameSyncManager.Instance.OnStateUpdated += OnGameStateReceived;
            }

            StopAllCoroutines();
            StartCoroutine(PollForGame(roomId));
        }

        private IEnumerator PollForGame(string roomId)
        {
            var wait = new WaitForSeconds(2f);

            for (int attempt = 0; attempt < 30; attempt++)
            {
                yield return wait;

                bool socketOk = GameSocketClient.Instance?.IsConnected ?? false;

                SetStatus(
                    $"Waiting for 2v2 game...\n" +
                    $"poll {attempt + 1}/30 socket:{(socketOk ? "✓" : "✗")}"
                );

                Room fresh = null;
                bool done = false;

                FetchRoom(roomId, r =>
                {
                    fresh = r;
                    done = true;
                });

                yield return new WaitUntil(() => done);

                if (fresh == null)
                    continue;

                bool gameStarted =
                    !string.IsNullOrEmpty(fresh.gameId) ||
                    fresh.status == "STARTING" ||
                    fresh.status == "IN_PROGRESS";

                if (gameStarted)
                {
                    LaunchGame(fresh.gameId, fresh.variant);
                    yield break;
                }
            }

            SetStatus("No 2v2 game started after 60 seconds.\nCheck backend room start logic.");
            SetBusy(false);
        }

        private async void FetchRoom(string roomId, System.Action<Room> callback)
        {
            Room room = await RoomManager.Instance.GetRoomAsync(roomId);
            callback?.Invoke(room);
        }

        private void OnGameStateReceived(GameState state)
        {
            if (state == null)
                return;

            string gameId = !string.IsNullOrEmpty(state.gameId) ? state.gameId : state.id;

            if (string.IsNullOrEmpty(gameId))
                return;

            var room = RoomManager.Instance.CurrentRoom;

            bool roomReady =
                room == null ||
                room.status == "FULL" ||
                room.status == "STARTING" ||
                room.status == "IN_PROGRESS" ||
                room.currentPlayers >= room.maxPlayers;

            if (!roomReady)
                return;

            Debug.Log($"[QuickMatchUI] Game state received via socket — gameId={gameId}");

            LaunchGame(gameId, room?.variant ?? Variant);
        }

        private void LaunchGame(string gameId, string variant)
        {
            if (string.IsNullOrEmpty(gameId))
            {
                SetStatus("Game is starting, but gameId is missing. Check backend room payload.");
                return;
            }

            StopAllCoroutines();

            if (GameSyncManager.Instance != null)
                GameSyncManager.Instance.OnStateUpdated -= OnGameStateReceived;

            SetStatus("2v2 match found! Loading game...");

            string launchRulesMode = RoomManager.Instance != null && RoomManager.Instance.CurrentRoom != null
                ? RoomManager.Instance.CurrentRoom.mode
                : Mode;

            GameModeManager.SetMultiplayerMode(gameId, variant ?? Variant, launchRulesMode);
            GameSyncManager.Instance?.StartGame(gameId);

            SceneManager.LoadScene(GameSceneName);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;

            if (CreateMatchButton != null)
                CreateMatchButton.interactable = !busy;

            if (JoinMatchButton != null)
                JoinMatchButton.interactable = !busy;

            if (JoinPlayer3OpponentButton != null)
                JoinPlayer3OpponentButton.interactable = !busy;

            if (JoinPlayer4OpponentButton != null)
                JoinPlayer4OpponentButton.interactable = !busy;
        }

        private void SetStatus(string message)
        {
            Debug.Log($"[QuickMatchUI] {message}");

            if (StatusLabel != null)
                StatusLabel.text = message;
        }

        private string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id))
                return "";

            return id.Length <= 8 ? id : id.Substring(0, 8);
        }
    }
}