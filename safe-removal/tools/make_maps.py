"""Writes maps/<mod>.txt from the choices below and checks every stand-in against the installed game.

python make_maps.py --blueprints <extracted Blueprints.zip> Storage=<mod folder>

A stand-in must fit inside the mod building in both flip states, must still carry what stands on it, and may only have specs whose saved state the mod building also writes. The maps also list the goods the mod adds, for Resource Counters. Exits 1 on the first problem list.
"""
import argparse, glob, json, os, sys

# The closest base-game building of the same type. 'A;B' means B when something stands on the building.
CHOICES = {
    # Same kind of good where the height allows it: the base game has no tank that is one block high. The underground ones
    # only cover their cell with a lid, where no base-game storage fits.
    'Storage': {
        **dict.fromkeys(['CrateStack', 'PalletLoad', 'RoofCrate'] + [f'CrateStore{s}' for s in ('1x1x2', '1x1x3', '1x2x1', '1x2x2', '2x2x1', '3x1x1', '3x1x3')],
                        'SmallWarehouse'),
        **dict.fromkeys(['LeanToRack', 'RoofLogRack', 'SupplyShed'] + [f'RackStore{s}' for s in ('1x1x2', '1x1x3', '1x2x1', '1x2x2', '2x2x1', '3x1x1', '3x1x3')],
                        {'Folktails': 'SmallPile', 'IronTeeth': 'SmallIndustrialPile'}),
        **dict.fromkeys(['SideCistern'] + [f'TankStore{s}' for s in ('1x1x2', '1x1x3', '1x2x2', '3x1x3')], 'SmallTank'),
        **dict.fromkeys(['RoofCistern', 'SupplyTank', 'TankStore1x2x1', 'TankStore2x2x1', 'TankStore3x1x1'], 'SmallWarehouse'),
        **dict.fromkeys(['CrateStore3x3x1', 'TankStore3x3x1'], 'MediumWarehouse'),
        'RackStore3x3x1': {'Folktails': 'LargePile', 'IronTeeth': 'LargeIndustrialPile'},
    },
}
# Components of these specs fail to load when the save lacks their data, or hold data the stand-in could misread.
# AttractionSpec is not one of them: its only saved part, AttractionLoadRate, loads without data.
STATEFUL = {s + 'Spec' for s in '''GoodConsumingBuilding Manufactory Workshop Workplace AreaNeedApplier FixedStockpile Stockpile
    FarmHouse Forester ScienceNeedingBuilding MechanicalNode MechanicalNodeTransformHeight Hive Clutch Floodgate WaterMover StreamGauge
    Wonder ZiplineTower BreedingPod WorkshopRandomNeedApplier Deteriorable DecalSupplier Dwelling RestPlace Enterable Automator
    LayeredBlockObstacle PlaneLauncher PlaneLauncherRotator ProductionResetter ThrottlingValve WaterInputPipe WaterSource WaterSourceRegulator
    WaterDepthStrengthModifier UnstableCore DistrictCenter Chronometer DepthSensor FlowSensor Gate Indicator Memory PopulationCounter
    PowerMeter Relay ResourceCounter ScienceCounter Speaker Timer'''.split()}
BITS = {'None': 0, 'All': 63, 'Floor': 1, 'Bottom': 2, 'Top': 4, 'Corners': 8, 'Path': 16, 'Middle': 32}
BELOW = {'Ground': {'Ground'}, 'GroundOrStackable': {'Ground', 'GroundOrStackable', 'Stackable'}, 'Stackable': {'Stackable'},
         'Air': {'Air'}, 'Any': {'Ground', 'GroundOrStackable', 'Stackable', 'Air', 'Any'}}


def load(root):
    found = {}
    for path in glob.glob(os.path.join(root, '**', '*.blueprint.json'), recursive=True):
        with open(path, encoding='utf-8-sig') as f:
            j = json.load(f)
        if 'TemplateSpec' in j and j.get('BlockObjectSpec', {}).get('Blocks'):
            found[j['TemplateSpec']['TemplateName']] = j
    return found


def goods(root):
    found = set()
    for path in glob.glob(os.path.join(root, '**', '*.blueprint.json'), recursive=True):
        with open(path, encoding='utf-8-sig') as f:
            found.add(json.load(f).get('GoodSpec', {}).get('Id'))
    return found - {None}


