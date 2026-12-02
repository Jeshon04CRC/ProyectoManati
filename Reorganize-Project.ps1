<#
.SYNOPSIS
    Reorganizes ProyectoManati: new script folders, English asset names, a single deployed model,
    and an Archive/ folder (outside Assets) for everything that is no longer used by the scenes.

.DESCRIPTION
    Run ONCE with Unity closed, from any location:
        powershell -ExecutionPolicy Bypass -File .\Reorganize-Project.ps1
    Add -WhatIf to preview without changing anything.

    * Every move inside Assets also moves the .meta file, so GUIDs (and therefore every scene
      reference) are preserved.
    * Files moved to Archive/ (outside Assets) lose their .meta: Unity no longer imports or compiles them,
      but nothing is lost. Retired C# scripts were already copied to Archive/ and replaced in Assets by
      comment-only stubs; this script deletes those stubs.
    * Only generated caches are deleted (ML-Agents timers, Burst debug info, Android build cache, empty folders).
    * The results/ folder is NOT touched.
    * Safe to run twice: missing sources are skipped.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param([string]$ProjectRoot = '')

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 can leave $PSScriptRoot empty inside param defaults, so resolve it here.
if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { $ProjectRoot = $PSScriptRoot }
if ([string]::IsNullOrWhiteSpace($ProjectRoot) -and $MyInvocation.MyCommand.Path) { $ProjectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { $ProjectRoot = (Get-Location).Path }
$ProjectRoot = (Resolve-Path -LiteralPath $ProjectRoot).Path
Write-Host "Project root: $ProjectRoot"
if (Get-Process -Name 'Unity' -ErrorAction SilentlyContinue) {
    Write-Error 'Close the Unity Editor before reorganizing the project.'
}
if (-not (Test-Path -LiteralPath (Join-Path $ProjectRoot 'Assets\Manatee'))) {
    Write-Error "ProjectRoot '$ProjectRoot' does not look like the ProyectoManati folder."
}
$utf8 = New-Object System.Text.UTF8Encoding $false
$moved = 0; $skipped = 0

function Move-ProjectFile {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Source, [string]$Destination)
    $src = Join-Path $ProjectRoot $Source
    if (-not (Test-Path -LiteralPath $src)) { $script:skipped++; return }
    $dst = Join-Path $ProjectRoot $Destination
    $dstDir = Split-Path -Parent $dst
    if (-not (Test-Path -LiteralPath $dstDir)) { New-Item -ItemType Directory -Path $dstDir -Force | Out-Null }
    if ($PSCmdlet.ShouldProcess($Source, "Move to $Destination")) {
        Move-Item -LiteralPath $src -Destination $dst -Force
        $meta = "$src.meta"
        if (Test-Path -LiteralPath $meta) {
            if ($Destination -like 'Assets*') { Move-Item -LiteralPath $meta -Destination "$dst.meta" -Force }
            else { Remove-Item -LiteralPath $meta -Force }
        }
        $script:moved++
    }
}

function Remove-ProjectPath {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Relative)
    $path = Join-Path $ProjectRoot $Relative
    if ($PSCmdlet.ShouldProcess($Relative, 'Delete')) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
        if (Test-Path -LiteralPath "$path.meta") { Remove-Item -LiteralPath "$path.meta" -Force }
    }
}

function Rename-Asset {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([string]$Folder, [string]$OldName, [string]$NewName)
    $old = Join-Path $ProjectRoot (Join-Path $Folder $OldName)
    if (-not (Test-Path -LiteralPath $old)) { $script:skipped++; return }
    $new = Join-Path $ProjectRoot (Join-Path $Folder $NewName)
    if ($PSCmdlet.ShouldProcess("$Folder$OldName", "Rename to $NewName")) {
        Move-Item -LiteralPath $old -Destination $new -Force
        Move-Item -LiteralPath "$old.meta" -Destination "$new.meta" -Force
        # Keep the serialized object name equal to the file name (text assets only).
        if ($new -match '\.(mat|asset)$') {
            $text = [System.IO.File]::ReadAllText($new)
            if ($text.StartsWith('%YAML')) {
                $base = [System.IO.Path]::GetFileNameWithoutExtension($new)
                $text = ([regex]'(?m)^([ \t]*)m_Name: [^\r\n]*').Replace($text, '${1}m_Name: ' + $base, 1)
                [System.IO.File]::WriteAllText($new, $text, $utf8)
            }
        }
        $script:moved++
    }
}

