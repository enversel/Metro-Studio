using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace MetroStudio
{
    /// <summary>
    /// Options page: ESC -> Options -> Mods -> Metro Studio.
    /// Labels come from Lang/*.json via <see cref="Localization"/>
    /// (keys "settings.*"). Defaults are the design values in
    /// docs/DESIGN.md; changing them only affects stations built
    /// afterwards.
    /// </summary>
    [FileLocation("ModsSettings/MetroStudio/settings")]
    [SettingsUIGroupOrder(GroupStation, GroupKeys, GroupCost)]
    [SettingsUIShowGroupName(GroupStation, GroupKeys, GroupCost)]
    [SettingsUIKeyboardAction(ActionRotateLeft, ActionType.Button, usages: new[] { "MetroStudio" })]
    [SettingsUIKeyboardAction(ActionRotateRight, ActionType.Button, usages: new[] { "MetroStudio" })]
    public class Setting : ModSetting
    {
        internal const float DefaultRotationStep = 2.5f;

        public const string TabGeneral = "General";
        public const string GroupStation = "Station";
        public const string GroupCost = "Cost";
        public const string GroupKeys = "Keys";
        public const string ActionRotateLeft = "MetroStudio.RotateLeft";
        public const string ActionRotateRight = "MetroStudio.RotateRight";

        public Setting(IMod mod) : base(mod)
        {
        }

        /// <summary>Maximum distance from an exit to its nearest platform, metres.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        [SettingsUISlider(min = 50, max = 500, step = 10, scalarMultiplier = 1)]
        public int ExitMaxDistance { get; set; } = 200;

        /// <summary>Depth of the first underground platform, metres below surface (negative).</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        [SettingsUISlider(min = -40, max = -10, step = 5, scalarMultiplier = 1)]
        public int DepthStart { get; set; } = -20;

        /// <summary>Vertical spacing between underground platform levels, metres.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        [SettingsUISlider(min = 10, max = 20, step = 5, scalarMultiplier = 1)]
        public int DepthStep { get; set; } = 10;

        /// <summary>Build only one untouched vanilla -20 m station as a diagnostic control.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        public bool VanillaB1Probe { get; set; }

        /// <summary>Use an unchanged named clone for the B1 comparison.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        public bool VanillaB1CloneProbe { get; set; }

        /// <summary>Opt-in ground service spur for new independent cores only.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        public bool ShaftUtilitySpur { get; set; }

        /// <summary>Q/E rotation step while placing, degrees.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        [SettingsUISlider(min = 0.5f, max = 45, step = 0.5f, scalarMultiplier = 1, unit = "floatSingleFraction")]
        public float RotationStep { get; set; } = DefaultRotationStep;

        [SettingsUIHidden]
        public bool RotationDefaultMigrated { get; set; }

        internal void MigrateRotationDefault()
        {
            if (RotationDefaultMigrated) return;
            if (RotationStep == 5f) RotationStep = DefaultRotationStep;
            RotationDefaultMigrated = true;
        }

        /// <summary>Maximum number of numbered exits per station.</summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        [SettingsUISlider(min = 1, max = 12, step = 1, scalarMultiplier = 1)]
        public int MaxExits { get; set; } = 12;

        /// <summary>
        /// Minimum horizontal clearance between the transfer shaft and
        /// any track, metres. The shaft position (geometric median of
        /// platform centres) is pushed out until this holds.
        /// </summary>
        [SettingsUISection(TabGeneral, GroupStation)]
        [SettingsUISlider(min = 0, max = 20, step = 1, scalarMultiplier = 1)]
        public int ShaftClearance { get; set; } = 8;

        /// <summary>Rotate platform counter-clockwise while placing (hold to repeat).</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.Q, ActionRotateLeft)]
        [SettingsUISection(TabGeneral, GroupKeys)]
        public ProxyBinding RotateLeftKey { get; set; }

        /// <summary>Rotate platform clockwise while placing (hold to repeat).</summary>
        [SettingsUIKeyboardBinding(BindingKeyboard.E, ActionRotateRight)]
        [SettingsUISection(TabGeneral, GroupKeys)]
        public ProxyBinding RotateRightKey { get; set; }

        /// <summary>Construction cost multiplier, percent (100 = design cost).</summary>
        [SettingsUISection(TabGeneral, GroupCost)]
        [SettingsUISlider(min = 0, max = 300, step = 10, scalarMultiplier = 1)]
        public int CostMultiplierPercent { get; set; } = 100;

        public override void SetDefaults()
        {
            ExitMaxDistance = 200;
            DepthStart = -20;
            DepthStep = 10;
            VanillaB1Probe = false;
            VanillaB1CloneProbe = false;
            ShaftUtilitySpur = false;
            RotationStep = DefaultRotationStep;
            RotationDefaultMigrated = true;
            MaxExits = 12;
            ShaftClearance = 8;
            CostMultiplierPercent = 100;
        }
    }
}
