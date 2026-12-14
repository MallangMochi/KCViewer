using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using KCViewer.Core.Types;
using KCViewer.Window.Dialog.QuestTrackerManager.Enums;

namespace KCViewer.Fork.QuestTrackers;

// Fork: the quest trackers' data, ours (handoff/quest-tracker-v2-analysis-20261214.md 8절; user's decisions 2026-12-14
// "기존 추적기 v1 v2코드를 모두 걷어내고 우리 코드로 재생성", "74식 자료를 바탕으로 새 자료를 만드는 것이므로 우리 자료가 되고",
// data at the translations' address Data/KCViewer/QuestTrackers.json "1번안으로"). The JSON keeps the meaning and the
// type numbers of EO's QuestTrackersV2.json (conditions 0-9, tasks 1-10); ours start at 100. A type this viewer does not
// know is kept as unknown: its task never counts, its condition does not block.

/// <summary>A quest's tracker: its tasks (progress is kept by their order) and the fleet it needs.</summary>
public sealed class TrackerDefinition
{
	public int QuestId { get; init; }
	public List<TrackerTask?> Tasks { get; init; } = [];
	public TrackerConditionSet Conditions { get; init; } = new();

	/// <summary>
	/// Ours: the game's counter of this quest is shared with another quest and runs this many ahead (the viewer's
	/// SharedCounterShift before: development, construction, scrap quests); used reading the game's 50% / 80%.
	/// </summary>
	public int SharedCounterShift { get; init; }
}

public sealed class TrackerConditionSet
{
	/// <summary>Named conditions the condition refers to (<see cref="ReferenceCondition"/>).</summary>
	public List<ConditionDefinition> Definitions { get; init; } = [];
	public FleetCondition? Condition { get; init; }
}

public sealed class ConditionDefinition
{
	public string? Name { get; init; }
	public FleetCondition? Condition { get; init; }
}

public sealed record MapRef
{
	public int AreaId { get; init; } = 1;
	public int InfoId { get; init; } = 1;
}

// ---- fleet conditions

[JsonConverter(typeof(FleetConditionConverter))]
public abstract class FleetCondition;

/// <summary>0: all (AND, 0) or any (OR, 1) of the conditions.</summary>
public sealed class GroupCondition : FleetCondition
{
	public int Operator { get; init; }
	public List<FleetCondition?> Conditions { get; init; } = [];
	public bool IsOr => Operator == 1;
}

/// <summary>1: the condition is false.</summary>
public sealed class NotCondition : FleetCondition
{
	public FleetCondition? Condition { get; init; }
}

/// <summary>2: a named condition of the tracker's definitions.</summary>
public sealed class ReferenceCondition : FleetCondition
{
	public string? Reference { get; init; }
}

/// <summary>3: a ship; Remodel 0 any remodel of its line, 1 this one or a later remodel, 2 exactly this one.</summary>
public sealed class ShipIdCondition : FleetCondition
{
	public ShipId Id { get; init; }
	public int Remodel { get; init; }
}

/// <summary>4: a ship type.</summary>
public sealed class ShipTypeCondition : FleetCondition
{
	public ShipTypes ShipType { get; init; }
}

/// <summary>5: a ship class.</summary>
public sealed class ShipClassCondition : FleetCondition
{
	public ShipClass ShipClass { get; init; }
}

/// <summary>6: every listed position (1-based) exists and its ship meets the condition.</summary>
public sealed class ShipPositionCondition : FleetCondition
{
	public List<int> Positions { get; init; } = [];
	public FleetCondition? Condition { get; init; }
}

/// <summary>7: the number of ships meeting the condition (every ship without one) compared with Count.</summary>
public sealed class ShipCountCondition : FleetCondition
{
	public int Count { get; init; }
	/// <summary>0 &gt;=, 1 &gt;, 2 =, 3 !=, 4 &lt;, 5 &lt;=</summary>
	public int Operator { get; init; }
	public FleetCondition? Condition { get; init; }
}

/// <summary>8: level at least.</summary>
public sealed class ShipLevelCondition : FleetCondition
{
	public int Level { get; init; }
}

/// <summary>9: a nationality.</summary>
public sealed class ShipNationalityCondition : FleetCondition
{
	public ShipNationality Nationality { get; init; }
}

/// <summary>100 (ours): the ship has the equipment in the slot (1-based).</summary>
public sealed class SlotEquipmentCondition : FleetCondition
{
	public int Slot { get; init; } = 1;
	public EquipmentId EquipmentId { get; init; }
}

/// <summary>101 (ours): the fleet that sortied is this fleet.</summary>
public sealed class SortieFleetCondition : FleetCondition
{
	public int Fleet { get; init; } = 1;
}

