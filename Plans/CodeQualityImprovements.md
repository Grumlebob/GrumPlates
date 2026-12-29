# Code quality improvement backlog

This backlog starts from the accepted SonarQube baseline at `8393173bc4f580ae1dc036a533e4e47281099add`. It records reviewed follow-up work; it does not authorize implementation. Profile-specific issue keys are kept together when they represent the same source finding. Shared findings are deduplicated for planning, and profile counts are not combined.

## Prioritized work

### Q-003 — Add focused coverage for BlazorAuto authentication-management routes

- Evidence: BlazorAuto coverage report at the baseline SHA shows 0.0% for `BlazorAutoApp/Features/Login/Account/Pages/ExternalLogin.razor`, `.../Manage/Passkeys.razor`, `.../Manage/TwoFactorAuthentication.razor`, and `.../Manage/EnableAuthenticator.razor`. This is coverage evidence, not a Sonar issue key. An E2E test already visits the Passkeys route, so zero imported line coverage does not mean the route has no test at all.
- Why it matters: external-provider sign-in, passkey management, and two-factor setup are authentication-sensitive flows whose success, cancellation, and error behavior deserve direct verification.
- Proposed change: add focused component or browser tests for route entry and the relevant success, invalid-input, cancellation, and failure states in those pages. Reuse existing identity test support; do not target a percentage by excluding code.
- Behavior to preserve: current identity-provider redirects, passkey ownership checks, authenticator enrollment and reset behavior, recovery codes, and authorization boundaries.
- Verification: tests assert visible state and server-side outcomes for each changed flow; run both frontend profiles and the existing identity E2E suite where applicable.
- Effort: medium; the pages rely on authentication and browser navigation behavior.
- Dependencies: none.
- Decision: fix in a future application-quality wave.
- Acceptance: meaningful success and failure paths have behavioral tests, with coverage evidence mapped to the actual page code.

### Q-004 — Test the route-driven book modal's asynchronous and destructive paths

- Evidence: BlazorAuto risk-ranked file `BlazorAutoApp.Client/Features/Books/BookModal/BookModalHost.razor` has 443 ncloc, risk score 57.0, and 31.9% line coverage. This is file-level coverage evidence, not an issue key.
- Why it matters: the component coordinates route changes, cancellable loads, save/delete operations, confirmation, and focus behavior. Low coverage leaves those state transitions less visible during later UI changes.
- Proposed change: add focused tests for stale-load cancellation, create/edit route changes, save errors, delete confirmation/cancel, and keyboard/focus handling. Keep pure formatting and model behavior in existing unit tests.
- Behavior to preserve: current URLs, author-book versus user-book permissions, cancellation semantics, and modal accessibility behavior.
- Verification: tests assert externally visible route, modal, and operation outcomes; run BlazorAuto browser regression and both profile gates for any code change.
- Effort: medium; asynchronous route transitions and browser focus need controlled test support.
- Dependencies: none.
- Decision: fix in a future application-quality wave.
- Acceptance: high-risk modal transitions have behavior-focused tests and the component's measured coverage improves without excluding production lines.

## Reviewed findings with no immediate follow-up

| Finding | Review and decision |
|---|---|
| `python:S3516` at `Deployment/LocalSingleNode/Scripts/lib/doctor.py:46` (keys `2ae477d5-b59b-4429-88c5-0a2a1223e67a` / `54eb0af8-565a-42d6-850b-dc6f18194ce4`) | The method builds and returns a list of named checks whose boolean results depend on live host state. It does not always return the same value. Reviewed noise; no code change. |
| `csharpsquid:S2068` at `DesignTimeDbContextFactory.cs:15`, `appsettings.json:16` and `:30`, `appsettings.Docker.json:16` | Default password of the local development database and a placeholder text. Deployments inject the connection string from protected settings. |
| `python:S6418` at `Deployment/Common/Scripts/Tests/test_pin_release_payload.py:185` | A made-up lock token that the test writes to its own temporary folder. |
| `python:S1313` (20, all in deployment tests) | Private and documentation addresses used as test data. Nothing connects to them. |
| `python:S5332` at `collisions.py:147`, `audit_deployment.py:1728`, `test_public.py:97` | `http://` is text that the check looks for in the Caddy configuration. That listener is loopback-only, behind the public HTTPS proxy. |
| `python:S5332` at `setup_status.py:77`, `test_readiness.py` (4) | The address of the single-node app on the LAN, which serves plain HTTP by design. The account cookie is `Secure`, so browsers don't send it there. |
| `python:S5443` at `registry-retention-recovery.py:47`, `test_pull_release_payload.py:163` | Every app that deploys to the host shares this lock path, so one repository can't move it. `mkdir` creates it atomically, and recovery refuses links and files that others can write. The test only uses the path as text. |
| `python:S5247` at `test_account_deploy_settings.py:85` | The test renders YAML and dotenv templates, not HTML. HTML escaping would change the values. |
| `python:S8786` at `simple_yaml.py:15`, `data_protection_vault.py:20`, `generate-inventory.py:32`, `validate-vault.py:40`, `test_ci_volume_hygiene.py:18` | The input is the operator's own settings and this repository's scripts. A line with 5,000 spaces takes 0.08 s. |
| `python:S5850` at `test_target_gate.py:92`, `audit_deployment.py:2221` | The alternatives are meant as they stand: the next step, or the end of the file. |
| `python:S7519` (6) | Style only: `dict.fromkeys` gives the same result. |
| `csharpsquid:S6966` at `GrumPlates/Program.cs:82` | `app.Run()` is the last statement, so awaiting it changes nothing. |
| CodeQL `cs/user-controlled-bypass` at `ExternalLogin.razor:82`, `ExternalLogins.razor:106` | The `action` parameter only selects the callback step. Access depends on the cookie that the external provider's sign-in set; linking also requires that it was started by the same user. |
| `csharpsquid:S2245` at the retired simulator ScenarioRunner.cs:29` (keys `5e42d43c-bc21-4706-8e18-ac320bf64c56` / `5fbb4709-60cd-4a38-ae00-4de542e24da4`) | Historical finding only. P16 removed the deterministic synthetic scenario selector with the standalone simulator; no cryptographic use was involved. |
| CA1861 in `BookCoverGeometryTests.cs:23` and `UserBookcaseStateTests.cs:41/61/84` | Four per profile. Literal arrays feed one-off assertions; static fields add shared mutable test state without a useful allocation benefit. Retain test-only suggestions. |
| csharpsquid:S6966 at `UserBookcaseStateTests.cs:56` | The test cancels a fresh token source before passing the token to the stub API; no callbacks are registered. Synchronous Cancel deliberately creates an already-canceled token, so CancelAsync adds no useful behavior. |
| `javascript:S8786` at `BlazorAutoApp.React/scripts/openapi-contract.mjs:41` (key `34d0470d-6ef0-42d6-9b23-f7bd1fb49fa4`) | The expression `\n*` normalizes trailing line feeds in generated text; it is a single-character repetition rather than a nested or ambiguous backtracking pattern. Reviewed noise; no performance defect was observed. |

The SonarQube quality gate remains informational. Implement these items only through separately authorized, tested changes; do not suppress rules or exclude source just to reduce counts.
