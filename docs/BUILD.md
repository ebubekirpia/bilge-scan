# Build and native input notes

## Development

Use .NET 10 SDK and NuGet.org. Windows x64 is the supported release platform.
Restore and build the solution in a clean checkout. The test projects use
xUnit v3; direct runner invocation is useful if VSTest stalls. Do not enable
tests requiring real owner documents, Outlook, physical scanners or network
fixtures unless explicitly in a disposable test environment.

    dotnet build BilgeScan.slnx -c Release
    dotnet test BilgeScan.slnx -c Release --no-build

These commands test the development build, not the hardened binary package.
A source build may use different assembly version metadata; official releases
supply their version separately.

## RC2 native engines

The source snapshot records the exact expected Windows x64 native inputs:
Tesseract 5.5.5 and PDFium 161.0.8206.0. See
tools/windows/native-win-x64.lock.json for archive/file SHA-256 and source
references; tools/native/ocr/README.md for the archived recipe.

After obtaining the original archives with matching hashes:

    powershell -NoProfile -ExecutionPolicy RemoteSigned -File tools/windows/p036-native-cache.ps1 -TesseractZip <archive> -PdfiumTgz <archive>

The isolated RC2 packaging procedure also needs verified OCR language models,
native notice files, exact release version inputs and the final production
trust audit. These release artifacts are not all included in this source
candidate; the locally retained OCR build archive must be made available
before claiming public release reproducibility. No signing private key is
required to build the source. Never embed one or use the official updater
identity to distribute an independent fork. The public verification key is
intentionally present in the source; it is not a signing credential.

Public build and binary redistribution readiness are separate from source
build success. Native archive availability, license/notice completeness,
physical TWAIN and fresh Windows compatibility, and Authenticode remain
separate release gates.
## P048 1.0.0 candidate
P047R1 native security backport and updated lock; self-contained .NET 10.0.16. The earlier CI rehearsal is historical, not the final package. Use locked RID restore and the exact native inputs. Keep test TEMP/TMP paths short on Windows; long-path GDI+ failures were observed. Clean installation, signed update manifest, Authenticode and public native input availability remain distinct approval gates.


### Public native build inputs (P053)
Pinned archives, OCR data and license, corresponding NAPS2 source archive, and SHA-256 inventory: https://github.com/ebubekirpia/bilge-scan/tree/ab320e029605b99bd9da53c9639c36df31ac0cad . Download the exact files and verify the recorded hashes before packaging. Hosting these inputs does not publish the stable application or certify a reproducible build.
