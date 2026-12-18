"""Builds the HarvestDropRepro save from a game save.

Two miners (pickaxe, empty duffel bag) get a harvest order on a nickel vein while holding a partial stack:
  Ardelia (5736) holds 3 Coal   -> each nickel yield cannot merge and is left at the vein
  17086          holds 49 Nickel -> the part of a yield that overflows the stack is left at the vein
Three loose Copper piles of 4 next to the vein have stow orders: outside a vessel StowTask does not gather piles,
so each needs its own trip to the ship.

usage: python make_harvest_repro.py <source world.save> <target dir>
"""
import re
import sys
import zipfile
from pathlib import Path

src, dst = Path(sys.argv[1]), Path(sys.argv[2])
NAME = dst.name

CREW = [
    # human, carried id, carried prefab, quantity, vein
    ("5736", 60001, "Coal", 3, "51019"),
    ("17086", 60002, "Nickel", 49, "51020"),
]
PILES = [(60010, 657.2), (60011, 657.6), (60012, 658.0)]
PILE_Y = -90.6

with zipfile.ZipFile(src) as z:
    files = {n: z.read(n) for n in z.namelist()}

grid = files["GridBase.xml"].decode()
level = files["Level.xml"].decode()
game = files["Game.xml"].decode()
meta = files["Save_Meta.xml"].decode()
started = re.search(r'<TotalGameTime Value="([^"]*)"', game)[1]

for human, item, prefab, qty, vein in CREW:
    m = re.search(rf'<ThingData xsi:type="HumanData" Id="{human}".*?</ThingData>', grid, re.S)
    assert m, human
    block = m.group(0)
    assert '<CarriedItemId Value="0" />' in block, f"{human} already carries something"
    pos = re.search(r'<WorldPosition X="([^"]*)" Y="([^"]*)" />\s*<WorldRotation[^>]*/>\s*<GridPosition X="([^"]*)" Y="([^"]*)" />', block)
    grid = grid.replace(block, block.replace('<CarriedItemId Value="0" />', f'<CarriedItemId Value="{item}" />'))
    stack = f'''    <ThingData xsi:type="StackableData" Id="{item}" PrefabName="{prefab}" IsInventory="false" CrewHeld="true">
      <WorldPosition X="{pos[1]}" Y="{pos[2]}" />
      <WorldRotation X="0" Y="0" Z="0" W="1" Angle="0" />
      <GridPosition X="{pos[3]}" Y="{pos[4]}" />
      <ParentReferenceId>{human}</ParentReferenceId>
      <Quantity>{qty}</Quantity>
    </ThingData>
'''
    grid = grid.replace("  </Items>", stack + "  </Items>", 1)

    game = re.sub(rf'\s*<Task Kind="[A-Za-z]*" Agent="{human}".*?</Task>', "", game, flags=re.S)
    task = f'''    <Task Kind="HarvestTask" Agent="{human}" Target="{vein}" WorkRequired="3" StartedAt="{started}">
      <Destination X="0" Y="0" />
    </Task>
'''
    game = game.replace("  </Tasks>", task + "  </Tasks>", 1) if "</Tasks>" in game else game.replace("<Tasks />", "<Tasks>\n" + task + "  </Tasks>", 1)

for item, x in PILES:
    pile = f'''    <ThingData xsi:type="StackableData" Id="{item}" Submerged="true" PrefabName="Copper" IsInventory="false">
      <WorldPosition X="{x}" Y="{PILE_Y}" />
      <WorldRotation X="0" Y="0" Z="0" W="1" Angle="0" />
      <GridPosition X="{int(x // 1)}" Y="{int(PILE_Y // 1)}" />
      <BodyPosition X="{x}" Y="{PILE_Y}" />
      <BodyRotation Sin="0" Cos="1" />
      <ParentReferenceId>0</ParentReferenceId>
      <Quantity>4</Quantity>
    </ThingData>
'''
    level = level.replace("  </Items>", pile + "  </Items>", 1)
    game = game.replace("  </Tasks>", f'''    <Task Kind="StowTask" Target="{item}" StartedAt="{started}">
      <Destination X="0" Y="0" />
    </Task>
  </Tasks>''', 1)

meta = re.sub(r"<GameSave>.*?</GameSave>", f"<GameSave>{NAME}</GameSave>", meta)

files["GridBase.xml"] = grid.encode()
files["Game.xml"] = game.encode()
files["Level.xml"] = level.encode()
files["Save_Meta.xml"] = meta.encode()

dst.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(dst / "world.save", "w", zipfile.ZIP_DEFLATED) as z:
    for n, data in files.items():
        z.writestr(n, data)
print(f"wrote {dst / 'world.save'}")
