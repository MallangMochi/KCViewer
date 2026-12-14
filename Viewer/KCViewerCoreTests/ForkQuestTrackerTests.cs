using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KCViewer.Core.Types;
using KCViewer.Core.Types.Mocks;
using KCViewer.Fork.QuestTrackers;
using Rank = KCViewer.Window.Dialog.QuestTrackerManager.Enums.BattleRank;
using Xunit;

namespace KCViewerCoreTests;

/// <summary>Fork: our quest trackers (Fork/QuestTrackers): the data, the fleet conditions, the counting.</summary>
[Collection(DatabaseCollection.Name)]
public class ForkQuestTrackerTests(DatabaseFixture db)
{
	private DatabaseFixture Db { get; } = db;

	private FleetConditionEvaluator Evaluator => new(id => Db.MasterShips.GetValueOrDefault(id));

	private IShipData Ship(ShipId id) => new ShipDataMock(Db.MasterShips[id]);

	private static TrackerConditionSet Set(string conditionJson) =>
		QuestTrackerJson.Parse("""[{"QuestId":1,"Tasks":[],"Conditions":{"Definitions":[],"Condition":""" + conditionJson + "}}]")[0].Conditions;

	[Fact]
	public void ReadsEveryConditionAndTaskType()
	{
		List<TrackerDefinition> trackers = QuestTrackerJson.Parse("""
			[{"QuestId":1,
			  "Tasks":[{"type":1,"Map":{"AreaId":2,"InfoId":1},"Rank":6,"Count":1},{"type":2,"ExpeditionId":5,"Count":2},
			    {"type":3,"Map":{"AreaId":7,"InfoId":5},"Rank":6,"Count":1,"NodeIds":[24,25],"Name":"-3"},
			    {"type":4,"Map":{"AreaId":1,"InfoId":6},"Count":2,"NodeIds":[14,17],"Name":"N"},{"type":5,"Map":{"AreaId":1,"InfoId":1},"Count":1},
			    {"type":6,"Rank":5,"Count":3},{"type":7,"Id":2,"Count":4},{"type":8,"Category":1,"Count":4},{"type":9,"CardType":1,"Count":1},
			    {"type":10,"IconType":1,"Count":1},{"type":999,"Count":3}],
			  "Conditions":{"Definitions":[{"Name":"dd","Condition":{"type":4,"ShipType":2}}],
			    "Condition":{"type":0,"Operator":0,"Conditions":[{"type":1,"Condition":{"type":2,"Reference":"dd"}},{"type":3,"Id":131,"Remodel":1},
			      {"type":5,"ShipClass":12},{"type":6,"Positions":[1],"Condition":{"type":8,"Level":50}},
			      {"type":7,"Count":2,"Operator":5,"Condition":{"type":9,"Nationality":1}},{"type":100,"Slot":1,"EquipmentId":37},
			      {"type":101,"Fleet":1},{"type":999}]}}}]
			""");

		TrackerDefinition t = Assert.Single(trackers);
		Assert.Collection(t.Tasks,
			x => Assert.IsType<BossKillTask>(x), x => Assert.IsType<ExpeditionTask>(x), x => Assert.IsType<BattleNodeTask>(x),
			x => Assert.IsType<NodeReachTask>(x), x => Assert.IsType<MapFirstClearTask>(x), x => Assert.IsType<ExerciseTask>(x),
			x => Assert.IsType<EquipmentScrapTask>(x), x => Assert.IsType<EquipmentCategoryScrapTask>(x),
			x => Assert.IsType<EquipmentCardTypeScrapTask>(x), x => Assert.IsType<EquipmentIconTypeScrapTask>(x),
			x => Assert.Equal(3, Assert.IsType<UnknownTask>(x).Count));

		GroupCondition group = Assert.IsType<GroupCondition>(t.Conditions.Condition);
		Assert.Collection(group.Conditions,
			x => Assert.IsType<ReferenceCondition>(Assert.IsType<NotCondition>(x).Condition), x => Assert.IsType<ShipIdCondition>(x),
			x => Assert.IsType<ShipClassCondition>(x), x => Assert.IsType<ShipLevelCondition>(Assert.IsType<ShipPositionCondition>(x).Condition),
			x => Assert.IsType<ShipNationalityCondition>(Assert.IsType<ShipCountCondition>(x).Condition), x => Assert.IsType<SlotEquipmentCondition>(x),
			x => Assert.IsType<SortieFleetCondition>(x), x => Assert.Equal(999, Assert.IsType<UnknownCondition>(x).Type));
	}

