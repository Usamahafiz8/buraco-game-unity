using System.Collections;
using Game.Managers;
using Game.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.UI
{
    /// <summary>
    /// Put this on a persistent object in the Menu scene (e.g. the Canvas root)
    /// and wire the Home panel and the Lobby/table-list panel.
    ///
    /// On menu load this router does two things, in order:
    ///
    /// 1. RESUME: if the player was dropped out of a live match (e.g. iOS pushed
    ///    the app to the background and later killed it, so they had to log in
    ///    again), the in-progress <c>activeGameId</c> is still saved. We ask the
    ///    server whether that game is still live and, if so, reload the Game scene
    ///    so the player lands back in their match instead of the menu.
    ///
    /// 2. ROUTE: otherwise, open the Home panel by default, or the Lobby panel
    ///    when the exit flow requested it via <see cref="RequestOpenLobby"/>.
    /// </summary>
    public class MenuStartupRouter : MonoBehaviour
    {
        private const string OpenLobbyPref = "Menu_OpenLobbyOnLoad";
        private const string ActiveGameIdPref = "activeGameId";

        [Tooltip("The home / main-menu panel (the 'MainMenu' GameObject), shown by default.")]
        public GameObject HomePanel;

        [Tooltip("The lobby / table-list panel (the 'Lobby' GameObject) to open after a match.")]
        public GameObject LobbyPanel;

        [Header("Resume")]
        [Tooltip("Exact name of the in-game board scene (as in Build Settings). If the " +
                 "player backgrounded mid-match and returns, this scene is reloaded to resume.")]
        public string GameSceneName = "Game";

        [Tooltip("Optional. A 'Resuming game…' overlay/spinner shown while we check the " +
                 "server for a match to rejoin. Leave empty to skip.")]
        public GameObject ResumingOverlay;

        [Tooltip("Max seconds to wait for the network layer to come up after login " +
                 "before giving up on a resume and just showing the menu.")]
        public float ResumeReadyTimeoutSeconds = 8f;

        /// <summary>
        /// Call this right BEFORE loading the Menu scene to make it open on the
        /// table list instead of the home screen. One-shot — consumed on arrival.
        /// </summary>
        public static void RequestOpenLobby()
        {
            PlayerPrefs.SetInt(OpenLobbyPref, 1);
            PlayerPrefs.Save();
        }

        private void Start()
        {
            StartCoroutine(RouteOnStartup());
        }

        private IEnumerator RouteOnStartup()
        {
            // 1) Try to rejoin an in-progress match first.
            string activeGameId = PlayerPrefs.GetString(ActiveGameIdPref, string.Empty);

            if (!string.IsNullOrEmpty(activeGameId))
            {
                // Hide menu content so the player doesn't see the home screen flash
                // before being dropped back into the game.
                SetActive(HomePanel, false);
                SetActive(LobbyPanel, false);
                SetActive(ResumingOverlay, true);

                bool resumed = false;
                yield return ResumeActiveGame(activeGameId, r => resumed = r);

                if (resumed)
                    yield break; // Game scene is loading — leave the menu hidden.

                SetActive(ResumingOverlay, false);
            }

            // 2) No match to resume — normal Home / Lobby routing.
            RouteToHomeOrLobby();
        }

        private void RouteToHomeOrLobby()
        {
            bool openLobby = PlayerPrefs.GetInt(OpenLobbyPref, 0) == 1;

            if (openLobby)
            {
                // Consume the flag so a normal Menu visit later still opens Home.
                PlayerPrefs.DeleteKey(OpenLobbyPref);
                PlayerPrefs.Save();
            }

            // Activating the Lobby panel runs TableLobbyUI.Start(), which connects
            // to the server and loads the table list.
            SetActive(LobbyPanel, openLobby);
            SetActive(HomePanel, !openLobby);
        }

        // Validates the saved game with the server and, if it's still live, sets up
        // multiplayer mode and loads the Game scene. Reports success via <paramref
        // name="done"/> (true = resuming, Game scene loading).
        private IEnumerator ResumeActiveGame(string gameId, System.Action<bool> done)
        {
            // Wait briefly for the persistent managers to come up after login /
            // cold launch (their Awake/Start + network init may still be running).
            float deadline = Time.realtimeSinceStartup + Mathf.Max(1f, ResumeReadyTimeoutSeconds);
            while (Time.realtimeSinceStartup < deadline &&
                   (GameNetworkManager.Instance == null ||
                    !GameNetworkManager.Instance.IsReady ||
                    GameNetworkManager.Instance.API == null ||
                    GameSyncManager.Instance == null))
            {
                yield return null;
            }

            var net = GameNetworkManager.Instance;
            var sync = GameSyncManager.Instance;

            if (net == null || net.API == null || sync == null)
            {
                // Network never came up — keep activeGameId and try again next launch.
                done(false);
                yield break;
            }

            // Ask the server whether the game is still alive.
            var task = net.API.GetGameStateAsync(gameId);
            yield return new WaitUntil(() => task.IsCompleted);

            if (task.IsFaulted)
            {
                done(false); // transient — don't forget the game
                yield break;
            }

            var result = task.Result;

            if (result == null || !result.IsSuccess)
            {
                // A 404 means the match is gone (it ended / was torn down while we
                // were away). Forget it so we don't keep trying. Any other failure
                // is treated as transient — keep activeGameId for a later retry.
                if (result != null && result.StatusCode == 404)
                {
                    PlayerPrefs.DeleteKey(ActiveGameIdPref);
                    PlayerPrefs.Save();
                }

                done(false);
                yield break;
            }

            // Parse the live state (mirror GameSyncManager.FetchStateAsync).
            string uid = Auth.AuthManager.Instance?.CurrentUser?.id;
            GameState state = null;
            if (!string.IsNullOrEmpty(result.RawJson))
            {
                try { state = Game.Util.ServerStateParser.Parse(result.RawJson, uid); }
                catch { /* fall back to Data below */ }
            }
            if (state == null)
                state = result.Data;

            bool finished = state == null ||
                            string.Equals(state.status, "FINISHED", System.StringComparison.OrdinalIgnoreCase);

            if (finished)
            {
                // Match already over — don't drop the player onto a dead board.
                PlayerPrefs.DeleteKey(ActiveGameIdPref);
                PlayerPrefs.Save();
                done(false);
                yield break;
            }

            if (string.IsNullOrEmpty(GameSceneName))
            {
                Debug.LogError("[MenuStartupRouter] GameSceneName is empty — cannot resume the match.");
                done(false);
                yield break;
            }

            // Resolve the variant from the state (fall back to the player count —
            // the bridge does NOT correct variant from state, so getting 1v1 vs 2v2
            // right here matters for seat layout).
            string variant = !string.IsNullOrEmpty(state.variant)
                ? state.variant
                : (state.players != null && state.players.Length > 2 ? "TWO_VS_TWO" : "ONE_VS_ONE");

            // Live game: configure multiplayer mode from the AUTHORITATIVE state
            // (so 1v1/2v2 and Classic/Professional are correct), bind the game (so
            // the socket re-joins and state fetches target it), then load the board.
            // MultiplayerBridge fetches/applies the current state on scene load.
            GameModeManager.SetMultiplayerMode(gameId, variant, state.mode);
            sync.StartGame(gameId);

            Debug.Log($"[MenuStartupRouter] Resuming active game {gameId} " +
                      $"variant={variant} mode={state.mode} — loading '{GameSceneName}'.");

            done(true);
            SceneManager.LoadScene(GameSceneName);
        }

        private static void SetActive(GameObject go, bool state)
        {
            if (go != null) go.SetActive(state);
        }
    }
}
