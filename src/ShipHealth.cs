using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.MountAndBlade;

namespace NavalSiegeEngines
{
    // Ship health setting, campaign: every hull hit in a sea battle goes through this model, so dividing the
    // damage by the factor is the same as multiplying the ship's health. Map damage (storms, wear) is untouched.
    internal sealed class ShipHullDamageModel : CampaignShipDamageModel
    {
        public override int GetHourlyShipDamage(MobileParty owner, Ship ship) => BaseModel.GetHourlyShipDamage(owner, ship);

        public override float GetEstimatedSafeSailDuration(MobileParty mobileParty) => BaseModel.GetEstimatedSafeSailDuration(mobileParty);

        public override float GetShipDamage(Ship ship, Ship rammingShip, float rawDamage)
        {
            float damage = BaseModel.GetShipDamage(ship, rammingShip, rawDamage);
            return Mission.Current?.GetMissionBehavior<NavalShipsLogic>() != null ? damage / NavalSettings.Current.ShipHealthFactor : damage;
        }
    }

    // Ship health setting, Custom Battle (no campaign model): gives back part of each loss right after it happens,
    // or takes the rest when the setting is below 100%.
    // shortcut: a single hit bigger than the ship's remaining health still sinks it at once; good enough outside the campaign.
    internal sealed class ShipHealthKeeper : MissionLogic
    {
        private readonly Dictionary<MissionShip, float> _last = new Dictionary<MissionShip, float>();
        private bool _broken;

        public override void OnMissionTick(float dt)
        {
            if (_broken)
                return;
            float factor = NavalSettings.Current.ShipHealthFactor;
            try
            {
                foreach (var ship in Mission.MissionObjects.OfType<MissionShip>())
                {
                    float hp = ship.HitPoints;
                    if (!_last.TryGetValue(ship, out float before) || hp >= before || hp <= 0f || ship.IsSunk)
                    {
                        _last[ship] = hp;
                        continue;
                    }
                    float lost = before - hp;
                    if (factor > 1f)
                        SetHitPoints(ship, hp + lost * (1f - 1f / factor));
                    else
                        ship.DealDamage(lost * (1f / factor - 1f), null, out _, out _, out _, out _);
                    _last[ship] = ship.HitPoints;
                }
            }
            catch (Exception e)
            {
                _broken = true;
                SubModule.Log("ERROR ship health (off for this battle): " + e.Message);
            }
        }

        private static void SetHitPoints(MissionShip ship, float value)
        {
            var setter = ship.ShipOrigin.GetType().GetProperty("HitPoints", BindingFlags.Instance | BindingFlags.Public)?.GetSetMethod();
            if (setter == null)
                throw new InvalidOperationException("ship hit points cannot be set for " + ship.ShipOrigin.GetType().Name);
            setter.Invoke(ship.ShipOrigin, new object[] { Math.Min(value, ship.MaxHealth) });
        }
    }
}
