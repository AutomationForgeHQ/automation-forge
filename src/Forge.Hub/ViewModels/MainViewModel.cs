using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Forge.Core;
using Forge.Core.Catalogue;
using Forge.Core.Cloud;
using Forge.Core.Engines;
using Forge.Core.Entitlements;
using Forge.Core.Installs;
using Forge.Core.Licence;
using Forge.Core.Machine;
using Forge.Core.Manifest;
using Forge.Core.Releases;

namespace Forge.Hub.ViewModels;

/// <summary>
/// The hub over Forge.Core. Three sources, one view: the manifest (what each
/// plugin is), the releases repository (what is actually published), and the
/// install receipts (what is on this machine). Privileged writes relaunch the
/// hub itself elevated, headless, and read its log back. The hub also watches
/// its own releases and replaces itself through the installer.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly ManifestClient _manifestClient;
    private readonly ReleaseDiscovery _releases;
    private readonly HubReleases _hubReleases;
    private readonly InstallState _state = new();
    private readonly FirebaseEntitlements _entitlements;
    private readonly Settings _settings;
    private readonly UpdateWatcher? _watcher;
    private Manifest? _manifest;
    private HubRelease? _hubUpdate;
    private IReadOnlySet<string> _owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>GET me `licensed`: the paid plugins held by a licensed route. Null when the account service did not say.</summary>
    private IReadOnlySet<string>? _licensed;
    /// <summary>The account <see cref="_owned"/> and <see cref="_licensed"/> were last read for; null when that read failed.</summary>
    private string? _heldFor;
    private readonly RunpodClient _runpod;
    private DeclaredRunner? _cloudRunner;
    private DeclaredKey? _cloudKey;
    private string _cloudPlugin = "";

    public ObservableCollection<EngineInstall> Engines { get; } = [];
    public ObservableCollection<SetGroup> Sets { get; } = [];
    public ObservableCollection<string> Details { get; } = [];

    /// <summary>Keys the installed plugins declare, grouped by the plugin that wants them.</summary>
    public ObservableCollection<KeyGroup> KeyGroups { get; } = [];

    /// <summary>Runners the installed plugins declare - things this machine can start and stop.</summary>
    public ObservableCollection<RunnerRow> Runners { get; } = [];

    /// <summary>Machines rented on the account behind whichever runner declares a cloud.</summary>
    public ObservableCollection<RentedRow> Rented { get; } = [];

    [ObservableProperty] private EngineInstall? _selectedEngine;
    [ObservableProperty] private SetGroup? _selectedSet;
    [ObservableProperty] private string _sourceStamp = "";
    [ObservableProperty] private string _checkedAt = "";
    [ObservableProperty] private string _status = "Ready.";
    /// <summary>The account API refused this account until its email is confirmed: the bar above every page says so.</summary>
    [ObservableProperty] private bool _needsEmailConfirm;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private bool _showDetails;
    [ObservableProperty] private bool _showSettings;
    [ObservableProperty] private int _updatesCount;
    [ObservableProperty] private int _installedCount;
    [ObservableProperty] private bool _showAccount;
    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _avatar;
    [ObservableProperty] private string _accountName = "";
    [ObservableProperty] private string _accountEmail = "";
    [ObservableProperty] private string _accountProviders = "";
    [ObservableProperty] private string _accountUid = "";
    [ObservableProperty] private string _ownedLine = "";
    public ObservableCollection<string> Owned { get; } = [];
    [ObservableProperty] private bool _isNightly;
    [ObservableProperty] private bool _checkForUpdates;
    [ObservableProperty] private bool _runInBackground;
    [ObservableProperty] private bool _notifyOnUpdates;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private string _hubUpdateLine = "";
    [ObservableProperty] private bool _hasHubUpdate;
    [ObservableProperty] private bool _hasLegacyInstalls;

    /// <summary>
    /// Keys, in a drawer of their own.
    ///
    /// Not a tab - setting a key is a thing you do once, and it does not belong beside the two
    /// things you come back to. Not a corner of Settings either: there are more of them than that
    /// would hold. Its own drawer, opened the same way Settings and the account are, because three
    /// ways to show a panel in one window is two too many.
    /// </summary>
    [ObservableProperty] private bool _showKeysPanel;

    [ObservableProperty] private string _keysLine = "";
    [ObservableProperty] private int _keysMissing;
    [ObservableProperty] private string _extraPluginRoot = "";
    [ObservableProperty] private string _rentedLine = "";
    [ObservableProperty] private bool _rentedKnown;

    public bool CanAutostart => Autostart.Supported;
    public string WatchLine => _watcher?.Last is { } last
        ? $"Looks every {UpdateWatcher.Interval.TotalMinutes:0} minutes across every engine and project it installed into. Last look {last.CheckedAt:HH:mm}. Nothing installs by itself."
        : $"Looks every {UpdateWatcher.Interval.TotalMinutes:0} minutes across every engine and project it installed into. Nothing installs by itself.";

    /// <summary>The footer's "Checked 14:05", always there once anything has been checked (the 0.4.x Hub showed it too).</summary>
    public string CheckedLine => string.IsNullOrEmpty(CheckedAt) ? "" : $"Checked {CheckedAt}";
    public bool HasCheckedLine => !string.IsNullOrEmpty(CheckedAt);

    /// <summary>Under "Check now" in the menus.</summary>
    public string CheckNowLine => string.IsNullOrEmpty(CheckedAt)
        ? "Updates, the list of tools and your account"
        : $"Updates, the list of tools and your account. Last {CheckedAt}";

    partial void OnCheckedAtChanged(string value)
    {
        OnPropertyChanged(nameof(CheckedLine));
        OnPropertyChanged(nameof(HasCheckedLine));
        OnPropertyChanged(nameof(CheckNowLine));
    }

    public bool IsBeta => HubIdentity.IsBeta;
    public string BetaLine => HubIdentity.BetaLine;

    partial void OnShowKeysPanelChanged(bool value)
    {
        // One drawer at a time, the same rule Settings and the account already follow.
        if (value)
        {
            ShowSettings = false;
            ShowAccount = false;
        }

        OnPropertyChanged(nameof(ShowAnyPanel));
    }

    [RelayCommand] private void CloseKeys() => ShowKeysPanel = false;

    [RelayCommand]
    private void ShowKeys()
    {
        if (ShowKeysPanel)
        {
            ShowKeysPanel = false;
            return;
        }

        // Re-read on the way in. A key can be set in the editor, by a console command, or in
        // Windows' own credential manager while this window sits open, and a drawer that shows what
        // was true when the hub started is a drawer that lies.
        RefreshMachineSurface();
        ShowKeysPanel = true;
    }

    public bool HasKeys => KeyGroups.Count > 0;
    public bool HasRunners => Runners.Count > 0;
    public bool HasRented => Rented.Count > 0;

    /// <summary>
    /// A runner that declares somewhere to rent - which means the plugin offering it is installed.
    ///
    /// Nothing about renting appears otherwise. Somebody who has not installed Kimodo has no reason
    /// to read about GPUs, and a section that exists for a plugin you do not have is an
    /// advertisement wearing a control's clothes.
    /// </summary>
    public bool CanRent => _cloudRunner is not null;

    /// <summary>Whether the account can be read at all: a key is stored, and it worked.</summary>
    public bool HasCloudKey => _cloudKey is not null && CredentialVault.Find(_cloudKey) != KeySource.None;

    /// <summary>
    /// The list of machines, shown only once the account has actually answered.
    ///
    /// A key that is present and a key that works are different facts. Drawing an empty list from a
    /// call that failed would say "nothing rented" about an account nobody managed to ask.
    /// </summary>
    public bool ShowRented => CanRent && RentedKnown;

    /// <summary>The invitation, or the reason the account could not be read.</summary>
    public bool ShowRentInvitation => CanRent && !RentedKnown;

    public string CloudKeyName => _cloudKey?.DisplayName ?? "";
    public string CloudRunnerName => _cloudRunner?.DisplayName ?? "";
    public string CloudPluginName => _cloudPlugin;
    public bool HasKeysMissing => KeysMissing > 0;

    partial void OnKeysMissingChanged(int value) => OnPropertyChanged(nameof(HasKeysMissing));

    public bool HasUpdates => UpdatesCount > 0;
    public string UpdatesLabel => UpdatesCount == 1 ? "1 update available" : $"{UpdatesCount} updates available";

    public string HubVersion => $"Kovati Hub {AppInfo.Version}";
    public string DataDir => Paths.DataDir;
    public string InstallLocation => HubUpdater.IsInstalled
        ? $"Installed at {HubUpdater.InstallDir}"
        : $"Running from {Path.GetDirectoryName(Environment.ProcessPath)} (not installed)";

    /// <summary>The Stable radio: setting it true is the only way it changes anything.</summary>
    public bool IsStable
    {
        get => !IsNightly;
        set { if (value) IsNightly = false; }
    }

    public string Channel => IsNightly ? Settings.Nightly : Settings.Stable;
    public string HubUpdateLabel => _hubUpdate is null ? "" : $"Kovati Hub {_hubUpdate.Version} is ready. {(HubUpdater.IsInstalled ? "Update" : "Download")}";
    public string HubUpdateAction => HubUpdater.IsInstalled ? "Update now" : "Open release";

    /// <summary>The designer's constructor; the app passes its shared settings and watcher.</summary>
    public MainViewModel() : this(Settings.Load(), null) { }

    public MainViewModel(Settings settings, UpdateWatcher? watcher)
    {
        _settings = settings;
        _watcher = watcher;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent("hub"));
        _manifestClient = new ManifestClient(_http);
        _releases = new ReleaseDiscovery(_http);
        _hubReleases = new HubReleases(_http);
        _entitlements = new FirebaseEntitlements(_http);
        _runpod = new RunpodClient(_http);
        if (_entitlements.IsSignedIn) _ = LoadProfileAsync();
        // The licence at start: only when the last good fetch is 20 hours old (a Hub opened five times a day asks once).
        if (_entitlements.IsSignedIn) _ = RefreshLicenceAsync(force: false);
        _isNightly = _settings.IsNightly;
        _checkForUpdates = _settings.CheckForUpdates;
        _runInBackground = _settings.RunInBackground;
        _notifyOnUpdates = _settings.NotifyOnUpdates;
        _startWithWindows = Autostart.Enabled;
        _extraPluginRoot = _settings.ExtraPluginRoot;
        foreach (var e in EngineLocator.Find()) Engines.Add(e);
        var preferred = App.PreferredEngine is { } spec ? EngineLocator.Resolve(spec) : null;
        // An engine the editor named that discovery did not list (a source build elsewhere) is still a target.
        if (preferred is not null && !Engines.Any(e => SamePath(e.Path, preferred.Path))) Engines.Add(preferred);
        RestoreChosenEngine();
        if (preferred is not null) _opening.Settle();
        _opening.Do(() => SelectedEngine = Engines.FirstOrDefault(e => preferred is not null && SamePath(e.Path, preferred.Path))
                                           ?? Engines.FirstOrDefault(e => HubState.LastTarget is { } last && SamePath(e.PluginRoot, last))
                                           ?? Engines.FirstOrDefault());
        InitV2(); // and the remembered target, when it is a project (RebuildTargets)
        RefreshMachineSurface();
        _ = RefreshAsync(loadOwned: true);
        if (_settings.CheckForUpdates) _ = CheckHubUpdateAsync(quiet: true);
    }

    partial void OnExtraPluginRootChanged(string value)
    {
        var trimmed = (value ?? "").Trim().Trim('"');
        if (_settings.ExtraPluginRoot == trimmed) return;

        _settings.ExtraPluginRoot = trimmed;
        _settings.Save();
        RefreshMachineSurface();
    }

    partial void OnRunInBackgroundChanged(bool value) { if (_settings.RunInBackground != value) { _settings.RunInBackground = value; _settings.Save(); } }
    partial void OnNotifyOnUpdatesChanged(bool value) { if (_settings.NotifyOnUpdates != value) { _settings.NotifyOnUpdates = value; _settings.Save(); } }
    partial void OnStartWithWindowsChanged(bool value)
    {
        if (Autostart.Enabled == value) return;
        Autostart.Enabled = value;
        var actual = Autostart.Enabled;
        if (actual != value) StartWithWindows = actual;
    }

    /// <summary>Re-read receipts and releases without a word in the status line — the watcher found something.</summary>
    public async Task RefreshQuietlyAsync(DateTimeOffset? checkedAt = null)
    {
        try
        {
            var (manifest, _) = await _manifestClient.GetAsync();
            await _releases.MergeIntoAsync(manifest);
            _manifest = manifest;
            ChooseEngine();
            _state.Reload();
            Rebuild();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException) { }
        MarkChecked(checkedAt ?? DateTimeOffset.Now);
    }

    /// <summary>The watcher looked and found nothing new: only the time moves.</summary>
    public void MarkChecked(DateTimeOffset at)
    {
        CheckedAt = at.ToLocalTime().ToString("HH:mm");
        OnPropertyChanged(nameof(WatchLine));
    }

    /// <summary>
    /// "Check now", in the gear menu, the account menu and the Library: one action for everything that can be
    /// stale. The release manifest and the releases (and the receipts), the catalogue from the website, the
    /// account's profile and what it owns, and the Hub's own releases. Installs nothing. Ends with "Checked HH:mm".
    /// </summary>
    [RelayCommand]
    private async Task CheckNowAsync()
    {
        Say("Checking for updates, the list of tools and your account…");
        var catalogue = FetchCatalogueAsync();
        // Prices, and each paid tool's free tier and its builds: asked again, whatever the day-old cache says.
        var offers = LoadAccountCatalogueAsync(force: true);
        var hub = _settings.CheckForUpdates ? CheckHubUpdateAsync(quiet: true) : Task.CompletedTask;
        // The licence too, always asked (the server's Retry-After still holds); quiet unless something is wrong for good.
        Task licence = _entitlements.IsSignedIn && !_previewSignedIn ? RefreshLicenceAsync(force: true) : Task.CompletedTask;
        // The profile reload reads what the account owns as well, so the refresh does not read it twice.
        await RefreshAsync(loadOwned: false);
        var projectsLook = RefreshProjectsAsync();
        if (_entitlements.IsSignedIn)
        {
            try { await LoadProfileAsync(); }
            catch (Exception ex) when (ex is EntitlementException or HttpRequestException or TaskCanceledException) { Say($"Could not read your account: {ex.Message}"); }
        }
        try { await Task.WhenAll(catalogue, hub, projectsLook, licence, offers); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException) { }
        CheckedAt = DateTime.Now.ToString("HH:mm");
        OnPropertyChanged(nameof(WatchLine));
        Say($"Checked {CheckedAt}.");
    }

    /// <summary>Whether the engine is a person's choice yet, and whether a change under way is the Hub's own.</summary>
    private readonly OpeningEngine _opening = new();

    partial void OnSelectedEngineChanged(EngineInstall? value) { _opening.Changed(); SyncTargetToEngine(); Rebuild(); RememberTarget(); }

    /// <summary>
    /// The first list of tools says which engines have builds: open on the newest of those, once. An engine or project a
    /// person picked while the list was loading, one remembered from last time, or --engine, stays.
    /// </summary>
    private void ChooseEngine()
    {
        if (_opening.Choose(Engines, _manifest, Channel, SelectedEngine) is { } best) _opening.Do(() => SelectedEngine = best);
    }

    partial void OnUpdatesCountChanged(int value) { OnPropertyChanged(nameof(HasUpdates)); OnPropertyChanged(nameof(UpdatesLabel)); }

    partial void OnIsNightlyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsStable));
        OnPropertyChanged(nameof(Channel));
        if (_settings.Channel == Channel) return;
        _settings.Channel = Channel;
        _settings.Save();
        if (_opening.ChooseForChannel(Engines, _manifest, Channel, SelectedEngine) is { } best) _opening.Do(() => SelectedEngine = best);
        Rebuild();
        Say(value ? "Nightly channel: the newest build of everything, stable or not." : "Stable channel: tagged releases only.");
        _ = CheckHubUpdateAsync(quiet: true);
    }

    partial void OnCheckForUpdatesChanged(bool value)
    {
        if (_settings.CheckForUpdates == value) return;
        _settings.CheckForUpdates = value;
        _settings.Save();
    }

    /// <summary>Where installs go: the chosen target (an engine, or one project), else the chosen engine.</summary>
    internal InstallTarget? Target => SelectedTarget is { } t && SelectedEngine is not null && SamePath(t.Engine.Path, SelectedEngine.Path)
        ? t.Install
        : SelectedEngine is null ? null : InstallTarget.Engine(SelectedEngine);

    [RelayCommand]
    private Task Refresh() => RefreshAsync(loadOwned: true);

    private async Task RefreshAsync(bool loadOwned)
    {
        Busy = true;
        try
        {
            var (manifest, manifestCached) = await _manifestClient.GetAsync();
            var found = await _releases.MergeIntoAsync(manifest);
            _manifest = manifest;
            ChooseEngine();
            SourceStamp = $"{found.Releases} releases · checked {found.CheckedAt.ToLocalTime():HH:mm}{(found.FromCache || manifestCached ? " · offline copy" : "")}";
            CheckedAt = found.CheckedAt.ToLocalTime().ToString("HH:mm");
            _state.Reload();
            // Ownership too, not just the catalogue. Buying happens in a browser,
            // and Refresh is what a person presses when they come back — without
            // this the row they just paid for still says Buy until the hub restarts.
            // LoadOwnedAsync rebuilds; only do it ourselves when signed out.
            if (_entitlements.IsSignedIn && loadOwned) await LoadOwnedAsync(); else Rebuild();
            Say(found.Merged > 0 ? $"Found {found.Merged} new release{(found.Merged == 1 ? "" : "s")}." : "Checked. Everything listed is current.");
        }
        catch (Exception ex)
        {
            Say($"Could not load the list of tools: {ex.Message}");
        }
        finally { Busy = false; }
        // The projects, once the list of tools is in (it names the Kovati components): at start, then on Check now.
        if (!_projectsLooked) { _projectsLooked = true; _ = RefreshProjectsAsync(); }
    }

    private bool _projectsLooked;

    public bool IsSignedIn => _previewSignedIn || _entitlements.IsSignedIn;
    public bool HasAvatar => Avatar is not null;
    public bool ShowAnyPanel => ShowSettings || ShowAccount || ShowKeysPanel;

    partial void OnAvatarChanged(Avalonia.Media.Imaging.Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnShowSettingsChanged(bool value) { if (value) { ShowAccount = false; ShowKeysPanel = false; } OnPropertyChanged(nameof(ShowAnyPanel)); }
    partial void OnShowAccountChanged(bool value) { if (value) { ShowSettings = false; ShowKeysPanel = false; } OnPropertyChanged(nameof(ShowAnyPanel)); }

    [RelayCommand] private void OpenAccount() => ShowAccount = true;
    [RelayCommand] private void CloseAccount() => ShowAccount = false;
    /// <summary>What clicking the scrim does. Every drawer, or the one it missed stays open behind it.</summary>
    public void ClosePanels() { ShowSettings = false; ShowAccount = false; ShowKeysPanel = false; }

    /// <summary>The profile as Firebase knows it now, the photo, and what the account owns.</summary>
    private async Task LoadProfileAsync()
    {
        var account = await _entitlements.RefreshProfileAsync() ?? _entitlements.Account;
        if (account is null) return;
        AccountName = account.Name;
        AccountEmail = account.Email;
        AccountUid = account.Uid;
        AccountProviders = account.Providers.Count == 0 ? "email" : string.Join(", ", account.Providers.Select(p => p.Replace(".com", "")));
        if (account.PhotoUrl is { } url)
        {
            try
            {
                var bytes = await _http.GetByteArrayAsync(url);
                Avatar = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(bytes));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException) { Avatar = null; }
            if (_entitlements.Account?.Uid != account.Uid) { Avatar = null; return; } // signed out while the photo loaded
        }
        await LoadOwnedAsync();
    }

    /// <summary>
    /// What the account holds, then the rows again so each one knows its standing. A paid tool that was not there at the
    /// last read (a purchase, a gift), or that the licence on this computer does not list (bought while the Hub was
    /// closed, or none is here yet), fetches the licence too, so it becomes Full at once. Nothing is touched when the account
    /// signed out, or another one signed in, while it was asked. <paramref name="quiet"/>: nobody asked (the window came back
    /// from the tray), so an account service that cannot be reached leaves everything as it was.
    /// </summary>
    private async Task<AccountRead> LoadOwnedAsync(bool quiet = false)
    {
        if (_entitlements.Account?.Uid is not { } uid) { Rebuild(); return AccountRead.NotSignedIn; }
        _ownedAskedAt = Environment.TickCount64;
        var read = AccountRead.Read;
        IReadOnlyList<string> fetch = [];
        try
        {
            var before = uid == _heldFor ? FreeTiers.PaidHeld(_manifest, _owned, _licensed) : null;
            _entitlements.Invalidate();
            var owned = await _entitlements.OwnedAsync();
            // The paid plugins held by a licensed route (GET me `licensed`); null from an API without the field.
            var licensed = await _entitlements.LicensedAsync();
            if (_entitlements.Account?.Uid != uid) { Rebuild(); return AccountRead.NotSignedIn; }
            _owned = owned;
            _licensed = licensed;
            _heldFor = uid;
            fetch = FreeTiers.MissingFromLicence(_licensed, LicenceSnapshot.Payload).Where(id => _licenceAskedFor.Add($"{uid}/{id}"))
                .Concat(FreeTiers.NewlyHeld(before, FreeTiers.PaidHeld(_manifest, _owned, _licensed)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Owned.Clear();
            foreach (var id in owned.OrderBy(x => x)) Owned.Add(id);
            OwnedLine = owned.Count == 0
                ? "Nothing on this account yet. Installing a free tool adds it. Paid tools are bought on the web."
                : $"{owned.Count} tool{(owned.Count == 1 ? "" : "s")} on this account.";
        }
        catch (Exception ex) when (ex is EntitlementException or HttpRequestException or TaskCanceledException)
        {
            if (_entitlements.Account?.Uid != uid) { Rebuild(); return AccountRead.NotSignedIn; }
            read = AccountReads.Of(ex);
            if (quiet && read == AccountRead.Unreachable) return read;
            _owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _licensed = null;
            _heldFor = null; // the next good read is not a purchase
            Owned.Clear(); // never a list from before beside a refusal
            OwnedLine = ex.Message;
        }
        NeedsEmailConfirm = AccountReads.NeedsEmailConfirm(NeedsEmailConfirm, read);
        Rebuild();
        if (fetch.Count > 0) await FetchLicenceForAsync(uid, fetch); // rebuilds again once the licence is in
        return read;
    }

    private long _ownedAskedAt;

    /// <summary>
    /// The window came back from the tray, where closing it had put it: something may have been bought on the web since.
    /// Asked at most once a minute.
    /// </summary>
    public void Reopened()
    {
        if (_entitlements.IsSignedIn && Environment.TickCount64 - _ownedAskedAt >= 60_000) _ = LoadOwnedAsync(quiet: true);
    }

    /// <summary>"uid/plugin" the licence was fetched for because it did not list it: asked once per run, not on every read.</summary>
    private readonly HashSet<string> _licenceAskedFor = new(StringComparer.OrdinalIgnoreCase);

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (!CloudConfig.Configured) { Say("Accounts are not configured in this build."); return; }
        if (_entitlements.IsSignedIn) return;
        Say("Opening your browser to sign in. Say yes there.");
        try
        {
            var account = await Handshake.SignInAsync(HubUpdater.OpenInBrowser, TimeSpan.FromMinutes(5));
            if (account is null) { Say(Handshake.TimedOutMessage); return; }
            _entitlements.SignIn(account);
            Say($"Signed in as {account.Email}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            Say($"Could not sign in: {ex.Message}");
        }
        AccountChanged();
    }

    [RelayCommand]
    private void SignOut()
    {
        if (!_entitlements.IsSignedIn) return;
        var who = _entitlements.AccountLabel;
        var done = _entitlements.SignOut();
        ShowAccount = false; // either way: the status line is behind the panel
        if (!done) { Say(FirebaseEntitlements.SignOutBlockedMessage); return; }
        Say($"Signed out {who}.");
        AccountChanged();
    }

    [RelayCommand]
    private void OpenAccountPage() => HubUpdater.OpenInBrowser(CloudConfig.AppUrl);

    /// <summary>"I have confirmed" on the bar: ask the account again, with a fresh sign-in token.</summary>
    [RelayCommand]
    private async Task EmailConfirmedAsync()
    {
        var read = await LoadOwnedAsync();
        if (read != AccountRead.NotSignedIn) Say(AccountReads.ConfirmedLine(read, OwnedLine));
    }

    /// <summary>The account site's library, at the plugin: where a paid one is bought.</summary>
    internal void OpenBuyPage(string pluginId) => HubUpdater.OpenInBrowser($"{CloudConfig.PluginsUrl}#{pluginId}");

    private void AccountChanged()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        // Signing in fetches the licence at once; signing out has already removed it (FirebaseEntitlements.SignOut).
        if (_entitlements.IsSignedIn) _ = RefreshLicenceAsync(force: true);
        else LicenceChanged();
        if (_entitlements.IsSignedIn) _ = LoadProfileAsync();
        else { Avatar = null; AccountName = AccountEmail = AccountUid = AccountProviders = OwnedLine = ""; NeedsEmailConfirm = false; Owned.Clear(); _owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase); _licensed = null; _heldFor = null; }
        Rebuild();
    }

    [RelayCommand]
    private void ToggleDetails() => ShowDetails = !ShowDetails;

    [RelayCommand]
    private void ToggleSettings() => ShowSettings = !ShowSettings;

    /// <summary>
    /// Re-read what the installed plugins declare, and what this machine currently holds.
    ///
    /// **Only what is installed into an engine.** That is the whole of what the hub can see, and
    /// the surfaces built on it say so where somebody would otherwise wait for a plugin to appear.
    /// </summary>
    public void RefreshMachineSurface()
    {
        // The legacy root too: plugins an older hub installed declare their keys until they are moved.
        var roots = Engines.SelectMany(e => new[] { e.PluginRoot, e.LegacyPluginRoot }).ToList();

        // Everywhere the hub has ever installed, not only the engines. It already installs into
        // projects on request, and a plugin it put there declares the same keys as one in an
        // engine - the vault is machine-wide either way.
        roots.AddRange(_state.Items
            .Where(i => !string.IsNullOrWhiteSpace(i.TargetRoot))
            .Select(i => i.TargetRoot));

        // And the working tree, for whoever is writing the plugin. Their copy is not a release and
        // never will be one, so nothing they declare can reach this window without it.
        if (!string.IsNullOrWhiteSpace(_settings.ExtraPluginRoot))
        {
            roots.Add(_settings.ExtraPluginRoot);
        }

        var surfaces = MachineSurface.Discover(roots);

        KeyGroups.Clear();
        Runners.Clear();

        _cloudRunner = null;
        _cloudKey = null;
        _cloudPlugin = "";

        // Keyed by id, because the same account asked for twice is one row. Which plugins want it and
        // what each of them needs granted are accumulated rather than overwritten - with two plugins
        // installed, taking the first declaration would let one plugin's gated model speak for both.
        var general = new Dictionary<string, MergedKey>(StringComparer.OrdinalIgnoreCase);

        foreach (var surface in surfaces)
        {
            // The first runner that says where it can be rented, and the key it names. One is
            // enough today and the shape holds for more.
            if (_cloudRunner is null && surface.Runners.FirstOrDefault(r => r.Cloud is not null) is { } withCloud)
            {
                _cloudRunner = withCloud;
                _cloudKey = surface.Keys.FirstOrDefault(k => k.Id == withCloud.Cloud!.KeyId);
                _cloudPlugin = surface.Plugin;
            }

            // General keys are set aside and merged below; the rest belong to their plugin.
            foreach (var key in surface.Keys.Where(k => k.IsGeneral))
            {
                if (!general.TryGetValue(key.Id, out var merged))
                {
                    general[key.Id] = merged = new MergedKey(key);
                }

                merged.Absorb(key, surface.Plugin);
            }

            var own = surface.Keys.Where(k => !k.IsGeneral).ToList();
            if (own.Count > 0)
            {
                KeyGroups.Add(new KeyGroup(surface.Plugin, own.Select(k => new KeyRow(k, CountKeys))));
            }

            foreach (var runner in surface.Runners)
            {
                Runners.Add(new RunnerRow(surface.Plugin, surface.PluginDir, runner));
            }
        }

        // General first. It is where somebody with two plugins installed has one thing to fill in
        // rather than the same thing twice.
        if (general.Count > 0)
        {
            KeyGroups.Insert(0, new KeyGroup("General",
                general.Values.Select(m => new KeyRow(m.Key, CountKeys, m.Consumers, m.Access))));
        }

        CountKeys();
        OnPropertyChanged(nameof(HasKeys));
        OnPropertyChanged(nameof(HasRunners));
        OnPropertyChanged(nameof(CanRent));

        _ = RefreshRentedAsync();
    }

    /// <summary>
    /// Ask Runpod what is on the account.
    ///
    /// Read and stop, nothing more. Which card, in which region, under what price ceiling is a
    /// decision made against what a model needs, so the editor makes it - the hub is where you see
    /// what came of it and turn it off.
    /// </summary>
    [RelayCommand]
    public async Task RefreshRentedAsync()
    {
        Rented.Clear();
        RentedKnown = false;

        if (_cloudRunner is not { } runner || _cloudKey is not { } key)
        {
            RentedLine = "";
            Announce();
            return;
        }

        // No key is not a failure, and must not read like one: it is a thing this machine could do
        // and has not been set up for. The invitation says so and offers the one step.
        if (!CredentialVault.TryRead(key, out var apiKey))
        {
            RentedLine = "";
            Announce();
            return;
        }

        var (ok, pods, error) = await _runpod.ListPodsAsync(apiKey);

        if (!ok)
        {
            // A stored key that does not work is worth saying out loud, and is not the same as no
            // key at all - the step out of it is different.
            RentedLine = error;
            Announce();
            return;
        }

        RentedKnown = true;

        foreach (var pod in pods)
        {
            var ours = !string.IsNullOrWhiteSpace(runner.Cloud!.PodName)
                       && pod.Name.StartsWith(runner.Cloud.PodName, StringComparison.OrdinalIgnoreCase);

            Rented.Add(new RentedRow(pod, ours, _runpod, () =>
                CredentialVault.TryRead(key, out var k) ? k : "", RefreshRentedAsync));
        }

        var running = pods.Count(p => p.IsRunning);
        var cost = pods.Where(p => p.IsRunning).Sum(p => p.HourlyPrice);

        // Just the fact. Where renting happens is said once, in the line under the section - saying
        // it here as well put the same sentence on screen twice.
        RentedLine = pods.Count == 0
            ? "Nothing rented."
            : running == 0
                ? $"{pods.Count} rented, none running."
                : $"{running} running, about ${cost:0.00} an hour.";

        Announce();
    }

    private void Announce()
    {
        OnPropertyChanged(nameof(HasRented));
        OnPropertyChanged(nameof(CanRent));
        OnPropertyChanged(nameof(HasCloudKey));
        OnPropertyChanged(nameof(ShowRented));
        OnPropertyChanged(nameof(ShowRentInvitation));
        OnPropertyChanged(nameof(CloudKeyName));
        OnPropertyChanged(nameof(CloudRunnerName));
        OnPropertyChanged(nameof(CloudPluginName));
        OnPropertyChanged(nameof(RentInvitationLine));
    }

    /// <summary>
    /// Why the account cannot be read, in the words that fit the case.
    ///
    /// Two situations that look alike from a distance and want different sentences and different
    /// buttons: never set up, and set up but not working.
    /// </summary>
    public string RentInvitationLine => !HasCloudKey
        ? $"{CloudRunnerName} can also run on a GPU rented by the hour, instead of on this machine. "
          + $"That needs a {CloudKeyName} key."
        : string.IsNullOrEmpty(RentedLine)
            ? $"The {CloudKeyName} account could not be read."
            : RentedLine;

    private void CountKeys()
    {
        var rows = KeyGroups.SelectMany(g => g.Keys).ToList();
        var set = rows.Count(r => r.IsSet);

        KeysMissing = rows.Count(r => r.IsMissing);

        KeysLine = rows.Count == 0
            ? "Nothing installed asks for a key."
            : KeysMissing == 0
                ? $"{set} of {rows.Count} set. Machine-wide: the editor reads the same entries."
                : $"{set} of {rows.Count} set, {KeysMissing} still needed.";
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        Directory.CreateDirectory(Paths.DataDir);
        Process.Start(new ProcessStartInfo { FileName = Paths.DataDir, UseShellExecute = true });
    }

    /// <summary>Settings' "Check now": a newer Kovati Hub, and the licence, whatever its age (Hub 0.4.5).</summary>
    [RelayCommand]
    private Task CheckHubUpdate() => Task.WhenAll(CheckHubUpdateAsync(quiet: false),
        _entitlements.IsSignedIn && !_previewSignedIn ? RefreshLicenceAsync(force: true) : Task.CompletedTask);

    private async Task CheckHubUpdateAsync(bool quiet)
    {
        try
        {
            var newer = await _hubReleases.NewerThanAsync(AppInfo.SemVer, Channel);
            _hubUpdate = newer;
            HasHubUpdate = newer is not null;
            OnPropertyChanged(nameof(HubUpdateLabel));
            HubUpdateLine = newer is null
                ? $"{AppInfo.Version} is the newest on the {Channel} channel."
                : $"{newer.Version} is available{(newer.Prerelease ? " (nightly)" : "")}.";
            if (!quiet || newer is not null) Say(newer is null ? "Kovati Hub is up to date." : $"Kovati Hub {newer.Version} is available.");
        }
        catch (Exception ex)
        {
            HubUpdateLine = $"Could not check: {ex.Message}";
            if (!quiet) Say(HubUpdateLine);
        }
    }

    [RelayCommand]
    private async Task ApplyHubUpdateAsync()
    {
        if (_hubUpdate is null) return;
        if (!HubUpdater.IsInstalled || _hubUpdate.InstallerUrl is null)
        {
            HubUpdater.OpenInBrowser(_hubUpdate.HtmlUrl);
            return;
        }
        Busy = true;
        try
        {
            Status = $"Downloading Kovati Hub {_hubUpdate.Version}…";
            var file = await HubUpdater.DownloadAsync(_http, _hubUpdate, new Progress<double>(f => Status = $"Downloading Kovati Hub {_hubUpdate.Version}: {(int)(f * 100)} %"));
            Say($"Installing Kovati Hub {_hubUpdate.Version}. It restarts by itself.");
            HubUpdater.RunInstaller(file);
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or InvalidOperationException)
        {
            Say($"Kovati Hub could not update: {ex.Message}");
            Busy = false;
        }
    }

    [RelayCommand]
    private async Task UpdateAllAsync()
    {
        // Per product, without Labs and without pinned ones (8.2); the plain list when there is no catalogue.
        var ids = Inputs() is { } inputs
            ? Forge.Core.Catalogue.UpdatePlanner.Build(inputs).UpdateAllIds.ToArray()
            : Sets.SelectMany(s => s.Plugins).Where(r => r.HasUpdate).Select(r => r.Id).ToArray();
        if (ids.Length > 0) await RunAsync(ids);
    }

    private void Rebuild()
    {
        var keep = SelectedSet?.Id;
        Sets.Clear();
        if (_manifest is null || Target is null) { AfterRebuild(); return; }
        var engine = SelectedEngine!.Version;
        var inputs = Inputs();
        foreach (var set in _manifest.Sets)
        {
            var group = new SetGroup(set.Id, set.Name, this);
            foreach (var id in set.Members)
            {
                if (_manifest.Plugin(id) is not { } p) continue;
                var access = inputs is null ? (p.IsPaid && !_owned.Contains(p.Id) ? PaidAccess.NotOwned : PaidAccess.Full) : FreeTiers.AccessOf(p, inputs);
                var build = inputs is null ? p.Latest(engine, Channel) : FreeTiers.BuildFor(p, inputs) ?? p.Latest(engine, Channel);
                // Added while it was free, and no free build for this engine: only buying brings one.
                if (access == PaidAccess.KeepsFree && FreeTiers.FreeBuild(p, inputs!) is null) access = PaidAccess.NotOwned;
                var includedWith = access is PaidAccess.NotOwned && AccountCatalogue?.Plugin(p.Id)?.IncludedWith is { Length: > 0 } parent
                    ? Catalogue?.ProductOfComponent(parent)?.Name ?? AccountCatalogue.Plugin(parent)?.Name ?? parent : null;
                group.Plugins.Add(new PluginRow(p, build, _state.Find(Target, p.Id), this, _entitlements.IsSignedIn, _owned.Contains(p.Id))
                {
                    Access = access,
                    Tier = access == PaidAccess.FreeTier && inputs is not null ? FreeTiers.TierOf(p.Id, inputs) : null,
                    IncludedWithName = includedWith,
                    Engine = engine,
                    BuiltFor = EngineChoice.BuiltFor(p, Channel),
                    PaidUpdate = inputs is not null && _state.Find(Target, p.Id) is { } have ? FreeTiers.PurchaseToUpdate(p, have.Version, inputs)?.Version : null,
                    WaitsFor = inputs is not null && _state.Find(Target, p.Id) is not null ? FreeTiers.WaitsFor(p, inputs)?.Id : null,
                    AlsoLine = inputs is not null && TrackPlanner.NewerVersion(p.Id, inputs with { Pins = NoPins }) is not null ? UpdateRun.For([p.Id], inputs).Preview : "",
                });
            }
            group.Refresh();
            Sets.Add(group);
        }
        SelectedSet = Sets.FirstOrDefault(s => s.Id == keep) ?? Sets.FirstOrDefault();
        UpdatesCount = Sets.Sum(s => s.UpdateCount);
        InstalledCount = Sets.Sum(s => s.InstalledCount);
        HasLegacyInstalls = LegacyInstallCount() > 0;
        AfterRebuild();
    }

    /// <summary>Plugin folders an older hub left in Engine/Plugins/AutomationForge of the selected engine.</summary>
    private int LegacyInstallCount()
    {
        var root = SelectedEngine?.LegacyPluginRoot;
        try { return root is not null && Directory.Exists(root) ? Directory.GetDirectories(root).Length : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>
    /// Move an older hub's installs to Engine/Plugins/Marketplace/AutomationForge, where they no longer stop
    /// C++ builds on this engine. Asks for administrator rights when the engine needs them.
    /// </summary>
    [RelayCommand]
    private async Task MoveLegacyInstallsAsync()
    {
        if (Target is null || SelectedEngine is null) return;
        Busy = true;
        try
        {
            WarnIfEditorRuns();
            if (Installer.IsWritable(Target.Root))
            {
                var left = new Installer(_http, _state, _entitlements, Say).MoveLegacyEngineInstalls(Target);
                if (left > 0) Say($"{left} plugin folder(s) could not move; see Details.");
            }
            else
            {
                await RunElevatedAsync("migrate", []);
            }
        }
        finally
        {
            _state.Reload();
            Rebuild();
            Busy = false;
        }
    }

    internal Task InstallAsync(PluginRow row) =>
        _manifest is null || row.Latest is null ? Task.CompletedTask
        : RunAsync([row.Id]);

    internal Task InstallSetAsync(SetGroup set)
    {
        if (!_entitlements.IsSignedIn) return SignInAsync();
        var ids = set.Plugins.Where(r => r.Latest is not null && !r.NeedsPurchase).Select(r => r.Id).ToArray();
        var left = set.Plugins.Where(r => r.Latest is not null && r.NeedsPurchase).Select(r => r.Id).ToList();
        if (left.Count > 0) Say($"not on your account, so not installed: {string.Join(", ", left)}. Buy at {CloudConfig.PluginsUrl}");
        return ids.Length > 0 ? RunAsync(ids) : Task.CompletedTask;
    }

    internal Task SignInFromRowAsync() => SignInAsync();

    internal Task UninstallAsync(PluginRow row) => RunAsync([row.Id], uninstall: true);

    /// <summary>
    /// Install, update or remove components on the chosen target. An install or an update brings what must change with it
    /// (<see cref="UpdateRun"/>): what it needs, and the installed tools that need it. What is left as it is, is said last.
    /// <paramref name="left"/>: what the caller's own plan left out already.
    /// </summary>
    private async Task RunAsync(string[] ids, bool uninstall = false, IEnumerable<string>? left = null)
    {
        if (_manifest is null || Target is null || SelectedEngine is null) return;
        var project = Target.Kind == "project" ? TargetProject : null;
        var last = new List<string>(left ?? []);
        if (!uninstall)
        {
            var askedFor = ids;
            if (project is not null)
            {
                // A project keeps what it has from its engine or a copy of its own: Unreal refuses two plugins of one name.
                var elsewhere = ProvidedToTarget();
                var mine = InstalledOnTarget();
                ids = _manifest.WithHubPlugin(ids, Target.Kind, new HashSet<string>(elsewhere.Keys, StringComparer.OrdinalIgnoreCase))
                    .Where(id => mine.ContainsKey(id) || !elsewhere.ContainsKey(id)).ToArray();
                if (ids.Length == 0) { Say($"{project.Name} has these already, from its engine or a copy of its own."); return; }
            }
            else ids = _manifest.WithHubPlugin(ids, Target.Kind).ToArray();
            var run = UpdateRun.For(ids, InputsWith(Catalogue ?? new Catalogue(), _manifest));
            ids = run.Ids.ToArray();
            last.AddRange(run.LeftLines);
            // Everything asked for has to stay: the editor plugin alone is not worth an administrator prompt.
            if (!ids.Any(id => !string.Equals(id, Core.Manifest.Manifest.HubPlugin, StringComparison.OrdinalIgnoreCase) || askedFor.Contains(id, StringComparer.OrdinalIgnoreCase)))
            {
                foreach (var line in last) Say(line);
                return;
            }
            if (run.AlsoLine.Length > 0) Say(run.AlsoLine);
        }
        if (project is not null && !await MayWriteProjectAsync(project.Path, descriptorChange: false)) return;
        Busy = true;
        var before = InstalledOnTarget();
        try
        {
            WarnIfEditorRuns();
            if (Installer.IsWritable(Target.Root))
            {
                var installer = new Installer(_http, _state, _entitlements, Say);
                var guard = new RunGuard(_manifest);
                foreach (var id in ids)
                {
                    if (uninstall) { if (!installer.Uninstall(Target, id)) Say($"not installed: {id}"); continue; }
                    var p = _manifest.Plugin(id)!;
                    var v = BuildToInstall(p);
                    if (v is null) { Say($"{id} has no build for Unreal Engine {SelectedEngine.Version} yet."); continue; }
                    if (guard.HeldBy(id) is { } failed)
                    {
                        guard.Failed(id, before.ContainsKey(id));
                        Say($"held back: {id} — {RunGuard.WhyHeld(failed)}");
                        continue;
                    }
                    try
                    {
                        Status = $"Downloading {id} {v.Version}…";
                        var r = await installer.InstallAsync(new InstallRequest(p, v, Target), progress: new Progress<double>(f => Status = $"Downloading {id} {v.Version} — {(int)(f * 100)}%"));
                        if (r.Outcome == "already-current") Say($"current: {id} {v.Version}"); else guard.Changed(id);
                    }
                    catch (Exception ex) when (ex is EntitlementException or InvalidDataException or HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
                    {
                        guard.Failed(id, before.ContainsKey(id));
                        Say($"failed: {id}: {ex.Message}");
                    }
                }
                if (guard.Warning() is { } warning) last.Add(warning);
            }
            else
            {
                await RunElevatedAsync(uninstall ? "uninstall" : "install", uninstall ? ids : WithVersions(ids));
            }
        }
        finally
        {
            _state.Reload();
            if (!uninstall && _entitlements.IsSignedIn) await LoadOwnedAsync(); else Rebuild();
            Busy = false;
        }
        if (project is not null)
        {
            SayAfterProjectChange(project, installed: !uninstall);
            await ReinspectProjectsAsync();
        }
        if (!uninstall) last.AddRange(ProjectsLeftBehind(before));
        foreach (var line in last) Say(line);
    }

    /// <summary>After a run on an engine: the projects whose own copies were made for what it just changed, one line each.</summary>
    private IReadOnlyList<string> ProjectsLeftBehind(IReadOnlyDictionary<string, string> before)
    {
        if (_manifest is null || Target?.Kind != "engine") return [];
        var changed = InstalledOnTarget().Where(kv => before.TryGetValue(kv.Key, out var was) && was != kv.Value).Select(kv => kv.Key).ToList();
        return changed.Count == 0 ? [] : UpdateRun.ProjectsLeftBehind(_manifest, _state.Items, EngineVersion, Channel, changed, Catalogue is { } cat ? cat.ComponentName : null);
    }

    /// <summary>A plugin the editor has loaded cannot be replaced; say so before trying, not after.</summary>
    private void WarnIfEditorRuns()
    {
        if (SelectedEngine is null || Target?.Kind != "engine") return;
        var root = SelectedEngine.Path.TrimEnd('\\', '/');
        var running = 0;
        foreach (var p in Process.GetProcessesByName("UnrealEditor"))
        {
            try { if (p.MainModule?.FileName?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) running++; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        if (running > 0)
            Say("Unreal Editor is open. A tool it has loaded cannot be replaced: if the install fails, close Unreal and try again.");
    }

    /// <summary>Relaunch this executable elevated, headless, then read back what it did.</summary>
    private async Task RunElevatedAsync(string verb, string[] ids)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) { Say("Kovati Hub could not find its own program file."); return; }
        Say($"Windows will ask for permission once, to write to {Target!.Root}.");
        Status = "Waiting for Windows permission…";
        var psi = new ProcessStartInfo { FileName = exe, UseShellExecute = true, Verb = "runas", CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        psi.ArgumentList.Add(Elevated.Flag);
        psi.ArgumentList.Add(verb);
        foreach (var id in ids) psi.ArgumentList.Add(id);
        AddTargetArguments(psi);
        try
        {
            if (File.Exists(Elevated.LogPath)) File.Delete(Elevated.LogPath);
            using var p = Process.Start(psi);
            if (p is null) { Say("Could not start the elevated helper."); return; }
            Status = verb == "migrate" ? "Moving plugins to the engine's Marketplace folder…"
                : $"{(verb == "install" ? "Installing" : "Removing")} {string.Join(", ", ids)}…";
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) Say($"{verb} finished with errors (code {p.ExitCode}).");
            if (File.Exists(Elevated.LogPath)) // after it, so what went wrong is the last thing said
                foreach (var line in await File.ReadAllLinesAsync(Elevated.LogPath)) Say(line);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Say("Windows permission was declined. Nothing changed.");
        }
    }

    /// <summary>The elevated helper's target: --engine, and --project when the target is a project (its engine stays the build's engine).</summary>
    internal void AddTargetArguments(ProcessStartInfo psi)
    {
        psi.ArgumentList.Add("--engine"); psi.ArgumentList.Add(SelectedEngine!.Path);
        if (Target?.Kind == "project" && TargetProject is { } p) { psi.ArgumentList.Add("--project"); psi.ArgumentList.Add(p.Path); }
        psi.ArgumentList.Add("--channel"); psi.ArgumentList.Add(Channel);
    }

    internal void Say(string line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Status = line;
            Details.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            while (Details.Count > 400) Details.RemoveAt(0);
        });
    }
}

