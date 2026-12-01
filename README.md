# Astro Messengers for N.I.N.A.

A NINA plugin that turns your rig into a target-of-opportunity telescope for the transients
[Astro Messengers](https://astro-messengers.io) follows: GCN (Swift, Fermi, SVOM, Einstein Probe,
IceCube, LVK), TNS and the alert brokers.

```
 event ──► Arcsecond feed ──► your alert's filter ──► "N.I.N.A." channel
                                                          │  live stream (SSE), seconds
                                                          ▼
          NINA: Arcsecond trigger ──► interrupt ──► observe with your template ──► back to the target
                                                          │
                     received · started · done · declined ▼
                                         Arcsecond's alert history
```

## How it works

1. **Sign in** with your Arcsecond account (Options → Plugins → Arcsecond Transient Alerts). This NINA
   registers itself as a *rig* of your account and opens a live connection to Arcsecond.
2. **Send an alert to it.** On astro-messengers.io, or in Night Studio's Transient Sky, edit an alert,
   tick **N.I.N.A.**, pick the rig(s), and set a maximum age (how long Arcsecond keeps offering an
   event the rig has not taken). This channel follows the webhook's plan (subscribers).
3. **Arm a sequence.** Drop the **Arcsecond: observe transient alerts** trigger on a container of your
   Advanced Sequence (the target area, or one target), and pick the target template a transient is
   observed with: say *Slew and center, 20 × 60 s L, no autofocus*.
4. When an event passes the alert's filter, Arcsecond pushes it to the rig within seconds. The plugin
   acknowledges it and judges it at your site, now:
   - above the **minimum altitude** (and the profile's custom horizon),
   - **error radius** below the limit (a Fermi GBM box will not be in your field),
   - **younger** than the maximum event age,
   - not retracted, not a test (unless allowed), not an update of an event already sent (unless allowed),
     not already observed.
   A declined event says why, in Arcsecond's alert history and in the **Arcsecond alerts** panel.
5. An observable event **interrupts the sequence** before its next instruction, or at once when the
   trigger's *Abort the current instruction* is on (the exposure in progress is lost). The template is
   cloned, named after the event and pointed at its J2000 position, and run. Then the trigger brings the
   mount back to the interrupted target (*SlewAndCenter*, *Slew* or *None*), restarts guiding if NINA was
   guiding, and the sequence goes on.
6. Arcsecond hears what happened: `started` while observing, `done` after (with the time it took, or
   what stopped it).

**Several alerts.** One transient is observed at a time. An alert that arrives while another is being
observed is acknowledged and judged at once, then waits; it never interrupts the observation in
progress, even with *Abort the current instruction* on. When the observation ends, the trigger takes the
waiting alerts in arrival order, judging each again just before (the sky turned, the event aged), and
returns to the interrupted target only after the last one. Another Arcsecond trigger higher in the
sequence does not interrupt a transient either. A second alert for an event already observed is
declined, unless it is an update and *Observe updates* is on.

An observable alert that arrives while no armed sequence runs waits, and is observed if a sequence with
the trigger starts before the event gets too old or the alert's maximum age passes.

## Settings

| Where | What |
|---|---|
| Plugin options (per NINA profile) | Receive alerts on/off, minimum altitude (25°), use the custom horizon, maximum error radius (15′), maximum event age (120 min), observe updates, observe test alerts. |
| The trigger (saved with the sequence) | Target template, abort the current instruction, return mode, restart guiding. |
| Account (shared by all profiles) | `%LOCALAPPDATA%\NINA\PluginData\Arcsecond\account.json`: server, username, DPAPI-encrypted refresh token, this machine's id, the rig's uuid and name. |

## Privacy

You sign in with your Arcsecond account; the password is never stored. The refresh token is encrypted
with Windows DPAPI (current user); the access token stays in memory. Every request carries
`X-Arcsecond-Client: nina-plugin`, so the plugin has its own server-side session. The plugin sends the
rig's name, plugin and NINA versions, and what it did with each alert: nothing about your images,
profile or settings.

## The protocol

[docs/CONTRACT.md](docs/CONTRACT.md): the rig routes, the `nina` channel, the stream and its frames,
and the acknowledgements, as arcsecond-back (messengers app) implements them.

## Build

See [BUILD.md](BUILD.md). Works with NINA 3.2 and 3.3: the shipped build targets .NET 8 against NINA
3.2, which NINA 3.3 (.NET 10) also loads; CI compiles against NINA 3.3 too and checks the shipped DLL's
NINA references against it.

## License

MPL 2.0, as N.I.N.A. itself. See [LICENSE](LICENSE).
