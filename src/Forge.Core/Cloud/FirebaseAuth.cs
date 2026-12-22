using System.Text.Json;
using Forge.Core.Entitlements;

namespace Forge.Core.Cloud;

/// <summary>
/// Firebase Auth over REST: a stored refresh token becomes an hour's ID token
/// on demand, and an ID token names its account. No SDK — two endpoints.
/// </summary>
public sealed class FirebaseAuth(HttpClient http)
{
    private string? _idToken;
    /// <summary>The session <see cref="_idToken"/> is for: a token asked for before a sign-out is never another account's.</summary>
    private string? _idTokenFor;
    private DateTimeOffset _expires;

    public async Task<string> IdTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        if (_idToken is not null && _idTokenFor == refreshToken && DateTimeOffset.UtcNow < _expires - TimeSpan.FromMinutes(2)) return _idToken;
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        });
        using var resp = await http.PostAsync($"{CloudConfig.SecureTokenUrl}/token?key={CloudConfig.ApiKey}", content, ct);
        if (!resp.IsSuccessStatusCode)
            throw new EntitlementException("Your sign-in has expired or was revoked. Sign in again.");
        var (token, seconds) = ParseToken(await resp.Content.ReadAsStringAsync(ct));
        _idToken = token;
        _idTokenFor = refreshToken;
        _expires = DateTimeOffset.UtcNow.AddSeconds(seconds);
        return token;
    }

    /// <summary>The token of an answer. A 200 without one (the sign-in page of a hotel network) is "unreadable", not a sign-in that ended.</summary>
    private static (string Token, int Seconds) ParseToken(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("id_token", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } token)
                return (token, doc.RootElement.TryGetProperty("expires_in", out var e) && int.TryParse(e.ToString(), out var s) ? s : 3600);
        }
        catch (JsonException) { }
        throw new EntitlementException(FirebaseEntitlements.UnreadableMessage, FirebaseEntitlements.Unreadable);
    }

    public sealed record AccountInfo(string Uid, string Email, IReadOnlyList<string> Providers, string? DisplayName, string? PhotoUrl);

    public async Task<AccountInfo?> LookupAsync(string idToken, CancellationToken ct = default)
    {
        using var content = new StringContent(JsonSerializer.Serialize(new { idToken }), System.Text.Encoding.UTF8, "application/json");
        using var resp = await http.PostAsync($"{CloudConfig.IdentityToolkitUrl}/accounts:lookup?key={CloudConfig.ApiKey}", content, ct);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("users", out var users) || users.GetArrayLength() == 0) return null;
        var u = users[0];
        var providers = new List<string>();
        if (u.TryGetProperty("providerUserInfo", out var infos))
            foreach (var i in infos.EnumerateArray())
                if (i.TryGetProperty("providerId", out var id) && id.GetString() is { } p) providers.Add(p);
        string? Str(string name) => u.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;
        return new AccountInfo(Str("localId") ?? "", Str("email") ?? "", providers, Str("displayName"), Str("photoUrl"));
    }

    public void Forget() { _idToken = null; }
}
