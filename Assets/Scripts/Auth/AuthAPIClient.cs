using System;
using System.Text;
using System.Threading.Tasks;
using Auth.Models;
using UnityEngine;
using UnityEngine.Networking;

namespace Auth
{
    // Bypasses SSL certificate validation — use only for dev/self-signed certs.
    // Kept as a static singleton so it is never garbage-collected mid-request.
    internal class BypassCertificateHandler : CertificateHandler
    {
        public static readonly BypassCertificateHandler Instance = new BypassCertificateHandler();
        protected override bool ValidateCertificate(byte[] certificateData) => true;
    }

    public class AuthAPIClient
    {
        public bool BypassSslValidation { get; set; } = false;
        private readonly string _baseUrl;
        private Func<string> _tokenProvider;

        public AuthAPIClient(string baseUrl, Func<string> tokenProvider = null)
        {
            _baseUrl = baseUrl.TrimEnd('/');
            _tokenProvider = tokenProvider;

            // if (_baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                // Debug.LogWarning(
                //     "[AuthAPIClient] Base URL uses HTTP, not HTTPS. Unity blocks insecure connections by default.\n" +
                //     "Fix option A (recommended): change your base URL to https://\n" +
                //     "Fix option B (dev only): Project Settings → Player → Other Settings → " +
                //     "\"Allow downloads over HTTP\" → set to 'Always allowed'");

           // Debug.Log($"[AuthAPIClient] Initialized. BaseUrl={_baseUrl} | BypassSsl={BypassSslValidation} (set after construction via property)");
        }

        public void SetTokenProvider(Func<string> provider) => _tokenProvider = provider;

        // ── Auth endpoints ────────────────────────────────────────────────────

        public Task<AuthResult<AuthResponse>> RegisterAsync(RegisterRequest req) =>
            PostAsync<AuthResponse>("/v1/auth/register", req, requiresAuth: false);

        public Task<AuthResult<AuthResponse>> LoginAsync(LoginRequest req) =>
            PostAsync<AuthResponse>("/v1/auth/login", req, requiresAuth: false);

        public Task<AuthResult<AuthResponse>> LoginAsync(UsernameLoginRequest req) =>
            PostAsync<AuthResponse>("/v1/auth/login", req, requiresAuth: false);

        public Task<AuthResult<AuthResponse>> RefreshAsync(RefreshRequest req) =>
            PostAsync<AuthResponse>("/v1/auth/refresh", req, requiresAuth: false);

        public Task<AuthResult<AuthResponse>> LoginWithGoogleAsync(GoogleAuthRequest req) =>
            PostAsync<AuthResponse>("/v1/auth/google", req, requiresAuth: false);

        public Task<AuthResult<AuthResponse>> LoginWithAppleAsync(AppleAuthRequest req) =>
            PostAsync<AuthResponse>("/v1/auth/apple", req, requiresAuth: false);

        public Task<AuthResult<MessageResponse>> LogoutAsync() =>
            PostAsync<MessageResponse>("/v1/auth/logout", null, requiresAuth: true);

        public Task<AuthResult<MessageResponse>> ForgotPasswordAsync(ForgotPasswordRequest req) =>
            PostAsync<MessageResponse>("/v1/auth/forgot-password", req, requiresAuth: false);

        public Task<AuthResult<MessageResponse>> ResetPasswordAsync(ResetPasswordRequest req) =>
            PostAsync<MessageResponse>("/v1/auth/reset-password", req, requiresAuth: false);

        public Task<AuthResult<MessageResponse>> ChangePasswordAsync(ChangePasswordRequest req) =>
            PutAsync<MessageResponse>("/v1/auth/change-password", req, requiresAuth: true);

        // ── HTTP helpers ──────────────────────────────────────────────────────

        private async Task<AuthResult<T>> PostAsync<T>(string path, object body, bool requiresAuth)
        {
            using var request = BuildRequest(path, UnityWebRequest.kHttpVerbPOST, body, requiresAuth);
            return await SendAsync<T>(request);
        }

        private async Task<AuthResult<T>> PutAsync<T>(string path, object body, bool requiresAuth)
        {
            using var request = BuildRequest(path, UnityWebRequest.kHttpVerbPUT, body, requiresAuth);
            return await SendAsync<T>(request);
        }

