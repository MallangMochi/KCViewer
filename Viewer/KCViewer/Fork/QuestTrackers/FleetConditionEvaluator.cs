using System;
using System.Collections.Generic;
using System.Linq;
using KCViewer.Core.Types;
using KCViewer.Core.Types.Extensions;
using KCViewer.Data;

namespace KCViewer.Fork.QuestTrackers;

/// <summary>
/// Fork: whether a fleet meets a tracker's condition. Same meaning as ElectronicObserver's FleetEvaluationService
/// (QuestTrackerManager2, MIT): conditions on a ship (id, type, class, level, nationality, slot) hold when any ship of
/// the fleet meets them; inside a position or a count they are checked on that one ship. Ours: the slot equipment and
/// the fleet that sortied. A condition this viewer does not know does not block.
/// </summary>
public sealed class FleetConditionEvaluator(Func<ShipId, IShipDataMaster?> masterShip)
{
	public static FleetConditionEvaluator Default { get; } = new(id => KCDatabase.Instance.MasterShips[(int)id]);

	private Func<ShipId, IShipDataMaster?> MasterShip { get; } = masterShip;

	/// <summary>The fleet's ships (escaped ones left out) and its number (1-4, 0 when not known).</summary>
	public bool Evaluate(TrackerConditionSet set, FleetCondition? taskCondition, IReadOnlyList<IShipData> ships, int fleetId) =>
		Evaluate(set.Condition, ships, set.Definitions, fleetId) && Evaluate(taskCondition, ships, set.Definitions, fleetId);

	public bool Evaluate(TrackerConditionSet set, IReadOnlyList<IShipData> ships, int fleetId) =>
		Evaluate(set.Condition, ships, set.Definitions, fleetId);

	private bool Evaluate(FleetCondition? condition, IReadOnlyList<IShipData> ships, List<ConditionDefinition> definitions, int fleetId)
	{
		bool On(FleetCondition? c, IReadOnlyList<IShipData> s) => Evaluate(c, s, definitions, fleetId);

		return condition switch
		{
			null => true,
			ReferenceCondition r => On(definitions.FirstOrDefault(d => d.Name == r.Reference)?.Condition, ships),
			GroupCondition { Conditions.Count: 0 } => true,
			GroupCondition { IsOr: true } or => or.Conditions.Any(c => On(c, ships)),
			GroupCondition and => and.Conditions.All(c => On(c, ships)),
			NotCondition not => !On(not.Condition, ships),
			ShipIdCondition id => ships.Any(s => Matches(s.MasterShip, id)),
			ShipTypeCondition type => ships.Any(s => s.MasterShip.ShipType == type.ShipType),
			ShipClassCondition shipClass => ships.Any(s => s.MasterShip.ShipClassTyped == shipClass.ShipClass),
			ShipPositionCondition { Positions.Count: 0 } => true,
			ShipPositionCondition position => position.Positions.All(p => p > 0 && p <= ships.Count && On(position.Condition, [ships[p - 1]])),
			ShipCountCondition count => Compare(ships.Count(s => On(count.Condition, [s])), count.Operator, count.Count),
			ShipLevelCondition level => ships.Any(s => s.Level >= level.Level),
			ShipNationalityCondition nationality => ships.Any(s => s.MasterShip.Nationality() == nationality.Nationality),
			SlotEquipmentCondition slot => ships.Any(s => HasInSlot(s, slot)),
			SortieFleetCondition fleet => fleetId == fleet.Fleet,
			_ => true,
		};
	}

	private bool Matches(IShipDataMaster ship, ShipIdCondition condition)
	{
		switch (condition.Remodel)
		{
			case 2:
				return ship.ShipId == condition.Id;

			case 1:
				// this ship or a later remodel: walk back the remodels (a converted remodel can loop)
				HashSet<ShipId> seen = [];
				for (IShipDataMaster? s = ship; s is not null && seen.Add(s.ShipId); s = s.RemodelBeforeShip)
				{
					if (s.ShipId == condition.Id) return true;
				}

				return false;

			default:
				return MasterShip(condition.Id) is { } target && ship.BaseShip().ShipId == target.BaseShip().ShipId;
		}
	}

	private static bool HasInSlot(IShipData ship, SlotEquipmentCondition condition)
	{
		int index = condition.Slot - 1;
		return index >= 0 && index < ship.SlotInstance.Count && ship.SlotInstance[index]?.EquipmentId == condition.EquipmentId;
	}

	private static bool Compare(int actual, int comparison, int expected) => comparison switch
	{
		1 => actual > expected,
		2 => actual == expected,
		3 => actual != expected,
		4 => actual < expected,
		5 => actual <= expected,
		_ => actual >= expected,
	};
}
