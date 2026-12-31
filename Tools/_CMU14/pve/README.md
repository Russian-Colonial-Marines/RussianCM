# RuCM PvE

Для отдельного сервера используйте [server.toml](server.toml) и сборку из ветки `pve`.
Шаблон включает `cmu.game.pve_lobby` и режим `CMUPveOperation`. Он использует отдельную
базу SQLite и не публикует сервер в хабе. Для запуска укажите свой адрес сервера.
Подключать базу основного сервера можно только после установки совместимой версии
сохранений на обоих серверах и миграции основного сервера.

1. В лобби откройте «Операция PvE» командой `cmu-operation`. В разделе «Панель ведущего» администратор может назначить ведущего.
2. В разделе «Подготовка» выберите планету, взводы, корабли и технику. При необходимости сохраните черновик карты и выберите «На этот раунд».
   Обеим сторонам доступны USS George Bush в двух версиях, USS Riptide, USCSS Daybreak, USS Golden Arrow и USCSS RedNeck. Нажмите «Применить карту и состав сил».
3. В разделе «Роли и комплекты» задайте доступ, комплекты и места появления. Можно вставить [пример состава](squad.tsv) через буфер обмена.
   Чтобы указать место вручную, нажмите «Выбрать точку появления на тактической карте», отметьте свободную клетку основного уровня и нажмите «Выбрать эту клетку». После смены карты выберите точку заново.
4. Опубликуйте состав. Игроки выбирают приоритеты в разделе ролей персонажа на вкладке PvE и подтверждают готовность в лобби.
5. Запустите таймер. Управлять отрядами ИИ можно через `cmu-squads`.

Ниже приведено подробное руководство на английском языке.

Open **PvE operation** in the lobby or the admin menu’s **Round** tab. The command is `cmu-operation`.
An active admin with Admin, Round and Spawn can select a connected account in **GM tools** and choose **Appoint GM**.
A single star identifies a GM for this round. Select **Until revoked** for a standing GM (two stars).
A standing appointment survives round changes, reconnects and restarts. It is stored by account ID under
the PvE server's own data directory in **CMUPveGameMasters**. It never creates a main-server rank.
Use **Revoke GM** for either type, including offline standing appointments. An appointed GM cannot appoint
others. A temporary grant also ends on a disconnect or permission reload. Existing staff keep their own
permissions. The grant covers Admin, Round, Spawn and the appointing admin’s available Fun, Mapping,
AdminGhost, GhostSenses, FreeZoom and PlayerList flags. Only appoint trusted operators.

## Join an operation

Open **Customize → PvE**. Set one role to **High** and use **Medium** and **Low** for backups.
Choosing a new High moves the previous High to Medium. **Never** removes an application.
Click **Why locked?** for the requirements. Use the loadout and rank buttons
where available. **GM kit** and **GM rank** mean the GM supplies that part of the role.
The clothing preview uses regular equipment. Save your character edits, return to the lobby and ready up.
The top of the PvE tab shows whether you are ready and have a choice. Reopening Customize keeps
your ready status. High gives priority in the roll. It does not guarantee a place.

The PvE server sets `cmu.game.pve_lobby = true` and uses the **PvE operation** preset. Shepherds’ Pride
is the starting map. The game skips mode, map, platoon and ship votes. Each new lobby starts with a squad leader, corpsman,
automatic rifleman and five riflemen. No GM action is needed to pick a role. A published roster
replaces the default. Eligible priorities carry over when the same jobs remain available.
The list applies to this round only. **Reset priorities** clears your applications. Saved job
preferences for other modes stay intact. Normal eligibility still applies.
Unassigned players remain in the lobby. Late join lists only open, eligible roles with a free place.
Reservations are checked again on late join. Ghost roles and admin-created characters are separate.

With `cmu.game.pve_lobby` enabled, internal bleeding drains a quarter of the usual blood per tick.
External bleeding and treatment are unchanged.

## Prepare the operation

1. In **Setup**, choose the planet and any platoons. Choose **None** to omit either side.
   Each active side can use the USS George Bush, its legacy version, the USS Riptide,
   the USCSS Daybreak, the USS Golden Arrow or the USCSS RedNeck. Select **No ship** for ground deployment.
   Choose **Apply map & units**. **Aircraft & vehicles** controls starting dropships, fighters,
   lift vehicles and equipment separately per side. Choosing custom aircraft with none checked
   disables aircraft spawns for that side. Changing a platoon resets its supply choices.
