# Locomotion implementation and validation — 2026-10-27

## Result and architecture

The existing single-Rigidbody architecture is retained. MSwimMotor owns all movement forces, shared tail/flipper timing and the new bottom transition. MBottomContact only reports physical support. MManualDriver yields to an enabled MLocomotionAgent. Visual controllers only rotate existing bones in LateUpdate. No animation assets, extra skeletal Rigidbodies, new runtime controllers or packages were added.

Bottom locomotion is an approximation applied to the main Rigidbody. The flippers do not generate real contact forces. Reach/plant/push/recovery poses and tangential acceleration share a cycle; the two sides are half a cycle apart. Contact acquisition is delayed by 0.08 s; loss of validated support immediately stops bottom forces, while poses fade. An upward request releases walking immediately. Phase persists across ordinary mode transitions; episode reset explicitly clears it.

## Audit findings

- Actual project: Unity 6000.3.16f1, ML-Agents 4.1.0; fixed timestep 0.02 s; solver defaults 6 position / 1 velocity iterations; collision callback reuse enabled.
- Contrary to the task's historical documentation, the motor and flipper source had been reduced to swimming only. The training scene still retained serialized walking settings, axes and MBottomContact references. Restoring those field names recovers those settings.
- Only 01_LocomotionTraining contains the animal. 02_LocomotionTesting and 03_ManateeVR have no locomotion components. There is no configured animal .prefab; the model is an imported Manati.fbx instance.
- PhysicsRoot has one non-kinematic Rigidbody, mass 1, gravity off, linear damping 0, angular damping 0.05, no rotation constraints, discrete collision detection. Its Z capsule has radius 0.82, height 3.17 and center (0, 0.39, 0). Floor mask is 8 (layer 3); environment layer overrides use Floor. Global collision settings were left intact.
- Unrestricted pitch/roll previously had no restoring torque. Bounded angular stabilization now aligns with world up in water and the support normal on the bottom.
- Steering/pair assistance used to latch at the start of each flipper stroke. They now follow smoothed commands during the stroke.
- Manual input could overwrite agent commands. Manual input now yields while the local agent is enabled; disabling either owner clears its command appropriately.
- Contact records previously had no expiration. Awake-body records now expire after about two physics steps; invalid/disabled colliders and exits are rejected. Sleeping contacts are retained only while both body and support positions remain unchanged. Episode resets clear all records.
- The five tail references are distinct, with serialized amplitudes 1, 3, 5, 8, 12 degrees and phase offsets 0, .04, .08, .12, .18 radians. Left/right axes are separately serialized, including mirrored Z axes for flippers. Those assignments and values are preserved.
- The FBX stores imported animation metadata, but no clips are required by this implementation. The legacy gesture controller references Animator triggers; it is not a locomotion force owner and is unchanged. Do not attach an active Animator controller to the procedural skeleton.
- The current agent component is disabled and manual input is enabled in the training scene. BehaviorType is 2 (heuristic); merely assigning ONNX does not run inference. The scene also has maxDistance=30 and failureDistance=12, which can create immediately failing training targets. These existing training settings were not silently retuned.

## Modified files

| File | Change |
|---|---|
| Scripts/Locomotion/MSwimMotor.cs | Restored bottom Inspector fields/API; validated support transition; bounded projected motion, stopping and steering; no constant press-down force; shared support wave; smoothed visible tail effort; bounded upright torque; finite command guard; reset/disable cleanup; responsive in-stroke commands. |
| Scripts/Locomotion/MBottomContact.cs | Lower-body contact validation, stale record expiry, sleeping-body handling, reused cleanup storage. Walls and slopes beyond the configured limit do not support walking. |
| Scripts/Input/MManualDriver.cs | Agent priority, cached reference, manual commands before the motor, ownership-aware shutdown. |
| Scripts/AI/Agents/MLocomotionAgent.cs | Reject actions while disabled; clear commands on disable while preserving Agent lifecycle. Observation method, action conversion, rewards and behavior name unchanged. |
| Scripts/VisualControllers/MTailVisual.cs | Smoothed motor effort, retained traveling phase and axes, null/duplicate validation and 20-degree per-segment limit. |
| Scripts/VisualControllers/MFlipperVisual.cs | Restored walk axes/settings; independent alternating reach/plant/push/recovery; blended swim/walk pose; final quaternion shoulder/tip limits. |
| Scripts/VisualControllers/MBodyVisual.cs | Protect physical root from visual rotation; suppress velocity-driven pitch on the bottom; coherent tail/body timing; final torso pitch clamp and reference guards. |
| Scripts/VisualControllers/MGazeVisual.cs | Runtime reference guard and clamped head/neck distribution. Existing smoothed, limited anticipatory steering retained. |
| Scenes/01_LocomotionTraining.unity | Rigidbody interpolation changed from None to Interpolate. No collider dimensions, rig assignments or tuned movement fields changed. |
| Editor/MLocomotionVerification.cs | Optional audit and disposable Play Mode physics smoke tests; no test package/runtime dependency. |
| Editor/Verification/VerifyStatic.ps1 | Runnable checks of production gait methods and saved ML contract structure. |

