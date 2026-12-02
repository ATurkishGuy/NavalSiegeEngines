using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.Objects;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace NavalSiegeEngines
{
    // Gives every ship that carries a siege engine more copies of that same engine:
    // ballista ships (the only engine the game fits) get ballistas on both sides facing outward (broadside).
    // Copies are children of the ship, crewed by the ship's own formation like the original.
    internal sealed class ShipEngineCloner : MissionLogic
    {
        private static readonly Vec3 Up = new Vec3(0f, 0f, 1f);

        private sealed class Copy
        {
            public MissionShip Ship;
            public RangedSiegeWeapon Original, Clone;
            public Formation Crew;
            public float NextCall;
        }

        private readonly HashSet<MissionShip> _done = new HashSet<MissionShip>();
        private readonly List<Copy> _copies = new List<Copy>();
        private float _nextCheck;
        private bool _broken;
        private const float FullTurn = 2f * MathF.PI; // ships' engines turn all the way round
        private const float TurnRadius = 1.6f; // half a ship ballista's length, the circle it sweeps when turning

        public override void OnMissionTick(float dt)
        {
            if (_broken || Mission.CurrentTime < _nextCheck)
                return;
            _nextCheck = Mission.CurrentTime + 0.5f;
            try
            {
                foreach (var ship in Mission.MissionObjects.OfType<MissionShip>().ToList())
                    if (!_done.Contains(ship) && ship.IsDeployed)
                    {
                        _done.Add(ship);
                        Equip(ship);
                    }
                KeepCrews();
            }
            catch (Exception e)
            {
                _broken = true;
                SubModule.Log("ERROR ship engines (off for this battle): " + e);
            }
        }

        private void Equip(MissionShip ship)
        {
            var original = ship.ShipSiegeWeapon;
            if (original == null || original.IsDestroyed || original.IsDisabled)
                return;
            var shipEntity = ship.GameEntity;
            // Ship engines are parts of the ship model, not prefabs of their own: copy the live engine entity.
            var sourceRoot = original.GameEntity;
            string prefab = sourceRoot.Name;

            bool ballista = original is Ballista;
            int want = NavalSettings.ExtraCopies(ship.ShipOrigin.Hull.Type);
            float edgeMargin = ballista ? 1.5f : 2.2f, minSpacing = ballista ? 3f : 4.5f; // 3 m: two copies can turn all the way round without touching

            var shipFrame = shipEntity.GetGlobalFrame();
            var sourceFrame = sourceRoot.GetGlobalFrame();
            var box = shipEntity.GetLocalBoundingBox();
            var root = sourceRoot;
            // Height of the engine's base above the deck it stands on.
            if (!TryDeck(sourceFrame.origin, shipEntity, root, sourceFrame.origin.z + 1f, box, shipFrame, out float sourceDeck))
                sourceDeck = sourceFrame.origin.z;
            float lift = sourceFrame.origin.z - sourceDeck;
            _ceiling = sourceDeck + 2.5f; // deck rays start here: below yards and sails

            // Every usable spot, best lanes first: along the rails, one row further in, then the centre line.
            var blockers = Blockers(shipEntity, original);
            var spots = new List<(Vec3 Spot, Vec3 Outward)>();
            for (int lane = 0; lane < 3; lane++)
            {
                int i = 0;
                foreach (float y in AlongShip(box))
                {
                    foreach (int side in new[] { 1, -1 })
                    {
                        int faceSide = lane == 2 ? ((i++ % 2 == 0) ? 1 : -1) : side;
                        Vec3 spot;
                        if (lane == 2)
                        {
                            if (side == -1 || !TryCentre(shipEntity, root, box, shipFrame, y, out spot))
                                continue;
                        }
                        else if (!TryEdge(shipEntity, root, box, shipFrame, y, side, edgeMargin + lane * 2.6f, out spot))
                            continue;
                        if (!IsOnFlatDeck(spot, shipEntity, root, box, shipFrame))
                            continue;
                        var outward = Horizontal(shipFrame.rotation.s * faceSide);
                        if (blockers.Any(p => p.AsVec2.Distance(spot.AsVec2) < (ballista ? 1.6f : 2.4f)) ||
                            !IsClear(spot, outward, shipEntity, ballista))
                            continue;
                        spots.Add((spot, outward));
                    }
                }
            }

            // Spread them over the whole ship: start with wide gaps and close them until enough spots are found.
            float length = box.max.y - box.min.y;
            List<(Vec3 Spot, Vec3 Outward)> picked = null;
            for (float gap = Math.Max(minSpacing, length / Math.Max(1f, want * 0.5f)); ; gap -= 0.5f)
            {
                gap = Math.Max(gap, minSpacing);
                var taken = new List<Vec3> { original.GameEntity.GlobalPosition };
                picked = new List<(Vec3, Vec3)>();
                foreach (var s in spots)
                {
                    if (picked.Count >= want)
                        break;
                    if (taken.Any(p => p.AsVec2.Distance(s.Spot.AsVec2) < gap))
                        continue;
                    taken.Add(s.Spot);
                    picked.Add(s);
                }
                if (picked.Count >= want || gap <= minSpacing)
                    break;
            }

            int placed = 0;
            foreach (var s in picked)
            {
                var frame = sourceFrame;
                frame.rotation = Facing(sourceFrame.rotation, s.Outward);
                frame.origin = new Vec3(s.Spot.x, s.Spot.y, s.Spot.z + lift);
                var clone = Spawn(sourceRoot, frame, shipEntity, original);
                if (clone == null)
                    continue;
                placed++;
                _copies.Add(new Copy { Ship = ship, Original = original, Clone = clone });
            }
            if (original is Ballista turning)
                turning.HorizontalDirectionRestriction = FullTurn; // the bow engine turns all the way round too
            ScaleHealth(original, keepRatio: true); // after copying, or the copies start from the scaled value
            SubModule.Log($"{ShipName(ship)} ({ship.BattleSide}): {original.GetType().Name} '{prefab}' +{placed}/{want} copies ({ship.ShipOrigin.Hull.Type}, {spots.Count} usable spots)");
        }

        private RangedSiegeWeapon Spawn(WeakGameEntity source, MatrixFrame frame, WeakGameEntity shipEntity, RangedSiegeWeapon original)
        {
            string prefab = source.Name;
            var instance = GameEntity.CopyFrom(Mission.Scene, source, true, false);
            if (instance == null)
                return null;
            instance.SetMobility(GameEntity.Mobility.Dynamic);
            instance.EntityFlags |= EntityFlags.DontSaveToScene;
            instance.SetGlobalFrame(frame);
            GameEntity.CreateFromWeakEntity(shipEntity).AddChild(instance, true); // before script init, so the engine finds its ship through Root
            instance.CallScriptCallbacks(true);
            var all = new List<GameEntity> { instance };
            instance.GetChildrenRecursive(ref all);
            var clone = all.Select(e => e.GetFirstScriptOfType<RangedSiegeWeapon>()).FirstOrDefault(w => w != null);
            if (clone == null || clone.GetType() != original.GetType() || clone.PilotStandingPoint == null)
            {
                SubModule.Log($"  spawned '{prefab}' has no usable {original.GetType().Name}, removed");
                instance.Remove(0);
                return null;
            }
            if (clone is Ballista b && original is Ballista ob)
                b.HorizontalDirectionRestriction = FullTurn;
            ScaleHealth(clone, keepRatio: false);
            clone.AfterMissionStart();
            clone.OnDeploymentFinished();
            var ownerShip = shipEntity.GetFirstScriptOfType<MissionShip>();
            // Same count as the original engine, from its unscaled count: the copy was cloned from an already scaled engine.
            int ammo = HullDamageModel.TryGetBaseAmmo(original, out int unscaled)
                ? HullDamageModel.ScaledAmmo(clone, unscaled)
                : MissionGameModels.Current.MissionSiegeEngineCalculationModel.CalculateShipSiegeWeaponAmmoCount(ownerShip.ShipOrigin, ownerShip.Captain, clone);
            clone.SetStartAmmo(ammo);
            SubModule.Debug($"  + {clone.GetType().Name} #{clone.Id.Id} at {clone.GameEntity.GlobalPosition}, ammo {ammo} ({clone.GameEntity.Name} x{NavalSettings.Current.AmmoFactor(clone)}), side {clone.Side}");
            return clone;
        }

        // The copy follows the original: same side after a capture, always crewed by the ship's own formation.
        // Ship crews are seated by the naval logic, not by detachments, so a free sailor is sent to the copy directly.
        private void KeepCrews()
        {
            for (int i = _copies.Count - 1; i >= 0; i--)
            {
                var c = _copies[i];
                if (!c.Clone.GameEntity.IsValid || c.Clone.IsDestroyed || c.Ship.IsSunk)
                {
                    Leave(c);
                    _copies.RemoveAt(i);
                    continue;
                }
                if (c.Clone.Side != c.Original.Side)
                    c.Clone.OnShipCaptured(c.Original.Side);
                var formation = c.Ship.Formation;
                bool usable = formation != null && !c.Ship.BeingAbandoned && !c.Ship.IsShipNavmeshDisabled && !c.Clone.IsDisabled;
                if (c.Crew != null && (c.Crew != formation || !usable))
                    Leave(c);
                if (!usable)
                    continue;
                if (c.Crew == null)
                {
                    formation.StartUsingMachine(c.Clone, true);
                    c.Crew = formation;
                }
                var seat = c.Clone.PilotStandingPoint;
                if (c.Clone.PilotAgent != null || seat == null || seat.HasAIMovingTo || seat.HasUser || Mission.CurrentTime < c.NextCall)
                    continue;
                c.NextCall = Mission.CurrentTime + 5f;
                var spot = seat.GameEntity.GlobalPosition;
                Agent sailor = null;
                float best = 20f * 20f;
                // Free sailors of this ship: still in the formation's arrangement (as the game's own crewing picks them), or
                // standing at a deck post (ship placement), where the whole crew stands once the battle starts.
                var placement = c.Ship.ShipPlacementDetachment;
                foreach (var agent in formation.Team.ActiveAgents)
                {
                    bool posted = placement != null && agent.Detachment == placement;
                    if (agent.Formation != formation || !(posted || (agent.Detachment == null && agent.CanBeAssignedForScriptedMovement())) ||
                        !agent.IsActive() || !agent.IsAIControlled || agent == c.Ship.Captain || !agent.IsDetachableFromFormation ||
                        agent.InteractingWithAnyGameObject() || !c.Ship.GetIsAgentOnShip(agent))
                        continue; // only sailors standing on this ship's deck: one in the water or on another ship has no path here
                    float d = agent.Position.DistanceSquared(spot);
                    if (d < best)
                    {
                        best = d;
                        sailor = agent;
                    }
                }
                if (sailor == null)
                    continue;
                // Through the machine's own detachment path, so the sailor belongs to the copy: when he later stops using it
                // (enemy close by) the game makes him defend it, which needs the copy as his detachment or it crashes.
                if (placement != null && sailor.Detachment == placement)
                {
                    ((IDetachment)placement).RemoveAgent(sailor); // what the game does when a machine takes a posted agent
                    formation.AttachUnit(sailor);
                }
                c.Clone.AddAgentAtSlotIndex(sailor, c.Clone.PilotStandingPointSlotIndex);
                SubModule.Debug($"  crew: agent {sailor.Index} -> {c.Clone.GetType().Name} #{c.Clone.Id.Id} ({Math.Sqrt(best):0.0} m)");
            }
        }
        private static void Leave(Copy c)
        {
            if (c.Crew != null && c.Crew.Detachments.Contains(c.Clone))
                c.Crew.StopUsingMachine(c.Clone, true);
            c.Crew = null;
        }

        private static void ScaleHealth(RangedSiegeWeapon weapon, bool keepRatio)
        {
            var part = weapon.DestructionComponent;
            float factor = NavalSettings.Current.HealthFactor(weapon);
            if (part == null || Math.Abs(factor - 1f) < 0.001f)
                return;
            float ratio = keepRatio && part.MaxHitPoint > 0f ? part.HitPoint / part.MaxHitPoint : 1f;
            part.MaxHitPoint *= factor;
            part.HitPoint = part.MaxHitPoint * ratio;
        }

        // Points along the ship from the middle outward, every metre, keeping clear of bow and stern.
        private static IEnumerable<float> AlongShip(BoundingBox box)
        {
            float mid = (box.min.y + box.max.y) * 0.5f, half = (box.max.y - box.min.y) * 0.5f - 3f;
            for (float d = 0f; d <= half; d += 1f)
            {
                yield return mid + d;
                if (d > 0f)
                    yield return mid - d;
            }
        }

        // Walks from the centre line outward and returns the last deck point before the side, minus a margin.
        // Benches and hatches are stepped over; the walk ends where the ray leaves the ship (water).
        private bool TryEdge(WeakGameEntity ship, WeakGameEntity ignore, BoundingBox box, MatrixFrame shipFrame,
            float y, int side, float margin, out Vec3 spot)
        {
            spot = Vec3.Zero;
            float centreZ = float.NaN, edge = -1f;
            for (float x = 0f; x <= box.max.x - box.min.x; x += 0.5f)
            {
                var p = shipFrame.TransformToParent(new Vec3(x * side, y, 0f));
                if (!TryDeck(p, ship, ignore, _ceiling, box, shipFrame, out float z))
                {
                    if (!float.IsNaN(centreZ))
                        break; // off the ship
                    continue;
                }
                if (float.IsNaN(centreZ))
                    centreZ = z;
                if (Math.Abs(z - centreZ) <= 0.6f)
                    edge = x;
            }
            if (edge - margin < 0.5f)
                return false;
            var at = shipFrame.TransformToParent(new Vec3((edge - margin) * side, y, 0f));
            if (!TryDeck(at, ship, ignore, _ceiling, box, shipFrame, out float deck) || Math.Abs(deck - centreZ) > 0.6f)
                return false;
            spot = new Vec3(at.x, at.y, deck);
            return true;
        }

        // Any deck level (main deck, stern or bow platform), but flat 2.5 m fore and aft and 1.2 m inward: never on or next to stairs, hatches or a platform edge.
        private bool IsOnFlatDeck(Vec3 spot, WeakGameEntity ship, WeakGameEntity ignore, BoundingBox box, MatrixFrame shipFrame)
        {
            var along = Horizontal(shipFrame.rotation.f);
            var across = Horizontal(shipFrame.rotation.s);
            float inward = Vec3.DotProduct(spot - shipFrame.origin, across) > 0f ? -1.2f : 1.2f;
            foreach (var offset in new[] { along * 2.5f, along * -2.5f, along * 1.2f, along * -1.2f, across * inward })
            {
                if (!TryDeck(spot + offset, ship, ignore, _ceiling, box, shipFrame, out float z) || Math.Abs(z - spot.z) > 0.35f)
                    return false;
            }
            return true;
        }
        // Deck point on the centre line, if it is the open main deck (not a hatch, mast or cabin roof).
        private bool TryCentre(WeakGameEntity ship, WeakGameEntity ignore, BoundingBox box, MatrixFrame shipFrame, float y, out Vec3 spot)
        {
            spot = Vec3.Zero;
            var at = shipFrame.TransformToParent(new Vec3(0f, y, 0f));
            var left = shipFrame.TransformToParent(new Vec3(-1.5f, y, 0f));
            var right = shipFrame.TransformToParent(new Vec3(1.5f, y, 0f));
            if (!TryDeck(at, ship, ignore, _ceiling, box, shipFrame, out float z) ||
                !TryDeck(left, ship, ignore, _ceiling, box, shipFrame, out float zl) ||
                !TryDeck(right, ship, ignore, _ceiling, box, shipFrame, out float zr) ||
                Math.Abs(z - zl) > 0.6f || Math.Abs(z - zr) > 0.6f)
                return false;
            spot = new Vec3(at.x, at.y, z);
            return true;
        }
        private float _ceiling;

        // Deck height under a point, only if the ray lands on this ship.
        private bool TryDeck(Vec3 point, WeakGameEntity ship, WeakGameEntity ignore, float top, BoundingBox box, MatrixFrame shipFrame, out float z)
        {
            float bottom = shipFrame.origin.z + box.min.z - 1f;
            var from = new Vec3(point.x, point.y, top);
            var to = new Vec3(point.x, point.y, bottom);
            WeakGameEntity hit = WeakGameEntity.Invalid;
            z = 0f;
            if (!Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float distance, out Vec3 _, out hit, 0.05f,
                    BodyFlags.CommonCollisionExcludeFlagsForCombat))
                return false;
            if (!hit.IsValid || hit.Root != ship || (ignore.IsValid && IsUnder(hit, ignore)))
                return false;
            z = top - distance;
            return true;
        }
        private static bool IsUnder(WeakGameEntity entity, WeakGameEntity ancestor)
        {
            for (int i = 0; entity.IsValid && i < 12; i++, entity = entity.Parent)
                if (entity == ancestor)
                    return true;
            return false;
        }

        // Room to stand, turn all the way round and shoot: nothing of the ship above the engine, within its turning circle\n        // at body height (mast, rails, rigging posts) or in front of it.
        private bool IsClear(Vec3 spot, Vec3 outward, WeakGameEntity ship, bool ballista)
        {
            if (HitsShip(spot + Up * 0.8f, spot + Up * (ballista ? 3f : 6f), ship))
                return false;
            var muzzle = spot + Up * 1.6f;
            for (int i = 0; i < 12; i++)
            {
                var dir = outward;
                dir.RotateAboutZ(i * MathF.PI / 6f);
                if (HitsShip(muzzle, muzzle + dir * TurnRadius, ship))
                    return false;
            }
            return !HitsShip(muzzle + outward * 0.8f, muzzle + outward * 12f, ship);
        }

        private bool HitsShip(Vec3 from, Vec3 to, WeakGameEntity ship)
        {
            WeakGameEntity hit = WeakGameEntity.Invalid;
            return Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float _, out Vec3 _, out hit, 0.15f,
                       BodyFlags.CommonCollisionExcludeFlagsForCombat) && hit.IsValid && hit.Root == ship;
        }

        // Where the crew of the ship already works or walks: oars, helm, ladders, the original engine.
        private List<Vec3> Blockers(WeakGameEntity ship, RangedSiegeWeapon original)
        {
            var list = new List<Vec3>();
            foreach (var machine in Mission.MissionObjects.OfType<UsableMachine>())
            {
                if (!machine.GameEntity.IsValid || machine.GameEntity.Root != ship)
                    continue;
                list.Add(machine.GameEntity.GlobalPosition);
                if (machine.StandingPoints != null)
                    foreach (var point in machine.StandingPoints)
                        list.Add(point.GameEntity.GlobalPosition);
            }
            return list;
        }

        // Turns the engine so its shot (along -f) goes the given way.
        private static Mat3 Facing(Mat3 rotation, Vec3 direction)
        {
            var forward = Horizontal(-rotation.f);
            float yaw = (float)Math.Atan2(forward.x * direction.y - forward.y * direction.x, forward.x * direction.x + forward.y * direction.y);
            var test = rotation;
            test.RotateAboutUp(yaw);
            if (Horizontal(-test.f).AsVec2.DotProduct(direction.AsVec2) < 0.9f)
            {
                test = rotation;
                test.RotateAboutUp(-yaw);
            }
            return test;
        }

        private static string ShipName(MissionShip ship) => ship.ShipOrigin?.Name?.ToString() ?? ship.GameEntity.Name;

        private static Vec3 Horizontal(Vec3 direction)
        {
            direction.z = 0f;
            return direction.NormalizedCopy();
        }
    }
}
