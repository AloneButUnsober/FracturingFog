---
id: authoring/colorgen
title: ColorGen
aliases: [ColorGenText, ColorGen]
category: authoring
contexts: []
related: [User/ColorGen-UserGuide.md]
types: []
actions: [colorgen-editor]
---
# ColorGen

ColorGen turns a short DSL program into an algorithmic colour theme, run by an interpreter (nothing
you type is compiled as code). Open it from the render surface's right-click → **ColorGen Editor…**.
Since #2226 the facts live in one place, the [ColorGen user guide](../../User/ColorGen-UserGuide.md); this page points into it.

## ColorGen — algorithmic colour theme editor

What it is, the buttons and a first program: [the guide's introduction](../../User/ColorGen-UserGuide.md#colorgen--user-guide)
and [1. Quick start](../../User/ColorGen-UserGuide.md#1-quick-start).

## Statements

[2.1 Statements](../../User/ColorGen-UserGuide.md#21-statements).

## Types

[2.2 Types](../../User/ColorGen-UserGuide.md#22-types).

## Built-in inputs

Escape, orbit, billiard and double-slit wave inputs: [2.3 Inputs](../../User/ColorGen-UserGuide.md#23-inputs-read-only-built-ins);
constants in [2.4 Constants](../../User/ColorGen-UserGuide.md#24-constants).

`warp` is how far the toolbar's [Warp](../guide/toolbar.md#warp-moving-colours) has turned, 0 to 1 (#523).
A theme that reads it says itself what moves; Warp turns the hue of any other theme. The line under the
colour strip says which of the two your text is.

## Operators (high → low)

[2.5 Operators](../../User/ColorGen-UserGuide.md#25-operators-precedence-high--low).

## Functions

[2.6 Built-in functions](../../User/ColorGen-UserGuide.md#26-built-in-functions).

## Example gallery

Thirty starter programs in [3. Examples](../../User/ColorGen-UserGuide.md#3-examples) and more in
[4. Advanced gallery](../../User/ColorGen-UserGuide.md#4-advanced-gallery).

## Workflow notes

Compile & Load, Save… and Generate via ColorGen, and how `--batch --theme` reads saved themes:
[5. Compile & Load vs Generate via ColorGen](../../User/ColorGen-UserGuide.md#5-compile--load-vs-generate-via-colorgen) and
[6. Persistence](../../User/ColorGen-UserGuide.md#6-persistence).

## Troubleshooting

[7. Troubleshooting](../../User/ColorGen-UserGuide.md#7-troubleshooting).

## Full guide

The full guide has every input, the thirty starter programs, the advanced gallery and a one-page reference card.

The [ColorGen user guide](../../User/ColorGen-UserGuide.md) and its one-page [8. Reference card](../../User/ColorGen-UserGuide.md#8-reference-card).

## See also

- [ColorGen UserGuide](../../User/ColorGen-UserGuide.md)