	/// <summary>Our data file (Data/KCViewer/QuestTrackers.json) reads whole, with nothing this viewer does not know.</summary>
	[Fact]
	public void OurDataReads()
	{
		DirectoryInfo? dir = new(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Join(dir.FullName, "Data", "KCViewer", "QuestTrackers.json"))) dir = dir.Parent;
		Assert.NotNull(dir);

		List<TrackerDefinition> trackers = QuestTrackerJson.Parse(File.ReadAllText(Path.Join(dir.FullName, "Data", "KCViewer", "QuestTrackers.json")));

		// EO's 171 and the hard-coded 149 (phase 2)
		Assert.True(trackers.Count >= 320);
		Assert.Contains(trackers, t => t.QuestId == 214 && t.Tasks.Count == 4);
		Assert.Contains(trackers, t => t.QuestId == 608 && t.SharedCounterShift == 1);
		Assert.Equal(trackers.Count, trackers.Select(t => t.QuestId).Distinct().Count());
		Assert.DoesNotContain(trackers.SelectMany(t => t.Tasks), x => x is null or UnknownTask);

		static IEnumerable<FleetCondition?> All(FleetCondition? c) => c switch
		{
			GroupCondition g => g.Conditions.SelectMany(All).Prepend(c),
			NotCondition n => All(n.Condition).Prepend(c),
			ShipPositionCondition p => All(p.Condition).Prepend(c),
			ShipCountCondition n => All(n.Condition).Prepend(c),
			_ => [c],
		};

