using UnityEngine;
using UnityEngine.UI;

namespace Auth.UI
{
    public class ResetPasswordPanel : MonoBehaviour
    {
        [Header("Input Fields")]
        public TMPro.TMP_InputField OtpTokenField;
        public TMPro.TMP_InputField NewPasswordField;
        public TMPro.TMP_InputField ConfirmNewPasswordField;

        [Header("Buttons")]
        public Button ResetButton;
        public Button BackButton;

        [Header("Feedback")]
        public TMPro.TMP_Text StatusText;
        public GameObject LoadingIndicator;

        private void Start()
        {
            Debug.Log("[ResetPasswordPanel] Start — wiring listeners");

            if (ResetButton == null)              Debug.LogError("[ResetPasswordPanel] ResetButton is not assigned!");
            if (BackButton == null)               Debug.LogError("[ResetPasswordPanel] BackButton is not assigned!");
            if (OtpTokenField == null)            Debug.LogError("[ResetPasswordPanel] OtpTokenField is not assigned!");
            if (NewPasswordField == null)         Debug.LogError("[ResetPasswordPanel] NewPasswordField is not assigned!");
            if (ConfirmNewPasswordField == null)  Debug.LogError("[ResetPasswordPanel] ConfirmNewPasswordField is not assigned!");
            if (AuthUIManager.Instance == null)   Debug.LogError("[ResetPasswordPanel] AuthUIManager.Instance is NULL");
            if (AuthManager.Instance == null)     Debug.LogError("[ResetPasswordPanel] AuthManager.Instance is NULL");

            if (ResetButton != null)
                ResetButton.onClick.AddListener(OnResetClicked);

            if (BackButton != null)
                BackButton.onClick.AddListener(OnBackClicked);

            ClearStatus();
            Debug.Log("[ResetPasswordPanel] Start — done");
        }

        private void OnEnable()
        {
            Debug.Log("[ResetPasswordPanel] Panel shown");
            ClearStatus();
            SetLoading(false);
            if (ResetButton != null) ResetButton.interactable = true;
        }

        // ── Button handlers ───────────────────────────────────────────────────

        private async void OnResetClicked()
        {
            Debug.Log("[ResetPasswordPanel] Reset button clicked");

            var token           = OtpTokenField.text.Trim();
            var newPassword     = NewPasswordField.text;
            var confirmPassword = ConfirmNewPasswordField.text;

            Debug.Log($"[ResetPasswordPanel] token length={token.Length}, newPassword length={newPassword.Length}");

            if (string.IsNullOrEmpty(token))
            {
                Debug.LogWarning("[ResetPasswordPanel] Validation failed — OTP token empty");
                ShowStatus("Please enter the OTP code from your email.", isError: true);
                return;
            }

            if (string.IsNullOrEmpty(newPassword))
            {
                Debug.LogWarning("[ResetPasswordPanel] Validation failed — new password empty");
                ShowStatus("Please enter a new password.", isError: true);
                return;
            }

            if (newPassword != confirmPassword)
            {
                Debug.LogWarning("[ResetPasswordPanel] Validation failed — passwords don't match");
                ShowStatus("Passwords do not match.", isError: true);
                return;
            }

            if (newPassword.Length < 8)
            {
                Debug.LogWarning($"[ResetPasswordPanel] Validation failed — password too short ({newPassword.Length} chars)");
                ShowStatus("Password must be at least 8 characters.", isError: true);
                return;
            }

            SetLoading(true);
            Debug.Log("[ResetPasswordPanel] Calling AuthManager.ResetPasswordAsync...");
            var ok = await AuthManager.Instance.ResetPasswordAsync(token, newPassword);
            Debug.Log($"[ResetPasswordPanel] ResetPasswordAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
                Debug.Log("[ResetPasswordPanel] Password reset SUCCESS");
                ShowStatus("Password reset successfully! You can now log in.", isError: false);
                ResetButton.interactable = false;
            }
            else
            {
                Debug.LogWarning("[ResetPasswordPanel] Password reset FAILED — check server error above");
            }
        }

        private void OnBackClicked()
        {
            Debug.Log("[ResetPasswordPanel] Back button clicked");

            if (AuthUIManager.Instance == null)
            {
                Debug.LogError("[ResetPasswordPanel] AuthUIManager.Instance is NULL — cannot navigate back");
                return;
            }

            AuthUIManager.Instance.ShowForgotPassword();
            Debug.Log("[ResetPasswordPanel] ShowForgotPassword() called");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ShowStatus(string message, bool isError)
        {
            Debug.Log($"[ResetPasswordPanel] ShowStatus (error={isError}): {message}");
            if (StatusText == null) return;
            StatusText.text = message;
            StatusText.color = isError ? UnityEngine.Color.red : UnityEngine.Color.green;
            StatusText.gameObject.SetActive(true);
        }

        private void ClearStatus()
        {
            if (StatusText == null) return;
            StatusText.text = string.Empty;
            StatusText.gameObject.SetActive(false);
        }

        private void SetLoading(bool loading)
        {
            Debug.Log($"[ResetPasswordPanel] SetLoading({loading})");
            if (ResetButton != null) ResetButton.interactable = !loading;
            if (LoadingIndicator != null) LoadingIndicator.SetActive(loading);
        }
    }
}