Write-Host '1/4  Moving scripts, configs, models and notes...'
Move-ProjectFile 'Assets\Manatee\Scripts\Training\Scenarios\MTrainingDecisionRequester.cs' 'Assets\Manatee\Scripts\AI\Agents\MTrainingDecisionRequester.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Locomotion\MManateeActivities.cs' 'Assets\Manatee\Scripts\Activities\MManateeActivities.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Locomotion\MLettuceFeeding.cs' 'Assets\Manatee\Scripts\Activities\MLettuceFeeding.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Locomotion\MBottomGrazing.cs' 'Assets\Manatee\Scripts\Activities\MBottomGrazing.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Locomotion\MGrassPatch.cs' 'Assets\Manatee\Scripts\Activities\MGrassPatch.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\AI\Agents\MBreathTrainingTask.cs' 'Assets\Manatee\Scripts\Training\MBreathTrainingTask.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\AI\Agents\MLocomotionTrainingActivities.cs' 'Assets\Manatee\Scripts\Training\MLocomotionTrainingActivities.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Training\Scenarios\MAttentionScenarios.cs' 'Assets\Manatee\Scripts\Training\MAttentionScenarios.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Training\Scenarios\MAuditoryTrainingSetup.cs' 'Assets\Manatee\Scripts\Training\MAuditoryTrainingSetup.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Training\Scenarios\MTrainingActivityBreaks.cs' 'Assets\Manatee\Scripts\Training\MTrainingActivityBreaks.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Training\Scenarios\ObstacleTrainingManager.cs' 'Assets\Manatee\Scripts\Training\ObstacleTrainingManager.cs'
Move-ProjectFile 'Assets\Manatee\Scripts\Training\Evaluation\MLocomotionMetrics.cs' 'Assets\Manatee\Scripts\Training\MLocomotionMetrics.cs'
Remove-ProjectPath 'Assets\Manatee\Scripts\AI\Agents\MHeadAttentionAgent.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\AI\Agents\MProximityAttentionAgent.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\AI\Agents\MLocomotionAgent.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\AI\Agents\IManateeEvaluationAgent.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\Training\Evaluation\ManateeComparisonManager.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\Training\Scenarios\MAttentionTestCourse.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\Targets\TargetRespawnInFront.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\VR\ManateeTargetInteraction.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\VR\ManateeTargetContact.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\Showcase\MManateeShowcaseLooks.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Scripts\Environment\OndasSubmarinas.cs'   # original already in Archive/
Move-ProjectFile 'Assets\Manatee\Editor\Verification\ManateeTargetInteractionVerification.cs' 'Assets\Manatee\Editor\Verification\MVRExperimentVerification.cs'
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MAttentionCourseSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MHeadAttentionSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MManateeClearShoreSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MManateeMangroveSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MManateeShowcaseLooksSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MManateeShowcaseScenariosSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MManateeShowcaseSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup\MProximityTrainingSetup.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\Verification\MHeadAttentionVerification.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\Verification\MLocomotionVerification.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\Verification\MObstacleAvoidanceVerification.cs'   # original already in Archive/
Remove-ProjectPath 'Assets\Manatee\Editor\Verification\MSwimGazeVerification.cs'   # original already in Archive/
Move-ProjectFile 'Assets\Manatee\Editor\Verification\VerifyStatic.ps1' 'Archive\LegacyEditorTools\Verification\VerifyStatic.ps1'
Remove-ProjectPath 'Assets\Manatee\Editor\Verification\TemporaryManateeRulesCheck.cs'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeObstacleAvoidance.yaml' 'Assets\Manatee\MLAgents\Configs\0_ObstacleAvoidanceDescent.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotionActivities.yaml' 'Assets\Manatee\MLAgents\Configs\1_ActivitiesSmooth.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotionActivities.Rocks.yaml' 'Assets\Manatee\MLAgents\Configs\2_ActivitiesRocks.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotionActivities.Obstacle.yaml' 'Assets\Manatee\MLAgents\Configs\3_ActivitiesObstacle.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotionActivities.Mixed.yaml' 'Assets\Manatee\MLAgents\Configs\4_ActivitiesMixed.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotion.progressive.yaml' 'Archive\LegacyConfigs\ManateeLocomotion.progressive.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotion.pursuit.yaml' 'Archive\LegacyConfigs\ManateeLocomotion.pursuit.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeLocomotionAudioVisual.yaml' 'Archive\LegacyConfigs\ManateeLocomotionAudioVisual.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeProximityAttention.yaml' 'Archive\LegacyConfigs\ManateeProximityAttention.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Configs\ManateeSwimAndGaze.yaml' 'Archive\LegacyConfigs\ManateeSwimAndGaze.yaml'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManatiMixedShowcase.onnx' 'Assets\Manatee\MLAgents\Models\ManateeActivitiesMixed01.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManateeHeadAttention.onnx' 'Archive\LegacyModels\ManateeHeadAttention.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManateeLearnedAttention.onnx' 'Archive\LegacyModels\ManateeLearnedAttention.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManateeLocomotionAudioVisual.onnx' 'Archive\LegacyModels\ManateeLocomotionAudioVisual.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManateeObstacleAvoidance.onnx' 'Archive\LegacyModels\ManateeObstacleAvoidance.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManateeSwimAndGaze.onnx' 'Archive\LegacyModels\ManateeSwimAndGaze.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManatiActividadesRevisadoVR.onnx' 'Archive\LegacyModels\ManatiActividadesRevisadoVR.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Models\ManatiRespiracionVR.onnx' 'Archive\LegacyModels\ManatiRespiracionVR.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Recovery\checkpoint.pt' 'Archive\LegacyModels\ExportRecovery\checkpoint.pt'
Move-ProjectFile 'Assets\Manatee\MLAgents\Recovery\ExportValidation.txt' 'Archive\LegacyModels\ExportRecovery\ExportValidation.txt'
Move-ProjectFile 'Assets\Manatee\MLAgents\Recovery\ManateeLocomotion-49950.onnx' 'Archive\LegacyModels\ExportRecovery\ManateeLocomotion-49950.onnx'
Move-ProjectFile 'Assets\Manatee\MLAgents\Recovery\ManateeLocomotion-49950.pt' 'Archive\LegacyModels\ExportRecovery\ManateeLocomotion-49950.pt'
Move-ProjectFile 'Assets\Manatee\MLAgents\Tools\train_swim_gaze.py' 'Archive\LegacyTools\train_swim_gaze.py'
Move-ProjectFile 'Assets\Manatee\MLAgents\Tools\verify_checkpoint_export.py' 'Archive\LegacyTools\verify_checkpoint_export.py'
Move-ProjectFile 'Assets\Manatee\Documentation\AnticipationDiagnosis.md' 'Archive\DevelopmentNotes\AnticipationDiagnosis.md'
Move-ProjectFile 'Assets\Manatee\Documentation\AuditoryAttention.md' 'Archive\DevelopmentNotes\AuditoryAttention.md'
Move-ProjectFile 'Assets\Manatee\Documentation\CompilationResults.txt' 'Archive\DevelopmentNotes\CompilationResults.txt'
Move-ProjectFile 'Assets\Manatee\Documentation\CoordinatedApproach.md' 'Archive\DevelopmentNotes\CoordinatedApproach.md'
Move-ProjectFile 'Assets\Manatee\Documentation\HeightAndPursuitTraining.md' 'Archive\DevelopmentNotes\HeightAndPursuitTraining.md'
Move-ProjectFile 'Assets\Manatee\Documentation\InspectorPreservationBefore.json' 'Archive\DevelopmentNotes\InspectorPreservationBefore.json'
Move-ProjectFile 'Assets\Manatee\Documentation\LocomotionChanges.md' 'Archive\DevelopmentNotes\LocomotionChanges.md'
Move-ProjectFile 'Assets\Manatee\Documentation\MixedApproach.md' 'Archive\DevelopmentNotes\MixedApproach.md'
Move-ProjectFile 'Assets\Manatee\Documentation\ObstacleAvoidance.md' 'Archive\DevelopmentNotes\ObstacleAvoidance.md'
Move-ProjectFile 'Assets\Manatee\Documentation\ProgressiveTraining.md' 'Archive\DevelopmentNotes\ProgressiveTraining.md'
Move-ProjectFile 'Assets\Manatee\Documentation\ProgressiveUnityVerification.log' 'Archive\DevelopmentNotes\ProgressiveUnityVerification.log'
Move-ProjectFile 'Assets\Manatee\Documentation\RearBodyVisual.md' 'Archive\DevelopmentNotes\RearBodyVisual.md'
Move-ProjectFile 'Assets\Manatee\Documentation\RewardsAndMetrics.md' 'Archive\DevelopmentNotes\RewardsAndMetrics.md'
Move-ProjectFile 'Assets\Manatee\Documentation\SpawnAndInspectorFix.md' 'Archive\DevelopmentNotes\SpawnAndInspectorFix.md'
Move-ProjectFile 'Assets\Manatee\Documentation\SpawnUnityVerification.log' 'Archive\DevelopmentNotes\SpawnUnityVerification.log'
Move-ProjectFile 'Assets\Manatee\Documentation\StaticResults.txt' 'Archive\DevelopmentNotes\StaticResults.txt'
Move-ProjectFile 'Assets\Manatee\Documentation\StraightApproach.md' 'Archive\DevelopmentNotes\StraightApproach.md'
Move-ProjectFile 'Assets\Manatee\Documentation\TargetInteractionVerification.log' 'Archive\DevelopmentNotes\TargetInteractionVerification.log'
Move-ProjectFile 'Assets\Manatee\Documentation\TrainingConfigReview.md' 'Archive\DevelopmentNotes\TrainingConfigReview.md'
Move-ProjectFile 'Assets\Manatee\Documentation\TrainingExportRecovery.md' 'Archive\DevelopmentNotes\TrainingExportRecovery.md'
Move-ProjectFile 'Assets\Manatee\Documentation\TrainingTargets.md' 'Archive\DevelopmentNotes\TrainingTargets.md'
Move-ProjectFile 'Assets\Manatee\Documentation\UnityVerification.log' 'Archive\DevelopmentNotes\UnityVerification.log'
Move-ProjectFile 'Assets\Manatee\Documentation\VisualAttention.md' 'Archive\DevelopmentNotes\VisualAttention.md'
Move-ProjectFile 'Assets\Manatee\Documentation\VRTargetInteraction.md' 'Archive\DevelopmentNotes\VRTargetInteraction.md'
Move-ProjectFile 'ManateeVR.apk' 'Builds\ManateeVR.apk'
Move-ProjectFile '.utmp\03_ManateeVR.before-experiment.unity' 'Archive\SceneBackups\03_ManateeVR.before-experiment.unity'
Move-ProjectFile '.utmp\03_ManateeVR.before-polish.unity' 'Archive\SceneBackups\03_ManateeVR.before-polish.unity'

