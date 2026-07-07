using System;
using System.Threading;
using System.Threading.Tasks;
using Game.API;
using Game.Models;
using UnityEngine;

namespace Game.Managers
{
    public class MatchmakingManager : MonoBehaviour
    {
        public static MatchmakingManager Instance { get; private set; }

        public bool             IsInQueue      { get; private set; }
        public MatchmakingStatus LastStatus    { get; private set; }

        public event Action<MatchmakingStatus> OnStatusUpdated;
        public event Action<string>            OnMatchFound;   // roomId
        public event Action                    OnLeftQueue;
        public event Action<string>            OnError;

        [SerializeField] private float pollIntervalSeconds = 3f;

        private GameAPIClient      _api;
        private CancellationTokenSource _pollCts;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        public void Init(GameAPIClient api) => _api = api;

        // ── Join queue ────────────────────────────────────────────────────────

        public async Task<bool> JoinQueueAsync(string mode, string variant)
        {
            Debug.Log($"[Matchmaking] Joining queue mode={mode} variant={variant}");
            var ok = await _api.JoinMatchmakingAsync(mode, variant);

            if (!ok)
            {
                Debug.LogWarning("[Matchmaking] Join failed");
                OnError?.Invoke("Failed to join matchmaking queue");
                return false;
            }

            IsInQueue = true;
            Debug.Log("[Matchmaking] Joined queue — starting status poll");
            StartPolling();
            return true;
        }

        // ── Leave queue ───────────────────────────────────────────────────────

        public async Task LeaveQueueAsync()
        {
            StopPolling();
            await _api.LeaveMatchmakingAsync();
            IsInQueue = false;
            Debug.Log("[Matchmaking] Left queue");
            OnLeftQueue?.Invoke();
        }

        // ── Status polling ────────────────────────────────────────────────────

        private void StartPolling()
        {
            StopPolling();
            _pollCts = new CancellationTokenSource();
            PollLoop(_pollCts.Token);
        }

        private void StopPolling()
        {
            _pollCts?.Cancel();
            _pollCts = null;
        }

        private async void PollLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && IsInQueue)
            {
                await Task.Delay(TimeSpan.FromSeconds(pollIntervalSeconds), ct).ContinueWith(_ => { });
                if (ct.IsCancellationRequested) break;

                var result = await _api.GetMatchmakingStatusAsync();
                if (!result.IsSuccess) continue;

                LastStatus = result.Data;
                OnStatusUpdated?.Invoke(LastStatus);
                Debug.Log($"[Matchmaking] Status={LastStatus.status} position={LastStatus.position}");

                if (!string.IsNullOrEmpty(LastStatus.roomId))
                {
                    Debug.Log($"[Matchmaking] Match found! roomId={LastStatus.roomId}");
                    IsInQueue = false;
                    StopPolling();
                    OnMatchFound?.Invoke(LastStatus.roomId);
                    break;
                }
            }
        }

        private void OnDestroy() => StopPolling();
    }
}
