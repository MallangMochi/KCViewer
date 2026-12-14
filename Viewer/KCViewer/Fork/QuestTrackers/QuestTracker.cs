using System;
using System.Collections.Generic;
using System.Linq;
using KCViewer.Core.Types;
using KCViewer.Window.Dialog.QuestTrackerManager.Enums;

namespace KCViewer.Fork.QuestTrackers;

/// <summary>
/// Fork: a quest's tracker in play: its tasks' progress and what the quest panel shows. A battle, a node, an exercise
/// or an expedition counts when the fleet meets the tracker's condition (and the task's own); a scrap counts without
/// a fleet, as the viewer did before.
/// </summary>
public sealed class QuestTracker(TrackerDefinition definition, FleetConditionEvaluator evaluator)
{
	public TrackerDefinition Definition { get; } = definition;

	private FleetConditionEvaluator Evaluator { get; } = evaluator;

	public int QuestId => Definition.QuestId;

	public IReadOnlyList<TrackerTask?> Tasks => Definition.Tasks;

	private IEnumerable<TrackerTask> KnownTasks => Tasks.OfType<TrackerTask>().Where(t => t is not UnknownTask);

	/// <summary>One task the viewer can count: the quest panel's 진척 +1 / -1 / 리셋 work on it.</summary>
	public TrackerTask? SingleTask => Tasks is [TrackerTask task] && task is not UnknownTask ? task : null;

	/// <summary>Every task reached its count (not the average, which a task past its count would push to 100%).</summary>
	public bool IsDone => Tasks.Count > 0 && Tasks.All(t => t is not null and not UnknownTask && t.IsDone);

	/// <summary>The tasks' average rate, for the progress bar.</summary>
	public double Ratio => KnownTasks.Where(t => t.Count > 0).Select(t => (double)t.Progress / t.Count).DefaultIfEmpty(0).Average();

	/// <summary>The tasks not done yet, one a line ("1/3 2-1보스S승리3"); 100% when all are.</summary>
	public string ProgressDisplay
	{
		get
		{
			if (Tasks.Count == 0) return "-";

			List<string> lines = Tasks
				.Select(t => t switch
				{
					null or UnknownTask => QuestTrackerManagerResources.UnknownTask,
					{ IsDone: true } => "",
					_ => $"{t.Progress}/{t.Count} {QuestTrackerText.ClearCondition(t, Definition.Conditions)}",
				})
				.Where(s => s.Length > 0)
				.ToList();

			return lines.Count == 0 ? "100%" : string.Join(" \n", lines);
		}
	}

	/// <summary>Every task's clear condition, one a line.</summary>
	public string ClearCondition => string.Join(" \n", Tasks.Select(t => QuestTrackerText.ClearCondition(t, Definition.Conditions)));

	/// <summary>The fleet condition line; empty without one.</summary>
	public string ConditionDisplay => QuestTrackerText.Condition(Definition.Conditions);

	public List<int> GetProgress() => Tasks.Select(t => t?.Progress ?? 0).ToList();

	public void SetProgress(IEnumerable<int> progress)
	{
		foreach ((TrackerTask? task, int value) in Tasks.Zip(progress))
		{
			if (task is not null) task.Progress = value;
		}
	}

	public void Reset()
	{
		foreach (TrackerTask? task in Tasks)
		{
			if (task is not null) task.Progress = 0;
		}
	}

	// ---- the game's 50% / 80%

	/// <summary>Quests whose 50% still means 2 of 3 (the viewer's list before).</summary>
	private static bool HalfIsTwoOfThree(int questId) => questId is
		211 or // Bd4
		218 or // Bd5
		256 or // Bm2
		261 or // Bw10
		303 or // C2
		307 or // C5
		324 or // C22
		331 or // C31
		333 or // C33
		335 or // C35
		337 or // C38
		402 or // D2
		416 or // D15
		607 or // F7
		608 or // F8
		612 or // F11
		810 or // B63
		886 or // B119
		1167; // Fw5

