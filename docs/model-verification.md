# Floor-plan AI verification and provenance

## What is known

The app uses ONNX Runtime 1.20.1, preprocessing a floor-plan image to float RGB [1,3,512,512], padding white, normalizing to [-1,1], and reading the named output segmentation [1,44,512,512]. The expected class order is the CubiCasa-style 21 junction, 12 room and 11 icon channels. The room classifier excludes background, outdoor, wall and railing, groups the probabilities of all interior classes (combined >= 0.55, peak >= 0.15, wall probability < 0.40), excludes manually drawn walls and reconciles English indoor/outdoor labels within bounded regions when available. The optimizer uses the resulting mask; the classical fallback is explicitly labeled and is not AI.

The upstream architecture is described in [CubiCasa5K](https://github.com/CubiCasa/CubiCasa5k) and [Kalervo et al. (2019)](https://arxiv.org/abs/1904.01920). An export of that model is not automatically licensed for redistribution or even compatible. No actual model file is present in the repository as of the assessment. The model must be supplied from the original local project or an independently verified, authorized source. Do not claim pretrained weights have been installed until this step has happened.

## Locate the original file on Windows

Run the following in Developer PowerShell. The first command searches Visual Studio repositories; the second checks the user's Documents folder if necessary.

```powershell
Get-ChildItem "$HOME\source\repos" -Filter floorplan_ai.onnx -File -Recurse -ErrorAction SilentlyContinue | Select-Object FullName,Length
Get-ChildItem "$HOME\Documents" -Filter *.onnx -File -Recurse -ErrorAction SilentlyContinue | Select-Object FullName,Length
```

Do not upload private folders or unrelated models; select the original standalone floor-plan export. If the model refers to separate external data, contact its exporter for a self-contained ONNX export and provenance. Do not download arbitrary similarly named files.

## Install and check compatibility

From the repository root, in PowerShell with .NET 8 installed:

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\install-floorplan-model.ps1 -ModelPath "C:\path\floorplan_ai.onnx" -Source "verified source URL/checkpoint" -License "verified model license" -ExportVersion "exporter and version"
```

The installer verifies SHA-256 (optionally against an independently known hash), loads the model, checks names/types/shapes, runs a synthetic input through inference and checks finite outputs. Only then does it install the file. It writes a local, ignored provenance record. Rebuild and run the WPF app. A passed compatibility check is not proof of semantic class order or classification accuracy. Unknown source/license values must remain explicitly unknown.

To recheck an installed model:

```powershell
dotnet run --project tools/ModelCheck/ModelCheck.csproj -- WifiHeatMap1/Models/floorplan_ai.onnx
```

## Real-plan accuracy experiment (not yet performed)

Use at least three authorized, de-identified floor plans with diverse geometries, including a balcony or terrace. Mark indoor reference areas independently before seeing the prediction. For each plan select at least 10 indoor and 10 outdoor test points, including near-wall and balcony locations. Avoid selecting only easy points. Record the model hash, OCR language availability, plan alias and screenshot of the mask. Run both the model and classical fallback under the same conditions; remove or move the model temporarily only in a local test clone and rebuild before the fallback test.

| Metric | Definition |
|---|---|
| True indoor (TP) | Reference indoor and mask indoor |
| False indoor (FP) | Reference outdoor but mask indoor |
| True outdoor (TN) | Reference outdoor and mask excluded |
| False outdoor (FN) | Reference indoor but mask excluded |
| Indoor precision | TP / (TP + FP) |
| Indoor recall | TP / (TP + FN) |
| Indoor IoU (point-based) | TP / (TP + FP + FN) |
| Router placement | Is recommended point in reference indoor area and not on a wall? |

If a denominator is zero, report N/A. Record both results and failures; do not infer a global accuracy percentage from three plans. Ground-truth indoor/outdoor points must be chosen independently of output. Report how many outdoor points were accepted (especially terraces). Repeat with English OCR enabled, if available, and note any difference. This is a small educational validation, not professional RF certification.

| Plan alias | Mode | TP | FP | TN | FN | Router indoor? | Evidence |
|---|---|---:|---:|---:|---:|---|---|
| A | ONNX | — | — | — | — | Pending | Pending |
| A | Classical | — | — | — | — | Pending | Pending |
| B | ONNX | — | — | — | — | Pending | Pending |
| B | Classical | — | — | — | — | Pending | Pending |
| C | ONNX | — | — | — | — | Pending | Pending |
| C | Classical | — | — | — | — | Pending | Pending |

## Model provenance record

Record original download/repository/checkpoint URL, name and version, export procedure and opset if known, license of the actual weights and exported file, SHA-256 and size, expected class order, date and compatibility outcome. Keep private local paths and personal floor plans out of Git. The installer writes a local record; include a sanitized copy or the verified fields in the school submission only after they are known.

Status: compatibility passed on the student's Windows PC; real-plan evaluation and provenance remain pending.

## Local ONNX compatibility result — 30 December 2026

The student recovered the local original `floorplan_ai.onnx` (69,460,382 bytes), backed it up and ran ModelCheck in the Windows project after fast-forwarding main to `2d0a20f`. The supplied console screenshot shows:

```text
PASS: model opened; float image [1,3,512,512] -> finite segmentation [1,44,512,512].
This does not establish model provenance, semantic class order or prediction accuracy.
```

**Result: PASS** for file loading, expected tensor interface and finite synthetic inference. The model is not bundled in Git. The installer subsequently completed successfully on the student's Windows PC (console screenshot, 30 December 2026). SHA-256 of the installed file: `230768638C5BE684006CBB52E1D204BD502EDA1450134256545161050B44B3FB`. Local installation and compatibility are verified; original checkpoint/export license, application mask and real-plan evaluation remain pending.

## Colored floor-plan regression — 30 December 2026

The initial client screenshot confirmed real application inference and OCR, but the mask wrongly excluded the living room, laundry, and most of the dining room, and left furniture-shaped holes in other rooms. This is an observed functional failure, not a successful accuracy result. The revised pipeline groups indoor subtype probabilities, rejects uniform uncertainty, uses wall-bounded OCR regions for positive and negative labels, and avoids flooding across conflicting or edge-connected labels. The user can also include or exclude polygons in the review window, undo corrections, and select **Use this mask**. The same reviewed mask is used by router optimization until a planning edit invalidates the revision. Corrections are session-only, not stored with the project. They are not evidence of raw AI accuracy. Manual wall strokes remain excluded.

Retest the same colored plan with no manual corrections first; compare the living room, laundry, dining room, terrace, patio and other rooms. Then test correction polygons independently. Record the green/red output and candidate position. Model accuracy after the revision is unverified pending this retest.

## Property coverage refinement — user requirement, 30 December 2026

The second real-plan screenshot showed that living and laundry recovered but dining remained largely red. The target changed: patios, terraces, balconies, courtyards, porches and decks are intended coverage areas, just like indoor rooms. The neural classifier still identifies interior evidence; post-processing repairs bounded gaps between supported room segments and uses explicit amenity OCR labels and nearby building evidence to infer an open, usable property envelope. Landscaping and unrelated exterior are not automatically included. The model does not contain cadastral boundaries: verify the green/red outline, and correct ambiguous edges using the include/exclude coverage polygons before optimizing. All green receiver samples have equal weight; the same mask also permits candidate router positions subject to manual wall clearance. The new automatic property boundary is a heuristic, not a verified survey; retest the original plan and measure real-plan performance before claiming accuracy.

## Original colored-plan visual retest — 30 December 2026

Student-supplied application screenshot after the property-coverage revision (`a8b111f`), showing mode “Neural network + property coverage labels”: the previously excluded dining room, both labeled terraces and the patio/pool area are now substantially included in green; upper and upper-left exterior surroundings remain red. The living and laundry areas remain substantially included. A narrow red strip and a few boundary artifacts remain. The student reported that the revised detection works well. **Visual regression: acceptable on this example.** This is qualitative evidence on one plan; manual correction use was not independently verified, optimizer output and multi-plan quantitative accuracy have not yet been measured. GitHub Windows build and smoke tests [run #26](https://github.com/eitanb0710-ui/WifiHeatMap/actions/runs/52711941669) completed successfully, including the added property-coverage regression checks.
