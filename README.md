# BİLGE Scan

**Belgelerinizi tarayın, düzenleyin, arayın ve PDF olarak kaydedin.**
Scan, organize, search and export your documents.

BİLGE Scan is a Windows document workstation developed by PİA Teknoloji.
Free, ad-free, no required account. Documents are processed locally;
updates and optional OCR language pack downloads use the network.

> Unpublished 1.0.0 release candidate. The stable release is not yet approved. Public source: https://github.com/ebubekirpia/bilge-scan. Official product site: https://bilgescan.com.

## Yetenekler / Features

- WIA/TWAIN scanning through NAPS2.Sdk, reusable profiles, paper size,
  resolution and color options; device capabilities vary.
- Page shelf, file and clipboard import, reorder, rotate, crop, perspective
  correction, page splitting and image combination.
- PDF and image export, compression and searchable PDFs.
- Local OCR, editable text and Word output, table export to CSV/XLSX;
  optional language packs, barcode and QR recognition.
- Raster masking and blur; inspect the exported document before sharing.
- Kanat: Windows Explorer quick document/image operations.
- Light/dark and Turkish/English UI; user-controlled updates and sharing.

## Build / Derleme

Windows x64 is the supported distribution target. Install .NET 10 SDK
(see global.json). From the repository root:

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
    $env:AVALONIA_TELEMETRY_OPTOUT = "1"
    dotnet restore BilgeScan.slnx
    dotnet build BilgeScan.slnx -c Release --no-restore

A normal development build uses the native engines supplied by the pinned
NuGet dependencies. It is NOT equivalent to the hardened RC2 package.
For the exact 1.0.0 candidate Windows x64 native inputs, see docs/BUILD.md and
tools/native/ocr/README.md. Do not distribute a normal development build as an official release.
Do not test on confidential documents. Prefer an isolated Windows test
account or VM; a source build is not an official signed installer.

## Source layout

- src/BilgeScan.Core — document and scanning models/rules
- src/BilgeScan.Infrastructure — scanning, OCR, PDF, imaging, settings
- src/BilgeScan.App — Avalonia interface and workflows
- tests/ — UI, engine and security tests
- tools/ — development utilities and native input verification

## License / Lisans

Own software source: MIT, see LICENSE. Brand assets: BRANDING.md.
Third-party components: THIRD-PARTY-NOTICES.md and licenses/.
NAPS2.Sdk is LGPL-2.1-or-later. This is an independent project, not an
official NAPS2 product. No single-file/trimming/AOT distribution of the
replaceable LGPL components.

## Contributing

See CONTRIBUTING.md and SECURITY.md. See also the [Code signing policy](CODE-SIGNING.md) and [Privacy](PRIVACY.md). No confidential documents, credentials,
private logs or real customer data in reports. Public source and issue tracker: https://github.com/ebubekirpia/bilge-scan. Stable release assets remain pending approval.