# Optional floor-plan neural network

The model is not bundled. Use the existing licensed/exported CubiCasa-compatible ONNX model from your local project, not an arbitrary download. From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\install-floorplan-model.ps1 -ModelPath "C:\path\floorplan_ai.onnx"
```

The expected model has input image [1,3,512,512] (float RGB, normalized to [-1,1], white aspect-preserving padding), output segmentation [1,44,512,512] (21 junction, 12 room, 11 icon channels). The client checks output dimensions; compatibility and indoor/outdoor accuracy must be verified on real plans. Supply any external ONNX data file required by your export separately. English (United States) OCR support improves terrace/balcony label exclusion. If no model is installed, the previous flood-fill method is used and explicitly labeled classical fallback; it is not AI and may misclassify terraces. An installed but incompatible model reports an error rather than quietly replacing it.

Do not commit model weights unless you have permission to redistribute them and have checked their license.
