# Changelog

## 0.2.0 — 2026-12-03

- The plugin is "Astro-Messengers.io Alerts" by 4Pi Technologies / Cédric Foellmi: the DLL is `AstroMessengers.NINA.Plugin.dll`, the trigger "Observe transient alerts", the dock panel "Astro-Messengers.io alerts". Settings move to `PluginData\AstroMessengers` (sign in again); remove the 0.1.0 `Arcsecond.NINA.Plugin.dll` first.
- The options page shows the sign-in form only until signed in, with a "Create one" button to astro-messengers.io.
- The switches' labels show: NINA draws a checkbox without its text, so each label now sits beside it. Buttons are readable.
- The trigger lists only the target templates that take exposures (not NINA's empty "Deep Sky Object Instruction Set"), says under the picker what each transient gets from the chosen one, and warns when it takes no exposure.
- The messages and the README name NINA's *Plugins → Installed* page and the `Plugins\3.0.0` folder.

## 0.1.0 — 2026-12-01

- Sign in with an Arcsecond account; this NINA registers itself as a rig.
- Live alert stream (SSE), reconnecting on its own; each alert acknowledged.
- Events judged at the profile's site: minimum altitude, custom horizon, error radius, event age, tests, updates, already observed.
- "Arcsecond: observe transient alerts" trigger: interrupts before the next instruction or at once, observes with a target template, returns (slew and center, slew, or stay) and restarts guiding.
- "Arcsecond alerts" dock panel; started / done / declined reported to the alert's history.
