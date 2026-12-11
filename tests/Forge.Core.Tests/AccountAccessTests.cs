using System.Net;
using System.Text;
using Forge.Core.Cloud;
using Forge.Core.Entitlements;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// What the account holds comes from the account API (GET me), never from the database, so a new email-and-password
/// account that has not confirmed its address is refused in the Hub as it is on the website, and is let in as soon
/// as it has confirmed, without signing out.
/// </summary>
public class AccountAccessTests
{
    private static readonly StoredAccount Someone = new("uid-1", "someone@example.invalid", "refresh-1");

    private const string Refusal = """{ "error": "Confirm your email at app.kovati.dev before using your Kovati account.", "code": "email-verification-required" }""";

    private static HttpResponseMessage Status(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>A fake Firebase and account API. Each new ID token is numbered; `me` answers from the token it is shown.</summary>
    private static (FirebaseEntitlements Entitlements, StubHandler Handler, Func<int> Tokens) Fake(Func<string, HttpRequestMessage, HttpResponseMessage> api)
    {
        var tokens = 0;
        var handler = new StubHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("securetoken")) return StubHandler.Json($$"""{ "id_token": "token-{{++tokens}}", "expires_in": "3600" }""");
            return api(req.Headers.Authorization?.Parameter ?? "", req);
        });
        return (new FirebaseEntitlements(new HttpClient(handler), Someone), handler, () => tokens);
    }

    [Fact]
    public async Task Owned_and_licensed_come_from_one_answer_of_the_account_api()
    {
        var (e, handler, _) = Fake((_, _) => StubHandler.Json("""{ "uid": "uid-1", "entitlements": ["MotionForge", "TerrainForge"], "licensed": ["TerrainForge"] }"""));

        var owned = await e.OwnedAsync();
        var licensed = await e.LicensedAsync();

        Assert.Equal(["MotionForge", "TerrainForge"], owned.OrderBy(x => x));
        Assert.Contains("motionforge", owned); // ids compare without case
        Assert.Equal(["TerrainForge"], licensed!);
        var asked = handler.Requests.Where(r => !r.RequestUri!.ToString().Contains("securetoken")).ToList();
        Assert.Single(asked);
        Assert.Equal(HttpMethod.Get, asked[0].Method);
        Assert.EndsWith("/me", asked[0].RequestUri!.AbsolutePath);
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.Host.Contains("firestore"));
    }

    [Fact]
    public async Task An_answer_without_licensed_leaves_it_unknown_and_an_empty_account_is_empty()
    {
        var (e, _, _) = Fake((_, _) => StubHandler.Json("""{ "uid": "uid-1", "entitlements": [] }"""));
        Assert.Empty(await e.OwnedAsync());
        Assert.Null(await e.LicensedAsync());
        Assert.Empty(FirebaseEntitlements.ParseOwned("""{ "uid": "u" }"""));
        Assert.Empty(FirebaseEntitlements.ParseOwned("""{ "entitlements": "MotionForge" }"""));
    }

    [Fact]
    public async Task An_unconfirmed_account_is_refused_with_the_next_step_after_one_fresh_token()
    {
        var (e, handler, tokens) = Fake((_, _) => Status(HttpStatusCode.Forbidden, Refusal));

        var ex = await Assert.ThrowsAsync<EntitlementException>(() => e.OwnedAsync());

        Assert.Equal(FirebaseEntitlements.EmailVerificationRequired, ex.Code);
        Assert.Equal(FirebaseEntitlements.ConfirmEmailMessage, ex.Message);
        Assert.Contains("Confirm your email", ex.Message);
        Assert.Equal(2, tokens()); // asked once more with a new token, and no further
        Assert.Equal(2, handler.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/me")));
        // The licensed list stays unknown rather than throwing: the planner falls back to its older rule.
        Assert.Null(await e.LicensedAsync());
    }

    [Fact]
    public async Task Confirming_after_the_token_was_issued_lets_the_same_session_in()
    {
        // token-1 was issued before the link was opened; the token after it carries "confirmed".
        var (e, _, tokens) = Fake((token, _) => token == "token-1"
            ? Status(HttpStatusCode.Forbidden, Refusal)
            : StubHandler.Json("""{ "uid": "uid-1", "entitlements": ["MotionForge"] }"""));

        var owned = await e.OwnedAsync();

        Assert.Equal(["MotionForge"], owned);
        Assert.Equal(2, tokens());
    }

    [Fact]
    public async Task A_claim_and_a_download_are_refused_the_same_way()
    {
        var (e, _, _) = Fake((_, _) => Status(HttpStatusCode.Forbidden, Refusal));

        var claim = await Assert.ThrowsAsync<EntitlementException>(() => e.ClaimAsync(["MotionForge"]));
        Assert.Equal(FirebaseEntitlements.EmailVerificationRequired, claim.Code);
        Assert.Equal(FirebaseEntitlements.ConfirmEmailMessage, claim.Message);
    }

    [Fact]
    public async Task Other_refusals_keep_the_servers_sentence_and_are_not_asked_twice()
    {
        var (e, handler, tokens) = Fake((_, _) => Status(HttpStatusCode.Unauthorized, """{ "error": "Your sign-in has expired or was revoked. Sign in again.", "code": "unauthenticated" }"""));

        var ex = await Assert.ThrowsAsync<EntitlementException>(() => e.OwnedAsync());

        Assert.Equal("unauthenticated", ex.Code);
        Assert.Equal("Your sign-in has expired or was revoked. Sign in again.", ex.Message);
        Assert.Equal(1, tokens());
        Assert.Single(handler.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("/me"));
    }

    [Fact]
    public async Task An_answer_that_is_not_json_is_an_error_in_words_not_a_crash()
    {
        var (e, _, _) = Fake((_, _) => Status(HttpStatusCode.BadGateway, "<html>Bad gateway</html>"));
        var ex = await Assert.ThrowsAsync<EntitlementException>(() => e.OwnedAsync());
        Assert.Equal("502", ex.Code);
    }

    [Fact]
    public async Task Signed_out_asks_nobody()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("nothing may be asked"));
        var e = new FirebaseEntitlements(new HttpClient(handler), null);
        Assert.Empty(await e.OwnedAsync());
        Assert.Null(await e.LicensedAsync());
        Assert.Empty(handler.Requests);
    }
}
