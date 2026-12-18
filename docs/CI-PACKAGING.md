# Unsigned packaging rehearsal

This script is the local/CI-ready packaging step for the curated source.
It creates only a separate CIReview package identity/channel under ignored
artifacts; never installs, signs, uploads or accesses signing keys.
It pins .NET SDK 10.0.302, runtime 10.0.16, Velopack 1.2.161, three RID
lock files and the native/model inputs. The prior 10.0.10 rehearsal is historical. P048 uses 10.0.16.

Run from a clean checkout on Windows after obtaining approved, exact input
archives and the two OCR models plus their license:

    powershell -NoProfile -ExecutionPolicy RemoteSigned -File tools/windows/ci-package-review.ps1 -TesseractZip <archive> -PdfiumTgz <archive> -OcrInputDirectory <directory> -VpkToolDirectory <directory>

Vpk must already be installed locally at 1.2.161. No global install.
The optional OfflineNugetSource parameter is for cached local verification
only, and disables NuGet audit on that restore. Normal CI uses locked online
restore and default audit. Output includes SHA-256 inventory and archive
verification; PDB and createdump omissions are recorded, not hidden.
No clean-machine install or SmartScreen success is implied.

Hosted Actions remains manual source preflight only until legally
redistributable native inputs are accessible with pinned digests. Do not
upload local archives or add secrets simply to make the workflow run.
Next: native corresponding-source and license clearance, public source
approval, hardened runtime patch review, hosted build, SignPath policy,
real signed package and clean Windows install/update validation.
## Stable candidate recipe
tools/windows/p048-stable-candidate.ps1 is the prepared local stable recipe; it requires a clean committed source checkout and the exact patched inputs. The P048 candidate was built via equivalent local commands before a source commit. Both revised script files passed PowerShell syntax parsing; standalone execution is NOT_TESTED. Do not bypass script policy. No signing, deployment or installation is performed.
