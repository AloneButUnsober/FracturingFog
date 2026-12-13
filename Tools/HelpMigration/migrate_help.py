#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
# SPDX-FileCopyrightText: 2026 Bradley Brown
"""
One-shot migration of Abstractions/Help/HelpTextBundle.cs (68 help constants
plus EquationGrammarText) to Markdown pages under Docs/Help/ (#2091, help
uplift epic #2089).

It ran ONCE, against the HelpTextBundle.cs at main e32dc7e2. It is kept for
the record (how the pages and the preservation ledger were made), not to be
re-run: the pages are now the source and are edited by hand. Re-running it
would overwrite those edits.

Input: a folder of <ConstantName>.txt files holding the constants' exact
runtime values (dump_legacy.cs beside this script wrote them via reflection).

Output:
  Docs/Help/<page>.md   one page per constant, same words. `=== X ===`
                        becomes `## X`, a column-0 `--- X ---` becomes
                        `### X`, bullet paragraphs become Markdown lists and
                        everything the help viewer could misread (aligned
                        columns, indented blocks, formulas with `*`, `_`, `$`,
                        backticks, brackets, `<`) is kept verbatim in a
                        ```text block.
  Docs/Help/_ledger.json  the preservation ledger: one row per legacy
                        constant section → its page#anchor, with the hashes of
                        the section's normalised paragraphs. HelpPreservation
                        (Abstractions/Help) holds the C# twin of normalise();
                        Server.Tests/HelpPreservation2091Tests checks every row.

Usage: python Tools/HelpMigration/migrate_help.py <legacy-dir>
"""

import hashlib
import json
import os
import re
import sys
import unicodedata

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
HELP = os.path.join(ROOT, "Docs", "Help")
BIB = "Resources-Bibliography.md"

# ---------------------------------------------------------------- page table
# constant -> (page id, title, category, types, contexts, related, sources)
# `related` paths are relative to Docs/; `sources` are bibliography anchors.
FAMILY_SOURCES = ["fractal-geometry-and-complex-dynamics", "specific-fractal-families"]
SCATTER = ["frontier--theoretical-fractal-rd"]
UNIVERSE = ["universe-zoom--orbital-dynamics"]
SLIT = ["double-slit-fractals"]
DEEP = ["deep-zoom-perturbation-approximation-extended-precision"]


def lib(group, slug):
    return f"library/{group}/{slug}"


