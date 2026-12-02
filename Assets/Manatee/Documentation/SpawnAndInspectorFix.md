# Full spawn box and Inspector preservation — 2026-10-29

## Root causes found

The saved scene has a box size of (78.6, 9.4, 77.9), center transform (107.5, 5, 129.5), and Use Training Stages enabled. Previously OnEpisodeBegin first sampled this box, then overwrote the result with LessonOffset, which only generates points 3–7 horizontal metres from the start. Clamping those lesson points to the box did not spread them throughout it; it could also concentrate samples on its faces. The normal BoxSample mathematics was not the cause.

Previous assistant changes directly edited scene parameters, including box dimensions, starting position, rewards and motor coefficients. Those edits become visible on reload. They must not be confused with Unity automatically reverting configured values. This change does not edit scenes, prefabs, assets, metadata, YAML settings or existing serialized parameter values.

The code audit also found MaxStep = 0 in agent Initialize, plus assignments to unassigned motor/body/contact references during initialization (EnsureReady could also be called from an Editor audit). These are now removed or replaced by separate runtime caches. Configured references keep priority. No existing configuration field was renamed or changed in type; existing FormerlySerializedAs migrations on MBodyVisual remain intact.

Manatee scripts do not contain OnValidate/Reset handlers that force coefficients, nor automatic SaveScene/SaveAssets/SetDirty calls. Visual scripts change bone poses during Play and restore their captured rest rotations, not parameter fields. ResetMotor resets commands/phases/filters, not tuning. Metrics and tail acceleration are runtime state, not tunable settings. The custom inspector only changes configuration through normal user edits. The verifier runs only when explicitly requested via its menu/session flag and does not save scenes. The project also contains the unrelated XR template XRKnob.OnValidate, which clamps its own knob fields; it does not reference the manatee and was left untouched.

## New spawn behavior

An assigned Target Spawn Box is authoritative, even if Use Training Stages is checked. Stages are still available when no box is assigned. This changes spawn selection without rewriting the stage checkbox. Legacy Min Distance, Max Distance, Target Angle and Target Height apply only to the no-box mode. approach_stage no longer restricts an assigned box.

Each candidate is uniformly sampled in local center/size coordinates and transformed to world coordinates. Uniform density is preserved by the constant-volume affine transform. Invalid candidates are rejected rather than clamped or replaced by near-agent fallback points. This gives uniform samples over the accepted volume, not necessarily equal counts in each direction when the box/obstacles are asymmetric.

New optional Inspector fields (existing values remain unchanged):

| Field | Initial value | Meaning |
| --- | --- | --- |
| Minimum Spawn Distance | 0 | Additional minimum world distance; animal overlap is still rejected |
| Maximum Spawn Distance | 0 | No upper distance limit unless set above zero |
| Maximum Spawn Height Difference | 0 | No extra height limit unless set above zero |
| Spawn Water Volume | Unassigned | Optional oriented BoxCollider defining water; when absent the spawn box must be wholly in water |
| Spawn Clearance | 0.05 m | Additional margin around the target's enclosing sphere |
| Spawn Obstacle Layers | All | Reject solid obstacles; triggers, target, volume markers and own body are excluded from this query |
| Require Clear Spawn Path | true | Reject a blocked straight corridor toward the target; no navigation planner is added |
| Spawn Sampling Attempts | 512 | Bounded rejection attempts; no invalid/near fallback on exhaustion |
| Show Spawn Gizmos / History | true | Cyan transformed volume and last 128 accepted centers in green |

The target's enclosing sphere must fit within all six transformed spawn/water planes. Spherical target colliders use scaled radius plus center offset; other collider types use a conservative bounding sphere. The physical body is checked separately regardless of obstacle mask. This intentionally excludes the thin boundary margin needed for the target to remain wholly inside water/box.

Distance limits are geometric constraints, not a learned estimate of swim time. With no max limits, a very distant target can still be too difficult to reach before the configured timeout. The code does not infer water from a material, prove arbitrary path connectivity, or guarantee reachability within the episode budget. Use a correctly placed water box and optional distance/height limits when needed; no hidden speed-derived radius is imposed.

If no candidate survives, the episode pauses, commands are stopped and the Console/Inspector shows the failure. Adjust the invalid configuration and restart Play. It does not fabricate a close target or farm failure/reset episodes. Moving targets choose valid waypoints and check swept segments; they stop/retry if blocked. These are target controls only; animal movement stays force-based.

## Inspector preservation

The current configuration is the source of truth. No motor/reward/visual defaults were retuned. MaxStep is now honored instead of forced to zero; the current saved scene already has MaxStep zero, so its effective setting is unchanged. Motor.Body and agent.Motor expose runtime resolution without filling serialized body/motor fields; configured public fields remain available with their existing names. Internal consumers were updated to use these accessors; visual formulas and physics coefficients are unchanged.

The audit snapshot InspectorPreservationBefore.json records SHA256 hashes of 1,103 existing serialized files across Assets. After edits/compilation they were byte-for-byte unchanged. This establishes that this change did not overwrite saved Inspector settings. It cannot recover values previously overwritten in earlier turns or unsaved Play Mode edits. Unity normally discards Inspector edits made only in Play when leaving Play; save intended configuration in Edit Mode.

## Verification and use

- Production BoxSample method: 12,000 seeded samples, full positive/negative coverage in all axes and centered means: PASS.
- Existing math checks and 25 observation / 5 action contract: PASS.
- Runtime and Editor C# compilation with installed Unity Roslyn: PASS.
- Added Unity tests: rotated/scaled/offset box containment of full target spheres; full-volume coverage even with stages enabled; 100 episode resets/10,000 target-motion steps; blocked volume and impossible distance rejection; preservation of all public declared agent settings and MaxStep across initialization/reset. These tests compile but have not run to completion here.
- Unity batch exited with code 1 during startup before executeMethod. SpawnUnityVerification.log does not identify a definitive cause for this attempt. Consequently physical collision tests and actual scene reload/recompile/Play transition behavior are NOT certified. In Unity, outside Play, use Manatee > Verify locomotion, then inspect Documentation/VerificationResults.txt. Also save your scene, reload it, enter/exit Play, and verify your chosen Inspector values.

In the agent Inspector, the new status explicitly says Full box when active. Turn on Scene Gizmos to see accumulated distribution over episodes. Targets can only appear below/behind if valid parts of the configured box actually extend there. The saved start is Y=1.12; the box extends Y=0.3–9.7 before clearance. That leaves much less room below than above; this was intentionally NOT altered.

The attached anticipatory-tracking specification remains the training context. Local target direction plus distance already encode 3D displacement, alongside local velocity, vertical command and stroke state. This patch fixes distribution and configuration persistence without changing the ONNX contract, rewards, decision period, PPO YAML or swimming dynamics. Wider sampling requires policy evaluation/further training; it does not alter an already exported ONNX. Do not resume a run expecting curriculum difficulty to progress with a box: the box now explicitly takes priority.
