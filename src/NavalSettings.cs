using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.MountAndBlade;

namespace NavalSiegeEngines
{
    // Health and damage settings, read at the start of every sea battle.
    internal sealed class NavalSettings
    {
        // Extra copies of the ship's own engine by ship size (fixed, not a setting). The game only fits ballistas.
        internal static int ExtraCopies(TaleWorlds.Core.ShipHull.ShipType size) =>
            size == TaleWorlds.Core.ShipHull.ShipType.Light ? 3 : size == TaleWorlds.Core.ShipHull.ShipType.Medium ? 6 : 12;

        // Presets work like graphics presets: anything but Custom (0) overrides the sliders of its group.
        internal static readonly string[] PresetNames =
            { "Custom", "Half (50%)", "Normal (100%)", "Stronger (150%)", "Double (200%)", "Triple (300%)", "Five times (500%)" };
        private static readonly int[] PresetValues = { 0, 50, 100, 150, 200, 300, 500 };

        // Ammo only comes in these steps (percent of the normal count). The ammo preset is Custom (0) or one of them.
        internal static readonly int[] AmmoSteps = { 25, 50, 75, 100, 150, 200, 300, 400, 500, 600, 700, 800, 900, 1000 };
        private static readonly string[] AmmoStepNames = AmmoSteps.Select(s => s + "%").ToArray();
        private static readonly string[] AmmoPresetNames = new[] { "Custom" }.Concat(AmmoStepNames).ToArray();

        // Stepper rows in the settings window: Min -1 = health/damage preset, -2 = ammo preset, -3 = one ammo amount.
        internal static string[] Choices(int kind) => kind == -1 ? PresetNames : kind == -2 ? AmmoPresetNames : AmmoStepNames;
        internal static int ToIndex(int kind, int raw) => kind == -3 ? Math.Max(0, Array.IndexOf(AmmoSteps, raw)) : raw;
        internal static int FromIndex(int kind, int index) => kind == -3 ? AmmoSteps[index] : index;

        // Hit points in percent (100 = normal game).
        internal int HealthPreset = 0;
        internal int ShipHealthPercent = 100;
        internal int BallistaHealthPercent = 100;

        // Damage of each engine's shots in percent (100 = normal game): ships, engines and soldiers.
        internal int DamagePreset = 0;
        internal int BallistaDamagePercent = 100;

        // Ammo of each kind of ship ballista in percent (100 = normal game), each engine and each copy counted on its own.
        internal int AmmoPreset = 0;
        internal int BallistaAmmoPercent = 100;
        internal int FireBallistaAmmoPercent = 100;
        internal int StoneBallistaAmmoPercent = 100;
        internal int FirePotBallistaAmmoPercent = 100;
        internal int IronBallistaAmmoPercent = 100;
        internal int MultiStoneBallistaAmmoPercent = 100;
        internal int MultiFireBallistaAmmoPercent = 100;

        internal static NavalSettings Current { get; private set; } = new NavalSettings();

        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "Configs", "NavalSiegeEngines.txt");

        internal float HealthFactor(RangedSiegeWeapon weapon) => Percent(BallistaHealthPercent); // ships only carry ballistas

        internal float ShipHealthFactor => Percent(ShipHealthPercent);

        internal float DamageFactor(RangedSiegeWeapon weapon) => Percent(BallistaDamagePercent);

        internal bool ChangesDamage => BallistaDamagePercent != 100;

