"""Train the historical seven-action swim and gaze policy with a custom PPO actor.

The actor loads the bundled swim and head ONNX weights, freezes swimming and
learns neck motion. This trainer requires the legacy ManateeLearnedAttention
behavior and its three ray inputs and 64-value vector. Use train_manatee.py
with the current 76-value joint behavior.
"""
from pathlib import Path
import sys

import onnx
from onnx import numpy_helper
from mlagents import plugins
from mlagents.torch_utils import nn, torch
from mlagents.trainers.policy.torch_policy import TorchPolicy
from mlagents.trainers.ppo.trainer import PPOTrainer
from mlagents.trainers.ppo.optimizer_torch import PPOSettings
from mlagents.trainers.torch_entities.distributions import GaussianDistInstance
from mlagents.trainers.torch_entities.networks import SimpleActor

from train_manatee import configure_export

ROOT = Path(__file__).resolve().parents[2]
BEHAVIOR = "ManateeLearnedAttention"
TRAINER = "manatee_ppo"
SLOTS = 8


class VisualChoice(nn.Module):
    """Shared scores over visible observations and an explicit rest option."""
    def __init__(self):
        super().__init__()
        self.score = nn.Linear(3, 1)
        self.rest = nn.Parameter(torch.zeros(1))

    def logits(self, slots, angles):
        travel = (slots[:, :, 2:] - angles.unsqueeze(1)).abs().mean(dim=2, keepdim=True)
        features = torch.cat((slots[:, :, :2], travel), dim=2)
        scores = self.score(features).squeeze(2)
        return torch.cat((scores, scores[:, :1] * 0 + self.rest), dim=1)

    def forward(self, slots, angles):
        weights = torch.softmax(self.logits(slots, angles) * 16, dim=1)[:, :SLOTS].unsqueeze(2)
        evidence = torch.cat((slots[:, :, :1], slots[:, :, 2:]), dim=2)
        return (evidence * weights).sum(dim=1)

    def learn_choices(self):
        # Exact expected bandit reward over all nine possible actions. Labels
        # are confined to training. Slot permutation and quantity vary per sample.
        opt = torch.optim.Adam(self.parameters(), lr=.08)
        # Small batches run faster on a single CPU thread; restore the PPO setting.
        previous_threads = torch.get_num_threads()
        try:
            torch.set_num_threads(1)
            self._optimize_choices(opt)
        finally:
            torch.set_num_threads(previous_threads)

    def _optimize_choices(self, opt):
        with torch.random.fork_rng(devices=[]):
            torch.manual_seed(9817)
            for iteration in range(2400):
                batch = 256
                priority = torch.randint(-10, 16, (batch, SLOTS))
                visible = torch.rand(batch, SLOTS) < torch.rand(batch, 1)
                offsets = torch.rand(batch, SLOTS, 2) * 2 - 1
                angles = torch.rand(batch, 2) * 2 - 1
                scaled = priority / (10 + priority.abs())
                slots = torch.cat((visible.unsqueeze(2), scaled.unsqueeze(2), offsets), dim=2) * visible.unsqueeze(2)
                best = priority.masked_fill(~visible, -100).max(dim=1, keepdim=True).values
                eligible = visible & (priority == best)
                travel = (offsets - angles.unsqueeze(1)).abs().mean(dim=2)
                least = travel.masked_fill(~eligible, 10).min(dim=1, keepdim=True).values
                reward = torch.cat((eligible & (travel <= least), ~visible.any(dim=1, keepdim=True)), dim=1)
                temperature = 1 + 15 * iteration / 2399
                prob = torch.softmax(self.logits(slots, angles) * temperature, dim=1)
                loss = -(prob * reward).sum(dim=1).mean()
                opt.zero_grad()
                loss.backward()
                opt.step()


def pretrained_layers(path):
    """Reconstruct the exported mean network and read the trained log deviation."""
    tensors = {v.name: torch.from_numpy(numpy_helper.to_array(v).copy())
               for v in onnx.load(path).graph.initializer}
    layers = []
    output = "action_model._continuous_distribution.mu"
    for key in ("network_body._body_endoder.seq_layers.0", "network_body._body_endoder.seq_layers.2", output):
        w = tensors[key + ".weight"]
        linear = nn.Linear(w.shape[1], w.shape[0])
        linear.load_state_dict({"weight": w, "bias": tensors[key + ".bias"]})
        layers.append(linear)
        if key != output:
            layers.append(nn.SiLU())
    return nn.Sequential(*layers), tensors["action_model._continuous_distribution.log_sigma"]


