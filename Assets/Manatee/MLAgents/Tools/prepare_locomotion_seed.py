"""Seed the 76-observation, eight-action joint policy from the five-action swimmer.

Run from the Unity project root. The source is the retained locomotion-only
run and the destination must be a new joint-policy run, or an explicit unused
path. Verify numerical parity before writing the new checkpoint.
"""

import argparse
from pathlib import Path

import torch
import yaml
from mlagents.plugins.trainer_type import register_trainer_plugins
from mlagents.trainers.policy.torch_policy import TorchPolicy
from mlagents.trainers.ppo.optimizer_torch import TorchPPOOptimizer
from mlagents.trainers.settings import RunOptions
from mlagents.trainers.torch_entities.networks import SimpleActor
from mlagents_envs.base_env import (
    ActionSpec, BehaviorSpec, DimensionProperty, ObservationSpec, ObservationType,
)


SOURCE_BEHAVIOR = "ManateeObstacleAvoidance"
TARGET_BEHAVIOR = "ManateeLocomotionAudioVisual"
ENCODER = "network_body._body_endoder.seq_layers."
DISTRIBUTION = "action_model._continuous_distribution."


def make_policy(observations, actions, network, seed):
    """Build the actor with the Unity sensor order expected by its checkpoint."""
    specs = [
        ObservationSpec((size,), (DimensionProperty.NONE,), ObservationType.DEFAULT, name)
        for name, size in zip(
            ("HighRays", "LowRays", "MidRays", "VectorSensor"),
            (21, 21, 21, observations),
        )
    ]
    spec = BehaviorSpec(specs, ActionSpec.create_continuous(actions))
    return TorchPolicy(seed, spec, network, SimpleActor, {
        "conditional_sigma": False, "tanh_squash": False,
    })


def transfer_actor(source, target):
    """Copy the swim action distribution into the wider joint-policy actor."""
    old = source.actor.state_dict()
    new = target.actor.state_dict()
    width = 128
    inputs = 3 * 21 + 28
    new[ENCODER + "0.weight"][:width].zero_()
    new[ENCODER + "0.weight"][:width, :inputs].copy_(old[ENCODER + "0.weight"])
    new[ENCODER + "0.bias"][:width].copy_(old[ENCODER + "0.bias"])
    new[ENCODER + "2.weight"][:width].zero_()
    new[ENCODER + "2.weight"][:width, :width].copy_(old[ENCODER + "2.weight"])
    new[ENCODER + "2.bias"][:width].copy_(old[ENCODER + "2.bias"])

    # Swish(x) - Swish(-x) = x. The extra layer preserves the original outputs.
    identity = torch.eye(width, dtype=new[ENCODER + "4.weight"].dtype)
    new[ENCODER + "4.weight"].zero_()
    new[ENCODER + "4.weight"][:width, :width].copy_(identity)
    new[ENCODER + "4.weight"][width:, :width].copy_(-identity)
    new[ENCODER + "4.bias"].zero_()
    new[DISTRIBUTION + "mu.weight"].zero_()
    new[DISTRIBUTION + "mu.weight"][:5, :width].copy_(old[DISTRIBUTION + "mu.weight"])
    new[DISTRIBUTION + "mu.weight"][:5, width:].copy_(-old[DISTRIBUTION + "mu.weight"])
    new[DISTRIBUTION + "mu.bias"][:5].copy_(old[DISTRIBUTION + "mu.bias"])
    new[DISTRIBUTION + "mu.bias"][5:].copy_(torch.tensor([0., 0., -1.]))
    new[DISTRIBUTION + "log_sigma"][:, :5].copy_(old[DISTRIBUTION + "log_sigma"])
    target.actor.load_state_dict(new, strict=True)


@torch.inference_mode()
def verify_transfer(source, target):
    """Check that the original five actions are invariant to the added inputs."""
    def distribution(actor, observations):
        encoding, _ = actor.network_body(observations)
        return actor.action_model._continuous_distribution(encoding)

    rays = [torch.rand(2048, 21) for _ in range(3)]
    locomotion = torch.rand(2048, 28) * 2 - 1
    perception = torch.rand(2048, 48) * 2 - 1
    old = distribution(source.actor, [*rays, locomotion])
    new = distribution(target.actor, [*rays, torch.cat((locomotion, perception), dim=1)])
    torch.testing.assert_close(new.mean[:, :5], old.mean, atol=5e-5, rtol=1e-5)
    torch.testing.assert_close(new.std[:, :5], old.std)
    torch.testing.assert_close(new.mean[:, 5:], torch.tensor([0., 0., -1.]).expand(2048, 3))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path("results/Descenso/DescensoMarcha01_LocomotionSolo"))
    parser.add_argument("--destination", type=Path, default=Path("results/DescensoMarcha01_SemillaActividades"))
    parser.add_argument("--config", type=Path, default=Path(__file__).parents[1] / "Configs/1_ActivitiesSmooth.yaml")
    args = parser.parse_args()
    destination = args.destination / TARGET_BEHAVIOR / "checkpoint.pt"
    if destination.exists():
        parser.error(f"{destination} already exists. Choose a new destination.")

    register_trainer_plugins()
    source_config = yaml.safe_load((args.source / "configuration.yaml").read_text(encoding="utf-8"))
    target_config = yaml.safe_load(args.config.read_text(encoding="utf-8"))
    source_settings = RunOptions.from_dict(source_config).behaviors[SOURCE_BEHAVIOR]
    target_settings = RunOptions.from_dict(target_config).behaviors[TARGET_BEHAVIOR]
    for settings, width, layers in ((source_settings, 128, 2), (target_settings, 256, 3)):
        net = settings.network_settings
        if (net.hidden_units, net.num_layers) != (width, layers) or net.normalize or net.memory:
            parser.error("Checkpoint and YAML architectures must match the transfer contract.")

    torch.manual_seed(187)
    torch.set_num_threads(1)
    source = make_policy(28, 5, source_settings.network_settings, 187)
    source_path = args.source / SOURCE_BEHAVIOR / "checkpoint.pt"
    checkpoint = torch.load(source_path, map_location="cpu", weights_only=True)
    source.actor.load_state_dict(checkpoint["Policy"], strict=True)
    target = make_policy(76, 8, target_settings.network_settings, 187)
    transfer_actor(source, target)
    verify_transfer(source, target)

    modules = {**target.get_modules(), **TorchPPOOptimizer(target, target_settings).get_modules()}
    destination.parent.mkdir(parents=True, exist_ok=True)
    stream = destination.open("xb")
    try:
        with stream:
            torch.save({name: module.state_dict() for name, module in modules.items()}, stream)
    except BaseException:
        destination.unlink()
        raise
    print(f"Compatible checkpoint prepared: {destination}")


if __name__ == "__main__":
    main()
