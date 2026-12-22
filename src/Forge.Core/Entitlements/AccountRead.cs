namespace Forge.Core.Entitlements;

/// <summary>How asking the account what it holds ended.</summary>
public enum AccountRead
{
    /// <summary>The account answered.</summary>
    Read,
    /// <summary>It has to confirm its email first.</summary>
    EmailNotConfirmed,
    /// <summary>No answer: offline, too slow, or trouble at the account service. Nothing is known about the account.</summary>
    Unreachable,
    /// <summary>It answered no for another reason (a sign-in that expired or was revoked), in its own words.</summary>
    Refused,
    /// <summary>The account signed out, or another one signed in, while it was asked: the answer is for nobody here.</summary>
    NotSignedIn,
}

/// <summary>
/// What an answer about the account means for the "Confirm your email" bar. Only an answer moves it: a read that failed
/// says nothing about the email. Kept apart from the window so it can be tested without one.
/// </summary>
public static class AccountReads
{
    public static AccountRead Of(Exception ex) => ex switch
    {
        EntitlementException { Code: FirebaseEntitlements.EmailVerificationRequired } => AccountRead.EmailNotConfirmed,
        EntitlementException { Code: "unreachable" or FirebaseEntitlements.Unreadable } => AccountRead.Unreachable,
        EntitlementException e when int.TryParse(e.Code, out var status) && status is 408 or 429 or >= 500 => AccountRead.Unreachable,
        EntitlementException => AccountRead.Refused,
        _ => AccountRead.Unreachable,
    };

    /// <summary>Whether the bar shows after this read, given whether it showed before.</summary>
    public static bool NeedsEmailConfirm(bool before, AccountRead read) => read switch
    {
        AccountRead.Read or AccountRead.NotSignedIn => false,
        AccountRead.EmailNotConfirmed => true,
        _ => before,
    };

    /// <summary>What "I have confirmed" says. <paramref name="refusal"/>: the account service's own sentence.</summary>
    public static string ConfirmedLine(AccountRead read, string refusal) => read switch
    {
        AccountRead.Read => "Email confirmed. Your tools are ready to install.",
        AccountRead.EmailNotConfirmed => "Not confirmed yet. Open the link in the email we sent you, then press this again.",
        AccountRead.Refused => refusal,
        AccountRead.NotSignedIn => "",
        _ => "Could not reach Kovati. Try again in a moment.",
    };
}