public sealed partial class SetGroup(string id, string name, MainViewModel owner) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public ObservableCollection<PluginRow> Plugins { get; } = [];

    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private int _updateCount;
    [ObservableProperty] private int _installedCount;
    [ObservableProperty] private bool _canInstallSet;

    public bool HasUpdates => UpdateCount > 0;

    public void Refresh()
    {
        InstalledCount = Plugins.Count(p => p.Installed is not null);
        UpdateCount = Plugins.Count(p => p.HasUpdate);
        CanInstallSet = Plugins.Any(p => p.CanAct);
        var released = Plugins.Count(p => p.Latest is not null);
        var elsewhere = Plugins.SelectMany(p => p.BuiltFor).Distinct().OrderBy(e => e, VersionOrder.Instance).ToList();
        Summary = $"{Plugins.Count} plugins · {InstalledCount} installed"
                  + (released == 0 && elsewhere.Count > 0 ? $" · {EngineChoice.NoBuildLine(elsewhere)}"
                     : released < Plugins.Count ? $" · {released} released" : "")
                  + (UpdateCount > 0 ? $" · {UpdateCount} to update" : "");
        OnPropertyChanged(nameof(HasUpdates));
    }

    [RelayCommand] private Task InstallSet() => owner.InstallSetAsync(this);
}