        // The ship's engine kind is its entity name, one per fore slot piece (ship_upgrade_pieces.xml).
        // An engine not in this list (another mod, a future patch) keeps its normal ammo.
        private static readonly Dictionary<string, string> AmmoFieldOfEngine = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ballista_c", nameof(BallistaAmmoPercent) },                     // fore_ballista
            { "ballista_c_fire", nameof(FireBallistaAmmoPercent) },            // fore_ballista_fire
            { "ballista_c_stone", nameof(StoneBallistaAmmoPercent) },          // fore_heavy_ballista_stone
            { "ballista_c_explosive", nameof(FirePotBallistaAmmoPercent) },    // fore_heavy_ballista_pot
            { "ballista_c_iron", nameof(IronBallistaAmmoPercent) },            // fore_heavy_ballista_iron
            { "ballista_c_grapeshot", nameof(MultiStoneBallistaAmmoPercent) }, // fore_multi_ballista_stone
            { "ballista_c_grapeshot_fire", nameof(MultiFireBallistaAmmoPercent) }, // fore_multi_ballista_fire
        };

        internal float AmmoFactor(RangedSiegeWeapon weapon)
        {
            if (!AmmoFieldOfEngine.TryGetValue(weapon.GameEntity.Name ?? "", out string field))
                return 1f;
            return SnapAmmo((int)typeof(NavalSettings).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(this)) / 100f;
        }

        private static int SnapAmmo(int percent) => AmmoSteps.OrderBy(s => Math.Abs(s - percent)).First();

        private static float Percent(int value) => Clamp(value, 10, 2000) / 100f;

        // A preset (anything but Custom) sets every slider of its group.
        internal void ApplyPreset(string presetField)
        {
            if (presetField == nameof(AmmoPreset))
            {
                if (AmmoPreset > 0)
                    foreach (var ammo in Fields().Where(f => f.Name.EndsWith("AmmoPercent")))
                        ammo.SetValue(this, AmmoSteps[Clamp(AmmoPreset, 1, AmmoSteps.Length) - 1]);
                return;
            }
            bool health = presetField == nameof(HealthPreset);
            int value = PresetValue(health ? HealthPreset : DamagePreset);
            if (value <= 0)
                return;
            foreach (var field in Fields().Where(f => f.Name.EndsWith(health ? "HealthPercent" : "DamagePercent")))
                field.SetValue(this, value);
        }

        private static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

        // The settings file is the one source of truth. The in-game window and the MCM page
        // both edit Editable and save it to the file; battles read the file when they start.
        internal static NavalSettings Editable { get; private set; } = new NavalSettings();
        private static bool _mcmRegistering;

        internal static void LoadEditable()
        {
            var settings = new NavalSettings();
            try
            {
                if (!TryReadFile(settings))
                    WriteFile(settings);
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR reading settings, using defaults: " + e.Message);
                settings = new NavalSettings();
            }
            Editable = settings;
        }

        internal static void Save(NavalSettings settings)
        {
            Editable = settings.Copy();
            WriteFile(Editable);
        }

        internal NavalSettings Copy()
        {
            var copy = new NavalSettings();
            foreach (var field in Fields())
                field.SetValue(copy, field.GetValue(this));
            return copy;
        }

        internal static int PresetValue(int preset) => PresetValues[Clamp(preset, 0, PresetValues.Length - 1)];

        // Called when a sea battle starts, so changes in the menu apply to the next battle.
        internal static void Reload()
        {
            LoadEditable();
            var settings = Editable.Copy();
            settings.ApplyPreset(nameof(HealthPreset));
            settings.ApplyPreset(nameof(DamagePreset));
            settings.ApplyPreset(nameof(AmmoPreset));
            Current = settings;
            SubModule.Log($"settings: {settings}");
        }

        // MCM is optional. Its page edits Editable directly and every change is written to the file.
        internal static void RegisterMcm()
        {
            if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "MCMv5"))
                return;
            try
            {
                _mcmRegistering = true;
                RegisterWithMcm();
                SubModule.Log("settings: also shown in MCM Mod Options");
            }
            catch (Exception e)
            {
                SubModule.Log("MCM page not available: " + e.Message);
            }
            finally
            {
                _mcmRegistering = false;
                LoadEditable(); // the file wins over values MCM restored from its own storage
            }
        }

        internal static void McmChanged()
        {
            if (!_mcmRegistering)
                WriteFile(Editable);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterWithMcm() => McmMenu.Register();

        private static IEnumerable<FieldInfo> Fields() =>
            typeof(NavalSettings).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool TryReadFile(NavalSettings settings)
        {
            if (!File.Exists(FilePath))
                return false;
            var fields = Fields().ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                int split = line.IndexOf('=');
                if (line.StartsWith("#") || split <= 0 || !fields.TryGetValue(line.Substring(0, split).Trim(), out var field))
                    continue;
                if (int.TryParse(line.Substring(split + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
                    field.SetValue(settings, field.Name.EndsWith("AmmoPercent") ? SnapAmmo(i) : i);
            }
            WriteFile(settings); // so settings added in newer versions appear in the file
            return true;
        }

        private static void WriteFile(NavalSettings settings)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var lines = new List<string>
                {
                    "# Naval Siege Engines settings. Easier: main menu > Naval Siege Settings, or Ctrl+F10 on the campaign map.",
                    "# ...HealthPercent / ...DamagePercent: 100 = normal game, 10 to 2000. Changes apply to the next sea battle.",
                    "# HealthPreset / DamagePreset: 0 = Custom (use the percent values), 1 = 50%, 2 = 100%, 3 = 150%, 4 = 200%, 5 = 300%, 6 = 500%.",
                    "# ...AmmoPercent: only 25, 50, 75, 100, 150, 200, 300 ... 1000. AmmoPreset: 0 = Custom, 1 = 25%, 2 = 50% ... 14 = 1000%."
                };
                lines.AddRange(Fields().Select(f => $"{f.Name} = {Convert.ToString(f.GetValue(settings), CultureInfo.InvariantCulture)}"));
                File.WriteAllLines(FilePath, lines);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public override string ToString() =>
            string.Join(", ", Fields().Select(f => $"{f.Name}={f.GetValue(this)}"));
    }
}
