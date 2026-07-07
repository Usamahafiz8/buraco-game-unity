using UnityEngine;
using UnityEngine.UI;

namespace Auth.UI
{
    public class RegisterPanel : MonoBehaviour
    {
        [Header("Input Fields")]
        public TMPro.TMP_InputField UsernameField;
        public TMPro.TMP_InputField EmailField;
        public TMPro.TMP_InputField PasswordField;
        public TMPro.TMP_InputField ConfirmPasswordField;

        [Header("Buttons")]
        public Button RegisterButton;
        public Button BackToLoginButton;

        [Header("Feedback")]
        public TMPro.TMP_Text ErrorText;
        public GameObject LoadingIndicator;

        private void Start()
        {
            Debug.Log("[RegisterPanel] Start — wiring listeners");

            if (RegisterButton == null)    Debug.LogError("[RegisterPanel] RegisterButton is not assigned!");
            if (BackToLoginButton == null) Debug.LogError("[RegisterPanel] BackToLoginButton is not assigned!");
            if (UsernameField == null)     Debug.LogError("[RegisterPanel] UsernameField is not assigned!");
            if (EmailField == null)        Debug.LogError("[RegisterPanel] EmailField is not assigned!");
            if (PasswordField == null)     Debug.LogError("[RegisterPanel] PasswordField is not assigned!");
            if (ConfirmPasswordField == null) Debug.LogError("[RegisterPanel] ConfirmPasswordField is not assigned!");
            if (AuthUIManager.Instance == null) Debug.LogError("[RegisterPanel] AuthUIManager.Instance is NULL");
            if (AuthManager.Instance == null)   Debug.LogError("[RegisterPanel] AuthManager.Instance is NULL");

            if (RegisterButton != null)
                RegisterButton.onClick.AddListener(OnRegisterClicked);

            if (BackToLoginButton != null)
                BackToLoginButton.onClick.AddListener(OnBackToLoginClicked);

            if (AuthManager.Instance != null)
                AuthManager.Instance.OnAuthError += OnAuthError;

            ClearError();
            Debug.Log("[RegisterPanel] Start — done");
        }

        private void OnDestroy()
        {
            if (AuthManager.Instance != null)
                AuthManager.Instance.OnAuthError -= OnAuthError;
        }

        private void OnAuthError(string message)
        {
            SetLoading(false);
            ShowError(string.IsNullOrEmpty(message)
                ? "Account creation failed. Please try again."
                : message);
        }

        private void OnEnable()
        {
            Debug.Log("[RegisterPanel] Panel shown");
            ClearError();
            SetLoading(false);
        }

        // ── Button handlers ───────────────────────────────────────────────────

        private async void OnRegisterClicked()
        {
            Debug.Log("[RegisterPanel] Register button clicked");

            ClearError();

            var username        = UsernameField.text.Trim();
            var email           = EmailField.text.Trim();
            var password        = PasswordField.text;
            var confirmPassword = ConfirmPasswordField.text;

            Debug.Log($"[RegisterPanel] username='{username}', email='{email}', password length={password.Length}");

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                Debug.LogWarning("[RegisterPanel] Validation failed — missing required fields");
                ShowError("All fields are required.");
                return;
            }

            if (password != confirmPassword)
            {
                Debug.LogWarning("[RegisterPanel] Validation failed — passwords don't match");
                ShowError("Passwords do not match.");
                return;
            }

            if (password.Length < 8)
            {
                Debug.LogWarning($"[RegisterPanel] Validation failed — password too short ({password.Length} chars)");
                ShowError("Password must be at least 8 characters.");
                return;
            }

            SetLoading(true);
            Debug.Log("[RegisterPanel] Calling AuthManager.RegisterAsync...");
            var ok = await AuthManager.Instance.RegisterAsync(email, password, username);
            Debug.Log($"[RegisterPanel] RegisterAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
                Debug.Log("[RegisterPanel] Register SUCCESS — loading gameplay scene");
                AuthUIManager.Instance.LoadGameplayScene();
            }
            else
            {
                Debug.LogWarning("[RegisterPanel] Register FAILED — check error from server above");
            }
        }

        private void OnBackToLoginClicked()
        {
            Debug.Log("[RegisterPanel] Back to Login button clicked");

            if (AuthUIManager.Instance == null)
            {
                Debug.LogError("[RegisterPanel] AuthUIManager.Instance is NULL — cannot navigate back");
                return;
            }

            AuthUIManager.Instance.ShowLogin();
            Debug.Log("[RegisterPanel] ShowLogin() called");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ShowError(string message)
        {
            Debug.LogWarning($"[RegisterPanel] ShowError: {message}");
            if (ErrorText == null) return;
            ErrorText.text = message;
            ErrorText.gameObject.SetActive(true);
        }

        private void ClearError()
        {
            if (ErrorText == null) return;
            ErrorText.text = string.Empty;
            ErrorText.gameObject.SetActive(false);
        }

        private void SetLoading(bool loading)
        {
            Debug.Log($"[RegisterPanel] SetLoading({loading})");
            if (RegisterButton != null) RegisterButton.interactable = !loading;
            if (LoadingIndicator != null) LoadingIndicator.SetActive(loading);
        }
    }
}
