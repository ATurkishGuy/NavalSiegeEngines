using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace NavalSiegeEngines
{
    // Scales the damage of ship engine projectiles (ballista bolts, stones, fire pots) after each hit:
    // engines and ship parts lose the extra hit points (or get the reduction back); troops likewise.
    // Ship hulls are scaled through HullDamageModel instead.
    // A hit that already destroyed something or killed a soldier cannot be undone by a reduction.
    internal sealed class SiegeDamage : MissionLogic
    {
        private readonly Dictionary<string, RangedSiegeWeapon> _ammo = new Dictionary<string, RangedSiegeWeapon>(StringComparer.Ordinal);
        private readonly HashSet<DestructableComponent> _hooked = new HashSet<DestructableComponent>();
        private readonly List<(DestructableComponent Target, Agent Attacker, MissionWeapon Weapon, ScriptComponentBehavior Script, int Extra)> _pending =
            new List<(DestructableComponent, Agent, MissionWeapon, ScriptComponentBehavior, int)>();
        private float _nextScan;
        private RangedSiegeWeapon[] _engines = new RangedSiegeWeapon[0]; // refreshed in the tick, never enumerated from game lists inside a hit
        private bool _broken;
        private bool _applying;
        private readonly List<(Agent Agent, Agent Attacker, float Extra)> _pendingTroops = new List<(Agent, Agent, float)>();
        private int _structureHits, _troopHits;
        private static SiegeDamage _active;
        private readonly Dictionary<Agent, RangedSiegeWeapon> _lastPilot = new Dictionary<Agent, RangedSiegeWeapon>(); // who crewed which engine, for shots that land after he left it

        public override void OnBehaviorInitialize() => _active = this;

        public override void OnRemoveBehavior()
        {
            if (_active == this)
                _active = null;
            base.OnRemoveBehavior();
        }

        // Damage factor for a ship hull hit by an engine shot (see HullDamageModel). 1 when unknown.
        internal static float HullFactor(Agent attacker)
        {
            var self = _active;
            if (self == null || self._broken || attacker == null)
                return 1f;
            foreach (var w in self._engines)
                if (w.PilotAgent == attacker)
                    return NavalSettings.Current.DamageFactor(w);
            return self._lastPilot.TryGetValue(attacker, out var last) ? NavalSettings.Current.DamageFactor(last) : 1f;
        }
        private float _nextReport = 30f;

        // Which engine fired: the crew member who shot it, else the engine script, else the ammo type. 1 = unknown or not siege ammo.
        private float FactorFor(Agent attacker, ScriptComponentBehavior script, in MissionWeapon weapon)
        {
            if (weapon.IsEmpty)
                return 1f;
            var engine = script as RangedSiegeWeapon;
            if (engine == null && attacker != null)
                foreach (var w in _engines)
                    if (w.PilotAgent == attacker) { engine = w; break; }
            if (engine == null && weapon.Item != null)
                _ammo.TryGetValue(weapon.Item.StringId, out engine);
            if (engine == null)
                return 1f;
            if (weapon.Item != null && !_ammo.ContainsKey(weapon.Item.StringId) && !IsSiegeClass(weapon))
                return 1f; // the crew member hit something with his own weapon, not the engine
            return NavalSettings.Current.DamageFactor(engine);
        }

        private static bool IsSiegeClass(in MissionWeapon weapon)
        {
            var cls = weapon.CurrentUsageItem?.WeaponClass;
            return cls == WeaponClass.Boulder || cls == WeaponClass.BallistaBoulder || cls == WeaponClass.BallistaStone;
        }

        public override void OnMissionTick(float dt)
        {
            if (_pending.Count > 0)
                ApplyPending();
            if (_pendingTroops.Count > 0)
                ApplyPendingTroops();
            if (SubModule.DebugEnabled && Mission.CurrentTime >= _nextReport && (_structureHits > 0 || _troopHits > 0))
            {
                _nextReport = Mission.CurrentTime + 30f;
                SubModule.Log($"engine damage t={Mission.CurrentTime:0}: adjusted {_structureHits} structure hits, {_troopHits} soldier hits");
            }
            if (Mission.CurrentTime < _nextScan)
                return;
            _engines = Mission.ActiveMissionObjects.OfType<RangedSiegeWeapon>().ToArray();
            foreach (var w in _engines)
                if (w.PilotAgent != null)
                    _lastPilot[w.PilotAgent] = w;
            _nextScan = Mission.CurrentTime + 2f;
            try
            {
                foreach (var weapon in Mission.MissionObjects.OfType<RangedSiegeWeapon>())
                    if (!string.IsNullOrEmpty(weapon.MissileItemID) && !_ammo.ContainsKey(weapon.MissileItemID))
                        _ammo[weapon.MissileItemID] = weapon;
                int before = _hooked.Count;
                foreach (var target in Mission.MissionObjects.OfType<DestructableComponent>())
                    if (_hooked.Add(target))
                        target.OnHitTaken += OnStructureHit;
                if (_hooked.Count != before)
                    SubModule.Debug($"siege damage: watching {_hooked.Count} destructible parts, ammo [{string.Join(", ", _ammo.Keys)}]");
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR siege damage scan (disabled): " + e.Message);
                _nextScan = float.MaxValue;
            }
        }

        private void ApplyPending()
        {
            var hits = _pending.ToArray();
            _pending.Clear();
            _applying = true;
            try
            {
                foreach (var hit in hits)
                {
                    if (hit.Target.IsDestroyed || hit.Target.IsDisabled || !hit.Target.GameEntity.IsValid)
                        continue;
                    var frame = hit.Target.GameEntity.GetGlobalFrame();
                    hit.Target.TriggerOnHit(hit.Attacker != null && hit.Attacker.IsActive() ? hit.Attacker : null,
                        hit.Extra, frame.origin, frame.rotation.f, hit.Weapon, -1, hit.Script);
                }
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR extra siege damage (disabled): " + e.Message);
                _nextScan = float.MaxValue;
                foreach (var target in _hooked)
                    target.OnHitTaken -= OnStructureHit;
                _hooked.Clear();
            }
            finally { _applying = false; }
        }

        private void ApplyPendingTroops()
        {
            var hits = _pendingTroops.ToArray();
            _pendingTroops.Clear();
            foreach (var hit in hits)
            {
                if (!hit.Agent.IsActive())
                    continue;
                if (hit.Agent.Health > hit.Extra)
                {
                    hit.Agent.Health -= hit.Extra;
                    continue;
                }
                // A fresh blow like the game's own scripted kills; reusing the projectile's blow crashes the engine.
                var killing = new Blow(hit.Attacker != null && hit.Attacker.IsActive() ? hit.Attacker.Index : -1);
                killing.WeaponRecord.FillAsMeleeBlow(null, null, -1, 0);
                killing.DamageType = DamageTypes.Blunt;
                killing.BaseMagnitude = hit.Extra;
                killing.InflictedDamage = (int)Math.Ceiling(hit.Extra);
                killing.GlobalPosition = hit.Agent.Position;
                killing.DamagedPercentage = 1f;
                killing.DamageCalculated = true;
                hit.Agent.Die(killing);
            }
        }

        private void OnStructureHit(DestructableComponent target, Agent attacker, in MissionWeapon weapon,
            ScriptComponentBehavior attackerScript, int damage)
        {
            if (_applying || _broken || damage <= 0 || target.IsDestroyed)
                return;
            try { StructureHit(target, attacker, weapon, attackerScript, damage); }
            catch (Exception e) { Disable("structure hit", e); }
        }

        private void Disable(string where, Exception e)
        {
            _broken = true;
            SubModule.Log($"ERROR siege damage ({where}), damage scaling off for this battle: {e}");
        }

        private void StructureHit(DestructableComponent target, Agent attacker, in MissionWeapon weapon,
            ScriptComponentBehavior attackerScript, int damage)
        {
            float factor = FactorFor(attacker, attackerScript, weapon);
            if (Math.Abs(factor - 1f) < 0.001f)
                return;
            _structureHits++;
            if (factor > 1f)
            {
                int extra = (int)Math.Round(damage * (factor - 1f));
                // Applied on the next tick: hitting again inside the engine's own hit handling can crash it.
                if (extra > 0)
                    _pending.Add((target, attacker, weapon, attackerScript, extra));
            }
            else
            {
                target.HitPoint = Math.Min(target.MaxHitPoint, target.HitPoint + damage * (1f - factor));
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon,
            in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (_broken || affectedAgent == null || blow.InflictedDamage <= 0)
                return;
            try { AgentHit(affectedAgent, affectorAgent, affectorWeapon, blow.InflictedDamage); }
            catch (Exception e) { Disable("soldier hit", e); }
        }

        private void AgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, int inflicted)
        {
            float factor = FactorFor(affectorAgent, null, affectorWeapon);
            if (Math.Abs(factor - 1f) < 0.001f)
                return;
            _troopHits++;
            if (factor < 1f)
            {
                if (affectedAgent.IsActive())
                    affectedAgent.Health = Math.Min(affectedAgent.HealthLimit,
                        affectedAgent.Health + inflicted * (1f - factor));
                return;
            }
            if (affectedAgent.IsActive())
                _pendingTroops.Add((affectedAgent, affectorAgent, inflicted * (factor - 1f)));
        }
    }
}
