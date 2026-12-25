using System.Reflection;
using System.Text.Json;
using MoreBotsServer;
using MoreBotsServer.Interop;
using MoreBotsServer.Models;
using MoreBotsServer.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Bots;
using Range = SemanticVersioning.Range;
using Path = System.IO.Path;
using SPTarkov.Server.Core.Utils.Json;

namespace DeltaForce.Server;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.louies.deltaforce";
    public string Name { get; init; } = "Delta Force";
    public string Author { get; init; } = "Louies Development";
    public List<string>? Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = new(1, 0, 0);
    public Range SptVersion { get; init; } = new("~4.1.6");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, Range>? ModDependencies { get; init; } = new()
    {
        { "com.morebotsapi.tacticaltoaster", new Range("~2.1.1") },
        { "me.sol.sain", new Range("~4.5.0") },
        { "com.wtt.contentbackport", new Range("~2.0.4") },
        { "com.crackbone.artem-wtt", new Range(">=0.0.1") }
    };
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}

public record DeltaConfig(Dictionary<string, double> spawns);

public static class Squad
{
    public static readonly (int Id, string Key, string Label)[] Members =
    [
        (961054, "bossFrost", "FROST"),
        (961055, "followerGrinch", "GRINCH"),
        (961056, "followerSandman", "SANDMAN"),
        (961057, "followerTruck", "TRUCK")
    ];
}

[Injectable(TypePriority = OnLoadOrder.Preload + 2)]
public sealed class DeltaSain(SainInteropRegistration sain) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        foreach (var (id, key, name) in Squad.Members)
        {
            sain.RegisterBotType(new MoreBotsSainBotTypeRegistration
            {
                WildSpawnType = id,
                BotDbKey = key,
                Name = name,
                Section = name,
                DifficultyModifier = 1.0f,
                BrainsToApply = ["PMC"],
                LayersToRemove = ["Request", "PmcBear", "PmcUsec", "StationaryWS"]
            });
        }
        return Task.CompletedTask;
    }
}

[Injectable(InjectionType = InjectionType.Singleton, TypePriority = MoreBotsServer.MoreBotsLoadOrder.LoadBots)]
public sealed class DeltaLoad(MoreBotsAPI moreBots, MoreBotsCustomBotTypeService types, LocaleTable localeTable) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        await moreBots.LoadBots(Assembly.GetExecutingAssembly());
        types.AddCustomWildSpawnTypeNames(Squad.Members.ToDictionary(m => m.Id, m => m.Key));

        foreach (var lazyLocale in localeTable.Global.Values)
        {
            lazyLocale.AddTransformer(data =>
            {
                if (data != null)
                {
                    foreach (var member in Squad.Members) data[$"ScavRole/{member.Label}"] = member.Label;
                }
                return data;
            });
        }
    }
}

