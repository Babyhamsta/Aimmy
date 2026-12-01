using Aimmy2.Class;
using Aimmy2.UILibrary;
using InputLogic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Visuality;

namespace Aimmy2.Controls;

public partial class CurveMenu : UserControl
{
    private readonly AToggle _toggle;
    private RuntimeSettings? _displayed;

    public CurveMenu() : this((message, duration) => NoticeBar.Show(message, duration)) { }

    internal CurveMenu(Action<string, int> showNotice)
    {
        InitializeComponent();
        _toggle = new AToggle(SensitivityCurve.ToggleKey);
        AutomationProperties.SetName(_toggle.Reader, SensitivityCurve.ToggleKey);
        _toggle.Reader.Click += (_, _) =>
        {
            if (AimSettings.ToggleCustomCurveAndReportPathSwitch())
                showNotice("Custom Curve enabled — Movement Path switched to Linear", 3500);
        };
        HeaderControls.Children.Add(new ATitle("Sensitivity Curve"));
        HeaderControls.Children.Add(_toggle);
        Editor.GetFovRadius = () => AimSettings.Current.FovRadius;
        Editor.CurveEdited += AimSettings.SetSensitivityCurve;
        IsVisibleChanged += OnVisibilityChanged;
        Refresh();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            AimSettings.Changed += OnSettingsChanged;
            Refresh();
        }
        else AimSettings.Changed -= OnSettingsChanged;
    }

    private void OnSettingsChanged()
    {
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.InvokeAsync(Refresh);
    }

    private void Refresh()
    {
        // Read the latest snapshot on the UI thread, including after a background settings write.
        var settings = AimSettings.Current;
        // Replace pending text before disabling the editor can cause a focus-loss commit.
        if (Editor.Curve != settings.SensitivityCurve)
            Editor.LoadCurve(settings.SensitivityCurve);
        if (_displayed?.CustomSensitivityCurve != settings.CustomSensitivityCurve)
        {
            Editor.IsHitTestVisible = settings.CustomSensitivityCurve;
            Editor.Opacity = settings.CustomSensitivityCurve ? 1 : .40;
            KeyboardNavigation.SetTabNavigation(Editor, settings.CustomSensitivityCurve ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
            if (!settings.CustomSensitivityCurve && Editor.IsKeyboardFocusWithin) _toggle.Reader.Focus();
            _toggle.SetInitialState(settings.CustomSensitivityCurve);
        }
        if (_displayed?.FovRadius != settings.FovRadius)
            RadiusText.Text = $"100% FOV = {settings.FovRadius:0.##} px";
        Editor.FlatSensitivity = settings.MouseSensitivity;
        _displayed = settings;
    }
}