class SwimGazeBody(nn.Module):
    """Combine the frozen motor branch with a trainable gaze branch and visual choice."""
    memory_size = 0

    def __init__(self):
        super().__init__()
        self.swim, _ = pretrained_layers(ROOT / "MLAgents/Models/ManateeObstacleAvoidance.onnx")
        self.swim.requires_grad_(False)
        self.gaze, gaze_sigma = pretrained_layers(ROOT / "MLAgents/Models/ManateeHeadAttention.onnx")
        self.choice = VisualChoice()
        self.choice.learn_choices()
        self.register_buffer("initial_gaze_sigma", gaze_sigma, persistent=False)
        # The neck can learn to anticipate a swimming turn. Its input never
        # feeds back into propulsion. Zero initialization preserves the trained gaze.
        self.swim_to_gaze = nn.Linear(5, 7, bias=False)
        nn.init.zeros_(self.swim_to_gaze.weight)

    def forward(self, inputs, memories=None, sequence_length=1):
        body_state = torch.cat([*inputs[:3], inputs[3][:, :28]], dim=1)
        swim = self.swim(body_state)
        slots = inputs[3][:, 28:60].reshape(-1, SLOTS, 4)
        neck = inputs[3][:, 60:]
        attended = self.choice(slots, neck[:, :2])
        gaze_state = torch.cat((attended, neck), dim=1) + self.swim_to_gaze(torch.clamp(swim, -3, 3) / 3)
        return torch.cat((swim, self.gaze(gaze_state)), dim=1), None

    def update_normalization(self, buffer):
        pass  # All inputs already follow the scaling of the pretrained models.


class GazeExploration(GaussianDistInstance):
    """Only neck actions are sampled. Frozen motor channels have zero log probability."""
    def sample(self):
        gaze = self.mean[:, 5:]
        return torch.cat((self.mean[:, :5], gaze + torch.randn_like(gaze) * self.std), dim=1)

    def log_prob(self, value):
        gaze = GaussianDistInstance(self.mean[:, 5:], self.std)
        return torch.cat((torch.zeros_like(value[:, :5]), gaze.log_prob(value[:, 5:])), dim=1)

    def entropy(self):
        return GaussianDistInstance(self.mean[:, 5:], self.std).entropy()


class ActionDistribution(nn.Module):
    """Fit exploration scale for the two gaze actions."""
    def __init__(self, initial_log_sigma):
        super().__init__()
        self.log_sigma = nn.Parameter(initial_log_sigma)

    def forward(self, means):
        return GazeExploration(means, (means[:, 5:] * 0 + self.log_sigma).exp())


class SwimGazeActor(SimpleActor):
    """Expose the legacy inference contract through the ML-Agents actor API."""
    def __init__(self, observation_specs, network_settings, action_spec):
        if [s.shape for s in observation_specs] != [(21,), (21,), (21,), (64,)] or action_spec.continuous_size != 7 or action_spec.discrete_size:
            raise ValueError("Expected three ray sensors, 64 vector observations and seven continuous actions.")
        if network_settings.normalize or network_settings.memory:
            raise ValueError("The original swim model uses scaled inputs and no memory.")
        super().__init__(observation_specs, network_settings, action_spec)
        self.network_body = SwimGazeBody()
        self.action_model._continuous_distribution = ActionDistribution(self.network_body.initial_gaze_sigma.clone())


class SwimGazePPO(PPOTrainer):
    """Use the decomposed actor with a separate trainable PPO critic."""
    def create_policy(self, parsed_behavior_id, behavior_spec):
        if parsed_behavior_id.brain_name != BEHAVIOR or self.shared_critic:
            raise ValueError(f"Use {BEHAVIOR} with a separate PPO critic.")
        return TorchPolicy(self.seed, behavior_spec, self.trainer_settings.network_settings, SwimGazeActor, {})


def export_initial():
    """Export the initial legacy actor to ManateeLearnedAttention.onnx."""
    from mlagents_envs.base_env import ActionSpec, BehaviorSpec, DimensionProperty, ObservationSpec, ObservationType
    from mlagents.trainers.settings import NetworkSettings
    from mlagents.trainers.torch_entities.model_serialization import ModelSerializer
    specs = [ObservationSpec((n,), (DimensionProperty.NONE,), ObservationType.DEFAULT, name)
             for n, name in zip((21, 21, 21, 64), ("HighRays", "LowRays", "MidRays", "VectorSensor"))]
    policy = TorchPolicy(187, BehaviorSpec(specs, ActionSpec.create_continuous(7)), NetworkSettings(), SwimGazeActor, {})
    ModelSerializer(policy).export_policy_model(str(ROOT / "MLAgents/Models" / BEHAVIOR))


if __name__ == "__main__":
    configure_export()
    if sys.argv[1:] == ["--export-initial"]:
        export_initial()
    else:
        from mlagents.trainers.learn import main
        plugins.all_trainer_types[TRAINER] = SwimGazePPO
        plugins.all_trainer_settings[TRAINER] = PPOSettings
        main()