2. Enter an operation name and an optional briefing. The bottom-right deployment card shows the name,
   in-game date, time and location at round start and on the first outbound dropship per carrier.
   A short briefing supplies the title if the name is empty. Keep the roster, add missing marine roles
   or start an empty draft. Only the published roster can supply PvE station jobs.
3. Select **Add role** and search for a job. Choose a side and a platoon to see that unit’s job names.
   **Add matching** adds every filtered job that is missing from the draft. Select a job to use or edit it.
   **Follow side** tracks the platoon set in Setup. Choose a specific platoon on an individual military job
   to issue its equipment, language and unit profile while keeping the original station job and side.
   A job has one assignment per roster. Existing job eligibility and bans still apply.
   New roles have no player limit until you enable **Limit players**.
   Under **Access**, leave accounts blank for an open role. For a reservation, use **Add to role**
   on connected accounts or paste names or UUIDs. Separate entries with spaces, newlines or commas.
   Offline accounts require UUIDs.
4. Set the lock duration in minutes from publication. Zero keeps a reservation until round cleanup.
   Re-publishing the same roster and duration keeps its original deadline. In **Access**, check
   **No playtime required** to waive the job’s usual hours at round start and late join. Leave it off
   with zero minutes for normal job timers or add an overall minimum in minutes. In pasted rosters,
   use -1 in the playtime column for the waiver. Bans, whitelists, other character requirements,
   reservations and event codes still apply.
5. In **Gear & rank**, keep the platoon kit, select **Field kit** for a job’s preview outfit when
   available, or pick a preset. Open **Edit kit**. Select a worn slot on the left and click an item picture
   to replace what’s there. Use **+ Hand item** or **+ Pack item** to add supplies. Click again for another.
   Use **Remove item**, **Restore slot**, or **Undo** to revise the kit. **Use this kit** returns to the job.
   **Job default** restores personal loadouts. GM kits replace personal loadouts and keep job identity setup.
   Pack items need storage space. The slot filter checks clothing flags. Items that do not fit or cannot
   be carried may be discarded at spawn.
   In **Languages**, grant up to 16 additional languages or replace the normal starting set.
   In **Spawn**, choose **Planet**, **GOVFOR ship** or **OPFOR ship** and open **Pick spawn on Tactical Reconstruction**.
   Scroll to zoom, drag with the right mouse button to pan, then click an open tile and choose **Use this tile**.
   The preview shows the main level of the applied map, including the selected saved draft. Pick again if you
   change maps. You can also keep normal deployment, select a marked point, or enter coordinates manually
   (world coordinates for the planet, grid coordinates for a ship).
   Missing grids, space and blocked tiles fall back to normal spawning and report an admin alert.
6. Use **Save role** for each job. In **Review & start**, check the roster, then choose
   **Publish to players**. A PvE roster needs at least one role. **Reload published** discards local
   changes. Start the timer when players are ready.

## Add a ship to the PvE menu

For an existing carrier, add `pveShip: true` to its `gameMap` prototype. Both sides use
this list. Leave `possibleships` in `platoons.yml` alone unless changing platoon defaults.

For a new carrier, save the map under `Content.CMU/Resources/Maps/CMU14/Ships/`.
For example, a map saved as `Kestrel/kestrel.yml` can use the following prototype in
`Content.CMU/Resources/Prototypes/CMU14/Maps/Ships/Kestrel/kestrel.yml`.

```yaml
- type: gameMap
  id: CMUUSSKestrel
  mapName: USS Kestrel
  pveShip: true
  mapPath: /Maps/CMU14/Ships/Kestrel/kestrel.yml
  minPlayers: 0
  maxRandomOffset: 0
  randomRotation: false
  stations:
    CMUUSSKestrel:
      stationProto: StandardUNMCWarship
      components:
      - type: StationNameSetup
        mapNameTemplate: 'USS Kestrel'
```

Use a unique `CMU` ID. The key under `stations` must match the main grid’s `BecomesStation.id`
in the saved map. The key can differ from the prototype ID, as on
[Riptide](../../../Content.CMU/Resources/Prototypes/CMU14/Maps/Ships/Legacy/USSRiptideStandard.yml).
For multiple decks, see [the Bush](../../../Content.CMU/Resources/Prototypes/CMU14/Maps/Ships/USSBush/USSBushRedux.yml).

