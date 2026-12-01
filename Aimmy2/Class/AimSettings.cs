using System.Collections.Immutable;
using System.Globalization;
using Aimmy2.AILogic;
using InputLogic;

namespace Aimmy2.Class
{
    internal sealed class RuntimeSettings(
        ImmutableDictionary<string, dynamic> sliders,
        ImmutableDictionary<string, dynamic> toggles,
        ImmutableDictionary<string, dynamic> dropdowns,
        SensitivityCurve? curve = null)
    {
        internal ImmutableDictionary<string, dynamic> Sliders { get; } = sliders;
        internal ImmutableDictionary<string, dynamic> Toggles { get; } = toggles;
        internal ImmutableDictionary<string, dynamic> Dropdowns { get; } = dropdowns;

        public int ImageSize { get; } = int.Parse(Dropdown(dropdowns, "Image Size"), CultureInfo.InvariantCulture);
        public string ScreenCaptureMethod { get; } = Dropdown(dropdowns, "Screen Capture Method");
        public string DetectionAreaType { get; } = Dropdown(dropdowns, "Detection Area Type");
        public string TargetClass { get; } = Dropdown(dropdowns, "Target Class");
        public string PredictionMethod { get; } = Dropdown(dropdowns, "Prediction Method");
        public string AimingBoundariesAlignment { get; } = Dropdown(dropdowns, "Aiming Boundaries Alignment");
        public string TracerPosition { get; } = Dropdown(dropdowns, "Tracer Position");
        public string MovementPath { get; } = Dropdown(dropdowns, "Movement Path");
        public string MouseMovementMethod { get; } = Dropdown(dropdowns, "Mouse Movement Method");
        public double FovSize { get; } = Slider(sliders, "FOV Size");
        public float MinimumConfidence { get; } = (float)(Slider(sliders, "AI Minimum Confidence") / 100.0);
        public double StickyAimThreshold { get; } = Slider(sliders, "Sticky Aim Threshold");
        public double StickyAimGraceMs { get; } = Slider(sliders, "Sticky Aim Grace");
        public double StickyMaxMatchCost { get; } = BoundedSlider(sliders, "Lock Strictness", StickyAimSelector.DefaultMaxMatchCost, 1.2, 3.5);
        public double StickyRescueFloorRatio { get; } = BoundedSlider(sliders, "Lock Rescue Confidence", AimSettings.DefaultRescueRatio, .25, 1);
        public double NmsIouThreshold { get; } = BoundedSlider(sliders, "NMS IoU Threshold", PredictionFilter.DefaultNmsIou, .35, .75);
        public double OverlayOpacity { get; } = Slider(sliders, "Opacity");
        public double YOffset { get; } = Slider(sliders, "Y Offset (Up/Down)");
        public double XOffset { get; } = Slider(sliders, "X Offset (Left/Right)");
        public double YOffsetPercent { get; } = Slider(sliders, "Y Offset (%)");
        public double XOffsetPercent { get; } = Slider(sliders, "X Offset (%)");
        public int AutoTriggerDelayMilliseconds { get; } = (int)(Slider(sliders, "Auto Trigger Delay") * 1000);
        public int MouseJitter { get; } = (int)Slider(sliders, "Mouse Jitter");
        public double MouseSensitivity { get; } = Slider(sliders, "Mouse Sensitivity (+/-)");
        public bool CustomSensitivityCurve { get; } = Toggle(toggles, SensitivityCurve.ToggleKey);
        public SensitivityCurve SensitivityCurve { get; } = curve ??
            SensitivityCurve.Deserialize(sliders[SensitivityCurve.PointsKey] as string);
        public float FovRadius => Math.Clamp((float)FovSize, 1f, ImageSize) * .5f;
        public double KalmanLeadTime { get; } = Slider(sliders, "Kalman Lead Time");
        public double WiseTheFoxLeadTime { get; } = Slider(sliders, "WiseTheFox Lead Time");
        public double ShalloeLeadMultiplier { get; } = Slider(sliders, "Shalloe Lead Multiplier");
        public int AiFpsLimit { get; } = Math.Max(0, (int)Math.Round(Slider(sliders, "AI FPS Limit")));
        public bool AutoTrigger { get; } = Toggle(toggles, "Auto Trigger");
        public bool ConstantAiTracking { get; } = Toggle(toggles, "Constant AI Tracking");
        public bool SprayMode { get; } = Toggle(toggles, "Spray Mode");
        public bool CursorCheck { get; } = Toggle(toggles, "Cursor Check");
        public bool AimAssist { get; } = Toggle(toggles, "Aim Assist");
        public bool ShowDetectedPlayer { get; } = Toggle(toggles, "Show Detected Player");
        public bool ShowFov { get; } = Toggle(toggles, "FOV");
        public bool ShowAiConfidence { get; } = Toggle(toggles, "Show AI Confidence");
        public bool ShowTracers { get; } = Toggle(toggles, "Show Tracers");
        public bool UseXAxisPercentageAdjustment { get; } = Toggle(toggles, "X Axis Percentage Adjustment");
        public bool UseYAxisPercentageAdjustment { get; } = Toggle(toggles, "Y Axis Percentage Adjustment");
        public bool Predictions { get; } = Toggle(toggles, "Predictions");
        public bool StickyAim { get; } = Toggle(toggles, "Sticky Aim");
        public bool CollectDataWhilePlaying { get; } = Toggle(toggles, "Collect Data While Playing");
        public bool AutoLabelData { get; } = Toggle(toggles, "Auto Label Data");
        public bool ThirdPersonSupport { get; } = Toggle(toggles, "Third Person Support");
        public double EmaSmoothing { get; } = Slider(sliders, "EMA Smoothening");
        public bool EmaSmoothingEnabled { get; } = Toggle(toggles, "EMA Smoothening");

        private static double Slider(ImmutableDictionary<string, dynamic> values, string key) =>
            Convert.ToDouble((object)values[key], CultureInfo.InvariantCulture);

        private static double BoundedSlider(ImmutableDictionary<string, dynamic> values, string key, double fallback, double minimum, double maximum)
        {
            double value = Slider(values, key);
            return double.IsNaN(value) ? fallback : Math.Clamp(value, minimum, maximum);
        }

        private static bool Toggle(ImmutableDictionary<string, dynamic> values, string key) =>
            Convert.ToBoolean((object)values[key], CultureInfo.InvariantCulture);

        private static string Dropdown(ImmutableDictionary<string, dynamic> values, string key) =>
            Convert.ToString((object)values[key], CultureInfo.InvariantCulture) ?? string.Empty;
    }

