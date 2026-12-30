// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading.Tasks;

using Avalonia.Media;

using FracturingFog.ColorGen.Parser;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A ColorGen theme as it is in the editor. <paramref name="OutOfBoundsArgb"/> is "AARRGGBB", or "" for none (#615).</summary>
public sealed record ColorGenTheme(string Name, string Category, string Description, string Source, string TrapShape, string OutOfBoundsArgb)
{
    /// <summary>Gives the same colours; the name and where it is filed may differ.</summary>
    public bool ColoursAs(ColorGenTheme? o) => o != null && (Source, TrapShape, OutOfBoundsArgb) == (o.Source, o.TrapShape, o.OutOfBoundsArgb);
}

/// <summary>#2498 — the ColorGen Editor: a theme written in the ColorGen language, the colours it gives, and the saved ones.
/// The host has the palette list and the renderer, and wires <see cref="LoadTheme"/> and what is beside it.</summary>
public sealed class ColorGenEditorViewModel : ViewModelBase
{
    private const string NewName = "My Theme";

    private const string DefaultSource =
        "// A colour for every pixel: named values, then one return.\n" +
        "// Ctrl+Space lists the inputs and functions; so does the Language tab below.\n" +
        "let h = smooth * 0.03;\n" +
        "let s = 0.85;\n" +
        "let v = isInSet > 0.5 ? 0.3 : 1.0;\n" +
        "return hsv(h, s, v);\n";

    private readonly System.Reactive.Disposables.SerialDisposable _debounce = new();
    private bool _filling;
    private ColorGenTheme _saved;
    private ColorGenTheme? _applied;
    private string? _entry;    // the saved theme that is edited
    private string? _listed;   // what the list shows as chosen

    public ColorGenEditorViewModel()
    {
        UserColorGenStore.Instance.Load();
        _saved = NewTheme();
        FillNames();
        Fill(_saved);

        SaveCommand = ReactiveCommand.Create(() => { Save(null); });
        RevertCommand = ReactiveCommand.Create(Revert, this.WhenAnyValue(x => x.IsDirty));
        ApplyCommand = ReactiveCommand.Create(Commit);
        ApplyFixCommand = ReactiveCommand.Create(ApplyFix);
        NewCommand = ReactiveCommand.CreateFromTask(NewAsync);
        DeleteCommand = ReactiveCommand.CreateFromTask(DeleteAsync, this.WhenAnyValue(x => x.SelectedSavedName).Select(n => !string.IsNullOrEmpty(n)));
        GenerateCommand = ReactiveCommand.Create(Generate);
        OpenHelpCommand = ReactiveCommand.Create(() => HelpRequested?.Invoke("User/ColorGen-UserGuide.md", null, "ColorGen Editor — Help"));
        Check();
    }

    // ── What the host gives ──

    /// <summary>Puts the theme in the palette list and on the render. The second argument is the name it had there before, when
    /// that one has to go. Gives back why it did not work, or null.</summary>
    public Func<ColorGenTheme, string?, string?>? LoadTheme { get; set; }

    /// <summary>Writes the theme as a C# class: the file, or why not.</summary>
    public Func<ColorGenTheme, (string? File, string? Error)>? WriteClass { get; set; }

    /// <summary>Colours (0xAARRGGBB) of a theme that compiles, for the strip.</summary>
    public Func<ColorGenTheme, uint[]?>? SampleTheme
    {
        get => _sampleTheme;
        set { _sampleTheme = value; Check(); }
    }
    private Func<ColorGenTheme, uint[]?>? _sampleTheme;

    /// <summary>Is there a theme with this name that is not a ColorGen one?</summary>
    public Func<string, bool>? OtherThemeHas { get; set; }

    /// <summary>The categories of the other themes.</summary>
    public IReadOnlyList<string> KnownCategories
    {
        set { _known = value; FillCategories(); }
    }
    private IReadOnlyList<string> _known = [];

    /// <summary>The saved theme has another name now: (old, new).</summary>
    public event Action<string, string>? Renamed;

    /// <summary>Host asks yes or no: the question.</summary>
    public event Func<string, Task<bool>>? ConfirmRequested;

    /// <summary>Args: (docId, anchor, title).</summary>
    public event Action<string, string?, string>? HelpRequested;

    // ── The theme ──

    private string _source = "", _name = "", _category = "", _description = "";
    private OrbitTrapShapeDef _trapShape;
    private bool _useOutOfBounds;
    private Color _outOfBoundsColor = Colors.Black;

    public string Source { get => _source; set { if (_source != value) { this.RaiseAndSetIfChanged(ref _source, value); ColoursEdited(); } } }

    public string ThemeName
    {
        get => _name;
        set { if (_name != value) { this.RaiseAndSetIfChanged(ref _name, value ?? ""); this.RaisePropertyChanged(nameof(NameNote)); Edited(); } }
    }

    /// <summary>A name of the list, or a new one.</summary>
    public string Category { get => _category; set { if (value != null && _category != value) { this.RaiseAndSetIfChanged(ref _category, value); Edited(); } } }

    public string Description { get => _description; set { if (_description != value) { this.RaiseAndSetIfChanged(ref _description, value ?? ""); Edited(); } } }

    public ObservableCollection<string> Categories { get; } = new();

    /// <summary>#611 — the shapes of the Color Theme Editor, in the order of the enum.</summary>
    public IReadOnlyList<string> TrapShapeChoices { get; } = Enum.GetNames<OrbitTrapShapeDef>();

    /// <summary>The shape that the input <c>trap</c> is measured to.</summary>
    public OrbitTrapShapeDef TrapShape { get => _trapShape; set => TrapShapeIndex = (int)value; }

    public int TrapShapeIndex
    {
        get => (int)_trapShape;
        set
        {
            // A combo box that loses its items writes -1 back.
            if (value < 0 || value >= TrapShapeChoices.Count || (int)_trapShape == value) return;
            _trapShape = (OrbitTrapShapeDef)value;
            this.RaisePropertyChanged(nameof(TrapShapeIndex));
            ColoursEdited();
        }
    }

    /// <summary>#615 — a colour of its own beyond the escape radius.</summary>
    public bool UseOutOfBounds { get => _useOutOfBounds; set { if (_useOutOfBounds != value) { this.RaiseAndSetIfChanged(ref _useOutOfBounds, value); ColoursEdited(); } } }

    public Color OutOfBoundsColor { get => _outOfBoundsColor; set { if (_outOfBoundsColor != value) { this.RaiseAndSetIfChanged(ref _outOfBoundsColor, value); ColoursEdited(); } } }

    public ColorGenTheme Current => new(_name.Trim(), _category.Trim() is { Length: > 0 } c ? c : "User", _description, _source, _trapShape.ToString(),
        _useOutOfBounds ? _outOfBoundsColor.ToUInt32().ToString("X8", CultureInfo.InvariantCulture) : "");

    private static ColorGenTheme NewTheme()
    {
        string name = NewName;
        for (int k = 2; UserColorGenStore.Instance.GetByName(name) != null; k++) name = $"{NewName} {k}";
        return new(name, "User", "", DefaultSource, nameof(OrbitTrapShapeDef.Point), "");
    }

    private static ColorGenTheme Of(UserColorGenEntry e) => new(e.Name, string.IsNullOrWhiteSpace(e.Category) ? "User" : e.Category, e.Description ?? "", e.Source ?? "",
        Enum.TryParse<OrbitTrapShapeDef>(e.TrapShape, true, out var s) && Enum.IsDefined(s) ? s.ToString() : nameof(OrbitTrapShapeDef.Point), Argb(e.OutOfBoundsColorArgb)?.ToString("X8", CultureInfo.InvariantCulture) ?? "");

    private static uint? Argb(string? hex) => uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? v : null;

    private void Fill(ColorGenTheme t)
    {
        _filling = true;
        _saved = t;
        (Source, ThemeName, Category, Description) = (t.Source, t.Name, t.Category, t.Description);
        TrapShape = Enum.Parse<OrbitTrapShapeDef>(t.TrapShape);
        UseOutOfBounds = t.OutOfBoundsArgb.Length > 0;
        OutOfBoundsColor = Argb(t.OutOfBoundsArgb) is { } v ? Color.FromUInt32(v) : Colors.Black;
        _filling = false;
        Edited();
    }

    private bool _isDirty;
    public bool IsDirty { get => _isDirty; private set => this.RaiseAndSetIfChanged(ref _isDirty, value); }

    private void Edited()
    {
        if (_filling) return;
        IsDirty = Current != _saved;
        this.RaisePropertyChanged(nameof(Banner));
    }

    private void ColoursEdited()
    {
        if (_filling) return;
        Edited();
        _debounce.Disposable = Observable.Timer(TimeSpan.FromMilliseconds(500)).ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => { if (_autoApply) Commit(); else Check(); });
    }

    // ── Compile and apply ──

    private bool _autoApply = true;
    /// <summary>On (the default): an edit goes to the render when typing stops. Off: it is only checked, until Apply.</summary>
    public bool AutoApply
    {
        get => _autoApply;
        set
        {
            if (_autoApply == value) return;
            this.RaiseAndSetIfChanged(ref _autoApply, value);
            if (value && _applied != null && !Current.ColoursAs(_applied)) Commit();
            this.RaisePropertyChanged(nameof(Banner));
        }
    }

    public ObservableCollection<CodeProblem> Problems { get; } = new();

    /// <summary>A line above the text: it is not the one on the render.</summary>
    public string Banner => Current.ColoursAs(_applied) ? ""
        : Problems.Count > 0 ? _applied == null ? "" : "⚠ The render keeps the last theme that worked."
        : _applied == null ? "Not on the render yet: Apply (Ctrl+Enter)" + (_autoApply ? ", or edit it." : ".")
        : _autoApply ? "" : "Edited: Apply (Ctrl+Enter) to put it on the render.";

    /// <summary>The strip and the lines about it are of the last text that compiled.</summary>
    public uint[]? Strip { get; private set; }
    public string StripNote { get; private set; } = "";
    public string TrapNote { get; private set; } = "";
    /// <summary>#523 — what the toolbar's Warp does with this theme.</summary>
    public string WarpNote { get; private set; } = "";

    /// <summary>Is a theme by this name found first where only the name counts?</summary>
    public string NameNote => _name.Trim() is { Length: > 0 } n && OtherThemeHas?.Invoke(n) == true
        ? "Another theme has this name already. Batch and saved regions use that one: pick a new name." : "";

    private bool Check()
    {
        Problems.Clear();
        try
        {
            if (string.IsNullOrWhiteSpace(_source)) throw new FormatException("There is no text.");
            var program = ColorGenParser.Parse(_source);
            var reads = InputsOf(program);
            StripNote = new[] { CgInputs.OrbitScalars, CgInputs.WaveScalars, CgInputs.BilliardScalars, CgInputs.OutcomeScalars }.Any(reads.Overlaps)
                ? "Reads the orbit or an outcome, which are 0 here: the render shows the real colours." : "";
            TrapNote = reads.Contains("trap") ? "" : "The source does not read trap, so the shape changes nothing yet.";
            WarpNote = reads.Contains("warp") ? "Warp: the source reads warp, so it moves its own colours." : "Warp turns the hue of this theme.";
            Strip = _sampleTheme?.Invoke(Current);
            this.RaisePropertyChanged(nameof(StripNote));
            this.RaisePropertyChanged(nameof(WarpNote));
            this.RaisePropertyChanged(nameof(TrapNote));
            this.RaisePropertyChanged(nameof(Strip));
            Say("✓ Compiled");
        }
        catch (Exception ex) when (ex is ColorGenParseException or FormatException)
        {
            Problems.Add(ProblemOf(_source, ex.Message));
            Say(Problems[0].Message, warning: true);
        }
        this.RaisePropertyChanged(nameof(Banner));
        return Problems.Count == 0;
    }

    /// <summary>The parser's message with its place in the text, and the name that was meant.</summary>
    internal static CodeProblem ProblemOf(string source, string message)
    {
        int list = message.IndexOf(" Inputs: ", StringComparison.Ordinal);
        if (list > 0) message = message[..list];
        EquationErrorSpan.TryLocate(source, message, out int start, out int length);
        if (message.StartsWith("Unknown ", StringComparison.Ordinal) && length > 0 && start + length <= source.Length)
        {
            var names = message.StartsWith("Unknown function", StringComparison.Ordinal) ? CgFunctions.Table.Keys.ToList()
                : CgInputs.Scalars.Concat(CgInputs.Constants.Keys).Concat(Locals(source)).ToList();
            message += EquationSyntax.DidYouMean(source.Substring(start, length), names);
        }
        return CodeProblem.At(source, start, length, message, EquationErrorSpan.DidYouMean(message));
    }

    private static IEnumerable<string> Locals(string source)
    {
        var tokens = ColorGenLexer.Tokenize(source);
        for (int i = 1; i < tokens.Count; i++)
            if (tokens[i - 1].Kind == CgTokenKind.Let && tokens[i].Kind == CgTokenKind.Ident) yield return tokens[i].Lexeme;
    }

    private static HashSet<string> InputsOf(CgProgram program)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in program.Statements) Walk(s is CgLet l ? l.Value : ((CgReturn)s).Value);
        return found;

        void Walk(CgNode n)
        {
            switch (n)
            {
                case CgVar v: if (v.IsBuiltIn) found.Add(v.Name); break;
                case CgChannel ch: Walk(ch.Target); break;
                case CgUnary u: Walk(u.Operand); break;
                case CgBinary b: Walk(b.Lhs); Walk(b.Rhs); break;
                case CgTernary t: Walk(t.Cond); Walk(t.IfTrue); Walk(t.IfFalse); break;
                case CgCall c: foreach (var a in c.Args) Walk(a); break;
            }
        }
    }

    // A text with a problem does not go to the render, which keeps the theme it has.
    private void Commit()
    {
        _debounce.Disposable = null;
        if (!Check()) return;
        var t = Current;
        if (t.Name.Length == 0) { Say("Give it a name first.", warning: true); return; }
        // Under another name before, and not saved under it: the list does not keep both.
        string? before = _applied is { } a && a.Name != t.Name && UserColorGenStore.Instance.GetByName(a.Name) == null ? a.Name : null;
        if (LoadTheme?.Invoke(t, before) is { } error) { Say(error, warning: true); return; }
        _applied = t;
        this.RaisePropertyChanged(nameof(Banner));
        Say($"✓ \"{t.Name}\" is on the render");
    }

    private void ApplyFix()
    {
        if (Problems.Count == 0 || Problems[0] is not { Suggestion: { } fix } p || p.Start + p.Length > _source.Length) return;
        Source = _source[..p.Start] + fix + _source[(p.Start + p.Length)..];
        Check();
    }

    private void Generate()
    {
        if (!Check()) return;
        var t = Current;
        if (t.Name.Length == 0) { Say("Give it a name first.", warning: true); return; }
        if (WriteClass?.Invoke(t) is not { } result) return;
        if (result.File == null) Say(result.Error ?? "Nothing was written.", warning: true);
        else Say($"✓ Written: {result.File}. Build the application to have it in there." + (t.OutOfBoundsArgb.Length > 0 ? " The class has no out-of-bounds colour." : ""));
    }

    // ── The saved ones ──

    public ObservableCollection<string> SavedNames { get; } = new();

    /// <summary>The saved theme that is edited. Setting it opens another one.</summary>
    public string? SelectedSavedName
    {
        get => _listed;
        set { if (!_filling && !string.IsNullOrEmpty(value) && value != _entry) _ = OpenAsync(value); }
    }

    /// <summary>False when the user keeps the changes made here.</summary>
    public async Task<bool> OpenAsync(string name)
    {
        if (!await MayDropAsync() || UserColorGenStore.Instance.GetByName(name) is not { } e) { ShowSelected(); return false; }
        _entry = e.Name;
        Fill(Of(e));
        ListName();
        if (_autoApply) Commit(); else Check();
        return true;
    }

    private async Task NewAsync()
    {
        if (!await MayDropAsync()) return;
        _entry = null;
        Fill(NewTheme());
        ListName();
        Check();
    }

    private async Task<bool> MayDropAsync()
        => !IsDirty || ConfirmRequested is { } ask && await ask(_entry == null ? "Drop the new theme? It is not saved." : $"Drop the changes to \"{_entry}\"?");

    private void Revert()
    {
        Fill(_saved);
        if (_autoApply && _applied != null) Commit(); else Check();
    }

    /// <summary>Saves the theme; another name renames it. With <paramref name="copyName"/> a copy is written and edited from
    /// then on. Gives back why it did not, or null.</summary>
    public string? Save(string? copyName)
    {
        var store = UserColorGenStore.Instance;
        var t = Current with { Name = (copyName ?? _name).Trim() };
        string? from = copyName == null ? _entry : null;
        if (t.Name.Length == 0) return Refuse("Give it a name first.");
        if (store.GetByName(t.Name) is { } other && !string.Equals(other.Name, from, StringComparison.OrdinalIgnoreCase))
            return Refuse($"There is already a theme named \"{other.Name}\".");
        bool shown = Current.ColoursAs(_applied);
        if (from != null && store.Rename(from, t.Name) && from != t.Name) Renamed?.Invoke(from, t.Name);
        store.SaveEntry(t.Name, t.Source, t.Description, t.TrapShape, t.OutOfBoundsArgb, t.Category);
        _entry = t.Name;
        FillNames();
        Fill(t);
        FillCategories();
        ListName();
        if (shown && _applied != t) Commit();   // the list has the new name and category too
        Say(from != null && from != t.Name ? $"✓ Saved and renamed to \"{t.Name}\"" : copyName != null ? $"✓ Saved the copy \"{t.Name}\"" : $"✓ Saved \"{t.Name}\"");
        return null;

        string Refuse(string why) { Say(why, warning: true); return why; }
    }

    private async Task DeleteAsync()
    {
        if (_entry is not { } name || ConfirmRequested is not { } ask || !await ask($"Delete the saved theme \"{name}\"?")) return;
        UserColorGenStore.Instance.Remove(name);
        _entry = null;
        FillNames();
        ListName();
        Say($"Deleted \"{name}\". Save writes it again.");
    }

    private void FillNames()
    {
        bool filling = _filling;
        _filling = true;
        SavedNames.Clear();
        foreach (var e in UserColorGenStore.Instance.Entries) SavedNames.Add(e.Name);
        _filling = filling;
    }

    private void FillCategories()
    {
        var all = _known.Concat(UserColorGenStore.Instance.Entries.Select(e => e.Category)).Append("User").Append(_category)
            .Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (all.SequenceEqual(Categories)) return;
        string now = _category;
        Categories.Clear();
        foreach (var c in all) Categories.Add(c);
        _category = now;   // the box may have written back an empty one
        this.RaisePropertyChanged(nameof(Category));
    }

    private void ShowSelected() => global::Avalonia.Threading.Dispatcher.UIThread.Post(ListName);

    // Through null: a binding does not pass on a value it has passed on before.
    private void ListName()
    {
        bool filling = _filling;
        _filling = true;
        foreach (var name in new[] { null, _entry })
        {
            _listed = name;
            this.RaisePropertyChanged(nameof(SelectedSavedName));
        }
        _filling = filling;
    }

    // ── Status and commands ──

    private string _statusText = "";
    public string StatusText { get => _statusText; private set => this.RaiseAndSetIfChanged(ref _statusText, value); }

    private bool _statusIsError;
    public bool StatusIsError { get => _statusIsError; private set => this.RaiseAndSetIfChanged(ref _statusIsError, value); }

    private void Say(string text, bool warning = false) => (StatusIsError, StatusText) = (warning, text);

    /// <summary>Over the saved theme that is edited, or as a new one.</summary>
    public ReactiveCommand<Unit, Unit> SaveCommand { get; }
    public ReactiveCommand<Unit, Unit> RevertCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyFixCommand { get; }
    public ReactiveCommand<Unit, Unit> NewCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }
    /// <summary>"Generate via ColorGen".</summary>
    public ReactiveCommand<Unit, Unit> GenerateCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenHelpCommand { get; }
}
