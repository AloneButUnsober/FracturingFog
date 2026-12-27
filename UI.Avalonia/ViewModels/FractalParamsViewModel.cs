// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reactive;
using System.Runtime.CompilerServices;
using global::Avalonia.Threading;
using FracturingFog;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>
/// Avalonia port of the legacy WinForms <c>FractalParamsDialog</c>.
/// Wraps an existing <see cref="FractalParameters"/> instance + the active
/// <see cref="FractalType"/> and exposes per-type observable properties + a
/// set of section-visibility flags so a single .axaml can render the right
/// sub-set of controls without a code-behind switch.
/// </summary>
public sealed partial class FractalParamsViewModel : ViewModelBase
{
    private readonly FractalParameters _p;
    private readonly Func<string, (double a, double b, double c, double d)>? _attractorDefaults;
    private readonly Func<IReadOnlyList<string>>? _layerThemeNamesProvider;
    private bool _suppress;

    public FractalParamsViewModel(
        FractalType type,
        FractalParameters parameters,
        IReadOnlyList<string>? ifsPresets = null,
        IReadOnlyList<string>? lsystemPresets = null,
        IReadOnlyList<string>? attractorPresets = null,
        Func<string, (double a, double b, double c, double d)>? attractorDefaults = null,
        IReadOnlyList<string>? flamePresets = null,
        AudioModulationManager? audioModulation = null,
        Func<IReadOnlyList<string>>? layerThemeNames = null)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        FractalType = type;
        _p = parameters;
        _attractorDefaults = attractorDefaults;
        _layerThemeNamesProvider = layerThemeNames;

        IfsPresets = ifsPresets ?? Array.Empty<string>();
        LSystemPresets = lsystemPresets ?? Array.Empty<string>();
        AttractorPresets = attractorPresets ?? new[] { "Clifford", "De Jong", "Hopalong", "Lorenz" };
        FlamePresets = flamePresets ?? Array.Empty<string>();

        LoadFromParams();

        // #263 P4c — inline audio-reactive affordance. One row per animatable
        // scalar of this fractal type (Complex kinds excluded — out of P4 scope),
        // each bound to the shared app-scoped AudioModulationManager so a toggle
        // here and the central Audio Settings matrix edit the same binding.
        if (audioModulation != null)
        {
            var rows = new List<AudioBindingRowViewModel>();
            foreach (var d in FractalAnimatableParamsMap.For(type))
            {
                if (d.Kind == AnimatableParamKind.Complex) continue;
                var row = new AudioBindingRowViewModel(d, audioModulation);
                // #1431 — Flow only shows with Morph on; turning on its audio
                // drive turns Morph on so the binding is visible at once.
                AudioBindingRowViewModel.TurnMorphOnWithFlow(row, () => AcidWarpMorph = true);
                rows.Add(row);
            }
            AudioDrivableParams = rows;
            // #1434 — recipe presets above the rows; side settings (e.g. Morph)
            // land on this VM's params and re-render.
            if (rows.Count > 0)
                AudioRecipes = new AudioRecipePickerViewModel(audioModulation, type, rows,
                    AudioRecipePickerViewModel.SettingsOn(_p, () => { Refresh(); Fire(); }));
        }