public sealed partial class PluginRow(PluginInfo plugin, VersionInfo? latest, InstalledPlugin? installed, MainViewModel owner, bool signedIn, bool owned) : ObservableObject
{
    public PluginInfo Plugin { get; } = plugin;
    public VersionInfo? Latest { get; } = latest;
    public InstalledPlugin? Installed { get; } = installed;
    /// <summary>Whether a person is signed in at all; without it nothing installs.</summary>
    public bool SignedIn { get; } = signedIn;
    /// <summary>Whether the account holds this plugin. A free one is added on the first install.</summary>
    public bool Owned { get; } = owned;

    public string Id => Plugin.Id;
    public string Meta => $"{Plugin.Role} · {(Plugin.Distribution == "open" ? "open source · free" : Plugin.IsPaid ? "paid" : "free")}" + (Plugin.Dependencies.Count > 0 ? $" · needs {string.Join(", ", Plugin.Dependencies)}" : "");
    public bool IsPaid => Plugin.IsPaid;
    /// <summary>How the account may have it (free tiers): set by the window; without it, owning it is all that counts.</summary>
    public PaidAccess Access { get; init; } = PaidAccess.Full;
    /// <summary>"lite" or "trial" when it installs as its free tier.</summary>
    public string? Tier { get; init; }
    /// <summary>The name of what it comes with, when it is included with another paid tool the account does not hold.</summary>
    public string? IncludedWithName { get; init; }
    /// <summary>The chosen engine's version, and the engines this plugin has a build for on the channel.</summary>
    public string Engine { get; init; } = "";
    public IReadOnlyList<string> BuiltFor { get; init; } = [];
    public bool IsFreeTier => Tier is not null;
    /// <summary>Not on the account; or held by a preview claim only, with every build here below the free tier's floor.</summary>
    public bool NeedsPurchase => IsPaid && Access is PaidAccess.NotOwned or PaidAccess.NeedsLicence;
    /// <summary>The newer build this installed copy could have, that must be bought first (<see cref="FreeTiers.PurchaseToUpdate"/>).</summary>
    public string? PaidUpdate { get; init; }
    /// <summary>An installed plugin this one needs, which must be bought before both can be updated (<see cref="FreeTiers.WaitsFor"/>).</summary>
    public string? WaitsFor { get; init; }
    private bool IsNewer => FreeTiers.OffersUpdate(Installed?.Version, Latest?.Version, IsFreeTier || Access == PaidAccess.KeepsFree);
    /// <summary>There is a newer version and it has to be bought: the button opens the store, and it is no part of "Update all".</summary>
    public bool PurchaseToUpdate => SignedIn && Installed is not null && IncludedWithName is null && (PaidUpdate is not null || WaitsFor is not null && IsNewer);
    public bool HasUpdate => IsNewer && !PurchaseToUpdate;