PAGES = {
    # ---- about / history / hardware
    "AboutText": ("about", "About Fracturing Fog", "about", [], ["help.about"], ["User/Avalonia-UserGuide.md"], DEEP),
    "BioText": ("history/benoit-mandelbrot", "Benoit B. Mandelbrot", "history", [], ["help.bio"], [], FAMILY_SOURCES),
    # ---- using the app
    "FeaturesText": ("guide/navigation-and-features", "Navigation and features", "guide/using", [], ["help.features", "view.navigation"],
                     ["User/Avalonia-UserGuide.md", "User/Keyboard-Shortcuts.md"], []),
    "ToolbarText": ("guide/toolbar", "Toolbar", "guide/using", [], ["toolbar"], ["User/Avalonia-UserGuide.md"], []),
    "RegionsText": ("guide/regions", "Regions", "guide/using", [], ["form.regions"], ["User/Regions-Guide.md"], []),
    "SlideshowText": ("guide/slideshow-and-video", "Slideshow and Video Zoom", "guide/capture", [], ["form.slideshow", "form.video-zoom"],
                      ["User/Slideshow-AudioReactive-Guide.md", "User/Capture-Guide.md"], []),
    "PosterText": ("guide/poster", "Poster", "guide/capture", [], ["form.poster"], ["User/Capture-Guide.md"], []),
    "EditorText": ("guide/theme-editor", "Theme Editor", "guide/colour", [], ["form.theme-editor"], ["User/ColorThemeEditor-Guide.md"], []),
    "AudioText": ("guide/fractured-waves", "Fractured Waves (reactive audio)", "guide/audio", [], ["form.fractured-waves"],
                  ["User/Slideshow-AudioReactive-Guide.md", "User/Fractured-Audio-Cookbook.md"], []),
    "BatchText": ("guide/batch-cli", "Batch / CLI", "guide/batch", [], ["form.command", "batch"], [], []),
    "ClientServerText": ("guide/client-server", "Client / Server walkthrough", "guide/client-server", [], ["form.client"],
                         ["User/ClientServer-UserGuide.md", "User/Distributed-UserGuide.md"], []),
    "ServerAdminText": ("guide/server-admin", "Server Admin", "guide/client-server", [], ["form.server-admin"], ["User/ServerAdmin-Guide.md"], []),
    # ---- authoring
    "CalcGenText": ("authoring/calcgen", "CalcGen", "authoring", ["UserEquation"], ["form.calcgen"], ["User/CalcGen-UserGuide.md"], []),
    "ColorGenText": ("authoring/colorgen", "ColorGen", "authoring", [], ["form.colorgen"], ["User/ColorGen-UserGuide.md"], []),
    "EquationGrammarText": ("reference/equation-grammar", "Equation language", "reference", ["UserEquation", "Sandbox"],
                            ["equation.grammar"], ["Technical/Equation-Language.md", "User/CalcGen-UserGuide.md"], []),
    "ArchitectureText": ("reference/architecture", "Architecture", "reference/contributors", [], ["help.architecture"],
                         ["Technical/Architecture-Overview.md"], []),
    # ---- library: overview
    "MathOverviewText": ("library/overview", "Overview", "library", [], ["help.math"], [], FAMILY_SOURCES),
    # ---- library: 2D escape-time
    "MathMandelbrotText": (lib("2d-escape-time", "mandelbrot"), "Mandelbrot", "library/2d-escape-time", ["Mandelbrot"], [], [], FAMILY_SOURCES),
    "MathJuliaText": (lib("2d-escape-time", "julia"), "Julia", "library/2d-escape-time", ["Julia"], [], [], FAMILY_SOURCES),
    "MathBurningShipText": (lib("2d-escape-time", "burning-ship"), "Burning Ship", "library/2d-escape-time", ["BurningShip"], [], [], FAMILY_SOURCES),
    "MathTricornText": (lib("2d-escape-time", "tricorn"), "Tricorn", "library/2d-escape-time", ["Tricorn"], [], [], FAMILY_SOURCES),
    "MathMultibrotText": (lib("2d-escape-time", "multibrot"), "Multibrot", "library/2d-escape-time", ["Multibrot"], [], [], FAMILY_SOURCES),
    "MathPhoenixText": (lib("2d-escape-time", "phoenix"), "Phoenix", "library/2d-escape-time", ["Phoenix"], [], [], FAMILY_SOURCES),
    "MathNewtonText": (lib("2d-escape-time", "newton"), "Newton", "library/2d-escape-time", ["Newton"], [], [], FAMILY_SOURCES),
    "MathNovaText": (lib("2d-escape-time", "nova"), "Nova", "library/2d-escape-time", ["Nova"], [], [], FAMILY_SOURCES),
    "MathMagnetOneText": (lib("2d-escape-time", "magnet-1"), "Magnet 1", "library/2d-escape-time", ["Magnet1"], [], [], FAMILY_SOURCES),
    "MathMagnetTwoText": (lib("2d-escape-time", "magnet-2"), "Magnet 2", "library/2d-escape-time", ["Magnet2"], [], [], FAMILY_SOURCES),
    "MathGlynnText": (lib("2d-escape-time", "glynn"), "Glynn", "library/2d-escape-time", ["Glynn"], [], [], FAMILY_SOURCES),
    "MathHalleyText": (lib("2d-escape-time", "halley"), "Halley", "library/2d-escape-time", ["Halley"], [], [], FAMILY_SOURCES),
    "MathSecantText": (lib("2d-escape-time", "secant"), "Secant", "library/2d-escape-time", ["Secant"], [], [], FAMILY_SOURCES),
    "MathSpiderText": (lib("2d-escape-time", "spider"), "Spider", "library/2d-escape-time", ["Spider"], [], [], FAMILY_SOURCES),
    # ---- library: histogram
    "MathBuddhabrotText": (lib("histogram", "buddhabrot"), "Buddhabrot", "library/histogram",
                           ["BuddhaBrot", "Nebulabrot", "AntiBuddhabrot", "AntiNebulabrot"], [], [], FAMILY_SOURCES),
    "MathLogisticText": (lib("histogram", "logistic"), "Logistic", "library/histogram", ["Logistic"], [], [], FAMILY_SOURCES),
    # ---- library: procedural
    "MathIFSText": (lib("procedural", "ifs"), "IFS", "library/procedural", ["IFS"], [], [], FAMILY_SOURCES),
    "MathLSystemText": (lib("procedural", "l-system"), "L-System", "library/procedural", ["LSystem"], [], [], FAMILY_SOURCES),
    "MathAttractorText": (lib("procedural", "attractor"), "Attractor", "library/procedural", ["StrangeAttractor"], [], [], FAMILY_SOURCES),
    "MathPlasmaText": (lib("procedural", "plasma"), "Plasma", "library/procedural", ["Plasma"], [], [], FAMILY_SOURCES),
    "MathFlameText": (lib("procedural", "flame"), "Flame", "library/procedural", ["Flame"], [], [], FAMILY_SOURCES),
    "MathApollonianText": (lib("procedural", "apollonian"), "Apollonian", "library/procedural", ["Apollonian"], [], [], FAMILY_SOURCES),
    "MathDlaText": (lib("procedural", "dla"), "DLA", "library/procedural", ["Dla"], [], [], FAMILY_SOURCES),
    # ---- library: 3D + 4D
    "MathMandelbulbText": (lib("3d-4d", "mandelbulb"), "Mandelbulb", "library/3d-4d", ["Mandelbulb"], [], [], FAMILY_SOURCES),
    "MathMandelboxText": (lib("3d-4d", "mandelbox"), "Mandelbox", "library/3d-4d", ["Mandelbox"], [], [], FAMILY_SOURCES),
    "MathKifsText": (lib("3d-4d", "kifs"), "KIFS", "library/3d-4d", ["Kifs"], [], [], FAMILY_SOURCES),
    "MathQuatJuliaText": (lib("3d-4d", "quaternion-julia"), "Quaternion Julia", "library/3d-4d", ["QuaternionJulia"], [], [], FAMILY_SOURCES),
    "MathQuatMandelbrotText": (lib("3d-4d", "quaternion-mandelbrot"), "Quaternion Mandelbrot", "library/3d-4d", ["QuaternionMandelbrot"], [], [], FAMILY_SOURCES),
    "MathBicomplexText": (lib("3d-4d", "bicomplex-mandelbrot"), "Bicomplex Mandelbrot", "library/3d-4d", ["BicomplexMandelbrot"], [], [], FAMILY_SOURCES),
    "MathKleinianText": (lib("3d-4d", "kleinian"), "Kleinian", "library/3d-4d", ["Kleinian"], [], [], FAMILY_SOURCES),
    "MathMirrorSpheresText": (lib("3d-4d", "wada-mirror-spheres"), "Wada Mirror Spheres", "library/3d-4d", ["MirrorSpheres"], [], [],
                              FAMILY_SOURCES + ["yoneyama-lakes-of-wada", "bourke-wada"]),
    # ---- library: scattering
    "MathBlackHoleShadowText": (lib("scattering", "black-hole-shadows"), "Black Hole Shadows", "library/scattering", ["BlackHoleShadow"], [], [],
                                SCATTER + ["gravitational-scattering"]),
    "MathHenonHeilesText": (lib("scattering", "henon-heiles-basins"), "Henon-Heiles Basins", "library/scattering", ["HenonHeilesBasins"], [], [],
                            SCATTER + ["henon-heiles-1964"]),
    "MathThreeBodyText": (lib("scattering", "three-body-basins"), "Three-Body Basins", "library/scattering", ["ThreeBodyBasins"], [], [], SCATTER),
    "MathMagnetisedBlackHoleText": (lib("scattering", "magnetised-black-hole"), "Magnetised Black Hole", "library/scattering",
                                    ["MagnetisedBlackHole"], [], [], SCATTER + ["bautista-vega-2021"]),
    "MathSpinningBinaryText": (lib("scattering", "spinning-binaries"), "Spinning Binaries", "library/scattering", ["SpinningBinaryBasins"], [], [],
                               SCATTER + ["kidder-1995"]),
    "MathMixmasterText": (lib("scattering", "mixmaster-universe"), "Mixmaster Universe", "library/scattering", ["MixmasterBasins"], [], [], SCATTER),
    "MathBlackHoleRingText": (lib("scattering", "black-hole-and-ring"), "Black Hole + Ring", "library/scattering", ["BlackHoleRingOrbits"], [], [],
                              SCATTER),
    "MathUserPotentialText": (lib("scattering", "user-potential"), "User Potential", "library/scattering", ["UserPotentialBasins"], [], [], SCATTER),
    "MathUserHamiltonianText": (lib("scattering", "user-hamiltonian"), "User Hamiltonian", "library/scattering", ["UserHamiltonianBasins"], [], [],
                                SCATTER),
    "MathUserSystemText": (lib("scattering", "user-system"), "User System", "library/scattering", ["UserSystemBasins"], [], [], SCATTER),
    "MathMicrolensingText": (lib("scattering", "microlensing-map"), "Microlensing Map", "library/scattering", ["MicrolensingMap"], [], [],
                             SCATTER + ["kayser-refsdal-stabell-1986", "paczynski-1986"]),
    "MathCosmicWebText": (lib("scattering", "cosmic-web"), "Cosmic Web", "library/scattering", ["CosmicWeb"], [], [],
                          UNIVERSE + ["zeldovich-1970", "soneira-peebles-1978"]),
    # ---- library: Math Plane
    "MathPlaneText": (lib("math-plane", "math-plane"), "Math Plane", "library/math-plane", ["MathPlane"], [], ["User/MathPlane-Guide.md"], []),
    "MathPlane3DText": (lib("math-plane", "math-plane-3d"), "Math Plane 3D", "library/math-plane", ["MathPlane3D"], [], ["User/MathPlane3D-Guide.md"], []),
    # ---- library: double slit
    "MathDoubleSlitText": (lib("double-slit", "path-interference"), "Path interference", "library/double-slit", [], ["double-slit"],
                           ["User/DoubleSlit-Guide.md"], SLIT),
    "MathSlitCascadeText": (lib("double-slit", "slit-cascade"), "Slit Cascade", "library/double-slit", ["SlitCascade"], [],
                            ["User/DoubleSlit-Guide.md"], SLIT),
    "MathTalbotCarpetText": (lib("double-slit", "talbot-carpet"), "Talbot Carpet", "library/double-slit", ["TalbotCarpet"], [],
                             ["User/DoubleSlit-Guide.md"], SLIT + ["polychromatic-self-imaging"]),
    # ---- library: authoring
    "MathUserEquationText": (lib("authoring", "user-equation"), "User Equation", "library/authoring", ["UserEquation"], [],
                             ["User/CalcGen-UserGuide.md"], []),
    "MathSandboxText": (lib("authoring", "sandbox"), "Sandbox", "library/authoring", ["Sandbox"], [], [], []),
    "MathUserBulbText": (lib("authoring", "user-bulb-3d"), "User Bulb 3D", "library/authoring", ["UserBulb"], [], ["User/UserBulb-Guide.md"], []),
    # ---- library: generated
    "MathGeneratedZ2Text": (lib("generated", "mandelbrot-z2-generated"), "Mandelbrot Z² (Generated)", "library/generated",
                            ["GeneratedMandelbrotZ2", "GeneratedMandelbrotZ3", "GeneratedMandelbrotZ4", "GeneratedMandelbrotZ5"], [], [],
                            FAMILY_SOURCES),
}