        private UnityWebRequest BuildRequest(string path, string method, object body, bool requiresAuth)
        {
            var url = _baseUrl + path;
            var request = new UnityWebRequest(url, method);

            if (body != null)
            {
                var json = JsonUtility.ToJson(body);
                var bytes = Encoding.UTF8.GetBytes(json);
                request.uploadHandler = new UploadHandlerRaw(bytes);
                request.SetRequestHeader("Content-Type", "application/json");
            }

            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Accept", "application/json");

            if (BypassSslValidation)
            {
             //   Debug.Log($"[AuthAPIClient] SSL bypass ACTIVE for {url}");
                request.certificateHandler = BypassCertificateHandler.Instance;
            }
            else
            {
           //     Debug.Log($"[AuthAPIClient] SSL bypass INACTIVE for {url} — if SSL fails, tick 'Bypass Ssl Validation' on AuthManager");
            }

            if (requiresAuth)
            {
                var token = _tokenProvider?.Invoke();
                if (!string.IsNullOrEmpty(token))
                    request.SetRequestHeader("Authorization", $"Bearer {token}");
            }

            return request;
        }

        private static async Task<AuthResult<T>> SendAsync<T>(UnityWebRequest request)
        {
            var tcs = new TaskCompletionSource<bool>();
            UnityWebRequestAsyncOperation op;
            try
            {
                op = request.SendWebRequest();
            }
            catch (InvalidOperationException ex)
            {
                var msg = ex.Message.Contains("nsecure")
                    ? "HTTP is blocked. Use https:// OR enable 'Allow downloads over HTTP' in Project Settings → Player → Other Settings."
                    : ex.Message;
           //     Debug.LogError($"[AuthAPIClient] Cannot send request to '{request.url}': {msg}");
                return AuthResult<T>.Failure(msg);
            }

            op.completed += _ => tcs.SetResult(true);
            await tcs.Task;

            var responseText = request.downloadHandler?.text ?? string.Empty;
            var code = (int)request.responseCode;

            if (request.result == UnityWebRequest.Result.Success ||
                (code >= 200 && code < 300))
            {
                try
                {
                    var data = JsonUtility.FromJson<T>(responseText);
                    return AuthResult<T>.Success(data, code);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[AuthAPIClient] Failed to parse response: {ex.Message}\n{responseText}");
                    return AuthResult<T>.Failure("Invalid server response", code);
                }
            }

            // request.error carries the real reason for network-level failures
            // (SSL handshake failure, host unreachable, DNS, timeout, etc.) that
            // never produce an HTTP status code. Without surfacing it we always
            // mapped code=0 to a generic "Network error" with no actionable
            // diagnostic — making it impossible to tell SSL from DNS from "wrong
            // URL" by reading the message.
            string rawError = request.error;

            Debug.LogWarning(
                $"[AuthAPIClient] {request.method} {request.url} → " +
                $"code={code} result={request.result} error='{rawError}' " +
                $"body='{Truncate(responseText, 400)}'"
            );

            var serverMessage = ParseServerMessage(responseText);
            var errorMessage = ToFriendlyMessage(code, serverMessage);

            // For network-level failures (code 0), suffix the raw transport reason
            // so the toast tells you whether it's SSL, host-not-found, etc.
            if (code == 0 && !string.IsNullOrEmpty(rawError))
                errorMessage = $"{errorMessage}\n({rawError})";

            return AuthResult<T>.Failure(errorMessage, code);
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        // Extracts the server-provided message from the JSON body, or null
        // when the body has no readable message. Does NOT fall back to Unity's
        // raw request.error (e.g. "401 Unauthorized"), which is not user-friendly.
        private static string ParseServerMessage(string responseText)
        {
            if (string.IsNullOrEmpty(responseText))
                return null;

            try
            {
                var err = JsonUtility.FromJson<APIError>(responseText);
                return string.IsNullOrEmpty(err?.message) ? null : err.message;
            }
            catch
            {
                return null;
            }
        }

        // Turns a status code (+ optional server message) into a message a
        // non-technical user can understand. For validation-style codes we
        // prefer the server's own message (it usually explains what's wrong);
        // for everything else we map to a friendly default.
        private static string ToFriendlyMessage(int code, string serverMessage)
        {
            switch (code)
            {
                case 0:
                    return "Network error. Please check your connection and try again.";
                case 400:
                case 422:
                    return string.IsNullOrEmpty(serverMessage)
                        ? "Please check your details and try again."
                        : serverMessage;
                case 401:
                    return "Incorrect email/username or password.";
                case 403:
                    return "Access denied. Please try again.";
                case 404:
                    return "Account not found. Please check your email or username.";
                case 409:
                    return "An account with this email already exists.";
                case 429:
                    return "Too many attempts. Please wait a moment and try again.";
                default:
                    if (code >= 500)
                        return "Server error. Please try again later.";

                    return string.IsNullOrEmpty(serverMessage)
                        ? "Something went wrong. Please try again."
                        : serverMessage;
            }
        }
    }
}
