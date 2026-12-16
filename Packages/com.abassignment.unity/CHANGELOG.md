# Changelog

## [2.4.0] - 2026-12-16

Keep each device's bucket across a percentage change (ramp).

- New optional field `bucketing_experiment_id` in `metica_assignment`: the hash salt in place of `experiment_id`, so a new `experiment_id` with a new percentage keeps every device's bucket and only devices between the old and the new share change group. A higher percentage only moves Baseline devices to Metica. Absent means the salt is `experiment_id`, as before. The field follows the `experiment_id` format rules, except that its percentage segment is not compared with `metica_percentage`; a value whose field is not a string or does not match the format is rejected like any invalid value. 2.3.0 and earlier ignore the field and split every device again.
- `upliftAssignment` carries `bucketing_experiment_id` (string) and `bucket` (long, 0 to 9999) after `metica_percentage`, for assigned sessions that are not client-managed.
- Firebase tool: `set --ramp` writes the field from the published value (its own `bucketing_experiment_id`, else its `experiment_id`), and refuses another game's id or an unchanged percentage. `set`, `enable` and `disable` under the same `experiment_id` keep the field. The tool warns that builds on Unity library 2.3.0 or earlier split every device again.
- A device that updates from 2.3.0 while a value with the field is live hashes the same cached value with the new salt, so its group can change once under the same `experiment_id`.

Runtime fixes:

- The library's own assignment and request log lines no longer contain the generated user id, the provider user id, a game-supplied id or a request body, in any build. Exception and transport error texts are logged as received. The group and client-assignment lines leave the ids out, and the per-request line in the Editor and development builds shows the host, the number of events and their names. Same texts as the iOS library. Use `EventLogged` to see an event's fields.
- A valid remote value now decides the session even when saving it to PlayerPrefs throws; the failure is logged as an error. Before, the exception left the value unused, so a kill switch (`"enabled": false`) received before the group was needed did not apply and the session used the older cached value.
- If reading the stored event queue throws at session start, the session no longer writes the queue, so the stored events are kept and sent in a later session. This session's events are still sent, but are not stored. Before, the first new event overwrote the stored queue and its events were lost.
- The request body no longer depends on the game's global Json.NET settings (`JsonConvert.DefaultSettings`). Before, a naming strategy that renames dictionary keys turned `eventType` into `event_type`, and `EscapeNonAscii` changed the bytes of non-ASCII ids.
- The `SetDebugOverride` info log now says the override applies the next time the group is decided (in this session if nothing has read `Current` yet), as the iOS library says. Before, it said "from the next session".
- `custom_user_ids` (the `AddCustomUserId` pairs) never cuts an id. When the pairs do not fit in 200 characters, the pairs that do not fit are left out whole, with one error per source, worded as in the Android and iOS libraries. Before, the string was cut at 200 characters with `...[truncated]`, which could send a partial id.
- A pair longer than 200 characters before URL encoding is left out of `custom_user_ids` before it is encoded. Before, an id of about 65,000 characters made Mono's `Uri.EscapeDataString` throw.
- A stored event that cannot be sent (a number nested in an object or array, or a number outside the double range; only edited or damaged storage has one) is dropped with a warning, and the stored queue is written again at once. Before, a nested number was sent as `{"Raw":"1"}`, and an out-of-range number made the stored queue fail to load on every start, so it was never sent.
- A `\u` escape in a config value needs four hex digits. Before, Mono accepted two hex digits followed by NUL characters, which the Android and iOS libraries reject.
- The error for a malformed `experiment_id` or `bucketing_experiment_id` names the format `<studio>_<game>-<YYYYMMDD>-<metica_percentage>`, as the tool and the docs do. Before, it said `<game-applovin-id>-<YYYYMMDD>-<metica_percentage>`.

## [2.3.0] - 2026-12-04

Every event carries the game's app version again, so assignment events can be split by build (MET-18633).

