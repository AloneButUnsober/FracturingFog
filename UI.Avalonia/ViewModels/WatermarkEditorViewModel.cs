// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/WatermarkEditorViewModel.cs
//
// #2497 (board 67) — the Watermark Editor: the saved watermarks, a picture with the edited one on it, and its fields.
// The store is UserWatermarkStore (Abstractions), read and written directly: every watermark in it is a plain JSON
// object. The shell supplies what needs the host: the picture, renames that reach the places which use the name, and
// the draft on the live render.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia.Media;
using FracturingFog.Batch;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One saved watermark in the list.</summary>
public sealed record WatermarkRow(string Name, string Text);

public sealed class WatermarkEditorViewModel : ViewModelBase
{
    public const string OnScreen = "Current render", OnSample = "Sample", OnSaved = "Saved picture";

    /// <summary>The largest preview picture.</summary>
    public const int PictureWidth = 960, PictureHeight = 600;

    private bool _filling;
    private string? _source;          // the saved watermark being edited; null = a new one
    private Fields _saved;
    private bool _gone;               // the entry left the library while it was being edited

    private sealed record Fields(string Name, string Text, Color TextColor, Color? Highlight, Color? Background, WatermarkPlacement Placement, WatermarkJustify Justify);

    public WatermarkEditorViewModel(string? initialWatermarkName)
    {
        UserWatermarkStore.Instance.Load();
        NewBlankCommand = ReactiveCommand.CreateFromTask(async () => { if (await MayDropAsync()) LoadNew(); });
        SaveCommand = ReactiveCommand.Create(() => { Save(null); });
        DeleteCommand = ReactiveCommand.CreateFromTask(DeleteAsync);
        RevertCommand = ReactiveCommand.Create(Revert);
        ImportCommand = ReactiveCommand.Create(() => ImportRequested?.Invoke(this, EventArgs.Empty));
        CopyCommand = ReactiveCommand.Create(() => { if (CommandText.Length > 0) CopyRequested?.Invoke(CommandText); });

        _saved = Now();
        FillNames();
        if (UserWatermarkStore.Instance.GetByName(initialWatermarkName) is { } def) Load(def); else LoadNew();
    }

    // ── the library ───────────────────────────────────────────────────────

    /// <summary>All names, for the choice in the header.</summary>
    public ObservableCollection<string> WatermarkNames { get; } = [];

    /// <summary>The saved watermarks the search leaves.</summary>
    public ObservableCollection<WatermarkRow> Rows { get; } = [];

    private string _search = "";
    public string Search { get => _search; set { this.RaiseAndSetIfChanged(ref _search, value ?? ""); FillRows(); } }

    public string ListNote => WatermarkNames.Count == 0 ? "No saved watermarks yet." : Rows.Count == 0 ? "Nothing found." : "";

    private string? _listed;

    /// <summary>The watermark being edited, null for a new one. Choosing another one asks first when there are changes.</summary>
    public string? SelectedWatermark
    {
        get => _listed;
        set { if (!_filling && !string.IsNullOrEmpty(value) && value != _source) _ = OpenAsync(value); }
    }

    public WatermarkRow? SelectedRow
    {
        get => Rows.FirstOrDefault(r => r.Name == _listed);
        set { if (value != null) SelectedWatermark = value.Name; }
    }

    /// <summary>Edit another saved watermark. False when the user keeps the changes made here, or it is gone.</summary>
    public async Task<bool> OpenAsync(string name)
    {
        if (string.Equals(name, _source, StringComparison.OrdinalIgnoreCase)) return true;
        if (!await MayDropAsync()) { ShowSelected(); return false; }
        if (UserWatermarkStore.Instance.GetByName(name) is not { } def)
        {
            ShowSelected();
            Say($"There is no watermark \"{name}\".", warning: true);
            return false;
        }
        Load(def);
        return true;
    }

    private async Task<bool> MayDropAsync()
    {
        if (ChangeCount == 0) return true;
        var ask = new ThemeMessageEventArgs("Watermark Editor", _source == null ? "Drop the new watermark? It is not saved." : $"Drop {ChangeText} to \"{_source}\"?", MessageSeverity.Question) { ExpectsConfirmation = true };
        await RaiseMessageAsync(ask);
        return ask.Confirmed;
    }

