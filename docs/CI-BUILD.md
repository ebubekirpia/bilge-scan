# Windows source CI preflight

Manual unsigned source build, not official distribution. Standard Windows
runner, exact SDK 10.0.302, immutable action commits, six NuGet lock files,
read-only permissions. GitHub restore uses NuGet.org with locked mode and
normal audit behavior. Local verification used cached dependencies with audit
disabled on the command line only. No new online vulnerability audit claimed.

Build six solution projects and run 19 focused offline tests
(ProductionTrustTests, ScanProfileTests). Record source SHA and first-party
hashes in the run summary. No signing keys, cache, uploaded artifacts, release,
tag or publication; no automatic push/PR triggers.

Before dispatching in a private repository verify remaining included Actions
usage and a hard spending stop, or wait until authorized public release.
A 15-minute timeout is not a guarantee of zero cost. No paid runner or
subscription authorized.

Next gate: publicly redistributable hash-verified native archives and OCR
models, exact self-contained runtime and Velopack packaging, full regression,
provenance and SignPath approval. Never distribute this development output or
replace reviewed native release inputs with default packages. Keep the existing
signed update feed separate from Authenticode. Hosted results pending.