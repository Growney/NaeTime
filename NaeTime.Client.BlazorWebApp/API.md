# NaeTime Integration API

This document describes how third-party software can integrate with the NaeTime server (`NaeTime.Client.BlazorWebApp`):

1. **[HTTP API](#1-http-api)** – query state and send commands.
2. **[SignalR – integration events](#2-signalr-integration-events)** – a live feed of everything that happens (laps, races, sessions, hardware).
3. **[SignalR – live RSSI](#3-signalr-live-rssi)** – a live stream of the timers' signal strength and pass detection.
4. **[Data models](#4-data-models)** – the JSON shapes returned by queries.

---

## 0. General conventions

### Base address

The server is an ASP.NET Core app. It listens on `http://localhost:5000` (or what ever is displayed in the console on startup); in other deployments use whatever host/port it's been run on. All paths below are relative to that base address.

### Security

- There is **no authentication or authorisation**. Anything that can reach the server can call every endpoint. Run it on a trusted network.
- **CORS is not enabled**. Browser code served from a different origin can't call the API or the hubs; server-side code, desktop apps and scripts can. (If you need cross-origin browser access, CORS has to be added to `Program.cs`.)

### JSON

The server uses ASP.NET Core's default `System.Text.Json` settings, for both HTTP and SignalR:

| .NET type | JSON |
|---|---|
| Property names | **camelCase** (`pilotId`, `utcTime`). Request bodies are matched case-insensitively. |
| `Guid` | string, `"3f2504e0-4f89-11d3-9a0c-0305e82c3301"` |
| `DateTime` | ISO 8601 string. Times are UTC and normally end in `Z`: `"2026-12-11T19:04:05.123Z"` |
| `TimeSpan` | string in .NET's constant format `[d.]hh:mm:ss[.fffffff]`, e.g. `"00:01:02.3450000"` (1 min 2.345 s) |
| enum | **integer** (the order the values are declared in, listed in [§4](#4-data-models)) |
| `byte[]` | base64 string |
| Dictionary keyed by `Guid`/`uint` | JSON object with the key as a string |
| Computed read-only properties | included (e.g. `RaceLapCompleted.isFinishingLap`) |

### Commands vs queries

- **Queries** are `GET` requests and return `200 OK` with a JSON body, or `404 Not Found` where noted.
- **Commands** are `POST` requests. Almost all take their arguments in the **query string**; a few also take a JSON body. A successful command returns **`204 No Content`**. The effects of a command show up in queries and as [integration events](#2-signalr-integration-events).
- **IDs of new things are chosen by the caller.** Commands that create something (`/api/pilot/create`, `/api/tracks/design`, `/api/openpractice/schedule`, `/api/openpractice/start-race`, …) take an `id` you generate (a new random GUID).

### Errors

| Status | When |
|---|---|
| `400 Bad Request` | A required parameter is missing or can't be parsed, or a validated value is out of range. The body is either a JSON string with the reason (`"Lanes must be between 1 and 8"`) or, for the open practice race endpoints, an RFC 7807 `application/problem+json` object whose `detail` holds the reason. |
| `404 Not Found` | Query for something that doesn't exist (only on endpoints marked *404*). |
| `500 Internal Server Error` | Anything else the command refused (e.g. renaming a pilot that doesn't exist, an unparseable IP address). |

### Parameter types used below

| Type | Format |
|---|---|
| `guid` | GUID string |
| `byte` / `int` / `ushort` / `uint` / `ulong` / `long` | integer |
| `double` | number |
| `bool` | `true` / `false` |
| `datetime` | ISO 8601 (send UTC, e.g. `2026-12-11T19:04:05.123Z`; it is converted to UTC if not) |
| `guid[]` | the parameter repeated: `?detectors=<guid>&detectors=<guid>` |

Lanes are numbered from **1** unless the timer says otherwise. Frequencies are in MHz. `bandId` is optional; leave it out for a custom frequency.

---

## 1. HTTP API

### 1.1 Pilots

| Method | Path | Parameters | Returns |
|---|---|---|---|
| GET | `/api/pilot/all` | – | [`Pilot[]`](#pilot) |
| GET | `/api/pilot/{id}` | – | [`Pilot`](#pilot) · *404* |
| GET | `/api/pilot/{id}/bindingphrase` | – | ELRS binding phrase UID as a base64 string · *404* |
| POST | `/api/pilot/create` | `id` guid, `firstName`?, `lastName`?, `callSign`?, `bindingPhrase`?, `colour`? (strings) | 204 |
| POST | `/api/pilot/rename` | `id` guid, `firstName`?, `lastName`? | 204 |
| POST | `/api/pilot/change-callsign` | `id` guid, `callSign`? | 204 |
| POST | `/api/pilot/change-colour` | `id` guid, `colour`? (free-form string, e.g. a CSS colour) | 204 |
| POST | `/api/pilot/change-binding` | `id` guid, `bindingPhrase` string | 204 |
| POST | `/api/pilot/remove-binding` | `id` guid | 204 |

### 1.2 Tracks

A track is an ordered list of detectors (timers). The **first detector is the lap gate**; any others are split gates, in the order the pilots fly through them.

| Method | Path | Parameters | Returns |
|---|---|---|---|
| GET | `/api/track/all` | – | [`Track[]`](#track) |
| GET | `/api/track/{id}` | – | [`Track`](#track) · *404* |
| POST | `/api/tracks/design` | `id` guid, `name` string, `detectors` guid[] (in order) | 204 |
| POST | `/api/tracks/rename` | `id` guid, `name` string | 204 |
| POST | `/api/tracks/reorder-detectors` | `trackId` guid, `detectors` guid[] (in the new order) | 204 |

> Note the queries use `/api/track/…` and the commands `/api/tracks/…`.

### 1.3 Sessions

Only one session is **active** at a time; live detections are assigned to the active session.

| Method | Path | Parameters | Returns |
|---|---|---|---|
| GET | `/api/session/all` | – | [`Session[]`](#session) |
| GET | `/api/session/{id}` | – | [`Session`](#session) · *404* |
| GET | `/api/session/active` | – | [`Session`](#session) · *404 when none is active* |
| POST | `/api/sessions/activate` | `id` guid (open practice session) | 204 |
| POST | `/api/sessions/deactivate` | `id` guid | 204 |

### 1.4 Open practice

Lap times in commands are given in **milliseconds** (`double`).

#### Session set-up

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/openpractice/schedule` | `id` guid, `trackId` guid, `name` string, `minimumLapTimeInMs`? double, `maximumLapTimeInMs`? double |
| POST | `/api/openpractice/clone` | `newId` guid, `existingId` guid, `newName` string |
| POST | `/api/openpractice/clone-newtrack` | `newId` guid, `existingId` guid, `newName` string, `trackId` guid |
| POST | `/api/openpractice/rename` | `sessionId` guid, `name` string |
| POST | `/api/openpractice/set-minimum-lap-time` | `sessionId` guid, `minimumLapTimeInMs` double |
| POST | `/api/openpractice/reset-minimum-lap-time` | `sessionId` guid |
| POST | `/api/openpractice/set-maximum-lap-time` | `sessionId` guid, `maximumLapTimeInMs` double |
| POST | `/api/openpractice/reset-maximum-lap-time` | `sessionId` guid |

#### Lanes and pilots

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/openpractice/enable-lane` | `sessionId` guid, `lane` int |
| POST | `/api/openpractice/disable-lane` | `sessionId` guid, `lane` int |
| POST | `/api/openpractice/tune-lane` | `sessionId` guid, `lane` int, `frequencyInMhz` int, `bandId`? int |
| POST | `/api/openpractice/set-lane-pilot` | `sessionId` guid, `lane` int, `pilotId` guid |
| POST | `/api/openpractice/reset-lane-pilot` | `sessionId` guid, `lane` int |
| POST | `/api/openpractice/swap-lane-pilot` | `sessionId` guid, `fromLane` int, `toLane` int |
| POST | `/api/openpractice/set-pilot-minimum-lap-time` | `sessionId` guid, `pilotId` guid, `minimumLapTimeInMs` double |
| POST | `/api/openpractice/reset-pilot-minimum-lap-time` | `sessionId` guid, `pilotId` guid |
| POST | `/api/openpractice/set-pilot-maximum-lap-time` | `sessionId` guid, `pilotId` guid, `maximumLapTimeInMs` double |
| POST | `/api/openpractice/reset-pilot-maximum-lap-time` | `sessionId` guid, `pilotId` guid |

#### End of pack (pilot landed / changed battery)

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/openpractice/mark-end-of-pilot-pack` | `sessionId` guid, `pilotId` guid, `packEndId` guid (new), `utcTime` datetime |
| POST | `/api/openpractice/mark-end-of-pilot-pack-now` | `sessionId` guid, `pilotId` guid, `packEndId` guid (new) |
| POST | `/api/openpractice/remove-end-of-pilot-pack` | `sessionId` guid, `pilotId` guid, `packEndId` guid |

#### Manually added detections (missed passes)

`utcTimeMs` is **milliseconds since the Unix epoch** (UTC). `hardwareTime` (timer clock, microseconds) and `clockEpoch` (which run of that clock) are optional and only meaningful when copying a timer's own timestamp. These return `400` (problem+json) if refused.

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/openpractice/add-lane-detection` | `sessionId` guid, `lane` int, `timerId` guid, `pilotId` guid, `detectionId` guid (new), `utcTimeMs` long, `hardwareTime`? ulong, `clockEpoch`? uint |
| POST | `/api/openpractice/add-race-lane-detection` | `sessionId` guid, `raceId` guid, `lane` int, `timerId` guid, `detectionId` guid (new), `utcTimeMs` long, `hardwareTime`? ulong, `clockEpoch`? uint |

#### Impromptu races

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/openpractice/start-race` | JSON body, see below. `400` (problem+json) if refused. |
| POST | `/api/openpractice/finish-race` | `sessionId` guid, `raceId` guid |
| POST | `/api/openpractice/cancel-race` | `sessionId` guid, `raceId` guid |
| POST | `/api/openpractice/add-race-pass` | `sessionId` guid, `raceId` guid, `pilotId` guid, `detectionId` guid (new), `raceTimeInMs` double (time since the race start). `400` (problem+json) if refused. |

`start-race` body:

```json
{
  "sessionId": "…",
  "raceId": "…new guid…",
  "lapCount": 3,
  "countdownInMs": 5000,
  "lanes": [
    {
      "lane": 1,
      "pilotId": "…",
      "bandId": 4,
      "frequencyInMHz": 5658,
      "minimumLapTime": "00:00:05",
      "maximumLapTime": null
    }
  ]
}
```

`minimumLapTime` / `maximumLapTime` are optional `TimeSpan` strings (null = no limit).

### 1.5 Timing (results)

| Method | Path | Returns |
|---|---|---|
| GET | `/api/timing/session/{sessionId}` | [`OpenPracticeSession`](#openpracticesession) · *404* |
| GET | `/api/timing/session/{sessionId}/track/{trackId}/timing` | [`SessionTimingInformation`](#sessiontiminginformation) – every pilot's laps, records and detections |
| GET | `/api/timing/session/{sessionId}/track/{trackId}/pilot/{pilotId}/timing` | [`SessionPilotTimingInfo`](#sessionpilottiminginfo) – one pilot |
| GET | `/api/timing/session/{sessionId}/track/{trackId}/pilot/{pilotId}/lastdetection` | [`Detection`](#detection) · *404* |
| GET | `/api/timing/session/{sessionId}/pilot/{pilotId}/lap-time-overrides` | `{ "minimumLapTimeMs": number\|null, "maximumLapTimeMs": number\|null }` |
| GET | `/api/timing/session/{sessionId}/lap-time-overrides` | [`PilotLapTimeOverrides[]`](#pilotlaptimeoverrides) (pilots not listed use the session's limits) |
| GET | `/api/timing/session/{sessionId}/races` | [`OpenPracticeRace[]`](#openpracticerace) in start order |
| GET | `/api/timing/session/{sessionId}/race/latest` | [`OpenPracticeRace`](#openpracticerace) · *404* |
| GET | `/api/timing/race/{raceId}` | [`OpenPracticeRace`](#openpracticerace) · *404* |

### 1.6 Detections

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/detection/trigger` | `id` guid (new), `timerId` guid, `laneId` byte, `hardwareTime` ulong (µs), `utcTime` datetime, `clockEpoch`? uint, `timeUncertaintyTicks`? long (100 ns ticks) |
| POST | `/api/detection/trigger-minimal` | `id` guid (new), `timerId` guid, `laneId` byte – a detection at the time the server receives it |
| POST | `/api/detection/override-session` | `detectionId` guid, `sessionId` guid |
| POST | `/api/detection/override-pilot` | `detectionId` guid, `pilotId` guid |
| POST | `/api/detection/set-status` | `detectionId` guid, `isValid` bool – invalidate (or restore) a pass |
| POST | `/api/detection/move` | `detectionId` guid, `utcTime` datetime |

`trigger` / `trigger-minimal` behave as if the timer had seen a pass, so they're the way to feed passes from your own timing hardware: register a timer, then trigger detections against its id and lane.

### 1.7 Hardware – queries

| Method | Path | Returns |
|---|---|---|
| GET | `/api/hardware/detectors` | [`Detector[]`](#detector) – every timer |
| GET | `/api/hardware/detectors/ids?ids=<guid>,<guid>` | [`Detector[]`](#detector) (comma-separated ids) |
| GET | `/api/hardware/detector/{id}` | [`Detector`](#detector) · *404* |
| GET | `/api/hardware/timer/details/{timerId}` | [`TimerDetails`](#timerdetails) · *404* |
| GET | `/api/hardware/timer/{timerId}/lane/{laneId}/details` | [`TimerLaneDetails`](#timerdetails) · *404* |
| GET | `/api/hardware/naetimenode/all` | [`NaeTimeNode[]`](#naetimenode) (base fields only – use the next endpoint for host/port/connection) |
| GET | `/api/hardware/networknaetimenode/{id}` | [`NetworkNaeTimeNode`](#naetimenode) · *404* |
| GET | `/api/hardware/naetimenode/{timerId}/lane/{laneId}` | [`NaeTimeNodeLane`](#naetimenode) · *404* |
| GET | `/api/hardware/naetimenode/active/{timerId}` | [`DesiredNaeTimeNodeLane[]`](#desired-lanes) – what the active session wants the lanes set to |
| GET | `/api/hardware/immersionrclaprf/all` | [`ImmersionRCLapRF[]`](#immersionrclaprf) |
| GET | `/api/hardware/ethernetlaprf8channel/{id}` | [`Ethernet8ChannelImmersionRCLapRF`](#immersionrclaprf) · *404* |
| GET | `/api/hardware/immersionrclaprflane/{timerId}/{laneId}` | [`ImmersionRCLapRFLane`](#immersionrclaprf) · *404* |
| GET | `/api/hardware/immersionrclaprf/active/{timerId}` | [`DesiredImmersionRCLapRFLane[]`](#desired-lanes) |
| GET | `/api/hardware/fpvgate/all` | [`NetworkFPVGate[]`](#networkfpvgate) |
| GET | `/api/hardware/fpvgate/{id}` | [`NetworkFPVGate`](#networkfpvgate) · *404* |
| GET | `/api/hardware/fpvgate/{timerId}/lane/{laneId}` | [`FPVGateLane`](#networkfpvgate) · *404* |
| GET | `/api/hardware/interfaces` | [`Interface[]`](#interface) |
| GET | `/api/hardware/interfaces/ids?ids=<guid>,<guid>` | [`Interface[]`](#interface) |
| GET | `/api/hardware/interface/{id}` | [`Interface`](#interface) · *404* |
| GET | `/api/hardware/elrsbackpackinterface/all` | [`SerialELRSBackpackInterface[]`](#interface) |
| GET | `/api/hardware/elrsbackpackinterface/{id}` | [`SerialELRSBackpackInterface`](#interface) · *404* |
| GET | `/api/hardware/clock-sync` | [`TimerClockSync[]`](#clock-sync) |
| GET | `/api/hardware/clock-sync/passes` | [`ClockSyncPass[]`](#clock-sync) – recent passes from every timer, newest first |

### 1.8 Hardware – commands

`host` can be an IPv4/IPv6 address or a domain name (`naetimenode-a1b2.local`); an invalid host returns `400`.

> **Hardware-reporting endpoints.** The endpoints marked † record what a timer *reported* (settings confirmed or failed, connected/disconnected, lane count). The server's own hardware connectors do this; an integration should normally only call them if it is itself acting as the connector for a device.

#### NaeTime nodes (`/api/node/…`)

| Method | Path | Parameters |
|---|---|---|
| GET | `/api/node/probe-network` | `host`, `port` ushort → [`NaeTimeNodeProbeResult`](#probe-results) (checks a node before adding it) |
| POST | `/api/node/register-network` | `id` guid (new), `name`, `host`, `port` ushort, `lanes` int |
| POST | `/api/node/reconfigure-network` | `id`, `host`, `port` |
| POST | `/api/node/configure-serial-esp32` | `id` guid (new), `name`, `port` (COM port), `lanes` int |
| POST | `/api/node/reconfigure-serial` | `id`, `port` |
| POST | `/api/node/rename` | `id`, `name` |
| POST | `/api/node/setup-lane` | `id`, `lane` int, `isEnabled` bool, `frequencyInMHz` int, `bandId`? int |
| POST | `/api/node/request-lane-settings` | `id`, `lane` int, body [`NodeLaneSettings`](#lane-settings-bodies) |
| POST | `/api/node/request-enable-lane` | `id`, `lane` |
| POST | `/api/node/request-disable-lane` | `id`, `lane` |
| POST | `/api/node/request-frequency` | `id`, `lane`, `frequencyInMHz` int, `bandId`? int |
| POST | `/api/node/request-entry-threshold` | `id`, `lane`, `threshold` int (0–65535) |
| POST | `/api/node/request-exit-threshold` | `id`, `lane`, `threshold` int (0–65535) |
| POST | `/api/node/request-pass-colour` | `id`, `lane`, `colour` uint (`0xRRGGBB` as a decimal number, 0 = no flash) |
| POST | `/api/node/request-lane-detection` | `id`, `lane`, and query params `isAutomatic`, `entryPercent`, `exitPercent`, `acceptPercent`, `timingPercent`, `minimumPeakHeight`, `poweredMargin`, `flyingMovement`, `mergeMilliseconds` (see [`NodeDetectionSettings`](#lane-settings-bodies)) |
| POST | `/api/node/reset-lane-detection` | `id`, `lane` – forget learned pass levels |
| POST | `/api/node/request-adc-attenuation` | `id`, `attenuation` int 0–3 (0 = 0 dB, 1 = 2.5 dB, 2 = 6 dB, 3 = 11 dB) |
| POST | `/api/node/confirm-lane-settings` † | `id`, `lane`, body `NodeLaneSettings` |
| POST | `/api/node/fail-lane-settings` † | `id`, `lane`, `reason` string, body `NodeLaneSettings` |
| POST | `/api/node/confirm-adc-attenuation` † | `id`, `attenuation` |
| POST | `/api/node/fail-adc-attenuation` † | `id`, `attenuation`, `reason` |
| POST | `/api/node/confirm-lane-count` † | `id`, `lanes` int 1–8 |
| POST | `/api/node/mark-connected` † | `id` |
| POST | `/api/node/mark-disconnected` † | `id` |

#### ImmersionRC LapRF (`/api/immersionrc/…`)

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/immersionrc/register` | `id` guid (new), `name`, `address` (IP address), `port` int |
| POST | `/api/immersionrc/reconfigure` | `id`, `address`, `port` |
| POST | `/api/immersionrc/rename` | `id`, `name` |
| POST | `/api/immersionrc/setup-lane` | `id`, `lane` int, `isEnabled` bool, `frequencyInMHz` int, `bandId`? int |
| POST | `/api/immersionrc/request-lane-settings` | `id`, `lane`, body [`LapRFLaneSettings`](#lane-settings-bodies) |
| POST | `/api/immersionrc/request-lane-status` | `id`, `lane`, `isEnabled` bool |
| POST | `/api/immersionrc/request-frequency` | `id`, `lane`, `frequencyInMHz`, `bandId`? |
| POST | `/api/immersionrc/request-threshold` | `id`, `lane`, `threshold` double |
| POST | `/api/immersionrc/request-gain` | `id`, `lane`, `gain` int |
| POST | `/api/immersionrc/confirm-lane-settings` † | `id`, `lane`, body `LapRFLaneSettings` |
| POST | `/api/immersionrc/fail-lane-settings` † | `id`, `lane`, `reason`, body `LapRFLaneSettings` |
| POST | `/api/immersionrc/mark-connected` † | `id` |
| POST | `/api/immersionrc/mark-disconnected` † | `id` |

#### FPVGate (`/api/fpvgate/…`)

All FPVGate commands return `400` with the reason if a value is refused.

| Method | Path | Parameters |
|---|---|---|
| GET | `/api/fpvgate/probe-network` | `host`, `port` ushort → [`FPVGateProbeResult`](#probe-results) |
| POST | `/api/fpvgate/register` | `id` guid (new), `name`, `host`, `port` ushort, `lanes` int 1–255 |
| POST | `/api/fpvgate/reconfigure` | `id`, `host`, `port` |
| POST | `/api/fpvgate/rename` | `id`, `name` |
| POST | `/api/fpvgate/setup-lane` | `id`, `lane` byte, `isEnabled` bool, `frequencyInMHz` int, `bandId`? byte |
| POST | `/api/fpvgate/request-lane-settings` | `id`, `lane`, body [`GateLaneSettings`](#lane-settings-bodies) |
| POST | `/api/fpvgate/request-lane-status` | `id`, `lane`, `isEnabled` |
| POST | `/api/fpvgate/request-frequency` | `id`, `lane`, `frequencyInMHz`, `bandId`? |
| POST | `/api/fpvgate/request-entry-threshold` | `id`, `lane`, `threshold` byte (0–255) |
| POST | `/api/fpvgate/request-exit-threshold` | `id`, `lane`, `threshold` byte (0–255) |
| POST | `/api/fpvgate/confirm-lane-settings` † | `id`, `lane`, body `GateLaneSettings` |
| POST | `/api/fpvgate/fail-lane-settings` † | `id`, `lane`, `reason`, body `GateLaneSettings` |
| POST | `/api/fpvgate/confirm-lane-count` † | `id`, `lanes` byte |
| POST | `/api/fpvgate/mark-connected` † | `id` |
| POST | `/api/fpvgate/mark-disconnected` † | `id` |
| POST | `/api/fpvgate/mark-configuration-unconfirmed` † | `id` |

#### ELRS backpack (`/api/elrsbackpack/…`)

Sends lap times to pilots' goggles through an ELRS backpack on a serial port.

| Method | Path | Parameters |
|---|---|---|
| POST | `/api/elrsbackpack/add` | `id` guid (new), `name`, `comPort` |
| POST | `/api/elrsbackpack/reconfigure-comport` | `id`, `comPort` |
| POST | `/api/elrsbackpack/rename` | `id`, `name` |

### 1.9 Tuning profiles

A tuning profile holds timer tuning at several levels. A value that isn't set (null) at one level comes from the level below: **pilot → timer / timer lane → profile defaults → built-in defaults**. One profile (or none) is active and applied to the timers. These endpoints return `400` with the reason if refused (e.g. deleting the active profile).

| Method | Path | Parameters / body | Returns |
|---|---|---|---|
| GET | `/api/tuning/profiles` | – | [`TuningProfileSummary[]`](#tuningprofile) |
| GET | `/api/tuning/profile/{id}` | – | [`TuningProfile`](#tuningprofile) · *404* |
| GET | `/api/tuning/active` | – | [`TuningProfile`](#tuningprofile) · *404 when none is active* |
| POST | `/api/tuning/create` | `id` guid (new), `name` | 204 |
| POST | `/api/tuning/copy` | `sourceId`, `id` (new), `name` | 204 |
| POST | `/api/tuning/rename` | `id`, `name` | 204 |
| POST | `/api/tuning/delete` | `id` | 204 |
| POST | `/api/tuning/activate` | `id` | 204 |
| POST | `/api/tuning/deactivate` | – | 204 |
| POST | `/api/tuning/node-defaults` | `profileId`; body `NodeTuning` | 204 |
| POST | `/api/tuning/node-lane-defaults` | `profileId`; body `NodeLaneTuning` | 204 |
| POST | `/api/tuning/laprf-lane-defaults` | `profileId`; body `LapRFLaneTuning` | 204 |
| POST | `/api/tuning/fpvgate-lane-defaults` | `profileId`; body `GateLaneTuning` | 204 |
| POST | `/api/tuning/node-override` | `profileId`, `timerId`; body `NodeTuning` | 204 |
| POST | `/api/tuning/clear-node-override` | `profileId`, `timerId` | 204 |
| POST | `/api/tuning/node-lane-override` | `profileId`, `timerId`, `lane`; body `NodeLaneTuning` | 204 |
| POST | `/api/tuning/clear-node-lane-override` | `profileId`, `timerId`, `lane` | 204 |
| POST | `/api/tuning/laprf-lane-override` | `profileId`, `timerId`, `lane`; body `LapRFLaneTuning` | 204 |
| POST | `/api/tuning/clear-laprf-lane-override` | `profileId`, `timerId`, `lane` | 204 |
| POST | `/api/tuning/fpvgate-lane-override` | `profileId`, `timerId`, `lane`; body `GateLaneTuning` | 204 |
| POST | `/api/tuning/clear-fpvgate-lane-override` | `profileId`, `timerId`, `lane` | 204 |
| POST | `/api/tuning/node-pilot-override` | `profileId`, `pilotId`; body `NodeLaneTuning` | 204 |
| POST | `/api/tuning/clear-node-pilot-override` | `profileId`, `pilotId` | 204 |
| POST | `/api/tuning/laprf-pilot-override` | `profileId`, `pilotId`; body `LapRFLaneTuning` | 204 |
| POST | `/api/tuning/clear-laprf-pilot-override` | `profileId`, `pilotId` | 204 |
| POST | `/api/tuning/fpvgate-pilot-override` | `profileId`, `pilotId`; body `GateLaneTuning` | 204 |
| POST | `/api/tuning/clear-fpvgate-pilot-override` | `profileId`, `pilotId` | 204 |

Tuning bodies (every property optional; omit or null to inherit):

```jsonc
// NodeTuning
{ "adcAttenuation": 3 }                                   // 0–3
// NodeLaneTuning
{ "isAutomatic": true, "entryPercent": 65, "exitPercent": 40, "acceptPercent": 50, "timingPercent": 10,
  "minimumPeakHeight": 5000, "poweredMargin": 1000, "flyingMovement": 400, "mergeMilliseconds": 250,
  "entryThreshold": 60000, "exitThreshold": 60000 }
// LapRFLaneTuning
{ "gain": 59, "threshold": 800 }
// GateLaneTuning                                          // 0–255, exit must be below entry
{ "entryThreshold": 72, "exitThreshold": 68 }
```

### 1.10 Stored RSSI (review)

RSSI readings are stored for impromptu races (until deleted) and in a rolling buffer for open practice. Times in `fromMs` / `toMs` are **milliseconds since the Unix epoch**.

| Method | Path | Returns |
|---|---|---|
| GET | `/api/rssi/storage` | [`RssiStorage`](#rssi-models) |
| POST | `/api/rssi/practice-buffer?seconds=180` | 204 · 400 outside 1 minute–24 hours |
| GET | `/api/rssi/session/{sessionId}/races` | [`RaceRssiSummary[]`](#rssi-models) |
| GET | `/api/rssi/session/{sessionId}/lane/{lane}/periods` | [`RssiPeriod[]`](#rssi-models) |
| GET | `/api/rssi/session/{sessionId}/lane/{lane}?fromMs=…&toMs=…` | [`RssiValue[]`](#rssi-models) |
| GET | `/api/rssi/session/{sessionId}/lane/{lane}/detection?fromMs=…&toMs=…` | [`LaneDetectionHistory`](#rssi-models) |
| GET | `/api/rssi/race/{raceId}?lane=1` | [`RssiValue[]`](#rssi-models) (`lane` optional) |
| POST | `/api/rssi/delete-race?raceId=…` | 204 |

### 1.11 Examples

```bash
# List pilots
curl http://localhost:5118/api/pilot/all

# Create a pilot
curl -X POST "http://localhost:5118/api/pilot/create?id=$(uuidgen)&callSign=Speedy&firstName=Sam"

# Feed a pass from your own hardware into timer lane 2
curl -X POST "http://localhost:5118/api/detection/trigger-minimal?id=$(uuidgen)&timerId=<timer-guid>&laneId=2"

# Set a tuning profile's FPVGate defaults
curl -X POST "http://localhost:5118/api/tuning/fpvgate-lane-defaults?profileId=<guid>" \
     -H "Content-Type: application/json" -d '{"entryThreshold":75,"exitThreshold":70}'
```

---

## 2. SignalR – integration events

### Connecting

| | |
|---|---|
| Hub URL | `{base}/integrationEventHub` |
| Protocol | SignalR JSON hub protocol (WebSockets, falling back to SSE / long polling) |
| Client → server methods | none |
| Server → client method | **`ReceiveIntegrationEvent(eventTypeName: string, payload: object)`** |

Every connected client receives **every** integration event as it happens. There is no filtering, no replay and no history: events published while you're disconnected are lost, so after (re)connecting, re-read the state you need from the HTTP API.

- `eventTypeName` is the .NET **assembly-qualified type name**, e.g. `NaeTime.Events.Integration.RaceLapCompleted, NaeTime.Events.Integration, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null`. Switch on the short name: the part before the first comma, after the last `.` (`RaceLapCompleted`).
- `payload` is the event serialised as JSON (camelCase, conventions as in [§0](#json)).

### JavaScript / TypeScript

```js
import * as signalR from "@microsoft/signalr";

const connection = new signalR.HubConnectionBuilder()
  .withUrl("http://localhost:5118/integrationEventHub")
  .withAutomaticReconnect()
  .build();

connection.on("ReceiveIntegrationEvent", (eventTypeName, payload) => {
  const type = eventTypeName.split(",")[0].split(".").pop();
  switch (type) {
    case "LiveLapCompleted":
      console.log(`Pilot ${payload.pilotName} lap ${payload.duration}`);
      break;
    case "RaceFinished":
      payload.results.forEach(r => console.log(r.position, r.pilotName, r.raceTime));
      break;
  }
});

connection.onreconnected(() => { /* re-query state over HTTP */ });
await connection.start();
```

### C#

```csharp
using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;

var connection = new HubConnectionBuilder()
    .WithUrl("http://localhost:5118/integrationEventHub")
    .WithAutomaticReconnect()
    .Build();

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web); // camelCase, case-insensitive

connection.On<string, JsonElement>("ReceiveIntegrationEvent", (typeName, payload) =>
{
    string type = typeName.Split(',')[0].Split('.')[^1];
    if (type == "LiveLapCompleted")
    {
        var lap = payload.Deserialize<LiveLapCompleted>(json); // your own copy of the record below
        Console.WriteLine($"{lap!.PilotName}: {lap.Duration}");
    }
});

await connection.StartAsync();
```

.NET clients that reference `NaeTime.Events.Integration` can resolve the type directly with `Type.GetType(typeName)` and deserialise into it (this is what the NaeTime web client does).

### Common fields

| Field | Type | Meaning |
|---|---|---|
| `sessionId` | guid | The session the event belongs to |
| `sessionType` | int | `0` = OpenPractice (the only type today) |
| `trackId` | guid | The session's track |
| `pilotId` | guid | |
| `pilotName` | string? | The pilot's callsign, falling back to first then last name |
| `detectionId` | guid | The pass that caused the event (use with the detection / timing endpoints) |
| `timerId` | guid | A timer (detector) |
| `lane` | int | Timer / session lane number |

### 2.1 Live timing (open practice)

| Event | Payload | Raised when |
|---|---|---|
| `LiveDetectionAssignedToSession` | `sessionId`, `sessionType`, `detectionId` | A live pass was recorded against the active session |
| `LiveDetectionOccurredWithNoActiveSession` | `detectionId` | A pass happened while no session was active |
| `LiveDetectionAssignedToPilot` | `sessionId`, `sessionType`, `trackId`, `detectionId`, `pilotId` | A live pass was matched to the pilot flying that lane |
| `LiveLapStarted` | `sessionId`, `sessionType`, `trackId`, `detectionId`, `pilotId`, `pilotName` | A pilot crossed the lap gate with no lap in progress (or after their previous lap ran over the maximum lap time) |
| `LiveLapCompleted` | `sessionId`, `sessionType`, `trackId`, `detectionId`, `pilotId`, `pilotName`, `duration` TimeSpan, `records` [`LiveLapRecord[]`](#livelaprecord) | A pilot completed a lap |
| `PilotsMostRecentDetectionChanged` | `sessionId`, `sessionType`, `trackId`, `detectionId`, `pilotId`, `utcTime` datetime | The pilot's latest pass changed |
| `PilotsMostRecentDetectionCleared` | `sessionId`, `sessionType`, `trackId`, `pilotId` | The pilot no longer has a latest pass |
| `PilotsTimingChanged` | `sessionId`, `sessionType`, `trackId`, `pilotId` | Anything in the pilot's timing changed (pass added/moved/invalidated, pack ended, limits changed…). Re-read `/api/timing/session/{sessionId}/track/{trackId}/pilot/{pilotId}/timing`. |
| `PilotMinimumLapTimeChanged` | `sessionId`, `sessionType`, `pilotId`, `minimumLapTime` TimeSpan? | The pilot's own minimum lap time was set, or reset (null) to the session's |
| `PilotMaximumLapTimeChanged` | `sessionId`, `sessionType`, `pilotId`, `maximumLapTime` TimeSpan? | As above, for the maximum |

#### LiveLapRecord

A personal best over `lapCount` consecutive laps that the lap just set. `records` is empty when the lap set none, and is ordered by `lapCount`.

| Field | Type | |
|---|---|---|
| `lapCount` | uint | Number of consecutive laps (1 = single fastest lap) |
| `record` | TimeSpan | The new best time over those laps |
| `isSessionRecord` | bool | No other pilot in the session is faster over the same number of laps |

Example:

```json
{
  "sessionId": "8b2f…", "sessionType": 0, "trackId": "11aa…",
  "detectionId": "c0de…", "pilotId": "fa11…", "pilotName": "Speedy",
  "duration": "00:00:21.4370000",
  "records": [ { "lapCount": 1, "record": "00:00:21.4370000", "isSessionRecord": true } ]
}
```

### 2.2 Races (impromptu races in open practice)

Typical order: `RaceCountdownStarted` → `RaceStarted` → `RaceHoleshot` (per pilot) → `RaceLapCompleted`… → (`RacePilotDown` / `RacePilotRecovered`) → `RaceAllPilotsDone` → `RaceFinished` (or `RaceCancelled` at any point).

| Event | Payload | Raised when |
|---|---|---|
| `RaceCountdownStarted` | `sessionId`, `sessionType`, `trackId`, `raceId`, `lapCount` uint, `startUtcTime` datetime, `lanes` [`RaceLaneDetails[]`](#racelanedetails) | A race was started; it goes green at `startUtcTime` |
| `RaceStarted` | `sessionId`, `sessionType`, `trackId`, `raceId` | The start time was reached |
| `RaceHoleshot` | `sessionId`, `sessionType`, `raceId`, `detectionId`, `pilotId`, `pilotName` | A pilot's first pass of the lap gate after the start |
| `RaceLapCompleted` | `sessionId`, `sessionType`, `raceId`, `detectionId`, `pilotId`, `pilotName`, `lapNumber` uint, `lapCount` uint, `duration` TimeSpan, plus computed `isFinishingLap` bool, `isExtraLap` bool, `extraLaps` uint, `lapsRemaining` uint | A pilot completed a race lap. `lapNumber` only counts valid passes. `isExtraLap` = a lap after already finishing (often a sign of an earlier false detection). |
| `RaceDetectionValidityChanged` | `sessionId`, `sessionType`, `raceId`, `detectionId`, `pilotId`, `pilotName`, `isValid` bool, `lapsCompleted` uint, `lapCount` uint, computed `lapsRemaining` uint | A marshal invalidated or restored one of a pilot's passes during the race |
| `RacePilotDown` | `sessionId`, `sessionType`, `raceId`, `pilotId`, `pilotName`, `lapsCompleted`, `lapCount` | A pilot went longer than their race maximum lap time without a pass (crashed / landed) or their pack was ended |
| `RacePilotRecovered` | same as `RacePilotDown` | A down pilot passed the gate again (or a correction put them back in) |
| `RaceAllPilotsDone` | `sessionId`, `sessionType`, `raceId`, `allFinished` bool | No pilot is in the air any more. The race still needs a marshal to finish it. May be raised again after corrections. |
| `RaceFinished` | `sessionId`, `sessionType`, `raceId`, `lapCount` uint, `results` [`RaceResult[]`](#raceresult) | The race was completed |
| `RaceCancelled` | `sessionId`, `sessionType`, `raceId` | The race was abandoned without a result |

#### RaceLaneDetails

| Field | Type | |
|---|---|---|
| `lane` | byte | |
| `pilotId` | guid | |
| `pilotName` | string? | |
| `frequencyInMHz` | int | |
| `frequencyName` | string? | Channel name such as `R1`; null for a custom frequency |

#### RaceResult

| Field | Type | |
|---|---|---|
| `position` | int | 1 = winner; pilots who didn't finish are placed behind every finisher |
| `pilotId` | guid | |
| `pilotName` | string? | |
| `lapsCompleted` | uint | |
| `finished` | bool | |
| `raceTime` | TimeSpan? | Start to final lap; null if they didn't finish |

Example `RaceFinished`:

```json
{
  "sessionId": "8b2f…", "sessionType": 0, "raceId": "77e1…", "lapCount": 3,
  "results": [
    { "position": 1, "pilotId": "fa11…", "pilotName": "Speedy", "lapsCompleted": 3, "finished": true, "raceTime": "00:01:05.2210000" },
    { "position": 2, "pilotId": "b0b0…", "pilotName": "Bob",    "lapsCompleted": 2, "finished": false, "raceTime": null }
  ]
}
```

### 2.3 Sessions and tracks

| Event | Payload | Raised when |
|---|---|---|
| `SessionActivated` | `sessionId`, `sessionType` | A session became the active session |
| `SessionDeactivated` | `sessionId`, `sessionType` | A session stopped being active |
| `SessionTrackChanged` | `sessionId`, `sessionType`, `trackId` | A session moved to a different track |
| `SessionLaneChanged` | `sessionId`, `sessionType`, `lane` | A session lane was added, enabled, disabled or retuned. Re-read `/api/timing/session/{sessionId}`. |
| `SessionLanePilotChanged` | `sessionId`, `sessionType`, `lane`, `pilotId` guid? | The pilot on a lane changed (null when reset) |
| `TrackTimersChanged` | `trackId` | Timers were added to / removed from a track |

### 2.4 Hardware

| Event | Payload | Raised when |
|---|---|---|
| `TimerConnectionStatusChanged` | `timerId`, `isConnected` bool | A timer connected or disconnected |
| `TimerLaneStatusChanged` | `timerId`, `lane`, `status` int (`0` Pending, `1` Confirmed, `2` Mismatched) | A lane's settings were requested (pending), confirmed by the timer, or found not to match what was requested |
| `NaeTimeNodeInterfaceConfigured` | `id`, `name`, `host`, `port` | A network NaeTime node was added or its connection changed |
| `ImmersionRCLapRFInterfaceConfigured` | `id`, `name`, `ipAddress`, `port` | A LapRF was added or its connection changed |
| `FPVGateInterfaceConfigured` | `id`, `name`, `host`, `port` | An FPVGate was added or its connection changed |
| `ELRSBackpackInterfaceConfigured` | `id`, `name`, `comPort` | An ELRS backpack was added or changed |
| `NaeTimeNodeLaneConfigured` | `timerId`, `lane`, `isEnabled`, `bandId` byte?, `frequencyInMHz`, `entryThreshold` ushort, `exitThreshold` ushort | A node lane's confirmed configuration |
| `ImmersionRCLapRFLaneConfigured` | `timerId`, `lane`, `isEnabled`, `bandId`?, `frequencyInMHz`, `threshold` float, `gain` ushort | A LapRF lane's confirmed configuration |
| `FPVGateLaneConfigured` | `timerId`, `lane`, `isEnabled`, `bandId`?, `frequencyInMHz`, `entryThreshold` byte, `exitThreshold` byte | An FPVGate lane's confirmed configuration |

### 2.5 Internal hardware requests

These are instructions from the server's core to its own hardware connectors. They're broadcast too, so they can be observed (e.g. to show "retuning…"), but integrations shouldn't need to act on them.

| Event | Payload |
|---|---|
| `NaeTimeNodeLaneSettingsChangeRequested` | `timerId`, `lane`, `isEnabled` bool?, `frequency` `{ bandId?, frequencyInMHz }`?, `entryThreshold`?, `exitThreshold`?, `passColour` uint?, `detection` `{ isAutomatic, entryPercent, exitPercent, acceptPercent, timingPercent, minimumPeakHeight, poweredMargin, flyingMovement, mergeMilliseconds }`? — null fields are left unchanged |
| `NaeTimeNodeLaneConfigurationResyncRequested` | `timerId` |
| `NaeTimeNodeLaneDetectionResetRequested` | `timerId`, `lane` |
| `NaeTimeNodeAdcAttenuationChangeRequested` | `timerId`, `attenuation` byte |
| `ImmersionRCLapRFLaneSettingsChangeRequested` | `timerId`, `lane`, `isEnabled`?, `frequency`?, `gain` ushort?, `threshold` float? |
| `ImmersionRCLapRFLaneConfigurationResyncRequested` | `timerId` |
| `FPVGateLaneSettingsChangeRequested` | `timerId`, `lane`, `isEnabled`?, `frequency`?, `entryThreshold` byte?, `exitThreshold` byte? |
| `FPVGateLaneConfigurationResyncRequested` | `timerId` |

---

## 3. SignalR – live RSSI

A live stream of the timers' signal strength (RSSI) and pass detection state, for drawing live graphs or building your own detection.

| | |
|---|---|
| Hub URL | `{base}/rssiHub` |
| Client → server | **`Subscribe(subscription: RssiSubscription)`** – replaces what this connection is sent |
| Server → client | **`ReceiveRssiBatch(batch: RssiBatch)`** |

Nothing is sent until you subscribe. Everything that arrives is batched and sent **every 100 ms**. If your client is still receiving the previous batch, the next one is **dropped** for you rather than queued, so keep the handler quick. The server forgets your subscription when the connection drops, so **subscribe again after reconnecting**. Subscribing with everything off is the same as unsubscribing.

### RssiSubscription

| Field | Type | |
|---|---|---|
| `allLanes` | bool | Send readings from every lane of every timer |
| `lanes` | byte[] (JSON array of numbers) | Lanes to send readings from when `allLanes` is false |
| `detection` | bool | Also send every lane's pass detection levels and peaks |

### RssiBatch

| Field | Type |
|---|---|
| `readings` | [`RssiValue[]`](#rssi-models) |
| `levels` | [`LaneDetectionStatus[]`](#rssi-models) (only with `detection`) |
| `peaks` | [`LanePeakDetected[]`](#rssi-models) (only with `detection`) |

### Example (JavaScript)

```js
const rssi = new signalR.HubConnectionBuilder()
  .withUrl("http://localhost:5118/rssiHub")
  .withAutomaticReconnect()
  .build();

const wants = { allLanes: false, lanes: [1, 2], detection: true };

rssi.on("ReceiveRssiBatch", batch => {
  for (const r of batch.readings) console.log(r.timerId, r.lane, r.rssi, r.utcTime);
  for (const p of batch.peaks) console.log("peak", p.lane, p.verdict, p.height);
});
rssi.onreconnected(() => rssi.invoke("Subscribe", wants));

await rssi.start();
await rssi.invoke("Subscribe", wants);
```

---

## 4. Data models

Shapes of the JSON returned by the HTTP API (property names are camelCase on the wire). `?` marks a nullable value.

### Pilot

| Field | Type |
|---|---|
| `id` | guid |
| `firstname` | string? |
| `lastname` | string? |
| `callsign` | string? |
| `hasBindingPhrase` | bool |
| `colour` | string? |

### Track

| Field | Type | |
|---|---|---|
| `id` | guid | |
| `name` | string? | |
| `detectors` | [`Detector[]`](#detector) | In order; the first is the lap gate |
| `maxLanes` | byte | |

### Detector

| Field | Type | |
|---|---|---|
| `id` | guid | The timer id |
| `name` | string? | |
| `type` | int `DetectorType` | `3` EthernetLapRF8Channel, `768` NaeTimeSerial, `1280` NaeTimeEthernet, `12288` FPVGateNetwork (flags: `1` ImmersionRC, `256` NaeTime, `4096` FPVGate) |
| `supportedLanes` | byte | |

### Session

| Field | Type |
|---|---|
| `id` | guid |
| `name` | string |
| `type` | int (`0` OpenPractice) |
| `trackId` | guid |
| `isActive` | bool |

### OpenPracticeSession

| Field | Type |
|---|---|
| `id` | guid |
| `name` | string |
| `trackId` | guid |
| `isActive` | bool |
| `minimumLapTime` | TimeSpan? |
| `maximumLapTime` | TimeSpan? |
| `attendingPilots` | guid[] |
| `lanes` | `{ lane: byte, pilotId: guid?, isEnabled: bool, bandId: byte?, frequencyInMHz: int }[]` |

### Detection

| Field | Type | |
|---|---|---|
| `id` | guid | |
| `sessionId` | guid? | |
| `trackId` | guid? | |
| `pilotId` | guid? | |
| `timerId` | guid? | |
| `isValid` | bool | |
| `lane` | byte | |
| `hardwareTime` | ulong? | The timer's own clock in microseconds |
| `clockEpoch` | uint? | Which run of the timer's clock `hardwareTime` is from |
| `utcTime` | datetime | When it happened on the server's reference clock |
| `timeUncertainty` | TimeSpan? | How far out `utcTime` could be; null if unsynchronised or added by hand |
| `isStatusSet` | bool | Validity was set by a marshal rather than automatically |

### SessionTimingInformation

Everything about a session's timing on a track, keyed by pilot id (all dictionaries are JSON objects keyed by the id string).

| Field | Type | |
|---|---|---|
| `moments` | `{ [pilotId]: TimingMoment[] }` | Every timing event for each pilot, in time order |
| `pilotDetections` | `{ [pilotId]: { [detectionId]: Detection } }` | |
| `pilotLapGroups` | `{ [pilotId]: OpenPracticeLap[][] }` | Laps grouped into runs of consecutive laps |
| `pilotLapRecords` | `{ [pilotId]: { [lapCount]: OpenPracticeLapRecord } }` | Each pilot's best time over N consecutive laps |
| `sessionLapRecords` | `{ [lapCount]: OpenPracticeLapRecord[] }` | Every pilot's record over N laps (sort by `record` for a leaderboard) |
| `pilotLastLapGateDetections` | `{ [pilotId]: detectionId }`? | Each pilot's most recent lap gate pass |

### SessionPilotTimingInfo

The same for a single pilot:

| Field | Type |
|---|---|
| `moments` | `TimingMoment[]` |
| `indexedDetections` | `{ [detectionId]: Detection }` |
| `lapGroups` | `OpenPracticeLap[][]` |
| `lapRecords` | `{ [lapCount]: OpenPracticeLapRecord }` |
| `lastLapGateDetectionId` | guid? |
| `detections` | `Detection[]` |

#### TimingMoment

| Field | Type | |
|---|---|---|
| `sessionId`, `trackId`, `pilotId` | guid | |
| `momentId` | guid? | The detection id (or race id for race moments) |
| `type` | int | `0` LapStarted, `1` SplitStarted, `2` SplitCompleted, `3` SplitSkipped, `4` DetectionDiscardedDueToMinimiumLapTime, `5` LapCompleted, `6` LapInvalidatedDueToMaximumLapTime, `7` DetectionDiscardedAsItsInvalid, `8` LapStoppedByEndOfPack, `9` EndOfPack, `10` RaceStarted, `11` LapStoppedByRaceStart |
| `duration` | TimeSpan? | Lap / split time |
| `splitNumber` | byte? | |
| `isEstimate` | bool | Timed from when the pass reached the server (timer clock not synchronised) |
| `isRaceStart`, `isSplit` | bool | Computed |

#### OpenPracticeLap

| Field | Type |
|---|---|
| `sessionId`, `trackId`, `pilotId` | guid |
| `startDetection`, `endDetection` | [`Detection`](#detection) |
| `duration` | TimeSpan |
| `splits` | `{ splitNumber: byte, endDetectionId: guid, duration: TimeSpan, isEstimate: bool }[]`? |

#### OpenPracticeLapRecord

| Field | Type |
|---|---|
| `sessionId`, `trackId`, `pilotId` | guid |
| `lapCount` | uint |
| `includedLaps` | `OpenPracticeLap[]` |
| `record` | TimeSpan |

### PilotLapTimeOverrides

| Field | Type |
|---|---|
| `pilotId` | guid |
| `minimumLapTime` | TimeSpan? |
| `maximumLapTime` | TimeSpan? |

### OpenPracticeRace

| Field | Type | |
|---|---|---|
| `raceId`, `sessionId` | guid | |
| `lapCount` | uint | |
| `countdown` | TimeSpan | |
| `startUtcTime` | datetime | When the race goes green |
| `endUtcTime` | datetime? | When it finished or was cancelled |
| `status` | int | `0` CountingDown, `1` Running, `2` Finished, `3` Cancelled |
| `pilots` | `OpenPracticeRacePilot[]` | |
| `asOfUtcTime` | datetime | Server time when read (use it to correct for clock differences) |
| `lapGateTimerId` | guid? | |
| `doneUtcTime` | datetime? | First moment no pilot was in the air |
| `isInProgress`, `allPilotsFinished`, `allPilotsDone` | bool | Computed |

#### OpenPracticeRacePilot

| Field | Type | |
|---|---|---|
| `lane` | byte | |
| `pilotId` | guid | |
| `bandId` | byte? | |
| `frequencyInMHz` | int | |
| `holeshot` | Detection? | |
| `laps`, `extraLaps` | `{ lapNumber: uint, startDetection: Detection, endDetection: Detection, duration: TimeSpan }[]` | |
| `passes` | `OpenPracticeRacePass[]` | Every lap gate pass, counted or not |
| `isFinished` | bool | |
| `raceTime` | TimeSpan? | |
| `minimumLapTime`, `maximumLapTime` | TimeSpan? | |
| `downPeriods` | `{ startUtcTime: datetime, endUtcTime: datetime? }[]` | |
| `downUtcTime` | datetime? | Set while the pilot is down |
| `timeoutUtcTime` | datetime? | When the pilot will go down without another pass |
| `lapsCompleted` | int | Computed |
| `lastPassUtcTime` | datetime? | Computed |
| `isDown` | bool | Computed |

#### OpenPracticeRacePass

| Field | Type | |
|---|---|---|
| `detection` | Detection | |
| `type` | int | `0` Holeshot, `1` Lap, `2` ExtraLap, `3` Invalid, `4` TooShort, `5` Held |
| `lapNumber` | uint? | |
| `lapTime` | TimeSpan? | |
| `raceTime` | TimeSpan | |
| `isAfterRaceDone` | bool | |

### TimerDetails

`TimerDetails`: `{ id: guid, name: string, isConnected: bool, lanes: TimerLaneDetails[] }`
`TimerLaneDetails`: `{ laneId: byte, status: int }` — status `0` Ok, `1` Pending, `2` Mismatched, `3` Unknown.

### RequestableValue

Hardware settings are reported as the value last requested and the value the timer confirmed:

```json
{ "requested": 5658, "confirmed": 5658, "confirmedMismatch": false, "isMismatch": true }
```

`confirmedMismatch` is true when the timer confirmed a different value from the one requested. (Use it rather than the computed `isMismatch`.)

### NaeTimeNode

| Field | Type |
|---|---|
| `id` | guid |
| `name` | string |
| `lanes` | `NaeTimeNodeLane[]` |
| `adcAttenuation` | RequestableValue&lt;byte?&gt; |
| `isConnected`, `host`, `port` | `NetworkNaeTimeNode` only |

`NaeTimeNodeLane`: `laneId` byte, and as `RequestableValue`s: `isEnabled` bool?, `entryThreshold` ushort?, `exitThreshold` ushort?, `bandId` byte?, `frequencyInMHz` int?, `passColour` uint?, `detection` (`{ isAutomatic, entryPercent, exitPercent, acceptPercent, timingPercent, minimumPeakHeight, poweredMargin, flyingMovement, mergeMilliseconds }`)?.

### ImmersionRCLapRF

| Field | Type |
|---|---|
| `id` | guid |
| `name` | string? |
| `isConnected` | bool |
| `lanes` | `ImmersionRCLapRFLane[]` |
| `ipAddress`, `port` | `Ethernet8ChannelImmersionRCLapRF` only |

`ImmersionRCLapRFLane`: `laneId` byte, and as `RequestableValue`s: `isEnabled` bool, `gain` ushort?, `threshold` float?, `bandId` byte?, `frequencyInMHz` int?.

### NetworkFPVGate

`{ id, name, isConnected, lanes: FPVGateLane[], host, port }`
`FPVGateLane`: `laneId` byte, and as `RequestableValue`s: `isEnabled` bool?, `entryThreshold` byte?, `exitThreshold` byte?, `bandId` byte?, `frequencyInMHz` int?.

### Desired lanes

What the active session wants a timer's lanes set to (null = no preference):

- `DesiredNaeTimeNodeLane`: `{ laneId, isEnabled?, entryThreshold?, exitThreshold?, bandId?, frequencyInMHz? }`
- `DesiredImmersionRCLapRFLane`: `{ laneId, isEnabled?, gain?, threshold?, bandId?, frequencyInMHz? }`

### Interface

- `Interface`: `{ id: guid, name: string?, type: int }` — type `1` ELRSBackpack
- `SerialELRSBackpackInterface`: `{ id: guid, name: string?, comPort: string }`

### Probe results

- `NaeTimeNodeProbeResult`: `{ connected: bool, laneCount: byte?, lanesPerModule: string? (base64 byte[]), error: string? }`
- `FPVGateProbeResult`: `{ connected: bool, laneCount: byte?, firmwareVersion: string?, error: string? }`

### Lane settings bodies

Every property optional; null leaves the setting as it is.

```jsonc
// NodeLaneSettings
{
  "isEnabled": true,
  "frequency": { "bandId": 4, "frequencyInMHz": 5658 },
  "entryThreshold": 60000, "exitThreshold": 55000,       // 0–65535
  "passColour": 16711680,                                 // 0xRRGGBB, 0 = no flash
  "detection": {                                          // NodeDetectionSettings – all fields required if present
    "isAutomatic": true,
    "entryPercent": 65,      // 1–99
    "exitPercent": 40,       // 1–99
    "acceptPercent": 50,     // 0–100
    "timingPercent": 10,     // 0–99
    "minimumPeakHeight": 5000, // ≥ 1
    "poweredMargin": 1000,
    "flyingMovement": 400,
    "mergeMilliseconds": 250  // 0–2000
  }
}
// LapRFLaneSettings
{ "isEnabled": true, "frequency": { "bandId": null, "frequencyInMHz": 5800 }, "gain": 59, "threshold": 800 }
// GateLaneSettings
{ "isEnabled": true, "frequency": { "bandId": 4, "frequencyInMHz": 5658 }, "entryThreshold": 72, "exitThreshold": 68 }  // 0–255
```

### Clock sync

`TimerClockSync`

| Field | Type | |
|---|---|---|
| `timerId` | guid | |
| `isSynchronised` | bool | The timer's times are being mapped onto the reference clock |
| `isRoundTrip` | bool | Synchronised by asking the timer for its time (more accurate) |
| `clockEpoch` | uint? | |
| `hardwareTimeNowMs` | double? | |
| `driftPpm` | double | |
| `uncertaintyMs` | double? | |
| `bestRoundTripMs` | double? | |
| `bucketCount` | int | |
| `lastSampleUtcTime` | datetime? | |
| `epochChanges` | int | Clock restarts since the server started |
| `rejectedRoundTrips` | int | |

`ClockSyncPass`: `{ timerId: guid, lane: byte, utcTime: datetime, uncertaintyMs: double?, receivedUtcTime: datetime }`

### TuningProfile

`TuningProfileSummary`: `{ id: guid, name: string, isActive: bool }`

`TuningProfile`

| Field | Type |
|---|---|
| `id`, `name`, `isActive` | |
| `naeTimeNodeDefaults` | `{ adcAttenuation? }` |
| `naeTimeNodeLaneDefaults` | NodeLaneTuning shape (see [§1.9](#19-tuning-profiles)) |
| `immersionRCLapRFLaneDefaults` | `{ gain?, threshold? }` |
| `fpvGateLaneDefaults` | `{ entryThreshold?, exitThreshold? }` |
| `naeTimeNodeOverrides` | `{ timerId, tuning }[]` |
| `naeTimeNodeLaneOverrides` | `{ timerId, lane, tuning }[]` |
| `immersionRCLapRFLaneOverrides` | `{ timerId, lane, tuning }[]` |
| `fpvGateLaneOverrides` | `{ timerId, lane, tuning }[]` |
| `naeTimeNodePilotOverrides` | `{ pilotId, tuning }[]` |
| `immersionRCLapRFPilotOverrides` | `{ pilotId, tuning }[]` |
| `fpvGatePilotOverrides` | `{ pilotId, tuning }[]` |

Tuning settings objects also carry computed `isEmpty` (and `isComplete` for node lanes).

Built-in defaults: node lane `isAutomatic=true, entry 65 %, exit 40 %, accept 50 %, timing 10 %, minimumPeakHeight 5000, poweredMargin 1000, flyingMovement 400, merge 250 ms, thresholds 60000`; node `adcAttenuation=3`; LapRF `gain=59, threshold=800`; FPVGate `entry=72, exit=68`.

### RSSI models

| Model | Fields |
|---|---|
| `RssiValue` | `timerId` guid, `lane` byte, `rssi` float, `hardwareTime` ulong? (µs), `clockEpoch` uint?, `utcTime` datetime |
| `LaneDetectionStatus` | `timerId`, `lane`, `activity` int (`0` Empty, `1` Powered, `2` Flying, `3` Passing), `isLearning`, `isManual`, `isTesting` bool, `empty`, `floor`, `noise`, `movement`, `typical`, `entry`, `exit`, `peak` ushort (timer RSSI scale), `hardwareTime`?, `clockEpoch`?, `utcTime` |
| `LanePeakDetected` | `timerId`, `lane`, `verdict` int (`0` Accepted, `1` TooSmall, `2` BelowTypical, `3` TooLong), `passUtcTime` datetime, `duration` TimeSpan, `peak`, `floor`, `typical` ushort, `hardwareTime`?, `clockEpoch`?, computed `height` int |
| `LaneDetectionHistory` | `levels` LaneDetectionStatus[], `peaks` LanePeakDetected[] |
| `RssiStorage` | `practiceBufferLength` TimeSpan, `databaseSizeBytes` long |
| `RaceRssiSummary` | `raceId` guid, `readingCount` long, `firstUtcTime`, `lastUtcTime` |
| `RssiPeriod` | `raceId` guid? (null = rolling practice buffer), `readingCount`, `firstUtcTime`, `lastUtcTime` |
