// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Bug: the User-Equation dialog's per-equation render settings — Escape r (#541),
// z0 seed (#542), Convergence bailout (#544) and Colour interior / orbit (#583) —
// were NOT saved with the equation, so a Save lost them and selecting a different
// saved equation never restored (or reset) them. Root cause: UserEquationEntry
// carried only Name/Source/Promoted/Kind. These tests pin the persistence
// contract: SaveEquation stores the four settings, they round-trip through disk,
// and legacy JSON (missing the fields) loads as the auto/blank/off defaults (so a
// selection RESETS them). AppDataPaths is redirected to a temp dir for the test
// process (TestDataRootIsolation), so this never touches real user data.

using System.Text.Json;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

// #2041 — saves and reloads the UserEquationStore singleton's file, so it runs in the store
// collection with the other store writers (TestDataRootIsolation's rule).
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class UserEquationRenderSettingsPersistenceTests
{
    [Fact]
    public void SaveEquation_PersistsRenderSettings_AndRoundTripsThroughDisk()
    {
        var store = UserEquationStore.Instance;
        const string name = "RenderSettingsRoundTrip_UEBUG";
        try
        {
            var saved = store.SaveEquation(
                name, "z*z + c", false,
                escapeRadius: 128.0, seed: "c", bailoutCondition: "prev == z", colorInterior: true);
            Assert.NotNull(saved);

            // Re-read from disk to prove the JSON carries the fields.
            store.Load();
            var e = store.GetByName(name);
            Assert.NotNull(e);
            Assert.Equal(128.0, e!.EscapeRadius);
            Assert.Equal("c", e.Seed);
            Assert.Equal("prev == z", e.BailoutCondition);
            Assert.True(e.ColorInterior);
        }
        finally { store.Remove(name); }
    }

    // Overwriting an existing entry updates the settings too (a Save after tweaking
    // Escape r must not keep the old value).
    [Fact]
    public void SaveEquation_Overwrite_UpdatesRenderSettings()
    {
        var store = UserEquationStore.Instance;
        const string name = "RenderSettingsOverwrite_UEBUG";
        try
        {
            store.SaveEquation(name, "z*z + c", false,
                escapeRadius: 32.0, seed: null, bailoutCondition: null, colorInterior: false);
            store.SaveEquation(name, "z*z + c", false,
                escapeRadius: 999.0, seed: "2*c", bailoutCondition: "n > 5", colorInterior: true);

            var e = store.GetByName(name);
            Assert.NotNull(e);
            Assert.Equal(999.0, e!.EscapeRadius);
            Assert.Equal("2*c", e.Seed);
            Assert.Equal("n > 5", e.BailoutCondition);
            Assert.True(e.ColorInterior);
        }
        finally { store.Remove(name); }
    }

    // #2127 — the smoothing goes with the equation: saved, restored by selecting it, reset by selecting another.
    [Fact]
    public void The_Smoothing_Is_Saved_With_The_Equation_And_Reset_By_Another()
    {
        var store = UserEquationStore.Instance;
        const string name = "Smoothing_2127", other = "Smoothing_2127_b";
        try
        {
            store.SaveEquation(name, "sin(z) + c", smoothing: EquationSmoothing.Measured);
            store.SaveEquation(other, "sin(z) + c");
            Assert.DoesNotContain("Smoothing\"", JsonSerializer.Serialize(store.GetByName(other)));
            store.Load();
            var e = store.GetByName(name)!;
            Assert.Equal(EquationSmoothing.Measured, e.Smoothing);

            var p = new FractalParameters { UserEquationSource = "sin(z) + c" };
            Assert.False(e.RenderSettingsMatch(p));
            e.ApplyRenderSettingsTo(p);
            Assert.True(e.RenderSettingsMatch(p));
            Assert.Equal(EquationSmoothing.Measured, p.UserEquationSmoothing);
            store.GetByName(other)!.ApplyRenderSettingsTo(p);
            Assert.Equal(EquationSmoothing.Auto, p.UserEquationSmoothing);
        }
        finally { store.Remove(name); store.Remove(other); }
    }

    // A default Save (no settings) leaves them at the auto/blank/off defaults —
    // so an old workflow that never set them is unchanged.
    [Fact]
    public void SaveEquation_Defaults_AreAutoBlankOff()
    {
        var store = UserEquationStore.Instance;
        const string name = "RenderSettingsDefaults_UEBUG";
        try
        {
            var e = store.SaveEquation(name, "z*z + c");
            Assert.NotNull(e);
            Assert.Equal(0.0, e!.EscapeRadius);      // 0 = auto
            Assert.Null(e.Seed);                     // z0 = 0
            Assert.Null(e.BailoutCondition);         // escape-radius only
            Assert.False(e.ColorInterior);           // flat interior
        }
        finally { store.Remove(name); }
    }

    // Legacy JSON without the new fields deserialises to the defaults, so
    // selecting such an entry RESETS the live controls (the second half of the
    // bug — stale values leaking across a selection).
    [Fact]
    public void LegacyEntry_MissingFields_DeserialiseToDefaults()
    {
        var e = JsonSerializer.Deserialize<UserEquationEntry>(
            "{\"Name\":\"legacy\",\"Source\":\"z*z + c\"}");
        Assert.NotNull(e);
        Assert.Equal(0.0, e!.EscapeRadius);
        Assert.Null(e.Seed);
        Assert.Null(e.BailoutCondition);
        Assert.False(e.ColorInterior);
    }
}