Place spawn points including `SpawnPointLatejoin`, and one `dropshipdestshipmarker` per transport bay.
Check clearance for the intended aircraft. Bake the grid’s atmosphere with `fixgridatmos` before saving
and check that spawn tiles have air. Run `dotnet run --project Content.YAMLLinter -c Tools` from the repo root.
The ship appears by `mapName` when the server loads the updated content.

## Save a map and mark spawns

From **Setup**, choose the planet and press **Edit this planet**. This creates a separate draft
with the next available name, for example **Hopes Retreat 1**. To choose your own name or edit
a carrier instead, open **Map drafts**, choose the source and press **Enter editor**.
Other editors can choose **Join editors** on that copy or open a
different draft. The lobby stays paused while anyone edits. Use the placement tools beside **Ghost Roles**.
Stand on a clear tile and choose **Mark spawn**. Give the point a short name. Reuse its name to move it.
**Save draft** writes a shared snapshot. **Save and leave** saves again and returns you to the lobby.

Later, select the matching planet or carrier, apply it and open **Map drafts**. Select the saved name,
then **Edit draft** or **Use this round**. A star marks the active copy. To use the original map,
choose **Use original**. In **Jobs & gear → Spawn**, choose a saved point, save the role and
publish. A point copies coordinates into the role. Select it again if you move the point.

The server keeps saved map data and point files under **CMUPveDrafts** across restarts. Back up the
entire directory. Each draft covers a single source map, including its grids. It does not capture
other decks loaded as separate maps, connected players or live simulation state. The selection resets
each round. The normal map loader, migrations and round initialization still apply.

## Manage a live round

Observers with operation access can open **PvE operation** beside **Ghost Roles**.
In **Squads & late join**, each regular squad keeps its radio channel. Give it a display name
or clear the field to restore the original. Click **No limit** to set the maximum size.
Choose **Start and late join**, **Round start only**, **Late join only**, or **Off** for each squad.
For example, set Alpha to eight at round start, Bravo to four for late joins, and Charlie to Off.
The job roll counts the eight places across all regular roles together. Auxiliary staff use separate
squads. Reducing a limit keeps existing members in place. No new members join a full squad.

Under **Late join rules**, turn late joining on or off, optionally set a closing time in minutes
from round start, and choose which jobs to allow. Search before using **Allow shown** or **Block shown**
to change only the matching jobs. Use **Extra slots** to add places for late arrivals. For example,
five riflemen at start plus two extra slots gives a total of seven. Only five can roll at launch.
During play, **Free slots** previews the change. Increase the extra count from two to three to add
one more place. You can only remove unused slots. Players still need room in an eligible squad.
Closing late joining preserves those choices. Press **Apply changes** to update both tabs.

In **GM tools → Reserve ghost roles**, select an available role and a player. They can claim it through
**Ghost Roles** if eligible. Use **Open to all** to release the reservation.

## Event setup

Open **Event access** inside the operation menu to manage group codes or adjust live job limits.
The switch at the top activates event rules immediately. Use **Roles** to set limits on the published
roster before launch. A group code does not override individual reservations or eligibility.

## Spreadsheet import

For an eight-player starter squad, copy all four lines of [squad.tsv](squad.tsv) into **Paste roster**.
All slots start open. Select the squad leader row, select a connected account, choose **Add to role**,
then save the draft role and publish. A lock duration of zero holds that slot for the account all round.

**Copy roster** exports the current draft. **Paste roster** replaces it with tab-separated rows without a
header. Include job ID and the player limit. Use -1 for no limit. Other columns are optional in this order.

| Job | Slots | Accounts | Lock minutes | Minimum minutes | Rank | Gear | Destination | X | Y | Item edits | Platoon |
| --- | ---: | --- | ---: | ---: | --- | --- | --- | ---: | ---: | --- | --- |
| AU14JobGOVFORSquadSergeant | 1 | SquadLead | 0 | 120 | RMCRankSergeant | | Default | 0 | 0 | pocket1=Pen,pack=Paper | USCM |
| AU14JobGOVFORSquadRifleman | 8 | | 0 | 0 | | | Default | 0 | 0 | | |

The optional item column accepts up to 24 comma-separated `slot=itemID` edits. Use each clothing slot
only once. You can repeat `hand` or `pack`. Use `head=-` to remove a helmet or `hand=-` to clear held items.
Identity cards are reserved for job setup. Column 12 is an optional platoon ID. Omit it to follow the side.
You can append a comma-separated list of language IDs in column 13. Column 14 is 1 to replace
the default languages or 0 to add to them.
Use `Default`, `Planet`, `GovforShip` or `OpforShip`. Replace the sample account with a connected
username or UUID. The clipboard contains the private roster. The public briefing omits account details.
Save the exported rows outside the game to reuse them after a restart.