	/// <summary>
	/// The game's progress mark (api_progress_flag: 1 = 50%, 2 = 80%) raises a tracker of one task to the count it
	/// means, as the viewer's hard-coded progress did (ProgressData.CheckProgress): of 3, 50% is 1 (2 for the old
	/// quests) and 80% is 2; of 4, 80% is 3; else at least half / 80% of the count, the shared counter's shift kept.
	/// A tracker of more tasks is left as it is (the game's mark is for all of them).
	/// </summary>
	public bool ApplyGameProgress(int gameProgress)
	{
		if (SingleTask is not { } task) return false;

		int count = task.Count;
		int shift = Definition.SharedCounterShift;
		int AtLeast(double rate) => Math.Max(task.Progress, (int)Math.Ceiling((count + shift) * rate) - shift);

		int before = task.Progress;
		task.Progress = gameProgress switch
		{
			1 => count == 3 && !HalfIsTwoOfThree(QuestId) ? 1 : AtLeast(0.5),
			2 => count switch
			{
				3 => 2,
				4 => 3,
				_ => AtLeast(0.8),
			},
			_ => task.Progress,
		};

		return task.Progress != before;
	}

	// ---- counting; each returns whether a task changed

	private bool Meets(TrackerTask task, IReadOnlyList<IShipData> ships, int fleetId) =>
		Evaluator.Evaluate(Definition.Conditions, task.Condition, ships, fleetId);

	private bool CountIf<T>(Func<T, bool> matches, IReadOnlyList<IShipData>? ships, int fleetId, int amount = 1) where T : TrackerTask
	{
		bool changed = false;
		foreach (T task in Tasks.OfType<T>())
		{
			if (!matches(task)) continue;
			if (ships is not null && !Meets(task, ships, fleetId)) continue;

			int before = task.Progress;
			task.Progress += amount;
			changed |= task.Progress != before;
		}

		return changed;
	}

	private static bool On(MapRef map, int areaId, int infoId) => map.AreaId == areaId && map.InfoId == infoId;

	/// <summary>A node reached (sortie start and each move).</summary>
	public bool NodeReached(IReadOnlyList<IShipData> ships, int fleetId, int areaId, int infoId, int nodeId) =>
		CountIf<NodeReachTask>(t => On(t.Map, areaId, infoId) && t.NodeIds.Contains(nodeId), ships, fleetId);

	/// <summary>
	/// A battle's result, any node (a convoy escort success too, as a result of Any with boss = the end of the route):
	/// the node battle tasks, the battle tasks (ours) and, at a boss, the boss battle count (ours).
	/// </summary>
	public bool BattleFinished(IReadOnlyList<IShipData> ships, int fleetId, BattleRank rank, int areaId, int infoId, int nodeId, bool boss = false, bool convoy = false)
	{
		bool changed = false;
		if (!convoy)
		{
			changed |= CountIf<BattleNodeTask>(t => On(t.Map, areaId, infoId) && rank >= t.Rank && t.NodeIds.Contains(nodeId), ships, fleetId);
			if (boss) changed |= CountIf<EventTask>(t => t.Type == EventTask.BossReach, ships, fleetId);
		}

		changed |= CountIf<BattleTask>(t =>
			(t.Maps.Count == 0 || t.Maps.Any(m => On(m, areaId, infoId)))
			&& rank >= t.Rank
			&& (!t.BossOnly || boss)
			&& (t.Gauge is not { } gauge || IsGaugeBoss(gauge, areaId, infoId, nodeId)), ships, fleetId);

		return changed;
	}

	/// <summary>
	/// On 7-2 and 7-3, whether the node is the boss of the gauge (the viewer's CheckGaugeIndex72 / 73 before: 7-2 node 7
	/// the first, 15 the second; 7-3 nodes 5 and 8 the first, 18 and 23-25 the second); another map has one gauge.
	/// </summary>
	private static bool IsGaugeBoss(int gauge, int areaId, int infoId, int nodeId) => (areaId, infoId) switch
	{
		(7, 2) => nodeId switch
		{
			7 => gauge == 1,
			15 => gauge == 2,
			_ => false,
		},
		(7, 3) => nodeId switch
		{
			5 or 8 => gauge == 1,
			18 or 23 or 24 or 25 => gauge == 2,
			_ => false,
		},
		_ => true,
	};

	/// <summary>A boss battle's result.</summary>
	public bool BossBattleFinished(IReadOnlyList<IShipData> ships, int fleetId, BattleRank rank, int areaId, int infoId) =>
		CountIf<BossKillTask>(t => On(t.Map, areaId, infoId) && rank >= t.Rank, ships, fleetId);

