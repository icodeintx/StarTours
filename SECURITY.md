# Security

Star Tours is a development alpha intended for localhost use. Only the current `main` branch is maintained; there are no supported production releases yet. The application intentionally rejects non-Development startup, non-loopback connections, non-local Host headers, and forwarded requests. Do not remove these checks to expose it through a tunnel or reverse proxy.

## Reporting a vulnerability

Use GitHub's private vulnerability reporting feature on this repository if it is enabled. If it is unavailable, open an issue asking the maintainer for a private reporting channel without including exploit details, credentials, tokens, personal data, or databases. Do not post sensitive material in public issues or pull requests.

Include the affected commit, a minimal reproduction, impact, and relevant dependency versions in a private report. There is no guaranteed response time or bug-bounty program.

## Development checks

CI audits the client and browser-test dependency lockfiles and rejects high or critical npm audit findings. NuGet auditing is enabled during restore. These checks supplement review and testing; a passing build does not certify that the application is secure or ready for public hosting.

Keep save databases, backup copies, authentication keys, generated passwords, and invitation tokens outside source control. The repository ignore rules cover the normal runtime files. Use disposable accounts and saves for tests and reproductions.
