using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

using SolarWeb.Stratum.Stats;

namespace SolarWeb.Stratum.JoyGivers;

public class GreenhouseGaze : JoyGiver
{
  public override Job TryGiveJob(Pawn pawn)
  {
    if (pawn.Map == null) return null!;

    if (pawn.story?.traits?.HasTrait(TraitDefOf.Undergrounder) == true)
    {
      return null!;
    }

    var map = pawn.Map;
    List<Room> candidateRooms = [];

    var rooms = map.regionGrid.AllRooms;
    for (int i = 0; i < rooms.Count; i++)
    {
      var room = rooms[i];
      if (room.Role == DefOf.RoomRoleDefOf.Greenhouse && HasPlants(room))
      {
        candidateRooms.Add(room);
      }
    }

    if (candidateRooms.Count == 0)
    {
      return null!;
    }

    var allPawns = map.mapPawns.AllPawnsSpawned;
    for (int pIdx = 0; pIdx < allPawns.Count; pIdx++)
    {
      var p = allPawns[pIdx];
      if (p != pawn && p.CurJob?.def == def.jobDef)
      {
        var room = p.GetRoom();
        if (room != null && room.Role == DefOf.RoomRoleDefOf.Greenhouse)
        {
          var gazerPos = p.Position;
          List<IntVec3> adjCandidates = [];
          List<IntVec3> adjFallback = [];

          for (int i = 0; i < 4; i++)
          {
            var adjCell = gazerPos + GenAdj.CardinalDirections[i];
            if (adjCell.InBounds(map) &&
                adjCell.Walkable(map) &&
                !adjCell.IsForbidden(pawn) &&
                adjCell.GetRoom(map) == room &&
                !IsCellOccupied(adjCell, map))
            {
              var roof = map.roofGrid.RoofAt(adjCell);
              if (roof != null && RoofStatCache.IsSkylight(roof))
              {
                adjCandidates.Add(adjCell);
              }
              else
              {
                adjFallback.Add(adjCell);
              }
            }
          }

          HashSet<Region>? unreachableAdjRegions = null;
          if (TryPickReachableCell(adjCandidates, pawn, map, ref unreachableAdjRegions, out IntVec3 targetAdjCell) ||
              TryPickReachableCell(adjFallback, pawn, map, ref unreachableAdjRegions, out targetAdjCell))
          {
            return JobMaker.MakeJob(def.jobDef, targetAdjCell);
          }
        }
      }
    }

    var targetRoom = candidateRooms.RandomElementByWeight(r => r.CellCount);
    if (targetRoom == null) return null!;

    List<IntVec3> candidateCells = [];
    List<IntVec3> fallbackCells = [];

    foreach (var cell in targetRoom.Cells)
    {
      if (cell.Walkable(map) &&
          !cell.IsForbidden(pawn) &&
          !IsCellOccupied(cell, map))
      {
        var roof = map.roofGrid.RoofAt(cell);
        if (roof != null && RoofStatCache.IsSkylight(roof))
        {
          candidateCells.Add(cell);
        }
        else
        {
          fallbackCells.Add(cell);
        }
      }
    }

    HashSet<Region>? unreachableRegions = null;
    if (TryPickReachableCell(candidateCells, pawn, map, ref unreachableRegions, out IntVec3 targetCell) ||
        TryPickReachableCell(fallbackCells, pawn, map, ref unreachableRegions, out targetCell))
    {
      return JobMaker.MakeJob(def.jobDef, targetCell);
    }

    return null!;
  }

  private static bool TryPickReachableCell(List<IntVec3> cells, Pawn pawn, Map map, ref HashSet<Region>? unreachableRegions, out IntVec3 result)
  {
    while (cells.Count > 0)
    {
      int idx = Rand.Range(0, cells.Count);
      IntVec3 cell = cells[idx];
      int last = cells.Count - 1;
      cells[idx] = cells[last];
      cells.RemoveAt(last);

      Region? region = cell.GetRegion(map);
      if (region != null && unreachableRegions != null && unreachableRegions.Contains(region))
      {
        continue;
      }

      if (pawn.CanReach(cell, PathEndMode.OnCell, Danger.None))
      {
        result = cell;
        return true;
      }

      if (region != null)
      {
        unreachableRegions ??= [];
        unreachableRegions.Add(region);
      }
    }

    result = IntVec3.Invalid;
    return false;
  }

  internal static bool HasPlants(Room room)
  {
    if (room == null) return false;

    if (ThingRequestGroupUtility.StoreInRegion(ThingRequestGroup.Plant))
    {
      var regions = room.Regions;
      for (int i = 0; i < regions.Count; i++)
      {
        if (regions[i].ListerThings.ThingsInGroup(ThingRequestGroup.Plant).Count > 0)
        {
          return true;
        }
      }
      return false;
    }

    var map = room.Map;
    if (map == null) return false;

    foreach (var cell in room.Cells)
    {
      List<Thing> things = cell.GetThingList(map);
      for (int i = 0; i < things.Count; i++)
      {
        if (things[i] is Plant)
        {
          return true;
        }
      }
    }

    return false;
  }

  private static bool IsCellOccupied(IntVec3 cell, Map map)
  {
    List<Thing> things = cell.GetThingList(map);
    for (int i = 0; i < things.Count; i++)
    {
      if (things[i] is Building or Plant)
      {
        return true;
      }
    }
    return false;
  }
}
