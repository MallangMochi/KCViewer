using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KCViewer.Core.Types;
using KCViewer.Core.Types.Extensions;
using KCViewer.Data;
using KCViewer.Window.Dialog.QuestTrackerManager.Enums;

namespace KCViewer.Fork.QuestTrackers;

/// <summary>
/// Fork: the quest panel's words for a tracker. A task's clear condition as the viewer wrote it before
/// (2-1보스S승리1, 7-5-3 S승리1, 연습A승리3, ...). The fleet condition line as approved (mockups
/// 20261214-quest-tracker-conditions-v3 "171개 임무에 대한 문구시안은 3으로 진행" and 20261214-quest-tracker-hardcoded-v4
/// "시안 4 승인"): a ship's remodel as nothing / (이상) / (한정), &amp;&amp; and ||, a flagship and positions after the
/// ship, counts as (A || B) &gt;= 2 and (A + B) &gt;= 2 for ships.
/// </summary>
public static class QuestTrackerText
{
	// ---- clear conditions

	public static string ClearCondition(TrackerTask? task, TrackerConditionSet conditions)
	{
		string text = task switch
		{
			BossKillTask t => Map(t.Map) + QuestTracking.ClearConditionBoss + Rank(t.Rank) + t.Count,
			BattleNodeTask t => Map(t.Map) + Nodes(t.Name, t.NodeIds) + Space + Rank(t.Rank) + t.Count,
			NodeReachTask t => Map(t.Map) + Nodes(t.Name, t.NodeIds) + QuestTracking.Reach + t.Count,
			MapFirstClearTask t => Map(t.Map) + QuestTracking.MapFirstClear + t.Count,
			ExerciseTask t => QuestTracking.Exercise + ExerciseRank(t.Rank) + t.Count,
			ExpeditionTask t => Expedition(t.ExpeditionId) + " x " + t.Count,
			EquipmentScrapTask t => (KCDatabase.Instance.MasterEquipments[(int)t.Id]?.NameEN ?? $"#{(int)t.Id}") + Pieces(t.Count),
			EquipmentCategoryScrapTask t => (KCDatabase.Instance.EquipmentTypes[(int)t.Category]?.NameEN ?? $"#{(int)t.Category}") + Pieces(t.Count),
			EquipmentCardTypeScrapTask t => $"{QuestTracking.Illust}[{t.CardType.TranslatedName()}]" + Pieces(t.Count),
			EquipmentIconTypeScrapTask t => $"{QuestTracking.Icon}[{t.IconType.TranslatedName()}]" + Pieces(t.Count),
			// ours: the hard-coded progress's words (Progress*.GetClearCondition before)
			BattleTask t => Maps(t.Maps) + (t.BossOnly ? QuestTracking.ClearConditionBoss : "") + BattleRankText(t.Rank) + t.Count
				+ (t.Gauge is { } gauge ? string.Format(QuestTracking.GaugeIndex, gauge) : ""),
			ExpeditionsTask t => t.ExpeditionIds.Count > 0
				? string.Join("/", t.ExpeditionIds.Order().Select(Expedition)) + " x " + t.Count
				: QuestTracking.Expedition + t.Count,
			SinkTask t => string.Join("・", t.ShipTypes.Order().Select(s => KCDatabase.Instance.ShipTypes[(int)s]?.NameEN ?? $"#{(int)s}"))
				+ QuestTracking.Sunk + t.Count,
			EventTask t => EventText(t.Type) + t.Count,
			DiscardTask t => QuestTracking.Discard + t.Count + (t.CountsAmount ? QuestTracking.NumberOfPieces : QuestTracking.NumberOfTimes),
			DiscardKindTask t => string.Join("・", t.Values.Order().Select(v => DiscardValue(t.Kind, v)))
				+ QuestTracking.Discard + t.Count + (t.CountsAmount ? QuestTracking.NumberOfPieces : QuestTracking.NumberOfTimes),
			_ => QuestTrackerManagerResources.UnknownTask,
		};

		// a condition of this task only follows it (mockup 4: 7-2보스S승리1(제 2게이지) [제1함대])
		return task?.Condition is { } own ? $"{text} [{Fleet(own, conditions.Definitions)}]" : text;
	}

	private static string Space => CultureInfo.DefaultThreadCurrentCulture?.Name is "ja-JP" ? "" : " ";

	private static string Map(MapRef map) => $"{map.AreaId}-{map.InfoId}";

	private static string Nodes(string? name, List<int> nodes) => string.IsNullOrEmpty(name) ? $"({string.Join("・", nodes)})" : name;

	private static string Pieces(int count) => QuestTracking.Discard + count + QuestTracking.NumberOfPieces;

