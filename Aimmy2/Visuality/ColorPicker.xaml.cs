using Aimmy2.Theme;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace UISections
{
    public partial class ColorPicker : Window
    {
        //--
        public Color SelectedColor { get; private set; }
        public event Action<Color>? ColorChanged;
        //--
        private Color ThemeGradientColor => ThemeManager.ThemeColorDark;
        private double currentGradientAngle = 0;
        //==
        public string ColorPickerTitle { get; set; } = "Theme Color";
        //--
        public ColorPicker(Color initialColor, string title = "Theme Color")
        {
            InitializeComponent();
            //--
            ColorPickerTitle = title;
            ColorWheelControl.Title = ColorPickerTitle;
            ColorWheelControl.SuppressThemeApply = true;
            //--

            //Every .xaml with a border named "MainBorder" gets changed as long as this is visible, so double check! - Yes i copied and pasted this comment, i couldn't find anything better to say, ugh.
            ThemeManager.TrackWindow(this);

            ThemeManager.RegisterElement(this);
            ThemeManager.RegisterElement(ColorWheelControl);
            ColorWheelControl.SuppressThemeApply = true;
            ThemeManager.ThemeChanged += OnThemeChanged;
            ColorWheelControl.SetInitialColor(initialColor);
            ColorWheelControl.MouseLeftButtonUp += ColorWheelControl_MouseLeftButtonUp;
            ColorWheelControl.MouseMove += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    SelectedColor = ColorWheelControl.GetCurrentPreviewColor();
                    ColorChanged?.Invoke(SelectedColor);
                }
            };

            ColorWheelControl.BrightnessSlider.ValueChanged += (s, e) =>
            {
                SelectedColor = ColorWheelControl.GetCurrentPreviewColor();
                ColorChanged?.Invoke(SelectedColor);
            };

            UpdateThemeColors();
        }


        private void OnThemeChanged(object? sender, Color newColor)
        {
            Dispatcher.Invoke(UpdateThemeColors);
        }

        private void UpdateThemeColors()
        {
            GradientThemeStop.Color = ThemeGradientColor;
        }

        private void ColorWheelControl_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            SelectedColor = ColorWheelControl.GetSelectionColor();
            ColorChanged?.Invoke(SelectedColor);
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.UnregisterElement(this);
            base.OnClosed(e);
        }

        private void MainBorder_MouseMove(object sender, MouseEventArgs e)
        {
            var mousePos = e.GetPosition(MainBorder);
            double centerX = MainBorder.ActualWidth / 2;
            double centerY = MainBorder.ActualHeight / 2;

            double targetAngle = Math.Atan2(mousePos.Y - centerY, mousePos.X - centerX) * (180 / Math.PI);
            double angleDifference = (targetAngle - currentGradientAngle + 360) % 360;
            if (angleDifference > 180)
                angleDifference -= 360;

            angleDifference = Math.Clamp(angleDifference, -1, 1);
            currentGradientAngle = (currentGradientAngle + angleDifference + 360) % 360;

            RotaryGradient.Angle = currentGradientAngle;
        }


    }
}