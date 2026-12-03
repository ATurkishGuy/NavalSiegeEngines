using System;
using System.IO;
using System.Runtime.CompilerServices;
using NavalDLC.Missions.MissionLogics;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ComponentInterfaces;
using Path = System.IO.Path;

namespace NavalSiegeEngines
{
    public class SubModule : MBSubModuleBase
    {
        private static readonly string LogPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(typeof(SubModule).Assembly.Location), "..", "..", "NavalSiegeEngines.log"));

        internal static void Log(string message)
        {
            try
            {
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Per-candidate placement detail: NSE_DEBUG=1.
        internal static readonly bool DebugEnabled = Environment.GetEnvironmentVariable("NSE_DEBUG") == "1";

        internal static void Debug(string message)
        {
            if (DebugEnabled)
                Log(message);
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1024 * 1024)
                    File.Delete(LogPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            NavalSettings.LoadEditable();
            try
            {
                TaleWorlds.MountAndBlade.Module.CurrentModule.AddInitialStateOption(new InitialStateOption(
                    "NavalSiegeEnginesSettings", new TaleWorlds.Localization.TextObject("Naval Siege Settings"), 9991,
                    SettingsScreen.Open, () => (false, null)));
            }
            catch (Exception e) { Log("ERROR adding main menu button: " + e.Message); }
        }

        // Ctrl+F10 opens the settings window on the campaign map (Ctrl+F9 belongs to Siege Engine Multiplier).
        private static bool _hotkeyDown;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        // Game window has focus (GameFocused() does not exist before v1.5).
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        private static bool GameFocused()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            try
            {
                bool down = (GetAsyncKeyState(0x79) & 0x8000) != 0 && (GetAsyncKeyState(0x11) & 0x8000) != 0; // F10 + Ctrl
                bool pressed = down && !_hotkeyDown;
                _hotkeyDown = down;
                if (pressed && GameFocused() && Mission.Current == null &&
                    GameStateManager.Current?.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)
                    SettingsScreen.Open();
            }
            catch (Exception e) { Log("ERROR opening settings: " + e.Message); }
        }

        private static bool _menuRegistered;

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (_menuRegistered)
                return;
            _menuRegistered = true;
            try { NavalSettings.RegisterMcm(); }
            catch (Exception e) { Log("ERROR settings menu: " + e); }
        }

        // Ship hull damage from engine shots goes through this model; wrap whatever model is active.
        protected override void OnGameStart(Game game, IGameStarter starter)
        {
            base.OnGameStart(game, starter);
            try
            {
                if (System.Linq.Enumerable.Any(starter.Models, m => m is MissionSiegeEngineCalculationModel))
                    starter.AddModel<MissionSiegeEngineCalculationModel>(new HullDamageModel());
                if (starter is TaleWorlds.CampaignSystem.CampaignGameStarter &&
                    System.Linq.Enumerable.Any(starter.Models, m => m is TaleWorlds.CampaignSystem.ComponentInterfaces.CampaignShipDamageModel))
                    starter.AddModel<TaleWorlds.CampaignSystem.ComponentInterfaces.CampaignShipDamageModel>(new ShipHullDamageModel());
            }
            catch (Exception e) { Log("ERROR adding hull damage model: " + e.Message); }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            if (GameNetwork.IsSessionActive || mission.GetMissionBehavior<NavalShipsLogic>() == null)
                return;
            NavalSettings.Reload();
            mission.AddMissionBehavior(new ShipEngineCloner());
            if (NavalSettings.Current.ChangesDamage)
                mission.AddMissionBehavior(new SiegeDamage());
            // In the campaign ShipHullDamageModel does this exactly; Custom Battle has no such model.
            if (TaleWorlds.CampaignSystem.Campaign.Current == null && Math.Abs(NavalSettings.Current.ShipHealthFactor - 1f) > 0.001f)
                mission.AddMissionBehavior(new ShipHealthKeeper());
        }
    }

    internal sealed class HullDamageModel : MissionSiegeEngineCalculationModel
    {
        public override float CalculateReloadSpeed(Agent userAgent, float baseSpeed) => BaseModel.CalculateReloadSpeed(userAgent, baseSpeed);

        // Ammo setting: the game's count (from the weapon's current ammo, plus captain perks) times the setting.
        // That count starts from the weapon's current ammo, so the unscaled result is kept per weapon:
        // asking again, or for a copy of the engine, never scales twice.
        private static readonly ConditionalWeakTable<RangedSiegeWeapon, StrongBox<int>> BaseAmmo = new ConditionalWeakTable<RangedSiegeWeapon, StrongBox<int>>();

        public override int CalculateShipSiegeWeaponAmmoCount(IShipOrigin shipOrigin, Agent captain, RangedSiegeWeapon weapon)
        {
            if (!BaseAmmo.TryGetValue(weapon, out var unscaled))
            {
                unscaled = new StrongBox<int>(BaseModel.CalculateShipSiegeWeaponAmmoCount(shipOrigin, captain, weapon));
                BaseAmmo.Add(weapon, unscaled);
            }
            return ScaledAmmo(weapon, unscaled.Value);
        }

        internal static bool TryGetBaseAmmo(RangedSiegeWeapon weapon, out int ammo)
        {
            ammo = BaseAmmo.TryGetValue(weapon, out var unscaled) ? unscaled.Value : 0;
            return ammo > 0;
        }

        internal static int ScaledAmmo(RangedSiegeWeapon weapon, int unscaled)
        {
            int ammo = Math.Max(1, (int)Math.Round(unscaled * NavalSettings.Current.AmmoFactor(weapon)));
            if (weapon.StartingAmmoCount < ammo + 1)
                weapon.StartingAmmoCount = ammo + 1; // the ammo rack shows (start - left) bolts used: keep it from going negative
            SubModule.Debug($"  ammo {weapon.GameEntity.Name} #{weapon.Id.Id}: {unscaled} x{NavalSettings.Current.AmmoFactor(weapon):0.##} = {ammo}");
            return ammo;
        }

        public override int CalculateDamage(Agent attackerAgent, float baseDamage)
        {
            int damage = BaseModel.CalculateDamage(attackerAgent, baseDamage);
            float factor = SiegeDamage.HullFactor(attackerAgent);
            return factor == 1f ? damage : (int)Math.Round(damage * factor);
        }
    }
}