# Legacy tab titles (aliases) taken from HostHelpContentProvider.
TAB_TITLES = {
    "MathOverviewText": "Overview", "MathGeneratedZ2Text": "Mandelbrot Z² (Generated)",
    "MathDoubleSlitText": "Double Slit", "MathMirrorSpheresText": "Wada Mirror Spheres",
}

# The About tab's 9 links (HostHelpContentProvider.AboutLinks before #2091).
ABOUT_LINKS = [
    ("Mandelbrot set (Wikipedia)", "https://en.wikipedia.org/wiki/Mandelbrot_set"),
    ("Benoit Mandelbrot (Wikipedia)", "https://en.wikipedia.org/wiki/Benoit_Mandelbrot"),
    ("Mandelbulb (skytopia)", "https://www.skytopia.com/project/fractal/2mandelbulb.html"),
    ("Perturbation theory (K.I. Martin)",
     "https://www.fractalforums.com/announcements-and-news/superfractalthing-arbitrary-precision-mandelbrot-set-rendering-in-java/"),
    ("Avalonia UI", "https://avaloniaui.net"),
    ("Vortice.Windows", "https://github.com/amerkoleci/Vortice.Windows"),
    ("ffmpeg", "https://ffmpeg.org"),
    ("ILGPU", "https://www.ilgpu.net"),
    ("FFV1 (Wikipedia)", "https://en.wikipedia.org/wiki/FFV1"),
]