		Assert.DoesNotContain(trackers.SelectMany(t => All(t.Conditions.Condition).Concat(t.Conditions.Definitions.SelectMany(d => All(d.Condition)))),
			x => x is UnknownCondition);
	}

	/// <summary>299 as we fixed it: a light cruiser flagship and two destroyers or escorts.</summary>
	[Fact]
	public void FlagshipAndCountOfTypes()
	{
		TrackerConditionSet set = Set("""{"type":0,"Operator":0,"Conditions":[{"type":6,"Positions":[1],"Condition":{"type":4,"ShipType":3}},{"type":7,"Count":2,"Operator":0,"Condition":{"type":0,"Operator":1,"Conditions":[{"type":4,"ShipType":2},{"type":4,"ShipType":1}]}}]}""");

		Assert.True(Evaluator.Evaluate(set, [Ship(ShipId.Sendai), Ship(ShipId.Fubuki), Ship(ShipId.Matsuwa)], 1));
		Assert.False(Evaluator.Evaluate(set, [Ship(ShipId.Sendai), Ship(ShipId.Fubuki)], 1));
		Assert.False(Evaluator.Evaluate(set, [Ship(ShipId.Fubuki), Ship(ShipId.Sendai), Ship(ShipId.Matsuwa)], 1));
	}

	[Fact]
	public void Remodels()
	{
		IShipData juu = Ship(ShipId.YamatoKaiNiJuu);

		Assert.True(Evaluator.Evaluate(Set("""{"type":3,"Id":911,"Remodel":1}"""), [juu], 1));
		Assert.False(Evaluator.Evaluate(Set("""{"type":3,"Id":911,"Remodel":2}"""), [juu], 1));
		Assert.True(Evaluator.Evaluate(Set("""{"type":3,"Id":131,"Remodel":0}"""), [juu], 1));
		Assert.False(Evaluator.Evaluate(Set("""{"type":3,"Id":911,"Remodel":1}"""), [Ship(ShipId.YamatoKai)], 1));
	}

	/// <summary>355: the first two ships, each one of the two.</summary>
	[Fact]
	public void Positions()
	{
		TrackerConditionSet set = Set("""{"type":6,"Positions":[1,2],"Condition":{"type":0,"Operator":1,"Conditions":[{"type":3,"Id":568,"Remodel":1},{"type":3,"Id":670,"Remodel":1}]}}""");

		Assert.True(Evaluator.Evaluate(set, [Ship(ShipId.OyashioKaiNi), Ship(ShipId.KuroshioKaiNi), Ship(ShipId.Fubuki)], 1));
		Assert.False(Evaluator.Evaluate(set, [Ship(ShipId.OyashioKaiNi), Ship(ShipId.Fubuki), Ship(ShipId.KuroshioKaiNi)], 1));
		Assert.False(Evaluator.Evaluate(set, [Ship(ShipId.OyashioKaiNi)], 1));
	}

	/// <summary>None but escorts (1012's allowed types), and the fleet's size.</summary>
	[Fact]
	public void NoneButAndFleetSize()
	{
		TrackerConditionSet escortsOnly = Set("""{"type":7,"Count":0,"Operator":2,"Condition":{"type":1,"Condition":{"type":4,"ShipType":1}}}""");
		Assert.True(Evaluator.Evaluate(escortsOnly, [Ship(ShipId.Matsuwa)], 1));
		Assert.False(Evaluator.Evaluate(escortsOnly, [Ship(ShipId.Matsuwa), Ship(ShipId.Fubuki)], 1));

		TrackerConditionSet fiveAtMost = Set("""{"type":7,"Count":5,"Operator":5}""");
		Assert.True(Evaluator.Evaluate(fiveAtMost, [Ship(ShipId.Fubuki), Ship(ShipId.Kasumi)], 1));
		Assert.False(Evaluator.Evaluate(fiveAtMost, Enumerable.Repeat(ShipId.Fubuki, 6).Select(Ship).ToList(), 1));
	}

	[Fact]
	public void SlotEquipmentAndSortieFleet()
	{
		ShipDataMock cruiser = new(Db.MasterShips[ShipId.Sendai])
		{
			SlotInstance = [new EquipmentDataMock(Db.MasterEquipment[EquipmentId.MainGunSmall_12_7cmTwinGun]), null],
		};

		Assert.True(Evaluator.Evaluate(Set("""{"type":6,"Positions":[1],"Condition":{"type":100,"Slot":1,"EquipmentId":2}}"""), [cruiser], 1));
		Assert.False(Evaluator.Evaluate(Set("""{"type":6,"Positions":[1],"Condition":{"type":100,"Slot":2,"EquipmentId":2}}"""), [cruiser], 1));

		Assert.True(Evaluator.Evaluate(Set("""{"type":101,"Fleet":1}"""), [cruiser], 1));
		Assert.False(Evaluator.Evaluate(Set("""{"type":101,"Fleet":1}"""), [cruiser], 2));
	}

	[Fact]
	public void ReferencesAndUnknownConditions()
	{
		TrackerConditionSet set = QuestTrackerJson.Parse("""
			[{"QuestId":1,"Tasks":[],"Conditions":{"Definitions":[{"Name":"cl","Condition":{"type":4,"ShipType":3}}],
			  "Condition":{"type":0,"Operator":0,"Conditions":[{"type":2,"Reference":"cl"},{"type":999}]}}}]
			""")[0].Conditions;

		Assert.True(Evaluator.Evaluate(set, [Ship(ShipId.Sendai)], 1));
		Assert.False(Evaluator.Evaluate(set, [Ship(ShipId.Fubuki)], 1));
	}

	private QuestTracker Tracker(string tasks, string condition = "null") =>
		new(QuestTrackerJson.Parse("""[{"QuestId":1,"Tasks":""" + tasks + ""","Conditions":{"Definitions":[],"Condition":""" + condition + "}}]")[0], Evaluator);

	[Fact]
	public void BossBattlesCountByMapRankAndFleet()
	{
		QuestTracker tracker = Tracker("""[{"type":1,"Map":{"AreaId":2,"InfoId":1},"Rank":6,"Count":2}]""", """{"type":4,"ShipType":3}""");
		IReadOnlyList<IShipData> fleet = [Ship(ShipId.Sendai)];

		Assert.False(tracker.BossBattleFinished(fleet, 1, Rank.A, 2, 1));
		Assert.False(tracker.BossBattleFinished(fleet, 1, Rank.S, 2, 2));
		Assert.False(tracker.BossBattleFinished([Ship(ShipId.Fubuki)], 1, Rank.S, 2, 1));
		Assert.True(tracker.BossBattleFinished(fleet, 1, Rank.S, 2, 1));
		Assert.True(tracker.BossBattleFinished(fleet, 1, Rank.SS, 2, 1));
		Assert.False(tracker.BossBattleFinished(fleet, 1, Rank.S, 2, 1));

		Assert.Equal([2], tracker.GetProgress());
		Assert.True(tracker.IsDone);
		Assert.NotNull(tracker.SingleTask);
	}

	/// <summary>A task's own condition (872's 7-2 battle) on top of the tracker's.</summary>
	[Fact]
	public void TaskConditions()
	{
		QuestTracker tracker = Tracker("""
			[{"type":1,"Map":{"AreaId":5,"InfoId":5},"Rank":6,"Count":1},
			 {"type":1,"Map":{"AreaId":7,"InfoId":2},"Rank":6,"Count":1,"Condition":{"type":101,"Fleet":1}}]
			""");

		Assert.True(tracker.BossBattleFinished([Ship(ShipId.Fubuki)], 2, Rank.S, 5, 5));
		Assert.False(tracker.BossBattleFinished([Ship(ShipId.Fubuki)], 2, Rank.S, 7, 2));
		Assert.True(tracker.BossBattleFinished([Ship(ShipId.Fubuki)], 1, Rank.S, 7, 2));
		Assert.Null(tracker.SingleTask);
	}

	[Fact]
	public void ScrapsAndExercises()
	{
		QuestTracker tracker = Tracker("""[{"type":7,"Id":2,"Count":3},{"type":6,"Rank":5,"Count":1}]""");
		EquipmentDataMock gun = new(Db.MasterEquipment[EquipmentId.MainGunSmall_12_7cmTwinGun]);
		EquipmentDataMock other = new(Db.MasterEquipment[EquipmentId.MainGunSmall_12cmSingleGun]);

		Assert.True(tracker.EquipmentScrapped([gun, gun, other]));
		Assert.False(tracker.ExerciseFinished([Ship(ShipId.Fubuki)], 1, Rank.B));
		Assert.True(tracker.ExerciseFinished([Ship(ShipId.Fubuki)], 1, Rank.A));
		Assert.Equal([2, 1], tracker.GetProgress());

		Assert.True(tracker.EquipmentScrapped([gun, gun]));
		Assert.Equal([3, 1], tracker.GetProgress());
		Assert.True(tracker.IsDone);
	}

	// ---- ours from 100 (the hard-coded progress moved into the data, phase 2)

	[Fact]
	public void ReadsOurTaskTypes()
	{
		TrackerDefinition t = QuestTrackerJson.Parse("""
			[{"QuestId":1,"SharedCounterShift":1,
			  "Tasks":[{"type":100,"Maps":[{"AreaId":7,"InfoId":2}],"BossOnly":true,"Rank":6,"Count":1,"Gauge":2},
			    {"type":101,"ExpeditionIds":[37,38],"Count":4},{"type":102,"ShipTypes":[7,11],"Count":3},
			    {"type":103,"Count":36},{"type":104,"Count":24},{"type":105,"Count":3},{"type":106,"Count":3},{"type":107,"Count":3},
			    {"type":108,"Count":15},{"type":109,"Count":2},{"type":110,"Count":2},{"type":111,"Count":1},
			    {"type":112,"Count":24,"CountsAmount":false},{"type":113,"Kind":"Id","Values":[242],"Count":1,"CountsAmount":true}],
			  "Conditions":{"Definitions":[],"Condition":null}}]
			""")[0];

		Assert.Equal(1, t.SharedCounterShift);
		BattleTask battle = Assert.IsType<BattleTask>(t.Tasks[0]);
		Assert.Equal((true, Rank.S, 2, 7), (battle.BossOnly, battle.Rank, battle.Gauge!.Value, battle.Maps[0].AreaId));
		Assert.Equal([37, 38], Assert.IsType<ExpeditionsTask>(t.Tasks[1]).ExpeditionIds);
		Assert.Equal([ShipTypes.LightAircraftCarrier, ShipTypes.AircraftCarrier], Assert.IsType<SinkTask>(t.Tasks[2]).ShipTypes);
		Assert.Equal(Enumerable.Range(103, 9), t.Tasks.Skip(3).Take(9).Select(x => Assert.IsType<EventTask>(x).Type));
		Assert.False(Assert.IsType<DiscardTask>(t.Tasks[12]).CountsAmount);
		DiscardKindTask kind = Assert.IsType<DiscardKindTask>(t.Tasks[13]);
		Assert.Equal(("Id", 242), (kind.Kind, kind.Values[0]));
	}

	/// <summary>
	/// A battle of the hard-coded kind: any map without maps, the rank, a boss only, 7-2's gauge by its boss node; a
	/// convoy escort success as a result of Any; a boss battle counted for あ号作戦 (not at a convoy success).
	/// </summary>
	[Fact]
	public void HardCodedBattles()
	{
		QuestTracker tracker = Tracker("""
			[{"type":100,"Maps":[],"BossOnly":false,"Rank":6,"Count":9},
			 {"type":100,"Maps":[{"AreaId":7,"InfoId":2}],"BossOnly":true,"Rank":6,"Count":9,"Gauge":2},
			 {"type":100,"Maps":[{"AreaId":1,"InfoId":6}],"BossOnly":true,"Rank":0,"Count":9},
			 {"type":104,"Count":9}]
			""");
		IReadOnlyList<IShipData> fleet = [Ship(ShipId.Fubuki)];

		Assert.True(tracker.BattleFinished(fleet, 1, Rank.S, 2, 1, 3));
		Assert.False(tracker.BattleFinished(fleet, 1, Rank.A, 2, 1, 3));
		Assert.True(tracker.BattleFinished(fleet, 1, Rank.S, 7, 2, 7, boss: true));
		Assert.True(tracker.BattleFinished(fleet, 1, Rank.S, 7, 2, 15, boss: true));
		Assert.Equal([3, 1, 0, 2], tracker.GetProgress());

		// 1-6: the end of the route, a convoy escort success; a result of Any counts nothing else
		Assert.True(tracker.BattleFinished(fleet, 1, Rank.Any, 1, 6, 17, boss: true, convoy: true));
		Assert.False(tracker.BattleFinished(fleet, 1, Rank.Any, 1, 6, 10, boss: false, convoy: true));
		Assert.Equal([3, 1, 1, 2], tracker.GetProgress());
		Assert.False(tracker.SortieStarted(fleet, 1));
	}

	[Fact]
	public void SinksAndThingsDoneInPort()
	{
		QuestTracker tracker = Tracker("""
			[{"type":102,"ShipTypes":[7,11],"Count":3},{"type":103,"Count":2},{"type":106,"Count":5},{"type":110,"Count":4},
			 {"type":101,"ExpeditionIds":[],"Count":2},{"type":101,"ExpeditionIds":[37],"Count":2}]
			""");
		IReadOnlyList<IShipData> fleet = [Ship(ShipId.Fubuki)];

		Assert.True(tracker.ShipsSunk(fleet, 1, [ShipTypes.AircraftCarrier, ShipTypes.Destroyer, ShipTypes.LightAircraftCarrier]));
		Assert.False(tracker.ShipsSunk(fleet, 1, [ShipTypes.Destroyer]));
		Assert.True(tracker.SortieStarted(fleet, 1));
		Assert.True(tracker.Done(EventTask.Development, 3));
		Assert.False(tracker.Done(EventTask.Docking));
		Assert.True(tracker.Done(EventTask.Dismantle, 2));
		Assert.True(tracker.ExpeditionSucceeded(fleet, 1, 5));
		Assert.True(tracker.ExpeditionSucceeded(fleet, 1, 37));
		Assert.Equal([2, 1, 3, 2, 2, 1], tracker.GetProgress());
	}

	/// <summary>
	/// Scraps of the hard-coded kind: each piece, or once each time; of a kind (category); with a fleet condition only
	/// while the first fleet meets it (621 / 685 / 695 and EO's scrap quests with a flagship).
	/// </summary>
	[Fact]
	public void HardCodedScraps()
	{
		EquipmentDataMock gun = new(Db.MasterEquipment[EquipmentId.MainGunSmall_12_7cmTwinGun]);
		EquipmentDataMock other = new(Db.MasterEquipment[EquipmentId.Torpedo_61cmQuadrupleTorpedo]);

		QuestTracker tracker = Tracker("""
			[{"type":112,"Count":9,"CountsAmount":true},{"type":112,"Count":9,"CountsAmount":false},
			 {"type":113,"Kind":"Category","Values":[1],"Count":9,"CountsAmount":true}]
			""");
		Assert.True(tracker.EquipmentScrapped([gun, gun, other]));
		Assert.Equal([3, 1, 2], tracker.GetProgress());

		QuestTracker flagship = Tracker("""[{"type":7,"Id":2,"Count":9}]""", """{"type":6,"Positions":[1],"Condition":{"type":4,"ShipType":3}}""");
		Assert.False(flagship.EquipmentScrapped([gun], [Ship(ShipId.Fubuki)]));
		Assert.True(flagship.EquipmentScrapped([gun], [Ship(ShipId.Sendai), Ship(ShipId.Fubuki)]));
		Assert.Equal([1], flagship.GetProgress());
	}

	/// <summary>The game's 50% / 80% raise a tracker of one task (the hard-coded ProgressData.CheckProgress).</summary>
	[Fact]
	public void GameProgressMarks()
	{
		QuestTracker Of(int questId, int count, int shift = 0) => new(QuestTrackerJson.Parse("""[{"QuestId":""" + questId
			+ ""","SharedCounterShift":""" + shift + ""","Tasks":[{"type":6,"Rank":0,"Count":""" + count + """}],"Conditions":{}}]""")[0], Evaluator);

		QuestTracker three = Of(318, 3);
		three.ApplyGameProgress(1);
		Assert.Equal([1], three.GetProgress());
		three.ApplyGameProgress(2);
		Assert.Equal([2], three.GetProgress());

		// an old quest: 50% is 2 of 3
		QuestTracker old = Of(211, 3);
		old.ApplyGameProgress(1);
		Assert.Equal([2], old.GetProgress());

		QuestTracker four = Of(1, 4);
		four.ApplyGameProgress(2);
		Assert.Equal([3], four.GetProgress());

		QuestTracker ten = Of(1, 10);
		ten.ApplyGameProgress(1);
		Assert.Equal([5], ten.GetProgress());
		ten.SetProgress([7]);
		ten.ApplyGameProgress(1);
		Assert.Equal([7], ten.GetProgress());
		ten.ApplyGameProgress(2);
		Assert.Equal([8], ten.GetProgress());
		ten.ApplyGameProgress(0);
		Assert.Equal([8], ten.GetProgress());

		// a shared counter running one ahead: of 6, 50% is ceil(7 * 0.5) - 1 = 3, 80% ceil(7 * 0.8) - 1 = 5
		QuestTracker shared = Of(1, 6, 1);
		shared.ApplyGameProgress(1);
		Assert.Equal([3], shared.GetProgress());
		shared.ApplyGameProgress(2);
		Assert.Equal([5], shared.GetProgress());

		// more tasks: left as they are
		QuestTracker two = Tracker("""[{"type":6,"Rank":0,"Count":4},{"type":6,"Rank":0,"Count":4}]""");
		Assert.False(two.ApplyGameProgress(2));
		Assert.Equal([0, 0], two.GetProgress());
	}

	/// <summary>The hard-coded progress's file (Settings/QuestProgress.xml) as the takeover reads it.</summary>
	[Fact]
	public void HardCodedProgressFile()
	{
		const string xml = """
			<?xml version="1.0" encoding="utf-8"?>
			<QuestProgress xmlns:i="http://www.w3.org/2001/XMLSchema-instance" xmlns="http://schemas.datacontract.org/2004/07/ElectronicObserver.Data.Quest">
				<LastUpdateTime>2026-10-21T14:36:13.6117037+09:00</LastUpdateTime>
				<SerializedProgresses>
					<ProgressData i:type="ProgressPractice"><Progress>2</Progress><ProgressMax>3</ProgressMax><QuestID>303</QuestID></ProgressData>
					<ProgressData i:type="ProgressAGo"><Progress>202114586</Progress><ProgressMax>0</ProgressMax><QuestID>214</QuestID></ProgressData>
					<ProgressData i:type="ProgressMultiBattle"><Progress>1</Progress><ProgressMax>4</ProgressMax><QuestID>854</QuestID>
						<ProgressList xmlns:d4p1="x"><ProgressBattle><Progress>1</Progress></ProgressBattle><ProgressBattle><Progress>0</Progress></ProgressBattle>
						<ProgressBattle i:type="ProgressSpecialBattle"><Progress>1</Progress></ProgressBattle><ProgressBattle><Progress>0</Progress></ProgressBattle></ProgressList>
					</ProgressData>
				</SerializedProgresses>
			</QuestProgress>
			""";

		(DateTime date, List<(int QuestId, List<int> Values)> quests) = QuestTrackerManager.ParseHardCodedProgress(xml);

		Assert.Equal(new DateTimeOffset(2026, 10, 21, 14, 36, 13, TimeSpan.FromHours(9)).LocalDateTime.Date, date.Date);
		Assert.Collection(quests,
			q => { Assert.Equal(303, q.QuestId); Assert.Equal([2], q.Values); },
			// 202114586 = 0x0C0C061A: sorties 0x1A = 26, S wins 0x06, boss battles 0x0C, boss wins 0x0C
			q => { Assert.Equal(214, q.QuestId); Assert.Equal([26, 6, 12, 12], q.Values); },
			q => { Assert.Equal(854, q.QuestId); Assert.Equal([1, 0, 1, 0], q.Values); });
	}

	/// <summary>Progress kept as numbers stays within each task's count.</summary>
	[Fact]
	public void ProgressIsClamped()
	{
		QuestTracker tracker = Tracker("""[{"type":6,"Rank":6,"Count":3},{"type":6,"Rank":6,"Count":1}]""");

		tracker.SetProgress([5, -2]);
		Assert.Equal([3, 0], tracker.GetProgress());

		tracker.Reset();
		Assert.Equal([0, 0], tracker.GetProgress());
	}
}
