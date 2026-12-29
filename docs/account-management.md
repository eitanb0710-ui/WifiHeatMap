# Account management

Account Settings opens from the dashboard. The authenticated session determines account ID. No account ID or email is accepted from the client as an authorization claim.

- GET_ACCOUNT returns display name, email and whether Google manages the credential.
- UPDATE_PROFILE changes the display name with a parameterized UPDATE.
- CHANGE_PASSWORD requires the current password, runs the same attempt limiter as login, uses BCrypt for the new password and invalidates existing sessions in the same SQL transaction. The client returns to login.
- DELETE_ACCOUNT requires the current password or a fresh validated Google assertion for that account. The database enables foreign keys, so deletion cascades to Sessions, Projects, Samples and Walls. A deletion confirmation is displayed; local project files are retained.
- Email changes and password resets are not implemented (they require a verified email recovery workflow). Federated passwords remain managed by Google.
- An already valid bearer token can still perform ordinary account actions such as editing the display name. Protect the device and log out on shared computers.

Use only disposable accounts to test deletion. Test a wrong password, successful password change, sign-in with the old password (rejected), and sign-in with the new password. Test account deletion after saving a disposable project and verify the old session and project access fail. Test Google reauthorization on Windows before relying on it.
