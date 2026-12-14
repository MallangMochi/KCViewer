using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Xml.Linq;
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
/// tracker that read EO's data and of the viewer's hard-coded quest progress. The data is ours at the translations'
/// address (Data/KCViewer/QuestTrackers.json), fetched into the data folder's KCViewer/ when its version changes; the
/// user's own trackers in our format (Record/QuestTrackers.json) take the place of ours for their quests. Counting,
/// the resets by the quest list and the hourly save are those of the trackers before, and a tracker of one task follows
/// the game's 50% / 80% as the hard-coded progress did. The progress is kept by quest and task in
/// Record/QuestTrackerProgress.json, first taken over from the system tracker's Record/SystemQuestProgress.json and the
/// hard-coded progress's Settings/QuestProgress.xml (same tasks in the same order).
/// </summary>
public sealed class QuestTrackerManager
{
	public const string FileName = "QuestTrackers.json";

	private static string DataPath => Path.Join(ForkViewerData.Folder, FileName);
	private static string UserTrackerPath => Path.Combine("Record", FileName);
	private static string ProgressPath => Path.Combine("Record", "QuestTrackerProgress.json");
	private static string OldProgressPath => Path.Combine("Record", "SystemQuestProgress.json");
	private static string OldHardCodedProgressPath => Path.Combine("Settings", "QuestProgress.xml");

	private Dictionary<int, QuestTracker> Trackers { get; set; } = [];

	/// <summary>When the quest list came last: the period resets of the trackers and of the quest data (QuestManager).</summary>
	public DateTime LastQuestListUpdate { get; private set; } = new(2000, 1, 1);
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

	/// <summary>Ours, with the user's own trackers in their place.</summary>
	private static Dictionary<int, QuestTracker> ReadData()
	{
		Dictionary<int, QuestTracker> trackers = Read(DataPath, ForkStrings.QuestTrackersReadFailed);
		foreach ((int questId, QuestTracker tracker) in Read(UserTrackerPath, ForkStrings.QuestTrackerUserReadFailed))
		{
			trackers[questId] = tracker;
		}

		return trackers;
	}

	/// <summary>
	/// A file of trackers in our format; nothing when it is missing or cannot be read (the user's file of the tracker
	/// manager before, in EO's format, is left as it is).
	/// </summary>
	private static Dictionary<int, QuestTracker> Read(string path, Func<string, string> failed)
	{
		if (!File.Exists(path)) return [];

		try
		{
			return QuestTrackerJson.Parse(File.ReadAllText(path))
				.GroupBy(d => d.QuestId)
				.ToDictionary(g => g.Key, g => new QuestTracker(g.Last(), FleetConditionEvaluator.Default));
		}
		catch (Exception e)
		{
			Logger.Add(3, failed(e.Message.TrimEnd('.')));
			return [];
		}
	}

	/// <summary>Every tracker to 0 (the quest panel's 임무 데이터 초기화).</summary>
	public void ResetAll()
	{
		foreach (QuestTracker tracker in Trackers.Values)
		{
			tracker.Reset();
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

	/// <summary>The progress of the trackers before, once, when ours is not kept yet.</summary>
	private void TakeOverOldProgress()
	{
		HashSet<int> taken = [];
		DateTime? systemDate = TakeOverSystemProgress(taken);
		DateTime? hardCodedDate = TakeOverHardCodedProgress(taken);

		if (systemDate is null && hardCodedDate is null) return;

		// both were saved at the viewer's exit; the later is when the quest list came last
		LastQuestListUpdate = new[] { systemDate, hardCodedDate }.OfType<DateTime>().Max();
		Save();
		Logger.Add(2, ForkStrings.QuestTrackerProgressTakenOver(taken.Count));
	}

	/// <summary>
	/// The system tracker's progress (MessagePack's JSON: [date as DateTime.ToBinary, [[quest, [progress...]], ...]]):
	/// its tasks were EO's data, ours keep them in the same order. The date of the file, or null without one.
	/// </summary>
	private DateTime? TakeOverSystemProgress(HashSet<int> taken)
	{
		if (!File.Exists(OldProgressPath)) return null;

		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(OldProgressPath));
			JsonElement root = document.RootElement;
			if (root.ValueKind is not JsonValueKind.Array || root.GetArrayLength() < 2) return null;

			DateTime date = root[0].TryGetInt64(out long binary) ? DateTime.FromBinary(binary) : new(2000, 1, 1);

			foreach (JsonElement record in root[1].EnumerateArray())
			{
				if (record.ValueKind is not JsonValueKind.Array || record.GetArrayLength() < 2) continue;
				if (!record[0].TryGetInt32(out int questId)) continue;
				if (Trackers.GetValueOrDefault(questId) is not { } tracker) continue;

				tracker.SetProgress(record[1].EnumerateArray().Select(p => p.TryGetInt32(out int v) ? v : 0));
				taken.Add(questId);
			}

			return date;
		}
		catch (Exception e)
		{
			Logger.Add(3, ForkStrings.QuestTrackerProgressReadFailed(e.Message.TrimEnd('.')));
			return null;
		}
	}

