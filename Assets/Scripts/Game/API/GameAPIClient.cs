using System;
using System.Text;
using System.Threading.Tasks;
using Game.Models;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.API
{
    internal class GameBypassCertHandler : CertificateHandler
    {
        public static readonly GameBypassCertHandler Instance = new GameBypassCertHandler();
        protected override bool ValidateCertificate(byte[] certificateData) => true;
    }

    public class GameAPIClient
    {
        private readonly string _baseUrl;
        private readonly Func<string> _tokenProvider;
        public bool BypassSsl { get; set; } = false;

        // Hard cap (seconds) on EVERY request. UnityWebRequest.timeout defaults to
        // 0 = infinite, so a black-holed / half-open connection (common right after
        // returning from a game while sockets are torn down and re-established)
        // would leave the awaiting Task pending forever. For the lobby that
        // stranded the refresh flag and left the table list empty and
        // unrefreshable. A finite timeout fails fast so callers can retry.
        private const int RequestTimeoutSeconds = 20;

        public GameAPIClient(string baseUrl, Func<string> tokenProvider, bool bypassSsl = false)
        {
            _baseUrl = baseUrl.TrimEnd('/');
            _tokenProvider = tokenProvider;
            BypassSsl = bypassSsl;
        }

        // ── Matchmaking ───────────────────────────────────────────────────────

        public async Task<bool> JoinMatchmakingAsync(string mode, string variant)
        {
            var r = await PostAsync<MessageData>("/v1/matchmaking/join",
                new MatchmakingJoinRequest { mode = mode, variant = variant });
            return r.IsSuccess;
        }

        public async Task<bool> LeaveMatchmakingAsync()
        {
            var r = await DeleteAsync<MessageData>("/v1/matchmaking/leave");
            return r.IsSuccess;
        }

        public Task<GameResult<MatchmakingStatus>> GetMatchmakingStatusAsync() =>
            GetAsync<MatchmakingStatus>("/v1/matchmaking/status");

        // ── Rooms ─────────────────────────────────────────────────────────────
        public async Task<bool> SwitchSeatAsync(string roomId, int requestedSeatIndex)
        {
            var result = await PostAsync<MessageData>(
                $"/v1/rooms/{roomId}/switch-seat",
                new JoinRoomRequest
                {
                    requestedSeatIndex = requestedSeatIndex
                }
            );

            if (!result.IsSuccess)
            {
                // Debug.LogWarning(
                //     $"[GameAPIClient] SwitchSeat failed room={roomId} " +
                //     $"seat={requestedSeatIndex} error={result.ErrorMessage}"
                // );
            }

            return result.IsSuccess;
        }

        public async Task<bool> LeaveAllLobbyRoomsAsync()
        {
            var result = await PostAsync<MessageData>("/v1/rooms/leave-all-lobby", null);

            // if (!result.IsSuccess)
            //     Debug.LogWarning($"[GameAPIClient] LeaveAllLobbyRooms failed: {result.ErrorMessage}");

            return result.IsSuccess;
        }

        public Task<GameResult<RoomListResponse>> GetRoomsAsync(string mode = null, string variant = null)
        {
            // Backend now returns all rooms.
            // Filtering is handled locally in TableLobbyUI.
            return GetAsync<RoomListResponse>("/v1/rooms");
        }

        public Task<GameResult<Room>> CreateRoomAsync(CreateRoomRequest req) =>
            PostAsync<Room>("/v1/rooms", req);

        public Task<GameResult<Room>> GetRoomAsync(string roomId) =>
            GetAsync<Room>($"/v1/rooms/{roomId}");

        public async Task<bool> JoinRoomAsync(string roomId)
        {
            var result = await PostAsync<MessageData>($"/v1/rooms/{roomId}/join", null);
            return result.IsSuccess;
        }

        public async Task<bool> JoinRoomAsync(string roomId, int requestedSeatIndex)
        {
            var result = await PostAsync<MessageData>(
                $"/v1/rooms/{roomId}/join",
                new JoinRoomRequest
                {
                    requestedSeatIndex = requestedSeatIndex
                }
            );

            if (!result.IsSuccess)
            {
                // Debug.LogWarning(
                //     $"[GameAPIClient] JoinRoom seat failed room={roomId} " +
                //     $"seat={requestedSeatIndex} error={result.ErrorMessage}"
                // );
            }

            return result.IsSuccess;
        }

        public async Task<bool> LeaveRoomAsync(string roomId)
        {
            var r = await PostAsync<MessageData>($"/v1/rooms/{roomId}/leave", null);
            return r.IsSuccess;
        }

        // ── Game moves ────────────────────────────────────────────────────────

        public Task<GameResult<GameState>> GetGameStateAsync(string gameId) =>
            GetAsync<GameState>($"/v1/game/{gameId}/state");

        public Task<GameResult<GameState>> DrawCardAsync(string gameId, string source) =>
            PostAsync<GameState>($"/v1/game/{gameId}/move/draw",
                new DrawMoveRequest { source = source });

        public Task<GameResult<GameState>> PlayMeldAsync(string gameId, string[] cardIds, string meldType) =>
            PostAsync<GameState>($"/v1/game/{gameId}/move/meld",
                new MeldMoveRequest { cardIds = cardIds, meldType = meldType });

        public Task<GameResult<GameState>> AddToMeldAsync(string gameId, string meldId, string[] cardIds) =>
            PostAsync<GameState>($"/v1/game/{gameId}/move/add-to-meld",
                new AddToMeldRequest { meldId = meldId, cardIds = cardIds });

        public Task<GameResult<GameState>> DiscardAsync(string gameId, string cardId) =>
            PostAsync<GameState>($"/v1/game/{gameId}/move/discard",
                new DiscardRequest { cardId = cardId });

        public Task<GameResult<GameState>> PickupPotAsync(string gameId) =>
            PostAsync<GameState>($"/v1/game/{gameId}/move/pickup-pot", null);

        // ── End match ─────────────────────────────────────────────────────────

        // Resign / forfeit the match. The backend ends the game for BOTH
        // players, awards the win to the opponent, and is expected to return
        // the final MatchResult (per-player score breakdown). It should also
        // broadcast game:end to the opponent so their client shows the same
        // scoreboard.
        //
        // NOTE: adjust the path if your backend uses a different route
        // (e.g. "/forfeit" or "/move/resign").
        public Task<GameResult<MatchResult>> ResignGameAsync(string gameId) =>
            PostAsync<MatchResult>($"/v1/game/{gameId}/resign", null);

        // Fetch the final score breakdown for a finished game. Used to populate
        // the scoreboard on the player who received game:end (which itself does
        // not carry the score dictionary).
        //
        // NOTE: adjust the path if your backend exposes results elsewhere
        // (e.g. "/v1/game/{gameId}/state" already includes final scores).
        public Task<GameResult<MatchResult>> GetGameResultAsync(string gameId) =>
            GetAsync<MatchResult>($"/v1/game/{gameId}/result");

        // ── HTTP helpers ──────────────────────────────────────────────────────

        private Task<GameResult<T>> GetAsync<T>(string path) =>
            SendAsync<T>(BuildRequest(path, UnityWebRequest.kHttpVerbGET, null));

        private Task<GameResult<T>> PostAsync<T>(string path, object body) =>
            SendAsync<T>(BuildRequest(path, UnityWebRequest.kHttpVerbPOST, body));

        private Task<GameResult<T>> DeleteAsync<T>(string path) =>
            SendAsync<T>(BuildRequest(path, UnityWebRequest.kHttpVerbDELETE, null));

        private UnityWebRequest BuildRequest(string path, string method, object body)
        {
            var url = _baseUrl + path;
            var request = new UnityWebRequest(url, method);

            // Never hang forever on a dead connection (see RequestTimeoutSeconds).
            request.timeout = RequestTimeoutSeconds;

            if (body != null)
            {
                var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(body));
                request.uploadHandler = new UploadHandlerRaw(bytes);
                request.SetRequestHeader("Content-Type", "application/json");
            }

            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Accept", "application/json");

            var token = _tokenProvider?.Invoke();
            if (!string.IsNullOrEmpty(token))
            {
                request.SetRequestHeader("Authorization", $"Bearer {token}");
               // Debug.Log($"[GameAPIClient] Auth header set. Token length={token.Length} url={url}");
            }
            else
            {
                // Debug.LogError($"[GameAPIClient] Token is NULL/empty — request to {url} will get 401. " +
                //                "Login again to get a fresh token.");
            }

            if (BypassSsl)
                request.certificateHandler = GameBypassCertHandler.Instance;

            return request;
        }

        private static async Task<GameResult<T>> SendAsync<T>(UnityWebRequest request)
        {
            using (request)
            {
                var tcs = new TaskCompletionSource<bool>();
                UnityWebRequestAsyncOperation op;

                try { op = request.SendWebRequest(); }
                catch (Exception ex)
                {
                  //  Debug.LogError($"[GameAPIClient] Send failed: {ex.Message}");
                    return GameResult<T>.Failure(ex.Message);
                }

                op.completed += _ => tcs.SetResult(true);
                await tcs.Task;

                var text = request.downloadHandler?.text ?? string.Empty;
                var code = (int)request.responseCode;

               // Debug.Log($"[GameAPIClient] {request.method} {request.url} → {code}\nRAW: {text}");

                if (request.result == UnityWebRequest.Result.Success || (code >= 200 && code < 300))
                {
                    try
                    {
                        // Unwrap server envelope: { "success": true, "data": { ... } }
                        var payload = Game.Util.JsonHelper.UnwrapData(text);

                        // If data is an array, wrap for JsonUtility: [...] → {"items":[...]}
                        if (payload.TrimStart().StartsWith("["))
                            payload = Game.Util.JsonHelper.WrapArray(payload, "rooms");

                        var data = JsonUtility.FromJson<T>(payload);
                        // Store raw payload for custom parsers (e.g. ServerStateParser)
                        return GameResult<T>.Success(data, code).WithRaw(payload);
                    }
                    catch (Exception ex)
                    {
                      //  Debug.LogWarning($"[GameAPIClient] Parse failed: {ex.Message} | payload={text}");
                        return GameResult<T>.Success(default, code).WithRaw(text);
                    }
                }

                var err = TryParseError(text) ?? request.error ?? "Unknown error";
              //  Debug.LogWarning($"[GameAPIClient] Error {code}: {err}");
                return GameResult<T>.Failure(err, code);
            }
        }

        private static string TryParseError(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                // Server returns: {"success":false,"error":{"code":"...","message":"ROOM_FULL",...}}
                var envelope = JsonUtility.FromJson<ErrorEnvelope>(json);
                if (!string.IsNullOrEmpty(envelope?.error?.message)) return envelope.error.message;
                if (!string.IsNullOrEmpty(envelope?.message)) return envelope.message;
                return null;
            }
            catch { return null; }
        }

        [Serializable] private class ErrorBody { public string message; }
        [Serializable] private class ErrorDetail { public string message; public string code; public int statusCode; }
        [Serializable] private class ErrorEnvelope { public string message; public ErrorDetail error; }
        [Serializable] private class MessageData { public string message; }
    }
}
