# 1.0.0 source candidate notice supplement

The inventory below retains the historical NuGet component attributions.
The 1.0.0 Windows x64 isolated package replaces the native Tesseract executable
with 5.5.5 and PDFium DLL with 161.0.8206.0; see
tools/windows/native-win-x64.lock.json, tools/native/ocr/README.md, and
licenses/native-tesseract-5.5.5/ and licenses/native-pdfium-161.0.8206.0/
for the exact pinned notices. Normal development builds still use their
NuGet-supplied engines. This distinction is intentional.
Public artwork permissions are documented in BRANDING.md. Exact public native build inputs and the retained NAPS2 corresponding-source archive: https://github.com/ebubekirpia/bilge-scan/tree/ab320e029605b99bd9da53c9639c36df31ac0cad . All six public input downloads were SHA-256 verified during P053. The application NuGet metadata inventory and copied package-provided notices are preserved under licenses/NuGet-application-inventory.json and licenses/nuget/. No blanket claim of license or vulnerability audit
completion is made.

---

# Bilge Scan — Third-Party Notices / Üçüncü Taraf Bildirimleri

Bilge Scan is licensed under the MIT License (see `LICENSE`). It is distributed together with the third-party components listed below, each under its own license. Full license texts are in the `licenses` folder next to this file.

Bilge Scan MIT lisanslıdır. Aşağıdaki üçüncü taraf bileşenlerle birlikte dağıtılır; her biri kendi lisansına tabidir. Tam lisans metinleri bu dosyanın yanındaki `licenses` klasöründedir.

Versions verified on 2026-12-07 against the package metadata (`.nuspec`) and the license files shipped inside each package. Regenerate the inventory with `tools/licenses/list_packages.py`.

---

## 1. NAPS2.Sdk — GNU LGPL 2.1 or later

Bilge Scan uses the scanning library **NAPS2.Sdk** through its official NuGet packages. Bilge Scan is an independent project and is **not affiliated with or endorsed by the NAPS2 project**. No code from the NAPS2 application (GPL) is included.

Bilge Scan, NAPS2.Sdk tarama kütüphanesini resmi NuGet paketleri üzerinden kullanır. Bilge Scan bağımsız bir projedir; NAPS2 projesiyle bağlantılı değildir. NAPS2 uygulamasının (GPL) kodu kullanılmamıştır.

| Component | Version | License |
|---|---|---|
| NAPS2.Sdk | 1.6.1 | LGPL-2.1-or-later |
| NAPS2.Images | 1.6.1 | LGPL-2.1-or-later |
| NAPS2.Internals | 1.6.1 | LGPL-2.1-or-later |
| NAPS2.Escl | 1.6.1 | LGPL-2.1-or-later |
| NAPS2.Images.Gdi | 1.6.1 | LGPL-2.1-or-later (Windows image context / Windows görüntü bağlamı) |
| NAPS2.Sdk.Worker.Win32 (`NAPS2.Worker.exe`) | 1.6.1 | LGPL-2.1-or-later (32-bit TWAIN worker / 32-bit TWAIN yardımcı süreci) |

Copyright 2009-2026 NAPS2 Contributors — https://www.github.com/cyanfish/naps2/

**Corresponding source code / Karşılık gelen kaynak kod.** The NAPS2.Sdk 1.6.1 binaries report source revision `c6c762214293097c522fc1b7656f106fbb66a7f2`. The corresponding source code is available at: https://github.com/cyanfish/naps2/tree/c6c762214293097c522fc1b7656f106fbb66a7f2 On request we will also provide a copy of this source code; contact PİA Teknoloji via the project's issue tracker.

**Replacing the library / Kütüphaneyi değiştirme.** The LGPL components are shipped as separate, unmodified DLL files (`NAPS2.Sdk.dll`, `NAPS2.Images.dll`, `NAPS2.Internals.dll`, `NAPS2.Escl.dll`, `NAPS2.Images.Gdi.dll`, `NAPS2.Sdk.Worker.Win32.dll`) and the separate worker executable `NAPS2.Worker.exe`. They are not merged, trimmed, compiled ahead-of-time or embedded in a single-file executable, so you may replace them with a modified, interface-compatible version. You may also modify Bilge Scan itself and reverse-engineer it for debugging such modifications; Bilge Scan's own MIT license already permits this.

Full text: `licenses/NAPS2.Sdk-LGPL-2.1-or-later.txt`

---

## 2. Components used by NAPS2.Sdk

