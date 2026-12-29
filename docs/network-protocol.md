# Network protocol (stages 2–5)

Both the WPF client and TCP server compile the same framing and message definitions in Shared/NetworkProtocol.cs. Update both applications together; older line-based clients are not compatible.

Each connection intentionally carries one command for simple isolation and fresh TLS/nonce validation; this trades handshake overhead for a bounded connection lifetime. Multiple separate connections can run concurrently; project transfers can include an additional payload frame. Each message consists of a four-byte big-endian signed integer specifying the number of UTF-8 JSON bytes, followed by exactly those bytes. Lengths outside 1–65,536 are rejected before payload allocation. The client has a 15-second network deadline, the server has a 12-second read/write deadline and accepts at most 32 active client handlers. Incomplete/malformed frames are closed. The application service itself does not yet accept a cancellation token.

| Direction | Command | Arguments (in order) |
| --- | --- | --- |
| Client to server | LOGIN | email, password |
| Client to server | SIGNUP | name, email, password |
| Client to server | GOOGLE_AUTH | Google ID token |
| Client to server | VERIFY_SESSION | session token |
| Client to server | LOGOUT | session token |
| Client to server | GET_ACCOUNT | session token |
| Client to server | UPDATE_PROFILE | session token, display name |
| Client to server | CHANGE_PASSWORD | session token, current password, new password |
| Client to server | DELETE_ACCOUNT | session token, current password or fresh Google ID token |
| Client to server | LIST_PROJECTS | session token |
| Client to server | SAVE_PROJECT | session token, name |
| Client to server | UPDATE_PROJECT | session token, project ID, name |
| Client to server | LOAD_PROJECT | session token, project ID |
| Client to server | RENAME_PROJECT | session token, project ID, name |
| Client to server | DELETE_PROJECT | session token, project ID |

After TLS the server sends a fresh JSON challenge containing Nonce. The client includes it in the single request; mismatches are rejected. Request: JSON object containing Command, Arguments (a string array), and Nonce.
Response: JSON object containing Success (boolean), Code (string), and optional Token (successful LOGIN or GOOGLE_AUTH), Projects, ProjectId, AccountName, AccountEmail and GoogleAccount. GET_ACCOUNT returns account metadata only; password hashes are never transmitted. Password changes revoke the session and account deletion cascades to owned data. The client must reauthenticate for destructive changes. Codes include OK, InvalidCredentials, EmailAlreadyExists, UseGoogleAuth, MissingParameters, MissingToken, InvalidGoogleToken, DatabaseError and UnknownCommand.

JSON preserves delimiter characters within arguments. Logs contain command names and success/failure only, not credential bodies.

**Transport security:** All frames now travel over authenticated TLS (1.2 or 1.3). See [TLS setup](tls-setup.md). See [session security](sessions.md) for the token storage, nonce and login limits. Validated Google ID-token re-use is rejected using stored token digests; Google sign-in requires a live integration test.

See [server project storage](server-projects.md) for the authenticated two-phase upload/download frame format and limits.
