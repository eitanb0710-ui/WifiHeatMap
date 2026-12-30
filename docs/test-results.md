# Verified Windows build and smoke test results

Date: 29 December 2026. GitHub Actions run #2, [run record](https://github.com/eitanb0710-ui/WifiHeatMap/actions/runs/52486340125), tested commit `45b9719fe3c34cd1315480bca97f6533ba968c78`.

- Windows Release solution build: **PASS** (0 compiler warnings, 0 errors).
- Smoke tests: **PASS** (38 individual recorded checks).
- The GitHub Actions job completed successfully. There was a runner deprecation notice about Node.js 20 action versions, not a C# compiler warning.

## Actual check output

```text
PASS: reserve login attempt 0
PASS: reserve login attempt 1
PASS: reserve login attempt 2
PASS: reserve login attempt 3
PASS: reserve login attempt 4
PASS: account-wide attempt cap
PASS: account limit reset
PASS: address-wide attempt cap
PASS: UTF-8 frame round trip
PASS: oversized frame rejected
PASS: truncated frame rejected
PASS: large project frame round trip
PASS: create account
PASS: duplicate blocked
PASS: second account
PASS: session rotation
PASS: distinct session owners
PASS: first token digest accepted
PASS: replayed token digest rejected
PASS: owner-scoped list
PASS: foreign load denied
PASS: foreign update denied
PASS: foreign mutations denied
PASS: relational round trip
PASS: rename
PASS: delete
PASS: cascade deletion
PASS: profile update
PASS: account metadata round trip
PASS: stale credential update denied
PASS: password hash update
PASS: password change revokes session
PASS: new hash persisted
PASS: stale credential delete denied
PASS: delete user
PASS: account deletion cascades
PASS: other user's session intact
PASS: logout revokes session
All smoke tests passed.
```

Scope: these tests directly exercise frame handling, login attempt limiter, session repository, SQLite user/project repositories and ownership. They do not perform a live TLS connection, actual Google token exchange, Windows Wi-Fi scanning, UI interaction, LAN deployment, PDF export, AI inference or physical RSSI accuracy testing. Those require the manual test plan.

## Local ONNX compatibility result — 30 December 2026

The student recovered the local original `floorplan_ai.onnx` (69,460,382 bytes), backed it up and ran ModelCheck in the Windows project after fast-forwarding main to `2d0a20f`. The supplied console screenshot shows:

```text
PASS: model opened; float image [1,3,512,512] -> finite segmentation [1,44,512,512].
This does not establish model provenance, semantic class order or prediction accuracy.
```

**Result: PASS** for file loading, expected tensor interface and finite synthetic inference. The model is not bundled in Git. The installer subsequently completed successfully on the student's Windows PC (console screenshot, 30 December 2026). SHA-256 of the installed file: `230768638C5BE684006CBB52E1D204BD502EDA1450134256545161050B44B3FB`. Local installation and compatibility are verified; original checkpoint/export license and quantitative multi-plan evaluation remain pending.

## Original colored-plan visual retest — 30 December 2026

Student-supplied application screenshot after the property-coverage revision (`a8b111f`), showing mode “Neural network + property coverage labels”: the previously excluded dining room, both labeled terraces and the patio/pool area are now substantially included in green; upper and upper-left exterior surroundings remain red. The living and laundry areas remain substantially included. A narrow red strip and a few boundary artifacts remain. The student reported that the revised detection works well. **Visual regression: acceptable on this example.** This is qualitative evidence on one plan; manual correction use was not independently verified, optimizer output and multi-plan quantitative accuracy have not yet been measured. GitHub Windows build and smoke tests [run #26](https://github.com/eitanb0710-ui/WifiHeatMap/actions/runs/52711941669) completed successfully, including the added property-coverage regression checks.