## Inspector and scene instructions

The existing training scene needs no new assignments. Open it after scripts compile. Restored bottom fields reuse their existing serialized values:

- enableBottomWalking=true, bottomContact=existing component, speed=.35, acceleration=1.2, response=5, frequency=.4–.9 Hz, yaw=20 degrees/s.
- bottomPressDown=.5 is preserved but now caps separation damping, not a constant downward load.
- New defaults: supportEnterTime=.08, bottomTransitionResponse=5, swimUpThreshold=.15; maxAngularAcceleration=3 rad/s², uprightResponse=3, uprightDamping=2.
- New flipper limits: centerLimit=30 degrees and tipLimit=18 degrees, applied to the combined offset from rest.
- For swimming-only comparison, disable enableBottomWalking. Setting uprightResponse and uprightDamping to zero removes the added tilt stabilization. This is not an exact replay of the old dynamics.
- For manual tests, disable MLocomotionAgent and enable MManualDriver. For policy tests, enable the agent, choose Inference Only on Behavior Parameters, retain the existing ONNX, 25 observations / one stack / five continuous actions / no discrete branches. The manual driver automatically yields. For actual training, select Default and review the existing target-distance/failure-distance mismatch.
- No new bone assignment is required. Before accepting visual quality, inspect the imported rig in Unity: tail should be Bone.014–Bone.018, left center/tip Bone.006/Bone.011, right center/tip Bone.010/Bone.009. Their imported names/world axes could not be resolved by a running Editor here. The audit prints actual names, rotations and world axes when Unity can run; do not assume anatomical correctness from file IDs alone.
- Keep floor and obstacle colliders solid; only surfaces intended to support the animal should use Floor. Do not turn the capsule into a trigger. Gravity remains off for the existing underwater approximation.

## Verification actually completed

- Runtime C# compilation succeeded using Unity's bundled Roslyn 4.3.1 compiler and the project's cached Assembly-CSharp response-file references. Resulting temporary assembly: 60,928 bytes. This is a C# compile check, not a Unity asset import/build or device build.
- Editor verification C# compilation succeeded against the newly compiled runtime assembly and installed Unity Editor references. Temporary assembly: 15,360 bytes.
- VerifyStatic.ps1 passed: 20,001 samples of the actual extracted production gait methods remain bounded; all four piecewise boundaries are continuous; alternating support timing and the 25/5 serialized contract structure pass. Its minimal Mathf shim is pure math, not a simulation of Unity physics. See StaticResults.txt.
- Unity batch startup attempted twice. Both exited with code 1 immediately after selecting the project, before script compilation or executeMethod. The log provides no cause. See UnityVerification.log. No Play Mode test is claimed as passed.
- No runtime CPU/GC, Quest framerate, native collision or ONNX inference measurement was possible. New steady-state loops use cached references and existing storage; contact collections can allocate if their initial capacity of eight is exceeded. No zero-GC claim is made.

## Run the remaining checks

Run Editor/Verification/VerifyStatic.ps1 in PowerShell for the pure checks. In Unity Edit mode, use **Manatee > Verify locomotion**. Save current scene work first. The tool audits the training scene, enters Play mode, and creates a disposable local physics scene. It writes Documentation/VerificationResults.txt and exits Play mode. It does not save or retune scenes. The smoke tests cover rest, acceleration, drag slowdown, both turn signs, flat support/movement/stop, upward departure, resets, nonfinite input, wall rejection/blocking and 60 simulated seconds of repeated commands. Manual simulation keeps Unity's clock fixed within the loop, so expiry timing itself requires real-frame Play Mode testing. These tests are supplied but unexecuted in this environment.

Then test on the actual rig: slow/fast swimming, ascent/descent, gliding/restart, obstacle approaches, gentle slopes, sharp crests, mixed simultaneous contacts, disabled/destroyed ground, repeated landing/departure, and component toggles. Check frame-rate independence at 30/72/90 rendered FPS with the fixed timestep unchanged. Inspect all bone ownership, axis signs and limits visually. Measure contact jitter, peak velocity, collision penetration, per-frame CPU and GC on Quest 3 before increasing solver settings or selecting CCD.

For ONNX acceptance, run repeated identical starting states/targets with the previous model and compare arrival rate, settling speed and collision behavior. Interface compatibility is preserved; dynamics equivalence and learned bottom navigation are not established. If the model struggles, fine-tuning or ground-navigation training is a separate change.

## Remaining physical limits