def bib_labels():
    """Readable label per bibliography anchor: the heading text for a heading
    slug, the first **bold** name after an explicit <a id>."""
    labels = {}
    lines = open(os.path.join(ROOT, "Docs", BIB), encoding="utf-8").read().split("\n")
    for i, l in enumerate(lines):
        m = re.match(r"^#{1,6}\s+(.+?)\s*$", l)
        if m:
            h = m.group(1)
            labels.setdefault(re.sub(r"[^\w\- ]", "", h.strip().lower()).replace(" ", "-"), h)
        for aid in re.findall(r'<a\s+id="([^"]+)"', l):
            for l2 in lines[i + 1:i + 5]:
                h = re.match(r"^#{1,6}\s+(.+?)\s*$", l2)
                b = re.search(r"\*\*([^*]+?)\*\*", l2)
                if h or b:
                    labels.setdefault(aid, h.group(1) if h else b.group(1).rstrip("."))
                    break
    return labels


GRAMMAR_LINK = ("The equation language (variables, operators, functions and statements) is described once, "
                "on the [Equation language]({rel}) page.")

# --------------------------------------------------------------- conversion
H2 = re.compile(r"^=== (.+) ===\s*$")
H3 = re.compile(r"^--- (.+) ---\s*$")
# Inline markup the help viewer / DocSiteGen would act on: backticks, `$`
# (inline maths), `*` (emphasis), `_` at a word start, `[x](`, HTML-like `<x`
# and backslashes. `|` alone is safe: a table needs a divider row.
UNSAFE = re.compile(r"[`$*\\]|(?<![A-Za-z0-9])_|\]\(|<[A-Za-z/!]")
ALIGN = re.compile(r"\S {3,}\S")
LIST_START = re.compile(r"^(?:\d+[.)] |[-*+] |> |#|=)")


