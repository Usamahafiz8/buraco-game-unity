using Auth;
using Game.API;
using Game.WebSocket;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Managers
{
    /// <summary>
    /// Persistent singleton that owns GameAPIClient and boots all game managers.
    /// Uses Start() (not Awake()) so all other singletons are guaranteed to exist first.
    /// </summary>
    public class GameNetworkManager : MonoBehaviour
    {
        public static GameNetworkManager Instance { get; private set; }

        [Header("API")]
        [SerializeField] private string baseUrl = "http://34.204.168.150:3000";
        [SerializeField] private bool bypassSsl = false;

        [Header("Scenes")]
        [Tooltip("Exact name of your login/auth scene as it appears in Build Settings")]
        [SerializeField] private string authSceneName = "Login";

        [Header("Dev Testing")]
        [Tooltip("Set a token here to test Menu/Game scenes directly without logging in. Leave empty in production.")]
        [SerializeField] private string devTestToken = "";

        public GameAPIClient API { get; private set; }
        public bool IsReady { get; private set; }
        private string _currentUserId;
        private System.Action<Game.Models.Room> _roomJoinSocketHandler;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            InitializeOrRefreshNetwork(force: true);
        }
        private void OnEnable()
        {
            if (AuthManager.Instance != null)
                AuthManager.Instance.OnLoginSuccess += HandleLoginSuccess;
        }

        private void OnDisable()
        {
            if (AuthManager.Instance != null)
                AuthManager.Instance.OnLoginSuccess -= HandleLoginSuccess;

            if (RoomManager.Instance != null && _roomJoinSocketHandler != null)
                RoomManager.Instance.OnRoomJoined -= _roomJoinSocketHandler;
        }

        private void HandleLoginSuccess()
        {
            InitializeOrRefreshNetwork(force: true);
        }
        private void InitializeOrRefreshNetwork(bool force = false)
        {
            if (AuthManager.Instance == null)
                return;

            string token = AuthManager.Instance.GetUsableAccessToken();
            string userId = AuthManager.Instance.CurrentUser?.id;

            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(userId))
            {
                // Debug.LogWarning("[GameNetworkManager] Init blocked — token/userId missing.");
                return;
            }

            bool userChanged = _currentUserId != userId;

            if (!force && IsReady && !userChanged)
                return;

            // Debug.Log(
            //     $"[GameNetworkManager] InitializeOrRefreshNetwork " +
            //     $"oldUser={_currentUserId} newUser={userId} changed={userChanged}"
            // );

            _currentUserId = userId;

            API = new GameAPIClient(baseUrl, AuthManager.Instance.GetUsableAccessToken, bypassSsl);

            RoomManager.Instance?.Init(API);
            MatchmakingManager.Instance?.Init(API);
            GameSyncManager.Instance?.Init(API, userId);

            if (userChanged)
            {
                GameSyncManager.Instance?.ResetForAuthUser(userId);
                RoomManager.Instance?.ClearCurrentRoom();
                GameSocketClient.Instance?.ReconnectForCurrentAuth();
            }

            if (RoomManager.Instance != null && GameSocketClient.Instance != null)
            {
                if (_roomJoinSocketHandler != null)
                    RoomManager.Instance.OnRoomJoined -= _roomJoinSocketHandler;

                _roomJoinSocketHandler = room =>
                {
                    if (room != null && !string.IsNullOrEmpty(room.id))
                        GameSocketClient.Instance.JoinRoom(room.id);
                };

                RoomManager.Instance.OnRoomJoined += _roomJoinSocketHandler;
            }

            GameSocketClient.Instance?.Connect();

            IsReady = true;
            // Debug.Log($"[GameNetworkManager] Ready for user={userId}");
        }
    }
}
