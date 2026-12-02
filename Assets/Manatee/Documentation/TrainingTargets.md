# Training targets: spawn volume and pursuit

Implemented in MLocomotionAgent; no additional runtime controller or changes to the 25 observations / five continuous action meanings.

## Inspector setup

The existing 01_LocomotionTraining scene now contains **TrainingTargetSpawnBox**, already assigned to the agent's **Target Spawn Box**. It is a separate root object at (109.9, 1.4, 135.5), initially 6 x .8 x 6 metres. Move/rotate the object and edit BoxCollider Center/Size or its Transform scale. A cyan wireframe is drawn with Scene Gizmos enabled. The collider is deliberately disabled (and configured as a trigger) because it defines a sampling volume, not a physical obstacle. It can stay disabled; sampling uses its center/size and transform, not Collider.bounds.

Place the volume entirely in accessible water. Sampling is uniform inside the oriented volume, including its height; it does not check terrain, rocks or a route to the sampled point. The box contains the target's center, not its full rendered radius. Keep it fixed during an episode. Targets move along straight segments between random interior waypoints, so they remain inside a fixed rotated/scaled box. Direction changes at waypoints; there is no target navigation or obstacle avoidance.

On MLocomotionAgent:

- **Moving Target Probability**: default .35, meaning 35% of episodes are selected as chase episodes. Set 0 for all stationary or 1 for all moving. Selection happens once at episode reset.
- **Moving Target Speed**: default .35 world metres/second. Zero at episode start makes the episode stationary. Start below the manatee's attainable swimming speed; Max Forward Speed is only a motor reference, not a guaranteed achieved speed. A too-fast target need not be catchable. On the bottom the current speed reference is .35, so use a lower target speed for bottom-only pursuit.
- **Capture**: touching the target collider now ends either type of episode immediately with Capture Reward (default +10). Moving Capture Hold is obsolete and hidden. See RewardsAndMetrics.md.
- **Success Radius** is only the proximity fallback when no usable target collider exists. Success Speed and Hold Duration are obsolete and hidden.
- The old distance/angle/height sampling remains available by clearing Target Spawn Box. Moving episodes require a box. Legacy distance fields do not constrain box sampling.
- Failure Distance becomes a minimum safety boundary in box mode; the effective bound expands with box position/size so a distant valid spawn does not fail immediately. Episode Seconds remains the timeout, and large boxes may require more time.

The scene's prior control mode is preserved: the agent component remains disabled and the manual driver remains enabled. **Enable MLocomotionAgent to run target episodes.** Manual input then yields automatically. For PPO training set Behavior Parameters > Behavior Type to **Default** and connect the trainer. For the deterministic pursuit demonstration use **Heuristic Only** (the saved scene currently has this behavior mode). For testing an ONNX use **Inference Only** with the existing model.

## Pursuit and learning

Heuristic mode requests additional forward effort and cadence while chasing, within the existing action range and physical motor limits, and accounts for target vertical velocity. It still reduces forward effort for large heading errors. No direct body velocity assignment or hidden physical speed boost was added.

PPO/inference actions are not overridden: the policy must learn to increase effort/cadence to catch moving targets. Capture and progress rewards support that training objective. The old ONNX still has the same interface but has not been validated on this pursuit task. With the preserved single observation stack and no explicit target-velocity observation, the policy sees current target direction/distance, not a supplied velocity vector; predictive interception is limited and may require a separately versioned observation/retraining change later. The heuristic has internal access to target velocity; this is not added to the PPO observations.

Progress reward compares body movement against the previous target position before advancing the target. Thus target motion alone does not give the agent free progress or penalties. Episode resets clear measured target velocity and choose a new location, movement mode and waypoint. Disabling the agent stops its target updates.

## Verification

Runtime scripts and the Editor verifier compile with the installed Unity Roslyn compiler and project references. Existing gait/25-observation/five-action structural checks passed. Scene IDs are unique and the new volume references resolve in serialized text.

Added tests to Manatee > Verify locomotion: 100 episode resets and 10,000 target motion steps in a rotated, nonuniformly scaled box; speed limit and containment; probability 0/1; zero-speed stationary episodes; missing-box fallback. Those tests require Unity and have not been executed here. Native Play Mode, capture behavior, actual attainable speed and PPO training performance remain unverified (the earlier batch startup failure prevented Unity execution).

