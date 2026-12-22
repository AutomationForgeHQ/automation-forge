using System.Net;
using System.Text;
using Forge.Core.Cloud;
using Forge.Core.Entitlements;
using Forge.Core.Licence;
using Forge.Licence.Testing;
using Xunit;

namespace Forge.Core.Tests;

/// <summary>
/// The sign-in kept on this computer (account.bin), which two Hubs and forge share, and what happens when somebody signs
/// out while an answer is still under way. Every test has a data folder of its own: these sign out for real.
/// </summary>
public sealed class SignInOnDiskTests : IDisposable
{
    private static readonly StoredAccount A = new("uid-a", "a@example.invalid", "refresh-a");
    private static readonly StoredAccount B = new("uid-b", "b@example.invalid", "refresh-b");

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("forge-signin-");
    private readonly string? _before = Environment.GetEnvironmentVariable("FORGE_DATA_DIR");
    private readonly TestLicenceKey _key = TestLicenceKey.Generate("dev1");

    public SignInOnDiskTests()
    {
        Environment.SetEnvironmentVariable("FORGE_DATA_DIR", _dir.FullName);
        Assert.Equal(_dir.FullName, Paths.DataDir); // never the real sign-in
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("FORGE_DATA_DIR", _before);
        _dir.Delete(true);
    }

    private string AccountFile => Path.Combine(_dir.FullName, "account.bin");

    /// <summary>Account.bin held open the way a program writing it in place holds it.</summary>
    private FileStream Busy() => new(AccountFile, FileMode.Open, FileAccess.Write, FileShare.None);

