namespace NavalSiegeEngines
{
    // Labels and limits shared by the in-game settings window and the optional MCM page.
    internal static class SettingsCatalog
    {
        private const string Health = "1. Health (100% = normal)";
        private const string Damage = "2. Damage (100% = normal)";
        private const string Ammo = "3. Ammo (100% = normal)";
        private const string Step = "Used when Preset is Custom. Steps: 25% to 1000%. ";
        private const string Slider = "Used when Preset is Custom. ";

        // Order here is the order on screen. Min -1 = health/damage preset, -2 = ammo preset, -3 = ammo amount (fixed steps). Percent values: 100 = normal game.
        internal static readonly (string Field, string Group, string Label, int Min, int Max, string Hint)[] Items =
        {
            ("HealthPreset", Health, "Preset", -1, 0, "Sets every health value below at once, like a graphics preset. Custom uses the sliders."),
            ("ShipHealthPercent", Health, "Ships", 10, 2000, Slider + "Hull health of every ship, both sides. 200% = a ship takes twice as much damage to sink."),
            ("BallistaHealthPercent", Health, "Ship ballistas", 10, 2000, Slider + "Every ballista on a ship (fire, heavy and multi ballistas too), both sides."),
            ("DamagePreset", Damage, "Preset", -1, 0, "Sets every damage value below at once, like a graphics preset. Custom uses the sliders."),
            ("BallistaDamagePercent", Damage, "Ballista damage", 10, 2000, Slider + "How hard ship ballista shots hit ships, engines and soldiers."),
            ("AmmoPreset", Ammo, "Preset", -2, 0, "Sets every ammo value below at once. Custom uses the values below."),
            ("BallistaAmmoPercent", Ammo, "Ballista", -3, 0, Step + "Shots of each plain ship ballista. Every engine, the added copies too, has its own ammo."),
            ("FireBallistaAmmoPercent", Ammo, "Fire ballista", -3, 0, Step + "Shots of each fire ballista, each with its own ammo."),
            ("StoneBallistaAmmoPercent", Ammo, "Heavy stone ballista", -3, 0, Step + "Shots of each heavy stone-throwing ship ballista, each with its own ammo."),
            ("FirePotBallistaAmmoPercent", Ammo, "Heavy fire pot ballista", -3, 0, Step + "Shots of each heavy fire pot (explosive) ship ballista, each with its own ammo."),
            ("IronBallistaAmmoPercent", Ammo, "Heavy iron ballista", -3, 0, Step + "Shots of each heavy iron-bolt ship ballista, each with its own ammo."),
            ("MultiStoneBallistaAmmoPercent", Ammo, "Multi stone ballista", -3, 0, Step + "Shots of each multi-shot stone ballista, each with its own ammo."),
            ("MultiFireBallistaAmmoPercent", Ammo, "Multi fire ballista", -3, 0, Step + "Shots of each multi-shot fire ballista, each with its own ammo."),
        };
    }
}