	/// <summary>Enemy ships sunk in a battle, by type (ours).</summary>
	public bool ShipsSunk(IReadOnlyList<IShipData> ships, int fleetId, IReadOnlyList<ShipTypes> sunk)
	{
		bool changed = false;
		foreach (SinkTask task in Tasks.OfType<SinkTask>())
		{
			int n = sunk.Count(task.ShipTypes.Contains);
			if (n <= 0 || !Meets(task, ships, fleetId)) continue;

			int before = task.Progress;
			task.Progress += n;
			changed |= task.Progress != before;
		}

		return changed;
	}

	/// <summary>A sortie started (ours).</summary>
	public bool SortieStarted(IReadOnlyList<IShipData> ships, int fleetId) =>
		CountIf<EventTask>(t => t.Type == EventTask.Sortie, ships, fleetId);

	/// <summary>Something done in port (ours: construction, development, docking, ...), amount times; no fleet.</summary>
	public bool Done(int eventType, int amount = 1) =>
		amount > 0 && CountIf<EventTask>(t => t.Type == eventType, null, 0, amount);

	/// <summary>A map cleared for the first time.</summary>
	public bool MapClearedFirstTime(IReadOnlyList<IShipData> ships, int fleetId, int areaId, int infoId) =>
		CountIf<MapFirstClearTask>(t => On(t.Map, areaId, infoId), ships, fleetId);

	public bool ExerciseFinished(IReadOnlyList<IShipData> ships, int fleetId, BattleRank rank) =>
		CountIf<ExerciseTask>(t => rank >= t.Rank, ships, fleetId);

	public bool ExpeditionSucceeded(IReadOnlyList<IShipData> ships, int fleetId, int expeditionId)
	{
		bool changed = CountIf<ExpeditionTask>(t => t.ExpeditionId == expeditionId, ships, fleetId);
		changed |= CountIf<ExpeditionsTask>(t => t.ExpeditionIds.Count == 0 || t.ExpeditionIds.Contains(expeditionId), ships, fleetId);
		return changed;
	}

	/// <summary>
	/// Equipment scrapped: each piece of a matching kind counts (a count of times once). A tracker with a fleet
	/// condition counts only while the first fleet meets it (its flagship, as these quests ask and the hard-coded
	/// 621 / 685 / 695 did); without the first fleet nothing is checked.
	/// </summary>
	public bool EquipmentScrapped(IReadOnlyList<IEquipmentData> pieces, IReadOnlyList<IShipData>? firstFleet = null)
	{
		if (Definition.Conditions.Condition is not null && firstFleet is not null
			&& !Evaluator.Evaluate(Definition.Conditions, null, firstFleet, 1))
		{
			return false;
		}

		bool changed = false;
		changed |= CountEach<EquipmentScrapTask>(t => pieces.Count(e => e.EquipmentId == t.Id));
		changed |= CountEach<EquipmentCategoryScrapTask>(t => pieces.Count(e => e.MasterEquipment.CategoryType == t.Category));
		changed |= CountEach<EquipmentCardTypeScrapTask>(t => pieces.Count(e => (EquipmentCardType)e.MasterEquipment.CardType == t.CardType));
		changed |= CountEach<EquipmentIconTypeScrapTask>(t => pieces.Count(e => e.MasterEquipment.IconTypeTyped == t.IconType));
		changed |= CountEach<DiscardTask>(t => t.CountsAmount ? pieces.Count : 1);
		changed |= CountEach<DiscardKindTask>(t => t.CountsAmount ? pieces.Count(e => t.Values.Contains(DiscardKey(t.Kind, e))) : 1);
		return changed;
	}

	private static int DiscardKey(string kind, IEquipmentData piece) => kind switch
	{
		"Id" => (int)piece.EquipmentId,
		"CardType" => (int)piece.MasterEquipment.CardType,
		"Category" => (int)piece.MasterEquipment.CategoryType,
		"IconType" => piece.MasterEquipment.IconType,
		_ => -1,
	};

	private bool CountEach<T>(Func<T, int> amount) where T : TrackerTask
	{
		bool changed = false;
		foreach (T task in Tasks.OfType<T>())
		{
			int n = amount(task);
			if (n <= 0) continue;

			int before = task.Progress;
			task.Progress += n;
			changed |= task.Progress != before;
		}

		return changed;
	}
}
