// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/FFClientViewModel.Connections.cs
// #2505 — the connections of the Remote section: vault first, a list with each connection's state, edits
// that wait for Save, a connection test, and the certificates' dates.
// The vault itself (ClientConnectionStore, AesVault) is unchanged.

using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog.Client;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FFClientViewModel
{
    public ObservableCollection<ConnectionItemViewModel> Items { get; } = new();

    public ReactiveCommand<Unit, Unit> UnlockCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SkipUnlockCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> VaultCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> AddConnectionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> SaveConnectionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> DiscardConnectionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> DuplicateConnectionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> ForgetPasswordCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> DeleteConnectionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> TestConnectionCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> BrowseClientCertCommand { get; private set; } = null!;
    public ReactiveCommand<Unit, Unit> BrowseServerCaCommand { get; private set; } = null!;

    /// <summary>Host open-file picker for a certificate (dialog title → path).</summary>
    public Func<string, Task<string?>>? CertificatePathRequested { get; set; }

    /// <summary>The test itself; replaced by tests.</summary>
    internal Func<FFClientConnection.ConnectOptions, Task<ConnectionCheckResult>> Check { get; set; } = o => ConnectionCheck.RunAsync(o);

    private void InitConnections()
    {
        foreach (var e in Connections.Entries.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) Items.Add(new(e));
        UnlockCommand              = ReactiveCommand.Create(Unlock);
        SkipUnlockCommand          = ReactiveCommand.Create(() => { _skipUnlock = true; RaiseVault(); });
        VaultCommand               = ReactiveCommand.Create(() => { if (IsUnlocked) Lock(); else { _skipUnlock = false; RaiseVault(); } });
        AddConnectionCommand       = ReactiveCommand.Create(() => Add(new ConnectionItemViewModel(null)));
        SaveConnectionCommand      = ReactiveCommand.Create(SaveConnection);
        DiscardConnectionCommand   = ReactiveCommand.Create(DiscardConnection);
        DuplicateConnectionCommand = ReactiveCommand.Create(DuplicateConnection);
        ForgetPasswordCommand      = ReactiveCommand.Create(() => { if (Selected is { } s) { s.Seal = null; s.NewPassword = ""; } });
        DeleteConnectionCommand    = ReactiveCommand.Create(DeleteConnection);
        TestConnectionCommand      = ReactiveCommand.CreateFromTask(TestConnectionAsync);
        BrowseClientCertCommand    = ReactiveCommand.CreateFromTask(() => BrowseAsync("Client certificate (.pfx)", (s, p) => s.ClientCertPath = p));
        BrowseServerCaCommand      = ReactiveCommand.CreateFromTask(() => BrowseAsync("Server CA (.pfx)", (s, p) => s.ServerCaCertPath = p));
        Selected = Items.FirstOrDefault();
        foreach (var i in Items) _ = ReadCertificatesAsync(i);
    }

    private async Task BrowseAsync(string title, Action<ConnectionItemViewModel, string> take)
    {
        if (Selected is not { } item || CertificatePathRequested is not { } pick) return;
        if (await pick(title) is { Length: > 0 } path) take(item, path);
    }

    // ── Vault ─────────────────────────────────────────────────────────────

    private string _key = "";        // the master password of this session, once it has been checked
    private bool _skipUnlock;

    private string _masterPassword = "";
    /// <summary>The field; emptied as soon as the password has been taken.</summary>
    public string MasterPassword { get => _masterPassword; set => this.RaiseAndSetIfChanged(ref _masterPassword, value ?? ""); }

    private string _masterPasswordAgain = "";
    /// <summary>The second field when the first master password is chosen.</summary>
    public string MasterPasswordAgain { get => _masterPasswordAgain; set => this.RaiseAndSetIfChanged(ref _masterPasswordAgain, value ?? ""); }

    private bool _isUnlocked;
    public bool IsUnlocked { get => _isUnlocked; private set { this.RaiseAndSetIfChanged(ref _isUnlocked, value); RaiseVault(); } }

    private string _unlockStatus = "";
    public string UnlockStatus
    {
        get => _unlockStatus;
        private set { this.RaiseAndSetIfChanged(ref _unlockStatus, value); this.RaisePropertyChanged(nameof(HasUnlockStatus)); }
    }
    public bool HasUnlockStatus => _unlockStatus.Length > 0;

    private bool HasSealed => Connections.Entries.Exists(e => e.SealedPfxPassword != null);

    /// <summary>The unlock page stands in front of the connections.</summary>
    public bool ShowsUnlock => HasSealed && !IsUnlocked && !_skipUnlock;
    public bool ShowsConnections => !ShowsUnlock;
    public bool HasVaultAction => IsUnlocked || HasSealed;
    public string VaultText => IsUnlocked ? "Vault unlocked for this session" : HasSealed ? "Vault locked" : "No certificate password saved";
    public string VaultActionText => IsUnlocked ? "Lock now" : "Unlock…";

    /// <summary>A certificate password is about to be sealed and there is no master password yet.</summary>
    public bool ChoosesMaster => Selected is { NewPassword.Length: > 0 } && !IsUnlocked && !HasSealed;

    private void RaiseVault()
    {
        foreach (string p in new[] { nameof(ShowsUnlock), nameof(ShowsConnections), nameof(HasVaultAction), nameof(VaultText), nameof(VaultActionText), nameof(ChoosesMaster) })
            this.RaisePropertyChanged(p);
        ConnectionsChanged?.Invoke();
    }

    /// <summary>#2506 — a connection was saved or deleted, or the vault locked or unlocked.</summary>
    public event Action? ConnectionsChanged;

    /// <summary>The chosen connection's saved name; null for one that was never saved.</summary>
    public string? SavedName => Selected?.Entry?.Name;

    private void Unlock()
    {
        if (MasterPassword.Length == 0) { UnlockStatus = "Type the master password."; return; }
        if (!Connections.VerifyMasterPassword(MasterPassword))
        {
            UnlockStatus = "That is not the master password. It is the one you chose when you first saved a certificate password.";
            return;
        }
        TakeKey(MasterPassword);
        foreach (var i in Items) _ = ReadCertificatesAsync(i);
    }

    private void TakeKey(string password)
    {
        _key = password;
        MasterPassword = MasterPasswordAgain = "";
        UnlockStatus = "";
        IsUnlocked = true;
    }

    /// <summary>Forgets the master password and every password typed. The live cluster stops when its
    /// connection needs one.</summary>
    private void Lock()
    {
        if (LiveClusterEnabled && Selected?.Seal != null) LiveClusterEnabled = false;
        _key = "";
        _skipUnlock = false;
        MasterPassword = MasterPasswordAgain = "";
        foreach (var i in Items) i.NewPassword = "";
        IsUnlocked = false;
        foreach (var i in Items) _ = ReadCertificatesAsync(i);
    }

    // ── The chosen connection ─────────────────────────────────────────────

    private ConnectionItemViewModel? _selected;
    public ConnectionItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            if (_selected != null) _selected.PropertyChanged -= OnItemChanged;
            this.RaiseAndSetIfChanged(ref _selected, value);
            if (value != null) value.PropertyChanged += OnItemChanged;
            AsksDelete = false;
            this.RaisePropertyChanged(nameof(HasSelected));
            this.RaisePropertyChanged(nameof(ChoosesMaster));
            if (LiveClusterEnabled) ApplyLiveCluster(reconnect: true);   // #2200
        }
    }
    public bool HasSelected => _selected != null;

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not ConnectionItemViewModel item) return;
        if (e.PropertyName is nameof(ConnectionItemViewModel.ClientCertPath) or nameof(ConnectionItemViewModel.ServerCaCertPath)
            or nameof(ConnectionItemViewModel.NewPassword) or nameof(ConnectionItemViewModel.Seal))
            _ = ReadCertificatesAsync(item);
        if (e.PropertyName == nameof(ConnectionItemViewModel.NewPassword)) this.RaisePropertyChanged(nameof(ChoosesMaster));
    }

    private bool _asksDelete;
    public bool AsksDelete { get => _asksDelete; set => this.RaiseAndSetIfChanged(ref _asksDelete, value); }

    private void Add(ConnectionItemViewModel item)
    {
        Items.Add(item);
        Selected = item;
        _ = ReadCertificatesAsync(item);
    }

    private void DuplicateConnection()
    {
        if (Selected is not { } s) return;
        string name = s.Title + " (copy)";
        for (int i = 2; Items.Any(x => Same(x.Name, name)); i++) name = $"{s.Title} (copy {i})";
        Add(new ConnectionItemViewModel(null)
        {
            Name = name, Host = s.Host, Port = s.Port, ClientCertPath = s.ClientCertPath,
            ServerCaCertPath = s.ServerCaCertPath, Remark = s.Remark, Seal = s.Seal, NewPassword = s.NewPassword,
        });
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private void SaveConnection()
    {
        if (Selected is not { } item) return;
        item.Problem = "";
        string name = item.Name.Trim();
        if (name.Length == 0) { item.Problem = "Give the connection a name."; return; }
        if (item.Host.Trim().Length == 0) { item.Problem = "Type the server's address."; return; }
        if (Connections.Entries.Any(e => !ReferenceEquals(e, item.Entry) && Same(e.Name, name)))
        {
            item.Problem = $"There is already a connection named {name}.";
            return;
        }
        if (item.NewPassword.Length > 0 && !IsUnlocked)
        {
            if (HasSealed) { item.Problem = "Unlock the vault first: the master password seals the certificate password."; return; }
            if (MasterPassword.Length == 0) { item.Problem = "Choose a master password. It seals the certificate password on this computer."; return; }
            if (MasterPassword != MasterPasswordAgain) { item.Problem = "The two master passwords are not the same."; return; }
            TakeKey(MasterPassword);
        }

        // Built aside, so a failed write leaves the saved connection as it was.
        var saved = new ClientConnectionEntry
        {
            Name = name, Host = item.Host.Trim(), Port = item.Port, ClientCertPath = item.ClientCertPath.Trim(),
            ServerCaCertPath = item.ServerCaCertPath.Trim(), Remark = item.Remark.Length == 0 ? null : item.Remark,
            SealedPfxPassword = item.Seal,
        };
        if (item.NewPassword.Length > 0) Connections.SealPfxPassword(saved, item.NewPassword, _key);
        int at = item.Entry == null ? -1 : Connections.Entries.IndexOf(item.Entry);
        if (at >= 0) Connections.Entries[at] = saved; else Connections.Entries.Add(saved);
        if (!Store(item, () => { if (at >= 0) Connections.Entries[at] = item.Entry!; else Connections.Entries.Remove(saved); })) return;
        item.Saved(saved);
        RaiseVault();
        _ = ReadCertificatesAsync(item);
        if (LiveClusterEnabled) ApplyLiveCluster(reconnect: true);
    }

    private bool Store(ConnectionItemViewModel item, Action undo)
    {
        try { Connections.Save(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            undo();
            item.Problem = "The connections could not be written: " + ex.Message;
            return false;
        }
    }

    private void DiscardConnection()
    {
        if (Selected is not { } item) return;
        MasterPassword = MasterPasswordAgain = "";
        if (item.IsNew) Drop(item);
        else { item.Reload(); _ = ReadCertificatesAsync(item); }
    }

    private void DeleteConnection()
    {
        if (Selected is not { } item) return;
        AsksDelete = false;
        if (item.Entry is { } e)
        {
            int at = Connections.Entries.IndexOf(e);
            Connections.Entries.RemoveAt(at);
            if (!Store(item, () => Connections.Entries.Insert(at, e))) return;
        }
        Drop(item);
        RaiseVault();
    }

    private void Drop(ConnectionItemViewModel item)
    {
        int at = Items.IndexOf(item);
        Items.Remove(item);
        Selected = Items.Count == 0 ? null : Items[Math.Min(at, Items.Count - 1)];
    }

    // ── Certificates and the test ─────────────────────────────────────────

    /// <summary>Opening the vault for one password takes about 50 ms, so it is done off the UI thread.</summary>
    internal async Task ReadCertificatesAsync(ConnectionItemViewModel item)
    {
        int turn = ++item.CertRead;
        string client = item.ClientCertPath, ca = item.ServerCaCertPath;
        var password = PasswordReader(item);
        var (a, b) = await Task.Run(() => (CertificateReport.Read(client, password()), CertificateReport.Read(ca, null)));
        if (turn == item.CertRead) item.SetCertificates(a, b);
    }

    // The password of the fields on screen, read when asked for; null when there is none or the vault is locked.
    private Func<string?> PasswordReader(ConnectionItemViewModel item)
    {
        string typed = item.NewPassword, key = _key;
        var seal = item.Seal;
        if (typed.Length > 0) return () => typed;
        if (seal == null || !IsUnlocked) return () => null;
        return () =>
        {
            try { return Connections.UnlockPfxPassword(new ClientConnectionEntry { SealedPfxPassword = seal }, key); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or FormatException) { return null; }
        };
    }

    /// <summary>#2506 — for a render started by name (the Command panel's Run): the master password, when the
    /// saved connection of that name needs the vault. A name that is not saved needs none; the run says so.</summary>
    public RemotePassword PasswordFor(string name)
    {
        var entry = Connections.Entries.Find(e => Same(e.Name, name));
        if (entry?.SealedPfxPassword == null) return default;
        return IsUnlocked ? new RemotePassword(_key, null)
            : new RemotePassword(null, $"The vault is locked, and connection '{entry.Name}' has a certificate password in it. Unlock it in the Remote section, then run.");
    }

    /// <summary>The chosen connection as connect options, or why it cannot be used.</summary>
    private FFClientConnection.ConnectOptions? ResolveConnection(out string error)
    {
        error = "";
        if (Selected is not { } s) { error = "Choose a connection first."; return null; }
        if (s.Seal != null && s.NewPassword.Length == 0 && !IsUnlocked) { error = "Unlock the vault to use this connection."; return null; }
        if (string.IsNullOrWhiteSpace(s.ClientCertPath)) { error = "This connection has no client certificate. Choose its .pfx file."; return null; }
        if (!File.Exists(s.ClientCertPath)) { error = "The client certificate is not at " + s.ClientCertPath; return null; }
        if (!string.IsNullOrWhiteSpace(s.ServerCaCertPath) && !File.Exists(s.ServerCaCertPath)) { error = "The server CA is not at " + s.ServerCaCertPath; return null; }
        string? password = PasswordReader(s)();
        if (password == null && s.Seal != null) { error = "The saved certificate password cannot be opened with this master password. Type it again and save."; return null; }
        return new FFClientConnection.ConnectOptions
        {
            Host = s.Host.Trim(),
            Port = s.Port,
            ClientCertPath = s.ClientCertPath,
            ClientCertPassword = password,
            ServerCaCertPath = string.IsNullOrWhiteSpace(s.ServerCaCertPath) ? null : s.ServerCaCertPath,
        };
    }

    private async Task TestConnectionAsync()
    {
        if (Selected is not { } item || item.IsTesting) return;
        item.SetResult(null);
        var opts = ResolveConnection(out string error);
        item.Problem = error;
        if (opts == null) return;
        string address = item.Address, client = item.ClientCertPath, ca = item.ServerCaCertPath;
        item.IsTesting = true;
        try
        {
            var result = await Check(opts);
            // The answer belongs to the address it was asked at.
            if (address == item.Address && client == item.ClientCertPath && ca == item.ServerCaCertPath) item.SetResult(result);
        }
        finally { item.IsTesting = false; }
    }
}
