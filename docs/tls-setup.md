# Local TLS setup (Windows / .NET 8)

From the repository root, in PowerShell, run:

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\setup-local-tls.ps1
```

The script creates a self-signed server certificate with DNS name localhost and a non-exportable private key in the current user's personal certificate store. It writes the exact SHA-256 certificate fingerprint to %LOCALAPPDATA%\WifiHeatMap\tls\server-pin.txt. It does not modify trusted root stores or put private keys in Git. Run both server and client as the same Windows user. The server listens on 127.0.0.1 by default for local development.

The client performs a TLS handshake using SslStream before sending any credentials. It checks the provisioned pin, validity period and server hostname; unknown or missing pins fail closed. Chain errors for the explicitly pinned self-signed certificate are allowed. All JSON frames are sent over SslStream; TLS 1.2 or 1.3 is required. No plaintext fallback exists. Trust is provisioned locally, not learned from the first network connection.

To replace an expired certificate intentionally, stop both apps and repeat the setup command with -Rotate. This updates the local pin; old certificates are not deleted automatically. ## Two-computer classroom LAN demonstration

Use a trusted private network. Do not forward the port to the internet. Pick a DNS name for the server's certificate (for example `wifi-server.local`). On the server, stop the apps and create a matching certificate:

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\setup-local-tls.ps1 -Rotate -ServerName wifi-server.local
$env:WIFIHEATMAP_BIND = "0.0.0.0"
$env:WIFIHEATMAP_PORT = "5000"
dotnet run --project .\WifiHeatMapServer
```

Prefer the server's actual private interface IP instead of 0.0.0.0 when available. Permit inbound TCP 5000 only on a trusted private network and only from the classroom client IP(s), using Windows Defender Firewall; do not disable the firewall. The server operator should copy only `%LOCALAPPDATA%\WifiHeatMap\tls\server-pin.txt` to the same location on the client via trusted USB or another authenticated channel and verify its fingerprint independently. Never copy the certificate's private key. Back up any existing local pin before replacing it.

On the client, replace the example IP with the actual server IP. TLS uses the configured certificate DNS identity independently of the TCP destination.

```powershell
$env:WIFIHEATMAP_HOST = "192.168.1.50"
$env:WIFIHEATMAP_TLS_NAME = "wifi-server.local"
$env:WIFIHEATMAP_PORT = "5000"
dotnet run --project .\WifiHeatMap1
```

These settings apply to processes started from that PowerShell. For Visual Studio, configure the same environment variables for the startup process or start Visual Studio from that shell. No hostname mismatch or invalid pin is bypassed. The DNS SAN is the certificate name; the TCP host may be a private IP. Use separate test accounts on two machines, then verify both can save/load their own projects and cannot access the other's projects. This scenario must be tested on real Windows computers.

To return to local development clear the environment variables; on the server regenerate the localhost certificate with `-Rotate -ServerName localhost` if necessary, and use its corresponding pin locally.


## Test
- Rebuild both applications; start server and client. Log out if auto-login opens the dashboard.
- Register and log in using a disposable account. Confirm server prints [TLS] Secure connection established: Tls12 or Tls13.
- Temporarily rename server-pin.txt while the server is running. The client should refuse to send credentials. Restore the file immediately.
- In Wireshark, use the Windows Npcap loopback adapter and filter tcp.port == 5000; confirm TLS application data rather than readable JSON, using only test credentials.

The application also validates server-side sessions and limits password attempts; see sessions.md. TLS does not replace application-level authorization.
