---
id: authoring/calcgen
title: CalcGen
aliases: [CalcGenText, CalcGen]
category: authoring
contexts: [form.calcgen, type.UserEquation]
related: [User/CalcGen-UserGuide.md]
types: [UserEquation]
---

# CalcGen

## CalcGen — User Equation editor

CalcGen turns one line of fractal math into a fully validated
calculator with five execution paths (scalar, AVX2, perturbation, BLA,
ILGPU GPU). Open via:

```text
  Toolbar → Type → User Equation
  Then:    Params  (or the per-region default)
```

Turn on the editor's CalcGen toggle for its three actions:

```text
  Compile & Load        Compile in the background, swap onto the live
                        render.  Lives until app close (or an edit).
  Compile + Save        The same, and reload it on the next launch.
  Generate via CalcGen  Write Calculators\Generated\{Name}Calculator.cs.
                        Rebuild the app to pick it up.
```

The report line beside them says what CalcGen accelerates for the
current equation.  CalcGen reads the same equation language as the
live view (see the User Equation help); the table below is the
quick reference.

## Grammar

```text
  z_{n+1} = <expression>

  Construct        Example                      Notes
  ---------------  ---------------------------  ------------------------
  Variable z       z                            Current iterate
  Variable c       c                            Pixel coordinate
  Real literal     2, 0.5, 1e-3                 Lifted to (n, 0)
  Add / Sub        z + c   z - c
  Multiply         z*z   2*c
  Divide           z / (z + 1)                  Disables PT / BLA
  Power            z^2   z^2.5   z^-1           Any exponent; -z^2 = -(z^2)
  Parens           (z + c) * (z - c)
  Unary minus      -z
  Conjugate        conj(z)                      Disables PT / BLA / DE
  Component fold   fold(z) = (|zr|, |zi|)       Burning Ship
  Square shortcut  sqr(z)                       = z*z
  Real / imag      re(z), im(z)                 Lifts real scalar
  Magnitude        abs(z)                       Lifts |z|
  Squared mag.     norm(z)                      |z|², cheap bailout test
  Trig / exp / log sin cos exp log              Holomorphic; DE kept
  Previous iter    prev                         z_{n-1} (Phoenix)
  Iter index       iter (or n)                  Real scalar
  Conditional      if cond then a else b        Also cond ? a : b
  Comparisons      < <= > >= == !=              Combine with && || !
  Local name       let w = z*z in w + c
```

## Execution-path gating

```text
  Construct used         Scalar AVX2 PT  BLA DE  DD/QD GPU
  ---------------------  ------ ---- --  --- --  ----- ---
  Polynomial in z (+ c)    Y     Y   Y   Y   Y    Y    Y
  Division                 Y     Y   .   .   Y    .    Y
  conj / fold              Y     Y   .   .   .    .    Y
  Transcendentals          Y     Y   .   .   Y    deg  Y
  if / else                Y     Y   .   .   Y    .    Y
  prev                     Y     Y   .   .   .    Y    Y
  iter / n                 Y     Y   .   Y   Y    Y    Y
```

The status bar shows the live path label: SP / AVX2 / PT / BLA / DD-HP
/ QD-PT etc.

## Examples

```text
Mandelbrot family
    z*z + c                              Classic
    z^3 + c                              Multibrot cubic
    z^4 + c                              Quartic
    z^3 - z + c                          Two-term cubic
    (z^4 + z^2)/2 + c                    Mixed-degree
    (z*z - 1)/(z + 1) + c                Rational (Mandelbrot-shell)

Burning Ship / Tricorn
    fold(z)*fold(z) + c                  Burning Ship
    conj(z)*conj(z) + c                  Tricorn
    conj(fold(z))^2 + c                  Hybrid

Phoenix
    z*z + c + 0.5*prev                   Classic Phoenix
    z*z - 0.5*prev + c                   Negative feedback
    z^3 + 0.4*prev + c                   Cubic Phoenix
    z*z + 0.3*prev - 0.1*prev*prev + c   Two-tap

Transcendental
    exp(z) + c
    sin(z) + c
    log(z*z) + c
    0.5*z + sin(z) + c                   Damped oscillator

Conditional / iteration aware
    if norm(z) < 1 then z*z + c else z*z - c
    if re(z) > 0 then z*z + c else conj(z)*conj(z) + c
    if (iter % 4) < 2 then z*z + c else z*z - c
    sin(z + 0.01*iter) + c               Iter-driven phase
```

## Editor workflow

```text
  Save…       Name + persist (%APPDATA%\FracturingFog\userequations.json).
  Delete      Remove the selected saved entry only.
  Promote to fractal list
              Surface the saved entry as a first-class dropdown item.
  Rotation°   Visual post-rotation of the iteration plane.
              +90 / -90 / Reset for quick adjustments.
```

The status line shows "✓ Equation parses" (green) or the error with
line + col (yellow); the live view re-renders about two seconds after
typing stops.  The CalcGen state line shows Compiling… / Compiled /
Compile failed.

## CLI

```text
  dotnet build CalculatorGen\CalculatorGen.csproj -c Release
  dotnet run --project CalculatorGen -c Release -- ^
      --equation "z*z + c" --name MandelbrotZ2 ^
      --out Calculators\Generated --selftest

Flags: --equation "...", --name <Name>, --out <dir>, --selftest,
       --bailout <R>.
```

## Troubleshooting

```text
  Unknown function 'X'      Typo; the message suggests the closest name
                            and Ctrl+. applies it.
  "real or complex         The value's kind depends on the pixel; wrap
   depending on …"          it in re(), im(), abs() or norm().
  Deep zoom drops to scalar Construct disables PT/BLA — see gating table.
  Black past 1e13           Conj/Fold/Prev gate DD/QD HpDirect off.
                            Switch to a polynomial form.
  Compile failed            The generated-code diagnostic follows.
```

## Full guide

```text
  Docs\User\CalcGen-UserGuide.md
                               User-facing reference + 30 examples.
  Docs\Technical\Equation-Language.md
                               The language specification.
  Docs\CalculatorGen-Architecture.md
                               Generator internals (for modifiers).
```

## See also

- [CalcGen UserGuide](../../User/CalcGen-UserGuide.md)
