# The NINA alert channel — contract between arcsecond-back and the plugin

An Astro Messengers alert (`TransientSubscription`) can go to N.I.N.A. A rig — one
NINA install signed in with the Arcsecond plugin — registers itself, keeps one
Server-Sent Events stream open to the Arcsecond cloud, and receives there the
events its owner's alerts take. The plugin acknowledges each one and reports
what it did with it. Everything below lives in the `messengers` app (cloud
only) and on `api.arcsecond.io`.

All requests carry `Authorization: Bearer <access JWT>` and
`X-Astro-Messengers-Client: nina-plugin` (`accounts/jwt_tokens.py`,
`NINA_PLUGIN_JWT_CLIENT_TYPE`). Sign-in is the usual `POST /auth/token/`,
`POST /auth/token/refresh/`, `POST /auth/logout/`.

## 1. Rigs

`NinaRig` (messengers): `uuid` (pk), `profile` FK, `name` (≤ 100),
`machine_id` (≤ 64, unique per profile), `plugin_version` (≤ 32),
`nina_version` (≤ 32), `created_at`, `last_seen_at` (null until the first
stream).

| Route | What |
|---|---|
| `GET /profiles/<username>/ninarigs/` | The caller's rigs, newest first. |
| `POST /profiles/<username>/ninarigs/` | `{name, machine_id, plugin_version, nina_version}`. A `machine_id` the caller already registered updates that rig and answers `200` with its `uuid`; a new one answers `201`. |
| `GET/PATCH/DELETE /profiles/<username>/ninarigs/<uuid>/` | One rig. `PATCH` takes `name`. Deleting a rig removes it from every alert's `channels.nina.rigs`. |

Only the profile's own user reaches these (`username` must be the caller's,
403 otherwise; same as `pushdevices`). Answer:

```json
{"uuid": "…", "name": "Backyard RC8", "machine_id": "…", "plugin_version": "1.0.0.0",
 "nina_version": "3.2.0.9001", "created_at": "…", "last_seen_at": "…", "is_connected": true}
```

`is_connected`: a stream for this rig is open now (or `last_seen_at` within
the last 90 s).

## 2. The `nina` channel

In `TransientSubscription.channels`:

```json
"nina": {"rigs": ["<rig uuid>", …], "maxAgeMinutes": 60}
```

- `rigs`: 1 or more, each a rig of the alert's recipient (`recipient_of`: the
  profile, or for a portal's alert the member who created it). Refused
  otherwise (`400 {"channels": …}`).
- `maxAgeMinutes`: 1 to 1440, default 60. An event a rig has not
  acknowledged by then is not delivered any more: its row becomes `skipped`.
- Counts as a channel for "Choose at least one channel."
- Gate: the same as the webhook (`are_webhook_alerts_allowed` /
  `ensure_webhook_alerts_allowed`): refused on adding or changing it on the
  free plan; one already saved is `skipped` at every send until its owner
  subscribes. Like the webhook, it may start an observation.
- Timing: like the webhook, never held — no quiet hours, no 10-minute
  coalescing of updates.

## 3. Rows

`NotificationLog` gains:

- `Channel.NINA = 'nina'`
- `rig` FK to `NinaRig`, null, `on_delete=SET_NULL`: one row per (event, rig).
- `expires_at`: when the row stops being offered (queue time + `maxAgeMinutes`).
- `rig_state`: `''`, `received`, `started`, `done`, `declined`.
- `rig_detail`: ≤ 500 characters, the plugin's words ("Below 30° at this site", "3 × 60 s in L").
- `rig_state_at`.

`status`: `queued` while waiting for the rig, `sent` once the rig
acknowledged it (`received`), `skipped` when it expired or the gate holds it.
`notificationlogs/` answers `rig` (`{uuid, name}`), `rig_state`,
`rig_detail`, `rig_state_at` and `expires_at` on nina rows.

`deliver_notification` for a nina row sends nothing over the network: it
leaves the row `queued` and wakes the rig's stream through the channel layer
(group `messengers.ninarig.<uuid hex>`, message `{"type": "alert.wake"}`).
A beat task (every minute) marks `queued` nina rows past `expires_at` as
`skipped`. `Alert latency` is logged at `received`.

`POST transientsubscriptions/<uuid>/test/` makes nina rows too, reason `test`.

## 4. The stream

```
GET /streams/alerts?rig=<rig uuid>
Authorization: Bearer <jwt>
Accept: text/event-stream
```

Served where `messengers` is (the Arcsecond cloud), dispatched by the streams
router ahead of Django like the Control Room stream, independent of the
Control Room's own `streams` gate. `401`/`403` JSON `{"detail": …}` without
a valid token; `404` for a rig that is not the caller's.

Frames (`text/event-stream`, UTF-8):

```
event: hello
data: {"rig": {…the rig…}, "server_time": "2026-12-01T21:04:05Z"}

id: 812
event: alert
data: {…an alert, below…}

: keepalive
```

- On connect, `hello`, then every `queued` nina row of this rig not yet
  expired, oldest first. Then each new one as it is queued (woken by the
  channel layer; the stream also looks every 5 s in case a wake is lost).
- A row is written once per connection. Unacknowledged rows are written again
  on the next connection: the plugin keeps the ids it has seen and ignores a
  repeat.
- `: keepalive` after 15 s of silence. `last_seen_at` is written on connect
  and at most once a minute after.
- A second stream for the same rig replaces the first (the first is closed).

The alert:

```json
{
  "log_id": 812,
  "reason": "new",                 // new | update | test
  "queued_at": "2026-12-01T21:04:03Z",
  "expires_at": "2026-12-01T22:04:03Z",
  "alert": {"uuid": "…", "filter_uuid": "…", "filter_name": "Bright GRBs", "organisation": null},
  "event": { …TransientSerializer: id, mission, feed, identifier, name, trigger_time,
             equatorial_coordinates {right_ascension, declination, …}, error2radius (degrees),
             position_tier, latest_notice_type, is_retracted, payload, updated_at,
             latest_magnitude, latest_detection_time… }
}
```

## 5. What the rig did

```
POST /profiles/<username>/ninarigs/<rig uuid>/alerts/<log_id>/
{"state": "received" | "started" | "done" | "declined", "detail": "…"}
```

- `received`: the plugin has the alert. The row becomes `sent` (`sent_at` =
  now). Repeating it changes nothing.
- `started`: NINA interrupted its sequence and is observing the event.
- `done`: the observation finished. `detail` says what was taken.
- `declined`: the plugin will not observe it; `detail` says why (not armed,
  below the altitude limit, error radius too large, retracted, test alert…).
- Answers `200` with the row (as in `notificationlogs/`). `404` for a row that
  is not this rig's. A state never goes back to `received` once later.
