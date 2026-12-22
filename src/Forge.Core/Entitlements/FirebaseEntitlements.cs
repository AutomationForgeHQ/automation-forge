using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Forge.Core.Cloud;
using Forge.Core.Manifest;

namespace Forge.Core.Entitlements;

/// <summary>
/// The account-backed provider. The stored sign-in yields an ID token; the
/// account API says what the account holds, claims free plugins and issues
/// download URLs. Nothing here reads or writes the database: every question
/// goes through the API, so the Hub hears the same answer as the website.
/// </summary>
public sealed class FirebaseEntitlements : IEntitlementProvider
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;
    private readonly FirebaseAuth _auth;
    private StoredAccount? _account;
    private HashSet<string>? _owned;

    public FirebaseEntitlements(HttpClient http)
    {
        _http = http;
        _auth = new FirebaseAuth(http);
        _account = CloudConfig.Configured ? AuthState.Load() : null;
    }

    /// <summary>A session held in memory only: nothing is read from this computer. For tests and tools.</summary>
    public FirebaseEntitlements(HttpClient http, StoredAccount? account)
    {
        _http = http;
        _auth = new FirebaseAuth(http);
        _account = account;
    }

    public bool IsSignedIn => _account is not null;
    public string? AccountLabel => _account?.Email;
    public StoredAccount? Account => _account;

    public void SignIn(StoredAccount account)
    {
        AuthState.Save(account); // first: a sign-in that could not be kept is not one
        _account = account;
        _owned = null;
        _licensed = null; _licensedRead = false;
        _auth.Forget();
        // A licence left by another account is never shown as this one's.
        new Licence.LicenceStore().DiscardIfNotFor(account.Uid);
    }

    /// <summary>
    /// Signs out on this computer: the stored sign-in and the licence go together. False, with nothing changed, when another
    /// program holds the stored sign-in open: a sign-out that the next start would undo is not one.
    /// </summary>
    public bool SignOut()
    {
        if (!AuthState.Clear()) return false;
        _account = null;
        _owned = null;
        _licensed = null; _licensedRead = false;
        _auth.Forget();
        new Licence.LicenceStore().Delete();
        return true;
    }

    /// <summary>What the Hub and the CLI say when <see cref="SignOut"/> could not.</summary>
    public const string SignOutBlockedMessage = "Could not sign out: another program is using the sign-in file. Try again in a moment.";

    /// <summary>An ID token for the signed-in account (an hour's, renewed on demand). Throws when signed out or revoked.</summary>
    public Task<string> IdTokenAsync(CancellationToken ct = default) =>
        _account is null
            ? throw new EntitlementException(AnonymousEntitlements.SignInMessage, "unauthenticated")
            : _auth.IdTokenAsync(_account.RefreshToken, ct);

    /// <summary>Forget what was read about ownership; the next question asks again.</summary>
    public void Invalidate() { _owned = null; _licensed = null; _licensedRead = false; }

    /// <summary>
    /// The session an answer was asked for is still the one signed in. A person can sign out, or sign in as somebody else,
    /// while a request is under way; its answer then belongs to nobody here.
    /// </summary>
    private bool IsCurrent(StoredAccount asked) => _account is { } now && now.Uid == asked.Uid && now.RefreshToken == asked.RefreshToken;

    /// <summary>
    /// Ask Firebase who this session is now — name, photo, providers — and remember it. What was remembered when it cannot
    /// be reached; null when signed out, also when that happened while it was asked.
    /// </summary>
    public async Task<StoredAccount?> RefreshProfileAsync(CancellationToken ct = default)
    {
        if (_account is not { } account) return null;
        try
        {
            var token = await _auth.IdTokenAsync(account.RefreshToken, ct);
            var info = await _auth.LookupAsync(token, ct);
            if (info is null || !IsCurrent(account)) return _account;
            _account = account with
            {
                Email = info.Email.Length > 0 ? info.Email : account.Email,
                DisplayName = info.DisplayName ?? account.DisplayName,
                PhotoUrl = info.PhotoUrl ?? account.PhotoUrl,
                Providers = info.Providers.ToList(),
            };
            try { AuthState.Save(_account); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the stored one still signs in; the next look saves it
            return _account;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or EntitlementException or JsonException)
        {
            return _account; // offline, or a session that no longer refreshes: what we remembered stands, and the next real call says why
        }
    }

    /// <summary>
    /// Plugin ids on this account, from GET {api}/me. Empty when signed out or nothing is recorded. The account API
    /// answers, not the database, so the Hub is told the same thing as the website: an account that still has to
    /// confirm its email gets that refusal here (code email-verification-required), in words. An answer that comes after
    /// that account signed out is returned and not kept.
    /// </summary>
    public async Task<IReadOnlySet<string>> OwnedAsync(CancellationToken ct = default)
    {
        if (_owned is not null) return _owned;
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_account is not { } account) return owned;

        var text = await CallAsync<string>("me", HttpMethod.Get, null, ct);
        IReadOnlySet<string>? licensed;
        try
        {
            foreach (var id in ParseOwned(text)) owned.Add(id);
            licensed = ParseLicensed(text);
        }
        catch (JsonException) { throw new EntitlementException(UnreadableMessage, Unreadable); }
        if (!IsCurrent(account)) return owned;
        // The same answer carries `licensed`, so the two never disagree and the account is asked once.
        _licensed = licensed;
        _licensedRead = true;
        return _owned = owned;
    }

    /// <summary>
    /// The paid plugins this account holds by a licensed route (bought, gifted, Fab, a tester grant: GET {api}/me
    /// `licensed`). A paid plugin held only by a preview claim is not among them: it runs as its free tier. Null when the
    /// answer has no such field (an API older than it), when signed out, or when the account service cannot be reached
    /// or refuses: then whatever the account holds counts, the rule before free tiers.
    /// </summary>
    public async Task<IReadOnlySet<string>?> LicensedAsync(CancellationToken ct = default)
    {
        if (_licensedRead) return _licensed;
        if (_account is null) return null;
        try
        {
            _owned = null; // one answer for both
            await OwnedAsync(ct);
            return _licensed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or EntitlementException)
        {
            return null;
        }
    }

    /// <summary>`entitlements` of a GET {api}/me answer; empty when the field is not there or is not a list.</summary>
    public static IReadOnlySet<string> ParseOwned(string json)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("entitlements", out var list) || list.ValueKind != JsonValueKind.Array) return set;
        foreach (var v in list.EnumerateArray())
            if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } id) set.Add(id);
        return set;
    }

    /// <summary>`licensed` of a GET {api}/me answer; null when the field is not there or is not a list.</summary>
    public static IReadOnlySet<string>? ParseLicensed(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("licensed", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in list.EnumerateArray())
            if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } id) set.Add(id);
        return set;
    }

    private IReadOnlySet<string>? _licensed;
    private bool _licensedRead;

    public async Task<bool> OwnsAsync(PluginInfo plugin, CancellationToken ct = default) =>
        _account is not null && (await OwnedAsync(ct)).Contains(plugin.Id);

    public async Task<ClaimResult> ClaimAsync(IEnumerable<string> pluginIds, CancellationToken ct = default)
    {
        var r = await PostAsync<ClaimResponse>("claim", new { plugins = pluginIds.ToArray() }, ct);
        _owned = null; // the record changed
        _licensedRead = false;
        return new ClaimResult(r.Added, r.AlreadyOwned, r.Paid);
    }

    public async Task<ResolvedDownload> ResolveDownloadAsync(PluginInfo plugin, VersionInfo version, CancellationToken ct = default)
    {
        var body = new { plugin = plugin.Id, version = version.Version, engine = version.Engine, platform = version.Platform, channel = version.Channel };
        try
        {
            return ToResolved(await PostAsync<DownloadResponse>("download", body, ct));
        }
        catch (EntitlementException ex) when (ex.Code == "not-claimed")
        {
            // A free plugin not yet on the account: add it and ask once more. The
            // caller sees the claim in the log line; the person sees "yours" next time.
            var claim = await ClaimAsync([plugin.Id], ct);
            if (!claim.Added.Contains(plugin.Id, StringComparer.OrdinalIgnoreCase) && !claim.AlreadyOwned.Contains(plugin.Id, StringComparer.OrdinalIgnoreCase))
                throw;
            return ToResolved(await PostAsync<DownloadResponse>("download", body, ct));
        }
    }

    private static ResolvedDownload ToResolved(DownloadResponse d) =>
        new(d.Url, d.Sha256, d.Size, DateTimeOffset.TryParse(d.ExpiresAt, out var e) ? e : DateTimeOffset.UtcNow.AddMinutes(5))
        {
            FreeTier = d.FreeTier is "lite" or "trial" ? d.FreeTier : null,
        };

    /// <summary>One call to the account API, with the ID token; an error body becomes an EntitlementException carrying its code.</summary>
    private Task<T> PostAsync<T>(string route, object body, CancellationToken ct) =>
        CallAsync<T>(route, HttpMethod.Post, body, ct);

    /// <summary>
    /// The call itself. T = string gives the answer's text as it came. A refusal for an unconfirmed email is asked
    /// once more with a new ID token: the link may have been opened after this token was issued, and the token is what
    /// carries "confirmed", so the person is let in without signing out.
    /// </summary>
    private async Task<T> CallAsync<T>(string route, HttpMethod method, object? body, CancellationToken ct, bool retryVerification = true)
    {
        var account = _account ?? throw new EntitlementException(AnonymousEntitlements.SignInMessage, "unauthenticated");
        var token = await _auth.IdTokenAsync(account.RefreshToken, ct);
        using var req = new HttpRequestMessage(method, $"{CloudConfig.ApiUrl}/{route}");
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct); }
        catch (HttpRequestException ex) { throw new EntitlementException($"The account service could not be reached ({ex.Message}).", "unreachable"); }
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                ApiError? err = null;
                try { err = JsonSerializer.Deserialize<ApiError>(text, Json); } catch (JsonException) { }
                if (err?.Code == EmailVerificationRequired && retryVerification && _account?.Uid == account.Uid)
                {
                    _auth.Forget();
                    return await CallAsync<T>(route, method, body, ct, retryVerification: false);
                }
                throw new EntitlementException(
                    err?.Code == EmailVerificationRequired ? ConfirmEmailMessage : err?.Error ?? $"The account service answered {(int)resp.StatusCode}.",
                    err?.Code ?? ((int)resp.StatusCode).ToString());
            }
            if (typeof(T) == typeof(string)) return (T)(object)text;
            try { return JsonSerializer.Deserialize<T>(text, Json) ?? throw new EntitlementException("The account service answered with nothing.", "empty"); }
            catch (JsonException) { throw new EntitlementException(UnreadableMessage, Unreadable); }
        }
    }

    /// <summary>The code of an answer that is not what the service sends: it says nothing about the account.</summary>
    internal const string Unreadable = "unreadable";
    internal const string UnreadableMessage = "The account service answered with something this version cannot read.";

    /// <summary>The account API's code for a new email-and-password account whose address is not confirmed yet.</summary>
    public const string EmailVerificationRequired = "email-verification-required";

    /// <summary>What the Hub and the CLI say for it: where to go, and that nothing else is wrong.</summary>
    public static string ConfirmEmailMessage =>
        $"Confirm your email first: open the link we sent you, or sign in at {CloudConfig.AppUrl} to send it again. Then try again here.";

    private sealed record ApiError([property: JsonPropertyName("error")] string? Error, [property: JsonPropertyName("code")] string? Code);
    private sealed record ClaimResponse(
        [property: JsonPropertyName("added")] List<string> Added,
        [property: JsonPropertyName("alreadyOwned")] List<string> AlreadyOwned,
        [property: JsonPropertyName("paid")] List<string> Paid);
    private sealed record DownloadResponse(
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("sha256")] string? Sha256,
        [property: JsonPropertyName("size")] long? Size,
        [property: JsonPropertyName("expiresAt")] string? ExpiresAt,
        [property: JsonPropertyName("freeTier")] string? FreeTier = null);
}
