using HarmonyLib;
using Torpedia;
using Torpedia.Data;
using Torpedia.Tasks;
using Torpedia.Util;

namespace BetterCaveDiving;

// Harvest yields go to the hand, then the bag, and are never left at the node. Harvested loot in the bag keeps the
// game's WorkHaul mark, which the game otherwise clears on entering any container that is not a human.
static class Bag
{
    public static void Mark(Human h, KeyHash def)
    {
        if (h.Pouch is not { } bag)
            return;
        foreach (Item i in bag.StoredItems)
            if (i.DefHash == def)
                i.WorkHaul = true;
    }

    public static int FreeSlots(Human h) =>
        h.Pouch is { TakesItems: true } bag ? Math.Max(0, bag.MaxStorableAmount - bag.StoredItems.Count) : 0;

    // Room for a stack of def and quantity without a free slot
    public static bool CanTopUp(Human h, KeyHash def, int quantity)
    {
        if (h.CarriedItem is Stackable held && held.DefHash == def && held.FreeQuantity >= quantity)
            return true;
        if (h.Pouch is { } bag)
            foreach (Item i in bag.StoredItems)
                if (i is Stackable s && s.DefHash == def && s.FreeQuantity >= quantity)
                    return true;
        return false;
    }
}

[HarmonyPatch(typeof(Human), nameof(Human.ReceiveHarvestYield))]
static class HarvestYieldPatch
{
    static bool Prefix(Human __instance, Item item)
    {
        Receive(__instance, item);
        return false;
    }

    static bool Placed(Item item) => Human.Gone(item) || item.StoredParent;

    static void Receive(Human h, Item item)
    {
        if (Human.Gone(item))
            return;
        KeyHash def = item.DefHash;
        Item? hand = h.CarriedItem;
        if (hand is null)
        {
            h.ReceiveYield(item);
            return;
        }
        if (hand.CanMerge(item))
        {
            int before = hand.Quantity;
            hand.Merge(item);
            if (hand.Quantity > before)
                hand.WorkHaul = true;
        }
        if (!Placed(item) && h.TryPouch(item))
            Bag.Mark(h, def);
        if (!Placed(item) && h.StashCarriedInPouch() && h.TryReceive(item))
            h.MarkWorkHaul(def);
        if (!Placed(item))
            BetterCaveDivingMod.Mod?.LogWarning($"{h.DebugName} had no room for {item.DebugName} x{item.Quantity}, left at {item.WorldPosition}");
    }
}

// Creature yields (fish fillets) come through here directly; the game only marks the hand
[HarmonyPatch(typeof(Human), nameof(Human.ReceiveYield))]
static class CreatureYieldMarkPatch
{
    static void Prefix(Item item, out KeyHash __state) => __state = item ? item.DefHash : default;

    static void Postfix(Human __instance, KeyHash __state) => Bag.Mark(__instance, __state);
}

// Before each harvest: without room for the largest possible yield, take the haul to the ship first
[HarmonyPatch(typeof(HarvestTask), nameof(HarvestTask.OnWork))]
static class HarvestRoomPatch
{
    static bool Prefix(HarvestTask __instance, ref TaskResult __result)
    {
        Human h = __instance.Agent;
        if (!h || h.Task != __instance || __instance.Target is not { } target || __instance.MissingTool() != null || HasRoom(h, target))
            return true;
        __result = __instance.HandOffHaul(h);
        return false;
    }

    static bool HasRoom(Human h, IHarvestable target)
    {
        int slots = Bag.FreeSlots(h) + (h.CarriedItem is null ? 1 : 0);
        switch (target)
        {
            case ResourceSource { LootTable: { } table }:
                if (table.FixedLoot)
                    return slots >= table.LootTableEntries.Count;
                if (slots >= 1)
                    return true;
                foreach (LootTableEntryData entry in table.LootTableEntries)
                {
                    int most = entry.SetsQuantity ? entry.MaxQuantity : table.AmountToDrop > 0 ? table.AmountToDrop : 6;
                    if (entry.Get<ItemDef>() is not { } def || !Bag.CanTopUp(h, def.Hash, most))
                        return false;
                }
                return true;
            case Creature { HarvestResourceDef: { } def } c:
                return slots >= 1 || Bag.CanTopUp(h, def.Hash, 3 * c.CreatureStats.Harvest.Yield);
            default:
                return true;
        }
    }
}

[HarmonyPatch(typeof(Human), nameof(Human.StoreInPouch))]
static class KeepMarkInBagPatch
{
    static void Prefix(Item item, out (bool Marked, KeyHash Def) __state) =>
        __state = item ? (item.WorkHaul, item.DefHash) : (false, default);

    static void Postfix(Human __instance, bool __result, (bool Marked, KeyHash Def) __state)
    {
        if (__result && __state.Marked)
            Bag.Mark(__instance, __state.Def);
    }
}

// Also when a save restores the bag's contents
[HarmonyPatch(typeof(Item), nameof(Item.SetInStorageProperties))]
static class KeepMarkOnRestorePatch
{
    static void Prefix(Item __instance, out bool __state) => __state = __instance.WorkHaul;

