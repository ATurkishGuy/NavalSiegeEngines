using System;
using System.Linq;
using System.Reflection;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace NavalSiegeEngines
{
    // "Naval Siege Settings" window: opened from the main menu button or Ctrl+F10 on the campaign map.
    internal sealed class SettingsScreen : ScreenBase
    {
        private GauntletLayer _layer;
        private SettingsVM _vm;

        internal static void Open()
        {
            if (ScreenManager.TopScreen is SettingsScreen)
                return;
            ScreenManager.PushScreen(new SettingsScreen());
        }

        protected override void OnInitialize()
        {
            base.OnInitialize();
            _vm = new SettingsVM(Close);
            _layer = new GauntletLayer("NavalSiegeEngines.Settings", 4000);
            _layer.LoadMovie("NavalSiegeSettings", _vm);
            _layer.InputRestrictions.SetInputRestrictions();
            _layer.IsFocusLayer = true;
            AddLayer(_layer);
            ScreenManager.TrySetFocus(_layer);
        }

        protected override void OnFrameTick(float dt)
        {
            base.OnFrameTick(dt);
            if (Input.IsKeyReleased(InputKey.Escape))
                _vm.ExecuteCancel();
        }

        private void Close()
        {
            if (ScreenManager.TopScreen == this)
                ScreenManager.PopScreen();
        }

        protected override void OnFinalize()
        {
            if (_layer != null)
            {
                _layer.IsFocusLayer = false;
                ScreenManager.TryLoseFocus(_layer);
                RemoveLayer(_layer);
            }
            _vm?.OnFinalize();
            base.OnFinalize();
        }
    }

    public sealed class SettingsVM : ViewModel
    {
        private readonly Action _close;
        private NavalSettings _edit;

        internal SettingsVM(Action close)
        {
            _close = close;
            _edit = NavalSettings.Editable.Copy();
            Rows = new MBBindingList<SettingRowVM>();
            Build();
        }

        [DataSourceProperty] public string Title => "Naval Siege Engines";
        [DataSourceProperty] public string Subtitle => "Changes apply from the next sea battle.";
        [DataSourceProperty] public string DoneText => "Save";
        [DataSourceProperty] public string CancelText => "Cancel";
        [DataSourceProperty] public string ResetText => "Defaults";
        [DataSourceProperty] public MBBindingList<SettingRowVM> Rows { get; }

        private void Build()
        {
            Rows.Clear();
            string group = null;
            foreach (var item in SettingsCatalog.Items)
            {
                if (item.Group != group)
                {
                    group = item.Group;
                    Rows.Add(SettingRowVM.Header(group.Substring(group.IndexOf(' ') + 1)));
                }
                Rows.Add(new SettingRowVM(item, () => _edit, OnChanged));
            }
        }

        // Graphics-preset behaviour: a preset sets its sliders, moving one of those sliders switches to Custom.
        private void OnChanged(string field)
        {
            if (field.EndsWith("Preset"))
                _edit.ApplyPreset(field);
            else if (field.EndsWith("HealthPercent"))
                _edit.HealthPreset = 0;
            else if (field.EndsWith("DamagePercent"))
                _edit.DamagePreset = 0;
            else if (field.EndsWith("AmmoPercent"))
                _edit.AmmoPreset = 0;
            foreach (var row in Rows)
                row.Refresh();
        }

        public void ExecuteDone()
        {
            NavalSettings.Save(_edit);
            _close();
        }

        public void ExecuteCancel() => _close();

        public void ExecuteReset()
        {
            _edit = new NavalSettings();
            foreach (var row in Rows)
                row.Refresh();
        }
    }

    public sealed class SettingRowVM : ViewModel
    {
        private readonly FieldInfo _field;
        private readonly Func<NavalSettings> _target;
        private readonly Action<string> _changed;
        private readonly int _min, _max;
        private readonly string _suffix;

        private SettingRowVM(string header)
        {
            Name = header;
            IsHeader = true;
        }

        internal static SettingRowVM Header(string text) => new SettingRowVM(text);

        internal SettingRowVM((string Field, string Group, string Label, int Min, int Max, string Hint) item,
            Func<NavalSettings> target, Action<string> changed)
        {
            _field = typeof(NavalSettings).GetField(item.Field, BindingFlags.Instance | BindingFlags.NonPublic);
            _target = target;
            _changed = changed;
            _min = item.Min;
            _max = item.Max;
            Name = item.Label;
            Description = item.Hint;
            IsToggle = _field.FieldType == typeof(bool);
            IsPreset = item.Min < 0;
            IsSlider = !IsToggle && !IsPreset;
            _suffix = item.Field.EndsWith("Percent") ? "%" : item.Field.EndsWith("Multiplier") ? "x" : "";
        }

        [DataSourceProperty] public string Name { get; }
        [DataSourceProperty] public string Description { get; } = "";
        [DataSourceProperty] public bool IsHeader { get; }
        [DataSourceProperty] public bool IsToggle { get; }
        [DataSourceProperty] public bool IsSlider { get; }
        [DataSourceProperty] public bool IsPreset { get; }
        [DataSourceProperty] public int Min => _min;
        [DataSourceProperty] public int Max => _max;

        private object Raw => _field?.GetValue(_target());

        [DataSourceProperty]
        public bool BoolValue
        {
            get => IsToggle && (bool)Raw;
            set
            {
                if (!IsToggle || value == BoolValue)
                    return;
                _field.SetValue(_target(), value);
                _changed(_field.Name);
            }
        }

        [DataSourceProperty]
        public int IntValue
        {
            get => IsSlider ? (int)Raw : 0;
            set
            {
                value = Math.Max(_min, Math.Min(_max, value));
                if (!IsSlider || value == IntValue)
                    return;
                _field.SetValue(_target(), value);
                _changed(_field.Name);
            }
        }

        [DataSourceProperty]
        public string ValueText => IsSlider
            ? (IntValue == 0 && _min == 0 ? "No limit" : IntValue + _suffix)
            : IsPreset ? Choices[Math.Max(0, Math.Min(Choices.Length - 1, NavalSettings.ToIndex(_min, (int)Raw)))] : "";

        private string[] Choices => NavalSettings.Choices(_min);

        public void ExecutePrevious() => StepPreset(-1);
        public void ExecuteNext() => StepPreset(1);

        private void StepPreset(int step)
        {
            if (!IsPreset)
                return;
            int count = Choices.Length;
            _field.SetValue(_target(), NavalSettings.FromIndex(_min, ((NavalSettings.ToIndex(_min, (int)Raw) + step) % count + count) % count));
            _changed(_field.Name);
        }

        internal void Refresh()
        {
            if (IsHeader)
                return;
            OnPropertyChanged(nameof(BoolValue));
            OnPropertyChanged(nameof(IntValue));
            OnPropertyChanged(nameof(ValueText));
        }
    }
}
