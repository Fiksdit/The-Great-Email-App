// FILE: src/GreatEmailApp.Core/Auth/MailOAuthService.cs
// Created: 2026-12-04 | Revised: 2026-12-30 | Rev: 2
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 2: Google Calendar sign-in, with its own permission (P2-18).
//
// "Sign in with Microsoft / Google" for mail accounts (roadmap P3-4).
// Outlook.com / Hotmail / Microsoft 365 and Gmail no longer take a plain
// password over IMAP/SMTP; they want an OAuth2 access token (SASL XOAUTH2).
//
// Same hand-rolled loopback + PKCE flow as FirebaseAuthService (no MSAL, no
// Google.Apis — rulebook: no new NuGet). Per account:
//   - the long-lived refresh token lives in a DPAPI file
//     (%LOCALAPPDATA%\GreatEmailApp\mail-tokens\{accountId}.dat). Not Credential
//     Manager: its 2,560-byte blob cap is smaller than a Microsoft refresh token.
//   - the short-lived access token (~1 h) is cached in memory and refreshed on
//     demand. Microsoft rotates refresh tokens; the new one is saved each time.
//   - Credential Manager holds a marker ("oauth:microsoft") so every existing
//     "is there a password for this account?" check keeps working unchanged.

using System.Collections.Concurrent;
using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GreatEmailApp.Core.Config;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Storage;

namespace GreatEmailApp.Core.Auth;

/// <summary>Values of <see cref="Account.AuthMethod"/>. A string, not an enum:
/// synced enums are frozen (an older PC can't read a new member).</summary>
public static class MailAuthMethod
{
    public const string Password  = "";
    public const string Microsoft = "microsoft";
    public const string Google    = "google";
    /// <summary>The calendar panel's own sign-in (P2-18). Never an account's AuthMethod.</summary>
    public const string GoogleCalendar = "google-calendar";

    public static bool IsOAuth(string? method) => !string.IsNullOrEmpty(method);

    /// <summary>What goes in Credential Manager for an OAuth account, in place of a password.</summary>
    public static string CredentialMarker(string method) => "oauth:" + method;

    public static string ProviderName(string? method) => method switch
    {
        Microsoft => "Microsoft",
        Google    => "Google",
        GoogleCalendar => "Google Calendar",
        _         => "password",
    };

    /// <summary>
    /// The access token for an OAuth account, or an <see cref="AuthenticationException"/>
    /// whose message tells the user what to do. Used by ImapService and SmtpService.
    /// </summary>
    public static async Task<string> RequireAccessTokenAsync(
        IMailTokenSource? tokens, Account account, CancellationToken ct)
    {
        if (tokens is null)
            throw new AuthenticationException($"{ProviderName(account.AuthMethod)} sign-in isn't available in this build.");
        var r = await tokens.GetAccessTokenAsync(account, ct).ConfigureAwait(false);
        return r switch
        {
            Result<string>.Ok ok => ok.Value,
            Result<string>.Fail f => throw new AuthenticationException(f.Error),
            _ => throw new AuthenticationException("Sign-in failed."),
        };
    }
}

/// <summary>Hands out fresh access tokens for OAuth mail accounts.</summary>
public interface IMailTokenSource
{
    /// <summary>True when this PC holds a sign-in (refresh token) for the account.</summary>
    bool HasSignIn(string accountId);

    Task<Result<string>> GetAccessTokenAsync(Account account, CancellationToken ct = default);
}

/// <summary>A completed browser sign-in, before it's tied to an account.</summary>
public sealed record MailSignInResult(
    string Method, string EmailAddress, string? DisplayName,
    string RefreshToken, string AccessToken, DateTimeOffset ExpiresAt);

public sealed class MailOAuthService : IMailTokenSource
{
    private sealed record Provider(
        string Method, string AuthorizeUrl, string TokenUrl,
        string ClientId, string? ClientSecret, string Scopes, string RedirectHost,
        string ExtraAuthParams);

    private readonly HttpClient _http;
    private readonly Dictionary<string, Provider> _providers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _accessCache = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private const string MicrosoftMailScopes =
        "https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access";