    static void Postfix(Item __instance, Thing storedParent, bool __state)
    {
        if (__state && storedParent is PortableChest)
            __instance.WorkHaul = true;
    }
}

// Picking something up drops what is in the hand. Bag it instead if it is work haul or the crew is outside a vessel.
[HarmonyPatch(typeof(Human), nameof(Human.TryPickUp), [typeof(Item)])]
static class PickUpStashPatch
{
    static void Prefix(Human __instance, Item item)
    {
        Item? hand = __instance.CarriedItem;
        if (hand is not null && hand != item && (hand.WorkHaul || __instance.SpaceOf() is not GridBase))
            __instance.StashCarriedInPouch();
    }
}

// Outside a vessel the game gathers nothing. Gather open stow orders within reach: same kind into the hand (the game's
// own TakePile), anything else into the bag.
[HarmonyPatch(typeof(StowTask), nameof(StowTask.AimAtNextPile))]
static class GatherOutsidePatch
{
    static void Postfix(StowTask __instance, ref bool __result)
    {
        if (__result || !__instance._picksStorage || __instance.Agent is not { } h || h.SpaceOf() is GridBase || h.CarriedItem != __instance.Item)
            return;
        Item? best = null;
        float bestDistance = LogisticsSettingsDef.Current.GatherReach;
        foreach (int slot in Items.DensePool.ActiveSlots)
        {
            Item i = Items.DensePool.AtSlot(slot);
            if (!i || i.IsDestroying || i.StoredParent || i.HeldByAgent || !i.CanCollect || i.MissionThing)
                continue;
            if (i.Task is not StowTask order || order == __instance || !order.IsOpenStowOrder)
                continue;
            float d = WorldPosition.Distance(h.WorldPosition, i.WorldPosition);
            if (d > bestDistance || !CanGather(h, i) || (h.Tether is not null && !TetherRules.CanReach(h, i.WorldPosition)))
                continue;
            best = i;
            bestDistance = d;
        }
        if (best is null)
            return;
        __instance._pile = best;
        ((StowTask)best.Task).GatheredBy = __instance;
        __result = true;
    }

    internal static bool IntoHand(Human h, Item pile) =>
        h.CarriedItem is Stackable held && held.DefHash == pile.DefHash && held.HasFreeSpace;

    static bool CanGather(Human h, Item pile) => IntoHand(h, pile) || (h.Pouch is { } bag && bag.CanTakeItem(pile));
}

[HarmonyPatch(typeof(StowTask), nameof(StowTask.TakePile))]
static class TakePileIntoBagPatch
{
    static bool Prefix(StowTask __instance)
    {
        Item pile = __instance._pile;
        if (!pile || __instance.Agent is not { } h || GatherOutsidePatch.IntoHand(h, pile) || h.Pouch is not { } bag || !bag.CanTakeItem(pile))
            return true;
        var order = pile.Task as StowTask;
        KeyHash def = pile.DefHash;
        __instance.ReleasePile();
        if (bag.SetInStorage(pile) || Human.Gone(pile))
        {
            Bag.Mark(h, def);
            __instance._gathered = true;
            if (order != null && order != __instance)
                order.Absorb();
        }
        return false;
    }
}

// A delivery to an automatically picked storage also unloads the harvested loot from the bag
[HarmonyPatch(typeof(StowTask), nameof(StowTask.ArrivedAtDestination))]
static class UnloadBagPatch
{
    static void Postfix(StowTask __instance, TaskResult __result)
    {
        if (__result != TaskResult.Finished || !__instance._picksStorage || __instance.Agent is not { } h || h.Pouch is not { } bag || __instance.Storage is not { } storage)
            return;
        foreach (Item i in bag.StoredItems.ToArray())
        {
            if (!i.WorkHaul || i.Task != null || !storage.CanTakeItem(i))
                continue;
            if (i is Food && StowTask.FindStorageFor(i) is Refrigerator fridge && (object)fridge != storage)
                continue;
            bag.DropFromStorage(i);
            if (!storage.SetInStorage(i) && !Human.Gone(i))
            {
                bag.SetInStorage(i);
                i.WorkHaul = true;
            }
        }
    }
}

// Idle crew aboard carry harvested loot left in the bag to storage, one stack per trip; the delivery unloads the rest
// that fits there
[HarmonyPatch(typeof(Human), nameof(Human.StowWorkHaul))]
static class IdleUnloadPatch
{
    static bool _inside;

    static void Postfix(Human __instance, JobReturn resume, ref bool __result)
    {
        Human h = __instance;
        if (__result || _inside || h.CarriedItem is not null || h.Task != null || h.Parent != GameManager.PlayerGridBase || h.Pouch is not { } bag)
            return;
        foreach (Item i in bag.StoredItems)
        {
            if (!i.WorkHaul || i.Task != null || StowTask.FindStorageFor(i) == null)
                continue;
            h.TakeOut(i);
            if ((object?)h.CarriedItem != i)
                return;
            i.WorkHaul = true;
            _inside = true;
            try
            {
                __result = h.StowWorkHaul(resume);
            }
            finally
            {
                _inside = false;
            }
            if (!__result)
                h.StoreInPouch(i);
            return;
        }
    }
}