/// <summary>A condition type this viewer does not know: it does not block.</summary>
public sealed class UnknownCondition(int type) : FleetCondition
{
	public int Type { get; } = type;
}

// ---- tasks

[JsonConverter(typeof(TrackerTaskConverter))]
public abstract class TrackerTask
{
	public int Count { get; init; } = 1;

	/// <summary>Ours: a condition of this task only, in addition to the tracker's (a fleet check on some battles only).</summary>
	public FleetCondition? Condition { get; init; }

	private int progress;

	[JsonIgnore]
	public int Progress
	{
		get => progress;
		set => progress = Math.Clamp(value, 0, Math.Max(Count, 0));
	}

	[JsonIgnore]
	public bool IsDone => Progress >= Count;
}

/// <summary>1: a boss of the map won with the rank.</summary>
public sealed class BossKillTask : TrackerTask
{
	public MapRef Map { get; init; } = new();
	public BattleRank Rank { get; init; } = BattleRank.S;
}

/// <summary>2: an expedition succeeded.</summary>
public sealed class ExpeditionTask : TrackerTask
{
	public int ExpeditionId { get; init; } = 1;
}

/// <summary>3: a battle at one of the nodes won with the rank.</summary>
public sealed class BattleNodeTask : TrackerTask
{
	public MapRef Map { get; init; } = new();
	public BattleRank Rank { get; init; } = BattleRank.S;
	public List<int> NodeIds { get; init; } = [];
	public string? Name { get; init; }
}

/// <summary>4: one of the nodes reached.</summary>
public sealed class NodeReachTask : TrackerTask
{
	public MapRef Map { get; init; } = new();
	public List<int> NodeIds { get; init; } = [];
	public string? Name { get; init; }
}

/// <summary>5: the map's first clear.</summary>
public sealed class MapFirstClearTask : TrackerTask
{
	public MapRef Map { get; init; } = new();
}

/// <summary>6: an exercise won with the rank.</summary>
public sealed class ExerciseTask : TrackerTask
{
	public BattleRank Rank { get; init; } = BattleRank.S;
}

/// <summary>7: pieces of the equipment scrapped.</summary>
public sealed class EquipmentScrapTask : TrackerTask
{
	public EquipmentId Id { get; init; }
}

/// <summary>8: pieces of the equipment type scrapped.</summary>
public sealed class EquipmentCategoryScrapTask : TrackerTask
{
	public EquipmentTypes Category { get; init; }
}

/// <summary>9: pieces of the card type scrapped.</summary>
public sealed class EquipmentCardTypeScrapTask : TrackerTask
{
	public EquipmentCardType CardType { get; init; }
}

/// <summary>10: pieces of the icon type scrapped.</summary>
public sealed class EquipmentIconTypeScrapTask : TrackerTask
{
	public EquipmentIconType IconType { get; init; }
}

// Ours from 100: the viewer's hard-coded quest progress moved into the data ("하드코딩 자료도 모두 새 추적기로 이전해 통합",
// handoff 8.6.1; texts as mockup 20261214-quest-tracker-hardcoded-v4, approved "시안 4 승인").

/// <summary>
/// 100 (ours): a battle won with the rank (Any: any result) on one of the maps (any map without one), at a boss only
/// when BossOnly; with Gauge, on 7-2 / 7-3 only the boss of that gauge. A convoy escort success (event 8) counts as a
/// result of Any, at the boss when it is the end of the route.
/// </summary>
public sealed class BattleTask : TrackerTask
{
	public List<MapRef> Maps { get; init; } = [];
	public bool BossOnly { get; init; }
	public BattleRank Rank { get; init; } = BattleRank.Any;
	public int? Gauge { get; init; }
}

/// <summary>101 (ours): one of the expeditions succeeded (any expedition without one).</summary>
public sealed class ExpeditionsTask : TrackerTask
{
	public List<int> ExpeditionIds { get; init; } = [];
}

/// <summary>102 (ours): an enemy ship of one of the types sunk in a battle.</summary>
public sealed class SinkTask : TrackerTask
{
	public List<ShipTypes> ShipTypes { get; init; } = [];
}

/// <summary>
/// 103-111 (ours): something done in port or at sea, counted once each time: 103 a sortie, 104 a boss battle (any
/// result), 105 a construction, 106 a development (each try of a triple one), 107 a docking, 108 a supply,
/// 109 a modernization that succeeded, 110 a ship dismantled (each ship), 111 an improvement tried.
/// </summary>
public sealed class EventTask : TrackerTask
{
	public const int Sortie = 103, BossReach = 104, Construction = 105, Development = 106, Docking = 107, Supply = 108,
		Modernization = 109, Dismantle = 110, Improvement = 111;

