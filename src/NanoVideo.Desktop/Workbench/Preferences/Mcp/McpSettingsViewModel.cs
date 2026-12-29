using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Automation;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class McpSettingsViewModel : ObservableObject, IDisposable
{
    private readonly IMcpSettingsService? service;
    private readonly McpHarnessRegistration? registration;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly AsyncRelayCommand<McpHarnessRow> register;
    private readonly AsyncRelayCommand<McpHarnessRow> revoke;
    private readonly AsyncRelayCommand<McpHarnessRow> install;
    private CancellationTokenSource? debounce;
    private McpServiceStatus? status;
    private IReadOnlyList<McpHarnessInstallation> installations = [];
    private bool updating;
    private bool saving;
    private bool modifyingClient;
    private bool initialized;
    private string? errorKey;

    public McpSettingsViewModel(IMcpSettingsService? service, string directory)
    {
        this.service = service;
        registration = service is null ? null : new(service, new(directory));
        register = new(row => ClientAsync(row, "register"), row => Listening && row?.CanRegister == true && !modifyingClient);
        revoke = new(row => ClientAsync(row, "revoke"), row => row?.CanRevoke == true && !modifyingClient);
        install = new(row => ClientAsync(row, "install"), row => row?.CanInstallSkill == true && !modifyingClient);
    }

    public Func<IReadOnlyList<McpHarnessInstallation>> Discover { get; set; } = McpHarnessDiscovery.Read;
    public Func<string, CancellationToken, Task<bool>>? ConfirmReplacement { get; set; }
    public bool Ready => status is not null;
    public bool Listening => status?.Listening == true;
    public bool Enabled => status?.Preferences.Enabled == true;
    public string Endpoint => status?.Preferences.Endpoint ?? "";
    public string State => UiLanguage.Get(Listening ? "Settings.McpListening" : "Settings.McpStopped");
    public string Error => errorKey is null ? "" : UiLanguage.Get(errorKey);
    public bool Conflict => errorKey == "Settings.McpConflict";
    public bool HasError => errorKey is not null;
    public bool CanDiscard => HasError && Dirty && !Conflict;
    public bool NeedsFlush => saving || modifyingClient || Dirty;
    public bool Dirty => status is not null && (Requirements != status.Preferences.CreationRequirements ||
        Port != status.Preferences.Port.ToString(CultureInfo.InvariantCulture));
    public IEnumerable<McpHarnessRow> VisibleClients => Clients.Where(row => ShowAll || row.CanRegister || row.CanRevoke);
    public bool HasUndetected => Clients.Any(row => !row.CanRegister && !row.CanRevoke);
    public McpHarnessRow[] Clients { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleClients))]
    private bool showAll;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDiscard))]
    private string port = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDiscard))]
    private string requirements = "";

    partial void OnRequirementsChanged(string value)
    {
        if (!updating && Ready && !Conflict)
        {
            CancelDebounce();
            debounce = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = AutoSaveAsync(debounce.Token);
        }
    }

    private void CancelDebounce()
    {
        debounce?.Cancel();
        debounce?.Dispose();
        debounce = null;
    }

    private async Task AutoSaveAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(400, token);
            await FlushAsync(includePort: false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async Task RefreshAsync(bool discard = false, bool scan = true)
    {
        if (service is null)
        {
            ErrorKey("Settings.McpUnavailable");
            return;
        }
        await gate.WaitAsync();
        try
        {
            if (lifetime.IsCancellationRequested)
            {
                return;
            }
            if (scan)
            {
                var detect = Discover;
                installations = await Task.Run(() => detect().Select(item => item with
                {
                    SkillState = McpHarnessSkillInstaller.ReadState(item.SkillDirectory)
                }).ToArray());
            }
            var latest = await service.GetStatusAsync(lifetime.Token);
            if (Dirty && !discard)
            {
                if (latest.Preferences != status!.Preferences)
                {
                    ErrorKey("Settings.McpConflict");
                }
                return;
            }
            Apply(latest);
            initialized = true;
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            ErrorKey("Settings.McpUnavailable");
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> FlushAsync(bool? enable = null, bool includePort = true, bool keepDraft = false)
    {
        CancelDebounce();
        await gate.WaitAsync();
        saving = true;
        try
        {
            if (status is null || service is null)
            {
                return !Dirty;
            }
            if (Conflict && !keepDraft)
            {
                return false;
            }
            var original = status.Preferences;
            var expected = keepDraft ? (await service.GetStatusAsync(lifetime.Token)).Preferences : original;
            var newPort = expected.Port;
            if (includePort && Port != original.Port.ToString(CultureInfo.InvariantCulture) &&
                (!int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out newPort) || newPort is < 1 or > 65535))
            {
                Port = original.Port.ToString(CultureInfo.InvariantCulture);
                ErrorKey("Settings.McpInvalidPort");
                return false;
            }
            var captured = Requirements;
            var next = expected with
            {
                Enabled = enable ?? expected.Enabled, Port = newPort,
                CreationRequirements = captured == original.CreationRequirements ? expected.CreationRequirements : captured
            };
            if (next == expected)
            {
                if (keepDraft)
                {
                    Apply(await service.GetStatusAsync(lifetime.Token));
                }
                return true;
            }
            var submittedPort = Port;
            var accepted = await service.SaveSettingsAsync(new(expected, next), lifetime.Token);
            Apply(accepted, preserveRequirements: Requirements != captured,
                preservePort: !includePort || Port != submittedPort);
            return true;
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            if (error is McpOperationException { Code: "port_unavailable" } && status is not null)
            {
                Port = status.Preferences.Port.ToString(CultureInfo.InvariantCulture);
            }
            ErrorKey(error switch
            {
                McpOperationException { Code: "settings_conflict" } => "Settings.McpConflict",
                McpOperationException { Code: "port_unavailable" } => "Settings.McpOccupied",
                _ => "Settings.McpFailed"
            });
            OnPropertyChanged(nameof(Enabled));
            return false;
        }
        finally
        {
            saving = false;
            gate.Release();
        }
    }

    private void Apply(McpServiceStatus latest, bool preserveRequirements = false, bool preservePort = false)
    {
        status = latest;
        updating = true;
        if (!preservePort)
        {
            Port = latest.Preferences.Port.ToString(CultureInfo.InvariantCulture);
        }
        if (!preserveRequirements)
        {
            Requirements = latest.Preferences.CreationRequirements;
        }
        updating = false;
        ErrorKey(latest.Error is null ? null : "Settings.McpUnavailable");
        OnPropertyChanged(nameof(Ready));
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(Listening));
        OnPropertyChanged(nameof(Endpoint));
        RefreshLabels();
    }

    public void RefreshLabels()
    {
        Clients = installations.Select(item => new McpHarnessRow(item,
            status?.Clients.SingleOrDefault(client => client.ClientId == item.Id), status?.Preferences.Port ?? 0,
            register, revoke, install)).ToArray();
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(VisibleClients));
        OnPropertyChanged(nameof(HasUndetected));
        register.NotifyCanExecuteChanged();
        revoke.NotifyCanExecuteChanged();
        install.NotifyCanExecuteChanged();
    }

    private async Task ClientAsync(McpHarnessRow? row, string command)
    {
        if (row is null || registration is null || modifyingClient || !await FlushAsync())
        {
            return;
        }
        await gate.WaitAsync();
        modifyingClient = true;
        try
        {
            var token = lifetime.Token;
            if (command == "install")
            {
                await McpHarnessSkillInstaller.InstallAsync(row.Installation.SkillDirectory, ConfirmReplacement, token);
            }
            else
            {
                var updated = command == "register"
                    ? await registration.RegisterAsync(row.Installation, status!.Preferences, token)
                    : await registration.RevokeAsync(row.Installation, token);
                Apply(updated, preserveRequirements: true, preservePort: true);
            }
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            ErrorKey(error is McpOperationException { Code: "config_changed" or "config_conflict" or "skill_target_changed" }
                ? "Settings.McpConfigConflict" : "Settings.McpClientFailed");
            return;
        }
        finally
        {
            modifyingClient = false;
            gate.Release();
            RefreshLabels();
        }
        await RefreshAsync();
    }

    public Task EnsureReadyAsync() => RefreshAsync(scan: !initialized);

    public void Discard()
    {
        if (status is not null && CanDiscard)
        {
            CancelDebounce();
            Apply(status);
        }
    }

    private void ErrorKey(string? key)
    {
        errorKey = key;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(Conflict));
        OnPropertyChanged(nameof(CanDiscard));
    }

    private static bool IsRecoverable(Exception ex) => ex is IOException or UnauthorizedAccessException or
        McpOperationException or OperationCanceledException or ArgumentException or InvalidDataException or InvalidOperationException;

    public void Dispose()
    {
        CancelDebounce();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
