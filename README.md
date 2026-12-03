# Astro-Messengers.io Alerts for N.I.N.A.

[Astro-Messengers.io](https://astro-messengers.io) is a free service to study the transient sky. It follows GCN
(SVOM, Fermi, Einstein Probe, IceCube, LVK), TNS and the alert brokers, and sends you the events that
match your alerts.

This NINA plugin turns your rig into a target-of-opportunity telescope for those alerts: when an event
matches one, Astro-Messengers.io pushes it to NINA, which interrupts the sequence and observes it.

```
 event ──► Astro-Messengers.io feed ──► your alert's filter ──► "N.I.N.A." channel
                                                                   │  live stream (SSE), seconds
                                                                   ▼
          NINA: transient trigger ──► interrupt ──► observe with your template ──► back to the target
                                                                   │
                              received · started · done · declined ▼
                                                 the alert's history on Astro-Messengers.io
```

## Install

The plugin is not in NINA's plugin manager yet: it installs by hand. It needs NINA 3.2 or 3.3, on Windows.

1. **Get the plugin.** Download `AstroMessengers.NINA.Plugin-<version>.zip` from this repository's
   [Releases](https://github.com/arcsecond-io/astro-messengers-nina-plugin/releases) page. Before
   extracting it, right-click the zip → *Properties* → tick *Unblock* → *OK*: Windows otherwise blocks a
   downloaded DLL and NINA does not load it.
   *No release yet, or you want the latest code?* Build it with the
   [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):
   ```bash
   dotnet publish src/AstroMessengers.NINA.Plugin -c Release -f net8.0-windows -o out
   ```
   The plugin is the single file `out\AstroMessengers.NINA.Plugin.dll`.
2. **Close NINA.**
3. **Put it in NINA's plugin folder.** Open `%LOCALAPPDATA%\NINA\Plugins\` in Explorer, then the folder
   named after your NINA version (the one that holds your other plugins, such as `3.0.0`). Create a
   folder `Astro Messengers` there, and extract the zip (or copy the DLL) into it.
4. **Start NINA.** *Options → Plugins → Astro-Messengers.io Alerts* should be listed. Sign in there,
   or create a free account from its *Create one* button.
5. **Check the profile's site.** *Options → General → Astrometry*: latitude and longitude must be set,
   or every event is declined (its altitude is unknown).

To update, close NINA and replace the DLL. To remove the plugin, close NINA and delete the
`Astro Messengers` folder; then remove the rig from your alerts on Astro-Messengers.io.

In NINA, the plugin is *Astro-Messengers.io Alerts* (options), *Observe transient alerts* (the trigger,
in the *Astro-Messengers.io* category) and *Astro-Messengers.io alerts* (the dock panel).

## How it works

1. **Sign in** with your Astro-Messengers.io account (*Options → Plugins → Astro-Messengers.io Alerts*);
   if you have an Arcsecond.io account already, it is the same one. Until then the page shows the
   sign-in form only. This NINA registers itself as a *rig* of your account and opens a live
   connection.
2. **Send an alert to it.** On Astro-Messengers.io, edit an alert, tick **N.I.N.A.**, pick the rig(s),
   and set a maximum age (how long the rig keeps being offered an event it has not taken). This channel follows the webhook's plan (subscribers).
3. **Arm a sequence.** Drop the **Observe transient alerts** trigger on a container of your
   Advanced Sequence (the target area, or one target), and pick the target template a transient is
   observed with: say *Slew and center, 20 × 60 s L, no autofocus*.
4. When an event passes the alert's filter, Astro-Messengers.io pushes it to the rig within seconds. The
   plugin acknowledges it and judges it at your site, now:
   - above the **minimum altitude** (and the profile's custom horizon),
   - **error radius** below the limit (a Fermi GBM box will not be in your field),
   - **younger** than the maximum event age,
   - not retracted, not a test (unless allowed), not an update of an event already sent (unless allowed),
     not already observed.
   A declined event says why, in the alert's history on Astro-Messengers.io and in the
   **Astro-Messengers.io alerts** panel.
5. An observable event **interrupts the sequence** before its next instruction, or at once when the
   trigger's *Abort the current instruction* is on (the exposure in progress is lost). The template is
   cloned, named after the event and pointed at its J2000 position, and run. Then the trigger brings the
   mount back to the interrupted target (*SlewAndCenter*, *Slew* or *None*), restarts guiding if NINA was
   guiding, and the sequence goes on.
6. Astro-Messengers.io hears what happened: `started` while observing, `done` after (with the time it
   took, or what stopped it).

**Several alerts.** One transient is observed at a time. An alert that arrives while another is being
observed is acknowledged and judged at once, then waits; it never interrupts the observation in
progress, even with *Abort the current instruction* on. When the observation ends, the trigger takes the
waiting alerts in arrival order, judging each again just before (the sky turned, the event aged), and
returns to the interrupted target only after the last one. Another transient trigger higher in the
sequence does not interrupt a transient either. A second alert for an event already observed is
declined, unless it is an update and *Observe updates* is on.

An observable alert that arrives while no armed sequence runs waits, and is observed if a sequence with
the trigger starts before the event gets too old or the alert's maximum age passes.

## Settings

| Where | What |
|---|---|
| Plugin options (per NINA profile) | Receive alerts on/off, minimum altitude (25°), use the custom horizon, maximum error radius (15′), maximum event age (120 min), observe updates, observe test alerts. |
| The trigger (saved with the sequence) | Target template, abort the current instruction, return mode, restart guiding. |
| Account (shared by all profiles) | `%LOCALAPPDATA%\NINA\PluginData\AstroMessengers\account.json`: server, username, DPAPI-encrypted refresh token, this machine's id, the rig's uuid and name. |

## Privacy

You sign in with your Astro-Messengers.io account; the password is never stored. The refresh token is
encrypted with Windows DPAPI (current user); the access token stays in memory. Every request carries
`X-Astro-Messengers-Client: nina-plugin`, so the plugin has its own server-side session. The plugin sends the
rig's name, plugin and NINA versions, and what it did with each alert: nothing about your images,
profile or settings.

## The protocol

[docs/CONTRACT.md](docs/CONTRACT.md): the rig routes, the `nina` channel, the stream and its frames,
and the acknowledgements, as the Arcsecond.io backend behind Astro-Messengers.io (its messengers app)
implements them.

## Build

See [BUILD.md](BUILD.md). Works with NINA 3.2 and 3.3: the shipped build targets .NET 8 against NINA
3.2, which NINA 3.3 (.NET 10) also loads; CI compiles against NINA 3.3 too and checks the shipped DLL's
NINA references against it.

## License

MPL 2.0, as N.I.N.A. itself. See [LICENSE](LICENSE).
