using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EyeHealthcare.Core;
using EyeHealthcare.Storage;
using EyeHealthcare.Windows;
using Forms = System.Windows.Forms;

namespace EyeHealthcare.App;

public partial class App : Application
{
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly List<RestWindow> screens = [];
    Mutex? mutex;
    Store store = null!;
    Engine engine = null!;
    Desktop desktop = null!;
    Forms.NotifyIcon tray = null!;
    Forms.ToolStripItem status = null!, quit = null!;
    Dashboard? panel;
    Window? notice;
    TextBlock message = new();
    bool demo = false, fault, layout;
#if DEBUG
    bool smoke, verified;
    long started;
#endif
    long awake, total, lastSave;
    nint previous;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        mutex = new Mutex(false, @"Local\EyeHealthcare", out bool first);
        if (!first) { Shutdown(5); return; }
        try
        {
#if DEBUG
            smoke = Array.Exists(e.Args, x => x == "--smoke");
            demo = smoke || Array.Exists(e.Args, x => x == "--demo");
#endif
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                demo ? "EyeHealthcare-Demo" : "EyeHealthcare");
#if DEBUG
            if (smoke) folder = Directory.CreateTempSubdirectory("EyeHealthcareSmoke-").FullName;
#endif
            store = new Store(folder);
            store.Log("Startup");
            bool welcome = store.First;
            var options = store.LoadSettings();
            if (demo && welcome) options = options with { Autostart = false, ExcludeIdle = false };
            var snapshot = store.Restore();
            if (welcome && !demo && !snapshot.Mandatory)
                options = options with
                {
                    Autostart = MessageBox.Show(
                    "Каждые 50 минут все мониторы будет закрывать экран отдыха на 10 минут. Открытые программы продолжат работать.\n\nДля экстренного выхода удерживайте кнопку 5 секунд и подтвердите действие.\n\nЗапускать Eye Healthcare при входе в Windows?",
                    "Eye Healthcare", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes
                };
            if (!demo && welcome)
            {
                try { Desktop.Startup(options.Autostart); }
                catch (Exception ex) { store.Log(ex.GetType().Name); fault = true; }
            }
            if (welcome) store.Save(options);
            engine = new Engine(options, snapshot, demo);
            engine.Changed += Persist;
            desktop = new Desktop();
            desktop.DisplaysChanged += () => { layout = true; store.Log("DisplayChange"); };
            desktop.SystemChanged += (power, value) =>
            {
                Tick();
                engine.SystemEvent(power, value);
                Render();
            };
            var menu = new Forms.ContextMenuStrip();
            status = menu.Items.Add("Работа");
            status.Enabled = false;
            menu.Items.Add("Настройки", null, (_, _) => Open(0));
            menu.Items.Add("Статистика", null, (_, _) => Open(1));
            menu.Items.Add("О приложении", null, (_, _) => Open(2));
            quit = menu.Items.Add("Выход", null, (_, _) => { if (!engine.State.Mandatory) Shutdown(); });
            tray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Information,
                ContextMenuStrip = menu,
                Visible = true,
                Text = "Eye Healthcare"
            };
            tray.DoubleClick += (_, _) => Open(0);
            awake = Desktop.Awake;
            total = lastSave = Desktop.Total;
#if DEBUG
            started = total;
#endif
            pulse.Tick += (_, _) => Tick();
            pulse.Start();
            Render();
            if (welcome && !snapshot.Mandatory && !demo) Open(0);
        }
        catch (Exception ex)
        {
            store?.Log(ex.GetType().Name);
            MessageBox.Show($"Ошибка запуска Eye Healthcare ({ex.GetType().Name}). Проверьте папку данных и доступ к сеансу Windows.");
            Shutdown(1);
        }
    }

    void Persist(Snapshot before, Snapshot next, string kind)
    {
        try
        {
            store.Commit(before, next, kind);
            lastSave = total;
            panel?.Refresh();
        }
        catch (Exception ex) { fault = true; store.Log(kind + " " + ex.GetType().Name); }
        if (engine.Options.Sound && kind is "MandatoryBreak" or "MicroBreak" or "BreakWarning")
            System.Media.SystemSounds.Asterisk.Play();
    }

    void Tick()
    {
        long a = Desktop.Awake, t = Desktop.Total;
        long active = Math.Max(0, a - awake), passed = Math.Max(0, t - total);
        awake = a;
        total = t;
        engine.Tick(active, passed, Desktop.Idle);
        if (t - lastSave >= 5000) Persist(engine.State, engine.State, "Checkpoint");
        Render();
#if DEBUG
        if (smoke) VerifyDesktop();
#endif
    }

#if DEBUG
    void VerifyDesktop()
    {
        long ms = total - started;
        if (ms is >= 62000 and < 88000)
        {
            var bounds = Desktop.Screens();
            if (screens.Count != bounds.Count || !engine.State.Mandatory) { Shutdown(2); return; }
            for (int i = 0; i < bounds.Count; i++)
            {
                var w = screens[i];
                if (!verified) w.Close(); // exercise Closing cancellation
                if (!w.IsVisible || !w.Topmost || !Desktop.Covers(new WindowInteropHelper(w).Handle, bounds[i]))
                { Shutdown(3); return; }
            }
            verified = true;
        }
        if (ms >= 93000) Shutdown(verified && screens.Count == 0 && store.Stats(1).Completed == 1 ? 0 : 4);
    }
