// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace FracturingFog.Models
{
    /// <summary>
    /// #2220 — every <c>--param</c> key a fractal family has, with its default. The host's region
    /// snapshot writes only what differs from the defaults, so each
    /// parameter is changed in turn and the keys the snapshot then writes are collected. The list
    /// therefore follows the snapshot by itself when a family gains a parameter.
    /// </summary>
    public static class FamilyParamKeys
    {
        private static readonly PropertyInfo[] Props = typeof(FractalParameters).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && Changeable(p.PropertyType)).ToArray();

        private static readonly ConcurrentDictionary<FractalType, IReadOnlyList<KeyValuePair<string, string>>> Cache = new();

        private static bool Changeable(Type t) => t.IsEnum || t == typeof(double) || t == typeof(float) || t == typeof(int) || t == typeof(bool) || t == typeof(string);

        /// <summary>Key and default value (empty when unknown), in key order. Kept per type.</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> Of(
            FractalType type, Func<FractalType, FractalParameters, IReadOnlyList<KeyValuePair<string, string>>>? snapshot)
            => snapshot == null ? Array.Empty<KeyValuePair<string, string>>() : Cache.GetOrAdd(type, t => Collect(t, snapshot));

        private static IReadOnlyList<KeyValuePair<string, string>> Collect(
            FractalType type, Func<FractalType, FractalParameters, IReadOnlyList<KeyValuePair<string, string>>> snapshot)
        {
            var defaults = new FractalParameters();
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            var p = new FractalParameters();
            foreach (var kv in snapshot(type, p)) keys.Add(kv.Key);
            foreach (var prop in Props)
            {
                object? was = prop.GetValue(p);
                try
                {
                    prop.SetValue(p, Other(prop.PropertyType, was));
                    foreach (var kv in snapshot(type, p)) keys.Add(kv.Key);
                    prop.SetValue(p, was);
                }
                catch (TargetInvocationException) { p = new FractalParameters(); }   // a value the parameter refuses
            }
            return keys.Select(k => new KeyValuePair<string, string>(k, Default(defaults, k))).ToList();
        }

        private static string Default(FractalParameters p, string key)
            => Props.FirstOrDefault(q => q.Name == key)?.GetValue(p) is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";

        private static object Other(Type t, object? was)
        {
            if (t == typeof(bool)) return !(bool)was!;
            if (t == typeof(double)) return double.IsFinite((double)was!) ? (double)was + 0.5 : 0.5;
            if (t == typeof(float)) return float.IsFinite((float)was!) ? (float)was + 0.5f : 0.5f;
            if (t == typeof(int)) return (int)was! + 1;
            if (t == typeof(string)) return was + "x";
            var values = Enum.GetValues(t);
            foreach (var v in values) if (!v.Equals(was)) return v;
            return was!;
        }
    }
}
