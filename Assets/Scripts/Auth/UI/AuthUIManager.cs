using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Auth.UI
{
    /// <summary>
    /// Attach to the root Auth canvas GameObject.
    /// Drag each panel's root GameObject into the Inspector slots.
    /// Set GameplaySceneName to the scene that loads after successful auth.
    /// </summary>
    public class AuthUIManager : MonoBehaviour
    {
        public static AuthUIManager Instance { get; private set; }

        [Header("Panels")]
        public GameObject LoginPanel;
        public GameObject RegisterPanel;
        public GameObject ForgotPasswordPanel;
        public GameObject ResetPasswordPanel;
        public GameObject ChangePasswordPanel;

        [Header("Scene Navigation")]
        [Tooltip("Exact name of the gameplay scene to load after successful login or registration.")]
        public string GameplaySceneName = "Game";

        [Header("Navigation Buttons (optional)")]
        [Tooltip("Any button that should open the Reset Password panel (e.g. a 'Enter OTP' button on ForgotPassword panel).")]
        public Button GoToResetPasswordButton;
        [Tooltip("Any button that should open the Change Password panel (e.g. a settings button in-game).")]
        public Button GoToChangePasswordButton;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void Start()
        {
            if (GoToResetPasswordButton != null)
                GoToResetPasswordButton.onClick.AddListener(ShowResetPassword);

            if (GoToChangePasswordButton != null)
                GoToChangePasswordButton.onClick.AddListener(ShowChangePassword);

            if (AuthManager.Instance != null && AuthManager.Instance.IsLoggedIn)
            {
                // Debug.Log("[AuthUIManager] Already logged in — loading gameplay scene directly");
                LoadGameplayScene();
            }
            else
            {
                ShowLogin();
            }
        }

        public void ShowLogin()          => Activate(LoginPanel);
        public void ShowRegister()       => Activate(RegisterPanel);
        public void ShowForgotPassword() => Activate(ForgotPasswordPanel);
        public void ShowResetPassword()  => Activate(ResetPasswordPanel);
        public void ShowChangePassword() => Activate(ChangePasswordPanel);

        public void LoadGameplayScene()
        {
            if (string.IsNullOrEmpty(GameplaySceneName))
            {
                // Debug.LogError("[AuthUIManager] GameplaySceneName is empty — set it in the Inspector on AuthUIManager");
                return;
            }

            // Debug.Log($"[AuthUIManager] Loading gameplay scene: '{GameplaySceneName}'");
            HideAll();
            SceneManager.LoadScene(GameplaySceneName);
        }

        public void HideAll()
        {
            SetActive(LoginPanel, false);
            SetActive(RegisterPanel, false);
            SetActive(ForgotPasswordPanel, false);
            SetActive(ResetPasswordPanel, false);
            SetActive(ChangePasswordPanel, false);
        }

        private void Activate(GameObject panel)
        {
            HideAll();
            SetActive(panel, true);
        }

        private static void SetActive(GameObject go, bool state)
        {
            if (go != null) go.SetActive(state);
        }
    }
}
