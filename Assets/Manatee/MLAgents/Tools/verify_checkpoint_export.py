"""Verify checkpoint recovery for a saved 25-observation, five-action PPO run.

The default fixture is the retained progressive locomotion run. The check
loads actor and optimizer modules strictly, re-exports to ONNX, validates
its shapes and confirms the source checkpoint hash. By default the export is
temporary. Use --output with a new directory to retain the exported files.
"""

import argparse
import hashlib
from pathlib import Path
from tempfile import TemporaryDirectory

BEHAVIOR = "ManateeLocomotion"
OBSERVATIONS = 25
ACTIONS = 5


def verify_export(run, output):
    """Load a trusted local checkpoint and verify a recovery export beside its report."""
    import onnx
    import torch
    import yaml
    from mlagents.plugins.trainer_type import register_trainer_plugins
    from mlagents.trainers.model_saver.torch_model_saver import TorchModelSaver
    from mlagents.trainers.policy.torch_policy import TorchPolicy
    from mlagents.trainers.ppo.optimizer_torch import TorchPPOOptimizer
    from mlagents.trainers.settings import RunOptions
    from mlagents.trainers.torch_entities.networks import SimpleActor
    from mlagents_envs.base_env import (
        ActionSpec, BehaviorSpec, DimensionProperty, ObservationSpec, ObservationType,
    )

    from train_manatee import configure_export

    source = run / BEHAVIOR / "checkpoint.pt"
    before = hashlib.sha256(source.read_bytes()).hexdigest()
    register_trainer_plugins()
    configuration = yaml.safe_load((run / "configuration.yaml").read_text(encoding="utf-8"))
    settings = RunOptions.from_dict(configuration).behaviors[BEHAVIOR]
    if settings.hyperparameters.shared_critic:
        raise ValueError("This verification requires a PPO run with a separate critic.")

    observation = ObservationSpec(
        (OBSERVATIONS,), (DimensionProperty.NONE,), ObservationType.DEFAULT, "VectorSensor"
    )
    spec = BehaviorSpec([observation], ActionSpec.create_continuous(ACTIONS))
    policy = TorchPolicy(0, spec, settings.network_settings, SimpleActor, {
        "conditional_sigma": False, "tanh_squash": False,
    })
    optimizer = TorchPPOOptimizer(policy, settings)
    checkpoint = torch.load(source, map_location="cpu", weights_only=True)
    modules = {**policy.get_modules(), **optimizer.get_modules()}
    if modules.keys() != checkpoint.keys():
        raise ValueError(f"Checkpoint modules differ from the expected modules: {modules.keys() ^ checkpoint.keys()}")
    for name, module in modules.items():
        if isinstance(module, torch.nn.Module):
            module.load_state_dict(checkpoint[name], strict=True)
        else:
            module.load_state_dict(checkpoint[name])

    configure_export()
    saver = TorchModelSaver(settings, str(output))
    saver.register(policy)
    saver.register(optimizer)
    step = policy.get_current_step()
    model_path, _ = saver.save_checkpoint(BEHAVIOR, step)
    model = onnx.load(model_path)
    onnx.checker.check_model(model)
    if hashlib.sha256(source.read_bytes()).hexdigest() != before:
        raise ValueError("The source checkpoint changed during verification.")

    def shapes(values):
        return {
            value.name: [dim.dim_value or dim.dim_param for dim in value.type.tensor_type.shape.dim]
            for value in values
        }

    inputs = shapes(model.graph.input)
    outputs = shapes(model.graph.output)
    if list(shape[-1] for shape in inputs.values()) != [OBSERVATIONS]:
        raise ValueError(f"Unexpected model inputs: {inputs}")
    if outputs.get("continuous_actions", [None])[-1] != ACTIONS:
        raise ValueError(f"Unexpected model outputs: {outputs}")

    report = (
        f"PASS: strict load of all policy and optimizer modules at step {step}.\n"
        "PASS: full ML-Agents save_checkpoint and legacy ONNX export.\n"
        f"PASS: ONNX checker, {OBSERVATIONS} observations and {ACTIONS} continuous actions.\n"
        f"PASS: verified the original checkpoint SHA-256: {before}\n"
        f"Inputs: {inputs}\nOutputs: {outputs}\n"
        "This check covers export. Unity inference and continued training require separate runs.\n"
    )
    (output / "ExportValidation.txt").write_text(report, encoding="utf-8")
    print(report, end="")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    project = Path(__file__).resolve().parents[4]
    parser.add_argument("--run", type=Path, default=project / "results/manatee-progressive-01")
    parser.add_argument("--output", type=Path, help="Optional new directory for the recovery files.")
    args = parser.parse_args()
    required_files = (args.run / "configuration.yaml", args.run / BEHAVIOR / "checkpoint.pt")
    for path in required_files:
        if not path.is_file():
            parser.error(f"Required run file is missing: {path}")

    if args.output is None:
        with TemporaryDirectory(prefix="manatee-export-") as directory:
            verify_export(args.run, Path(directory))
    else:
        if args.output.exists() or args.output.is_symlink():
            parser.error(f"Destination already exists: {args.output}")
        args.output.mkdir(parents=True, exist_ok=False)
        verify_export(args.run, args.output)


if __name__ == "__main__":
    main()
