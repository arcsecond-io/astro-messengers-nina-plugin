# Security policy

## Supported versions

The latest released version is supported. Pre-release versions are best-effort.

## Reporting a vulnerability

Please report security issues privately to **security@arcsecond.io** rather than opening a public GitHub issue.

Include, where possible:
- the affected version,
- a reproduction or proof of concept,
- the impact you observed,
- any mitigations you've already identified.

We aim to acknowledge within 5 business days and to ship a fix or mitigation within 30 days for confirmed issues.

## What this plugin sends and how

- HTTPS only, on the .NET default `SocketsHttpHandler`, which validates server certificates against the operating system trust store. **Certificate validation is never disabled**, and patches that disable it will not be accepted.
- Sign-in exchanges the password for a JWT pair; the password is never stored. The refresh token is stored at rest with **Windows DPAPI** (`DataProtectionScope.CurrentUser`, fixed plugin-scoped entropy), never in plaintext; the access token stays in memory.
- The plugin sends: the rig's name, a random machine id, the plugin and NINA versions, and for each alert what it did with it (`received`, `started`, `done`, `declined`, with a short reason). It sends nothing about images, NINA profiles, settings or logs.
- It receives events from one stream, `GET /streams/alerts`, authenticated with its own token. An alert can make NINA slew and expose: only alerts of the signed-in account reach it, and the trigger only acts inside a sequence the user armed, within the limits set in the plugin.

## Threat model assumptions

- The plugin runs on a Windows machine the user controls. We trust the local OS trust store.
- The plugin trusts the configured server (`https://api.arcsecond.io` by default) to be the user's intended Arcsecond instance. Pinning a certificate would prevent legitimate rotation; we rely on the OS PKI.
- We do **not** assume NINA's profile files are private: the refresh token is kept apart from them, encrypted.
