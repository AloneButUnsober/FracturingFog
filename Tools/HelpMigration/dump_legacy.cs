// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// One-shot (#2091): wrote the exact runtime value of every HelpTextBundle
// constant to legacy/<Name>.txt, the input of migrate_help.py. It ran against
// main e32dc7e2, when the constants were still `const string` fields; since
// #2091 they are properties over Docs/Help/, so this no longer has anything
// to dump. Kept for the record. Run then as a .NET 10 file-based app:
//   dotnet run Tools/HelpMigration/dump_legacy.cs
#:project ../../Abstractions/FracturingFog.Abstractions.csproj
using System.Reflection;

var t = typeof(FracturingFog.Help.HelpTextBundle);
Directory.CreateDirectory("legacy");
int n = 0;
foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
    if (f.IsLiteral)
    {
        File.WriteAllText("legacy/" + f.Name + ".txt", (string)f.GetRawConstantValue()!, new System.Text.UTF8Encoding(false));
        n++;
    }
Console.WriteLine(n);
