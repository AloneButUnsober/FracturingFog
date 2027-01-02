// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

using FracturingFog.Models;

namespace FracturingFog.UI.Avalonia.Services
{
    /// <summary>
    /// Live owner of the DSL-editor "code view" toggle (#1362). One flag per
    /// editor key (a window: "UserEquation", "Sandbox", "UserBulb"); every
    /// <see cref="Controls.DslCodeEditor"/> with the same key follows it, so the
    /// User Bulb source, DE body and chain-step boxes switch together.
    /// Persistence delegates to <see cref="DslEditorPrefsStore"/>.
    ///
    /// UI-thread affinity: mutate only from the UI thread.
    /// </summary>
    public static class DslEditorPrefsService
    {
        private static readonly DslEditorPrefs _prefs = DslEditorPrefsStore.Load();

        /// <summary>Raised after a key's code-view flag changes (arg = key).</summary>
        public static event Action<string>? CodeViewChanged;

        public static bool GetCodeView(string key)
            => _prefs.CodeView.TryGetValue(key, out bool on) ? on : key == Controls.MathPlaneSceneEditor.PrefsKey;   // #2220: starts in the code view

        public static void SetCodeView(string key, bool on)
        {
            if (GetCodeView(key) == on) return;
            _prefs.CodeView[key] = on;
            DslEditorPrefsStore.Save(_prefs);
            CodeViewChanged?.Invoke(key);
        }

        /// <summary>#2220 — raised after a remembered size changes (arg = key).</summary>
        public static event Action<string>? KeptSizeChanged;

        /// <summary>#2220 — a height or width the user has dragged; null = automatic.</summary>
        public static double? GetSize(string key) => _prefs.Sizes.TryGetValue(key, out double v) && v > 0 ? v : null;

        public static void SetSize(string key, double? size)
        {
            if (GetSize(key) == size) return;
            if (size is { } v) _prefs.Sizes[key] = v; else _prefs.Sizes.Remove(key);
            DslEditorPrefsStore.Save(_prefs);
            KeptSizeChanged?.Invoke(key);
        }

        /// <summary>#2515 — whether the user shows a part of an editor; <paramref name="usual"/> until they choose.</summary>
        public static bool GetShown(string key, bool usual) => _prefs.Shown.TryGetValue(key, out bool on) ? on : usual;

        public static void SetShown(string key, bool on)
        {
            if (_prefs.Shown.TryGetValue(key, out bool was) && was == on) return;
            _prefs.Shown[key] = on;
            DslEditorPrefsStore.Save(_prefs);
        }

        /// <summary>#1419 — minimise brackets on Paste LaTeX / Paste MathML.</summary>
        public static bool MinimiseImportBrackets
        {
            get => _prefs.MinimiseImportBrackets;
            set
            {
                if (_prefs.MinimiseImportBrackets == value) return;
                _prefs.MinimiseImportBrackets = value;
                DslEditorPrefsStore.Save(_prefs);
            }
        }
    }
}