    /// <summary>A fake Firebase and account API. <paramref name="on"/> runs when a request arrives, before its answer.</summary>
    private static FirebaseEntitlements Fake(StoredAccount who, Action<string> on, string? me = null, Func<HttpResponseMessage>? meAnswer = null)
    {
        return new FirebaseEntitlements(new HttpClient(new StubHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("securetoken"))
            {
                on("token");
                var refresh = Uri.UnescapeDataString(req.Content!.ReadAsStringAsync().Result.Split("refresh_token=")[^1]);
                return StubHandler.Json($$"""{ "id_token": "id-of-{{refresh}}", "expires_in": "3600" }""");
            }
            if (url.Contains("accounts:lookup"))
            {
                on("lookup");
                return StubHandler.Json("""{ "users": [ { "localId": "uid-a", "email": "new-a@example.invalid", "displayName": "Ada" } ] }""");
            }
            on("me " + req.Headers.Authorization?.Parameter);
            return meAnswer?.Invoke() ?? StubHandler.Json(me ?? """{ "entitlements": ["TerrainForge"], "licensed": ["TerrainForge"] }""");
        })), who);
    }

    // ── signing out while something loads ────────────────────────────────

    [Fact]
    public async Task Signing_out_during_the_profile_lookup_ends_signed_out_and_writes_nothing_back()
    {
        FirebaseEntitlements? e = null;
        e = Fake(A, what => { if (what == "lookup") e!.SignOut(); });
        Assert.Null(await e.RefreshProfileAsync());
        Assert.False(e.IsSignedIn);
        Assert.False(AuthState.Exists);
    }

    [Fact]
    public async Task The_profile_of_one_account_is_never_written_into_another()
    {
        FirebaseEntitlements? e = null;
        e = Fake(A, what => { if (what == "lookup") { e!.SignOut(); e.SignIn(B); } });
        var now = await e.RefreshProfileAsync();
        Assert.Equal(B.Email, now!.Email);
        Assert.Null(now.DisplayName);
        Assert.Equal(B.Email, AuthState.Load()!.Email);
    }

    [Fact]
    public async Task The_profile_is_remembered_when_nothing_changed_meanwhile()
    {
        AuthState.Save(A);
        var now = await Fake(A, _ => { }).RefreshProfileAsync();
        Assert.Equal("Ada", now!.DisplayName);
        Assert.Equal("new-a@example.invalid", AuthState.Load()!.Email);
        Assert.Equal("refresh-a", AuthState.Load()!.RefreshToken);
    }

    [Fact]
    public async Task What_the_old_account_owns_is_not_kept_for_the_next_one()
    {
        FirebaseEntitlements? e = null;
        var switched = false;
        var asked = new List<string>();
        e = Fake(A, what =>
        {
            asked.Add(what);
            if (what.StartsWith("me") && !switched) { switched = true; e!.SignOut(); e.SignIn(B); }
        });
        await e.OwnedAsync();
        await e.OwnedAsync(); // B's own question: asked, not answered from A's
        Assert.Equal(["me id-of-refresh-a", "me id-of-refresh-b"], asked.Where(x => x.StartsWith("me")));
    }

    [Fact]
    public async Task A_token_asked_for_before_the_switch_is_not_used_for_the_next_account()
    {
        FirebaseEntitlements? e = null;
        var switched = false;
        var asked = new List<string>();
        e = Fake(A, what =>
        {
            asked.Add(what);
            if (what == "token" && !switched) { switched = true; e!.SignOut(); e.SignIn(B); }
        });
        await e.RefreshProfileAsync();
        await e.OwnedAsync();
        Assert.Contains("me id-of-refresh-b", asked);
        Assert.DoesNotContain("me id-of-refresh-a", asked);
    }

    [Fact]
    public async Task An_answer_that_is_not_json_is_said_in_words()
    {
        var ex = await Assert.ThrowsAsync<EntitlementException>(() => Fake(A, _ => { }, me: "<html>sign in to the hotel network</html>").OwnedAsync());
        Assert.Equal("unreadable", ex.Code);
        Assert.Equal(AccountRead.Unreachable, AccountReads.Of(ex));
    }

    [Theory]
    [InlineData("<html>sign in to the hotel network</html>")]
    [InlineData("{ \"hello\": 1 }")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task A_token_answer_that_is_not_one_is_not_a_sign_in_that_ended(string answer)
    {
        AuthState.Save(A);
        var http = new HttpClient(new StubHandler(_ => StubHandler.Json(answer)));
        var ex = await Assert.ThrowsAsync<EntitlementException>(() => new FirebaseEntitlements(http, A).OwnedAsync());
        Assert.Equal(AccountRead.Unreachable, AccountReads.Of(ex));
        Assert.Equal(LicenceFetchOutcome.Offline, await LicenceService.ForStoredAccount(http).RefreshAsync(force: true));
    }

    // ── the file two Hubs share ──────────────────────────────────────────

    [Fact]
    public void The_sign_in_is_written_whole_and_leaves_no_temporary_file()
    {
        AuthState.Save(A);
        AuthState.Save(B);
        Assert.Equal(B.Uid, AuthState.Load()!.Uid);
        Assert.Equal([AccountFile], Directory.GetFiles(_dir.FullName));
    }

    [Fact]
    public async Task A_reader_beside_a_writer_always_finds_the_sign_in()
    {
        AuthState.Save(A);
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(() => { while (!stop.IsCancellationRequested) AuthState.Save(A); });
        for (var i = 0; i < 300; i++) Assert.NotNull(AuthState.Load());
        stop.Cancel();
        await writer;
    }

    [Fact]
    public async Task A_busy_file_is_read_a_moment_later()
    {
        AuthState.Save(A);
        var busy = Busy();
        var release = Task.Run(async () => { await Task.Delay(60); busy.Dispose(); });
        Assert.Equal(A.Uid, AuthState.Load()?.Uid);
        await release;
    }

    [Fact]
    public async Task A_sign_in_that_cannot_be_read_does_not_remove_the_licence()
    {
        AuthState.Save(A);
        var store = new LicenceStore(_dir.FullName, _key.Ring(), false);
        Assert.Equal(LicenceSave.Stored, store.Offer(_key.Envelope(LicencePayload.SubjectFor(A.Uid), DateTimeOffset.UtcNow), A.Uid, out _));
        var service = LicenceService.ForStoredAccount(new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline"))), store);

        using (Busy())
        {
            Assert.Null(AuthState.Load());
            Assert.Equal(LicenceFetchOutcome.NotSignedIn, await service.RefreshAsync(force: false));
        }
        Assert.True(File.Exists(store.FilePath));

        AuthState.Clear(); // signed out: now it goes
        Assert.Equal(LicenceFetchOutcome.NotSignedIn, await service.RefreshAsync(force: false));
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public async Task Signing_out_waits_for_a_program_that_reads_the_sign_in()
    {
        AuthState.Save(A);
        var e = Fake(A, _ => { });
        var reader = new FileStream(AccountFile, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () => { await Task.Delay(150); reader.Dispose(); });
        Assert.True(e.SignOut());
        await release;
        Assert.False(e.IsSignedIn);
        Assert.False(AuthState.Exists);
    }

    [Fact]
    public void A_sign_out_that_cannot_be_kept_changes_nothing_and_does_not_throw()
    {
        AuthState.Save(A);
        var store = new LicenceStore(_dir.FullName, _key.Ring(), false);
        Assert.Equal(LicenceSave.Stored, store.Offer(_key.Envelope(LicencePayload.SubjectFor(A.Uid), DateTimeOffset.UtcNow), A.Uid, out _));
        var e = Fake(A, _ => { });
        using (new FileStream(AccountFile, FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.False(e.SignOut());
        Assert.True(e.IsSignedIn); // the button is still there to press again
        Assert.True(File.Exists(store.FilePath));

        Assert.True(e.SignOut());
        Assert.False(AuthState.Exists);
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public async Task A_profile_that_cannot_be_saved_is_not_an_error()
    {
        AuthState.Save(A);
        using (Busy()) Assert.Equal("Ada", (await Fake(A, _ => { }).RefreshProfileAsync())!.DisplayName);
        Assert.Equal(A.Email, AuthState.Load()!.Email);
    }

    // ── "Confirm your email" and "I have confirmed" ──────────────────────

    [Fact]
    public void Only_an_answer_moves_the_email_bar()
    {
        var refused = new EntitlementException(FirebaseEntitlements.ConfirmEmailMessage, FirebaseEntitlements.EmailVerificationRequired);
        Assert.Equal(AccountRead.EmailNotConfirmed, AccountReads.Of(refused));
        Assert.True(AccountReads.NeedsEmailConfirm(false, AccountRead.EmailNotConfirmed));
        Assert.False(AccountReads.NeedsEmailConfirm(true, AccountRead.Read));
        Assert.False(AccountReads.NeedsEmailConfirm(true, AccountRead.NotSignedIn));

        foreach (var ex in new Exception[]
                 {
                     new EntitlementException("The account service answered 500.", "500"), new EntitlementException("no", "unreachable"),
                     new HttpRequestException("No such host is known."), new TaskCanceledException(),
                 })
        {
            Assert.Equal(AccountRead.Unreachable, AccountReads.Of(ex));
            Assert.True(AccountReads.NeedsEmailConfirm(true, AccountReads.Of(ex)));   // still up
            Assert.False(AccountReads.NeedsEmailConfirm(false, AccountReads.Of(ex))); // and not put up by it
        }
    }

    [Fact]
    public void I_have_confirmed_says_confirmed_only_when_the_account_answered()
    {
        Assert.StartsWith("Email confirmed.", AccountReads.ConfirmedLine(AccountRead.Read, ""));
        Assert.StartsWith("Not confirmed yet.", AccountReads.ConfirmedLine(AccountRead.EmailNotConfirmed, ""));
        Assert.Equal("Could not reach Kovati. Try again in a moment.", AccountReads.ConfirmedLine(AccountRead.Unreachable, "The account service answered 500."));
        // A sign-in that no longer works is not "try again in a moment".
        var expired = new EntitlementException("Your sign-in has expired or was revoked. Sign in again.");
        Assert.Equal(expired.Message, AccountReads.ConfirmedLine(AccountReads.Of(expired), expired.Message));
    }
}
