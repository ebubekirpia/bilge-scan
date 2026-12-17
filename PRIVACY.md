# Privacy

BILGE Scan is a local document workstation. This describes the current
RC1 beta / RC2 source candidate design, not a claim of an exhaustive
runtime network audit.

- Documents, OCR, PDF processing and editing are local. Imported documents,
  recovery data, settings backups and exports may contain sensitive local
  data. No automatic document upload or required account.
- Automatic update metadata checks are enabled by default and can be
  disabled in Settings. Download and installation of an offered update
  require separate user decisions. Official update and download delivery
  uses HTTPS and Cloudflare infrastructure; ordinary connection metadata
  such as IP address is visible to the infrastructure. The signed feed
  is separate from Windows Authenticode.
- Additional OCR language packs are downloaded on request from GitHub
  raw content, with pinned checksums. Local network scanner discovery
  and scanner communication are used for relevant scanning operations.
- User-initiated website links, mail drafts and sharing use the chosen
  external service. Feedback drafts prefill app and OS versions, not
  document contents; review before sending. External services have
  their own policies.
- No active in-app usage statistics. Optional statistics are not enabled
  in this candidate. If introduced, disclose the actual data flow and
  require a voluntary unchecked choice. No startup or upgrade nag.
- Official download infrastructure can provide aggregate HTTP request
  counts. These do not measure unique people or completed installations.
- No payment or donation is required.

Third-party policies relevant to these connections:
Cloudflare: https://www.cloudflare.com/privacypolicy/
GitHub: https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement
External mail/sharing services: the policy of the service the user chooses.

Build-only telemetry is separate from user activity. The development CI
sets DOTNET_CLI_TELEMETRY_OPTOUT and AVALONIA_TELEMETRY_OPTOUT.
Before public launch, verify actual runtime networking, install-time
disclosure and opt-out, and the published website privacy text. Do not
represent this document as a completed independent privacy audit.