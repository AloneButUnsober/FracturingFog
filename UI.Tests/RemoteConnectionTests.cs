// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

using FracturingFog.Client;
using FracturingFog.Server;
using FracturingFog.Server.Protocol;
using FracturingFog.Server.Tls;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views.ControlCenterSections;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2505: the connections of the Remote section.</summary>
public class RemoteConnectionTests
{
    private const string Master = "test-master", CertWord = "test-cert-password";

    private static string TempDir() => Directory.CreateTempSubdirectory("ff-remote-").FullName;

    // A certificate may still be being read in the background when a test ends.
    private static void Remove(string dir)
    {
        for (int i = 0; ; i++)
        {
            try { Directory.Delete(dir, true); return; }
            catch (Exception ex) when (i < 50 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }

    private static string Pfx(string dir, string name, int days, string? password = null, int from = -10)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(from), DateTimeOffset.Now.AddDays(days).AddHours(1));
        string path = Path.Combine(dir, name + ".pfx");
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pkcs12, password));
        return path;
    }

    // A view model on a fresh vault file; the file goes again afterwards.
    private static void With(Action<ClientConnectionStore>? seed, Action<FFClientViewModel, string> test) => Ui.Run(() =>
    {
        string dir = TempDir(), file = ClientConnectionStore.DefaultPath();
        File.Delete(file);
        try
        {
            if (seed != null) { var s = ClientConnectionStore.LoadOrCreate(); seed(s); s.Save(); }
            test(new FFClientViewModel(), dir);
        }
        finally { File.Delete(file); Remove(dir); }
    });

    private static void Sealed(ClientConnectionStore s)
    {
        var e = new ClientConnectionEntry { Name = "office", Host = "office-pc", Port = 47823, ClientCertPath = "none.pfx" };
        s.SealPfxPassword(e, CertWord, Master);
        s.Entries.Add(e);
        s.Entries.Add(new ClientConnectionEntry { Name = "attic", Host = "attic-pc", Port = 47823, ClientCertPath = "none.pfx" });
    }

    private static void Wait(Func<bool> until)
    {
        for (var end = DateTime.UtcNow.AddSeconds(20); !until(); Thread.Sleep(10))
        {
            Ui.Pump();
            Assert.True(DateTime.UtcNow < end, "timed out");
        }
    }

    private static void Do(System.Windows.Input.ICommand c) => c.Execute(null);

    [Fact]
    public void Unlock_Comes_First_Only_When_A_Password_Is_Sealed()
    {
        With(null, (vm, _) => { Assert.True(vm.ShowsConnections); Assert.False(vm.HasVaultAction); });
        With(Sealed, (vm, _) =>
        {
            Assert.True(vm.ShowsUnlock);
            vm.MasterPassword = "wrong"; Do(vm.UnlockCommand);
            Assert.True(vm.ShowsUnlock); Assert.True(vm.HasUnlockStatus);
            vm.MasterPassword = Master; Do(vm.UnlockCommand);
            Assert.True(vm.IsUnlocked); Assert.True(vm.ShowsConnections);
            Assert.Equal("", vm.MasterPassword);   // not kept in the field
            Do(vm.VaultCommand);
            Assert.False(vm.IsUnlocked); Assert.True(vm.ShowsUnlock);
        });
    }

    [Fact]
    public void Without_Unlocking_Only_A_Connection_With_No_Saved_Password_Works() => With(Sealed, (vm, dir) =>
    {
        Do(vm.SkipUnlockCommand);
        Assert.True(vm.ShowsConnections); Assert.False(vm.IsUnlocked);
        int asked = 0;
        vm.Check = _ => { asked++; return Task.FromResult(new ConnectionCheckResult(new ServerStatusDto(), 3, "")); };
        string pfx = Pfx(dir, "me", 100);
        foreach (var i in vm.Items) i.ClientCertPath = pfx;
        vm.Selected = vm.Items.Single(i => i.Name == "office"); Do(vm.TestConnectionCommand);
        Assert.Equal(0, asked); Assert.Contains("vault", vm.Selected.Problem);
        vm.Selected = vm.Items.Single(i => i.Name == "attic"); Do(vm.TestConnectionCommand);
        Wait(() => vm.Selected.HasStatus);
        Assert.Equal(1, asked); Assert.Equal(DotKind.Good, vm.Selected.StateKind);
    });

    [Fact]
    public void A_Saved_Password_Never_Returns_To_A_Field_But_Is_Used() => With(Sealed, (vm, dir) =>
    {
        vm.MasterPassword = Master; Do(vm.UnlockCommand);
        var item = vm.Items.Single(i => i.Name == "office");
        vm.Selected = item;
        Assert.Equal("", item.NewPassword); Assert.True(item.HasSavedPassword);
        FFClientConnection.ConnectOptions? used = null;
        vm.Check = o => { used = o; return Task.FromResult(new ConnectionCheckResult(null, 0, "no")); };
        item.ClientCertPath = Pfx(dir, "me", 100, CertWord);
        Do(vm.TestConnectionCommand);
        Wait(() => used != null);
        Assert.Equal(CertWord, used!.ClientCertPassword);
        Wait(() => item.ClientCert.Report.State == CertificateState.Valid);   // opened with the sealed password
        Do(vm.SaveConnectionCommand);
        Assert.False(item.IsEdited); Assert.True(item.HasSavedPassword);
        Assert.DoesNotContain(CertWord, File.ReadAllText(ClientConnectionStore.DefaultPath()));
    });

    [Fact]
    public void The_First_Password_Asks_For_A_Master_Password_Twice() => With(null, (vm, _) =>
    {
        Do(vm.AddConnectionCommand);
        var item = vm.Selected!;
        item.Name = "new"; item.NewPassword = CertWord;
        Assert.True(vm.ChoosesMaster);
        Do(vm.SaveConnectionCommand); Assert.True(item.HasProblem);
        vm.MasterPassword = Master; vm.MasterPasswordAgain = "other";
        Do(vm.SaveConnectionCommand); Assert.Contains("not the same", item.Problem);
        vm.MasterPasswordAgain = Master;
        Do(vm.SaveConnectionCommand);
        Assert.False(item.HasProblem); Assert.True(vm.IsUnlocked); Assert.False(vm.ChoosesMaster);
        var disk = ClientConnectionStore.LoadOrCreate();
        Assert.Equal(CertWord, disk.UnlockPfxPassword(Assert.Single(disk.Entries), Master));
    });

    [Fact]
    public void Rename_Discard_Duplicate_And_Delete() => With(Sealed, (vm, _) =>
    {
        vm.MasterPassword = Master; Do(vm.UnlockCommand);
        var item = vm.Items.Single(i => i.Name == "office");
        vm.Selected = item;
        item.Host = "elsewhere"; Assert.True(item.IsEdited);
        Do(vm.DiscardConnectionCommand); Assert.Equal("office-pc", item.Host); Assert.False(item.IsEdited);

        item.Name = "ATTIC"; Do(vm.SaveConnectionCommand); Assert.Contains("already", item.Problem);
        item.Name = "studio"; Do(vm.SaveConnectionCommand);
        Assert.Equal(["attic", "studio"], ClientConnectionStore.LoadOrCreate().Entries.Select(e => e.Name).Order());

        Do(vm.DuplicateConnectionCommand);
        Assert.Equal("studio (copy)", vm.Selected!.Name); Assert.True(vm.Selected.IsNew);
        Do(vm.SaveConnectionCommand);
        var copy = ClientConnectionStore.LoadOrCreate();
        Assert.Equal(CertWord, copy.UnlockPfxPassword(copy.Entries.Single(e => e.Name == "studio (copy)"), Master));

        Do(vm.ForgetPasswordCommand); Do(vm.SaveConnectionCommand);
        Assert.Null(ClientConnectionStore.LoadOrCreate().Entries.Single(e => e.Name == "studio (copy)").SealedPfxPassword);
        Do(vm.DeleteConnectionCommand);
        Assert.Equal(2, ClientConnectionStore.LoadOrCreate().Entries.Count); Assert.Equal(2, vm.Items.Count);
    });

    [Fact]
    public void Certificate_States_Are_Told_From_The_File()
    {
        string dir = TempDir();
        try
        {
            Assert.Equal(CertificateState.NotSet, CertificateReport.Read(" ", null).State);
            Assert.Equal(CertificateState.Missing, CertificateReport.Read(Path.Combine(dir, "no.pfx"), null).State);
            var ok = CertificateReport.Read(Pfx(dir, "ok", 100), null);
            Assert.Equal(CertificateState.Valid, ok.State); Assert.Equal(100, ok.DaysLeft); Assert.Equal("CN=ok", ok.Subject);
            var soon = CertificateReport.Read(Pfx(dir, "soon", 12), null);
            Assert.Equal(CertificateState.ExpiresSoon, soon.State); Assert.Equal("expires in 12 days", soon.Words);
            Assert.Equal(CertificateState.Expired, CertificateReport.Read(Pfx(dir, "old", -2), null).State);
            Assert.Equal(CertificateState.NotYetValid, CertificateReport.Read(Pfx(dir, "later", 50, from: 5), null).State);
            string locked = Pfx(dir, "locked", 100, CertWord);
            Assert.Equal(CertificateState.NeedsPassword, CertificateReport.Read(locked, null).State);
            Assert.Equal(CertificateState.Unreadable, CertificateReport.Read(locked, "wrong").State);
            Assert.Equal(CertificateState.Valid, CertificateReport.Read(locked, CertWord).State);
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class NoEngine : IFractalRenderEngine
    {
        public Task<RenderArtifact> RenderAsync(RenderRequestDto request, string workDir, ISessionLog log, CancellationToken ct) => throw new NotSupportedException();
    }

    private static int FreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

    [Fact]
    public async Task The_Test_Asks_A_Real_Server_And_Says_What_Went_Wrong()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = TempDir();
        using var stop = new CancellationTokenSource();
        Task? run = null;
        try
        {
            var mine = CertSelfSignedHelper.EnsureBundle(Path.Combine(dir, "a"));
            var other = CertSelfSignedHelper.EnsureBundle(Path.Combine(dir, "b"));
            int port = FreePort();
            var cfg = new ServerConfig { Port = port, WorkDir = Path.Combine(dir, "work"), LogDir = Path.Combine(dir, "log") };
            var server = new FFServer(cfg, new NoEngine(), ServerCertLoader.Load(mine.ServerPath, mine.CaPath));
            run = Task.Run(() => server.RunAsync(stop.Token), ct);
            FFClientConnection.ConnectOptions Opts(string client, string ca, int p) => new() { Host = "127.0.0.1", Port = p, ClientCertPath = client, ServerCaCertPath = ca };

            ConnectionCheckResult good = new(null, 0, "");
            for (int i = 0; i < 40 && !good.Ok; i++) { good = await ConnectionCheck.RunAsync(Opts(mine.ClientPath, mine.CaPath, port), ct: ct); if (!good.Ok) await Task.Delay(100, ct); }
            Assert.True(good.Ok, good.Problem);
            Assert.True(good.RoundTripMs > 0); Assert.Equal(port, good.Status!.Port);

            var wrongCa = await ConnectionCheck.RunAsync(Opts(mine.ClientPath, other.CaPath, port), ct: ct);
            Assert.Contains("server's certificate", wrongCa.Problem);
            var wrongClient = await ConnectionCheck.RunAsync(Opts(other.ClientPath, mine.CaPath, port), ct: ct);
            Assert.False(wrongClient.Ok); Assert.Contains("client certificate", wrongClient.Problem);
            var nobody = await ConnectionCheck.RunAsync(Opts(mine.ClientPath, mine.CaPath, FreePort()), TimeSpan.FromSeconds(5), ct);
            Assert.False(nobody.Ok); Assert.Contains(":", nobody.Problem);
        }
        finally
        {
            stop.Cancel();
            if (run != null) await Task.WhenAny(run, Task.Delay(5000, CancellationToken.None));
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void An_Answer_For_An_Edited_Address_Is_Dropped() => With(null, (vm, dir) =>
    {
        Do(vm.AddConnectionCommand);
        var item = vm.Selected!;
        item.ClientCertPath = Pfx(dir, "me", 100);
        var answer = new TaskCompletionSource<ConnectionCheckResult>();
        vm.Check = _ => answer.Task;
        Do(vm.TestConnectionCommand);
        Wait(() => item.IsTesting); Assert.Equal(DotKind.Busy, item.StateKind);
        item.Host = "another";
        answer.SetResult(new(new ServerStatusDto(), 5, ""));
        Wait(() => !item.IsTesting);
        Assert.False(item.HasStatus);
    });

    [Theory]
    [InlineData(900, true)]
    [InlineData(480, false)]
    public void The_Chosen_Connection_Stands_Beside_The_List_Only_Where_It_Fits(double width, bool beside) => With(Sealed, (vm, _) =>
    {
        Do(vm.SkipUnlockCommand);
        var view = new RemoteSectionView();
        ((StackPanel)((StackPanel)view.Content!).Children.Single(c => c.Name == "ConnectionsPart")).Children[0].DataContext = vm;
        var w = new Window { Width = width, Height = 900, Content = new ScrollViewer { Content = view } };
        w.Show(); Ui.Pump();
        try
        {
            var links = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Links");
            var chosen = view.GetVisualDescendants().OfType<StackPanel>().Single(l => l.Name == "Chosen");
            var a = links.TranslatePoint(default, view)!.Value; var b = chosen.TranslatePoint(default, view)!.Value;
            Assert.Equal(beside, b.X > a.X + 100);
            Assert.True(beside || b.Y > a.Y + 50);
            foreach (var c in chosen.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is Button or TextBox or NumericUpDown))
                Assert.True(c.TranslatePoint(new(c.Bounds.Width, 0), view)!.Value.X <= view.Bounds.Width + 1, c.GetType().Name + " runs out of the section");
        }
        finally { w.Close(); }
    });

    // ── A render on the server is a command (#2506) ──────────────────────────

    [Fact]
    public void The_Section_Opens_The_Command_Panel_With_The_Chosen_Connection() => With(s =>
    {
        Sealed(s);
        var old = RenderOptionsStore.LoadOrCreate();
        old.Presets.Add(new RenderOptionPreset { Name = "wall", SuggestedOutputPath = "wall.png", Request = new() { FractalType = "Julia", CenterX = 0.1, CenterY = 0, Zoom = 2, Width = 320, Height = 200 } });
        old.Save();
    }, (_, _) =>
    {
        try
        {
            var (shell, _) = LibraryApplyThemeTests.Make();
            var cc = shell.EnsureControlCenter();
            cc.SelectedSection = ControlCenterSection.Remote;
            var remote = cc.Remote; var panel = cc.CommandBuilder;
            Assert.Equal("attic", remote.SavedName);
            var view = new RemoteSectionView { DataContext = cc };
            var w = new Window { Width = 620, Height = 1200, Content = new ScrollViewer { Content = view } };
            w.Show(); Ui.Pump();
            Button B(string name) => view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
            Assert.True(view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "OldPresets").IsVisible);

            // The picture on screen, for the connection in the list.
            B("RenderLiveButton").Command!.Execute(null);
            Assert.Equal(ControlCenterSection.Command, cc.SelectedSection);
            Assert.True(panel.IsRemote);
            Assert.Contains("--connection attic", panel.CommandText);
            Assert.Contains("--fractal Mandelbrot", panel.CommandText);
            Assert.True(panel.IsValid, panel.ValidationMessage);

            // Another connection, the command as it is; its password is in the locked vault.
            string before = panel.CommandText;
            remote.Selected = remote.Items.Single(i => i.Name == "office");
            Do(cc.OpenRemoteCommandCommand);
            Assert.Equal(before.Replace("attic", "office"), panel.CommandText);
            var locked = panel.Checks.Single(c => c.Text.Contains("vault is locked"));
            locked.Action!();
            Assert.Equal(ControlCenterSection.Remote, cc.SelectedSection);
            remote.MasterPassword = Master; Do(remote.UnlockCommand);
            Assert.DoesNotContain(panel.Checks, c => c.Text.Contains("vault is locked"));
            Assert.Equal(new RemotePassword(Master, null), panel.RemotePasswordFor!("office"));
            Assert.Equal(default, panel.RemotePasswordFor!("attic"));   // it has no password to open
            Do(remote.VaultCommand);
            Assert.Contains(panel.Checks, c => c.Text.Contains("vault is locked"));

            // A preset of the former form, as ordinary options.
            Do(cc.OpenRenderPresetCommand);
            Assert.Contains("--fractal Julia", panel.CommandText);
            Assert.Contains("--out wall.png", panel.CommandText);
            Assert.DoesNotContain("--render", panel.CommandText);
            Assert.DoesNotContain(Master, panel.CommandText);
            w.Close();
            var c = new Window { Width = 900, Height = 900, Content = new CommandSectionView { DataContext = cc } };
            c.Show(); Ui.Pump();
            var modes = c.GetVisualDescendants().OfType<RadioButton>().Where(r => r.GroupName == "cbMode").ToList();
            Assert.Equal(new[] { "Image", "Video" }, modes.Where(m => m.IsEffectivelyEnabled).Select(m => m.Content));
            c.Close();
        }
        finally { File.Delete(RenderOptionsStore.DefaultPath()); }
    });
}
