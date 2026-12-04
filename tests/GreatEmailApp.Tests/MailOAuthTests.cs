// FILE: tests/GreatEmailApp.Tests/MailOAuthTests.cs
// Created: 2026-12-04 | Revised: 2026-12-04 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Sign in with Microsoft / Google (P3-4): reading the address out of the
// id_token, OAuth error text, the login-method helpers, and the optional
// MicrosoftOAuth config section.

using System.Text;
using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Config;

namespace GreatEmailApp.Tests;

public class MailOAuthTests
{
    private static string Jwt(string payloadJson)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64("{\"alg\":\"none\"}")}.{B64(payloadJson)}.sig";
    }

    [Fact]
    public void ReadIdentity_UsesEmailClaim()
    {
        var (email, name) = MailOAuthService.ReadIdentity(Jwt("{\"email\":\"someone@gmail.com\",\"name\":\"Some One\"}"));
        Assert.Equal("someone@gmail.com", email);
        Assert.Equal("Some One", name);
    }

    [Fact]
    public void ReadIdentity_MicrosoftPersonal_FallsBackToPreferredUsername()
    {
        var (email, _) = MailOAuthService.ReadIdentity(Jwt("{\"preferred_username\":\"someone@hotmail.com\",\"name\":\"S\"}"));
        Assert.Equal("someone@hotmail.com", email);
    }

    [Fact]
    public void ReadIdentity_PreferredUsernameWithoutAt_NotTakenAsEmail()
    {
        var (email, _) = MailOAuthService.ReadIdentity(Jwt("{\"preferred_username\":\"+15551234567\"}"));
        Assert.Null(email);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-jwt")]
    [InlineData("a.!!!notbase64!!!.c")]
    public void ReadIdentity_Garbage_ReturnsNull(string? token)
    {
        Assert.Equal((null, null), MailOAuthService.ReadIdentity(token));
    }

    [Fact]
    public void DescribeTokenError_TakesFirstLineOfDescription()
    {
        var body = "{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS70000: The grant is expired.\\r\\nTrace ID: abc\\r\\nCorrelation ID: def\"}";
        Assert.Equal("AADSTS70000: The grant is expired.", MailOAuthService.DescribeTokenError(body));
    }

    [Fact]
    public void DescribeTokenError_NeverEchoesRawBody()
    {
        Assert.Equal("invalid_grant", MailOAuthService.DescribeTokenError("{\"error\":\"invalid_grant\"}"));
        Assert.Equal("unknown error", MailOAuthService.DescribeTokenError("<html>refresh_token=secret</html>"));
    }

    [Fact]
    public void AuthMethod_Helpers()
    {
        Assert.False(MailAuthMethod.IsOAuth(MailAuthMethod.Password));
        Assert.False(MailAuthMethod.IsOAuth(null));
        Assert.True(MailAuthMethod.IsOAuth(MailAuthMethod.Microsoft));
        Assert.Equal("oauth:google", MailAuthMethod.CredentialMarker(MailAuthMethod.Google));
        Assert.Equal("Microsoft", MailAuthMethod.ProviderName("microsoft"));
    }

    private static AppConfig LoadConfig(string extra)
    {
        var path = Path.Combine(Path.GetTempPath(), $"tgea-cfg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ \"Firebase\": { \"ProjectId\": \"p\", \"ApiKey\": \"k\", \"AuthDomain\": \"\", " +
            "\"StorageBucket\": \"\", \"MessagingSenderId\": \"\", \"AppId\": \"\" }, " +
            "\"GoogleOAuth\": { \"DesktopClientId\": \"gid\", \"DesktopClientSecret\": \"gs\" }" + extra + " }");
        try { return AppConfig.Load(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Config_WithoutMicrosoftSection_LoadsAndMicrosoftIsNotConfigured()
    {
        var cfg = LoadConfig("");
        Assert.Null(cfg.MicrosoftOAuth);
        var svc = new MailOAuthService(cfg);
        Assert.False(svc.IsConfigured(MailAuthMethod.Microsoft));
        Assert.True(svc.IsConfigured(MailAuthMethod.Google));
    }

    [Fact]
    public void Config_EmptyMicrosoftClientId_IsNotConfigured()
    {
        var svc = new MailOAuthService(LoadConfig(", \"MicrosoftOAuth\": { \"ClientId\": \"\" }"));
        Assert.False(svc.IsConfigured(MailAuthMethod.Microsoft));
    }

    [Fact]
    public void Config_MicrosoftClientId_IsConfigured()
    {
        var svc = new MailOAuthService(LoadConfig(", \"MicrosoftOAuth\": { \"ClientId\": \"00000000-1111-2222-3333-444444444444\" }"));
        Assert.True(svc.IsConfigured(MailAuthMethod.Microsoft));
    }

    [Fact]
    public async Task AccessToken_NoSignInOnThisPc_SaysSignInAgain()
    {
        var svc = new MailOAuthService(LoadConfig(""));
        var account = new GreatEmailApp.Core.Models.Account
        {
            Id = "test" + Guid.NewGuid().ToString("N"), DisplayName = "x",
            EmailAddress = "someone@gmail.com", AuthMethod = MailAuthMethod.Google,
        };
        Assert.False(svc.HasSignIn(account.Id));
        var r = await svc.GetAccessTokenAsync(account);
        var fail = Assert.IsType<GreatEmailApp.Core.Services.Result<string>.Fail>(r);
        Assert.Contains("Sign in again", fail.Error);
    }
}