    internal static class AimSettings
    {
        public const double DefaultRescueRatio = .50;
        private static readonly object WriteLock = new();
        private static volatile RuntimeSettings _current = new(Dictionary.DefaultSliders, Dictionary.DefaultToggles, Dictionary.DefaultDropdowns);
        public static RuntimeSettings Current => _current;
        public static event Action? Changed;

        // Publish the toggle and a selectable path together, including before the Aim menu is created.
        private static RuntimeSettings WithMovementSettings(ImmutableDictionary<string, dynamic> sliders,
            ImmutableDictionary<string, dynamic> toggles, ImmutableDictionary<string, dynamic> dropdowns, SensitivityCurve? curve = null)
        {
            if (toggles[SensitivityCurve.ToggleKey] is true && MovementPaths.IsBypassedByCurve(dropdowns["Movement Path"] as string))
                dropdowns = dropdowns.SetItem("Movement Path", "Linear");
            return new(sliders, toggles, dropdowns, curve);
        }

        public static int ImageSize
        {
            get => Current.ImageSize;
            set => SetDropdown("Image Size", value.ToString(CultureInfo.InvariantCulture));
        }

        public static string ScreenCaptureMethod
        {
            get => Current.ScreenCaptureMethod;
            set => SetDropdown("Screen Capture Method", value);
        }

        public static void SetSlider(string key, object value)
        {
            if (key == SensitivityCurve.PointsKey)
            {
                SetSensitivityCurve(SensitivityCurve.Deserialize(value as string));
                return;
            }
            lock (WriteLock)
                _current = new(_current.Sliders.SetItem(key, value), _current.Toggles, _current.Dropdowns, _current.SensitivityCurve);
            Changed?.Invoke();
        }

