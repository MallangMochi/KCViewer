using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using KCViewer.Core;
using KCViewer.Core.Types;
using KCViewer.Core.Types.Quests;
using KCViewer.Data;
using KCViewer.Data.Battle;
using KCViewer.Observer;
using KCViewer.Utility;
using KCViewer.Window.Dialog.QuestTrackerManager.Enums;

namespace KCViewer.Fork.QuestTrackers;

/// <summary>
/// Fork: the quest trackers in play (handoff/quest-tracker-v2-analysis-20261214.md 8절), in place of the system quest
/// tracker that read EO's data. The data is ours at the translations' address (Data/KCViewer/QuestTrackers.json),
/// fetched into the data folder's KCViewer/ when its version changes. Counting, the resets by the quest list and the
/// hourly save are those of the tracker before; the progress is kept by quest and task in Record/QuestTrackerProgress.json,
/// first taken over from the system tracker's Record/SystemQuestProgress.json (same tasks in the same order).
/// </summary>
public sealed class QuestTrackerManager
{
	public const string FileName = "QuestTrackers.json";

	private static string DataPath => Path.Join(ForkViewerData.Folder, FileName);
	private static string ProgressPath => Path.Combine("Record", "QuestTrackerProgress.json");
	private static string OldProgressPath => Path.Combine("Record", "SystemQuestProgress.json");

	private Dictionary<int, QuestTracker> Trackers { get; set; } = [];

	private DateTime LastQuestListUpdate { get; set; } = new(2000, 1, 1);
	private DateTime LastSave { get; set; } = DateTime.Now;
	private bool Subscribed { get; set; }

	/// <summary>The last reason the data could not be fetched, logged once instead of at every hourly check.</summary>
	private static string? FailureLogged { get; set; }

	public QuestTracker? this[int questId] => Trackers.GetValueOrDefault(questId);

	public IReadOnlyCollection<QuestTracker> All => Trackers.Values;

	// ---- data and progress

	/// <summary>The data fetched and the progress kept (start); the APIs once.</summary>
	public void Load()
	{
		Trackers = ReadData();
		if (!ReadProgress())
		{
			TakeOverOldProgress();
		}

		if (!Subscribed)
		{
			Subscribe();
			Subscribed = true;
		}
	}

	/// <summary>The data again (fetched anew): each quest keeps its tasks' progress.</summary>
	public void Reload()
	{
		Dictionary<int, List<int>> progress = Trackers.Values.ToDictionary(t => t.QuestId, t => t.GetProgress());
		Trackers = ReadData();
		foreach ((int questId, List<int> values) in progress)
		{
			Trackers.GetValueOrDefault(questId)?.SetProgress(values);
		}

		KCDatabase.Instance.Quest.OnQuestUpdated();
	}

	private static Dictionary<int, QuestTracker> ReadData()
	{
		if (!File.Exists(DataPath)) return [];

		try
		{
			return QuestTrackerJson.Parse(File.ReadAllText(DataPath))
				.GroupBy(d => d.QuestId)
				.ToDictionary(g => g.Key, g => new QuestTracker(g.Last(), FleetConditionEvaluator.Default));
		}
		catch (Exception e)
		{
			Logger.Add(3, ForkStrings.QuestTrackersReadFailed(e.Message.TrimEnd('.')));
			return [];
		}
	}

	public void Save()
	{
		try
		{
			ProgressFile file = new()
			{
				LastQuestListUpdate = LastQuestListUpdate,
				Progress = Trackers.Values.ToDictionary(t => t.QuestId.ToString(), t => t.GetProgress()),
			};
			Directory.CreateDirectory("Record");
			ForkViewerData.WriteReplacing(ProgressPath, JsonSerializer.Serialize(file));
		}
		catch (Exception e)
		{
			Logger.Add(3, ForkStrings.QuestTrackerProgressSaveFailed(e.Message.TrimEnd('.')));
		}
	}

	private bool ReadProgress()
	{
		if (!File.Exists(ProgressPath)) return false;

		try
		{
			ProgressFile? file = JsonSerializer.Deserialize<ProgressFile>(File.ReadAllText(ProgressPath));
			if (file is null) return false;

			LastQuestListUpdate = file.LastQuestListUpdate;
			foreach ((string questId, List<int> values) in file.Progress)
			{
				if (int.TryParse(questId, out int id)) Trackers.GetValueOrDefault(id)?.SetProgress(values);
			}

			return true;
		}
		catch (Exception e)
		{
			Logger.Add(3, ForkStrings.QuestTrackerProgressReadFailed(e.Message.TrimEnd('.')));
			return true;
		}
	}

