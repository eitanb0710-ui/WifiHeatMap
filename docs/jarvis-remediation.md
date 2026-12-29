# Remediation of the 28 December 2026 JARVIS review

The supplied external assessment was generated against an older main branch. It is not a new assessment of the current version.

| Finding | Current implementation | Verification |
|---|---|---|
| Additional branches not merged | All nine development/feedback branches were integrated before these changes | Compared branch ancestry on GitHub |
| Server only authenticates | ProjectProtocol and owner-scoped ProjectRepository implement list/save/update/load/rename/delete with relational Samples and Walls | Automated smoke tests prepared; Windows run pending |
| Users cannot update/delete | Account settings, RequestRouter account commands, parameterized name/password update, deletion with FK cascade and reauthentication | SQLite SQL behavior independently exercised; WPF integration pending |
| Loopback-only | Configurable bind address, TCP host, TLS DNS name, port and database path; secure opt-in LAN instructions | Two Windows machine test pending |
| Cleartext local session | DPAPI token, server verification, expiry, replacement and revocation | Automated repository tests prepared |
| No attempt limits / email validation | Account-wide and IP-wide limits, one-second failure delay, server email/password verification | Automated limiter tests prepared |
| Replay | TLS nonce, persistent consumed Google digest | Digest tests prepared; live Google verification pending |
| Wi-Fi UI freezes | Task.Run scans, in-flight guard and stale result revision | Real hardware test pending |
| Unused files and god class | Empty/unused files removed; Dashboard split into survey/planning/project partials; RequestRouter naming updated | Further controller extraction remains a design improvement |
| Missing AI weights | Local installer, explicit classical fallback, upstream architecture/license reference | Exact local model provenance and accuracy pending; weights not redistributed |
| Outdated manual/PDF | In-app manual and PDF algorithm explanations updated | Windows PDF visual check pending |
| Project book missing structure | Hebrew Markdown and Word draft, TOC, header/footer, diagrams, requirements, 25 test scenarios, references, source appendix | Word rendered 16 pages; personal details, genuine photos and evidence remain |
| No automated build | Windows GitHub Actions workflow added plus local script | Check Actions for actual status |

The build and smoke test workflow runs on Windows; no test success is claimed until its actual result is available. The separate original school book (if hosted in Google Docs) has not been replaced because its exact link was not supplied. The repository Word draft is not a final 200–400 page school book. The supplied report's reflection, actual chronology and exam understanding require the student's honest input.