    private string LatestLabel => Latest is null ? "" : Latest.Channel == Settings.Nightly ? $"{Latest.Version} · nightly" : Latest.Version;

    public string VersionLine =>
        Latest is null ? EngineChoice.NoBuildLine(BuiltFor)
        : Installed is null ? $"{LatestLabel} available"
        : PurchaseToUpdate ? $"{Installed.Version} installed · {PaidUpdate ?? LatestLabel} available"
        : HasUpdate ? $"{Installed.Version} installed → {LatestLabel}"
        : $"{Installed.Version} installed";

    public string Status =>
        Latest is null ? EngineChoice.NoBuildStatus(Engine, BuiltFor)
        : !SignedIn ? "sign in to install"
        : NeedsPurchase && IncludedWithName is { } parent ? $"comes with {parent}"
        : PurchaseToUpdate ? "newer version is paid"
        : Access == PaidAccess.NeedsLicence ? "paid · needs a licence"
        : NeedsPurchase ? "paid · not on your account"
        : Installed is null ? (IsFreeTier ? $"paid · installs as {FreeTiers.Word(Tier)}" : Access == PaidAccess.KeepsFree ? "paid now · the free version is yours" : Owned ? "on your account" : "not installed")
        : IsFreeTier && !HasUpdate ? $"up to date · runs as {FreeTiers.Word(Tier)}"
        : HasUpdate ? "update available"
        : "up to date";

