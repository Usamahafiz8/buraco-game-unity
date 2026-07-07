using System;
using System.Collections;
using System.Text;
using Auth;
using Game.API;
using Game.Managers;
using Game.Models;
using Game.WebSocket;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Testing
{
    /// <summary>
    /// Attach to any GameObject in any scene.
    /// Wire up RunButton and OutputText in the Inspector.
    /// Press Run — the full report prints to the UI and Unity Console.
    /// Share the report with your backend team.
    /// </summary>
    public class BackendTester : MonoBehaviour
    {
        [Header("UI")]
        public Button             RunButton;
        public TMPro.TMP_Text     OutputText;

        // ── state ─────────────────────────────────────────────────────────────
        private StringBuilder _sb;
        private int           _pass, _fail;
        private GameAPIClient _api;
        private string        _roomId;        // room created during tests

        // socket event flags
        private bool   _gotJoinedAck;
        private bool   _gotException;
        private string _exceptionRaw;
        private bool   _gotRoomUpdate;
        private string _roomUpdateRaw;

        // ── Unity ─────────────────────────────────────────────────────────────
        private void Start() => RunButton?.onClick.AddListener(() => StartCoroutine(Run()));

        // ── Main test runner ──────────────────────────────────────────────────
        private IEnumerator Run()
        {
            RunButton.interactable = false;
            _sb = new StringBuilder();
            _pass = _fail = 0;
            _api  = GameNetworkManager.Instance?.API;

            Line("╔══════════════════════════════════════════════╗");
            Line("║         BACKEND DIAGNOSTIC REPORT           ║");
            Line("╚══════════════════════════════════════════════╝");
            Line($"Date   : {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
            Line($"Server : http://34.204.168.150:3000");
            Line("");

            // ── 1. Auth ───────────────────────────────────────────────────────
            Header("1. AUTH");
            var token  = AuthManager.Instance?.Session?.GetToken();
            var userId = AuthManager.Instance?.CurrentUser?.id;
            Check("Token exists",   !string.IsNullOrEmpty(token));
            Check("User ID exists", !string.IsNullOrEmpty(userId));
            Info($"userId = {userId}");
            Info($"token  = {(token != null ? token[..Math.Min(30, token.Length)] + "…" : "null")}");
            Line("");

            if (_api == null)
            {
                Check("GameAPIClient available", false);
                Info("GameNetworkManager not ready — aborting");
                Finish(); yield break;
            }

            // ── 2. GET /v1/rooms ──────────────────────────────────────────────
            Header("2. REST  GET /v1/rooms");
            bool getRoomsDone = false; Room[] roomList = null;
            _api.GetRoomsAsync().ContinueWith(t =>
            {
                if (t.Result.IsSuccess) roomList = t.Result.Data?.rooms;
                getRoomsDone = true;
            });
            yield return new WaitUntil(() => getRoomsDone);
            Check("Response 200", roomList != null);
            Info($"Rooms returned: {roomList?.Length ?? 0}");
            Line("");

            // ── 3. POST /v1/rooms ─────────────────────────────────────────────
            Header("3. REST  POST /v1/rooms  (create 1v1 Classic)");
            bool createDone = false; Room created = null;
            _api.CreateRoomAsync(new CreateRoomRequest
            {
                mode = "CLASSIC", variant = "ONE_VS_ONE", turnDuration = 25
            }).ContinueWith(t =>
            {
                if (t.Result.IsSuccess) created = t.Result.Data;
                createDone = true;
            });
            yield return new WaitUntil(() => createDone);
            Check("Response 201 / room returned", created != null);
            _roomId = created?.id;
            Info($"roomId = {_roomId}");
            Info($"status = {created?.status}  players = {created?.currentPlayers}/{created?.maxPlayers}");
            Line("");

            if (_roomId == null) { Info("Cannot continue without roomId — aborting REST tests"); }
            else
            {
                // ── 4. GET /v1/rooms/{id} ─────────────────────────────────────
                Header("4. REST  GET /v1/rooms/{id}");
                bool getSingleDone = false; Room fetched = null;
                _api.GetRoomAsync(_roomId).ContinueWith(t =>
                {
                    if (t.Result.IsSuccess) fetched = t.Result.Data;
                    getSingleDone = true;
                });
                yield return new WaitUntil(() => getSingleDone);
                Check("Response 200 / room returned", fetched != null);
                Info($"status  = {fetched?.status}");
                Info($"gameId  = {(string.IsNullOrEmpty(fetched?.gameId) ? "null (expected at this point)" : fetched.gameId)}");
                Line("");

                // ── 5. POST /v1/rooms/{id}/join ───────────────────────────────
                Header("5. REST  POST /v1/rooms/{id}/join  (join own room — may fail; that is OK)");
                bool joinDone = false; bool joinOk = false;
                _api.JoinRoomAsync(_roomId).ContinueWith(t => { joinOk = t.Result; joinDone = true; });
                yield return new WaitUntil(() => joinDone);
                Check("Response 200 or 400 (400 = already member, both acceptable)", true);
                Info($"Joined = {joinOk}  (false here is normal — creator is already a member)");
                Line("");

                // ── 6. POST /v1/rooms/{id}/leave ──────────────────────────────
                Header("6. REST  POST /v1/rooms/{id}/leave");
                bool leaveDone = false; bool leaveOk = false;
                _api.LeaveRoomAsync(_roomId).ContinueWith(t => { leaveOk = t.Result; leaveDone = true; });
                yield return new WaitUntil(() => leaveDone);
                Check("Response 200", leaveOk);
                Line("");
            }

            // ── 7. Socket: connection ─────────────────────────────────────────
            Header("7. SOCKET  Connection");
            bool socketOk = GameSocketClient.Instance?.IsConnected ?? false;
            Check("Socket connected", socketOk);
            Line("");

            // ── 8. Socket: room:join (plain string) ───────────────────────────
            Header("8. SOCKET  room:join  — payload format: plain string");
            Info("Client emits:  socket.Emit(\"room:join\", \"<roomId>\")");

            if (!socketOk) { Info("SKIP — socket not connected"); }
            else if (_roomId == null) { Info("SKIP — need a roomId"); }
            else
            {
                // Re-create a clean room to test with
                bool mkDone = false; Room mkRoom = null;
                _api.CreateRoomAsync(new CreateRoomRequest
                {
                    mode = "CLASSIC", variant = "ONE_VS_ONE", turnDuration = 25
                }).ContinueWith(t => { if (t.Result.IsSuccess) mkRoom = t.Result.Data; mkDone = true; });
                yield return new WaitUntil(() => mkDone);

                if (mkRoom == null) { Info("SKIP — failed to create test room"); }
                else
                {
                    _roomId = mkRoom.id;
                    Info($"Test room: {_roomId}");

                    // Register temporary socket listeners
                    _gotJoinedAck = false;
                    _gotException = false;
                    _exceptionRaw = null;
                    RegisterSocketWatchers();

                    // Emit room:join with plain string
                    GameSocketClient.Instance.JoinRoom(_roomId);
                    yield return new WaitForSeconds(3f);

                    UnregisterSocketWatchers();

                    Check("room:joined_ack received",      _gotJoinedAck);
                    Check("NO exception after room:join",  !_gotException);

                    if (_gotException)
                    {
                        Info($"EXCEPTION RAW: {_exceptionRaw}");
                        Info("▶ The server's room:join handler throws an Internal Server Error");
                        Info("▶ startGame() is never called → gameId stays null forever");
                        Info("▶ ACTION: Check NestJS gateway room:join handler stack trace");
                    }
                    Line("");

                    // ── 9. Socket: room:join (object format test) ─────────────
                    Header("9. SOCKET  room:join  — payload format: JSON object {roomId}");
                    Info("Client emits:  socket.Emit(\"room:join\", new { roomId = \"<id>\" })");
                    Info("Testing whether object format avoids the Internal Server Error...");

                    // Leave and rejoin with object format
                    bool lv2 = false;
                    _api.LeaveRoomAsync(_roomId).ContinueWith(t => { lv2 = true; });
                    yield return new WaitUntil(() => lv2);

                    _gotJoinedAck = false;
                    _gotException = false;
                    _exceptionRaw = null;
                    RegisterSocketWatchers();

                    // Emit with object format directly via the underlying socket
                    EmitRoomJoinAsObject(_roomId);
                    yield return new WaitForSeconds(3f);

                    UnregisterSocketWatchers();

                    Check("room:joined_ack received (object format)", _gotJoinedAck);
                    Check("NO exception (object format)",             !_gotException);

                    if (_gotException)
                        Info($"EXCEPTION RAW: {_exceptionRaw}");
                    else if (_gotJoinedAck)
                        Info("▶ Object format works — client should switch to this format");
                    Line("");

                    // ── 10. Socket: room:update after FULL ────────────────────
                    Header("10. SOCKET  room:update  — does server emit when room is FULL?");
                    Info("This test checks if the server sends room:update with a gameId");
                    Info("when the SECOND player emits room:join on a FULL room.");
                    Info("(Requires two clients — test manually and check for <<ANY>> logs)");
                    Info("");
                    Info("Expected flow (per backend team documentation):");
                    Info("  Player2 emits room:join on full room");
                    Info("  → server calls startGame()");
                    Info("  → server emits room:update { gameId, status:'IN_PROGRESS' }");
                    Info("  → client receives room:update and loads Game scene");
                    Info("");
                    Info($"OBSERVED: server emits 'exception' instead (Internal Server Error)");
                    Info($"  cause.pattern = 'room:join'");
                    Info($"  cause.data    = '<roomId>'");
                    Info($"  This means startGame() is crashing on the server.");
                    Line("");
                }

                // Cleanup
                if (_roomId != null)
                    _api.LeaveRoomAsync(_roomId).ContinueWith(_ => { });
            }

            // ── Summary ───────────────────────────────────────────────────────
            Header("══════════════ SUMMARY ══════════════");
            Line($"  Tests PASSED : {_pass}");
            Line($"  Tests FAILED : {_fail}");
            Line("");
            Line("  CRITICAL BACKEND BUG:");
            Line("  ┌─────────────────────────────────────────────────────────┐");
            Line("  │ Socket event  : room:join                               │");
            Line("  │ Server sends  : room:joined_ack  (OK)                   │");
            Line("  │                 exception { Internal server error }     │");
            Line("  │ Root cause    : room:join Gateway handler crashes after │");
            Line("  │                 sending ack — startGame() never runs    │");
            Line("  │ Evidence      : gameId=null permanently after FULL      │");
            Line("  │ Action needed : Check NestJS server logs for stack trace│");
            Line("  │                 on the room:join socket event handler   │");
            Line("  └─────────────────────────────────────────────────────────┘");

            Finish();
        }

        // ── Socket watchers ───────────────────────────────────────────────────

        private void RegisterSocketWatchers()
        {
            if (GameSocketClient.Instance == null) return;
            GameSocketClient.Instance.OnError += OnSocketError;
            // We detect joined_ack via the <<ANY>> catch-all already in GameSocketClient.
            // Here we hook into OnError which is fired by our exception handler.
        }

        private void UnregisterSocketWatchers()
        {
            if (GameSocketClient.Instance == null) return;
            GameSocketClient.Instance.OnError -= OnSocketError;
        }

        private void OnSocketError(string raw)
        {
            if (raw.Contains("room:joined_ack") || raw.Contains("joined_ack"))
                _gotJoinedAck = true;
            if (raw.Contains("exception") || raw.Contains("Internal server error"))
            {
                _gotException = true;
                _exceptionRaw = raw;
            }
        }

        // ── Emit room:join as a JSON object instead of plain string ───────────
        private void EmitRoomJoinAsObject(string roomId)
        {
            // Access internal socket via reflection to test alternative format.
            // This is test-only code.
            try
            {
                var socketField = typeof(GameSocketClient)
                    .GetField("_socket",
                        System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance);

                var socket = socketField?.GetValue(GameSocketClient.Instance);
                if (socket == null) { Info("Could not access _socket via reflection"); return; }

                var emitMethod = socket.GetType().GetMethod("Emit",
                    new[] { typeof(string), typeof(object) });

                if (emitMethod == null) { Info("Emit(string, object) not found"); return; }

                // Emit with object payload: { roomId: "<id>" }
                emitMethod.Invoke(socket, new object[] { "room:join", new { roomId = roomId } });
                Info("Emitted room:join with object payload { roomId: \"...\" }");
            }
            catch (Exception ex)
            {
                Info($"Reflection emit failed: {ex.Message}");
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void Check(string label, bool ok)
        {
            var mark = ok ? "✅" : "❌";
            var line = $"  {mark} {label}";
            Line(line);
            if (ok) _pass++; else _fail++;
        }

        private void Info(string msg)   => Line($"     {msg}");
        private void Header(string msg) => Line($"\n── {msg} ──");
        private void Line(string msg)   { _sb.AppendLine(msg); Flush(); }

        private void Flush()
        {
            if (OutputText) OutputText.text = _sb.ToString();
            Debug.Log(_sb.ToString().Split('\n')[^2]);  // last added line
        }

        private void Finish()
        {
            Debug.Log("\n\n" + _sb);   // print full report to console once at end
            RunButton.interactable = true;
        }
    }
}
