# Remediation of the 28 December 2026 JARVIS review

The supplied external assessment was generated against an older main branch. It is not a new assessment of the current version.

| Finding | Current implementation | Verification |
|---|---|---|
| Additional branches not merged | All nine development/feedback branches were integrated before these changes | Compared branch ancestry on GitHub |
| Server only authenticates | ProjectProtocol and owner-scoped ProjectRepository implement list/save/update/load/rename/delete with relational Samples and Walls | Windows smoke tests passed; live UI integration pending |
| Users cannot update/delete | Account settings, RequestRouter account commands, parameterized name/password update, deletion with FK cascade and reauthentication | SQLite SQL behavior independently exercised; WPF integration pending |
| Loopback-only | Configurable bind address, TCP host, TLS DNS name, port and database path; secure opt-in LAN instructions | Two Windows machine test pending |
| Cleartext local session | DPAPI token, server verification, expiry, replacement and revocation | Windows repository tests passed |
| No attempt limits / email validation | Account-wide and IP-wide limits, one-second failure delay, server email/password verification | Windows limiter tests passed |
| Replay | TLS nonce, persistent consumed Google digest | Digest tests passed; live Google verification pending |
| Wi-Fi UI freezes | Task.Run scans, in-flight guard and stale result revision | Real hardware test pending |
| Unused files and god class | Empty/unused files removed; Dashboard split into survey/planning/project partials; RequestRouter naming updated | Further controller extraction remains a design improvement |
| Missing AI weights | Installer runs a named-input/output and finite inference check; explicit classical fallback; provenance and accuracy procedure | Original model recovered locally (69,460,382 bytes); Windows ModelCheck inference PASS 30 Dec; colored-plan mask failed semantic review, revised grouping/OCR and manual review workflow committed; original plan visual retest accepted by student 30 Dec; quantitative accuracy and export license pending; weights not redistributed |
| Outdated manual/PDF | In-app manual and PDF algorithm explanations updated | Windows PDF visual check pending |
| Project book missing structure | Hebrew Markdown and 209-page Word draft including full source appendix (rendered 30 Dec), TOC, header/footer, diagrams, requirements, 25 test scenarios, references, source appendix, detailed algorithm walkthrough and evidence checklist | Personal details, genuine screenshots, personal reflection and manual evidence remain |
| No automated build | Windows GitHub Actions workflow added plus local script | Windows build and smoke tests passed, including added property-coverage regression checks in run #26 |

Windows workflow run #2 passed with zero compiler warnings/errors and 38 recorded successful checks: [verification](test-results.md). The GitHub Hebrew book is the selected master. The expanded Word draft was rendered at 209 pages including the full code listing; it is not yet submission-ready until the student's real evidence and personal sections are completed. Windows workflow run #15 passed including the ModelCheck build; The recovered local weights subsequently passed ModelCheck synthetic inference on 30 Dec; this does not establish semantic accuracy or provenance. The supplied report's reflection, actual chronology and exam understanding require the student's honest input.
