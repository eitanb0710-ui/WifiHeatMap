# WiFi Heat Map

C#/.NET 8 WPF client and TCP/SQLite server for surveying wireless coverage on a floor plan, predicting signal strength, recommending router locations and exporting results.

## Run on Windows

1. Install Visual Studio with the .NET desktop development workload and .NET 8 SDK. Open `WifiHeatMap1.sln`.
2. Follow the TLS certificate setup in [TLS certificate setup](docs/tls-setup.md). Keep certificates, credentials and databases out of source control.
3. Configure both `WifiHeatMapServer` and `WifiHeatMap1` as startup projects; start the server first. Register or log in from the client.
4. Import a floor plan, choose a Wi-Fi network, calibrate the scale, collect live samples or draw walls and place a virtual router. Use the prediction, optimization and PDF export features. Save locally or under your account on the server.
5. Optional: install the compatible local ONNX model using [model instructions](WifiHeatMap1/Models/README.md). The installer now checks the actual ONNX inference interface before installing. Without it, indoor detection uses a clearly labeled classical fallback, not AI.

The server listens on loopback by default (port 5000). For a two-computer LAN demonstration, set the server's `WIFIHEATMAP_BIND`, client `WIFIHEATMAP_HOST` and `WIFIHEATMAP_TLS_NAME`; follow [secure LAN setup](docs/tls-setup.md). Existing database path is `C:\MyDatabase\users.db`; override with `WIFIHEATMAP_DB_PATH` and set `WIFIHEATMAP_PORT` on both processes as needed. Account Settings supports profile changes, password changes and account deletion.

## Test

From the repository root in PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\test-all.ps1
```

The script builds the solution and runs isolated SQLite/protocol smoke tests using temporary data. It does not test the WPF UI, Google sign-in, native Wi-Fi hardware, TLS deployment, PDF layout or model accuracy; use the manual checklist in the project book.

## Documentation

- [Project book draft (Hebrew, Word; 209 pages with code appendix)](docs/WiFiHeatMap-ProjectBook-he.docx)
- [Project book source (Markdown)](docs/project-book-he.md)
- [Full source-code appendix](docs/code-appendix.md)
- [Account management](docs/account-management.md)
- [JARVIS remediation checklist](docs/jarvis-remediation.md)
- [Verified Windows build and smoke results](docs/test-results.md)
- [Network protocol and TLS](docs/network-protocol.md)
- [Authentication, sessions and replay protection](docs/sessions.md)
- [Server project storage](docs/server-projects.md)
- [Model installation](WifiHeatMap1/Models/README.md)
- [Model verification and accuracy experiment](docs/model-verification.md)
- [Teacher feedback](https://github.com/eitanb0710-ui/WifiHeatMap/blob/main/JARVIS-feedback/report.pdf)

The recommendations are estimates, not professional RF measurements. The app is a local educational project, not an internet-ready hosting service. Real test evidence, model provenance and final school formatting remain to be completed.
