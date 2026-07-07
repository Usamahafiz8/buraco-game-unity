using UnityEngine;
using UnityEngine.UI;

namespace Auth.UI
{
    public class ChangePasswordPanel : MonoBehaviour
    {
        [Header("Input Fields")]
        public TMPro.TMP_InputField CurrentPasswordField;
        public TMPro.TMP_InputField NewPasswordField;
        public TMPro.TMP_InputField ConfirmNewPasswordField;

        [Header("Buttons")]
        public Button ChangeButton;
        public Button CancelButton;

        [Header("Feedback")]
        public TMPro.TMP_Text StatusText;
        public GameObject LoadingIndicator;

        private void Start()
        {
            Debug.Log("[ChangePasswordPanel] Start — wiring listeners");

            if (ChangeButton == null)             Debug.LogError("[ChangePasswordPanel] ChangeButton is not assigned!");
            if (CancelButton == null)             Debug.LogError("[ChangePasswordPanel] CancelButton is not assigned!");
            if (CurrentPasswordField == null)     Debug.LogError("[ChangePasswordPanel] CurrentPasswordField is not assigned!");
            if (NewPasswordField == null)         Debug.LogError("[ChangePasswordPanel] NewPasswordField is not assigned!");
            if (ConfirmNewPasswordField == null)  Debug.LogError("[ChangePasswordPanel] ConfirmNewPasswordField is not assigned!");
            if (AuthUIManager.Instance == null)   Debug.LogError("[ChangePasswordPanel] AuthUIManager.Instance is NULL");
            if (AuthManager.Instance == null)     Debug.LogError("[ChangePasswordPanel] AuthManager.Instance is NULL");

            if (ChangeButton != null)
                ChangeButton.onClick.AddListener(OnChangeClicked);

            if (CancelButton != null)
                CancelButton.onClick.AddListener(OnCancelClicked);

            ClearStatus();
            Debug.Log("[ChangePasswordPanel] Start — done");
        }

        private void OnEnable()
        {
            Debug.Log("[ChangePasswordPanel] Panel shown");

            if (AuthManager.Instance == null)
            {
                Debug.LogError("[ChangePasswordPanel] AuthManager.Instance is NULL in OnEnable");
                return;
            }

            if (!AuthManager.Instance.IsLoggedIn)
            {
                Debug.LogWarning("[ChangePasswordPanel] User is not logged in — redirecting to Login");
                AuthUIManager.Instance.ShowLogin();
                return;
            }

            ClearStatus();
            SetLoading(false);
            ClearFields();
        }

        // ── Button handlers ───────────────────────────────────────────────────

        private async void OnChangeClicked()
        {
            Debug.Log("[ChangePasswordPanel] Change Password button clicked");

            var current         = CurrentPasswordField.text;
            var newPassword     = NewPasswordField.text;
            var confirmPassword = ConfirmNewPasswordField.text;

            Debug.Log($"[ChangePasswordPanel] current length={current.Length}, newPassword length={newPassword.Length}");

            if (string.IsNullOrEmpty(current) || string.IsNullOrEmpty(newPassword))
            {
                Debug.LogWarning("[ChangePasswordPanel] Validation failed — fields empty");
                ShowStatus("All fields are required.", isError: true);
                return;
            }

            if (newPassword != confirmPassword)
            {
                Debug.LogWarning("[ChangePasswordPanel] Validation failed — new passwords don't match");
                ShowStatus("New passwords do not match.", isError: true);
                return;
            }

            if (newPassword.Length < 8)
            {
                Debug.LogWarning($"[ChangePasswordPanel] Validation failed — new password too short ({newPassword.Length} chars)");
                ShowStatus("New password must be at least 8 characters.", isError: true);
                return;
            }

            if (current == newPassword)
            {
                Debug.LogWarning("[ChangePasswordPanel] Validation failed — new password same as current");
                ShowStatus("New password must differ from current password.", isError: true);
                return;
            }

            SetLoading(true);
            Debug.Log("[ChangePasswordPanel] Calling AuthManager.ChangePasswordAsync...");
            var ok = await AuthManager.Instance.ChangePasswordAsync(current, newPassword);
            Debug.Log($"[ChangePasswordPanel] ChangePasswordAsync returned: {ok}");
            SetLoading(false);

            if (ok)
            {
                Debug.Log("[ChangePasswordPanel] Change Password SUCCESS");
                ShowStatus("Password changed successfully.", isError: false);
                ClearFields();
            }
            else
            {
                Debug.LogWarning("[ChangePasswordPanel] Change Password FAILED — check server error above");
            }
        }

        private void OnCancelClicked()
        {
            Debug.Log("[ChangePasswordPanel] Cancel button clicked — hiding panel");
            gameObject.SetActive(false);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void ShowStatus(string message, bool isError)
        {
            Debug.Log($"[ChangePasswordPanel] ShowStatus (error={isError}): {message}");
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

        private void ClearFields()
        {
            if (CurrentPasswordField != null)    CurrentPasswordField.text = string.Empty;
            if (NewPasswordField != null)        NewPasswordField.text = string.Empty;
            if (ConfirmNewPasswordField != null) ConfirmNewPasswordField.text = string.Empty;
        }

        private void SetLoading(bool loading)
        {
            Debug.Log($"[ChangePasswordPanel] SetLoading({loading})");
            if (ChangeButton != null) ChangeButton.interactable = !loading;
            if (LoadingIndicator != null) LoadingIndicator.SetActive(loading);
        }
    }
}
