using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace EyeHealthcare.App;

public partial class RestWindow : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly Stopwatch watch = new();
    readonly Action interrupt;
    bool allowed, mouse;

    public RestWindow(Action interrupt)
    {
        InitializeComponent();
        this.interrupt = interrupt;
        Closing += (_, e) => e.Cancel = !allowed;
        Deactivated += (_, _) => Reset();
        Hold.LostMouseCapture += (_, _) => Stop();
        Hold.LostKeyboardFocus += (_, _) => Stop();
        Hold.MouseLeave += (_, _) => Stop();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Reset(); e.Handled = true; } };
        timer.Tick += (_, _) =>
        {
            if (mouse ? Mouse.LeftButton != MouseButtonState.Pressed : !Keyboard.IsKeyDown(Key.Space))
            { Stop(); return; }
            double left = 5 - watch.Elapsed.TotalSeconds;
            Help.Text = $"До подтверждения · {Math.Max(0, left):0.0} с";
            if (left > 0) return;
            Stop();
            Hold.Visibility = Visibility.Collapsed;
            Confirm.Visibility = Visibility.Visible;
            Help.Text = "Досрочный выход будет отмечен в статистике";
        };
    }

    void StartMouse(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Hold.Focus();
        if (Hold.CaptureMouse()) Start(true);
    }
    void StartKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space) return;
        e.Handled = true;
        if (!e.IsRepeat) Start(false);
    }
    void Start(bool pointer) { mouse = pointer; watch.Restart(); timer.Start(); }
    void StopMouse(object sender, MouseButtonEventArgs e) => Stop();
    void StopKey(object sender, KeyEventArgs e) { if (e.Key == Key.Space) Stop(); }
    void Stop()
    {
        timer.Stop();
        if (Hold.IsMouseCaptured) Hold.ReleaseMouseCapture();
        Help.Text = "Удерживайте кнопку или пробел 5 секунд";
    }
    void Reset()
    {
        Stop();
        Hold.Visibility = Visibility.Visible;
        Confirm.Visibility = Visibility.Collapsed;
    }
    void Cancel(object sender, RoutedEventArgs e) { Reset(); Hold.Focus(); }
    void ExitRest(object sender, RoutedEventArgs e) => interrupt();
    public void Dismiss() { allowed = true; Stop(); Close(); }
}
