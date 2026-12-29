# Server-side project storage (stage 5)

The dashboard's Server Projects dialog provides save, list, open, overwrite, rename and delete. Local .wifimap open/save remains independent. Projects remain on the local TCP/SQLite server (not a public cloud service).

## Relational database
- Projects: Id (PK), UserId (FK to Users), Name, MetadataJson (including calibration, network information, router and base64 floor plan), UpdatedAt.
- Samples: ProjectId (FK), Ordinal, X, Y, Rssi.
- Walls: ProjectId (FK), Ordinal, X1, Y1, X2, Y2, Material, Attenuation.
- The latter tables use (ProjectId, Ordinal) as primary key. Cascading deletes remove dependent rows. Save and overwrite use transactions so failed writes do not leave partial projects. Load reconstructs the existing WiFiHeatMapProject JSON from normalized rows.

Every command requires a valid server-issued token. The server derives the owner ID from Sessions; the client never supplies an owner ID. LIST, LOAD, UPDATE, RENAME and DELETE are filtered by owner. Non-owned IDs return NotFound. All SQL user data is parameterized.

## Transfer protocol
After authenticated TLS and a fresh nonce, ordinary command envelopes are still limited to 64 KiB. SAVE/UPDATE receive a Ready control response only after session validation and a transfer slot is available. Client then transmits a single length-prefixed raw UTF-8 JSON project payload, maximum 8 MiB. The server rechecks the session and returns a final response containing the new/existing ProjectId. LOAD sends OK followed by one such payload. LIST sends project summaries in the normal response. At most four large transfers run together; maximum 20 projects per account and 80 characters per name. Embedded base64 string is additionally limited to 7 million characters. Local files still support larger floor plans.

## Windows acceptance tests
1. Start server, log in, load a small floor plan, draw walls, calibrate, and optionally record an RSSI sample.
2. Server Projects → Save current as new. Close and reopen the app, open Server Projects and load the saved map. Verify floor plan, scale, materials, samples, router and selected workspace.
3. Change a wall, overwrite selected, open again and verify the modification. Rename the project, refresh, and verify its new name. Delete it and verify it disappears.
4. Save a second project under account A; log out and sign in as account B. Confirm the list is separate. A valid session for B cannot load, update or delete A's ID.
5. Verify the local Open Project and Save Project buttons still work. Test large maps using local files.
6. Check the Projects, Samples and Walls tables in users.db; confirm normalized measurements and foreign-key cascade on deletion. Do not delete real data during testing.

Source review and a local SQLite owner-filter/RETURNING/cascade smoke test were performed. The WPF application and integrated native .NET SQLite provider must still be built and run on Windows.
