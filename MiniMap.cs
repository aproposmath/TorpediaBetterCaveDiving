using System.Reflection;
using System.Reflection.Emit;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using Torpedia;
using Torpedia.Rendering;
using Torpedia.Ui;

namespace BetterCaveDiving;

// Mouse wheel over the minimap zooms around the cursor, middle-drag (vanilla) pans
[HarmonyPatch(typeof(MiniMapWindow), nameof(MiniMapWindow.DrawBody))]
static class MiniMapZoomPatch
{
    const float Step = 1.25f;
    // Largest zoom shows a map texel as this many pixels
    const float MaxTexelPixels = 8f;

    internal static float Zoom = 1f;
    internal static bool Active;
    internal static MiniMapView? Last;

    static void Prefix(MiniMapWindow __instance)
    {
        Active = true;
        float wheel = ImGui.GetIO().MouseWheel;
        if (wheel == 0f || Last is not { } view || view.PixelsPerMetre <= 0f)
            return;
        float4 picture = MiniMapWindow.PictureOf(ImGui.GetWindowPos(), ImGui.GetWindowSize(), UiMetrics.UiScale);
        if (!MiniMapWindow.OverPicture(picture))
            return;
        float basePpm = view.PixelsPerMetre / Zoom;
        float maxZoom = MathF.Max(1f, MaxTexelPixels / (basePpm * view.Extents.TexelMetres));
        float zoom = Math.Clamp(Zoom * MathF.Pow(Step, wheel), 1f, maxZoom);
        if (zoom == Zoom)
            return;
        Zoom = zoom;
        // Keep the world point under the cursor in place
        float2 mouse = ImGui.GetMousePos();
        float2 world = view.ViewToWorld(mouse);
        float2 mid = (view.ViewMin + view.ViewMax) * 0.5f;
        float ppm = basePpm * zoom;
        float2 centre = new(world.X - (mouse.X - mid.X) / ppm, world.Y + (mouse.Y - mid.Y) / ppm);
        __instance._centre = centre;
        __instance._rest = centre;
        __instance._panned = true;
    }

    static void Finalizer() => Active = false;
}

[HarmonyPatch(typeof(MiniMapView), nameof(MiniMapView.Draw))]
static class MiniMapViewDrawPatch
{
    static void Postfix(bool __result, ref MiniMapView view)
    {
        if (MiniMapZoomPatch.Active)
            MiniMapZoomPatch.Last = __result ? view : null;
    }
}

[HarmonyPatch]
static class MiniMapViewScalePatch
{
    static MethodBase TargetMethod() => AccessTools.GetDeclaredConstructors(typeof(MiniMapView)).Single(c => !c.IsStatic);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var field = AccessTools.Field(typeof(MiniMapView), nameof(MiniMapView.PixelsPerMetre));
        var list = code.ToList();
        int i = list.FindIndex(ci => ci.StoresField(field));
        if (i < 0 || list.FindLastIndex(ci => ci.StoresField(field)) != i)
            throw new InvalidOperationException("expected 1 store of MiniMapView.PixelsPerMetre, the game code changed");
        list.Insert(i, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MiniMapViewScalePatch), nameof(Scale))));
        return list;
    }

    static float Scale(float ppm) => MiniMapZoomPatch.Active ? ppm * MiniMapZoomPatch.Zoom : ppm;
}
