using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI
{
    /// <summary>
    /// Drop this on the home-screen "Logout" button in the Menu scene.
    ///
    /// On click it:
    ///   1. Best-effort leaves any lobby seat the player is sitting in (so the
    ///      account isn't left as a ghost at a table after logging out).
    ///   2. Calls AuthManager.LogoutAsync(), which clears the saved session and
    ///      loads the Login scene.
    ///
    /// Wiring: add a UI Button to the home-screen panel, then attach this script
    /// to that same GameObject (it auto-binds to the Button), OR attach it
    /// anywhere and drag the button into the Button field below.
    /// </summary>
    public class LogoutButton : MonoBehaviour
    {
        [Tooltip("The button that triggers logout. If left empty, the Button on this GameObject is used.")]
        [SerializeField] private Button button;

        [Tooltip("If true, also try to leave the current lobby table before logging out.")]
        [SerializeField] private bool leaveLobbyBeforeLogout = true;

        private bool _busy;

        private void Awake()
        {
            if (button == null)
                button = GetComponent<Button>();
        }

        private void OnEnable()
        {
            if (button != null)
            {
                button.onClick.RemoveListener(OnLogoutClicked);
                button.onClick.AddListener(OnLogoutClicked);
            }
            else
            {
                Debug.LogError("[LogoutButton] No Button assigned and none found on this GameObject.");
            }
        }

        private void OnDisable()
        {
            if (button != null)
                button.onClick.RemoveListener(OnLogoutClicked);
        }

        private async void OnLogoutClicked()
        {
            await LogoutAsync();
        }

        /// <summary>Public so other UI can trigger logout directly if needed.</summary>
        public async Task LogoutAsync()
        {
            if (_busy)
                return;

            _busy = true;

            if (button != null)
                button.interactable = false;

            // Best-effort cleanup so the player doesn't stay "seated" at a table
            // after they log out. Never let a cleanup failure block the logout.
            if (leaveLobbyBeforeLogout)
            {
                try
                {
                    var rm = Game.Managers.RoomManager.Instance;
                    if (rm != null && rm.CurrentRoom != null)
                        await rm.LeaveRoomAsync();
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[LogoutButton] Lobby leave before logout failed (non-fatal): {ex.Message}");
                }
            }

            if (Auth.AuthManager.Instance != null)
            {
                // Clears the session and loads the Login scene. This scene change
                // destroys the Menu scene (and this button), so nothing after it
                // needs to run.
                await Auth.AuthManager.Instance.LogoutAsync();
            }
            else
            {
                Debug.LogError("[LogoutButton] AuthManager.Instance is null — cannot log out.");
                if (button != null)
                    button.interactable = true;
                _busy = false;
            }
        }
    }
}
