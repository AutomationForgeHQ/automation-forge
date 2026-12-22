using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Forge.Core.Cloud;

/// <summary>What the hub keeps of a sign-in: who, the token that renews the session, and the profile as last seen.</summary>
public sealed record StoredAccount(
    [property: JsonPropertyName("uid")] string Uid,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("refreshToken")] string RefreshToken)
{
    [JsonPropertyName("displayName")] public string? DisplayName { get; init; }
    [JsonPropertyName("photoUrl")] public string? PhotoUrl { get; init; }
    [JsonPropertyName("providers")] public List<string> Providers { get; init; } = [];

    /// <summary>A name to greet with: the display name, else the part of the email before the @.</summary>
    [JsonIgnore] public string Name => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : Email.Split('@')[0];
}

/// <summary>
/// %LOCALAPPDATA%\AutomationForge\account.bin — the stored sign-in, protected
/// with the Windows user's DPAPI key so another account on the machine cannot
/// read it. Elsewhere it is plain, with the file's own permissions.
/// </summary>
public static class AuthState
{
    private static string FilePath => Path.Combine(Paths.DataDir, "account.bin");

    /// <summary>
    /// A sign-in is kept on this computer, readable just now or not. <see cref="Load"/> answers null for both "signed out"
    /// and "could not be read"; whoever deletes something because nobody is signed in asks this too.
    /// </summary>
    public static bool Exists => File.Exists(FilePath);

    /// <summary>
    /// The stored sign-in; null when there is none or it cannot be read. Another program (the Automation Forge Hub, forge)
    /// may be halfway through writing it, so a read that fails is tried again for a moment before it counts.
    /// </summary>
    public static StoredAccount? Load()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var bytes = File.ReadAllBytes(FilePath);
                if (OperatingSystem.IsWindows()) bytes = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
                return JsonSerializer.Deserialize<StoredAccount>(bytes);
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
            {
                if (attempt >= 5) return null; // for the screens, an unreadable session is the same as none
                Thread.Sleep(40);
            }
        }
    }

    /// <summary>Written whole, through a temporary file: a reader never finds half of it. Throws when the file cannot be replaced.</summary>
    public static void Save(StoredAccount account)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(account);
        if (OperatingSystem.IsWindows()) bytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        Licence.LicenceStore.WriteAtomically(FilePath, bytes);
    }

    /// <summary>
    /// Removes the stored sign-in; false when it is still there. Another program may have the file open, so it is tried for
    /// half a second, as <see cref="Save"/> does.
    /// </summary>
    public static bool Clear()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 6) return false;
                Thread.Sleep(100);
            }
        }
    }
}
