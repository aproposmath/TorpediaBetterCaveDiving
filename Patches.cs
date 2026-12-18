using System.Reflection.Emit;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.App;
using Torpedia.InputSystem;
using Torpedia.Ui;

namespace BetterCaveDiving;

// Shift+right-click: move the selected crew there instead of opening the interaction menu
[HarmonyPatch(typeof(CursorManager), nameof(CursorManager.Update))]
static class DirectMovePatch
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var open = AccessTools.Method(typeof(CursorManager), nameof(CursorManager.OpenInteractionMenu), [typeof(Thing), typeof(Wall)]);
        var list = code.ToList();
        int n = 0;
        foreach (var ci in list.Where(ci => ci.Calls(open)))
        {
            ci.opcode = OpCodes.Call;
            ci.operand = AccessTools.Method(typeof(DirectMovePatch), nameof(OpenMenuOrMove));
            n++;
        }
        if (n != 1)
            throw new InvalidOperationException($"expected 1 call to OpenInteractionMenu, found {n}, the game code changed");
        return list;
    }

    static void OpenMenuOrMove(CursorManager cursor, Thing target, Wall wall)
    {
        if (!Controls.AltKey.IsDown || !MoveSelected(cursor, target))
            cursor.OpenInteractionMenu(target, wall);
    }

    // Same rules as Interactions.HandleMoveTo, for the selected human or the whole selection group
    static bool MoveSelected(CursorManager cursor, Thing target)
    {
        if (target is Block)
            return false;
        var humans = new List<Human>();
        for (int i = 0; i < cursor.GroupCount; i++)
            if (cursor.GroupMember(i) is Human h)
                humans.Add(h);
        if (humans.Count == 0 && cursor.SelectedHuman is { } selected && selected)
            humans.Add(selected);
        humans.RemoveAll(h => !h || h.IsDead || h.GuestRefuses(Interaction.Move) || (target && (h == target || h.CarriedBody == target)));
        if (humans.Count == 0)
            return false;
        foreach (var h in humans)
        {
            if (target is HullLadder ladder)
                h.MoveToHullLadder(ladder);
            else
                h.MoveToMousePosition(CursorManager.LocalMouseGrid, (CursorManager.MouseGridSpace as GridBase)!);
        }
        InteractionPanel.Clear();
        return true;
    }
}

// Auto-harvest window while the harvest cursor is active, and the periodic marking
[HarmonyPatch(typeof(TopBarUi), nameof(TopBarUi.Draw))]
static class AutoHarvestPatch
{
    static double _nextScan;
    static List<MinableDef>? _types;

    static List<MinableDef> Types => _types ??= GameBoot.Defs.All<ThingDef>().ToArray().OfType<MinableDef>().ToList();

    static void Postfix()
    {
        if (ShipEditor.GetEditorMode() == EditorMode.Harvest)
        {
            try
            {
                DrawWindow();
            }
            catch (Exception e)
            {
                BetterCaveDivingMod.Mod?.LogError(e.ToString());
            }
            finally
            {
                ImGui.End();
            }
        }
        if (GameTime.UnscaledElapsedTime >= _nextScan)
        {
            _nextScan = GameTime.UnscaledElapsedTime + 1.0;
            MarkVisible();
        }
    }

    static void MarkVisible()
    {
        if (!Settings.Current.AutoHarvest || GameManager.GameState != GameState.Running)
            return;
        var features = TerrainManager.Features;
        for (int i = 0; i < features.Count; i++)
        {
            var f = features[i];
            if (f is null || f.IsDestroying || f.Task != null || !Settings.Types.Contains(f.MinableDef.Id) || f.IsInFogOfWar())
                continue;
            HarvestTask.Create(f);
        }
        if (!Settings.Current.AutoHarvestCorpses)
            return;
        // Same checks as the game's area harvest order
        var corpses = Creature.Corpses;
        for (int i = 0; i < corpses.Count; i++)
        {
            var c = corpses[i];
            if (c is null || c.IsDestroying || !c.IsDead || c.HarvestResourceDef == null || c.Task != null || c.IsInFogOfWar())
                continue;
            HarvestTask.Create(c);
        }
    }

    static void DrawWindow()
    {
        if (Ui.Begin("Auto-harvest###BetterCaveDiving"u8))
        {
            Ui.Option("Mark checked types once visible", ref Settings.Current.AutoHarvest);
            ImGui.Separator();
            Ui.Option("Dead creatures", ref Settings.Current.AutoHarvestCorpses);
            Ui.Checklist(Types, Settings.Types);
        }
    }
}

static class Ui
{
    public static bool Begin(ReadOnlySpan<byte> title)
    {
        ImGui.SetNextWindowPos(new float2(24f, 140f), ImGuiCond.FirstUseEver, null);
        return ImGui.Begin(title, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
    }

    public static void Option(string label, ref bool value)
    {
        if (ImGui.Checkbox(label, ref value))
            Settings.Save();
    }

    public static void Checklist(IEnumerable<ThingDef> defs, HashSet<string> ids)
    {
        foreach (var def in defs)
        {
            bool selected = ids.Contains(def.Id);
            if (ImGui.Checkbox(def.DisplayNameOrId + "##" + def.Id, ref selected))
            {
                if (selected)
                    ids.Add(def.Id);
                else
                    ids.Remove(def.Id);
                Settings.Save();
            }
        }
    }
}