#endif

    void Open(int index)
    {
        if (engine.State.Mandatory) return;
        if (panel == null)
        {
            panel = new Dashboard(engine.Options, store, options =>
            {
                if (engine.State.Mandatory) throw new InvalidOperationException();
                if (!demo) Desktop.Startup(options.Autostart);
                store.Save(options);
                engine.Configure(options);
                Render();
            }, demo);
            panel.Closed += (_, _) => panel = null;
        }
        panel.Tabs.SelectedIndex = index;
        panel.Show();
        panel.WindowState = WindowState.Normal;
        panel.Activate();
        Render();
    }

    static string Clock(long ms)
    {
        long s = (ms + 999) / 1000;
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
    }

    void Render()
    {
        var s = engine.State;
        var o = engine.Options;
        var time = Clock(engine.Left);
        string title = engine.Current switch
        {
            Phase.MicroBreak => "Короткая пауза",
            Phase.MandatoryBreak => "Большой перерыв",
            Phase.BreakWarning => "Скоро перерыв",
            Phase.IdlePaused => "Ожидание ввода",
            Phase.SessionSuspended => "Сеанс приостановлен",
            _ => "До перерыва"
        };
        string text = title + " · " + time;
        status.Text = text;
        quit.Enabled = !s.Mandatory;
        tray.Text = (demo ? "Демо · " : "") + text + (fault ? " · Ошибка" : s.Interrupted ? " · Отдых прерван" : "");
        if (panel != null)
        {
            panel.Countdown.Text = time;
            panel.Status.Text = (demo ? "Демо · " : "") + title + (s.Interrupted ? " · Прошлый отдых прерван" : "") +
                (fault ? " · Проверьте журнал приложения" : "");
        }
        bool cover = s.Mandatory && !o.Soft;
        bool popup = !engine.Blocked && !cover && engine.Current is Phase.MicroBreak or Phase.BreakWarning or Phase.MandatoryBreak;
        if (!popup) { notice?.Close(); notice = null; }
        else
        {
            message.Text = text + (o.Hints && engine.Current != Phase.BreakWarning ? "\nПосмотрите вдаль и спокойно поморгайте" : "");
            if (notice == null)
            {
                message = new TextBlock { Text = message.Text, Foreground = Brushes.White, FontSize = 16, LineHeight = 26 };
                var area = SystemParameters.WorkArea;
                notice = new Window
                {
                    Width = 390,
                    Height = 100,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    Topmost = true,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Left = area.Right - 406,
                    Top = area.Bottom - 116,
                    Background = new SolidColorBrush(Color.FromRgb(16, 62, 60)),
                    Content = message,
                    Padding = new Thickness(20)
                };
                notice.Closed += (_, _) => notice = null;
                notice.Show();
            }
        }
        if (cover) ShowRest(time, o);
        else if (screens.Count > 0)
        {
            foreach (var window in screens) window.Dismiss();
            screens.Clear();
            if (previous != 0) Desktop.SetForegroundWindow(previous);
        }
    }

    void ShowRest(string time, Settings o)
    {
        try
        {
            var displays = Desktop.Screens();
            if (screens.Count == 0) previous = Desktop.GetForegroundWindow();
            while (screens.Count > displays.Count)
            {
                screens[^1].Dismiss();
                screens.RemoveAt(screens.Count - 1);
            }
            for (int i = 0; i < displays.Count; i++)
            {
                bool create = i >= screens.Count;
                if (create)
                {
                    var window = new RestWindow(() => { engine.Override(); Render(); })
                    {
                        Opacity = o.Dim / 100.0,
                        ShowActivated = i == 0,
                        Width = 1,
                        Height = 1
                    };
                    window.Hint.Visibility = o.Hints ? Visibility.Visible : Visibility.Collapsed;
                    window.DpiChanged += (_, _) => layout = true;
                    window.Show();
                    screens.Add(window);
                }
                var w = screens[i];
                w.Clock.Text = time;
                w.Progress.Value = 100.0 * engine.Left / (demo ? 30000 : o.Rest * 60000);
                var handle = new WindowInteropHelper(w).Handle;
                if (create || layout || !Desktop.Covers(handle, displays[i]) || !w.IsActive)
                    Desktop.Position(handle, displays[i]);
                if (create && i == 0) { w.Activate(); w.Hold.Focus(); }
            }
            layout = false;
        }
        catch (Exception ex) { layout = true; store.Log("Overlay " + ex.GetType().Name); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        pulse.Stop();
        desktop?.Dispose();
        tray?.Dispose();
        if (engine != null) Persist(engine.State, engine.State, "Shutdown");
        store?.Dispose();
        mutex?.Dispose();
        base.OnExit(e);
    }
}
