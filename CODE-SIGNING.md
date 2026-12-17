# Code signing policy

Status: preparation for trusted Windows code signing. SignPath Foundation is
the intended free provider; no acceptance, certificate, sponsorship or signed
release is claimed. Current RC1 beta and RC2 local candidate do not have
BILGE Scan Authenticode signatures.

## Responsibility and approvals
Repository owner and intended release approver: Ebubekir Simsek (GitHub:
ebubekirpia), PIA Teknoloji. The owner is responsible for maintainership and
for approving release commits, reviews and signing requests. External
contributions require owner review before acceptance. Any additional human
author, reviewer or approver must be explicitly designated and use MFA.
Automation/AI assistants may prepare code or evidence but may not act as
human signing approvers. Verify owner MFA on GitHub and SignPath before
enrollment; do not claim verification without evidence.

## Build and signing sequence
Review the exact source commit, dependency locks, native and OCR input hashes,
license and vulnerability findings, tests and artifact metadata. Build in a
verifiable CI environment, using immutable action commits. Before a signing
request, compare source and build provenance. Sign permitted first-party
artifacts and approved installer artifacts only; do not re-sign upstream
libraries or executables as our own. Configure product and version metadata
restrictions and the supported Velopack signing sequence with the provider.
Every signing request requires explicit human release approval. Validate
Authenticode trust, timestamps and final package hashes independently.
Generate the existing PIA-signed update manifest only after the final package
bytes are fixed. Never put signing secrets into source, logs or public CI.
Use the official distribution channel only after acceptance tests.
Do not bypass Windows security warnings or imply immediate SmartScreen trust.

## Privacy
See PRIVACY.md. No mandatory account, ad tracking or active usage-statistics
client. Do not enable optional telemetry without separate review and a real
user opt-in. Before a signed release, verify installation disclosure, user
choices, Explorer/shortcut changes and uninstall behavior. The source CI
preflight does not sign or deploy.

Provider credit will be added to the homepage and download/release pages
only after acceptance. Current status is unsigned; all provider-specific
configuration and hosted signing remain pending.