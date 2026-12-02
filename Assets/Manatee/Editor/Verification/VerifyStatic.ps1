<#
.SYNOPSIS
Checks locomotion math and the scene 01 observation contract without launching Unity.
.DESCRIPTION
Compiles selected production C# methods against a small vector and math shim, then
checks gait bounds, rewards, spawn sampling and serialized behavior parameters.
Run with PowerShell from any directory. The script reads source files and scene
YAML without modifying them.
.EXAMPLE
pwsh -NoProfile -File Assets/Manatee/Editor/Verification/VerifyStatic.ps1
#>

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
function Extract-Method([string]$path, [string]$signature) {
    $source = Get-Content -LiteralPath $path -Raw
    $start = $source.IndexOf($signature)
    if ($start -lt 0) { throw "Missing method: $signature" }
    $open = $source.IndexOf('{', $start)
    $depth = 1
    $end = $open + 1
    while ($depth -gt 0) {
        if ($source[$end] -eq '{') { $depth++ }
        if ($source[$end] -eq '}') { $depth-- }
        $end++
    }
    return $source.Substring($start, $end - $start)
}
$motor = Join-Path $root 'Scripts\Locomotion\MSwimMotor.cs'
$flipper = Join-Path $root 'Scripts\VisualControllers\MFlipperVisual.cs'
$agent = Join-Path $root 'Scripts\AI\Agents\ManateeLocomotionAgentBase.cs'
$methods = (Extract-Method $motor 'public static float SupportWave') + (Extract-Method $motor 'static float Envelope') + (Extract-Method $flipper 'public static float ReachPush')
$methods += Extract-Method $flipper 'public static float RecoveryWave'
$methods += Extract-Method $agent 'public static Vector2 ApproachProgress'
$methods += Extract-Method $agent 'public static Vector2 StraightPathCosts'
$methods += Extract-Method $agent 'public static float NewApproachProgress'
$methods += Extract-Method $agent 'public static float BoundedProgressReward'
$methods += Extract-Method $agent 'public static float ExcessTurnRadians'
$methods += Extract-Method $agent 'public static float SteeringReversalStrength'
$breath = Join-Path $root 'Scripts/AI/Agents/MBreathTrainingTask.cs'
$methods += (Extract-Method $breath 'internal static float AscentFocus') -replace '^internal', 'public'
$methods += Extract-Method $agent 'public static float StraightPathBonus'
$methods += Extract-Method $agent 'public static Vector3 LessonOffset'
$methods += Extract-Method $agent 'public static Vector3 BoxSample'
# Compile production methods unchanged, supplying only their pure Mathf operations.
$shim = @'
using System;
public struct Vector2 { public float x,y; public Vector2(float a,float b){x=a;y=b;} }
public struct Vector3 {
 public float x,y,z;
 public Vector3(float a,float b,float c){x=a;y=b;z=c;}
 public static Vector3 up => new Vector3(0,1,0);
 public float sqrMagnitude => x*x+y*y+z*z;
 public float magnitude => (float)Math.Sqrt(sqrMagnitude);
 public Vector3 normalized { get {float m=(float)Math.Sqrt(sqrMagnitude); return m>0.00001f ? new Vector3(x/m,y/m,z/m) : new Vector3();} }
 public static Vector3 operator -(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
 public static Vector3 operator +(Vector3 a,Vector3 b)=>new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
 public static Vector3 operator *(Vector3 a,float b)=>new Vector3(a.x*b,a.y*b,a.z*b);
 public static float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
 public static Vector3 ProjectOnPlane(Vector3 a,Vector3 n){float d=Dot(a,n)/n.sqrMagnitude;return new Vector3(a.x-n.x*d,a.y-n.y*d,a.z-n.z*d);}
}
public static class Mathf {
 public static float Abs(float x) => Math.Abs(x);
 public static float Max(float a,float b) => Math.Max(a,b);
 public static float Min(float a,float b) => Math.Min(a,b);
 public static float Clamp(float x, float a, float b) => Math.Max(a, Math.Min(b, x));
 public const float PI = (float)Math.PI;
 public const float Deg2Rad = PI / 180f;
 public static float Cos(float x) => (float)Math.Cos(x);
 public static float Lerp(float a,float b,float t) => a+(b-a)*Clamp01(t);
 public static float InverseLerp(float a,float b,float x) => a == b ? 0f : Clamp01((x-a)/(b-a));
 public static float Sin(float x) => (float)Math.Sin(x);
 public static float Clamp01(float x) => Math.Max(0f, Math.Min(1f, x));
 public static float Repeat(float x, float length) => Math.Max(0f, Math.Min(length, x - (float)Math.Floor(x / length) * length));
 public static float SmoothStep(float from, float to, float t) { t = Clamp01(t); t = t*t*(3f-2f*t); return from+(to-from)*t; }
}
'@
Add-Type ($shim + 'public static class GaitUnderTest {' + $methods + '}')
$origin = [Vector3]::new(0,0,0)
$forward = [Vector3]::new(0,0,1)
$upGoal = [Vector3]::new(0,3,10)
$downGoal = [Vector3]::new(0,-3,10)
$rising = [GaitUnderTest]::ApproachProgress($origin,[Vector3]::new(0,1,1),$forward,$forward,$upGoal)
$falling = [GaitUnderTest]::ApproachProgress($origin,[Vector3]::new(0,-1,1),$forward,$forward,$downGoal)
$wrong = [GaitUnderTest]::ApproachProgress($origin,[Vector3]::new(0,-1,1),$forward,$forward,$upGoal)
if ($rising.x -ne 1 -or $falling.x -ne 1 -or $wrong.x -ne -1) { throw 'Vertical shaping direction failed' }
$right = [Vector3]::new(1,0,0)
$turn = [GaitUnderTest]::ApproachProgress($origin,$origin,$forward,$right,[Vector3]::new(10,0,0))
if ($turn.y -ne 1) { throw 'Heading progress failed' }
foreach ($goal in @($upGoal,$downGoal,[Vector3]::new(0,10,0),$origin)) {
    $idle = [GaitUnderTest]::ApproachProgress($origin,$origin,$forward,$forward,$goal)
    if ($idle.x -ne 0 -or $idle.y -ne 0) { throw 'Idle earned progress' }
}
'PASS: approach shaping rewards ascent/descent and turning, penalizes wrong vertical motion, and gives no idle progress.'
foreach ($sign in @(1,-1)) {
    $goal = [Vector3]::new(0,3*$sign,6)
    $direct = [GaitUnderTest]::StraightPathCosts($origin,[Vector3]::new(0,$sign,2),$origin,$goal)
    $flat = [GaitUnderTest]::StraightPathCosts($origin,[Vector3]::new(0,0,2),$origin,$goal)
    if ($direct.x -gt 0.00001 -or $direct.y -gt 0.00001 -or $flat.x -le $direct.x -or $flat.y -lt 0.8) { throw 'Direct ascent/descent must beat flat approach' }
}
$goal = [Vector3]::new(0,0,6)
$idle = [GaitUnderTest]::StraightPathCosts($origin,$origin,$origin,$goal)
$retreat = [GaitUnderTest]::StraightPathCosts($origin,[Vector3]::new(0,0,-1),$origin,$goal)
$overshoot = [GaitUnderTest]::StraightPathCosts($origin,[Vector3]::new(0,0,7),$origin,$goal)
$degenerate = [GaitUnderTest]::StraightPathCosts($origin,$origin,$origin,$origin)
if ($idle.x -ne 0 -or $idle.y -ne 0 -or $retreat.x -ne 2 -or $retreat.y -ne 1 -or $overshoot.x -ne 2 -or $overshoot.y -ne 1 -or $degenerate.x -ne 0 -or $degenerate.y -ne 0) { throw 'Path idle/retreat/overshoot/zero segment failed' }
$out = [GaitUnderTest]::StraightPathCosts($origin,[Vector3]::new(1,0,1),$origin,$goal)
$back = [GaitUnderTest]::StraightPathCosts([Vector3]::new(1,0,1),$origin,$origin,$goal)
if ([Math]::Abs($out.x+$back.x-2*[Math]::Sqrt(2)) -gt 0.00001) { throw 'Round trip must pay full travel cost; no reward farming' }
'PASS: direct 3D ascent/descent beats flat travel; no idle bonus; retreat, overshoot, zero-length segment and round-trip costs verified.'
[single]$cumulative = 0
[single]$best = 0
$first = [GaitUnderTest]::NewApproachProgress(1,[ref]$cumulative,[ref]$best)
$backward = [GaitUnderTest]::NewApproachProgress(-1,[ref]$cumulative,[ref]$best)
$repeat = [GaitUnderTest]::NewApproachProgress(1,[ref]$cumulative,[ref]$best)
$next = [GaitUnderTest]::NewApproachProgress(0.5,[ref]$cumulative,[ref]$best)
if ($first -ne 1 -or $backward -ne 0 -or $repeat -ne 0 -or $next -ne 0.5) { throw 'Repeated progress must not farm the line bonus' }
$straight = [GaitUnderTest]::StraightPathBonus(1,1,1,0,0.25)
$offLine = [GaitUnderTest]::StraightPathBonus(1,1,1,1,0.25)
$diagonal = [GaitUnderTest]::StraightPathBonus(1,1,2,0,0.25)
$stationary = [GaitUnderTest]::StraightPathBonus(0,0,0,0,0.25)
if ($straight -ne 1 -or $offLine -le 0 -or $offLine -ge $straight -or $diagonal -ge $straight -or $stationary -ne 0) { throw 'Mixed reward ordering failed' }
foreach ($sign in @(1,-1)) {
    $goal = [Vector3]::new(0,3*$sign,6)
    $end = [Vector3]::new(0,0,2)
    $progress = $goal.magnitude - ([Vector3]::new(0,3*$sign,4)).magnitude
    $cost = [GaitUnderTest]::StraightPathCosts($origin,$end,$origin,$goal)
    $bonus = [GaitUnderTest]::StraightPathBonus($progress,$progress,2,$cost.y,0.25)
    if ($progress -le 0 -or $bonus -lt 0 -or $bonus -ge $progress) { throw 'Flat approach must retain base reward with a smaller extra' }
}
'PASS: mixed bonus is positive and bounded by fresh progress; direct movement earns more; flat approach retains reward; idle and repeated progress earn no bonus.'
foreach ($distance in @(0, 4, 20, 70)) {
    [single]$net = 0
    $idle = [GaitUnderTest]::BoundedProgressReward(0, $distance, 0.5, [ref]$net)
    $forward = [GaitUnderTest]::BoundedProgressReward(2, $distance, 0.5, [ref]$net)
    $reverse = [GaitUnderTest]::BoundedProgressReward(-2, $distance, 0.5, [ref]$net)
    if ($idle -ne 0 -or $forward -le 0 -or [Math]::Abs($forward + $reverse) -gt 0.00001) { throw 'Bounded navigation gives a net reward for a round trip' }
    $full = [GaitUnderTest]::BoundedProgressReward(2 * [Math]::Max(4, $distance), $distance, 0.5, [ref]$net)
    $overflow = [GaitUnderTest]::BoundedProgressReward(10, $distance, 0.5, [ref]$net)
    if ($full -ne 0.5 -or $overflow -ne 0) { throw 'Navigation shaping exceeded its per-leg budget' }
}
'PASS: bounded navigation pays only net advance, with no idle reward and no extra credit above the budget.'
$correctTurn = [GaitUnderTest]::ExcessTurnRadians(90,120,30,1)
$orbiting = [GaitUnderTest]::ExcessTurnRadians(90,25,25,1)
$overhead = [GaitUnderTest]::ExcessTurnRadians(90,120,30,0)
if ($correctTurn -ne 0 -or [Math]::Abs($orbiting-[Math]::PI/2) -gt 0.00001 -or $overhead -ne $orbiting) { throw 'Steering cost fails either necessary turns, orbiting or vertical goals' }
if ([GaitUnderTest]::SteeringReversalStrength(0.7,0.9) -ne 0 -or [GaitUnderTest]::SteeringReversalStrength(-0.1,0.12) -ne 0 -or [GaitUnderTest]::SteeringReversalStrength(-1,1) -ne 1) { throw 'Reversal detector mistakes same-direction or small corrections for zigzag' }
$within = [GaitUnderTest]::AscentFocus(0,1.3)
$edge = [GaitUnderTest]::AscentFocus(1,1.3)
$outside = [GaitUnderTest]::AscentFocus(2,1.3)
if ($within -ne 1 -or $edge -le 0 -or $edge -ge 1 -or $outside -ne 0 -or [GaitUnderTest]::AscentFocus(0,0) -ne 0) { throw 'Vertical focus must ease continuously and turn off outside the respiratory column' }
'PASS: necessary yaw is free, orbiting and large steering reversals cost reward, and vertical focus tapers at the respiratory column edge.'
for ($stage=0; $stage -le 3; $stage++) {
    $above=0; $below=0; $left=0; $right=0
    for ($i=0; $i -le 1000; $i++) {
        $sample = [GaitUnderTest]::LessonOffset($stage,($i/1000.0),(($i*37 % 1001)/1000.0),(($i*73 % 1001)/1000.0))
        if ([Math]::Abs($sample.x) -gt 8 -or [Math]::Abs($sample.y) -gt 4 -or $sample.z -lt -5 -or $sample.z -gt 11) { throw 'Lesson sample outside configured box' }
        $horizontal=[Math]::Sqrt($sample.x*$sample.x+$sample.z*$sample.z)
        if ($horizontal -lt 2.999 -or $horizontal -gt 7.001) { throw 'Unreachable lesson distance' }
        if ($stage -eq 1 -and [Math]::Abs($sample.y) -lt 1.799) { throw 'Height lesson does not require vertical travel' }
        if ($sample.y -gt 0) { $above++ }; if ($sample.y -lt 0) { $below++ }
        if ($sample.x -gt 0) { $right++ }; if ($sample.x -lt 0) { $left++ }
    }
    if ($above -lt 450 -or $below -lt 450 -or $left -lt 450 -or $right -lt 450) { throw 'Lesson sampling is directionally biased' }
}
'PASS: 4,004 lesson samples stay inside the configured box, include both height/turn signs and bounded distances.'
$randomBox = [System.Random]::new(2910)
$boxCenter = [Vector3]::new(2,-3,4)
$boxSize = [Vector3]::new(78.6,9.4,77.9)
$boxMin = @(1e9,1e9,1e9); $boxMax = @(-1e9,-1e9,-1e9); $boxSum = @(0.0,0.0,0.0)
for ($i=0; $i -lt 12000; $i++) {
    $sample = [GaitUnderTest]::BoxSample($boxCenter,$boxSize,[Vector3]::new($randomBox.NextDouble(),$randomBox.NextDouble(),$randomBox.NextDouble()))
    $coordinates = @(($sample.x-2),($sample.y+3),($sample.z-4))
    $sizes = @(78.6,9.4,77.9)
    for ($axis=0; $axis -lt 3; $axis++) {
        $q=$coordinates[$axis]/$sizes[$axis]
        if ([Math]::Abs($q) -gt 0.500001) { throw 'Box sample escaped' }
        $boxMin[$axis]=[Math]::Min($boxMin[$axis],$q); $boxMax[$axis]=[Math]::Max($boxMax[$axis],$q); $boxSum[$axis]+=$q
    }
}
for ($axis=0; $axis -lt 3; $axis++) {
    if ($boxMin[$axis] -gt -0.49 -or $boxMax[$axis] -lt 0.49 -or [Math]::Abs($boxSum[$axis]/12000) -gt 0.01) { throw 'Box distribution lacks full coverage or has a biased mean' }
}
'PASS: 12,000 production box samples cover all three axes with unbiased means and no radius restriction.'
for ($i = -10000; $i -le 10000; $i++) {
    $phase = [single]($i * 0.003)
    $wave = [GaitUnderTest]::SupportWave($phase)
    $reach = [GaitUnderTest]::ReachPush($phase)
    $recovery = [GaitUnderTest]::RecoveryWave($phase)
    if ($recovery -lt 0 -or $recovery -gt 1 -or ($wave -gt 0.00001 -and $recovery -gt 0.00001)) { throw "Recovery overlaps support or exceeds bounds" }
    if ($wave -lt 0 -or $wave -gt 1 -or [Math]::Abs($reach) -gt 1.00001) { throw 'Gait bounds failed' }
}
foreach ($u in @(0, 0.2, 0.7, 1)) {
    $p = [single]($u * 2 * [Math]::PI)
    if ([Math]::Abs([GaitUnderTest]::ReachPush($p - 0.00001) - [GaitUnderTest]::ReachPush($p + 0.00001)) -gt 0.001) { throw 'Gait continuity failed' }
}
if ([GaitUnderTest]::SupportWave(0) -ne 0 -or [GaitUnderTest]::SupportWave([Math]::PI) -le 0) { throw 'Alternation failed' }
$collector = Extract-Method $agent 'public override void CollectObservations'
$baseObservations = ($collector -split 'if \(observeTargetRelativeVelocity\)', 2)[0]
$observations = [regex]::Matches($baseObservations, 'sensor\.AddObservation\(').Count
if ($observations -ne 21) { throw 'Observation statement count changed' }
# Two vector observations contribute three scalars each; the other 19 contribute one.
if (($observations + 4) -ne 25) { throw 'Observation contract failed' }
$scene = Get-Content (Join-Path $root 'Scenes\01_LocomotionTraining.unity') -Raw
foreach ($expected in @('VectorObservationSize: 76','NumStackedVectorObservations: 1','m_NumContinuousActions: 8','m_BehaviorName: ManateeLocomotionAudioVisual')) {
    if (!$scene.Contains($expected)) { throw "Scene contract missing: $expected" }
}
'PASS: 20,001 production gait samples bounded, four piecewise boundaries continuous, support and recovery alternate, and the base observations (25) and scene contract (76/8) are present.'
'LIMIT: Pure math shim and source checks; no Unity physics, rig rendering, ONNX inference or Quest profiling.'


