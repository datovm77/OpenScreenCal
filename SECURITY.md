# Security and privacy

V21 processes the selected display in memory via Windows Graphics Capture while measuring the overlay or while live correction is enabled. The live renderer excludes its own window from capture. Esc, Stop or application exit ends live processing. Local models contain the RGB response table and hashed display identifiers. Treat these files as private. See [live correction](docs/live-v21.md).

Keep the phone and PC on a trusted local network. The phone scans a short-lived QR invitation displayed by the PC. The local WebSocket connection authenticates the invitation but does not encrypt measurements. Do not forward the port to the Internet.

The Windows app may change monitor controls or color profiles. The MHC2 trial temporarily changes the per-user profile association. Keep the original display connected until restoration is confirmed. Restart the same version after an interruption to check the safety journal.

For sensitive reports, use **Security → Report a vulnerability** in this repository if available. Otherwise open an issue asking for a private contact without disclosing sensitive details. Never post QR codes, tokens, complete logs, personal paths or raw reports.

[Network and pairing](docs/phone-link.md) · [Privacy notice](docs/privacy.html)