    private void FillNames()
    {
        bool filling = _filling;
        _filling = true;
        WatermarkNames.Clear();
        foreach (var n in UserWatermarkStore.Instance.EnumerateNames()) WatermarkNames.Add(n);
        _filling = filling;
        FillRows();
    }

    private void FillRows()
    {
        bool filling = _filling;
        _filling = true;
        Rows.Clear();
        foreach (var w in UserWatermarkStore.Instance.Watermarks)
            if (_search.Length == 0 || w.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase) || (w.Text ?? "").Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase))
                Rows.Add(new WatermarkRow(w.Name, string.IsNullOrWhiteSpace(w.Text) ? "(program line only)" : w.Text));
        this.RaisePropertyChanged(nameof(ListNote));
        _filling = filling;
        ListName();
    }

    private void ShowSelected() => global::Avalonia.Threading.Dispatcher.UIThread.Post(ListName);

    // Through null: a binding does not pass on a value it has passed on before.
    private void ListName()
    {
        bool filling = _filling;
        _filling = true;
        foreach (var name in new[] { null, _gone ? null : _source })
        {
            _listed = name;
            this.RaisePropertyChanged(nameof(SelectedWatermark));
            this.RaisePropertyChanged(nameof(SelectedRow));
        }
        _filling = filling;
    }

    /// <summary>The library changed elsewhere (an import, the Library window). Changes made here are kept.</summary>
    public void RefreshWatermarkNames()
    {
        bool changed = ChangeCount > 0;
        var def = UserWatermarkStore.Instance.GetByName(_source);
        _gone = _source != null && def == null;
        FillNames();
        if (def != null && !changed && Of(def) != _saved) Load(def);
        else FieldChanged();
    }

    // ── load ──────────────────────────────────────────────────────────────

    private static Fields Of(WatermarkDef d)
    {
        Color? C(RgbaDef? c) => c == null ? null : Color.FromArgb(c.A, c.R, c.G, c.B);
        var t = d.TextColor ?? new RgbDef(255, 255, 255);
        return new Fields((d.Name ?? "").Trim(), d.Text ?? "", Color.FromRgb(t.R, t.G, t.B), C(d.HighlightColor), C(d.BackgroundColor), d.Placement, d.Justify);
    }

    private void Load(WatermarkDef def)
    {
        _source = def.Name;
        Fill(Of(def));
    }

    private void LoadNew()
    {
        _source = null;
        Fill(new Fields(FreeName("My Watermark"), "", Colors.White, null, null, WatermarkPlacement.Bottom, WatermarkJustify.Right));
    }

    private void Fill(Fields f)
    {
        _filling = true;
        _gone = false;
        (_name, _text, _textColor, _placement, _justify) = (f.Name, f.Text, f.TextColor, f.Placement, f.Justify);
        (_useHighlight, _highlight) = (f.Highlight != null, f.Highlight ?? Color.FromArgb(190, 0, 0, 0));
        (_useBackground, _background) = (f.Background != null, f.Background ?? Color.FromArgb(140, 0, 0, 0));
        _saved = f;
        _status = "";
        this.RaisePropertyChanged(string.Empty);
        _filling = false;
        ListName();
        FieldChanged();
    }

    private void Revert()
    {
        if (UserWatermarkStore.Instance.GetByName(_source) is { } def) Load(def);
        else Fill(_saved);
    }

    private static string FreeName(string name)
    {
        string n = name;
        for (int i = 2; UserWatermarkStore.Instance.Exists(n); i++) n = $"{name} {i}";
        return n;
    }

    /// <summary>A name to offer in "Save as…".</summary>
    public string SuggestedCopyName => _name.Trim() is { Length: > 0 } n && !UserWatermarkStore.Instance.Exists(n) ? n : FreeName((_source ?? _name.Trim()) + " (copy)");

    // ── the fields ────────────────────────────────────────────────────────

    private string _name = "", _text = "";
    public string Name { get => _name; set { this.RaiseAndSetIfChanged(ref _name, value ?? ""); FieldChanged(); } }
    public string Text { get => _text; set { this.RaiseAndSetIfChanged(ref _text, value ?? ""); FieldChanged(); } }

    /// <summary>#1546 — the data fields the top text can hold, without their braces.</summary>
    public IReadOnlyList<string> DataFields => WatermarkFields.Names;

    /// <summary>#1546 — puts a data field into the top text at <paramref name="caret"/>;
    /// returns the caret after it.</summary>
    public int InsertField(string field, int caret)
    {
        string token = "{" + field + "}";
        int at = Math.Clamp(caret, 0, Text.Length);
        Text = Text.Insert(at, token);
        return at + token.Length;
    }

    private Color _textColor = Colors.White, _highlight = Color.FromArgb(190, 0, 0, 0), _background = Color.FromArgb(140, 0, 0, 0);
    public Color TextColor { get => _textColor; set { this.RaiseAndSetIfChanged(ref _textColor, Color.FromRgb(value.R, value.G, value.B)); FieldChanged(); } }
    public Color HighlightColor { get => _highlight; set { this.RaiseAndSetIfChanged(ref _highlight, value); FieldChanged(); } }
    public Color BackgroundColor { get => _background; set { this.RaiseAndSetIfChanged(ref _background, value); FieldChanged(); } }

    private bool _useHighlight, _useBackground;
    public bool UseHighlight { get => _useHighlight; set { this.RaiseAndSetIfChanged(ref _useHighlight, value); FieldChanged(); } }
    public bool UseBackground { get => _useBackground; set { this.RaiseAndSetIfChanged(ref _useBackground, value); FieldChanged(); } }

    private WatermarkPlacement _placement = WatermarkPlacement.Bottom;
    public WatermarkPlacement Placement
    {
        get => _placement;
        set
        {
            if (_placement == value) return;
            _placement = value;
            // The choices change with the edge: first the list, then the one that is on.
            this.RaisePropertyChanged();
            _filling = true;
            this.RaisePropertyChanged(nameof(JustifyChoices));
            this.RaisePropertyChanged(nameof(JustifyChoice));
            _filling = false;
            FieldChanged();
        }
    }

    private WatermarkJustify _justify = WatermarkJustify.Right;
    public WatermarkJustify Justify
    {
        get => _justify;
        set { this.RaiseAndSetIfChanged(ref _justify, value); this.RaisePropertyChanged(nameof(JustifyChoice)); FieldChanged(); }
    }

    private static readonly string[] Across = ["Left", "Center", "Right"], Down = ["Top", "Middle", "Bottom"];

    /// <summary>What justify does at this edge: along the left and right edges it moves the text up and down.</summary>
    public IReadOnlyList<string> JustifyChoices => _placement is WatermarkPlacement.Left or WatermarkPlacement.Right ? Down : Across;

    public string? JustifyChoice
    {
        get => JustifyChoices[(int)_justify];
        set { if (!_filling && value != null && JustifyChoices.ToList().IndexOf(value) is >= 0 and var i) Justify = (WatermarkJustify)i; }
    }

    // ── changes ───────────────────────────────────────────────────────────

    private Fields Now() => new(_name.Trim(), _text, _textColor, _useHighlight ? _highlight : null, _useBackground ? _background : null, _placement, _justify);

    public int ChangeCount
    {
        get
        {
            Fields a = Now(), b = _saved;
            return new[] { a.Name != b.Name, a.Text != b.Text, a.TextColor != b.TextColor, a.Highlight != b.Highlight, a.Background != b.Background, a.Placement != b.Placement, a.Justify != b.Justify }.Count(x => x);
        }
    }

    public string ChangeText => _gone ? "no longer in the library; Save puts it back" : ChangeCount switch { 0 => "", 1 => "1 change", var n => $"{n} changes" };

    public bool HasChanges => ChangeCount > 0;
    public bool IsSaved => _source != null && !_gone;

    /// <summary>For a batch command; empty until the watermark is in the library.</summary>
    public string CommandText => IsSaved ? $"{BatchFlags.WatermarkName} \"{_source}\"" : "";

    private string _status = "";
    public string Status { get => _status; private set => this.RaiseAndSetIfChanged(ref _status, value); }

    private bool _statusIsWarning;
    public bool StatusIsWarning { get => _statusIsWarning; private set => this.RaiseAndSetIfChanged(ref _statusIsWarning, value); }

    private void Say(string text, bool warning = false) { StatusIsWarning = warning; Status = text; }

    private void FieldChanged()
    {
        if (_filling) return;
        if (HasChanges) Say("");
        foreach (var p in new[] { nameof(ChangeText), nameof(HasChanges), nameof(IsSaved), nameof(CommandText) }) this.RaisePropertyChanged(p);
        PreviewChanged();
        if (LivePreview) PushPreview();
    }

    // ── the picture ───────────────────────────────────────────────────────

    /// <summary>Draws a watermark on a picture: opaque BGRA, or null when there is no frame.</summary>
    public delegate uint[]? PreviewSource(WatermarkDef def, WatermarkPreview on, int maxWidth, int maxHeight, out int width, out int height);

    private PreviewSource? _drawPreview;
    public PreviewSource? DrawPreview { get => _drawPreview; set { _drawPreview = value; PreviewChanged(); } }

    public IReadOnlyList<string> PreviewChoices { get; } = [OnScreen, OnSample, OnSaved];

    private string _previewOn = OnScreen;
    public string PreviewOn
    {
        get => _previewOn;
        set { if (value == null || _previewOn == value) return; _previewOn = value; this.RaisePropertyChanged(); PreviewChanged(); }
    }

    private IImage? _picture;
    public IImage? Picture { get => _picture; private set => this.RaiseAndSetIfChanged(ref _picture, value); }

    private string _pictureNote = "";
    public string PictureNote { get => _pictureNote; private set => this.RaiseAndSetIfChanged(ref _pictureNote, value); }

    private bool _drawing, _again;

    /// <summary>A number that changes with the live frame.</summary>
    public Func<long>? FrameStamp { get; set; }

    private long _frame;

    /// <summary>Draws again when the live frame is another one (the view calls it while it is on the screen).</summary>
    public void WatchFrame()
    {
        if (FrameStamp?.Invoke() is not { } now || now == _frame) return;
        _frame = now;
        if (_previewOn != OnSample) PreviewChanged();
    }

    // One picture at a time; what changed meanwhile is drawn after it.
    private async void PreviewChanged()
    {
        if (_drawPreview == null || _filling) return;
        if (_drawing) { _again = true; return; }
        _drawing = true;
        try
        {
            do
            {
                _again = false;
                var (draw, def) = (_drawPreview, BuildDef());
                var on = _previewOn switch { OnSample => WatermarkPreview.Sample, OnSaved => WatermarkPreview.Saved, _ => WatermarkPreview.Screen };
                var (px, w, h, sample) = await Task.Run(() =>
                {
                    var p = draw(def, on, PictureWidth, PictureHeight, out int pw, out int ph);
                    if (p != null || on == WatermarkPreview.Sample) return (p, pw, ph, false);
                    p = draw(def, WatermarkPreview.Sample, PictureWidth, PictureHeight, out pw, out ph);
                    return (p, pw, ph, true);
                });
                if (_again) continue;
                Picture = px == null ? null : FractalParamsViewModel.ToBitmap(px, w, h);
                PictureNote = px == null ? "No picture." : sample ? "Nothing is drawn yet, so this is the sample."
                    : on switch
                    {
                        WatermarkPreview.Sample => "From dark to light, to see whether it can be read.",
                        WatermarkPreview.Saved => "As it lies on a saved picture of 3840 x 2160. It grows with the picture.",
                        _ => "As it is on the screen, at the size of the render window.",
                    };
            }
            while (_again);
        }
        catch (Exception ex) { Picture = null; PictureNote = "No picture: " + ex.Message; }
        finally { _drawing = false; }
    }

    // ── the live render ───────────────────────────────────────────────────

    private bool _livePreview = true;

    /// <summary>Also show the edited watermark on the live render.</summary>
    public bool LivePreview
    {
        get => _livePreview;
        set
        {
            if (_livePreview == value) return;
            this.RaiseAndSetIfChanged(ref _livePreview, value);
            // Off drops the draft, so the last edit is not left on the render.
            if (value) PushPreview();
            else PreviewCancelled?.Invoke(this, EventArgs.Empty);
        }
    }

    private void PushPreview() => PreviewRequested?.Invoke(this, BuildDef());

    public WatermarkDef BuildDef()
    {
        static RgbaDef? C(bool on, Color c) => on ? new RgbaDef(c.R, c.G, c.B, c.A) : null;
        return new WatermarkDef
        {
            Name = _name.Trim() is { Length: > 0 } n ? n : "Unnamed",
            Text = _text,
            TextColor = new RgbDef(_textColor.R, _textColor.G, _textColor.B),
            HighlightColor = C(_useHighlight, _highlight),
            BackgroundColor = C(_useBackground, _background),
            Placement = _placement,
            Justify = _justify,
        };
    }

    // ── save and delete ───────────────────────────────────────────────────

    /// <summary>Renames a saved watermark and what uses its name (the shell sets it).</summary>
    public Func<string, string, bool>? RenameSaved { get; set; }

    /// <summary>Saves the watermark; another name renames it. With <paramref name="copyName"/> a copy is written and
    /// edited from then on, and the saved one stays as it is. False with a <see cref="Status"/> when it cannot be.</summary>
    public bool Save(string? copyName)
    {
        string name = (copyName ?? _name).Trim();
        if (name.Length == 0) { Say("Give it a name first.", warning: true); return false; }
        bool copy = copyName != null || !IsSaved;
        if (UserWatermarkStore.Instance.Exists(name) && (copy || !string.Equals(name, _source, StringComparison.OrdinalIgnoreCase)))
        {
            Say($"There is already a watermark named \"{name}\".", warning: true);
            return false;
        }
        string? from = copy ? null : _source;
        if (from != null && from != name && !(RenameSaved?.Invoke(from, name) ?? Rename(from, name)))
        {
            Say($"\"{from}\" could not be renamed.", warning: true);
            return false;
        }
        var def = BuildDef();
        def.Name = name;
        UserWatermarkStore.Instance.SaveWatermark(def);
        _source = name;
        FillNames();
        Fill(Of(def));
        Say(copyName != null ? $"Saved the copy \"{name}\"" : from != null && from != name ? $"Saved and renamed to \"{name}\"" : $"Saved \"{name}\"");
        WatermarkSavedToLibrary?.Invoke(this, name);
        return true;
    }

    private static bool Rename(string from, string to)
    {
        if (UserWatermarkStore.Instance.GetByName(from) is not { } w) return false;
        w.Name = to;
        return true;
    }

    private async Task DeleteAsync()
    {
        if (!IsSaved || _source is not { } name) { Say("It is not saved, so there is nothing to delete.", warning: true); return; }
        var ask = new ThemeMessageEventArgs("Delete Watermark", $"Delete \"{name}\" from the library?", MessageSeverity.Question) { ExpectsConfirmation = true };
        await RaiseMessageAsync(ask);
        if (!ask.Confirmed) return;
        UserWatermarkStore.Instance.Remove(name);
        _source = null;
        FillNames();
        LoadNew();
        Say($"Deleted \"{name}\"");
        WatermarkDeletedFromLibrary?.Invoke(this, name);
    }

    // ── commands and events ───────────────────────────────────────────────

    public ReactiveCommand<Unit, Unit> NewBlankCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyCommand { get; }

    /// <summary>The edited watermark, for the live render.</summary>
    public event EventHandler<WatermarkDef>? PreviewRequested;

    /// <summary>The live render goes back to its own watermark.</summary>
    public event EventHandler? PreviewCancelled;

    /// <summary>After a save: the lists of watermarks elsewhere follow.</summary>
    public event EventHandler<string>? WatermarkSavedToLibrary;

    public event EventHandler<string>? WatermarkDeletedFromLibrary;

    /// <summary>Import from a JSON file (one watermark, or a list). The shell uses the importer of the Library and calls
    /// <see cref="RefreshWatermarkNames"/>.</summary>
    public event EventHandler? ImportRequested;

    public event Action<string>? CopyRequested;
    public event EventHandler<ThemeMessageEventArgs>? MessageRequested;

    private Task RaiseMessageAsync(ThemeMessageEventArgs args)
    {
        var handler = MessageRequested;
        handler?.Invoke(this, args);
        if (handler == null) args.Completion.TrySetResult(true);
        return args.Completion.Task;
    }
}
