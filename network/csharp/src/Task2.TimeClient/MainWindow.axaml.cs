using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Network.Core;
using TimeClientCore = Network.Core.TimeClient;

namespace Task2.TimeClient;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _log = new();
    private readonly TimeClientCore _client = new();
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
        _client.Log += message => OnUi(() => AddLog("Клиент", message));
    }

    private void AddLog(string source, string message)
    {
        _log.Add($"[{DateTime.Now:HH:mm:ss}] {source}: {message}");
        if (_log.Count > 0)
            LogList.ScrollIntoView(_log.Count - 1);
    }

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }

    private async void OnTimeClick(object? sender, RoutedEventArgs e)
        => await RequestAsync("time", "Время");

    private async void OnDateClick(object? sender, RoutedEventArgs e)
        => await RequestAsync("date", "Дата");

    private async Task RequestAsync(string request, string title)
    {
        if (_busy)
            return;

        var host = HostBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            AddLog("Ошибка", "Укажите IP-адрес или имя сервера.");
            return;
        }

        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            AddLog("Ошибка", "Укажите корректный порт (1–65535).");
            return;
        }

        _busy = true;
        TimeButton.IsEnabled = false;
        DateButton.IsEnabled = false;
        StatusText.Text = "Выполняется запрос...";
        AddLog("Клиент", $"Запрос: {request}");

        try
        {
            var reply = await _client.RequestAsync(host, port, request);
            ResultText.Text = reply;
            AddLog("Сервер", $"Ответ: {reply}");
            StatusText.Text = $"Готов к запросу (последний: {title.ToLowerInvariant()})";
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
            StatusText.Text = "Ошибка запроса";
        }
        finally
        {
            _busy = false;
            TimeButton.IsEnabled = true;
            DateButton.IsEnabled = true;
        }
    }
}
