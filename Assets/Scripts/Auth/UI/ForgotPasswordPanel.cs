using UnityEngine;
using UnityEngine.UI;

namespace Auth.UI
{
    public class ForgotPasswordPanel : MonoBehaviour
    {
        [Header("Input Fields")]
        public TMPro.TMP_InputField EmailField;

        [Header("Buttons")]
        public Button SendResetButton;
        public Button BackToLoginButton;

        [Header("Feedback")]
        public TMPro.TMP_Text StatusText;
        public GameObject LoadingIndicator;

        private void Start()
        {
            Debug.Log("[ForgotPasswordPanel] Start — wiring listeners");

            if (SendResetButton == null)   Debug.LogError("[ForgotPasswordPanel] SendResetButton is not assigned!");
            if (BackToLoginButton == null) Debug.LogError("[ForgotPasswordPanel] BackToLoginButton is not assigned!");
            if (EmailField == null)        Debug.LogError("[ForgotPasswordPanel] EmailField is not assigned!");
            if (AuthUIManager.Instance == null) Debug.LogError("[ForgotPasswordPanel] AuthUIManager.Instance is NULL");
            if (AuthManager.Instance == null)   Debug.LogError("[ForgotPasswordPanel] AuthManager.Instance is NULL");

            if (SendResetButton != null)
                SendResetButton.onClick.AddListener(OnSendResetClicked);

            if (BackToLoginButton != null)
                BackToLoginButton.onClick.AddListener(OnBackToLoginClicked);

            ClearStatus();
            Debug.Log("[ForgotPasswordPanel] Start — done");
        }

        private void OnEnable()
        {
            Debug.Log("[ForgotPasswordPanel] Panel shown");
            ClearStatus();
            SetLoading(false);
            if (EmailField != null) EmailField.text = string.Empty;
            if (SendResetButton != null) SendResetButton.interactable = true;
        }

        // ── Button handlers ───────────────────────────────────────────────────

        private async void OnSendResetClicked()
        {
            Debug.Log("[ForgotPasswordPanel] Send Reset button clicked");

            var email = EmailField.text.Trim();
            Debug.Log($"[ForgotPasswordPanel] email='{email}'");

            if (string.IsNullOrEmpty(email))
            {
                Debug.LogWarning("[ForgotPasswordPanel] Validation failed — email is empty");
                ShowStatus("Please enter your email address.", isError: true);
                return;
            }

            SetLoading(true);
            Debug.Log("[ForgotPasswordPanel] Calling AuthManager.ForgotPasswordAsync...");
            var ok = await AuthManager.Instance.ForgotPasswordAsync(email);
            Debug.Log($"[ForgotPasswordPanel] ForgotPasswordAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
                Debug.Log("[ForgotPasswordPanel] Reset email sent successfully");
                ShowStatus("Reset email sent! Check your inbox for the OTP code.", isError: false);
                SendResetButton.interactable = false;
            }
            else
            {
                Debug.LogWarning("[ForgotPasswordPanel] ForgotPassword FAILED — check server error above");
            }
        }

        private void OnBackToLoginClicked()
        {
            Debug.Log("[ForgotPasswordPanel] Back to Login button clicked");

            if (AuthUIManager.Instance == null)
            {
                Debug.LogError("[ForgotPasswordPanel] AuthUIManager.Instance is NULL — cannot navigate back");
                return;
            }

            AuthUIManager.Instance.ShowLogin();
            Debug.Log("[ForgotPasswordPanel] ShowLogin() called");
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ShowStatus(string message, bool isError)
        {
            Debug.Log($"[ForgotPasswordPanel] ShowStatus (error={isError}): {message}");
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
            Debug.Log($"[ForgotPasswordPanel] SetLoading({loading})");
            if (SendResetButton != null) SendResetButton.interactable = !loading;
            if (LoadingIndicator != null) LoadingIndicator.SetActive(loading);
        }
    }
}
