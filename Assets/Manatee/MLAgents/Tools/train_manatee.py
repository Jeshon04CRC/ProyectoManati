"""Launch ML-Agents using its TorchScript ONNX export path.

PyTorch >= 2.9 defaults to dynamo=True, but this ML-Agents serializer was
written for the legacy exporter. The compatibility wrapper applies only to
this process. PyTorch versions with only the legacy exporter use it directly.
Pass the same arguments used with mlagents-learn, including --resume.
"""
from functools import wraps
import inspect


def configure_export():
    """Select the legacy exporter when the installed PyTorch exposes both modes."""
    import torch

    original = torch.onnx.export
    if getattr(original, "_manatee_legacy_export", False):
        return
    if "dynamo" not in inspect.signature(original).parameters:
        return

    @wraps(original)
    def legacy_export(*args, **kwargs):
        kwargs["dynamo"] = False
        return original(*args, **kwargs)

    legacy_export._manatee_legacy_export = True
    torch.onnx.export = legacy_export


if __name__ == "__main__":
    configure_export()
    from mlagents.trainers.learn import main

    print("Manatee: TorchScript ONNX export enabled.", flush=True)
    main()