- New top-level field `appVersion` on `upliftAssignment`, `upliftConfigFetch`, `upliftAdsInit` and `upliftCustomIdMapping`, after `platform`. The value is `Application.version`, read once at session start. It is the field the Metica SDK sends on its own events; in the `uplift_assignment`, `uplift_config_fetch` and `uplift_ads_init` tables it fills the `appversion` column, which 1.1.0 to 2.2.1 left empty.
- The version is stored with each queued event (new key `app_version` in `metica_assignment_queue_v1`), so an event queued by one build and sent by the next keeps the version of the build that logged it. Events queued by 2.2.1 or earlier are sent without `appVersion`.
- An empty version leaves the field out; a version longer than 200 characters is cut like a payload string.
- `customPayload`, the request URL and the `EventLogged` payload are unchanged.

## [2.2.1] - 2026-10-27

2.2.0 had the same code, but its package.json still said 2.1.0 and these changes had no release heading. 2.2.1 fixes the package version and the changelog only.

Custom id mapping and client-managed assignment. Automatic assignment, its events and the existing API are unchanged.

- `ABAssignment.ReportCustomId(customId, source = null)` sends a new `upliftCustomIdMapping` event that maps a game id to `ABAssignment.UserId` (carried in `assignment_user_id`). It works at any time, before or after `Initialize` and the group decision, and never decides the group. `AddCustomUserId` is unchanged.
- `ABAssignment.SetAssignmentMode(AssignmentMode.ClientManaged)` and `ABAssignment.ReportClientAssignment(group, providerUserId, experimentId = null)` let a game that splits players itself report its group and the user id its ad stack used (null until known; reporting it later sends one more event). `upliftAssignment` then has `config_source = "client_managed"`, `assignment_user_id` and, once known, `provider_user_id`. The mode is per session and must be set before the group is needed.

## [2.1.0] - 2026-10-23

Runtime: the kill switch wins over the debug override and one ads-init retry after a low-memory skip. Firebase tool: `enable`, and protection against re-assigning every device by accident.

### Runtime

- With `"enabled": false`, `SetDebugOverride(Group.Metica)` no longer routes to Metica in development builds. A warning, `Debug override ignored: the kill switch is on`, says why. Release builds were never affected.
- After `ReportAdsInit(SkippedLowMemory)`, one later `Started` plus one outcome is sent as a second `upliftAdsInit` row, with `elapsed_ms` and the 30-second `pending_timeout` counted from that `Started`. Before, the skip blocked the real outcome. A session can now have two `upliftAdsInit` rows this way (as it already could with `pending_timeout` and a late outcome), so analysis should take the last row per `session_id`.
- Only one retry is allowed per session. `Started` twice, `Started` after `Failed` or `Succeeded`, and a second outcome are still ignored with a warning.
- The off-thread error when the group is first needed off the main thread now says what to do: read `Current` once on the main thread before any ad call.

### Firebase tool

- New `enable` command, the mirror of `disable`: keeps `experiment_id` and `metica_percentage` and sets `enabled` to true.
- `set` refuses to publish an `experiment_id` other than the one devices use, and exits with code 2. Re-running the original `set` command on a later day used to publish a new id (the date defaults to today) and re-split every device. Pass `--new-experiment` to start a new experiment on purpose. Scripts that run `set ... --yes` to change the experiment need the new flag.
- When the published value is missing or invalid, devices keep their last valid cached value, so the tool looks up the last valid `experiment_id` in the Remote Config version history and protects that one.
- `enable` and `disable` now work when the published value is missing or invalid: pass `--experiment-id` with the last valid id (the error names it). Another id needs `--new-experiment`. Before, `disable` refused, and the only way out was `set`.
- A malformed `--experiment-id` for `enable` and `disable` is rejected before credentials are loaded.

## [2.0.0] - 2026-10-22

Renamed from Metica Assignment to AB Assignment. The package id, assembly, namespace and the two public types changed; behaviour, events and stored data did not.

### Migration

In `Packages/manifest.json`, replace

```json
"com.metica.assignment": "https://github.com/meticalabs/metica-assignment-unity.git?path=/Packages/com.metica.assignment#v1.3.0"
```

with

```json
"com.abassignment.unity": "https://github.com/meticalabs/ab-assignment-unity.git?path=/Packages/com.abassignment.unity#v2.0.0"
```

An embedded copy moves from `Packages/com.metica.assignment` to `Packages/com.abassignment.unity`. A `testables` entry changes the same way.

A sample imported from 1.x (`Assets/Samples/Metica Assignment/...`) is not updated by the package upgrade and stops compiling. Delete it and import the sample again, or apply the table below to it and to any code copied from it.