	private static string Expedition(int id) => KCDatabase.Instance.Mission[id] is { } mission
		? $"{mission.DisplayID}: {mission.NameEN}"
		: $"{id}";

	private static string Rank(BattleRank rank) => rank switch
	{
		BattleRank.Any => QuestTracking.ClearConditionClear,
		BattleRank.D or BattleRank.C => Constants.GetWinRank((int)rank) + QuestTracking.ClearConditionOrHigher,
		BattleRank.B => "",
		BattleRank.A or BattleRank.S or BattleRank.SS => Constants.GetWinRank((int)rank) + QuestTracking.ClearConditionRankVictories,
		_ => QuestTracking.ClearConditionBattle,
	};

	private static string Maps(List<MapRef> maps) => string.Join("・", maps
		.Select(m => m.AreaId * 10 + m.InfoId)
		.Order()
		.Select(n => $"{n / 10}-{n % 10}"));

	/// <summary>The hard-coded battle's rank words: 도착 (any), 전투 (E), D이상, 승리 (B), A승리.</summary>
	private static string BattleRankText(BattleRank rank) => rank switch
	{
		BattleRank.Any => QuestTracking.ClearConditionClear,
		BattleRank.D or BattleRank.C => Constants.GetWinRank((int)rank) + QuestTracking.ClearConditionOrHigher,
		BattleRank.B => QuestTracking.ClearConditionVictories,
		BattleRank.A or BattleRank.S or BattleRank.SS => Constants.GetWinRank((int)rank) + QuestTracking.ClearConditionRankVictories,
		_ => QuestTracking.ClearConditionBattle,
	};

	private static string EventText(int type) => type switch
	{
		EventTask.Sortie => QuestTracking.Sortie,
		EventTask.BossReach => QuestTracking.ClearConditionBoss + QuestTracking.ClearConditionClear,
		EventTask.Construction => QuestTracking.Construction,
		EventTask.Development => QuestTracking.Development,
		EventTask.Docking => QuestTracking.Repair,
		EventTask.Supply => QuestTracking.Supply,
		EventTask.Modernization => QuestTracking.Modernization,
		EventTask.Dismantle => QuestTracking.Dismantlement,
		EventTask.Improvement => QuestTracking.Improvement,
		_ => "?",
	};

	private static string DiscardValue(string kind, int value) => kind switch
	{
		"Id" => KCDatabase.Instance.MasterEquipments[value]?.NameEN ?? $"#{value}",
		"CardType" => $"{QuestTracking.Illust}[{value}]",
		"Category" => KCDatabase.Instance.EquipmentTypes[value]?.NameEN ?? $"#{value}",
		"IconType" => $"{QuestTracking.Icon}[{value}]",
		_ => $"???[{value}]",
	};

	private static string ExerciseRank(BattleRank rank) => rank switch
	{
		BattleRank.D or BattleRank.C => Constants.GetWinRank((int)rank) + QuestTracking.ClearConditionOrHigher,
		>= BattleRank.B => Constants.GetWinRank((int)rank) + QuestTracking.ClearConditionRankVictories,
		_ => "×",
	};

	// ---- the fleet condition line

	/// <summary>The fleet condition line, empty without one.</summary>
	public static string Condition(TrackerConditionSet set) => set.Condition is null ? "" : Fleet(set.Condition, set.Definitions);

	private static readonly string[] Comparisons = [">=", ">", "=", "!=", "<", "<="];

	private static string Comparison(int op) => op >= 0 && op < Comparisons.Length ? Comparisons[op] : ">=";

	private static FleetCondition? Deref(FleetCondition? c, List<ConditionDefinition> definitions)
	{
		// a reference to a reference is followed a few times at most
		for (int i = 0; i < 8 && c is ReferenceCondition r; i++)
		{
			c = definitions.FirstOrDefault(d => d.Name == r.Reference)?.Condition;
		}

		return c;
	}

	private static bool IsGroup(FleetCondition? c) => c is GroupCondition { Conditions.Count: > 1 };

	/// <summary>"a ship of type A or B" at fleet level, written as one count as the old ship type condition did.</summary>
	private static bool IsTypeOr(FleetCondition? c) => c is GroupCondition { IsOr: true, Conditions.Count: > 1 } g
		&& g.Conditions.All(x => x is ShipTypeCondition or ShipLevelCondition or ShipNationalityCondition);

	private static IEnumerable<FleetCondition> OrMembers(FleetCondition? c, List<ConditionDefinition> d)
	{
		c = Deref(c, d);
		if (c is GroupCondition { IsOr: true } g) return g.Conditions.SelectMany(x => OrMembers(x, d));
		return c is null ? [] : [c];
	}

