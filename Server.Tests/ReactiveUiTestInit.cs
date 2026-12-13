// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Initialise ReactiveUI once, when the test assembly loads. Several view-model
// test classes build it in their constructors, but a few (S1545, #2081) use
// ReactiveUI without doing so. Whichever reached ReactiveUI first decided the
// outcome: if it was one of those, ReactiveNotifyPropertyChangedMixin's type
// initializer threw once and stayed broken for the whole run, failing ~48
// unrelated tests depending only on scheduling order (seen when #2093 added a
// test class). The per-class calls stay and are harmless: they catch the
// "already initialised" error.

using System;
using System.Runtime.CompilerServices;

namespace FracturingFog.Server.Tests;

internal static class ReactiveUiTestInit
{
    [ModuleInitializer]
    internal static void Init()
    {
        try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
        catch (InvalidOperationException) { /* already initialised */ }
    }
}