| 1.x | 2.0.0 |
|---|---|
| `com.metica.assignment` | `com.abassignment.unity` |
| `using Metica.Assignment;` | `using AB.Assignment;` |
| asmdef reference `Metica.Assignment` | `AB.Assignment` |
| `MeticaAssignment` | `ABAssignment` |
| `MeticaAssignmentOptions` | `ABAssignmentOptions` |
| Log prefix `[MeticaAssignment]` | `[ABAssignment]` |
| Firebase tool `tools/metica_assignment.mjs` | `tools/ab_assignment.mjs` |
| Sample namespace `MeticaAssignmentSample` | `ABAssignmentSample` |
| Sample classes `MeticaAssignmentStartup`, `MeticaAssignmentRemoteConfig`, `MeticaAssignmentAds` | `ABAssignmentStartup`, `ABAssignmentRemoteConfig`, `ABAssignmentAds` |

Unchanged: the Firebase parameter `metica_assignment` and its fields, `Group.Metica` and `RunMetica`, the event names and payloads, and the PlayerPrefs keys (`metica_assignment_*_v1`), so a device keeps its user id, group and queued events when it updates from 1.x. The `asmdef` and script GUIDs are unchanged.

## [1.3.0] - 2026-10-22

An invalid custom domain is an error.

- `MeticaAssignment.Initialize` throws `ArgumentException` when `MeticaAssignmentOptions.CustomDomain` is set but invalid, with the same validation message as the Metica SDK. Before, the package logged an error and sent to Metica production, as the SDK does. Now nothing is sent and the package stays uninitialised, so a later `Initialize` with a valid value works. Events logged in the meantime stay queued.
- Null or blank `CustomDomain` still means Metica production. The validation rules are unchanged.

## [1.2.0] - 2026-10-22

Custom domain support; development-only options removed.

- Added `MeticaAssignmentOptions.CustomDomain` for setups that run Metica on a dedicated cluster under their own domain. It takes the same value and follows the same rules as the Metica SDK's custom domain: a host with an optional scheme and port, normalised to `scheme://host[:port]`. Null or blank means Metica production. An invalid value is logged as an error and Metica production is used. A custom domain has no relay host.
- Removed `MeticaEnvironment` and `MeticaAssignmentOptions.Environment`. Events go to Metica production unless `CustomDomain` is set.
- Removed `MeticaAssignmentOptions.BaseUrl`. Use `CustomDomain`; unlike `BaseUrl`, it rejects a path.
- The `Initialize` log line now names the ingestion host: `Events go to Metica ingestion at <base URL> for app <app id>.`

## [1.1.0] - 2026-10-22

Events carry only the fields the uplift analysis needs.

- Removed from every event: `appVersion`, `osVersion`, `buildNumber`, `deviceModel`, `deviceManufacturer`, `deviceType`, `deviceMemory`, `locale`, `localTimezone`, `country`. Each event now has `eventType`, `eventId`, `appId`, `eventTime`, `userId`, `platform` and `customPayload`. The event payloads are unchanged.
- Removed the `sdkVersion` and `route` query parameters.
- Events queued on the device by 1.0.0 are sent without their stored device fields.
- Removed the `com.unity.modules.androidjni` dependency (it was only used to read device fields).
- READMEs list exactly what is sent.

## [1.0.0] - 2026-10-21

First public release.

- Deterministic on-device assignment of each device to the Metica group or the Baseline group, from one Firebase Remote Config parameter (`metica_assignment`). SHA-256 bucket, salted with the full experiment id.
- `MeticaAssignment.Initialize(new MeticaAssignmentOptions(appId, apiKey))`: the package sends its three events (`upliftAssignment`, `upliftConfigFetch`, `upliftAdsInit`) to Metica ingestion itself, in the same request format as the Metica SDK's custom events. No Metica SDK needed for this.
- Persisted event queue with retries, backoff and a relay host fallback in production; events are validated before they are queued.
- Optional `MeticaAssignment.EventLogged` event with read-only copies of each event for your own analytics.
- Kill switch (`enabled`), placement tags (`TagPlacement`), consent status, custom user ids, debug override for development builds.
- Basic integration sample and EditMode tests.
