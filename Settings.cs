using Tomlet;
using Tomlet.Attributes;
using Torpedia;
using TorpediaML;

namespace BetterCaveDiving;

public sealed class BetterCaveDivingMod : ITorpediaMod
{
    internal static ModContext? Mod;

    public void OnLoad(ModContext context)
    {
        Mod = context;
        Patches.Apply(context, typeof(BetterCaveDivingMod).Assembly);
        Settings.Load();
    }
}

// Kept in the game's data folder so redeploying the mod keeps them
public sealed class Settings
{
    [TomlField("auto_harvest")]
    public bool AutoHarvest = true;

    [TomlField("auto_harvest_corpses")]
    public bool AutoHarvestCorpses;

    [TomlField("auto_harvest_types")]
    public List<string> AutoHarvestTypes = [];

    public static Settings Current = new();

    internal static readonly HashSet<string> Types = [];

    static string File => Path.Join(Defines.Paths.LocalData, "BetterCaveDiving.toml");

    public static void Load()
    {
        try
        {
            if (System.IO.File.Exists(File))
                Current = TomletMain.To<Settings>(System.IO.File.ReadAllText(File));
        }
        catch (Exception e)
        {
            BetterCaveDivingMod.Mod?.LogWarning($"cannot read {File}, using defaults: {e.Message}");
        }
        Types.Clear();
        Types.UnionWith(Current.AutoHarvestTypes);
    }

    public static void Save()
    {
        Current.AutoHarvestTypes = Types.Order().ToList();
        try
        {
            System.IO.File.WriteAllText(File, TomletMain.TomlStringFrom(Current));
        }
        catch (IOException e)
        {
            BetterCaveDivingMod.Mod?.LogError($"cannot write {File}: {e.Message}");
        }
    }
}