def normalise(text):
    """C# twin: FracturingFog.Help.HelpPreservation.Normalise. Words of the
    text with Markdown scaffolding removed: fence lines, one leading list
    marker per line (•, -, *), ATX heading hashes, then whitespace runs."""
    words = []
    for line in text.replace("\r\n", "\n").split("\n"):
        s = line.strip()
        if s.startswith("```"):
            continue
        s = re.sub(r"^#{1,6} ", "", s)
        s = re.sub(r"^[•\-*] +", "", s)
        words.extend(s.split())
    return words


def block_hash(words):
    return hashlib.sha256(" ".join(words).encode("utf-8")).hexdigest()[:16]


def paragraphs(lines):
    cur = []
    for l in lines:
        if l.strip() == "":
            if cur:
                yield cur
                cur = []
        else:
            cur.append(l)
    if cur:
        yield cur


def bullet_items(par):
    """Items of a `•` / `-` bullet paragraph, or None if it is not a plain
    bullet list (aligned columns, nested bullets, markup the viewer reads)."""
    first = par[0]
    k = len(first) - len(first.lstrip(" "))
    if k > 4 or not (first[k:].startswith("• ") or first[k:].startswith("- ")):
        return None
    items = []
    for l in par:
        ind = len(l) - len(l.lstrip(" "))
        if ind == k and (l[k:].startswith("• ") or l[k:].startswith("- ")):
            items.append([l[k], l[k + 2:].strip()])
        elif ind > k and not l.strip().startswith(("•", "- ")):
            items[-1][1] += " " + l.strip()
        else:
            return None
    for _, t in items:
        if UNSAFE.search(t) or ALIGN.search(t) or t == "":
            return None
    return items