def blocks(j, flipped=False):
    b = j['BlockObjectSpec']
    sx, sy, sz = (b['Size'][k] for k in 'XYZ')
    cells = {}
    for i, k in enumerate(b['Blocks']):
        x, y, z = i % sx, i // sx % sy, i // sx // sy
        occupied = sum(BITS[p.strip()] for p in k['Occupations'].split(','))
        cells[sx - 1 - x if flipped else x, y, z - b.get('BaseZ', 0)] = (
            occupied, k.get('MatterBelow', 'Ground'), k.get('Stackable', 'None') != 'None', k.get('OccupyAllBelow', False), k.get('Underground', False))
    return cells


def check(mod, stock, tiles, must_carry):
    """Returns (problems, whether the stand-in needs parts of the cells that the mod building leaves free)."""
    found, needs_free = [], False
    if tiles:
        w, d = tiles
        cells = blocks(stock)
        if (w, d) != tuple(mod['BlockObjectSpec']['Size'][k] for k in 'XY') or {c[:2] for c in cells} != {(0, 0)}:
            found.append('tiles must be 1x1 and cover the whole footprint')
        pairs = [(blocks(mod), {(x, y, z): v for (_, _, z), v in cells.items() for x in range(w) for y in range(d)})]
    else:
        pairs = [(blocks(mod), blocks(stock))]
        if mod['BlockObjectSpec'].get('Flippable'):
            pairs.append((blocks(mod, True), blocks(stock, stock['BlockObjectSpec'].get('Flippable', False))))
    for need, use in pairs:
        for cell, (occupied, below, _, all_below, underground) in use.items():
            if not occupied and not underground and below == 'Any':
                continue
            m = need.get(cell)
            if not m or m[1] not in BELOW[below] or all_below and not m[3] or underground != m[4]:
                found.append(f'does not fit at {cell}')
            elif occupied & ~m[0]:
                needs_free = True
        if must_carry:
            found += [f'cannot carry a building at {cell}' for cell, m in need.items() if m[0] and m[2] and not (cell in use and use[cell][2])]
    # Tiles are saved with a position and nothing else.
    extra = {s for s in STATEFUL if s in stock and (tiles or s not in mod)}
    if extra:
        found.append(f'has state the mod building does not save: {sorted(extra)}')
    return found, needs_free


def main():
    p = argparse.ArgumentParser()
    p.add_argument('--blueprints', required=True)
    p.add_argument('mods', nargs='+')
    a = p.parse_args()
    stock, failed = load(a.blueprints), False
    stock_goods = goods(a.blueprints)
    assert len(stock) > 100 and 'Log' in stock_goods, 'no base-game blueprints found'
    for name, folder in (m.split('=', 1) for m in a.mods):
        mod, lines, used = load(folder), [], set()
        assert mod, f'no buildings in {folder}'
        for template in sorted(mod):
            base, faction = template.rsplit('.', 1)
            choice = CHOICES[name].get(base)
            if isinstance(choice, dict):
                used.add(base)
                choice = choice.get(faction)
            found = ['name also exists in the base game'] if template in stock else []
            parts, rule = choice.split(';') if choice else [], []
            carries = any(c[0] and c[2] for c in blocks(mod[template]).values())
            for i, part in enumerate(parts):
                used.add(base)
                stock_base, _, size = part.partition('*')
                stand_in = stock.get(f'{stock_base}.{faction}')
                if not stand_in:
                    found.append(f'{stock_base}.{faction} does not exist')
                    continue
                last = i == len(parts) - 1
                more, needs_free = check(mod[template], stand_in, tuple(map(int, size.split('x'))) if size else None, carries and last)
                found += more
                # Only the closest building asks for free cells.
                rule.append(f'{stock_base}.{faction}' + (f'*{size}' if size else '') + ('?' if needs_free and i == 0 else ''))
            target = ';'.join(rule)
            if not rule:
                print(f'note: {template} has no stand-in')
            for text in dict.fromkeys(found):
                failed = True
                print(f'PROBLEM {template} -> {target}: {text}')
            lines.append(f'{template}={target}')
        for unknown in CHOICES[name].keys() - used:
            failed = True
            print(f'PROBLEM {name}: no building named {unknown}')
        added = sorted(goods(folder) - stock_goods)
        out = os.path.join(os.path.dirname(__file__), '..', 'maps', name + '.txt')
        with open(out, 'w', encoding='utf-8', newline='\n') as f:
            f.write('\n'.join(lines + [f'good:{g}' for g in added]) + '\n')
        print(f'{name}: {len(lines)} buildings, {sum(not l.endswith("=") for l in lines)} with a stand-in, {len(added)} goods')
    sys.exit(failed)


main()