| Component | Version | License | Copyright / Source |
|---|---|---|---|
| NAPS2.Wia | 2.0.3 | MIT | Copyright 2018-2023 Ben Olden-Cooligan — https://github.com/cyanfish/naps2-wia |
| NAPS2.NTwain | 1.0.1 | MIT | Ben Olden-Cooligan (fork of NTwain) — https://github.com/cyanfish/ntwain |
| NAPS2.PdfSharp | 1.0.2 | MIT | Copyright (c) 2005-2007 empira Software GmbH; modified work Copyright (c) 2016 David Dunscombe — `licenses/PdfSharp-MIT.txt` |
| NAPS2.Mdns | 1.0.1 | MIT | Ben Olden-Cooligan (fork of net-mdns) — https://github.com/cyanfish/net-mdns |
| Makaretu.Dns | 2.0.1 | MIT | Copyright (c) 2018 Richard Schneider — `licenses/Makaretu.Dns-MIT.txt` (license not declared in the package; verified in the upstream repository) |
| GrpcDotNetNamedPipes | 3.1.0 | Apache-2.0 | Ben Olden-Cooligan — https://github.com/cyanfish/grpc-dotnet-namedpipes |
| Grpc.Core.Api | 2.67.0 | Apache-2.0 | Copyright 2019 The gRPC Authors |
| Google.Protobuf | 3.29.3 | BSD-3-Clause | Copyright 2015, Google Inc. — https://github.com/protocolbuffers/protobuf |
| SharpZipLib | 1.4.2 | MIT | Copyright © 2000-2022 SharpZipLib Contributors |
| SixLabors.Fonts | 1.0.1 | Apache-2.0 | Copyright © Six Labors |
| ZXing.Net | 0.16.11 | Apache-2.0 | Michael Jahn — https://github.com/micjahn/ZXing.Net/ |
| SimpleBase | 1.3.1 | Apache-2.0 | Copyright 2014-2017 Sedat Kapanoglu |
| StandardSocketsHttpHandler | 2.2.0.10 | MIT | Tal Aloni |
| System.Drawing.Common | 9.0.3 | MIT | Copyright (c) .NET Foundation and Contributors (used by NAPS2.Images.Gdi on Windows) |
| Microsoft.Win32.SystemEvents | 9.0.3 | MIT | Copyright (c) .NET Foundation and Contributors |
| NAPS2.Pdfium.Binaries (P004: PDF import / PDF içe aktarma) | 1.3.0 | Apache-2.0 | Copyright 2023 Ben Olden-Cooligan — https://github.com/cyanfish/naps2-pdfium |
| NAPS2.Tesseract.Binaries (P005: OCR) | 1.5.0 | Apache-2.0 | Tesseract OCR Authors (listesi `licenses/Tesseract-AUTHORS.txt`) — Tesseract 5.5.4, değiştirilmemiş `tesseract.exe` |
| Leptonica (Tesseract ile birlikte gelen `tesseract.exe` içine gömülü; OCR görüntü işleme) | as shipped in NAPS2.Tesseract.Binaries 1.5.0 | BSD-2-Clause | Copyright (C) 2001 Leptonica / Dan Bloomberg — `licenses/Leptonica-BSD-2-Clause.txt` |
| GIFLIB (embedded in Windows x64 Tesseract, verified by --version) | 6.1.3 | MIT | Upstream COPYING: https://sourceforge.net/p/giflib/code/ci/6.1.3/tree/COPYING ; licenses/GIFLIB-6.1.3-MIT.txt |
| libtiff 4.7.2, libjpeg-turbo, zlib, OpenJPEG, libpng 1.6.x, libwebp, liblzma (statically linked into `tesseract.exe`; identified from strings in the binary, P007A-R1) | as shipped in NAPS2.Tesseract.Binaries 1.5.0 | libtiff licence; IJG/BSD-3-Clause/zlib; zlib; BSD-2-Clause; PNG Reference Library License; BSD-3-Clause; public domain/0BSD | see `licenses/Tesseract-THIRD-PARTY-NOTICES.txt` (texts in `pdfium-THIRD-PARTY-NOTICES.txt`, `HarfBuzzSharp-THIRD-PARTY-NOTICES.txt`, `libwebp-BSD-3-Clause.txt`); not cross-checked against the NAPS2 build repository (it publishes no notice list) |
| tessdata_fast `tur`, `eng` (P005: OCR dil verisi) | as downloaded | Apache-2.0 | Tesseract OCR Authors — `licenses/tessdata_fast-LICENSE.txt` |
| tessdata_fast optional deu, fra, spa, ita, rus, ara (on-demand OCR packs) | 4.1.0 / 65727574dfcd264acbb0c3e07860e4e9e9b22185 | Apache-2.0 | Tesseract OCR Authors - https://github.com/tesseract-ocr/tessdata_fast ; verified by SHA-256 on installation; existing tessdata_fast license applies |
| Inno Setup (yalnızca Windows kurulum programının derleyicisi ve kurulum modülü; uygulamanın içinde yer almaz) | 7.1.1 | Inno Setup License (ücretsiz; ticari kullanım dahil, telif bildirimi korunur) | Copyright (C) 1997-2026 Jordan Russell; Portions Copyright (C) 2000-2026 Martijn Laan — https://jrsoftware.org/isinfo.php |
| PDFium native library (`pdfium.dll`, unmodified, built by bblanchon/pdfium-binaries) | as shipped in 1.3.0 | BSD-3-Clause, with bundled FreeType (FTL), libjpeg-turbo (IJG/BSD-3-Clause/zlib), libpng, zlib, Little CMS (MIT), OpenJPEG (BSD-2-Clause), LibTIFF, AGG 2.3, Abseil (Apache-2.0) | Copyright 2014 The PDFium Authors and others — full texts: `licenses/pdfium-THIRD-PARTY-NOTICES.txt` |

