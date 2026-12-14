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

		Assert.True(trackers.Count >= 171);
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