        public static void SetSensitivityCurve(SensitivityCurve curve)
        {
            lock (WriteLock)
                _current = new(_current.Sliders.SetItem(SensitivityCurve.PointsKey, curve.Serialize()),
                    _current.Toggles, _current.Dropdowns, curve);
            Changed?.Invoke();
        }

        public static void SetToggle(string key, bool value)
        {
            lock (WriteLock)
                _current = WithMovementSettings(_current.Sliders, _current.Toggles.SetItem(key, value), _current.Dropdowns, _current.SensitivityCurve);
            Changed?.Invoke();
        }

        internal static bool ToggleCustomCurveAndReportPathSwitch()
        {
            bool switched;
            lock (WriteLock)
            {
                var previous = _current;
                var toggles = previous.Toggles.SetItem(SensitivityCurve.ToggleKey, !previous.CustomSensitivityCurve);
                _current = WithMovementSettings(previous.Sliders, toggles, previous.Dropdowns, previous.SensitivityCurve);
                switched = previous.MovementPath != _current.MovementPath;
            }
            Changed?.Invoke();
            return switched;
        }

        public static void SetDropdown(string key, string value)
        {
            lock (WriteLock)
                _current = WithMovementSettings(_current.Sliders, _current.Toggles, _current.Dropdowns.SetItem(key, value), _current.SensitivityCurve);
            Changed?.Invoke();
        }

        public static void ApplyProfile(IReadOnlyDictionary<string, dynamic> values)
        {
            lock (WriteLock)
            {
                var sliders = _current.Sliders.ToBuilder();
                foreach (string key in ProfileDefaults)
                    sliders[key] = Dictionary.DefaultSliders[key];
                ApplyKnownValues(sliders, values);
                var dropdowns = _current.Dropdowns.ToBuilder();
                ApplyKnownValues(dropdowns, values);

                bool enabled = values.TryGetValue(SensitivityCurve.ToggleKey, out var toggle) && toggle is true;
                var toggles = _current.Toggles.SetItem(SensitivityCurve.ToggleKey, enabled);
                var updated = WithMovementSettings(sliders.ToImmutable(), toggles, dropdowns.ToImmutable());
                sliders[SensitivityCurve.PointsKey] = updated.SensitivityCurve.Serialize();
                sliders["Lock Strictness"] = updated.StickyMaxMatchCost;
                sliders["Lock Rescue Confidence"] = updated.StickyRescueFloorRatio;
                sliders["NMS IoU Threshold"] = updated.NmsIouThreshold;
                _current = new(sliders.ToImmutable(), updated.Toggles, updated.Dropdowns, updated.SensitivityCurve);
            }
            Changed?.Invoke();
        }

        private static readonly string[] ProfileDefaults =
            ["AI FPS Limit", "Sticky Aim Grace", "Lock Strictness", "Lock Rescue Confidence", "NMS IoU Threshold", SensitivityCurve.PointsKey];

        public static void ApplyDropdowns(IReadOnlyDictionary<string, dynamic> values)
        {
            lock (WriteLock)
            {
                var dropdowns = _current.Dropdowns.ToBuilder();
                ApplyKnownValues(dropdowns, values);
                _current = WithMovementSettings(_current.Sliders, _current.Toggles, dropdowns.ToImmutable(), _current.SensitivityCurve);
            }
            Changed?.Invoke();
        }

        public static void ApplyToggles(IReadOnlyDictionary<string, dynamic> values)
        {
            lock (WriteLock)
            {
                var toggles = _current.Toggles.ToBuilder();
                ApplyKnownValues(toggles, values);
                _current = WithMovementSettings(_current.Sliders, toggles.ToImmutable(), _current.Dropdowns, _current.SensitivityCurve);
            }
            Changed?.Invoke();
        }

        private static void ApplyKnownValues(ImmutableDictionary<string, dynamic>.Builder destination, IReadOnlyDictionary<string, dynamic> values)
        {
            foreach (var (key, value) in values)
                if (destination.ContainsKey(key))
                    destination[key] = key == "Movement Path" && value is "Adaptive" or "Precision" or "Smooth Acceleration"
                        ? "Cubic Bezier" : value;
        }
    }
}