Apache License 2.0 full text: `licenses/Apache-2.0.txt`

---

## 3. User interface

| Component | Version | License | Copyright / Source |
|---|---|---|---|
| Avalonia (Avalonia, Desktop, Skia, Win32, Native, X11, FreeDesktop, HarfBuzz, Themes.Fluent, Fonts.Inter, Remote.Protocol) | 12.2.1 | MIT | Copyright (c) AvaloniaUI OÜ — `licenses/Avalonia-MIT.txt` |
| Avalonia.Angle.Windows.Natives (ANGLE) | 2.1.27548.20260419 | BSD-3-Clause | Copyright 2018 The ANGLE Project Authors — `licenses/ANGLE-BSD-3-Clause.txt` |
| SkiaSharp (+ native assets) | 3.119.4 | MIT | Microsoft — `licenses/SkiaSharp-MIT.txt`; bundled Skia and other native code: `licenses/SkiaSharp-THIRD-PARTY-NOTICES.txt` |
| HarfBuzzSharp (+ native assets) | 8.3.1.3 | MIT | Microsoft — `licenses/HarfBuzzSharp-MIT.txt`; bundled HarfBuzz: `licenses/HarfBuzzSharp-THIRD-PARTY-NOTICES.txt` |
| MicroCom.Runtime | 0.11.7 | MIT | Copyright 2021 © Nikita Tsukanov |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Tom Deseyn |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | Microsoft — `licenses/CommunityToolkit.Mvvm-MIT.txt`, `licenses/CommunityToolkit.Mvvm-ThirdPartyNotices.txt` |
| Microsoft.Extensions.* , System.* support packages | 10.0.10 / 4.6.2 | MIT | Microsoft / .NET Foundation |
| .NET runtime (self-contained Windows packages: daily package, Beta installer and portable ZIP) | 10.0 | MIT | Copyright (c) .NET Foundation and Contributors — `licenses/dotnet-runtime-LICENSE.txt`, `licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt` (copied at publish time from the exact Microsoft.NETCore.App runtime pack used; older packages: `dotnet-runtime-ThirdPartyNotices.txt`) |

### Installer and automatic updates / Kurulum ve otomatik güncelleme (P008A)

| Component | Version | License | Copyright / Source |
|---|---|---|---|
| Velopack (library `Velopack.dll`; `Update.exe`, `Setup.exe` and the portable launcher produced by `vpk` 1.2.161 and shipped in the installer/portable packages) | 1.2.161 | MIT | Copyright © 2021 Caelan Sayler; Copyright © 2024 Velopack Ltd. — `licenses/Velopack-MIT.txt`, https://github.com/velopack/velopack |
| Rust crates statically linked into Velopack's `Update.exe` / `Setup.exe` (273 crates incl. zstd C library 1.5.7) | per crate | MIT, Apache-2.0, BSD-2/3-Clause, ISC, Zlib, Unicode-3.0, CDLA-Permissive-2.0, Unlicense (permissive option elected where dual-licensed) | Full list and license texts: `licenses/Velopack-Rust-THIRD-PARTY-NOTICES.txt` (generated from Velopack tag 1.2.161 `Cargo.lock`) |

### Fonts and icons / Yazı tipi ve ikonlar

