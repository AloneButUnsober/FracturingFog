// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Inspector/InspectorHelp.cs
//
// #2093 (help uplift H4) — contextual help for the schema-built inspectors.
// Each inspector has a form topic (Help.Topic key) and each section may name
// the section of the form's guide that explains it (a heading, as written or
// as its slug). The inspector view puts "<form>#<section>" on the section and
// on every row in it, so F1 on a slider opens the drawer at that part of the
// guide with the row's name, range and default. Sections not listed here open
// the guide at the top. HelpCentre2093Tests checks every entry resolves.

using System.Collections.Generic;

namespace FracturingFog.Inspector
{
    public static partial class InspectorSchemas
    {
        /// <summary>Help.Topic of the Relief 3D form (Docs/User/Relief3D-Guide.md).</summary>
        public const string Relief3DHelpTopic = "form.relief-3d";

        /// <summary>Help.Topic of the Lighting &amp; FX form (Docs/User/Lights-Guide.md).</summary>
        public const string LightingFxHelpTopic = "form.lighting-fx";

        /// <summary>Relief 3D section key → heading in its guide.</summary>
        public static readonly IReadOnlyDictionary<string, string> Relief3DSectionHelp = new Dictionary<string, string>
        {
            ["relief"] = "3. Screen-space relief controls",
            ["height"] = "The height curve",
            ["filament"] = "Filament detail",
            ["consistency"] = "Height consistency",
            ["camera"] = "Camera & quality",
            ["quality"] = "Camera & quality",
            ["denoise"] = "10. Best-look and performance tips",
            ["exposure"] = "5a. Camera exposure (EV)",
            ["relight"] = "Relight (post)",
            ["isolate"] = "5. Isolate object (standalone 3D cutout)",
            ["mesh"] = "8. Mesh export (3D print / DCC)",
        };

        /// <summary>Lighting &amp; FX section key → heading in its guide.</summary>
        public static readonly IReadOnlyDictionary<string, string> LightingFxSectionHelp = new Dictionary<string, string>
        {
            ["lights"] = "2. The three lights",
            ["shadows"] = "4. Shadows",
        };

        /// <summary>The Help.Topic for a section: <c>form#heading</c>, or the form alone.</summary>
        public static string SectionTopic(string formTopic, IReadOnlyDictionary<string, string>? sectionHelp, string sectionKey)
            => sectionHelp != null && sectionHelp.TryGetValue(sectionKey, out var h) ? formTopic + "#" + h : formTopic;
    }
}