    public MailOAuthService(AppConfig config, HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        var msId = config.MicrosoftOAuth?.ClientId;
        if (!string.IsNullOrWhiteSpace(msId))
        {
            _providers[MailAuthMethod.Microsoft] = new Provider(
                MailAuthMethod.Microsoft,
                "https://login.microsoftonline.com/common/oauth2/v2.0/authorize",
                "https://login.microsoftonline.com/common/oauth2/v2.0/token",
                msId.Trim(), null,
                MicrosoftMailScopes + " openid email profile",
                // Azure's loopback rule matches "http://localhost" on any port.
                "localhost",
                "&prompt=select_account");
        }

        if (!string.IsNullOrWhiteSpace(config.GoogleOAuth.DesktopClientId))
        {
            _providers[MailAuthMethod.Google] = new Provider(
                MailAuthMethod.Google,
                "https://accounts.google.com/o/oauth2/v2/auth",
                "https://oauth2.googleapis.com/token",
                config.GoogleOAuth.DesktopClientId, config.GoogleOAuth.DesktopClientSecret,
                // Restricted scope: works for listed test users until Google verifies the app.
                "https://mail.google.com/ openid email profile",
                "127.0.0.1",
                "&access_type=offline&prompt=consent");
            _providers[MailAuthMethod.GoogleCalendar] = _providers[MailAuthMethod.Google] with
            {
                Method = MailAuthMethod.GoogleCalendar,
                Scopes = "https://www.googleapis.com/auth/calendar.events openid email",
            };
        }
    }

    /// <summary>False when the app has no client ID for this provider (e.g. no Azure registration yet).</summary>
    public bool IsConfigured(string method) => _providers.ContainsKey(method);

    public bool HasSignIn(string accountId) => File.Exists(TokenPath(accountId));

    // --------------------------------------------------------------------- //
    // Browser sign-in
    // --------------------------------------------------------------------- //

    /// <summary>
    /// Open the browser, let the user sign in, and return the tokens and email
    /// address. Nothing is saved — call <see cref="SaveSignIn"/> once the
    /// account exists.
    /// </summary>
    public async Task<Result<MailSignInResult>> SignInAsync(
        string method, string? loginHint, CancellationToken ct = default)
    {
        if (!_providers.TryGetValue(method, out var p))
            return Result.Fail<MailSignInResult>(
                $"{MailAuthMethod.ProviderName(method)} sign-in isn't set up in this copy of the app yet.");

        try
        {
            var (verifier, challenge) = FirebaseAuthService.GeneratePkce();
            var state = FirebaseAuthService.RandomToken(16);
            int port = FirebaseAuthService.GetFreeLoopbackPort();
            var redirectUri = $"http://{p.RedirectHost}:{port}/";

            using var listener = new HttpListener();
            listener.Prefixes.Add(redirectUri);
            listener.Start();

            var authUrl = p.AuthorizeUrl +
                $"?client_id={Uri.EscapeDataString(p.ClientId)}" +
                $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                "&response_type=code" +
                $"&scope={Uri.EscapeDataString(p.Scopes)}" +
                $"&code_challenge={Uri.EscapeDataString(challenge)}" +
                "&code_challenge_method=S256" +
                $"&state={Uri.EscapeDataString(state)}" +
                p.ExtraAuthParams +
                (string.IsNullOrWhiteSpace(loginHint) ? "" : $"&login_hint={Uri.EscapeDataString(loginHint.Trim())}");
            FirebaseAuthService.OpenBrowser(authUrl);

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            var contextTask = listener.GetContextAsync();
            var done = await Task.WhenAny(contextTask, Task.Delay(Timeout.Infinite, linked.Token)).ConfigureAwait(false);
            if (done != contextTask)
            {
                listener.Stop();
                return Result.Fail<MailSignInResult>("Sign-in cancelled or timed out.");
            }
            var context = await contextTask.ConfigureAwait(false);
            var query = context.Request.QueryString;

            async Task<Result<MailSignInResult>> FailAsync(string msg)
            {
                await FirebaseAuthService.WriteBrowserPageAsync(context, success: false, msg, ct).ConfigureAwait(false);
                listener.Stop();
                return Result.Fail<MailSignInResult>(msg);
            }

            if (query["error"] is { } error)
            {
                var desc = query["error_description"];
                return await FailAsync(error == "access_denied"
                    ? "Sign-in was cancelled, or the app wasn't given access to your " + (method == MailAuthMethod.GoogleCalendar ? "calendar." : "mail.")
                    : $"Sign-in error: {error}{(string.IsNullOrEmpty(desc) ? "" : " — " + desc)}").ConfigureAwait(false);
            }
            if (query["code"] is not { } code) return await FailAsync("The sign-in response had no code.").ConfigureAwait(false);
            if (query["state"] != state) return await FailAsync("Sign-in state mismatch (possible CSRF).").ConfigureAwait(false);

            var form = new List<KeyValuePair<string, string>>
            {
                new("client_id", p.ClientId),
                new("code", code),
                new("code_verifier", verifier),
                new("grant_type", "authorization_code"),
                new("redirect_uri", redirectUri),
            };
            if (p.ClientSecret is not null) form.Add(new("client_secret", p.ClientSecret));
            if (p.Method == MailAuthMethod.Microsoft) form.Add(new("scope", p.Scopes));

            var (tokenResult, _) = await PostTokenAsync(p, form, ct).ConfigureAwait(false);
            if (tokenResult is Result<TokenResponse>.Fail tf) return await FailAsync(tf.Error).ConfigureAwait(false);
            var tokens = ((Result<TokenResponse>.Ok)tokenResult).Value;

            if (string.IsNullOrEmpty(tokens.RefreshToken))
                return await FailAsync("The sign-in didn't include offline access, so the app couldn't stay signed in.").ConfigureAwait(false);

            var (email, name) = ReadIdentity(tokens.IdToken);
            if (string.IsNullOrWhiteSpace(email))
                return await FailAsync("The sign-in didn't say which email address it was for.").ConfigureAwait(false);

            await FirebaseAuthService.WriteBrowserPageAsync(context, success: true, null, ct).ConfigureAwait(false);
            listener.Stop();

            return Result.Ok(new MailSignInResult(
                p.Method, email.Trim(), name, tokens.RefreshToken!, tokens.AccessToken,
                DateTimeOffset.UtcNow.AddSeconds(tokens.ExpiresIn > 0 ? tokens.ExpiresIn : 3600)));
        }
        catch (Exception ex)
        {
            return Result.Fail<MailSignInResult>($"Sign-in failed: {ex.Message}", ex);
        }
    }