	/// <summary>
	/// The system tracker's progress (MessagePack's JSON: [date as DateTime.ToBinary, [[quest, [progress...]], ...]]),
	/// once: its tasks were EO's data, ours keep them in the same order.
	/// </summary>
	private void TakeOverOldProgress()
	{
		if (!File.Exists(OldProgressPath)) return;

		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(OldProgressPath));
			JsonElement root = document.RootElement;
			if (root.ValueKind is not JsonValueKind.Array || root.GetArrayLength() < 2) return;

			if (root[0].TryGetInt64(out long date)) LastQuestListUpdate = DateTime.FromBinary(date);

			int count = 0;
			foreach (JsonElement record in root[1].EnumerateArray())
			{
				if (record.ValueKind is not JsonValueKind.Array || record.GetArrayLength() < 2) continue;
				if (!record[0].TryGetInt32(out int questId)) continue;
				if (Trackers.GetValueOrDefault(questId) is not { } tracker) continue;

				tracker.SetProgress(record[1].EnumerateArray().Select(p => p.TryGetInt32(out int v) ? v : 0));
				count++;
			}

			Save();
			Logger.Add(2, ForkStrings.QuestTrackerProgressTakenOver(count));
		}
		catch (Exception e)
		{
			Logger.Add(3, ForkStrings.QuestTrackerProgressReadFailed(e.Message.TrimEnd('.')));
		}
	}

	private sealed class ProgressFile
	{
		public DateTime LastQuestListUpdate { get; set; }
		public Dictionary<string, List<int>> Progress { get; set; } = [];
	}

	// ---- fetching

	/// <summary>
	/// The data's version at the address and the data when it changed (or is missing here); called by the update check
	/// (start and every hour), in the background. A file that cannot be read is not kept.
	/// </summary>
	public static async Task CheckAsync(string? repoUrl)
	{
		if (repoUrl is null) return;

		try
		{
			using HttpClient client = new();
			Dictionary<string, int> versions = await ForkViewerData.ReadRemoteVersions(client, repoUrl);
			FailureLogged = null;

			if (!versions.TryGetValue(FileName, out int version)) return;
			if (ForkViewerData.LocalVersion(FileName) == version && File.Exists(DataPath)) return;

			using HttpResponseMessage response = await client.GetAsync(repoUrl + "KCViewer/" + FileName);
			response.EnsureSuccessStatusCode();
			string text = await response.Content.ReadAsStringAsync();
			QuestTrackerJson.Parse(text);

			Directory.CreateDirectory(ForkViewerData.Folder);
			ForkViewerData.WriteReplacing(DataPath, text);
			ForkViewerData.WriteLocalVersion(FileName, version);
			Logger.Add(2, ForkStrings.QuestTrackersFetched(version));

			if (Application.Current is { } app)
			{
				await app.Dispatcher.InvokeAsync(KCDatabase.Instance.QuestTrackers.Reload);
			}
		}
		catch (Exception e)
		{
			string message = ForkStrings.QuestTrackersFetchFailed(e.Message.TrimEnd('.'));
			if (FailureLogged != message)
			{
				FailureLogged = message;
				Logger.Add(3, message);
			}
		}
	}

	// ---- the game's APIs (on the UI thread)

	private void Subscribe()
	{
		APIObserver ao = APIObserver.Instance;

		ao.ApiPort_Port.ResponseReceived += (_, _) => TimerSave();
		ao.ApiGetMember_QuestList.ResponseReceived += (_, _) => QuestListUpdated();
		ao.ApiReqMap_Start.ResponseReceived += (_, _) => NodeReached();
		ao.ApiReqMap_Next.ResponseReceived += (_, _) => NodeReached();
		ao.ApiReqSortie_BattleResult.ResponseReceived += (_, _) => BattleFinished();
		ao.ApiReqCombinedBattle_BattleResult.ResponseReceived += (_, _) => BattleFinished();
		ao.ApiReqPractice_BattleResult.ResponseReceived += (_, data) => ExerciseFinished((string)data.api_win_rank);
		ao.ApiReqMission_Result.ResponseReceived += (_, data) => ExpeditionFinished(data);
	}

	private void TimerSave()
	{
		if (!DateTimeHelper.IsCrossedHour(LastSave)) return;

		LastSave = DateTime.Now;
		Save();
		Logger.Add(1, QuestTracking.AutoSavedProgress);
	}

	/// <summary>A tracker counts only while its quest is taken.</summary>
	private IEnumerable<QuestTracker> Taken => Trackers.Values.Where(t => KCDatabase.Instance.Quest[t.QuestId]?.State == 2);

	private static (IReadOnlyList<IShipData> Ships, int FleetId) Ships(IFleetData fleet) =>
		((fleet.MembersWithoutEscaped ?? fleet.MembersInstance).OfType<IShipData>().ToList(), fleet.FleetID);

	private void Changed(bool changed)
	{
		if (changed) KCDatabase.Instance.Quest.OnQuestUpdated();
	}

	/// <summary>A quest that left the list, or whose period ended, starts over (the viewer's rule before).</summary>
	private void QuestListUpdated()
	{
		QuestManager quests = KCDatabase.Instance.Quest;
		if (!quests.IsLoadCompleted) return;

		foreach (QuestTracker tracker in Trackers.Values)
		{
			QuestData? quest = quests.Quests.ContainsKey(tracker.QuestId) ? quests[tracker.QuestId] : null;
			if (quest is null || ShouldReset(quest.GetProgressResetType()))
			{
				tracker.Reset();
			}
		}

		LastQuestListUpdate = DateTime.Now;
	}

	private bool ShouldReset(QuestResetType type) => type switch
	{
		QuestResetType.Daily => DateTimeHelper.IsCrossedDailyQuestReset(LastQuestListUpdate),
		QuestResetType.Weekly => DateTimeHelper.IsCrossedWeeklyQuestReset(LastQuestListUpdate),
		QuestResetType.Monthly => DateTimeHelper.IsCrossedMonthlyQuestReset(LastQuestListUpdate),
		QuestResetType.Quarterly => DateTimeHelper.IsCrossedQuarterlyQuestReset(LastQuestListUpdate),
		QuestResetType.January => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 1),
		QuestResetType.February => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 2),
		QuestResetType.March => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 3),
		QuestResetType.April => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 4),
		QuestResetType.May => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 5),
		QuestResetType.June => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 6),
		QuestResetType.July => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 7),
		QuestResetType.August => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 8),
		QuestResetType.September => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 9),
		QuestResetType.October => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 10),
		QuestResetType.November => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 11),
		QuestResetType.December => DateTimeHelper.IsCrossedYearlyQuestReset(LastQuestListUpdate, 12),
		_ => false,
	};

	private void NodeReached()
	{
		CompassData compass = KCDatabase.Instance.Battle.Compass;
		if (compass is null) return;
		if (KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.IsInSortie) is not { } fleet) return;

		(IReadOnlyList<IShipData> ships, int fleetId) = Ships(fleet);
		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.NodeReached(ships, fleetId, compass.MapAreaID, compass.MapInfoID, compass.CellId);
		}

		Changed(changed);
	}

	private void BattleFinished()
	{
		BattleManager bm = KCDatabase.Instance.Battle;
		if ((bm.SecondBattle ?? bm.FirstBattle)?.ResultHPs is null) return;
		if (KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.IsInSortie) is not { } fleet) return;

		(IReadOnlyList<IShipData> ships, int fleetId) = Ships(fleet);
		BattleRank rank = Rank(bm.Result.Rank);
		CompassData compass = bm.Compass;
		bool boss = compass.EventID == 5;
		bool changed = false;

		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.BattleFinished(ships, fleetId, rank, compass.MapAreaID, compass.MapInfoID, compass.CellId);
			if (!boss) continue;

			changed |= tracker.BossBattleFinished(ships, fleetId, rank, compass.MapAreaID, compass.MapInfoID);
			if (bm.Result.IsFirstClear)
			{
				changed |= tracker.MapClearedFirstTime(ships, fleetId, compass.MapAreaID, compass.MapInfoID);
			}
		}

		Changed(changed);
	}

	private void ExerciseFinished(string winRank)
	{
		if (KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.IsInPractice) is not { } fleet) return;

		(IReadOnlyList<IShipData> ships, int fleetId) = Ships(fleet);
		BattleRank rank = Rank(winRank);
		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.ExerciseFinished(ships, fleetId, rank);
		}

		Changed(changed);
	}

	private void ExpeditionFinished(dynamic data)
	{
		// 遠征失敗
		if ((int)data.api_clear_result == 0) return;

		int flagship = (int)data.api_ship_id[1];
		if (KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.Members.Contains(flagship)) is not { } fleet) return;

		(IReadOnlyList<IShipData> ships, int fleetId) = Ships(fleet);
		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.ExpeditionSucceeded(ships, fleetId, fleet.ExpeditionDestination);
		}

		Changed(changed);
	}

	/// <summary>api_req_kousyou/destroyitem2, before the pieces are removed.</summary>
	public void EquipmentDiscarded(Dictionary<string, string> data)
	{
		List<IEquipmentData> pieces = data["api_slotitem_ids"]
			.Split(',')
			.Select(s => KCDatabase.Instance.Equipments[int.Parse(s)])
			.OfType<IEquipmentData>()
			.ToList();

		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.EquipmentScrapped(pieces);
		}

		Changed(changed);
	}

	private static BattleRank Rank(string rank) => rank switch
	{
		"E" => BattleRank.E,
		"D" => BattleRank.D,
		"C" => BattleRank.C,
		"B" => BattleRank.B,
		"A" => BattleRank.A,
		"S" => BattleRank.S,
		"SS" => BattleRank.SS,
		_ => BattleRank.Any,
	};
}
