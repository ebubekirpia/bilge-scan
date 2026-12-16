# Dependency and publication review

Local review of the approved RC2 source and distribution, 2026-12-16.

- 57 application NuGet package records inspected from resolved project assets;
  all declared license files copied from cache and hash verified.
  Makaretu.Dns 2.0.1 has no license metadata; its existing upstream MIT notice
  is retained. SimpleBase 1.3.1 uses a legacy Apache license URL.
  See licenses/NuGet-application-inventory.json. This is not a complete SBOM
  of every build/test/native tool.
- Exact native lock verified against the isolated RC2 stage: 31 files
  including 29 notices, Tesseract 5.5.5 and PDFium 161.0.8206.0.
  Both original native archives exist locally and match pinned hashes.
- Existing LGPL notice and corresponding-source revision retained. Public
  delivery of corresponding source, native artifacts and verified OCR models
  remains a launch task. Keep LGPL components replaceable.
- Existing managed NuGet advisory check reported no advisories for the
  pinned prior managed graph. Comprehensive current native vulnerability
  coverage and third-party redistribution review are still open.
- Brand separation approved; PIA logo registration reported by owner.
  Public distribution of proprietary artwork needs final permissions or
  replacement assets. No claim that all product artwork is registered.
- No public repository, release, payment or security reporting channel
  is activated. This is a local/private-review candidate only.