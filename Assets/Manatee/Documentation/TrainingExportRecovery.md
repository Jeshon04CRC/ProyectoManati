# Recovery from the ONNX export failure at step 50,000

Observed environment: Python 3.10.12, ML-Agents 1.1.0, PyTorch 2.14.1+cpu, ONNX 1.15.0. The failure was ModuleNotFoundError: onnxscript inside the dynamo exporter when ML-Agents attempted its periodic export. It was not triggered by the negative reward.

ML-Agents' installed ModelSerializer calls torch.onnx.export without selecting dynamo. This PyTorch defaults to dynamo=True, whereas this ML-Agents serializer uses the legacy dynamic_axes export path. The local launcher MLAgents/Tools/train_manatee.py explicitly selects dynamo=False in its own process. It delegates all trainer arguments to the original ML-Agents CLI. No installed package was edited or upgraded. This is a version-specific compatibility workaround, not a recommendation to use the legacy exporter for new general PyTorch projects.

Verified recovery:
- Original results/manatee-capture-01/ManateeLocomotion/checkpoint.pt loads at step 49950.
- All policy and optimizer modules load, with strict state matching for torch modules.
- ML-Agents save_checkpoint succeeds with the launcher setting, producing a recovery PT and ONNX.
- onnx.checker passes; ONNX exposes obs_0 [batch,25] and continuous_actions [batch,5].
- Source checkpoint SHA256 was identical before and after the test.
- Recovery copies and ExportValidation.txt are in Assets/Manatee/MLAgents/Recovery.
- Continued learning and Unity inference have not been tested in this recovery operation.

To resume, first leave Unity out of Play Mode. In Anaconda Prompt:

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python "Assets\Manatee\MLAgents\Tools\train_manatee.py" "Assets\Manatee\MLAgents\Configs\ManateeLocomotion.yaml" --run-id=manatee-capture-01 --resume
```

Wait for the trainer to ask for Play, then start the scene with Behavior Type=Default and MLocomotionAgent enabled. Use this launcher for future starts/resumes in this environment; plain mlagents-learn still uses the incompatible default exporter. Do not use --force or replace the original results folder. Ctrl+C once remains the normal way to stop and save.

The saved run configuration records time_scale=20. Resume uses the YAML/CLI settings passed now, so if the current YAML has time_scale=1 it will run more slowly. This does not mean the recovery lost the weights. Keep the model architecture and observation/action contract unchanged when resuming.

Mean Reward=-7.095 at one reporting window is not enough evidence to judge convergence. Review Manatee/Success and per-episode outcomes over time after resuming.

Reference: https://docs.pytorch.org/docs/stable/onnx (dynamo defaults to True from PyTorch 2.9; dynamic_axes is used with dynamo=False).
