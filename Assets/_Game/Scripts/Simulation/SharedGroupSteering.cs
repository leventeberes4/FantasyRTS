using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed partial class MovementSystem
    {
        public const float DefaultSettlementGap = 0f;
        private const float MovingGap = 0.025f;
        private const float TravelGap = 0.12f;
        private const int SteeringAlternativesPerTick = 4096;
        private readonly Dictionary<int, (Vector3 anchor, Vector3 position)> settledAnchors = new();
        private readonly Dictionary<(long group, Vector3 anchor), (int count, float radius, int settled)> arrivalGroups = new();
        private readonly Dictionary<int, (long group, int ticks)> travelWait = new();
        private readonly List<int> expiredSettlements = new();
        private readonly List<int> approachNeighbors = new();
        private long settlementTick;
        private int steeringAlternatives;
        public int SteeringAlternativeChecks => steeringAlternatives;

        private static float ValidateSettlementGap(float value)
        {
            if (value < 0 || float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            return value;
        }

        private void PrepareSettlement(long tick)
        {
            settlementTick = tick;
            steeringAlternatives = 0;
            expiredSettlements.Clear();
            foreach (var pair in settledAnchors)
                if (!registry.TryGet(pair.Key, out var unit) || unit.SharedMoveId == 0 ||
                    unit.Position != pair.Value.position ||
                    (unit.Destination.HasValue && unit.Destination.Value != pair.Value.anchor))
                    expiredSettlements.Add(pair.Key);
            foreach (int id in expiredSettlements) settledAnchors.Remove(id);
            expiredSettlements.Clear();
            foreach (var pair in travelWait)
                if (!registry.TryGet(pair.Key, out var unit) || !unit.Destination.HasValue ||
                    unit.SharedMoveId != pair.Value.group)
                    expiredSettlements.Add(pair.Key);
            foreach (int id in expiredSettlements) travelWait.Remove(id);

            arrivalGroups.Clear();
            foreach (var unit in registry.Units)
            {
                if (unit.SharedMoveId == 0) continue;
                bool settled = settledAnchors.TryGetValue(unit.UnitId, out var resting);
                Vector3 anchor = resting.anchor;
                if (unit.Destination.HasValue) anchor = unit.Destination.Value;
                else if (!settled) continue;
                var key = (unit.SharedMoveId, anchor);
                arrivalGroups.TryGetValue(key, out var group);
                arrivalGroups[key] = (group.count + 1, Math.Max(group.radius, unit.CollisionRadius),
                    group.settled + (settled ? 1 : 0));
            }
        }

        private bool TryMoveToSettlement(UnitState unit, float maxRadius, float maxStep,
            out Vector3 position, out bool arrived)
        {
            position = unit.Position;
            arrived = false;
            if (unit.SharedMoveId == 0 || unit.CollisionRadius <= 0 || !unit.Destination.HasValue) return false;
            Vector3 anchor = unit.Destination.Value;
            if (settledAnchors.TryGetValue(unit.UnitId, out var previous) && previous.anchor == anchor)
            {
                arrived = true;
                return true;
            }
            if (!arrivalGroups.TryGetValue((unit.SharedMoveId, anchor), out var group)) return false;
            float diameter = Math.Max(0.25f, unit.CollisionRadius + group.radius + settlementGap);
            float step = unit.MovementSpeed / tickRate;
            float distance = (anchor - unit.Position).Length();
            // Limit contact completion to the compact area that can hold the
            // group. Distant units still travel around static obstacles.
            float extent = diameter * ((float)Math.Sqrt(group.settled + 1) + 1) * 0.85f;
            if (group.settled * 2 >= group.count)
                extent = diameter * (((float)Math.Sqrt(group.count) + 1) * 0.85f +
                    (group.count >= 128 && group.settled * 10 >= group.count * 9 ? 4f : 0.5f));
            if (distance > extent || !CanSettle(unit, unit.Position, anchor)) return false;
            Vector3 candidate = distance <= step ? anchor :
                unit.Position + (anchor - unit.Position) * (step / distance);
            // Include the full three-step contact probe used below, even for
            // legacy movement where the staged-neighbour allowance is zero.
            registry.QueryRadius(unit.Position, unit.CollisionRadius + maxRadius + 3 * step + maxStep + MovingGap,
                approachNeighbors);
            bool currentClear = true, candidateClear = true, restingContact = false, nearbyContact = false;
            Vector3 travel = candidate - unit.Position;
            travel.Y = 0;
            float length = travel.LengthSquared();
            Vector3 lookahead = travel * Math.Min(3, distance / Math.Max(step, 0.0001f));
            float lookaheadLength = lookahead.LengthSquared();
            foreach (int id in approachNeighbors)
            {
                if (id == unit.UnitId || !registry.TryGet(id, out var other) || other.CollisionRadius <= 0) continue;
                other = Staged(other);
                float physical = unit.CollisionRadius + other.CollisionRadius;
                Vector3 delta = unit.Position - other.Position;
                delta.Y = 0;
                float initial = delta.LengthSquared();
                float contact = Math.Max(0, physical - 0.002f);
                if (initial < contact * contact) currentClear = false;
                float t = length > 0 ? Math.Clamp(-Vector3.Dot(delta, travel) / length, 0, 1) : 0;
                bool blocked = (delta + travel * t).LengthSquared() <
                    (physical + MovingGap) * (physical + MovingGap) - ContactTolerance;
                if (blocked) candidateClear = false;
                if ((other.SharedMoveId == unit.SharedMoveId && group.settled > 0) ||
                    (!other.Destination.HasValue && HorizontalDistanceSquared(other.Position, anchor) <= diameter * diameter))
                {
                    if (initial <= (physical + MovingGap * 2) * (physical + MovingGap * 2)) nearbyContact = true;
                    float near = lookaheadLength > 0 ? Math.Clamp(-Vector3.Dot(delta, lookahead) / lookaheadLength, 0, 1) : 0;
                    if ((delta + lookahead * near).LengthSquared() < (physical + MovingGap) * (physical + MovingGap))
                        restingContact = true;
                }
            }
            if (distance <= step && candidateClear)
            {
                position = anchor;
                arrived = true;
            }
            else if (currentClear && (restingContact || distance <= diameter * 0.25f ||
                (nearbyContact && unit.Position == unit.PreviousPosition)))
            {
                // A unit can finish at physical contact with the resting
                // cluster. No individual destination slot or rest detour.
                arrived = true;
            }
            if (!arrived) return false;
            settledAnchors[unit.UnitId] = (anchor, position);
            arrivalGroups[(unit.SharedMoveId, anchor)] = (group.count, group.radius, group.settled + 1);
            return true;
        }

        private bool SharedTravelStep(UnitState unit, Vector3 candidate, Vector3 target, float maxRadius,
            float maxStep, out Vector3 position)
        {
            position = unit.Position;
            Vector3 travel = candidate - unit.Position;
            float step = travel.Length();
            if (unit.CollisionRadius <= 0 || step == 0) { position = candidate; return true; }
            registry.QueryRadius(unit.Position,
                unit.CollisionRadius + maxRadius + (step + maxStep) * 4 + TravelGap, approachNeighbors);

            // Anticipate nearby moving discs before they make contact. Keep
            // some of the previous heading so a passing maneuver persists.
            if (CanSettle(unit, unit.Position, candidate) && TravelMotionClear(unit, candidate, horizon: 3))
            {
                position = candidate;
                travelWait.Remove(unit.UnitId);
                return true;
            }
            Vector3 forward = travel / step;
            Vector3 previous = unit.Position - unit.PreviousPosition;
            previous.Y = 0;
            if (previous.LengthSquared() > 0.0001f) previous = Vector3.Normalize(previous);
            else previous = forward;

            for (int pass = 0; pass < 2; pass++)
            {
                float bestScore = float.NegativeInfinity;
                int horizon = pass == 0 ? 3 : 1;
                for (int turn = 0; turn <= 6 && steeringAlternatives < SteeringAlternativesPerTick; turn++)
                for (int side = 0; side < (turn == 0 || turn == 6 ? 1 : 2) &&
                    steeringAlternatives < SteeringAlternativesPerTick; side++)
                {
                    steeringAlternatives++;
                    float angle = turn * (float)(Math.PI / 6) * (side == 0 ? 1 : -1);
                    float sin = (float)Math.Sin(angle), cos = (float)Math.Cos(angle);
                    var direction = new Vector3(forward.X * cos - forward.Z * sin, 0,
                        forward.X * sin + forward.Z * cos);
                    var alternate = unit.Position + direction * step;
                    float score = Vector3.Dot(direction, forward) + Vector3.Dot(direction, previous) * 0.65f;
                    if (score <= bestScore || !CanSettle(unit, unit.Position, alternate) ||
                        !TravelMotionClear(unit, alternate, preferredGap: pass == 0, horizon: horizon)) continue;
                    if (turn != 0 && planner != null && !planner.CanApplySeparation(unit, alternate)) continue;
                    if (turn != 0 && planner == null && !CanSettle(unit, alternate, target)) continue;
                    bestScore = score;
                    position = alternate;
                }
                if (position != unit.Position)
                {
                    travelWait.Remove(unit.UnitId);
                    return position == candidate;
                }
            }

            // Match the speed of a unit ahead if there is no clear passing lane.
            for (int i = 1; i <= 2; i++)
            {
                var shortened = Vector3.Lerp(unit.Position, candidate, i == 1 ? 0.5f : 0.25f);
                if (!CanSettle(unit, unit.Position, shortened) ||
                    !TravelMotionClear(unit, shortened, preferredGap: false)) continue;
                position = shortened;
                travelWait.Remove(unit.UnitId);
                return false;
            }
            travelWait.TryGetValue(unit.UnitId, out var waiting);
            int ticks = waiting.group == unit.SharedMoveId ? waiting.ticks + 1 : 1;
            travelWait[unit.UnitId] = (unit.SharedMoveId, ticks);
            if (ticks >= 3 && planner != null)
            {
                uint bestCost = IntegrationField.Unreachable;
                for (int d = 0; d < 8 && steeringAlternatives < SteeringAlternativesPerTick; d++)
                {
                    steeringAlternatives++;
                    if (!planner.TryGetLocalAlternative(unit.UnitId, unit.Position, (NavigationDirection)d,
                            out var nearby, out uint cost) || cost >= bestCost) continue;
                    var offset = nearby - unit.Position;
                    float distance = offset.Length();
                    var alternate = distance <= step ? nearby : unit.Position + offset * (step / distance);
                    if (!TravelMotionClear(unit, alternate, preferredGap: false)) continue;
                    bestCost = cost;
                    position = alternate;
                }
                if (bestCost != IntegrationField.Unreachable)
                {
                    planner.AbandonLocalStep(unit.UnitId);
                    travelWait.Remove(unit.UnitId);
                }
            }
            return false;
        }

        private bool TravelMotionClear(UnitState unit, Vector3 candidate, bool preferredGap = true, int horizon = 1)
        {
            Vector3 travel = candidate - unit.Position;
            travel.Y = 0;
            foreach (int id in approachNeighbors)
            {
                if (id == unit.UnitId || !registry.TryGet(id, out var original) || original.CollisionRadius <= 0)
                    continue;
                var other = Staged(original);
                Vector3 otherTravel = Vector3.Zero;
                if (stagedMotion.ContainsKey(id)) otherTravel = other.Position - original.Position;
                else if (original.Destination.HasValue)
                    otherTravel = original.Position - original.PreviousPosition;
                otherTravel.Y = 0;
                float movement = otherTravel.Length();
                float limit = other.MovementSpeed / tickRate;
                if (movement > limit && movement > 0) otherTravel *= limit / movement;

                Vector3 delta = unit.Position - original.Position;
                delta.Y = 0;
                Vector3 actualRelative = travel - otherTravel;
                Vector3 relative = actualRelative * horizon;
                float length = relative.LengthSquared();
                float physical = unit.CollisionRadius + other.CollisionRadius;
                float clearance = physical + (preferredGap ? (other.Destination.HasValue ? TravelGap : settlementGap) : MovingGap);
                float initial = delta.LengthSquared();
                float actualLength = actualRelative.LengthSquared();
                float actualT = actualLength > 0 ? Math.Clamp(-Vector3.Dot(delta, actualRelative) / actualLength, 0, 1) : 0;
                // Never accept a predicted pass that intersects a physical
                // disc during the actual tick.
                if (initial >= physical * physical &&
                    (delta + actualRelative * actualT).LengthSquared() < physical * physical - ContactTolerance)
                    return false;
                if (initial < physical * physical &&
                    (delta + actualRelative).LengthSquared() < initial - ContactTolerance) return false;
                float end = (delta + relative).LengthSquared();
                if (initial < clearance * clearance)
                {
                    // Match a neighbor's pace when already inside the preferred
                    // gap, but do not reduce its physical clearance further.
                    if (end < initial - ContactTolerance) return false;
                    continue;
                }
                float t = length > 0 ? Math.Clamp(-Vector3.Dot(delta, relative) / length, 0, 1) : 0;
                if ((delta + relative * t).LengthSquared() < clearance * clearance - ContactTolerance)
                    return false;
            }
            return true;
        }

        private static float HorizontalDistanceSquared(Vector3 a, Vector3 b)
        {
            float x = a.X - b.X, z = a.Z - b.Z;
            return x * x + z * z;
        }
    }
}
