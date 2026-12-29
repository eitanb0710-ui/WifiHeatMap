# Session security and authentication

- Password authentication takes place only on the TLS-protected server. Successful authentication creates a 256-bit random token, represented as 64 hexadecimal characters.
- SQLite Sessions stores the SHA-256 hash, user ID and seven-day expiry, not the actual token. The existing Users table is retained.
- One active session per account: a new login atomically replaces the previous token. Subsequent protected operations must resolve the user ID using SessionRepository.GetUserIdAsync.
- The WPF client saves the token using Windows DPAPI (CurrentUser) in LocalAppData, and verifies it over TLS before opening the dashboard automatically. Legacy email files are ignored. Logout deletes the local token and revokes the matching server token; offline logout cannot confirm server revocation.
- Server sends a fresh random nonce for each TLS connection; the single request must echo it. This rejects replay of a previous request on a different connection. A stolen valid session or unused Google bearer token could still be used by someone who possesses it; nonce checking is not proof-of-possession. Validated Google ID-token digests are now consumed once in SQLite until the token expiry plus five minutes; the client attempts a token refresh when a cached ID token has already been consumed.
- Password signup requires at least 8 characters and no more than 72 UTF-8 bytes. Login supports existing shorter passwords.
- Each normalized email has five reserved attempts per five-minute window; successful password login resets the account counter. A separate address-wide limit permits 30 attempts in five minutes. Invalid credentials trigger a one-second delay. Counters are stored in memory and reset on server restart. The limiter protects password login and password-based account reauthentication, not all possible abuse of registration or Google authentication.
- TLS network deadlines and connection limits remain active; database and identity service work isn't canceled automatically.

## Test plan (Windows)
1. Use an existing or disposable account; confirm login, restart both apps, then confirm server receives VERIFY_SESSION.
2. Stop server and restart client: dashboard must not open from a saved token.
3. Log in again and explicitly log out: server logs LOGOUT and the next launch shows login.
4. With a disposable account, submit wrong password five times, then confirm next attempt returns Locked. Restart test server or wait five minutes.
5. Verify registration accepts delimiter characters and rejects passwords shorter than eight characters.
6. Inspect Sessions table using SQLite tooling: token hashes and expiries only, never plaintext token values.
7. Google sign-in, if configured, must issue a session for a Google-created account; existing password accounts are not automatically linked.