    public string ActionLabel =>
        Latest is null ? "—"
        : !SignedIn ? "Sign in"
        : NeedsPurchase && IncludedWithName is not null ? "—"
        : PurchaseToUpdate ? "Purchase to update"
        : NeedsPurchase ? "Add to cart"
        : Installed is null ? (IsFreeTier ? $"Install {FreeTiers.Word(Tier)}" : "Install")
        : HasUpdate ? "Update"
        : "Installed";

    public bool CanAct => Latest is not null && (!SignedIn || PurchaseToUpdate || NeedsPurchase && IncludedWithName is null || !NeedsPurchase && (Installed is null || HasUpdate));
    public bool CanUninstall => Installed is not null;
    public bool IsCurrent => Installed is not null && !HasUpdate;

    private IReadOnlyList<ChangelogEntry>? _changes;

    /// <summary>Every changelog section between the installed version and the offered one, newest first.</summary>
    public IReadOnlyList<ChangelogEntry> Changes => _changes ??= HasUpdate ? Plugin.ChangesBetween(Installed!.Version, Latest!.Version) : [];

    /// <summary>Offered beside Update when there is something to read: the notes, or at least the release's page.</summary>
    public bool CanShowChanges => HasUpdate && (Changes.Count > 0 || Latest!.Notes?.StartsWith("https://", StringComparison.Ordinal) == true);
    public string ChangesTip => HasUpdate ? $"What changed since {Installed!.Version}" : "";