def is_prose(par):
    for l in par:
        if l != l.lstrip() or UNSAFE.search(l) or ALIGN.search(l) or LIST_START.match(l):
            return False
        if l.strip() in ("---", "***", "___"):
            return False
    return True


def convert(text, grammar_rel=None):
    """Returns (markdown body lines, sections). A section is
    (level, heading, [paragraph word lists])."""
    out = []
    fence = []           # pending verbatim paragraphs, joined into one block
    sections = [[1, None, []]]

    def flush_fence():
        if fence:
            out.append("```text")
            for i, p in enumerate(fence):
                if i:
                    out.append("")
                out.extend(p)
            out.append("```")
            out.append("")
            fence.clear()

    lines = text.split("\n")
    # Split into heading lines and paragraph runs, in order.
    run = []

    def emit_run():
        for par in paragraphs(run):
            if grammar_rel and par == ["@@GRAMMAR@@"]:
                flush_fence()
                out.append(GRAMMAR_LINK.format(rel=grammar_rel))
                out.append("")
                continue
            words = normalise("\n".join(par))
            if words:
                sections[-1][2].append(words)
            items = bullet_items(par)
            if items is not None:
                flush_fence()
                for mark, t in items:
                    out.append(("- " if mark == "•" else "* ") + t)
                out.append("")
            elif is_prose(par):
                flush_fence()
                out.extend(par)
                out.append("")
            else:
                for l in par:
                    assert not l.lstrip().startswith("```"), l
                fence.append(par)
        run.clear()

    for l in lines:
        m2, m3 = H2.match(l), H3.match(l)
        if m2 or m3:
            emit_run()
            flush_fence()
            level = 2 if m2 else 3
            heading = (m2 or m3).group(1).strip()
            out.append(("## " if m2 else "### ") + heading)
            out.append("")
            sections.append([level, heading, []])
        else:
            run.append(l)
    emit_run()
    flush_fence()
    while out and out[-1] == "":
        out.pop()
    return out, sections


def slugify(heading):
    """Twin of HelpLinks.Slugify (the viewer / DocSiteGen anchor)."""
    s = []
    for c in heading.strip().lower():
        if c.isalpha() or unicodedata.category(c) == "Nd":   # C# char.IsDigit: decimal digits only, not ²
            s.append(c)
        elif c in " -":
            s.append("-")
    return "".join(s)


def rel(from_id, to_docs_path):
    depth = from_id.count("/") + 1          # Docs/Help/<id>.md -> up to Docs/
    return "../" * depth + to_docs_path


def ylist(xs):
    return "[" + ", ".join(xs) + "]"


