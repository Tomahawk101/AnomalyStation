# Test build: URC and friends (`test/urc.1`)

This branch is a **test build of private design work**, shared so players can try it. It is **not an upstream release**, and nothing here has been accepted upstream. Expect rough edges.

- **Version:** `1.19.0-pre-alpha.urc.1`
- **Protocol:** `102`, this build's own. Clients and servers must **both** run this branch. A client from upstream will not join a server from this branch, and the reverse is also true.

## What's in it

### URC: Unified Reagent Conservation

Reagents stay in the world where they are put, until they are used, react or are cleaned up. In tg, a splash is deleted once its effect on the floor has run.

- **Spills and puddles:** liquid you pour, splash or throw stays on the floor as a puddle of up to 100 u a tile. Puddles mix and react with tg's recipes. Overflow spreads to nearby tiles.
  - You can scoop a puddle with a cup, draw from it with a syringe, or drink from it with an empty hand.
  - A bare-hand Alt-click flicks a little of it around.
  - Walking through a puddle barefoot or crawling gets some on your skin; shoes keep it off.
  - Tools such as a crowbar or wirecutters act on the floor under a puddle.
- **Piles and solids:** powders and metals land as tinted piles that grow with the amount. tg's own floor solids (salt, flour, ants, glitter and the like) keep every unit spilled.
- **Gases:** liquid exchanges heat with the room's air. Water dries into vapor, and vapor condenses back into water. Water boils at 100 C on floors and in open drinks or buckets, never in beakers.
  - Hydrogen, halon, freon and other gas reagents leave a floor as their gas.
  - Chlorine and fluorine have gases of their own, which act on you when you breathe them or touch them with bare skin.
- **Fire:** spilled fuel, oil, plasma and strong alcohol burn by the energy of what they hold, which is much hotter than tg's short flashes. Water, foam or an extinguisher puts the fire out.
- **Bodies:** vomit and a gibbed body's blood land as puddles. Rotting bodies and food give off miasma and leave slurry, conserving what they held.
- **Weather:** a reagent storm adds 5 u to each tile or open container it hits.
- **Outside and breached rooms:** spills slowly fade on floors open to space or outdoors. In a breached station room, gas-capable spills leave as gas that the breach vents.
- **Acid:** an acid puddle keeps the floor's acid coat going and feeds it, so the coat stays until the acid is used up or cleaned away.
- **Cleaning:** a mop or space cleaner washes spills away, and cleaner grenades no longer leave specks of cleaner behind. A soup pot that boils over spills what it loses onto the floor.

Every number URC adds can be changed live during a round (see the dev commands below).

### Storeys prototype

Try taller rooms with a visible deck between floors. The server option `storey` takes these values:

| Value | Room height | Level spacing |
|---|---|---|
| `off` (default) | the usual wall height | the same |
| `A` | 2.25 m | 3 m |
| `C` | 2.25 m | 3.75 m |
| `B` | 2.5 m | 4 m |

Set it with `--storey=A` on the server's command line, or with a `STOREY A` line in the server's settings file, and restart the server to change it. The test map `proto_storeys` (`--map proto_storeys`) has stairs and stacked windows for trying it.

### Compact container panel

This is an Interface option: **Settings > Interface > HUD > Open containers: In the inventory / Compact panel**. With **Compact panel**, an opened bag, box or belt shows its slots in a small panel and the room stays in view. The default, **In the inventory**, behaves as upstream does.

### Hint fixes

This fixes upstream hint tests so they expect the written names that hints now show, for example "Spin chamber", "Browse" and "Eject magazine".

## How to try it

1. Clone the branch:
   ```
   git clone -b test/urc.1 https://github.com/Tomahawk101/AnomalyStation.git
   ```
2. Build and run the server and client as upstream's [README](README.md) describes. Both must come from this branch.
3. Useful dev commands, typed in the dev console:

| Command | What it does |
|---|---|
| `urc` | Lists every URC number with its default and range. |
| `urc NAME VALUE` | Sets one number, for example `urc puddle.capacity 50`. |
| `urc reset` | Puts every URC number back to its default. |
| `urc preset real` / `urc preset tg` | Real-world fire energy, or the default (10 times). |
| `clean [RADIUS]` | Washes puddles, piles, fuel pools and stains around you (default radius 3, up to 255). |
| `clean X Y Z [RADIUS]` | The same, around a given tile. |
| `clean all [Z]` | Washes the whole level, in batches. |
| `clean stop` | Stops a running clean. |
| `give me TYPE` | Puts a tg item in your hands, for example `give me /obj/item/reagent_containers/cup/bottle/water`. |

## Known limits

- **Soup boil-over:** the dirty foam from a pot boiling over still uses tg's copy of the pot. Its residue lands too, adding up to about a tenth of the pot's contents each time. A fix is planned.
- **Cleaner traces:** a trace of space cleaner under 1 u is used up when it lands, by design.
- **Rain:** rain makes no puddles. Weather only applies its effects to what it hits.
- **Space edge:** a spill that spreads onto a space tile loses that share off the edge.
- **Looks:** puddles use tg's tinted blood-splatter sprite, so they can read as blood.
- **Failing tests:** three tests fail on this branch, as they do on its base: `M4bScenarioTests` (window breach), `M5ScenarioTests` (engineer scenario) and `DelaminationGameplayTests` (singularity).

## Feedback

Please post feedback in the feedback and suggestions channel on the Anomaly Station Discord.
