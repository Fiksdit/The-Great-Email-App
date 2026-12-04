// FILE: src/GreatEmailApp.Core/Config/AppConfig.cs
// Created: 2026-04-30 | Revised: 2026-12-04 | Rev: 2
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 2: optional MicrosoftOAuth (mail sign-in, P3-4).

using System.Text.Json;
using System.Text.Json.Serialization;

namespace GreatEmailApp.Core.Config;

/// <summary>
/// Strongly-typed view of appsettings.json. Loaded once at startup.
/// Per rulebook §12 the Firebase API key and Desktop OAuth client ID
/// are public-by-design — they identify the project, they don't authorize
/// access. Auth comes from Google sign-in + Firestore security rules.
/// </summary>
public sealed record AppConfig(
    [property: JsonPropertyName("Firebase")]    FirebaseOptions Firebase,
    [property: JsonPropertyName("GoogleOAuth")] GoogleOAuthOptions GoogleOAuth,
    // Optional: without a client ID, "Sign in with Microsoft" says it isn't set up.
    [property: JsonPropertyName("MicrosoftOAuth")] MicrosoftOAuthOptions? MicrosoftOAuth = null)
{
    public static AppConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"appsettings.json not found at '{path}'. " +
                "Build should copy it to the output directory.", path);

        using var stream = File.OpenRead(path);
        var cfg = JsonSerializer.Deserialize<AppConfig>(stream, JsonOpts)
            ?? throw new InvalidDataException("appsettings.json deserialized to null.");

        cfg.Validate();
        return cfg;
    }

    private void Validate()
    {
        if (string.IsNullOrWhiteSpace(Firebase.ProjectId))
            throw new InvalidDataException("Firebase.ProjectId is required.");
        if (string.IsNullOrWhiteSpace(Firebase.ApiKey))
            throw new InvalidDataException("Firebase.ApiKey is required.");
        if (string.IsNullOrWhiteSpace(GoogleOAuth.DesktopClientId))
            throw new InvalidDataException("GoogleOAuth.DesktopClientId is required.");
        if (string.IsNullOrWhiteSpace(GoogleOAuth.DesktopClientSecret))
            throw new InvalidDataException("GoogleOAuth.DesktopClientSecret is required.");
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}

public sealed record FirebaseOptions(
    string ProjectId,
    string ApiKey,
    string AuthDomain,
    string StorageBucket,
    string MessagingSenderId,
    string AppId);

public sealed record GoogleOAuthOptions(string DesktopClientId, string DesktopClientSecret);

/// <summary>Azure app registration (public client, no secret) for Outlook.com / Microsoft 365 mail.</summary>
public sealed record MicrosoftOAuthOptions(string? ClientId);