	/// <summary>What one ship has to be.</summary>
	private static string One(FleetCondition? condition, List<ConditionDefinition> d)
	{
		FleetCondition? c = Deref(condition, d);
		string Wrap(FleetCondition? x) => IsGroup(Deref(x, d)) ? $"({One(x, d)})" : One(x, d);

		return c switch
		{
			GroupCondition g => string.Join(g.IsOr ? " || " : " && ", g.Conditions.Select(Wrap)),
			NotCondition n => $"{Wrap(n.Condition)} {ForkStrings.QuestTrackerNot}",
			ShipIdCondition s => ShipName(s.Id) + Remodel(s.Remodel),
			ShipTypeCondition t => t.ShipType.Display(),
			ShipClassCondition sc => KCDatabase.Instance.Translation.Ship.GetShipClass(sc.ShipClass),
			ShipLevelCondition l => $"Lv {l.Level}+",
			ShipNationalityCondition n => n.Nationality.Display() + QuestTrackerManagerResources.Kanmusu,
			SlotEquipmentCondition e => $"{KCDatabase.Instance.MasterEquipments[(int)e.EquipmentId]?.NameEN ?? $"#{(int)e.EquipmentId}"} ({ForkStrings.QuestTrackerSlot(e.Slot)})",
			SortieFleetCondition f => ForkStrings.QuestTrackerSortieFleet(f.Fleet),
			null => "",
			_ => QuestTrackerManagerResources.UnknownCondition,
		};
	}

	/// <summary>What the fleet has to be.</summary>
	private static string Fleet(FleetCondition? condition, List<ConditionDefinition> d)
	{
		FleetCondition? c = Deref(condition, d);

		switch (c)
		{
			case GroupCondition g when IsTypeOr(g):
				return $"({string.Join(" || ", g.Conditions.Select(x => One(x, d)))}) >= 1";

			case GroupCondition g:
				return string.Join(g.IsOr ? " || " : " && ", g.Conditions.Select(x =>
				{
					FleetCondition? y = Deref(x, d);
					return IsGroup(y) && !IsTypeOr(y) ? $"({Fleet(y, d)})" : Fleet(y, d);
				}));

			case NotCondition n:
				return $"({Fleet(n.Condition, d)}) {ForkStrings.QuestTrackerNot}";

			case ShipIdCondition or ShipClassCondition or SlotEquipmentCondition or SortieFleetCondition:
				return One(c, d);

			case ShipTypeCondition or ShipLevelCondition or ShipNationalityCondition:
				return $"({One(c, d)}) >= 1";

			case ShipPositionCondition p:
			{
				string where = p.Positions is [1]
					? $" ({QuestTrackerManagerResources.Flagship})"
					: $" ({QuestTrackerManagerResources.Position}：{string.Join(", ", p.Positions)})";
				FleetCondition? inner = Deref(p.Condition, d);
				return (IsGroup(inner) ? $"({One(inner, d)})" : One(inner, d)) + where;
			}

			case ShipCountCondition count:
			{
				FleetCondition? inner = Deref(count.Condition, d);

				// none but these types: the old allowed ship types condition
				if (inner is NotCondition not && count.Count == 0 && count.Operator == 2)
				{
					List<FleetCondition> allowed = OrMembers(not.Condition, d).ToList();
					if (allowed.All(x => x is ShipTypeCondition))
					{
						return $"({QuestTrackerManagerResources.ConditionType_AllowedShipTypes}：{string.Join("・", allowed.Cast<ShipTypeCondition>().Select(x => x.ShipType.Display()))})";
					}
				}

				if (inner is null) return $"({ForkStrings.QuestTrackerFleetSize}) {Comparison(count.Operator)} {count.Count}";

				List<FleetCondition> members = OrMembers(inner, d).ToList();
				bool ships = members.Count > 1 && members.All(x => x is ShipIdCondition or ShipClassCondition);
				string body = members.Count > 1
					? string.Join(ships ? " + " : " || ", members.Select(x => IsGroup(x) ? $"({One(x, d)})" : One(x, d)))
					: One(inner, d);
				return $"({body}) {Comparison(count.Operator)} {count.Count}";
			}

			case null:
				return "";

			default:
				return QuestTrackerManagerResources.UnknownCondition;
		}
	}

	private static string ShipName(ShipId id) => KCDatabase.Instance.MasterShips[(int)id]?.NameEN ?? $"#{(int)id}";

	private static string Remodel(int remodel) => remodel switch
	{
		1 => $" ({ForkStrings.QuestTrackerRemodelAtLeast})",
		2 => $" ({ForkStrings.QuestTrackerRemodelExact})",
		_ => "",
	};
}