The single capsule protects the body only approximately. Its coverage of the rendered mesh, flippers and tail has not been measured in a live rig. Visual extremities can penetrate terrain/rocks; there is no flipper IK, extra contact collider or true planted-flipper constraint. No collision-perfect or anatomically validated result is claimed. The current local support controller does not plan around obstacles, and neutral buoyancy means it does not seek the bottom without a downward command. Collision geometry and friction still determine whether it can move over an obstacle.

Swimming drag and stroke timing remain close to the existing baseline to reduce policy disruption; the motor does not replace the agent's target planner or add hidden target-seeking forces. Body tilt stabilization and automatic bottom locomotion change dynamics and require runtime acceptance.

API references checked: [Unity AddForce](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/rigidbody/addforce), [PhysicsScene.Simulate and Edit-mode callback limitation](https://docs.unity3d.com/es/2020.2/ScriptReference/PhysicsScene.Simulate.html).

## Follow-up: distinct bottom posture and body rotation

MFlipperVisual now has independent local Euler offsets for all four flipper bones under **Bottom resting pose**. These persist when stationary on support and fade with BottomBlend on departure. Defaults are center L=(0,-10,6), R=(0,10,-6), tip L=(0,-5,4), R=(0,5,-4) degrees relative to the saved bind pose. They are provisional rig tuning values, not measured anatomy. Recovery adds a second-axis fold (8 degrees at the shoulder, half at the tip), only outside the push interval. Existing final quaternion limits include the resting offset, recovery and stroke together. Reduce the resting offsets if they consume too much of the available joint range. Adjust each side independently if the imported axes differ. No additional assignment is needed in the existing scene.

MBodyVisual now exposes **Bottom posture and weight transfer**: Bottom Rest Pitch=-5 degrees (front raised/backward lean in VisualPivot's frame), Bottom Push Pitch=1.2, Bottom Support Roll=.9, Bottom Support Yaw=.6. The support waves drive subtle pitch/roll/yaw together; motion fades with walking strength while the supported rest pitch remains. The existing pitch/bank limits still apply. Set the four values to zero to restore the previous body treatment. These rotations are visual-only: they do not tilt the Rigidbody or relocate its collider. Check tail clearance on the actual mesh before increasing the angle.

The screenshot's repeated Bottom support header came from an attribute on a declaration containing two fields; splitting that declaration removes the repeated header.

References searched for this follow-up:
- [Photo: manatee resting on the sandy bottom](https://bucanerosdivecenter.com/chinchorro.html).
- [Photo: West Indian manatee near the seabed](https://www.robertharding.com/preview/970-13/manatee-trichechus-manatus-latirostris-florida/).
- [Journey North: flipper-tip walking and planted support](https://archive.journeynorth.org/tm/manatee/AdaptationsSkel.html).
- [FWC: flippers, vertical tail propulsion and resting behavior](https://myfwc.com/education/wildlife/manatee/facts-and-information/).

The references support distinct resting/support behavior, not an exact universal backward-lean angle. The requested five-degree lean and small secondary rotations are artistic starting values requiring live visual acceptance.

Follow-up validation: runtime C# compile passed using the installed Unity compiler and cached project references (62,464-byte temporary output). Pure production gait tests include 20,001 recovery samples, bounded output and no overlap with the push envelope. Actual rig appearance and ground clearance remain unverified in Play Mode; the earlier Unity startup failure still limits validation.

## Follow-up: softer torso and passive tail response

The supported VisualPivot pitch is now -7 degrees by default and explicitly saved in 01_LocomotionTraining. MBodyVisual adds a separate skeletal response under **Bottom torso flexibility**: 1.5 degrees of front-up torso lean, 2.5 degrees of bend/release, 1.2 degrees of lateral sway and .45 radians of delay behind the support cycle. The pitch obeys the existing Invert Bone Pitch setting and final bone limits; yaw remains within Body Turn. This gives the torso motion relative to the pivot instead of only rotating the animal as one rigid object.

MTailVisual adds **Passive bottom follow-through**: .8 degrees maximum scaling per joint, .7 radians of initial delay and .18 radians per segment, tapering toward the tip. This uses the same support timing, fades with WalkStrength and adds no propulsion. Rest poses remain unchanged; the supported posture and procedural offsets blend from those poses. No independent idle oscillator or simulated breathing was added.

The body and tail changes are visual-only and do not change actions, forces or collider geometry. Their apparent direction and tail clearance still need visual acceptance in Unity. Set Bottom Torso Lean/Flex/Sway and Bottom Follow Degrees to zero to disable the added skeletal response; set Bottom Rest Pitch back to -5 for the previous incline.

Validation: runtime scripts compiled successfully using the installed Unity Roslyn compiler and project references (temporary output 63,488 bytes). No Play Mode/visual validation is claimed for this follow-up.
