# Local TLS setup (Windows / .NET 8)

From the repository root, in PowerShell, run:

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\setup-local-tls.ps1
```

The script creates a self-signed server certificate with DNS name localhost and a non-exportable private key in the current user's personal certificate store. It writes the exact SHA-256 certificate fingerprint to %LOCALAPPDATA%\WifiHeatMap\tls\server-pin.txt. It does not modify trusted root stores or put private keys in Git. Run both server and client as the same Windows user. The server listens only on 127.0.0.1 for this local development configuration.

The client performs a TLS handshake using SslStream before sending any credentials. It checks the provisioned pin, validity period and server hostname; unknown or missing pins fail closed. Chain errors for the explicitly pinned self-signed certificate are allowed. All JSON frames are sent over SslStream; TLS 1.2 or 1.3 is required. No plaintext fallback exists. Trust is provisioned locally, not learned from the first network connection.

To replace an expired certificate intentionally, stop both apps and repeat the setup command with -Rotate. This updates the local pin; old certificates are not deleted automatically. A remote deployment would need a server certificate with the correct hostname and an authenticated distribution of its pin or a trusted CA, and a configurable listener address.

## Test
- Rebuild both applications; start server and client. Log out if auto-login opens the dashboard.
- Register and log in using a disposable account. Confirm server prints [TLS] Secure connection established: Tls12 or Tls13.
- Temporarily rename server-pin.txt while the server is running. The client should refuse to send credentials. Restore the file immediately.
- In Wireshark, use the Windows Npcap loopback adapter and filter tcp.port == 5000; confirm TLS application data rather than readable JSON, using only test credentials.

This protects data in transit and authenticates the server; it does not yet fix the application's local auto-login or provide account lockouts.
