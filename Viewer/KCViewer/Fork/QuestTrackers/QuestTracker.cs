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

	/// <summary>A battle's result, any node.</summary>
	public bool BattleFinished(IReadOnlyList<IShipData> ships, int fleetId, BattleRank rank, int areaId, int infoId, int nodeId) =>
		CountIf<BattleNodeTask>(t => On(t.Map, areaId, infoId) && rank >= t.Rank && t.NodeIds.Contains(nodeId), ships, fleetId);

	/// <summary>A boss battle's result.</summary>
	public bool BossBattleFinished(IReadOnlyList<IShipData> ships, int fleetId, BattleRank rank, int areaId, int infoId) =>
		CountIf<BossKillTask>(t => On(t.Map, areaId, infoId) && rank >= t.Rank, ships, fleetId);

	/// <summary>A map cleared for the first time.</summary>
	public bool MapClearedFirstTime(IReadOnlyList<IShipData> ships, int fleetId, int areaId, int infoId) =>
		CountIf<MapFirstClearTask>(t => On(t.Map, areaId, infoId), ships, fleetId);

	public bool ExerciseFinished(IReadOnlyList<IShipData> ships, int fleetId, BattleRank rank) =>
		CountIf<ExerciseTask>(t => rank >= t.Rank, ships, fleetId);

	public bool ExpeditionSucceeded(IReadOnlyList<IShipData> ships, int fleetId, int expeditionId) =>
		CountIf<ExpeditionTask>(t => t.ExpeditionId == expeditionId, ships, fleetId);

	/// <summary>Equipment scrapped: each piece of a matching kind counts.</summary>
	public bool EquipmentScrapped(IReadOnlyList<IEquipmentData> pieces)
	{
		bool changed = false;
		changed |= CountEach<EquipmentScrapTask>(t => pieces.Count(e => e.EquipmentId == t.Id));
		changed |= CountEach<EquipmentCategoryScrapTask>(t => pieces.Count(e => e.MasterEquipment.CategoryType == t.Category));
		changed |= CountEach<EquipmentCardTypeScrapTask>(t => pieces.Count(e => (EquipmentCardType)e.MasterEquipment.CardType == t.CardType));
		changed |= CountEach<EquipmentIconTypeScrapTask>(t => pieces.Count(e => e.MasterEquipment.IconTypeTyped == t.IconType));
		return changed;
	}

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