	/// <summary>
	/// The hard-coded progress (DataContract XML of QuestProgressManager): a quest's Progress for its one task, the
	/// Progress of each in ProgressList for a quest of more (multi battle, expedition, scrap), あ号作戦's four counts
	/// packed in bytes (sorties, S wins, boss battles, boss wins), each for our tasks in the same order. A quest the
	/// system tracker's progress gave, or whose tasks are not as many, is left. The date of the file, or null.
	/// </summary>
	private DateTime? TakeOverHardCodedProgress(HashSet<int> taken)
	{
		if (!File.Exists(OldHardCodedProgressPath)) return null;

		try
		{
			(DateTime date, List<(int QuestId, List<int> Values)> quests) = ParseHardCodedProgress(File.ReadAllText(OldHardCodedProgressPath));

			foreach ((int questId, List<int> values) in quests)
			{
				if (taken.Contains(questId) || Trackers.GetValueOrDefault(questId) is not { } tracker) continue;
				if (values.Count != tracker.Tasks.Count) continue;

				tracker.SetProgress(values);
				taken.Add(questId);
			}

			return date;
		}
		catch (Exception e)
		{
			Logger.Add(3, ForkStrings.QuestTrackerProgressReadFailed(e.Message.TrimEnd('.')));
			return null;
		}
	}

	/// <summary>Settings/QuestProgress.xml: when it was saved, and each quest's progress by task (see above).</summary>
	public static (DateTime Date, List<(int QuestId, List<int> Values)> Quests) ParseHardCodedProgress(string xml)
	{
		XElement root = XElement.Parse(xml);
		static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(c => c.Name.LocalName == name);
		static int Int(XElement? e) => int.TryParse(e?.Value, out int v) ? v : 0;

		DateTime date = DateTime.TryParse(Child(root, "LastUpdateTime")?.Value, out DateTime d) ? d : new(2000, 1, 1);
		List<(int, List<int>)> quests = [];

		foreach (XElement progress in Child(root, "SerializedProgresses")?.Elements() ?? [])
		{
			XAttribute? type = progress.Attributes().FirstOrDefault(a => a.Name.LocalName == "type");
			int packed = Int(Child(progress, "Progress"));
			List<int> values = type?.Value switch
			{
				"ProgressAGo" => [packed & 0xFF, (packed >> 8) & 0xFF, (packed >> 16) & 0xFF, (packed >> 24) & 0xFF],
				_ when Child(progress, "ProgressList") is { } list => list.Elements().Select(p => Int(Child(p, "Progress"))).ToList(),
				_ => [packed],
			};

			quests.Add((Int(Child(progress, "QuestID")), values));
		}

		return (date, quests);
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
		ao.ApiReqMap_Start.ResponseReceived += (_, _) => NodeReached(start: true);
		ao.ApiReqMap_Next.ResponseReceived += (_, _) => NodeReached(start: false);
		ao.ApiReqSortie_BattleResult.ResponseReceived += (_, _) => BattleFinished();
		ao.ApiReqCombinedBattle_BattleResult.ResponseReceived += (_, _) => BattleFinished();
		ao.ApiReqPractice_BattleResult.ResponseReceived += (_, data) => ExerciseFinished((string)data.api_win_rank);
		ao.ApiReqMission_Result.ResponseReceived += (_, data) => ExpeditionFinished(data);

		// in port (the hard-coded progress's events)
		ao.ApiReqNyukyo_Start.RequestReceived += (_, _) => Done(EventTask.Docking);
		ao.ApiReqHokyu_Charge.ResponseReceived += (_, _) => Done(EventTask.Supply);
		ao.ApiReqKousyou_CreateItem.ResponseReceived += (_, _) => Done(EventTask.Development, KCDatabase.Instance.Development.DevelopmentTrials);
		ao.ApiReqKousyou_CreateShip.RequestReceived += (_, _) => Done(EventTask.Construction);
		ao.ApiReqKousyou_DestroyShip.RequestReceived += (_, data) => Done(EventTask.Dismantle, ((string)data["api_ship_id"]).Split(',').Length);
		ao.ApiReqKousyou_RemodelSlot.ResponseReceived += (_, _) => Done(EventTask.Improvement);
		ao.ApiReqKaisou_PowerUp.ResponseReceived += (_, data) =>
		{
			// 近代化改修失敗
			if ((int)data.api_powerup_flag != 0) Done(EventTask.Modernization);
		};
	}

	private void Done(int eventType, int amount = 1)
	{
		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.Done(eventType, amount);
		}

