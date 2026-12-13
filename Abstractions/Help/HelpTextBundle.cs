// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Help/HelpTextBundle.cs
//
// The old FloatingHelp window's tab texts, by their long-standing names
// (that window was replaced by the Help Centre in #2092). Since
// #2091 (help uplift H2, epic #2089) the words live in the Markdown pages
// under Docs/Help/ — the one source — and each property here renders its page
// back into the window's monospace text form (HelpPages.PlainText). Edit the
// page, not this file. Docs/Help/_ledger.json maps every section the old
// constants held to its page#anchor, and HelpPreservation2091Tests fails if
// any of that text goes missing.
//
// EquationGrammarText used to be pasted into the User Equation, User Bulb 3D
// and Sandbox texts; it now lives once (Help/reference/equation-grammar.md)
// and those pages link to it.

namespace FracturingFog.Help
{
    public static class HelpTextBundle
    {
        public static string AboutText => HelpPages.PlainText("about");
        public static string FeaturesText => HelpPages.PlainText("guide/navigation-and-features");
        public static string BatchText => HelpPages.PlainText("guide/batch-cli");
        public static string AudioText => HelpPages.PlainText("guide/fractured-waves");
        public static string EditorText => HelpPages.PlainText("guide/theme-editor");
        public static string BioText => HelpPages.PlainText("history/benoit-mandelbrot");
        public static string MathMandelbrotText => HelpPages.PlainText("library/2d-escape-time/mandelbrot");
        public static string MathJuliaText => HelpPages.PlainText("library/2d-escape-time/julia");
        public static string MathNewtonText => HelpPages.PlainText("library/2d-escape-time/newton");
        public static string MathMandelbulbText => HelpPages.PlainText("library/3d-4d/mandelbulb");
        public static string MathOverviewText => HelpPages.PlainText("library/overview");
        public static string MathBurningShipText => HelpPages.PlainText("library/2d-escape-time/burning-ship");
        public static string MathTricornText => HelpPages.PlainText("library/2d-escape-time/tricorn");
        public static string MathMultibrotText => HelpPages.PlainText("library/2d-escape-time/multibrot");
        public static string MathPhoenixText => HelpPages.PlainText("library/2d-escape-time/phoenix");
        public static string MathNovaText => HelpPages.PlainText("library/2d-escape-time/nova");
        public static string MathBuddhabrotText => HelpPages.PlainText("library/histogram/buddhabrot");
        public static string MathIFSText => HelpPages.PlainText("library/procedural/ifs");
        public static string MathLSystemText => HelpPages.PlainText("library/procedural/l-system");
        public static string MathAttractorText => HelpPages.PlainText("library/procedural/attractor");
        public static string EquationGrammarText => HelpPages.PlainText("reference/equation-grammar");
        public static string MathUserEquationText => HelpPages.PlainText("library/authoring/user-equation");
        public static string MathUserBulbText => HelpPages.PlainText("library/authoring/user-bulb-3d");
        public static string MathSandboxText => HelpPages.PlainText("library/authoring/sandbox");
        public static string ClientServerText => HelpPages.PlainText("guide/client-server");
        public static string MathGeneratedZ2Text => HelpPages.PlainText("library/generated/mandelbrot-z2-generated");
        public static string CalcGenText => HelpPages.PlainText("authoring/calcgen");
        public static string ColorGenText => HelpPages.PlainText("authoring/colorgen");
        public static string ToolbarText => HelpPages.PlainText("guide/toolbar");
        public static string RegionsText => HelpPages.PlainText("guide/regions");
        public static string ServerAdminText => HelpPages.PlainText("guide/server-admin");
        public static string SlideshowText => HelpPages.PlainText("guide/slideshow-and-video");
        public static string PosterText => HelpPages.PlainText("guide/poster");
        public static string ArchitectureText => HelpPages.PlainText("reference/architecture");
        public static string MathMagnetOneText => HelpPages.PlainText("library/2d-escape-time/magnet-1");
        public static string MathMagnetTwoText => HelpPages.PlainText("library/2d-escape-time/magnet-2");
        public static string MathGlynnText => HelpPages.PlainText("library/2d-escape-time/glynn");
        public static string MathLogisticText => HelpPages.PlainText("library/histogram/logistic");
        public static string MathHalleyText => HelpPages.PlainText("library/2d-escape-time/halley");
        public static string MathSecantText => HelpPages.PlainText("library/2d-escape-time/secant");
        public static string MathMandelboxText => HelpPages.PlainText("library/3d-4d/mandelbox");
        public static string MathKifsText => HelpPages.PlainText("library/3d-4d/kifs");
        public static string MathQuatJuliaText => HelpPages.PlainText("library/3d-4d/quaternion-julia");
        public static string MathQuatMandelbrotText => HelpPages.PlainText("library/3d-4d/quaternion-mandelbrot");
        public static string MathPlasmaText => HelpPages.PlainText("library/procedural/plasma");
        public static string MathFlameText => HelpPages.PlainText("library/procedural/flame");
        public static string MathApollonianText => HelpPages.PlainText("library/procedural/apollonian");
        public static string MathKleinianText => HelpPages.PlainText("library/3d-4d/kleinian");
        public static string MathDoubleSlitText => HelpPages.PlainText("library/double-slit/path-interference");
        public static string MathSlitCascadeText => HelpPages.PlainText("library/double-slit/slit-cascade");
        public static string MathTalbotCarpetText => HelpPages.PlainText("library/double-slit/talbot-carpet");
        public static string MathPlaneText => HelpPages.PlainText("library/math-plane/math-plane");
        public static string MathPlane3DText => HelpPages.PlainText("library/math-plane/math-plane-3d");
        public static string MathMirrorSpheresText => HelpPages.PlainText("library/3d-4d/wada-mirror-spheres");
        /// <summary>#1948 — microlensing magnification maps (Math → Scattering).</summary>
        public static string MathMicrolensingText => HelpPages.PlainText("library/scattering/microlensing-map");
        /// <summary>#2021 — Cosmic Web (Math → Cosmology).</summary>
        public static string MathCosmicWebText => HelpPages.PlainText("library/scattering/cosmic-web");
        /// <summary>#1997 — General User Hamiltonian (Math → Scattering).</summary>
        public static string MathUserHamiltonianText => HelpPages.PlainText("library/scattering/user-hamiltonian");
        /// <summary>#2161 — User System (Math → Scattering): the system text language, P1 of epic #2159.</summary>
        public static string MathUserSystemText => HelpPages.PlainText("library/scattering/user-system");
        /// <summary>#1994 — User Potential (Math → Scattering).</summary>
        public static string MathUserPotentialText => HelpPages.PlainText("library/scattering/user-potential");
        /// <summary>#1947 — black hole + ring (Math → Scattering).</summary>
        public static string MathBlackHoleRingText => HelpPages.PlainText("library/scattering/black-hole-and-ring");
        /// <summary>#1946 — Mixmaster (Bianchi IX) universe (Math → Scattering).</summary>
        public static string MathMixmasterText => HelpPages.PlainText("library/scattering/mixmaster-universe");
        /// <summary>#1945 — spinning compact binaries (Math → Scattering).</summary>
        public static string MathSpinningBinaryText => HelpPages.PlainText("library/scattering/spinning-binaries");
        /// <summary>#1944 — magnetised black hole (Math → Scattering).</summary>
        public static string MathMagnetisedBlackHoleText => HelpPages.PlainText("library/scattering/magnetised-black-hole");
        /// <summary>#1943 — restricted three-body basins (Math → Scattering).</summary>
        public static string MathThreeBodyText => HelpPages.PlainText("library/scattering/three-body-basins");
        /// <summary>#1942 — Hénon-Heiles exit basins (Math → Scattering).</summary>
        public static string MathHenonHeilesText => HelpPages.PlainText("library/scattering/henon-heiles-basins");
        public static string MathBlackHoleShadowText => HelpPages.PlainText("library/scattering/black-hole-shadows");
        public static string MathBicomplexText => HelpPages.PlainText("library/3d-4d/bicomplex-mandelbrot");
        public static string MathDlaText => HelpPages.PlainText("library/procedural/dla");
        public static string MathSpiderText => HelpPages.PlainText("library/2d-escape-time/spider");
    }
}
