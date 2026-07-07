using System;
using System.Threading.Tasks;
using Game.API;
using Game.Models;
using UnityEngine;

namespace Game.Managers
{
    /// <summary>
    /// Handles room creation, listing, joining and leaving.
    /// Access via RoomManager.Instance.
    /// </summary>
    public class RoomManager : MonoBehaviour
    {
        public static RoomManager Instance { get; private set; }

        public Room CurrentRoom { get; private set; }
        public Room[] RoomList { get; private set; } = new Room[0];
        public bool IsInitialized => _api != null;
        public event Action<Room> OnRoomJoined;
        public event Action<Room[]> OnRoomListRefreshed;
        public event Action<Room> OnRoomUpdated;
        public event Action<string> OnError;

        private GameAPIClient _api;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        public void Init(GameAPIClient api)
        {
            _api = api;

            // if (_api == null)
            //     Debug.LogError("[RoomManager] Init called with NULL API");
            // else
            //     Debug.Log("[RoomManager] Initialized with GameAPIClient");
        }

        // ── Room list ─────────────────────────────────────────────────────────

        public async Task RefreshRoomsAsync(string mode = null, string variant = null)
        {
            if (_api == null)
            {
                // Debug.LogWarning(
                //     "[RoomManager] RefreshRoomsAsync ignored — API is NULL. " +
                //     "GameNetworkManager has not initialized RoomManager yet, or there are duplicate managers."
                // );

                OnError?.Invoke("Room manager is not ready yet.");
                return;
            }

            var result = await _api.GetRoomsAsync(mode, variant);

            if (!result.IsSuccess)
            {
                // Debug.LogWarning($"[RoomManager] Refresh rooms failed: {result.ErrorMessage}");
                OnError?.Invoke(result.ErrorMessage);
                return;
            }

            RoomList = result.Data != null && result.Data.rooms != null
                ? result.Data.rooms
                : new Room[0];

            // Debug.Log($"[RoomManager] Fetched {RoomList.Length} rooms");
            OnRoomListRefreshed?.Invoke(RoomList);
        }

        // ── Create ────────────────────────────────────────────────────────────

        public async Task<Room> CreateRoomAsync(CreateRoomRequest req)
        {
            // Leave any existing room first so the server removes this player
            // from the old socket channel before they join the new one.
            if (CurrentRoom != null)
            {
                // Debug.Log($"[RoomManager] Leaving room {CurrentRoom.id} before creating new one");
                await LeaveRoomAsync();
            }

            // Debug.Log($"[RoomManager] Creating room mode={req.mode} variant={req.variant}");
            var result = await _api.CreateRoomAsync(req);

            if (!result.IsSuccess)
            {
                // Debug.LogWarning($"[RoomManager] Create room failed: {result.ErrorMessage}");
                OnError?.Invoke(result.ErrorMessage);
                return null;
            }

            CurrentRoom = result.Data;
            // Debug.Log($"[RoomManager] Room created: {CurrentRoom.id}");
            OnRoomJoined?.Invoke(CurrentRoom);
            return CurrentRoom;
        }

        // ── Join ──────────────────────────────────────────────────────────────

        public async Task<bool> JoinRoomAsync(string roomId)
        {
            return await JoinRoomAsync(roomId, null);
        }

        public async Task<bool> JoinRoomAsync(string roomId, int? requestedSeatIndex)
        {
            // Debug.Log(
            //     requestedSeatIndex.HasValue
            //         ? $"[RoomManager] Joining room {roomId} requestedSeat={requestedSeatIndex.Value}"
            //         : $"[RoomManager] Joining room {roomId}"
            // );

            bool joined = requestedSeatIndex.HasValue
                ? await _api.JoinRoomAsync(roomId, requestedSeatIndex.Value)
                : await _api.JoinRoomAsync(roomId);

            if (!joined)
            {
                // Debug.LogWarning($"[RoomManager] Join room {roomId} failed");
                OnError?.Invoke("Failed to join room");
                return false;
            }

            var roomResult = await _api.GetRoomAsync(roomId);

            if (roomResult.IsSuccess)
            {
                CurrentRoom = roomResult.Data;

                if (requestedSeatIndex.HasValue)
                {
                    CurrentRoom.seatIndex = requestedSeatIndex.Value;

                    if (CurrentRoom.seatList != null)
                    {
                        foreach (var seat in CurrentRoom.seatList)
                        {
                            if (seat != null && seat.seatIndex == requestedSeatIndex.Value)
                            {
                                CurrentRoom.teamId = seat.teamId;
                                break;
                            }
                        }
                    }
                }

                OnRoomJoined?.Invoke(CurrentRoom);
                OnRoomUpdated?.Invoke(CurrentRoom);

                // Debug.Log($"[RoomManager] Joined room {roomId}");
            }

            return true;
        }
        public void AdoptLobbyRoom(Room room, bool notify = false)
        {
            if (room == null)
                return;

            bool roomChanged =
                CurrentRoom == null ||
                CurrentRoom.id != room.id;

            CurrentRoom = room;

            // Debug.Log(
            //     $"[RoomManager] Adopted lobby room {room.id} " +
            //     $"seat={room.seatIndex} team={room.teamId} notify={notify}"
            // );

            // IMPORTANT:
            // Do NOT notify by default.
            // TableLobbyUI calls AdoptLobbyRoom while handling OnRoomUpdated/OnRoomListRefreshed.
            // If this fires OnRoomUpdated again, Unity can enter a recursive loop and freeze.
            if (notify)
                OnRoomUpdated?.Invoke(CurrentRoom);

            if (roomChanged)
                OnRoomJoined?.Invoke(CurrentRoom);
        }