		Changed(changed);
	}

	/// <summary>At a port answer, as the quest panel's setting 진척 자동 저장 says (none, hourly, daily), as the hard-coded progress did.</summary>
	private void TimerSave()
	{
		bool due = Configuration.Config.FormQuest.ProgressAutoSaving switch
		{
			1 => DateTimeHelper.IsCrossedHour(LastSave),
			2 => DateTimeHelper.IsCrossedDay(LastSave, 0, 0, 0),
			_ => false,
		};
		if (!due) return;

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

	/// <summary>
	/// At each quest list, whole or a tab of it, as the hard-coded progress did: a quest whose period ended starts over
	/// and a quest not done yet follows the game's 50% / 80% (<see cref="QuestTracker.ApplyGameProgress"/>); a quest
	/// that left the list starts over when the list is whole. The quest panel is told each time (the quest data itself
	/// does not tell it of the list).
	/// </summary>
	private void QuestListUpdated()
	{
		QuestManager quests = KCDatabase.Instance.Quest;

		// a tab of the list (in progress, daily, ...) is a part: a quest missing from it has not left
		bool whole = quests.IsLoadCompleted;

		foreach (QuestTracker tracker in Trackers.Values)
		{
			QuestData? quest = quests.Quests.ContainsKey(tracker.QuestId) ? quests[tracker.QuestId] : null;
			if (quest is null ? whole : ShouldReset(quest.GetProgressResetType()))
			{
				tracker.Reset();
			}

			if (quest is { State: not 3 })
			{
				tracker.ApplyGameProgress(quest.Progress);
			}
		}

		LastQuestListUpdate = DateTime.Now;
		quests.OnQuestUpdated();
	}

	/// <summary>
	/// +1 or -1 on a tracker's one task from the quest panel; the game's 50% / 80% before a step up and after a step
	/// down, as the hard-coded progress did (a step down does not go under the game's mark).
	/// </summary>
	public void Step(QuestTracker tracker, int step)
	{
		if (tracker.SingleTask is not { } task) return;

		QuestManager quests = KCDatabase.Instance.Quest;
		QuestData? quest = quests.Quests.ContainsKey(tracker.QuestId) ? quests[tracker.QuestId] : null;

		if (step > 0 && quest is not null) tracker.ApplyGameProgress(quest.Progress);
		task.Progress += step;
		if (step < 0 && quest is not null) tracker.ApplyGameProgress(quest.Progress);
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

	/// <summary>
	/// A node reached: a sortie counted at its start; a convoy escort success (event 8) as a battle of any result, at
	/// the boss when it is the end of the route (the hard-coded progress's rule).
	/// </summary>
	private void NodeReached(bool start)
	{
		CompassData compass = KCDatabase.Instance.Battle.Compass;
		if (compass is null) return;
		if (KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.IsInSortie) is not { } fleet) return;

		(IReadOnlyList<IShipData> ships, int fleetId) = Ships(fleet);
		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			if (start) changed |= tracker.SortieStarted(ships, fleetId);
			changed |= tracker.NodeReached(ships, fleetId, compass.MapAreaID, compass.MapInfoID, compass.CellId);
			if (!start && compass.EventID == 8)
			{
				changed |= tracker.BattleFinished(ships, fleetId, BattleRank.Any, compass.MapAreaID, compass.MapInfoID, compass.CellId,
					boss: compass.IsEndPoint, convoy: true);
			}
		}

		Changed(changed);
	}

	private void BattleFinished()
	{
		BattleManager bm = KCDatabase.Instance.Battle;
		BattleData? battle = bm.SecondBattle ?? bm.FirstBattle;
		if (battle?.ResultHPs is not { } hps) return;
		if (KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.IsInSortie) is not { } fleet) return;

		(IReadOnlyList<IShipData> ships, int fleetId) = Ships(fleet);
		BattleRank rank = Rank(bm.Result.Rank);
		CompassData compass = bm.Compass;
		bool boss = compass.EventID == 5;
		bool changed = false;

		// the enemy ships sunk, by type (the hard-coded ProgressSlaughter's count)
		List<ShipTypes> sunk = [];
		for (int i = 0; i < 6; i++)
		{
			if (hps[BattleIndex.Get(BattleSides.EnemyMain, i)] <= 0 && battle.Initial.EnemyMembersInstance[i] is { } main)
			{
				sunk.Add(main.ShipType);
			}

			if (bm.IsEnemyCombined && hps[BattleIndex.Get(BattleSides.EnemyEscort, i)] <= 0
				&& battle.Initial.EnemyMembersEscortInstance?[i] is { } escort)
			{
				sunk.Add(escort.ShipType);
			}
		}

		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.BattleFinished(ships, fleetId, rank, compass.MapAreaID, compass.MapInfoID, compass.CellId, boss);
			if (sunk.Count > 0) changed |= tracker.ShipsSunk(ships, fleetId, sunk);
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

		// a scrap quest's fleet condition is on the first fleet (its flagship)
		IReadOnlyList<IShipData>? firstFleet = KCDatabase.Instance.Fleet.Fleets.Values.FirstOrDefault(f => f.FleetID == 1) is { } fleet
			? Ships(fleet).Ships
			: null;

		bool changed = false;
		foreach (QuestTracker tracker in Taken)
		{
			changed |= tracker.EquipmentScrapped(pieces, firstFleet);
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
