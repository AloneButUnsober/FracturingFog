// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2093 (help uplift H4, epic #2089) — contextual help. The Help.Topic keys in
// the views must open real pages and sections (the docs' contexts: front
// matter), F1's order must be control → section → form → fractal type →
// Help home and never end on a dead page, every form the issue names must
// carry a "?" button, and the coverage report lists what is still untagged
// (a report, not a failure).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FracturingFog.Batch;
using FracturingFog.Help;
using FracturingFog.Inspector;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class ContextHelp2093Tests
{
    private readonly ITestOutputHelper _out;

    public ContextHelp2093Tests(ITestOutputHelper output) => _out = output;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string DocsDir => Path.Combine(RepoRoot(), "Docs");
    private static string ViewsDir => Path.Combine(RepoRoot(), "UI.Avalonia", "Views");

    private static List<KeyValuePair<string, string>> RawDocs()
        => Directory.EnumerateFiles(DocsDir, "*.md", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(DocsDir, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("site/", StringComparison.OrdinalIgnoreCase))
            .Select(p => new KeyValuePair<string, string>(p, File.ReadAllText(Path.Combine(DocsDir, p))))
            .ToList();

    private static readonly Lazy<HelpContextMap> s_map = new(() => HelpContextMap.Build(HelpCorpus.Build(RawDocs())));
    private static HelpContextMap Map => s_map.Value;

    private static IEnumerable<string> ViewFiles()
        => Directory.EnumerateFiles(ViewsDir, "*.axaml", SearchOption.AllDirectories);

    private static readonly Regex TopicAttr = new(@"\b\w+:Help\.Topic=""(?<t>[^""{]+)""", RegexOptions.Compiled);

    // ── The map ──────────────────────────────────────────────────────────

    [Fact]
    public void Each_topic_key_belongs_to_one_doc()
        => Assert.Empty(Map.Conflicts);

    [Fact]
    public void Front_matter_on_any_doc_maps_keys_and_sections()
    {
        // A User guide's own front matter, with a section.
        var anim = Map.Resolve("form.animation-editor");
        Assert.NotNull(anim);
        Assert.Equal("User/Avalonia-UserGuide.md", anim!.DocId);
        Assert.Equal("the-animation-editor-2080", anim.Anchor);
        Assert.Equal("The Animation Editor (#2080)", anim.SectionTitle);

        // A whole guide.
        var relief = Map.Resolve("form.relief-3d");
        Assert.Equal("User/Relief3D-Guide.md", relief!.DocId);
        Assert.Null(relief.Anchor);

        // The control names the section: its anchor wins over the doc top.
        var shadows = Map.Resolve("form.lighting-fx#4. Shadows");
        Assert.Equal("User/Lights-Guide.md", shadows!.DocId);
        Assert.Equal("4-shadows", shadows.Anchor);

        // An anchor that isn't on the page is a miss, not the wrong place.
        Assert.Null(Map.Resolve("form.relief-3d#no-such-section"));
        Assert.Null(Map.Resolve("no.such.key"));
        Assert.Null(Map.Resolve(""));
    }

    [Fact]
    public void Front_matter_comments_are_not_fields()
    {
        var fields = HelpPages.ReadFrontMatter("---\n# a note: not a field\ncontexts: [a.b]\n---\n# Doc\n", out string body);
        Assert.Single(fields);
        Assert.Equal("[a.b]", fields["contexts"]);
        Assert.Equal("# Doc\n", body);
    }

    [Fact]
    public void Every_fractal_type_with_a_library_page_has_a_type_key()
    {
        var corpus = HelpCorpus.Build(RawDocs());
        var library = corpus.Docs.Where(d => d.Page != null && d.Page.Category.StartsWith("library/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(library);
        foreach (var doc in library)
            foreach (var t in doc.Page!.Types)
            {
                var hit = Map.Resolve("type." + t);
                Assert.True(hit != null, $"type.{t} opens nothing (page {doc.DocId})");
                Assert.Equal(doc.DocId, hit!.DocId);
            }
        Assert.Equal("Help/library/2d-escape-time/mandelbrot.md", Map.TypePage(nameof(FractalType.Mandelbrot))!.DocId);
    }

    // ── F1's order ───────────────────────────────────────────────────────

    private static HelpContextMap Synthetic()
    {
        var raw = new Dictionary<string, string>
        {
            ["Help/about.md"] = "---\nid: about\ntitle: About\ncontexts: [help.about]\n---\n# About\n",
            ["Help/library/x/mandelbrot.md"] = "---\nid: library/x/mandelbrot\ntitle: Mandelbrot\ncategory: library/x\ncontexts: [type.Mandelbrot]\ntypes: [Mandelbrot]\n---\n# Mandelbrot\n\n## Parameters\n",
            ["User/Form-Guide.md"] = "---\ncontexts: [form.demo, form.demo-shadows#shadows]\n---\n# Demo form\n\n## Lighting\n\n### Shadows\n\nSoft.\n",
        };
        return HelpContextMap.Build(HelpCorpus.Build(raw));
    }

    [Fact]
    public void F1_walks_control_then_section_then_form_then_type_then_home()
    {
        var map = Synthetic();

        // Control first.
        var r = map.ResolveChain(new[] { "form.demo#lighting", "form.demo" }, "Mandelbrot", typeSpecific: true);
        Assert.Equal(HelpResolveStep.Topic, r.Step);
        Assert.Equal(0, r.Index);
        Assert.Equal("lighting", r.Target.Anchor);

        // A control whose key is unknown falls to its section / form.
        r = map.ResolveChain(new[] { "typo.key", "form.demo-shadows", "form.demo" }, null, false);
        Assert.Equal(1, r.Index);
        Assert.Equal("shadows", r.Target.Anchor);
        Assert.Equal("Shadows", r.Target.SectionTitle);

        // A section anchor that moved falls to the form.
        r = map.ResolveChain(new[] { "form.demo#gone", "form.demo" }, null, false);
        Assert.Equal(1, r.Index);
        Assert.Null(r.Target.Anchor);

        // Nothing on the form: the active type's library page, when the form is type-specific…
        r = map.ResolveChain(Array.Empty<string>(), "Mandelbrot", typeSpecific: true);
        Assert.Equal(HelpResolveStep.FractalType, r.Step);
        Assert.Equal("Help/library/x/mandelbrot.md", r.Target.DocId);

        // …else Help home, never a dead page.
        r = map.ResolveChain(new[] { "nope" }, "Mandelbrot", typeSpecific: false);
        Assert.Equal(HelpResolveStep.Home, r.Step);
        Assert.Equal(HelpContextMap.HomeDocId, r.Target.DocId);
        r = map.ResolveChain(Array.Empty<string>(), "NoSuchType", typeSpecific: true);
        Assert.Equal(HelpResolveStep.Home, r.Step);
    }

    [Fact]
    public void Facts_block_fills_range_and_default_from_the_batch_catalog()
    {
        var spec = BatchFlagCatalog.All.First(s => s.Min.HasValue && s.Max.HasValue && s.Default != null);
        var facts = HelpFacts.Build("Shadow softness", null, null, spec.Name + " F", "Ctrl+L");
        Assert.Equal(new[] { "Control", "Range", "Batch", "Shortcut" }, facts.Select(f => f.Label));
        Assert.Contains(BatchFlagCatalog.RangeText(spec), facts[1].Value);
        Assert.Contains("default " + spec.Default, facts[1].Value);
        Assert.Equal(spec.Name + " F", facts[2].Value);

        // The control's own range / default win; unknown rows are left out.
        facts = HelpFacts.Build("Light azimuth", "0 .. 360", "135°", null, null);
        Assert.Equal(new[] { "Control", "Range" }, facts.Select(f => f.Label));
        Assert.Equal("0 .. 360 · default 135°", facts[1].Value);
        Assert.Equal("--relief", HelpFacts.FlagName("--relief=on"));
        Assert.Equal("--param", HelpFacts.FlagName("--param Key=V"));
    }

    // ── The views ────────────────────────────────────────────────────────

    // type.current stands for the active fractal's page (ContextHelpService);
    // check it with a real type.
    private static string ForCheck(string topic)
        => topic.StartsWith("type.current", StringComparison.Ordinal) ? "type.Mandelbrot" + topic["type.current".Length..] : topic;

    [Fact]
    public void Every_help_topic_in_the_views_opens_a_real_page_and_section()
    {
        var bad = new List<string>();
        int n = 0;
        foreach (var file in ViewFiles())
            foreach (Match m in TopicAttr.Matches(File.ReadAllText(file)))
            {
                n++;
                if (Map.Resolve(ForCheck(m.Groups["t"].Value)) == null)
                    bad.Add($"{Path.GetFileName(file)}: {m.Groups["t"].Value}");
            }
        Assert.True(n >= 40, $"only {n} Help.Topic attributes found");
        Assert.Empty(bad);
    }

    [Fact]
    public void Inspector_sections_open_their_guide_sections()
    {
        foreach (var (topic, map, sections) in new[]
                 {
                     (InspectorSchemas.Relief3DHelpTopic, InspectorSchemas.Relief3DSectionHelp, InspectorSchemas.Relief3D),
                     (InspectorSchemas.LightingFxHelpTopic, InspectorSchemas.LightingFxSectionHelp, InspectorSchemas.LightingFx),
                 })
        {
            Assert.NotNull(Map.Resolve(topic));
            foreach (var key in map.Keys) Assert.Contains(sections, s => s.Key == key);
            foreach (var s in sections)
            {
                var t = Map.Resolve(InspectorSchemas.SectionTopic(topic, map, s.Key));
                Assert.True(t != null, $"{topic}: section {s.Key} opens nothing");
                if (map.ContainsKey(s.Key)) Assert.NotNull(t!.Anchor);
            }
        }
        Assert.Equal("4-shadows", Map.Resolve(InspectorSchemas.SectionTopic(
            InspectorSchemas.LightingFxHelpTopic, InspectorSchemas.LightingFxSectionHelp, "shadows"))!.Anchor);
    }

    [Fact]
    public void Every_form_the_issue_names_has_a_question_mark_button()
    {
        string R(params string[] p) => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(p).ToArray()));
        foreach (var v in new[]
                 {
                     "SceneEditorView", "AnimationEditorView", "LibraryView", "PosterView", "MathPlanePanel",
                     "MathPlane3DPanel", "ControlCenterView", Path.Combine("ControlCenterSections", "CommandSectionView"),
                 })
            Assert.Contains("HelpButton", R("UI.Avalonia", "Views", v + ".axaml"));
        // Relief 3D and Lighting & FX: the inspector's section header has one.
        Assert.Contains("new HelpButton", R("UI.Avalonia", "Controls", "InspectorView.cs"));
        Assert.Contains("inspector.SetHelp(", R("UI.Avalonia", "Views", "Relief3DDialog.axaml.cs"));
        Assert.Contains("inspector.SetHelp(", R("UI.Avalonia", "Views", "LightingFxDialog.axaml.cs"));
        // The Control Center's "?" asks about the section showing.
        Assert.Contains("For=\"{Binding #SectionHost}\"", R("UI.Avalonia", "Views", "ControlCenterView.axaml"));
    }

    [Fact]
    public void F1_is_contextual_in_every_window()
    {
        string R(params string[] p) => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(p).ToArray()));
        string main = R("UI.Avalonia", "Views", "MainWindow.axaml.cs");
        // The main window's old F1 = toggle-the-Help-window case is gone; F1
        // is handled for every TopLevel by the service.
        Assert.DoesNotContain("case Key.F1:", main);
        Assert.Contains("ContextHelpService.Install()", main);
        string svc = R("UI.Avalonia", "Services", "ContextHelpService.cs");
        Assert.Contains("KeyUpEvent.AddClassHandler<TopLevel>", svc);
        Assert.Contains("ContextRequestedEvent.AddClassHandler<TopLevel>", svc);
        Assert.Contains("WhatsThisOverlay.Start", svc);
    }

    [Fact]
    public void The_help_centre_is_a_workspace_panel()
    {
        Assert.Equal(38, (int)WindowRole.HelpCentre);
        string R(params string[] p) => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(p).ToArray()));
        Assert.Contains("WindowRole.HelpCentre", R("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("WindowRole.HelpCentre", R("UI.Avalonia", "Services", "WorkspaceService.cs"));
        Assert.Contains("WindowRole.HelpCentre", R("UI.Avalonia", "Views", "MainWindow.axaml.cs"));
        Assert.Contains("IWorkspacePanelState", R("UI.Avalonia", "Views", "HelpCentreView.axaml.cs"));
    }

    // ── Coverage report (warns, never fails) ─────────────────────────────

    private static readonly string[] Inputs = { "Slider", "NumericUpDown", "CheckBox", "ComboBox", "TextBox", "ToggleSwitch", "RadioButton", "ToggleButton" };
    private static readonly string[] Sections = { "Expander", "TabItem" };

    [Fact]
    public void Coverage_report_lists_untagged_forms_sections_and_inputs()
    {
        var sb = new StringBuilder();
        int untaggedForms = 0, inputs = 0, taggedInputs = 0, sections = 0, taggedSections = 0;
        foreach (var file in ViewFiles().OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            string text = File.ReadAllText(file);
            string name = Path.GetRelativePath(ViewsDir, file).Replace('\\', '/');
            if (name == "FloatingMenuView.axaml") continue;   // retired, never edited
            var root = Regex.Match(text, @"<(?![?!])[A-Za-z][^>]*>", RegexOptions.Singleline);
            bool rootTagged = root.Success && root.Value.Contains("Help.Topic");
            if (!rootTagged) { untaggedForms++; sb.Append("form    ").Append(name).Append('\n'); }

            int CountTags(string tag, out int tagged)
            {
                tagged = 0;
                int count = 0;
                foreach (Match m in Regex.Matches(text, "<" + tag + @"\b[^>]*>", RegexOptions.Singleline))
                {
                    count++;
                    if (m.Value.Contains("Help.Topic")) tagged++;
                }
                return count;
            }
            int fileInputs = 0, fileTagged = 0;
            foreach (var t in Inputs) { fileInputs += CountTags(t, out int tg); fileTagged += tg; }
            int fileSections = 0, fileSecTagged = 0;
            foreach (var t in Sections) { fileSections += CountTags(t, out int tg); fileSecTagged += tg; }
            inputs += fileInputs; taggedInputs += fileTagged; sections += fileSections; taggedSections += fileSecTagged;
            if (fileInputs - fileTagged > 0 || fileSections - fileSecTagged > 0)
                sb.Append("inputs  ").Append(name).Append(": ").Append(fileInputs - fileTagged).Append(" of ").Append(fileInputs)
                  .Append(" inputs, ").Append(fileSections - fileSecTagged).Append(" of ").Append(fileSections)
                  .Append(" sections without their own Help.Topic (they inherit the form's)\n");
        }
        _out.WriteLine($"#2093 Help.Topic coverage: {untaggedForms} views without a form topic; " +
                       $"{inputs - taggedInputs} of {inputs} XAML inputs and {sections - taggedSections} of {sections} sections " +
                       "without their own topic (schema-built inspectors tag every row in code).");
        _out.WriteLine(sb.ToString());
        Assert.True(inputs > 0);   // the report ran; it never fails on gaps
    }
}
