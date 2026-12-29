// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Media;
using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Services
{
    /// <summary>
    /// Options controlling how a <see cref="PanelHostWindow"/> frames its panel.
    /// Carries the per-dialog window chrome (title, size, background) that used
    /// to live on each view's <c>&lt;Window&gt;</c> root before the view became
    /// a <c>UserControl</c>. Heights are the panel's: the window's own title bar comes on
    /// top (#2471). <paramref name="CompactWidth"/> is for panels with a compact layout
    /// (<see cref="PanelHostWindow.CompactPanel"/>) and gives the title bar its Compact button.
    /// </summary>
    public sealed record PanelHostOptions(
        string Title,
        double Width = double.NaN,
        double MinWidth = double.NaN,
        double Height = double.NaN,
        double MinHeight = double.NaN,
        bool SizeToContentHeight = true,
        bool CanResize = false,
        bool ShowInTaskbar = false,
        WindowStartupLocation StartupLocation = WindowStartupLocation.Manual,
        IBrush? Background = null,
        double CompactWidth = double.NaN);

    /// <summary>
    /// Generic pop-out host for a feature panel (<c>UserControl</c>). Owns the
    /// window chrome, wires the panel's <see cref="IClosableDialog"/> VM to the
    /// window's close, and attaches the shared Esc-to-close behavior — the
    /// responsibilities each view used to carry itself when it was a
    /// <c>Window</c>. Show it via <see cref="WindowService.ShowPanelDialogAsync"/>
    /// so it gets the standard placement + screen-fit treatment.
    /// </summary>
    public sealed class PanelHostWindow : Window
    {
        private IClosableDialog? _boundVm;
        private readonly PanelHostOptions _opts;
        private readonly ToolTitleBar? _bar;
        private Size? _full;   // before Compact, at 100 % UI scale

        /// <summary>#2471 — width of the compact layout, for <see cref="PanelHostOptions.CompactWidth"/>.</summary>
        public const double CompactPanel = 460;

        /// <summary>True when the panel VM requested close with success, false
        /// on cancel, null when dismissed via the window X / Esc.</summary>
        public bool? DialogResult { get; private set; }

        /// <summary>#2467 — raised just before the window hides or closes. Windows it owns go with it, so
        /// this is the moment to take back those that are to stay.</summary>
        public event EventHandler? Leaving;

        public override void Hide()
        {
            if (IsVisible) Leaving?.Invoke(this, EventArgs.Empty);
            base.Hide();
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            base.OnClosing(e);
            if (!e.Cancel) Leaving?.Invoke(this, EventArgs.Empty);
        }

        public PanelHostWindow(Control panel, PanelHostOptions opts)
        {
            if (panel == null) throw new ArgumentNullException(nameof(panel));
            if (opts == null) throw new ArgumentNullException(nameof(opts));

            _opts = opts;
            Title = opts.Title;
            ShowInTaskbar = opts.ShowInTaskbar;
            WindowStartupLocation = opts.StartupLocation;
            CanResize = opts.CanResize;
            SizeToContent = opts.SizeToContentHeight ? SizeToContent.Height : SizeToContent.Manual;
            if (!double.IsNaN(opts.Width)) Width = opts.Width;
            if (!double.IsNaN(opts.MinWidth)) MinWidth = opts.MinWidth;
            double bar = ToolTitleBar.Drawn ? ToolTitleBar.BarHeight : 0;
            if (!double.IsNaN(opts.Height)) Height = opts.Height + bar;
            if (!double.IsNaN(opts.MinHeight)) MinHeight = opts.MinHeight + bar;
            Background = opts.Background ?? new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C));

            _panel = panel;
            if (ToolTitleBar.Drawn)
            {
                ExtendClientAreaToDecorationsHint = true;
                WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None);
                _bar = new ToolTitleBar(this);
                // The bar comes second, so that the keyboard starts in the panel and reaches the bar last.
                Grid.SetRow(panel, 1);
                Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { panel, _bar } };
            }
            else Content = panel;
            EscapeCloseBehavior.Attach(this);
            // Magnetic edge-snap to screen work-area + sibling windows (incl. the
            // render MainWindow) so floating/detached panels click into alignment.
            EdgeSnapBehavior.Attach(this);

            // Global UI scale (#809 / S4 #813). Many pop-out panels — the Control
            // Center and the satellite editors especially — are shown via
            // MainWindow.Sync* → Show(this), which bypasses WindowService.Prepare,
            // so wrapping only in Prepare left them unscaled. Wrapping here in the
            // shared host covers every PanelHostWindow regardless of open path; the
            // AttachUiScale idempotency guard makes the double-cover (host ctor +
            // any later Prepare) a no-op.
            WindowService.AttachUiScale(this);
            FitBarHint(UiScaleService.Scale);
            UiScaleService.ScaleChanged += FitBarHint;
            Closed += (_, _) => UiScaleService.ScaleChanged -= FitBarHint;
            StayOnTop.Attach(this);

            // The close signal comes from an IClosableDialog. Most views expose
            // it on their VM (DataContext); some (code-behind close via Click
            // handlers) expose it on the control itself. Prefer the control,
            // fall back to the DataContext, and rebind if the DataContext is
            // assigned later.
            Bind(panel as IClosableDialog ?? panel.DataContext as IClosableDialog);
            panel.DataContextChanged += (_, _) =>
            {
                if (_boundVm == null)
                    Bind(_panel as IClosableDialog ?? _panel.DataContext as IClosableDialog);
            };
        }

        private readonly Control _panel;

        /// <summary>#2471 — the panel this window shows. <c>Content</c> also holds the title bar and the UI scale.</summary>
        public Control Panel => _panel;

        /// <summary>#2471 — height of FF's own title bar as it is now, 0 under the system's. It is part of the
        /// window's size; what is saved is the size without it, as it was before there was one.</summary>
        public double TitleBarHeight => _bar == null ? 0 : ToolTitleBar.BarHeight * UiScaleService.Scale;

        internal ToolTitleBar? TitleBar => _bar;

        private bool _pinned;

        /// <summary>#2471 — stays above other programs, whatever the render window's On Top says.</summary>
        public bool Pinned
        {
            get => _pinned;
            set
            {
                if (_pinned == value) return;
                _pinned = value;
                WindowService.RefreshOnTop();
                _bar?.Update();
            }
        }

        /// <summary>#2471 — the panel has a compact layout.</summary>
        public bool HasCompact => !double.IsNaN(_opts.CompactWidth);

        /// <summary>#2471 — narrow enough for the compact layout, by the button or by hand.</summary>
        public bool IsCompact => HasCompact && ClientSize.Width > 0
            && ClientSize.Width < DockedRenderLayout.CompactBelow * UiScaleService.Scale;

        /// <summary>#2471 — to the compact width, and back to the size from before.</summary>
        public void ToggleCompact()
        {
            if (!HasCompact) return;
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            double s = UiScaleService.Scale;
            if (IsCompact)
            {
                var full = _full ?? new Size(_opts.Width, ClientSize.Height / s);
                Width = full.Width * s;
                Height = full.Height * s;
            }
            else
            {
                _full = ClientSize / s;
                Width = _opts.CompactWidth * s;
            }
            Dispatcher.UIThread.Post(() => WindowService.EnsureOnScreen(this), DispatcherPriority.Background);
        }

        // The strip at the top that the system takes for the title bar.
        private void FitBarHint(double scale)
        {
            if (_bar != null) ExtendClientAreaTitleBarHeightHint = ToolTitleBar.BarHeight * scale;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            _bar?.Update();   // only now is it known whether this is a dialog
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == TitleProperty || change.Property == IsActiveProperty || change.Property == WindowStateProperty
                || change.Property == ClientSizeProperty || change.Property == CanResizeProperty)
                _bar?.Update();
        }

        private void Bind(IClosableDialog? closable)
        {
            if (ReferenceEquals(_boundVm, closable)) return;
            if (_boundVm != null) _boundVm.CloseRequested -= OnCloseRequested;
            _boundVm = closable;
            if (_boundVm != null) _boundVm.CloseRequested += OnCloseRequested;
        }

        private void OnCloseRequested(object? sender, bool result)
        {
            DialogResult = result;
            Close();
        }
    }
}
