# BILGE Scan 1.0.0 — Stable (2026-12-18)

First stable Windows x64 release. Free, ad-free and no mandatory account.
- WIA/TWAIN, profiles, document shelf, PDF/image export and searchable local OCR.
- Page editing, crop, split, rotate, HEIC, barcode/QR, privacy tools and Kanat.
- Tesseract 5.5.5, patched Leptonica 1.87.0 and .NET 10.0.16.
- 997 automated tests passed, 0 failed, 7 skipped; 47/47 corrected offline Windows Sandbox checks; 7/7 owner acceptance on the actual PC.
- Public native inputs and corresponding NAPS2 source: https://github.com/ebubekirpia/bilge-scan/tree/ab320e029605b99bd9da53c9639c36df31ac0cad

Official distribution (same frozen candidate bytes):
- https://download.piateknoloji.net/bilge-scan/stable/BilgeScan-1.0.0-Kurulum.exe
- https://download.piateknoloji.net/bilge-scan/stable/BilgeScan-1.0.0-Tasinabilir.zip
- https://download.piateknoloji.net/bilge-scan/stable/SHA256SUMS.txt

The Windows installer and portable binaries are not Authenticode-signed. SmartScreen trust is not guaranteed. Keep Windows security protections enabled. The PIA ECDSA-signed stable update manifest is a separate mechanism (sequence 1). RC1 Beta remains on sequence 9; the beta channel was not overwritten. In Settings > Updates, choosing stable explicitly is supported; isolated testing with the production update engine and live HTTPS verified the 1.0.0 offer and full download to Ready. Actual online application/install was not tested; the owner verified the offline RC1-to-1.0.0 transition.

Source publication is not a claim of a bit-for-bit reproducible hosted build. The release candidate was built before the public source commit, with the recorded local overlay. Known residual risks include seven skipped tests, long-path behavior, independent packaging script full-run testing and comprehensive current native vulnerability review.

Official site: https://bilgescan.com/