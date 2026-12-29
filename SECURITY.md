# Security policy

## Report a vulnerability privately

For a suspected vulnerability in GAIA Code for Windows, open the
[Security tab](https://github.com/gaia-framework/gaia-code-windows/security)
and choose **Report a vulnerability** if the option is available.
Keep details out of public issues, pull requests and discussions.

If the form is unavailable, email [contact@gaiaframework.com](mailto:contact@gaiaframework.com)
with the subject **GAIA security report** and ask for a private channel.
Keep the first email limited to that request.

## What to include in the private report

- The app version or commit, operating system and whether you used a test build.
- The expected access boundary, what happened and who could be affected.
- Minimal steps with a disposable account, test repository and synthetic data.
  Include the server and SDK versions if they matter.

Remove pairing codes, credentials, private URLs and identifying information.
Never attach real conversations, browser profiles, recordings, private source
files or signing keys. Coordinate disclosure with the maintainers.

## Which project to contact

This repository covers the [native client](docs/architecture.md), including
pairing, credential storage, protocol activation, file previews and installer updates. See the
[browser guide](docs/shared-browser.md) for the distinction between a client and its paired desktop.

For a problem confined to the [shared SDK](https://github.com/gaia-framework/gaia-windows/security)
or the [Framework server, local agent or Chrome extension](https://github.com/gaia-framework/gaia-framework/security),
use the relevant repository's private reporting process. If the source is
unclear, start here and describe the affected components.