Write-Host '2/4  Renaming art assets to English...'
Rename-Asset 'Assets\Manatee\Art\Experiment\' 'Arena del manantial.mat' 'Spring Sand.mat'
Rename-Asset 'Assets\Manatee\Art\Experiment\' 'Lecho de la laguna.asset' 'Lagoon Bed.asset'
Rename-Asset 'Assets\Manatee\Art\Experiment\' 'Madera de la laguna.mat' 'Lagoon Wood.mat'
Rename-Asset 'Assets\Manatee\Art\Experiment\' 'Superficie turquesa.mat' 'Turquoise Surface.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Agua superficial.mat' 'Surface Water.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Caliza clara.mat' 'Light Limestone.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Caliza oscura.mat' 'Dark Limestone.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Esfera ambar.mat' 'Amber Sphere.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Fondo arenoso.mat' 'Sandy Bottom.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Lámina de superficie.asset' 'Surface Sheet.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Objetivo turquesa.mat' 'Turquoise Target.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Pastos marinos.mat' 'Seagrass.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Praderas de pastos marinos.asset' 'Seagrass Meadows.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Roca de caliza.asset' 'Limestone Rock.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\' 'Senal de respiracion.mat' 'Breathing Signal.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\' 'Agua de la laguna.mat' 'Lagoon Water.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\' 'Arena y causticas.mat' 'Sand And Caustics.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\' 'Cielo de la laguna.mat' 'Lagoon Sky.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\' 'Difusión de laguna clara.mat' 'Clear Lagoon Diffusion.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\' 'Lámina de agua.asset' 'Water Sheet.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\' 'Lecho y orillas.asset' 'Bed And Banks.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Arena de siembra.mat' 'Planting Sand.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Boca rematada.asset' 'Bag Mouth.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Borde azul de lona.mat' 'Blue Canvas Trim.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Borde y asa.asset' 'Rim And Handle.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Fibra clara.mat' 'Light Fiber.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Fibra tostada.mat' 'Toasted Fiber.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Fondo tejido.asset' 'Woven Base.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Lecho irregular de siembra.asset' 'Irregular Planting Bed.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Lona abombada.asset' 'Puffed Canvas.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Lona de semillas.mat' 'Seed Canvas.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Madera de deriva.mat' 'Driftwood.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Piedra de estación.mat' 'Station Stone.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Rama erosionada.asset' 'Weathered Branch.asset'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Semillas.mat' 'Seeds.mat'
Rename-Asset 'Assets\Manatee\Art\ManateeVR\Interactions\' 'Trenzado principal.asset' 'Main Weave.asset'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'Cubos.mat' 'Cubes.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'Fragmentos de pasto.mat' 'Grass Fragments.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'mar hdri.mat' 'Sea HDRI.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'Paredes.mat' 'Walls.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'Pidras.mat' 'Rocks.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'Pidras2.mat' 'Rocks 2.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Environment\' 'Piso.mat' 'Floor.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Manatee\' 'Manati Variant 1.mat' 'Manatee Variant 1.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Manatee\' 'Manati Variant.mat' 'Manatee Variant.mat'
Rename-Asset 'Assets\Manatee\Art\Materials\Manatee\' 'Manati.mat' 'Manatee.mat'
Rename-Asset 'Assets\Manatee\Art\Models\Environment\' 'Lechuga.asset' 'Lettuce.asset'
Rename-Asset 'Assets\Manatee\Art\Models\Environment\' 'Pradera de pastoreo.asset' 'Grazing Meadow.asset'
Rename-Asset 'Assets\Manatee\Art\Textures\Environment\' 'mar hdri.exr' 'Sea HDRI.exr'
Rename-Asset 'Assets\Manatee\Art\Textures\Environment\' 'Textura.jpeg' 'Environment Texture.jpeg'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Corteza de palmera.mat' 'Palm Bark.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Frondas a la luz.mat' 'Sunlit Fronds.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Frondas en sombra.mat' 'Shaded Fronds.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Madera lavada.mat' 'Washed Wood.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Palmera de ribera.asset' 'Shore Palm.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Rama bifurcada del oeste.asset' 'West Forked Branch.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\ClearLagoon\' 'Tronco caído del este.asset' 'East Fallen Log.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Acelga - hoja esmeralda.mat' 'Chard - Emerald Leaf.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Acelga - hoja oliva.mat' 'Chard - Olive Leaf.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Acelga - nervadura frambuesa.mat' 'Chard - Raspberry Rib.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Acelga roja.asset' 'Red Chard.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Agua verde.mat' 'Green Water.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Caliza con musgo.mat' 'Mossy Limestone.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Caliza de sombra.mat' 'Shaded Limestone.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Copa de mangle - luz.mat' 'Mangrove Canopy - Light.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Copa de mangle - sombra.mat' 'Mangrove Canopy - Shade.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Copa orgánica de mangle.asset' 'Organic Mangrove Canopy.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Corteza de mangle.mat' 'Mangrove Bark.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Difusión bajo el agua.mat' 'Underwater Diffusion.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Fragmento de hoja.asset' 'Leaf Fragment.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Hojas de orilla.mat' 'Shore Leaves.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Juncos del canal.mat' 'Channel Reeds.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Lecho del canal.asset' 'Channel Bed.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Madera en agua verde.mat' 'Green Water Wood.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Pastos altos.mat' 'Tall Grass.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Pizarra del canal.mat' 'Channel Slate.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Plano de difusión.asset' 'Diffusion Plane.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Raíces de mangle 117.asset' 'Mangrove Roots 117.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Raíces de mangle 229.asset' 'Mangrove Roots 229.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Raíces de mangle 371.asset' 'Mangrove Roots 371.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Raíz arqueada del banco norte.asset' 'North Bank Arched Root.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Rama bifurcada del oeste.asset' 'West Forked Branch.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Sedimento verde.mat' 'Green Sediment.mat'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Tronco bajo del canal.asset' 'Low Channel Log.asset'
Rename-Asset 'Assets\Manatee\Art\Showcase\GreenLagoon\' 'Troncos sumergidos.mat' 'Submerged Logs.mat'

