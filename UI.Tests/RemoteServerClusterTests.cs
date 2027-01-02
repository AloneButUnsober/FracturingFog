// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Reflection;
using System.Text.RegularExpressions;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FracturingFog.Client;
using FracturingFog.Server;
using FracturingFog.Server.Protocol;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using Xunit;

namespace FracturingFog.UI.Tests;

/// <summary>#2508 — the server and the cluster in the Remote section, with a server and a master that live
/// in the test.</summary>
public class RemoteServerClusterTests
{
    private static void Do(System.Windows.Input.ICommand c) { c.Execute(null); Ui.Pump(); }
    private static void Now(PolledViewModel vm) { Do(vm.RefreshCommand); }

    // ── The server ────────────────────────────────────────────────────────

    private sealed class FakeServer : IServerProcess
    {
        public HashSet<int> Open { get; } = new();
        public List<int> Started { get; } = new();
        public ServerStatusDto Status { get; } = new() { UptimeSeconds = 93_000, QueueDepth = 4, Completed = 1204, Failed = 3, MaxMinutes = 240 };
        public bool HasExited { get; set; } = true;
        public int ExitCode { get; set; }
        public bool Dies { get; set; }
        private int _port;

        public Task EndAsync() { HasExited = true; Open.Remove(_port); return Task.CompletedTask; }

        public ServerAdminViewModel Vm() => new()
        {
            Listening = p => Task.FromResult(Open.Contains(p)),
            Report = _ => Task.FromResult<ConnectionCheckResult?>(new(Status, 1, "")),
            Launch = c =>
            {
                Started.Add(_port = c.Port);
                if (!(HasExited = Dies)) Open.Add(c.Port);
                return this;
            },
        };
    }

    // The saved settings are put back afterwards.
    private static void Server(Action<FakeServer, ServerAdminViewModel> test) => Ui.Run(() =>
    {
        var before = ServerConfig.LoadOrDefault();
        try { var s = new FakeServer(); test(s, s.Vm()); }
        finally { before.Save(); }
    });

    [Fact]
    public void The_server_starts_reports_and_stops() => Server((s, vm) =>
    {
        Now(vm);
        Assert.Equal((DotKind.Idle, "Off", true, false), (vm.StateKind, vm.StateText, vm.CanStart, vm.CanRestart));
        s.Status.InFlight = 2;
        s.Status.LastErrorCode = "timeout"; s.Status.LastErrorMessage = "too long";
        Do(vm.StartCommand);
        Assert.Equal(DotKind.Busy, vm.StateKind);
        Assert.Equal((false, true, false), (vm.CanStart, vm.CanRestart, vm.IsForeign));
        Assert.Equal("Last error: too long (timeout)", vm.Problem);
        Assert.Equal(("2", "1,204", "3", "4 h"), (vm.InFlightText, vm.Completed, vm.Failed, vm.LongestJob));

        // A render at work is not thrown away without a question.
        Do(vm.RestartCommand);
        Assert.True(vm.AsksRestart);
        Assert.Single(s.Started);
        Do(vm.RestartAnywayCommand);
        Assert.Equal(2, s.Started.Count);
        vm.AsksStop = true;
        Do(vm.KillCommand);
        Assert.Equal((DotKind.Idle, "Off", false), (vm.StateKind, vm.StateText, vm.AsksStop));
    });

    // ── Its icon in the tray (#2510) ──────────────────────────────────────