    /// <summary>What an update brings, read in place (8.5): the What's new window is gone.</summary>
    [ObservableProperty] private bool _notesOpen;

    /// <summary>What an update of this row changes besides it, or why it has to wait: "Also updates MeshForge."</summary>
    public string AlsoLine { get => PurchaseToUpdate ? PurchaseLine : _alsoLine; init => _alsoLine = value; }
    private readonly string _alsoLine = "";
    public bool HasAlsoLine => AlsoLine.Length > 0 && (HasUpdate || PurchaseToUpdate);
    private string PurchaseLine => PaidUpdate is { } newest
        ? FreeTiers.PurchaseLine(Installed!.Version, newest, Access == PaidAccess.KeepsFree ? Latest?.Version : null)
        : $"The update needs the newest {WaitsFor}, which is paid.";

    [RelayCommand] private void ShowChanges() => NotesOpen = !NotesOpen;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task Act() =>
        !SignedIn ? owner.SignInFromRowAsync()
        : PurchaseToUpdate ? Run(() => owner.OpenBuyPage(PaidUpdate is null ? WaitsFor! : Id))
        : NeedsPurchase ? Run(() => owner.OpenBuyPage(Id))
        : owner.InstallAsync(this);

    private static Task Run(Action a) { a(); return Task.CompletedTask; }
    [RelayCommand(CanExecute = nameof(CanUninstall))] private Task Uninstall() => owner.UninstallAsync(this);
}
