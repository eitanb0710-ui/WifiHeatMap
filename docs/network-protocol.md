# Network protocol (stage 2)

Both the WPF client and TCP server compile the same framing and message definitions in Shared/NetworkProtocol.cs. Update both applications together; older line-based clients are not compatible.

Each connection currently carries one request and one response. Each message consists of a four-byte big-endian signed integer specifying the number of UTF-8 JSON bytes, followed by exactly those bytes. Lengths outside 1–65,536 are rejected before payload allocation. The client has a 15-second network deadline, the server has a 12-second read/write deadline and accepts at most 32 active client handlers. Incomplete/malformed frames are closed. The application service itself does not yet accept a cancellation token.

| Direction | Command | Arguments (in order) |
| --- | --- | --- |
| Client to server | LOGIN | email, password |
| Client to server | SIGNUP | name, email, password |
| Client to server | GOOGLE_AUTH | Google ID token |

Request: JSON object containing Command and Arguments (a string array).
Response: JSON object containing Success (boolean) and Code (string). Codes include OK, InvalidCredentials, EmailAlreadyExists, UseGoogleAuth, MissingParameters, MissingToken, InvalidGoogleToken, DatabaseError and UnknownCommand.

JSON preserves delimiter characters within arguments. Logs contain command names and success/failure only, not credential bodies.

**Security limitation:** TCP is not encrypted yet. TLS, secure session verification and login rate limiting are subsequent stages. Test locally using disposable credentials until TLS is implemented.
