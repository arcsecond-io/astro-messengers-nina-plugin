# Changelog

## 0.1.0 — unreleased

- Sign in with an Astro-Messengers.io account (or create one); this NINA registers itself as a rig. The options page shows the sign-in form only until then.
- Live alert stream from Astro-Messengers.io (SSE), reconnecting on its own; each alert acknowledged.
- Events judged at the profile's site: minimum altitude, custom horizon, error radius, event age, tests, updates, already observed.
- The trigger lists only the target templates that take exposures (not NINA's empty "Deep Sky Object Instruction Set"), says under the picker what each transient gets from the chosen one, and warns when it takes no exposure.
- "Observe transient alerts" trigger: interrupts before the next instruction or at once, observes with a target template, returns (slew and center, slew, or stay) and restarts guiding.
- "Astro-Messengers.io alerts" dock panel; started / done / declined reported to the alert's history on Astro-Messengers.io.
