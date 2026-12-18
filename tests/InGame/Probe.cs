using HarmonyLib;
using Torpedia;
using Torpedia.App;
using Torpedia.Ui;
using TorpediaML;

[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("Torpedia")]

namespace BetterCaveDivingProbe;

// Continues the newest save, runs PROBE_SECONDS at PROBE_SPEED and logs every harvest yield and where it went.
public sealed class ProbeMod : ITorpediaMod
{
    internal static ModContext Ctx = null!;

    public void OnLoad(ModContext context)
    {
        Ctx = context;
        context.Harmony.PatchAll(typeof(ProbeMod).Assembly);
    }

    internal static void Log(string s) => Ctx.Log(s);

    internal static string Describe(Item? item) =>
        item is null ? "-" : $"{item.DefId}#{item.ReferenceId} x{item.Quantity}{(item.WorkHaul ? " (haul)" : "")}";
}

[HarmonyPatch(typeof(MainMenuUi), nameof(MainMenuUi.Draw))]
static class AutoContinue
{
    static int _frames;
    internal static bool Done;

    static void Postfix()
    {
        if (++_frames == 120)
        {
            Done = true;
            ProbeMod.Log("continue newest save");
            MainMenuUi.Run(MainMenuUi.MainChoice.Continue);
        }
    }
}

[HarmonyPatch(typeof(ModsChangedPopup), nameof(ModsChangedPopup.OpenIfChanged))]
static class SkipModsChanged
{
    static bool Prefix(ref bool __result)
    {
        __result = false;
        return false;
    }
}

[HarmonyPatch(typeof(Human), nameof(Human.ReceiveHarvestYield))]
static class YieldLog
{
    internal static int Total, Lost;

    static void Prefix(Human __instance, Item item, Item startingHand, out string __state)
    {
        __state = $"{__instance.Persona.Name}: yield {ProbeMod.Describe(item)}, hand {ProbeMod.Describe(startingHand)}, bag {Bag(__instance)}";
    }

    static void Postfix(Human __instance, Item item, string __state)
    {
        Total++;
        string where;
        if (!item || item.IsDestroying || item.Quantity <= 0)
            where = "merged away";
        else if (item.StoredParent is { } p)
            where = p == __instance ? "in hand" : $"stored in {p.DefId}#{p.ReferenceId}";
        else
        {
            Lost++;
            where = $"LEFT IN WORLD x{item.Quantity} at {item.WorldPosition}";
        }
        ProbeMod.Log($"{__state} -> {where}; now hand {ProbeMod.Describe(__instance.CarriedItem)}, bag {Bag(__instance)}");
    }

    internal static string Bag(Human h) =>
        h.Pouch is { } bag ? "[" + string.Join(", ", bag.StoredItems.Select(i => ProbeMod.Describe(i))) + "]" : "none";
}

[HarmonyPatch(typeof(Human), nameof(Human.TryPickUp), [typeof(Item)])]
static class PickUpLog
{
    static void Prefix(Human __instance, Item item) =>
        ProbeMod.Log($"{__instance.Persona.Name}: pick up {ProbeMod.Describe(item)} at {item.WorldPosition}, task {__instance.Task?.GetType().Name ?? "-"}, hand {ProbeMod.Describe(__instance.CarriedItem)}");
}

[HarmonyPatch(typeof(Human), nameof(Human.TryStowItem))]
static class StowLog
{
    internal static int Trips;

    static void Prefix(Human __instance, Item item, IStorage storage, out string __state) =>
        __state = $"{__instance.Persona.Name}: stow {ProbeMod.Describe(item)} into {storage?.GetType().Name}";

    static void Postfix(ActionResult __result, string __state)
    {
        Trips++;
        ProbeMod.Log($"{__state} -> {__result}");
    }
}

[HarmonyPatch(typeof(GridTickManager), nameof(GridTickManager.Update))]
static class Driver
{
    static double _start = -1, _nextReport;
    static bool _done;
    static readonly double Seconds = double.Parse(Environment.GetEnvironmentVariable("PROBE_SECONDS") ?? "120");
    static readonly float Speed = float.Parse(Environment.GetEnvironmentVariable("PROBE_SPEED") ?? "4");
    static double _quicksaveAt = double.Parse(Environment.GetEnvironmentVariable("PROBE_QUICKSAVE_AT") ?? "-1");

    static void Postfix()
    {
        try
        {
            Step();
        }
        catch (Exception e)
        {
            ProbeMod.Ctx.LogError("probe: " + e);
            _done = true;
        }
    }

    static void Step()
    {
        if (_done || !AutoContinue.Done || !GameManager.IsInPlay || GameManager.PlayerGridBase is not { } sub || sub.Crew.Count == 0)
            return;
        double now = GameTime.UnscaledElapsedTime;
        if (_start < 0)
        {
            _start = now;
            GameManager.ChangeGameSpeed(Speed);
            ProbeMod.Log($"in play on {sub.Name}, crew {sub.Crew.Count}, speed {Speed}");
        }
        if (now >= _nextReport)
        {
            _nextReport = now + 10;
            foreach (Human h in sub.Crew)
                ProbeMod.Log($"  t{now - _start:0} {h.Persona.Name}#{h.ReferenceId} at {h.WorldPosition} task {h.Task?.GetType().Name ?? "-"} hand {ProbeMod.Describe(h.CarriedItem)} bag {YieldLog.Bag(h)}");
        }
        if (_quicksaveAt >= 0 && now - _start > _quicksaveAt)
        {
            _quicksaveAt = -1;
            foreach (Human h in sub.Crew)
                ProbeMod.Log($"  quicksave state {h.Persona.Name}: hand {ProbeMod.Describe(h.CarriedItem)} bag {YieldLog.Bag(h)}");
            ProbeMod.Log("quicksave: " + GameSaver.Quicksave());
        }
        if (now - _start > Seconds)
        {
            _done = true;
            var loose = new List<string>();
            foreach (int slot in Items.DensePool.ActiveSlots)
                if (Items.DensePool.AtSlot(slot) is Stackable s && !s.StoredParent && s.Parent is null)
                    loose.Add($"{ProbeMod.Describe(s)} at {s.WorldPosition}");
            ProbeMod.Log($"loose stacks outside vessels: {loose.Count}");
            foreach (string l in loose)
                ProbeMod.Log("  " + l);
            ProbeMod.Log($"probe done: {YieldLog.Total} yields, {YieldLog.Lost} left in the world, {StowLog.Trips} stow deliveries");
            File.WriteAllText(Path.Combine(ProbeMod.Ctx.ModDirectory, "done"), "");
        }
    }
}
