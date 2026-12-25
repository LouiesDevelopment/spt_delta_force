using System.Collections.Generic;
using BepInEx;
using Mono.Cecil;
using MoreBotsAPI;

namespace DeltaForce.Prepatch;

public static class DeltaTypePatch
{
    public static IEnumerable<string> TargetDLLs { get; } = new[] { "Assembly-CSharp.dll" };

    public static void Patch(ref AssemblyDefinition assembly)
    {
        Register(assembly, 961054, "bossFrost", "FROST", true);
        Register(assembly, 961055, "followerGrinch", "GRINCH", false);
        Register(assembly, 961056, "followerSandman", "SANDMAN", false);
        Register(assembly, 961057, "followerTruck", "TRUCK", false);
        CustomWildSpawnTypeManager.AddSuitableGroup(new List<int> { 961054, 961055, 961056, 961057 });
    }

    private static void Register(AssemblyDefinition assembly, int value, string name, string label, bool isBoss)
    {
        const int raiderBrain = 9;
        var type = new CustomWildSpawnType(value, name, label, raiderBrain, isBoss, !isBoss, false);
        type.SetCountAsBossForStatistics(isBoss);
        type.SetShouldUseFenceNoBossAttack(false, false);
        type.SetExcludedDifficulties(new List<int> { 0, 2, 3 });
        type.SetSAINSettings(new SAINSettings(type.WildSpawnTypeValue)
        {
            Name = label,
            Description = "Delta Force.",
            Section = label,
            BaseBrain = "PMC",
            BrainsToApply = new List<string> { "PMC" },
        });
        CustomWildSpawnTypeManager.RegisterWildSpawnType(type, assembly);
    }
}

[BepInDependency("com.morebotsapiprepatch.tacticaltoaster", BepInDependency.DependencyFlags.HardDependency)]
[BepInPlugin("com.louies.deltaforce", "Delta Force", "1.0.0")]
public sealed class Plugin : BaseUnityPlugin { }