def main(legacy_dir):
    legacy = {}
    for f in os.listdir(legacy_dir):
        if f.endswith(".txt"):
            with open(os.path.join(legacy_dir, f), encoding="utf-8") as fh:
                legacy[f[:-4]] = fh.read().replace("\r\n", "\n")
    assert set(legacy) == set(PAGES), (set(legacy) ^ set(PAGES))
    grammar = legacy["EquationGrammarText"]
    labels = bib_labels()
    ledger = []
    for const, (pid, title, category, types, contexts, related, sources) in PAGES.items():
        text = legacy[const]
        grammar_rel = None
        dedup = None
        if const != "EquationGrammarText" and grammar in text:
            assert text.count(grammar) == 1
            grammar_rel = "../" * pid.count("/") + "reference/equation-grammar.md"
            text = text.replace(grammar, "@@GRAMMAR@@\n\n")
            dedup = "EquationGrammarText"
        body, sections = convert(text, grammar_rel)
        aliases = [const] + ([TAB_TITLES[const]] if const in TAB_TITLES else [])
        if title not in aliases:
            aliases.append(title)
        fm = ["---", f"id: {pid}", f"title: {title}", f"aliases: {ylist(aliases)}", f"category: {category}",
              f"contexts: {ylist(contexts + ['type.' + t for t in types])}",
              f"related: {ylist((['Help/reference/equation-grammar.md'] if dedup else []) + related)}",
              f"types: {ylist(types)}", "---", ""]
        page = fm + [f"# {title}", ""] + body
        if related:
            page += ["", "## See also", ""]
            for r in related:
                name = os.path.splitext(os.path.basename(r))[0].replace("-", " ")
                page.append(f"- [{name}]({rel(pid, r)})")
        if const == "AboutText":
            page += ["", "## Links", ""]
            for label, url in ABOUT_LINKS:
                page.append(f"- [{label}]({url})")
        if sources:
            page += ["", "## Sources", "",
                     "The works this page draws on are credited in the bibliography:", ""]
            for a in sources:
                assert a in labels, a
                page.append(f"- [{labels[a]}]({rel(pid, BIB)}#{a})")
        path = os.path.join(HELP, *pid.split("/")) + ".md"
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("\n".join(page) + "\n")

        # Ledger rows. Slugs de-duplicate like HelpLinks.ExtractAnchors.
        seen = {}
        h1 = slugify(title)
        seen[h1] = 1
        doc = f"Help/{pid}.md"
        for level, heading, pars in sections:
            if heading is None:
                anchor, label = h1, "(preamble)"
            else:
                base = slugify(heading)
                anchor = base
                n = 0
                while anchor in seen:
                    n += 1
                    anchor = f"{base}-{n}"
                seen[anchor] = 1
                label = heading
            if heading is None and not pars:
                continue
            ledger.append({
                "constant": const,
                "section": label,
                "level": level,
                "target": f"{doc}#{anchor}",
                "blocks": [{"n": len(w), "h": block_hash(w)} for w in pars],
                "note": "",
            })
        if dedup:
            ledger.append({
                "constant": const, "section": "(equation language)", "level": 0,
                "target": "Help/reference/equation-grammar.md#equation-language",
                "blocks": [], "note": "EquationGrammarText was included verbatim here; it now lives once on "
                                      "the Equation language page and this page links to it (#2091)."})
    ledger_doc = {
        "about": "Preservation ledger for the #2091 migration of HelpTextBundle.cs to Docs/Help. One row per legacy "
                 "constant section: its new page#anchor and the hashes of its normalised paragraphs (n words, first "
                 "16 hex of SHA-256). HelpPreservation2091Tests fails when a target heading is gone or a paragraph "
                 "is no longer found in its target section. Rewording on purpose: update the row's blocks and say "
                 "why in its note. Never delete historical or informational text to make the test pass.",
        "source": "Abstractions/Help/HelpTextBundle.cs at main e32dc7e2",
        "rows": ledger,
    }
    with open(os.path.join(HELP, "_ledger.json"), "w", encoding="utf-8", newline="\n") as fh:
        json.dump(ledger_doc, fh, ensure_ascii=False, indent=1)
        fh.write("\n")
    print(len(PAGES), "pages,", len(ledger), "ledger rows")


if __name__ == "__main__":
    main(sys.argv[1])