| Asset | License | Copyright / Source |
|---|---|---|
| Inter typeface (embedded via Avalonia.Fonts.Inter) | SIL Open Font License 1.1 | Copyright (c) 2016 The Inter Project Authors — `licenses/Inter-OFL-1.1.txt` |
| Sora typeface, SemiBold (static wght=600 instance generated from google/fonts `ofl/sora/Sora[wght].ttf` with `tools/fonts/make_sora_semibold.py`; `Assets/Fonts/Sora-SemiBold.ttf`) | SIL Open Font License 1.1 | Copyright 2019 The Sora Project Authors (https://github.com/sora-xor/sora-font) — `licenses/Sora-OFL-1.1.txt` |
| Fraunces typeface, static 72pt Bold (wght=700, opsz=72, SOFT=0, WONK=1; from google/fonts ofl/fraunces, generated with tools/fonts/make_fraunces_bold.py) | SIL Open Font License 1.1 | Copyright 2018 The Fraunces Project Authors (https://github.com/undercasetype/Fraunces) — licenses/Fraunces-OFL-1.1.txt |
| Lucide icons 1.88.0 (converted to vector geometry by `tools/icons/generate_icons.py`) | ISC (some icons MIT, derived from Feather) | Copyright (c) 2026 Lucide Icons and Contributors; Copyright (c) 2013-present Cole Bemis — `licenses/Lucide-ISC.txt` |

The Bilge Scan application icon is an original design by PİA Teknoloji (`tools/branding`).

**Brand assets / Marka varlıkları:** the Bilge owl (`Assets/Brand/bilge-owl.png`) and the PİA Teknoloji logo (`Assets/Brand/pia-teknoloji-logo.png`, `Assets/Brand/pia-teknoloji-logo.svg`) are trademarks of PİA Teknoloji. They are **not** covered by the MIT License of the source code. Forks distributed under another name must not use them.

Bilge baykuşu ve PİA Teknoloji logosu PİA Teknoloji'nin markalarıdır; kaynak kodun MIT lisansı kapsamında **değildir**. Başka adla dağıtılan çatallar bu görselleri kullanmamalıdır.

---

## 4. MIT License text (applies to the MIT components above)

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 5. BSD 3-Clause License text (Google.Protobuf)

```
Copyright 2008 Google Inc.  All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

    * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
    * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
    * Neither the name of Google Inc. nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

---

## 6. Build-time only (not distributed) / Yalnızca derleme zamanı (dağıtılmaz)

These packages are used to build or test Bilge Scan and are **not** part of the distributed application: Avalonia.BuildServices 12.0.0 (MIT; collects anonymous *build-time* telemetry on developer machines — disable with `AVALONIA_TELEMETRY_OPTOUT=1`, see `docs/project-memory/09_PRIVACY_POLICY_PLAN.md`), xunit.v3, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk, Avalonia.Headless.XUnit; and, only in `tests/BilgeScan.Export.Tests` for running the engine tests on Linux, NAPS2.Images.Skia 1.6.1 (LGPL-2.1-or-later) and SkiaSharp.NativeAssets.Linux 4.156.0 (MIT).

## P036 Windows x64 native-engine replacement

The win-x64 publish pipeline replaces the original NuGet native OCR and PDFium binaries with Tesseract 5.5.5 (built from the pinned vcpkg recipe; static dependencies) and bblanchon PDFium 161.0.8206.0 (standalone, no V8 or XFA). The managed NAPS2 wrapper assemblies remain unmodified and replaceable. The older native-version rows above describe the NuGet input packages, not the final Windows x64 native payload. Other-architecture native PDFium/Tesseract copies are excluded from this x64 publish; the Win32 TWAIN worker remains.

The exact binary and license file hashes, source links and archive hashes are recorded in the shipped licenses/native-win-x64.lock.json. The release staging procedure copies the upstream license notices verbatim into licenses/native-tesseract-5.5.5/ (10 files) and licenses/native-pdfium-161.0.8206.0/ (19 files including the upstream distribution LICENSE). Existing notices are retained. The Tesseract source is https://github.com/tesseract-ocr/tesseract/tree/5.5.5 and the PDFium distribution is https://github.com/bblanchon/pdfium-binaries/releases/tag/chromium%2F8206. These notices are a candidate inventory pending final release review.

## 1.0.0 candidate: P047R1 native security backport

The Windows x64 candidate uses Tesseract 5.5.5 with Leptonica 1.87.0 and the
upstream CVE-2026-137063 security backport (c493a776e6bc6cfb1d8d15152a0b74f3d15b33fd).
The exact patched archive, executable and 10 OCR dependency notices are pinned
in licenses/native-win-x64.lock.json. The patch and recipe evidence are provided
in licenses/p047r1/ in the candidate binary distribution, and
tools/native/ocr/p047r1/ in the source. PDFium remains 161.0.8206.0.
The self-contained candidate runtime is .NET 10.0.16; runtime notices are copied
from the exact runtime pack. These are version-specific notices, not a claim that
all dependencies are vulnerability-free. At candidate preparation, public availability of the patched
native archive and complete build inputs remains a release gate.