## Direct the scene

**Human AI squads** opens `cmu-squads`. In **Deploy**, choose a preset or pick up to twelve soldiers
individually. Choose the equipment, behavior and location. **Names** assigns a fresh random name to
each soldier. **Match equipment** adds the unit from the kit, or just a personal name for **Field kit**.
Choose a specific platoon or **Personal names only** to override it. The unit changes names only.
UPP and BEAR use the UPP name list, LACN uses the Latin American list, and others use the human list.
Edit the **Whole squad** kit or an individual
soldier's equipment. Use **Revert** to restore the inherited kit. **Saved squads** keeps up to 32 named
templates on this computer, including roles, outfit, naming choice, doctrine, shared kit and per-member overrides.
Loading a template fills the editor. Choose a location and deploy separately. **Give orders to** switches between a whole
squad and one soldier. **Inspect** only changes whose activity you see. **Behavior** includes aim
presets, tactics and patrol controls. Select the whole squad for automatic patrol or cooperation.

In **Targets**, search for a living player by account or character name. **Use player position for
an order** sends the next movement order to that location without tracking the player.
**Focus fire** marks that body as a priority target on the same map.
The designation can make a neutral contact hostile. Squadmates, ignored entities and explicitly friendly
factions remain protected. Agents still have to perceive their target. **Clear** restores normal priorities.
A body change does not transfer the designation.

PvE skips automatic threats and scheduled third parties. After round start,
open **GM tools → Show manual spawns**. Pick **Threat** for a threat without a win rule or **Third party**
for immediate open ghost roles. Search, choose one result, then press **Spawn now**. The selection resets
after each spawn. Direct calls from gameplay systems and explicit admin commands remain separate. **Hold round end** suppresses automatic endings during
the scene. Release the hold when ready. The normal admin round controls remain available.

## Linux instance

The deployment source is `Russian-Colonial-Marines/RussianCM`, branch `pve`. The package workflow builds
a Linux x64 server with its client embedded for Hybrid ACZ. It does not publish to the live CDN.
For a local package use a clean checkout with the pinned recursive submodules and .NET 10.

```sh
git switch pve
git submodule update --init --recursive
dotnet run --project Content.Packaging -c Release -- server --platform linux-x64 --hybrid-acz
```

Use an isolated Compose directory, volume and network for this instance. The example
expects a local Watchdog runtime image. Adapt the image and UID to the host.
Port 1213 handles direct launcher connections over TCP and gameplay over UDP.
Configure a separate direct address or proxy route for your own host.

For HTTPS, set `PVE_GAME_ADDRESS` in the host's `.env` to `udp://<public-game-address>:1213`.
The launcher reads this from `/pve/info` to reach the game outside the HTTP proxy. Leave it unset
only for a direct connection on a single address and port. The proxy must preserve request and
response headers for `/pve/manifest.txt` and `/pve/download` and disable caching for these paths.

The repository templates use a standalone SQLite database. An existing live installation can use
PostgreSQL shared with main. Follow the [shared save rollout](../shared-saves/README.md)
before running the first build with shared playtime. Preserve its private server.toml, compose network and credentials on update.
For a shared installation, connect to the private database network, set the database engine to postgres,
and set `cmu.game.shared_postgres = true` on the PvE instance. Main owns migrations. Give the PvE
login access to game data and sequences and read access to migration history. Use a distinct admin log
server name. Never put a database password in this repository.

For a standalone installation, copy compose.yml and server.toml into that directory. Keep `PVE_HOST_USER` in the host’s private
`.env` file and set it to the authenticated host username. Set `PVE_REVISION` there to the full packaged
commit ID. Extract the server archive into `releases/<commit>` and mark `Robust.Server` executable.
The data directory must be writable by UID 1654. First setup or a planned update uses the following commands
from the PvE directory, after checking that the instance is empty.

```sh
docker compose config --quiet
docker compose up -d --no-build
docker compose ps
curl -fsS http://127.0.0.1:1213/status
curl -fsS http://127.0.0.1:1213/info
```

For rollback select the previous release ID and recreate only this project. Keep the data directory and
back it up before updates that change database migrations. The main Watchdog stack requires no restart.
