# Optional floor-plan neural network

The model weights are not bundled. Locate the original standalone, authorized ONNX export from your local project. The [verification guide](../../docs/model-verification.md) contains Windows search commands, the provenance requirements and the real-plan evaluation procedure.

From the repository root in PowerShell (.NET 8 required):

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\install-floorplan-model.ps1 -ModelPath "C:\path\floorplan_ai.onnx" -Source "verified source URL/checkpoint" -License "verified model license" -ExportVersion "exporter and version"
```

Source, License and ExportVersion may be omitted if unknown; the local record marks them as unverified. Supply -ExpectedSha256 only with a trusted independent hash. The installer checks SHA-256, opens the model with ONNX Runtime, checks input/output names, shapes and types, and validates finite output from a synthetic inference before installing. The model must be self-contained; exports using external data need to be converted to a standalone ONNX by the original exporter. Rebuild the client afterward.

The expected interface is float RGB input image [1,3,512,512] normalized to [-1,1] with white aspect-preserving padding; output segmentation [1,44,512,512] with 21 junction, 12 room and 11 icon channels. Shape checks do not establish semantic class order or accuracy. English (United States) OCR support improves terrace/balcony label exclusion. If no model is installed, the app uses an explicitly labeled classical fallback; it is not AI. An incompatible installed model reports an error.

The architecture is described by [CubiCasa5K](https://github.com/CubiCasa/CubiCasa5k) and the [2019 paper](https://arxiv.org/abs/1904.01920). The upstream repository license is not proof of the license or origin of an arbitrary ONNX export. Do not commit weights or any private local provenance records without confirming redistribution rights. The original model remains unavailable to the repository until supplied and independently verified.