    /// <summary>Tie a completed sign-in to an account on this PC.</summary>
    public void SaveSignIn(string accountId, MailSignInResult signIn)
    {
        WriteRefreshToken(accountId, signIn.RefreshToken);
        _accessCache[accountId] = (signIn.AccessToken, signIn.ExpiresAt);
    }

    /// <summary>Remove this PC's sign-in for the account (account removed, or the sign-in was rejected).</summary>
    public void Forget(string accountId)
    {
        _accessCache.TryRemove(accountId, out _);
        try { File.Delete(TokenPath(accountId)); } catch { }
    }

    // --------------------------------------------------------------------- //
    // Access tokens
    // --------------------------------------------------------------------- //

    public async Task<Result<string>> GetAccessTokenAsync(Account account, CancellationToken ct = default)
    {
        var name = MailAuthMethod.ProviderName(account.AuthMethod);
        if (TryCached(account.Id) is { } cached) return Result.Ok(cached);
        if (!_providers.TryGetValue(account.AuthMethod, out var p))
            return Result.Fail<string>($"{name} sign-in isn't set up in this copy of the app.");

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Another caller may have refreshed while we waited.
            if (TryCached(account.Id) is { } again) return Result.Ok(again);

            var refresh = ReadRefreshToken(account.Id);
            if (string.IsNullOrEmpty(refresh))
                return Result.Fail<string>(
                    $"{name} sign-in needed on this PC for {account.EmailAddress}. Click \"Sign in again\" under the account in the sidebar.");

            var form = new List<KeyValuePair<string, string>>
            {
                new("client_id", p.ClientId),
                new("grant_type", "refresh_token"),
                new("refresh_token", refresh),
            };
            if (p.ClientSecret is not null) form.Add(new("client_secret", p.ClientSecret));
            if (p.Method == MailAuthMethod.Microsoft) form.Add(new("scope", MicrosoftMailScopes));

            var (result, rejected) = await PostTokenAsync(p, form, ct).ConfigureAwait(false);
            if (result is Result<TokenResponse>.Fail f)
            {
                if (!rejected) return Result.Fail<string>($"Couldn't reach {name} to refresh the sign-in: {f.Error}");
                // Revoked, password changed, or expired after long disuse. Drop it so
                // the sidebar offers "Sign in again" instead of failing forever.
                Forget(account.Id);
                return Result.Fail<string>(
                    $"{name} sign-in for {account.EmailAddress} has expired. Click \"Sign in again\" under the account in the sidebar.");
            }

            var t = ((Result<TokenResponse>.Ok)result).Value;
            if (!string.IsNullOrEmpty(t.RefreshToken) && t.RefreshToken != refresh)
                WriteRefreshToken(account.Id, t.RefreshToken);
            var expires = DateTimeOffset.UtcNow.AddSeconds(t.ExpiresIn > 0 ? t.ExpiresIn : 3600);
            _accessCache[account.Id] = (t.AccessToken, expires);
            return Result.Ok(t.AccessToken);
        }
        finally { _refreshGate.Release(); }
    }

    private string? TryCached(string accountId) =>
        _accessCache.TryGetValue(accountId, out var c) && c.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)
            ? c.Token : null;

    /// <returns>The result, plus Rejected = true when the provider refused the grant (vs. a network/5xx problem).</returns>
    private async Task<(Result<TokenResponse> Result, bool Rejected)> PostTokenAsync(
        Provider p, List<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.PostAsync(p.TokenUrl, new FormUrlEncodedContent(form), ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var rejected = resp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized;
                return (Result.Fail<TokenResponse>($"{(int)resp.StatusCode} {DescribeTokenError(body)}"), rejected);
            }
            var parsed = JsonSerializer.Deserialize<TokenResponse>(body, JsonOpts);
            if (parsed is null || string.IsNullOrEmpty(parsed.AccessToken))
                return (Result.Fail<TokenResponse>("The token response had no access token."), false);
            return (Result.Ok(parsed), false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return (Result.Fail<TokenResponse>(ex.Message, ex), false);
        }
    }

    /// <summary>"error_description" (or "error") from an OAuth error body, never the raw body.</summary>
    internal static string DescribeTokenError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error_description", out var d) && d.GetString() is { Length: > 0 } desc)
            {
                // Microsoft appends trace/correlation ids after the first line.
                var firstLine = desc.Split('\n', '\r')[0].Trim();
                return firstLine.Length > 300 ? firstLine[..300] : firstLine;
            }
            if (root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                return e.GetString() ?? "unknown error";
        }
        catch (JsonException) { }
        return "unknown error";
    }

    /// <summary>
    /// Email address and name from an OpenID id_token. Not a security check —
    /// the token came straight from the provider over TLS; this only labels the account.
    /// Microsoft personal accounts may omit "email" and carry "preferred_username".
    /// </summary>
    internal static (string? Email, string? Name) ReadIdentity(string? idToken)
    {
        if (string.IsNullOrEmpty(idToken)) return (null, null);
        var parts = idToken.Split('.');
        if (parts.Length < 2) return (null, null);
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            var root = doc.RootElement;
            string? Get(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            var email = Get("email");
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            {
                var pref = Get("preferred_username");
                email = pref is not null && pref.Contains('@') ? pref : email;
            }
            return (email, Get("name"));
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return (null, null);
        }
    }

    // --------------------------------------------------------------------- //
    // Refresh-token files (DPAPI, current user)
    // --------------------------------------------------------------------- //

    private static string TokenPath(string accountId)
    {
        // Account ids are GUID "N" strings; strip anything else so the id can't
        // step outside the folder.
        var safe = new string(accountId.Where(char.IsLetterOrDigit).ToArray());
        return Path.Combine(AppPaths.MailTokensFolder, safe + ".dat");
    }

    private static byte[] Entropy(string accountId) =>
        Encoding.UTF8.GetBytes("GreatEmailApp::MailOAuth::v1::" + accountId);

    private static string? ReadRefreshToken(string accountId)
    {
        var path = TokenPath(accountId);
        if (!File.Exists(path)) return null;
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy(accountId), DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException)
        {
            // Copied from another PC / user, or corrupt: unusable here.
            try { File.Delete(path); } catch { }
            return null;
        }
    }

    private static void WriteRefreshToken(string accountId, string refreshToken)
    {
        Directory.CreateDirectory(AppPaths.MailTokensFolder);
        var cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(refreshToken), Entropy(accountId), DataProtectionScope.CurrentUser);
        var path = TokenPath(accountId);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, cipher);
        File.Move(tmp, path, overwrite: true);
    }

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")]  string AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("id_token")]      string? IdToken,
        [property: JsonPropertyName("expires_in")]    int ExpiresIn);
}
