# Placed patrol routes

One JSON file per map and game version. A route's `id` is the patrol route id in
the spawn table's patrol column, and spawns naming it walk it; every other
patrol walks a route generated around its spawn.

`gameVersions` names the builds whose creatures the routes were recorded on. A
server reads only the files naming the version it plays (1.1.4 for a package
whose build is not known), since another build may move, rename or drop the
patrols a route id names. A file without the field is 1.1.4's. A route saved
from the editor names the server's version; a file of another version is never
overwritten, so save that version's routes under a name of their own, such as
`map-13-2-2-0.json`.

```json
{
  "mapId": 13,
  "gameVersions": ["1.1.4"],
  "routes": [
    {
      "id": 4541,
      "stops": [
        {"x": 0, "y": 0, "z": 0, "pauseSeconds": 6},
        {"x": 10, "y": 0, "z": 0, "pauseSeconds": 0}
      ]
    }
  ]
}
```

Record routes with the patrol editor in `ubiquitous-client` (admin panel, "Patrol
editor"): pick a walker to go to it, stand where it stops, in a video of the
live game or on a live server, and press "Stop here". Save sends the file to
the server (`patrol.save`, admins only), which writes it here and walks its
routes at once. A file can also be uploaded from disk and saved the same
way.
