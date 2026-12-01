# Changelog

## 0.1.0 — unreleased

- Sign in with an Arcsecond account; this NINA registers itself as a rig.
- Live alert stream from Arcsecond (SSE), reconnecting on its own; each alert acknowledged.
- Events judged at the profile's site: minimum altitude, custom horizon, error radius, event age, tests, updates, already observed.
- "Arcsecond: observe transient alerts" trigger: interrupts before the next instruction or at once, observes with a target template, returns (slew and center, slew, or stay) and restarts guiding.
- "Arcsecond alerts" dock panel; started / done / declined reported to Arcsecond's alert history.
