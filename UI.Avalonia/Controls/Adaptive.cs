// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2460 — layouts that depend on a panel's width live in styles, under a <ContainerQuery> (board 73).
// A query compares the width a panel is offered, before its content is measured, so a layout that
// changes the content's size cannot switch itself back. Grid's columns and rows are not styled
// properties in Avalonia; these two are.
//
// Name the parts a style moves after the panel (CommandGrid, not Root): a selector also matches the
// parts of control templates below it, and the scroll bar has a Grid called Root.
// Inside a query a selector names the part alone: one with an ancestor (".ffr Grid.x") matches nothing.
// Queries are min-width only, the narrow layout being the styles outside: a max-width takes whole
// numbers and would leave a gap. A container takes all the width it is offered.
// S2460PanelWidthGuardTests and UI.Tests/PanelWidthTests hold panels to this.

using Avalonia;
using Avalonia.Controls;

namespace FracturingFog.UI.Avalonia.Controls;

/// <summary>Grid columns and rows that a style can set (#2460).</summary>
public static class Adaptive
{
    /// <summary>As Grid.ColumnDefinitions: "Auto,*".</summary>
    public static readonly AttachedProperty<string?> ColumnsProperty =
        AvaloniaProperty.RegisterAttached<Grid, string?>("Columns", typeof(Adaptive));

    /// <summary>As Grid.RowDefinitions: "Auto,Auto".</summary>
    public static readonly AttachedProperty<string?> RowsProperty =
        AvaloniaProperty.RegisterAttached<Grid, string?>("Rows", typeof(Adaptive));

    static Adaptive()
    {
        ColumnsProperty.Changed.AddClassHandler<Grid>((g, e) => g.ColumnDefinitions = new ColumnDefinitions(e.NewValue as string ?? "*"));
        RowsProperty.Changed.AddClassHandler<Grid>((g, e) => g.RowDefinitions = new RowDefinitions(e.NewValue as string ?? "*"));
    }

    public static string? GetColumns(Grid g) => g.GetValue(ColumnsProperty);
    public static void SetColumns(Grid g, string? v) => g.SetValue(ColumnsProperty, v);
    public static string? GetRows(Grid g) => g.GetValue(RowsProperty);
    public static void SetRows(Grid g, string? v) => g.SetValue(RowsProperty, v);
}
