# Placed patrol routes

One JSON file per map, holding every game version's routes for it. A route's
`id` is the patrol route id in the spawn table's patrol column, and spawns
naming it walk it; every other patrol walks a route generated around its spawn.

**Versions.** A route with no `gameVersions` was recorded on 1.1.4 and is the
base for every version. Another version walks it only while it still fits
there: a spawn in that version's table names its id and stands within 20 yards
of one of its stops. A route that names `gameVersions` replaces the base route
of the same id in those versions, and one with `"absent": true` instead of
stops says no route is placed there.

A version is named exactly (`"4.2.21"`) or with every later one (`"2.2.0+"`).
When several entries cover a version, the most particular wins: an exact
version, then the range starting latest, then the base. So `"2.2.0+"` with a
`"4.2.21"` entry beside it means "this route from 2.2.0 on, except in 4.2.21".
Two entries naming the same version or the same range for one id would leave a
patrol with two routes; the server refuses to start, and the tests fail, on one.

The editor is sent the routes this server's version walks, untagged, and sends
them back the same way. On 1.1.4 they become the base; on another version a
route that differs from the base becomes that version's own, a base route left
out is marked absent there, always as that exact version; the base and any
range are never changed.

```json
{
  "mapId": 13,
  "routes": [
    {
      "id": 4541,
      "stops": [
        {"x": 0, "y": 0, "z": 0, "pauseSeconds": 6},
        {"x": 10, "y": 0, "z": 0, "pauseSeconds": 0}
      ]
    },
    {
      "id": 4541,
      "gameVersions": ["2.2.0+"],
      "stops": [
        {"x": 2, "y": 0, "z": 0, "pauseSeconds": 6},
        {"x": 12, "y": 0, "z": 0, "pauseSeconds": 0}
      ]
    },
    {"id": 4541, "gameVersions": ["4.2.21"], "absent": true}
  ]
}
```

Record routes with the patrol editor in `ubiquitous-client` (admin panel, "Patrol
editor"): pick a walker to go to it, stand where it stops, in a video of the
live game or on a live server, and press "Stop here". Save sends the file to
the server (`patrol.save`, admins only), which writes it here and walks its
routes at once. A file can also be uploaded from disk and saved the same
way.