Write-Host '3/4  Deleting generated caches and emptied folders...'
Remove-ProjectPath '.utmp'
Remove-ProjectPath 'Checkpoints'
Remove-ProjectPath 'ProyectoManati_BurstDebugInformation_DoNotShip'
Remove-ProjectPath 'Assets\ML-Agents'
Remove-ProjectPath 'Assets\Manatee\Scripts\Environment'
Remove-ProjectPath 'Assets\Manatee\Scripts\Training\Evaluation'
Remove-ProjectPath 'Assets\Manatee\Scripts\Training\Scenarios'
Remove-ProjectPath 'Assets\Manatee\Editor\SceneSetup'
Remove-ProjectPath 'Assets\Manatee\Documentation'
Remove-ProjectPath 'Assets\Manatee\MLAgents\Recovery'

Write-Host '4/4  Removing empty folders under Assets/Manatee...'
Get-ChildItem -LiteralPath (Join-Path $ProjectRoot 'Assets\Manatee') -Directory -Recurse |
    Sort-Object { $_.FullName.Length } -Descending |
    Where-Object { -not (Get-ChildItem -LiteralPath $_.FullName -Force) } |
    ForEach-Object {
        if ($PSCmdlet.ShouldProcess($_.FullName, 'Delete empty folder')) {
            Remove-Item -LiteralPath $_.FullName -Force
            if (Test-Path -LiteralPath "$($_.FullName).meta") { Remove-Item -LiteralPath "$($_.FullName).meta" -Force }
        }
    }

Write-Host "Done. Moved/renamed: $moved. Already done or missing: $skipped."
Write-Host 'Open the project in Unity 6000.3.16f1 and wait for the import to finish.'
Write-Host 'Optional check: Manatee > Verify VR experiment.'