[Injectable(InjectionType = InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 100)]
public sealed class DeltaSetup(
    BotTable bots,
    TemplateTable templates,
    LocaleTable locales,
    LocationTable locations,
    ISptLogger<DeltaSetup> logger) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        foreach (var (_, key, label) in Squad.Members)
        {
            if (!bots.Types.TryGetValue(key.ToLowerInvariant(), out var bot) || bot is null)
            {
                logger.Error($"[DELTA] {key}.json did not load, no spawns added.");
                return Task.CompletedTask;
            }

            var inventory = bot.BotInventory;
            CheckWeapons(label, inventory, EquipmentSlots.FirstPrimaryWeapon);
            CheckWeapons(label, inventory, EquipmentSlots.Holster);
            AddArmour(label, inventory, EquipmentSlots.Headwear);
            AddArmour(label, inventory, EquipmentSlots.TacticalVest);
            foreach (var slot in new[] { EquipmentSlots.FaceCover, EquipmentSlots.Eyewear, EquipmentSlots.Backpack })
            {
                if (!inventory.Equipment.TryGetValue(slot, out var pool)) continue;
                foreach (var id in pool.Keys.Where(id => !templates.Items.ContainsKey(id)))
                {
                    logger.Error($"[DELTA] {label} {slot} {id} is not loaded.");
                }
            }
        }

        AddSpawns();
        return Task.CompletedTask;
    }

    private string Name(MongoId id) =>
        locales.Global["en"].Value!.TryGetValue($"{id} Name", out var n) ? n : id.ToString();

    private void CheckWeapons(string who, BotTypeInventory inventory, EquipmentSlots slot)
    {
        var weapons = inventory.Equipment[slot];
        foreach (var id in weapons.Keys.ToList())
        {
            var parts = new List<MongoId> { id };
            for (var i = 0; i < parts.Count; i++)
            {
                if (inventory.Mods.TryGetValue(parts[i], out var slots))
                {
                    parts.AddRange(slots.Values.SelectMany(v => v));
                }
            }

            var missing = parts.Where(p => !templates.Items.ContainsKey(p)).Distinct().ToList();
            if (missing.Count > 0)
            {
                weapons.Remove(id);
                logger.Error($"[DELTA] {who} weapon {Name(id)} removed, parts not loaded: {string.Join(", ", missing)}");
                continue;
            }

            var props = templates.Items[id].Properties!;
            var caliber = props.AmmoCaliber ?? "";
            if (!inventory.Ammo.ContainsKey(caliber) && props.DefAmmo.HasValue)
            {
                inventory.Ammo[caliber] = new Dictionary<MongoId, double> { { props.DefAmmo.Value, 1 } };
            }
            logger.Info($"[DELTA] {who} weapon OK: {Name(id)} ({caliber})");
        }
    }

    private void AddArmour(string who, BotTypeInventory inventory, EquipmentSlots slot)
    {
        foreach (var id in inventory.Equipment[slot].Keys)
        {
            if (!templates.Items.TryGetValue(id, out var item))
            {
                logger.Error($"[DELTA] {who} {slot} {id} is not loaded. Is WTT-Artem installed?");
                continue;
            }

            var mods = new Dictionary<string, HashSet<MongoId>>();
            foreach (var s in item.Properties?.Slots ?? [])
            {
                var filter = s.Properties?.Filters?.FirstOrDefault();
                if (s.Name is null || filter?.Filter is null || filter.Filter.Count == 0) continue;
                if (slot == EquipmentSlots.Headwear
                    && !s.Name.StartsWith("helmet_", StringComparison.OrdinalIgnoreCase)) continue;
                mods[s.Name] = [filter.Plate ?? filter.Filter.First()];
            }
            if (mods.Count > 0) inventory.Mods[id] = mods;
            logger.Info($"[DELTA] {who} {slot}: {Name(id)}");
        }
    }

    private void AddSpawns()
    {
        var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
        var config = JsonSerializer.Deserialize<DeltaConfig>(
            File.ReadAllText(Path.Combine(folder, "db", "spawns.json")))!;

        foreach (var (map, chance) in config.spawns)
        {
            var location = locations.GetLocation(map)?.Base;
            var zones = string.Join(",", (location?.OpenZones ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(z => !z.Contains("snipe", StringComparison.OrdinalIgnoreCase)));

            if (location?.BossLocationSpawn is null || zones.Length == 0)
            {
                logger.Warning($"[DELTA] No spawn zones for '{map}', skipped.");
                continue;
            }

            location.BossLocationSpawn.Add(new BossLocationSpawn
            {
                SptId = "louies-delta",
                BossName = "bossFrost",
                BossChance = chance,
                BossDifficulty = "normal",
                BossEscortAmount = "1",
                BossEscortDifficulty = "normal",
                BossEscortType = "followerGrinch",
                BossZone = zones,
                IsBossPlayer = false,
                IsRandomTimeSpawn = false,
                Time = -1,
                Delay = 0,
                TriggerId = "",
                TriggerName = "",
                Supports = Squad.Members.Skip(1).Select(m => new BossSupport
                {
                    BossEscortType = m.Key,
                    BossEscortDifficulty = new ListOrT<string>(new List<string> { "normal" }, null),
                    BossEscortAmount = "1"
                }).ToList(),
                ForceSpawn = false,
                IgnoreMaxBots = true,
                SpawnMode = ["regular", "pve"]
            });
            logger.Info($"[DELTA] {map}: {chance}% spawn chance.");
        }
    }
}