        public async System.Threading.Tasks.Task HardResetLobbySessionAsync()
        {
            // Debug.Log("[RoomManager] HardResetLobbySessionAsync");

            string oldRoomId = CurrentRoom?.id;

            if (!string.IsNullOrEmpty(oldRoomId) && Game.WebSocket.GameSocketClient.Instance != null)
                Game.WebSocket.GameSocketClient.Instance.LeaveRoom(oldRoomId);

            CurrentRoom = null;

            try
            {
                await LeaveAllLobbyRoomsAsync();
            }
            catch (System.Exception ex)
            {
                // Debug.LogWarning($"[RoomManager] LeaveAllLobbyRoomsAsync during hard reset failed: {ex.Message}");
            }
        }


        // ── Get single room ───────────────────────────────────────────────────

        public async Task<Room> GetRoomAsync(string roomId)
        {
            var result = await _api.GetRoomAsync(roomId);
            return result.IsSuccess ? result.Data : null;
        }
        public void ClearCurrentRoom()
        {
            // if (CurrentRoom != null)
            //     Debug.Log($"[RoomManager] Clearing current room {CurrentRoom.id}");

            CurrentRoom = null;
        }
        // ── Leave ─────────────────────────────────────────────────────────────

        public async Task LeaveRoomAsync()
        {
            if (CurrentRoom == null) return;
            var leftId = CurrentRoom.id;

            // Emit socket leave BEFORE nulling CurrentRoom so the server removes
            // this player from the correct socket channel immediately.
            Game.WebSocket.GameSocketClient.Instance?.LeaveRoom(leftId);

            await _api.LeaveRoomAsync(leftId);
            // Debug.Log($"[RoomManager] Left room {leftId}");
            CurrentRoom = null;
            //Game.UI.TablePrefabUI.OnLocalPlayerLeftRoom?.Invoke(leftId);
        }

        // ── State update from WebSocket ───────────────────────────────────────

        public void HandleRoomUpdate(Room updatedRoom)
        {
            if (CurrentRoom != null && CurrentRoom.id == updatedRoom.id)
                CurrentRoom = updatedRoom;

            OnRoomUpdated?.Invoke(updatedRoom);
        }
        public async Task<bool> SwitchSeatAsync(string roomId, int requestedSeatIndex)
        {
            if (_api == null)
            {
                // Debug.LogWarning("[RoomManager] SwitchSeatAsync failed — API is NULL");
                OnError?.Invoke("Room manager is not ready.");
                return false;
            }

            // Debug.Log($"[RoomManager] Switching seat room={roomId} requestedSeat={requestedSeatIndex}");

            bool switched = await _api.SwitchSeatAsync(roomId, requestedSeatIndex);

            if (!switched)
            {
                // Debug.LogWarning($"[RoomManager] Switch seat failed room={roomId} seat={requestedSeatIndex}");
                OnError?.Invoke("Failed to switch seat");
                return false;
            }

            var roomResult = await _api.GetRoomAsync(roomId);

            if (roomResult.IsSuccess)
            {
                CurrentRoom = roomResult.Data;
                CurrentRoom.seatIndex = requestedSeatIndex;

                if (CurrentRoom.seatList != null)
                {
                    foreach (var seat in CurrentRoom.seatList)
                    {
                        if (seat != null && seat.seatIndex == requestedSeatIndex)
                        {
                            CurrentRoom.teamId = seat.teamId;
                            break;
                        }
                    }
                }

                OnRoomJoined?.Invoke(CurrentRoom);
                OnRoomUpdated?.Invoke(CurrentRoom);

                // Debug.Log($"[RoomManager] Switched to seat {requestedSeatIndex} in room {roomId}");
            }

            return true;
        }

        public async Task<bool> LeaveAllLobbyRoomsAsync()
        {
            if (_api == null)
            {
                // Debug.LogWarning("[RoomManager] LeaveAllLobbyRoomsAsync failed — API is NULL");
                OnError?.Invoke("Room manager is not ready.");
                return false;
            }

            bool ok = await _api.LeaveAllLobbyRoomsAsync();

            if (!ok)
            {
                OnError?.Invoke("Failed to clear lobby seats");
                return false;
            }

            CurrentRoom = null;

            // Debug.Log("[RoomManager] Cleared all lobby seats");
            return true;
        }
    }
}
