# Better Cave Diving

Torpedia code mod, needs [TorpediaML](https://github.com/TorpediaML/TorpediaML).

- Shift+right-click moves the selected crew member (or the whole selection group) there directly, without the interaction menu. Clicks on things (crew, items, devices) still open their menu.
- Auto-harvest: while the harvest cursor is active, a window lists all resource types. Visible features of checked types are marked for harvest once per second. Features in the fog of war are skipped, so new finds get marked as they are discovered. Cancelling a mark on a checked type gets re-marked; uncheck the type instead. The "Dead creatures" entry marks dead fish and animals that have something to harvest in the same way.
- Harvested items are never left at the node: what does not fit in the hand goes into the bag. Without room for the next yield the crew first takes the haul to the ship, then carries on.
- Outside the ship, a crew member stowing an item also picks up the other piles ordered to be stowed within reach: the same kind into the hand, anything else into the bag.
- Delivering a stow also unloads the harvested items from the bag, and idle crew aboard unload what is left. Items you put into the bag yourself stay there.
- The mouse wheel over the minimap zooms in around the cursor. Middle-drag pans, now also up and down when zoomed.

Settings live in `~/Documents/My Games/Torpedia/BetterCaveDiving.toml` (`auto_harvest`, `auto_harvest_corpses`, `auto_harvest_types`).

## Install

Download `better-cave-diving-<version>.zip` from the Releases page and extract it into the game's mods folder,
`Documents\My Games\Torpedia\Mods` (`~/Documents/My Games/Torpedia/Mods` on Linux), so that it holds
`BetterCaveDiving\mod.toml`. Then enable it in the game's mod list and start the game through TorpediaML.

## Licence

MIT, see [LICENSE](LICENSE).