        CloseCommand = ReactiveCommand.Create(() =>
        {
            StopAnimations();
            CloseRequested?.Invoke(this, EventArgs.Empty);
        });
        ToggleJuliaAnimateCommand   = ReactiveCommand.Create(ToggleJuliaAnimate);
        ToggleLSystemSweepCommand   = ReactiveCommand.Create(ToggleLSystemSweep);
        ExportMeshCommand           = ReactiveCommand.Create(() => ExportMeshRequested?.Invoke());
        ExportReliefMeshCommand     = ReactiveCommand.Create(() => ExportReliefMeshRequested?.Invoke());
        LockReliefHeightCommand     = ReactiveCommand.Create(LockReliefHeight);   // #1026
        PickDropColorCommand        = ReactiveCommand.CreateFromTask(PickDropColorAsync);
        // #876 — Kleinian custom sphere-list editor commands.
        AddKleinianSphereCommand        = ReactiveCommand.Create(AddKleinianSphere);
        LoadKleinianPresetSpheresCommand = ReactiveCommand.Create(LoadKleinianPresetSpheres);
        ImportKleinianSpheresCommand    = ReactiveCommand.Create(ImportKleinianSpheres);
    }

    // Load every cached backing field from the wrapped FractalParameters. Shared
    // by the constructor and Refresh(); getters that read _p live don't need this,
    // but the cached scalars (_juliaR, _bulbPower, …) do.
    private void LoadFromParams()
    {
        _juliaR = _p.JuliaC.Real;
        _juliaI = _p.JuliaC.Imaginary;
        _faithfulImplosion = _p.FaithfulImplosion;
        _faithfulP = _p.FaithfulImplosionP;
        _faithfulQ = _p.FaithfulImplosionQ;
        _faithfulSatellite = _p.FaithfulImplosionSatellite;
        _faithfulParentP = _p.FaithfulImplosionParentP;
        _faithfulParentQ = _p.FaithfulImplosionParentQ;
        _faithfulParentPath = _p.FaithfulImplosionParentPath;
        _multibrotD = _p.MultibrotExponent;
        _phoenixR = _p.PhoenixP.Real;
        _phoenixI = _p.PhoenixP.Imaginary;
        _glynnR = _p.GlynnC.Real;
        _glynnI = _p.GlynnC.Imaginary;
        _logisticBurnIn = _p.LogisticBurnIn;
        _logisticSeed = _p.LogisticSeed;
        _lyapunovSequence = _p.LyapunovSequence;
        _lyapunovWarmup = _p.LyapunovWarmup;
        _transMap = _p.TranscendentalMap;
        _transLambdaRe = _p.TranscendentalLambdaRe;
        _transLambdaIm = _p.TranscendentalLambdaIm;
        _transBailout = _p.TranscendentalBailout;
        _secantOffsetR = _p.SecantInitialOffset.Real;
        _secantOffsetI = _p.SecantInitialOffset.Imaginary;
        _spiderCDecay = _p.SpiderCDecay;
        _newtonExponent = _p.NewtonExponent;
        _newtonRelaxation = _p.NewtonRelaxation;
        _novaJuliaMode = _p.NovaJuliaMode;          // #1294
        _novaZ0R = _p.NovaZ0.Real;
        _novaZ0I = _p.NovaZ0.Imaginary;
        _novaCR = _p.NovaJuliaC.Real;
        _novaCI = _p.NovaJuliaC.Imaginary;
        _chaosEarlyOut = _p.ChaosEarlyOut;          // #1980
        _chaosEarlyOutLog10 = _p.ChaosEarlyOutLog10;
        _ifsPresetName = _p.IFSPresetName;
        _ifsIterations = _p.IFSIterations;
        _lsystemPresetName = _p.LSystemPresetName;
        _lsystemDepth = _p.LSystemDepth;
        _attractorPresetName = _p.AttractorPresetName;
        _attractorIterations = _p.AttractorIterations;
        _attractorA = _p.AttractorA;
        _attractorB = _p.AttractorB;
        _attractorC = _p.AttractorC;
        _attractorD = _p.AttractorD;
        _buddhaSamples = _p.BuddhaSamples;
        _buddhaIterLow = _p.BuddhaIterLow;
        _buddhaIterMid = _p.BuddhaIterMid;
        _buddhaIterHigh = _p.BuddhaIterHigh;
        _buddhaMinIter = _p.BuddhaMinIter;
        _buddhaColorMode = _p.BuddhaColorMode;
        _buddhaQualityMode = _p.BuddhaQualityMode;
        _buddhaMetropolis = _p.BuddhaMetropolis;
        _buddhaProgressive = _p.BuddhaProgressive;
        _buddhaZoomCompensation = _p.BuddhaZoomCompensation;
        _buddhaScaleSamplesWithWindow = _p.BuddhaScaleSamplesWithWindow;
        _buddhaSeed = _p.BuddhaSeed;
        _bulbPower = _p.BulbPower;
        _bulbIterations = _p.BulbIterations;
        _bulbCameraTheta = _p.BulbCameraTheta;
        _bulbCameraPhi = _p.BulbCameraPhi;
        _bulbCameraDistance = _p.BulbCameraDistance;
        _mandelboxScale = _p.MandelboxScale;
        _mandelboxFixedRadius = _p.MandelboxFixedRadius;
        _mandelboxMinRadius = _p.MandelboxMinRadius;
        _mandelboxIterations = _p.MandelboxIterations;
        _mandelboxCameraTheta = _p.MandelboxCameraTheta;
        _mandelboxCameraPhi = _p.MandelboxCameraPhi;
        _mandelboxCameraDistance = _p.MandelboxCameraDistance;
        _kifsFold = _p.KifsFold;
        _kifsIterations = _p.KifsIterations;
        _kifsScale = _p.KifsScale;
        _kifsOffsetX = _p.KifsOffsetX;
        _kifsOffsetY = _p.KifsOffsetY;
        _kifsOffsetZ = _p.KifsOffsetZ;
        _kifsCameraTheta = _p.KifsCameraTheta;
        _kifsCameraPhi = _p.KifsCameraPhi;
        _kifsCameraDistance = _p.KifsCameraDistance;
        _qjCX = _p.QJuliaCX;
        _qjCY = _p.QJuliaCY;
        _qjCZ = _p.QJuliaCZ;
        _qjCW = _p.QJuliaCW;
        _qjSliceW = _p.QJuliaSliceW;
        _qjIterations = _p.QJuliaIterations;
        _qjCameraTheta = _p.QJuliaCameraTheta;
        _qjCameraPhi = _p.QJuliaCameraPhi;
        _qjCameraDistance = _p.QJuliaCameraDistance;
        _qmSliceW = _p.QMandelSliceW;
        _qmDualColor = _p.QMandelDualOrbitColor;
        _qmDualSeedX = _p.QMandelDualSeedX;
        _qmDualSeedY = _p.QMandelDualSeedY;
        _qmDualSeedZ = _p.QMandelDualSeedZ;
        _qmIterations = _p.QMandelIterations;
        _qmCameraTheta = _p.QMandelCameraTheta;
        _qmCameraPhi = _p.QMandelCameraPhi;
        _qmCameraDistance = _p.QMandelCameraDistance;
        _plasmaRoughness = _p.PlasmaRoughness;
        _plasmaSeed = _p.PlasmaSeed;
        _acidWarpPattern = _p.AcidWarpPattern;
        _acidWarpFrequency = _p.AcidWarpFrequency;
        _acidWarpCenterX = _p.AcidWarpCenterX;
        _acidWarpCenterY = _p.AcidWarpCenterY;
        _acidWarpSeed = _p.AcidWarpSeed;
        _acidWarpWarpStrength = _p.AcidWarpWarpStrength;
        _acidWarpMorph = _p.AcidWarpMorph;
        _acidWarpFlow = _p.AcidWarpFlow;
        _domainWarpEnabled = _p.DomainWarpEnabled;
        _domainWarpStrength = _p.DomainWarpStrength;
        _domainWarpFrequency = _p.DomainWarpFrequency;
        _apolloDepth = _p.ApollonianDepth;
        _apolloMinPx = _p.ApollonianMinPixelRadius;
        _apolloColorByDepth = _p.ApollonianColorByDepth;
        _apolloRelief = _p.ApollonianRelief;
        _rtCount = _p.RandomTileCount;
        _rtSizeExponent = _p.RandomTileSizeExponent;
        _rtSeed = _p.RandomTileSeed;
        _rtGap = _p.RandomTileGap;
        _rtMinPx = _p.RandomTileMinPixelRadius;
        _rtColorByIndex = _p.RandomTileColorByIndex;
        _rtRelief = _p.RandomTileRelief;
        _rtShape = _p.RandomTileShape;
        _billiardGeometry = _p.BilliardGeometry;
        _billiardDiskCount = _p.BilliardDiskCount;
        _billiardPolygonSides = _p.BilliardPolygonSides;
        _billiardPolygonFill = _p.BilliardPolygonFill;
        _billiardLatticeRotation = _p.BilliardLatticeRotation;
        _billiardDiskRadius = _p.BilliardDiskRadius;
        _billiardSeparation = _p.BilliardSeparation;
        _billiardMaxBounces = _p.BilliardMaxBounces;
        _billiardGateCount = _p.BilliardGateCount;
        _billiardSeed = _p.BilliardSeed;
        _billiardLaunchMode = _p.BilliardLaunchMode;
        _billiardGateMode = _p.BilliardGateMode;
        _billiardMuteMisses = _p.BilliardMuteMisses;
        _raysSweep = _p.BilliardRaysSweep;
        _raysCount = _p.BilliardRaysCount;
        _raysAngleCount = _p.BilliardRaysAngleCount;
        _raysAngle = _p.BilliardRaysAngle;
        _raysSpread = _p.BilliardRaysSpread;
        _raysSourceX = _p.BilliardRaysSourceX;
        _raysSourceY = _p.BilliardRaysSourceY;
        _raysSeed = _p.BilliardRaysSeed;
        _raysMinBounces = _p.BilliardRaysMinBounces;
        _raysShowDisks = _p.BilliardRaysShowDisks;
        _bhLayout = _p.BlackHoleLayout;
        _bhMass1 = _p.BlackHoleMass1;
        _bhMass2 = _p.BlackHoleMass2;
        _bhSeparation = _p.BlackHoleSeparation;
        _bhCustom = _p.BlackHoleCustom;
        _bhLens = _p.BlackHoleLensSource ?? ""; _bhLensCapture = _p.BlackHoleLensCapture;
        _bhDistance = _p.BlackHoleCameraDistance;
        _bhInclination = _p.BlackHoleInclination;
        _bhAzimuth = _p.BlackHoleAzimuth;
        _bhCapture = _p.BlackHoleCaptureFraction;
        _bhTolerance = _p.BlackHoleTolerance;
        _bhMaxSteps = _p.BlackHoleMaxSteps;
        _bhChannel = _p.BlackHoleChannel;
        _bhShadeFates = _p.BlackHoleShadeFates;
        _bhChannelScale = _p.BlackHoleChannelScale;
        _bhProjection = _p.BlackHoleProjection;
        _bhSky = _p.BlackHoleSky;
        _bhSkyDivisions = _p.BlackHoleSkyDivisions;
        _bhSkySeed = _p.BlackHoleSkySeed;
        _bhSkyRotation = _p.BlackHoleSkyRotation;
        _bhSolidBlocks = _p.BlackHoleSolidBlocks;
        _bhGpuPrecision = _p.BlackHoleGpuPrecision;
        _bhDdEdges = _p.BlackHoleDdEdges;
        _hhEnergy = _p.HenonHeilesEnergy;
        _hhView = _p.HenonHeilesView;
        _hhLaunch = _p.HenonHeilesLaunch;
        _hhLaunchAngle = _p.HenonHeilesLaunchAngle;
        _hhChannel = _p.HenonHeilesChannel;
        _hhChannelScale = _p.HenonHeilesChannelScale;
        _hhMaxTime = _p.HenonHeilesMaxTime;
        _hhTolerance = _p.HenonHeilesTolerance;
        _hhGpuPrecision = _p.HenonHeilesGpuPrecision; _hhShadeExits = _p.HenonHeilesShadeExits; _hhSolidBlocks = _p.HenonHeilesSolidBlocks;
        _tbView = _p.ThreeBodyView;
        _tbMu = _p.ThreeBodyMassRatio;
        _tbJacobi = _p.ThreeBodyJacobi;
        _tbLaunch = _p.ThreeBodyLaunch;
        _tbLaunchAngle = _p.ThreeBodyLaunchAngle;
        _tbCrash = _p.ThreeBodyCrashRadius;
        _tbEscape = _p.ThreeBodyEscapeRadius;
        _tbMaxTime = _p.ThreeBodyMaxTime;
        _tbTolerance = _p.ThreeBodyTolerance;
        _tbNewton = _p.ThreeBodyNewtonIterations;
        _tbGpuPrecision = _p.ThreeBodyGpuPrecision;
        _mbView = _p.MagBhView;
        _mbField = _p.MagBhField;
        _mbBranch = _p.MagBhBranch;
        _mbEnergy = _p.MagBhEnergy;
        _mbL = _p.MagBhAngularMomentum;
        _mbAngle = _p.MagBhLaunchAngle;
        _mbEscape = _p.MagBhEscapeHeight;
        _mbMaxTime = _p.MagBhMaxTime;
        _mbTolerance = _p.MagBhTolerance;
        _mbGpuPrecision = _p.MagBhGpuPrecision;
        _sbQ = _p.SpinBinMassRatio; _sbChi1 = _p.SpinBinChi1; _sbChi2 = _p.SpinBinChi2;
        _sbPhi1 = _p.SpinBinPhi1; _sbPhi2 = _p.SpinBinPhi2; _sbR0 = _p.SpinBinSeparation; _sbV0 = _p.SpinBinVelocity;
        _sbRr = _p.SpinBinRadiationReaction; _sbOutcome = _p.SpinBinOutcome; _sbMerge = _p.SpinBinMergeRadius;
        _sbSeparate = _p.SpinBinSeparateRadius; _sbOrbits = _p.SpinBinMaxOrbits; _sbTol = _p.SpinBinTolerance;
        _sbGpuPrecision = _p.SpinBinGpuPrecision;
        _mxView = _p.MixView; _mxUExit = _p.MixUExit; _mxOmegaDot = _p.MixOmegaDot; _mxOmega = _p.MixOmega;
        _mxAlphaDot = _p.MixAlphaDot; _mxBetaDot = _p.MixBetaDot; _mxMaxTime = _p.MixMaxTime; _mxTol = _p.MixTolerance;
        _brView = _p.BhRingView; _brMass = _p.BhRingMass; _brRadius = _p.BhRingRadius; _brE = _p.BhRingEnergy;
        _brL = _p.BhRingAngularMomentum; _brVs = _p.BhRingVelocityScale; _brOrbits = _p.BhRingOrbits;
        _brOrbitTime = _p.BhRingOrbitTime; _brFateTime = _p.BhRingFateTime; _brColour = _p.BhRingColour; _brTol = _p.BhRingTolerance;
        _upSource = _p.UserPotentialSource ?? ""; _upE = _p.UserPotentialEnergy; _upView = _p.UserPotentialView;
        _upLaunch = _p.UserPotentialLaunch; _upAngle = _p.UserPotentialLaunchAngle; _upRadius = _p.UserPotentialExitRadius;
        _upSectors = _p.UserPotentialSectors; _upOffset = _p.UserPotentialSectorOffset; _upExitIf = _p.UserPotentialExitIf ?? "";
        _upRotating = _p.UserPotentialRotating; _upMaxTime = _p.UserPotentialMaxTime; _upTol = _p.UserPotentialTolerance;
        _upMaxStep = _p.UserPotentialMaxStep;
        _uhSource = _p.UserHamSource ?? ""; _uhN = _p.UserHamDimension; _uhA = _p.UserHamAxisA ?? ""; _uhB = _p.UserHamAxisB ?? "";
        _uhFixed = _p.UserHamFixed ?? ""; _uhSolve = _p.UserHamSolveFor ?? ""; _uhSign = _p.UserHamSolveSign; _uhE = _p.UserHamEnergy;
        _uhRadius = _p.UserHamExitRadius; _uhSectors = _p.UserHamSectors; _uhOffset = _p.UserHamSectorOffset; _uhExitIf = _p.UserHamExitIf ?? "";
        _mlLayout = _p.MicroLayout; _mlKs = _p.MicroKappaStars; _mlKc = _p.MicroKappaSmooth; _mlG = _p.MicroShear;
        _mlR = _p.MicroFieldRadius; _mlSeed = _p.MicroSeed; _mlMass = _p.MicroMassFunction; _mlMin = _p.MicroMassMin;
        _mlRpp = _p.MicroRaysPerPixel; _mlPad = _p.MicroPad; _mlScale = _p.MicroColourScale;
        _mlCurve = _p.MicroLightCurve; _mlTx = _p.MicroTrackX; _mlTy = _p.MicroTrackY; _mlTa = _p.MicroTrackAngle;
        _cwGen = _p.CosmicWebGenerator; _cwSeed = _p.CosmicWebSeed; _cwBox = _p.CosmicWebBoxSize; _cwClumps = _p.CosmicWebClumps;
        _cwPlace = _p.CosmicWebPlacement; _cwEta = _p.CosmicWebEta; _cwLambda = _p.CosmicWebLambda; _cwFirst = _p.CosmicWebFirstRatio;
        _cwTop = _p.CosmicWebTopSize; _cwLevelMode = _p.CosmicWebLevelMode; _cwLevels = _p.CosmicWebLevels; _cwCap = _p.CosmicWebPointCap;
        _cwSize = _p.CosmicWebPointSize; _cwFade = _p.CosmicWebDepthFade;
        _cwColour = _p.CosmicWebColour; _cwGamma = _p.CosmicWebGamma;
        _cwGrid = _p.CosmicWebGrid; _cwIndex = _p.CosmicWebSpectralIndex; _cwSmooth = _p.CosmicWebSmoothing; _cwGrowth = _p.CosmicWebGrowth;
        _cwMeasure = _p.CosmicWebMeasure; _cwSample = _p.CosmicWebMeasureSample; _cwDOverlay = _p.CosmicWebDimensionOverlay;
        _cwVorNuclei = _p.CosmicWebVoronoiNuclei; _cwVorPoints = _p.CosmicWebVoronoiPoints; _cwVorField = _p.CosmicWebVoronoiField;
        _cwVorWalls = _p.CosmicWebVoronoiWalls; _cwVorFil = _p.CosmicWebVoronoiFilaments; _cwVorClus = _p.CosmicWebVoronoiClusters; _cwVorThick = _p.CosmicWebVoronoiThickness;
        _cwRender = _p.CosmicWebRender; _cwVGrid = _p.CosmicWebVolumeGrid; _cwVSmooth = _p.CosmicWebVolumeSmoothing;
        _cwVOpacity = _p.CosmicWebVolumeOpacity; _cwVSteps = _p.CosmicWebVolumeSteps; _cwVBright = _p.CosmicWebVolumeBrightness;
        _cwDist = _p.CosmicWebCameraDistance; _cwTheta = _p.CosmicWebCameraTheta; _cwPhi = _p.CosmicWebCameraPhi;
        _uhMaxTime = _p.UserHamMaxTime; _uhTol = _p.UserHamTolerance; _uhMaxStep = _p.UserHamMaxStep; _uhProject = _p.UserHamProjectEvery;
        LoadUserSystem();   // #2161
        LoadPhysicsColouring();   // #2262
        _basins?.Reload();   // #2285
        _lyapunov?.Reload();   // #2234
        _reliability?.Reload();   // #2235
        _mathPlaneScene = _p.MathPlaneScene ?? string.Empty;
        UpdateMathPlaneSceneError();
        _raysColorSource = _p.BilliardRaysColorSource;
        _raysMode = _p.BilliardRaysMode;
        _raysCrossWindow = _p.BilliardRaysCrossingWindow;
        _raysCrossValue = _p.BilliardRaysCrossingValue;
        _raysSelfCross = _p.BilliardRaysSelfCrossings;
        _raysDivValue = _p.BilliardRaysDivergenceValue;
        _raysEscColour = _p.BilliardRaysEscapedColour;
        _raysEscRule = _p.BilliardRaysEscapeRule;
        _raysEscDist = _p.BilliardRaysEscapeDistance;
        _raysDiskRelief = _p.BilliardRaysDiskRelief;
        _raysDiskHeight = _p.BilliardRaysDiskHeight;
        _raysDiskProfile = _p.BilliardRaysDiskProfile;
        _raysProgress = _p.BilliardRaysProgress;
        _precLowTier = _p.PrecisionLowTier;
        _precHighTier = _p.PrecisionHighTier;
        _precMetric = _p.PrecisionDiffMetric;
        // #864 — Dual-orbit escape-geometry.
        _dualMap = _p.DualOrbitMap;
        _dualField = _p.DualOrbitField;
        _dualCSeedX = _p.DualOrbitCSeedX;
        _dualCSeedY = _p.DualOrbitCSeedY;
        _dualCSeedZ = _p.DualOrbitCSeedZ;
        _dualSZ = _p.DualOrbitSZ;
        _dualCEqualsS = _p.DualOrbitCEqualsS;
        _dualBailout = _p.DualOrbitBailout;
        _dualRatioSpan = _p.DualOrbitRatioSpan;
        _dualLyapSpan = _p.DualOrbitLyapunovSpan;
        _dualDivRatio = _p.DualOrbitDivergenceRatio;
        _dualSliceAxes = _p.DualOrbitSliceAxes;
        _dualSX = _p.DualOrbitSX;
        _dualSY = _p.DualOrbitSY;
        _dualColorMode = _p.DualOrbitColorMode;
        _dualThemeZ = _p.DualOrbitThemeZ;
        _dualThemeC = _p.DualOrbitThemeC;
        _dualLayerBlend = _p.DualOrbitLayerBlend;
        _dualOpacityZ = _p.DualOrbitOpacityZ;
        _dualOpacityC = _p.DualOrbitOpacityC;
        // #893 — Indra's Pearls 2D group.
        _indrasFamily = _p.IndrasFamily;
        _indrasMuRe = _p.IndrasMaskitMuRe;
        _indrasMuIm = _p.IndrasMaskitMuIm;
        _indrasTaRe = _p.IndrasGrandmaTaRe;
        _indrasTaIm = _p.IndrasGrandmaTaIm;
        _indrasTbRe = _p.IndrasGrandmaTbRe;
        _indrasTbIm = _p.IndrasGrandmaTbIm;
        _indrasSecondSol = _p.IndrasGrandmaSecondSolution;
        _indrasCRe = _p.IndrasRileyCRe;
        _indrasCIm = _p.IndrasRileyCIm;
        _indrasDepth = _p.IndrasMaxWordDepth;
        _indrasRenderMode = _p.IndrasRenderMode;
        _indrasColorSource = _p.IndrasColorSource;
        _kleinPreset = _p.KleinianPreset;
        _kleinNecklace = _p.KleinianNecklaceCount;
        InitKleinianSpheres();   // #876 — repopulate the editor from the reloaded params
        _kleinRotAngle = _p.KleinianRotationAngle;
        _kleinRotAxisX = _p.KleinianRotationAxisX;
        _kleinRotAxisY = _p.KleinianRotationAxisY;
        _kleinRotAxisZ = _p.KleinianRotationAxisZ;
        _kleinColorSrc = _p.KleinianColorSource;
        _kleinDeFactor = _p.KleinianDeFactor;
        _marchRelax = _p.MarchRelaxation;   // #1335
        _kleinIter = _p.KleinianIterations;
        _kleinScale = _p.KleinianSphereScale;
        _kleinCameraTheta = _p.KleinianCameraTheta;
        _mirrorRadiusScale = _p.MirrorSpheresRadiusScale;
        _mirrorMaxBounces = _p.MirrorSpheresMaxBounces;
        _mirrorReflectance = _p.MirrorSpheresReflectance;
        _mirrorMuteMisses = _p.MirrorSpheresMuteMisses;
        _mirrorCameraTheta = _p.MirrorSpheresCameraTheta;
        _mirrorCameraPhi = _p.MirrorSpheresCameraPhi;
        _mirrorCameraDistance = _p.MirrorSpheresCameraDistance;
        _mirrorMode = _p.MirrorSpheresMode;
        _mirrorOpeningColors = _p.MirrorSpheresOpeningColors;
        _mirrorViewerBlack = _p.MirrorSpheresViewerBlack;
        _mirrorFresnel = _p.MirrorSpheresFresnel;
        _mirrorOrientation = _p.MirrorSpheresOrientation;
        _mirrorRoomColor = _p.MirrorSpheresRoomColor;
        _kleinCameraPhi = _p.KleinianCameraPhi;
        _kleinCameraDistance = _p.KleinianCameraDistance;
        _dlaParticles = _p.DlaParticles;
        _dlaSeed = _p.DlaSeed;
        _bcSliceW = _p.BicomplexSliceW;
        _bcSliceAxis = _p.BicomplexSliceAxis;
        _bcIterations = _p.BicomplexIterations;
        _bcCameraTheta = _p.BicomplexCameraTheta;
        _bcCameraPhi = _p.BicomplexCameraPhi;
        _bcCameraDistance = _p.BicomplexCameraDistance;
        _cqSliceW = _p.CoquaternionSliceW;
        _cqIterations = _p.CoquaternionIterations;
        _cqCameraTheta = _p.CoquaternionCameraTheta;
        _cqCameraPhi = _p.CoquaternionCameraPhi;
        _cqCameraDistance = _p.CoquaternionCameraDistance;
        // #972 — dual-orbit volume.
        _dvSY = _p.DualOrbitVolumeSY;
        _dvSXCenter = _p.DualOrbitVolumeSXCenter;
        _dvHalfHeight = _p.DualOrbitVolumeHalfHeight;
        _dvIterations = _p.DualOrbitVolumeIterations;
        _dvColor = _p.DualOrbitVolumeColor;
        _dvCameraTheta = _p.DualOrbitVolumeCameraTheta;
        _dvCameraPhi = _p.DualOrbitVolumeCameraPhi;
        _dvCameraDistance = _p.DualOrbitVolumeCameraDistance;
        _flamePresetName = _p.FlamePresetName;
        _flameIterations = _p.FlameIterations;
        _flameGamma = _p.FlameGamma;
        _flameVibrancy = _p.FlameVibrancy;
        _flameUserMaps = _p.FlameUserMaps ?? string.Empty;
        FlameMapText.TryParse(_flameUserMaps, out _, out _flameUserMapsError);
        _flameCRe = _p.FlameCRe;
        _flameCIm = _p.FlameCIm;
    }

    /// <summary>Re-read every value from the wrapped <see cref="FractalParameters"/>
    /// and refresh all bound controls. Called when the parameters were mutated
    /// underneath this VM (e.g. a Region jump applied new Relief 3D / lighting
    /// settings while this window is open — #493). Getters that read <c>_p</c> live
    /// only need the notification; the cached scalars are re-loaded first.</summary>
    public void Refresh()
    {
        _suppress = true;
        try { LoadFromParams(); }
        finally { _suppress = false; }
        // Empty property name = "all properties changed": Avalonia re-reads every
        // binding on this DataContext.
        this.RaisePropertyChanged(string.Empty);
    }

    /// <summary>#135 — raised when the user asks to eyedrop a drop-colour. The
    /// host (AvaloniaShellBootstrap) drives the platform colour sampler and fills
    /// the args, mirroring the colour-theme editor's eyedropper.</summary>
    public event EventHandler<ThemeSampleColorEventArgs>? SampleColorRequested;

    /// <summary>Eyedrop a screen colour and append it to the isolate drop-colour
    /// list, enabling the colour cull on the first pick.</summary>
    private async System.Threading.Tasks.Task PickDropColorAsync()
    {
        var args = new ThemeSampleColorEventArgs();
        var handler = SampleColorRequested;
        handler?.Invoke(this, args);
        if (handler == null) { args.Completion.TrySetResult(true); return; }
        await args.Completion.Task;
        if (args.PickedR == null) return;
        string hex = $"FF{args.PickedR.Value:X2}{args.PickedG!.Value:X2}{args.PickedB!.Value:X2}";
        string cur = _p.Relief2DDropColorsCsv ?? "";
        Relief2DDropColorsCsv = string.IsNullOrWhiteSpace(cur) ? hex : cur.TrimEnd() + ", " + hex;
        Relief2DIsolateByColor = true;
    }

    /// <summary>Stop any running parameter animation. Host calls this when the
    /// dialog is closed via the window chrome (not the Close button) so the
    /// dispatcher timer doesn't leak past dialog lifetime. #962: an explicit stop,
    /// so the Julia orbit restores its pre-animation c.</summary>
    public void StopAnimations()
    {
        StopJuliaAnimate(restore: true);
        StopLSystemSweep();
        UnhookUserSystemSections();   // #2257
        UnhookCategories();   // #2267
    }

    public FractalType FractalType { get; }

    /// <summary>#263 P4c — audio-drivable scalar params for this fractal type
    /// (inline modulation rows). Empty when no manager was supplied or the type
    /// has no animatable scalars.</summary>
    public IReadOnlyList<AudioBindingRowViewModel> AudioDrivableParams { get; }
        = Array.Empty<AudioBindingRowViewModel>();
    public bool HasAudioReactiveParams => AudioDrivableParams.Count > 0;

    /// <summary>#1434 — audio recipe presets for this type (null without a manager).</summary>
    public AudioRecipePickerViewModel? AudioRecipes { get; }
    // Shown whenever the type has binding rows, even with no recipe on file yet,
    // so the user can save the first one.
    public bool HasAudioRecipes => AudioRecipes != null;

    public IReadOnlyList<string> IfsPresets { get; }
    public IReadOnlyList<string> LSystemPresets { get; }
    public IReadOnlyList<string> AttractorPresets { get; }
    public IReadOnlyList<string> FlamePresets { get; }

    public string Title => $"{FractalType} Parameters";
    public string EmptyStateText => $"{FractalType} has no tunable parameters.";

    public bool IsMandelbrot => FractalType == FractalType.Mandelbrot;
    public bool IsJulia => FractalType == FractalType.Julia;
    public bool IsMultibrot => FractalType == FractalType.Multibrot;
    /// <summary>#1343 / #1394 / #1811 — the families with solid-region skipping (their in-set area is full).</summary>
    public bool HasSolidRegionSkip => FracturingFog.Models.SolidRegionCapabilities.Supports(FractalType);
    public bool IsPhoenix => FractalType == FractalType.Phoenix;
    public bool IsGlynn => FractalType == FractalType.Glynn;
    public bool IsLogistic => FractalType == FractalType.Logistic;
    public bool IsLyapunov => FractalType == FractalType.Lyapunov;
    public bool IsTranscendentalJulia => FractalType == FractalType.TranscendentalJulia;
    public bool IsNewtonOrNova => FractalType is FractalType.Newton or FractalType.Nova or FractalType.Halley or FractalType.Secant;
    public bool IsSecant => FractalType == FractalType.Secant;
    public bool IsNova => FractalType == FractalType.Nova;   // #1294
    public bool IsChaosEarlyOutFamily => FractalType is FractalType.Newton or FractalType.Nova;   // #1980
    public bool IsRotationDomainFamily => FractalType is FractalType.Julia or FractalType.Phoenix   // #1981
        or FractalType.Magnet1 or FractalType.Magnet2 or FractalType.Newton or FractalType.Nova
        or FractalType.UserEquation;   // #1984
    public bool IsSpider => FractalType == FractalType.Spider;
    public bool IsIFS => FractalType == FractalType.IFS;
    public bool IsLSystem => FractalType == FractalType.LSystem;
    public bool IsStrangeAttractor => FractalType == FractalType.StrangeAttractor;
    public bool IsBuddhaBrot => FractalType is FractalType.BuddhaBrot
        or FractalType.Nebulabrot
        or FractalType.AntiBuddhabrot
        or FractalType.AntiNebulabrot
        or FractalType.DualBuddhabrot;
    /// <summary>#1124 — Dual Buddhabrot: shares the Buddhabrot sampler rows and
    /// adds the c-seed / channel rows.</summary>
    public bool IsDualBuddhabrot => FractalType == FractalType.DualBuddhabrot;
    public bool IsMandelbulb => FractalType == FractalType.Mandelbulb;
    public bool IsMandelbox => FractalType == FractalType.Mandelbox;
    public bool IsKifs => FractalType == FractalType.Kifs;
    public bool IsQuatJulia => FractalType == FractalType.QuaternionJulia;
    public bool IsQuatMandelbrot => FractalType == FractalType.QuaternionMandelbrot;
    public bool IsPlasma => FractalType == FractalType.Plasma;
    public bool IsAcidWarp => FractalType == FractalType.AcidWarp;
    public bool IsFlame => FractalType == FractalType.Flame;
    public bool IsApollonian => FractalType == FractalType.Apollonian;
    public bool IsKleinian => FractalType == FractalType.Kleinian;
    public bool IsMirrorSpheres => FractalType == FractalType.MirrorSpheres;
    public bool IsBicomplexMandelbrot => FractalType == FractalType.BicomplexMandelbrot;
    public bool IsCoquaternion => FractalType == FractalType.Coquaternion;
    public bool IsDualOrbitVolume => FractalType == FractalType.Julibrot;
    public bool IsDla => FractalType == FractalType.Dla;
    public bool IsRandomTile => FractalType == FractalType.RandomTile;
    public bool IsChaoticBilliard => FractalType == FractalType.ChaoticBilliard;
    /// <summary>#1506 — Billiard Rays (ray-density render of the same scene).</summary>
    public bool IsBilliardRays => FractalType == FractalType.BilliardRays;
    /// <summary>#1923 — black hole shadows (Majumdar-Papapetrou ray trace).</summary>
    public bool IsBlackHoleShadow => FractalType == FractalType.BlackHoleShadow;
    public bool IsHenonHeilesBasins => FractalType == FractalType.HenonHeilesBasins;   // #1942
    public bool IsThreeBodyBasins => FractalType == FractalType.ThreeBodyBasins;   // #1943
    public bool IsMagnetisedBlackHole => FractalType == FractalType.MagnetisedBlackHole;   // #1944
    public bool IsSpinningBinaryBasins => FractalType == FractalType.SpinningBinaryBasins;   // #1945
    public bool IsMixmasterBasins => FractalType == FractalType.MixmasterBasins;   // #1946
    public bool IsBlackHoleRingOrbits => FractalType == FractalType.BlackHoleRingOrbits;   // #1947
    public bool IsUserPotentialBasins => FractalType == FractalType.UserPotentialBasins;   // #1994
    public bool IsUserHamiltonianBasins => FractalType == FractalType.UserHamiltonianBasins;   // #1997
    public bool IsMicrolensingMap => FractalType == FractalType.MicrolensingMap;   // #1948
    public bool IsCosmicWeb => FractalType == FractalType.CosmicWeb;   // #2021
    /// <summary>Either billiard type: the shared scene controls (geometry, disks, bounces).</summary>
    public bool IsBilliardScene => IsChaoticBilliard || IsBilliardRays;
    /// <summary>#1548 — Math Plane (Cartesian plotter).</summary>
    public bool IsMathPlane => FractalType == FractalType.MathPlane;
    /// <summary>#1713 — Math Plane 3D.</summary>
    public bool IsMathPlane3D => FractalType == FractalType.MathPlane3D;
    public bool IsSlitCascade => FractalType == FractalType.SlitCascade;   // #1569
    public bool IsTalbotCarpet => FractalType == FractalType.TalbotCarpet; // #1570

    /// <summary>#1447 — opens / closes the ray-path inset (host-set; null hides nothing,
    /// the button just does nothing).</summary>
    public System.Windows.Input.ICommand? ShowBilliardRayInsetCommand { get; set; }
    public bool IsPrecisionField => FractalType == FractalType.PrecisionField;
    public bool IsDualOrbitEscape => FractalType == FractalType.JulibrotPair;
    // Indra's Pearls (#892). S1 has no user-facing params yet — the group /
    // trace / depth / render-mode controls land in S2 (#893); this flag exists
    // so the type is a known procedural family (no "unknown type" fallback).
    public bool IsIndrasPearls => FractalType == FractalType.IndrasPearls;
    public bool IsUserEquation => FractalType == FractalType.UserEquation;
    public bool IsSandbox => FractalType == FractalType.Sandbox;

    /// <summary>
    /// Visibility flag for the shared LightingFx section. True for every
    /// 3D raymarched fractal — those are the ones whose pixels flow through
    /// <c>ShadingPipeline</c>. 2D fractals get their lighting via theme
    /// objects (Phase 8) so this section stays hidden for them.
    /// </summary>
    public bool IsAny3DRaymarcher =>
        IsMandelbulb || IsMandelbox || IsKifs
        || IsQuatJulia || IsQuatMandelbrot
        || IsBicomplexMandelbrot || IsCoquaternion || IsKleinian || IsDualOrbitVolume || IsAmazingOctahedron
        || FractalType == FractalType.UserBulb;

    /// <summary>Show the "Open Lighting &amp; FX" launcher when the full shading
    /// stack applies: any 3D raymarcher, OR the Oblique 3D heightfield raymarch
    /// on a 2D fractal (#133) — the latter routes hits through the same
    /// <c>ShadingPipeline</c>, so soft shadow / AO / PBR / IBL / volumetric all
    /// reach it. Notified from the Relief2D toggles below.</summary>
    public bool ShowLightingFxLauncher =>
        IsAny3DRaymarcher || (IsRelief2DApplicable && Relief2DEnabled && Relief2DRaymarch);

    /// <summary>True when the Lighting &amp; FX dialog is open on the Oblique 3D
    /// Relief raymarch (a 2D fractal extruded to a heightfield), NOT a true 3D
    /// raymarcher. See <c>Docs/Technical/Lighting-FX-3D-vs-Relief3D.md</c>: Relief
    /// shares stage-1 per-hit shading (<c>ShadingPipeline.Shade</c>) but skips the
    /// stage-2 whole-buffer post chain the 3D calculators run, so the post-only
    /// knobs (Tone Map / Bloom / Lens / SSAO / Edge / Stereo / DoF) are no-ops on
    /// Relief. The dialog uses this to show a "these don't apply" banner.</summary>
    public bool IsReliefLightingContext =>
        !IsAny3DRaymarcher && IsRelief2DApplicable && Relief2DEnabled && Relief2DRaymarch;

    /// <summary>Inverse of <see cref="IsReliefLightingContext"/> for the dialog's
    /// <c>IsEnabled</c> gates: the stage-2 post passes (Tone Map / Bloom / Lens /
    /// SSAO / Edge ink / Stereo / the FX-dialog DoF, which Relief supersedes with
    /// its own <c>Relief2DDof*</c> knobs) run only on the true 3D-raymarch
    /// calculators. True = enable those controls; false (Relief) = grey them.</summary>
    public bool Stage2PostFxApplies => IsAny3DRaymarcher;

    /// <summary>S12 (#652) — the stage-2 post passes now wired onto Relief 3D run on
    /// BOTH a true 3D raymarcher and a Relief 3D raymarch context: Tone Map / Exposure
    /// / Bloom (S12.1, over the captured HDR beauty), Lens (S12.2), SSAO (S12.4),
    /// Edge ink (S12.3, over the relief normal + depth G-buffer) and Stereo (S12.5,
    /// depth-parallax SBS over the depth G-buffer). Only the FX-dialog DoF stays
    /// 3D-fractal only (<see cref="Stage2PostFxApplies"/>) — Relief has its own DoF
    /// knobs on the Relief 3D dialog.</summary>
    public bool ReliefStage2Applies => IsAny3DRaymarcher || IsReliefLightingContext;

    /// <summary>Native escape-time families (via <c>EscapeTimeCalculator</c>)
    /// plus <c>TearDrop</c> that share the <c>iter &gt;= maxIt</c> in-set
    /// invariant and now carry the global interior-alpha knob (#97). Julia /
    /// BurningShip / Tricorn / Multibrot / Phoenix / Magnet1 / Magnet2 / Glynn /
    /// Spider / TearDrop.</summary>
    public bool IsAny2DInteriorEscapeTime =>
        FractalType is FractalType.Julia
            or FractalType.BurningShip
            or FractalType.Tricorn
            or FractalType.Multibrot
            or FractalType.Phoenix
            or FractalType.Magnet1
            or FractalType.Magnet2
            or FractalType.Glynn
            or FractalType.Spider
            or FractalType.TearDrop;

    /// <summary>Generated polynomial calcs (source-gen'd, via the shared
    /// Calculator.template): Z2..Z5 / Tricorn / BurningShip. Same
    /// <c>iter &gt;= maxIt</c> in-set invariant → interior-alpha knob (#831).</summary>
    public bool IsGeneratedPolynomial =>
        FractalType is FractalType.GeneratedMandelbrotZ2
            or FractalType.GeneratedMandelbrotZ3
            or FractalType.GeneratedMandelbrotZ4
            or FractalType.GeneratedMandelbrotZ5
            or FractalType.GeneratedTricorn
            or FractalType.GeneratedBurningShip;

    /// <summary>Visibility flag for the 2D interior-alpha section (issues #96,
    /// #382, #97, #830, #831). True for the canonical Mandelbrot path, the DSL
    /// escape-time families (UserEquation, Sandbox), the native escape-time
    /// fleet + TearDrop (<see cref="IsAny2DInteriorEscapeTime"/>), the Newton
    /// family (<see cref="IsNewtonOrNova"/> — basin non-convergence), and the
    /// generated polynomial calcs (<see cref="IsGeneratedPolynomial"/>), and the
    /// dual-orbit field (#978 — pixels where the field has no value). All
    /// scale their in-set alpha by the global knob and composite over
    /// <c>Interior2DBackground</c>.</summary>
    public bool IsInteriorAlphaApplicable =>
        IsMandelbrot || IsUserEquation || IsSandbox
        || IsAny2DInteriorEscapeTime || IsNewtonOrNova || IsGeneratedPolynomial
        || IsDualOrbitEscape;

    /// <summary>Visibility flag for the 2D heightfield-relief section (#102, #139).
    /// True for every 2D family that exposes an <c>IHeightFieldSource</c> the
    /// render host can feed to <c>HeightfieldRelief2D</c> / the Oblique 3D
    /// raymarch: the escape-time kin (smooth iteration count), the root-finding
    /// families (iteration-to-convergence height, #139), the Buddhabrot family
    /// (orbit-density height, #139), and Apollonian (synthesised sphere-cap
    /// height, #139). 3D raymarchers are excluded (already true 3D).</summary>
    public bool IsRelief2DApplicable =>
        IsMandelbrot || IsJulia || IsMultibrot || IsPhoenix
        || IsGlynn || IsSpider
        || FractalType == FractalType.BurningShip
        || FractalType == FractalType.Tricorn
        || FractalType == FractalType.Magnet1
        || FractalType == FractalType.Magnet2
        || FractalType == FractalType.GeneratedTricorn
        || FractalType == FractalType.GeneratedBurningShip
        || FractalType == FractalType.GeneratedMandelbrotZ2
        || FractalType == FractalType.GeneratedMandelbrotZ3
        || FractalType == FractalType.GeneratedMandelbrotZ4
        || FractalType == FractalType.GeneratedMandelbrotZ5
        // #139 — root-finding (iteration height), Buddhabrot family (density
        // height), Apollonian (synthesised dome height).
        || FractalType == FractalType.Newton
        || FractalType == FractalType.Nova
        || FractalType == FractalType.Halley
        || IsBuddhaBrot
        || IsApollonian
        // Random tiling — synthesised sphere-cap dome height (same path as
        // Apollonian).
        || IsRandomTile
        // Chaotic billiard — bounce-count height field (#627).
        || IsChaoticBilliard
        // Billiard rays — log ray-density height field (#1506).
        || IsBilliardRays
        // Black hole shadows — log escape delay height field (#1923).
        || IsBlackHoleShadow
        // Hénon-Heiles basins — log escape time height field (#1942).
        || IsHenonHeilesBasins
        // Three-body basins — log fate time / Newton iterations height field (#1943).
        || IsThreeBodyBasins
        // Magnetised black hole — log proper time height field (#1944).
        || IsMagnetisedBlackHole
        // Spinning binaries — orbit count height field (#1945).
        || IsSpinningBinaryBasins
        // Mixmaster — log arc length height field (#1946).
        || IsMixmasterBasins || IsUserPotentialBasins || IsUserHamiltonianBasins || IsUserSystemBasins || IsMicrolensingMap
        // Precision field — divergence-scalar height field (#628).
        || IsPrecisionField
        // Dual-orbit escape-geometry (#864) — the derived scalar rides the
        // SmoothBuffer, so Relief 3D height works like PrecisionField.
        || IsDualOrbitEscape;

    /// <summary>Visibility flag for the cross-fractal domain-warp section
    /// (#253 / IDEA-3). True for the 2D escape-time family routed through
    /// <c>EscapeTimeCalculator</c> — the calculator that honours the warp.
    /// Mandelbrot is excluded: it runs on the dedicated deep-zoom calculator
    /// whose SIMD path the per-pixel warp doesn't touch.</summary>
    public bool SupportsDomainWarp =>
        IsJulia || IsMultibrot || IsPhoenix || IsGlynn || IsSpider
        || FractalType == FractalType.BurningShip
        || FractalType == FractalType.Tricorn
        || FractalType == FractalType.Magnet1
        || FractalType == FractalType.Magnet2;

    public bool HasNoParams =>
        !(IsJulia || IsMultibrot || IsPhoenix || IsGlynn || IsLogistic || IsLyapunov || IsTranscendentalJulia || IsSpider || IsNewtonOrNova || IsIFS
          || IsLSystem || IsStrangeAttractor || IsBuddhaBrot || IsMandelbulb || IsMandelbox || IsAmazingOctahedron || IsKifs
          || IsQuatJulia || IsQuatMandelbrot || IsPlasma || IsAcidWarp || IsFlame || IsApollonian || IsKleinian || IsMirrorSpheres
          || IsBicomplexMandelbrot || IsCoquaternion || IsDualOrbitVolume || IsDla || IsRandomTile || IsChaoticBilliard || IsBilliardRays || IsBlackHoleShadow || IsHenonHeilesBasins || IsThreeBodyBasins || IsMagnetisedBlackHole || IsSpinningBinaryBasins || IsMixmasterBasins || IsBlackHoleRingOrbits || IsUserPotentialBasins || IsUserHamiltonianBasins || IsUserSystemBasins || IsUserSystemVolume || IsMicrolensingMap || IsMathPlane || IsSlitCascade || IsTalbotCarpet || IsPrecisionField || IsDualOrbitEscape || IsIndrasPearls || IsInteriorAlphaApplicable || IsRelief2DApplicable || IsAdaptiveAa2D
          || IsCosmicWeb
          || SupportsDomainWarp);

    // ── Interior alpha (2D) — issue #96 ──────────────────────────────────────
    // Reads/writes FractalParameters directly (no cached backing field), same as
    // the Lighting* colour accessors. Each setter mutates _p in place then Fire()s
    // so the host re-renders; ApplyView copies InteriorAlpha onto the calculator.

    public int InteriorAlpha
    {
        get => _p.InteriorAlpha;
        set
        {
            int v = (int)Clamp(value, 0, 255);
            if (_p.InteriorAlpha == v) return;
            _p.InteriorAlpha = v;
            this.RaisePropertyChanged();
            Fire();
        }
    }

    // ── #1275 Mandelbrot deep zoom: BLA tolerance ────────────────────────────
    // Direct-write to _p; ApplyView copies it onto the calculator. Presets only:
    // a value from a region / batch that is not one of them shows as "Custom".

    private static readonly double[] s_blaTolerances = { 1e-6, 1e-8, 1e-10, 1e-12 };
    private static readonly string[] s_blaTolerancePresets =
        { "Fast (1e-6, default)", "Balanced (1e-8)", "Accurate (1e-10)", "Exact (1e-12)" };
    public IReadOnlyList<string> BlaTolerancePresets => s_blaTolerancePresets;   // cached: see Interior2DBackgroundModes

    // #1629 — the CPU deep-zoom evaluator (FractalParameters.DeepLa), in DeepLaMode order.
    private static readonly string[] s_deepLaModes = { "BLA (off)", "Auto", "LA stages (on)" };
    public IReadOnlyList<string> DeepLaModes => s_deepLaModes;

    public string DeepLaChoice
    {
        get => s_deepLaModes[System.Math.Clamp((int)_p.DeepLa, 0, s_deepLaModes.Length - 1)];
        set
        {
            int i = System.Array.IndexOf(s_deepLaModes, value);
            if (i < 0 || (int)_p.DeepLa == i) return;
            _p.DeepLa = (DeepLaMode)i; this.RaisePropertyChanged(); Fire();
        }
    }

    public string BlaTolerancePreset
    {
        get
        {
            int i = System.Array.IndexOf(s_blaTolerances, _p.BlaTolerance);
            return i >= 0 ? s_blaTolerancePresets[i] : $"Custom ({_p.BlaTolerance:G3})";
        }
        set
        {
            int i = System.Array.IndexOf(s_blaTolerancePresets, value);
            if (i < 0 || _p.BlaTolerance == s_blaTolerances[i]) return;
            _p.BlaTolerance = s_blaTolerances[i];
            this.RaisePropertyChanged();
            Fire();
        }
    }

    // ── #1344 Mandelbrot adaptive anti-aliasing ──────────────────────────────
    // Direct-write to _p; the render host, --batch and export read it off
    // FractalParameters wherever the quality preset's sub-pixel AA runs.

    public bool AdaptiveAa
    {
        get => _p.AdaptiveAa;
        set { if (_p.AdaptiveAa == value) return; _p.AdaptiveAa = value; this.RaisePropertyChanged(); Fire(); }
    }

    /// <summary>#1343 — solid-region skipping (Mariani–Silver): Mandelbrot, and Julia /
    /// Multibrot since #1394.</summary>
    public bool SolidRegionSkip
    {
        get => _p.SolidRegionSkip;
        set { if (_p.SolidRegionSkip == value) return; _p.SolidRegionSkip = value; this.RaisePropertyChanged(); Fire(); }
    }

    /// <summary>#1394 — solid-region skipping decides per frame whether it pays.</summary>
    public bool SolidRegionAuto
    {
        get => _p.SolidRegionAuto;
        set { if (_p.SolidRegionAuto == value) return; _p.SolidRegionAuto = value; this.RaisePropertyChanged(); Fire(); }
    }

    public double AdaptiveAaThreshold
    {
        get => _p.AdaptiveAaThreshold;
        set
        {
            value = System.Math.Clamp(value, 0, 255);
            if (_p.AdaptiveAaThreshold == value) return;
            _p.AdaptiveAaThreshold = value; this.RaisePropertyChanged(); Fire();
        }
    }

    /// <summary>#1981 part 2 — the distance-estimate refinement of the adaptive AA mask.</summary>
    public bool AdaptiveAaDistanceSkip
    {
        get => _p.AdaptiveAaDistanceSkip;
        set { if (_p.AdaptiveAaDistanceSkip == value) return; _p.AdaptiveAaDistanceSkip = value; this.RaisePropertyChanged(); Fire(); }
    }

    public double AdaptiveAaDistanceMinPx
    {
        get => _p.AdaptiveAaDistanceMinPx;
        set
        {
            value = System.Math.Clamp(value, 0.1, 16);
            // NumericUpDown round-trips through decimal (15 digits), so loading the form
            // wrote 0.707106781186548 back over the default 1/sqrt(2) and the footer showed
            // a change nobody made (#2073). Ignore differences below that precision.
            if (System.Math.Abs(_p.AdaptiveAaDistanceMinPx - value) < 1e-12) return;
            _p.AdaptiveAaDistanceMinPx = value; this.RaisePropertyChanged(); Fire();
        }
    }

    /// <summary>#1981 part 2 — the families with a distance source for it.</summary>
    public bool IsAdaptiveAaDistanceFamily => FractalType is FractalType.Mandelbrot or FractalType.Julia
        or FractalType.Multibrot or FractalType.Phoenix or FractalType.Magnet1 or FractalType.Magnet2
        or FractalType.Newton or FractalType.Nova or FractalType.UserEquation;   // #1984

    public double AdaptiveAaTolerance
    {
        get => _p.AdaptiveAaTolerance;
        set
        {
            value = System.Math.Clamp(value, 0, 64);
            if (_p.AdaptiveAaTolerance == value) return;
            _p.AdaptiveAaTolerance = value; this.RaisePropertyChanged(); Fire();
        }
    }

    // ── 2D heightfield relief (#102) ─────────────────────────────────────────
    // Direct-write to _p (same pattern as interior alpha); the render host reads
    // these off ViewState.FractalParameters in UploadProcessedBuffer.

    public bool Relief2DEnabled
    {
        get => _p.Relief2DEnabled;
        set { if (_p.Relief2DEnabled == value) return; _p.Relief2DEnabled = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(ShowLightingFxLauncher)); this.RaisePropertyChanged(nameof(IsReliefLightingContext)); this.RaisePropertyChanged(nameof(Stage2PostFxApplies)); this.RaisePropertyChanged(nameof(ReliefStage2Applies)); this.RaisePropertyChanged(nameof(StereoHint)); this.RaisePropertyChanged(nameof(HasStereoHint)); Fire(); }
    }
    public double Relief2DHeightScale
    {
        get => _p.Relief2DHeightScale;
        set { double v = Clamp(value, 0.0, 6.0); if (_p.Relief2DHeightScale == v) return; _p.Relief2DHeightScale = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DLightAzimuthDeg
    {
        get => _p.Relief2DLightAzimuthDeg;
        set { double v = Clamp(value, 0.0, 360.0); if (_p.Relief2DLightAzimuthDeg == v) return; _p.Relief2DLightAzimuthDeg = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DLightElevationDeg
    {
        get => _p.Relief2DLightElevationDeg;
        set { double v = Clamp(value, 1.0, 89.0); if (_p.Relief2DLightElevationDeg == v) return; _p.Relief2DLightElevationDeg = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DShadowStrength
    {
        get => _p.Relief2DShadowStrength;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DShadowStrength == v) return; _p.Relief2DShadowStrength = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DStrength
    {
        get => _p.Relief2DStrength;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DStrength == v) return; _p.Relief2DStrength = v; this.RaisePropertyChanged(); Fire(); }
    }

    // #127 — absolute-height relief (emboss path): shade the whole surface, not
    // only real slopes, so shallow whole-set views get a strong global 3D read.
    public bool Relief2DAbsolute
    {
        get => _p.Relief2DAbsolute;
        set { if (_p.Relief2DAbsolute == value) return; _p.Relief2DAbsolute = value; this.RaisePropertyChanged(); Fire(); }
    }

    // #102 Phase 2 — oblique heightfield raymarch (perspective relief + volumetric).
    public bool Relief2DRaymarch
    {
        get => _p.Relief2DRaymarch;
        set { if (_p.Relief2DRaymarch == value) return; _p.Relief2DRaymarch = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(ShowLightingFxLauncher)); this.RaisePropertyChanged(nameof(IsReliefLightingContext)); this.RaisePropertyChanged(nameof(Stage2PostFxApplies)); this.RaisePropertyChanged(nameof(ReliefStage2Applies)); this.RaisePropertyChanged(nameof(StereoHint)); this.RaisePropertyChanged(nameof(HasStereoHint)); Fire(); }
    }
    // Roadmap S6 (#408) — froxel (frustum-voxel) volumetrics. Composites a camera-
    // frustum fog volume by per-pixel depth instead of the per-pixel march. Only
    // affects a raymarch scene with fog active; forces the CPU trace. Default off.
    public bool Relief2DFroxelVolumetrics
    {
        get => _p.Relief2DFroxelVolumetrics;
        set { if (_p.Relief2DFroxelVolumetrics == value) return; _p.Relief2DFroxelVolumetrics = value; this.RaisePropertyChanged(); Fire(); }
    }
    // S6 (#408) — temporal reprojection: blend each frame's froxel volume with the
    // previous one so animated fog stays stable. Only meaningful across a sequence
    // (live animation / scene playback); forces the CPU froxel post-pass.
    public bool Relief2DFroxelTemporal
    {
        get => _p.Relief2DFroxelTemporal;
        set { if (_p.Relief2DFroxelTemporal == value) return; _p.Relief2DFroxelTemporal = value; this.RaisePropertyChanged(); Fire(); }
    }
    // S6 (#408) — sub-cell froxel reprojection: resample the history in world space so
    // animated fog stays anchored as the camera moves (vs the same-cell re-seed). Only
    // meaningful with temporal on.
    public bool Relief2DFroxelReproject
    {
        get => _p.Relief2DFroxelReproject;
        set { if (_p.Relief2DFroxelReproject == value) return; _p.Relief2DFroxelReproject = value; this.RaisePropertyChanged(); Fire(); }
    }
    public FracturingFog.Models.FroxelQuality Relief2DFroxelQuality
    {
        get => _p.Relief2DFroxelQuality;
        set { if (_p.Relief2DFroxelQuality == value) return; _p.Relief2DFroxelQuality = value; this.RaisePropertyChanged(); Fire(); }
    }
    public System.Array Relief2DFroxelQualities => s_Relief2DFroxelQualities;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_Relief2DFroxelQualities = System.Enum.GetValues(typeof(FracturingFog.Models.FroxelQuality));
    public double Relief2DFroxelTemporalFeedback
    {
        get => _p.Relief2DFroxelTemporalFeedback;
        set
        {
            double v = value < 0.0 ? 0.0 : (value > 0.99 ? 0.99 : value);
            if (_p.Relief2DFroxelTemporalFeedback == v) return;
            _p.Relief2DFroxelTemporalFeedback = v; this.RaisePropertyChanged(); Fire();
        }
    }
    public double Relief2DCameraAzimuthDeg
    {
        get => _p.Relief2DCameraAzimuthDeg;
        set { double v = Clamp(value, -180.0, 180.0); if (_p.Relief2DCameraAzimuthDeg == v) return; _p.Relief2DCameraAzimuthDeg = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DCameraElevationDeg
    {
        get => _p.Relief2DCameraElevationDeg;
        set { double v = Clamp(value, 5.0, 89.0); if (_p.Relief2DCameraElevationDeg == v) return; _p.Relief2DCameraElevationDeg = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DCameraFovDeg
    {
        get => _p.Relief2DCameraFovDeg;
        set { double v = Clamp(value, 15.0, 100.0); if (_p.Relief2DCameraFovDeg == v) return; _p.Relief2DCameraFovDeg = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DCameraZoom
    {
        get => _p.Relief2DCameraZoom;
        set
        {
            double v = Clamp(value, 0.2, 5.0);
            if (_p.Relief2DCameraZoom == v) return;
            // #2187 — a camera dive may hold the zoom past the slider's 5; the slider
            // coerces to 5 and writes that back, which must not undo the dive.
            if (v == 5.0 && _p.Relief2DCameraZoom > 5.0) return;
            _p.Relief2DCameraZoom = v; this.RaisePropertyChanged(); Fire();
        }
    }
    public bool Relief2DCameraOrthographic
    {
        get => _p.Relief2DCameraOrthographic;
        set { if (_p.Relief2DCameraOrthographic == value) return; _p.Relief2DCameraOrthographic = value; this.RaisePropertyChanged(); Fire(); }
    }
    public int Relief2DSupersample
    {
        get => _p.Relief2DSupersample;
        set { int v = (int)Clamp(value, 1, 4); if (_p.Relief2DSupersample == v) return; _p.Relief2DSupersample = v; this.RaisePropertyChanged(); Fire(); }
    }
    // Depth of field (roadmap S3, #389). Aperture 0 = pinhole (byte-identical).
    public double Relief2DDofApertureRadius
    {
        get => _p.Relief2DDofApertureRadius;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DDofApertureRadius == v) return; _p.Relief2DDofApertureRadius = v; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(DofEnabled)); Fire(); }
    }
    public double Relief2DDofFocusDistance
    {
        get => _p.Relief2DDofFocusDistance;
        set { double v = Clamp(value, 0.0, 100.0); if (_p.Relief2DDofFocusDistance == v) return; _p.Relief2DDofFocusDistance = v; this.RaisePropertyChanged(); Fire(); }
    }
    /// <summary>Focus-distance control is only meaningful once the lens is open.</summary>
    public bool DofEnabled => _p.Relief2DDofApertureRadius > 0.0;

    // S3 (#400) — in-camera exposure (stops). Camera-stage exposure on the relief
    // beauty in linear light, independent of the S2 output view transform.
    public double Relief2DCameraExposureEv
    {
        get => _p.Relief2DCameraExposureEv;
        set { double v = Clamp(value, -16.0, 16.0); if (_p.Relief2DCameraExposureEv == v) return; _p.Relief2DCameraExposureEv = v; this.RaisePropertyChanged(); Fire(); }
    }

    // Guided À-Trous denoise (roadmap S4, #389). Iterations 0 = off (byte-identical).
    public int Relief2DDenoiseIterations
    {
        get => _p.Relief2DDenoiseIterations;
        set { int v = (int)Clamp(value, 0, 8); if (_p.Relief2DDenoiseIterations == v) return; _p.Relief2DDenoiseIterations = v; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(DenoiseEnabled)); this.RaisePropertyChanged(nameof(DenoiseTemporalEnabled)); Fire(); }
    }
    public double Relief2DDenoiseColorSigma
    {
        get => _p.Relief2DDenoiseColorSigma;
        set { double v = Clamp(value, 0.001, 4.0); if (_p.Relief2DDenoiseColorSigma == v) return; _p.Relief2DDenoiseColorSigma = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DDenoiseNormalSigma
    {
        get => _p.Relief2DDenoiseNormalSigma;
        set { double v = Clamp(value, 0.001, 4.0); if (_p.Relief2DDenoiseNormalSigma == v) return; _p.Relief2DDenoiseNormalSigma = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DDenoiseDepthSigma
    {
        get => _p.Relief2DDenoiseDepthSigma;
        set { double v = Clamp(value, 0.001, 4.0); if (_p.Relief2DDenoiseDepthSigma == v) return; _p.Relief2DDenoiseDepthSigma = v; this.RaisePropertyChanged(); Fire(); }
    }
    /// <summary>The sigma controls only bite once at least one denoise pass runs.</summary>
    public bool DenoiseEnabled => _p.Relief2DDenoiseIterations > 0 && !_p.Lighting.OidnDenoise;
    /// <summary>#1338 — the À-Trous "Denoise passes" apply: Intel OIDN (Lighting &amp; FX)
    /// replaces the À-Trous pass on the relief while it is on, so its controls grey out.</summary>
    public bool AtrousDenoiseApplies => !_p.Lighting.OidnDenoise;
    /// <summary>S4 (#402) — drop the AA supersample while denoising (fewer rays).</summary>
    public bool Relief2DDenoiseAdaptiveSupersample
    {
        get => _p.Relief2DDenoiseAdaptiveSupersample;
        set { if (_p.Relief2DDenoiseAdaptiveSupersample == value) return; _p.Relief2DDenoiseAdaptiveSupersample = value; this.RaisePropertyChanged(); Fire(); }
    }

    /// <summary>#1285 — SIMD À-Trous path (faster; not byte-identical).</summary>
    public bool Relief2DDenoiseSimd
    {
        get => _p.Relief2DDenoiseSimd;
        set { if (_p.Relief2DDenoiseSimd == value) return; _p.Relief2DDenoiseSimd = value; this.RaisePropertyChanged(); Fire(); }
    }
    // SVGF temporal denoise (roadmap S4, #402). Accumulates the noisy signal across
    // frames (reproject prev frame along the motion AOV) + variance-guides the filter.
    // Only visible in a sequence render (a moving camera); a still frame denoises
    // spatially. Off = the plain single-frame À-Trous (byte-identical).
    public bool Relief2DDenoiseTemporal
    {
        get => _p.Relief2DDenoiseTemporal;
        set { if (_p.Relief2DDenoiseTemporal == value) return; _p.Relief2DDenoiseTemporal = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(DenoiseTemporalEnabled)); Fire(); }
    }
    public double Relief2DDenoiseTemporalFeedback
    {
        get => _p.Relief2DDenoiseTemporalFeedback;
        set { double v = Clamp(value, 0.0, 0.98); if (_p.Relief2DDenoiseTemporalFeedback == v) return; _p.Relief2DDenoiseTemporalFeedback = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DDenoiseVarianceScale
    {
        get => _p.Relief2DDenoiseVarianceScale;
        set { double v = Clamp(value, 0.0, 16.0); if (_p.Relief2DDenoiseVarianceScale == v) return; _p.Relief2DDenoiseVarianceScale = v; this.RaisePropertyChanged(); Fire(); }
    }
    /// <summary>The SVGF feedback / variance controls only bite once the temporal
    /// toggle is on (which itself needs at least one denoise pass).</summary>
    public bool DenoiseTemporalEnabled => _p.Relief2DDenoiseIterations > 0 && _p.Relief2DDenoiseTemporal && !_p.Lighting.OidnDenoise;
    // Vector motion blur (roadmap S1, #398). Strength 0 = off (byte-identical). Only
    // visible in a sequence render (needs the motion-vector AOV from a previous frame).
    public double Relief2DMotionBlurStrength
    {
        get => _p.Relief2DMotionBlurStrength;
        set { double v = Clamp(value, 0.0, 4.0); if (_p.Relief2DMotionBlurStrength == v) return; _p.Relief2DMotionBlurStrength = v; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(MotionBlurEnabled)); Fire(); }
    }
    public int Relief2DMotionBlurSamples
    {
        get => _p.Relief2DMotionBlurSamples;
        set { int v = (int)Clamp(value, 2, 64); if (_p.Relief2DMotionBlurSamples == v) return; _p.Relief2DMotionBlurSamples = v; this.RaisePropertyChanged(); Fire(); }
    }
    /// <summary>The sample count only bites once the motion-blur strength is non-zero.</summary>
    public bool MotionBlurEnabled => _p.Relief2DMotionBlurStrength > 0.0;

    // S1 (#398) — relight in post from the captured lighting passes.
    public bool Relief2DRelight
    {
        get => _p.Relief2DRelight;
        set { if (_p.Relief2DRelight == value) return; _p.Relief2DRelight = value; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DRelightDiffuseGain
    {
        get => _p.Relief2DRelightDiffuseGain;
        set { double v = Clamp(value, 0.0, 8.0); if (_p.Relief2DRelightDiffuseGain == v) return; _p.Relief2DRelightDiffuseGain = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DRelightSpecularGain
    {
        get => _p.Relief2DRelightSpecularGain;
        set { double v = Clamp(value, 0.0, 8.0); if (_p.Relief2DRelightSpecularGain == v) return; _p.Relief2DRelightSpecularGain = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DRelightAoStrength
    {
        get => _p.Relief2DRelightAoStrength;
        set { double v = Clamp(value, 0.0, 4.0); if (_p.Relief2DRelightAoStrength == v) return; _p.Relief2DRelightAoStrength = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DRelightAmbient
    {
        get => _p.Relief2DRelightAmbient;
        set { double v = Clamp(value, 0.0, 4.0); if (_p.Relief2DRelightAmbient == v) return; _p.Relief2DRelightAmbient = v; this.RaisePropertyChanged(); Fire(); }
    }
    public FracturingFog.HeightCurve2D Relief2DHeightCurve
    {
        get => _p.Relief2DHeightCurve;
        set { if (_p.Relief2DHeightCurve == value) return; _p.Relief2DHeightCurve = value; this.RaisePropertyChanged(); Fire(); }
    }
    public System.Array Relief2DHeightCurves => s_Relief2DHeightCurves;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_Relief2DHeightCurves = System.Enum.GetValues(typeof(FracturingFog.HeightCurve2D));

    // S11 (#592) — relief height SOURCE: smooth iteration count / orbit-trap
    // min-distance / blend. Trap / Blend need an orbit-trap theme active.
    public FracturingFog.ReliefHeightSource Relief2DHeightSource
    {
        get => _p.Relief2DHeightSource;
        set { if (_p.Relief2DHeightSource == value) return; _p.Relief2DHeightSource = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(Relief2DHeightBlendApplies)); this.RaisePropertyChanged(nameof(Relief2DDistanceFalloffApplies)); this.RaisePropertyChanged(nameof(Relief2DTerraceRampApplies)); RaisePhysicalHeight(); Fire(); }
    }
    public System.Array Relief2DHeightSources => s_Relief2DHeightSources;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_Relief2DHeightSources = System.Enum.GetValues(typeof(FracturingFog.ReliefHeightSource));
    /// <summary>The blend weight only bites for the Blend source.</summary>
    public bool Relief2DHeightBlendApplies => _p.Relief2DHeightSource == FracturingFog.ReliefHeightSource.Blend;
    public double Relief2DHeightBlend
    {
        get => _p.Relief2DHeightBlend;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DHeightBlend == v) return; _p.Relief2DHeightBlend = v; this.RaisePropertyChanged(); Fire(); }
    }

    // #1029 — Distance source falloff, as a percentage of the view (0.2–20 %).
    public bool Relief2DDistanceFalloffApplies => _p.Relief2DHeightSource is FracturingFog.ReliefHeightSource.Distance
                                                                    or FracturingFog.ReliefHeightSource.PrimeTerrace;   // #1489: the terrace ramp's reach
    public double Relief2DDistanceFalloffPercent
    {
        get => _p.Relief2DDistanceFalloff * 100.0;
        set
        {
            double v = Clamp(value, 0.2, 20.0) / 100.0;
            if (_p.Relief2DDistanceFalloff == v) return;
            _p.Relief2DDistanceFalloff = v; this.RaisePropertyChanged(); Fire();
        }
    }

    // #1489 — PrimeTerrace: weight of the ramp that tilts each tread toward the set.
    public bool Relief2DTerraceRampApplies => _p.Relief2DHeightSource == FracturingFog.ReliefHeightSource.PrimeTerrace;
    public double Relief2DTerraceRamp
    {
        get => _p.Relief2DTerraceRamp;
        set { double v = Clamp(value, 0.0, 8.0); if (_p.Relief2DTerraceRamp == v) return; _p.Relief2DTerraceRamp = v; this.RaisePropertyChanged(); Fire(); }
    }

    // #2282 — Physical source: which field of the physics family is the height, and between which of its values.
    public bool Relief2DPhysicalApplies => _p.Relief2DHeightSource == FracturingFog.ReliefHeightSource.Physical;
    public bool Relief2DPhysicalLimitsApply => Relief2DPhysicalApplies && !_p.Relief2DPhysicalAutoLimits;
    /// <summary>The curve shapes the raymarched height, and a physical height in the hillshade too.</summary>
    public bool Relief2DHeightCurveApplies => _p.Relief2DRaymarch || Relief2DPhysicalApplies;
    public System.Array Relief2DPhysicalFields => s_Relief2DPhysicalFields;
    private static readonly System.Array s_Relief2DPhysicalFields = System.Enum.GetValues(typeof(FracturingFog.PhysicalHeightField));
    public FracturingFog.PhysicalHeightField Relief2DPhysicalField
    {
        get => _p.Relief2DPhysicalField;
        set { if (_p.Relief2DPhysicalField == value) return; _p.Relief2DPhysicalField = value; this.RaisePropertyChanged(); RaisePhysicalHeight(); Fire(); }
    }
    /// <summary>Off takes over the limits of the frame on screen, so the terrain keeps its shape until a limit is moved.</summary>
    public bool Relief2DPhysicalAutoLimits
    {
        get => _p.Relief2DPhysicalAutoLimits;
        set
        {
            if (_p.Relief2DPhysicalAutoLimits == value) return;
            _p.Relief2DPhysicalAutoLimits = value;
            if (!value && FracturingFog.Models.ReliefPhysicalFields.Live is { } live
                && live.Type == FractalType && live.Field == _p.Relief2DPhysicalField)
            {
                _p.Relief2DPhysicalMin = live.Min;
                _p.Relief2DPhysicalMax = live.Max;
                this.RaisePropertyChanged(nameof(Relief2DPhysicalMin));
                this.RaisePropertyChanged(nameof(Relief2DPhysicalMax));
            }
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(Relief2DPhysicalLimitsApply));
            Fire();
        }
    }
    public double Relief2DPhysicalMin
    {
        get => _p.Relief2DPhysicalMin;
        set { if (!double.IsFinite(value) || _p.Relief2DPhysicalMin == value) return; _p.Relief2DPhysicalMin = value; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DPhysicalMax
    {
        get => _p.Relief2DPhysicalMax;
        set { if (!double.IsFinite(value) || _p.Relief2DPhysicalMax == value) return; _p.Relief2DPhysicalMax = value; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DPhysicalInvert
    {
        get => _p.Relief2DPhysicalInvert;
        set { if (_p.Relief2DPhysicalInvert == value) return; _p.Relief2DPhysicalInvert = value; this.RaisePropertyChanged(); Fire(); }
    }
    /// <summary>What the height is in this view, or why it has no such field.</summary>
    public string Relief2DPhysicalStatus
        => FracturingFog.Models.ReliefPhysicalFields.Describe(FractalType, _p, _p.Relief2DPhysicalField)
           ?? "No physical height: " + FracturingFog.Models.ReliefPhysicalFields.Refusal(FractalType, _p, _p.Relief2DPhysicalField) + ". Smooth is used.";
    public bool Relief2DPhysicalWorks => Relief2DPhysicalApplies && FracturingFog.Models.ReliefPhysicalFields.Describe(FractalType, _p, _p.Relief2DPhysicalField) != null;
    public bool Relief2DPhysicalRefused => Relief2DPhysicalApplies && !Relief2DPhysicalWorks;
    private void RaisePhysicalHeight()
    {
        this.RaisePropertyChanged(nameof(Relief2DPhysicalApplies));
        this.RaisePropertyChanged(nameof(Relief2DPhysicalLimitsApply));
        this.RaisePropertyChanged(nameof(Relief2DHeightCurveApplies));
        this.RaisePropertyChanged(nameof(Relief2DPhysicalStatus));
        this.RaisePropertyChanged(nameof(Relief2DPhysicalWorks));
        this.RaisePropertyChanged(nameof(Relief2DPhysicalRefused));
    }

    // #520 — far-detail (tighter distance cone → distant filaments stay tall).
    public double Relief2DFarDetail
    {
        get => _p.Relief2DFarDetail;
        set { double v = Clamp(value, 0.15, 1.0); if (_p.Relief2DFarDetail == v) return; _p.Relief2DFarDetail = v; this.RaisePropertyChanged(); Fire(); }
    }

    // #1027 — where the hit tolerance is measured from (camera / uniform at the nearest terrain).
    public FracturingFog.ReliefDetailAnchor Relief2DDetailAnchor
    {
        get => _p.Relief2DDetailAnchor;
        set { if (_p.Relief2DDetailAnchor == value) return; _p.Relief2DDetailAnchor = value; this.RaisePropertyChanged(); Fire(); }
    }
    public System.Array Relief2DDetailAnchors => s_Relief2DDetailAnchors;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_Relief2DDetailAnchors = System.Enum.GetValues(typeof(FracturingFog.ReliefDetailAnchor));

    // #1027 follow-up — trace the real surface (opt-in; default = the plate look).
    public bool Relief2DTrueHeight
    {
        get => _p.Relief2DTrueHeight;
        set { if (_p.Relief2DTrueHeight == value) return; _p.Relief2DTrueHeight = value; this.RaisePropertyChanged(); Fire(); }
    }

    // #1035 — terrain smoothing for Real height, as a percentage of the view's short
    // axis in the dialog (0–5 %); stored as a fraction.
    public double Relief2DTerrainSmoothingPercent
    {
        get => _p.Relief2DTerrainSmoothing * 100.0;
        set
        {
            double v = Clamp(value, 0.0, 5.0) / 100.0;
            if (_p.Relief2DTerrainSmoothing == v) return;
            _p.Relief2DTerrainSmoothing = v; this.RaisePropertyChanged(); Fire();
        }
    }

    // #1028 — Real height: shape the terrain on one fixed grid (same heights at any
    // window size).
    public bool Relief2DCanonicalField
    {
        get => _p.Relief2DCanonicalField;
        set { if (_p.Relief2DCanonicalField == value) return; _p.Relief2DCanonicalField = value; this.RaisePropertyChanged(); Fire(); }
    }

    // #520 (part 3) — settle-based full detail (auto poster-detail on idle).
    public bool Relief2DSettleDetail
    {
        get => _p.Relief2DSettleDetail;
        set { if (_p.Relief2DSettleDetail == value) return; _p.Relief2DSettleDetail = value; this.RaisePropertyChanged(); Fire(); }
    }
    // #518 — filament detail shaping (raise structure vs the base slab).
    public double Relief2DDetailGain
    {
        get => _p.Relief2DDetailGain;
        set { double v = Clamp(value, 0.0, 8.0); if (_p.Relief2DDetailGain == v) return; _p.Relief2DDetailGain = v; this.RaisePropertyChanged(); Fire(); }
    }
    public int Relief2DDetailRadius
    {
        get => _p.Relief2DDetailRadius;
        set { int v = (int)Clamp(value, 0, 256); if (_p.Relief2DDetailRadius == v) return; _p.Relief2DDetailRadius = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DHeightGamma
    {
        get => _p.Relief2DHeightGamma;
        set { double v = Clamp(value, 0.05, 8.0); if (_p.Relief2DHeightGamma == v) return; _p.Relief2DHeightGamma = v; this.RaisePropertyChanged(); Fire(); }
    }

    // #1026 — height normalisation: Peak (re-measured every frame) / Robust (a high
    // percentile) / Fixed (stored reference + baseline, so height holds across views).
    public FracturingFog.ReliefHeightMode Relief2DHeightMode
    {
        get => _p.Relief2DHeightMode;
        set
        {
            if (_p.Relief2DHeightMode == value) return;
            _p.Relief2DHeightMode = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(Relief2DHeightModeIsFixed));
            this.RaisePropertyChanged(nameof(ReliefHeightLockSummary));
            Fire();
        }
    }
    public System.Array Relief2DHeightModes => s_Relief2DHeightModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_Relief2DHeightModes = System.Enum.GetValues(typeof(FracturingFog.ReliefHeightMode));
    /// <summary>The reference / baseline fields only bite in Fixed mode.</summary>
    public bool Relief2DHeightModeIsFixed => _p.Relief2DHeightMode == FracturingFog.ReliefHeightMode.Fixed;

    /// <summary>Read-only description of the Fixed lock. The raw reference is in
    /// height-curve units (typically 1–10), so it is not a user-editable number: a
    /// small value multiplies the height many times over. Height scale adjusts a
    /// locked height instead.</summary>
    public string ReliefHeightLockSummary =>
        !Relief2DHeightModeIsFixed ? ""
        : _p.Relief2DHeightRef > 0.0
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Locked (reference {0:0.###}, baseline {1}). Use Height scale to make it taller or flatter.",
                _p.Relief2DHeightRef, _p.Relief2DHeightBaseline >= 0.0
                    ? _p.Relief2DHeightBaseline.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "measured")
            : "Nothing locked yet, so this behaves like Peak. Click Lock current height.";
    /// <summary>Fixed-mode reference height (0 = measured per frame).</summary>
    public double Relief2DHeightRef
    {
        get => _p.Relief2DHeightRef;
        set { double v = Math.Max(0.0, value); if (_p.Relief2DHeightRef == v) return; _p.Relief2DHeightRef = v; this.RaisePropertyChanged(); Fire(); }
    }
    /// <summary>Fixed-mode ground level (-1 = measured per frame).</summary>
    public double Relief2DHeightBaseline
    {
        get => _p.Relief2DHeightBaseline;
        set { double v = value < 0.0 ? -1.0 : value; if (_p.Relief2DHeightBaseline == v) return; _p.Relief2DHeightBaseline = v; this.RaisePropertyChanged(); Fire(); }
    }

    /// <summary>#1026 — measures the live relief's (baseline, reference) for "Lock
    /// current height"; null result = nothing to measure. Wired by the host
    /// bootstrap (the view model can't reach the render host directly).</summary>
    public Func<(double Baseline, double Reference)?>? ReliefHeightMeasurer { get; set; }
    public ReactiveCommand<Unit, Unit> LockReliefHeightCommand { get; }

    private string _reliefHeightLockStatus = "";
    /// <summary>Feedback after "Lock current height" (what was locked, or why not).</summary>
    public string ReliefHeightLockStatus
    {
        get => _reliefHeightLockStatus;
        private set => this.RaiseAndSetIfChanged(ref _reliefHeightLockStatus, value);
    }
    private bool _reliefHeightLockFailed;
    /// <summary>The last lock found nothing to measure (status shown as a warning).</summary>
    public bool ReliefHeightLockFailed
    {
        get => _reliefHeightLockFailed;
        private set => this.RaiseAndSetIfChanged(ref _reliefHeightLockFailed, value);
    }

    /// <summary>#1026 — freeze the height the live relief is using now: store its
    /// measured baseline + reference and switch to Fixed, so the frame stays put
    /// and later pans / zooms / window changes keep that height.</summary>
    public void LockReliefHeight()
    {
        if (ReliefHeightMeasurer?.Invoke() is not { } m)
        {
            ReliefHeightLockFailed = true;
            ReliefHeightLockStatus = "Nothing to lock yet: turn on the Oblique 3D raymarch and let a frame finish.";
            return;
        }
        ReliefHeightLockFailed = false;
        _p.Relief2DHeightBaseline = m.Baseline;
        _p.Relief2DHeightRef = m.Reference;
        _p.Relief2DHeightMode = FracturingFog.ReliefHeightMode.Fixed;
        this.RaisePropertyChanged(nameof(Relief2DHeightBaseline));
        this.RaisePropertyChanged(nameof(Relief2DHeightRef));
        this.RaisePropertyChanged(nameof(Relief2DHeightMode));
        this.RaisePropertyChanged(nameof(Relief2DHeightModeIsFixed));
        this.RaisePropertyChanged(nameof(ReliefHeightLockSummary));
        ReliefHeightLockStatus = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "Locked: reference {0:0.###}, baseline {1:0.###}.", m.Reference, m.Baseline);
        Fire();
    }

    public bool Relief2DBicubicHeight
    {
        get => _p.Relief2DBicubicHeight;
        set { if (_p.Relief2DBicubicHeight == value) return; _p.Relief2DBicubicHeight = value; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DGroundPlane
    {
        get => _p.Relief2DGroundPlane;
        set { if (_p.Relief2DGroundPlane == value) return; _p.Relief2DGroundPlane = value; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DAutoShade
    {
        get => _p.Relief2DAutoShade;
        set { if (_p.Relief2DAutoShade == value) return; _p.Relief2DAutoShade = value; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DEdgeFade
    {
        get => _p.Relief2DEdgeFade;
        set { double v = Clamp(value, 0.0, 0.5); if (_p.Relief2DEdgeFade == v) return; _p.Relief2DEdgeFade = v; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DHiResField        // #143
    {
        get => _p.Relief2DHiResField;
        set { if (_p.Relief2DHiResField == value) return; _p.Relief2DHiResField = value; this.RaisePropertyChanged(); Fire(); }
    }
    public int Relief2DFieldFloor         // #143
    {
        get => _p.Relief2DFieldFloor;
        set { int v = (int)Clamp(value, 480, 2160); if (_p.Relief2DFieldFloor == v) return; _p.Relief2DFieldFloor = v; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DIsolate
    {
        get => _p.Relief2DIsolate;
        set { if (_p.Relief2DIsolate == value) return; _p.Relief2DIsolate = value; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DIsolateByDetail
    {
        get => _p.Relief2DIsolateByDetail;
        set { if (_p.Relief2DIsolateByDetail == value) return; _p.Relief2DIsolateByDetail = value; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DDetailThreshold
    {
        get => _p.Relief2DDetailThreshold;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DDetailThreshold == v) return; _p.Relief2DDetailThreshold = v; this.RaisePropertyChanged(); Fire(); }
    }
    public bool Relief2DIsolateByColor
    {
        get => _p.Relief2DIsolateByColor;
        set { if (_p.Relief2DIsolateByColor == value) return; _p.Relief2DIsolateByColor = value; this.RaisePropertyChanged(); Fire(); }
    }
    public string Relief2DDropColorsCsv
    {
        get => _p.Relief2DDropColorsCsv;
        set { string v = value ?? ""; if (_p.Relief2DDropColorsCsv == v) return; _p.Relief2DDropColorsCsv = v; this.RaisePropertyChanged(); Fire(); }
    }
    public double Relief2DColorTolerance
    {
        get => _p.Relief2DColorTolerance;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DColorTolerance == v) return; _p.Relief2DColorTolerance = v; this.RaisePropertyChanged(); Fire(); }
    }

    // #138 mesh export knobs. These affect only the exported mesh (not the live
    // render), so they don't Fire() a re-render — just notify the export path +
    // the size estimate.
    /// <summary>Exported mesh relief height (world units).</summary>
    public double Relief2DMeshHeight
    {
        get => _p.Relief2DMeshHeight;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DMeshHeight == v) return; _p.Relief2DMeshHeight = v; this.RaisePropertyChanged(); }
    }
    /// <summary>Exported mesh smoothing [0,1] (despike/merge strength).</summary>
    public double Relief2DMeshSmoothing
    {
        get => _p.Relief2DMeshSmoothing;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DMeshSmoothing == v) return; _p.Relief2DMeshSmoothing = v; this.RaisePropertyChanged(); }
    }
    /// <summary>Exported mesh detail = grid resolution (longer axis, cells).</summary>
    public int Relief2DMeshGrid
    {
        get => _p.Relief2DMeshGrid;
        set { int v = (int)Clamp(value, 64, 2048); if (_p.Relief2DMeshGrid == v) return; _p.Relief2DMeshGrid = v; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(Relief2DMeshSizeEstimate)); }
    }
    /// <summary>Exported mesh file-size budget (MB); 0 = unlimited.</summary>
    public double Relief2DMeshMaxMB
    {
        get => _p.Relief2DMeshMaxMB;
        set { double v = Clamp(value, 0.0, 500.0); if (_p.Relief2DMeshMaxMB == v) return; _p.Relief2DMeshMaxMB = v; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(Relief2DMeshSizeEstimate)); }
    }
    /// <summary>Contoured underside [0,1]: 0 = flat back, 1 = full mirrored contour.</summary>
    public double Relief2DMeshUnderside
    {
        get => _p.Relief2DMeshUnderside;
        set { double v = Clamp(value, 0.0, 1.0); if (_p.Relief2DMeshUnderside == v) return; _p.Relief2DMeshUnderside = v; this.RaisePropertyChanged(); }
    }
    /// <summary>Rough estimate of the exported OBJ size for the current detail /
    /// budget, shown next to the sliders so the detail↔size trade-off is visible.</summary>
    public string Relief2DMeshSizeEstimate
    {
        get
        {
            int grid = _p.Relief2DMeshGrid > 0 ? _p.Relief2DMeshGrid : 512;
            if (_p.Relief2DMeshMaxMB > 0.0)
            {
                double budgetGrid = Math.Sqrt(_p.Relief2DMeshMaxMB * 1024.0 * 1024.0 / 560.0 * 1.6);
                if (budgetGrid < grid) grid = (int)budgetGrid;
            }
            // ~ grid*(grid/1.6) cells worst-case, ~560 bytes/cell.
            double cells = grid * (grid / 1.6);
            double mb = cells * 560.0 / (1024.0 * 1024.0);
            return mb >= 1.0 ? $"~{mb:0.#} MB" : $"~{mb * 1024.0:0} KB";
        }
    }

    private string _reliefMeshPrintStatus = "Export a mesh to check print-readiness.";
    /// <summary>Live "will this print?" verdict for the relief mesh export
    /// (roadmap S9, #391) — set by the host after each export from the MeshValidator
    /// report, shown in the Mesh export expander so the user sees whether the solid
    /// is watertight / print-ready without opening the toast.</summary>
    public string ReliefMeshPrintStatus
    {
        get => _reliefMeshPrintStatus;
        set => this.RaiseAndSetIfChanged(ref _reliefMeshPrintStatus, value);
    }

    public Interior2DBackgroundMode Interior2DBackground
    {
        get => _p.Interior2DBackground;
        set
        {
            if (_p.Interior2DBackground == value) return;
            _p.Interior2DBackground = value;
            this.RaisePropertyChanged();
            Fire();
        }
    }
    public System.Array Interior2DBackgroundModes => s_Interior2DBackgroundModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_Interior2DBackgroundModes = System.Enum.GetValues(typeof(Interior2DBackgroundMode));

    /// <summary>Hex 0xAARRGGBB accessor for the Solid/Gradient top colour.
    /// TextBox binding, LostFocus — mirrors the Lighting colour hex accessors.</summary>
    public string Interior2DBgTopHex
    {
        get => _p.Interior2DBgTop.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            if (!TryParseHexColor(value, out uint u) || _p.Interior2DBgTop == u) return;
            _p.Interior2DBgTop = u;
            this.RaisePropertyChanged();
            Fire();
        }
    }

    /// <summary>Hex 0xAARRGGBB accessor for the Gradient bottom (horizon) colour.</summary>
    public string Interior2DBgBottomHex
    {
        get => _p.Interior2DBgBottom.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            if (!TryParseHexColor(value, out uint u) || _p.Interior2DBgBottom == u) return;
            _p.Interior2DBgBottom = u;
            this.RaisePropertyChanged();
            Fire();
        }
    }

    /// <summary>Path to the image used by the Image background mode.</summary>
    public string Interior2DBgImagePath
    {
        get => _p.Interior2DBgImagePath ?? string.Empty;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (string.Equals(_p.Interior2DBgImagePath, v, StringComparison.Ordinal)) return;
            _p.Interior2DBgImagePath = v;
            this.RaisePropertyChanged();
            Fire();
        }
    }

    // ── Dual Buddhabrot (#1124) ──
    public double DualBuddhaCSeedX { get => _p.DualBuddhaCSeedX; set { var v = Clamp(value, -2.0, 2.0); if (v == _p.DualBuddhaCSeedX) return; _p.DualBuddhaCSeedX = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualBuddhaCSeedY { get => _p.DualBuddhaCSeedY; set { var v = Clamp(value, -2.0, 2.0); if (v == _p.DualBuddhaCSeedY) return; _p.DualBuddhaCSeedY = v; this.RaisePropertyChanged(); Fire(); } }
    public int DualBuddhaMinIter { get => _p.DualBuddhaMinIter; set { int v = (int)Clamp(value, 0, 10_000); if (v == _p.DualBuddhaMinIter) return; _p.DualBuddhaMinIter = v; this.RaisePropertyChanged(); Fire(); } }
    public DualBuddhaComposite DualBuddhaComposite { get => _p.DualBuddhaComposite; set { if (value == _p.DualBuddhaComposite) return; _p.DualBuddhaComposite = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsDualBuddhaChannels)); Fire(); } }
    public System.Array DualBuddhaComposites => s_DualBuddhaComposites;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualBuddhaComposites = System.Enum.GetValues(typeof(DualBuddhaComposite));
    public bool IsDualBuddhaChannels => _p.DualBuddhaComposite == DualBuddhaComposite.Channels;
    public string DualBuddhaColorZHex { get => Hex(_p.DualBuddhaColorZ); set { if (TryParseHexColor(value, out uint u) && u != _p.DualBuddhaColorZ) { _p.DualBuddhaColorZ = u; this.RaisePropertyChanged(); Fire(); } } }
    public string DualBuddhaColorCBHex { get => Hex(_p.DualBuddhaColorCB); set { if (TryParseHexColor(value, out uint u) && u != _p.DualBuddhaColorCB) { _p.DualBuddhaColorCB = u; this.RaisePropertyChanged(); Fire(); } } }
    public string DualBuddhaColorCEHex { get => Hex(_p.DualBuddhaColorCE); set { if (TryParseHexColor(value, out uint u) && u != _p.DualBuddhaColorCE) { _p.DualBuddhaColorCE = u; this.RaisePropertyChanged(); Fire(); } } }
    public DualBuddhaDeposit DualBuddhaDeposit { get => _p.DualBuddhaDeposit; set { if (value == _p.DualBuddhaDeposit) return; _p.DualBuddhaDeposit = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualBuddhaDeposits => s_DualBuddhaDeposits;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualBuddhaDeposits = System.Enum.GetValues(typeof(DualBuddhaDeposit));
    public DualBuddhaNebula DualBuddhaNebula { get => _p.DualBuddhaNebula; set { if (value == _p.DualBuddhaNebula) return; _p.DualBuddhaNebula = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualBuddhaNebulas => s_DualBuddhaNebulas;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualBuddhaNebulas = System.Enum.GetValues(typeof(DualBuddhaNebula));
    public bool DualBuddhaAnti { get => _p.DualBuddhaAnti; set { if (value == _p.DualBuddhaAnti) return; _p.DualBuddhaAnti = value; this.RaisePropertyChanged(); Fire(); } }
    public double DualBuddhaGainZ { get => _p.DualBuddhaGainZ; set { var v = Clamp(value, 0, 4); if (v == _p.DualBuddhaGainZ) return; _p.DualBuddhaGainZ = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualBuddhaGainCB { get => _p.DualBuddhaGainCB; set { var v = Clamp(value, 0, 4); if (v == _p.DualBuddhaGainCB) return; _p.DualBuddhaGainCB = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualBuddhaGainCE { get => _p.DualBuddhaGainCE; set { var v = Clamp(value, 0, 4); if (v == _p.DualBuddhaGainCE) return; _p.DualBuddhaGainCE = v; this.RaisePropertyChanged(); Fire(); } }
    private static string Hex(uint c) => c.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

    private static bool TryParseHexColor(string? value, out uint result)
    {
        var s = (value ?? string.Empty).Trim();
        if (s.StartsWith("#")) s = s.Substring(1);
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
        return uint.TryParse(s, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out result);
    }

    // ── Julia ──
    private double _juliaR;
    public double JuliaR { get => _juliaR; set { Set(ref _juliaR, Clamp(value, -2, 2)); _p.JuliaC = new Complex(_juliaR, _juliaI); Fire(); } }
    private double _juliaI;
    public double JuliaI { get => _juliaI; set { Set(ref _juliaI, Clamp(value, -2, 2)); _p.JuliaC = new Complex(_juliaR, _juliaI); Fire(); } }

    // ── Julia: faithful parabolic implosion (user-picked p/q), #920 ──
    private bool _faithfulImplosion;
    public bool FaithfulImplosion { get => _faithfulImplosion; set { Set(ref _faithfulImplosion, value); _p.FaithfulImplosion = value; Fire(); } }
    private int _faithfulP;
    public int FaithfulImplosionP { get => _faithfulP; set { Set(ref _faithfulP, (int)Clamp(value, 0, 1000)); _p.FaithfulImplosionP = _faithfulP; Fire(); } }
    private int _faithfulQ;
    public int FaithfulImplosionQ { get => _faithfulQ; set { Set(ref _faithfulQ, (int)Clamp(value, 1, 1000)); _p.FaithfulImplosionQ = _faithfulQ; Fire(); } }
    private bool _faithfulSatellite;
    public bool FaithfulImplosionSatellite { get => _faithfulSatellite; set { Set(ref _faithfulSatellite, value); _p.FaithfulImplosionSatellite = value; Fire(); } }
    private int _faithfulParentP;
    public int FaithfulImplosionParentP { get => _faithfulParentP; set { Set(ref _faithfulParentP, (int)Clamp(value, 0, 1000)); _p.FaithfulImplosionParentP = _faithfulParentP; Fire(); } }
    private int _faithfulParentQ;
    public int FaithfulImplosionParentQ { get => _faithfulParentQ; set { Set(ref _faithfulParentQ, (int)Clamp(value, 1, 1000)); _p.FaithfulImplosionParentQ = _faithfulParentQ; Fire(); } }
    private string _faithfulParentPath = string.Empty;
    public string FaithfulImplosionParentPath { get => _faithfulParentPath; set { Set(ref _faithfulParentPath, value ?? string.Empty); _p.FaithfulImplosionParentPath = _faithfulParentPath; Fire(); } }

    // ── Glynn ──
    private double _glynnR;
    public double GlynnR { get => _glynnR; set { Set(ref _glynnR, Clamp(value, -2, 2)); _p.GlynnC = new Complex(_glynnR, _glynnI); Fire(); } }
    private double _glynnI;
    public double GlynnI { get => _glynnI; set { Set(ref _glynnI, Clamp(value, -2, 2)); _p.GlynnC = new Complex(_glynnR, _glynnI); Fire(); } }

    // ── Logistic ──
    private int _logisticBurnIn;
    public int LogisticBurnIn { get => _logisticBurnIn; set { Set(ref _logisticBurnIn, Math.Max(0, value)); _p.LogisticBurnIn = _logisticBurnIn; Fire(); } }
    private double _logisticSeed;
    public double LogisticSeed { get => _logisticSeed; set { Set(ref _logisticSeed, Clamp(value, 0.001, 0.999)); _p.LogisticSeed = _logisticSeed; Fire(); } }

    // ── Lyapunov ──
    private string _lyapunovSequence = "AB";
    public string LyapunovSequence { get => _lyapunovSequence; set { Set(ref _lyapunovSequence, string.IsNullOrEmpty(value) ? "AB" : value); _p.LyapunovSequence = _lyapunovSequence; InvalidateChips(); Fire(); } }
    private int _lyapunovWarmup;
    public int LyapunovWarmup { get => _lyapunovWarmup; set { Set(ref _lyapunovWarmup, Math.Max(0, value)); _p.LyapunovWarmup = _lyapunovWarmup; Fire(); } }

    // ── Transcendental Julia ──
    private TranscendentalMap _transMap;
    public TranscendentalMap TranscendentalMap { get => _transMap; set { Set(ref _transMap, value); _p.TranscendentalMap = value; Fire(); } }
    public System.Array TranscendentalMaps => s_TranscendentalMaps;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_TranscendentalMaps = System.Enum.GetValues(typeof(TranscendentalMap));
    private double _transLambdaRe;
    public double TranscendentalLambdaRe { get => _transLambdaRe; set { Set(ref _transLambdaRe, Clamp(value, -4, 4)); _p.TranscendentalLambdaRe = _transLambdaRe; Fire(); } }
    private double _transLambdaIm;
    public double TranscendentalLambdaIm { get => _transLambdaIm; set { Set(ref _transLambdaIm, Clamp(value, -4, 4)); _p.TranscendentalLambdaIm = _transLambdaIm; Fire(); } }
    private double _transBailout;
    public double TranscendentalBailout { get => _transBailout; set { Set(ref _transBailout, Clamp(value, 4, 1000)); _p.TranscendentalBailout = _transBailout; Fire(); } }

    // ── Secant ──
    private double _secantOffsetR;
    public double SecantOffsetR { get => _secantOffsetR; set { Set(ref _secantOffsetR, Clamp(value, -2, 2)); _p.SecantInitialOffset = new Complex(_secantOffsetR, _secantOffsetI); Fire(); } }
    private double _secantOffsetI;
    public double SecantOffsetI { get => _secantOffsetI; set { Set(ref _secantOffsetI, Clamp(value, -2, 2)); _p.SecantInitialOffset = new Complex(_secantOffsetR, _secantOffsetI); Fire(); } }

    // ── Spider ──
    private double _spiderCDecay;
    public double SpiderCDecay { get => _spiderCDecay; set { Set(ref _spiderCDecay, Clamp(value, 0.0, 1.0)); _p.SpiderCDecay = _spiderCDecay; Fire(); } }

    // ── Julia animation ──
    //
    // Sweeps the Julia c constant in a circular orbit around the origin of the
    // complex plane at the current |c| radius. Forward = CCW (positive angular
    // velocity), Reverse = CW. Speed is radians per second so 6.28 ≈ one full
    // orbit per second; default 0.2 gives a calm sweep visible in real time.
    private bool _juliaAnimateForward = true;
    public bool JuliaAnimateForward
    {
        get => _juliaAnimateForward;
        set => this.RaiseAndSetIfChanged(ref _juliaAnimateForward, value);
    }
    public bool JuliaAnimateReverse
    {
        get => !_juliaAnimateForward;
        set { if (value != !_juliaAnimateForward) JuliaAnimateForward = !value; }
    }

    private double _juliaAnimateSpeed = 0.2;
    public double JuliaAnimateSpeed
    {
        get => _juliaAnimateSpeed;
        set => this.RaiseAndSetIfChanged(ref _juliaAnimateSpeed, Clamp(value, 0.001, 6.283));
    }

    private bool _juliaAnimating;
    public bool JuliaAnimating
    {
        get => _juliaAnimating;
        private set
        {
            this.RaiseAndSetIfChanged(ref _juliaAnimating, value);
            this.RaisePropertyChanged(nameof(JuliaAnimateButtonText));
        }
    }

    public string JuliaAnimateButtonText => _juliaAnimating ? "Stop" : "Animate";

    public ReactiveCommand<Unit, Unit> ToggleJuliaAnimateCommand { get; }

    // Render-pacing gate + dispatcher tick lives in ParameterAnimationBus
    // (Animation/ParameterAnimationBus.cs). The Julia orbit body lives in
    // JuliaCAnimator. Reason: the same gate handles every future animator
    // we plug in (Phase 0 of the Animation Roadmap). Behaviour for the
    // Julia-only case is preserved bit-for-bit — same 50 ms Background
    // tick, same render-completion gate, same dt cap, same |c| floor.
    private ParameterAnimationBus? _animationBus;
    private JuliaCAnimator? _juliaAnimator;

    private void EnsureAnimationBus()
    {
        if (_animationBus != null) return;
        _animationBus = new ParameterAnimationBus(Fire);
        _juliaAnimator = new JuliaCAnimator(this);
        _animationBus.Register(_juliaAnimator);
    }

    /// <summary>Host calls this after each render frame completes. Releases the
    /// animation gate so the next integrated parameter values can drive the
    /// next render.</summary>
    public void NotifyRenderCompleted() => _animationBus?.NotifyRenderCompleted();

    /// <summary>Bus-only-internal silent setter. Updates the cached fields and
    /// the underlying <see cref="FractalParameters.JuliaC"/> with property-
    /// change notifications, but suppresses <see cref="Fire"/> so the bus
    /// can coalesce a single render trigger after every enabled animator
    /// has ticked.</summary>
    internal void SetJuliaSilent(double r, double i)
    {
        _suppress = true;
        try
        {
            JuliaR = r;
            JuliaI = i;
        }
        finally { _suppress = false; }
    }

    private void ToggleJuliaAnimate()
    {
        if (_juliaAnimating) StopJuliaAnimate();
        else                 StartJuliaAnimate();
    }

    // #962 — Julia c before the orbit started, restored on an explicit stop.
    private Complex? _juliaBaseline;

    private void StartJuliaAnimate()
    {
        EnsureAnimationBus();
        _juliaBaseline ??= _p.JuliaC;
        _juliaAnimator!.IsEnabled = true;
        _animationBus!.Refresh();
        JuliaAnimating = true;
        AnimationClock.Started(this, "julia", () => StopJuliaAnimate());   // #1245
    }

    /// <summary>Stop the Julia c orbit. <paramref name="restore"/> (explicit Stop / Close)
    /// puts c back to its pre-animation value; false (a region jump — the region's own c
    /// is authoritative) just stops.</summary>
    private void StopJuliaAnimate(bool restore = true)
    {
        AnimationClock.Ended(this, "julia");
        if (_juliaAnimator != null) _juliaAnimator.IsEnabled = false;
        _animationBus?.Refresh();
        JuliaAnimating = false;
        if (restore && _juliaBaseline is { } c && c != _p.JuliaC)
        {
            SetJuliaSilent(c.Real, c.Imaginary);
            Fire();
        }
        _juliaBaseline = null;
    }

    /// <summary>#962 — a region was just recalled: stop this dialog's animations WITHOUT
    /// restoring (the region's values win), then re-read the params. Before this the Julia
    /// orbit kept running and immediately rotated the new region's c.</summary>
    public void OnRegionApplied()
    {
        StopJuliaAnimate(restore: false);
        StopLSystemSweep();
        Refresh();
    }

    // ── Multibrot ──
    private int _multibrotD;
    public int MultibrotExponent { get => _multibrotD; set { Set(ref _multibrotD, (int)Clamp(value, 2, 12)); _p.MultibrotExponent = _multibrotD; Fire(); } }

    // ── Phoenix ──
    private double _phoenixR;
    public double PhoenixR { get => _phoenixR; set { Set(ref _phoenixR, Clamp(value, -2, 2)); _p.PhoenixP = new Complex(_phoenixR, _phoenixI); Fire(); } }
    private double _phoenixI;
    public double PhoenixI { get => _phoenixI; set { Set(ref _phoenixI, Clamp(value, -2, 2)); _p.PhoenixP = new Complex(_phoenixR, _phoenixI); Fire(); } }

    // ── Newton / Nova ──
    private int _newtonExponent;
    public int NewtonExponent { get => _newtonExponent; set { Set(ref _newtonExponent, (int)Clamp(value, 2, 8)); _p.NewtonExponent = _newtonExponent; Fire(); } }
    private double _newtonRelaxation;
    public double NewtonRelaxation { get => _newtonRelaxation; set { Set(ref _newtonRelaxation, Clamp(value, 0.1, 2.0)); _p.NewtonRelaxation = _newtonRelaxation; Fire(); } }

    // #1294 — Nova: parameter plane (z0) vs Julia plane (c).
    private bool _novaJuliaMode;
    public bool NovaJuliaMode
    {
        get => _novaJuliaMode;
        set
        {
            Set(ref _novaJuliaMode, value); _p.NovaJuliaMode = value;
            this.RaisePropertyChanged(nameof(IsNovaParameterPlane));
            Fire();
        }
    }
    public bool IsNovaParameterPlane => !_novaJuliaMode;
    private double _novaZ0R;
    public double NovaZ0R { get => _novaZ0R; set { Set(ref _novaZ0R, Clamp(value, -4, 4)); _p.NovaZ0 = new Complex(_novaZ0R, _novaZ0I); Fire(); } }
    private double _novaZ0I;
    public double NovaZ0I { get => _novaZ0I; set { Set(ref _novaZ0I, Clamp(value, -4, 4)); _p.NovaZ0 = new Complex(_novaZ0R, _novaZ0I); Fire(); } }
    private double _novaCR;
    public double NovaJuliaCR { get => _novaCR; set { Set(ref _novaCR, Clamp(value, -4, 4)); _p.NovaJuliaC = new Complex(_novaCR, _novaCI); Fire(); } }
    private double _novaCI;
    public double NovaJuliaCI { get => _novaCI; set { Set(ref _novaCI, Clamp(value, -4, 4)); _p.NovaJuliaC = new Complex(_novaCR, _novaCI); Fire(); } }

    // #1980 — the opt-in chaos early-out (Newton, Nova).
    private bool _chaosEarlyOut;
    public bool ChaosEarlyOut { get => _chaosEarlyOut; set { Set(ref _chaosEarlyOut, value); _p.ChaosEarlyOut = value; Fire(); } }
    private double _chaosEarlyOutLog10;
    public double ChaosEarlyOutLog10 { get => _chaosEarlyOutLog10; set { Set(ref _chaosEarlyOutLog10, Clamp(value, 10, 300)); _p.ChaosEarlyOutLog10 = _chaosEarlyOutLog10; Fire(); } }

    // #1981 — opt-in rotation-domain colouring (Julia, Phoenix, Magnet, Newton, Nova).
    public bool RotationDomainColoring { get => _p.RotationDomainColoring; set { if (value == _p.RotationDomainColoring) return; _p.RotationDomainColoring = value; this.RaisePropertyChanged(); Fire(); } }
    public double RotationDomainEpsilon { get => _p.RotationDomainEpsilon; set { double v = Clamp(value, 0, 1); if (v == _p.RotationDomainEpsilon) return; _p.RotationDomainEpsilon = v; this.RaisePropertyChanged(); Fire(); } }
    public double RotationDomainBound { get => _p.RotationDomainBound; set { double v = Clamp(value, 0, 1000); if (v == _p.RotationDomainBound) return; _p.RotationDomainBound = v; this.RaisePropertyChanged(); Fire(); } }
    public double RotationDomainShadeWidth { get => _p.RotationDomainShadeWidth; set { double v = Clamp(value, 0.5, 1000); if (v == _p.RotationDomainShadeWidth) return; _p.RotationDomainShadeWidth = v; this.RaisePropertyChanged(); Fire(); } }
    public string RotationDomainColorHex { get => Hex(_p.RotationDomainColor); set { if (TryParseHexColor(value, out uint u) && u != _p.RotationDomainColor) { _p.RotationDomainColor = u; this.RaisePropertyChanged(); Fire(); } } }
    public string RotationDomainEdgeColorHex { get => Hex(_p.RotationDomainEdgeColor); set { if (TryParseHexColor(value, out uint u) && u != _p.RotationDomainEdgeColor) { _p.RotationDomainEdgeColor = u; this.RaisePropertyChanged(); Fire(); } } }
    public string RotationDomainChaosColorHex { get => Hex(_p.RotationDomainChaosColor); set { if (TryParseHexColor(value, out uint u) && u != _p.RotationDomainChaosColor) { _p.RotationDomainChaosColor = u; this.RaisePropertyChanged(); Fire(); } } }

    // ── IFS ──
    private string _ifsPresetName = string.Empty;
    public string IfsPresetName
    {
        get => _ifsPresetName;
        set
        {
            if (Set(ref _ifsPresetName, value))
            {
                _p.IFSPresetName = value;
                _p.IFSMaps = null; // reset override so preset name takes effect
                Fire();
            }
        }
    }
    private int _ifsIterations;
    public int IfsIterations { get => _ifsIterations; set { Set(ref _ifsIterations, (int)Clamp(value, 100_000, 20_000_000)); _p.IFSIterations = _ifsIterations; Fire(); } }

    // ── LSystem ──
    private string _lsystemPresetName = string.Empty;
    public string LSystemPresetName
    {
        get => _lsystemPresetName;
        set { if (Set(ref _lsystemPresetName, value)) { _p.LSystemPresetName = value; Fire(); } }
    }
    private int _lsystemDepth;
    public int LSystemDepth { get => _lsystemDepth; set { Set(ref _lsystemDepth, (int)Clamp(value, 0, 12)); _p.LSystemDepth = _lsystemDepth; Fire(); } }

    // ── LSystem Depth sweep ──
    //
    // Mirrors the AdaptiveSweep pattern in FloatingMenuViewModel but on the
    // L-System depth integer instead of the post-FX adaptive slider. Each tick
    // writes through the LSystemDepth setter so the spinner UI and the
    // underlying FractalParameters stay in sync and a re-render fires.
    //
    // Depth's small integer range (0..12) means we round each tick to the
    // nearest int — a 5 s forward sweep visibly steps through each depth so
    // the user can watch the curve add detail layer by layer.

    private const int LSystemSweepTickMs = 50;
    private const int LSystemDepthMin = 0;
    private const int LSystemDepthMax = 12;

    private AdaptiveSweepMode _lsystemSweepMode = AdaptiveSweepMode.Forward;
    public AdaptiveSweepMode LSystemSweepMode
    {
        get => _lsystemSweepMode;
        set
        {
            this.RaiseAndSetIfChanged(ref _lsystemSweepMode, value);
            this.RaisePropertyChanged(nameof(IsLSystemForwardMode));
            this.RaisePropertyChanged(nameof(IsLSystemReverseMode));
            this.RaisePropertyChanged(nameof(IsLSystemPingPongMode));
        }
    }
    public bool IsLSystemForwardMode
    {
        get => LSystemSweepMode == AdaptiveSweepMode.Forward;
        set { if (value) LSystemSweepMode = AdaptiveSweepMode.Forward; }
    }
    public bool IsLSystemReverseMode
    {
        get => LSystemSweepMode == AdaptiveSweepMode.Reverse;
        set { if (value) LSystemSweepMode = AdaptiveSweepMode.Reverse; }
    }
    public bool IsLSystemPingPongMode
    {
        get => LSystemSweepMode == AdaptiveSweepMode.PingPong;
        set { if (value) LSystemSweepMode = AdaptiveSweepMode.PingPong; }
    }

    private bool _lsystemSweepLoop;
    public bool LSystemSweepLoop
    {
        get => _lsystemSweepLoop;
        set => this.RaiseAndSetIfChanged(ref _lsystemSweepLoop, value);
    }

    private double _lsystemSweepDurationSeconds = 5.0;
    public double LSystemSweepDurationSeconds
    {
        get => _lsystemSweepDurationSeconds;
        set => this.RaiseAndSetIfChanged(ref _lsystemSweepDurationSeconds, Clamp(value, 0.25, 600.0));
    }

    private bool _isLSystemSweeping;
    public bool IsLSystemSweeping
    {
        get => _isLSystemSweeping;
        private set
        {
            this.RaiseAndSetIfChanged(ref _isLSystemSweeping, value);
            this.RaisePropertyChanged(nameof(LSystemSweepButtonLabel));
        }
    }
    public string LSystemSweepButtonLabel => IsLSystemSweeping ? "Stop Sweep" : "Sweep";

    private DispatcherTimer? _lsystemSweepTimer;
    private DateTime _lsystemSweepStartedUtc;
    private double _lsystemSweepDurationMsSnapshot;
    private AdaptiveSweepMode _lsystemSweepActiveMode;
    private bool _lsystemSweepActiveLoop;

    public ReactiveCommand<Unit, Unit>? ToggleLSystemSweepCommand { get; private set; }

    private void ToggleLSystemSweep()
    {
        if (IsLSystemSweeping) StopLSystemSweep();
        else                   StartLSystemSweep();
    }

    private void StartLSystemSweep()
    {
        if (IsLSystemSweeping) return;
        _lsystemSweepDurationMsSnapshot = Math.Max(250.0, LSystemSweepDurationSeconds * 1000.0);
        _lsystemSweepStartedUtc = AnimationClock.UtcNow;
        _lsystemSweepActiveMode = LSystemSweepMode;
        _lsystemSweepActiveLoop = LSystemSweepLoop;
        LSystemDepth = _lsystemSweepActiveMode == AdaptiveSweepMode.Reverse ? LSystemDepthMax : LSystemDepthMin;
        IsLSystemSweeping = true;

        _lsystemSweepTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(LSystemSweepTickMs),
            DispatcherPriority.Render,
            OnLSystemSweepTick);
        _lsystemSweepTimer.Start();
        AnimationClock.Started(this, "l-system", StopLSystemSweep);   // #1245
    }

    private void StopLSystemSweep()
    {
        AnimationClock.Ended(this, "l-system");
        _lsystemSweepTimer?.Stop();
        _lsystemSweepTimer = null;
        IsLSystemSweeping = false;
    }

    private void OnLSystemSweepTick(object? sender, EventArgs e)
    {
        double elapsedMs = (AnimationClock.UtcNow - _lsystemSweepStartedUtc).TotalMilliseconds;
        double t = elapsedMs / _lsystemSweepDurationMsSnapshot;
        int span = LSystemDepthMax - LSystemDepthMin;

        if (t >= 1.0)
        {
            if (_lsystemSweepActiveLoop)
            {
                _lsystemSweepStartedUtc = AnimationClock.UtcNow;
                LSystemDepth = _lsystemSweepActiveMode == AdaptiveSweepMode.Reverse ? LSystemDepthMax : LSystemDepthMin;
                return;
            }
            LSystemDepth = _lsystemSweepActiveMode switch
            {
                AdaptiveSweepMode.Forward  => LSystemDepthMax,
                AdaptiveSweepMode.Reverse  => LSystemDepthMin,
                AdaptiveSweepMode.PingPong => LSystemDepthMin,
                _ => LSystemDepth,
            };
            StopLSystemSweep();
            return;
        }

        LSystemDepth = _lsystemSweepActiveMode switch
        {
            AdaptiveSweepMode.Forward  => LSystemDepthMin + (int)Math.Round(t * span),
            AdaptiveSweepMode.Reverse  => LSystemDepthMin + (int)Math.Round((1.0 - t) * span),
            AdaptiveSweepMode.PingPong => t < 0.5
                ? LSystemDepthMin + (int)Math.Round(t * 2.0 * span)
                : LSystemDepthMin + (int)Math.Round((1.0 - t) * 2.0 * span),
            _ => LSystemDepth,
        };
    }

    // ── Strange Attractor ──
    private string _attractorPresetName = string.Empty;
    public string AttractorPresetName
    {
        get => _attractorPresetName;
        set
        {
            if (!Set(ref _attractorPresetName, value)) return;
            _p.AttractorPresetName = value;
            if (_attractorDefaults is not null)
            {
                var (da, db, dc, dd) = _attractorDefaults(value);
                _suppress = true;
                try
                {
                    AttractorA = Clamp(da, -3, 3);
                    AttractorB = Clamp(db, -3, 3);
                    AttractorC = Clamp(dc, -3, 3);
                    AttractorD = Clamp(dd, -3, 3);
                }
                finally { _suppress = false; }
            }
            Fire();
        }
    }
    private int _attractorIterations;
    public int AttractorIterations { get => _attractorIterations; set { Set(ref _attractorIterations, (int)Clamp(value, 100_000, 20_000_000)); _p.AttractorIterations = _attractorIterations; Fire(); } }
    private double _attractorA;
    public double AttractorA { get => _attractorA; set { Set(ref _attractorA, Clamp(value, -3, 3)); _p.AttractorA = _attractorA; Fire(); } }
    private double _attractorB;
    public double AttractorB { get => _attractorB; set { Set(ref _attractorB, Clamp(value, -3, 3)); _p.AttractorB = _attractorB; Fire(); } }
    private double _attractorC;
    public double AttractorC { get => _attractorC; set { Set(ref _attractorC, Clamp(value, -3, 3)); _p.AttractorC = _attractorC; Fire(); } }
    private double _attractorD;
    public double AttractorD { get => _attractorD; set { Set(ref _attractorD, Clamp(value, -3, 3)); _p.AttractorD = _attractorD; Fire(); } }

    // ── BuddhaBrot ──
    private int _buddhaSamples;
    public int BuddhaSamples { get => _buddhaSamples; set { Set(ref _buddhaSamples, (int)Clamp(value, 50_000, 50_000_000)); _p.BuddhaSamples = _buddhaSamples; Fire(); } }
    private int _buddhaIterLow;
    public int BuddhaIterLow { get => _buddhaIterLow; set { Set(ref _buddhaIterLow, (int)Clamp(value, 50, 100_000)); _p.BuddhaIterLow = _buddhaIterLow; Fire(); } }
    private int _buddhaIterMid;
    public int BuddhaIterMid { get => _buddhaIterMid; set { Set(ref _buddhaIterMid, (int)Clamp(value, 100, 200_000)); _p.BuddhaIterMid = _buddhaIterMid; Fire(); } }
    private int _buddhaIterHigh;
    public int BuddhaIterHigh { get => _buddhaIterHigh; set { Set(ref _buddhaIterHigh, (int)Clamp(value, 500, 500_000)); _p.BuddhaIterHigh = _buddhaIterHigh; Fire(); } }
    private int _buddhaMinIter;   // #1218
    public int BuddhaMinIter { get => _buddhaMinIter; set { Set(ref _buddhaMinIter, (int)Clamp(value, 0, 10_000)); _p.BuddhaMinIter = _buddhaMinIter; Fire(); } }
    private BuddhaColorMode _buddhaColorMode;
    public BuddhaColorMode BuddhaColorMode
    {
        get => _buddhaColorMode;
        set { Set(ref _buddhaColorMode, value); _p.BuddhaColorMode = value; Fire(); }
    }
    public System.Array BuddhaColorModes => s_BuddhaColorModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_BuddhaColorModes = System.Enum.GetValues(typeof(BuddhaColorMode));

    private BuddhaQualityMode _buddhaQualityMode;
    public BuddhaQualityMode BuddhaQualityMode
    {
        get => _buddhaQualityMode;
        set { Set(ref _buddhaQualityMode, value); _p.BuddhaQualityMode = value; Fire(); }
    }
    public System.Array BuddhaQualityModes => s_BuddhaQualityModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_BuddhaQualityModes = System.Enum.GetValues(typeof(BuddhaQualityMode));

    private bool _buddhaMetropolis;
    public bool BuddhaMetropolis
    {
        get => _buddhaMetropolis;
        set { Set(ref _buddhaMetropolis, value); _p.BuddhaMetropolis = value; Fire(); }
    }

    private bool _buddhaProgressive;
    public bool BuddhaProgressive
    {
        get => _buddhaProgressive;
        set { Set(ref _buddhaProgressive, value); _p.BuddhaProgressive = value; Fire(); }
    }

    // #837 — auto zoom-detail compensation (scale samples with zoom +
    // auto-Metropolis past zoom 100, #1224).
    private bool _buddhaZoomCompensation;
    public bool BuddhaZoomCompensation
    {
        get => _buddhaZoomCompensation;
        set { Set(ref _buddhaZoomCompensation, value); _p.BuddhaZoomCompensation = value; Fire(); }
    }

    // #1224 — Samples is the budget for a 640×480 frame; larger frames sample more.
    private bool _buddhaScaleSamplesWithWindow;
    public bool BuddhaScaleSamplesWithWindow
    {
        get => _buddhaScaleSamplesWithWindow;
        set { Set(ref _buddhaScaleSamplesWithWindow, value); _p.BuddhaScaleSamplesWithWindow = value; Fire(); }
    }

    // #193 — deterministic Monte Carlo seed. Changing it draws a different but
    // reproducible sampling of the same fractal; identical seed + params = an
    // identical image (no more 'morph' when unrelated settings change).
    private int _buddhaSeed;
    public int BuddhaSeed { get => _buddhaSeed; set { Set(ref _buddhaSeed, value); _p.BuddhaSeed = value; Fire(); } }

    // ── Mandelbulb ──
    private double _bulbPower;
    public double BulbPower { get => _bulbPower; set { Set(ref _bulbPower, Clamp(value, 2, 16)); _p.BulbPower = _bulbPower; Fire(); } }
    private int _bulbIterations;
    public int BulbIterations { get => _bulbIterations; set { Set(ref _bulbIterations, (int)Clamp(value, 2, 16)); _p.BulbIterations = _bulbIterations; Fire(); } }
    private double _bulbCameraTheta;
    public double BulbCameraTheta { get => _bulbCameraTheta; set { Set(ref _bulbCameraTheta, Clamp(value, -10, 10)); _p.BulbCameraTheta = _bulbCameraTheta; Fire(); } }
    private double _bulbCameraPhi;
    public double BulbCameraPhi { get => _bulbCameraPhi; set { Set(ref _bulbCameraPhi, Clamp(value, 0.01, 3.13)); _p.BulbCameraPhi = _bulbCameraPhi; Fire(); } }
    private double _bulbCameraDistance;
    public double BulbCameraDistance { get => _bulbCameraDistance; set { Set(ref _bulbCameraDistance, Clamp(value, 0.1, 500)); _p.BulbCameraDistance = _bulbCameraDistance; Fire(); } }

    // ── Mandelbox ──
    private double _mandelboxScale;
    public double MandelboxScale { get => _mandelboxScale; set { Set(ref _mandelboxScale, Clamp(value, -4, 4)); _p.MandelboxScale = _mandelboxScale; Fire(); } }
    private double _mandelboxFixedRadius;
    public double MandelboxFixedRadius { get => _mandelboxFixedRadius; set { Set(ref _mandelboxFixedRadius, Clamp(value, 0.1, 4)); _p.MandelboxFixedRadius = _mandelboxFixedRadius; Fire(); } }
    private double _mandelboxMinRadius;
    public double MandelboxMinRadius { get => _mandelboxMinRadius; set { Set(ref _mandelboxMinRadius, Clamp(value, 0.05, 2)); _p.MandelboxMinRadius = _mandelboxMinRadius; Fire(); } }
    private int _mandelboxIterations;
    public int MandelboxIterations { get => _mandelboxIterations; set { Set(ref _mandelboxIterations, (int)Clamp(value, 2, 32)); _p.MandelboxIterations = _mandelboxIterations; Fire(); } }
    private double _mandelboxCameraTheta;
    public double MandelboxCameraTheta { get => _mandelboxCameraTheta; set { Set(ref _mandelboxCameraTheta, Clamp(value, -10, 10)); _p.MandelboxCameraTheta = _mandelboxCameraTheta; Fire(); } }
    private double _mandelboxCameraPhi;
    public double MandelboxCameraPhi { get => _mandelboxCameraPhi; set { Set(ref _mandelboxCameraPhi, Clamp(value, 0.01, 3.13)); _p.MandelboxCameraPhi = _mandelboxCameraPhi; Fire(); } }
    private double _mandelboxCameraDistance;
    public double MandelboxCameraDistance { get => _mandelboxCameraDistance; set { Set(ref _mandelboxCameraDistance, Clamp(value, 0.1, 500)); _p.MandelboxCameraDistance = _mandelboxCameraDistance; Fire(); } }

    // ── KIFS ──
    private KifsFoldKind _kifsFold;
    public KifsFoldKind KifsFold { get => _kifsFold; set { Set(ref _kifsFold, value); _p.KifsFold = value; Fire(); } }
    public System.Array KifsFoldKinds => s_KifsFoldKinds;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_KifsFoldKinds = System.Enum.GetValues(typeof(KifsFoldKind));
    private int _kifsIterations;
    public int KifsIterations { get => _kifsIterations; set { Set(ref _kifsIterations, (int)Clamp(value, 2, 32)); _p.KifsIterations = _kifsIterations; Fire(); } }
    private double _kifsScale;
    public double KifsScale { get => _kifsScale; set { Set(ref _kifsScale, Clamp(value, 0.0, 6.0)); _p.KifsScale = _kifsScale; Fire(); } }
    private double _kifsOffsetX;
    public double KifsOffsetX { get => _kifsOffsetX; set { Set(ref _kifsOffsetX, Clamp(value, -3, 3)); _p.KifsOffsetX = _kifsOffsetX; Fire(); } }
    private double _kifsOffsetY;
    public double KifsOffsetY { get => _kifsOffsetY; set { Set(ref _kifsOffsetY, Clamp(value, -3, 3)); _p.KifsOffsetY = _kifsOffsetY; Fire(); } }
    private double _kifsOffsetZ;
    public double KifsOffsetZ { get => _kifsOffsetZ; set { Set(ref _kifsOffsetZ, Clamp(value, -3, 3)); _p.KifsOffsetZ = _kifsOffsetZ; Fire(); } }
    private double _kifsCameraTheta;
    public double KifsCameraTheta { get => _kifsCameraTheta; set { Set(ref _kifsCameraTheta, Clamp(value, -10, 10)); _p.KifsCameraTheta = _kifsCameraTheta; Fire(); } }
    private double _kifsCameraPhi;
    public double KifsCameraPhi { get => _kifsCameraPhi; set { Set(ref _kifsCameraPhi, Clamp(value, 0.01, 3.13)); _p.KifsCameraPhi = _kifsCameraPhi; Fire(); } }
    private double _kifsCameraDistance;
    public double KifsCameraDistance { get => _kifsCameraDistance; set { Set(ref _kifsCameraDistance, Clamp(value, 0.1, 500)); _p.KifsCameraDistance = _kifsCameraDistance; Fire(); } }

    // ── Quaternion Julia ──
    private double _qjCX;
    public double QJuliaCX { get => _qjCX; set { Set(ref _qjCX, Clamp(value, -2, 2)); _p.QJuliaCX = _qjCX; Fire(); } }
    private double _qjCY;
    public double QJuliaCY { get => _qjCY; set { Set(ref _qjCY, Clamp(value, -2, 2)); _p.QJuliaCY = _qjCY; Fire(); } }
    private double _qjCZ;
    public double QJuliaCZ { get => _qjCZ; set { Set(ref _qjCZ, Clamp(value, -2, 2)); _p.QJuliaCZ = _qjCZ; Fire(); } }
    private double _qjCW;
    public double QJuliaCW { get => _qjCW; set { Set(ref _qjCW, Clamp(value, -2, 2)); _p.QJuliaCW = _qjCW; Fire(); } }
    private double _qjSliceW;
    public double QJuliaSliceW { get => _qjSliceW; set { Set(ref _qjSliceW, Clamp(value, -2, 2)); _p.QJuliaSliceW = _qjSliceW; Fire(); } }
    private int _qjIterations;
    public int QJuliaIterations { get => _qjIterations; set { Set(ref _qjIterations, (int)Clamp(value, 2, 32)); _p.QJuliaIterations = _qjIterations; Fire(); } }
    private double _qjCameraTheta;
    public double QJuliaCameraTheta { get => _qjCameraTheta; set { Set(ref _qjCameraTheta, Clamp(value, -10, 10)); _p.QJuliaCameraTheta = _qjCameraTheta; Fire(); } }
    private double _qjCameraPhi;
    public double QJuliaCameraPhi { get => _qjCameraPhi; set { Set(ref _qjCameraPhi, Clamp(value, 0.01, 3.13)); _p.QJuliaCameraPhi = _qjCameraPhi; Fire(); } }
    private double _qjCameraDistance;
    public double QJuliaCameraDistance { get => _qjCameraDistance; set { Set(ref _qjCameraDistance, Clamp(value, 0.1, 500)); _p.QJuliaCameraDistance = _qjCameraDistance; Fire(); } }

    // ── Quaternion Mandelbrot ──
    private double _qmSliceW;
    public double QMandelSliceW { get => _qmSliceW; set { Set(ref _qmSliceW, Clamp(value, -2, 2)); _p.QMandelSliceW = _qmSliceW; Fire(); } }
    // #909 — dual-orbit surface colouring.
    private bool _qmDualColor;
    public bool QMandelDualOrbitColor { get => _qmDualColor; set { Set(ref _qmDualColor, value); _p.QMandelDualOrbitColor = value; Fire(); } }
    private double _qmDualSeedX;
    public double QMandelDualSeedX { get => _qmDualSeedX; set { Set(ref _qmDualSeedX, Clamp(value, -2, 2)); _p.QMandelDualSeedX = _qmDualSeedX; Fire(); } }
    private double _qmDualSeedY;
    public double QMandelDualSeedY { get => _qmDualSeedY; set { Set(ref _qmDualSeedY, Clamp(value, -2, 2)); _p.QMandelDualSeedY = _qmDualSeedY; Fire(); } }
    private double _qmDualSeedZ;
    public double QMandelDualSeedZ { get => _qmDualSeedZ; set { Set(ref _qmDualSeedZ, Clamp(value, -2, 2)); _p.QMandelDualSeedZ = _qmDualSeedZ; Fire(); } }
    private int _qmIterations;
    public int QMandelIterations { get => _qmIterations; set { Set(ref _qmIterations, (int)Clamp(value, 2, 32)); _p.QMandelIterations = _qmIterations; Fire(); } }
    private double _qmCameraTheta;
    public double QMandelCameraTheta { get => _qmCameraTheta; set { Set(ref _qmCameraTheta, Clamp(value, -10, 10)); _p.QMandelCameraTheta = _qmCameraTheta; Fire(); } }
    private double _qmCameraPhi;
    public double QMandelCameraPhi { get => _qmCameraPhi; set { Set(ref _qmCameraPhi, Clamp(value, 0.01, 3.13)); _p.QMandelCameraPhi = _qmCameraPhi; Fire(); } }
    private double _qmCameraDistance;
    public double QMandelCameraDistance { get => _qmCameraDistance; set { Set(ref _qmCameraDistance, Clamp(value, 0.1, 500)); _p.QMandelCameraDistance = _qmCameraDistance; Fire(); } }

    // ── Plasma ──
    private double _plasmaRoughness;
    public double PlasmaRoughness { get => _plasmaRoughness; set { Set(ref _plasmaRoughness, Clamp(value, 0.0, 1.0)); _p.PlasmaRoughness = _plasmaRoughness; Fire(); } }
    private int _plasmaSeed;
    public int PlasmaSeed { get => _plasmaSeed; set { Set(ref _plasmaSeed, value); _p.PlasmaSeed = _plasmaSeed; Fire(); } }

    // ── Acid Warp (#247) ──
    private int _acidWarpPattern;
    public int AcidWarpPattern { get => _acidWarpPattern; set { Set(ref _acidWarpPattern, (int)Clamp(value, 0, FractalParameters.AcidWarpPatternCount - 1)); _p.AcidWarpPattern = _acidWarpPattern; Fire(); } }
    /// <summary>Upper bound for the pattern slider (inclusive).</summary>
    public int AcidWarpPatternMax => FractalParameters.AcidWarpPatternCount - 1;
    private double _acidWarpFrequency;
    public double AcidWarpFrequency { get => _acidWarpFrequency; set { Set(ref _acidWarpFrequency, Clamp(value, 0.1, 8.0)); _p.AcidWarpFrequency = _acidWarpFrequency; Fire(); } }
    private double _acidWarpCenterX;
    public double AcidWarpCenterX { get => _acidWarpCenterX; set { Set(ref _acidWarpCenterX, Clamp(value, -2.0, 2.0)); _p.AcidWarpCenterX = _acidWarpCenterX; Fire(); } }
    private double _acidWarpCenterY;
    public double AcidWarpCenterY { get => _acidWarpCenterY; set { Set(ref _acidWarpCenterY, Clamp(value, -2.0, 2.0)); _p.AcidWarpCenterY = _acidWarpCenterY; Fire(); } }
    private int _acidWarpSeed;
    public int AcidWarpSeed { get => _acidWarpSeed; set { Set(ref _acidWarpSeed, value); _p.AcidWarpSeed = _acidWarpSeed; Fire(); } }
    private double _acidWarpWarpStrength;
    public double AcidWarpWarpStrength { get => _acidWarpWarpStrength; set { Set(ref _acidWarpWarpStrength, Clamp(value, 0.0, 2.0)); _p.AcidWarpWarpStrength = _acidWarpWarpStrength; Fire(); } }
    private bool _acidWarpMorph;
    /// <summary>Enable continuous pattern morphing (blend adjacent patterns via
    /// <see cref="AcidWarpFlow"/>) instead of hard-cutting between them.</summary>
    public bool AcidWarpMorph { get => _acidWarpMorph; set { Set(ref _acidWarpMorph, value); _p.AcidWarpMorph = _acidWarpMorph; Fire(); } }
    private double _acidWarpFlow;
    /// <summary>Continuous pattern position (integer part picks the base pattern,
    /// fraction blends toward the next). Only used when <see cref="AcidWarpMorph"/>
    /// is on. Animate 0 → pattern-count for an endless morph.</summary>
    public double AcidWarpFlow { get => _acidWarpFlow; set { Set(ref _acidWarpFlow, Clamp(value, 0.0, FractalParameters.AcidWarpPatternCount)); _p.AcidWarpFlow = _acidWarpFlow; Fire(); } }
    /// <summary>Upper bound for the Flow slider (== pattern count, wraps).</summary>
    public double AcidWarpFlowMax => FractalParameters.AcidWarpPatternCount;

    // ── Cross-fractal domain warp (#253 / IDEA-3) ──
    private bool _domainWarpEnabled;
    /// <summary>Enable the cross-fractal domain warp — displaces each pixel's
    /// sampling coordinate by a sine-interference field before iterating.</summary>
    public bool DomainWarpEnabled { get => _domainWarpEnabled; set { Set(ref _domainWarpEnabled, value); _p.DomainWarpEnabled = _domainWarpEnabled; Fire(); } }
    private double _domainWarpStrength;
    /// <summary>Domain-warp strength (fraction of the half-view span). 0 = off.</summary>
    public double DomainWarpStrength { get => _domainWarpStrength; set { Set(ref _domainWarpStrength, Clamp(value, 0.0, 1.0)); _p.DomainWarpStrength = _domainWarpStrength; Fire(); } }
    private double _domainWarpFrequency;
    /// <summary>Domain-warp field frequency (spatial density of the swirl).</summary>
    public double DomainWarpFrequency { get => _domainWarpFrequency; set { Set(ref _domainWarpFrequency, Clamp(value, 0.1, 8.0)); _p.DomainWarpFrequency = _domainWarpFrequency; Fire(); } }

    // ── Apollonian ──
    private int _apolloDepth;
    public int ApollonianDepth { get => _apolloDepth; set { Set(ref _apolloDepth, (int)Clamp(value, 0, 40)); _p.ApollonianDepth = _apolloDepth; Fire(); } }
    private double _apolloMinPx;
    public double ApollonianMinPixelRadius { get => _apolloMinPx; set { Set(ref _apolloMinPx, Clamp(value, 0.25, 16.0)); _p.ApollonianMinPixelRadius = _apolloMinPx; Fire(); } }
    private bool _apolloColorByDepth;
    public bool ApollonianColorByDepth { get => _apolloColorByDepth; set { Set(ref _apolloColorByDepth, value); _p.ApollonianColorByDepth = _apolloColorByDepth; Fire(); } }
    private double _apolloRelief;
    public double ApollonianRelief { get => _apolloRelief; set { Set(ref _apolloRelief, Clamp(value, 0.0, 4.0)); _p.ApollonianRelief = _apolloRelief; Fire(); } }

    // ── Random Tiling (Bourke) ──
    private int _rtCount;
    /// <summary>Maximum number of shapes to place.</summary>
    public int RandomTileCount { get => _rtCount; set { Set(ref _rtCount, (int)Clamp(value, 1, 200000)); _p.RandomTileCount = _rtCount; Fire(); } }
    private double _rtSizeExponent;
    /// <summary>Size falloff exponent α (larger → few big + many tiny shapes).</summary>
    public double RandomTileSizeExponent { get => _rtSizeExponent; set { Set(ref _rtSizeExponent, Clamp(value, 0.2, 6.0)); _p.RandomTileSizeExponent = _rtSizeExponent; Fire(); } }
    private int _rtSeed;
    /// <summary>PRNG seed — identical settings + seed reproduce the tiling.</summary>
    public int RandomTileSeed { get => _rtSeed; set { Set(ref _rtSeed, value); _p.RandomTileSeed = _rtSeed; Fire(); } }
    private double _rtGap;
    /// <summary>Margin between shapes as a fraction of the candidate radius.</summary>
    public double RandomTileGap { get => _rtGap; set { Set(ref _rtGap, Clamp(value, 0.0, 2.0)); _p.RandomTileGap = _rtGap; Fire(); } }
    private double _rtMinPx;
    /// <summary>Stop placing when the next radius would draw below this many pixels.</summary>
    public double RandomTileMinPixelRadius { get => _rtMinPx; set { Set(ref _rtMinPx, Clamp(value, 0.25, 16.0)); _p.RandomTileMinPixelRadius = _rtMinPx; Fire(); } }
    private bool _rtColorByIndex;
    /// <summary>Colour by placement index (palette sweep) vs. log-radius.</summary>
    public bool RandomTileColorByIndex { get => _rtColorByIndex; set { Set(ref _rtColorByIndex, value); _p.RandomTileColorByIndex = _rtColorByIndex; Fire(); } }
    private double _rtRelief;
    /// <summary>Dome relief amplitude for 3D themes (0 = flat).</summary>
    public double RandomTileRelief { get => _rtRelief; set { Set(ref _rtRelief, Clamp(value, 0.0, 4.0)); _p.RandomTileRelief = _rtRelief; Fire(); } }
    private RandomTileShape _rtShape;
    /// <summary>Tile shape — Circle / Square / Triangle (polygons get random rotation).</summary>
    public RandomTileShape RandomTileShape { get => _rtShape; set { Set(ref _rtShape, value); _p.RandomTileShape = value; Fire(); } }
    public System.Array RandomTileShapes => s_RandomTileShapes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_RandomTileShapes = System.Enum.GetValues(typeof(RandomTileShape));

    // ── Chaotic Billiard (#627) ──
    private BilliardGeometry _billiardGeometry;
    /// <summary>Obstacle arrangement — ThreeDisk / NDisk / Ring.</summary>
    public BilliardGeometry BilliardGeometry { get => _billiardGeometry; set { Set(ref _billiardGeometry, value); _p.BilliardGeometry = value; LayoutChanged(); Fire(); } }
    /// <summary>#1503 — non-empty when Ring / ThreeDisk neighbours touch or overlap (gaps closed);
    /// #1504 — also when Custom disks touch, or Custom has no layout yet.</summary>
    public string BilliardLayoutWarning => BilliardLayout.Warning(_billiardGeometry, _billiardDiskCount, _billiardDiskRadius, _billiardSeparation,
                                                                  _p.BilliardCustomDisks, _billiardPolygonSides, _billiardPolygonFill);
    /// <summary>#1538 — the Sides control applies.</summary>
    public bool IsBilliardPolygon => _billiardGeometry == BilliardGeometry.Polygon;
    private int _billiardPolygonSides;
    public int BilliardPolygonSides { get => _billiardPolygonSides; set { Set(ref _billiardPolygonSides, (int)Clamp(value, BilliardLayout.MinSides, BilliardLayout.MaxSides)); _p.BilliardPolygonSides = _billiardPolygonSides; LayoutChanged(); Fire(); } }
    private bool _billiardPolygonFill;
    /// <summary>#1539 — fill the polygon's interior too.</summary>
    public bool BilliardPolygonFill { get => _billiardPolygonFill; set { Set(ref _billiardPolygonFill, value); _p.BilliardPolygonFill = value; LayoutChanged(); Fire(); } }
    /// <summary>#1539 — the Rotation control applies.</summary>
    public bool IsBilliardLattice => BilliardLayout.IsLattice(_billiardGeometry);
    private double _billiardLatticeRotation;
    public double BilliardLatticeRotation { get => _billiardLatticeRotation; set { Set(ref _billiardLatticeRotation, Clamp(value, -BilliardLayout.MaxLatticeRotation, BilliardLayout.MaxLatticeRotation)); _p.BilliardLatticeRotation = _billiardLatticeRotation; Fire(); } }
    public bool HasBilliardLayoutWarning => BilliardLayoutWarning.Length > 0;
    /// <summary>#1504 — the Custom geometry is edited in the ray-path inset, not here.</summary>
    public bool IsBilliardCustom => _billiardGeometry == BilliardGeometry.Custom;
    private void LayoutChanged()
    {
        this.RaisePropertyChanged(nameof(BilliardLayoutWarning));
        this.RaisePropertyChanged(nameof(HasBilliardLayoutWarning));
        this.RaisePropertyChanged(nameof(IsBilliardCustom));
        this.RaisePropertyChanged(nameof(IsBilliardPolygon));
        this.RaisePropertyChanged(nameof(IsBilliardLattice));
    }
    public System.Array BilliardGeometries => s_BilliardGeometries;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_BilliardGeometries = System.Enum.GetValues(typeof(BilliardGeometry));
    private int _billiardDiskCount;
    /// <summary>Disk count for NDisk / Ring / Polygon / the lattices (ThreeDisk is always 3).</summary>
    public int BilliardDiskCount { get => _billiardDiskCount; set { Set(ref _billiardDiskCount, (int)Clamp(value, 1, BilliardLayout.MaxDisks)); _p.BilliardDiskCount = _billiardDiskCount; LayoutChanged(); Fire(); } }
    private double _billiardDiskRadius;
    /// <summary>Mirror-disk radius in world units.</summary>
    public double BilliardDiskRadius { get => _billiardDiskRadius; set { Set(ref _billiardDiskRadius, Clamp(value, 0.05, 1.5)); _p.BilliardDiskRadius = _billiardDiskRadius; LayoutChanged(); Fire(); } }
    private double _billiardSeparation;
    /// <summary>Centre spacing (radius of the circle the disk centres sit on).</summary>
    public double BilliardSeparation { get => _billiardSeparation; set { Set(ref _billiardSeparation, Clamp(value, 0.1, 3.0)); _p.BilliardSeparation = _billiardSeparation; LayoutChanged(); Fire(); } }
    private int _billiardMaxBounces;
    /// <summary>Reflection cap before a trajectory is declared trapped.</summary>
    public int BilliardMaxBounces { get => _billiardMaxBounces; set { Set(ref _billiardMaxBounces, (int)Clamp(value, 1, 4096)); _p.BilliardMaxBounces = _billiardMaxBounces; Fire(); } }
    private int _billiardGateCount;
    /// <summary>Number of angular escape-gate sectors (the categorical outcome).</summary>
    public int BilliardGateCount { get => _billiardGateCount; set { Set(ref _billiardGateCount, (int)Clamp(value, 2, 64)); _p.BilliardGateCount = _billiardGateCount; Fire(); } }
    private int _billiardSeed;
    /// <summary>PRNG seed for the NDisk arrangement.</summary>
    public int BilliardSeed { get => _billiardSeed; set { Set(ref _billiardSeed, value); _p.BilliardSeed = _billiardSeed; Fire(); } }
    // #1445 — launch / gate mode and miss muting.
    private BilliardLaunchMode _billiardLaunchMode;
    public BilliardLaunchMode BilliardLaunchMode { get => _billiardLaunchMode; set { Set(ref _billiardLaunchMode, value); _p.BilliardLaunchMode = value; Fire(); } }
    public System.Array BilliardLaunchModes => s_BilliardLaunchModes;   // cached (see BilliardGeometries)
    private static readonly System.Array s_BilliardLaunchModes = System.Enum.GetValues(typeof(BilliardLaunchMode));
    private BilliardGateMode _billiardGateMode;
    public BilliardGateMode BilliardGateMode { get => _billiardGateMode; set { Set(ref _billiardGateMode, value); _p.BilliardGateMode = value; Fire(); } }
    public System.Array BilliardGateModes => s_BilliardGateModes;
    private static readonly System.Array s_BilliardGateModes = System.Enum.GetValues(typeof(BilliardGateMode));
    private bool _billiardMuteMisses;
    public bool BilliardMuteMisses { get => _billiardMuteMisses; set { Set(ref _billiardMuteMisses, value); _p.BilliardMuteMisses = value; Fire(); } }

    // ── Billiard Rays (#1506) ──
    private BilliardRaySweep _raysSweep;
    public BilliardRaySweep BilliardRaysSweep { get => _raysSweep; set { Set(ref _raysSweep, value); _p.BilliardRaysSweep = value; SweepChanged(); Fire(); } }
    public System.Array BilliardRaySweeps => s_BilliardRaySweeps;   // cached (see BilliardGeometries)
    private static readonly System.Array s_BilliardRaySweeps = System.Enum.GetValues(typeof(BilliardRaySweep));
    /// <summary>Which sweep controls apply (the panel hides the rest).</summary>
    public bool IsRaysBSweep => _raysSweep == BilliardRaySweep.BSweep;
    public bool IsRaysAngleSweep => _raysSweep == BilliardRaySweep.AngleSweep;
    public bool IsRaysPointSource => _raysSweep == BilliardRaySweep.PointSource;
    public bool RaysUsesAngle => _raysSweep is BilliardRaySweep.BSweep or BilliardRaySweep.AngleSweep or BilliardRaySweep.PointSource;
    public bool RaysUsesSpread => _raysSweep is BilliardRaySweep.AngleSweep or BilliardRaySweep.PointSource;
    public bool RaysUsesSeed => _raysSweep is BilliardRaySweep.AngleSweep or BilliardRaySweep.RandomFarField or BilliardRaySweep.PhaseSpace;
    private void SweepChanged()
    {
        foreach (var n in new[] { nameof(IsRaysBSweep), nameof(IsRaysAngleSweep), nameof(IsRaysPointSource),
                                  nameof(RaysUsesAngle), nameof(RaysUsesSpread), nameof(RaysUsesSeed) })
            this.RaisePropertyChanged(n);
    }
    private int _raysCount;
    public int BilliardRaysCount { get => _raysCount; set { Set(ref _raysCount, (int)Clamp(value, 1, 2_000_000)); _p.BilliardRaysCount = _raysCount; Fire(); } }
    private int _raysAngleCount;
    public int BilliardRaysAngleCount { get => _raysAngleCount; set { Set(ref _raysAngleCount, (int)Clamp(value, 1, 360)); _p.BilliardRaysAngleCount = _raysAngleCount; Fire(); } }
    private double _raysAngle;
    public double BilliardRaysAngle { get => _raysAngle; set { Set(ref _raysAngle, Clamp(value, -360.0, 360.0)); _p.BilliardRaysAngle = _raysAngle; Fire(); } }
    private double _raysSpread;
    public double BilliardRaysSpread { get => _raysSpread; set { Set(ref _raysSpread, Clamp(value, 0.0, 360.0)); _p.BilliardRaysSpread = _raysSpread; Fire(); } }
    private double _raysSourceX;
    public double BilliardRaysSourceX { get => _raysSourceX; set { Set(ref _raysSourceX, Clamp(value, -20.0, 20.0)); _p.BilliardRaysSourceX = _raysSourceX; Fire(); } }
    private double _raysSourceY;
    public double BilliardRaysSourceY { get => _raysSourceY; set { Set(ref _raysSourceY, Clamp(value, -20.0, 20.0)); _p.BilliardRaysSourceY = _raysSourceY; Fire(); } }
    private int _raysSeed;
    public int BilliardRaysSeed { get => _raysSeed; set { Set(ref _raysSeed, value); _p.BilliardRaysSeed = _raysSeed; Fire(); } }
    private int _raysMinBounces;
    public int BilliardRaysMinBounces { get => _raysMinBounces; set { Set(ref _raysMinBounces, (int)Clamp(value, 0, 4096)); _p.BilliardRaysMinBounces = _raysMinBounces; Fire(); } }
    // #1548 — the Math Plane scene as text (S2 #1549 adds the object editor).
    private string _mathPlaneScene = string.Empty;
    public string MathPlaneSceneText
    {
        get => _mathPlaneScene;
        set
        {
            Set(ref _mathPlaneScene, value ?? string.Empty);
            _p.MathPlaneScene = _mathPlaneScene;
            UpdateMathPlaneSceneError();
            Fire();
        }
    }
    private string? _mathPlaneSceneError;
    /// <summary>The scene's parse error ("statement 2, col 9: ..."), or null.</summary>
    public string? MathPlaneSceneError { get => _mathPlaneSceneError; private set => Set(ref _mathPlaneSceneError, value); }
    private void UpdateMathPlaneSceneError()
        => MathPlaneSceneError = FracturingFog.Models.MathPlaneScene.TryParse(_mathPlaneScene, out _, out var e)
            ? null : e!.ToString();

    private bool _raysShowDisks;
    public bool BilliardRaysShowDisks { get => _raysShowDisks; set { Set(ref _raysShowDisks, value); _p.BilliardRaysShowDisks = value; Fire(); } }

    // ── Black hole shadows (#1923) ──
    private BlackHoleLayout _bhLayout;
    public BlackHoleLayout BlackHoleLayout { get => _bhLayout; set { Set(ref _bhLayout, value); _p.BlackHoleLayout = value; BhLayoutChanged(); Fire(); } }
    public System.Array BlackHoleLayouts => s_BlackHoleLayouts;
    private static readonly System.Array s_BlackHoleLayouts = System.Enum.GetValues(typeof(BlackHoleLayout));
    /// <summary>Which layout controls apply (the panel hides the rest).</summary>
    public bool BhUsesMass2 => _bhLayout == BlackHoleLayout.Binary;
    public bool BhUsesSeparation => _bhLayout is BlackHoleLayout.Binary or BlackHoleLayout.Triangle or BlackHoleLayout.Square;
    public bool BhUsesMass1 => _bhLayout is not (BlackHoleLayout.Custom or BlackHoleLayout.UserLens);
    /// <summary>The holes text box: Custom, and UserLens (#1995: its capture spheres).</summary>
    public bool BhIsCustom => _bhLayout is BlackHoleLayout.Custom or BlackHoleLayout.UserLens;
    /// <summary>#1995 — the User Lens controls.</summary>
    public bool BhIsUserLens => IsBlackHoleShadow && _bhLayout == BlackHoleLayout.UserLens;
    private void BhLayoutChanged()
    {
        foreach (var n in new[] { nameof(BhUsesMass2), nameof(BhUsesSeparation), nameof(BhUsesMass1), nameof(BhIsCustom), nameof(BhIsUserLens), nameof(BhLensStatus) })
            this.RaisePropertyChanged(n);
    }

    // ── #1995 — User Lens ──
    private string _bhLens = "";
    private double _bhLensCapture;
    public string BlackHoleLensSource
    {
        get => _bhLens;
        set { Set(ref _bhLens, value ?? ""); _p.BlackHoleLensSource = _bhLens; this.RaisePropertyChanged(nameof(BhLensStatus)); Fire(); }
    }
    public double BlackHoleLensCapture { get => _bhLensCapture; set { Set(ref _bhLensCapture, Clamp(value, 0.0, 1e6)); _p.BlackHoleLensCapture = _bhLensCapture; Fire(); } }
    /// <summary>#1995 — the lens's parse error, or whether it is harmonic (a vacuum Majumdar-Papapetrou
    /// spacetime) or only an optical medium: ∇²U from its symbolic second derivatives, sampled on a
    /// grid of points away from the listed holes.</summary>
    public string BhLensStatus
    {
        get
        {
            if (!FracturingFog.Models.RealExpression.TryParse(_bhLens, new[] { "x", "y", "z" }, out var u, out var err)) return "U: " + err;
            var lap = u!.Laplacian().Compile();
            double worst = 0;
            int n = 0;
            var v = new double[3];
            for (double x = -3.3; x <= 3.3; x += 1.1)
                for (double y = -3.3; y <= 3.3; y += 1.1)
                    for (double z = -3.3; z <= 3.3; z += 1.1)
                    {
                        v[0] = x + 0.137; v[1] = y + 0.071; v[2] = z + 0.093;   // off the axes and the usual hole sites
                        double l = lap(v), uu = u.Eval(v);
                        if (!double.IsFinite(l) || !double.IsFinite(uu)) continue;
                        worst = Math.Max(worst, Math.Abs(l) / Math.Max(1.0, Math.Abs(uu)));
                        n++;
                    }
            if (n == 0) return "";
            return worst < 1e-8
                ? "Harmonic (lap U = 0 at the sample points): a vacuum Majumdar-Papapetrou spacetime."
                : $"Not harmonic (|lap U| up to {worst:0.###E+0}): an optical medium for the rays, not a solution of Einstein's equations.";
        }
    }
    private double _bhMass1;
    public double BlackHoleMass1 { get => _bhMass1; set { Set(ref _bhMass1, Clamp(value, 0.001, 100.0)); _p.BlackHoleMass1 = _bhMass1; Fire(); } }
    private double _bhMass2;
    public double BlackHoleMass2 { get => _bhMass2; set { Set(ref _bhMass2, Clamp(value, 0.0, 100.0)); _p.BlackHoleMass2 = _bhMass2; Fire(); } }
    private double _bhSeparation;
    public double BlackHoleSeparation { get => _bhSeparation; set { Set(ref _bhSeparation, Clamp(value, 0.0, 1000.0)); _p.BlackHoleSeparation = _bhSeparation; Fire(); } }
    private string _bhCustom = string.Empty;
    public string BlackHoleCustom { get => _bhCustom; set { Set(ref _bhCustom, value ?? string.Empty); _p.BlackHoleCustom = _bhCustom; Fire(); } }
    private double _bhDistance;
    public double BlackHoleCameraDistance { get => _bhDistance; set { Set(ref _bhDistance, Clamp(value, 10.0, 100000.0)); _p.BlackHoleCameraDistance = _bhDistance; Fire(); } }
    private double _bhInclination;
    public double BlackHoleInclination { get => _bhInclination; set { Set(ref _bhInclination, Clamp(value, 0.0, 180.0)); _p.BlackHoleInclination = _bhInclination; Fire(); } }
    private double _bhAzimuth;
    public double BlackHoleAzimuth { get => _bhAzimuth; set { Set(ref _bhAzimuth, Clamp(value, -360.0, 360.0)); _p.BlackHoleAzimuth = _bhAzimuth; Fire(); } }
    private double _bhCapture;
    public double BlackHoleCaptureFraction { get => _bhCapture; set { Set(ref _bhCapture, Clamp(value, 0.00001, 0.5)); _p.BlackHoleCaptureFraction = _bhCapture; Fire(); } }
    private double _bhTolerance;
    public double BlackHoleTolerance { get => _bhTolerance; set { Set(ref _bhTolerance, Clamp(value, 1e-13, 1e-4)); _p.BlackHoleTolerance = _bhTolerance; Fire(); } }
    private int _bhMaxSteps;
    public int BlackHoleMaxSteps { get => _bhMaxSteps; set { Set(ref _bhMaxSteps, (int)Clamp(value, 100, 1_000_000)); _p.BlackHoleMaxSteps = _bhMaxSteps; Fire(); } }
    // #1924 — colouring channel.
    private BlackHoleChannel _bhChannel;
    public BlackHoleChannel BlackHoleChannel { get => _bhChannel; set { Set(ref _bhChannel, value); _p.BlackHoleChannel = value; this.RaisePropertyChanged(nameof(BhUsesChannel)); Fire(); } }
    public System.Array BlackHoleChannels => s_BlackHoleChannels;
    private static readonly System.Array s_BlackHoleChannels = System.Enum.GetValues(typeof(BlackHoleChannel));
    /// <summary>Shade-fates and scale apply to every channel except Fate.</summary>
    public bool BhUsesChannel => _bhChannel != BlackHoleChannel.Fate;
    private bool _bhShadeFates;
    public bool BlackHoleShadeFates { get => _bhShadeFates; set { Set(ref _bhShadeFates, value); _p.BlackHoleShadeFates = value; Fire(); } }
    private double _bhChannelScale;
    public double BlackHoleChannelScale { get => _bhChannelScale; set { Set(ref _bhChannelScale, Clamp(value, 0.01, 100.0)); _p.BlackHoleChannelScale = _bhChannelScale; Fire(); } }
    // #1925 — projection and sky.
    private BlackHoleProjection _bhProjection;
    public BlackHoleProjection BlackHoleProjection { get => _bhProjection; set { Set(ref _bhProjection, value); _p.BlackHoleProjection = value; Fire(); } }
    public System.Array BlackHoleProjections => s_BlackHoleProjections;
    private static readonly System.Array s_BlackHoleProjections = System.Enum.GetValues(typeof(BlackHoleProjection));
    private BlackHoleSky _bhSky;
    public BlackHoleSky BlackHoleSky { get => _bhSky; set { Set(ref _bhSky, value); _p.BlackHoleSky = value; BhSkyChanged(); Fire(); } }
    public System.Array BlackHoleSkies => s_BlackHoleSkies;
    private static readonly System.Array s_BlackHoleSkies = System.Enum.GetValues(typeof(BlackHoleSky));
    /// <summary>Divisions apply to the procedural skies; the seed to the stars; rotation to any sky.</summary>
    public bool BhSkyProcedural => _bhSky is BlackHoleSky.Checker or BlackHoleSky.Grid or BlackHoleSky.Stars;
    public bool BhSkyStars => _bhSky == BlackHoleSky.Stars;
    public bool BhSkyOn => _bhSky != BlackHoleSky.Off;
    private void BhSkyChanged()
    {
        foreach (var n in new[] { nameof(BhSkyProcedural), nameof(BhSkyStars), nameof(BhSkyOn) })
            this.RaisePropertyChanged(n);
    }
    private int _bhSkyDivisions;
    public int BlackHoleSkyDivisions { get => _bhSkyDivisions; set { Set(ref _bhSkyDivisions, (int)Clamp(value, 1, 512)); _p.BlackHoleSkyDivisions = _bhSkyDivisions; Fire(); } }
    private int _bhSkySeed;
    public int BlackHoleSkySeed { get => _bhSkySeed; set { Set(ref _bhSkySeed, value); _p.BlackHoleSkySeed = value; Fire(); } }
    private double _bhSkyRotation;
    public double BlackHoleSkyRotation { get => _bhSkyRotation; set { Set(ref _bhSkyRotation, Clamp(value, -360.0, 360.0)); _p.BlackHoleSkyRotation = _bhSkyRotation; Fire(); } }
    // #1970 — solid blocks (opt-in).
    private bool _bhSolidBlocks;
    public bool BlackHoleSolidBlocks { get => _bhSolidBlocks; set { Set(ref _bhSolidBlocks, value); _p.BlackHoleSolidBlocks = value; Fire(); } }
    // #1926 — GPU precision.
    private BlackHoleGpuPrecision _bhGpuPrecision;
    public BlackHoleGpuPrecision BlackHoleGpuPrecision { get => _bhGpuPrecision; set { Set(ref _bhGpuPrecision, value); _p.BlackHoleGpuPrecision = value; Fire(); } }
    public System.Array BlackHoleGpuPrecisions => s_BlackHoleGpuPrecisions;
    // #1927 — double-double edges past fp64.
    private bool _bhDdEdges;
    public bool BlackHoleDdEdges { get => _bhDdEdges; set { Set(ref _bhDdEdges, value); _p.BlackHoleDdEdges = value; Fire(); } }
    private static readonly System.Array s_BlackHoleGpuPrecisions = System.Enum.GetValues(typeof(BlackHoleGpuPrecision));

    // ── #1942 — Hénon-Heiles exit basins ─────────────────────────────────────
    private double _hhEnergy;
    public double HenonHeilesEnergy { get => _hhEnergy; set { Set(ref _hhEnergy, Clamp(value, 0.0, 10.0)); _p.HenonHeilesEnergy = _hhEnergy; Fire(); } }
    private HenonHeilesView _hhView;
    public HenonHeilesView HenonHeilesView { get => _hhView; set { Set(ref _hhView, value); _p.HenonHeilesView = value; HhLaunchChanged(); Fire(); } }
    public System.Array HenonHeilesViews => s_HenonHeilesViews;
    private static readonly System.Array s_HenonHeilesViews = System.Enum.GetValues(typeof(HenonHeilesView));
    private HenonHeilesLaunch _hhLaunch;
    public HenonHeilesLaunch HenonHeilesLaunch { get => _hhLaunch; set { Set(ref _hhLaunch, value); _p.HenonHeilesLaunch = value; HhLaunchChanged(); Fire(); } }
    public System.Array HenonHeilesLaunches => s_HenonHeilesLaunches;
    private static readonly System.Array s_HenonHeilesLaunches = System.Enum.GetValues(typeof(HenonHeilesLaunch));
    /// <summary>The launch rule applies to the Plane view; the angle to FixedAngle.</summary>
    public bool HhIsPlane => _hhView == HenonHeilesView.Plane;
    public bool HhIsFixedAngle => HhIsPlane && _hhLaunch == HenonHeilesLaunch.FixedAngle;
    private void HhLaunchChanged()
    {
        this.RaisePropertyChanged(nameof(HhIsPlane));
        this.RaisePropertyChanged(nameof(HhIsFixedAngle));
    }
    private double _hhLaunchAngle;
    public double HenonHeilesLaunchAngle { get => _hhLaunchAngle; set { Set(ref _hhLaunchAngle, Clamp(value, -360.0, 360.0)); _p.HenonHeilesLaunchAngle = _hhLaunchAngle; Fire(); } }
    private HenonHeilesChannel _hhChannel;
    public HenonHeilesChannel HenonHeilesChannel { get => _hhChannel; set { Set(ref _hhChannel, value); _p.HenonHeilesChannel = value; this.RaisePropertyChanged(nameof(HhUsesChannel)); this.RaisePropertyChanged(nameof(PicksLyapunov)); RaiseLagrangian(); Fire(); } }
    public System.Array HenonHeilesChannels => s_HenonHeilesChannels;
    private static readonly System.Array s_HenonHeilesChannels = System.Enum.GetValues(typeof(HenonHeilesChannel));
    public bool HhUsesChannel => _hhChannel != HenonHeilesChannel.Exit;
    private double _hhChannelScale;
    public double HenonHeilesChannelScale { get => _hhChannelScale; set { Set(ref _hhChannelScale, Clamp(value, 0.01, 100.0)); _p.HenonHeilesChannelScale = _hhChannelScale; Fire(); } }
    private double _hhMaxTime;
    public double HenonHeilesMaxTime { get => _hhMaxTime; set { Set(ref _hhMaxTime, Clamp(value, 1.0, 100000.0)); _p.HenonHeilesMaxTime = _hhMaxTime; Fire(); } }
    private double _hhTolerance;
    public double HenonHeilesTolerance { get => _hhTolerance; set { Set(ref _hhTolerance, Clamp(value, 1e-13, 1e-3)); _p.HenonHeilesTolerance = _hhTolerance; Fire(); } }
    // #2049 — GPU precision, flat exit colours, solid blocks.
    private BlackHoleGpuPrecision _hhGpuPrecision;
    private bool _hhShadeExits, _hhSolidBlocks;
    public BlackHoleGpuPrecision HenonHeilesGpuPrecision { get => _hhGpuPrecision; set { Set(ref _hhGpuPrecision, value); _p.HenonHeilesGpuPrecision = value; Fire(); } }
    public bool HenonHeilesShadeExits { get => _hhShadeExits; set { Set(ref _hhShadeExits, value); _p.HenonHeilesShadeExits = value; Fire(); } }
    public bool HenonHeilesSolidBlocks { get => _hhSolidBlocks; set { Set(ref _hhSolidBlocks, value); _p.HenonHeilesSolidBlocks = value; Fire(); } }

    // ── #1943 — restricted three-body basins ─────────────────────────────────
    private ThreeBodyView _tbView;
    public ThreeBodyView ThreeBodyView { get => _tbView; set { Set(ref _tbView, value); _p.ThreeBodyView = value; TbVisibilityChanged(); Fire(); } }
    public System.Array ThreeBodyViews => s_ThreeBodyViews;
    private static readonly System.Array s_ThreeBodyViews = System.Enum.GetValues(typeof(ThreeBodyView));
    private ThreeBodyLaunch _tbLaunch;
    public ThreeBodyLaunch ThreeBodyLaunch { get => _tbLaunch; set { Set(ref _tbLaunch, value); _p.ThreeBodyLaunch = value; TbVisibilityChanged(); Fire(); } }
    public System.Array ThreeBodyLaunches => s_ThreeBodyLaunches;
    private static readonly System.Array s_ThreeBodyLaunches = System.Enum.GetValues(typeof(ThreeBodyLaunch));
    public bool TbIsFates => _tbView == ThreeBodyView.Fates;
    public bool TbIsLagrange => _tbView == ThreeBodyView.LagrangeBasins;
    public bool TbIsFixedAngle => TbIsFates && _tbLaunch == ThreeBodyLaunch.FixedAngle;
    private void TbVisibilityChanged()
    {
        foreach (var n in new[] { nameof(TbIsFates), nameof(TbIsLagrange), nameof(TbIsFixedAngle) })
            this.RaisePropertyChanged(n);
    }
    private double _tbMu;
    public double ThreeBodyMassRatio { get => _tbMu; set { Set(ref _tbMu, Clamp(value, 1e-6, 0.5)); _p.ThreeBodyMassRatio = _tbMu; Fire(); } }
    private double _tbJacobi;
    public double ThreeBodyJacobi { get => _tbJacobi; set { Set(ref _tbJacobi, Clamp(value, -10.0, 10.0)); _p.ThreeBodyJacobi = _tbJacobi; Fire(); } }
    private double _tbLaunchAngle;
    public double ThreeBodyLaunchAngle { get => _tbLaunchAngle; set { Set(ref _tbLaunchAngle, Clamp(value, -360.0, 360.0)); _p.ThreeBodyLaunchAngle = _tbLaunchAngle; Fire(); } }
    private double _tbCrash;
    public double ThreeBodyCrashRadius { get => _tbCrash; set { Set(ref _tbCrash, Clamp(value, 1e-6, 0.4)); _p.ThreeBodyCrashRadius = _tbCrash; Fire(); } }
    private double _tbEscape;
    public double ThreeBodyEscapeRadius { get => _tbEscape; set { Set(ref _tbEscape, Clamp(value, 2.0, 1000.0)); _p.ThreeBodyEscapeRadius = _tbEscape; Fire(); } }
    private double _tbMaxTime;
    public double ThreeBodyMaxTime { get => _tbMaxTime; set { Set(ref _tbMaxTime, Clamp(value, 1.0, 100000.0)); _p.ThreeBodyMaxTime = _tbMaxTime; Fire(); } }
    private double _tbTolerance;
    public double ThreeBodyTolerance { get => _tbTolerance; set { Set(ref _tbTolerance, Clamp(value, 1e-13, 1e-3)); _p.ThreeBodyTolerance = _tbTolerance; Fire(); } }
    private int _tbNewton;
    public int ThreeBodyNewtonIterations { get => _tbNewton; set { Set(ref _tbNewton, (int)Clamp(value, 1, 10000)); _p.ThreeBodyNewtonIterations = _tbNewton; Fire(); } }
    // #2049 — GPU precision.
    private BlackHoleGpuPrecision _tbGpuPrecision = BlackHoleGpuPrecision.Double;
    public BlackHoleGpuPrecision ThreeBodyGpuPrecision { get => _tbGpuPrecision; set { Set(ref _tbGpuPrecision, value); _p.ThreeBodyGpuPrecision = value; Fire(); } }

    // ── #1944 — magnetised black hole ────────────────────────────────────────
    private MagnetisedBhView _mbView;
    public MagnetisedBhView MagBhView { get => _mbView; set { Set(ref _mbView, value); _p.MagBhView = value; this.RaisePropertyChanged(nameof(MbIsKick)); this.RaisePropertyChanged(nameof(MbIsMeridional)); Fire(); } }
    public System.Array MagBhViews => s_MagBhViews;
    private static readonly System.Array s_MagBhViews = System.Enum.GetValues(typeof(MagnetisedBhView));
    public bool MbIsKick => _mbView == MagnetisedBhView.Kick;
    public bool MbIsMeridional => _mbView == MagnetisedBhView.Meridional;
    private MagnetisedBhBranch _mbBranch;
    public MagnetisedBhBranch MagBhBranch { get => _mbBranch; set { Set(ref _mbBranch, value); _p.MagBhBranch = value; Fire(); } }
    public System.Array MagBhBranches => s_MagBhBranches;
    private static readonly System.Array s_MagBhBranches = System.Enum.GetValues(typeof(MagnetisedBhBranch));
    private double _mbField;
    public double MagBhField { get => _mbField; set { Set(ref _mbField, Clamp(value, -10.0, 10.0)); _p.MagBhField = _mbField; Fire(); } }
    private double _mbEnergy;
    public double MagBhEnergy { get => _mbEnergy; set { Set(ref _mbEnergy, Clamp(value, 0.0, 100.0)); _p.MagBhEnergy = _mbEnergy; Fire(); } }
    private double _mbL;
    public double MagBhAngularMomentum { get => _mbL; set { Set(ref _mbL, Clamp(value, -100.0, 100.0)); _p.MagBhAngularMomentum = _mbL; Fire(); } }
    private double _mbAngle;
    public double MagBhLaunchAngle { get => _mbAngle; set { Set(ref _mbAngle, Clamp(value, -360.0, 360.0)); _p.MagBhLaunchAngle = _mbAngle; Fire(); } }
    private double _mbEscape;
    public double MagBhEscapeHeight { get => _mbEscape; set { Set(ref _mbEscape, Clamp(value, 5.0, 100000.0)); _p.MagBhEscapeHeight = _mbEscape; Fire(); } }
    private double _mbMaxTime;
    public double MagBhMaxTime { get => _mbMaxTime; set { Set(ref _mbMaxTime, Clamp(value, 1.0, 1e6)); _p.MagBhMaxTime = _mbMaxTime; Fire(); } }
    private double _mbTolerance;
    public double MagBhTolerance { get => _mbTolerance; set { Set(ref _mbTolerance, Clamp(value, 1e-13, 1e-3)); _p.MagBhTolerance = _mbTolerance; Fire(); } }
    private BlackHoleGpuPrecision _mbGpuPrecision = BlackHoleGpuPrecision.Double;
    /// <summary>#2163 — GPU trace precision of final frames.</summary>
    public BlackHoleGpuPrecision MagBhGpuPrecision { get => _mbGpuPrecision; set { Set(ref _mbGpuPrecision, value); _p.MagBhGpuPrecision = value; Fire(); } }

    // ── #1945 — spinning compact binaries ────────────────────────────────────
    private double _sbQ, _sbChi1, _sbChi2, _sbPhi1, _sbPhi2, _sbR0, _sbV0, _sbMerge, _sbSeparate, _sbOrbits, _sbTol;
    private bool _sbRr;
    private SpinningBinaryOutcomeMode _sbOutcome;
    public double SpinBinMassRatio { get => _sbQ; set { Set(ref _sbQ, Clamp(value, 0.01, 1.0)); _p.SpinBinMassRatio = _sbQ; Fire(); } }
    public double SpinBinChi1 { get => _sbChi1; set { Set(ref _sbChi1, Clamp(value, 0.0, 1.0)); _p.SpinBinChi1 = _sbChi1; Fire(); } }
    public double SpinBinChi2 { get => _sbChi2; set { Set(ref _sbChi2, Clamp(value, 0.0, 1.0)); _p.SpinBinChi2 = _sbChi2; Fire(); } }
    public double SpinBinPhi1 { get => _sbPhi1; set { Set(ref _sbPhi1, Clamp(value, -360.0, 360.0)); _p.SpinBinPhi1 = _sbPhi1; Fire(); } }
    public double SpinBinPhi2 { get => _sbPhi2; set { Set(ref _sbPhi2, Clamp(value, -360.0, 360.0)); _p.SpinBinPhi2 = _sbPhi2; Fire(); } }
    public double SpinBinSeparation { get => _sbR0; set { Set(ref _sbR0, Clamp(value, 2.0, 10000.0)); _p.SpinBinSeparation = _sbR0; Fire(); } }
    public double SpinBinVelocity { get => _sbV0; set { Set(ref _sbV0, Clamp(value, 0.0, 0.99)); _p.SpinBinVelocity = _sbV0; Fire(); } }
    public bool SpinBinRadiationReaction { get => _sbRr; set { Set(ref _sbRr, value); _p.SpinBinRadiationReaction = value; Fire(); } }
    public SpinningBinaryOutcomeMode SpinBinOutcome { get => _sbOutcome; set { Set(ref _sbOutcome, value); _p.SpinBinOutcome = value; Fire(); } }
    public System.Array SpinBinOutcomes => s_SpinBinOutcomes;
    private static readonly System.Array s_SpinBinOutcomes = System.Enum.GetValues(typeof(SpinningBinaryOutcomeMode));
    public double SpinBinMergeRadius { get => _sbMerge; set { Set(ref _sbMerge, Clamp(value, 0.1, 1000.0)); _p.SpinBinMergeRadius = _sbMerge; Fire(); } }
    public double SpinBinSeparateRadius { get => _sbSeparate; set { Set(ref _sbSeparate, Clamp(value, 3.0, 1e6)); _p.SpinBinSeparateRadius = _sbSeparate; Fire(); } }
    public double SpinBinMaxOrbits { get => _sbOrbits; set { Set(ref _sbOrbits, Clamp(value, 1.0, 100000.0)); _p.SpinBinMaxOrbits = _sbOrbits; Fire(); } }
    public double SpinBinTolerance { get => _sbTol; set { Set(ref _sbTol, Clamp(value, 1e-13, 1e-3)); _p.SpinBinTolerance = _sbTol; Fire(); } }
    // #2049 — GPU precision.
    private BlackHoleGpuPrecision _sbGpuPrecision = BlackHoleGpuPrecision.Double;
    public BlackHoleGpuPrecision SpinBinGpuPrecision { get => _sbGpuPrecision; set { Set(ref _sbGpuPrecision, value); _p.SpinBinGpuPrecision = value; Fire(); } }

    // ── #1946 — Mixmaster ────────────────────────────────────────────────────
    private MixmasterView _mxView;
    private double _mxUExit, _mxOmegaDot, _mxOmega, _mxAlphaDot, _mxBetaDot, _mxMaxTime, _mxTol;
    public MixmasterView MixView { get => _mxView; set { Set(ref _mxView, value); _p.MixView = value; this.RaisePropertyChanged(nameof(MixIsKasner)); this.RaisePropertyChanged(nameof(MixIsAnisotropy)); Fire(); } }
    public System.Array MixViews => s_MixViews;
    private static readonly System.Array s_MixViews = System.Enum.GetValues(typeof(MixmasterView));
    public bool MixIsKasner => _mxView == MixmasterView.KasnerUV;
    public bool MixIsAnisotropy => _mxView == MixmasterView.Anisotropy;
    public double MixUExit { get => _mxUExit; set { Set(ref _mxUExit, Clamp(value, 2.0, 1000.0)); _p.MixUExit = _mxUExit; Fire(); } }
    public double MixOmegaDot { get => _mxOmegaDot; set { Set(ref _mxOmegaDot, Clamp(value, -100.0, 100.0)); _p.MixOmegaDot = _mxOmegaDot; Fire(); } }
    public double MixOmega { get => _mxOmega; set { Set(ref _mxOmega, Clamp(value, -100.0, 100.0)); _p.MixOmega = _mxOmega; Fire(); } }
    public double MixAlphaDot { get => _mxAlphaDot; set { Set(ref _mxAlphaDot, Clamp(value, -1000.0, 1000.0)); _p.MixAlphaDot = _mxAlphaDot; Fire(); } }
    public double MixBetaDot { get => _mxBetaDot; set { Set(ref _mxBetaDot, Clamp(value, -1000.0, 1000.0)); _p.MixBetaDot = _mxBetaDot; Fire(); } }
    public double MixMaxTime { get => _mxMaxTime; set { Set(ref _mxMaxTime, Clamp(value, 1.0, 1e300)); _p.MixMaxTime = _mxMaxTime; this.RaisePropertyChanged(nameof(MixMaxTimeExponent)); Fire(); } }
    /// <summary>The arc-length limit as a power of ten (0 to 300), for the panel: Avalonia's
    /// NumericUpDown is decimal-backed (at most about 7.9e28), and the limit's default is 1e30, so the
    /// box edits the exponent instead (an e-notation Maximum crashed the Params view).</summary>
    public double MixMaxTimeExponent
    {
        get => Math.Log10(_mxMaxTime);
        set { if (double.IsFinite(value)) MixMaxTime = Math.Pow(10.0, Clamp(value, 0.0, 300.0)); }
    }
    public double MixTolerance { get => _mxTol; set { Set(ref _mxTol, Clamp(value, 1e-13, 1e-3)); _p.MixTolerance = _mxTol; Fire(); } }

    // ── #1948 — microlensing ─────────────────────────────────────────────────
    private MicrolensLayout _mlLayout;
    private MicrolensMassFunction _mlMass;
    private double _mlKs, _mlKc, _mlG, _mlR, _mlMin, _mlRpp, _mlPad, _mlScale;
    private int _mlSeed;
    public MicrolensLayout MicroLayout { get => _mlLayout; set { Set(ref _mlLayout, value); _p.MicroLayout = value; this.RaisePropertyChanged(nameof(MicroIsField)); Fire(); } }
    public System.Array MicroLayouts => s_MicroLayouts;
    private static readonly System.Array s_MicroLayouts = System.Enum.GetValues(typeof(MicrolensLayout));
    public bool MicroIsField => _mlLayout == MicrolensLayout.Field;
    public MicrolensMassFunction MicroMassFunction { get => _mlMass; set { Set(ref _mlMass, value); _p.MicroMassFunction = value; Fire(); } }
    public System.Array MicroMassFunctions => s_MicroMassFunctions;
    private static readonly System.Array s_MicroMassFunctions = System.Enum.GetValues(typeof(MicrolensMassFunction));
    public double MicroKappaStars { get => _mlKs; set { Set(ref _mlKs, Clamp(value, 0.0, 5.0)); _p.MicroKappaStars = _mlKs; Fire(); } }
    public double MicroKappaSmooth { get => _mlKc; set { Set(ref _mlKc, Clamp(value, -5.0, 5.0)); _p.MicroKappaSmooth = _mlKc; Fire(); } }
    public double MicroShear { get => _mlG; set { Set(ref _mlG, Clamp(value, -5.0, 5.0)); _p.MicroShear = _mlG; Fire(); } }
    public double MicroFieldRadius { get => _mlR; set { Set(ref _mlR, Clamp(value, 1.0, 200.0)); _p.MicroFieldRadius = _mlR; Fire(); } }
    public int MicroSeed { get => _mlSeed; set { Set(ref _mlSeed, value); _p.MicroSeed = value; Fire(); } }
    public double MicroMassMin { get => _mlMin; set { Set(ref _mlMin, Clamp(value, 0.001, 1.0)); _p.MicroMassMin = _mlMin; Fire(); } }
    public double MicroRaysPerPixel { get => _mlRpp; set { Set(ref _mlRpp, Clamp(value, 0.01, 10000.0)); _p.MicroRaysPerPixel = _mlRpp; Fire(); } }
    public double MicroPad { get => _mlPad; set { Set(ref _mlPad, Clamp(value, 0.0, 100.0)); _p.MicroPad = _mlPad; Fire(); } }
    public double MicroColourScale { get => _mlScale; set { Set(ref _mlScale, Clamp(value, 0.01, 100.0)); _p.MicroColourScale = _mlScale; Fire(); } }
    // #2007 — light-curve inset.
    private bool _mlCurve;
    private double _mlTx, _mlTy, _mlTa;
    public bool MicroLightCurve { get => _mlCurve; set { Set(ref _mlCurve, value); _p.MicroLightCurve = value; Fire(); } }
    public double MicroTrackX { get => _mlTx; set { Set(ref _mlTx, Clamp(value, -1e6, 1e6)); _p.MicroTrackX = _mlTx; Fire(); } }
    public double MicroTrackY { get => _mlTy; set { Set(ref _mlTy, Clamp(value, -1e6, 1e6)); _p.MicroTrackY = _mlTy; Fire(); } }

    // ── #2021 — Cosmic Web ───────────────────────────────────────────────────
    private CosmicWebGenerator _cwGen;
    private CosmicWebPlacement _cwPlace;
    private CosmicWebLevelMode _cwLevelMode;
    private int _cwSeed, _cwClumps, _cwEta, _cwLevels, _cwCap;
    private double _cwBox, _cwLambda, _cwFirst, _cwTop, _cwSize, _cwFade, _cwDist, _cwTheta, _cwPhi;
    private CosmicWebColour _cwColour;
    private double _cwGamma;
    public CosmicWebColour CosmicWebColour { get => _cwColour; set { Set(ref _cwColour, value); _p.CosmicWebColour = value; this.RaisePropertyChanged(nameof(CosmicWebIsDepthColour)); Fire(); } }
    public System.Array CosmicWebColours => s_CosmicWebColours;
    private static readonly System.Array s_CosmicWebColours = System.Enum.GetValues(typeof(CosmicWebColour));
    public bool CosmicWebIsDepthColour => _cwColour == CosmicWebColour.Depth;
    public double CosmicWebGamma { get => _cwGamma; set { Set(ref _cwGamma, Clamp(value, 0.1, 10.0)); _p.CosmicWebGamma = _cwGamma; Fire(); } }
    public CosmicWebGenerator CosmicWebGenerator
    {
        get => _cwGen;
        set { Set(ref _cwGen, value); _p.CosmicWebGenerator = value; this.RaisePropertyChanged(nameof(CosmicWebIsSoneiraPeebles)); this.RaisePropertyChanged(nameof(CosmicWebIsZeldovich)); this.RaisePropertyChanged(nameof(CosmicWebIsVoronoi)); this.RaisePropertyChanged(nameof(CosmicWebModelDimension)); Fire(); }
    }
    public bool CosmicWebIsSoneiraPeebles => _cwGen == CosmicWebGenerator.SoneiraPeebles;
    public bool CosmicWebIsZeldovich => _cwGen == CosmicWebGenerator.Zeldovich;
    public bool CosmicWebIsVoronoi => _cwGen == CosmicWebGenerator.Voronoi;
    // #2025 — Voronoi model.
    private int _cwVorNuclei, _cwVorPoints;
    private double _cwVorField, _cwVorWalls, _cwVorFil, _cwVorClus, _cwVorThick;
    public int CosmicWebVoronoiNuclei { get => _cwVorNuclei; set { Set(ref _cwVorNuclei, (int)Clamp(value, 2, 4096)); _p.CosmicWebVoronoiNuclei = _cwVorNuclei; Fire(); } }
    public int CosmicWebVoronoiPoints { get => _cwVorPoints; set { Set(ref _cwVorPoints, (int)Clamp(value, 1, 8_000_000)); _p.CosmicWebVoronoiPoints = _cwVorPoints; Fire(); } }
    public double CosmicWebVoronoiField { get => _cwVorField; set { Set(ref _cwVorField, Clamp(value, 0.0, 1.0)); _p.CosmicWebVoronoiField = _cwVorField; Fire(); } }
    public double CosmicWebVoronoiWalls { get => _cwVorWalls; set { Set(ref _cwVorWalls, Clamp(value, 0.0, 1.0)); _p.CosmicWebVoronoiWalls = _cwVorWalls; Fire(); } }
    public double CosmicWebVoronoiFilaments { get => _cwVorFil; set { Set(ref _cwVorFil, Clamp(value, 0.0, 1.0)); _p.CosmicWebVoronoiFilaments = _cwVorFil; Fire(); } }
    public double CosmicWebVoronoiClusters { get => _cwVorClus; set { Set(ref _cwVorClus, Clamp(value, 0.0, 1.0)); _p.CosmicWebVoronoiClusters = _cwVorClus; Fire(); } }
    public double CosmicWebVoronoiThickness { get => _cwVorThick; set { Set(ref _cwVorThick, Clamp(value, 0.0, 10000.0)); _p.CosmicWebVoronoiThickness = _cwVorThick; Fire(); } }
    private int _cwGrid;
    private double _cwIndex, _cwSmooth, _cwGrowth;
    public int CosmicWebGrid { get => _cwGrid; set { Set(ref _cwGrid, (int)Clamp(value, 16, 256)); _p.CosmicWebGrid = _cwGrid; Fire(); } }
    public System.Collections.Generic.IReadOnlyList<int> CosmicWebGrids { get; } = new[] { 16, 32, 64, 128, 256 };
    public double CosmicWebSpectralIndex { get => _cwIndex; set { Set(ref _cwIndex, Clamp(value, -3.0, 4.0)); _p.CosmicWebSpectralIndex = _cwIndex; Fire(); } }
    public double CosmicWebSmoothing { get => _cwSmooth; set { Set(ref _cwSmooth, Clamp(value, 0.0, 32.0)); _p.CosmicWebSmoothing = _cwSmooth; Fire(); } }
    public double CosmicWebGrowth { get => _cwGrowth; set { Set(ref _cwGrowth, Clamp(value, 0.0, 100.0)); _p.CosmicWebGrowth = _cwGrowth; Fire(); } }
    // #2023 — D(r) measurement.
    private bool _cwMeasure, _cwDOverlay;
    private int _cwSample;
    public bool CosmicWebMeasure { get => _cwMeasure; set { Set(ref _cwMeasure, value); _p.CosmicWebMeasure = value; Fire(); } }
    public int CosmicWebMeasureSample { get => _cwSample; set { Set(ref _cwSample, (int)Clamp(value, 1000, 100000)); _p.CosmicWebMeasureSample = _cwSample; Fire(); } }
    public bool CosmicWebDimensionOverlay { get => _cwDOverlay; set { Set(ref _cwDOverlay, value); _p.CosmicWebDimensionOverlay = value; Fire(); } }
    // #2024 — volume render.
    private CosmicWebRender _cwRender;
    private int _cwVGrid, _cwVSteps;
    private double _cwVSmooth, _cwVOpacity, _cwVBright;
    public double CosmicWebVolumeBrightness { get => _cwVBright; set { Set(ref _cwVBright, Clamp(value, 0.0, 1000.0)); _p.CosmicWebVolumeBrightness = _cwVBright; Fire(); } }
    public CosmicWebRender CosmicWebRender
    {
        get => _cwRender;
        set { Set(ref _cwRender, value); _p.CosmicWebRender = value; this.RaisePropertyChanged(nameof(CosmicWebIsVolume)); this.RaisePropertyChanged(nameof(CosmicWebIsSplat)); Fire(); }
    }
    public System.Array CosmicWebRenders => s_CosmicWebRenders;
    private static readonly System.Array s_CosmicWebRenders = System.Enum.GetValues(typeof(CosmicWebRender));
    public bool CosmicWebIsVolume => _cwRender == CosmicWebRender.Volume;
    public bool CosmicWebIsSplat => _cwRender == CosmicWebRender.Splat;
    public int CosmicWebVolumeGrid { get => _cwVGrid; set { Set(ref _cwVGrid, (int)Clamp(value, 32, 256)); _p.CosmicWebVolumeGrid = _cwVGrid; Fire(); } }
    public System.Collections.Generic.IReadOnlyList<int> CosmicWebVolumeGrids { get; } = new[] { 32, 64, 128, 256 };
    public double CosmicWebVolumeSmoothing { get => _cwVSmooth; set { Set(ref _cwVSmooth, Clamp(value, 0.0, 8.0)); _p.CosmicWebVolumeSmoothing = _cwVSmooth; Fire(); } }
    public double CosmicWebVolumeOpacity { get => _cwVOpacity; set { Set(ref _cwVOpacity, Clamp(value, 0.0, 1000.0)); _p.CosmicWebVolumeOpacity = _cwVOpacity; Fire(); } }
    public int CosmicWebVolumeSteps { get => _cwVSteps; set { Set(ref _cwVSteps, (int)Clamp(value, 8, 4096)); _p.CosmicWebVolumeSteps = _cwVSteps; Fire(); } }
    public System.Array CosmicWebGenerators => s_CosmicWebGenerators;
    private static readonly System.Array s_CosmicWebGenerators = System.Enum.GetValues(typeof(CosmicWebGenerator));
    public CosmicWebPlacement CosmicWebPlacement
    {
        get => _cwPlace;
        set { Set(ref _cwPlace, value); _p.CosmicWebPlacement = value; this.RaisePropertyChanged(nameof(CosmicWebIsSphere)); this.RaisePropertyChanged(nameof(CosmicWebModelDimension)); Fire(); }
    }
    public System.Array CosmicWebPlacements => s_CosmicWebPlacements;
    private static readonly System.Array s_CosmicWebPlacements = System.Enum.GetValues(typeof(CosmicWebPlacement));
    public bool CosmicWebIsSphere => _cwPlace == CosmicWebPlacement.UniformSphere;
    public CosmicWebLevelMode CosmicWebLevelMode
    {
        get => _cwLevelMode;
        set { Set(ref _cwLevelMode, value); _p.CosmicWebLevelMode = value; this.RaisePropertyChanged(nameof(CosmicWebIsFixedLevels)); Fire(); }
    }
    public System.Array CosmicWebLevelModes => s_CosmicWebLevelModes;
    private static readonly System.Array s_CosmicWebLevelModes = System.Enum.GetValues(typeof(CosmicWebLevelMode));
    public bool CosmicWebIsFixedLevels => _cwLevelMode == CosmicWebLevelMode.Fixed;
    public int CosmicWebSeed { get => _cwSeed; set { Set(ref _cwSeed, value); _p.CosmicWebSeed = _cwSeed; Fire(); } }
    public double CosmicWebBoxSize { get => _cwBox; set { Set(ref _cwBox, Clamp(value, 1.0, 100000.0)); _p.CosmicWebBoxSize = _cwBox; Fire(); } }
    public int CosmicWebClumps { get => _cwClumps; set { Set(ref _cwClumps, (int)Clamp(value, 1, 10_000_000)); _p.CosmicWebClumps = _cwClumps; Fire(); } }
    public int CosmicWebEta { get => _cwEta; set { Set(ref _cwEta, (int)Clamp(value, 2, 64)); _p.CosmicWebEta = _cwEta; this.RaisePropertyChanged(nameof(CosmicWebModelDimension)); Fire(); } }
    public double CosmicWebLambda { get => _cwLambda; set { Set(ref _cwLambda, Clamp(value, 1.01, 100.0)); _p.CosmicWebLambda = _cwLambda; this.RaisePropertyChanged(nameof(CosmicWebModelDimension)); Fire(); } }
    public double CosmicWebFirstRatio { get => _cwFirst; set { Set(ref _cwFirst, Clamp(value, 0.5, 100.0)); _p.CosmicWebFirstRatio = _cwFirst; Fire(); } }
    public double CosmicWebTopSize { get => _cwTop; set { Set(ref _cwTop, Clamp(value, 0.001, 100000.0)); _p.CosmicWebTopSize = _cwTop; Fire(); } }
    public int CosmicWebLevels { get => _cwLevels; set { Set(ref _cwLevels, (int)Clamp(value, 1, 24)); _p.CosmicWebLevels = _cwLevels; Fire(); } }
    public int CosmicWebPointCap { get => _cwCap; set { Set(ref _cwCap, (int)Clamp(value, 1, 16_000_000)); _p.CosmicWebPointCap = _cwCap; Fire(); } }
    public double CosmicWebPointSize { get => _cwSize; set { Set(ref _cwSize, Clamp(value, 0.0, 8.0)); _p.CosmicWebPointSize = _cwSize; Fire(); } }
    public double CosmicWebDepthFade { get => _cwFade; set { Set(ref _cwFade, Clamp(value, 0.0, 1.0)); _p.CosmicWebDepthFade = _cwFade; Fire(); } }
    public double CosmicWebCameraDistance { get => _cwDist; set { Set(ref _cwDist, Clamp(value, 0.3, 50.0)); _p.CosmicWebCameraDistance = _cwDist; Fire(); } }
    public double CosmicWebCameraTheta { get => _cwTheta; set { Set(ref _cwTheta, Clamp(value, -System.Math.PI, System.Math.PI)); _p.CosmicWebCameraTheta = _cwTheta; Fire(); } }
    public double CosmicWebCameraPhi { get => _cwPhi; set { Set(ref _cwPhi, Clamp(value, 0.01, System.Math.PI - 0.01)); _p.CosmicWebCameraPhi = _cwPhi; Fire(); } }
    /// <summary>The model's analytic dimension, D = log eta / log lambda (Soneira &amp; Peebles 1978, Eq. 4).</summary>
    public string CosmicWebModelDimension
    {
        get
        {
            if (_cwGen == CosmicWebGenerator.Zeldovich)
                return "Zel'dovich: N^3 particles on a grid, moved along straight lines by the linear field. D is the rms linear density contrast; sheets and filaments form once D passes about 1.";
            int eta = _cwPlace == CosmicWebPlacement.Dumbbell ? 2 : System.Math.Max(2, _cwEta);
            double d = System.Math.Log(eta) / System.Math.Log(System.Math.Max(1.01, _cwLambda));
            return $"Model D = log {eta} / log {_cwLambda:0.###} = {d:0.###} (between the smallest and largest clump sizes)";
        }
    }
    public double MicroTrackAngle { get => _mlTa; set { Set(ref _mlTa, Clamp(value, -360.0, 360.0)); _p.MicroTrackAngle = _mlTa; Fire(); } }

    // ── #1997 — User Hamiltonian ─────────────────────────────────────────────
    private string _uhSource = "", _uhA = "", _uhB = "", _uhFixed = "", _uhSolve = "", _uhExitIf = "";
    private int _uhN, _uhSign, _uhSectors, _uhProject;
    private double _uhE, _uhRadius, _uhOffset, _uhMaxTime, _uhTol, _uhMaxStep;
    private void UhText(ref string field, string? value, Action<string> store)
    {
        Set(ref field, value ?? "");
        store(field);
        this.RaisePropertyChanged(nameof(UserHamError));
        Fire();
    }
    public string UserHamSource { get => _uhSource; set => UhText(ref _uhSource, value, v => _p.UserHamSource = v); }
    public string UserHamAxisA { get => _uhA; set => UhText(ref _uhA, value, v => _p.UserHamAxisA = v); }
    public string UserHamAxisB { get => _uhB; set => UhText(ref _uhB, value, v => _p.UserHamAxisB = v); }
    public string UserHamFixed { get => _uhFixed; set => UhText(ref _uhFixed, value, v => _p.UserHamFixed = v); }
    public string UserHamSolveFor { get => _uhSolve; set => UhText(ref _uhSolve, value, v => _p.UserHamSolveFor = v); }
    public string UserHamExitIf { get => _uhExitIf; set => UhText(ref _uhExitIf, value, v => _p.UserHamExitIf = v); }
    public int UserHamDimension
    {
        get => _uhN;
        set { Set(ref _uhN, Math.Clamp(value, 1, 4)); _p.UserHamDimension = _uhN; this.RaisePropertyChanged(nameof(UserHamError)); this.RaisePropertyChanged(nameof(UserHamVariables)); SyncAngleNames(); Fire(); }
    }
    /// <summary>The variable names for this N (shown under the formula).</summary>
    public string UserHamVariables
    {
        get
        {
            var q = new[] { "x", "y", "z", "w" }.Take(Math.Clamp(_uhN, 1, 4));
            var p = new[] { "px", "py", "pz", "pw" }.Take(Math.Clamp(_uhN, 1, 4));
            return "Variables: " + string.Join(", ", q.Concat(p));
        }
    }
    /// <summary>The first problem with H or the launch / exit texts (yellow in the panel), or empty.
    /// The calculator checks the same rules (UserHamiltonianModel); this is the panel's early warning.</summary>
    public string UserHamError
    {
        get
        {
            int n = Math.Clamp(_uhN, 1, 4);
            var vars = new[] { "x", "y", "z", "w" }.Take(n).Concat(new[] { "px", "py", "pz", "pw" }.Take(n)).ToArray();
            if (!FracturingFog.Models.RealExpression.TryParse(_uhSource, vars, out _, out var e)) return "H: " + e;
            if (!vars.Contains(_uhA.Trim())) return $"Axis A: '{_uhA}' is not one of {string.Join(", ", vars)}";
            if (!vars.Contains(_uhB.Trim())) return $"Axis B: '{_uhB}' is not one of {string.Join(", ", vars)}";
            if (_uhSolve.Trim().Length > 0 && !vars.Contains(_uhSolve.Trim())) return $"Solve for: '{_uhSolve}' is not one of {string.Join(", ", vars)}";
            if (!string.IsNullOrWhiteSpace(_uhExitIf)
                && !FracturingFog.Models.RealExpression.TryParse(_uhExitIf, vars.Append("t").ToArray(), out _, out e)) return "Exit if: " + e;
            return "";
        }
    }
    public int UserHamSolveSign { get => _uhSign; set { Set(ref _uhSign, value < 0 ? -1 : 1); _p.UserHamSolveSign = _uhSign; Fire(); } }
    public double UserHamEnergy { get => _uhE; set { Set(ref _uhE, Clamp(value, -1e6, 1e6)); _p.UserHamEnergy = _uhE; Fire(); } }
    public double UserHamExitRadius { get => _uhRadius; set { Set(ref _uhRadius, Clamp(value, 0.001, 1e6)); _p.UserHamExitRadius = _uhRadius; Fire(); } }
    public int UserHamSectors { get => _uhSectors; set { Set(ref _uhSectors, Math.Clamp(value, 1, 16)); _p.UserHamSectors = _uhSectors; Fire(); } }
    public double UserHamSectorOffset { get => _uhOffset; set { Set(ref _uhOffset, Clamp(value, -360.0, 360.0)); _p.UserHamSectorOffset = _uhOffset; Fire(); } }
    public double UserHamMaxTime { get => _uhMaxTime; set { Set(ref _uhMaxTime, Clamp(value, 1.0, 100000.0)); _p.UserHamMaxTime = _uhMaxTime; Fire(); } }
    public double UserHamTolerance { get => _uhTol; set { Set(ref _uhTol, Clamp(value, 1e-13, 1e-3)); _p.UserHamTolerance = _uhTol; Fire(); } }
    public double UserHamMaxStep { get => _uhMaxStep; set { Set(ref _uhMaxStep, Clamp(value, 1e-4, 10.0)); _p.UserHamMaxStep = _uhMaxStep; Fire(); } }
    public int UserHamProjectEvery { get => _uhProject; set { Set(ref _uhProject, Math.Clamp(value, 0, 100000)); _p.UserHamProjectEvery = _uhProject; Fire(); } }

    // ── #1994 — User Potential ───────────────────────────────────────────────
    private string _upSource = "", _upExitIf = "";
    private double _upE, _upAngle, _upRadius, _upOffset, _upMaxTime, _upTol, _upMaxStep;
    private UserPotentialView _upView;
    private HenonHeilesLaunch _upLaunch;
    private int _upSectors;
    private bool _upRotating;
    public string UserPotentialSource
    {
        get => _upSource;
        set { Set(ref _upSource, value ?? ""); _p.UserPotentialSource = _upSource; this.RaisePropertyChanged(nameof(UserPotentialError)); Fire(); }
    }
    public string UserPotentialExitIf
    {
        get => _upExitIf;
        set { Set(ref _upExitIf, value ?? ""); _p.UserPotentialExitIf = _upExitIf; this.RaisePropertyChanged(nameof(UserPotentialError)); Fire(); }
    }
    /// <summary>The parse error of V or the exit rule (yellow in the panel), or empty.</summary>
    public string UserPotentialError
    {
        get
        {
            if (!FracturingFog.Models.RealExpression.TryParse(_upSource, new[] { "x", "y" }, out _, out var e)) return "V: " + e;
            if (!string.IsNullOrWhiteSpace(_upExitIf)
                && !FracturingFog.Models.RealExpression.TryParse(_upExitIf, new[] { "x", "y", "vx", "vy", "t" }, out _, out e)) return "Exit if: " + e;
            return "";
        }
    }
    public double UserPotentialEnergy { get => _upE; set { Set(ref _upE, Clamp(value, -1e6, 1e6)); _p.UserPotentialEnergy = _upE; Fire(); } }
    public UserPotentialView UserPotentialView { get => _upView; set { Set(ref _upView, value); _p.UserPotentialView = value; this.RaisePropertyChanged(nameof(UserPotentialIsPlane)); Fire(); } }
    public System.Array UserPotentialViews => s_UserPotentialViews;
    private static readonly System.Array s_UserPotentialViews = System.Enum.GetValues(typeof(UserPotentialView));
    public bool UserPotentialIsPlane => _upView == UserPotentialView.Plane;
    public HenonHeilesLaunch UserPotentialLaunch { get => _upLaunch; set { Set(ref _upLaunch, value); _p.UserPotentialLaunch = value; Fire(); } }
    public double UserPotentialLaunchAngle { get => _upAngle; set { Set(ref _upAngle, Clamp(value, -360.0, 360.0)); _p.UserPotentialLaunchAngle = _upAngle; Fire(); } }
    public double UserPotentialExitRadius { get => _upRadius; set { Set(ref _upRadius, Clamp(value, 0.001, 1e6)); _p.UserPotentialExitRadius = _upRadius; Fire(); } }
    public int UserPotentialSectors { get => _upSectors; set { Set(ref _upSectors, Math.Clamp(value, 1, 16)); _p.UserPotentialSectors = _upSectors; Fire(); } }
    public double UserPotentialSectorOffset { get => _upOffset; set { Set(ref _upOffset, Clamp(value, -360.0, 360.0)); _p.UserPotentialSectorOffset = _upOffset; Fire(); } }
    public bool UserPotentialRotating { get => _upRotating; set { Set(ref _upRotating, value); _p.UserPotentialRotating = value; Fire(); } }
    public double UserPotentialMaxTime { get => _upMaxTime; set { Set(ref _upMaxTime, Clamp(value, 1.0, 100000.0)); _p.UserPotentialMaxTime = _upMaxTime; Fire(); } }
    public double UserPotentialTolerance { get => _upTol; set { Set(ref _upTol, Clamp(value, 1e-13, 1e-3)); _p.UserPotentialTolerance = _upTol; Fire(); } }
    public double UserPotentialMaxStep { get => _upMaxStep; set { Set(ref _upMaxStep, Clamp(value, 1e-4, 10.0)); _p.UserPotentialMaxStep = _upMaxStep; Fire(); } }

    // ── #1947 — black hole + ring ────────────────────────────────────────────
    private BlackHoleRingView _brView;
    private BlackHoleRingColour _brColour;
    private double _brMass, _brRadius, _brE, _brL, _brVs, _brOrbitTime, _brFateTime, _brTol;
    private int _brOrbits;
    public BlackHoleRingView BhRingView { get => _brView; set { Set(ref _brView, value); _p.BhRingView = value; this.RaisePropertyChanged(nameof(BhRingIsSection)); this.RaisePropertyChanged(nameof(BhRingIsFates)); RaisePhysicsColouring(); Fire(); } }
    public System.Array BhRingViews => s_BhRingViews;
    private static readonly System.Array s_BhRingViews = System.Enum.GetValues(typeof(BlackHoleRingView));
    public bool BhRingIsSection => _brView == BlackHoleRingView.Section;
    public bool BhRingIsFates => _brView == BlackHoleRingView.Fates;
    public BlackHoleRingColour BhRingColour { get => _brColour; set { Set(ref _brColour, value); _p.BhRingColour = value; Fire(); } }
    public System.Array BhRingColours => s_BhRingColours;
    private static readonly System.Array s_BhRingColours = System.Enum.GetValues(typeof(BlackHoleRingColour));
    public double BhRingMass { get => _brMass; set { Set(ref _brMass, Clamp(value, 0.0, 10.0)); _p.BhRingMass = _brMass; Fire(); } }
    public double BhRingRadius { get => _brRadius; set { Set(ref _brRadius, Clamp(value, 3.0, 1000.0)); _p.BhRingRadius = _brRadius; Fire(); } }
    public double BhRingEnergy { get => _brE; set { Set(ref _brE, Clamp(value, 0.0, 10.0)); _p.BhRingEnergy = _brE; Fire(); } }
    public double BhRingAngularMomentum { get => _brL; set { Set(ref _brL, Clamp(value, -100.0, 100.0)); _p.BhRingAngularMomentum = _brL; Fire(); } }
    public double BhRingVelocityScale { get => _brVs; set { Set(ref _brVs, Clamp(value, 1.0, 10000.0)); _p.BhRingVelocityScale = _brVs; Fire(); } }
    public int BhRingOrbits { get => _brOrbits; set { Set(ref _brOrbits, (int)Clamp(value, 1, 10000)); _p.BhRingOrbits = _brOrbits; Fire(); } }
    public double BhRingOrbitTime { get => _brOrbitTime; set { Set(ref _brOrbitTime, Clamp(value, 100.0, 1e8)); _p.BhRingOrbitTime = _brOrbitTime; Fire(); } }
    public double BhRingFateTime { get => _brFateTime; set { Set(ref _brFateTime, Clamp(value, 10.0, 1e7)); _p.BhRingFateTime = _brFateTime; Fire(); } }
    public double BhRingTolerance { get => _brTol; set { Set(ref _brTol, Clamp(value, 1e-13, 1e-4)); _p.BhRingTolerance = _brTol; Fire(); } }
    // #1507 — what sets the hue.
    private BilliardRayColorSource _raysColorSource;
    public BilliardRayColorSource BilliardRaysColorSource { get => _raysColorSource; set { Set(ref _raysColorSource, value); _p.BilliardRaysColorSource = value; Fire(); } }
    public System.Array BilliardRayColorSources => s_BilliardRayColorSources;   // cached (see BilliardGeometries)
    private static readonly System.Array s_BilliardRayColorSources = System.Enum.GetValues(typeof(BilliardRayColorSource));
    // #1508 — crossings.
    private BilliardRayMode _raysMode;
    public BilliardRayMode BilliardRaysMode { get => _raysMode; set { Set(ref _raysMode, value); _p.BilliardRaysMode = value; this.RaisePropertyChanged(nameof(RaysShowsCrossings)); this.RaisePropertyChanged(nameof(RaysShowsDivergence)); this.RaisePropertyChanged(nameof(RaysShowsEscaped)); this.RaisePropertyChanged(nameof(RaysShowsEscapeDistance)); Fire(); } }
    public System.Array BilliardRayModes => s_BilliardRayModes;   // cached (see BilliardGeometries)
    private static readonly System.Array s_BilliardRayModes = System.Enum.GetValues(typeof(BilliardRayMode));
    /// <summary>The crossing controls apply (Crossings / Both).</summary>
    public bool RaysShowsCrossings => _raysMode is BilliardRayMode.Crossings or BilliardRayMode.Both or BilliardRayMode.Escaped;
    /// <summary>#1510 — the escaped-ray colour applies.</summary>
    public bool RaysShowsEscaped => _raysMode == BilliardRayMode.Escaped;
    private BilliardEscapedColour _raysEscColour;
    public BilliardEscapedColour BilliardRaysEscapedColour { get => _raysEscColour; set { Set(ref _raysEscColour, value); _p.BilliardRaysEscapedColour = value; Fire(); } }
    // #1522 — which crossings count for the class.
    private BilliardEscapeRule _raysEscRule;
    public BilliardEscapeRule BilliardRaysEscapeRule { get => _raysEscRule; set { Set(ref _raysEscRule, value); _p.BilliardRaysEscapeRule = value; this.RaisePropertyChanged(nameof(RaysShowsEscapeDistance)); Fire(); } }
    public System.Array BilliardEscapeRules => s_BilliardEscapeRules;
    private static readonly System.Array s_BilliardEscapeRules = System.Enum.GetValues(typeof(BilliardEscapeRule));
    private double _raysEscDist;
    public double BilliardRaysEscapeDistance { get => _raysEscDist; set { Set(ref _raysEscDist, Clamp(value, 0.0, 10.0)); _p.BilliardRaysEscapeDistance = _raysEscDist; Fire(); } }
    public bool RaysShowsEscapeDistance => RaysShowsEscaped && _raysEscRule == BilliardEscapeRule.AwayFromMirrors;
    // #1532 — the disks in the relief height field.
    private bool _raysDiskRelief;
    public bool BilliardRaysDiskRelief { get => _raysDiskRelief; set { Set(ref _raysDiskRelief, value); _p.BilliardRaysDiskRelief = value; Fire(); } }
    private double _raysDiskHeight;
    public double BilliardRaysDiskHeight { get => _raysDiskHeight; set { Set(ref _raysDiskHeight, Clamp(value, 0.0, 20.0)); _p.BilliardRaysDiskHeight = _raysDiskHeight; Fire(); } }
    private BilliardDiskProfile _raysDiskProfile;
    public BilliardDiskProfile BilliardRaysDiskProfile { get => _raysDiskProfile; set { Set(ref _raysDiskProfile, value); _p.BilliardRaysDiskProfile = value; Fire(); } }
    public System.Array BilliardDiskProfiles => s_BilliardDiskProfiles;
    private static readonly System.Array s_BilliardDiskProfiles = System.Enum.GetValues(typeof(BilliardDiskProfile));
    // #1511 — fraction of the sweep emitted.
    private double _raysProgress;
    public double BilliardRaysProgress { get => _raysProgress; set { Set(ref _raysProgress, Clamp(value, 0.0, 1.0)); _p.BilliardRaysProgress = _raysProgress; Fire(); } }
    public System.Array BilliardEscapedColours => s_BilliardEscapedColours;
    private static readonly System.Array s_BilliardEscapedColours = System.Enum.GetValues(typeof(BilliardEscapedColour));
    /// <summary>#1509 — the divergence control applies.</summary>
    public bool RaysShowsDivergence => _raysMode is BilliardRayMode.Divergence or BilliardRayMode.DivergenceOverPaths;
    private BilliardDivergenceValue _raysDivValue;
    public BilliardDivergenceValue BilliardRaysDivergenceValue { get => _raysDivValue; set { Set(ref _raysDivValue, value); _p.BilliardRaysDivergenceValue = value; Fire(); } }
    public System.Array BilliardDivergenceValues => s_BilliardDivergenceValues;
    private static readonly System.Array s_BilliardDivergenceValues = System.Enum.GetValues(typeof(BilliardDivergenceValue));
    private int _raysCrossWindow;
    public int BilliardRaysCrossingWindow { get => _raysCrossWindow; set { Set(ref _raysCrossWindow, (int)Clamp(value, 0, 50_000)); _p.BilliardRaysCrossingWindow = _raysCrossWindow; Fire(); } }
    private BilliardCrossingValue _raysCrossValue;
    public BilliardCrossingValue BilliardRaysCrossingValue { get => _raysCrossValue; set { Set(ref _raysCrossValue, value); _p.BilliardRaysCrossingValue = value; Fire(); } }
    public System.Array BilliardCrossingValues => s_BilliardCrossingValues;
    private static readonly System.Array s_BilliardCrossingValues = System.Enum.GetValues(typeof(BilliardCrossingValue));
    private bool _raysSelfCross;
    public bool BilliardRaysSelfCrossings { get => _raysSelfCross; set { Set(ref _raysSelfCross, value); _p.BilliardRaysSelfCrossings = value; Fire(); } }

    // ── Precision Field (#628) ──
    private PrecisionTier _precLowTier;
    /// <summary>Lower arithmetic tier of the precision-diff pair.</summary>
    public PrecisionTier PrecisionLowTier { get => _precLowTier; set { Set(ref _precLowTier, value); _p.PrecisionLowTier = value; Fire(); } }
    private PrecisionTier _precHighTier;
    /// <summary>Upper (reference) arithmetic tier of the precision-diff pair.</summary>
    public PrecisionTier PrecisionHighTier { get => _precHighTier; set { Set(ref _precHighTier, value); _p.PrecisionHighTier = value; Fire(); } }
    public System.Array PrecisionTiers => s_PrecisionTiers;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_PrecisionTiers = System.Enum.GetValues(typeof(PrecisionTier));
    private PrecisionDiffMetric _precMetric;
    /// <summary>How the two tiers' outcomes are combined into one divergence scalar.</summary>
    public PrecisionDiffMetric PrecisionDiffMetric { get => _precMetric; set { Set(ref _precMetric, value); _p.PrecisionDiffMetric = value; Fire(); } }
    public System.Array PrecisionDiffMetrics => s_PrecisionDiffMetrics;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_PrecisionDiffMetrics = System.Enum.GetValues(typeof(PrecisionDiffMetric));

    // ── DLA ──
    private int _dlaParticles;
    public int DlaParticles { get => _dlaParticles; set { Set(ref _dlaParticles, (int)Clamp(value, 100, 500_000)); _p.DlaParticles = _dlaParticles; Fire(); } }
    private int _dlaSeed;
    public int DlaSeed { get => _dlaSeed; set { Set(ref _dlaSeed, value); _p.DlaSeed = _dlaSeed; Fire(); } }

    // ── Bicomplex Mandelbrot ──
    private double _bcSliceW;
    public double BicomplexSliceW { get => _bcSliceW; set { Set(ref _bcSliceW, Clamp(value, -2, 2)); _p.BicomplexSliceW = _bcSliceW; Fire(); } }
    private BicomplexSliceAxis _bcSliceAxis;
    public BicomplexSliceAxis BicomplexSliceAxis { get => _bcSliceAxis; set { Set(ref _bcSliceAxis, value); _p.BicomplexSliceAxis = value; Fire(); } }
    public System.Array BicomplexSliceAxes => s_BicomplexSliceAxes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_BicomplexSliceAxes = System.Enum.GetValues(typeof(BicomplexSliceAxis));
    private int _bcIterations;
    public int BicomplexIterations { get => _bcIterations; set { Set(ref _bcIterations, (int)Clamp(value, 2, 32)); _p.BicomplexIterations = _bcIterations; Fire(); } }
    private double _bcCameraTheta;
    public double BicomplexCameraTheta { get => _bcCameraTheta; set { Set(ref _bcCameraTheta, Clamp(value, -10, 10)); _p.BicomplexCameraTheta = _bcCameraTheta; Fire(); } }
    private double _bcCameraPhi;
    public double BicomplexCameraPhi { get => _bcCameraPhi; set { Set(ref _bcCameraPhi, Clamp(value, 0.01, 3.13)); _p.BicomplexCameraPhi = _bcCameraPhi; Fire(); } }
    private double _bcCameraDistance;
    public double BicomplexCameraDistance { get => _bcCameraDistance; set { Set(ref _bcCameraDistance, Clamp(value, 0.1, 500)); _p.BicomplexCameraDistance = _bcCameraDistance; Fire(); } }

    // ── Coquaternion (split-quaternion) Mandelbrot ──
    private double _cqSliceW;
    public double CoquaternionSliceW { get => _cqSliceW; set { Set(ref _cqSliceW, Clamp(value, -2, 2)); _p.CoquaternionSliceW = _cqSliceW; Fire(); } }
    private int _cqIterations;
    public int CoquaternionIterations { get => _cqIterations; set { Set(ref _cqIterations, (int)Clamp(value, 2, 32)); _p.CoquaternionIterations = _cqIterations; Fire(); } }
    private double _cqCameraTheta;
    public double CoquaternionCameraTheta { get => _cqCameraTheta; set { Set(ref _cqCameraTheta, Clamp(value, -10, 10)); _p.CoquaternionCameraTheta = _cqCameraTheta; Fire(); } }
    private double _cqCameraPhi;
    public double CoquaternionCameraPhi { get => _cqCameraPhi; set { Set(ref _cqCameraPhi, Clamp(value, 0.01, 3.13)); _p.CoquaternionCameraPhi = _cqCameraPhi; Fire(); } }
    private double _cqCameraDistance;
    public double CoquaternionCameraDistance { get => _cqCameraDistance; set { Set(ref _cqCameraDistance, Clamp(value, 0.1, 500)); _p.CoquaternionCameraDistance = _cqCameraDistance; Fire(); } }

    // ── Dual-orbit volume (#972) ──
    private double _dvSY;
    /// <summary>Im s of every layer (slices the 4D (z0, s) space).</summary>
    public double DualOrbitVolumeSY { get => _dvSY; set { Set(ref _dvSY, Clamp(value, -2, 2)); _p.DualOrbitVolumeSY = _dvSY; Fire(); } }
    private double _dvSXCenter;
    /// <summary>s.x at the vertical centre of the stack.</summary>
    public double DualOrbitVolumeSXCenter { get => _dvSXCenter; set { Set(ref _dvSXCenter, Clamp(value, -3, 2)); _p.DualOrbitVolumeSXCenter = _dvSXCenter; Fire(); } }
    private double _dvHalfHeight;
    /// <summary>Half-height of the rendered s.x slab.</summary>
    public double DualOrbitVolumeHalfHeight { get => _dvHalfHeight; set { Set(ref _dvHalfHeight, Clamp(value, 0.05, 4)); _p.DualOrbitVolumeHalfHeight = _dvHalfHeight; Fire(); } }
    private int _dvIterations;
    public int DualOrbitVolumeIterations { get => _dvIterations; set { Set(ref _dvIterations, (int)Clamp(value, 4, 256)); _p.DualOrbitVolumeIterations = _dvIterations; Fire(); } }
    private DualOrbitVolumeColor _dvColor;
    public DualOrbitVolumeColor DualOrbitVolumeColor { get => _dvColor; set { Set(ref _dvColor, value); _p.DualOrbitVolumeColor = value; Fire(); } }
    public System.Array DualOrbitVolumeColors => s_DualOrbitVolumeColors;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitVolumeColors = System.Enum.GetValues(typeof(DualOrbitVolumeColor));
    private double _dvCameraTheta;
    public double DualOrbitVolumeCameraTheta { get => _dvCameraTheta; set { Set(ref _dvCameraTheta, Clamp(value, -10, 10)); _p.DualOrbitVolumeCameraTheta = _dvCameraTheta; Fire(); } }
    private double _dvCameraPhi;
    public double DualOrbitVolumeCameraPhi { get => _dvCameraPhi; set { Set(ref _dvCameraPhi, Clamp(value, 0.01, 3.13)); _p.DualOrbitVolumeCameraPhi = _dvCameraPhi; Fire(); } }
    private double _dvCameraDistance;
    public double DualOrbitVolumeCameraDistance { get => _dvCameraDistance; set { Set(ref _dvCameraDistance, Clamp(value, 0.1, 500)); _p.DualOrbitVolumeCameraDistance = _dvCameraDistance; Fire(); } }

    // ── Kleinian ──
    // ── Dual-orbit escape-geometry (#864 / #866) ──
    private DualOrbitMap _dualMap;
    /// <summary>The shared map: ComplexPlane or Quaternion q²+S (#866).</summary>
    public DualOrbitMap DualOrbitMap
    {
        get => _dualMap;
        set { Set(ref _dualMap, value); _p.DualOrbitMap = value; this.RaisePropertyChanged(nameof(IsDualOrbitQuat)); Fire(); }
    }
    public System.Array DualOrbitMaps => s_DualOrbitMaps;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitMaps = System.Enum.GetValues(typeof(DualOrbitMap));
    /// <summary>Quaternion mode — gates the c-seed Z and s_z controls.</summary>
    public bool IsDualOrbitQuat => IsDualOrbitEscape && _dualMap == DualOrbitMap.Quaternion;
    private DualOrbitField _dualField;
    /// <summary>Which derived escape-space scalar the field renders.</summary>
    public DualOrbitField DualOrbitField
    {
        get => _dualField;
        set
        {
            Set(ref _dualField, value); _p.DualOrbitField = value;
            this.RaisePropertyChanged(nameof(IsDualOrbitLyapunovField));
            this.RaisePropertyChanged(nameof(IsDualOrbitDivergenceField));
            this.RaisePropertyChanged(nameof(IsDualOrbitCategoricalField));
            this.RaisePropertyChanged(nameof(IsDualOrbitTrapField));
            this.RaisePropertyChanged(nameof(IsDualOrbitSmoothableField));
            this.RaisePropertyChanged(nameof(IsDualOrbitFtleField));
            this.RaisePropertyChanged(nameof(IsDualOrbitAnisotropyField));
            this.RaisePropertyChanged(nameof(IsDualOrbitEnsembleField));
            this.RaisePropertyChanged(nameof(IsDualOrbitUncertaintyField));
            this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceField)); this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceIntensity)); this.RaisePropertyChanged(nameof(IsDualOrbitMultiPath));
            this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceDomain));   // #1598
            this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceDetections));   // #1599
            this.RaisePropertyChanged(nameof(IsDualOrbitCoMovingTrap));
            this.RaisePropertyChanged(nameof(IsDualOrbitStripeField));
            this.RaisePropertyChanged(nameof(IsDualOrbitDistanceField));
            this.RaisePropertyChanged(nameof(IsDualOrbitOutline));
            Fire();
        }
    }
    /// <summary>#1116 — show the SecantLyapunov span row.</summary>
    public bool IsDualOrbitLyapunovField => IsDualOrbitFieldMode && _dualField == DualOrbitField.SecantLyapunov;
    /// <summary>#1116 — show the DivergenceTime ratio row.</summary>
    public bool IsDualOrbitDivergenceField => IsDualOrbitFieldMode && _dualField == DualOrbitField.DivergenceTime;
    /// <summary>#1121 — show the categorical-colour row (PhaseLag / CyclePeriod).</summary>
    public bool IsDualOrbitCategoricalField => IsDualOrbitFieldMode
        && (_dualField == DualOrbitField.PhaseLag || _dualField == DualOrbitField.CyclePeriod
            || _dualField == DualOrbitField.BinaryXor);
    /// <summary>#1117 — trap-shape / scale rows (TrapZ / TrapC / TrapDelta).</summary>
    public bool IsDualOrbitTrapField => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.TrapZ or DualOrbitField.TrapC or DualOrbitField.TrapDelta;
    /// <summary>#1117 — stripe-density row (StripeZ / StripeC / StripeInterference).</summary>
    public bool IsDualOrbitStripeField => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.StripeZ or DualOrbitField.StripeC or DualOrbitField.StripeInterference;
    /// <summary>#1122 — bivariate rows.</summary>
    public bool IsDualOrbitPalette2DMode => IsDualOrbitEscape
        && _dualColorMode is DualOrbitColorMode.Bivariate2D or DualOrbitColorMode.JointEqualised;
    public bool IsDualOrbitBivariateScaled => IsDualOrbitEscape
        && _dualColorMode is DualOrbitColorMode.Bivariate2D or DualOrbitColorMode.PerceptualSplit;
    public bool IsDualOrbitPhaseMod => IsDualOrbitEscape && _dualColorMode == DualOrbitColorMode.PhaseModulated;
    public DualOrbitPalette2D DualOrbitPalette2D { get => _p.DualOrbitPalette2D; set { if (value == _p.DualOrbitPalette2D) return; _p.DualOrbitPalette2D = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualOrbitPalettes2D => s_DualOrbitPalettes2D;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitPalettes2D = System.Enum.GetValues(typeof(DualOrbitPalette2D));
    public double DualOrbitBivariateScale { get => _p.DualOrbitBivariateScale; set { var v = Clamp(value, 0.01, 10_000); if (v == _p.DualOrbitBivariateScale) return; _p.DualOrbitBivariateScale = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitPhaseK { get => _p.DualOrbitPhaseK; set { var v = Clamp(value, -100, 100); if (v == _p.DualOrbitPhaseK) return; _p.DualOrbitPhaseK = v; this.RaisePropertyChanged(); Fire(); } }

    /// <summary>#1118 — DE scale row (DistanceZ / DistanceC).</summary>
    public bool IsDualOrbitDistanceField => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.DistanceZ or DualOrbitField.DistanceC;
    /// <summary>#1118 — outline rows (DualOutline).</summary>
    public bool IsDualOrbitOutline => IsDualOrbitFieldMode && _dualField == DualOrbitField.DualOutline;
    public double DualOrbitDEScale { get => _p.DualOrbitDEScale; set { var v = Clamp(value, 0.01, 1000); if (v == _p.DualOrbitDEScale) return; _p.DualOrbitDEScale = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitOutlineWidth { get => _p.DualOrbitOutlineWidth; set { var v = Clamp(value, 0.1, 50); if (v == _p.DualOrbitOutlineWidth) return; _p.DualOrbitOutlineWidth = v; this.RaisePropertyChanged(); Fire(); } }
    public string DualOrbitOutlineColorZHex { get => Hex(_p.DualOrbitOutlineColorZ); set { if (TryParseHexColor(value, out uint u) && u != _p.DualOrbitOutlineColorZ) { _p.DualOrbitOutlineColorZ = u; this.RaisePropertyChanged(); Fire(); } } }
    public string DualOrbitOutlineColorCHex { get => Hex(_p.DualOrbitOutlineColorC); set { if (TryParseHexColor(value, out uint u) && u != _p.DualOrbitOutlineColorC) { _p.DualOrbitOutlineColorC = u; this.RaisePropertyChanged(); Fire(); } } }
    public OrbitTrapShapeDef DualOrbitTrapShape { get => _p.DualOrbitTrapShape; set { if (value == _p.DualOrbitTrapShape) return; _p.DualOrbitTrapShape = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualOrbitTrapShapes => s_DualOrbitTrapShapes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitTrapShapes = System.Enum.GetValues(typeof(OrbitTrapShapeDef));
    /// <summary>#1570 — Talbot carpet rows.</summary>
    public TalbotProfile TalbotProfile { get => _p.TalbotProfile; set { if (value == _p.TalbotProfile) return; _p.TalbotProfile = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsTalbotRonchi)); Fire(); } }
    public System.Array TalbotProfiles => s_TalbotProfiles;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_TalbotProfiles = System.Enum.GetValues(typeof(TalbotProfile));
    public bool IsTalbotRonchi => _p.TalbotProfile == TalbotProfile.Ronchi;
    public double TalbotDuty { get => _p.TalbotDuty; set { var v = Clamp(value, 0.001, 1); if (v == _p.TalbotDuty) return; _p.TalbotDuty = v; this.RaisePropertyChanged(); Fire(); } }
    public int TalbotModes { get => _p.TalbotModes; set { var v = Math.Clamp(value, 1, 4096); if (v == _p.TalbotModes) return; _p.TalbotModes = v; this.RaisePropertyChanged(); Fire(); } }
    public TalbotView TalbotView { get => _p.TalbotView; set { if (value == _p.TalbotView) return; _p.TalbotView = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsTalbotDomain)); this.RaisePropertyChanged(nameof(IsTalbotDetections)); this.RaisePropertyChanged(nameof(IsTalbotIntensity)); Fire(); } }
    public System.Array TalbotViews => s_TalbotViews;
    private static readonly System.Array s_TalbotViews = System.Enum.GetValues(typeof(TalbotView));
    public double TalbotDynamicRange { get => _p.TalbotDynamicRange; set { var v = Clamp(value, 0.25, 30); if (v == _p.TalbotDynamicRange) return; _p.TalbotDynamicRange = v; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1569 — slit cascade rows.</summary>
    public int SlitCascadeChildren { get => _p.SlitCascadeChildren; set { var v = Math.Clamp(value, 2, 16); if (v == _p.SlitCascadeChildren) return; _p.SlitCascadeChildren = v; this.RaisePropertyChanged(); Fire(); } }
    public double SlitCascadeRatio { get => _p.SlitCascadeRatio; set { var v = Clamp(value, 0.01, 0.5); if (v == _p.SlitCascadeRatio) return; _p.SlitCascadeRatio = v; this.RaisePropertyChanged(); Fire(); } }
    public int SlitCascadeDepth { get => _p.SlitCascadeDepth; set { var v = Math.Clamp(value, 1, 12); if (v == _p.SlitCascadeDepth) return; _p.SlitCascadeDepth = v; this.RaisePropertyChanged(); Fire(); } }
    public double SlitCascadeSeparation { get => _p.SlitCascadeSeparation; set { var v = Clamp(value, 0, 100); if (v == _p.SlitCascadeSeparation) return; _p.SlitCascadeSeparation = v; this.RaisePropertyChanged(); Fire(); } }
    public double SlitCascadeWidth { get => _p.SlitCascadeWidth; set { var v = Clamp(value, 0, 100); if (v == _p.SlitCascadeWidth) return; _p.SlitCascadeWidth = v; this.RaisePropertyChanged(); Fire(); } }
    public double SlitCascadeWavelength { get => _p.SlitCascadeWavelength; set { var v = Clamp(value, 0.001, 100); if (v == _p.SlitCascadeWavelength) return; _p.SlitCascadeWavelength = v; this.RaisePropertyChanged(); Fire(); } }
    public int SlitCascadeCharge { get => _p.SlitCascadeCharge; set { var v = Math.Clamp(value, -64, 64); if (v == _p.SlitCascadeCharge) return; _p.SlitCascadeCharge = v; this.RaisePropertyChanged(); Fire(); } }   // #1572
    public SlitCascadeChargePattern SlitCascadeChargePattern { get => _p.SlitCascadeChargePattern; set { if (value == _p.SlitCascadeChargePattern) return; _p.SlitCascadeChargePattern = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array SlitCascadeChargePatterns => s_SlitCascadeChargePatterns;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_SlitCascadeChargePatterns = System.Enum.GetValues(typeof(SlitCascadeChargePattern));
    /// <summary>#1600 — per-level which-path.</summary>
    public double SlitCascadeWhichPath { get => _p.SlitCascadeWhichPath; set { var v = Clamp(value, 0, 1); if (v == _p.SlitCascadeWhichPath) return; _p.SlitCascadeWhichPath = v; this.RaisePropertyChanged(); Fire(); } }
    public SlitCascadeWhichPathPattern SlitCascadeWhichPathPattern { get => _p.SlitCascadeWhichPathPattern; set { if (value == _p.SlitCascadeWhichPathPattern) return; _p.SlitCascadeWhichPathPattern = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsSlitCascadeWhichPathCut)); this.RaisePropertyChanged(nameof(IsSlitCascadeWhichPathChosen)); Fire(); } }
    public System.Array SlitCascadeWhichPathPatterns => s_SlitCascadeWhichPathPatterns;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_SlitCascadeWhichPathPatterns = System.Enum.GetValues(typeof(SlitCascadeWhichPathPattern));
    public bool IsSlitCascadeWhichPathCut => _p.SlitCascadeWhichPathPattern is SlitCascadeWhichPathPattern.DeepOnly or SlitCascadeWhichPathPattern.ShallowOnly;
    public bool IsSlitCascadeWhichPathChosen => _p.SlitCascadeWhichPathPattern == SlitCascadeWhichPathPattern.Chosen;
    public int SlitCascadeWhichPathLevel { get => _p.SlitCascadeWhichPathLevel; set { var v = Math.Clamp(value, 0, 12); if (v == _p.SlitCascadeWhichPathLevel) return; _p.SlitCascadeWhichPathLevel = v; this.RaisePropertyChanged(); Fire(); } }
    public int SlitCascadeWhichPathMask { get => _p.SlitCascadeWhichPathMask; set { var v = Math.Clamp(value, 0, 4095); if (v == _p.SlitCascadeWhichPathMask) return; _p.SlitCascadeWhichPathMask = v; this.RaisePropertyChanged(); Fire(); } }
    public double SlitCascadeQ { get => _p.SlitCascadeQ; set { var v = Clamp(value, -20, 20); if (v == _p.SlitCascadeQ) return; _p.SlitCascadeQ = v; this.RaisePropertyChanged(); Fire(); } }   // #1571
    public double SlitCascadeDynamicRange { get => _p.SlitCascadeDynamicRange; set { var v = Clamp(value, 0.5, 30); if (v == _p.SlitCascadeDynamicRange) return; _p.SlitCascadeDynamicRange = v; this.RaisePropertyChanged(); Fire(); } }
    public SlitCascadeLayout SlitCascadeLayout { get => _p.SlitCascadeLayout; set { if (value == _p.SlitCascadeLayout) return; _p.SlitCascadeLayout = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array SlitCascadeLayouts => s_SlitCascadeLayouts;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_SlitCascadeLayouts = System.Enum.GetValues(typeof(SlitCascadeLayout));
    public SlitCascadeView SlitCascadeView { get => _p.SlitCascadeView; set { if (value == _p.SlitCascadeView) return; _p.SlitCascadeView = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsSlitCascadeDomain)); this.RaisePropertyChanged(nameof(IsSlitCascadeDetections)); this.RaisePropertyChanged(nameof(IsSlitCascadeIntensity)); Fire(); } }
    /// <summary>#1598 — contour lines over the Domain views.</summary>
    public System.Array DomainContourModes => s_DomainContourModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DomainContourModes = System.Enum.GetValues(typeof(DomainContourMode));
    public bool IsSlitCascadeDomain => _p.SlitCascadeView == SlitCascadeView.Domain;
    public DomainContourMode SlitCascadeDomainContours { get => _p.SlitCascadeDomainContours; set { if (value == _p.SlitCascadeDomainContours) return; _p.SlitCascadeDomainContours = value; this.RaisePropertyChanged(); Fire(); } }
    public int SlitCascadeContourCount { get => _p.SlitCascadeContourCount; set { var v = Math.Clamp(value, 1, 64); if (v == _p.SlitCascadeContourCount) return; _p.SlitCascadeContourCount = v; this.RaisePropertyChanged(); Fire(); } }
    public bool IsTalbotDomain => _p.TalbotView == TalbotView.Domain;
    public DomainContourMode TalbotDomainContours { get => _p.TalbotDomainContours; set { if (value == _p.TalbotDomainContours) return; _p.TalbotDomainContours = value; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1601 — transverse-profile overlay.</summary>
    public bool TalbotSliceOverlay { get => _p.TalbotSliceOverlay; set { if (value == _p.TalbotSliceOverlay) return; _p.TalbotSliceOverlay = value; this.RaisePropertyChanged(); Fire(); } }
    public double TalbotSliceZeta { get => _p.TalbotSliceZeta; set { var v = Clamp(value, -1000, 1000); if (v == _p.TalbotSliceZeta) return; _p.TalbotSliceZeta = v; this.RaisePropertyChanged(); Fire(); } }
    public int TalbotContourCount { get => _p.TalbotContourCount; set { var v = Math.Clamp(value, 1, 64); if (v == _p.TalbotContourCount) return; _p.TalbotContourCount = v; this.RaisePropertyChanged(); Fire(); } }
    public bool IsDualOrbitInterferenceDomain => IsDualOrbitFieldMode && _dualField == DualOrbitField.PathInterferenceDomain;
    /// <summary>#1597 — white light on the Intensity views.</summary>
    public System.Array WhiteLightModes => s_WhiteLightModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_WhiteLightModes = System.Enum.GetValues(typeof(WhiteLightMode));
    public bool IsSlitCascadeIntensity => _p.SlitCascadeView == SlitCascadeView.Intensity;
    public bool IsTalbotIntensity => _p.TalbotView == TalbotView.Intensity;
    public WhiteLightMode SlitCascadeWhiteLight { get => _p.SlitCascadeWhiteLight; set { if (value == _p.SlitCascadeWhiteLight) return; _p.SlitCascadeWhiteLight = value; this.RaisePropertyChanged(); Fire(); } }
    public WhiteLightMode TalbotWhiteLight { get => _p.TalbotWhiteLight; set { if (value == _p.TalbotWhiteLight) return; _p.TalbotWhiteLight = value; this.RaisePropertyChanged(); Fire(); } }
    public int WhiteLightSamples { get => _p.WhiteLightSamples; set { var v = Math.Clamp(value, 1, 81); if (v == _p.WhiteLightSamples) return; _p.WhiteLightSamples = v; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1599 — detection build-up (shared settings, three views).</summary>
    public bool IsSlitCascadeDetections => _p.SlitCascadeView == SlitCascadeView.Detections;
    public bool IsTalbotDetections => _p.TalbotView == TalbotView.Detections;
    public bool IsDualOrbitInterferenceDetections => IsDualOrbitFieldMode && _dualField == DualOrbitField.PathInterferenceDetections;
    public int DetectionCount { get => _p.DetectionCount; set { var v = Math.Clamp(value, 0, 50_000_000); if (v == _p.DetectionCount) return; _p.DetectionCount = v; this.RaisePropertyChanged(); Fire(); } }
    public int DetectionSeed { get => _p.DetectionSeed; set { if (value == _p.DetectionSeed) return; _p.DetectionSeed = value; this.RaisePropertyChanged(); Fire(); } }
    public int DetectionDotRadius { get => _p.DetectionDotRadius; set { var v = Math.Clamp(value, 0, 8); if (v == _p.DetectionDotRadius) return; _p.DetectionDotRadius = v; this.RaisePropertyChanged(); Fire(); } }
    public double DetectionGain { get => _p.DetectionGain; set { var v = Clamp(value, 0.01, 20); if (v == _p.DetectionGain) return; _p.DetectionGain = v; this.RaisePropertyChanged(); Fire(); } }
    public DomainContourMode DualOrbitInterferenceContours { get => _p.DualOrbitInterferenceContours; set { if (value == _p.DualOrbitInterferenceContours) return; _p.DualOrbitInterferenceContours = value; this.RaisePropertyChanged(); Fire(); } }
    public int DualOrbitInterferenceContourCount { get => _p.DualOrbitInterferenceContourCount; set { var v = Math.Clamp(value, 1, 64); if (v == _p.DualOrbitInterferenceContourCount) return; _p.DualOrbitInterferenceContourCount = v; this.RaisePropertyChanged(); Fire(); } }
    public System.Array SlitCascadeViews => s_SlitCascadeViews;
    private static readonly System.Array s_SlitCascadeViews = System.Enum.GetValues(typeof(SlitCascadeView));
    /// <summary>#1126 — path-interference rows.</summary>
    public bool IsDualOrbitInterferenceField => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.PathInterference or DualOrbitField.PathInterferencePhase or DualOrbitField.PathInterferenceDomain
            or DualOrbitField.PathInterferenceDetections;   // #1599
    public double DualOrbitInterferenceK { get => _p.DualOrbitInterferenceK; set { var v = Clamp(value, -1000, 1000); if (v == _p.DualOrbitInterferenceK) return; _p.DualOrbitInterferenceK = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitInterferenceGamma { get => _p.DualOrbitInterferenceGamma; set { var v = Clamp(value, 0, 100); if (v == _p.DualOrbitInterferenceGamma) return; _p.DualOrbitInterferenceGamma = v; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1567 — η applies to the intensity field only (a mixed state has no single phase).</summary>
    public bool IsDualOrbitInterferenceIntensity => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.PathInterference or DualOrbitField.PathInterferenceDomain   // #1592: the domain field's brightness
            or DualOrbitField.PathInterferenceDetections;   // #1599: the detection probability
    public double DualOrbitWhichPath { get => _p.DualOrbitWhichPath; set { var v = Clamp(value, 0, 1); if (v == _p.DualOrbitWhichPath) return; _p.DualOrbitWhichPath = v; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1568 — angular-momentum winding ℓ (integer) and its direction.</summary>
    public int DualOrbitAngularMomentum { get => _p.DualOrbitAngularMomentum; set { var v = Math.Clamp(value, -64, 64); if (v == _p.DualOrbitAngularMomentum) return; _p.DualOrbitAngularMomentum = v; this.RaisePropertyChanged(); Fire(); } }
    public DualOrbitWindingMode DualOrbitWindingMode { get => _p.DualOrbitWindingMode; set { if (value == _p.DualOrbitWindingMode) return; _p.DualOrbitWindingMode = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualOrbitWindingModes => s_DualOrbitWindingModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitWindingModes = System.Enum.GetValues(typeof(DualOrbitWindingMode));
    /// <summary>#1602 — N-path interference: path count and the layout of the extra paths.</summary>
    public int DualOrbitInterferencePaths { get => _p.DualOrbitInterferencePaths; set { var v = Math.Clamp(value, 2, 12); if (v == _p.DualOrbitInterferencePaths) return; _p.DualOrbitInterferencePaths = v; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsDualOrbitMultiPath)); Fire(); } }
    public bool IsDualOrbitMultiPath => IsDualOrbitInterferenceField && _p.DualOrbitInterferencePaths > 2;
    public DualOrbitPathLayout DualOrbitPathLayout { get => _p.DualOrbitPathLayout; set { if (value == _p.DualOrbitPathLayout) return; _p.DualOrbitPathLayout = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualOrbitPathLayouts => s_DualOrbitPathLayouts;   // cached (see DualOrbitWindingModes)
    private static readonly System.Array s_DualOrbitPathLayouts = System.Enum.GetValues(typeof(DualOrbitPathLayout));
    /// <summary>#1127 — ensemble rows (BasinEntropy / UncertaintyExponent).</summary>
    public bool IsDualOrbitEnsembleField => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.BasinEntropy or DualOrbitField.UncertaintyExponent;
    public bool IsDualOrbitUncertaintyField => IsDualOrbitFieldMode && _dualField == DualOrbitField.UncertaintyExponent;
    public int DualOrbitEnsembleN { get => _p.DualOrbitEnsembleN; set { var v = (int)Clamp(value, 1, 4096); if (v == _p.DualOrbitEnsembleN) return; _p.DualOrbitEnsembleN = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitEnsembleRadius { get => _p.DualOrbitEnsembleRadius; set { var v = Clamp(value, 1e-9, 4); if (v == _p.DualOrbitEnsembleRadius) return; _p.DualOrbitEnsembleRadius = v; this.RaisePropertyChanged(); Fire(); } }
    public int DualOrbitEnsembleSectors { get => _p.DualOrbitEnsembleSectors; set { var v = (int)Clamp(value, 0, 64); if (v == _p.DualOrbitEnsembleSectors) return; _p.DualOrbitEnsembleSectors = v; this.RaisePropertyChanged(); Fire(); } }
    public int DualOrbitUncertaintyLevels { get => _p.DualOrbitUncertaintyLevels; set { var v = (int)Clamp(value, 2, 12); if (v == _p.DualOrbitUncertaintyLevels) return; _p.DualOrbitUncertaintyLevels = v; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1128 — FTLE / anisotropy rows.</summary>
    public bool IsDualOrbitFtleField => IsDualOrbitFieldMode && _dualField == DualOrbitField.Ftle;
    public bool IsDualOrbitAnisotropyField => IsDualOrbitFieldMode && _dualField == DualOrbitField.JacobianAnisotropy;
    public double DualOrbitFtleSpan { get => _p.DualOrbitFtleSpan; set { var v = Clamp(value, 0.01, 100); if (v == _p.DualOrbitFtleSpan) return; _p.DualOrbitFtleSpan = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitAnisotropyScale { get => _p.DualOrbitAnisotropyScale; set { var v = Clamp(value, 0.01, 10_000); if (v == _p.DualOrbitAnisotropyScale) return; _p.DualOrbitAnisotropyScale = v; this.RaisePropertyChanged(); Fire(); } }
    public DualOrbitLicSource DualOrbitLicSource { get => _p.DualOrbitLicSource; set { if (value == _p.DualOrbitLicSource) return; _p.DualOrbitLicSource = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsDualOrbitLicOn)); Fire(); } }
    public System.Array DualOrbitLicSources => s_DualOrbitLicSources;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitLicSources = System.Enum.GetValues(typeof(DualOrbitLicSource));
    public bool IsDualOrbitLicOn => _p.DualOrbitLicSource != DualOrbitLicSource.Off;
    public int DualOrbitLicLength { get => _p.DualOrbitLicLength; set { var v = (int)Clamp(value, 1, 256); if (v == _p.DualOrbitLicLength) return; _p.DualOrbitLicLength = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitLicStrength { get => _p.DualOrbitLicStrength; set { var v = Clamp(value, 0, 1); if (v == _p.DualOrbitLicStrength) return; _p.DualOrbitLicStrength = v; this.RaisePropertyChanged(); Fire(); } }
    /// <summary>#1144 — escape-step smoothing row (SecantLyapunov / PairWinding).</summary>
    public bool IsDualOrbitSmoothableField => IsDualOrbitFieldMode
        && _dualField is DualOrbitField.SecantLyapunov or DualOrbitField.PairWinding;
    public bool DualOrbitLyapunovSmooth { get => _p.DualOrbitLyapunovSmooth; set { if (value == _p.DualOrbitLyapunovSmooth) return; _p.DualOrbitLyapunovSmooth = value; this.RaisePropertyChanged(); Fire(); } }
    // #1123 — Relief split: height from its own field.
    public bool DualOrbitSplitHeight { get => _p.DualOrbitSplitHeight; set { if (value == _p.DualOrbitSplitHeight) return; _p.DualOrbitSplitHeight = value; this.RaisePropertyChanged(); Fire(); } }
    public DualOrbitField DualOrbitHeightField { get => _p.DualOrbitHeightField; set { if (value == _p.DualOrbitHeightField) return; _p.DualOrbitHeightField = value; this.RaisePropertyChanged(); Fire(); } }
    public DualOrbitTrapFrame DualOrbitTrapFrame { get => _p.DualOrbitTrapFrame; set { if (value == _p.DualOrbitTrapFrame) return; _p.DualOrbitTrapFrame = value; this.RaisePropertyChanged(); this.RaisePropertyChanged(nameof(IsDualOrbitCoMovingTrap)); Fire(); } }
    public System.Array DualOrbitTrapFrames => s_DualOrbitTrapFrames;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitTrapFrames = System.Enum.GetValues(typeof(DualOrbitTrapFrame));
    /// <summary>#1119 — rotate / scale rows (co-moving frame only).</summary>
    public bool IsDualOrbitCoMovingTrap => IsDualOrbitTrapField && _p.DualOrbitTrapFrame == DualOrbitTrapFrame.CoMoving;
    public bool DualOrbitTrapRotate { get => _p.DualOrbitTrapRotate; set { if (value == _p.DualOrbitTrapRotate) return; _p.DualOrbitTrapRotate = value; this.RaisePropertyChanged(); Fire(); } }
    public bool DualOrbitTrapScaleByOrbit { get => _p.DualOrbitTrapScaleByOrbit; set { if (value == _p.DualOrbitTrapScaleByOrbit) return; _p.DualOrbitTrapScaleByOrbit = value; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitTrapAngle { get => _p.DualOrbitTrapAngle; set { var v = Clamp(value, -3600, 3600); if (v == _p.DualOrbitTrapAngle) return; _p.DualOrbitTrapAngle = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitTrapScale { get => _p.DualOrbitTrapScale; set { var v = Clamp(value, 1e-4, 10); if (v == _p.DualOrbitTrapScale) return; _p.DualOrbitTrapScale = v; this.RaisePropertyChanged(); Fire(); } }
    public double DualOrbitStripeDensity { get => _p.DualOrbitStripeDensity; set { var v = Clamp(value, 0.5, 64); if (v == _p.DualOrbitStripeDensity) return; _p.DualOrbitStripeDensity = v; this.RaisePropertyChanged(); Fire(); } }
    public DualOrbitCategoricalColors DualOrbitLagColors { get => _p.DualOrbitLagColors; set { if (value == _p.DualOrbitLagColors) return; _p.DualOrbitLagColors = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualOrbitLagColorModes => s_DualOrbitLagColorModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitLagColorModes = System.Enum.GetValues(typeof(DualOrbitCategoricalColors));
    public System.Array DualOrbitFields => s_DualOrbitFields;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitFields = System.Enum.GetValues(typeof(DualOrbitField));
    private double _dualCSeedX;
    /// <summary>Decoupled c-orbit seed (real). Keep ≠ s; c = s is the control.</summary>
    public double DualOrbitCSeedX { get => _dualCSeedX; set { Set(ref _dualCSeedX, Clamp(value, -2.0, 2.0)); _p.DualOrbitCSeedX = _dualCSeedX; Fire(); } }
    private double _dualCSeedY;
    public double DualOrbitCSeedY { get => _dualCSeedY; set { Set(ref _dualCSeedY, Clamp(value, -2.0, 2.0)); _p.DualOrbitCSeedY = _dualCSeedY; Fire(); } }
    private double _dualCSeedZ;
    /// <summary>Quaternion c-seed 3rd imaginary component (#866).</summary>
    public double DualOrbitCSeedZ { get => _dualCSeedZ; set { Set(ref _dualCSeedZ, Clamp(value, -2.0, 2.0)); _p.DualOrbitCSeedZ = _dualCSeedZ; Fire(); } }
    private double _dualSZ;
    /// <summary>Quaternion s_z decoupling / phase dial (#866).</summary>
    public double DualOrbitSZ { get => _dualSZ; set { Set(ref _dualSZ, Clamp(value, -2.0, 2.0)); _p.DualOrbitSZ = _dualSZ; Fire(); } }
    private bool _dualCEqualsS;
    /// <summary>Mandelbrot-control mode (c = s; degenerate — labelled).</summary>
    public bool DualOrbitCEqualsS
    {
        get => _dualCEqualsS;
        set { Set(ref _dualCEqualsS, value); _p.DualOrbitCEqualsS = value; RaiseDualSliceEditability(); Fire(); }
    }
    private DualOrbitSliceAxes _dualSliceAxes;
    /// <summary>Which two of (c.x, c.y, s.x, s.y) the image spans (#971).</summary>
    public DualOrbitSliceAxes DualOrbitSliceAxes
    {
        get => _dualSliceAxes;
        set { Set(ref _dualSliceAxes, value); _p.DualOrbitSliceAxes = value; RaiseDualSliceEditability(); Fire(); }
    }
    public System.Array DualOrbitSliceAxesValues => s_DualOrbitSliceAxesValues;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitSliceAxesValues = System.Enum.GetValues(typeof(DualOrbitSliceAxes));
    private double _dualSX;
    /// <summary>Fixed s.x when s.x is not an image axis — the original sweep coordinate (#971).</summary>
    public double DualOrbitSX { get => _dualSX; set { Set(ref _dualSX, Clamp(value, -4.0, 4.0)); _p.DualOrbitSX = _dualSX; Fire(); } }
    private double _dualSY;
    /// <summary>Fixed s.y when s.y is not an image axis (#971).</summary>
    public double DualOrbitSY { get => _dualSY; set { Set(ref _dualSY, Clamp(value, -4.0, 4.0)); _p.DualOrbitSY = _dualSY; Fire(); } }

    // ── Dual-orbit per-orbit layer colouring (#979 / #980) ──
    /// <summary>Combo entry standing for "use the main theme" (stored as "").</summary>
    public const string MainThemeLabel = "(main theme)";
    private DualOrbitColorMode _dualColorMode;
    /// <summary>Field (one scalar, main theme) or PerOrbitLayers.</summary>
    public DualOrbitColorMode DualOrbitColorMode
    {
        get => _dualColorMode;
        set
        {
            Set(ref _dualColorMode, value); _p.DualOrbitColorMode = value;
            this.RaisePropertyChanged(nameof(IsDualOrbitLayers));
            this.RaisePropertyChanged(nameof(IsDualOrbitFieldMode));
            this.RaisePropertyChanged(nameof(IsDualOrbitLyapunovField));
            this.RaisePropertyChanged(nameof(IsDualOrbitDivergenceField));
            this.RaisePropertyChanged(nameof(IsDualOrbitDomain));
            this.RaisePropertyChanged(nameof(IsDualOrbitCategoricalField));
            this.RaisePropertyChanged(nameof(IsDualOrbitTrapField));
            this.RaisePropertyChanged(nameof(IsDualOrbitSmoothableField));
            this.RaisePropertyChanged(nameof(IsDualOrbitFtleField));
            this.RaisePropertyChanged(nameof(IsDualOrbitAnisotropyField));
            this.RaisePropertyChanged(nameof(IsDualOrbitEnsembleField));
            this.RaisePropertyChanged(nameof(IsDualOrbitUncertaintyField));
            this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceField)); this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceIntensity)); this.RaisePropertyChanged(nameof(IsDualOrbitMultiPath));
            this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceDomain));   // #1598
            this.RaisePropertyChanged(nameof(IsDualOrbitInterferenceDetections));   // #1599
            this.RaisePropertyChanged(nameof(IsDualOrbitCoMovingTrap));
            this.RaisePropertyChanged(nameof(IsDualOrbitStripeField));
            this.RaisePropertyChanged(nameof(IsDualOrbitDistanceField));
            this.RaisePropertyChanged(nameof(IsDualOrbitOutline));
            this.RaisePropertyChanged(nameof(IsDualOrbitPalette2DMode));
            this.RaisePropertyChanged(nameof(IsDualOrbitBivariateScaled));
            this.RaisePropertyChanged(nameof(IsDualOrbitPhaseMod));
            RaiseDualThemeWarning();
            Fire();
        }
    }
    public System.Array DualOrbitColorModes => s_DualOrbitColorModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitColorModes = System.Enum.GetValues(typeof(DualOrbitColorMode));
    public bool IsDualOrbitLayers => IsDualOrbitEscape && _dualColorMode == DualOrbitColorMode.PerOrbitLayers;
    public bool IsDualOrbitFieldMode => _dualColorMode == DualOrbitColorMode.Field;
    /// <summary>#1120 — Böttcher-ratio domain colouring rows.</summary>
    public bool IsDualOrbitDomain => IsDualOrbitEscape && _dualColorMode == DualOrbitColorMode.BoettcherDomain;
    public double DualOrbitContourDensity { get => _p.DualOrbitContourDensity; set { var v = Clamp(value, 0, 64); if (v == _p.DualOrbitContourDensity) return; _p.DualOrbitContourDensity = v; this.RaisePropertyChanged(); Fire(); } }
    public bool DualOrbitDomainGrid { get => _p.DualOrbitDomainGrid; set { if (value == _p.DualOrbitDomainGrid) return; _p.DualOrbitDomainGrid = value; this.RaisePropertyChanged(); Fire(); } }
    public DualOrbitDomainPalette DualOrbitDomainPalette { get => _p.DualOrbitDomainPalette; set { if (value == _p.DualOrbitDomainPalette) return; _p.DualOrbitDomainPalette = value; this.RaisePropertyChanged(); Fire(); } }
    public bool DualOrbitDomainMarkCuts { get => _p.DualOrbitDomainMarkCuts; set { if (value == _p.DualOrbitDomainMarkCuts) return; _p.DualOrbitDomainMarkCuts = value; this.RaisePropertyChanged(); Fire(); } }
    public System.Array DualOrbitDomainPalettes => s_DualOrbitDomainPalettes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitDomainPalettes = System.Enum.GetValues(typeof(DualOrbitDomainPalette));

    private IReadOnlyList<string>? _layerThemeNames;
    /// <summary>Theme combo items: the main-theme entry, then the host's themes
    /// compatible with the dual-orbit calculator (grouped by kind with "— kind —"
    /// header rows, which a selection ignores). Fetched lazily — the host reloads
    /// the user library to build it.</summary>
    public IReadOnlyList<string> LayerThemeNames => _layerThemeNames ??= BuildLayerThemeNames();
    private IReadOnlyList<string> BuildLayerThemeNames()
    {
        var list = new List<string> { MainThemeLabel };
        if (_layerThemeNamesProvider != null)
            list.AddRange(_layerThemeNamesProvider());
        return list;
    }
    private static bool IsHeaderRow(string? s) => s != null && s.StartsWith("—", StringComparison.Ordinal);

    private string _dualThemeZ = "";
    /// <summary>z-orbit layer theme; <see cref="MainThemeLabel"/> ↔ "".</summary>
    public string DualOrbitThemeZ
    {
        get => string.IsNullOrEmpty(_dualThemeZ) ? MainThemeLabel : _dualThemeZ;
        set => SetLayerTheme(value, ref _dualThemeZ, v => _p.DualOrbitThemeZ = v, nameof(DualOrbitThemeZ));
    }
    private string _dualThemeC = "";
    /// <summary>c-orbit layer theme; <see cref="MainThemeLabel"/> ↔ "".</summary>
    public string DualOrbitThemeC
    {
        get => string.IsNullOrEmpty(_dualThemeC) ? MainThemeLabel : _dualThemeC;
        set => SetLayerTheme(value, ref _dualThemeC, v => _p.DualOrbitThemeC = v, nameof(DualOrbitThemeC));
    }
    private void SetLayerTheme(string? value, ref string field, Action<string> write, string propName)
    {
        // A header row (or a null from a combo rebuild) is not a theme: keep the
        // current one and re-assert it so the combo snaps back.
        if (value == null || IsHeaderRow(value)) { this.RaisePropertyChanged(propName); return; }
        string stored = value == MainThemeLabel ? "" : value;
        if (stored == field) return;
        field = stored;
        write(stored);
        this.RaisePropertyChanged(propName);
        RaiseDualThemeWarning();
        Fire();
    }

    /// <summary>Stored layer theme names that are not in the current library (the
    /// calculator then falls back to the main theme). Empty when all resolve or no
    /// list is available to check against.</summary>
    public string DualOrbitThemeWarning
    {
        get
        {
            if (!IsDualOrbitLayers || _layerThemeNamesProvider == null) return "";
            var known = new HashSet<string>(LayerThemeNames, StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            foreach (var n in new[] { _dualThemeZ, _dualThemeC })
                if (!string.IsNullOrEmpty(n) && !known.Contains(n)) missing.Add($"'{n}'");
            return missing.Count == 0 ? "" : $"Theme {string.Join(" and ", missing)} not found or not compatible — using the main theme.";
        }
    }
    public bool HasDualOrbitThemeWarning => DualOrbitThemeWarning.Length > 0;
    private void RaiseDualThemeWarning()
    {
        this.RaisePropertyChanged(nameof(DualOrbitThemeWarning));
        this.RaisePropertyChanged(nameof(HasDualOrbitThemeWarning));
    }

    private DualOrbitLayerBlend _dualLayerBlend;
    public DualOrbitLayerBlend DualOrbitLayerBlend { get => _dualLayerBlend; set { Set(ref _dualLayerBlend, value); _p.DualOrbitLayerBlend = value; Fire(); } }
    public System.Array DualOrbitLayerBlends => s_DualOrbitLayerBlends;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_DualOrbitLayerBlends = System.Enum.GetValues(typeof(DualOrbitLayerBlend));
    private double _dualOpacityZ;
    public double DualOrbitOpacityZ { get => _dualOpacityZ; set { Set(ref _dualOpacityZ, Clamp(value, 0.0, 1.0)); _p.DualOrbitOpacityZ = _dualOpacityZ; Fire(); } }
    private double _dualOpacityC;
    public double DualOrbitOpacityC { get => _dualOpacityC; set { Set(ref _dualOpacityC, Clamp(value, 0.0, 1.0)); _p.DualOrbitOpacityC = _dualOpacityC; Fire(); } }
    // A fixed-coordinate control is editable only when that coordinate is not an
    // image axis (c-seed rows also need the c = s control off).
    public bool DualOrbitCXEditable => !_dualCEqualsS && _dualSliceAxes is not (DualOrbitSliceAxes.CxCy or DualOrbitSliceAxes.CxSx or DualOrbitSliceAxes.CxSy);
    public bool DualOrbitCYEditable => !_dualCEqualsS && _dualSliceAxes is not (DualOrbitSliceAxes.CxCy or DualOrbitSliceAxes.CySx or DualOrbitSliceAxes.CySy);
    public bool DualOrbitSXEditable => _dualSliceAxes is not (DualOrbitSliceAxes.SxSy or DualOrbitSliceAxes.CxSx or DualOrbitSliceAxes.CySx);
    public bool DualOrbitSYEditable => _dualSliceAxes is not (DualOrbitSliceAxes.SxSy or DualOrbitSliceAxes.CxSy or DualOrbitSliceAxes.CySy);
    private void RaiseDualSliceEditability()
    {
        this.RaisePropertyChanged(nameof(DualOrbitCXEditable));
        this.RaisePropertyChanged(nameof(DualOrbitCYEditable));
        this.RaisePropertyChanged(nameof(DualOrbitSXEditable));
        this.RaisePropertyChanged(nameof(DualOrbitSYEditable));
    }
    private double _dualBailout;
    /// <summary>Escape radius (#970). Escape-location fields change with it;
    /// GreenRatio / ExternalAngleDelta do not.</summary>
    public double DualOrbitBailout { get => _dualBailout; set { Set(ref _dualBailout, Clamp(value, 2.0, 1e6)); _p.DualOrbitBailout = _dualBailout; Fire(); } }
    private double _dualRatioSpan;
    /// <summary>GreenRatio half-range in octaves (#970).</summary>
    public double DualOrbitRatioSpan { get => _dualRatioSpan; set { Set(ref _dualRatioSpan, Clamp(value, 0.25, 64.0)); _p.DualOrbitRatioSpan = _dualRatioSpan; Fire(); } }
    private double _dualLyapSpan;
    /// <summary>SecantLyapunov half-range in nats per step (#1116).</summary>
    public double DualOrbitLyapunovSpan { get => _dualLyapSpan; set { Set(ref _dualLyapSpan, Clamp(value, 0.05, 20.0)); _p.DualOrbitLyapunovSpan = _dualLyapSpan; Fire(); } }
    private double _dualDivRatio;
    /// <summary>DivergenceTime amplification ratio ρ (#1116).</summary>
    public double DualOrbitDivergenceRatio { get => _dualDivRatio; set { Set(ref _dualDivRatio, Clamp(value, 1.01, 1e6)); _p.DualOrbitDivergenceRatio = _dualDivRatio; Fire(); } }

    // ── Indra's Pearls 2D (#893) ──
    private IndrasGroupFamily _indrasFamily;
    /// <summary>Two-generator family (Maskit / Grandma / Riley). Switching it
    /// changes which parameter row is live.</summary>
    public IndrasGroupFamily IndrasFamily
    {
        get => _indrasFamily;
        set
        {
            Set(ref _indrasFamily, value);
            _p.IndrasFamily = value;
            this.RaisePropertyChanged(nameof(IsIndrasMaskit));
            this.RaisePropertyChanged(nameof(IsIndrasGrandma));
            this.RaisePropertyChanged(nameof(IsIndrasRiley));
            Fire();
        }
    }
    public System.Array IndrasFamilies => s_IndrasFamilies;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_IndrasFamilies = System.Enum.GetValues(typeof(IndrasGroupFamily));
    public bool IsIndrasMaskit => IsIndrasPearls && _indrasFamily == IndrasGroupFamily.Maskit;
    public bool IsIndrasGrandma => IsIndrasPearls && _indrasFamily == IndrasGroupFamily.GrandmaRecipe;
    public bool IsIndrasRiley => IsIndrasPearls && _indrasFamily == IndrasGroupFamily.Riley;

    private double _indrasMuRe;
    public double IndrasMaskitMuRe { get => _indrasMuRe; set { Set(ref _indrasMuRe, Clamp(value, -8.0, 8.0)); _p.IndrasMaskitMuRe = _indrasMuRe; Fire(); } }
    private double _indrasMuIm;
    public double IndrasMaskitMuIm { get => _indrasMuIm; set { Set(ref _indrasMuIm, Clamp(value, -8.0, 8.0)); _p.IndrasMaskitMuIm = _indrasMuIm; Fire(); } }

    private double _indrasTaRe;
    public double IndrasGrandmaTaRe { get => _indrasTaRe; set { Set(ref _indrasTaRe, Clamp(value, -4.0, 4.0)); _p.IndrasGrandmaTaRe = _indrasTaRe; Fire(); } }
    private double _indrasTaIm;
    public double IndrasGrandmaTaIm { get => _indrasTaIm; set { Set(ref _indrasTaIm, Clamp(value, -4.0, 4.0)); _p.IndrasGrandmaTaIm = _indrasTaIm; Fire(); } }
    private double _indrasTbRe;
    public double IndrasGrandmaTbRe { get => _indrasTbRe; set { Set(ref _indrasTbRe, Clamp(value, -4.0, 4.0)); _p.IndrasGrandmaTbRe = _indrasTbRe; Fire(); } }
    private double _indrasTbIm;
    public double IndrasGrandmaTbIm { get => _indrasTbIm; set { Set(ref _indrasTbIm, Clamp(value, -4.0, 4.0)); _p.IndrasGrandmaTbIm = _indrasTbIm; Fire(); } }
    private bool _indrasSecondSol;
    /// <summary>Pick the second root of the Markov quadratic for tab.</summary>
    public bool IndrasGrandmaSecondSolution { get => _indrasSecondSol; set { Set(ref _indrasSecondSol, value); _p.IndrasGrandmaSecondSolution = value; Fire(); } }

    private double _indrasCRe;
    public double IndrasRileyCRe { get => _indrasCRe; set { Set(ref _indrasCRe, Clamp(value, -4.0, 4.0)); _p.IndrasRileyCRe = _indrasCRe; Fire(); } }
    private double _indrasCIm;
    public double IndrasRileyCIm { get => _indrasCIm; set { Set(ref _indrasCIm, Clamp(value, -4.0, 4.0)); _p.IndrasRileyCIm = _indrasCIm; Fire(); } }

    private int _indrasDepth;
    /// <summary>Reduced-word enumeration depth cap (2–16).</summary>
    public int IndrasMaxWordDepth { get => _indrasDepth; set { Set(ref _indrasDepth, (int)Clamp(value, 2, 16)); _p.IndrasMaxWordDepth = _indrasDepth; Fire(); } }

    private IndrasRenderMode _indrasRenderMode;
    /// <summary>Point cloud (BFS density) vs curve trace (DFS; S3 #894 — falls
    /// back to point cloud until then).</summary>
    public IndrasRenderMode IndrasRenderMode { get => _indrasRenderMode; set { Set(ref _indrasRenderMode, value); _p.IndrasRenderMode = value; Fire(); } }
    public System.Array IndrasRenderModes => s_IndrasRenderModes;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_IndrasRenderModes = System.Enum.GetValues(typeof(IndrasRenderMode));

    private IndrasColorSource _indrasColorSource;
    /// <summary>What per-pixel integer drives the palette (#896): Density,
    /// WordLength, LastGenerator or Parity.</summary>
    public IndrasColorSource IndrasColorSource { get => _indrasColorSource; set { Set(ref _indrasColorSource, value); _p.IndrasColorSource = value; Fire(); } }
    public System.Array IndrasColorSources => s_IndrasColorSources;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_IndrasColorSources = System.Enum.GetValues(typeof(IndrasColorSource));

    /// <summary>Named group presets. Selecting one writes the family + its
    /// parameter values into the live fields (a convenience seed, not persisted
    /// separately). See design doc §3.5.</summary>
    public string[] IndrasPresets { get; } =
    {
        "Maskit apple (μ = 2i)",
        "Grandma quasi-Fuchsian",
        "Grandma Cantor set",
        "Double-cusp group",
        "Cusp necklace (MSW fig 9.1)",
        "Cusp necklace (MSW fig 9.3)",
        "Cusp necklace (2/5)",
        "Riley slice",
    };
    private string? _indrasSelectedPreset;
    public string? SelectedIndrasPreset
    {
        get => _indrasSelectedPreset;
        set
        {
            Set(ref _indrasSelectedPreset, value);
            if (value is null) return;
            ApplyIndrasPreset(value);
        }
    }

    // #2075: the preset is written to a scratch parameter set first (the gallery
    // renders its thumbnails the same way), then the family's own fields are copied
    // to the live ones; the other families' fields keep their values.
    private void ApplyIndrasPreset(string name)
    {
        var q = new FractalParameters();
        WriteIndrasPreset(name, q);
        IndrasFamily = q.IndrasFamily;
        switch (q.IndrasFamily)
        {
            case IndrasGroupFamily.Maskit:
                IndrasMaskitMuRe = q.IndrasMaskitMuRe; IndrasMaskitMuIm = q.IndrasMaskitMuIm;
                break;
            case IndrasGroupFamily.GrandmaRecipe:
                IndrasGrandmaTaRe = q.IndrasGrandmaTaRe; IndrasGrandmaTaIm = q.IndrasGrandmaTaIm;
                IndrasGrandmaTbRe = q.IndrasGrandmaTbRe; IndrasGrandmaTbIm = q.IndrasGrandmaTbIm;
                IndrasGrandmaSecondSolution = q.IndrasGrandmaSecondSolution;
                break;
            case IndrasGroupFamily.Riley:
                IndrasRileyCRe = q.IndrasRileyCRe; IndrasRileyCIm = q.IndrasRileyCIm;
                break;
        }
    }

    internal static void WriteIndrasPreset(string name, FractalParameters p)
    {
        switch (name)
        {
            case "Maskit apple (μ = 2i)":
                p.IndrasFamily = IndrasGroupFamily.Maskit;
                p.IndrasMaskitMuRe = 0.0; p.IndrasMaskitMuIm = 2.0;
                break;
            case "Grandma quasi-Fuchsian":
                p.IndrasFamily = IndrasGroupFamily.GrandmaRecipe;
                p.IndrasGrandmaTaRe = 1.87; p.IndrasGrandmaTaIm = 0.1;
                p.IndrasGrandmaTbRe = 1.87; p.IndrasGrandmaTbIm = -0.1;
                p.IndrasGrandmaSecondSolution = false;
                break;
            case "Grandma Cantor set":
                // Traces past the quasi-Fuchsian boundary ⇒ Schottky group ⇒
                // totally-disconnected Cantor-dust Λ (verified render).
                p.IndrasFamily = IndrasGroupFamily.GrandmaRecipe;
                p.IndrasGrandmaTaRe = 2.5; p.IndrasGrandmaTaIm = 1.5;
                p.IndrasGrandmaTbRe = 2.5; p.IndrasGrandmaTbIm = -1.5;
                p.IndrasGrandmaSecondSolution = false;
                break;
            case "Double-cusp group":
                // ta = tb = 2 ⇒ both generators parabolic (the (1,1) double cusp).
                p.IndrasFamily = IndrasGroupFamily.GrandmaRecipe;
                p.IndrasGrandmaTaRe = 2.0; p.IndrasGrandmaTaIm = 0.0;
                p.IndrasGrandmaTbRe = 2.0; p.IndrasGrandmaTbIm = 0.0;
                p.IndrasGrandmaSecondSolution = false;
                break;
            // Rational cusp / necklace groups (#897) — one generator parabolic
            // (tb = 2), ta at an MSW cusp value → the "necklace" limit curves
            // (Mumford–Series–Wright ch. 9). Verified renders.
            case "Cusp necklace (MSW fig 9.1)":
                p.IndrasFamily = IndrasGroupFamily.GrandmaRecipe;
                p.IndrasGrandmaTaRe = 1.958591030; p.IndrasGrandmaTaIm = -0.011278560;
                p.IndrasGrandmaTbRe = 2.0; p.IndrasGrandmaTbIm = 0.0;
                p.IndrasGrandmaSecondSolution = false;
                break;
            case "Cusp necklace (MSW fig 9.3)":
                p.IndrasFamily = IndrasGroupFamily.GrandmaRecipe;
                p.IndrasGrandmaTaRe = 1.64213876; p.IndrasGrandmaTaIm = -0.76658841;
                p.IndrasGrandmaTbRe = 2.0; p.IndrasGrandmaTbIm = 0.0;
                p.IndrasGrandmaSecondSolution = false;
                break;
            case "Cusp necklace (2/5)":
                p.IndrasFamily = IndrasGroupFamily.GrandmaRecipe;
                p.IndrasGrandmaTaRe = 1.9021; p.IndrasGrandmaTaIm = 0.0;
                p.IndrasGrandmaTbRe = 2.0; p.IndrasGrandmaTbIm = 0.0;
                p.IndrasGrandmaSecondSolution = false;
                break;
            case "Riley slice":
                p.IndrasFamily = IndrasGroupFamily.Riley;
                p.IndrasRileyCRe = 0.1; p.IndrasRileyCIm = 0.93;
                break;
        }
    }

    private KleinianPreset _kleinPreset;
    // #875 — Schottky group preset selector. Changing it rebuilds the generator
    // list in the calculator; NecklaceN also reads KleinianNecklaceCount.
    public KleinianPreset KleinianPreset
    {
        get => _kleinPreset;
        set
        {
            Set(ref _kleinPreset, value);
            _p.KleinianPreset = value;
            // #876 — seed the custom list from the tetrahedral group the first time
            // the user switches to Custom, so the editor is never empty.
            if (value == KleinianPreset.Custom && KleinianSpheres.Count == 0)
                LoadKleinianPresetSpheres();
            this.RaisePropertyChanged(nameof(IsKleinianNecklace));
            this.RaisePropertyChanged(nameof(IsKleinianCustom));
            Fire();
        }
    }
    public System.Array KleinianPresets => s_KleinianPresets;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_KleinianPresets = System.Enum.GetValues(typeof(KleinianPreset));
    /// <summary>Necklace ring size — only meaningful for the NecklaceN preset.</summary>
    public bool IsKleinianNecklace => IsKleinian && _kleinPreset == KleinianPreset.NecklaceN;
    /// <summary>True when the Custom sphere-list editor should show (#876).</summary>
    public bool IsKleinianCustom => IsKleinian && _kleinPreset == KleinianPreset.Custom;
    private int _kleinNecklace;
    public int KleinianNecklaceCount { get => _kleinNecklace; set { Set(ref _kleinNecklace, (int)Clamp(value, 3, 24)); _p.KleinianNecklaceCount = _kleinNecklace; Fire(); } }

    // #877 — rotation fold (twists the limit set; applies to every preset/custom).
    private double _kleinRotAngle;
    public double KleinianRotationAngle { get => _kleinRotAngle; set { Set(ref _kleinRotAngle, Clamp(value, -180.0, 180.0)); _p.KleinianRotationAngle = _kleinRotAngle; Fire(); } }
    private double _kleinRotAxisX;
    public double KleinianRotationAxisX { get => _kleinRotAxisX; set { Set(ref _kleinRotAxisX, Clamp(value, -1.0, 1.0)); _p.KleinianRotationAxisX = _kleinRotAxisX; Fire(); } }
    private double _kleinRotAxisY;
    public double KleinianRotationAxisY { get => _kleinRotAxisY; set { Set(ref _kleinRotAxisY, Clamp(value, -1.0, 1.0)); _p.KleinianRotationAxisY = _kleinRotAxisY; Fire(); } }
    private double _kleinRotAxisZ;
    public double KleinianRotationAxisZ { get => _kleinRotAxisZ; set { Set(ref _kleinRotAxisZ, Clamp(value, -1.0, 1.0)); _p.KleinianRotationAxisZ = _kleinRotAxisZ; Fire(); } }
    // #878 — surface colour source (Smooth / WordLength / LastGenerator).
    private KleinianColorSource _kleinColorSrc;
    public KleinianColorSource KleinianColorSource { get => _kleinColorSrc; set { Set(ref _kleinColorSrc, value); _p.KleinianColorSource = value; Fire(); } }
    public System.Array KleinianColorSources => s_KleinianColorSources;   // cached: a new array per read resets the ComboBox selection on Refresh()
    private static readonly System.Array s_KleinianColorSources = System.Enum.GetValues(typeof(KleinianColorSource));
    // #881 — sphere-trace under-relaxation factor (crisper cusps; 1 = full step).
    private double _kleinDeFactor;
    public double KleinianDeFactor { get => _kleinDeFactor; set { Set(ref _kleinDeFactor, Clamp(value, 0.1, 1.0)); _p.KleinianDeFactor = _kleinDeFactor; Fire(); } }

    // #1335 — over-relaxed sphere tracing ω for the DE raymarchers (1 = plain march).
    private double _marchRelax;
    public double MarchRelaxation { get => _marchRelax; set { Set(ref _marchRelax, Clamp(value, 1.0, 2.0)); _p.MarchRelaxation = _marchRelax; Fire(); } }
    /// <summary>#1335 — the active family's primary march honours <see cref="MarchRelaxation"/>.</summary>
    public bool UsesMarchRelaxation => FracturingFog.Models.MarchRelaxationCapabilities.UsesMarchRelaxation(FractalType);

    /// <summary>#1382 — a 3D raymarcher: its supersampling can be adaptive too.</summary>
    public bool IsRaymarch3DAdaptiveAa => FracturingFog.Models.AdaptiveAaCapabilities.IsRaymarch3D(FractalType);

    /// <summary>#1382 — Mandelbrot or another 2D family whose supersampling can be adaptive.</summary>
    public bool IsAdaptiveAa2D => IsMandelbrot || FracturingFog.Models.AdaptiveAaCapabilities.IsEscapeTime2D(FractalType);

    // #876 — Kleinian custom inversion-sphere editor.
    /// <summary>Editable rows backing <c>FractalParameters.KleinianCustomSpheres</c>.</summary>
    public ObservableCollection<KleinianSphereRow> KleinianSpheres { get; } = new();
    private string _kleinImport = "";
    /// <summary>Free-text import buffer: one sphere per line as
    /// <c>[invert] cx cy cz r</c>.</summary>
    public string KleinianImportText { get => _kleinImport; set { Set(ref _kleinImport, value); } }
    public ReactiveCommand<Unit, Unit> AddKleinianSphereCommand { get; }
    public ReactiveCommand<Unit, Unit> LoadKleinianPresetSpheresCommand { get; }
    public ReactiveCommand<Unit, Unit> ImportKleinianSpheresCommand { get; }

    private KleinianSphereRow NewSphereRow(double cx, double cy, double cz, double r)
    {
        var row = new KleinianSphereRow(cx, cy, cz, r);
        row.OnChanged = SyncKleinianSpheres;
        row.Remove = RemoveKleinianSphere;
        return row;
    }

    private void InitKleinianSpheres()
    {
        KleinianSpheres.Clear();
        foreach (var s in _p.KleinianCustomSpheres)
            KleinianSpheres.Add(NewSphereRow(s.Cx, s.Cy, s.Cz, s.R));
    }

    // Rebuild the parameter list from the editor rows and re-render.
    private void SyncKleinianSpheres()
    {
        _p.KleinianCustomSpheres = KleinianSpheres
            .Select(rw => new KleinianSphereDef(rw.Cx, rw.Cy, rw.Cz, rw.R)).ToList();
        Fire();
    }

    private void AddKleinianSphere()
    {
        KleinianSpheres.Add(NewSphereRow(0.0, 0.0, 0.0, 1.0));
        SyncKleinianSpheres();
    }

    private void RemoveKleinianSphere(KleinianSphereRow? row)
    {
        if (row is null) return;
        KleinianSpheres.Remove(row);
        SyncKleinianSpheres();
    }

    // Populate the custom list from a built-in preset (the current non-Custom one,
    // else tetrahedral) so the user has a starting configuration to tweak.
    private void LoadKleinianPresetSpheres()
    {
        var basis = _kleinPreset == KleinianPreset.Custom ? KleinianPreset.Tetrahedral : _kleinPreset;
        var g = KleinianGroup.FromPreset(basis, Clamp(_kleinScale, 0.25, 4.0), _kleinNecklace, 16);
        KleinianSpheres.Clear();
        foreach (var s in g.ToSphereDefs())
            KleinianSpheres.Add(NewSphereRow(s.Cx, s.Cy, s.Cz, s.R));
        SyncKleinianSpheres();
    }

    // Parse the import buffer: one sphere per line, "[invert] cx cy cz r".
    private void ImportKleinianSpheres()
    {
        var rows = new List<KleinianSphereRow>();
        foreach (var raw in _kleinImport.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var parts = line.Split(new[] { ' ', '\t', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            var nums = new List<double>(4);
            foreach (var tok in parts)
                if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    nums.Add(v);
            if (nums.Count >= 4)
                rows.Add(NewSphereRow(nums[0], nums[1], nums[2], nums[3]));
        }
        if (rows.Count == 0) return;
        KleinianSpheres.Clear();
        foreach (var r in rows) KleinianSpheres.Add(r);
        SyncKleinianSpheres();
    }

    private int _kleinIter;
    public int KleinianIterations { get => _kleinIter; set { Set(ref _kleinIter, (int)Clamp(value, 2, 64)); _p.KleinianIterations = _kleinIter; Fire(); } }
    private double _kleinScale;
    public double KleinianSphereScale { get => _kleinScale; set { Set(ref _kleinScale, Clamp(value, 0.25, 4.0)); _p.KleinianSphereScale = _kleinScale; Fire(); } }
    private double _kleinCameraTheta;
    public double KleinianCameraTheta { get => _kleinCameraTheta; set { Set(ref _kleinCameraTheta, Clamp(value, -10, 10)); _p.KleinianCameraTheta = _kleinCameraTheta; Fire(); } }
    private double _kleinCameraPhi;
    public double KleinianCameraPhi { get => _kleinCameraPhi; set { Set(ref _kleinCameraPhi, Clamp(value, 0.01, 3.13)); _p.KleinianCameraPhi = _kleinCameraPhi; Fire(); } }
    private double _kleinCameraDistance;
    public double KleinianCameraDistance { get => _kleinCameraDistance; set { Set(ref _kleinCameraDistance, Clamp(value, 0.1, 500)); _p.KleinianCameraDistance = _kleinCameraDistance; Fire(); } }

    // ── Wada mirror spheres (#1440) ──
    private double _mirrorRadiusScale;
    public double MirrorSpheresRadiusScale { get => _mirrorRadiusScale; set { Set(ref _mirrorRadiusScale, Clamp(value, 0.05, 1.0)); _p.MirrorSpheresRadiusScale = _mirrorRadiusScale; Fire(); } }
    private int _mirrorMaxBounces;
    public int MirrorSpheresMaxBounces { get => _mirrorMaxBounces; set { Set(ref _mirrorMaxBounces, (int)Clamp(value, 1, 4096)); _p.MirrorSpheresMaxBounces = _mirrorMaxBounces; Fire(); } }
    private double _mirrorReflectance;
    public double MirrorSpheresReflectance { get => _mirrorReflectance; set { Set(ref _mirrorReflectance, Clamp(value, 0.0, 1.0)); _p.MirrorSpheresReflectance = _mirrorReflectance; Fire(); } }
    private bool _mirrorMuteMisses;
    public bool MirrorSpheresMuteMisses { get => _mirrorMuteMisses; set { Set(ref _mirrorMuteMisses, value); _p.MirrorSpheresMuteMisses = value; Fire(); } }
    private double _mirrorCameraTheta;
    public double MirrorSpheresCameraTheta { get => _mirrorCameraTheta; set { Set(ref _mirrorCameraTheta, Clamp(value, -10, 10)); _p.MirrorSpheresCameraTheta = _mirrorCameraTheta; Fire(); } }
    private double _mirrorCameraPhi;
    public double MirrorSpheresCameraPhi { get => _mirrorCameraPhi; set { Set(ref _mirrorCameraPhi, Clamp(value, 0.01, 3.13)); _p.MirrorSpheresCameraPhi = _mirrorCameraPhi; Fire(); } }
    private double _mirrorCameraDistance;
    public double MirrorSpheresCameraDistance { get => _mirrorCameraDistance; set { Set(ref _mirrorCameraDistance, Clamp(value, 0.1, 500)); _p.MirrorSpheresCameraDistance = _mirrorCameraDistance; Fire(); } }
    // #1441 — photo mode.
    private MirrorSpheresMode _mirrorMode;
    public MirrorSpheresMode MirrorSpheresMode { get => _mirrorMode; set { Set(ref _mirrorMode, value); _p.MirrorSpheresMode = value; this.RaisePropertyChanged(nameof(IsMirrorSpheresPhoto)); Fire(); } }
    public System.Array MirrorSpheresModes => s_MirrorSpheresModes;   // cached (see BilliardGeometries)
    private static readonly System.Array s_MirrorSpheresModes = System.Enum.GetValues(typeof(MirrorSpheresMode));
    public bool IsMirrorSpheresPhoto => IsMirrorSpheres && _mirrorMode == MirrorSpheresMode.Photo;
    private string _mirrorOpeningColors = "";
    public string MirrorSpheresOpeningColors { get => _mirrorOpeningColors; set { Set(ref _mirrorOpeningColors, value ?? ""); _p.MirrorSpheresOpeningColors = _mirrorOpeningColors; Fire(); } }
    private bool _mirrorViewerBlack;
    public bool MirrorSpheresViewerBlack { get => _mirrorViewerBlack; set { Set(ref _mirrorViewerBlack, value); _p.MirrorSpheresViewerBlack = value; Fire(); } }
    private bool _mirrorFresnel;
    public bool MirrorSpheresFresnel { get => _mirrorFresnel; set { Set(ref _mirrorFresnel, value); _p.MirrorSpheresFresnel = value; Fire(); } }
    // #1444 — orientation + room colour.
    private MirrorSpheresOrientation _mirrorOrientation;
    public MirrorSpheresOrientation MirrorSpheresOrientation { get => _mirrorOrientation; set { Set(ref _mirrorOrientation, value); _p.MirrorSpheresOrientation = value; Fire(); } }
    public System.Array MirrorSpheresOrientations => s_MirrorSpheresOrientations;   // cached (see BilliardGeometries)
    private static readonly System.Array s_MirrorSpheresOrientations = System.Enum.GetValues(typeof(MirrorSpheresOrientation));
    private string _mirrorRoomColor = "";
    public string MirrorSpheresRoomColor { get => _mirrorRoomColor; set { Set(ref _mirrorRoomColor, value ?? ""); _p.MirrorSpheresRoomColor = _mirrorRoomColor; Fire(); } }

    // ── Flame ──
    private string _flamePresetName = "Sierpinski Variation";
    public string FlamePresetName { get => _flamePresetName; set => PickFlamePreset(value ?? "Sierpinski Variation"); }
    private void PickFlamePreset(string name)
    {
        // Picking a preset puts the user's own maps away (#2130), also when it is the one picked before them.
        bool own = _flameUserMaps.Length > 0;
        if (!Set(ref _flamePresetName, name, nameof(FlamePresetName)) && !own) return;
        _p.FlamePresetName = _flamePresetName; _p.FlameMaps = null; _p.FlameUserMaps = null;
        if (own) { Set(ref _flameUserMaps, string.Empty, nameof(FlameUserMaps)); FlameUserMapsError = null; }
        Fire();
    }
    // #2130 — the maps as equations. The render keeps the last good ones while the text has an error.
    private string _flameUserMaps = string.Empty;
    public string FlameUserMaps
    {
        get => _flameUserMaps;
        set
        {
            if (!Set(ref _flameUserMaps, value ?? string.Empty)) return;
            bool ok = FlameMapText.TryParse(_flameUserMaps, out _, out var error);
            FlameUserMapsError = error;
            if (!ok) return;
            _p.FlameUserMaps = string.IsNullOrWhiteSpace(_flameUserMaps) ? null : _flameUserMaps;
            this.RaisePropertyChanged(nameof(SelectedPresetTile));
            Fire();
        }
    }
    private string? _flameUserMapsError;
    public string? FlameUserMapsError { get => _flameUserMapsError; private set => Set(ref _flameUserMapsError, value); }
    private double _flameCRe;
    public double FlameCRe { get => _flameCRe; set { Set(ref _flameCRe, Clamp(value, -4.0, 4.0)); _p.FlameCRe = _flameCRe; Fire(); } }
    private double _flameCIm;
    public double FlameCIm { get => _flameCIm; set { Set(ref _flameCIm, Clamp(value, -4.0, 4.0)); _p.FlameCIm = _flameCIm; Fire(); } }
    private int _flameIterations;
    public int FlameIterations { get => _flameIterations; set { Set(ref _flameIterations, (int)Clamp(value, 100_000, 100_000_000)); _p.FlameIterations = _flameIterations; Fire(); } }
    private double _flameGamma;
    public double FlameGamma { get => _flameGamma; set { Set(ref _flameGamma, Clamp(value, 0.5, 5.0)); _p.FlameGamma = _flameGamma; Fire(); } }
    private double _flameVibrancy;
    public double FlameVibrancy { get => _flameVibrancy; set { Set(ref _flameVibrancy, Clamp(value, 0.0, 1.0)); _p.FlameVibrancy = _flameVibrancy; Fire(); } }

    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    /// <summary>
    /// Live param-changed event mirroring the WinForms dialog. Host wires this
    /// to a re-render trigger; <see cref="FractalParameters"/> is mutated in
    /// place so the host only needs to refresh, not copy.
    /// </summary>
    public event Action? ParamChanged;

    /// <summary>Raised when the Close button is clicked.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Raised when "Export Mesh…" is clicked for a mesh-exportable 3D
    /// raymarcher (#101). The host picks a path + runs the marching-cubes export
    /// off <see cref="FractalType"/> + <see cref="FractalParameters"/>.</summary>
    public event Action? ExportMeshRequested;

    /// <summary>True for the DE raymarchers the shared mesh exporter can build a
    /// sampler for (UserBulb has its own editor export path, so it's excluded).</summary>
    public bool CanExportMesh => FracturingFog.Models.MeshExportCapabilities.IsMeshExportable(FractalType);

    public ReactiveCommand<Unit, Unit> ExportMeshCommand { get; }
    public ReactiveCommand<Unit, Unit> PickDropColorCommand { get; }

    /// <summary>#138 — export the Oblique 3D heightfield object as a mesh. Host
    /// pulls the active calculator's height + albedo and writes OBJ/STL.</summary>
    public event Action? ExportReliefMeshRequested;
    public ReactiveCommand<Unit, Unit> ExportReliefMeshCommand { get; }

    // ── S2 (#396) view transform + exposure — mirror of the Post-FX HUD ────────
    // These edit the GLOBAL output view state (ViewState.ViewTransform /
    // ViewExposureEv), NOT FractalParameters. The Relief 3D dialog surfaces them so
    // the relief HDR tonemap is reachable where the user actually works (the common
    // "why doesn't Tone Map do anything" confusion — that dialog's Tone Map is the
    // 3D-only stage-2 path; THIS is the one that lights relief). The host seeds these
    // from the live ViewState and routes changes back through MainViewModel, which
    // does the write-through + RepaintWithPostFx exactly like the HUD. Other VM
    // instances (Fractal Params, Lighting FX) leave the events unsubscribed and never
    // show the controls, so the block is inert there.
    public FracturingFog.Imaging.ViewTransform[] ViewTransformOptions { get; } =
        (FracturingFog.Imaging.ViewTransform[])System.Enum.GetValues(typeof(FracturingFog.Imaging.ViewTransform));

    private FracturingFog.Imaging.ViewTransform _viewTransform;
    /// <summary>Output-stage view transform. Fires <see cref="ViewTransformChanged"/>
    /// so the host writes it through to the shared ViewState + repaints.</summary>
    public FracturingFog.Imaging.ViewTransform ViewTransform
    {
        get => _viewTransform;
        set
        {
            if (_viewTransform == value) return;
            this.RaiseAndSetIfChanged(ref _viewTransform, value);
            this.RaisePropertyChanged(nameof(ViewExposureEnabled));
            ViewTransformChanged?.Invoke(this, value);
        }
    }

    /// <summary>Exposure only bites once a transform is active (None ignores it).</summary>
    public bool ViewExposureEnabled => _viewTransform != FracturingFog.Imaging.ViewTransform.None;

    private double _viewExposure;
    /// <summary>Exposure in stops before the transform, -16..16; 0 = neutral.</summary>
    public double ViewExposure
    {
        get => _viewExposure;
        set
        {
            double v = Clamp(value, -16.0, 16.0);
            if (_viewExposure == v) return;
            this.RaiseAndSetIfChanged(ref _viewExposure, v);
            this.RaisePropertyChanged(nameof(ViewExposureLabel));
            ViewExposureChanged?.Invoke(this, v);
        }
    }

    public string ViewExposureLabel => $"Exposure: {_viewExposure:+0.#;-0.#;0} EV";

    public event EventHandler<FracturingFog.Imaging.ViewTransform>? ViewTransformChanged;
    public event EventHandler<double>? ViewExposureChanged;

    /// <summary>Seed the view-transform controls from the live ViewState WITHOUT
    /// raising the change events (the host wires the events after seeding, so seeding
    /// never echoes back into a redundant repaint).</summary>
    public void SeedViewPostFx(FracturingFog.Imaging.ViewTransform vt, double exposureEv)
    {
        _viewTransform = vt;
        _viewExposure = Clamp(exposureEv, -16.0, 16.0);
        this.RaisePropertyChanged(nameof(ViewTransform));
        this.RaisePropertyChanged(nameof(ViewExposure));
        this.RaisePropertyChanged(nameof(ViewExposureEnabled));
        this.RaisePropertyChanged(nameof(ViewExposureLabel));
    }

    private void Fire()
    {
        if (_suppress) return;
        ScheduleFooter();   // #2072 footer
        RaisePhysicsDerived();   // #2074 physics tab flags + pictures
        RaiseFamilyDerived();   // #2075 bands, preset tile, billiard table
        _basins?.Reload();   // #2285: a view setting can take the outcomes away
        _lyapunov?.Reload();   // #2234
        _reliability?.Reload();   // #2235
        this.RaisePropertyChanged(nameof(SolidBlocksWaiting));   // #2049: a colour setting can make them flat
        RaisePairDerived();     // #2076 Julibrot Pair field settings, gallery, thumbnails
        ParamChanged?.Invoke();
    }

    // NOTE: forward the caller property name. Without it CallerMemberName
    // resolves to "Set" here, so every VM-initiated PropertyChanged fired under
    // the wrong name — value bindings survived (the control pushes its own
    // value) but dependent IsEnabled / IsVisible bindings never refreshed (e.g.
    // the Domain-warp toggle enabling Strength/Frequency, AcidWarp Morph→Flow).
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        this.RaiseAndSetIfChanged(ref field, value, propertyName);
        return true;
    }

    private static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);
}

/// <summary>One editable row of the Kleinian custom sphere-list editor (#876).
/// Each coordinate edit fires <see cref="Changed"/> so the owning view model can
/// rebuild <c>FractalParameters.KleinianCustomSpheres</c> and re-render.</summary>
public sealed class KleinianSphereRow : ViewModelBase
{
    private double _cx, _cy, _cz, _r;

    /// <summary>Set by the owner to a resync callback; invoked on every edit.
    /// Named <c>OnChanged</c> (not <c>Changed</c>) to avoid hiding
    /// <see cref="ReactiveObject"/>'s <c>Changed</c> observable.</summary>
    public Action? OnChanged;
    /// <summary>Set by the owner to the remove-this-row handler.</summary>
    public Action<KleinianSphereRow>? Remove;

    public KleinianSphereRow(double cx, double cy, double cz, double r)
    {
        _cx = cx; _cy = cy; _cz = cz; _r = r;
        RemoveCommand = ReactiveCommand.Create(() => Remove?.Invoke(this));
    }

    /// <summary>Bound by the per-row delete button (row-owned, codebase idiom).</summary>
    public ReactiveCommand<Unit, Unit> RemoveCommand { get; }

    public double Cx { get => _cx; set { if (_cx == value) return; _cx = value; this.RaisePropertyChanged(); OnChanged?.Invoke(); } }
    public double Cy { get => _cy; set { if (_cy == value) return; _cy = value; this.RaisePropertyChanged(); OnChanged?.Invoke(); } }
    public double Cz { get => _cz; set { if (_cz == value) return; _cz = value; this.RaisePropertyChanged(); OnChanged?.Invoke(); } }
    public double R  { get => _r;  set { double v = value < 0.0 ? 0.0 : value; if (_r == v) return; _r = v; this.RaisePropertyChanged(); OnChanged?.Invoke(); } }
}
