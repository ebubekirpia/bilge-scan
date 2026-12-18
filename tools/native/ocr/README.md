# Windows x64 native engine inputs (P036)

The Windows x64 distribution uses the exact binaries and license texts listed in
tools/windows/native-win-x64.lock.json. The managed NuGet NAPS2 wrappers remain
unchanged. This is not an assertion that all native dependencies are free of
vulnerabilities.

Tesseract 5.5.5: source tag 5.5.5, upstream commit
4292f6890aa86ef64eba32090358f40f69dd6d28. The archived workflow in this directory
records the actual Windows build recipe (trailing blank line normalized); vcpkg, the UTF-8 manifest, the static
triplet, versions and output hashes are pinned or recorded. The original build
artifact is retained locally by the release manager. The artifact should be made
available to public builders through the later public-source release process.
A fresh workflow run is not assumed to be byte-for-byte reproducible.

PDFium: upstream bblanchon/pdfium-binaries chromium/8206, win-x64 archive,
non-V8/non-XFA; its archive and DLL SHA-256 are pinned. Its upstream LICENSE and
all 18 supplied license files are preserved. The OCR archive supplies all 10
runtime dependency copyright texts. Archive verification and matching each of
31 locked file hashes were performed against fresh extractions.

Prepare a local cache from the two original archives using
tools/windows/p036-native-cache.ps1. See docs/BUILD.md for the remaining isolated
win-x64 package. The build fails closed if native inputs or hashes differ.
The x86 TWAIN worker is retained but physical TWAIN compatibility must be
validated separately. The two binaries and their notices are copied to the final
package, not replaced in the global NuGet cache.

Public source release, native dependency advisory coverage, Windows compatibility
and code signing are separate release gates. Do not represent the manifest
signature as an Authenticode signature.
## P047R1 / 1.0.0 candidate
The lock now pins the security-backported archive. See p047r1/ for patch, exact build metadata and portfiles. Original P036 recipe is historical. Public native input archive and SHA-256 inventory: https://github.com/ebubekirpia/bilge-scan/tree/ab320e029605b99bd9da53c9639c36df31ac0cad . The six exact public input downloads were verified in P053; use only the pinned archive and do not silently substitute a different build.
