using System;

namespace Auth.Models
{
    // ── Requests ──────────────────────────────────────────────────────────────

    [Serializable]
    public class RegisterRequest
    {
        public string email;
        public string password;
        public string username;
    }

    // Email login. Kept exactly as the original payload { email, password } so
    // existing email logins are unchanged. Unity's JsonUtility serializes ALL
    // public fields, so we must NOT add a username field here — an empty
    // "username":"" in the body can make the server reject the login.
    [Serializable]
    public class LoginRequest
    {
        public string email;
        public string password;
    }

    // Username login. Sent only when the typed identifier is NOT an email, so
    // the body is a clean { username, password } with no stray email field.
    [Serializable]
    public class UsernameLoginRequest
    {
        public string username;
        public string password;
    }

    [Serializable]
    public class GoogleAuthRequest
    {
        public string idToken;
    }

    [Serializable]
    public class AppleAuthRequest
    {
        public string identityToken;
        public string authorizationCode;
        public AppleFullName fullName;
    }

    [Serializable]
    public class AppleFullName
    {
        public string givenName;
        public string familyName;
    }

    [Serializable]
    public class ForgotPasswordRequest
    {
        public string email;
    }

    [Serializable]
    public class ResetPasswordRequest
    {
        public string token;
        public string newPassword;
    }

    [Serializable]
    public class ChangePasswordRequest
    {
        public string currentPassword;
        public string newPassword;
    }

    // ── Responses ─────────────────────────────────────────────────────────────

    // Top-level envelope: { "success": true, "data": { ... }, "timestamp": "..." }
    [Serializable]
    public class AuthResponse
    {
        public bool     success;
        public string   message;
        public AuthData data;
        public string   timestamp;

        // Convenience accessors so the rest of the code doesn't change
        public string   ResolvedToken => data?.accessToken ?? data?.token;
        public UserData user          => data?.user;
    }

    // data payload inside the envelope
    [Serializable]
    public class AuthData
    {
        public UserData user;
        public string   accessToken;
        public string   refreshToken;
        public string   token;
        public int      expiresIn;
    }

    [Serializable]
    public class RefreshRequest
    {
        public string refreshToken;
    }

    [Serializable]
    public class UserData
    {
        public string id;
        public string email;
        public string username;
        public string avatarUrl;
        public int    coins;
        public int    diamonds;
        public int    lives;
        public string subscriptionStatus;
        public bool   isBanned;
        public string createdAt;
    }

    [Serializable]
    public class MessageResponse
    {
        public bool success;
        public string message;
    }

    [Serializable]
    public class APIError
    {
        public string message;
        public int statusCode;
        public string error;
    }

    // ── Result wrapper ────────────────────────────────────────────────────────

    public class AuthResult<T>
    {
        public bool IsSuccess { get; }
        public T Data { get; }
        public string ErrorMessage { get; }
        public int StatusCode { get; }

        private AuthResult(bool success, T data, string error, int code)
        {
            IsSuccess = success;
            Data = data;
            ErrorMessage = error;
            StatusCode = code;
        }

        public static AuthResult<T> Success(T data, int code = 200) =>
            new AuthResult<T>(true, data, null, code);

        public static AuthResult<T> Failure(string error, int code = 0) =>
            new AuthResult<T>(false, default, error, code);
    }
}
