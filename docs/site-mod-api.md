# dow4painter.com mod data API

Store your mod's data with a Dawn of War IV scheme code on dow4painter.com, and read it back when a player redeems the code. Your mod calls the site itself, so DoW4 Painter does not need to be installed.

Typical use: when the player clicks "Create scheme code" in the Army Painter, your mod uploads what it changed on the scheme (for example which helmets it swapped in). When someone redeems that code, your mod fetches the data and applies it.

Questions: Andreas (Uriel1339) on Discord, or admin@dow4painter.com.

## Upload: `POST https://dow4painter.com/wp-json/dow4/v1/extras/mod`

JSON body:

| Field | Required | What |
|---|---|---|
| `code` | yes | The scheme code: 6 characters, `A-Z a-z 0-9 _ -`. Case matters. |
| `mod` | yes | Your BepInEx plugin GUID, lowercase: `a-z 0-9 . _ -`, 3 to 63 characters, starting with a letter or digit. Example: `remforge.dow4.markvii`. |
| `key` | yes | Your install's secret key: 32 to 64 characters, `A-Z a-z 0-9 _ -`. See "Who can change it". |
| `version` | yes | Always `1` (the API version). Put your own format version inside `data`. |
| `data` | yes | Any JSON value: object, array, text, number, true/false or null. At most 4,096 bytes as JSON, nested at most 30 levels. |
| `scheme` | no | `{ "title": "...", "faction": "...", "author": "..." }`. See "Screenshots wanted". |

Answer (200):

```json
{ "ok": true, "code": "Ab1_x8", "mod": "remforge.dow4.markvii", "updated": 1765650000, "wanted": "https://dow4painter.com/requests/?view=screenshots#wanted-123" }
```

- `updated`: when it was stored (Unix time).
- `wanted`: the code's entry on the site's "Screenshots wanted" list, or `null` (no `scheme` sent, the code already has a scheme page, the entry waits for a moderator, or the daily limit was reached).

Uploading again with the same `code`, `mod` and `key` replaces your data.

## Read: `GET https://dow4painter.com/wp-json/dow4/v1/extras/<code>`

Public, no key needed. Cached for 60 seconds.

```json
{
  "code": "Ab1_x8",
  "mod": {
    "remforge.dow4.markvii": { "version": 1, "data": { "helmets": "mk7" }, "updated": 1765650000 }
  }
}
```

Read only your own entry under `mod`. The answer can hold other entries too (other mods, DoW4 Painter's `decals`, `mods` and `paint`): ignore them. A code with nothing stored answers 404 `{"error":"none"}`.

## Who can change it

- The first upload for a code and your mod id owns that entry. The site keeps only a one-way hash (SHA-256) of the key.
- Later uploads for that code and mod id need the same key; any other key gets 403 `not_owner`.
- Each mod's entry is separate: your key never touches another mod's data for the same code.
- Make one random key per install the first time your mod runs (for example 48 characters from `A-Z a-z 0-9`), save it in your config folder, and send it with every upload. Never ship a fixed key in your DLL: anyone could then overwrite your players' entries.
- A player who lost the key can ask us to delete the entry (see Privacy).

## Screenshots wanted

Send `scheme` with the upload and the site lists the code on its "Screenshots wanted" page, where other players redeem it, take screenshots and share it. This happens only if no scheme page and no Screenshots wanted entry has the code yet.

- `title`: the scheme's name. Cut at 80 characters, plain text, no links. Without one the entry is called "Code Ab1_x8".
- `faction`: the army. Either the game's name (`SpaceMarine`, `Ork`, `Necron`, `AdeptusMechanicus`) or the site's (`space-marines`, `orks`, `necrons`, `adeptus-mechanicus`). An army the site doesn't know shows as "Faction unknown"; the upload still works.
- `author`: the name to credit, cut at 60 characters, no links. Send it only if the player wants that name shown. Without it the entry says "Unknown".
- Entries go live at once, unless a word filter flags them or the site has review switched on: then a moderator checks them first.
- Limits: 20 entries a day per connection, 300 a day for the whole site. Past that the data is still stored, only the entry is skipped.

## Limits and errors

- Body at most 64 KB; `data` at most 4,096 bytes.
- 30 uploads an hour per connection (shared with DoW4 Painter's own uploads from the same PC), 1,000 new entries a day for the whole site.
- Errors answer `{"error": "...", "detail": "..."}`:

| Status | error | Meaning |
|---|---|---|
| 400 | `invalid` | A field is missing or wrong; `detail` says which (e.g. `data: over 4096 bytes as JSON`). |
| 403 | `not_owner` | Another key owns this code's entry for your mod. |
| 403 | `blocked` | The connection is blocked by the site. |
| 429 | `rate_limited` | Over 30 uploads this hour. Try later. |
| 429 | `busy` | The site took too many new codes today. Try tomorrow. |
| 503 | `busy` | Storing failed. Try again. |

Upload from a background thread and never let a failed upload stop the game: the code works in the game without the site.

## Example

```bash
curl -X POST https://dow4painter.com/wp-json/dow4/v1/extras/mod \
  -H "Content-Type: application/json" \
  -d '{"code":"Ab1_x8","mod":"remforge.dow4.markvii","key":"k7Qw2...your-install-key...9xZ","version":1,
       "data":{"v":1,"helmets":"mk7","off":["sm_scout"]},
       "scheme":{"title":"Templars of Caliban","faction":"SpaceMarine","author":"WhiskyWaffle"}}'

curl https://dow4painter.com/wp-json/dow4/v1/extras/Ab1_x8
```

## Privacy

- `data` is stored exactly as sent and is never shown on a page. Anyone with the code can read it through the GET above, so put no personal data in it.
- No account, name, IP address or other details are stored with it: only your mod id, the data, the key hash and the upload time.
- Only the install that created an entry can change it (the key above).
- The site's admins can delete any entry, for example when a player asks (admin@dow4painter.com or the contact form on the site).
- The scheme title, army and author name you send in `scheme` become public on the Screenshots wanted list.
- Treat data you read back as untrusted: a redeemed code brings data another player's PC wrote. Parse it defensively, clamp numbers, ignore unknown fields, never run it or use it as a file path.

## Made with mods

Schemes on the site can carry a "Made with mods" tag that links to the mod on Nexus Mods. For mods we know, the site sets it from your entry: Rem-Forge Mark VII's `remforge.dow4.markvii` gives "Mark VII helmets" when its `data` isn't empty (`null`, `false`, `0`, `""`, `{}` or `[]`). To get a tag for your mod, ask Andreas.