    private sealed class FakeTray : IDisposable
    {
        public NativeMenu? Menu; public string Tip = ""; public Action? Open; public bool Shown;
        public NativeMenuItem Item(string start) => Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header!.StartsWith(start, StringComparison.Ordinal));
        public void Click(string start) { ((global::Avalonia.Controls.INativeMenuItemExporterEventsImplBridge)Item(start)).RaiseClicked(); Ui.Pump(); }
        public void Dispose() => Shown = false;
    }

    private static void Tray(Action<FakeServer, ServerAdminViewModel, FakeTray> test) => Server((s, vm) =>
    {
        var tray = new FakeTray();
        var before = ServerTray.Show;
        ServerTray.Show = (menu, open) => { (tray.Menu, tray.Open, tray.Shown) = (menu, open, true); return (t => tray.Tip = t, tray); };
        try { test(s, vm, tray); }
        finally { ServerTray.Show = before; ServerTray.Wanted = false; }
    });

    [Fact]
    public void The_trays_menu_shows_the_state_and_starts_and_stops() => Tray((s, vm, tray) =>
    {
        int opened = 0;
        using (var t = new ServerTray(vm, () => opened++))
        {
            Ui.Pump();
            Assert.Equal("Fracturing Fog. Server: off", tray.Tip);
            Assert.Equal((true, false, false), (tray.Item("Start").IsEnabled, tray.Item("Restart").IsEnabled, tray.Item("Stop").IsEnabled));
            tray.Click("Start");
            Assert.Single(s.Started);
            Assert.StartsWith("Server: running on port", tray.Item("Server:").Header);
            Assert.Equal((false, true, true), (tray.Item("Start").IsEnabled, tray.Item("Restart").IsEnabled, tray.Item("Stop").IsEnabled));

            // A render at work that the tray has not heard of yet: the question is on the page.
            s.Status.InFlight = 1;
            tray.Click("Stop");
            Assert.Equal((1, true, true), (opened, vm.AsksStopHere, vm.IsOnline));
            tray.Click("Restart");
            Assert.Equal((2, true, false, 1), (opened, vm.AsksRestart, vm.AsksStopHere, s.Started.Count));

            s.Status.InFlight = 0;
            tray.Click("Restart");
            Assert.Equal((2, 2), (opened, s.Started.Count));
            tray.Click("Stop");
            Assert.Equal((2, false), (opened, vm.IsOnline));
            tray.Click("Open");
            Assert.Equal(3, opened);
        }
        Assert.False(tray.Shown);
        Assert.False(vm.IsRunning);   // nobody asks any more
    });

    [Fact]
    public void The_tray_alone_asks_less_often() => Tray((_, vm, _) =>
    {
        using var t = new ServerTray(vm, () => { });
        Ui.Pump();
        Assert.Equal("refreshes every 20 s", vm.RefreshText);
        vm.Watch(); Ui.Pump();
        Assert.Equal("refreshes every 5 s", vm.RefreshText);
        vm.Unwatch(); Ui.Pump();
        Assert.Equal("refreshes every 20 s", vm.RefreshText);
    });

    [Fact]
    public void The_choice_shows_the_icon_and_is_kept() => Tray((_, _, tray) =>
    {
        var (shell, _) = LibraryApplyThemeTests.Make();
        shell.RestoreTray();
        Assert.False(tray.Shown);   // off unless asked for
        var w = new Window { Width = 700, Height = 900, Content = new FracturingFog.UI.Avalonia.Views.ControlCenterSections.RemoteServerView { DataContext = shell.EnsureServerAdmin() } };
        w.Show(); Ui.Pump();
        try
        {
            var box = w.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "TrayBox");
            box.IsChecked = true; Ui.Pump();
            Assert.True(tray.Shown && ServerTray.Wanted);
            tray.Open!();
            Assert.True(shell.IsControlCenterVisible);
            Assert.Equal(RemotePart.Server, shell.EnsureControlCenter().RemotePart);
            box.IsChecked = false; Ui.Pump();
            Assert.False(tray.Shown || ServerTray.Wanted);
            ServerTray.Wanted = true;
            shell.RestoreTray();   // the next start
            Assert.True(tray.Shown);
            shell.EnsureServerAdmin().ShowsTray = false;
        }
        finally { w.Close(); }
    });

    [Fact]
    public void A_server_started_elsewhere_is_shown_but_not_stopped() => Server((s, vm) =>
    {
        s.Open.Add(vm.Port);
        Now(vm);
        Assert.True(vm.IsForeign);
        Assert.False(vm.CanStart || vm.CanRestart);
        Do(vm.KillCommand); Do(vm.StartCommand);
        Assert.Contains(vm.Port, s.Open);
        Assert.Empty(s.Started);
    });

    [Fact]
    public void A_server_that_ends_at_once_says_so() => Server((s, vm) =>
    {
        (s.Dies, s.ExitCode) = (true, 3);
        Do(vm.StartCommand);
        Assert.Equal((DotKind.Attention, "Did not start"), (vm.StateKind, vm.StateText));
        Assert.Contains("code 3", vm.Problem);
        Now(vm);
        Assert.Contains("code 3", vm.Problem);   // still readable at the next look
        Assert.True(vm.CanStart);
    });

    [Fact]
    public void Settings_are_saved_by_Apply_and_a_busy_server_keeps_its_old_port() => Server((s, vm) =>
    {
        int old = vm.Port;
        Do(vm.StartCommand);
        Assert.False(vm.IsEdited);
        vm.Port = old + 1; vm.MaxMinutes = 7; vm.AllowOverride = !vm.AllowOverride; vm.WatermarkChoice = 2; vm.LogDir = "  ";
        Assert.True(vm.IsEdited);
        Do(vm.DiscardCommand);
        Assert.Equal((old, false), (vm.Port, vm.IsEdited));

        vm.Port = old + 1; vm.MaxMinutes = 7; vm.WatermarkChoice = 2; vm.LogDir = "  ";
        s.Status.InFlight = 1;
        Now(vm);
        Do(vm.ApplyCommand);
        var saved = ServerConfig.LoadOrDefault();
        Assert.Equal((old + 1, 7, ServerWatermarkMode.Client, null), (saved.Port, saved.MaxMinutes, saved.WatermarkMode, saved.LogDir));
        Assert.Single(s.Started);
        Now(vm);
        Assert.Equal($"Rendering, on port {old}", vm.StateText);

        s.Status.InFlight = 0;
        Now(vm);
        vm.MaxMinutes = 8;
        Do(vm.ApplyCommand);
        Assert.Equal([old, old + 1], s.Started);
        Assert.Equal($"Running on port {old + 1}", vm.StateText);
    });

    [Fact]
    public void The_server_is_started_with_the_saved_limits()
        => Assert.Equal("--server --port 50000 --max-minutes 7 --allow-override",
            string.Join(" ", ServerAdminViewModel.Arguments(new ServerConfig { Port = 50000, MaxMinutes = 7, AllowOverride = true })));

    [Fact]
    public void Chosen_folders_are_taken_and_a_closed_dialog_changes_nothing() => Server((_, vm) =>
    {
        vm.FolderRequested = t => Task.FromResult<string?>(t.Contains("logs") ? "D:/logs" : null);
        Do(vm.BrowseLogDirCommand); Do(vm.BrowseCertsDirCommand); Do(vm.BrowseWorkDirCommand);
        Assert.Equal(("D:/logs", "", ""), (vm.LogDir, vm.CertsDir, vm.WorkDir));
        Assert.Contains("1 of 3", vm.FoldersText);
    });

    // ── The cluster ───────────────────────────────────────────────────────

    private static void Cluster(Action<FakeCluster, ClusterViewModel> test) => Ui.Run(() =>
    {
        var f = new FakeCluster();
        var vm = new ClusterViewModel { Connect = f.Connect };
        Now(vm);
        test(f, vm);
    });

    [Fact]
    public void One_connection_brings_workers_and_jobs_and_the_states_are_told_in_words() => Cluster((f, vm) =>
    {
        Assert.Equal(["connect", "status", "jobs 50 True any"], f.Asked);
        Assert.True(vm.IsOnline);
        Assert.Equal((3, 3, 2, "5 s"), (vm.LiveWorkers, vm.TilesInFlight, vm.JobsAtWork, vm.Heartbeat));
        Assert.Equal([(DotKind.Busy, "busy, 3 tiles"), (DotKind.Good, "ready"), (DotKind.Attention, "heartbeat late, 41 s"), (DotKind.Idle, "quiesced")],
            vm.Workers.Select(w => (w.StateKind, w.StateText)));
        Assert.Equal([(DotKind.Busy, "Rendering"), (DotKind.Idle, "Queued"), (DotKind.Good, "Done"), (DotKind.Attention, "Failed: merge-failed: no space left")],
            vm.Jobs.Select(j => (j.StateKind, j.StateText)));
        Assert.Equal("–", vm.Workers[2].CpuText);
    });

    [Fact]
    public void Rows_outlive_a_refresh_and_a_worker_that_goes_says_so() => Cluster((f, vm) =>
    {
        var first = vm.Workers[0];
        vm.SelectedWorker = first;
        f.Status.Workers.Reverse();
        Now(vm);
        Assert.Same(first, vm.Workers[3]);
        f.Status.Workers.RemoveAll(w => w.WorkerId == "w1");
        Now(vm);
        Assert.Null(vm.SelectedWorker);
        Assert.Same(first, vm.OpenWorker);
        Assert.Equal("not in the cluster any more", first.StateText);
        Assert.False(vm.CanQuiesce || vm.CanResume || vm.CanKill);
        Do(vm.CloseWorkerCommand);
        Assert.False(vm.HasOpenWorker);
    });

    [Fact]
    public void Quiesce_resume_and_remove_act_on_the_open_worker() => Cluster((f, vm) =>
    {
        vm.SelectedWorker = vm.Workers[1];
        Assert.True(vm.CanQuiesce);
        Do(vm.QuiesceCommand);
        Assert.Contains("quiesce w2 True", f.Asked);
        Assert.True(vm.CanResume && !vm.CanQuiesce);
        Assert.Contains("ws-02", vm.Message);
        Do(vm.ResumeCommand);
        Assert.Contains("quiesce w2 False", f.Asked);
        vm.AsksKill = true;
        Do(vm.KillCommand);
        Assert.Contains("kill w2", f.Asked);
        Assert.Equal("ws-02 was removed.", vm.Message);
        Assert.False(vm.AsksKill);
        Assert.DoesNotContain(vm.Workers, w => w.Id == "w2");
    });

    [Fact]
    public void The_filter_and_the_limit_are_the_masters_work() => Cluster((f, vm) =>
    {
        vm.JobFilter = "Not finished"; Now(vm);
        Assert.Equal("jobs 50 False any", f.Asked[^1]);
        Assert.Equal("2 shown, 4 in all", vm.JobsText);
        vm.JobFilter = "Done"; vm.JobLimit = 9999; Now(vm);
        Assert.Equal("jobs 500 True ready", f.Asked[^1]);
        Assert.Equal("Done", Assert.Single(vm.Jobs).StateText);
        // Every state the master knows can be asked for.
        Assert.Equal(["All jobs", "Not finished", "Queued", "Planning", "Rendering", "Merging", "Done", "Failed", "Cancelled"], vm.JobFilters);
    });

    [Fact]
    public void The_tiles_of_the_open_job_are_followed_until_it_is_over() => Cluster((f, vm) =>
    {
        Assert.Equal("refreshes every 5 s", vm.RefreshText);
        vm.SelectedJob = vm.Jobs[0];
        Now(vm);
        Assert.Equal("refreshes every 2 s", vm.RefreshText);
        Assert.Equal(100, vm.Map!.Tiles.Count);
        Assert.Equal((64, 3, 33), (vm.Map.Tiles.Count(t => t.Done), vm.Map.Tiles.Count(t => !t.Done && t.Worker != null), vm.Map.Tiles.Count(t => t.Worker == null)));
        Assert.Equal(["ws-01", "ws-02"], vm.Legend.Select(l => l.Name));
        Assert.Contains("Tile 1: done by ws-01", vm.Map.Tiles.Select(t => t.Words));

        f.Jobs[0].JobState = "ready";
        Now(vm);
        int asked = f.Asked.Count(a => a.StartsWith("tiles"));
        Now(vm);
        Assert.Equal(asked, f.Asked.Count(a => a.StartsWith("tiles")));
        Assert.Equal("refreshes every 5 s", vm.RefreshText);
        Assert.NotNull(vm.Map);
    });

    [Fact]
    public void No_answer_keeps_the_last_one_and_another_master_drops_it() => Cluster((f, vm) =>
    {
        f.Fails = new IOException("gone");
        Now(vm);
        Assert.False(vm.IsOnline);
        Assert.Equal((DotKind.Attention, 4), (vm.StateKind, vm.Workers.Count));
        Assert.True(vm.HasProblem);
        f.Fails = new NoAdminCertificateException();
        vm.Host = "other";
        Assert.Empty(vm.Workers);
        Now(vm);
        Assert.Equal((DotKind.Idle, true, false), (vm.StateKind, vm.HasNoCertificate, vm.HasProblem));
        f.Fails = null;
        Now(vm);
        Assert.Equal((false, "Master other:" + vm.Port + ", 3 live workers"), (vm.HasNoCertificate, vm.StateText));
    });

    [Fact]
    public void Watching_starts_the_questions_and_pause_stops_them() => Cluster((f, vm) =>
    {
        Assert.False(vm.IsRunning);
        vm.Watch(); vm.Watch(); Ui.Pump();
        Assert.True(vm.IsRunning);
        vm.IsPaused = true;
        Assert.Equal((false, "paused"), (vm.IsRunning, vm.RefreshText));
        vm.IsPaused = false; vm.Unwatch();
        Assert.True(vm.IsRunning);
        vm.Unwatch();
        Assert.False(vm.IsRunning);
    });

    // ── The master's settings ─────────────────────────────────────────────

    [Fact]
    public void Master_settings_list_their_changes_and_send_only_those() => Cluster((f, vm) =>
    {
        var m = vm.Master;
        Assert.False(m.IsLoaded || m.CanApply);
        Do(m.LoadCommand);
        Assert.True(m.IsLoaded && !m.HasChanges && !m.CanApply);
        m.ClusterMaxJobs = 4; m.ClusterArtifactRetentionMinutes = 0; m.ClusterTileTargetPixels = 10;
        Assert.Equal(["Jobs at once: no limit → 4", "Keep results for: 60 min → always", "Tile size: the usual 512 pixels → 10 pixels"], m.Changes);
        f.Bend = c => c.ClusterTileTargetPixels = 64;
        Do(m.ApplyCommand);
        Assert.Equal("set 4,0,10,-,-,-,-", f.Asked[^1]);
        Assert.False(m.HasChanges);
        Assert.Equal(64, m.ClusterTileTargetPixels);
        Assert.Contains("Tile size is 64 pixels", m.Message);

        m.ClientCallPerMinute = 1; m.ClientCallBurst = 2; m.WorkerTileNextPerMinute = 3; m.WorkerTileNextBurst = 4;
        Do(m.ApplyCommand);
        Assert.Equal("set -,-,-,1,2,3,4", f.Asked[^1]);

        m.ClusterMaxJobs = 9;
        f.Fails = new IOException("gone");
        Do(m.ApplyCommand);
        Assert.True(m.HasProblem && m.HasChanges && m.CanApply);   // nothing typed is lost
        f.Fails = null;
        Do(m.LoadCommand);
        Assert.Equal((4, false), (m.ClusterMaxJobs, m.HasProblem));
        vm.Host = "other";
        Assert.False(m.IsLoaded);
    });

    // ── The views ─────────────────────────────────────────────────────────

    private static (Window, ControlCenterViewModel) Open(RemotePart part, double width, double height = 1500)
    {
        var (shell, _) = LibraryApplyThemeTests.Make();
        var cc = shell.EnsureControlCenter();
        cc.Cluster.Connect = new FakeCluster().Connect;
        cc.Server.Listening = _ => Task.FromResult(true);
        cc.Server.Report = _ => Task.FromResult<ConnectionCheckResult?>(new(new ServerStatusDto { UptimeSeconds = 93_000, InFlight = 2, QueueDepth = 4, LastErrorMessage = "the render took longer than 240 minutes" }, 3, ""));
        cc.RemotePart = part;
        cc.SelectedSection = ControlCenterSection.Remote;
        var w = new Window { Width = width, Height = height, Content = new ControlCenterView { DataContext = cc } };
        w.Show();
        Ui.Pump();
        return (w, cc);
    }

    private static T Named<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [Fact]
    public void Only_the_part_on_show_asks() => Ui.Run(() =>
    {
        var (w, cc) = Open(RemotePart.Connections, 1000);
        try
        {
            Assert.False(cc.Server.IsRunning || cc.Cluster.IsRunning);
            Named<SegChoice>(w, "Parts").SelectedIndex = 1;
            Ui.Pump();
            Assert.Equal(RemotePart.Server, cc.RemotePart);
            Assert.True(cc.Server.IsRunning && !cc.Cluster.IsRunning);
            cc.RemotePart = RemotePart.Cluster;
            Ui.Pump();
            Assert.True(!cc.Server.IsRunning && cc.Cluster.IsRunning);
            cc.SelectedSection = ControlCenterSection.Home;
            // The section leaves with a short fade.
            for (var end = DateTime.UtcNow.AddSeconds(10); cc.Cluster.IsRunning && DateTime.UtcNow < end; Thread.Sleep(10)) Ui.Pump();
            Assert.False(cc.Cluster.IsRunning);
        }
        finally { w.Close(); }
    });

    [Theory]
    [InlineData(RemotePart.Server, 1240)]
    [InlineData(RemotePart.Server, 420)]
    [InlineData(RemotePart.Cluster, 1240)]
    [InlineData(RemotePart.Cluster, 900)]
    [InlineData(RemotePart.Cluster, 620)]
    [InlineData(RemotePart.Cluster, 420)]
    public void Nothing_is_cut_off(RemotePart part, double width) => Ui.Run(() =>
    {
        var (w, cc) = Open(part, width);
        try
        {
            if (part == RemotePart.Server) Named<ToggleButton>(w, "FoldersButton").IsChecked = true;
            Ui.Pump();
            cc.Cluster.SelectedWorker = cc.Cluster.Workers.FirstOrDefault();
            cc.Cluster.SelectedJob = cc.Cluster.Jobs.FirstOrDefault();
            Ui.Pump();
            int seen = 0;
            foreach (var card in w.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("group") && b.IsEffectivelyVisible))
                foreach (var c in card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or Button or NumericUpDown or TextBox or ComboBox or StateBar or TileMapView))
                {
                    if (c.Bounds.Width <= 0) continue;
                    seen++;
                    double right = c.TranslatePoint(new(c.Bounds.Width, 0), card)!.Value.X;
                    Assert.True(right <= card.Bounds.Width + 1, $"{c.GetType().Name} \"{(c as TextBlock)?.Text}\" ends at {right:0} of {card.Bounds.Width:0}");
                }
            Assert.True(seen > 30, $"only {seen} controls looked at");
            // The details stand beside the table where there is room, below it otherwise.
            if (part == RemotePart.Cluster)
            {
                var (table, details) = (Named<ListTable>(w, "WorkersTable"), Named<Border>(w, "WorkerDetails"));
                Assert.Equal(width >= 1000, details.TranslatePoint(default, table)!.Value.X > 100);
            }
        }
        finally { w.Close(); }
    });

    [Theory]
    [InlineData("Remote/This computer as server", RemotePart.Server)]
    [InlineData("Remote/Cluster", RemotePart.Cluster)]
    [InlineData("Remote/Workers", RemotePart.Cluster)]
    [InlineData("Remote/Jobs", RemotePart.Cluster)]
    public void A_card_opens_by_itself_whichever_part_is_on_show(string key, RemotePart part) => Ui.Run(() =>
    {
        var (shell, _) = LibraryApplyThemeTests.Make();
        var cc = shell.EnsureControlCenter();
        cc.Cluster.Connect = new FakeCluster().Connect;
        cc.Server.Listening = _ => Task.FromResult(false);
        Assert.True(ControlCenterCards.TryParse(key, out var s, out var title));
        var view = ControlCenterCards.NewCardView(s, title);
        Assert.NotNull(view);
        view.DataContext = cc;
        var w = new Window { Width = 700, Height = 700, Content = view };
        w.Show(); Ui.Pump();
        try
        {
            Assert.Equal(RemotePart.Connections, cc.RemotePart);
            var card = Assert.Single(w.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("group") && b.IsEffectivelyVisible);
            Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("section") && t.Text == title && t.IsEffectivelyVisible);
            Assert.Equal(part == RemotePart.Server, cc.Server.IsRunning);
            Assert.Equal(part == RemotePart.Cluster, cc.Cluster.IsRunning);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void The_menus_commands_open_their_part() => Ui.Run(() =>
    {
        var (shell, _) = LibraryApplyThemeTests.Make();
        foreach (var (key, part) in new[] { ("server", RemotePart.Server), ("cluster", RemotePart.Cluster) })
        {
            shell.IsControlCenterVisible = false;
            shell.ActionOf(key)!.Command.Run();
            Ui.Pump();
            Assert.True(shell.IsControlCenterVisible);
            Assert.Equal((ControlCenterSection.Remote, part), (shell.EnsureControlCenter().SelectedSection, shell.EnsureControlCenter().RemotePart));
        }
        shell.FloatingMenu.ClientCommand.Execute().Subscribe();
        Ui.Pump();
        Assert.Equal(RemotePart.Connections, shell.EnsureControlCenter().RemotePart);
    });

    /// <summary>#2512: in the bar, which is a drag handle, and on the picture. The bar starts a window move on a
    /// press it gets to see, and then no click comes; so the press must not reach it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_click_on_the_server_in_a_status_line_opens_it(bool onPicture) => Ui.Run(() =>
    {
        var (shell, _) = LibraryApplyThemeTests.Make();
        int drags = 0;
        var bar = new Border { Background = Brushes.Black, Child = onPicture ? new StatusPill() : new StatusBarView() };
        bar.PointerPressed += (_, _) => drags++;
        var w = new Window { Width = 1000, Height = 50, Content = bar, DataContext = shell };
        w.Show(); Ui.Pump();
        try
        {
            var server = bar.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ServerButton");
            string Words() => server.GetVisualDescendants().OfType<TextBlock>().Single().Text!;
            foreach (var (up, words) in new[] { (false, "● Server: off"), (true, "● Server: running (5555)") })
            {
                shell.ShowLocalServer(up, 5555); Ui.Pump();
                Assert.True(server.IsEffectivelyVisible);
                Assert.Equal(words, Words());
                shell.IsControlCenterVisible = false;
                var at = server.TranslatePoint(new(server.Bounds.Width / 2, server.Bounds.Height / 2), w)!.Value;
                Assert.InRange(at.X + server.Bounds.Width / 2, 0, 1000);
                w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left);
                Ui.Pump();
                Assert.Equal(0, drags);
                Assert.True(shell.IsControlCenterVisible);
                Assert.Equal(RemotePart.Server, shell.EnsureControlCenter().RemotePart);
            }
        }
        finally { w.Close(); }
    });

    /// <summary>#2512: an offline render shows in both status lines, and can be cancelled there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_offline_render_can_be_cancelled_in_a_status_line(bool onPicture) => Ui.Run(() =>
    {
        var (shell, _) = LibraryApplyThemeTests.Make();
        var w = new Window { Width = 1000, Height = 50, Content = onPicture ? new StatusPill() : new StatusBarView(), DataContext = shell };
        w.Show(); Ui.Pump();
        try
        {
            var cancel = w.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RenderBusyCancel");
            Assert.False(cancel.IsEffectivelyVisible);
            int asked = 0;
            using (shell.BeginRenderBusy("Exporting", () => asked++))
            {
                Ui.Pump(); Ui.Pump();
                Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "● Exporting");
                var at = cancel.TranslatePoint(new(cancel.Bounds.Width / 2, cancel.Bounds.Height / 2), w)!.Value;
                w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left);
                Ui.Pump();
                Assert.Equal(1, asked);
            }
            Ui.Pump(); Ui.Pump();
            Assert.False(cancel.IsEffectivelyVisible);
        }
        finally { w.Close(); }
    });

    /// <summary>Every command and field of the six windows has its place in one of the two views.</summary>
    [Fact]
    public void Everything_the_six_windows_had_has_a_place()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "FracturingFogCLD.sln"))) root = Path.GetDirectoryName(root)!;
        string View(string n) => File.ReadAllText(Path.Combine(root, "UI.Avalonia", "Views", "ControlCenterSections", n));
        string server = View("RemoteServerView.axaml"), cluster = View("RemoteClusterView.axaml");
        void Has(string xaml, params string[] names) { foreach (var n in names) Assert.True(Regex.IsMatch(xaml, @"\{Binding !?(?:OpenWorker\.|OpenJob\.)?" + n + @"[,}]"), n + " has no place"); }

        // Server Admin
        Has(server, "Port", "MaxMinutes", "AllowOverride", "CertsDir", "LogDir", "WorkDir", "WatermarkChoice", "ServerCustomWatermarkName", "WatermarkNames",
            "StartCommand", "KillCommand", "RestartCommand", "ApplyCommand", "BrowseCertsDirCommand", "BrowseLogDirCommand", "BrowseWorkDirCommand",
            "StateText", "RunningFor", "InFlightText", "QueueText", "Completed", "Failed", "LongestJob", "Problem");
        // Cluster Dashboard, All Jobs, Job, Worker
        Has(cluster, "Host", "Port", "RefreshCommand", "StateText", "LiveWorkers", "Heartbeat", "MasterClock", "Workers", "Jobs", "JobFilter", "JobLimit", "JobsText",
            "Name", "Os", "Cores", "Ram", "Tiles", "Cpu", "Speed", "Id", "Mode", "Progress", "Created", "Size",
            "QuiesceCommand", "ResumeCommand", "KillCommand", "Map", "Legend", "TilesText", "Details");
        // Master Config
        Has(cluster, [.. typeof(MasterConfigViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(int)).Select(p => p.Name), "LoadCommand", "ApplyCommand", "Changes"]);
        // The lines of the details: what the windows Worker and Job showed.
        var worker = new ClusterWorkerRow(FakeCluster.Worker("w", "n"), FakeCluster.Clock, 5).Details.Select(d => d.Name).ToList();
        foreach (var n in new[] { "Worker ID", "Tiles in flight", "CPU load", "Free memory", "Last heartbeat", "Speed", "Last note", "System", "CPU", "CPU threads", "Memory", "GPUs", "Tiles at once", "Tile size it prefers", "Fractal types", "Registered", "Program build", "Protocol" })
            Assert.Contains(n, worker);
        var job = new ClusterJobRow(FakeCluster.Job("j", "ready", 100, bytes: 5)).Details.Select(d => d.Name).ToList();
        foreach (var n in new[] { "Job ID", "Kind", "Tiles", "Created", "Last change", "Result" }) Assert.Contains(n, job);
    }
}
