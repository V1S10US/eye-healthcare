using System;
using System.Windows;
using EyeHealthcare.Core;
using EyeHealthcare.Storage;

namespace EyeHealthcare.App;

public sealed class Field(string name, int min, int max, int step, int value) : System.ComponentModel.INotifyPropertyChanged
{
    public string Name => name;
    public int Min => min;
    public int Max => max;
    public int Step => step;
    int current = value;
    public int Value { get => current; set { current = value; PropertyChanged?.Invoke(this, new(nameof(Value))); } }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public sealed class SettingsViewModel(Settings s)
{
    public Field[] Fields { get; } = [
        new("Работа, мин",20,120,5,s.Work),
        new("Большой перерыв, мин",5,30,1,s.Rest),
        new("Интервал напоминаний, мин",10,60,1,s.Interval),
        new("Короткая пауза, с",10,60,1,s.Micro),
        new("Предупреждать за, мин",1,5,1,s.Warning),
        new("Затемнение, %",70,100,1,s.Dim),
        new("Порог простоя, мин",1,30,1,s.Idle)
    ];
}

public partial class Dashboard : Window
{
    readonly Store store;
    readonly Action<Settings> apply;
    readonly SettingsViewModel model;
    public Dashboard(Settings s, Store store, Action<Settings> apply, bool demo)
    {
        InitializeComponent();
        this.store = store;
        this.apply = apply;
        DataContext = model = new(s);
        Idle.IsChecked = s.ExcludeIdle;
        Start.IsChecked = s.Autostart;
        Start.IsEnabled = !demo;
        Tips.IsChecked = s.Hints;
        Audio.IsChecked = s.Sound;
        Soft.IsChecked = s.Soft;
        Tabs.SelectionChanged += (_, _) => Refresh();
    }

    void Save(object sender, RoutedEventArgs e)
    {
        var f = model.Fields;
        try
        {
            apply(new(f[0].Value, f[1].Value, f[2].Value, f[3].Value, f[4].Value, f[5].Value, f[6].Value,
                Idle.IsChecked == true, Start.IsChecked == true, Tips.IsChecked == true, Audio.IsChecked == true, Soft.IsChecked == true));
            Response.Text = "Настройки сохранены";
        }
        catch (Exception ex) { store.Log(ex.GetType().Name); Response.Text = "Не удалось применить настройки. Проверьте доступ к файлам и автозапуску."; }
    }
    string Format(int days)
    {
        var s = store.Stats(days);
        return $"Работа   {s.Work / 3600000} ч {s.Work / 60000 % 60} мин\nСессии   {s.Sessions}\nЗавершённые большие перерывы   {s.Completed}\nПрерванные перерывы   {s.Interrupted}";
    }
    public void Refresh()
    {
        if (Tabs.SelectedIndex != 1) return;
        try { Today.Text = Format(1); Week.Text = Format(7); }
        catch (Exception ex) { store.Log(ex.GetType().Name); Today.Text = "Нет доступа к истории"; }
    }
    void Clear(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Удалить статистику за все дни? Таймер продолжит работу.", "Статистика",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { store.Clear(); Refresh(); }
        catch (Exception ex) { store.Log(ex.GetType().Name); Today.Text = "Не удалось очистить историю"; }
    }
}