	[JsonPropertyName("type")]
	public int Type { get; init; }
}

/// <summary>112 (ours): equipment scrapped: each piece when CountsAmount, else once each time.</summary>
public sealed class DiscardTask : TrackerTask
{
	public bool CountsAmount { get; init; }
}

/// <summary>
/// 113 (ours): pieces scrapped whose Kind is one of the values: Id (equipment id), CardType (the picture book's type),
/// Category (equipment type) or IconType; each piece when CountsAmount, else once each time.
/// </summary>
public sealed class DiscardKindTask : TrackerTask
{
	public string Kind { get; init; } = "Category";
	public List<int> Values { get; init; } = [];
	public bool CountsAmount { get; init; } = true;
}

/// <summary>A task type this viewer does not know: it never counts.</summary>
public sealed class UnknownTask(int type) : TrackerTask
{
	public int Type { get; } = type;
}

// ---- reading

public static class QuestTrackerJson
{
	public static readonly JsonSerializerOptions Options = new()
	{
		AllowTrailingCommas = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
	};

	public static List<TrackerDefinition> Parse(string text) =>
		JsonSerializer.Deserialize<List<TrackerDefinition>>(text.TrimStart('﻿'), Options) ?? [];

	internal static int TypeOf(JsonElement json) =>
		json.ValueKind is JsonValueKind.Object && json.TryGetProperty("type", out JsonElement type) && type.TryGetInt32(out int value)
			? value
			: -1;
}

public sealed class FleetConditionConverter : JsonConverter<FleetCondition>
{
	public override FleetCondition? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		using JsonDocument document = JsonDocument.ParseValue(ref reader);
		JsonElement json = document.RootElement;
		if (json.ValueKind is JsonValueKind.Null) return null;

		int type = QuestTrackerJson.TypeOf(json);
		return type switch
		{
			0 => json.Deserialize<GroupCondition>(options),
			1 => json.Deserialize<NotCondition>(options),
			2 => json.Deserialize<ReferenceCondition>(options),
			3 => json.Deserialize<ShipIdCondition>(options),
			4 => json.Deserialize<ShipTypeCondition>(options),
			5 => json.Deserialize<ShipClassCondition>(options),
			6 => json.Deserialize<ShipPositionCondition>(options),
			7 => json.Deserialize<ShipCountCondition>(options),
			8 => json.Deserialize<ShipLevelCondition>(options),
			9 => json.Deserialize<ShipNationalityCondition>(options),
			100 => json.Deserialize<SlotEquipmentCondition>(options),
			101 => json.Deserialize<SortieFleetCondition>(options),
			_ => new UnknownCondition(type),
		};
	}

	public override void Write(Utf8JsonWriter writer, FleetCondition value, JsonSerializerOptions options) =>
		throw new NotSupportedException("the trackers' data is only read");
}

public sealed class TrackerTaskConverter : JsonConverter<TrackerTask>
{
	public override TrackerTask? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		using JsonDocument document = JsonDocument.ParseValue(ref reader);
		JsonElement json = document.RootElement;
		if (json.ValueKind is JsonValueKind.Null) return null;

		int type = QuestTrackerJson.TypeOf(json);
		return type switch
		{
			1 => json.Deserialize<BossKillTask>(options),
			2 => json.Deserialize<ExpeditionTask>(options),
			3 => json.Deserialize<BattleNodeTask>(options),
			4 => json.Deserialize<NodeReachTask>(options),
			5 => json.Deserialize<MapFirstClearTask>(options),
			6 => json.Deserialize<ExerciseTask>(options),
			7 => json.Deserialize<EquipmentScrapTask>(options),
			8 => json.Deserialize<EquipmentCategoryScrapTask>(options),
			9 => json.Deserialize<EquipmentCardTypeScrapTask>(options),
			10 => json.Deserialize<EquipmentIconTypeScrapTask>(options),
			100 => json.Deserialize<BattleTask>(options),
			101 => json.Deserialize<ExpeditionsTask>(options),
			102 => json.Deserialize<SinkTask>(options),
			>= EventTask.Sortie and <= EventTask.Improvement => json.Deserialize<EventTask>(options),
			112 => json.Deserialize<DiscardTask>(options),
			113 => json.Deserialize<DiscardKindTask>(options),
			_ => new UnknownTask(type) { Count = json.TryGetProperty("Count", out JsonElement c) && c.TryGetInt32(out int n) ? n : 0 },
		};
	}

	public override void Write(Utf8JsonWriter writer, TrackerTask value, JsonSerializerOptions options) =>
		throw new NotSupportedException("the trackers' data is only read");
}
